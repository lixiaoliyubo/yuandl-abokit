/**
 * 颜色格式引擎（取色工具的 14 种格式展示与导出）
 * ----------------------------------------------------------------------------
 * 基准：`tools/oracle-colorformats`（引用真 DLL 的
 * `Yuandl.ThemeUI.Helpers.ColorHelper`），873 个颜色 × 14 格式逐字节比对。
 *
 * ## 三处已知差异（**有意**）
 *
 * 1. **`NCOL` / `DECIMAL` / `HEX INT` 三行不再空白。**
 *    原 `SetupAvailableColorRepresentations` 用 `FormatName.ToUpperInvariant()` 去查
 *    `GetDefaultFormat`，而该方法的 switch case 是驼峰（"NCol"/"Decimal"/"HEX Int"）
 *    → 落 default 返回空串 → 这三行（含导出值）永远是空的。
 *    本模块按**规范名**查（`FORMAT_KEYS`），标签仍是大写（与旧一致）。
 *    证据：`colorformats.reference.json` 的 `shippedEmptyFormatNames`。
 *
 * 2. **`%XX` 引擎不再抛异常。** 旧 `GetStringRepresentation` 在替换后串变短时
 *    `IndexOf('%', pos + 1)` 会越界抛 `ArgumentOutOfRangeException`
 *    （可复现：格式串 `"%ReF"` + R=0，因为 `(0/255).ToString(".##")` 返回**空串**）。
 *    本模块用 JS 的 `indexOf`（越界返回 -1，不抛），结果等价于"就地结束替换"。
 *    这条路径 UI 无法到达（没有格式串编辑入口），仅作健壮性差异登记。
 *
 * 3. **导出里 `Decimal` 的"补空格"特例真正生效了。** 旧 `ToTxt` 判 `key == "Decimal"`，
 *    而实际 key 是 `"DECIMAL"`/`"colorN"` → 条件永假。修正为大小写无关比较后，
 *    "按格式分组" 的 DECIMAL 行不再与 `colorN` 粘连。
 *    注意 `CIEXYZXYZ(...)` 这种"名字重复"**照留**（属"剥前缀"策略本身的缺陷，不在本次修复范围）。
 *
 * ## .NET 数值语义（都已由基准探针取证，不要凭直觉改）
 *
 * - `Math.Round(v)` / `Math.Round(v, n)` 默认是**银行家舍入**（ToEven），
 *   且 `Math.Round(v, n)` 是按 v 的**最短往返十进制表示**做的十进制定点舍入
 *   （实测 `Math.Round(2.675, 2) === 2.68`、`Math.Round(1.005, 2) === 1`）。
 *   JS 的 `Math.round` 是"半上舍入"，**不能直接用**。
 * - `double.ToString()` / `ToString("0.##")` 在**负零**上会输出 `"-0"`。
 * - `(0).ToString(".##")` 返回**空串**（`'F'` 格式、`%ReF` 走这条路）。
 * - `ColorByteFormatted` 的 `'b'`/`'s'` 分支走**单参** `ToString()`，即十进制
 *   （`FormatTypeToStringFormatters['b'] = "b"` 那行是死的 —— 别照抄成传 format）。
 */

import { convertToHSL, getColorNameIdentifier, getColorNameFromIdentifier, getHue, sentenceCase } from './color.ts'

/** 颜色（0..255）。取色工具的 `SelectedColor` 带 alpha，但 14 种格式里只有 `%Al` 用它。 */
export interface Rgb {
  a: number
  r: number
  g: number
  b: number
}

/* -------------------------------------------------------------------------- */
/* .NET 数值语义                                                               */
/* -------------------------------------------------------------------------- */

/**
 * 把数值 v 按**十进制**舍入到 digits 位小数，使用 `MidpointRounding.ToEven`（银行家舍入）。
 *
 * 🔴 为什么要走字符串：.NET 5+ 的 `Math.Round(double, int)` 是按 v 的**最短往返十进制表示**
 * 做十进制定点舍入，而不是按 v 的精确二进制值。两者在 `2.675` 这类数上结论相反
 * （精确二进制值 2.6749999999999998 → 2.67；最短十进制 "2.675" → 2.68，实测 .NET 给 2.68）。
 * JS 的 `String(v)` 与 .NET 的 `"R"` 同为最短往返表示，故先用 `String(v)` 取十进制数字串，
 * 再做纯十进制的"半偶"舍入，最后 `Number()` 回写。
 */
export function roundDigits(v: number, digits: number): number {
  if (!Number.isFinite(v)) return v
  const negative = v < 0 || Object.is(v, -0)
  const plain = toPlainDecimalString(Math.abs(v))
  if (plain === null) return v

  const dot = plain.indexOf('.')
  const intPart = dot === -1 ? plain : plain.slice(0, dot)
  const fracPart = dot === -1 ? '' : plain.slice(dot + 1)

  if (fracPart.length <= digits) return v

  const kept = fracPart.slice(0, digits)
  const dropped = fracPart.slice(digits)
  let digitsKept = intPart + kept
  let roundUp = false
  const first = dropped.charCodeAt(0) - 48
  if (first > 5) {
    roundUp = true
  } else if (first === 5) {
    // 恰好一半 → 看后面是否还有非零位；没有则按"取偶"决定
    const restNonZero = /[1-9]/.test(dropped.slice(1))
    if (restNonZero) {
      roundUp = true
    } else {
      const lastKept = digitsKept.length === 0 ? 0 : digitsKept.charCodeAt(digitsKept.length - 1) - 48
      roundUp = lastKept % 2 === 1
    }
  }

  if (roundUp) {
    digitsKept = incrementDecimalString(digitsKept)
  }

  const cut = digitsKept.length - digits
  const intResult = cut > 0 ? digitsKept.slice(0, cut) : '0'
  const fracResult = cut > 0 ? digitsKept.slice(cut) : digitsKept.padStart(digits, '0')
  const text = fracResult.length > 0 ? `${intResult}.${fracResult}` : intResult
  const out = Number(text)
  if (out === 0) return negative ? -0 : 0
  return negative ? -out : out
}

