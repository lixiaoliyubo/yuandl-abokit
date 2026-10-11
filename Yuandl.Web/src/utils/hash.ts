/**
 * 哈希生成器 —— MD5 / SHA1 / SHA256 / SHA384 / SHA512（普通 + HMAC）
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `ViewModels/Pages/Utility/HashGeneratorPageViewModel.cs`（320 行）
 * 与 `Yuandl.Extensions/Helpers/HashingHelper.cs`。
 *
 * - SHA 系列 + HMAC 用浏览器原生 `crypto.subtle`，与 .NET 输出逐字节一致；
 * - **MD5 需自研**（crypto.subtle 不支持），纯 JS 实现 RFC 1321；
 * - Base64 输出是**对 hex 字符串**做 UTF-8 → Base64（旧版行为，非对哈希字节）；
 * - 🔴 照抄旧版 bug：`SHA348`（SHA384 显示）与 `SHA512` 的赋值**颠倒**了。
 */

export type HashAlgorithm = 'MD5' | 'SHA1' | 'SHA256' | 'SHA384' | 'SHA512'

const textEncoder = new TextEncoder()

/** UTF-8 字节 */
function toUtf8(text: string): Uint8Array {
  return textEncoder.encode(text)
}

/** 字节 → 大写 hex（对齐 .NET BitConverter.ToString(...).Replace("-","")） */
function toHex(bytes: Uint8Array): string {
  return Array.from(bytes, (b) => b.toString(16).padStart(2, '0')).join('').toUpperCase()
}

/* -------------------------------------------------------------------------- */
/* MD5（自研，RFC 1321）                                                       */
/* -------------------------------------------------------------------------- */

/** 32-bit 左旋 */
function rol(x: number, n: number): number {
  return ((x << n) | (x >>> (32 - n))) >>> 0
}

/** MD5 计算（输入 Uint8Array → 16 字节摘要） */
function md5Bytes(input: Uint8Array): Uint8Array {
  const msgLength = input.length
  const paddedLength = (((msgLength + 8) >> 6) + 1) << 6
  const padded = new Uint8Array(paddedLength)
  padded.set(input)
  padded[msgLength] = 0x80

  const bitLength = msgLength * 8
  const dv = new DataView(padded.buffer)
  dv.setUint32(paddedLength - 8, bitLength >>> 0, true)
  dv.setUint32(paddedLength - 4, Math.floor(bitLength / 0x100000000), true)

  let a0 = 0x67452301
  let b0 = 0xefcdab89
  let c0 = 0x98badcfe
  let d0 = 0x10325476

  const S = [7, 12, 17, 22, 7, 12, 17, 22, 7, 12, 17, 22, 7, 12, 17, 22, 5, 9, 14, 20, 5, 9, 14, 20, 5, 9, 14, 20, 5, 9, 14, 20, 4, 11, 16, 23, 4, 11, 16, 23, 4, 11, 16, 23, 4, 11, 16, 23, 6, 10, 15, 21, 6, 10, 15, 21, 6, 10, 15, 21, 6, 10, 15, 21]
  const K = new Uint32Array(64)
  for (let i = 0; i < 64; i++) {
    K[i] = Math.floor(Math.abs(Math.sin(i + 1)) * 0x100000000) >>> 0
  }

  for (let offset = 0; offset < paddedLength; offset += 64) {
    const M = new Uint32Array(16)
    for (let i = 0; i < 16; i++) {
      M[i] = dv.getUint32(offset + i * 4, true)
    }

    let A = a0
    let B = b0
    let C = c0
    let D = d0

    for (let i = 0; i < 64; i++) {
      let F: number
      let g: number
      if (i < 16) {
        F = (B & C) | (~B & D)
        g = i
      } else if (i < 32) {
        F = (D & B) | (~D & C)
        g = (5 * i + 1) % 16
      } else if (i < 48) {
        F = B ^ C ^ D
        g = (3 * i + 5) % 16
      } else {
        F = C ^ (B | ~D)
        g = (7 * i) % 16
      }
      const temp = D
      D = C
      C = B
      B = (B + rol((A + F + K[i] + M[g]) >>> 0, S[i])) >>> 0
      A = temp
    }

    a0 = (a0 + A) >>> 0
    b0 = (b0 + B) >>> 0
    c0 = (c0 + C) >>> 0
    d0 = (d0 + D) >>> 0
  }

  const result = new Uint8Array(16)
  const rv = new DataView(result.buffer)
  rv.setUint32(0, a0, true)
  rv.setUint32(4, b0, true)
  rv.setUint32(8, c0, true)
  rv.setUint32(12, d0, true)
  return result
}

/* -------------------------------------------------------------------------- */
/* SHA / HMAC（crypto.subtle）                                                 */
/* -------------------------------------------------------------------------- */

const SUBTLE_ALG: Record<string, string> = {
  MD5: 'MD5',
  SHA1: 'SHA-1',
  SHA256: 'SHA-256',
  SHA384: 'SHA-384',
  SHA512: 'SHA-512',
}

