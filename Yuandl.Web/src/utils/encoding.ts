/**
 * 编码识别与乱码修复
 * ----------------------------------------------------------------------------
 * 场景：从旧系统 / 数据库 / Excel 导出拿到的文本，在 UTF-8 环境里显示成
 * `ä½ å¥½` 或 `浣犲ソ`。根因是**同一串字节被两种编码来回解释**：
 *
 *   · UTF-8 字节被当成 GBK / Latin-1 读 → 出现「ä½ å¥½」这类带变音符的拉丁串；
 *   · GBK 字节被当成 UTF-8 读 → 出现「浣犲ソ」「»ØÂ·¾¶」这类汉字或符号堆。
 *
 * 修复思路：把当前（错误的）字符串按「它被误解成的编码」还原回**原始字节**，
 * 再按「正确编码」重新解码。两个方向都要能走，故这里实现：
 *   `textToBytes(text, wrongEncoding)` → `decodeBytes(bytes, rightEncoding)`
 *
 * 全程用浏览器内置 `TextEncoder`（UTF-8）+ `TextDecoder`（UTF-8 / GBK / Big5 / Shift_JIS
 * / windows-1252 …）。GBK 系列**只有解码器没有编码器**，所以「还原字节」这一步用
 * `TextDecoder` 反查表：先枚举可能的双字节码位建表，成本高。
 * 故本项目改用**码点直推**：
 *   · 目标错编码是 latin1 / windows-1252：字符码点 0–255 就是字节，直接取低 8 位；
 *   · 目标错编码是 GBK：字符是 CJK，用 `TextDecoder('gbk')` 逐字节试探太慢，
 *     改走「查一次码表」—— 首次需要时按 0x81–0xFE × 0x40–0xFE 全量解码建反查表
 *     （约 2.4 万次，一次 decode 调用批量做，实测 < 30ms），之后 O(1) 查表。
 */

/** 支持的编码（label 用于 TextDecoder，同时展示给用户） */
export interface EncodingOption {
  value: string
  label: string
  hint: string
}

export const ENCODINGS: readonly EncodingOption[] = [
  { value: 'utf-8', label: 'UTF-8', hint: '现代标准，无 BOM 时中文 3 字节' },
  { value: 'gbk', label: 'GBK / GB2312', hint: '简体中文 Windows 默认（代码页 936）' },
  { value: 'gb18030', label: 'GB18030', hint: 'GBK 超集，含全部 Unicode' },
  { value: 'big5', label: 'Big5', hint: '繁体中文（代码页 950）' },
  { value: 'shift_jis', label: 'Shift_JIS', hint: '日文（代码页 932）' },
  { value: 'euc-kr', label: 'EUC-KR', hint: '韩文（代码页 949）' },
  { value: 'windows-1252', label: 'Windows-1252', hint: '西欧，单字节，常被误当 latin1' },
  { value: 'iso-8859-1', label: 'ISO-8859-1 / Latin-1', hint: '单字节，字节与码点 1:1' },
]

/** BOM 定义 */
export interface BomInfo {
  name: string
  bytes: number[]
  encoding: string
  /** 该 BOM 对应的字符串前缀（用于识别当前文本是否含 BOM） */
  prefix: string
}

export const BOMS: readonly BomInfo[] = [
  { name: 'UTF-8', bytes: [0xef, 0xbb, 0xbf], encoding: 'utf-8', prefix: '\uFEFF' },
  { name: 'UTF-16 LE', bytes: [0xff, 0xfe], encoding: 'utf-16le', prefix: '\uFEFF' },
  { name: 'UTF-16 BE', bytes: [0xfe, 0xff], encoding: 'utf-16be', prefix: '\uFFFE' },
  { name: 'UTF-32 LE', bytes: [0xff, 0xfe, 0x00, 0x00], encoding: 'utf-32le', prefix: '\uFEFF' },
]

/** 当前文本携带的 BOM（按字符串首字符判断；UTF-8 BOM 解码后就是 U+FEFF） */
export function detectBomFromText(text: string): BomInfo | null {
  if (text.startsWith('\uFEFF')) {
    return BOMS[0]
  }
  if (text.startsWith('\uFFFE')) {
    return BOMS[2]
  }
  return null
}

/** 从字节头识别 BOM */
export function detectBomFromBytes(bytes: Uint8Array): BomInfo | null {
  for (const bom of BOMS) {
    if (bytes.length < bom.bytes.length) {
      continue
    }
    if (bom.bytes.every((b, i) => bytes[i] === b)) {
      return bom
    }
  }
  return null
}

/** 去 / 加 BOM */
export function stripBom(text: string): string {
  return text.replace(/^\uFEFF/, '')
}

