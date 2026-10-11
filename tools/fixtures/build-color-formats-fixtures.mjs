/**
 * 取色工具（ColorPickerPage）颜色格式引擎：fixture 生成器
 * ----------------------------------------------------------------------------
 * 生成 `tools/fixtures/colorformats.fixtures.json`（喂给 `tools/oracle-colorformats`）。
 *
 * 为什么要"确定性地撒点"而不是手挑十几个颜色：
 *   14 种格式里有 6 条分桶/分段判断（HSL 的 lightness 分段、HSB/HSI/HSL 饱和度、
 *   CIELAB 的 t 阈值、`GetHue()` 的 float32 舍入）。只在"好看的颜色"上比对，
 *   边界差一个 bucket 的实现照样全绿。所以这里必须覆盖：
 *     - 6³ 均匀格点        —— 覆盖各色彩空间的三维形状
 *     - 141 个 WPF 命名色  —— 真实分布（与 colorData.ts 同源）
 *     - 定点扫 hue 桶边界  —— hueLimits 数组里出现的每个整数色相
 *     - 定点扫 lum 桶边界  —— lumLimitsLow/High 里出现的每个亮度
 *     - 灰度/极值/透明度   —— 无色相分支与 Al 格式
 *
 * 运行：node tools/fixtures/build-color-formats-fixtures.mjs
 */

import { writeFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

import { NAMED_COLORS } from '../../Yuandl.Web/src/utils/colorData.ts'

const here = dirname(fileURLToPath(import.meta.url))

const colors = []
const seen = new Set()

function add(a, r, g, b) {
  const key = `${a}|${r}|${g}|${b}`
  if (seen.has(key)) return
  seen.add(key)
  colors.push({ a, r, g, b })
}

/** 同色不同 alpha：钉住 `%Al` 格式 */
function addWithAlphas(r, g, b) {
  for (const a of [0, 1, 128, 254, 255]) add(a, r, g, b)
}

// ---- 1) 旧 VM 初始化灌入的两条示例色（A|R|G|B 顺序，别按 RGBA 读）-----------
add(254, 254, 254, 1)
add(204, 254, 204, 1)

// ---- 2) 极值与无色相分支 ----------------------------------------------------
for (const r of [0, 255]) {
  for (const g of [0, 255]) {
    for (const b of [0, 255]) addWithAlphas(r, g, b)
  }
}
for (const v of [0, 32, 64, 96, 100, 127, 128, 160, 170, 192, 224, 240, 255]) {
  addWithAlphas(v, v, v)
}

// ---- 3) 6³ 均匀格点 ---------------------------------------------------------
const STEPS = [0, 51, 102, 153, 204, 255]
for (const r of STEPS) {
  for (const g of STEPS) {
    for (const b of STEPS) add(255, r, g, b)
  }
}

// ---- 4) 141 个 WPF 命名色 ---------------------------------------------------
for (const { hex } of NAMED_COLORS) {
  const m = /^#?([0-9a-fA-F]{6}|[0-9a-fA-F]{8})$/.exec(hex)
  if (!m) continue
  const s = m[1]
  if (s.length === 8) {
    add(parseInt(s.slice(0, 2), 16), parseInt(s.slice(2, 4), 16), parseInt(s.slice(4, 6), 16), parseInt(s.slice(6, 8), 16))
  } else {
    add(255, parseInt(s.slice(0, 2), 16), parseInt(s.slice(2, 4), 16), parseInt(s.slice(4, 6), 16))
  }
}

// ---- 5) 定点扫 hue 桶边界 ---------------------------------------------------
// ColorNameHelper 的 5 张 hueLimits 表里出现的所有整数（含 256）
const HUE_LIMITS = [
  8, 44, 63, 122, 134, 166, 176, 241, 256, 10, 32, 46, 61, 106, 136, 144, 158, 39, 71, 120, 131, 163, 177, 211, 249,
  11, 26, 38, 45, 56, 100, 121, 129, 140, 180, 224, 13, 27, 36, 59, 118, 127, 142, 185, 216, 239,
]
for (const hue of HUE_LIMITS) {
  const h = (hue / 255) * 360 // 注意：分桶用的是 hue/360*255，这里反推
  for (const [s, v] of [
    [1, 1],
    [0.5, 1],
    [1, 0.5],
    [0.4, 0.9],
    [0.9, 0.2],
    [0.08, 1],
    [0.3, 0.3],
  ]) {
    const [r, g, b] = hsvToRgb(h, s, v)
    add(255, r, g, b)
  }
}

// ---- 6) 定点扫亮度桶边界 ---------------------------------------------------
const LUM_LIMITS = [
  130, 100, 115, 110, 75, 90, 80, 170, 155, 150, 140, 165,
]
for (const lum of LUM_LIMITS) {
  // 扫饱和度 × 色相的组合刻意收窄（3×3）：hue 桶边界那一步已经扫过 s/v 的 7 种组合，
  // 这里只补"亮度恰好落在 lumLimits 上"这一维，再铺开只是让基准文件变大。
  for (const sat of [0.2, 0.6, 1]) {
    for (const hue of [30, 150, 270]) {
      // HSL：lum 就是亮度，直接反解
      const [r, g, b] = hslToRgb(hue, sat, lum / 255)
      add(255, r, g, b)
    }
  }
}

// ---- 7) 确定性伪随机撒点（LCG，固定种子）----------------------------------
// 数量刻意压到 120：边界由第 5/6 步定点扫，这里只做分布补盲；
// 再加只会让基准文件变大（每色 30 个字符串），边际价值很低。
let seed = 0x2f6e2b1
function rand() {
  seed = (seed * 1103515245 + 12345) & 0x7fffffff
  return seed
}
for (let i = 0; i < 120; i++) {
  add(255, rand() % 256, rand() % 256, rand() % 256)
}

/** HSV → RGB（0..255 字节，四舍五入与 ColorFormatHelper.RGBFromHSV 的截断不同，这里只用于造输入） */
function hsvToRgb(h, s, v) {
  const c = v * s
  const x = c * (1 - Math.abs(((h / 60) % 2) - 1))
  const m = v - c
  let r = 0
  let g = 0
  let b = 0
  if (h < 60) [r, g] = [c, x]
  else if (h < 120) [r, g] = [x, c]
  else if (h < 180) [g, b] = [c, x]
  else if (h < 240) [g, b] = [x, c]
  else if (h < 300) [r, b] = [x, c]
  else [r, b] = [c, x]
  return [Math.round((r + m) * 255), Math.round((g + m) * 255), Math.round((b + m) * 255)]
}

function hslToRgb(h, s, l) {
  const c = (1 - Math.abs(2 * l - 1)) * s
  const hp = h / 60
  const x = c * (1 - Math.abs((hp % 2) - 1))
  let r = 0
  let g = 0
  let b = 0
  if (hp < 1) [r, g] = [c, x]
  else if (hp < 2) [r, g] = [x, c]
  else if (hp < 3) [g, b] = [c, x]
  else if (hp < 4) [g, b] = [x, c]
  else if (hp < 5) [r, b] = [x, c]
  else [r, b] = [c, x]
  const m = l - c / 2
  return [Math.round((r + m) * 255), Math.round((g + m) * 255), Math.round((b + m) * 255)]
}

// ---- 8) HEX 输入框的形态 ---------------------------------------------------
const hexInputs = [
  '#abc', 'abc', 'ABC', '#ABCDEF', 'abcdef', 'ABCDEF', '#AABBCCDD', 'AABBCCDD',
  '#12', '', 'ggg', '#0f0', 'f00', '#FFF', 'FF0000', '#fffff', '#',
  '  #abc  ', '0', '#000', '000000', '#000000', '#00000000', 'ffffff', '#FFFFFF',
]

const out = { colors, hexInputs, exportAll: true, exportLimit: 12 }
writeFileSync(join(here, 'colorformats.fixtures.json'), JSON.stringify(out, null, 2) + '\n', 'utf8')
console.log(`colors=${colors.length} hexInputs=${hexInputs.length}`)
