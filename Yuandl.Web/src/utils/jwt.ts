/**
 * JWT 校验 / 生成
 * ----------------------------------------------------------------------------
 * 零依赖实现：验签与签发都是 **HMAC-SHA256/384/512**，浏览器原生
 * `crypto.subtle` 完全覆盖，结果与 .NET 的 `HMACSHA256` **逐字节相同**。
 *
 * ## 三个必须遵守的 .NET 行为（由参考预言机实测得到）
 *
 * 1. **密钥长度下限**：HMAC 强制"密钥不小于算法输出长度"
 *    （HS256≥32B / HS384≥48B / HS512≥64B）。
 *    WebCrypto 不做这个检查，所以必须**自己补上**，否则判定的有效性会相反。
 *    ⚠️ 默认密钥 `your-256-bit-secret` 只有 **19 字节**，达不到 HS256 的 32 字节下限
 *    → 长度不足时会给出明确的"密钥长度不足"提示。
 * 2. **缺失 `exp` 即判无效**：有效期校验开启时要求必须有过期时间（不是"放行"）。
 * 3. **密钥按 ASCII 编码**：非 ASCII 字符统统换成 `?`（0x3F）。
 *
 * ## 与标准行为的偏离（有意修正）
 *
 * - 🔴 **`exp`/`nbf` 超过 2^31-1（2038-01-19）的令牌**：本实现**按真实的 exp 判定**
 *   （远期令牌有效），不做 int 截断。
 * - **嵌套声明的显示**：按原样显示负载里的嵌套对象/数组。
 *
 * ## Newtonsoft 风格的 JSON 输出（`Header` / `Payload` 显示框）
 *
 * 实测（预言机基准）：2 空格缩进、**`\r\n` 换行**、`": "` 分隔、非 ASCII 原样输出（不转 `\uXXXX`）；
 * 数字方面把"整数样式的值"当 `long` 输出、其余按 .NET double 的往返最短表示，
 * 于是 **`1e-5` 会写成 `1E-05`**（两位指数、大写 E），而 JS `String()` 给的是 `0.00001`。
 * 这些都在 `formatNewtonsoftJson` 里对齐了。
 */

import { translate } from '@/locales'

/* -------------------------------------------------------------------------- */
/* 算法清单（含实测所需密钥长度）                                              */
/* -------------------------------------------------------------------------- */

export interface JwtAlgorithm {
  readonly id: string
  /** 算法要求的密钥最小长度 */
  readonly requiredKeyLength: number
  /** 只有这三种能用对称密钥工作 */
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

/** 算法要求的密钥长度（未知算法返回 32） */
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

/** 将字节转换为 Base64 地址。 */
function bytesToBase64Url(bytes: Uint8Array): string {
  let binary = ''
  const chunk = 0x8000
  for (let offset = 0; offset < bytes.length; offset += chunk) {
    binary += String.fromCharCode(...bytes.subarray(offset, offset + chunk))
  }
  return btoa(binary).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '')
}

/** 将 Base64 地址转换为字节。 */
function base64UrlToBytes(value: string): Uint8Array {
  const padded = value.replace(/-/g, '+').replace(/_/g, '/')
  const binary = atob(padded.padEnd(Math.ceil(padded.length / 4) * 4, '='))
  const bytes = new Uint8Array(binary.length)
  for (let i = 0; i < binary.length; i += 1) {
    bytes[i] = binary.charCodeAt(i)
  }
  return bytes
}

/** 返回 Base64 地址 Decode 文本。 */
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

