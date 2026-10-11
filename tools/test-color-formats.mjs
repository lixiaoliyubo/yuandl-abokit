/**
 * 取色工具（ColorPickerPage）颜色格式引擎 —— 与旧 C# 实现比对
 * ----------------------------------------------------------------------------
 * 基准来自 `tools/oracle-colorformats`（`Compile Include` 旧 5 个文件 + 引用真
 * `Yuandl.ThemeUI.dll` 问 `ColorHelper`）。产物：`tools/fixtures/colorformats.reference.json`
 *
 * 判据：**逐字节全等**（色彩空间换算 + 数字格式化都是确定性的唯一答案）。
 *
 * 十二段：
 *   ① 默认格式串表（含大小写敏感性的取证）
 *   ② 873 个颜色 × 14 格式的展示文本（修正版基准 `textsFixed`）
 *   ③ 原样基准 `shippedSample` 对账：证明确实**只有** NCOL/DECIMAL/HEX INT 三格变了
 *   ④ 自定义格式串 55 条 × 24 色（含旧引擎抛异常的白名单）
 *   ⑤ 单字节格式化探针（256 × 8 种格式）
 *   ⑥ .NET 数值语义探针（银行家舍入 / `0.##` / `.##` / 负零）
 *   ⑦ 导出：TXT（按颜色/按格式，原样 + 修正）+ JSON（缩进/不缩进）
 *   ⑧ 颜色名（`ColorNameHelper` 的 HSL 分桶）
 *   ⑨ HEX 输入（`ColorHelper.FormatHexColorString` + `ColorConverter`）
 *   ⑩ 剪贴板内容（`Color.Name` 的 ARGB 十六进制怪癖）
 *   ⑪ 调色板（`RGBFromHSV` / `HueSpectrum` / 相近色四色块）
 *   ⑫ RGB 输入框语义（`(byte)double` 的 int32 饱和 + `double.TryParse` 的文法）
 *
 * 运行：node --experimental-strip-types tools/test-color-formats.mjs
 */

import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

import {
  FORMAT_KEYS,
  formatDouble,
  formatFixed2,
  formatLabel,
  getColorText,
  getDefaultFormat,
  getStringRepresentation,
  replaceColorName,
  roundDigits,
  roundHalfEven,
  colorToHex,
  colorToHexKeepingHash,
  formatHexColorString,
  parseColorConverterHex,
  HEX_INPUT_PATTERN,
  drawingColorName,
  rgbFromHSV,
  hueSpectrum,
  convertToHSV,
  colorVariations,
  truncateToByte,
  parseDotNetDouble,
  readByteFromInput,
} from '../Yuandl.Web/src/utils/colorFormats.ts'
import {
  createInitialHistory,
  computeIndexToSelectAfterDeletion,
  exportToJson,
  exportToTxt,
  groupForExport,
  promoteColor,
  colorKey,
} from '../Yuandl.Web/src/utils/colorHistory.ts'

const here = dirname(fileURLToPath(import.meta.url))
const ref = JSON.parse(readFileSync(join(here, 'fixtures/colorformats.reference.json'), 'utf8'))
const fixtures = JSON.parse(readFileSync(join(here, 'fixtures/colorformats.fixtures.json'), 'utf8'))

let passed = 0
const failures = []
let currentSection = ''

function section(name) {
  currentSection = name
}

function check(label, actual, expected) {
  if (actual === expected) {
    passed += 1
  } else {
    failures.push(`[${currentSection}] ${label}\n  期望: ${JSON.stringify(expected)}\n  实际: ${JSON.stringify(actual)}`)
  }
}

/* -------------------------------------------------------------------------- */
section('① 默认格式串')

for (const key of ref.canonicalNames) {
  // 规范名（大小写正确）
  check(`getDefaultFormat(${JSON.stringify(key)})`, getDefaultFormat(key), ref.defaultFormats[key])
  // 旧 VM 实际传的大写键：修正后必须与规范名给出**同一个**格式串
  check(`getDefaultFormat(大写 ${JSON.stringify(key.toUpperCase())})`, getDefaultFormat(key.toUpperCase()), ref.defaultFormats[key])
}
check('getDefaultFormat(未知)', getDefaultFormat('NoSuchFormat'), ref.defaultFormats.__unknown__)
check('FORMAT_KEYS 顺序', FORMAT_KEYS.join(','), ref.canonicalNames.join(','))
check('FORMAT_KEYS 长度', FORMAT_KEYS.length, 14)

