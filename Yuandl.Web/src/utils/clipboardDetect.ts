/**
 * 剪贴板内容识别 —— **纯逻辑**，不读剪贴板、不碰路由。
 * ----------------------------------------------------------------------------
 * 输入一段文本，输出「它可能是什么」的候选列表（`ClipboardHit`），由页面决定怎么展示与跳转。
 *
 * ## 为什么返回**多个**候选而不是一个
 *
 * 剪贴板里的东西天然歧义：`deadbeef` 既是 Hex 又是短哈希，`1234567890` 既是时间戳
 * 也可能是普通数字，`aGVsbG8=` 既是 Base64 又像普通单词。硬判一个必然错，
 * 所以按 `score` 从高到低全列出来，让用户点 —— 一次粘贴看到「JSON / Base64」两个卡片，
 * 比猜错后重来快得多。
 *
 * ## 分数怎么定
 *
 * 只看**格式特异性**：结构越强分越高（UUID 80、JWT 85、URL 70、SQL 55）。
 * 分数不参与业务判断，仅用于排序与「低于阈值的过于牵强的命中」过滤（阈值 40）。
 */

/** 识别出的类型。 */
export type ClipboardKind =
  | 'jwt'
  | 'json'
  | 'xml'
  | 'sql'
  | 'url'
  | 'base64'
  | 'hex'
  | 'hash'
  | 'timestamp'
  | 'uuid'
  | 'color'
  | 'email'
  | 'ip'

/** 一条命中。 */
export interface ClipboardHit {
  /** 类型 */
  kind: ClipboardKind
  /** 特异性分数 0 ~ 100（越大越确定） */
  score: number
  /**
   * 带去目标工具的载荷。
   *
   * 一般是**原文**（用户想接着处理的就是剪贴板里那一坨），
   * 只有 timestamp / color 这类需要规范化的才换成算出来的值。
   */
  payload: string
  /**
   * 展示用的键值对。
   *
   * 🔴 `label` 是技术词（`alg` / `exp` / `host` / `keys`），不进词条；
   *    值里出现的日期一律 ISO 字符串，避免跟着界面语言变形。
   */
  details: { label: string; value: string }[]
  /** 目标工具路由（没有对应工具时为空） */
  route?: string
}

/** 低于这个分数的候选太牵强，直接丢掉。 */
const MIN_SCORE = 40

/** 识别文本，返回按分数降序的候选列表（同类型只留最高分）。 */
export function detectClipboard(text: string): ClipboardHit[] {
  const trimmed = text.trim()
  if (trimmed.length === 0) {
    return []
  }

  // 单行识别器（按特异性从高到低排列，顺序只影响同分时的稳定排序）
  const singleLine: Array<(value: string) => ClipboardHit | null> = [
    detectJwt,
    detectUuid,
    detectColor,
    detectUrl,
    detectTimestamp,
    detectJson,
    detectXml,
    detectSql,
    detectEmail,
    detectBase64,
    detectHash,
    detectHex,
    detectIp,
  ]

  const hits: ClipboardHit[] = []
  for (const detector of singleLine) {
    const hit = detector(trimmed)
    if (hit && hit.score >= MIN_SCORE) {
      hits.push(hit)
    }
  }

  // 多行内容里 JSON / SQL 常常带缩进与换行，单行检测会漏 —— 再跑一轮「整体」检测
  if (trimmed.includes('\n')) {
    for (const detector of [detectJson, detectSql, detectJwt]) {
      const hit = detector(trimmed)
      if (hit && hit.score >= MIN_SCORE && !hits.some((item) => item.kind === hit.kind)) {
        hits.push(hit)
      }
    }
  }

  return hits.sort((left, right) => right.score - left.score)
}

/** base64url / base64 → UTF-8 文本；解不出合法文本时返回 `null`。 */
function decodeBase64Text(part: string): string | null {
  try {
    const standard = part.replace(/-/g, '+').replace(/_/g, '/')
    const padded = standard + '='.repeat((4 - (standard.length % 4)) % 4)
    const binary = atob(padded)
    const bytes = new Uint8Array(binary.length)
    for (let index = 0; index < binary.length; index += 1) {
      bytes[index] = binary.charCodeAt(index)
    }
    // fatal：不是合法 UTF-8 就抛，交给调用方判为「二进制 base64」
    return new TextDecoder('utf-8', { fatal: true }).decode(bytes)
  } catch {
    return null
  }
}

