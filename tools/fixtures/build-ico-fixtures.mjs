/**
 * ICO 转换：fixtures 生成
 * ----------------------------------------------------------------------------
 * 产出两个**确定性**文件（都不依赖时间/随机）：
 *   · `tools/fixtures/ico-input.png`     —— 8x8 RGBA 输入图（R 随 x、G 随 y、B 固定、A 全不透明）
 *   · `tools/fixtures/ico.fixtures.json` —— 用例表（下拉里的 7 个尺寸）
 *
 * 为什么要手工构造 PNG 而不是塞一张真图：
 *   ① 手写一次就固定下来，任何机器、任何时候生成的字节都完全一样（真图会随工具链变）；
 *   ② 8x8 足够小，放大到 256 也很快，但**内容随位置变化**，能暴露"缩放把所有像素抹平"这类错误
 *      （纯色图会让"缩放到 1x1 再放大"这种 bug 照样通过）。
 *
 * 运行：node tools/fixtures/build-ico-fixtures.mjs
 */

import { deflateSync } from 'node:zlib'
import { writeFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

const here = dirname(fileURLToPath(import.meta.url))

// ---- CRC32（PNG 每个 chunk 末尾都要） ----
const CRC_TABLE = (() => {
  const table = new Uint32Array(256)
  for (let n = 0; n < 256; n += 1) {
    let c = n
    for (let k = 0; k < 8; k += 1) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1
    table[n] = c >>> 0
  }
  return table
})()

function crc32(bytes) {
  let c = 0xffffffff
  for (const b of bytes) c = CRC_TABLE[(c ^ b) & 0xff] ^ (c >>> 8)
  return (c ^ 0xffffffff) >>> 0
}

function chunk(type, data) {
  const length = Buffer.alloc(4)
  length.writeUInt32BE(data.length, 0)
  const typeBytes = Buffer.from(type, 'ascii')
  const crc = Buffer.alloc(4)
  crc.writeUInt32BE(crc32(Buffer.concat([typeBytes, data])), 0)
  return Buffer.concat([length, typeBytes, data, crc])
}

/** 组装 8 位 RGBA（colorType=6）PNG。 */
function makePng(width, height, pixels) {
  const ihdr = Buffer.alloc(13)
  ihdr.writeUInt32BE(width, 0)
  ihdr.writeUInt32BE(height, 4)
  ihdr[8] = 8 // bit depth
  ihdr[9] = 6 // color type: RGBA
  ihdr[10] = 0 // compression
  ihdr[11] = 0 // filter
  ihdr[12] = 0 // interlace

  const stride = width * 4
  const raw = Buffer.alloc((stride + 1) * height)
  for (let y = 0; y < height; y += 1) {
    raw[y * (stride + 1)] = 0 // 每行 filter = None
    Buffer.from(pixels.buffer, pixels.byteOffset + y * stride, stride).copy(raw, y * (stride + 1) + 1)
  }

  return Buffer.concat([
    Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]),
    chunk('IHDR', ihdr),
    chunk('IDAT', deflateSync(raw, { level: 9 })),
    chunk('IEND', Buffer.alloc(0)),
  ])
}

const SIZE = 8
const pixels = new Uint8Array(SIZE * SIZE * 4)
for (let y = 0; y < SIZE; y += 1) {
  for (let x = 0; x < SIZE; x += 1) {
    const i = (y * SIZE + x) * 4
    pixels[i] = x * 32 // R 随 x
    pixels[i + 1] = y * 32 // G 随 y
    pixels[i + 2] = 128 // B 固定
    pixels[i + 3] = 255 // A 全不透明
  }
}

writeFileSync(join(here, 'ico-input.png'), makePng(SIZE, SIZE, pixels))

// 与旧版 `SizeComboBox` 完全一致的 7 档（`IcoConverterPageViewModel.cs:44-54`）
const sizes = [16, 24, 32, 48, 64, 128, 256]
writeFileSync(
  join(here, 'ico.fixtures.json'),
  `${JSON.stringify(
    {
      note: 'ICO 用例：同一张输入图 × 下拉里的 7 个尺寸',
      input: 'ico-input.png',
      cases: sizes.map((size) => ({ name: `${size}x${size}`, size })),
    },
    null,
    2,
  )}\n`,
)

console.log(`已生成 ico-input.png（${SIZE}x${SIZE} RGBA）与 ico.fixtures.json（${sizes.length} 个用例）`)
