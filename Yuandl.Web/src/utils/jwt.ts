/**
 * JWT 校验 / 生成
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `ViewModels/Pages/Encoding/JwtCheckPageViewModel.cs`（417 行）。
 * 旧版依赖 `System.IdentityModel.Tokens.Jwt`（读令牌 + 验签）+ `Newtonsoft.Json`（格式化输出）。
 *
 * ## 没有搬 C#：WebCrypto 就是标准 HMAC
 *
 * 验签与签发都是 **HMAC-SHA256/384/512**，浏览器原生 `crypto.subtle` 完全覆盖，
 * 且结果与 .NET 的 `HMACSHA256` **逐字节相同** —— 零依赖。
 *
 * ## 三个必须照搬的 .NET 行为（都由参考预言机实测得到）
 *
 * 1. **密钥长度下限**：IdentityModel 对 HMAC 强制"密钥不小于算法输出长度"
 *    （HS256≥32B / HS384≥48B / HS512≥64B，违反抛 `IDX10720`）。
 *    WebCrypto 不做这个检查，所以必须**自己补上**，否则判定的有效性会与旧版相反。
 *    ⚠️ 连带一个**旧版既成事实**：VM 的默认密钥 `your-256-bit-secret` 只有 **19 字节**，
 *    达不到 HS256 的 32 字节下限 → 旧版「校验」按钮**恒报"签名无效"**、「创建Token」必抛异常。
 *    本实现保留这条长度规则（安全默认），但把原文案换成了明确的"密钥长度不足"提示。
 * 2. **缺失 `exp` 即判无效**：`ValidateLifetime = true` 时 .NET 要求必须有过期时间，
 *    没有就抛 `SecurityTokenNoExpirationException`（不是"放行"）。
 * 3. **密钥按 ASCII 编码**：`Encoding.ASCII.GetBytes` 会把非 ASCII 字符统统换成 `?`（0x3F）。
 *
 * ## 有意不照搬的两处
 *
 * - 🔴 **`exp`/`nbf` 超过 2^31-1（2038-01-19）的令牌**：旧版的 `JwtPayload.Exp` 是 `int?`，
 *   超出 int 范围会被**静默丢弃**，于是 `ValidateLifetime` 误报"缺少过期时间" → 判无效。
 *   实测：`exp = 4102444800`（2100 年）→ 旧版判无效；`exp = 1000000000` → 正确判为已过期。
 *   本实现**按真实的 exp 判定**（远期令牌有效）。属于修正旧版缺陷。
 * - **嵌套声明的显示**：旧版把负载里的嵌套对象/数组渲染成**空数组**
 *   （`{"user":{"id":7,"roles":["a","b"]}}` → `{"user":{"id":[],"roles":[[],[]]}}`），
 *   明显是缺陷。本实现按原样显示。见 README §6.20。
 *
 * ## Newtonsoft 的 JSON 输出风格（`Header` / `Payload` 显示框）
 *
 * 实测（预言机基准）：2 空格缩进、**`\r\n` 换行**、`": "` 分隔、非 ASCII 原样输出（不转 `\uXXXX`）；
 * 数字方面 Newtonsoft 把"整数样式的值"当 `long` 输出、其余按 .NET double 的往返最短表示，
 * 于是 **`1e-5` 会写成 `1E-05`**（两位指数、大写 E），而 JS `String()` 给的是 `0.00001`。
 * 这些都在 `formatNewtonsoftJson` 里对齐了。
 */

/* -------------------------------------------------------------------------- */
/* 算法清单（照抄旧 VM 构造函数的 `Signalgs`，含实测所需密钥长度）              */
/* -------------------------------------------------------------------------- */

export interface JwtAlgorithm {
  readonly id: string
  /** 旧版 `GetRequiredKeyLength` 的返回值（注意旧版把 2048 当"字节"，此处照抄） */
  readonly requiredKeyLength: number
  /** 只有这三种能用对称密钥工作 —— 其余 19 种在旧版里选中即抛异常 */
  readonly hmac: boolean
}