/** 统计 JSON 里的键总数（数组按下标不算键）。 */
function countKeys(value: unknown, depth = 0): number {
  if (depth > 8 || value === null || typeof value !== 'object') {
    return 0
  }
  if (Array.isArray(value)) {
    return value.reduce<number>((sum, item) => sum + countKeys(item, depth + 1), 0)
  }
  const record = value as Record<string, unknown>
  return Object.keys(record).reduce(
    (sum, key) => sum + 1 + countKeys(record[key], depth + 1),
    0,
  )
}

/** 识别 JWT（三段 base64url，首段解出 `{"alg":...}`）。 */
function detectJwt(text: string): ClipboardHit | null {
  const match = /^([A-Za-z0-9_-]+)\.([A-Za-z0-9_-]+)\.([A-Za-z0-9_-]*)$/.exec(text)
  if (!match) {
    return null
  }

  const headerText = decodeBase64Text(match[1]!)
  if (!headerText || !headerText.includes('{')) {
    return null
  }

  let header: Record<string, unknown>
  try {
    header = JSON.parse(headerText) as Record<string, unknown>
  } catch {
    return null
  }
  if (typeof header.alg !== 'string') {
    return null
  }

  const details: { label: string; value: string }[] = [
    { label: 'alg', value: header.alg },
  ]
  if (typeof header.typ === 'string') {
    details.push({ label: 'typ', value: header.typ })
  }

  const payloadText = decodeBase64Text(match[2]!)
  if (payloadText) {
    try {
      const payload = JSON.parse(payloadText) as Record<string, unknown>
      if (typeof payload.sub === 'string') {
        details.push({ label: 'sub', value: payload.sub })
      }
      if (typeof payload.exp === 'number') {
        details.push({ label: 'exp', value: new Date(payload.exp * 1000).toISOString() })
      }
      if (typeof payload.iat === 'number') {
        details.push({ label: 'iat', value: new Date(payload.iat * 1000).toISOString() })
      }
      // 签名段为空 = alg: none，值得单独标出来（这类令牌没有签名保护）
      if (match[3]!.length === 0) {
        details.push({ label: 'signature', value: 'none' })
      }
    } catch {
      // payload 不是 JSON：仍然算 JWT（只丢附加信息）
    }
  }

  return { kind: 'jwt', score: 85, payload: text, details, route: '/encoding/jwt' }
}

/** 识别 UUID（8-4-4-4-12 十六进制）。 */
function detectUuid(text: string): ClipboardHit | null {
  const match = /^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$/.exec(
    text,
  )
  if (!match) {
    return null
  }
  const version = text[14]!
  return {
    kind: 'uuid',
    score: 80,
    payload: text,
    details: [{ label: 'version', value: version }],
    route: '/utility/uuid',
  }
}

/** 识别颜色（Hex / rgb() / hsl()）。 */
function detectColor(text: string): ClipboardHit | null {
  const hex = /^#(?:[0-9a-fA-F]{3,4}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$/.test(text)
  const rgb = /^rgba?\(\s*[\d.]+\s*[, ]\s*[\d.]+\s*[, ]\s*[\d.]+\s*(?:[,/]\s*[\d.]+%?\s*)?\)$/i.test(
    text,
  )
  const hsl = /^hsla?\(\s*[\d.]+\s*[, ]\s*[\d.]+%\s*[, ]\s*[\d.]+%\s*(?:[,/]\s*[\d.]+%?\s*)?\)$/i.test(
    text,
  )
  if (!hex && !rgb && !hsl) {
    return null
  }
  const format = hex ? 'hex' : rgb ? 'rgb' : 'hsl'
  return {
    kind: 'color',
    score: 75,
    payload: text,
    details: [{ label: 'format', value: format }],
    route: '/debugging/color',
  }
}

