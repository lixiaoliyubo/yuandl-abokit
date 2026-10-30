/**
 * 签名 / JWT 非对称签名能力层。
 *
 * 宿主可用 → `native.Signature*` / `native.JwtSign`（System.Security.Cryptography）；
 * 否则 → WebCrypto `crypto.subtle`。两条路径行为对齐：
 * - 密钥格式：PKCS#8 / SPKI / JWK 三种全支持；RSA PKCS#1（BEGIN RSA PRIVATE/PUBLIC KEY）
 *   与 EC SEC1（BEGIN EC PRIVATE KEY）在 Web 侧做 DER 包装转成 pkcs8/spki 再导入；
 * - RSA 签名 SHA-256，PSS salt 长度 = 摘要长度（32）；
 * - ECDSA：签名工具页输出 **DER**（与宿主一致，padding 标 "asn1"）；JWT 页输出 **裸 r||s**
 *   （JWS RFC 7515 要求，WebCrypto 原生即此格式）；
 * - 验签自动尝试多方案（RSA: PSS → PKCS#1；ECDSA: DER → 裸 r||s），报告命中项。
 */
import { hostApi } from '@/api/host'
import type { SignatureKeyPairDto } from '@/types/host'
import { isHostAvailable } from '@/api/web/fs'

/** 密钥对生成请求 */
export interface GenerateKeyPairRequest {
  /** "rsa" 或 "ec" */
  algo: 'rsa' | 'ec'
  /** RSA 位长（2048/3072/4096） */
  rsaKeySize?: number
  /** EC 曲线（P-256/P-384/P-521） */
  ecCurve?: string
}

/** 签名结果 */
export interface SignatureSignOutcome {
  signatureBase64: string
  signatureHex: string
  keyInfo: string
  padding: string
}

/** 验签结果 */
export interface SignatureVerifyOutcome {
  valid: boolean
  matched: string
  tried: string[]
}

/** JWT 签名结果（与 `JwtSignResultDto` 同构） */
export interface JwtSignOutcome {
  signature: string
  algorithm: string
  keyInfo: string
}

/* -------------------------------------------------------------------------- */
/* DER 编解码（PKCS#1/SEC1 → PKCS#8/SPKI 包装、ECDSA DER ↔ 裸 r||s）              */
/* -------------------------------------------------------------------------- */

/** 编码 DER 长度段（短 form / 长 form） */
function derLen(len: number): number[] {
  if (len < 0x80) {
    return [len]
  }

  const bytes: number[] = []
  let value = len
  while (value > 0) {
    bytes.unshift(value & 0xff)
    value >>= 8
  }

  return [0x80 | bytes.length, ...bytes]
}

/** DER 片段：数字或嵌套数组（构造时自然嵌套，最终拍平） */
type DerInput = number | number[]

/** 递归拍平 */
function flattenDer(items: readonly DerInput[]): number[] {
  return items.flatMap((item) => (Array.isArray(item) ? flattenDer(item) : [item]))
}

/** TLV：tag + len + 内容 */
function derTlv(tag: number, content: readonly DerInput[]): number[] {
  const body = flattenDer(content)
  return [tag, ...derLen(body.length), ...body]
}

const derSequence = (content: readonly DerInput[]): number[] => derTlv(0x30, content)
const derInteger = (content: readonly DerInput[]): number[] => derTlv(0x02, content)
const derOctet = (content: readonly DerInput[]): number[] => derTlv(0x04, content)
const derBitString = (content: readonly DerInput[]): number[] => derTlv(0x03, content)
const derNull = (): number[] => [0x05, 0x00]

const OID_RSA = [0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 0x01, 0x01, 0x01]
const OID_EC_PUBLIC_KEY = [0x2a, 0x86, 0x48, 0xce, 0x3d, 0x02, 0x01]

/** Uint8Array → BufferSource（TS 5.7 起泛型 ArrayBufferLike 与 DOM BufferSource 不兼容，统一复制一层） */
function buf(bytes: Uint8Array): ArrayBuffer {
  const out = new ArrayBuffer(bytes.byteLength)
  new Uint8Array(out).set(bytes)
  return out
}

