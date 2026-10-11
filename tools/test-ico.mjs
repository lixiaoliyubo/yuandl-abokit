/**
 * ICO 转换：与旧 C# 实现的比对
 * ----------------------------------------------------------------------------
 * 基准来自 `tools/oracle-ico`（**原样 `Compile Include` 旧 `IconManager.cs`**，
 * 基准就是旧实现本人），产物 `tools/fixtures/ico.reference.json`。
 *
 * 判据：**逐字节全等**，白名单恰好一项 —— 头里 `[14..17]`（内嵌 PNG 的字节数）。
 *   旧实现用 GDI+ `new Bitmap(image, size)` 缩放后以 PNG 编码，前端用 canvas 缩放后
 *   经 `toBlob('image/png')` 编码 —— 两者像素与编码字节必然不同，长度随之不同。
 *   除这 4 个字节外头里其余 18 字节（类型 / 数量 / 宽高 / 色深 / 平面数 / 偏移）必须完全一致。
 *
 * 有意差异（见 README §6.51）：
 *   · 256x256 —— 旧基准 `ok:false / fileExists:false`（`> 255` 直接 return false），
 *     新实现**允许**它，并按规范把目录项宽高记为 `0`。
 *   · 失败时如实报错 —— 旧 VM 不检查返回值，会弹"转换成功"但磁盘上没有文件。
 *
 * 运行：node --experimental-strip-types tools/test-ico.mjs
 */

import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

import {
  ICO_MAX_SIZE,
  ICO_SIZES,
  buildIcoHeader,
  bytesToBase64,
  encodeIco,
  extensionOf,
  fileNameOf,
  isSupportedImagePath,
  replaceExtension,
} from '../Yuandl.Web/src/utils/ico.ts'

const here = dirname(fileURLToPath(import.meta.url))

const fixtures = JSON.parse(readFileSync(join(here, 'fixtures/ico.fixtures.json'), 'utf8'))
const reference = JSON.parse(readFileSync(join(here, 'fixtures/ico.reference.json'), 'utf8'))
const inputBytes = readFileSync(join(here, 'fixtures', fixtures.input))

const byName = new Map(reference.map((item) => [item.name, item]))

/** 头里必须逐字节相等、但**允许不同**的字节下标（内嵌 PNG 的长度，小端 4 字节）。 */
const LENGTH_FIELD = new Set([14, 15, 16, 17])

let passed = 0
const failures = []

function check(name, actual, expected) {
  if (actual === expected) {
    passed += 1
  } else {
    failures.push(`${name}\n  期望: ${JSON.stringify(expected)}\n  实际: ${JSON.stringify(actual)}`)
  }
}

// ---------------------------------------------------------------------------
// ① 头 22 字节：与基准逐字节比对（白名单 = 长度字段 4 字节）
// ---------------------------------------------------------------------------

check('fixtures 的 7 档尺寸与 ico.ts 的 ICO_SIZES 一致', fixtures.cases.map((c) => c.size).join(','), ICO_SIZES.join(','))

for (const testCase of fixtures.cases) {
  const ref = byName.get(testCase.name)
  if (!ref) {
    failures.push(`${testCase.name}: 基准缺失`)
    continue
  }

  const header = buildIcoHeader(testCase.size, inputBytes.length)
  check(`${testCase.name} 头长度 = 22`, header.length, 22)

  if (!ref.header) {
    // 基准里这一档旧版根本没产出（256），头只能验"新实现的行为"，见下方 ③
    continue
  }

  const expected = Uint8Array.from(Buffer.from(ref.header, 'hex'))
  const diffs = []
  for (let i = 0; i < 22; i += 1) {
    if (LENGTH_FIELD.has(i)) continue
    if (header[i] !== expected[i]) {
      diffs.push(`byte[${i}] 期望 ${expected[i]} 实际 ${header[i]}`)
    }
  }
  check(`${testCase.name} 头 18 字节逐字节相等（除长度字段）`, diffs.join('; ') || '一致', '一致')

  // 照留的怪癖要**显式钉住**，否则将来有人"顺手修正"不会有人发现
  check(`${testCase.name} 偏移字段照留 0`, [...header.slice(18, 22)].join(','), '0,0,0,0')

  // 长度字段必须如实等于传入的 PNG 长度（小端）
  const encoded = header[14] | (header[15] << 8) | (header[16] << 16) | ((header[17] << 24) >>> 0)
  check(`${testCase.name} 长度字段 = PNG 字节数`, encoded, inputBytes.length)
}

// ---------------------------------------------------------------------------
// ② 完整容器：22 字节头 + PNG 原样拼接
// ---------------------------------------------------------------------------