/** `Math.Round(v)` —— 银行家舍入到整数 */
export function roundHalfEven(v: number): number {
  return roundDigits(v, 0)
}

/** 十进制整数字符串 +1（保长度，含进位） */
function incrementDecimalString(digits: string): string {
  const arr = digits.split('')
  let i = arr.length - 1
  while (i >= 0) {
    if (arr[i] === '9') {
      arr[i] = '0'
      i -= 1
    } else {
      arr[i] = String.fromCharCode(arr[i].charCodeAt(0) + 1)
      return arr.join('')
    }
  }
  return '1' + arr.join('')
}

/** 把 `String(v)` 可能带的指数形式（`1e-7`）展开成纯十进制串；无法处理时返回 null */
function toPlainDecimalString(v: number): string | null {
  const s = String(v)
  if (!/e/i.test(s)) return s

  const m = /^(\d+)(?:\.(\d+))?e([+-]\d+)$/i.exec(s)
  if (!m) return null
  const intPart = m[1]
  const fracPart = m[2] ?? ''
  const exp = Number(m[3])
  const digits = intPart + fracPart
  const pointPos = intPart.length + exp

  if (pointPos <= 0) return '0.' + '0'.repeat(-pointPos) + digits
  if (pointPos >= digits.length) return digits + '0'.repeat(pointPos - digits.length)
  return digits.slice(0, pointPos) + '.' + digits.slice(pointPos)
}

/**
 * `double.ToString(CultureInfo.InvariantCulture)` 的等价 —— 最短往返表示。
 * 🔴 唯一的坑是**负零**：.NET 输出 `"-0"`，而 JS 的 `String(-0)` 是 `"0"`。
 */
export function formatDouble(v: number): string {
  if (Object.is(v, -0)) return '-0'
  return String(v)
}

/**
 * `v.ToString("0.##")` / `v.ToString(".##")` 的等价。
 *
 * - 先按银行家舍入到 2 位小数（结果可能是**负零**）；
 * - 去掉小数尾随的 0；
 * - `keepLeadingZero`（对应 `"0.##"`）在整数位为空时补 `"0"`，负零得 `"-0"`；
 *   否则（对应 `".##"`）整数位 0 时整个整数部分省掉，0 的最终结果是**空串**。
 */
export function formatFixed2(v: number, keepLeadingZero: boolean): string {
  const rounded = roundDigits(v, 2)
  const negative = rounded < 0 || Object.is(rounded, -0)
  const abs = Math.abs(rounded)

  let text = abs.toFixed(2)
  if (text.indexOf('.') !== -1) {
    text = text.replace(/0+$/, '').replace(/\.$/, '')
  }
  if (text === '' || text === '0') {
    return keepLeadingZero ? (negative ? '-0' : '0') : ''
  }

  // 整数位为 0 且要求省略前导零 → 去掉 "0"
  if (!keepLeadingZero && text.startsWith('0.')) {
    text = text.slice(1)
  }
  return negative ? '-' + text : text
}

/* -------------------------------------------------------------------------- */
/* 色彩空间换算（逐个对齐 ColorFormatHelper）                                  */
/* -------------------------------------------------------------------------- */

function min255(r: number, g: number, b: number): number {
  return Math.min(r, g, b) / 255
}

/** 返回 max255。 */
function max255(r: number, g: number, b: number): number {
  return Math.max(r, g, b) / 255
}

/** `ConvertToDouble` —— 各通道 /255 */
export function convertToDouble(c: Rgb): [number, number, number] {
  return [c.r / 255, c.g / 255, c.b / 255]
}

/** `ConvertToHSVColor` —— [hue(0..360), saturation(0..1), value(0..1)] */
export function convertToHSV(c: Rgb): [number, number, number] {
  const min = min255(c.r, c.g, c.b)
  const max = max255(c.r, c.g, c.b)
  return [getHue(c.r, c.g, c.b), max === 0 ? 0 : (max - min) / max, max]
}

/** `ConvertToHSBColor` —— HSB 与 HSV 是同一色彩空间，直接转调 */
export function convertToHSB(c: Rgb): [number, number, number] {
  return convertToHSV(c)
}

/**
 * `RGBFromHSV` —— 调色板的"相近色"色块与三条渐变滑块都靠它。
 *
 * 🔴 **最后一步是向零截断，不是四舍五入**：`(byte)(v * 255)`。
 * 基准实测 `s=0, v=0.7` → `0.7 * 255 = 178.5` → **178**（不是 179）。
 * 同理 `v = 0.5` → `127.5` → **127**，这也是 `HueSpectrum(0.5, 0.5)` 首色为 `(127,63,63)`
 * 而不是 `(128,64,64)` 的原因。
 *
 * 越界入参（`h ∉ [0,360]` / `s,v ∉ [0,1]`）时返回**黑色** ——
 * 调用方靠这条"非法即黑"来发现自己的计算越界了。
 */