/** 解析 JWT。 */
export function parseJwt(token: string): JwtParseResult {
  if (!token) {
    return { ...EMPTY_PARSE, error: translate('pages.jwtVerify.errors.tokenEmpty') }
  }

  const parts = token.split('.')
  if (parts.length !== 3) {
    return {
      ...EMPTY_PARSE,
      error: translate('pages.jwtVerify.errors.tokenSegments', { count: parts.length }),
    }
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
      error: translate('pages.jwtVerify.errors.decodeFailed', {
        msg: cause instanceof Error ? cause.message : String(cause),
      }),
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
  /** 无效原因（详细说明） */
  readonly reason: string
}

/**
 * 校验令牌：校验**签名**与**有效期**（`nbf` / `exp`），不校验 iss/aud。
 */
export async function verifyJwt(token: string, secretKey: string): Promise<JwtVerifyResult> {
  const parsed = parseJwt(token)
  if (!parsed.ok) {
    return { valid: false, reason: parsed.error }
  }

  const alg = parsed.alg
  const hash = HMAC_HASH[alg]
  if (!hash) {
    return {
      valid: false,
      reason: translate('pages.jwtVerify.errors.unsupportedAlg', { alg: alg || '-' }),
    }
  }

  // IdentityModel 的密钥长度下限（WebCrypto 不做这个检查）
  const keyBytes = asciiBytes(secretKey)
  const needed = requiredKeyLength(alg)
  if (keyBytes.length < needed) {
    return {
      valid: false,
      reason: translate('pages.jwtVerify.errors.keyTooShort', {
        alg,
        required: needed,
        current: keyBytes.length,
      }),
    }
  }

  if (!parsed.rawSignature) {
    return { valid: false, reason: translate('pages.jwtVerify.errors.noSignature') }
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
      return { valid: false, reason: translate('pages.jwtVerify.errors.signatureMismatch') }
    }
  } catch (cause: unknown) {
    return {
      valid: false,
      reason: translate('pages.jwtVerify.errors.verifyFailed', {
        msg: cause instanceof Error ? cause.message : String(cause),
      }),
    }
  }

  // 有效期校验
  const nowSeconds = Math.floor(Date.now() / 1000)
  const payload = parsed.payloadObject ?? {}
  const exp = payload.exp
  const nbf = payload.nbf

  if (typeof exp !== 'number') {
    return { valid: false, reason: translate('pages.jwtVerify.errors.missingExp') }
  }
  if (nowSeconds > exp) {
    return { valid: false, reason: translate('pages.jwtVerify.errors.expired', { exp }) }
  }
  if (typeof nbf === 'number' && nowSeconds < nbf) {
    return { valid: false, reason: translate('pages.jwtVerify.errors.notYetValid', { nbf }) }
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

/** 令牌有效期：1 小时 */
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
 * 生成令牌：负载里的声明原样搬过来（值转字符串），
 * `nbf` / `exp` / `iat` **由描述符覆盖**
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
      error: translate('pages.jwtVerify.errors.asymmetricRequired', { alg: algorithm }),
    }
  }

  const needed = requiredKeyLength(algorithm)
  if (secretKey.length < needed) {
    return {
      ok: false,
      token: '',
      error: translate('pages.jwtVerify.errors.asymmetricKeyLength', { alg: algorithm, required: needed }),
    }
  }

  let source: Record<string, unknown>
  try {
    const parsed: unknown = JSON.parse(payloadJson)
    if (parsed === null || typeof parsed !== 'object' || Array.isArray(parsed)) {
      return { ok: false, token: '', error: translate('pages.jwtVerify.errors.payloadNotObject') }
    }
    source = parsed as Record<string, unknown>
  } catch (cause: unknown) {
    return {
      ok: false,
      token: '',
      error: translate('pages.jwtVerify.errors.payloadInvalidJson', {
        msg: cause instanceof Error ? cause.message : String(cause),
      }),
    }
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

/* -------------------------------------------------------------------------- */
/* 非对称验签（RS / PS / ES）                                                   */
/* -------------------------------------------------------------------------- */
/*
 * 上面的 `verifyJwt` 只处理 HMAC —— 它精确复刻了 IdentityModel 的行为（含密钥长度下限），
 * 用来对照"服务端到底会不会认这个 token"。
 *
 * 但排查线上问题时更常见的是**只有公钥**：JWKS 端点拉下来的一串 `n`/`e`，
 * 或者运维给的 `public.pem`。这一段补上非对称验签，走 WebCrypto 原生实现：
 *   - RS256/384/512 → RSASSA-PKCS1-v1_5 + SHA-xxx
 *   - PS256/384/512 → RSA-PSS + SHA-xxx（saltLength 取摘要长度，与 JWA 一致）
 *   - ES256/384/512 → ECDSA P-256/P-384/P-521（注意 JWS 的签名是 r||s 拼接，
 *     WebCrypto 要的也是这个格式，无需 DER 转换 —— 这点常被搞错）
 *
 * 有效期校验独立成 `checkClaims`：验签与"是否过期"是两件事，
 * 排查时经常需要"签名对但已过期"这种结论。
 */

/** 非对称算法清单 */
export const ASYMMETRIC_ALGORITHMS = ['RS256', 'RS384', 'RS512', 'PS256', 'PS384', 'PS512', 'ES256', 'ES384', 'ES512'] as const
export type AsymmetricAlgorithm = (typeof ASYMMETRIC_ALGORITHMS)[number]

const ASYM_CONFIG: Record<
  AsymmetricAlgorithm,
  { importParams: RsaHashedImportParams | EcKeyImportParams; verifyParams: EcdsaParams | RsaPssParams | Algorithm }
> = {
  RS256: { importParams: { name: 'RSASSA-PKCS1-v1_5', hash: 'SHA-256' }, verifyParams: { name: 'RSASSA-PKCS1-v1_5' } },
  RS384: { importParams: { name: 'RSASSA-PKCS1-v1_5', hash: 'SHA-384' }, verifyParams: { name: 'RSASSA-PKCS1-v1_5' } },
  RS512: { importParams: { name: 'RSASSA-PKCS1-v1_5', hash: 'SHA-512' }, verifyParams: { name: 'RSASSA-PKCS1-v1_5' } },
  PS256: {
    importParams: { name: 'RSA-PSS', hash: 'SHA-256' },
    verifyParams: { name: 'RSA-PSS', saltLength: 32 },
  },
  PS384: {
    importParams: { name: 'RSA-PSS', hash: 'SHA-384' },
    verifyParams: { name: 'RSA-PSS', saltLength: 48 },
  },
  PS512: {
    importParams: { name: 'RSA-PSS', hash: 'SHA-512' },
    verifyParams: { name: 'RSA-PSS', saltLength: 64 },
  },
  ES256: { importParams: { name: 'ECDSA', namedCurve: 'P-256' }, verifyParams: { name: 'ECDSA', hash: 'SHA-256' } },
  ES384: { importParams: { name: 'ECDSA', namedCurve: 'P-384' }, verifyParams: { name: 'ECDSA', hash: 'SHA-384' } },
  ES512: { importParams: { name: 'ECDSA', namedCurve: 'P-521' }, verifyParams: { name: 'ECDSA', hash: 'SHA-512' } },
}

/** 判断是否非对称。 */
function isAsymmetric(alg: string): alg is AsymmetricAlgorithm {
  return (ASYMMETRIC_ALGORITHMS as readonly string[]).includes(alg)
}

/** 基本 Base64（公钥 PEM 用；URL-safe 与非 padded 都能吃） */
function base64ToBytes(value: string): Uint8Array {
  const normalized = value.replace(/-/g, '+').replace(/_/g, '/').replace(/\s+/g, '')
  const padded = normalized + '='.repeat((4 - (normalized.length % 4)) % 4)
  const binary = atob(padded)
  const bytes = new Uint8Array(binary.length)
  for (let i = 0; i < binary.length; i++) {
    bytes[i] = binary.charCodeAt(i)
  }
  return bytes
}

/**
 * 从 PEM 文本里抽出 DER。
 * 只认 `-----BEGIN PUBLIC KEY-----` / `-----BEGIN CERTIFICATE-----` 等常见头，
 * 其它的直接报错 —— 静默吞掉会让"验签失败"的原因变得难查。
 */
export function pemToDer(pem: string): { der: Uint8Array; label: string } {
  const match = /-----BEGIN ([A-Z ]+)-----([\s\S]*?)-----END \1-----/.exec(pem)
  if (!match) {
    throw new Error(translate('pages.jwtVerify.errors.invalidPem'))
  }
  return { der: base64ToBytes(match[2]), label: match[1] }
}

/** 把 JWK 的 RSA 字段（n / e）拼成 SubjectPublicKeyInfo DER —— WebCrypto 不直接吃 JWK 的 RSA 公钥时用它 */
function rsaJwkToDer(n: string, e: string): Uint8Array {
  const modulus = base64ToBytes(n)
  const exponent = base64ToBytes(e)

  /** 编码长度。 */
  const encodeLength = (length: number): number[] => {
    if (length < 0x80) {
      return [length]
    }
    const bytes: number[] = []
    let rest = length
    while (rest > 0) {
      bytes.unshift(rest & 0xff)
      rest >>= 8
    }
    return [0x80 | bytes.length, ...bytes]
  }
  const tlv = (tag: number, content: number[]): number[] => [tag, ...encodeLength(content.length), ...content]
  /** 去除首尾空白 Leading Zeros。 */
  const trimLeadingZeros = (bytes: Uint8Array): number[] => {
    let start = 0
    while (start < bytes.length - 1 && bytes[start] === 0) {
      start++
    }
    const body = Array.from(bytes.slice(start))
    // INTEGER 最高位为 1 时要补一个 0x00，否则被当成负数
    return body[0] & 0x80 ? [0, ...body] : body
  }

  const rsaPublicKey = tlv(0x30, tlv(0x02, trimLeadingZeros(modulus)).concat(tlv(0x02, trimLeadingZeros(exponent))))
  // AlgorithmIdentifier: rsaEncryption (1.2.840.113549.1.1.1) + NULL
  const algorithmId = tlv(0x30, [0x06, 0x09, 0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 0x01, 0x01, 0x01, 0x05, 0x00])
  const bitString = tlv(0x03, [0x00, ...rsaPublicKey])
  return new Uint8Array(tlv(0x30, algorithmId.concat(bitString)))
}

/** 非对称验签结果 */
export interface AsymmetricVerifyResult {
  valid: boolean
  reason: string
  /** 实际使用的算法 */
  algorithm: string
  /** 密钥来源描述（如 `PEM Public Key` / `JWK RS256`） */
  keySource: string
}

/**
 * 非对称验签。
 *
 * @param token        JWT
 * @param keyText      PEM（PUBLIC KEY / CERTIFICATE）或 JWK JSON
 * @param overrideAlg  头部 `alg` 与实际不符时手动指定
 */
export async function verifyJwtAsymmetric(
  token: string,
  keyText: string,
  overrideAlg?: string,
): Promise<AsymmetricVerifyResult> {
  const parsed = parseJwt(token)
  if (!parsed.ok) {
    return { valid: false, reason: parsed.error, algorithm: '', keySource: '' }
  }
  const alg = (overrideAlg || parsed.alg || '').trim()
  if (!isAsymmetric(alg)) {
    return {
      valid: false,
      reason: translate('pages.jwtVerify.errors.notAsymmetricAlg', {
        alg: alg || '-',
        supported: ASYMMETRIC_ALGORITHMS.join(' / '),
      }),
      algorithm: alg,
      keySource: '',
    }
  }
  if (!parsed.rawSignature) {
    return { valid: false, reason: translate('pages.jwtVerify.errors.noSignature'), algorithm: alg, keySource: '' }
  }

  const config = ASYM_CONFIG[alg]
  let cryptoKey: CryptoKey
  let keySource = ''
  try {
    const trimmed = keyText.trim()
    if (trimmed.startsWith('{')) {
      const jwk = JSON.parse(trimmed) as Record<string, unknown>
      // 支持 JWKS（{ keys: [...] }）与单个 JWK
      const key = Array.isArray(jwk.keys) ? (jwk.keys[0] as Record<string, unknown>) : jwk
      const kty = String(key.kty ?? '').toUpperCase()
      if (kty === 'RSA' && typeof key.n === 'string' && typeof key.e === 'string') {
        const der = rsaJwkToDer(key.n, key.e)
        cryptoKey = await crypto.subtle.importKey('spki', der as BufferSource, config.importParams, false, ['verify'])
        keySource = translate('pages.jwtVerify.keySources.jwkRsa', { kid: String(key.kid ?? '-') })
      } else if (kty === 'EC' && typeof key.x === 'string' && typeof key.y === 'string' && typeof key.crv === 'string') {
        cryptoKey = await crypto.subtle.importKey(
          'jwk',
          { kty: 'EC', crv: key.crv, x: key.x, y: key.y, ext: true } as JsonWebKey,
          config.importParams,
          false,
          ['verify'],
        )
        keySource = translate('pages.jwtVerify.keySources.jwkEc', { crv: key.crv })
      } else {
        return {
          valid: false,
          reason: translate('pages.jwtVerify.errors.unsupportedJwk', { kty: kty || '?' }),
          algorithm: alg,
          keySource: '',
        }
      }
    } else {
      const { der, label } = pemToDer(trimmed)
      cryptoKey = await crypto.subtle.importKey('spki', der as BufferSource, config.importParams, false, ['verify'])
      keySource = translate('pages.jwtVerify.keySources.pem', { label })
    }
  } catch (cause: unknown) {
    return {
      valid: false,
      reason: translate('pages.jwtVerify.errors.publicKeyImportFailed', {
        msg: cause instanceof Error ? cause.message : String(cause),
      }),
      algorithm: alg,
      keySource,
    }
  }

  const signingInput = `${parsed.rawHeader}.${parsed.rawPayload}`
  const signature = base64UrlToBytes(parsed.rawSignature)
  try {
    const valid = await crypto.subtle.verify(
      config.verifyParams,
      cryptoKey,
      signature as BufferSource,
      textEncoder.encode(signingInput),
    )
    return {
      valid,
      reason: valid ? '' : translate('pages.jwtVerify.errors.asymSignatureMismatch'),
      algorithm: alg,
      keySource,
    }
  } catch (cause: unknown) {
    return {
      valid: false,
      reason: translate('pages.jwtVerify.errors.asymVerifyFailed', {
        msg: cause instanceof Error ? cause.message : String(cause),
      }),
      algorithm: alg,
      keySource,
    }
  }
}

/* -------------------------------------------------------------------------- */
/* 声明（claims）检查                                                           */
/* -------------------------------------------------------------------------- */

/** 单条声明检查结果 */
export interface ClaimCheck {
  /** 声明名（exp / nbf / iat / iss / aud / sub） */
  name: string
  /** 展示值 */
  value: string
  /** 状态：ok / warn / fail / absent */
  status: 'ok' | 'warn' | 'fail' | 'absent'
  /** 说明 */
  message: string
}

/**
 * 检查标准声明。**不验签**，只看时间与受众 —— 与验签解耦，
 * 这样"签名对但已过期""签名对但 iss 不对"都能被单独指出。
 */
export function checkClaims(
  payload: Record<string, unknown>,
  options: { expectedIssuer?: string; expectedAudience?: string; clockSkewSeconds?: number; now?: number } = {},
): ClaimCheck[] {
  const now = options.now ?? Math.floor(Date.now() / 1000)
  const skew = options.clockSkewSeconds ?? 0
  const results: ClaimCheck[] = []

  /** 返回格式化时间。 */
  const fmtTime = (seconds: number): string => {
    const date = new Date(seconds * 1000)
    const pad = (n: number) => String(n).padStart(2, '0')
    return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())} ${pad(date.getHours())}:${pad(date.getMinutes())}:${pad(date.getSeconds())}`
  }
  /** 返回 human 增量。 */
  const humanDelta = (seconds: number): string => {
    const abs = Math.abs(seconds)
    if (abs < 60) {
      return translate('pages.jwtVerify.durations.seconds', { count: abs })
    }
    if (abs < 3600) {
      return translate('pages.jwtVerify.durations.minutes', { count: Math.round(abs / 60) })
    }
    if (abs < 86400) {
      return translate('pages.jwtVerify.durations.hours', { count: (abs / 3600).toFixed(1) })
    }
    return translate('pages.jwtVerify.durations.days', { count: (abs / 86400).toFixed(1) })
  }

  // exp
  if (typeof payload.exp === 'number') {
    const exp = payload.exp
    if (now > exp + skew) {
      results.push({
        name: 'exp',
        value: `${fmtTime(exp)} (${exp})`,
        status: 'fail',
        message: translate('pages.jwtVerify.claimMessages.expired', { delta: humanDelta(now - exp) }),
      })
    } else {
      results.push({
        name: 'exp',
        value: `${fmtTime(exp)} (${exp})`,
        status: 'ok',
        message: translate('pages.jwtVerify.claimMessages.expiresIn', { delta: humanDelta(exp - now) }),
      })
    }
  } else {
    results.push({
      name: 'exp',
      value: '—',
      status: 'absent',
      message: translate('pages.jwtVerify.claimMessages.noExpiry'),
    })
  }

  // nbf
  if (typeof payload.nbf === 'number') {
    const nbf = payload.nbf
    if (now + skew < nbf) {
      results.push({
        name: 'nbf',
        value: `${fmtTime(nbf)} (${nbf})`,
        status: 'fail',
        message: translate('pages.jwtVerify.claimMessages.notYetValid', { delta: humanDelta(nbf - now) }),
      })
    } else {
      results.push({
        name: 'nbf',
        value: `${fmtTime(nbf)} (${nbf})`,
        status: 'ok',
        message: translate('pages.jwtVerify.claimMessages.effective'),
      })
    }
  }

  // iat
  if (typeof payload.iat === 'number') {
    const iat = payload.iat
    if (iat > now + skew) {
      results.push({
        name: 'iat',
        value: `${fmtTime(iat)} (${iat})`,
        status: 'warn',
        message: translate('pages.jwtVerify.claimMessages.issuedInFuture', { delta: humanDelta(iat - now) }),
      })
    } else {
      results.push({
        name: 'iat',
        value: `${fmtTime(iat)} (${iat})`,
        status: 'ok',
        message: translate('pages.jwtVerify.claimMessages.issuedAgo', { delta: humanDelta(now - iat) }),
      })
    }
  }

  // iss / aud
  const iss = typeof payload.iss === 'string' ? payload.iss : ''
  if (options.expectedIssuer) {
    results.push({
      name: 'iss',
      value: iss || '—',
      status: iss === options.expectedIssuer ? 'ok' : 'fail',
      message:
        iss === options.expectedIssuer
          ? translate('pages.jwtVerify.claimMessages.matchesExpected')
          : translate('pages.jwtVerify.claimMessages.expectIssuer', { value: options.expectedIssuer }),
    })
  } else if (iss) {
    results.push({ name: 'iss', value: iss, status: 'ok', message: translate('pages.jwtVerify.claimMessages.issuer') })
  }

  const auds = Array.isArray(payload.aud) ? payload.aud.filter((item): item is string => typeof item === 'string') : typeof payload.aud === 'string' ? [payload.aud] : []
  if (options.expectedAudience) {
    results.push({
      name: 'aud',
      value: auds.join(', ') || '—',
      status: auds.includes(options.expectedAudience) ? 'ok' : 'fail',
      message: auds.includes(options.expectedAudience)
        ? translate('pages.jwtVerify.claimMessages.matchesExpected')
        : translate('pages.jwtVerify.claimMessages.expectAudience', { value: options.expectedAudience }),
    })
  } else if (auds.length > 0) {
    results.push({ name: 'aud', value: auds.join(', '), status: 'ok', message: translate('pages.jwtVerify.claimMessages.audience') })
  }

  if (typeof payload.sub === 'string') {
    results.push({
      name: 'sub',
      value: payload.sub,
      status: 'ok',
      message: translate('pages.jwtVerify.claimMessages.subject'),
    })
  }

  return results
}

/** 生成 RSA 密钥对（调试用：验签失败时现场生成一对，验证工具本身没坏） */
export async function generateRsaKeyPair(alg: AsymmetricAlgorithm = 'RS256'): Promise<{ publicPem: string; privatePem: string }> {
  const config = ASYM_CONFIG[alg]
  const pair = await crypto.subtle.generateKey(
    { name: config.importParams.name === 'RSA-PSS' ? 'RSA-PSS' : 'RSASSA-PKCS1-v1_5', modulusLength: 2048, publicExponent: new Uint8Array([1, 0, 1]), hash: (config.importParams as RsaHashedImportParams).hash },
    true,
    ['sign', 'verify'],
  )
  /** 包装。 */
  const wrap = (pem: string, der: ArrayBuffer): string => {
    const base64 = btoa(String.fromCharCode(...new Uint8Array(der)))
    const lines = base64.match(/.{1,64}/g) ?? []
    return `-----BEGIN ${pem}-----\n${lines.join('\n')}\n-----END ${pem}-----`
  }
  const spki = await crypto.subtle.exportKey('spki', pair.publicKey)
  const pkcs8 = await crypto.subtle.exportKey('pkcs8', pair.privateKey)
  return { publicPem: wrap('PUBLIC KEY', spki), privatePem: wrap('PRIVATE KEY', pkcs8) }
}

/* -------------------------------------------------------------------------- */
/* 签发器专用：任意 header 的组装与 HS 签名（#40）                              */
/* -------------------------------------------------------------------------- */
/*
 * `createJwt` 是"验签页里的顺手签发"：header 固定、`nbf/exp/iat` 一律覆盖。
 * 签发器要的是反面 —— header 可改（`kid`、自定义类型）、`exp` 由用户决定加不加，
 * 所以这里只提供两个**最小原子操作**，组装策略留给页面。
 */

/**
 * 把对象编码成 JWS 的一段（UTF-8 → Base64URL，无填充）。
 *
 * @param value 任意可序列化对象（header / payload）
 */
export function encodeJwtSegment(value: unknown): string {
  return bytesToBase64Url(textEncoder.encode(JSON.stringify(value)))
}

/** HMAC 签发结果 */
export interface JwtHmacSignResult {
  readonly ok: boolean
  /** Base64URL 签名（JWS 第三段） */
  readonly signature: string
  readonly error: string
}

/**
 * 用对称密钥给 `header.payload` 签名。
 *
 * 密钥长度按 IdentityModel 的下限校验（HS256≥32B / HS384≥48B / HS512≥64B）：
 * 不足时**直接报错**而不是照签 —— 签出来的 token 服务端本来就会拒，误导性更强。
 *
 * @param signingInput `base64url(header).base64url(payload)`
 * @param secret       共享密钥（按 ASCII 编码，与 .NET `Encoding.ASCII` 一致）
 * @param algorithm    HS256 / HS384 / HS512
 */
export async function signJwtHmac(
  signingInput: string,
  secret: string,
  algorithm: string,
): Promise<JwtHmacSignResult> {
  const hash = HMAC_HASH[algorithm]
  if (!hash) {
    return {
      ok: false,
      signature: '',
      error: translate('pages.jwtIssue.errors.unsupportedAlgorithm', { algorithm }),
    }
  }

  const needed = requiredKeyLength(algorithm)
  const keyBytes = asciiBytes(secret)
  if (keyBytes.length < needed) {
    return {
      ok: false,
      signature: '',
      error: translate('pages.jwtIssue.errors.hmacKeyTooShort', {
        algorithm,
        required: needed,
        current: keyBytes.length,
      }),
    }
  }

  const key = await crypto.subtle.importKey('raw', keyBytes as BufferSource, { name: 'HMAC', hash }, false, ['sign'])
  const signature = await crypto.subtle.sign('HMAC', key, textEncoder.encode(signingInput))
  return { ok: true, signature: bytesToBase64Url(new Uint8Array(signature)), error: '' }
}