/** 读一个 TLV，返回内容与下一个偏移 */
function readTlv(bytes: Uint8Array, offset: number): { content: Uint8Array; next: number } {
  let len = bytes[offset + 1]!
  let header = 2
  if (len & 0x80) {
    const count = len & 0x7f
    len = 0
    for (let index = 0; index < count; index++) {
      len = (len << 8) | bytes[offset + 2 + index]!
    }

    header = 2 + count
  }

  return { content: bytes.slice(offset + header, offset + header + len), next: offset + header + len }
}

/** RSA PKCS#1 私钥 → PKCS#8（外层包 Version + AlgorithmIdentifier + OCTET STRING） */
function rsaPkcs1ToPkcs8(pkcs1: Uint8Array): Uint8Array {
  return Uint8Array.from(
    derSequence([derInteger([0]), derSequence([derTlv(0x06, OID_RSA), derNull()]), derOctet([...pkcs1])]),
  )
}

/** RSA PKCS#1 公钥 → SPKI */
function rsaPkcs1ToSpki(pkcs1: Uint8Array): Uint8Array {
  return Uint8Array.from(
    derSequence([derSequence([derTlv(0x06, OID_RSA), derNull()]), derBitString([0, ...pkcs1])]),
  )
}

/** EC SEC1 私钥 → PKCS#8（曲线 OID 从 SEC1 的 [0] 上下文标签里取） */
function ecSec1ToPkcs8(sec1: Uint8Array): Uint8Array {
  // SEC1 = SEQUENCE { INTEGER 1, OCTETSTRING d, [0] OID curve, [1] BITSTRING pubkey }
  const outer = readTlv(sec1, 0)
  const base = outer.content.byteOffset - sec1.byteOffset
  let cursor = 0
  let curveOid: number[] | null = null
  while (cursor < outer.content.length) {
    const tag = sec1[base + cursor]!
    const { content, next } = readTlv(sec1, base + cursor)
    if (tag === 0xa0) {
      // [0] 内是一个 OID TLV
      curveOid = [...readTlv(content, 0).content]
    }

    cursor = next - base
  }

  if (!curveOid) {
    throw new Error('EC PRIVATE KEY 缺少曲线 OID')
  }

  return Uint8Array.from(
    derSequence([
      derInteger([0]),
      derSequence([derTlv(0x06, OID_EC_PUBLIC_KEY), derTlv(0x06, curveOid)]),
      derOctet([...sec1.slice(0)]),
    ]),
  )
}

/** 裸 r||s → ASN.1/DER ECDSA-Sig-Value（签名工具页输出格式，与宿主一致） */
function derFromRaw(raw: Uint8Array): Uint8Array {
  const half = raw.length / 2
  /** 单分量 → DER INTEGER 内容字节（去前导 0，最高位为 1 时补 0x00） */
  const toInteger = (part: Uint8Array): number[] => {
    let start = 0
    while (start < part.length - 1 && part[start] === 0) {
      start += 1
    }

    const value = [...part.slice(start)]
    if (value[0]! & 0x80) {
      value.unshift(0)
    }

    return value
  }

  return Uint8Array.from(derSequence([derInteger(toInteger(raw.slice(0, half))), derInteger(toInteger(raw.slice(half)))]))
}

/** DER → 裸 r||s（WebCrypto 验签要求裸格式），左填充到坐标长度 */
function rawFromDer(der: Uint8Array, coordLen: number): Uint8Array {
  const outer = readTlv(der, 0)
  const first = readTlv(outer.content, 0)
  const second = readTlv(outer.content, first.next)
  /** 左侧补 0 到曲线坐标长度（DER 的 INTEGER 不保留定长） */
  const pad = (value: Uint8Array): Uint8Array => {
    const out = new Uint8Array(coordLen)
    out.set(value.slice(-coordLen), coordLen - Math.min(value.length, coordLen))
    return out
  }

  const r = pad(first.content)
  const s = pad(second.content)
  const raw = new Uint8Array(coordLen * 2)
  raw.set(r, 0)
  raw.set(s, coordLen)
  return raw
}