// 旧版缺陷取证：大写键在旧实现里落 default → 空串（这三个 case 是驼峰的）
const shippedEmpty = ref.canonicalNames.filter((k) => ref.defaultFormats[`UPPER:${k.toUpperCase()}`] === '')
check('旧版落空的格式（缺陷面）', shippedEmpty.join(','), ref.shippedEmptyFormatNames.join(','))

/* -------------------------------------------------------------------------- */
section('② 873 个颜色 × 14 格式')

let cellCount = 0
ref.formats.forEach((row, i) => {
  const [a, r, g, b, hudHex, colorNameZh, textsFixed] = row
  const color = { a, r, g, b }
  const labels = `#${i}(${a},${r},${g},${b})`

  check(`${labels} hudHex`, getColorText(color, 'HEX'), hudHex)

  const nameZh = ref.formats[i][5]
  check(`${labels} colorNameZh`, replaceColorName('%Na', color), nameZh)

  FORMAT_KEYS.forEach((key, k) => {
    cellCount += 1
    check(`${labels} ${key}`, getColorText(color, key), textsFixed[k])
  })
})

/* -------------------------------------------------------------------------- */
section('③ 原样基准对账（只应差那三格）')

const changedIndices = new Set(ref.shippedEmptyFormatIndices)
let shippedChecked = 0
ref.shippedSample.forEach((row) => {
  const [a, r, g, b, texts, stripped] = row
  const color = { a, r, g, b }
  const labels = `shipped(${a},${r},${g},${b})`

  FORMAT_KEYS.forEach((key, k) => {
    shippedChecked += 1
    const mine = getColorText(color, key)
    if (changedIndices.has(k)) {
      // 这三格旧版是空串，我们已经修好 —— 只断言"旧版确实是空的、我们不再是空的"
      check(`${labels} ${key} 旧版为空`, texts[k], '')
      if (mine === '') failures.push(`[${currentSection}] ${labels} ${key} 修正后仍为空`)
      else passed += 1
    } else {
      // 其余 11 格必须与旧版**逐字节相同**（证明确实没顺手改别的）
      check(`${labels} ${key} 与旧版一致`, mine, texts[k])
    }
  })
  // stripped 只在 HEX 上补 '#'
  check(`${labels} stripped[0]`, '#' + getColorText(color, 'HEX'), stripped[0])
  check(`${labels} stripped[12] 旧版为空`, stripped[12], '')
})

/* -------------------------------------------------------------------------- */
section('④ 自定义格式串')

let customCells = 0
let crashedInOld = 0
let toleratedDiff = 0
ref.customFormatSamples.forEach((row, si) => {
  const [a, r, g, b, texts] = row
  const color = { a, r, g, b }
  const labels = `custom#${si}(${a},${r},${g},${b})`

  ref.customFormats.forEach((fs, fi) => {
    customCells += 1
    const expected = texts[fi]
    const mine = replaceColorName(getStringRepresentation(color, fs), color)

    if (typeof expected === 'string' && expected.startsWith('EX:')) {
      // 🔴 旧引擎在这条输入上直接抛（IndexOf 的 startIndex 越界），我们返回部分替换结果。
      //    这是**有意**的健壮性差异；UI 到不了这条路径（没有格式串编辑入口）。
      crashedInOld += 1
      if (mine === undefined || mine === null) failures.push(`[${currentSection}] ${labels} ${fs} 返回了空引用`)
      else toleratedDiff += 1
      return
    }

    check(`${labels} ${JSON.stringify(fs)}`, mine, expected)
  })
})

/* -------------------------------------------------------------------------- */
section('⑤ 单字节格式化探针')

const byteFormats = ref.numberProbe.probeNames
ref.byteProbe.forEach((row) => {
  const [v, expected] = row
  const color = { a: 255, r: v, g: 0, b: 0 }
  byteFormats.forEach((fs, fi) => {
    // 基准里尾部有哨兵 'y'
    const raw = replaceColorName(getStringRepresentation(color, fs), color)
    const mine = raw.endsWith('y') ? raw.slice(0, -1) : raw
    check(`byte ${v} ${fs}`, mine, expected[fi])
  })
})

/* -------------------------------------------------------------------------- */
section('⑥ .NET 数值语义')