export function rgbFromHSV(h: number, s: number, v: number): [number, number, number] {
  if (h > 360 || h < 0 || s > 1 || s < 0 || v > 1 || v < 0) return [0, 0, 0]

  const c = v * s
  const x = c * (1 - Math.abs(((h / 60) % 2) - 1))
  const m = v - c

  let r = 0
  let g = 0
  let b = 0

  if (h < 60) {
    r = c
    g = x
  } else if (h < 120) {
    r = x
    g = c
  } else if (h < 180) {
    g = c
    b = x
  } else if (h < 240) {
    g = x
    b = c
  } else if (h < 300) {
    r = x
    b = c
  } else if (h <= 360) {
    r = c
    b = x
  }

  // `& 0xff` 复刻 C# 的字节语义（截断 + 取低 8 位）；入参有界时等价于纯截断
  return [truncateToByte((r + m) * 255), truncateToByte((g + m) * 255), truncateToByte((b + m) * 255)]
}

/**
 * `(byte)double` 的 .NET 语义 —— **不是**简单的"向零截断再取低 8 位"。
 *
 * `tools/fixtures/colorformats.reference.json` 的 `byteCastProbe`（32 条）实测出 x64 上的真实规则：
 * 先 `cvttsd2si` 转到 int32（越界 / `NaN` / `±Infinity` 一律得 `INT_MIN`），再取低 8 位。
 * 于是：
 * ```
 *   (byte)127.5       = 127    (byte)255.9  = 255    (byte)300    = 44    ← 有界时就是截断 + 取低位
 *   (byte)2147483647  = 255    (byte)2147483648 = 0  ← 正溢出：INT_MIN 的低位
 *   (byte)-2147483647 = 1      (byte)-2147483649 = 0 ← 负溢出
 *   (byte)NaN = (byte)+Inf = (byte)-Inf = 0
 * ```
 * `(byte)` 在越界时规范上属未定义行为，所以这里照抄**实测**结果而不是"合理猜测"。
 * 注意 `-2147483648` 本身在 int32 内（→ 0），而 `-2147483648.5` 已在界外（→ 0），
 * 两者答案恰好相同，但走的是不同分支。
 *
 * ⚠️ 顺序陷阱（基准 `(byte)2147483647.9 = 255` 抓出来的）：
 * `cvttsd2si` 是**先截断再判越界**，不是先判越界。`2147483647.9` 截断后是
 * `2147483647`（在 int32 内）→ 得 255；若拿原值 `2147483647.9` 去比 `> int32.Max`
 * 就会误判成溢出得 0。实现里必须 `Math.trunc` 在前、范围判断在后。
 */
export function truncateToByte(value: number): number {
  // `NaN` 与 `±Infinity` 直接出界
  if (!Number.isFinite(value)) return 0
  const truncated = Math.trunc(value)
  if (truncated < -2147483648 || truncated > 2147483647) return 0
  return truncated & 0xff
}

/**
 * `double.TryParse(text)` 的复刻（当前区域性 = `Float | AllowThousands`）。
 *
 * RGB 输入框（旧 `ColorPickerControl.GetValueFromNumberBox`）读的是**文本**而不是控件的
 * 数值，所以"用户敲了什么"与"码值变成什么"之间隔着一整个 .NET 解析器。实测口径
 * （`parseDoubleProbe` 50 条）反直觉的地方不少：
 * ```
 *   " 5 "  → 5          "+5" → 5          ".5" → 0.5         "5." → 5
 *   "\t5\n" → 5         "-5" → -5         "-.5" → -0.5
 *   "1,5"  → 15   ← 逗号是千位分隔符，被直接吞掉！
 *   "1,,5" → 15   → 连续分隔符也吞；"1," → 1
 *   ",5"   → null ← 但不能以分隔符开头
 *   "1 234" → null ← 空格不是（zh-CN 的）分隔符
 *   "1e2" → 100   "1e-2" → 0.01   "1E2" → 100
 *   "E2" → null   "1e" → null     "1e2.5" → null
 *   "." "-" "+" "," → null        "5px" "abc" "0x10" "−5"(U+2212) "5%" "２５" → null
 *   "NaN" "nan" "-NaN" → NaN   ← NaNSymbol 恒为 "NaN"（不分区域性，大小写与符号都容忍）
 *   "∞" → Infinity  "-∞" → -Infinity  "+∞" → Infinity
 *   "Infinity" → null  ← 区域性符号是 "∞"，不是 "Infinity"
 * ```
 * 返回 `null` 表示解析失败（此时旧代码回退上一个有效值）。
 */
export function parseDotNetDouble(text: string): number | null {
  if (typeof text !== 'string') return null

  const body = text.trim()

  // `NaNSymbol` 在所有区域性下都是 "NaN"；符号可带可不带，大小写不敏感
  if (/^[+-]?nan$/i.test(body)) return NaN
  // `PositiveInfinitySymbol` / `NegativeInfinitySymbol` 随区域性而变（本机为 "∞"）
  if (body === '∞' || body === '+∞') return Infinity
  if (body === '-∞') return -Infinity

  // 文法：`[ws] [sign] digits(,digits)* [ . digits ] [ (e|E) [sign] digits ] [ws]`
  // 至少要有**一个数字**（整数段或小数段皆可）—— 这条把 "E2" / "." / "-" 挡在外面
  const match = /^[ \t\n\r\f\v]*([+-]?)(\d[\d,]*)?(\.\d*)?(?:[eE]([+-]?\d+))?[ \t\n\r\f\v]*$/.exec(text)
  if (match === null) return null

  const [, sign, intPart, fracPart, exponent] = match
  const intDigits = (intPart ?? '').replace(/,/g, '')
  const fracDigits = fracPart === undefined ? '' : fracPart.slice(1)
  if (intDigits === '' && fracDigits === '') return null

  // 手工拼字符串交给 `Number()`：`Number("1e2")` 支持指数，且不依赖 parseInt 的宽松前缀匹配
  const literal = `${intDigits === '' ? '0' : intDigits}${fracDigits === '' ? '' : `.${fracDigits}`}${exponent === undefined ? '' : `e${exponent}`}`
  const value = Number(`${sign === '-' ? '-' : ''}${literal}`)
  return Number.isNaN(value) ? null : value
}