/** 是否为合法 DER ECDSA 签名（SEQUENCE 开头且恰好含两个 INTEGER 子元素） */
function looksLikeDer(bytes: Uint8Array): boolean {
  if (bytes[0] !== 0x30) {
    return false
  }

  try {
    const outer = readTlv(bytes, 0)
    if (outer.next !== bytes.length) {
      return false
    }

    const first = readTlv(outer.content, 0)
    return first.content.length > 0 && outer.content[first.next] === 0x02
  } catch {
    return false
  }
}

/* -------------------------------------------------------------------------- */
/* 密钥导入（JWK / PEM 全格式）                                                 */
/* -------------------------------------------------------------------------- */

const NAMED_CURVES = ['P-256', 'P-384', 'P-521'] as const
type NamedCurve = (typeof NAMED_CURVES)[number]

const CURVE_BITS: Record<NamedCurve, number> = { 'P-256': 256, 'P-384': 384, 'P-521': 521 }

const HASH_BY_BITS: Record<number, 'SHA-256' | 'SHA-384' | 'SHA-512'> = {
  256: 'SHA-256',
  384: 'SHA-384',
  512: 'SHA-512',
}

/** PEM 解体：armor 之间的 Base64 → 字节 */
function pemBody(text: string): Uint8Array {
  const start = text.indexOf('\n', text.indexOf('-----'))
  const end = text.indexOf('-----END')
  const base64 = text.slice(start + 1, end).trim()
  const binary = atob(base64)
  const bytes = new Uint8Array(binary.length)
  for (let index = 0; index < binary.length; index++) {
    bytes[index] = binary.charCodeAt(index)
  }

  return bytes
}

interface ParsedPem {
  label: string
  bytes: Uint8Array
}

/** 识别 PEM 块类型 */
function parsePem(text: string): ParsedPem {
  if (!text.includes('-----BEGIN')) {
    throw new Error('密钥格式无法识别（支持 JWK / PEM：PKCS#8、SPKI、RSA PKCS#1、EC SEC1）')
  }

  for (const [label, prefix] of [
    ['PRIVATE KEY', 'BEGIN PRIVATE KEY'],
    ['RSA PRIVATE KEY', 'BEGIN RSA PRIVATE KEY'],
    ['EC PRIVATE KEY', 'BEGIN EC PRIVATE KEY'],
    ['PUBLIC KEY', 'BEGIN PUBLIC KEY'],
    ['RSA PUBLIC KEY', 'BEGIN RSA PUBLIC KEY'],
  ] as const) {
    if (text.includes(prefix)) {
      return { label, bytes: pemBody(text) }
    }
  }

  throw new Error('不支持的 PEM 块类型')
}

/** JWK JSON → WebCrypto JWK 对象（去掉多余字段） */
function parseJwk(text: string): JsonWebKey {
  const value: unknown = JSON.parse(text)
  if (value === null || typeof value !== 'object' || Array.isArray(value)) {
    throw new Error('JWK 必须是 JSON 对象')
  }

  const raw = value as Record<string, unknown>
  if (!raw.kty) {
    throw new Error('JWK 缺少 kty 字段')
  }

  const jwk: JsonWebKey = { kty: String(raw.kty) }
  for (const field of ['n', 'e', 'd', 'p', 'q', 'dp', 'dq', 'qi', 'crv', 'x', 'y']) {
    if (typeof raw[field] === 'string') {
      ;(jwk as Record<string, unknown>)[field] = raw[field]
    }
  }

  return jwk
}

/** RSA JWK 的模长（位） */
function rsaBits(jwk: JsonWebKey): number {
  const n = jwk.n ?? ''
  const pad = n.length % 4 === 0 ? '' : '='.repeat(4 - (n.length % 4))
  const binary = atob(n.replace(/-/g, '+').replace(/_/g, '/') + pad)
  let first = 0
  while (first < binary.length - 1 && binary.charCodeAt(first) === 0) {
    first += 1
  }

  return (binary.length - first) * 8
}