const np = ref.numberProbe
for (const [v, rounded, str] of np.roundHalf) {
  check(`Math.Round(${v})`, roundHalfEven(v), rounded)
  check(`Math.Round(${v}).ToString()`, formatDouble(roundHalfEven(v)), str)
}
for (const [v, rounded, str] of np.round2) {
  check(`Math.Round(${v}, 2)`, Object.is(roundDigits(v, 2), -0) ? -0 : roundDigits(v, 2), rounded)
  check(`Math.Round(${v}, 2).ToString()`, formatDouble(roundDigits(v, 2)), str)
}
for (const [v, rounded, str] of np.round100x4) {
  check(`Math.Round(${v} * 100, 4)`, roundDigits(v * 100, 4), rounded)
  check(`Math.Round(${v} * 100, 4).ToString()`, formatDouble(roundDigits(v * 100, 4)), str)
}
for (const [rTag, fixed0, dot2, plain] of np.toString) {
  const v = Number(rTag)
  // rTag 是 "R" 格式串；注意 "-0" 要还原成负零
  const value = rTag === '-0' ? -0 : v
  check(`ToString("0.##") of ${rTag}`, formatFixed2(value, true), fixed0)
  check(`ToString(".##") of ${rTag}`, formatFixed2(value, false), dot2)
  check(`ToString() of ${rTag}`, formatDouble(value), plain)
}

/* -------------------------------------------------------------------------- */
section('⑦ 导出')

const exportColors = ref.export.colors.map(([a, r, g, b]) => ({ a, r, g, b }))

const byColor = groupForExport(exportColors, 'color')
const byFormat = groupForExport(exportColors, 'format')

// 原样版（修正版实现跑在"原样格式串"上无法复现，故只比对修正版 + 结构）
check('按颜色 键序', Object.keys(byColor).join(','), ref.export.keyOrderByColor.join(','))
check('按颜色 内层键序', Object.keys(byColor.color1).join(','), ref.export.innerKeyOrderByColor.join(','))
check('按格式 键序', Object.keys(byFormat).join(','), ref.export.keyOrderByFormat.join(','))
check('按格式 内层键序', Object.keys(byFormat.HEX).join(','), ref.export.innerKeyOrderByFormat.join(','))
check(
  '导出颜色序列',
  JSON.stringify(exportColors.map((c) => [c.a, c.r, c.g, c.b])),
  JSON.stringify(ref.export.colors)
)

check('TXT 按颜色（修正版）', exportToTxt(byColor, ';'), ref.export.txtByColorFixed)
check('TXT 按格式（修正版）', exportToTxt(byFormat, ';'), ref.export.txtByFormatFixed)
check('JSON 按颜色（不缩进·修正版）', exportToJson(byColor, false), ref.export.jsonByColorFixed)
check('JSON 按颜色（缩进·修正版）', exportToJson(byColor, true), ref.export.jsonByColorIndentFixed)
check('JSON 按格式（不缩进·修正版）', exportToJson(byFormat, false), ref.export.jsonByFormatFixed)

// 自校验：证明"我改的只有 Decimal 那一处"
check('预言机自校验 txtByColor', ref.exportToTxtSelfCheck[0].ok, true)
check('预言机自校验 txtByFormat', ref.exportToTxtSelfCheck[1].ok, true)
check('自校验：txtByColor 无差异行', ref.exportToTxtSelfCheck[0].differingLines.join(','), '')
check('自校验：txtByFormat 只有第 12 行（DECIMAL）不同', ref.exportToTxtSelfCheck[1].differingLines.join(','), '12')
check(
  '修正后 DECIMAL 行确实补了空格',
  ref.export.txtByFormatFixed.split('\r\n')[12] !== ref.export.txtByFormat.split('\r\n')[12],
  true
)

// CIEXYZXYZ 的名字重复照留
check(
  'CIEXYZ 的 XYZ(...) 未被剥掉（照留缺陷）',
  byColor.color1.CIEXYZ,
  'XYZ(76.3179, 91.9574, 13.7582)'
)
check('TXT 按颜色含 CIEXYZXYZ', ref.export.txtByColorFixed.includes('CIEXYZXYZ('), true)

/* -------------------------------------------------------------------------- */
section('⑧ HEX 输入框')

/**
 * 可达性判据：`HexCode_TextChanged` 先用 `HEX_INPUT_PATTERN` 卡原始文本，
 * 不匹配就直接 return。所以只有匹配的输入才会走到 `FormatHexColorString` 与解析。
 *
 * 不可达输入上我们允许与旧实现不同（那些分支在真 DLL 里是"整数兜底解析"之类），
 * 但差异必须**恰好等于白名单**，不能多也不能少 —— 否则说明实现漂了。
 */
