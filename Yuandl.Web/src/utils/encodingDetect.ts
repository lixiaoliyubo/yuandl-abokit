/**
 * 文本编码批量探测
 * ----------------------------------------------------------------------------
 * 与「编码识别与修复」页的分工：
 *   · 编码识别与修复 = 手工选「当前编码 / 目标编码」，看字节、试修复，**单条**深化；
 *   · 本文件 = 自动打分，一次判**一批**文本，告诉用户「每段最可能是 UTF-8 还是 GBK」。
 *
 * ## 打分模型
 * 这里不看字节（用户粘的是「已经显示成乱码的字符串」，字节早丢了），
 * 只能**从字符本身反推**。所以信号来自两部分：
 *
 * 1. **正面证据**：解码后中文占比、可打印字符占比、CJK 与 ASCII 混排的自然度；
 * 2. **反面证据（强信号）**：
 *    · 出现 U+FFFD（替换符）→ 那次解码有失败，重罚；
 *    · 出现 C1 控制符（U+0080–U+009F）→ 典型 UTF-8 字节被当单字节读的症状，重罚；
 *    · 出现「乱码特征串」：`Ã¤` `Â` `é` 后跟高位字符、`锛` `銆`（GBK 字节被当 UTF-8 的产物）。
 *
 * ## 「二次解释」检查
 * 最可靠的一招：把候选解码结果**再按错误路径绕回去**看能不能还原出常见字符。
 * 例如 `浣犲ソ` 按 GBK 编码回去再按 UTF-8 解码 → `你好`，说明原字节本来是 UTF-8。
 * 这一招在 `detectMojibakeChain` 里实现，只用于**诊断建议**（不影响分数计算路径的简洁性）。
 */

import { decodeBytes, textToBytes } from './encoding'

/* -------------------------------------------------------------------------- */
/* 类型                                                                        */
/* -------------------------------------------------------------------------- */

/**
 * 单条评分依据。
 *
 * 🔴 只带 **key + 参数**，不带成品文案 —— 成品文案在词条表里，
 *    由页面用 `t(reason.key, reason.params)` 取值。
 */
export interface DetectReason {
  key: string
  params?: Record<string, string | number>
}

/** 单个候选编码的得分 */
export interface EncodingScore {
  encoding: string
  label: string
  score: number
  /** 解码后的文本（供「按此编码还原」使用） */
  decoded: string
  /** 该解码结果里不可打印字符的占比 */
  controlRatio: number
  /** 中文（CJK 统一表意文字）占比 */
  cjkRatio: number
  /** 是否出现替换符 */
  lossy: boolean
  /** 命中的判据说明（给用户看的依据，不是黑盒分数） */
  reasons: DetectReason[]
}

/**
 * 一句话结论。
 *
 * 🔴 同样只存 **key + 参数**，文案在词条表里。
 */
export interface DetectVerdict {
  key: string
  params?: Record<string, string | number>
}

/** 单段文本的探测结果 */
export interface DetectResult {
  /** 原始文本 */
  text: string
  /** 按分数降序的候选 */
  candidates: EncodingScore[]
  /** 结论一句话（如「极可能是 UTF-8」/「可能已乱码，建议按 GBK 还原」） */
  verdict: DetectVerdict
  /** 置信度档位 */
  confidence: 'high' | 'medium' | 'low'
  /** 乱码链诊断（能还原出更像正常文本时给出） */
  chain: MojibakeChain | null
}

/** 乱码链诊断：当前文本「被误解成 from」，真正的编码是 to */
export interface MojibakeChain {
  from: string
  to: string
  fromLabel: string
  toLabel: string
  /** 还原后的文本 */
  fixed: string
  /** 还原前后的「可读性」对比，用于说明为什么建议这样还原 */
  beforeScore: number
  afterScore: number
}

/* -------------------------------------------------------------------------- */
/* 常量                                                                        */
/* -------------------------------------------------------------------------- */