/** RSA 私钥导入（JWK / PKCS#8 / PKCS#1）。alg 决定能做哪类 RSA 运算，换 padding 必须换算法重导。 */
async function importRsaPrivateKey(text: string, alg: RsaHashedImportParams, usages: KeyUsage[]): Promise<CryptoKey> {
  const trimmed = text.trimStart()
  if (trimmed.startsWith('{')) {
    const jwk = parseJwk(text)
    if (jwk.kty !== 'RSA') {
      throw new Error('不是 RSA JWK')
    }

    return crypto.subtle.importKey('jwk', jwk, alg, true, usages)
  }

  const pem = parsePem(text)
  if (pem.label === 'RSA PRIVATE KEY') {
    return crypto.subtle.importKey('pkcs8', buf(rsaPkcs1ToPkcs8(pem.bytes)), alg, true, usages)
  }

  if (pem.label === 'PRIVATE KEY') {
    return crypto.subtle.importKey('pkcs8', buf(pem.bytes), alg, true, usages)
  }

  throw new Error('不是 RSA 私钥')
}

/** EC 私钥导入（JWK / PKCS#8 / SEC1），曲线未知时逐条试 */
async function importEcPrivateKey(text: string, usages: KeyUsage[]): Promise<{ key: CryptoKey; curve: NamedCurve }> {
  const trimmed = text.trimStart()
  if (trimmed.startsWith('{')) {
    const jwk = parseJwk(text)
    if (jwk.kty !== 'EC') {
      throw new Error('不是 EC JWK')
    }

    const curve = (NAMED_CURVES as readonly string[]).includes(String(jwk.crv)) ? (jwk.crv as NamedCurve) : 'P-256'
    return { key: await crypto.subtle.importKey('jwk', jwk, { name: 'ECDSA', namedCurve: curve }, true, usages), curve }
  }

  const pem = parsePem(text)
  if (pem.label !== 'EC PRIVATE KEY' && pem.label !== 'PRIVATE KEY') {
    throw new Error('不是 EC 私钥')
  }

  const bytes = pem.label === 'EC PRIVATE KEY' ? ecSec1ToPkcs8(pem.bytes) : pem.bytes
  for (const curve of NAMED_CURVES) {
    try {
      return { key: await crypto.subtle.importKey('pkcs8', buf(bytes), { name: 'ECDSA', namedCurve: curve }, true, usages), curve }
    } catch {
      // 换下一条曲线
    }
  }

  throw new Error('私钥无法解析为 EC 密钥')
}

/** 导入公钥：先 RSA 后 EC。alg 决定能做哪类 RSA 运算。 */
async function importPublicKey(text: string, alg: RsaHashedImportParams, usages: KeyUsage[]): Promise<{ key: CryptoKey; kind: 'rsa' | 'ec'; curve: NamedCurve | null }> {
  const trimmed = text.trimStart()
  if (trimmed.startsWith('{')) {
    const jwk = parseJwk(text)
    if (jwk.kty === 'RSA') {
      return { key: await crypto.subtle.importKey('jwk', jwk, alg, true, usages), kind: 'rsa', curve: null }
    }

    const curve = (NAMED_CURVES as readonly string[]).includes(String(jwk.crv)) ? (jwk.crv as NamedCurve) : 'P-256'
    return { key: await crypto.subtle.importKey('jwk', jwk, { name: 'ECDSA', namedCurve: curve }, true, usages), kind: 'ec', curve }
  }

  const pem = parsePem(text)
  if (pem.label === 'RSA PUBLIC KEY') {
    return { key: await crypto.subtle.importKey('spki', buf(rsaPkcs1ToSpki(pem.bytes)), alg, true, usages), kind: 'rsa', curve: null }
  }

  if (pem.label === 'PUBLIC KEY') {
    try {
      return { key: await crypto.subtle.importKey('spki', buf(pem.bytes), alg, true, usages), kind: 'rsa', curve: null }
    } catch {
      for (const curve of NAMED_CURVES) {
        try {
          return { key: await crypto.subtle.importKey('spki', buf(pem.bytes), { name: 'ECDSA', namedCurve: curve }, true, usages), kind: 'ec', curve }
        } catch {
          // 换下一条曲线
        }
      }

      throw new Error('公钥无法解析')
    }
  }

  throw new Error('公钥不能是私钥 PEM')
}