export const JWT_ALGORITHMS: readonly JwtAlgorithm[] = [
  { id: 'A128KW', requiredKeyLength: 16, hmac: false },
  { id: 'A256KW', requiredKeyLength: 32, hmac: false },
  { id: 'RSA1_5', requiredKeyLength: 2048, hmac: false },
  { id: 'RSA-OAEP', requiredKeyLength: 2048, hmac: false },
  { id: 'SHA256', requiredKeyLength: 32, hmac: false },
  { id: 'SHA384', requiredKeyLength: 48, hmac: false },
  { id: 'SHA512', requiredKeyLength: 64, hmac: false },
  { id: 'ES256', requiredKeyLength: 32, hmac: false },
  { id: 'ES384', requiredKeyLength: 48, hmac: false },
  { id: 'ES512', requiredKeyLength: 66, hmac: false },
  { id: 'HS256', requiredKeyLength: 32, hmac: true },
  { id: 'HS384', requiredKeyLength: 48, hmac: true },
  { id: 'HS512', requiredKeyLength: 64, hmac: true },
  { id: 'RS256', requiredKeyLength: 2048, hmac: false },
  { id: 'RS384', requiredKeyLength: 2048, hmac: false },
  { id: 'RS512', requiredKeyLength: 2048, hmac: false },
  { id: 'PS256', requiredKeyLength: 2048, hmac: false },
  { id: 'PS384', requiredKeyLength: 2048, hmac: false },
  { id: 'PS512', requiredKeyLength: 2048, hmac: false },
  { id: 'A128CBC-HS256', requiredKeyLength: 32, hmac: false },
  { id: 'A192CBC-HS384', requiredKeyLength: 48, hmac: false },
  { id: 'A256CBC-HS512', requiredKeyLength: 64, hmac: false },
]

/** 旧版 `GetRequiredKeyLength(algorithm)`（未知算法返回 32） */
export function requiredKeyLength(algorithm: string): number {
  return JWT_ALGORITHMS.find((item) => item.id === algorithm)?.requiredKeyLength ?? 32
}

const HMAC_HASH: Record<string, 'SHA-256' | 'SHA-384' | 'SHA-512'> = {
  HS256: 'SHA-256',
  HS384: 'SHA-384',
  HS512: 'SHA-512',
}

/* -------------------------------------------------------------------------- */
/* base64url                                                                   */
/* -------------------------------------------------------------------------- */

const textEncoder = new TextEncoder()
const textDecoder = new TextDecoder('utf-8')

function bytesToBase64Url(bytes: Uint8Array): string {
  let binary = ''
  const chunk = 0x8000
  for (let offset = 0; offset < bytes.length; offset += chunk) {
    binary += String.fromCharCode(...bytes.subarray(offset, offset + chunk))
  }
  return btoa(binary).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '')
}

function base64UrlToBytes(value: string): Uint8Array {
  const padded = value.replace(/-/g, '+').replace(/_/g, '/')
  const binary = atob(padded.padEnd(Math.ceil(padded.length / 4) * 4, '='))
  const bytes = new Uint8Array(binary.length)
  for (let i = 0; i < binary.length; i += 1) {
    bytes[i] = binary.charCodeAt(i)
  }
  return bytes
}

function base64UrlDecodeText(value: string): string {
  return textDecoder.decode(base64UrlToBytes(value))
}

/** 复刻 `Encoding.ASCII.GetBytes`：非 ASCII 一律变 `?` */
function asciiBytes(value: string): Uint8Array {
  const bytes = new Uint8Array(value.length)
  for (let i = 0; i < value.length; i += 1) {
    const code = value.charCodeAt(i)
    bytes[i] = code < 128 ? code : 0x3f
  }
  return bytes
}

/* -------------------------------------------------------------------------- */
/* Newtonsoft 风格的 JSON 输出                                                 */
/* -------------------------------------------------------------------------- */

const NEWLINE = '\r\n'

/**
 * 数字格式对齐 .NET：整数走 `long` 直出，其余按 double 的往返最短表示。
 * 关键差异：**指数 `< 1e-4` 时 .NET 用科学计数法且指数补足两位**（`1E-05`），JS 不会。
 */
function formatNewtonsoftNumber(value: number): string {
  if (!Number.isFinite(value)) {
    return 'null'
  }
  if (value === 0) {
    return '0'
  }
  if (Math.abs(value) < 1e-4) {
    const text = value.toExponential()
    const match = /^(-?[\d.]+)e([+-])(\d+)$/.exec(text)
    if (match) {
      return `${match[1]}E${match[2]}${match[3].padStart(2, '0')}`
    }
    return text.toUpperCase()
  }
  // JS 只会在 |v| >= 1e21 时用 e 记法，此时指数总不少于两位
  return String(value).replace('e', 'E')
}

/** 序列化成 Newtonsoft `Formatting.Indented` 的样子 */
export function formatNewtonsoftJson(value: unknown, depth = 0): string {
  const pad = '  '.repeat(depth)
  const padInner = '  '.repeat(depth + 1)

  if (value === null) {
    return 'null'
  }
  if (Array.isArray(value)) {
    if (value.length === 0) {
      return '[]'
    }
    const items = value.map((item) => `${padInner}${formatNewtonsoftJson(item, depth + 1)}`)
    return `[${NEWLINE}${items.join(`,${NEWLINE}`)}${NEWLINE}${pad}]`
  }
  if (typeof value === 'object') {
    const entries = Object.entries(value as Record<string, unknown>)
    if (entries.length === 0) {
      return '{}'
    }
    const items = entries.map(
      ([key, item]) => `${padInner}${JSON.stringify(key)}: ${formatNewtonsoftJson(item, depth + 1)}`,
    )
    return `{${NEWLINE}${items.join(`,${NEWLINE}`)}${NEWLINE}${pad}}`
  }
  if (typeof value === 'string') {
    return JSON.stringify(value)
  }
  if (typeof value === 'number') {
    return formatNewtonsoftNumber(value)
  }
  return String(value)
}