/** 参与打分的候选编码（顺序即同分时的优先序） */
const CANDIDATES = [
  { value: 'utf-8', label: 'UTF-8' },
  { value: 'gbk', label: 'GBK / GB2312' },
  { value: 'gb18030', label: 'GB18030' },
  { value: 'big5', label: 'Big5' },
  { value: 'shift_jis', label: 'Shift_JIS' },
  { value: 'euc-kr', label: 'EUC-KR' },
  { value: 'windows-1252', label: 'Windows-1252' },
  { value: 'iso-8859-1', label: 'ISO-8859-1' },
] as const

/** 乱码特征串：UTF-8 字节被当 Latin-1 / cp1252 读的典型产物 */
const LATIN_MOJIBAKE = /[ÃÂÐÑâ€][\u0080-\u00BF\u2013-\u2122]|Ã¤|Ã¥|Ã©|Ã¨|Ã¼|Ã¶|Ã¤|â€™|â€œ/

/** GBK 字节被当 UTF-8 读的典型产物（这些字几乎只在乱码里成组出现） */
const GBK_MOJIBAKE = /[锛銆鈥鍜浣]/u

/**
 * UTF-8 双字节 / 三字节序列被当 cp1252 逐字节读之后，
 * 会出现「Ã / Â / â」开头的连续高位字符。这里统计这种连续段数量。
 */
function latinMojibakeHits(text: string): number {
  return (text.match(LATIN_MOJIBAKE) ?? []).length
}

/** 返回 GBK 乱码命中数。 */
function gbkMojibakeHits(text: string): number {
  return (text.match(GBK_MOJIBAKE) ?? []).length
}

/* -------------------------------------------------------------------------- */
/* 指标                                                                        */
/* -------------------------------------------------------------------------- */

/** 不可打印字符占比（C0 + C1 + 替换符，不含普通空白） */
export function controlRatioOf(text: string): number {
  if (!text) {
    return 0
  }
  const hits = text.match(/[\u0000-\u0008\u000b\u000c\u000e-\u001f\u007f-\u009f\uFFFD]/g)?.length ?? 0
  return hits / Array.from(text).length
}

/** 中文占比 */
export function cjkRatioOf(text: string): number {
  if (!text) {
    return 0
  }
  const hits = text.match(/[\u4e00-\u9fff]/g)?.length ?? 0
  return hits / Array.from(text).length
}