/**
 * 旧 `ColorPickerControl.GetValueFromNumberBox` 的复刻 —— RGB 输入框「文本 → 码值」。
 *
 * 原文：
 * ```csharp
 * double? parsedValue = ParseDouble(numberBox.Text);
 * if (parsedValue != null) {
 *     var parsedValueByte = (byte)parsedValue;
 *     if (parsedValueByte >= numberBox.Minimum && parsedValueByte <= numberBox.Maximum) return parsedValueByte;
 * }
 * return numberBox.Value.ToByte();   // 非法输入 → 回退上一有效值
 * ```
 * 三个 R/G/B 框的 `Minimum="0"` / `Maximum="255"` 是**写死**的，而 `(byte)` 的结果恒在
 * `0..255` —— 那道区间判断永远成立，是死代码。所以实际行为是：
 * 「能解析就直接改码值（哪怕 `"300"` → `44`、`"1,5"` → `15`），不能解析才回退」。
 *
 * `previous` 对应 `numberBox.Value`（上一次有效值）。
 */
export function readByteFromInput(text: string, previous: number): number {
  const parsed = parseDotNetDouble(text)
  return parsed === null ? previous : truncateToByte(parsed)
}

/**
 * `HueSpectrum` —— 渐变滑块用的 7 个色标（第 i 个是 `rgbFromHSV(i * 60, s, v)`）。
 *
 * 渐变位置是 `i * 0.16`，所以第 7 个色标（`i = 6`）落在 `0.96` 处，
 * 剩下的 0.04 由 WPF 用末色延伸 —— 这里返回色标数组，位置由调用方按同样规则摆。
 */
export function hueSpectrum(saturation: number, value: number): Array<[number, number, number]> {
  const stops: Array<[number, number, number]> = []
  for (let h = 0; h < 7; h++) {
    stops.push(rgbFromHSV(h * 60, saturation, value))
  }

  return stops
}

/**
 * `ColorPickerControl.SetColorVariationsForCurrentColor` —— 当前色的 4 个"相近色"色块。
 *
 * 两个系数开关控制"相近"的方向：
 * - `hueCoefficient`（`1 - v < 0.15`，即接近白色时）：色相向 `+8°/+4°` 偏移 ——
 *   因为纯白附近色相无意义，往色相方向走比往明度方向走更能看出差别；
 * - `hueCoefficient2`（`v - 0.3 < 0`，即接近黑色时）：色相向 `-4°/-8°` 偏移。
 *
 * 明度档位固定：`+0.3 / +0.15 / -0.2 / -0.3`（钳位到 `0..1`）。
 * 基准：`variationProbe`（21 个真实色，含两个系数的开关边界）。
 */
export function colorVariations(c: Rgb): [Rgb, Rgb, Rgb, Rgb] {
  const [hue, saturation, value] = convertToHSV(c)
  const hueCoefficient = 1 - value < 0.15 ? 1 : 0
  const hueCoefficient2 = value - 0.3 < 0 ? 1 : 0

  /** 转换为 RGB。 */
  const toRgb = (rgb: [number, number, number]): Rgb => ({ a: 255, r: rgb[0], g: rgb[1], b: rgb[2] })

  return [
    toRgb(rgbFromHSV(Math.min(hue + hueCoefficient * 8, 360), saturation, Math.min(value + 0.3, 1))),
    toRgb(rgbFromHSV(Math.min(hue + hueCoefficient * 4, 360), saturation, Math.min(value + 0.15, 1))),
    toRgb(rgbFromHSV(Math.max(hue - hueCoefficient2 * 4, 0), saturation, Math.max(value - 0.2, 0))),
    toRgb(rgbFromHSV(Math.max(hue - hueCoefficient2 * 8, 0), saturation, Math.max(value - 0.3, 0))),
  ]
}

/** `ConvertToCMYKColor` —— [cyan, magenta, yellow, blackKey]，各 0..1 */
export function convertToCMYK(c: Rgb): [number, number, number, number] {
  if (c.r === 0 && c.g === 0 && c.b === 0) return [0, 0, 0, 1]

  const red = c.r / 255
  const green = c.g / 255
  const blue = c.b / 255
  const blackKey = 1 - Math.max(red, Math.max(green, blue))

  if (1 - blackKey === 0) return [0, 0, 0, 1]

  return [
    (1 - red - blackKey) / (1 - blackKey),
    (1 - green - blackKey) / (1 - blackKey),
    (1 - blue - blackKey) / (1 - blackKey),
    blackKey,
  ]
}

/** `ConvertToHSIColor` —— [hue, saturation, intensity] */
export function convertToHSI(c: Rgb): [number, number, number] {
  if (c.r === 0 && c.g === 0 && c.b === 0) return [0, 0, 0]

  const intensity = (c.r / 255 + c.g / 255 + c.b / 255) / 3
  const min = min255(c.r, c.g, c.b)
  return [getHue(c.r, c.g, c.b), 1 - min / intensity, intensity]
}