/* -------------------------------------------------------------------------- */
/* PEM 输出                                                                     */
/* -------------------------------------------------------------------------- */

/** DER 字节 → PEM（64 字符折行） */
function toPem(bytes: Uint8Array, label: string): string {
  let base64 = btoa([...bytes].map((byte) => String.fromCharCode(byte)).join(''))
  base64 = base64.replace(/(.{64})/g, '$1\n')
  return `-----BEGIN ${label}-----\n${base64}\n-----END ${label}-----`
}

/* -------------------------------------------------------------------------- */
/* 对外 API                                                                     */
/* -------------------------------------------------------------------------- */

/**
 * 生成密钥对（RSA 2048/3072/4096 或 EC P-256/384/521），输出 PKCS#8/SPKI PEM 与 JWK。
 */
export async function signatureGenerateKeyPair(request: GenerateKeyPairRequest): Promise<SignatureKeyPairDto> {
  if (isHostAvailable()) {
    return hostApi.native.signatureGenerateKeyPair({
      algo: request.algo,
      rsaKeySize: request.rsaKeySize ?? 2048,
      ecCurve: request.ecCurve ?? 'P-256',
    })
  }

  if (request.algo === 'rsa') {
    const size = request.rsaKeySize ?? 2048
    if (![2048, 3072, 4096].includes(size)) {
      throw new Error('rsaKeySize 必须是 2048/3072/4096')
    }

    const pair = await crypto.subtle.generateKey(
      { name: 'RSASSA-PKCS1-v1_5', modulusLength: size, publicExponent: new Uint8Array([1, 0, 1]), hash: 'SHA-256' },
      true,
      ['sign', 'verify'],
    )
    const pkcs8 = await crypto.subtle.exportKey('pkcs8', pair.privateKey)
    const spki = await crypto.subtle.exportKey('spki', pair.publicKey)
    const privateJwk = await crypto.subtle.exportKey('jwk', pair.privateKey)
    const publicJwk = await crypto.subtle.exportKey('jwk', pair.publicKey)
    return {
      algo: 'RSA',
      privatePem: toPem(new Uint8Array(pkcs8), 'PRIVATE KEY'),
      publicPem: toPem(new Uint8Array(spki), 'PUBLIC KEY'),
      privateJwk: JSON.stringify(pickRsaJwk(privateJwk)),
      publicJwk: JSON.stringify(pickRsaJwk(publicJwk)),
    }
  }

  const curve = (NAMED_CURVES as readonly string[]).includes(request.ecCurve ?? '') ? (request.ecCurve as NamedCurve) : 'P-256'
  const pair = await crypto.subtle.generateKey({ name: 'ECDSA', namedCurve: curve }, true, ['sign', 'verify'])
  const pkcs8 = await crypto.subtle.exportKey('pkcs8', pair.privateKey)
  const spki = await crypto.subtle.exportKey('spki', pair.publicKey)
  const privateJwk = await crypto.subtle.exportKey('jwk', pair.privateKey)
  const publicJwk = await crypto.subtle.exportKey('jwk', pair.publicKey)
  return {
    algo: 'EC',
    privatePem: toPem(new Uint8Array(pkcs8), 'PRIVATE KEY'),
    publicPem: toPem(new Uint8Array(spki), 'PUBLIC KEY'),
    privateJwk: JSON.stringify(pickEcJwk(privateJwk)),
    publicJwk: JSON.stringify(pickEcJwk(publicJwk)),
  }
}