/** 计算普通哈希 → 大写 hex */
async function computeDigestHex(algorithm: HashAlgorithm, bytes: Uint8Array): Promise<string> {
  if (algorithm === 'MD5') {
    return toHex(md5Bytes(bytes))
  }
  const digest = await crypto.subtle.digest(SUBTLE_ALG[algorithm], bytes as BufferSource)
  return toHex(new Uint8Array(digest))
}

/** 计算 HMAC → 大写 hex（密钥 UTF-8，对齐 .NET HMAC*） */
async function computeHmacHex(algorithm: HashAlgorithm, bytes: Uint8Array, key: string): Promise<string> {
  if (algorithm === 'MD5') {
    // HMAC-MD5：自研（crypto.subtle 不支持 MD5）
    return toHex(hmacMd5(bytes, toUtf8(key)))
  }
  const cryptoKey = await crypto.subtle.importKey('raw', toUtf8(key) as BufferSource, { name: 'HMAC', hash: SUBTLE_ALG[algorithm] }, false, ['sign'])
  const signature = await crypto.subtle.sign('HMAC', cryptoKey, bytes as BufferSource)
  return toHex(new Uint8Array(signature))
}

/* -------------------------------------------------------------------------- */
/* 输出格式化（对齐旧版 CalculateHashAsync）                                    */
/* -------------------------------------------------------------------------- */

/** 对齐旧版：Hex → Replace("-").ToUpper/Lower；Base64 → 对 hex 字符串做 UTF-8→Base64 */
function formatOutput(hexHash: string, outputType: 'Hex' | 'Base64', uppercase: boolean): string {
  if (outputType === 'Hex') {
    return uppercase ? hexHash.toUpperCase() : hexHash.toLowerCase()
  }
  // Base64：对 hex 字符串做 UTF-8 编码再 Base64（旧版 Base64Helper.EncodeToBase64 的行为）
  const bytes = toUtf8(hexHash)
  let binary = ''
  for (const b of bytes) binary += String.fromCharCode(b)
  return btoa(binary)
}

/* -------------------------------------------------------------------------- */
/* HMAC-MD5（自研）                                                           */
/* -------------------------------------------------------------------------- */

function hmacMd5(data: Uint8Array, key: Uint8Array): Uint8Array {
  const blockSize = 64
  let k = key
  if (k.length > blockSize) k = md5Bytes(k)
  const paddedKey = new Uint8Array(blockSize)
  paddedKey.set(k)

  const inner = new Uint8Array(blockSize)
  const outer = new Uint8Array(blockSize)
  for (let i = 0; i < blockSize; i++) {
    inner[i] = paddedKey[i] ^ 0x36
    outer[i] = paddedKey[i] ^ 0x5c
  }

  const innerMsg = new Uint8Array(blockSize + data.length)
  innerMsg.set(inner)
  innerMsg.set(data, blockSize)
  const innerHash = md5Bytes(innerMsg)

  const outerMsg = new Uint8Array(blockSize + 16)
  outerMsg.set(outer)
  outerMsg.set(innerHash, blockSize)
  return md5Bytes(outerMsg)
}

/* -------------------------------------------------------------------------- */
/* 公开 API                                                                    */
/* -------------------------------------------------------------------------- */

export interface HashResult {
  md5: string
  sha1: string
  sha256: string
  /** 显示标签是 SHA384，但旧版这里存的是 SHA512 的结果（bug 照抄） */
  sha384: string
  /** 显示标签是 SHA512，但旧版这里存的是 SHA384 的结果（bug 照抄） */
  sha512: string
}

/** 计算所有算法的哈希（对齐旧版 TreatComputationQueueAsync，含 SHA384/SHA512 颠倒 bug） */
export async function computeAllHashes(
  text: string,
  secretKey: string,
  isHmac: boolean,
  outputType: 'Hex' | 'Base64',
  uppercase: boolean,
): Promise<HashResult> {
  if (!text || (isHmac && !secretKey)) {
    return { md5: '', sha1: '', sha256: '', sha384: '', sha512: '' }
  }
  const bytes = toUtf8(text)

  const [md5, sha1, sha256, sha384, sha512] = await Promise.all([
    isHmac ? computeHmacHex('MD5', bytes, secretKey) : computeDigestHex('MD5', bytes),
    isHmac ? computeHmacHex('SHA1', bytes, secretKey) : computeDigestHex('SHA1', bytes),
    isHmac ? computeHmacHex('SHA256', bytes, secretKey) : computeDigestHex('SHA256', bytes),
    isHmac ? computeHmacHex('SHA384', bytes, secretKey) : computeDigestHex('SHA384', bytes),
    isHmac ? computeHmacHex('SHA512', bytes, secretKey) : computeDigestHex('SHA512', bytes),
  ])

  const f = (h: string) => formatOutput(h, outputType, uppercase)
  return {
    md5: f(md5),
    sha1: f(sha1),
    sha256: f(sha256),
    // 旧版 bug：SHA348 = sha512CalculationTask、SHA512 = sha348CalculationTask
    sha384: f(sha512),
    sha512: f(sha384),
  }
}