const EXPECTED_HEX_DIVERGENCE = [
  'format:ggg', // 旧：原样返回；我们：补 # 并展开成 #gggggg
  'parse:#12', // 旧：0x12 整数兜底 → #00000012；我们：null
  'parse:#fffff', // 旧：0xFFFFF 整数兜底 → #000FFFFF；我们：null
  'parse:0', // 旧：0x0 → #00000000；我们：null
]

const actualDivergence = []
let hexReachable = 0
let hexUnreachable = 0

for (const item of ref.hex) {
  const reachable = HEX_INPUT_PATTERN.test(item.input)
  const probe = { a: 255, r: 170, g: 187, b: 204 }
  const mineFormatted = formatHexColorString(item.input)
  const mineParsed = parseColorConverterHex(mineFormatted)
  const mineKeep = colorToHexKeepingHash(probe, item.input)

  const refParsedIsThrow = typeof item.parsed === 'string' && item.parsed.startsWith('EX:')
  const refParsed = refParsedIsThrow
    ? null
    : {
        a: parseInt(item.parsed.slice(1, 3), 16),
        r: parseInt(item.parsed.slice(3, 5), 16),
        g: parseInt(item.parsed.slice(5, 7), 16),
        b: parseInt(item.parsed.slice(7, 9), 16),
      }

  const label = JSON.stringify(item.input)

  if (reachable) {
    hexReachable += 1
    check(`FormatHexColorString(${label})`, mineFormatted, item.formatted)
    check(`解析(${label})`, mineParsed === null ? 'null' : JSON.stringify(mineParsed), refParsed === null ? 'null' : JSON.stringify(refParsed))
    check(`ColorToHex(probe, ${label})`, mineKeep, item.colorToHexKeep)
  } else {
    hexUnreachable += 1

    if (mineFormatted !== item.formatted) actualDivergence.push(`format:${item.input}`)
    if (JSON.stringify(mineParsed) !== JSON.stringify(refParsed)) actualDivergence.push(`parse:${item.input}`)
    if (mineKeep !== item.colorToHexKeep) actualDivergence.push(`keep:${item.input}`)

    // 不可达输入也不许炸
    check(`不可达输入不抛异常(${label})`, mineFormatted !== undefined && mineFormatted !== null, true)
  }

  check(`ColorToHex(probe)`, colorToHex(probe), item.colorToHex)
}

check('不可达输入差异集合恰好等于白名单', actualDivergence.slice().sort().join(' | '), EXPECTED_HEX_DIVERGENCE.slice().sort().join(' | '))

/* -------------------------------------------------------------------------- */
section('⑨ 历史色板')

const seed = createInitialHistory()
check('示例色条数', seed.length, 2)
check('示例色 1（A|R|G|B）', colorKey(seed[0]), '254,254,254,1')
check('示例色 2（A|R|G|B）', colorKey(seed[1]), '204,254,204,1')
if (fixtures.colors.length >= 2) {
  check(
    'fixture 前两条与示例色同源',
    `${fixtures.colors[0].a}|${fixtures.colors[0].r}|${fixtures.colors[0].g}|${fixtures.colors[0].b}`,
    '254|254|254|1'
  )
}

{
  const history = createInitialHistory()
  const idx = promoteColor(history, { a: 204, r: 254, g: 204, b: 1 })
  check('去重置顶后下标', idx, 0)
  check('去重置顶后条数不变', history.length, 2)
  check('去重置顶后首位是被提升的色', colorKey(history[0]), '204,254,204,1')

  const idx2 = promoteColor(history, { a: 255, r: 0, g: 0, b: 0 })
  check('新色置顶后条数 +1', history.length, 3)
  check('新色置顶后下标', idx2, 0)
}

{
  // 逐字符转录的算法：单删中间 → 取右边的（j 先查）
  const history = createInitialHistory()
  history.push({ a: 255, r: 1, g: 2, b: 3 })
  history.push({ a: 255, r: 4, g: 5, b: 6 })
  const indices = history.map((_, i) => i)
  check('5 项删下标 1 → 选中 1（原 2 号）', computeIndexToSelectAfterDeletion(indices.length, [1]), 1)
  check('5 项删下标 4（最后一个）→ 选中 3', computeIndexToSelectAfterDeletion(indices.length, [4]), 3)
  check('5 项全删 → -1', computeIndexToSelectAfterDeletion(indices.length, [0, 1, 2, 3, 4]), -1)
  check('空选中集合 → -1（旧版会抛）', computeIndexToSelectAfterDeletion(3, []), -1)
}