/** `ConvertToHWBColor` —— [hue, whiteness, blackness] */
export function convertToHWB(c: Rgb): [number, number, number] {
  return [getHue(c.r, c.g, c.b), min255(c.r, c.g, c.b), 1 - max255(c.r, c.g, c.b)]
}

/**
 * `ConvertToCIEXYZColor` —— sRGB → CIE XYZ（D65）。
 * 🔴 矩阵常量是 Bruce Lindbloom 的高精度值，别换成四处流行的 0.4124/0.3576 近似版，
 * 那会让 `%Xv/%Yv/%Zv` 的第 4 位小数不一致。
 */
export function convertToCIEXYZ(c: Rgb): [number, number, number] {
  const r = c.r / 255
  const g = c.g / 255
  const b = c.b / 255

  // 反 companding：解除 gamma
  const rLinear = r > 0.04045 ? Math.pow((r + 0.055) / 1.055, 2.4) : r / 12.92
  const gLinear = g > 0.04045 ? Math.pow((g + 0.055) / 1.055, 2.4) : g / 12.92
  const bLinear = b > 0.04045 ? Math.pow((b + 0.055) / 1.055, 2.4) : b / 12.92

  return [
    rLinear * 0.41239079926595948 + gLinear * 0.35758433938387796 + bLinear * 0.18048078840183429,
    rLinear * 0.21263900587151036 + gLinear * 0.71516867876775593 + bLinear * 0.07219231536073372,
    rLinear * 0.01933081871559185 + gLinear * 0.11919477979462599 + bLinear * 0.95053215224966058,
  ]
}

/** `GetCIELABColorFromCIEXYZ`（私有）—— XYZ → CIE L*a*b*（D65 白点） */
function cielabFromXYZ(x: number, y: number, z: number): [number, number, number] {
  const xN = 0.9504559270516717
  const yN = 1.0
  const zN = 1.0890577507598784

  let xs = x / xN
  let ys = y / yN
  let zs = z / zN

  const delta = 6 / 29
  const m = (1 / 3) * Math.pow(delta, -2)
  const t = Math.pow(delta, 3)

  const fx = xs > t ? Math.pow(xs, 1 / 3) : xs * m + 16 / 116
  const fy = ys > t ? Math.pow(ys, 1 / 3) : ys * m + 16 / 116
  const fz = zs > t ? Math.pow(zs, 1 / 3) : zs * m + 16 / 116

  return [116 * fy - 16, 500 * (fx - fy), 200 * (fy - fz)]
}

/** `ConvertToCIELABColor` */
export function convertToCIELAB(c: Rgb): [number, number, number] {
  const [x, y, z] = convertToCIEXYZ(c)
  return cielabFromXYZ(x, y, z)
}

/** `GetNaturalColorFromHue`（私有）—— 色相 → 自然色名（如 `R0` / `Y0` / `G255`） */
export function getNaturalHue(hue: number): string {
  if (hue < 60) return `R${formatDouble(roundDigits(hue / 0.6, 0))}`
  if (hue < 120) return `Y${formatDouble(roundDigits((hue - 60) / 0.6, 0))}`
  if (hue < 180) return `G${formatDouble(roundDigits((hue - 120) / 0.6, 0))}`
  if (hue < 240) return `C${formatDouble(roundDigits((hue - 180) / 0.6, 0))}`
  if (hue < 300) return `B${formatDouble(roundDigits((hue - 240) / 0.6, 0))}`
  return `M${formatDouble(roundDigits((hue - 300) / 0.6, 0))}`
}

/**
 * `ConvertToNaturalColor` —— [色相串, whiteness, blackness]。
 * 🔴 返回的"色相"是**字符串**（`R0`），不是角度。
 */
export function convertToNatural(c: Rgb): [string, number, number] {
  return [getNaturalHue(getHue(c.r, c.g, c.b)), min255(c.r, c.g, c.b), 1 - max255(c.r, c.g, c.b)]
}

/* -------------------------------------------------------------------------- */
/* `%XX` 占位符引擎                                                            */
/* -------------------------------------------------------------------------- */

/** `DefaultFormatTypes` —— 每个参数类型的默认格式字符 */
export const DEFAULT_FORMAT_TYPES: Readonly<Record<string, string>> = {
  Re: 'b', // 红色   字节
  Gr: 'b',
  Bl: 'b',
  Al: 'b', // 透明度 字节
  Cy: 'p', // 青     百分比
  Ma: 'p',
  Ye: 'p',
  Bk: 'p', // 黑键   百分比
  Hu: 'i', // 色相   整数
  Hn: 'i', // 自然色相 字符串
  Si: 'p', // 饱和度(HSI)
  Sl: 'p', // 饱和度(HSL)
  Sb: 'p', // 饱和度(HSB)
  Br: 'p', // 亮度
  In: 'p', // 强度
  Ll: 'p', // 亮度(HSL)
  Lc: 'p', // 亮度(CIELAB)
  Va: 'p', // 明度
  Wh: 'p', // 白度
  Bn: 'p', // 黑度
  Ca: 'p', // 色度 A
  Cb: 'p', // 色度 B
  Xv: 'i', // X 值   整数
  Yv: 'i',
  Zv: 'i',
  Dr: 'i', // 十进制(RGB)
  Dv: 'i', // 十进制(BGR)
}

/**
 * `FormatTypeToStringFormatters` —— 合法的"显式格式字符"集合。
 * 🔴 只用于**判断** `%ReX` 里的 `X` 是不是格式字符；`'b'`/`'s'` 的值虽然是别的东西，
 * 但真正的取值在 `colorByteFormatted` 里（`'b'`/`'s'` 走单参 `ToString()`，即十进制）。
 */
