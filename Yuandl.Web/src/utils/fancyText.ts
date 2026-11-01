/**
 * 文本 → 花样字 / Unicode 变体 —— 纯前端零依赖
 * 通过 Unicode 数学字母数字符号区（U+1D400 起）与封闭字母区做「字体变体」转换，
 * 另含组合变音符实现的删除线/下划线/上划线与全角、小型大写等。
 * 注意：变体字符在部分设备字体下缺字形是正常现象（不是本工具的 bug）。
 */

/** 一种花样字变体 */
export interface FancyStyle {
  /** 变体代号（`bold` / `italic` / `fullwidth` …），同时用作列表 key */
  id: string
  /** i18n 词条 key（`pages.fancyText.style.*`），视图里用 `t(u.labelKey)` 取值 */
  labelKey: string
  /** 大写基准码位（A）、小写基准码位（a）、数字基准码位（0）；无该变体时为 undefined */
  upper?: number
  /** 小写基准码位（a）；该变体没有小写形式时为 undefined */
  lower?: number
  /** 数字基准码位（0）；该变体没有数字形式时为 undefined */
  digit?: number
  /** 后处理：组合变音符等 */
  decorate?: (s: string) => string
}

// 数学字母数字符号区各变体的基准码位
const BOLD = { upper: 0x1d400, lower: 0x1d41a, digit: 0x1d7ce }
const ITALIC = { upper: 0x1d434, lower: 0x1d44e } // h（0x210e）是保留字，单独处理
const BOLD_ITALIC = { upper: 0x1d468, lower: 0x1d482 }
const SCRIPT = { upper: 0x1d49c, lower: 0x1d4b6 }
const BOLD_SCRIPT = { upper: 0x1d4d0, lower: 0x1d4ea }
const FRAKTUR = { upper: 0x1d504, lower: 0x1d51e }
const DOUBLE_STRUCK = { upper: 0x1d538, lower: 0x1d552, digit: 0x1d7d8 }
const SANS = { upper: 0x1d5a0, lower: 0x1d5ba, digit: 0x1d7e2 }
const SANS_BOLD = { upper: 0x1d5d4, lower: 0x1d5ee, digit: 0x1d7ec }
const SANS_ITALIC = { upper: 0x1d608, lower: 0x1d622 }
const MONOSPACE = { upper: 0x1d670, lower: 0x1d68a, digit: 0x1d7f6 }

/** 数学变体的例外字符（Unicode 未按等差排列的坑位） */
const EXCEPTIONS: Record<number, string> = {
  // 斜体 h → ℎ (U+210E)
  [0x1d455]: '\u210e',
  // 花体大写 B E F H I L M R
  [0x1d49d]: '\u212c',
  [0x1d4a0]: '\u2130',
  [0x1d4a1]: '\u2131',
  [0x1d4a3]: '\u210b',
  [0x1d4a4]: '\u2110',
  [0x1d4a7]: '\u2112',
  [0x1d4a8]: '\u2133',
  [0x1d4ad]: '\u211b',
  // 空心体大写 C H N P Q R Z
  [0x1d53b]: '\u2102',
  [0x1d540]: '\u210d',
  [0x1d544]: '\u2115',
  [0x1d545]: '\u2119',
  [0x1d546]: '\u211a',
  [0x1d547]: '\u211d',
  [0x1d548]: '\u211d',
  [0x1d549]: '\u2124',
}

/** 映射字符。 */
function mapChar(ch: string, style: FancyStyle): string {
  const code = ch.codePointAt(0)!
  if (code >= 65 && code <= 90 && style.upper) {
    const target = style.upper + (code - 65)
    return EXCEPTIONS[target] ?? String.fromCodePoint(target)
  }
  if (code >= 97 && code <= 122 && style.lower) {
    const target = style.lower + (code - 97)
    return EXCEPTIONS[target] ?? String.fromCodePoint(target)
  }
  if (code >= 48 && code <= 57 && style.digit) {
    return String.fromCodePoint(style.digit + (code - 48))
  }
  return ch
}

/** 转换。 */
function convert(text: string, style: FancyStyle): string {
  const mapped = Array.from(text).map((ch) => mapChar(ch, style)).join('')
  return style.decorate ? style.decorate(mapped) : mapped
}

/** 组合变音符包裹 */
const wrap = (mark: string) => (s: string) =>
  Array.from(s)
    .map((c) => (c.trim() ? c + mark : c))
    .join('')

/** 小型大写：无等差区，用查表（覆盖 a-z 常用子集，缺的字形回退大写） */
const SMALLCAPS: Record<string, string> = {
  a: 'ᴀ', b: 'ʙ', c: 'ᴄ', d: 'ᴅ', e: 'ᴇ', f: 'ꜰ', g: 'ɢ', h: 'ʜ', i: 'ɪ', j: 'ᴊ', k: 'ᴋ', l: 'ʟ', m: 'ᴍ',
  n: 'ɴ', o: 'ᴏ', p: 'ᴘ', q: 'ǫ', r: 'ʀ', s: 'ꜱ', t: 'ᴛ', u: 'ᴜ', v: 'ᴠ', w: 'ᴡ', x: 'x', y: 'ʏ', z: 'ᴢ',
}