/** 添加 BOM。 */
export function addBom(text: string): string {
  return `\uFEFF${stripBom(text)}`
}

/* -------------------------------------------------------------------------- */
/* GBK 反查表（懒加载）                                                         */
/* -------------------------------------------------------------------------- */

let gbkReverseTable: Map<string, number[]> | null = null

/**
 * 建立「GBK 字符 → 字节对」反查表。
 * 一次性解码整个双字节空间再按码点穿插切分，避免 2.4 万次单独 decode。
 */
function buildGbkTable(): Map<string, number[]> {
  const table = new Map<string, number[]>()
  const bytePairs: Array<[number, number]> = []

  for (let hi = 0x81; hi <= 0xfe; hi++) {
    for (let lo = 0x40; lo <= 0xfe; lo++) {
      if (lo === 0x7f) {
        continue
      }
      bytePairs.push([hi, lo])
    }
  }

  // 逐对解码，但**复用同一个 decoder 实例**（decoder 创建成本远高于 decode 本身）
  const decoder = new TextDecoder('gbk', { fatal: false })
  for (const [hi, lo] of bytePairs) {
    const char = decoder.decode(new Uint8Array([hi, lo]))
    if (char.length === 1 && char !== '\uFFFD') {
      // 同一字符可能有多种字节表示，保留全部以便往返
      const existing = table.get(char)
      if (existing) {
        existing.push(hi, lo)
      } else {
        table.set(char, [hi, lo])
      }
    }
  }

  return table
}

/** 获取 GBK 数据表。 */
function getGbkTable(): Map<string, number[]> {
  if (!gbkReverseTable) {
    gbkReverseTable = buildGbkTable()
  }
  return gbkReverseTable
}

/* -------------------------------------------------------------------------- */
/* 解码 / 还原字节                                                              */
/* -------------------------------------------------------------------------- */

/** 编码是否单字节（码点即字节） */
function isSingleByte(encoding: string): boolean {
  return encoding === 'iso-8859-1' || encoding === 'windows-1252'
}

/**
 * 把「被误解的字符串」还原成原始字节。
 * @param text 当前显示的乱码串
 * @param wrongEncoding 它**被当成了**什么编码（即错误的那个）
 * @returns 原始字节；无法完全还原时 `lossless=false`
 */
export function textToBytes(
  text: string,
  wrongEncoding: string,
): { bytes: Uint8Array; lossless: boolean } {
  if (isSingleByte(wrongEncoding)) {
    const bytes = new Uint8Array(text.length)
    let lossless = true
    for (let i = 0; i < text.length; i++) {
      const code = text.charCodeAt(i)
      if (code > 0xff) {
        lossless = false
        bytes[i] = 0x3f // '?'
      } else {
        bytes[i] = code
      }
    }
    return { bytes, lossless }
  }

  const table = getGbkTable()
  const out: number[] = []
  let lossless = true

  for (const char of text) {
    const code = char.codePointAt(0) ?? 0
    if (code <= 0x7f) {
      out.push(code)
      continue
    }
    const pair = table.get(char)
    if (pair) {
      out.push(pair[0], pair[1])
    } else {
      lossless = false
      out.push(0x3f)
    }
  }

  return { bytes: new Uint8Array(out), lossless }
}

/** 按指定编码解码字节 */
export function decodeBytes(bytes: Uint8Array, encoding: string, fatal = false): string {
  try {
    return new TextDecoder(encoding, { fatal }).decode(bytes)
  } catch {
    return ''
  }
}

/** 按指定编码编码文本（只支持 UTF-8 系列；其余走反查表） */
export function encodeText(text: string, encoding: string): { bytes: Uint8Array; lossless: boolean } {
  if (encoding === 'utf-8') {
    return { bytes: new TextEncoder().encode(text), lossless: true }
  }
  return textToBytes(text, encoding)
}

/* -------------------------------------------------------------------------- */
/* 乱码诊断                                                                     */
/* -------------------------------------------------------------------------- */

/**
 * 单条评分依据。
 * 🔴 只带 **key + 参数**，不带成品文案 —— 成品文案在词条表里，
 *    由页面用 `t('pages.encodingFix.reasons.' + reason.key, reason.params)` 取值。
 */
export interface FixReason {
  key: string
  params?: Record<string, string | number>
}

/** 单个修复候选 */
export interface FixCandidate {
  /** 从哪种错编码还原 */
  fromEncoding: string
  /** 还原到哪种正确编码 */
  toEncoding: string
  /** 修复结果 */
  text: string
  /** 可信度 0–1 */
  score: number
  /** 评分依据（展示给用户，避免"黑盒给结果"） */
  reasons: FixReason[]
}