/* -------------------------------------------------------------------------- */
section('⑩ 剪贴板内容（Color.Name）')

for (const row of ref.nameProbe) {
  const [a, r, g, b, fromArgb, fromArgbInt, fromPixel] = row
  const color = { a, r, g, b }
  const labels = `(${a},${r},${g},${b})`
  // 三条构造路径结论一致（基准也证明了这一点），取 GetPixel 那条（真实取色路径）
  check(`Color.Name ${labels}`, drawingColorName(color), fromPixel)
  check(`Color.FromArgb 一致性 ${labels}`, fromArgb, fromPixel)
  check(`Color.FromArgb(int) 一致性 ${labels}`, fromArgbInt, fromPixel)
}

/* -------------------------------------------------------------------------- */
section('⑪ 调色板（RGBFromHSV / HueSpectrum / 相近色四色块）')

for (const row of ref.hsvProbe) {
  const [h, s, v, r, g, b] = row
  const expected = `${r},${g},${b}`
  const actual = rgbFromHSV(h, s, v).join(',')
  check(`RGBFromHSV(${h}, ${s}, ${v})`, actual, expected)
}

for (const [s, v, stops] of ref.hueSpectrumProbe) {
  const actual = hueSpectrum(s, v).map((c) => c.join(',')).join(' | ')
  const expected = stops.map((c) => c.join(',')).join(' | ')
  check(`HueSpectrum(${s}, ${v})`, actual, expected)
}

// 相近色四色块 —— 断言**真实实现** `colorVariations`（转录注释在 colorFormats.ts）。
// 这四个色块点下去会真的改选中颜色，所以这里是功能路径而不是装饰。
for (const [r, g, b, v1, v2, v3, v4] of ref.variationProbe) {
  const actual = colorVariations({ a: 255, r, g, b })
    .map((c) => `${c.r},${c.g},${c.b}`)
    .join(' | ')
  const expected = [v1, v2, v3, v4].map((c) => c.join(',')).join(' | ')
  check(`相近色 (${r},${g},${b})`, actual, expected)
}

/* -------------------------------------------------------------------------- */
section('⑫ RGB 输入框语义（(byte)double / double.TryParse）')

for (const [input, expected] of ref.byteCastProbe) {
  const value = Number(input)
  check(`(byte)${input}`, String(truncateToByte(value)), expected)
}

for (const [text, expected] of ref.parseDoubleProbe) {
  const parsed = parseDotNetDouble(text)
  // 基准里 NaN 记作 "NaN"、失败记作 "null"；TS 侧用 NaN 表示"解析成功且是 NaN"
  const actual = parsed === null ? 'null' : Number.isNaN(parsed) ? 'NaN' : String(parsed)
  check(`double.TryParse(${JSON.stringify(text)})`, actual, expected)
}

// `readByteFromInput` = TryParse → (byte) → 回退上一值（区间判断是死代码）
check('输入 "300" → 44（不是回退）', readByteFromInput('300', 7), 44)
check('输入 "abc" → 回退 7', readByteFromInput('abc', 7), 7)
check('输入 "" → 回退 7', readByteFromInput('', 7), 7)
check('输入 "1,5" → 15（逗号被吞）', readByteFromInput('1,5', 7), 15)
check('输入 " 128 " → 128', readByteFromInput(' 128 ', 7), 128)
check('输入 "-1" → 255', readByteFromInput('-1', 7), 255)
check('输入 "NaN" → 0（能解析，故不回退）', readByteFromInput('NaN', 7), 0)
check('输入 "∞" → 0', readByteFromInput('∞', 7), 0)

/* -------------------------------------------------------------------------- */
console.log(`\n颜色格式引擎：${passed} 通过 / ${failures.length} 失败`)
console.log(`  颜色×格式单元格：${cellCount}，原样对账：${shippedChecked}，自定义串：${customCells}`)
console.log(`  旧引擎抛异常、我们容忍的输入：${toleratedDiff} 处（共 ${crashedInOld} 个）`)
if (failures.length > 0) {
  console.log('\n失败明细（前 40 条）：')
  for (const f of failures.slice(0, 40)) console.log(' -', f)
  process.exit(1)
}