/** 「可读性」综合分（0–1）：给乱码链诊断比较前后效果用 */
export function readability(text: string): number {
  if (!text) {
    return 0
  }
  const chars = Array.from(text).length
  const control = controlRatioOf(text)
  const cjk = cjkRatioOf(text)
  // 常见标点 / 空白 / 字母数字 —— 正常文本里占比极高
  const normal = (text.match(/[\w\s\u4e00-\u9fff\u3000-\u303f\uff00-\uffef.,;:!?'"()[\]{}/\\@#$%^&*+=<>|~`-]/g)?.length ?? 0) / chars
  const mojibakePenalty = Math.min(0.6, (latinMojibakeHits(text) + gbkMojibakeHits(text)) * 0.15)
  const score = normal * 0.6 + cjk * 0.2 + (1 - control) * 0.2 - mojibakePenalty
  return Math.max(0, Math.min(1, score))
}

/* -------------------------------------------------------------------------- */
/* 单段探测                                                                    */
/* -------------------------------------------------------------------------- */

/**
 * 探测一段**已显示文本**最可能的原始编码。
 *
 * 实现说明：把文本按 UTF-8 编回字节（浏览器里唯一能编的编码），
 * 然后各编码各解一次。UTF-8 往返通常能还原原样，所以「UTF-8 得分」实际衡量的是
 * 「这段文本本身像不像正常文本」；其余编码衡量的是「把它当别编码解会不会更像正常文本」。
 * 两者一起排，就能区分「这就是正常中文」和「这是乱码、该按 GBK 还原」。
 */
export function detectTextEncoding(text: string): DetectResult {
  const candidates: EncodingScore[] = []
  if (!text.trim()) {
    return {
      text,
      candidates: [],
      verdict: { key: 'pages.encodingDetect.verdicts.noContent' },
      confidence: 'low',
      chain: null,
    }
  }

  const bytes = textToBytes(text, 'utf-8').bytes
  const latinHits = latinMojibakeHits(text)
  const gbkHits = gbkMojibakeHits(text)

  for (const candidate of CANDIDATES) {
    const decoded = decodeBytes(bytes, candidate.value)
    const lossy = (decoded.match(/\uFFFD/g)?.length ?? 0) > 0
    const control = controlRatioOf(decoded)
    const cjk = cjkRatioOf(decoded)
    const reasons: DetectReason[] = []

    let score = readability(decoded)

    // UTF-8：用严格解码判定合法性（这一步最可靠）
    if (candidate.value === 'utf-8') {
      if (!lossy) {
        score += 0.15
        reasons.push({ key: 'pages.encodingDetect.reasons.strictUtf8Ok' })
      } else {
        score -= 0.4
        reasons.push({ key: 'pages.encodingDetect.reasons.strictUtf8Failed' })
      }
    } else if (!lossy) {
      // 其他编码基本都能"解成功"，中性略加分
      score += 0.02
    } else {
      score -= 0.25
      reasons.push({ key: 'pages.encodingDetect.reasons.replacementChar' })
    }

    if (control > 0.02) {
      score -= Math.min(0.5, control)
      reasons.push({ key: 'pages.encodingDetect.reasons.controlRatio', params: { percent: (control * 100).toFixed(1) } })
    }
    if (cjk > 0.15) {
      reasons.push({ key: 'pages.encodingDetect.reasons.cjkRatio', params: { percent: (cjk * 100).toFixed(0) } })
    }

    // 乱码特征：Latin 乱码串几乎只在「UTF-8 被当单字节读」时出现
    if ((candidate.value === 'windows-1252' || candidate.value === 'iso-8859-1') && latinHits > 0) {
      score -= Math.min(0.45, latinHits * 0.15)
      reasons.push({ key: 'pages.encodingDetect.reasons.latinMojibake', params: { count: latinHits } })
    }
    if (candidate.value === 'utf-8' && gbkHits > 0) {
      score -= Math.min(0.4, gbkHits * 0.12)
      reasons.push({ key: 'pages.encodingDetect.reasons.gbkMojibake', params: { count: gbkHits } })
    }

    candidates.push({
      encoding: candidate.value,
      label: candidate.label,
      score: Math.max(0, Math.min(1, score)),
      decoded,
      controlRatio: control,
      cjkRatio: cjk,
      lossy,
      reasons,
    })
  }

  candidates.sort((a, b) => b.score - a.score)

  // 乱码链诊断：优先试「当前字符按 A 编回字节 → 按 B 解」能不能更像正常文本
  const chain = detectMojibakeChain(text)

  const top = candidates[0]
  const second = candidates[1]
  const gap = top && second ? top.score - second.score : 1

  let verdict: DetectVerdict
  let confidence: DetectResult['confidence']

  if (chain && chain.afterScore - chain.beforeScore > 0.15) {
    verdict = {
      key: 'pages.encodingDetect.verdicts.mojibake',
      params: { from: chain.fromLabel, to: chain.toLabel },
    }
    confidence = chain.afterScore - chain.beforeScore > 0.3 ? 'high' : 'medium'
  } else if (top && top.lossy === false && top.encoding === 'utf-8') {
    verdict = { key: 'pages.encodingDetect.verdicts.normalUtf8' }
    confidence = gap > 0.08 ? 'high' : 'medium'
  } else if (top) {
    verdict = { key: 'pages.encodingDetect.verdicts.mostLikely', params: { label: top.label } }
    confidence = gap > 0.1 ? 'high' : gap > 0.04 ? 'medium' : 'low'
  } else {
    verdict = { key: 'pages.encodingDetect.verdicts.unknown' }
    confidence = 'low'
  }

  return { text, candidates, verdict, confidence, chain }
}

/* -------------------------------------------------------------------------- */
/* 乱码链诊断                                                                  */
/* -------------------------------------------------------------------------- */

/** 尝试的「错误路径」组合：把文本按 A 编回字节、再按 B 解 */
const CHAIN_PAIRS: Array<[from: string, to: string, fromLabel: string, toLabel: string]> = [
  ['gbk', 'utf-8', 'GBK', 'UTF-8'],
  ['big5', 'utf-8', 'Big5', 'UTF-8'],
  ['windows-1252', 'utf-8', 'Windows-1252', 'UTF-8'],
  ['iso-8859-1', 'utf-8', 'ISO-8859-1', 'UTF-8'],
  ['utf-8', 'gbk', 'UTF-8', 'GBK'],
  ['utf-8', 'big5', 'UTF-8', 'Big5'],
  ['shift_jis', 'utf-8', 'Shift_JIS', 'UTF-8'],
]

/**
 * 找出「这段文本原本是什么」的还原链。
 * 只有当还原结果**明显更可读**时才返回，避免给正常文本硬编出一个"修复建议"。
 */
export function detectMojibakeChain(text: string): MojibakeChain | null {
  if (!text.trim()) {
    return null
  }
  const beforeScore = readability(text)
  let best: MojibakeChain | null = null

  for (const [from, to, fromLabel, toLabel] of CHAIN_PAIRS) {
    let bytes: Uint8Array
    try {
      const encoded = textToBytes(text, from)
      // GBK 没有编码器时 textToBytes 会退回 UTF-8，这一步会如实返回 lossless=false
      if (!encoded.lossless) {
        continue
      }
      bytes = encoded.bytes
    } catch {
      continue
    }

    const fixed = decodeBytes(bytes, to)
    if (!fixed || fixed === text || (fixed.match(/\uFFFD/g)?.length ?? 0) > 0) {
      continue
    }
    const afterScore = readability(fixed)
    if (afterScore - beforeScore < 0.12) {
      continue
    }
    if (!best || afterScore - beforeScore > best.afterScore - best.beforeScore) {
      best = { from, to, fromLabel, toLabel, fixed, beforeScore, afterScore }
    }
  }

  return best
}

/* -------------------------------------------------------------------------- */
/* 批量                                                                        */
/* -------------------------------------------------------------------------- */

/** 批量探测的分隔约定：空行分段，或每行一段（由页面选择） */
export function splitBatch(text: string, separator: 'blank' | 'line' | 'comma'): string[] {
  const normalize = text.replace(/\r\n?/g, '\n')
  if (!normalize.trim()) {
    return []
  }
  if (separator === 'line') {
    return normalize.split('\n').filter((line) => line.trim().length > 0)
  }
  if (separator === 'comma') {
    return normalize
      .split(/[,\n]/)
      .map((item) => item.trim())
      .filter((item) => item.length > 0)
  }
  return normalize
    .split(/\n\s*\n/)
    .map((block) => block.trim())
    .filter((block) => block.length > 0)
}

/** 批量探测结果汇总 */
export interface BatchSummary {
  total: number
  /** 各编码命中的条数（按条数降序） */
  byEncoding: Array<{ label: string; encoding: string; count: number }>
  /** 疑似乱码的条数 */
  suspicious: number
}

/** 返回摘要批量。 */
export function summarizeBatch(results: DetectResult[]): BatchSummary {
  const counter = new Map<string, { label: string; count: number }>()
  let suspicious = 0
  for (const result of results) {
    const top = result.candidates[0]
    if (top) {
      const prev = counter.get(top.encoding)
      counter.set(top.encoding, { label: top.label, count: (prev?.count ?? 0) + 1 })
    }
    if (result.chain && result.chain.afterScore - result.chain.beforeScore > 0.15) {
      suspicious++
    }
  }
  return {
    total: results.length,
    byEncoding: [...counter.entries()]
      .map(([encoding, info]) => ({ encoding, label: info.label, count: info.count }))
      .sort((a, b) => b.count - a.count),
    suspicious,
  }
}

/* -------------------------------------------------------------------------- */
/* 示例                                                                        */
/* -------------------------------------------------------------------------- */

export const DEMO_BATCH = `正常中文：源动力开发者工具箱

浣犲ソ锛屼笘鐣岋紒杩欐槸涓€娈典腑鏂囥€�

ä½ å¥½ï¼Œä¸–ç•Œï¼�è¿™æ˜¯ä¸€æ®µä¸æ–‡ã€‚

English and numbers: Hello 2026 / 12.5%

こんにちは、世界。これは日本語のテキストです。`