/** RSA JWK 只保留参数字段（对齐宿主输出形状） */
function pickRsaJwk(jwk: JsonWebKey): Record<string, string> {
  const out: Record<string, string> = { kty: 'RSA' }
  for (const field of ['n', 'e', 'd', 'p', 'q', 'dp', 'dq', 'qi']) {
    const value = (jwk as Record<string, unknown>)[field]
    if (typeof value === 'string') {
      out[field] = value
    }
  }

  return out
}

/** EC JWK 只保留参数字段 */
function pickEcJwk(jwk: JsonWebKey): Record<string, string> {
  const out: Record<string, string> = { kty: 'EC' }
  for (const field of ['crv', 'x', 'y', 'd']) {
    const value = (jwk as Record<string, unknown>)[field]
    if (typeof value === 'string') {
      out[field] = value
    }
  }

  return out
}

/**
 * 对数据签名（SHA-256）。RSA padding 二选一；ECDSA 输出 DER（对齐宿主）。
 */
export async function signatureSign(request: { privateKey: string; dataBase64: string; padding: 'pss' | 'pkcs1' }): Promise<SignatureSignOutcome> {
  if (isHostAvailable()) {
    return hostApi.native.signatureSign(request)
  }

  const data = base64ToBytes(request.dataBase64)
  if (request.padding !== 'pkcs1') {
    // RSA-PSS（默认路径）
    try {
      const key = await importRsaPrivateKey(request.privateKey, { name: 'RSA-PSS', hash: 'SHA-256' }, ['sign'])
      const signature = new Uint8Array(await crypto.subtle.sign({ name: 'RSA-PSS', saltLength: 32 }, key, buf(data)))
      return {
        signatureBase64: bytesToBase64(signature),
        signatureHex: bytesToHex(signature),
        keyInfo: `RSA-${await rsaKeyBits(key)}`,
        padding: 'pss',
      }
    } catch {
      // RSA 导入失败 → 落到下面的 EC / pkcs1 分支
    }
  }

  // RSA-PKCS1 或 EC：先试 pkcs1（若真是 RSA key），失败按 EC
  try {
    const key = await importRsaPrivateKey(request.privateKey, { name: 'RSASSA-PKCS1-v1_5', hash: 'SHA-256' }, ['sign'])
    const signature = new Uint8Array(await crypto.subtle.sign({ name: 'RSASSA-PKCS1-v1_5' }, key, buf(data)))
    return {
      signatureBase64: bytesToBase64(signature),
      signatureHex: bytesToHex(signature),
      keyInfo: `RSA-${await rsaKeyBits(key)}`,
      padding: 'pkcs1',
    }
  } catch {
    const { key } = await importEcPrivateKey(request.privateKey, ['sign'])
    const signature = new Uint8Array(await crypto.subtle.sign({ name: 'ECDSA', hash: 'SHA-256' }, key, buf(data)))
    const curve = await ecCurveOf(key)
    const der = derFromRaw(signature)
    return {
      signatureBase64: bytesToBase64(der),
      signatureHex: bytesToHex(der),
      keyInfo: `ECDSA-${CURVE_BITS[curve]}`,
      padding: 'asn1',
    }
  }
}

/**
 * 验签：RSA 试 PSS → PKCS#1；ECDSA 试 DER → 裸 r||s。报告命中方案与尝试列表。
 */
