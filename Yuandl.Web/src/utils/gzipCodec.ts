/**
 * GZip 压缩 / 解压
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Yuandl.Extensions/Helpers/GZipHelper.cs`。
 *
 * ## 没有搬 C#：浏览器自带 gzip
 *
 * 旧版用 `System.IO.Compression.GZipStream`，前端用原生的
 * **`CompressionStream('gzip')` / `DecompressionStream('gzip')`** —— 零依赖。
 *
 * ## 判据是"互操作"，不是"逐字节"
 *
 * 压缩结果**不可能**逐字节相同：两者是不同的 deflate 实现，连 gzip 头里的 OS 字节都不同
 * （.NET 写 `H4sIAAAAAAAA`，浏览器写 `H4sIAAAAAAACA`）。
 * 所以验证方式是双向互操作：
 *   · 前端能否解开 **.NET 产出的** Base64（见 `tools/test-gzip.mjs`）
 *   · .NET 能否解开 **前端产出的** Base64（用 `tools/oracle-gzip` 的 `verify` 模式）
 *
 * ## 与旧版一致的行为
 *
 * 失败时**不抛异常**，而是返回占位串 `<非法的GZip数据>`（旧版就是这么做的，
 * 页面上直接把它当结果显示出来）。
 */

/** 失败占位串（与旧版逐字一致） */
export const INVALID_GZIP = '<非法的GZip数据>'

const textEncoder = new TextEncoder()
const textDecoder = new TextDecoder('utf-8')

function bytesToBase64(bytes: Uint8Array): string {
  let binary = ''
  // 分块拼接：一次展开几十万个参数会爆栈
  const chunkSize = 0x8000
  for (let offset = 0; offset < bytes.length; offset += chunkSize) {
    binary += String.fromCharCode(...bytes.subarray(offset, offset + chunkSize))
  }
  return btoa(binary)
}

function base64ToBytes(base64: string): Uint8Array {
  const binary = atob(base64)
  const bytes = new Uint8Array(binary.length)
  for (let i = 0; i < binary.length; i += 1) {
    bytes[i] = binary.charCodeAt(i)
  }
  return bytes
}

async function runStream(
  bytes: Uint8Array,
  transform: CompressionStream | DecompressionStream,
): Promise<Uint8Array> {
  // lib.dom 里 CompressionStream 是 TransformStream<BufferSource, Uint8Array>，
  // 与这里「字节进字节出」的用法在类型上不严格一致（运行期没问题），故显式收敛类型。
  const pipe = transform as unknown as TransformStream<Uint8Array, Uint8Array>
  const stream = new Blob([bytes as BlobPart]).stream().pipeThrough(pipe)
  return new Uint8Array(await new Response(stream).arrayBuffer())
}

/** 文本 → GZip → Base64 */
export async function gzipCompress(text: string): Promise<string> {
  const compressed = await runStream(textEncoder.encode(text), new CompressionStream('gzip'))
  return bytesToBase64(compressed)
}

/**
 * Base64（GZip 数据）→ 文本。
 *
 * @returns 失败时返回 {@link INVALID_GZIP}（与旧版一致，不抛异常）
 */
export async function gzipDecompress(base64: string): Promise<string> {
  if (base64 === '') {
    return ''
  }

  let bytes: Uint8Array
  try {
    bytes = base64ToBytes(base64)
  } catch {
    return INVALID_GZIP
  }

  try {
    const decompressed = await runStream(bytes, new DecompressionStream('gzip'))
    return textDecoder.decode(decompressed)
  } catch {
    return INVALID_GZIP
  }
}

/** 压缩率（旧版算的是 `(原文长度 - 密文长度) / 原文长度 * 100`，空串时为 NaN） */
export function compressionPercentage(sourceLength: number, resultLength: number): number | null {
  if (sourceLength === 0) {
    return null
  }
  return ((sourceLength - resultLength) / sourceLength) * 100
}