export const FORMAT_KINDS: Readonly<Record<string, string>> = {
  b: 'b',
  h: 'x1',
  H: 'X1',
  x: 'x2',
  X: 'X2',
  f: '0.##',
  F: '.##',
  p: '%',
  i: 'i',
  s: 's',
}

/** `ColorByteFormatted` */
function colorByteFormatted(value: number, paramFormat: string): string {
  switch (paramFormat) {
    case 'b':
      // 🔴 走**单参** ToString()，即十进制。`FormatTypeToStringFormatters['b'] = "b"` 那行是死的，
      //    不要照抄成 `value.toString('b')`（那会得到字面量 "b"）。
      return String(value)
    case 'h':
    case 'H':
      // 🔴 整除：`(byte / 16)` 在 C# 里是整数除法，不是浮点
      return formatHex1(Math.trunc(value / 16), paramFormat === 'H')
    case 'x':
    case 'X':
      return formatHex2(value, paramFormat === 'X')
    case 'f':
      return formatFixed2(value / 255, true)
    case 'F':
      return formatFixed2(value / 255, false)
    default:
      return String(value)
  }
}

/** 格式化十六进制。 */
function formatHex1(v: number, upper: boolean): string {
  const s = v.toString(16)
  return upper ? s.toUpperCase() : s
}

/** 格式化十六进制。 */
function formatHex2(v: number, upper: boolean): string {
  const s = v.toString(16).padStart(2, '0')
  return upper ? s.toUpperCase() : s
}

/** `GetStringRepresentation(color, paramFormat, paramType)`（私有重载） */
function formatParam(c: Rgb, paramFormat: string, paramType: string): string {
  if (!(paramType in DEFAULT_FORMAT_TYPES) || !(paramFormat in FORMAT_KINDS)) return ''

  switch (paramType) {
    case 'Re':
      return colorByteFormatted(c.r, paramFormat)
    case 'Gr':
      return colorByteFormatted(c.g, paramFormat)
    case 'Bl':
      return colorByteFormatted(c.b, paramFormat)
    case 'Al':
      return colorByteFormatted(c.a, paramFormat)

    case 'Cy':
      return formatDouble(roundHalfEven(convertToCMYK(c)[0] * 100))
    case 'Ma':
      return formatDouble(roundHalfEven(convertToCMYK(c)[1] * 100))
    case 'Ye':
      return formatDouble(roundHalfEven(convertToCMYK(c)[2] * 100))
    case 'Bk':
      return formatDouble(roundHalfEven(convertToCMYK(c)[3] * 100))

    case 'Hu':
      return formatDouble(roundHalfEven(convertToHSB(c)[0]))
    case 'Hn':
      return convertToNatural(c)[0]
    case 'Sb':
      return formatDouble(roundHalfEven(convertToHSB(c)[1] * 100))
    case 'Si':
      return formatDouble(roundHalfEven(convertToHSI(c)[1] * 100))
    case 'Sl':
      return formatDouble(roundHalfEven(convertToHSL(c.r, c.g, c.b)[1] * 100))

    // 明度与亮度在 HSB 里是同一个量，二者合并
    case 'Va':
    case 'Br':
      return formatDouble(roundHalfEven(convertToHSB(c)[2] * 100))
    case 'In':
      return formatDouble(roundHalfEven(convertToHSI(c)[2] * 100))
    case 'Ll':
      return formatDouble(roundHalfEven(convertToHSL(c.r, c.g, c.b)[2] * 100))

    case 'Lc':
      return formatDouble(roundDigits(convertToCIELAB(c)[0], 2))
    case 'Ca':
      return formatDouble(roundDigits(convertToCIELAB(c)[1], 2))
    case 'Cb':
      return formatDouble(roundDigits(convertToCIELAB(c)[2], 2))

    case 'Wh':
      return formatDouble(roundHalfEven(convertToHWB(c)[1] * 100))
    case 'Bn':
      return formatDouble(roundHalfEven(convertToHWB(c)[2] * 100))

    case 'Xv':
      return formatDouble(roundDigits(convertToCIEXYZ(c)[0] * 100, 4))
    case 'Yv':
      return formatDouble(roundDigits(convertToCIEXYZ(c)[1] * 100, 4))
    case 'Zv':
      return formatDouble(roundDigits(convertToCIEXYZ(c)[2] * 100, 4))

    case 'Dr':
      return String(c.r * 65536 + c.g * 256 + c.b)
    case 'Dv':
      return String(c.r + c.g * 256 + c.b * 65536)
    default:
      return ''
  }
}

/**
 * `ColorFormatHelper.GetStringRepresentation(color, formatString)` —— `%XX` 占位符替换。
 *
 * 遍历规则含 `Length - 2` / `Length - 3` 两个提前退出条件。
 * 替换后串变短时不会抛（JS 的 indexOf 越界返回 -1，天然等价于"就地结束"）。
 */
