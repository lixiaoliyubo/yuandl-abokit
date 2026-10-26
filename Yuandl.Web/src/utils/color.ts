/**
 * 颜色命名与转换
 * ----------------------------------------------------------------------------
 *   ColorNameHelper.GetColorNameIdentifier      —— HSL 分桶 → TEXT_COLOR_XXX 标识符
 *   ColorRepresentationHelper.GetColorNameFromColorIdentifier —— TEXT_COLOR_XXX → 中文名
 *   ColorFormatHelper.ConvertToHSLColor         —— RGB → HSL（含 System.Drawing.Color.GetHue 的 float32 语义）
 *   StringHelper.SentenceCase                   —— 首字母大写
 *   Models/DataColor.ToModel                    —— hex → DataColor（反差色=补色）
 *
 * 关键语义：`GetHue()` 全程 float32（单精度），必须用 `Math.fround` 逐运算对齐，
 * 否则与 .NET 在分桶边界处可能差一个 bucket。已由 oracle-color + test-color 逐字节验证。
 */

export interface DataColor {
  /** WPF 颜色名（如 AliceBlue） */
  name: string
  /** #AARRGGBB */
  colorValue: string
  /** #AARRGGBB 反差色（补色） */
  colorEntary: string
  /** 英文分桶名（如 Lightblue） */
  colorName: string
  /** 中文名（如 爱丽丝蓝） */
  colorTitle: string
  /** "r,g,b" */
  colorRgb: string
  /** TEXT_COLOR_XXX */
  identifier: string
  isFollow: boolean
}

/* -------------------------------------------------------------------------- */
/* System.Drawing.Color.GetHue() 的 float32 逐运算对齐                         */
/* -------------------------------------------------------------------------- */
/**
 * `System.Drawing.Color.GetHue()` —— 全程 float32 舍入的单精度语义。
 *
 * 🔴 导出给 `utils/colorFormats.ts` 复用：取色工具的 6 个色彩空间换算全部经由此函数，
 * 边界处差一个 float32 舍入就会让分桶/百分比不一致。不要在这里"顺手简化"。
 */
export function getHue(r: number, g: number, b: number): number {
  if (r === g && g === b) return 0

  const rf = Math.fround(r / 255)
  const gf = Math.fround(g / 255)
  const bf = Math.fround(b / 255)

  let max: number
  let min: number
  if (rf > gf) {
    max = rf
    min = gf
  } else {
    max = gf
    min = rf
  }
  if (bf > max) max = bf
  if (bf < min) min = bf

  const delta = Math.fround(max - min)
  let hue = 0
  if (rf === max) {
    hue = Math.fround(Math.fround(gf - bf) / delta)
  } else if (gf === max) {
    hue = Math.fround(Math.fround(Math.fround(bf - rf) / delta) + 2.0)
  } else {
    hue = Math.fround(Math.fround(Math.fround(rf - gf) / delta) + 4.0)
  }

  hue = Math.fround(hue * 60.0)
  if (hue < 0.0) hue = Math.fround(hue + 360.0)
  return hue
}

/** `ColorFormatHelper.ConvertToHSLColor` —— 返回 [hue(0..360 float), sat(0..1), light(0..1)] */
export function convertToHSL(r: number, g: number, b: number): [number, number, number] {
  const min = Math.min(r, g, b) / 255
  const max = Math.max(r, g, b) / 255
  const lightness = (max + min) / 2

  if (lightness === 0 || min === max) {
    return [getHue(r, g, b), 0, lightness]
  } else if (lightness > 0 && lightness <= 0.5) {
    return [getHue(r, g, b), (max - min) / (max + min), lightness]
  }
  return [getHue(r, g, b), (max - min) / (2 - (max + min)), lightness]
}

/* -------------------------------------------------------------------------- */
/* ColorNameHelper.GetColorNameIdentifier —— HSL 分桶                          */
/* -------------------------------------------------------------------------- */