/** 全角：ASCII → FF01 起的全角区 */
const fullwidth = (s: string): string =>
  Array.from(s)
    .map((c) => {
      const code = c.codePointAt(0)!
      if (code === 32) return '\u3000'
      if (code >= 33 && code <= 126) return String.fromCodePoint(code + 0xfee0)
      return c
    })
    .join('')

/** 上标 / 下标数字与字母查表（缺字形的字符原样保留） */
const SUPERSCRIPT: Record<string, string> = {
  '0': '⁰', '1': '¹', '2': '²', '3': '³', '4': '⁴', '5': '⁵', '6': '⁶', '7': '⁷', '8': '⁸', '9': '⁹',
  '+': '⁺', '-': '⁻', '=': '⁼', '(': '⁽', ')': '⁾', n: 'ⁿ', i: 'ⁱ',
  a: 'ᵃ', b: 'ᵇ', c: 'ᶜ', d: 'ᵈ', e: 'ᵉ', f: 'ᶠ', g: 'ᵍ', h: 'ʰ', j: 'ʲ', k: 'ᵏ', l: 'ˡ', m: 'ᵐ',
  o: 'ᵒ', p: 'ᵖ', r: 'ʳ', s: 'ˢ', t: 'ᵗ', u: 'ᵘ', v: 'ᵛ', w: 'ʷ', x: 'ˣ', y: 'ʸ', z: 'ᶻ',
}
const SUBSCRIPT: Record<string, string> = {
  '0': '₀', '1': '₁', '2': '₂', '3': '₃', '4': '₄', '5': '₅', '6': '₆', '7': '₇', '8': '₈', '9': '₉',
  '+': '₊', '-': '₋', '=': '₌', '(': '₍', ')': '₎', a: 'ₐ', e: 'ₑ', h: 'ₕ', i: 'ᵢ', j: 'ⱼ', k: 'ₖ',
  l: 'ₗ', m: 'ₘ', n: 'ₙ', o: 'ₒ', p: 'ₚ', r: 'ᵣ', s: 'ₛ', t: 'ₜ', u: 'ᵤ', v: 'ᵥ', x: 'ₓ',
}

const viaTable = (table: Record<string, string>) => (s: string) =>
  Array.from(s)
    .map((c) => table[c] ?? (table[c.toLowerCase()] ?? c))
    .join('')

export const FANCY_STYLES: FancyStyle[] = [
  { id: 'bold', labelKey: 'pages.fancyText.style.bold', ...BOLD },
  { id: 'italic', labelKey: 'pages.fancyText.style.italic', ...ITALIC },
  { id: 'bold-italic', labelKey: 'pages.fancyText.style.boldItalic', ...BOLD_ITALIC },
  { id: 'script', labelKey: 'pages.fancyText.style.script', ...SCRIPT },
  { id: 'bold-script', labelKey: 'pages.fancyText.style.boldScript', ...BOLD_SCRIPT },
  { id: 'fraktur', labelKey: 'pages.fancyText.style.fraktur', ...FRAKTUR },
  { id: 'double-struck', labelKey: 'pages.fancyText.style.doubleStruck', ...DOUBLE_STRUCK },
  { id: 'sans', labelKey: 'pages.fancyText.style.sans', ...SANS },
  { id: 'sans-bold', labelKey: 'pages.fancyText.style.sansBold', ...SANS_BOLD },
  { id: 'sans-italic', labelKey: 'pages.fancyText.style.sansItalic', ...SANS_ITALIC },
  { id: 'monospace', labelKey: 'pages.fancyText.style.monospace', ...MONOSPACE },
  { id: 'smallcaps', labelKey: 'pages.fancyText.style.smallCaps', lower: 0, digit: 0, decorate: viaTable(SMALLCAPS) },
  { id: 'fullwidth', labelKey: 'pages.fancyText.style.fullwidth', lower: 0, digit: 0, decorate: fullwidth },
  { id: 'superscript', labelKey: 'pages.fancyText.style.superscript', lower: 0, digit: 0, decorate: viaTable(SUPERSCRIPT) },
  { id: 'subscript', labelKey: 'pages.fancyText.style.subscript', lower: 0, digit: 0, decorate: viaTable(SUBSCRIPT) },
  { id: 'strikethrough', labelKey: 'pages.fancyText.style.strikethrough', lower: 0, digit: 0, decorate: wrap('\u0336') },
  { id: 'underline', labelKey: 'pages.fancyText.style.underline', lower: 0, digit: 0, decorate: wrap('\u0332') },
  { id: 'overline', labelKey: 'pages.fancyText.style.overline', lower: 0, digit: 0, decorate: wrap('\u0305') },
]

/** 转换全部。 */
export function convertAll(text: string): { id: string; labelKey: string; result: string }[] {
  if (!text.trim()) return []
  return FANCY_STYLES.map((style) => ({ id: style.id, labelKey: style.labelKey, result: convert(text, style) }))
}