export async function signatureVerify(request: { publicKey: string; dataBase64: string; signatureBase64: string }): Promise<SignatureVerifyOutcome> {
  if (isHostAvailable()) {
    return hostApi.native.signatureVerify(request)
  }

  const data = base64ToBytes(request.dataBase64)
  const signature = base64ToBytes(request.signatureBase64)
  const tried: string[] = []

  // RSA：两种 padding 各自导入对应算法（WebCrypto 的 key 不能跨算法复用）
  for (const name of ['pss', 'pkcs1'] as const) {
    try {
      const { key, kind, curve } = await importPublicKey(
        request.publicKey,
        name === 'pss' ? { name: 'RSA-PSS', hash: 'SHA-256' } : { name: 'RSASSA-PKCS1-v1_5', hash: 'SHA-256' },
        ['verify'],
      )
      if (kind !== 'rsa') {
        // 公钥不是 RSA：跳出 RSA 循环走 EC 分支
        tried.length = 0
        const coordLen = Math.ceil(CURVE_BITS[curve ?? (await ecCurveOf(key))] / 8)
        return verifyEcdsa(key, signature, data, coordLen, looksLikeDer(signature))
      }

      tried.push(`rsa-${name}`)
      const algorithm: RsaPssParams | AlgorithmIdentifier =
        name === 'pss' ? { name: 'RSA-PSS', saltLength: 32 } : { name: 'RSASSA-PKCS1-v1_5' }
      if (await crypto.subtle.verify(algorithm, key, buf(signature), buf(data))) {
        return { valid: true, matched: `rsa-${name}`, tried }
      }
    } catch {
      // 该 padding 导入失败（例如公钥是 EC）→ 试下一个
    }
  }

  // EC：先试 DER（WebCrypto 要裸格式，先转），失败按裸格式再试
  try {
    const { key, curve } = await importEcPublicKey(request.publicKey, ['verify'])
    const coordLen = Math.ceil(CURVE_BITS[curve] / 8)
    return verifyEcdsa(key, signature, data, coordLen, looksLikeDer(signature))
  } catch {
    return { valid: false, matched: '', tried }
  }
}

/** EC 公钥导入（JWK / SPKI），曲线未知时逐条试 */
async function importEcPublicKey(text: string, usages: KeyUsage[]): Promise<{ key: CryptoKey; curve: NamedCurve }> {
  const trimmed = text.trimStart()
  if (trimmed.startsWith('{')) {
    const jwk = parseJwk(text)
    if (jwk.kty !== 'EC') {
      throw new Error('不是 EC JWK')
    }

    const curve = (NAMED_CURVES as readonly string[]).includes(String(jwk.crv)) ? (jwk.crv as NamedCurve) : 'P-256'
    return { key: await crypto.subtle.importKey('jwk', jwk, { name: 'ECDSA', namedCurve: curve }, true, usages), curve }
  }

  const pem = parsePem(text)
  if (pem.label !== 'PUBLIC KEY') {
    throw new Error('不是 EC 公钥')
  }

  for (const curve of NAMED_CURVES) {
    try {
      return { key: await crypto.subtle.importKey('spki', buf(pem.bytes), { name: 'ECDSA', namedCurve: curve }, true, usages), curve }
    } catch {
      // 换下一条曲线
    }
  }

  throw new Error('公钥无法解析为 EC 密钥')
}

/** ECDSA 验签（DER 输入先转裸 r||s），返回结果并把尝试列表带上 */
async function verifyEcdsa(key: CryptoKey, signature: Uint8Array, data: Uint8Array, coordLen: number, isDerInput: boolean): Promise<SignatureVerifyOutcome> {
  const tried = [isDerInput ? 'ecdsa-asn1' : 'ecdsa-raw']
  const raw = isDerInput ? rawFromDer(signature, coordLen) : signature
  if (await crypto.subtle.verify({ name: 'ECDSA', hash: 'SHA-256' }, key, buf(raw), buf(data))) {
    return { valid: true, matched: isDerInput ? 'ecdsa-asn1' : 'ecdsa-raw', tried }
  }

  if (isDerInput && signature.length === coordLen * 2) {
    tried.push('ecdsa-raw')
  }

  return { valid: false, matched: '', tried }
}

/**
 * JWT 非对称签名（RS/PS/ES；HS* 走 `utils/jwt.ts` 不经过这里）。遵循 RFC 7515：
 * RS* PKCS#1 v1.5、PS* PSS（salt=摘要长）、ES* 裸 r||s。签名 Base64URL 无填充。
 */