export function getStringRepresentation(c: Rgb, formatString: string): string {
  let fmt = formatString
  let pos = fmt.indexOf('%', 0)

  while (pos !== -1) {
    if (pos >= fmt.length - 2) break

    const paramType = fmt.substring(pos + 1, pos + 3)
    let paramCount = 3
    const defaultFormat = DEFAULT_FORMAT_TYPES[paramType]

    if (defaultFormat !== undefined) {
      let paramFormat: string
      if (pos >= fmt.length - 3) {
        paramFormat = defaultFormat
        paramCount = 2
      } else {
        paramFormat = fmt[pos + 3]
        if (!(paramFormat in FORMAT_KINDS)) {
          paramFormat = defaultFormat
          paramCount = 2
        }
      }

      fmt = fmt.slice(0, pos) + formatParam(c, paramFormat, paramType) + fmt.slice(pos + paramCount + 1)
    }

    // 🔴 替换后串变短时若按 `pos + 1` 继续，C# 的语义会越界；
    //    JS 的 indexOf 越界返回 -1，天然等价于"就地结束"，故此处不需要额外夹取。
    pos = fmt.indexOf('%', pos + 1)
  }

  return fmt
}

/** `ColorFormatHelper.GetColorNameParameter()` */
export const COLOR_NAME_PARAMETER = '%Na'

/**
 * 「颜色名」用哪种语言显示。
 *
 * 🔴 颜色名是**颜色本身的数据**，不是界面文案 —— 所以不进词条表。
 *    中文态显示中文名（珊瑚色），英文态显示英文分桶名（Coral）。
 */
export type ColorNameLocale = 'zh-CN' | 'en-US'

/**
 * 颜色标识符 → 英文分桶名（`TEXT_COLOR_LIGHTGRAY` → "Lightgray"）。
 *
 * 🔴 与 `utils/color.ts` 里 `DataColor.colorName`（注释写明「英文分桶名」）同一套命名法，
 *    两处保持一致 —— 英文态下颜色名不会一会儿 "Lightgray" 一会儿 "LightGray"。
 */
export function getColorNameFromIdentifierEn(identifier: string): string {
  return sentenceCase(identifier.replace(/^TEXT_COLOR_/, ''))
}

/**
 * `ColorRepresentationHelper.ReplaceName` —— 把 `%Na` 换成色名。
 *
 * @param locale 只影响**色名**的显示语言，不影响任何数值；缺省中文（保持旧行为）。
 */
export function replaceColorName(text: string, c: Rgb, locale: ColorNameLocale = 'zh-CN'): string {
  const identifier = getColorNameIdentifier(c.r, c.g, c.b)
  const name =
    locale === 'en-US' ? getColorNameFromIdentifierEn(identifier) : getColorNameFromIdentifier(identifier)
  return text.split(COLOR_NAME_PARAMETER).join(name)
}

/* -------------------------------------------------------------------------- */
/* 14 种格式                                                                   */
/* -------------------------------------------------------------------------- */

/** 规范名（驼峰）—— 用于查默认格式串。顺序 = 旧 VM 的构建顺序 = 页面展示顺序 */
export const FORMAT_KEYS = [
  'HEX',
  'RGB',
  'HSL',
  'HSV',
  'CMYK',
  'HSB',
  'HSI',
  'HWB',
  'NCol',
  'CIELAB',
  'CIEXYZ',
  'VEC4',
  'Decimal',
  'HEX Int',
] as const

export type ColorFormatKey = (typeof FORMAT_KEYS)[number]

/** 默认格式串表（按**规范名**索引） */
const DEFAULT_FORMATS: Readonly<Record<string, string>> = {
  HEX: '%Rex%Grx%Blx',
  RGB: 'rgb(%Re, %Gr, %Bl)',
  HSL: 'hsl(%Hu, %Sl%, %Ll%)',
  HSV: 'hsv(%Hu, %Sb%, %Va%)',
  CMYK: 'cmyk(%Cy%, %Ma%, %Ye%, %Bk%)',
  HSB: 'hsb(%Hu, %Sb%, %Br%)',
  HSI: 'hsi(%Hu, %Si%, %In%)',
  HWB: 'hwb(%Hu, %Wh%, %Bn%)',
  NCol: '%Hn, %Wh%, %Bn%',
  CIELAB: 'CIELab(%Lc, %Ca, %Cb)',
  CIEXYZ: 'XYZ(%Xv, %Yv, %Zv)',
  VEC4: '(%Reff, %Grff, %Blff, 1f)',
  Decimal: '%Dv',
  'HEX Int': '0xFF%ReX%GrX%BlX',
}

/**
 * `ColorFormatHelper.GetDefaultFormat` —— 大小写**无关**查表。
 *
 * 🔴 这里是大小写**无关**查表（键先 `toLowerCase`）；未知名返回空串。
 */
export function getDefaultFormat(formatName: string): string {
  const key = FORMAT_KEYS.find((k) => k.toLowerCase() === (formatName ?? '').toLowerCase())
  return key ? DEFAULT_FORMATS[key] : ''
}

/** 每个格式的**展示标签** = 格式名大写 */
export function formatLabel(key: string): string {
  return key.toUpperCase()
}

/**
 * `ColorFormatModel.GetColorText` —— 页面每个格式行显示的文本。
 *
 * 等价于 `ReplaceName(GetStringRepresentation(color, GetDefaultFormat(name)))`。
 *
 * @param locale 只影响**色名**的显示语言；缺省中文（保持旧行为）。
 */
export function getColorText(c: Rgb, formatKey: string, locale: ColorNameLocale = 'zh-CN'): string {
  return replaceColorName(getStringRepresentation(c, getDefaultFormat(formatKey)), c, locale)
}

/** 一次性取全部 14 种格式的展示文本（顺序同 `FORMAT_KEYS`） */
export function getAllColorTexts(
  c: Rgb,
  locale: ColorNameLocale = 'zh-CN',
): { key: string; label: string; text: string }[] {
  return FORMAT_KEYS.map((key) => ({ key, label: formatLabel(key), text: getColorText(c, key, locale) }))
}

