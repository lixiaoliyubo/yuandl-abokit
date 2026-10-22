/**
 * TOTP 动态验证码（RFC 6238）—— 纯前端 WebCrypto，零依赖
 * ----------------------------------------------------------------------------
 * - Base32 密钥解码（兼容 otpauth:// URI 粘贴：自动提取 secret / issuer / account）；
 * - HMAC-SHA1（Google Authenticator 默认）/ SHA256 / SHA512；
 * - RFC 4226 动态截断 → 6/8 位数字码；
 * - 30s 步长（可配 60s），剩余秒数由视图用本地时钟推算。
 */

export interface TotpAccount {
  id: string
  label: string
  secret: string
  algorithm: 'SHA1' | 'SHA256' | 'SHA512'
  digits: 6 | 8
  period: number
}

export interface TotpCode {
  code: string
  /** 当前周期剩余秒数 */
  remaining: number
  /** 周期总秒数 */
  period: number
}

const BASE32_ALPHABET = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'

/** 解析粘贴内容：支持裸 Base32、otpauth://totp/... URI，自动去空格/连字符。 */
export function parseSecretInput(raw: string): { secret: string; label?: string; issuer?: string } {
  const text = raw.trim()
  if (/^otpauth:\/\//i.test(text)) {
    let uri: URL
    try {
      uri = new URL(text)
    } catch {
      throw new Error('otpauth URI 格式不正确')
    }
    const secret = (uri.searchParams.get('secret') ?? '').replace(/[\s-]/g, '').toUpperCase()
    if (!secret) throw new Error('otpauth URI 中没有 secret 参数')
    // label 形如 /Issuer:account
    const rawLabel = decodeURIComponent(uri.pathname.replace(/^\/+/, ''))
    const [maybeIssuer, account] = rawLabel.includes(':') ? rawLabel.split(':') : ['', rawLabel]
    return {
      secret,
      issuer: uri.searchParams.get('issuer') ?? maybeIssuer ?? undefined,
      label: account || rawLabel || undefined,
    }
  }

  const secret = text.replace(/[\s-]/g, '').toUpperCase()
  if (!/^[A-Z2-7]+=*$/.test(secret)) {
    throw new Error('密钥不是合法的 Base32（只允许 A-Z 和 2-7）')
  }
  if (secret.length < 8) throw new Error('密钥太短（至少 8 个 Base32 字符）')
  return { secret }
}

/** Base32 → 字节数组（RFC 4648，忽略填充）。 */
export function base32Decode(input: string): Uint8Array {
  const clean = input.replace(/[\s-=]/g, '').toUpperCase()
  if (!clean.length || /[^A-Z2-7]/.test(clean)) throw new Error('Base32 密钥含非法字符')
  let bits = 0
  let value = 0
  const out: number[] = []
  for (const ch of clean) {
    value = (value << 5) | BASE32_ALPHABET.indexOf(ch)
    bits += 5
    if (bits >= 8) {
      out.push((value >>> (bits - 8)) & 0xff)
      bits -= 8
    }
  }
  return new Uint8Array(out)
}

function hmacKey(algorithm: TotpAccount['algorithm']): { name: string; hash: string } {
  switch (algorithm) {
    case 'SHA256':
      return { name: 'HMAC', hash: 'SHA-256' }
    case 'SHA512':
      return { name: 'HMAC', hash: 'SHA-512' }
    default:
      return { name: 'HMAC', hash: 'SHA-1' }
  }
}

/** 生成某时刻的 TOTP 码（默认当前时间）。 */
export async function generateTotp(account: TotpAccount, atMs: number = Date.now()): Promise<TotpCode> {
  const keyBytes = base32Decode(account.secret)
  const counter = Math.floor(atMs / 1000 / account.period)
  // 64 位计数器，JS 位运算只有 32 位 → 高 32 位用除法
  const counterBytes = new Uint8Array(8)
  let lo = counter >>> 0
  const hi = Math.floor(counter / 0x1_0000_0000)
  for (let i = 7; i >= 4; i--) {
    counterBytes[i] = lo & 0xff
    lo = Math.floor(lo / 256)
  }
  for (let i = 3; i >= 0; i--) {
    counterBytes[i] = hi & 0xff
    // hi 也走除法，避免位运算丢位
  }

  const cryptoKey = await crypto.subtle.importKey('raw', keyBytes as BufferSource, hmacKey(account.algorithm), false, ['sign'])
  const sig = new Uint8Array(await crypto.subtle.sign('HMAC', cryptoKey, counterBytes as BufferSource))

  // RFC 4226 动态截断
  const offset = sig[sig.length - 1] & 0x0f
  const binary =
    ((sig[offset] & 0x7f) << 24) | ((sig[offset + 1] & 0xff) << 16) | ((sig[offset + 2] & 0xff) << 8) | (sig[offset + 3] & 0xff)
  const otp = (binary % 10 ** account.digits).toString().padStart(account.digits, '0')

  const elapsed = Math.floor(atMs / 1000) % account.period
  return { code: otp, remaining: account.period - elapsed, period: account.period }
}

/** 演示用样例密钥（RFC 6238 附录 B 的测试密钥，仅作 UI 演示，不是真实凭据）。 */
export const DEMO_TOTP = 'JBSWY3DPEHPK3PXP'