/** 识别 URL（带协议，或 `www.` 开头）。 */
function detectUrl(text: string): ClipboardHit | null {
  const candidate = /^www\./i.test(text) ? `https://${text}` : text
  if (!/^https?:\/\//i.test(candidate) || /\s/.test(candidate)) {
    return null
  }
  try {
    const url = new URL(candidate)
    const details: { label: string; value: string }[] = [
      { label: 'protocol', value: url.protocol.replace(':', '') },
      { label: 'host', value: url.host },
    ]
    if (url.pathname.length > 1) {
      details.push({ label: 'path', value: url.pathname })
    }
    const params = [...url.searchParams.keys()]
    if (params.length > 0) {
      details.push({ label: 'params', value: `${params.length} (${params.slice(0, 4).join(', ')})` })
    }
    return { kind: 'url', score: 70, payload: text, details, route: '/utility/url-parser' }
  } catch {
    return null
  }
}

/** 识别时间戳（10 位秒 / 13 位毫秒，且落在 2000 ~ 2100 年）。 */
function detectTimestamp(text: string): ClipboardHit | null {
  if (!/^\d{10}$|^\d{13}$/.test(text)) {
    return null
  }
  const milliseconds = text.length === 10 ? Number(text) * 1000 : Number(text)
  const date = new Date(milliseconds)
  const year = date.getUTCFullYear()
  if (Number.isNaN(date.getTime()) || year < 2000 || year > 2100) {
    return null
  }
  const iso = date.toISOString()
  return {
    kind: 'timestamp',
    score: 65,
    payload: text,
    details: [
      { label: 'unit', value: text.length === 10 ? 'seconds' : 'milliseconds' },
      { label: 'UTC', value: `${iso.slice(0, 10)} ${iso.slice(11, 19)}` },
    ],
    route: '/utility/timestamp',
  }
}

/** 识别 JSON（顶层是对象或数组）。 */
function detectJson(text: string): ClipboardHit | null {
  const first = text.trimStart()[0]
  if (first !== '{' && first !== '[') {
    return null
  }
  try {
    const value = JSON.parse(text) as unknown
    if (value === null || typeof value !== 'object') {
      return null
    }
    const details: { label: string; value: string }[] = [
      { label: 'root', value: Array.isArray(value) ? 'array' : 'object' },
    ]
    details.push({
      label: 'items',
      value: Array.isArray(value) ? String(value.length) : String(countKeys(value)),
    })
    return { kind: 'json', score: 78, payload: text, details, route: '/dataformat/json' }
  } catch {
    return null
  }
}

/** 识别 XML / HTML（首个非声明标签 + 存在闭合标签或自闭合）。 */
function detectXml(text: string): ClipboardHit | null {
  const rootMatch = /^(?:<\?xml[^>]*\?>\s*)?<([A-Za-z_][\w.:-]*)/.exec(text)
  if (!rootMatch) {
    return null
  }
  const root = rootMatch[1]!
  const closed = new RegExp(`</${root}\\s*>`, 'i').test(text) || /\/>\s*$/.test(text)
  if (!closed) {
    return null
  }
  const isHtml = /<html[\s>]|<!doctype html/i.test(text)
  return {
    kind: 'xml',
    score: 60,
    payload: text,
    details: [
      { label: 'root', value: root },
      { label: 'dialect', value: isHtml ? 'html' : 'xml' },
    ],
    route: '/dataformat/xml',
  }
}

/** 识别 SQL（以语句关键字开头，且出现子句关键字）。 */
function detectSql(text: string): ClipboardHit | null {
  if (!/^\s*(?:select|insert|update|delete|create|alter|drop|with|merge|truncate)\b/i.test(text)) {
    return null
  }
  if (!/\b(from|into|table|values|set|where|join|group\s+by|order\s+by)\b/i.test(text)) {
    return null
  }
  const statement = /^\s*([a-z]+)/i.exec(text)?.[1]?.toUpperCase() ?? 'SQL'
  const tables = new Set<string>()
  const tablePattern = /\b(?:from|join|into|update|table)\s+([A-Za-z_][\w.]*)/gi
  let match = tablePattern.exec(text)
  while (match) {
    tables.add(match[1]!)
    match = tablePattern.exec(text)
  }
  const details: { label: string; value: string }[] = [
    { label: 'statement', value: statement },
    { label: 'lines', value: String(text.split(/\r?\n/).length) },
  ]
  if (tables.size > 0) {
    details.push({ label: 'tables', value: [...tables].slice(0, 5).join(', ') })
  }
  return { kind: 'sql', score: 55, payload: text, details, route: '/dataformat/sql' }
}