const HUE_LIMITS_SAT_1 = [8, 0, 0, 44, 0, 0, 0, 63, 0, 0, 122, 0, 134, 0, 0, 0, 0, 166, 176, 241, 0, 256, 0]
const HUE_LIMITS_SAT_2 = [0, 10, 0, 32, 46, 0, 0, 0, 61, 0, 106, 0, 136, 144, 0, 0, 0, 158, 166, 241, 0, 0, 256]
const HUE_LIMITS_SAT_3 = [0, 8, 0, 0, 39, 46, 0, 0, 0, 71, 120, 0, 131, 144, 0, 0, 163, 0, 177, 211, 249, 0, 256]
const HUE_LIMITS_SAT_4 = [0, 11, 26, 0, 0, 38, 45, 0, 0, 56, 100, 121, 129, 0, 140, 0, 180, 0, 0, 224, 241, 0, 256]
const HUE_LIMITS_SAT_5 = [0, 13, 27, 0, 0, 36, 45, 0, 0, 59, 118, 0, 127, 136, 142, 0, 185, 0, 0, 216, 239, 0, 256]

const LUM_LIMITS_LOW = [130, 100, 115, 100, 100, 100, 110, 75, 100, 90, 100, 100, 100, 100, 80, 100, 100, 100, 100, 100, 100, 100, 100]
const LUM_LIMITS_HIGH = [170, 170, 170, 155, 170, 170, 170, 170, 170, 115, 170, 170, 170, 170, 170, 170, 170, 170, 150, 150, 170, 140, 165]

const COLOR_NAMES_LIGHT = [
  'TEXT_COLOR_CORAL', 'TEXT_COLOR_ROSE', 'TEXT_COLOR_LIGHTORANGE', 'TEXT_COLOR_TAN', 'TEXT_COLOR_TAN',
  'TEXT_COLOR_LIGHTYELLOW', 'TEXT_COLOR_LIGHTYELLOW', 'TEXT_COLOR_TAN', 'TEXT_COLOR_LIGHTGREEN', 'TEXT_COLOR_LIME',
  'TEXT_COLOR_LIGHTGREEN', 'TEXT_COLOR_LIGHTGREEN', 'TEXT_COLOR_AQUA', 'TEXT_COLOR_SKYBLUE', 'TEXT_COLOR_LIGHTTURQUOISE',
  'TEXT_COLOR_PALEBLUE', 'TEXT_COLOR_LIGHTBLUE', 'TEXT_COLOR_ICEBLUE', 'TEXT_COLOR_PERIWINKLE', 'TEXT_COLOR_LAVENDER',
  'TEXT_COLOR_PINK', 'TEXT_COLOR_TAN', 'TEXT_COLOR_ROSE',
]
const COLOR_NAMES_MID = [
  'TEXT_COLOR_CORAL', 'TEXT_COLOR_RED', 'TEXT_COLOR_ORANGE', 'TEXT_COLOR_BROWN', 'TEXT_COLOR_TAN',
  'TEXT_COLOR_GOLD', 'TEXT_COLOR_YELLOW', 'TEXT_COLOR_OLIVEGREEN', 'TEXT_COLOR_OLIVEGREEN', 'TEXT_COLOR_GREEN',
  'TEXT_COLOR_GREEN', 'TEXT_COLOR_BRIGHTGREEN', 'TEXT_COLOR_TEAL', 'TEXT_COLOR_AQUA', 'TEXT_COLOR_TURQUOISE',
  'TEXT_COLOR_PALEBLUE', 'TEXT_COLOR_BLUE', 'TEXT_COLOR_BLUEGRAY', 'TEXT_COLOR_INDIGO', 'TEXT_COLOR_PURPLE',
  'TEXT_COLOR_PINK', 'TEXT_COLOR_BROWN', 'TEXT_COLOR_RED',
]
const COLOR_NAMES_DARK = [
  'TEXT_COLOR_BROWN', 'TEXT_COLOR_DARKRED', 'TEXT_COLOR_BROWN', 'TEXT_COLOR_BROWN', 'TEXT_COLOR_BROWN',
  'TEXT_COLOR_DARKYELLOW', 'TEXT_COLOR_DARKYELLOW', 'TEXT_COLOR_BROWN', 'TEXT_COLOR_DARKGREEN', 'TEXT_COLOR_DARKGREEN',
  'TEXT_COLOR_DARKGREEN', 'TEXT_COLOR_DARKGREEN', 'TEXT_COLOR_DARKTEAL', 'TEXT_COLOR_DARKTEAL', 'TEXT_COLOR_DARKTEAL',
  'TEXT_COLOR_DARKBLUE', 'TEXT_COLOR_DARKBLUE', 'TEXT_COLOR_BLUEGRAY', 'TEXT_COLOR_INDIGO', 'TEXT_COLOR_DARKPURPLE',
  'TEXT_COLOR_PLUM', 'TEXT_COLOR_BROWN', 'TEXT_COLOR_DARKRED',
]

