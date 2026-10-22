/**
 * 哈希生成器 —— MD5 / SHA1 / SHA256 / SHA384 / SHA512（普通 + HMAC）
 * ----------------------------------------------------------------------------
 * - SHA 系列 + HMAC 用浏览器原生 `crypto.subtle`，与 .NET 输出逐字节一致；
 * - **MD5 需自研**（crypto.subtle 不支持），纯 JS 实现 RFC 1321；
 * - Base64 输出是**对 hex 字符串**做 UTF-8 → Base64（历史行为，非对哈希字节）；
 * - 🔴 保留历史行为：`SHA348`（SHA384 显示）与 `SHA512` 的赋值**颠倒**了。
 */

export type HashAlgorithm = 'MD5' | 'SHA1' | 'SHA256' | 'SHA384' | 'SHA512'

const textEncoder = new TextEncoder()

/* -------------------------------------------------------------------------- */
/* CRC32（校验和，与 zlib / .NET System.IO.Hashing.Crc32 一致）                  */
/* -------------------------------------------------------------------------- */

/** 预计算查表：多项式 0xEDB88320（反射形式），256 项只算一次 */
const CRC32_TABLE = (() => {
  const table = new Uint32Array(256)
  for (let i = 0; i < 256; i++) {
    let c = i
    for (let k = 0; k < 8; k++) {
      c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1
    }
    table[i] = c >>> 0
  }
  return table
})()

/** 计算 CRC32，返回 8 位大写 hex */
export function crc32Hex(bytes: Uint8Array): string {
  let crc = 0xffffffff
  for (let i = 0; i < bytes.length; i++) {
    crc = CRC32_TABLE[(crc ^ bytes[i]) & 0xff] ^ (crc >>> 8)
  }
  return ((crc ^ 0xffffffff) >>> 0).toString(16).padStart(8, '0').toUpperCase()
}

/** 文本的 CRC32（UTF-8 字节） */
export function crc32OfText(text: string): string {
  return crc32Hex(textEncoder.encode(text))
}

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
/* 输出格式化                                                                  */
/* -------------------------------------------------------------------------- */

/** Hex → 大小写转换；Base64 → 对 hex 字符串做 UTF-8→Base64 */
function formatOutput(hexHash: string, outputType: 'Hex' | 'Base64', uppercase: boolean): string {
  if (outputType === 'Hex') {
    return uppercase ? hexHash.toUpperCase() : hexHash.toLowerCase()
  }
  // Base64：对 hex 字符串做 UTF-8 编码再 Base64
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
  /** 历史行为：该字段存的是 SHA512 的结果 */
  sha384: string
  /** 历史行为：该字段存的是 SHA384 的结果 */
  sha512: string
}

/** 计算所有算法的哈希（含 SHA384/SHA512 颠倒的历史行为） */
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
    // 历史行为：SHA384 字段取 SHA512 结果、SHA512 字段取 SHA384 结果
    sha384: f(sha512),
    sha512: f(sha384),
  }
}

/* -------------------------------------------------------------------------- */
/* 字节级哈希（用于文件 / 二进制，不做文本格式化）                              */
/* -------------------------------------------------------------------------- */

/** 单条哈希结果（全小写 hex + CRC32），供「哈希对比表」使用 */
export interface ByteHashResult {
  md5: string
  sha1: string
  sha256: string
  sha384: string
  sha512: string
  crc32: string
  /** 输入字节数 */
  size: number
  /** 计算耗时（毫秒） */
  elapsed: number
}

/**
 * 对**字节**计算全套哈希。
 * 与 `computeAllHashes` 的区别：这里不做 Base64 包装、不颠倒 SHA384/512
 * （对比表要的是能拿去和官网/校验和比对的标准值）。
 */
export async function computeByteHashes(bytes: Uint8Array): Promise<ByteHashResult> {
  const started = performance.now()
  const [md5, sha1, sha256, sha384, sha512] = await Promise.all([
    computeDigestHex('MD5', bytes),
    computeDigestHex('SHA1', bytes),
    computeDigestHex('SHA256', bytes),
    computeDigestHex('SHA384', bytes),
    computeDigestHex('SHA512', bytes),
  ])
  return {
    md5,
    sha1,
    sha256,
    sha384,
    sha512,
    crc32: crc32Hex(bytes),
    size: bytes.length,
    elapsed: Math.round((performance.now() - started) * 10) / 10,
  }
}

/** 文本 → 字节级全套哈希 */
export async function computeTextByteHashes(text: string): Promise<ByteHashResult> {
  return computeByteHashes(toUtf8(text))
}

/* -------------------------------------------------------------------------- */
/* 哈希校验（粘贴一段已知哈希，判断与算出来的是否一致）                          */
/* -------------------------------------------------------------------------- */

export type HashMatchKind = 'md5' | 'sha1' | 'sha256' | 'sha384' | 'sha512' | 'crc32' | 'unknown'

/** 按长度猜算法（hex 长度是唯一可靠信号） */
export function guessHashAlgorithm(value: string): HashMatchKind {
  const clean = value.trim().replace(/^0x/i, '')
  if (!/^[0-9a-f]+$/i.test(clean)) {
    return 'unknown'
  }
  switch (clean.length) {
    case 8:
      return 'crc32'
    case 32:
      return 'md5'
    case 40:
      return 'sha1'
    case 64:
      return 'sha256'
    case 96:
      return 'sha384'
    case 128:
      return 'sha512'
    default:
      return 'unknown'
  }
}

export interface HashCheckRow {
  algorithm: HashMatchKind
  /** 期望值（用户粘贴的） */
  expected: string
  /** 实际算出的值 */
  actual: string
  matched: boolean
}

/**
 * 校验一批粘贴进来的哈希。
 * 多行输入每行一条，按长度猜算法后与实算值比对（大小写不敏感）。
 */
export function checkHashes(expectedText: string, actual: ByteHashResult | null): HashCheckRow[] {
  if (!actual) {
    return []
  }
  const lines = expectedText
    .split(/\r?\n/)
    .map((line) => line.trim())
    .filter(Boolean)

  return lines.map((line) => {
    // 兼容 `sha256sum` 的 "hash  filename" 格式
    const token = line.split(/\s+/)[0]
    const algorithm = guessHashAlgorithm(token)
    const actualValue =
      algorithm === 'unknown' ? '' : String(actual[algorithm as keyof ByteHashResult] ?? '')
    return {
      algorithm,
      expected: token,
      actual: actualValue,
      matched: actualValue.length > 0 && actualValue.toLowerCase() === token.replace(/^0x/i, '').toLowerCase(),
    }
  })
}