/* -------------------------------------------------------------------------- */
/* 解析                                                                        */
/* -------------------------------------------------------------------------- */

export interface JwtParseResult {
  readonly ok: boolean
  /** 头部（Newtonsoft 风格缩进 JSON）；解析失败时为空串 */
  readonly header: string
  readonly payload: string
  readonly typ: string
  readonly alg: string
  readonly rawHeader: string
  readonly rawPayload: string
  readonly rawSignature: string
  /** 解析出的原始对象，供验签用 */
  readonly headerObject: Record<string, unknown> | null
  readonly payloadObject: Record<string, unknown> | null
  readonly error: string
}

const EMPTY_PARSE: JwtParseResult = {
  ok: false,
  header: '',
  payload: '',
  typ: '',
  alg: '',
  rawHeader: '',
  rawPayload: '',
  rawSignature: '',
  headerObject: null,
  payloadObject: null,
  error: '',
}

export function parseJwt(token: string): JwtParseResult {
  if (!token) {
    return { ...EMPTY_PARSE, error: '令牌为空' }
  }

  const parts = token.split('.')
  if (parts.length !== 3) {
    return { ...EMPTY_PARSE, error: `令牌应为 3 段（header.payload.signature），当前为 ${parts.length} 段` }
  }

  const [rawHeader, rawPayload, rawSignature] = parts

  let headerObject: Record<string, unknown>
  let payloadObject: Record<string, unknown>
  try {
    headerObject = JSON.parse(base64UrlDecodeText(rawHeader))
    payloadObject = JSON.parse(base64UrlDecodeText(rawPayload))
  } catch (cause: unknown) {
    return {
      ...EMPTY_PARSE,
      error: `无法解码令牌内容：${cause instanceof Error ? cause.message : String(cause)}`,
    }
  }

  return {
    ok: true,
    header: formatNewtonsoftJson(headerObject),
    payload: formatNewtonsoftJson(payloadObject),
    typ: typeof headerObject.typ === 'string' ? headerObject.typ : '',
    alg: typeof headerObject.alg === 'string' ? headerObject.alg : '',
    rawHeader,
    rawPayload,
    rawSignature,
    headerObject,
    payloadObject,
    error: '',
  }
}

/* -------------------------------------------------------------------------- */
/* 验签                                                                        */
/* -------------------------------------------------------------------------- */

export interface JwtVerifyResult {
  readonly valid: boolean
  /** 无效原因（旧版把这个信息吞掉了，只给一句"签名无效"） */
  readonly reason: string
}

/**
 * 校验令牌 —— 对齐旧版 `ValidateToken`：
 * 不校验 iss/aud，校验**签名**与**有效期**（`nbf` / `exp`）。
 */
export async function verifyJwt(token: string, secretKey: string): Promise<JwtVerifyResult> {
  const parsed = parseJwt(token)
  if (!parsed.ok) {
    return { valid: false, reason: parsed.error }
  }

  const alg = parsed.alg
  const hash = HMAC_HASH[alg]
  if (!hash) {
    return { valid: false, reason: `不支持的签名算法 ${alg || '(空)'}（本页只支持 HS256 / HS384 / HS512）` }
  }

  // IdentityModel 的密钥长度下限（WebCrypto 不做这个检查）
  const keyBytes = asciiBytes(secretKey)
  const needed = requiredKeyLength(alg)
  if (keyBytes.length < needed) {
    return { valid: false, reason: `密钥长度不足：${alg} 需要至少 ${needed} 字节，当前 ${keyBytes.length} 字节` }
  }

  if (!parsed.rawSignature) {
    return { valid: false, reason: '令牌没有签名段' }
  }

  try {
    const key = await crypto.subtle.importKey('raw', keyBytes as BufferSource, { name: 'HMAC', hash }, false, [
      'verify',
    ])
    const signingInput = `${parsed.rawHeader}.${parsed.rawPayload}`
    const signature = base64UrlToBytes(parsed.rawSignature)
    const valid = await crypto.subtle.verify(
      'HMAC',
      key,
      signature as BufferSource,
      textEncoder.encode(signingInput),
    )
    if (!valid) {
      return { valid: false, reason: '签名不匹配' }
    }
  } catch (cause: unknown) {
    return { valid: false, reason: `验签失败：${cause instanceof Error ? cause.message : String(cause)}` }
  }

  // 有效期（旧版 ValidateLifetime = true）
  const nowSeconds = Math.floor(Date.now() / 1000)
  const payload = parsed.payloadObject ?? {}
  const exp = payload.exp
  const nbf = payload.nbf

  if (typeof exp !== 'number') {
    return { valid: false, reason: '缺少过期时间声明（exp）' }
  }
  if (nowSeconds > exp) {
    return { valid: false, reason: `令牌已过期（exp = ${exp}）` }
  }
  if (typeof nbf === 'number' && nowSeconds < nbf) {
    return { valid: false, reason: `令牌尚未生效（nbf = ${nbf}）` }
  }

  return { valid: true, reason: '' }
}

