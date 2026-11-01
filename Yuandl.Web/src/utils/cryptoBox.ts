/**
 * 加解密工具箱 —— WebCrypto 纯前端
 * AES-GCM / AES-CBC（口令派生 PBKDF2）、RSA-OAEP 密钥对生成/加解密、哈希（SHA 系列）
 * 全部在渲染进程内完成，密钥/明文不落盘不出网
 */

const enc = new TextEncoder()
const dec = new TextDecoder()

/** 将字节转换为十六进制。 */
export function bytesToHex(b: ArrayBuffer | Uint8Array): string {
  const arr = b instanceof Uint8Array ? b : new Uint8Array(b)
  return Array.from(arr).map((x) => x.toString(16).padStart(2, '0')).join('')
}

/** 将字节转换为 Base64。 */
export function bytesToBase64(b: ArrayBuffer | Uint8Array): string {
  const arr = b instanceof Uint8Array ? b : new Uint8Array(b)
  let s = ''
  for (let i = 0; i < arr.length; i++) s += String.fromCharCode(arr[i]!)
  return btoa(s)
}

/** 将 Base64 转换为字节。 */
export function base64ToBytes(s: string): Uint8Array {
  const bin = atob(s.replace(/\s/g, ''))
  const out = new Uint8Array(bin.length)
  for (let i = 0; i < bin.length; i++) out[i] = bin.charCodeAt(i)
  return out
}

/** 将十六进制转换为字节。 */
export function hexToBytes(s: string): Uint8Array {
  const h = s.replace(/\s/g, '')
  if (h.length % 2) throw new Error('十六进制长度必须为偶数')
  const out = new Uint8Array(h.length / 2)
  for (let i = 0; i < out.length; i++) {
    const v = Number.parseInt(h.slice(i * 2, i * 2 + 2), 16)
    if (Number.isNaN(v)) throw new Error('含非法十六进制字符')
    out[i] = v
  }
  return out
}

/** 输出编码 */
export type OutFormat = 'base64' | 'hex'

// AES（口令 → PBKDF2 → AES-GCM/CBC）

/** AES 分组模式：GCM 自带完整性校验（IV 12 字节），CBC 无校验（IV 16 字节） */
export type AesMode = 'AES-GCM' | 'AES-CBC'
/** AES 密钥长度（位），由 PBKDF2 派生出对应长度的键 */
export type AesKeyBits = 128 | 192 | 256
export type Kdf = 'PBKDF2'
/** WebCrypto 支持的摘要算法名，既用于哈希也用作 PBKDF2 / RSA-OAEP 的 hash 参数 */
export type HashAlg = 'SHA-1' | 'SHA-256' | 'SHA-384' | 'SHA-512'

export interface AesParams {
  /** 分组模式，决定 IV 长度与是否附带认证标签 */
  mode: AesMode
  /** 派生出的 AES 密钥长度（位） */
  keyBits: AesKeyBits
  /** 口令明文；空串直接抛错（不做空口令派生） */
  password: string
  /** PBKDF2 使用的摘要算法 */
  hash: HashAlg
  /** PBKDF2 迭代次数，越大越慢越抗暴力破解（界面通常给 10 万级） */
  iterations: number
  /** base64 盐；不传则随机生成（加密时） */
  saltB64?: string
  /** base64 IV；不传则随机生成（加密时） */
  ivB64?: string
}

export interface AesResult {
  /** 密文（含 GCM 认证标签）的 Base64 形式 */
  cipherB64: string
  /** 同一份密文的十六进制形式，供只能吃 hex 的场景使用 */
  cipherHex: string
  /** 实际使用的盐（Base64）；用户未指定时是本次随机生成的，解密必须同值 */
  saltB64: string
  /** 实际使用的 IV（Base64）；用户未指定时是本次随机生成的，解密必须同值 */
  ivB64: string
}

/** 返回派生 AES 键。 */
async function deriveAesKey(p: AesParams, salt: Uint8Array): Promise<CryptoKey> {
  const base = await crypto.subtle.importKey('raw', enc.encode(p.password), 'PBKDF2', false, ['deriveKey'])
  return crypto.subtle.deriveKey(
    { name: 'PBKDF2', salt: salt as BufferSource, iterations: p.iterations, hash: p.hash },
    base,
    { name: p.mode, length: p.keyBits },
    false,
    ['encrypt', 'decrypt'],
  )
}