for (const testCase of fixtures.cases) {
  const png = Uint8Array.from([9, 8, 7, 6, 5]) // 用假 PNG 字节，只验拼接
  const ico = encodeIco(png, testCase.size)
  check(`${testCase.name} 容器长度 = 22 + PNG`, ico.length, 27)
  check(`${testCase.name} PNG 原样跟在头后`, [...ico.slice(22)].join(','), '9,8,7,6,5')
  check(`${testCase.name} 头 6/7 字节 = 边长（256 记为 0）`, `${ico[6]},${ico[7]}`, testCase.size === 256 ? '0,0' : `${testCase.size},${testCase.size}`)
}

// ---------------------------------------------------------------------------
// ③ 有意差异：256 被接受；越界尺寸抛错
// ---------------------------------------------------------------------------

const ref256 = byName.get('256x256')
check('基准证实旧版拒绝 256（ok=false）', ref256.ok, false)
check('基准证实旧版 256 未落盘（fileExists=false）', ref256.fileExists, false)

const header256 = buildIcoHeader(256, 100)
check('新实现接受 256（不抛错）', header256.length, 22)
check('新实现把 256 的宽高写为 0（ICO 规范）', `${header256[6]},${header256[7]}`, '0,0')

for (const bad of [0, -16, 257, 512, 16.5, Number.NaN]) {
  let threw = false
  try {
    buildIcoHeader(bad, 10)
  } catch (error) {
    threw = error instanceof RangeError
  }
  check(`越界尺寸 ${bad} 抛 RangeError`, threw, true)
}

// ---------------------------------------------------------------------------
// ④ bytesToBase64：与 Node 的 Buffer 实现互为基准
// ---------------------------------------------------------------------------

for (const bytes of [
  Uint8Array.from([]),
  Uint8Array.from([0]),
  Uint8Array.from([0, 1, 2]),
  Uint8Array.from([255, 254, 253, 252]),
  Uint8Array.from(inputBytes),
  Uint8Array.from({ length: 70000 }, (_, i) => i % 251),
]) {
  check(
    `bytesToBase64(${bytes.length} 字节)`,
    bytesToBase64(bytes),
    Buffer.from(bytes).toString('base64'),
  )
}

// ---------------------------------------------------------------------------
// ⑤ 路径工具：换扩展名 / 取扩展名 / 支持格式判定
// ---------------------------------------------------------------------------

check('换扩展名（普通）', replaceExtension('C:\\pic\\logo.png', '.ico'), 'C:\\pic\\logo.ico')
check('换扩展名（无扩展名则追加）', replaceExtension('C:\\pic\\logo', '.ico'), 'C:\\pic\\logo.ico')
check('换扩展名（目录名带点，不能误切）', replaceExtension('C:\\data.v2\\logo', '.ico'), 'C:\\data.v2\\logo.ico')
check('换扩展名（正斜杠）', replaceExtension('/tmp/a.b.jpg', '.ico'), '/tmp/a.b.ico')
check('换扩展名（多点文件）', replaceExtension('a.b.c.png', '.ico'), 'a.b.c.ico')

check('取扩展名（小写）', extensionOf('C:\\PIC\\LOGO.PNG'), '.png')
check('取扩展名（无）', extensionOf('C:\\PIC\\LOGO'), '')
check('取文件名', fileNameOf('C:\\pic\\logo.png'), 'logo.png')
check('取文件名（正斜杠）', fileNameOf('/tmp/x/y.png'), 'y.png')

check('支持 png', isSupportedImagePath('a.png'), true)
check('支持 jpg', isSupportedImagePath('a.JPG'), true)
check('支持 jpeg', isSupportedImagePath('a.jpeg'), true)
check('支持 bmp', isSupportedImagePath('a.bmp'), true)
check('不支持 gif', isSupportedImagePath('a.gif'), false)
check('不支持 ico', isSupportedImagePath('a.ico'), false)
check('不支持无扩展名', isSupportedImagePath('a'), false)

// ---------------------------------------------------------------------------
// ⑥ 常量对齐
// ---------------------------------------------------------------------------

check('ICO_MAX_SIZE = 256', ICO_MAX_SIZE, 256)
check('ICO_SIZES 七档', ICO_SIZES.join(','), '16,24,32,48,64,128,256')

// ---------------------------------------------------------------------------

console.log('')
if (failures.length === 0) {
  console.log(`通过 ${passed}，失败 0`)
  console.log('全部通过')
} else {
  console.log(`通过 ${passed}，失败 ${failures.length}`)
  console.log('')
  for (const failure of failures) {
    console.log(`· ${failure}`)
  }
  process.exitCode = 1
}