/* -------------------------------------------------------------------------- */
/* 生成                                                                        */
/* -------------------------------------------------------------------------- */

export interface JwtCreateResult {
  readonly ok: boolean
  readonly token: string
  readonly error: string
}

/** 旧版 `SecurityTokenDescriptor.Expires = DateTime.UtcNow.AddHours(1)` */
const EXPIRES_IN_SECONDS = 3600

/**
 * 把负载里的值转成"声明字符串"——复刻 `ToObject<Dictionary<string, string>>`。
 * 实测：数字 `42` → `"42"`、布尔 `true` → `"true"`（原样字面量）、`null` → `""`、
 * 对象/数组 → 紧凑 JSON 文本。
 */
function toClaimString(value: unknown): string {
  if (value === null) {
    return ''
  }
  if (typeof value === 'string') {
    return value
  }
  if (typeof value === 'number') {
    return String(value)
  }
  if (typeof value === 'boolean') {
    return String(value)
  }
  return JSON.stringify(value)
}

/**
 * 生成令牌 —— 对齐旧版 `GenerateToken`：
 * 负载里的声明原样搬过来（值转字符串），`nbf` / `exp` / `iat` **由描述符覆盖**
 * （`exp = now + 3600`、`nbf = iat = now`），已有则原位替换、没有则按 `nbf, exp, iat` 追加。
 */
export async function createJwt(
  payloadJson: string,
  secretKey: string,
  algorithm: string,
): Promise<JwtCreateResult> {
  const hash = HMAC_HASH[algorithm]
  if (!hash) {
    return {
      ok: false,
      token: '',
      error: `当前算法 ${algorithm} 需要非对称密钥，本页只支持对称密钥（HS256 / HS384 / HS512）`,
    }
  }

  const needed = requiredKeyLength(algorithm)
  if (secretKey.length < needed) {
    return { ok: false, token: '', error: `当前算法 ${algorithm} 需要至少 ${needed} 位的密钥` }
  }

  let source: Record<string, unknown>
  try {
    const parsed: unknown = JSON.parse(payloadJson)
    if (parsed === null || typeof parsed !== 'object' || Array.isArray(parsed)) {
      return { ok: false, token: '', error: '负载必须是一个 JSON 对象' }
    }
    source = parsed as Record<string, unknown>
  } catch (cause: unknown) {
    return { ok: false, token: '', error: `负载不是合法 JSON：${cause instanceof Error ? cause.message : String(cause)}` }
  }

  const nowSeconds = Math.floor(Date.now() / 1000)
  const claims: [string, unknown][] = Object.entries(source).map(([key, value]) => [key, toClaimString(value)])

  // nbf / exp / iat 由描述符覆盖：已有的原位替换，缺的按 nbf, exp, iat 追加
  const replace: Record<string, number> = { nbf: nowSeconds, exp: nowSeconds + EXPIRES_IN_SECONDS, iat: nowSeconds }
  const present = new Set(claims.map(([key]) => key))
  const finalClaims: [string, unknown][] = claims.map(([key, value]) =>
    key in replace ? [key, replace[key]] : [key, value],
  )
  for (const key of ['nbf', 'exp', 'iat']) {
    if (!present.has(key)) {
      finalClaims.push([key, replace[key]])
    }
  }

  const header = `{"alg":${JSON.stringify(algorithm)},"typ":"JWT"}`
  const payload = `{${finalClaims
    .map(([key, value]) => `${JSON.stringify(key)}:${typeof value === 'number' ? value : JSON.stringify(value)}`)
    .join(',')}}`

  const headerPart = bytesToBase64Url(textEncoder.encode(header))
  const payloadPart = bytesToBase64Url(textEncoder.encode(payload))
  const signingInput = `${headerPart}.${payloadPart}`

  const key = await crypto.subtle.importKey(
    'raw',
    asciiBytes(secretKey) as BufferSource,
    { name: 'HMAC', hash },
    false,
    ['sign'],
  )
  const signature = await crypto.subtle.sign('HMAC', key, textEncoder.encode(signingInput))

  return { ok: true, token: `${signingInput}.${bytesToBase64Url(new Uint8Array(signature))}`, error: '' }
}