/** 获取颜色名称标识符。 */
export function getColorNameIdentifier(r: number, g: number, b: number): string {
  const [hue0, sat0, lum0] = convertToHSL(r, g, b)
  const hue = (hue0 === 0 ? 0 : hue0 / 360) * 255
  const sat = sat0 * 255
  const lum = lum0 * 255

  if (lum > 240) return 'TEXT_COLOR_WHITE'
  else if (lum < 20) return 'TEXT_COLOR_BLACK'

  if (sat <= 20) {
    if (lum > 170) return 'TEXT_COLOR_LIGHTGRAY'
    else if (lum > 100) return 'TEXT_COLOR_GRAY'
    else return 'TEXT_COLOR_DARKGRAY'
  }

  let pHueLimits: number[]
  if (sat > 20 && sat <= 75) pHueLimits = HUE_LIMITS_SAT_1
  else if (sat > 75 && sat <= 115) pHueLimits = HUE_LIMITS_SAT_2
  else if (sat > 115 && sat <= 150) pHueLimits = HUE_LIMITS_SAT_3
  else if (sat > 150 && sat <= 240) pHueLimits = HUE_LIMITS_SAT_4
  else pHueLimits = HUE_LIMITS_SAT_5

  let colorIndex = -1
  for (let i = 0; i < COLOR_NAMES_MID.length; i++) {
    if (hue < pHueLimits[i]) {
      colorIndex = i
      break
    }
  }

  if (colorIndex !== -1) {
    if (lum > LUM_LIMITS_HIGH[colorIndex]) return COLOR_NAMES_LIGHT[colorIndex]
    else if (lum < LUM_LIMITS_LOW[colorIndex]) return COLOR_NAMES_DARK[colorIndex]
    else return COLOR_NAMES_MID[colorIndex]
  }
  return ''
}