/** 识别邮箱地址。 */
function detectEmail(text: string): ClipboardHit | null {
  const match = /^[^\s@]+@[^\s@]+\.[A-Za-z]{2,}$/.exec(text)
  if (!match) {
    return null
  }
  const [, domain] = text.split('@')
  return {
    kind: 'email',
    score: 60,
    payload: text,
    details: [{ label: 'domain', value: domain ?? '' }],
  }
}

/** 识别 Base64（能解出可读文本时分数更高）。 */
function detectBase64(text: string): ClipboardHit | null {
  const compact = text.replace(/\s+/g, '')
  if (compact.length < 8 || !/^[A-Za-z0-9+/]+={0,2}$/.test(compact)) {
    return null
  }
  if (compact.length % 4 !== 0) {
    return null
  }

  const decoded = decodeBase64Text(compact)
  if (!decoded) {
    // 能落到这里说明是合法 base64、但内容是二进制 —— 依然有用（比如图片片段）
    return {
      kind: 'base64',
      score: 45,
      payload: text,
      details: [{ label: 'length', value: String(compact.length) }],
      route: '/encoding/base64',
    }
  }

  // 可读率过低时不当 Base64 处理：`deadbeef` 之类解出来全是控制字符
  const printable = [...decoded].filter((char) => {
    const code = char.codePointAt(0) ?? 0
    return code === 9 || code === 10 || code === 13 || (code >= 32 && code !== 127)
  }).length
  const ratio = decoded.length === 0 ? 1 : printable / decoded.length
  if (ratio < 0.9) {
    return {
      kind: 'base64',
      score: 45,
      payload: text,
      details: [{ label: 'length', value: String(compact.length) }],
      route: '/encoding/base64',
    }
  }

  return {
    kind: 'base64',
    score: 62,
    payload: text,
    details: [
      { label: 'decoded', value: `${decoded.length} chars` },
      { label: 'preview', value: decoded.slice(0, 48).replace(/\s+/g, ' ') },
    ],
    route: '/encoding/base64',
  }
}

/** 识别哈希（MD5 / SHA1 / SHA256 / SHA512 的十六进制长度）。 */
function detectHash(text: string): ClipboardHit | null {
  const compact = text.replace(/\s+/g, '').toLowerCase()
  const lengths: Record<number, string> = {
    32: 'md5',
    40: 'sha1',
    64: 'sha256',
    128: 'sha512',
  }
  const algorithm = lengths[compact.length]
  if (!algorithm || !/^[0-9a-f]+$/.test(compact)) {
    return null
  }
  return {
    kind: 'hash',
    score: 60,
    payload: text,
    details: [
      { label: 'algorithm', value: algorithm },
      { label: 'length', value: String(compact.length) },
    ],
  }
}

/** 识别 Hex 字节串（可带 `0x` 前缀、空格或冒号分隔）。 */
function detectHex(text: string): ClipboardHit | null {
  const compact = text.replace(/0x/gi, '').replace(/[\s:,-]/g, '')
  if (compact.length < 8 || compact.length % 2 !== 0 || !/^[0-9a-fA-F]+$/.test(compact)) {
    return null
  }
  const bytes = compact.length / 2
  // 只取前 16 字节做预览，够看出是什么内容（文本 / 魔数）即可
  const preview = compact
    .slice(0, 32)
    .match(/.{1,2}/g)!
    .map((pair) => {
      const code = Number.parseInt(pair, 16)
      return code >= 32 && code !== 127 ? String.fromCharCode(code) : '.'
    })
    .join('')
  return {
    kind: 'hex',
    score: 50,
    payload: text,
    details: [
      { label: 'bytes', value: String(bytes) },
      { label: 'ascii', value: preview },
    ],
    route: '/converters/number-base',
  }
}

/** 识别 IPv4 地址。 */
function detectIp(text: string): ClipboardHit | null {
  const match = /^(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})$/.exec(text)
  if (!match) {
    return null
  }
  const octets = match.slice(1).map((part) => Number(part))
  if (octets.some((value) => value > 255)) {
    return null
  }
  const isPrivate =
    octets[0] === 10 ||
    (octets[0] === 172 && octets[1]! >= 16 && octets[1]! <= 31) ||
    (octets[0] === 192 && octets[1] === 168) ||
    octets[0] === 127
  return {
    kind: 'ip',
    score: 48,
    payload: text,
    details: [{ label: 'scope', value: isPrivate ? 'private' : 'public' }],
  }
}