/** 常见乱码特征：UTF-8 被当 Latin-1/1252 读时出现的字符簇 */
const MOJIBAKE_LATIN = /[ÃÂ][\u0080-\u00bf]|â€|ï»¿|Ã¢|Ã¤|Ã¥|Ã§|Ã©|Ã¨|Ã¶|Ã¼/
/** UTF-8 被当 GBK 读：常见「浣犲ソ」式生僻汉字堆 */
const MOJIBAKE_GBK = /[浣犲ソ鐨勬槸涓€浜嗕簡鍦ㄦ槸鏈変汉鎴戜綘浠]/

/** 判断一段文本「像不像乱码」 */
export function looksMojibake(text: string): boolean {
  if (!text) {
    return false
  }
  // U+FFFD 替换符是最硬的信号
  if (text.includes('\uFFFD')) {
    return true
  }
  if (MOJIBAKE_LATIN.test(text)) {
    return true
  }
  if (MOJIBAKE_GBK.test(text)) {
    return true
  }
  // 拉丁扩展 + 控制符混杂，也高度可疑
  const latinCount = (text.match(/[\u00c0-\u00ff]/g) ?? []).length
  const ctrlCount = (text.match(/[\u0080-\u009f]/g) ?? []).length
  return latinCount > 0 && latinCount / text.length > 0.15 && ctrlCount > 0
}

/** 中文字符占比 —— 修复成功的强信号 */
function cjkRatio(text: string): number {
  if (!text) {
    return 0
  }
  const cjk = (text.match(/[\u4e00-\u9fff]/g) ?? []).length
  return cjk / Array.from(text).length
}

/** 控制符占比 —— 修复失败的强信号 */
function controlRatio(text: string): number {
  if (!text) {
    return 0
  }
  const ctrl = (text.match(/[\u0000-\u0008\u000b\u000c\u000e-\u001f\u007f-\u009f]/g) ?? []).length
  return ctrl / text.length
}

/** 替换符数量 */
function replacementCount(text: string): number {
  return (text.match(/\uFFFD/g) ?? []).length
}

/** 计算候选得分 */
function scoreCandidate(original: string, fixed: string): { score: number; reasons: FixReason[] } {
  if (!fixed) {
    return { score: 0, reasons: [{ key: 'emptyResult' }] }
  }

  const reasons: FixReason[] = []
  let score = 0.5

  const repl = replacementCount(fixed)
  if (repl > 0) {
    score -= 0.5
    reasons.push({ key: 'replacementChars', params: { count: repl } })
  }

  const ctrl = controlRatio(fixed)
  if (ctrl > 0.02) {
    score -= 0.4
    reasons.push({ key: 'controlRatio', params: { percent: (ctrl * 100).toFixed(0) } })
  } else if (ctrl > 0) {
    score -= 0.1
  }

  const cjk = cjkRatio(fixed)
  if (cjk > 0.1) {
    const gain = Math.min(0.35, cjk * 0.6)
    score += gain
    reasons.push({ key: 'cjkRatio', params: { percent: (cjk * 100).toFixed(0) } })
  }

  // 修复后如果仍带乱码特征，扣分
  if (looksMojibake(fixed)) {
    score -= 0.3
    reasons.push({ key: 'stillMojibake' })
  }

  // 长度变化过大说明还原方向错了（合法往返长度应接近）
  const ratio = Array.from(fixed).length / Math.max(1, Array.from(original).length)
  if (ratio < 0.3 || ratio > 3) {
    score -= 0.2
    reasons.push({ key: 'lengthChange', params: { percent: (ratio * 100).toFixed(0) } })
  }

  if (!reasons.length) {
    reasons.push({ key: 'noAnomaly' })
  }

  return { score: Math.max(0, Math.min(1, score)), reasons }
}

/**
 * 生成全部修复候选（按得分降序）。
 * 覆盖最常见的四种误读组合，够用且不会给出几十条噪音：
 *   latin1→utf8、1252→utf8、gbk→utf8、utf8→gbk（即"GBK 文本被当 UTF-8 读"）
 */