/* -------------------------------------------------------------------------- */
/* ColorNameHelper.getName —— WPF 颜色名 → 中文名（141 条）                    */
/* -------------------------------------------------------------------------- */
const COLOR_NAME_ZH: Record<string, string> = {
  AliceBlue: '爱丽丝蓝', PaleGoldenrod: '浅秋麒麟黄', Orchid: '兰花紫', OrangeRed: '橙红', Orange: '橙色',
  OliveDrab: '橄榄土褐', Olive: '橄榄色', OldLace: '古董花边', Navy: '海军蓝', NavajoWhite: '纳瓦荷白',
  Moccasin: '鹿皮鞋', MistyRose: '薄雾玫瑰', MintCream: '薄荷奶油', MidnightBlue: '午夜蓝',
  MediumVioletRed: '中等紫红', MediumTurquoise: '中等绿宝石', MediumSpringGreen: '中等春绿', MediumSlateBlue: '中等板岩蓝',
  LightSkyBlue: '浅天蓝', LightSlateGray: '浅板岩灰', LightSteelBlue: '浅钢蓝', LightYellow: '浅黄色', Lime: '纯绿',
  LimeGreen: '酸橙绿', PaleGreen: '淡绿色', Linen: '亚麻色', Maroon: '栗色', MediumAquamarine: '中等碧绿',
  MediumBlue: '中等蓝', MediumOrchid: '中等兰花紫', MediumPurple: '中等紫色', MediumSeaGreen: '中等海绿色',
  Magenta: '品红', PaleTurquoise: '淡绿宝石', PaleVioletRed: '淡紫罗兰红', PapayaWhip: '木瓜鞭', SlateGray: '板岩灰',
  Snow: '雪白', SpringGreen: '春绿色', SteelBlue: '钢蓝', Tan: '黄褐色', Teal: '水鸭色', SlateBlue: '板岩蓝',
  Thistle: '蓟', Transparent: '透明', Turquoise: '绿宝石', Violet: '紫罗兰', Wheat: '小麦色', White: '白色',
  WhiteSmoke: '白烟', Tomato: '番茄红', LightSeaGreen: '浅海绿色', SkyBlue: '天蓝', Sienna: '锡耶纳色',
  PeachPuff: '桃色', Peru: '秘鲁色', Pink: '粉色', Plum: '李子色', PowderBlue: '粉蓝', Purple: '紫色', Silver: '银色',
  Red: '红色', RoyalBlue: '皇家蓝', SaddleBrown: '马鞍棕', Salmon: '鲑鱼色', SandyBrown: '沙棕色', SeaGreen: '海绿色',
  SeaShell: '贝壳色', RosyBrown: '玫瑰棕', Yellow: '黄色', LightSalmon: '浅鲑鱼色', LightGreen: '浅绿色', DarkRed: '深红色',
  DarkOrchid: '深兰花紫', DarkOrange: '深橙色', DarkOliveGreen: '深橄榄绿', DarkMagenta: '深品红', DarkKhaki: '深卡其布',
  DarkGreen: '深绿色', DarkGray: '深灰色', DarkGoldenrod: '深金菊黄', DarkCyan: '深青色', DarkBlue: '深蓝色', Cyan: '青色',
  Crimson: '深红色', Cornsilk: '玉米丝色', CornflowerBlue: '矢车菊蓝', Coral: '珊瑚色', Chocolate: '巧克力色',
  AntiqueWhite: '古董白', Aqua: '水色', Aquamarine: '碧绿色', Azure: '天蓝色', Beige: '米色', Bisque: '浅肉色',
  DarkSalmon: '深鲑鱼色', Black: '黑色', Blue: '蓝色', BlueViolet: '蓝紫色', Brown: '棕色', BurlyWood: '粗糙木色',
  CadetBlue: '军校蓝', Chartreuse: '查特酒绿', BlanchedAlmond: '漂白杏仁', DarkSeaGreen: '暗海绿色', DarkSlateBlue: '暗板岩蓝',
  DarkSlateGray: '暗板岩灰', HotPink: '热粉色', IndianRed: '印度红', Indigo: '靛蓝', Ivory: '象牙色', Khaki: '卡其色',
  Lavender: '薰衣草色', Honeydew: '蜜露色', LavenderBlush: '薰衣草腮红', LemonChiffon: '柠檬绸', LightBlue: '浅蓝色',
  LightCoral: '浅珊瑚色', LightCyan: '浅青色', LightGoldenrodYellow: '浅金菊黄', LightGray: '浅灰色', LawnGreen: '草坪绿',
  LightPink: '浅粉色', GreenYellow: '绿黄色', Gray: '灰色', DarkTurquoise: '深绿宝石', DarkViolet: '深紫罗',
  DeepSkyBlue: '深天蓝', DimGray: '暗灰色', DodgerBlue: '道奇蓝', Green: '绿色', Firebrick: '火砖红', ForestGreen: '森林绿',
  Fuchsia: '紫红色', Gainsboro: '甘斯伯勒灰', GhostWhite: '幽灵白', Gold: '金色', Goldenrod: '金菊黄',
  FloralWhite: '花卉白', YellowGreen: '黄绿色',
}