export async function jwtSign(request: { signingInput: string; algorithm: string; privateKey: string }): Promise<JwtSignOutcome> {
  if (isHostAvailable()) {
    return hostApi.native.jwtSign(request)
  }

  const name = request.algorithm.trim().toUpperCase()
  const match = /^(RS|PS|ES)(256|384|512)$/.exec(name)
  if (!match) {
    throw new Error(`不支持的算法: ${request.algorithm}`)
  }

  const bits = Number(match[2])
  const hash = HASH_BY_BITS[bits]!
  const input = new TextEncoder().encode(request.signingInput)
  if (match[1] === 'ES') {
    const curve = (bits === 384 ? 'P-384' : bits === 512 ? 'P-521' : 'P-256') as NamedCurve
    const { key } = await importPrivateKeyForCurve(request.privateKey, curve)
    const raw = new Uint8Array(await crypto.subtle.sign({ name: 'ECDSA', hash }, key, buf(input)))
    return { signature: base64Url(raw), algorithm: name, keyInfo: `ECDSA-${curve}` }
  }

  const algorithm: RsaPssParams | AlgorithmIdentifier =
    match[1] === 'PS' ? { name: 'RSA-PSS', saltLength: bits / 8 } : { name: 'RSASSA-PKCS1-v1_5' }
  const key = await importRsaPrivateKey(
    request.privateKey,
    match[1] === 'PS' ? { name: 'RSA-PSS', hash } : { name: 'RSASSA-PKCS1-v1_5', hash },
    ['sign'],
  )
  const bits0 = await rsaKeyBits(key)
  if (bits0 < 2048) {
    throw new Error(`RSA 密钥 ${bits0} 位太短（JWA 要求 ≥2048）`)
  }

  const signature = new Uint8Array(await crypto.subtle.sign(algorithm, key, buf(input)))
  return { signature: base64Url(signature), algorithm: name, keyInfo: `RSA-${bits0}` }
}

/** JWT ES：导入 EC 私钥并校验曲线匹配 */
async function importPrivateKeyForCurve(text: string, curve: NamedCurve): Promise<{ key: CryptoKey }> {
  const imported = await importEcPrivateKey(text, ['sign'])
  if (imported.curve !== curve) {
    throw new Error(`曲线不匹配：算法需要 ${curve}，密钥是 ${imported.curve}`)
  }

  return { key: imported.key }
}

/* -------------------------------------------------------------------------- */
/* 小工具                                                                       */
/* -------------------------------------------------------------------------- */

function base64ToBytes(base64: string): Uint8Array {
  const binary = atob(base64)
  const bytes = new Uint8Array(binary.length)
  for (let index = 0; index < binary.length; index++) {
    bytes[index] = binary.charCodeAt(index)
  }

  return bytes
}

/** 字节 → Base64（小数据量场景，逐字节拼接即可） */
function bytesToBase64(bytes: Uint8Array): string {
  let binary = ''
  for (const byte of bytes) {
    binary += String.fromCharCode(byte)
  }

  return btoa(binary)
}

/** 字节 → 小写十六进制串（指纹展示用） */
function bytesToHex(bytes: Uint8Array): string {
  return [...bytes].map((byte) => byte.toString(16).padStart(2, '0')).join('')
}

/** 字节 → Base64URL（JWT 的 header / payload 编码用，去 padding） */
function base64Url(bytes: Uint8Array): string {
  return bytesToBase64(bytes).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '')
}

/** RSA CryptoKey 的模长（经 JWK 中转） */
async function rsaKeyBits(key: CryptoKey): Promise<number> {
  const jwk = await crypto.subtle.exportKey('jwk', key)
  return rsaBits(jwk)
}

/** EC CryptoKey 的曲线（经 JWK 中转） */
async function ecCurveOf(key: CryptoKey): Promise<NamedCurve> {
  const jwk = await crypto.subtle.exportKey('jwk', key)
  const crv = String((jwk as Record<string, unknown>).crv ?? 'P-256')
  return (NAMED_CURVES as readonly string[]).includes(crv) ? (crv as NamedCurve) : 'P-256'
}