/* -------------------------------------------------------------------------- */
/* HEX 输入框三件套（对齐 `Yuandl.ThemeUI.Helpers.ColorHelper` 与 `ColorConverter`）  */
/* -------------------------------------------------------------------------- */

/**
 * HEX 输入框的准入正则 —— 旧 `HexCode_TextChanged` 用的就是这一条。
 * 🔴 只放行 3 位或 6 位十六进制（可选前导 `#`）。因此下面几个"看起来像颜色"的串
 * 根本走不到解析：`#12`(2 位)、`#fffff`(5 位)、`#`、空串、带空格、`ggg`。
 * 它们的实际解析行为已留在基准 `hex` 里，但页面里不可达。
 */
export const HEX_INPUT_PATTERN = /^#?([0-9A-Fa-f]{3}){1,2}$/

/**
 * `ThemeUI.Helpers.ColorHelper.FormatHexColorString` —— 补 `#`、3 位展成 6 位。
 *
 * ⚠️ 只覆盖**可达**输入。`HexCode_TextChanged` 先用 `HEX_INPUT_PATTERN` 卡一遍，
 * 所以真 DLL 里那些"非十六进制也照样补 `#` 并展开"的分支（实测 `"ggg"` → `"ggg"` 原样返回）
 * 走不到；本实现遇到 `"ggg"` 会给出 `"#gggggg"`。差异清单见 README §6.52。
 */
export function formatHexColorString(hexColor: string): string {
  let s = hexColor ?? ''
  if (!s.startsWith('#')) s = '#' + s
  if (s.length === 4) {
    s = `#${s[1]}${s[1]}${s[2]}${s[2]}${s[3]}${s[3]}`
  }
  return s
}

/**
 * `System.Drawing.ColorConverter.ConvertFromString`（实为 `ColorTranslator.FromHtml`）的解析。
 *
 * ⚠️ 与 `utils/color.ts` 的 `parseHexColor` **语义不同**，别混用：
 * - 这里（`FromHtml`）：6 位 = **RRGGBB（不透明）**，8 位 = **AARRGGBB**；
 * - `utils/color.ts` 的 `parseHexColor` 是 WPF `ColorConverter` 语义：8 位 = AARRGGBB、
 *   6 位 = **FFRRGGBB**，两者在 6 位时结论一致，但 3/4 位展开规则不同。
 *
 * 拿不到颜色时返回 `null`（不抛异常）。
 */
export function parseColorConverterHex(text: string): Rgb | null {
  const s = (text ?? '').trim()
  if (!s.startsWith('#')) return null
  const hex = s.slice(1)
  if (!/^[0-9A-Fa-f]+$/.test(hex)) return null

  if (hex.length === 6) {
    return { a: 255, r: parseInt(hex.slice(0, 2), 16), g: parseInt(hex.slice(2, 4), 16), b: parseInt(hex.slice(4, 6), 16) }
  }
  if (hex.length === 8) {
    return {
      a: parseInt(hex.slice(0, 2), 16),
      r: parseInt(hex.slice(2, 4), 16),
      g: parseInt(hex.slice(4, 6), 16),
      b: parseInt(hex.slice(6, 8), 16),
    }
  }
  return null
}

/** `ColorHelper.ColorToHex(color)` —— 小写 RRGGBB，**不带** `#` */
export function colorToHex(c: Rgb): string {
  return toHex2(c.r) + toHex2(c.g) + toHex2(c.b)
}

/**
 * `ColorHelper.ColorToHex(color, existingText)` —— 第二个参数用来"保留用户输入的 `#`"。
 * 判据是 `StartsWith("#")`（基准里 `"  #abc  "` → `"aabbcc"`，即前导空格不认）。
 */
export function colorToHexKeepingHash(c: Rgb, existingText: string): string {
  return ((existingText ?? '').startsWith('#') ? '#' : '') + colorToHex(c)
}

/** 转换为十六进制。 */
function toHex2(v: number): string {
  return v.toString(16).padStart(2, '0')
}

/* -------------------------------------------------------------------------- */
/* 取色后的剪贴板内容                                                          */
/* -------------------------------------------------------------------------- */

/**
 * `System.Drawing.Color.Name` —— **取色结果写进剪贴板的就是这个字符串**。
 *
 * 🔴 需求卡与直觉都会说"这里放的是英文色名（Red / Lime）"，**实测不是**：
 * `Bitmap.GetPixel` 回来的是 `Color.FromArgb(argb)` 造出来的**非命名色**，而 `.Name`
 * 对非命名色返回的是 `Convert.ToString(argb, 16)` —— 即
 * **ARGB 32 位值的十六进制小写串，无 `#`、无前导零补齐**：
 *
 * | ARGB | 输入 (a,r,g,b) | `.Name` |
 * | --- | --- | --- |
 * | `0xFFFF0000` | 255,255,0,0 | `"ffff0000"` |
 * | `0x00FF0000` | 0,255,0,0 | `"ff0000"` ← alpha=0 且值落在正区间，只有 6 位 |
 * | `0x00000000` | 0,0,0,0 | `"0"` |
 * | `0xFFAABBCC` | 255,170,187,204 | `"ffaabbcc"` |
 *
 * 取证在 `tools/oracle-colorformats` 的 `nameProbe`（复刻 `Bitmap.GetPixel` 那条真实路径）。
 */
export function drawingColorName(c: Rgb): string {
  const argb = ((c.a << 24) | (c.r << 16) | (c.g << 8) | c.b) >>> 0
  return argb.toString(16)
}