/** 获取名称。 */
export function getName(colorName: string): string {
  return COLOR_NAME_ZH[colorName] ?? ''
}

/* -------------------------------------------------------------------------- */
/* ColorRepresentationHelper.GetColorNameFromColorIdentifier —— TEXT_COLOR_XXX → 中文名 */
/* -------------------------------------------------------------------------- */
const COLOR_IDENTIFIER_ZH: Record<string, string> = {
  TEXT_COLOR_WHITE: '白色', TEXT_COLOR_BLACK: '黑色', TEXT_COLOR_LIGHTGRAY: '浅灰色', TEXT_COLOR_GRAY: '灰色',
  TEXT_COLOR_DARKGRAY: '深灰色', TEXT_COLOR_CORAL: '珊瑚色', TEXT_COLOR_ROSE: '玫瑰色', TEXT_COLOR_LIGHTORANGE: '浅橙色',
  TEXT_COLOR_TAN: '棕褐色', TEXT_COLOR_LIGHTYELLOW: '浅黄色', TEXT_COLOR_LIGHTGREEN: '浅绿色', TEXT_COLOR_LIME: '酸橙色',
  TEXT_COLOR_AQUA: '水绿色', TEXT_COLOR_SKYBLUE: '天蓝色', TEXT_COLOR_LIGHTTURQUOISE: '浅绿松石色', TEXT_COLOR_PALEBLUE: '淡蓝色',
  TEXT_COLOR_LIGHTBLUE: '浅蓝色', TEXT_COLOR_ICEBLUE: '冰蓝色', TEXT_COLOR_PERIWINKLE: '长春花色', TEXT_COLOR_LAVENDER: '薰衣草色',
  TEXT_COLOR_PINK: '粉色', TEXT_COLOR_RED: '红色', TEXT_COLOR_ORANGE: '橙色', TEXT_COLOR_BROWN: '棕色', TEXT_COLOR_GOLD: '金色',
  TEXT_COLOR_YELLOW: '黄色', TEXT_COLOR_OLIVEGREEN: '橄榄绿色', TEXT_COLOR_GREEN: '绿色', TEXT_COLOR_BRIGHTGREEN: '鲜绿色',
  TEXT_COLOR_TEAL: '水鸭色', TEXT_COLOR_TURQUOISE: '绿松石色', TEXT_COLOR_BLUE: '蓝色', TEXT_COLOR_BLUEGRAY: '蓝灰色',
  TEXT_COLOR_INDIGO: '靛蓝色', TEXT_COLOR_PURPLE: '紫色', TEXT_COLOR_DARKRED: '深红色', TEXT_COLOR_DARKYELLOW: '深黄色',
  TEXT_COLOR_DARKGREEN: '深绿色', TEXT_COLOR_DARKTEAL: '深水鸭色', TEXT_COLOR_DARKBLUE: '深蓝色', TEXT_COLOR_DARKPURPLE: '深紫色',
  TEXT_COLOR_PLUM: '紫红色',
}

/** 由标识符得到获取颜色名称。 */
export function getColorNameFromIdentifier(identifier: string): string {
  return COLOR_IDENTIFIER_ZH[identifier] ?? '未知颜色'
}

/* -------------------------------------------------------------------------- */
/* StringHelper.SentenceCase                                                   */
/* -------------------------------------------------------------------------- */
export function sentenceCase(str: string): string {
  const s = str.split('')
  let newSentence = true
  for (let i = 0; i < s.length; i++) {
    if (s[i] === '.' || s[i] === '?' || s[i] === '!' || s[i] === '\r') {
      newSentence = true
      continue
    }
    if (isLetterOrDigit(s[i])) {
      if (newSentence) {
        s[i] = s[i].toUpperCase()
        newSentence = false
      } else {
        s[i] = s[i].toLowerCase()
      }
    }
  }
  return s.join('')
}