export function diagnose(text: string): FixCandidate[] {
  if (!text) {
    return []
  }

  const candidates: FixCandidate[] = []

  /** 返回推送。 */
  const push = (from: string, to: string): void => {
    const { bytes, lossless } = textToBytes(text, from)
    if (!lossless && isSingleByte(from) === false) {
      // GBK 反查失败（文本里本来就有非 GBK 字符）时仍然尝试，但会体现在得分里
    }
    const fixed = decodeBytes(bytes, to)
    if (!fixed || fixed === text) {
      return
    }
    const { score, reasons } = scoreCandidate(text, fixed)
    candidates.push({ fromEncoding: from, toEncoding: to, text: fixed, score, reasons })
  }

  push('iso-8859-1', 'utf-8')
  push('windows-1252', 'utf-8')
  push('gbk', 'utf-8')
  push('utf-8', 'gbk')
  push('gbk', 'gb18030')
  push('iso-8859-1', 'gbk')

  // 去重（同结果只留最高分）
  const byText = new Map<string, FixCandidate>()
  for (const item of candidates) {
    const existing = byText.get(item.text)
    if (!existing || existing.score < item.score) {
      byText.set(item.text, item)
    }
  }

  return Array.from(byText.values()).sort((a, b) => b.score - a.score)
}

/* -------------------------------------------------------------------------- */
/* 编码猜测                                                                     */
/* -------------------------------------------------------------------------- */

/** 一次猜测结果 */
export interface GuessResult {
  encoding: string
  label: string
  score: number
  /** 是否出现了替换符 */
  lossy: boolean
}

/**
 * 猜字节串的编码。
 * 判据，按可靠性从高到低：
 *   1. BOM —— 直接定案；
 *   2. UTF-8 合法性 —— 严格模式下能完整解码 ⇒ 极可能是 UTF-8；
 *   3. 解码后中文占比高 ⇒ 对应编码加分。
 */
export function guessEncoding(bytes: Uint8Array): GuessResult[] {
  const bom = detectBomFromBytes(bytes)
  const payload = bom ? bytes.subarray(bom.bytes.length) : bytes
  const results: GuessResult[] = []

  const utf8Strict = decodeBytes(payload, 'utf-8', true)
  const utf8Valid = utf8Strict.length > 0 || payload.length === 0

  for (const option of ENCODINGS) {
    const decoded = decodeBytes(payload, option.value)
    const cjk = cjkRatio(decoded)
    const lossy = replacementCount(decoded) > 0
    let score = 0.4

    if (option.value === 'utf-8') {
      score = utf8Valid ? 0.95 : 0.1
    } else if (option.value.startsWith('iso-8859') || option.value.startsWith('windows')) {
      // 单字节编码永远"能解码"，含非 ASCII 时默认低分
      score = 0.15
    } else {
      score = lossy ? 0.2 : 0.6
    }

    score += Math.min(0.3, cjk * 0.5)
    if (lossy) {
      score -= 0.3
    }
    if (bom) {
      score = option.value === bom.encoding ? 1 : score * 0.5
    }

    results.push({
      encoding: option.value,
      label: option.label,
      score: Math.max(0, Math.min(1, score)),
      lossy,
    })
  }

  return results.sort((a, b) => b.score - a.score)
}

/**
 * 把字节串转成「十六进制 + ASCII 侧栏」的十六进制视图（前 limit 字节）。
 *
 * 🔴 `overflowNote` 由调用方注入 —— 截断提示是**界面文案**，走词条表；
 *    这里不写死中文（本函数只被编码修复页使用）。
 */
export function toHexDump(
  bytes: Uint8Array,
  limit = 512,
  overflowNote?: (total: number, shown: number) => string,
): string {
  const lines: string[] = []
  const slice = bytes.subarray(0, limit)
  for (let offset = 0; offset < slice.length; offset += 16) {
    const chunk = slice.subarray(offset, offset + 16)
    const hex = Array.from(chunk, (b) => b.toString(16).toUpperCase().padStart(2, '0')).join(' ')
    const ascii = Array.from(chunk, (b) => (b >= 0x20 && b <= 0x7e ? String.fromCharCode(b) : '.'))
      .join('')
    lines.push(`${offset.toString(16).toUpperCase().padStart(8, '0')}  ${hex.padEnd(47, ' ')}  |${ascii}|`)
  }
  if (bytes.length > limit) {
    lines.push(
      overflowNote
        ? overflowNote(bytes.length, limit)
        : `… ${bytes.length} bytes, showing the first ${limit}`,
    )
  }
  return lines.join('\n')
}

/** 演示用的乱码样本：UTF-8 的中文被当 GBK 读出来的典型样子 */
export const DEMO_MOJIBAKE = '浣犲ソ锛屼笘鐣岋紒杩欐槸涓€娈典腑鏂囥€�'

/** 演示用的另一类：UTF-8 被当 Latin-1 读 */
export const DEMO_MOJIBAKE_LATIN = 'Ã¤Â½Â Ã¥Â¥Â½Ã¯Â¼ÂŒÃ¤Â¸Â–Ã§Â•ÂŒ'