/** 返回 AES 加密。 */
export async function aesEncrypt(plaintext: string, p: AesParams): Promise<AesResult> {
  if (!p.password) throw new Error('口令不能为空')
  const salt = p.saltB64 ? base64ToBytes(p.saltB64) : crypto.getRandomValues(new Uint8Array(16))
  const iv = p.ivB64 ? base64ToBytes(p.ivB64) : crypto.getRandomValues(new Uint8Array(p.mode === 'AES-GCM' ? 12 : 16))
  const key = await deriveAesKey(p, salt)
  const cipher = await crypto.subtle.encrypt({ name: p.mode, iv: iv as BufferSource }, key, enc.encode(plaintext))
  return { cipherB64: bytesToBase64(cipher), cipherHex: bytesToHex(cipher), saltB64: bytesToBase64(salt), ivB64: bytesToBase64(iv) }
}

/** 返回 AES 解密。 */
export async function aesDecrypt(cipherText: string, p: AesParams): Promise<string> {
  if (!p.password) throw new Error('口令不能为空')
  if (!p.saltB64 || !p.ivB64) throw new Error('解密需要提供盐与 IV（加密时已输出）')
  const bytes = /^\s*[0-9a-fA-F\s]+$/.test(cipherText) && cipherText.replace(/\s/g, '').length % 2 === 0
    ? hexToBytes(cipherText)
    : base64ToBytes(cipherText)
  const key = await deriveAesKey(p, base64ToBytes(p.saltB64))
  const plain = await crypto.subtle.decrypt(
    { name: p.mode, iv: base64ToBytes(p.ivB64) as BufferSource },
    key,
    bytes as BufferSource,
  )
  return dec.decode(plain)
}

// RSA-OAEP

export type RsaBits = 1024 | 2048 | 3072 | 4096

export interface RsaKeyPairText {
  /** 公钥，SPKI(DER) 导出后的文本；编码由调用方的 `format` 决定（Base64 或 hex） */
  publicKeySpki: string
  /** 私钥，PKCS#8(DER) 导出后的文本；未加密，注意保存方式 */
  privateKeyPkcs8: string
}

/** 返回 RSA Generate。 */
export async function rsaGenerate(bits: RsaBits, hash: HashAlg, format: OutFormat): Promise<RsaKeyPairText> {
  const pair = await crypto.subtle.generateKey(
    { name: 'RSA-OAEP', modulusLength: bits, publicExponent: new Uint8Array([1, 0, 1]), hash },
    true,
    ['encrypt', 'decrypt'],
  )
  const spki = await crypto.subtle.exportKey('spki', pair.publicKey)
  const pkcs8 = await crypto.subtle.exportKey('pkcs8', pair.privateKey)
  const toText = (b: ArrayBuffer) => (format === 'hex' ? bytesToHex(b) : bytesToBase64(b))
  return { publicKeySpki: toText(spki), privateKeyPkcs8: toText(pkcs8) }
}

/** 返回 RSA 加密。 */
export async function rsaEncrypt(publicKeyText: string, plaintext: string, hash: HashAlg): Promise<string> {
  const bytes = /^[0-9a-fA-F\s]+$/.test(publicKeyText) && publicKeyText.replace(/\s/g, '').startsWith('3082')
    ? hexToBytes(publicKeyText)
    : base64ToBytes(publicKeyText)
  const key = await crypto.subtle.importKey('spki', bytes as BufferSource, { name: 'RSA-OAEP', hash }, false, ['encrypt'])
  const out = await crypto.subtle.encrypt({ name: 'RSA-OAEP' }, key, enc.encode(plaintext))
  return bytesToBase64(out)
}

/** 返回 RSA 解密。 */
export async function rsaDecrypt(privateKeyText: string, cipherB64: string, hash: HashAlg): Promise<string> {
  const bytes = /^[0-9a-fA-F\s]+$/.test(privateKeyText) && privateKeyText.replace(/\s/g, '').startsWith('3082')
    ? hexToBytes(privateKeyText)
    : base64ToBytes(privateKeyText)
  const key = await crypto.subtle.importKey('pkcs8', bytes as BufferSource, { name: 'RSA-OAEP', hash }, false, ['decrypt'])
  const out = await crypto.subtle.decrypt({ name: 'RSA-OAEP' }, key, base64ToBytes(cipherB64) as BufferSource)
  return dec.decode(out)
}

// 纯哈希

export async function hashText(text: string, hash: HashAlg): Promise<string> {
  const d = await crypto.subtle.digest(hash, enc.encode(text))
  return bytesToHex(d)
}