/** char.IsLetterOrDigit 的 JS 等价（按 UTF-16 code unit，不拆代理对，与 .NET 一致） */
function isLetterOrDigit(ch: string): boolean {
  if (ch.length === 0) return false
  const c = ch.charCodeAt(0)
  // 数字 0-9
  if (c >= 0x30 && c <= 0x39) return true
  // A-Z a-z
  if ((c >= 0x41 && c <= 0x5a) || (c >= 0x61 && c <= 0x7a)) return true
  // 其余用正则（Unicode 字母，含中文；与 .NET char.IsLetterOrDigit 的 Unicode 分类对齐）
  return /^[\p{L}\p{N}]$/u.test(ch)
}

/* -------------------------------------------------------------------------- */
/* hex 解析 / 格式化（对齐 WPF ColorConverter.ConvertFromString 与 Color.ToString） */
/* -------------------------------------------------------------------------- */

export interface Rgba {
  r: number
  g: number
  b: number
  a: number
}

/** 解析 #AARRGGBB / #RRGGBB / #ARGB / #RGB（不带 # 亦可） */
export function parseHexColor(input: string): Rgba | null {
  let s = input.trim()
  if (s.startsWith('#')) s = s.slice(1)
  if (!/^[0-9a-fA-F]+$/.test(s)) return null

  if (s.length === 8) {
    return {
      a: parseInt(s.slice(0, 2), 16),
      r: parseInt(s.slice(2, 4), 16),
      g: parseInt(s.slice(4, 6), 16),
      b: parseInt(s.slice(6, 8), 16),
    }
  }
  if (s.length === 6) {
    return {
      a: 255,
      r: parseInt(s.slice(0, 2), 16),
      g: parseInt(s.slice(2, 4), 16),
      b: parseInt(s.slice(4, 6), 16),
    }
  }
  if (s.length === 3) {
    const r = s[0]
    const g = s[1]
    const b = s[2]
    return { a: 255, r: parseInt(r + r, 16), g: parseInt(g + g, 16), b: parseInt(b + b, 16) }
  }
  if (s.length === 4) {
    const a = s[0]
    const r = s[1]
    const g = s[2]
    const b = s[3]
    return { a: parseInt(a + a, 16), r: parseInt(r + r, 16), g: parseInt(g + g, 16), b: parseInt(b + b, 16) }
  }
  return null
}

/** 转换为十六进制。 */
function toHex2(n: number): string {
  return n.toString(16).toUpperCase().padStart(2, '0')
}

/** 转换为 ARGB 十六进制。 */
export function toArgbHex(a: number, r: number, g: number, b: number): string {
  return `#${toHex2(a)}${toHex2(r)}${toHex2(g)}${toHex2(b)}`
}

/* -------------------------------------------------------------------------- */
/* DataColor.ToModel —— hex → DataColor                                        */
/* -------------------------------------------------------------------------- */
export function colorToModel(hex: string, name = '', isFollow = false): DataColor | null {
  const rgba = parseHexColor(hex)
  if (!rgba) return null
  const { a, r, g, b } = rgba

  const identifier = getColorNameIdentifier(r, g, b)
  let colorTitle = getName(name)
  if (!colorTitle) {
    colorTitle = getColorNameFromIdentifier(identifier)
  }
  const colorName = sentenceCase(identifier.replace('TEXT_COLOR_', ''))

  return {
    name,
    colorValue: toArgbHex(a, r, g, b),
    colorEntary: toArgbHex(a, 255 - r, 255 - g, 255 - b),
    colorName,
    colorTitle,
    colorRgb: `${r},${g},${b}`,
    identifier,
    isFollow,
  }
}
