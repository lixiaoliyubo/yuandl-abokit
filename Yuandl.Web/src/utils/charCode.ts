/**
 * 字符编码对照（ASCII / Unicode / URL / HTML 实体）
 * ----------------------------------------------------------------------------
 * 纯算法，零依赖。核心是「按码点遍历」而不是按 UTF-16 code unit 遍历 ——
 * emoji、生僻字都是代理对，按 code unit 遍历会拆出两个无意义的半字符。
 *
 * 需要 `encodeURIComponent` 之外口径的地方有两个：
 *   1. **与后端一致的 URL 编码**：`encodeURIComponent` 不转义 `!'()*`，而
 *      Java / .NET 的 `URLEncoder` 会转（且空格编成 `+`）。这里额外提供两种口径。
 *   2. **GBK / UTF-8 字节**：跨编码乱码排查要看真实字节，用 `TextEncoder` 拿 UTF-8；
 *      GBK 需要查表，浏览器有 `TextDecoder('gbk')` 但没有编码器，故只做「字节数估算」
 *      与「按 GBK 解码」两个方向。
 */

/** 单个字符在各类编码下的表示 */
export interface CharEntry {
  /** 展示用字符本身（换行/制表等不可见字符显示为缩写） */
  display: string
  /** 原始字符 */
  char: string
  /** 码点值 */
  codePoint: number
  /** 是否为可打印 ASCII（0x20–0x7E） */
  isAscii: boolean
  /** Unicode 通用类别简写（L/N/P/S/Z/C + 子类），用于「这是什么字符」判断 */
  category: string
  /** 名称（仅 ASCII 表内有官方名称时才有值；其余看 categoryKey） */
  name: string
  /**
   * 类别说明的**词条 key**（`pages.charCode.categories.*`）。
   *
   * 🔴 这里存 key 而不是文案 —— utils 层拿不到响应式 locale，
   *    视图用 `t(entry.categoryKey)` 取值，切语言即时刷新。
   */
  categoryKey: string
  /** \u 转义（BMP 用 \uXXXX，增补平面用 \u{XXXXX}） */
  unicodeEscape: string
  /** 十进制码点 */
  decimal: string
  /** 十六进制码点（大写，不带 0x） */
  hex: string
  /** HTML 十进制实体 */
  htmlDecimal: string
  /** HTML 十六进制实体 */
  htmlHex: string
  /** encodeURIComponent 结果 */
  urlComponent: string
  /** UTF-8 字节（十六进制，空格分隔） */
  utf8Bytes: string
  /** UTF-8 字节数 */
  utf8Length: number
  /** 估算的 GBK 字节数（0 表示不可映射） */
  gbkLength: number
  /** GBK 与 UTF-8 字节长度是否不同（中文场景排查乱码的关键信号） */
  byteDiffers: boolean
}

/** URL 编码口径 */
export type UrlEncodeStyle = 'component' | 'form' | 'strict'

export const URL_ENCODE_STYLES: readonly { value: UrlEncodeStyle; labelKey: string; hintKey: string }[] = [
  {
    value: 'component',
    labelKey: 'pages.charCode.urlStyles.component.label',
    hintKey: 'pages.charCode.urlStyles.component.hint',
  },
  {
    value: 'form',
    labelKey: 'pages.charCode.urlStyles.form.label',
    hintKey: 'pages.charCode.urlStyles.form.hint',
  },
  {
    value: 'strict',
    labelKey: 'pages.charCode.urlStyles.strict.label',
    hintKey: 'pages.charCode.urlStyles.strict.hint',
  },
]

/** 不可见字符的显示替代 */
const INVISIBLE_DISPLAY: Record<number, string> = {
  0x00: 'NUL',
  0x07: 'BEL',
  0x08: 'BS',
  0x09: 'TAB',
  0x0a: 'LF',
  0x0b: 'VT',
  0x0c: 'FF',
  0x0d: 'CR',
  0x1b: 'ESC',
  0x20: 'SP',
  0x7f: 'DEL',
  0xa0: 'NBSP',
  0x200b: 'ZWSP',
  0x200c: 'ZWNJ',
  0x200d: 'ZWJ',
  0x3000: 'IDSP',
  0xfeff: 'BOM',
}

/** ASCII 0x00–0x7F 官方名称（C0 控制符 + 可打印字符），只填有意义的 */
const ASCII_NAMES: Record<number, string> = {
  0x00: 'Null',
  0x01: 'Start of Heading',
  0x02: 'Start of Text',
  0x03: 'End of Text',
  0x04: 'End of Transmission',
  0x05: 'Enquiry',
  0x06: 'Acknowledge',
  0x07: 'Bell',
  0x08: 'Backspace',
  0x09: 'Horizontal Tab',
  0x0a: 'Line Feed',
  0x0b: 'Vertical Tab',
  0x0c: 'Form Feed',
  0x0d: 'Carriage Return',
  0x0e: 'Shift Out',
  0x0f: 'Shift In',
  0x10: 'Data Link Escape',
  0x11: 'Device Control 1',
  0x12: 'Device Control 2',
  0x13: 'Device Control 3',
  0x14: 'Device Control 4',
  0x15: 'Negative Acknowledge',
  0x16: 'Synchronous Idle',
  0x17: 'End of Transmission Block',
  0x18: 'Cancel',
  0x19: 'End of Medium',
  0x1a: 'Substitute',
  0x1b: 'Escape',
  0x1c: 'File Separator',
  0x1d: 'Group Separator',
  0x1e: 'Record Separator',
  0x1f: 'Unit Separator',
  0x20: 'Space',
  0x21: 'Exclamation Mark',
  0x22: 'Quotation Mark',
  0x23: 'Number Sign',
  0x24: 'Dollar Sign',
  0x25: 'Percent Sign',
  0x26: 'Ampersand',
  0x27: 'Apostrophe',
  0x28: 'Left Parenthesis',
  0x29: 'Right Parenthesis',
  0x2a: 'Asterisk',
  0x2b: 'Plus Sign',
  0x2c: 'Comma',
  0x2d: 'Hyphen-Minus',
  0x2e: 'Full Stop',
  0x2f: 'Solidus',
  0x3a: 'Colon',
  0x3b: 'Semicolon',
  0x3c: 'Less-Than Sign',
  0x3d: 'Equals Sign',
  0x3e: 'Greater-Than Sign',
  0x3f: 'Question Mark',
  0x40: 'Commercial At',
  0x5b: 'Left Square Bracket',
  0x5c: 'Reverse Solidus',
  0x5d: 'Right Square Bracket',
  0x5e: 'Circumflex Accent',
  0x5f: 'Low Line',
  0x60: 'Grave Accent',
  0x7b: 'Left Curly Bracket',
  0x7c: 'Vertical Line',
  0x7d: 'Right Curly Bracket',
  0x7e: 'Tilde',
  0x7f: 'Delete',
}

/**
 * 通用类别 → **词条 key 后缀**（`pages.charCode.categories.<suffix>`）。
 *
 * 🔴 存 key 而不是文案 —— utils 层拿不到响应式 locale，
 *    视图用 `t(entry.categoryKey)` 取值，切语言即时刷新。
 */
const CATEGORY_KEY_SUFFIX: Record<string, string> = {
  Lu: 'uppercase',
  Ll: 'lowercase',
  Lt: 'titlecase',
  Lm: 'modifier',
  Lo: 'otherLetter',
  Mn: 'nonspacingMark',
  Mc: 'spacingMark',
  Me: 'enclosingMark',
  Nd: 'decimalDigit',
  Nl: 'letterNumber',
  No: 'otherNumber',
  Pc: 'connector',
  Pd: 'dash',
  Ps: 'openBracket',
  Pe: 'closeBracket',
  Pi: 'openQuote',
  Pf: 'closeQuote',
  Po: 'otherPunctuation',
  Sm: 'mathSymbol',
  Sc: 'currencySymbol',
  Sk: 'modifierSymbol',
  So: 'otherSymbol',
  Zs: 'spaceSeparator',
  Zl: 'lineSeparator',
  Zp: 'paragraphSeparator',
  Cc: 'control',
  Cf: 'format',
  Cs: 'surrogate',
  Co: 'privateUse',
  Cn: 'unassigned',
}

/** 粗粒度类别判定 —— `\p{...}` 在 ES2018+ 可用，避免拉 unicode 属性表 */
function categoryOf(codePoint: number): string {
  if (codePoint < 0x20 || (codePoint >= 0x7f && codePoint <= 0x9f)) {
    return 'Cc'
  }
  if (codePoint === 0x20 || codePoint === 0xa0 || codePoint === 0x3000) {
    return 'Zs'
  }
  if (codePoint >= 0xd800 && codePoint <= 0xdfff) {
    return 'Cs'
  }
  const char = String.fromCodePoint(codePoint)
  // 逐类试探：顺序按命中率排（字母 > 数字 > 空白 > 标点 > 符号）
  if (/\p{Lu}/u.test(char)) return 'Lu'
  if (/\p{Ll}/u.test(char)) return 'Ll'
  if (/\p{Lt}/u.test(char)) return 'Lt'
  if (/\p{Lm}/u.test(char)) return 'Lm'
  if (/\p{Lo}/u.test(char)) return 'Lo'
  if (/\p{Mn}/u.test(char)) return 'Mn'
  if (/\p{Mc}/u.test(char)) return 'Mc'
  if (/\p{Me}/u.test(char)) return 'Me'
  if (/\p{Nd}/u.test(char)) return 'Nd'
  if (/\p{Nl}/u.test(char)) return 'Nl'
  if (/\p{No}/u.test(char)) return 'No'
  if (/\p{Zs}/u.test(char)) return 'Zs'
  if (/\p{Zl}/u.test(char)) return 'Zl'
  if (/\p{Zp}/u.test(char)) return 'Zp'
  if (/\p{Cf}/u.test(char)) return 'Cf'
  if (/\p{Co}/u.test(char)) return 'Co'
  if (/\p{Pc}/u.test(char)) return 'Pc'
  if (/\p{Pd}/u.test(char)) return 'Pd'
  if (/\p{Ps}/u.test(char)) return 'Ps'
  if (/\p{Pe}/u.test(char)) return 'Pe'
  if (/\p{Pi}/u.test(char)) return 'Pi'
  if (/\p{Pf}/u.test(char)) return 'Pf'
  if (/\p{Po}/u.test(char)) return 'Po'
  if (/\p{Sm}/u.test(char)) return 'Sm'
  if (/\p{Sc}/u.test(char)) return 'Sc'
  if (/\p{Sk}/u.test(char)) return 'Sk'
  if (/\p{So}/u.test(char)) return 'So'
  return 'Cn'
}

/* -------------------------------------------------------------------------- */
/* GBK 字节长度估算                                                             */
/* -------------------------------------------------------------------------- */

/**
 * 估算 GBK 字节长度。
 * ASCII → 1；CJK 统一表意文字、全角标点、GBK 扩展 → 2；
 * 其余（emoji、增补平面、假名以外大量符号）在 GBK 下不可表示 → 0。
 *
 * 这是**估算**：精确定长仍要靠 `TextDecoder('gbk')` 实测编码后字节。
 */
export function estimateGbkLength(codePoint: number): number {
  if (codePoint <= 0x7f) {
    return 1
  }
  // CJK 统一表意文字（含扩展 A）+ 兼容表意 + 中文标点 + 全角字符 + 假名 + 韩文
  if (
    (codePoint >= 0x4e00 && codePoint <= 0x9fff) ||
    (codePoint >= 0x3400 && codePoint <= 0x4dbf) ||
    (codePoint >= 0xf900 && codePoint <= 0xfaff) ||
    (codePoint >= 0x3000 && codePoint <= 0x303f) ||
    (codePoint >= 0xff00 && codePoint <= 0xffef) ||
    (codePoint >= 0x3040 && codePoint <= 0x30ff) ||
    (codePoint >= 0xac00 && codePoint <= 0xd7a3) ||
    (codePoint >= 0x2010 && codePoint <= 0x2027) ||
    codePoint === 0x00b7 ||
    codePoint === 0x2014 ||
    codePoint === 0x2018 ||
    codePoint === 0x2019 ||
    codePoint === 0x201c ||
    codePoint === 0x201d ||
    codePoint === 0x2026
  ) {
    return 2
  }
  // 拉丁扩展（é ü ñ 等）在 GBK 里是双字节
  if (codePoint >= 0x00a0 && codePoint <= 0x024f) {
    return 2
  }
  return 0
}

/* -------------------------------------------------------------------------- */
/* 单字符                                                                      */
/* -------------------------------------------------------------------------- */

function encodeUrlStrict(raw: string): string {
  return encodeURIComponent(raw).replace(
    /[!'()*]/g,
    (c) => `%${c.charCodeAt(0).toString(16).toUpperCase()}`,
  )
}

/** 编码地址表单。 */
function encodeUrlForm(raw: string): string {
  // 表单口径：先按严格编码，再把空格写回 +（与 Java URLEncoder 一致）
  return encodeUrlStrict(raw).replace(/%20/g, '+')
}

/** 按指定口径编码单字符 */
export function encodeCharUrl(raw: string, style: UrlEncodeStyle = 'component'): string {
  switch (style) {
    case 'form':
      return encodeUrlForm(raw)
    case 'strict':
      return encodeUrlStrict(raw)
    default:
      return encodeURIComponent(raw)
  }
}

/** 把一个字符拆成所有需要的表示 */
export function describeChar(char: string, urlStyle: UrlEncodeStyle = 'component'): CharEntry {
  const codePoint = char.codePointAt(0) ?? 0
  const bytes = new TextEncoder().encode(char)
  const gbkLength = estimateGbkLength(codePoint)
  const category = categoryOf(codePoint)

  return {
    display: INVISIBLE_DISPLAY[codePoint] ?? (codePoint === 0x7f ? 'DEL' : char),
    char,
    codePoint,
    isAscii: codePoint >= 0x20 && codePoint <= 0x7e,
    category,
    /** ASCII 官方名称（数据，不翻译）；没有官方名时留空，视图改显示 categoryKey 的译文 */
    name: ASCII_NAMES[codePoint] ?? '',
    categoryKey: `pages.charCode.categories.${CATEGORY_KEY_SUFFIX[category] ?? 'unclassified'}`,
    unicodeEscape:
      codePoint > 0xffff
        ? `\\u{${codePoint.toString(16).toUpperCase()}}`
        : `\\u${codePoint.toString(16).toUpperCase().padStart(4, '0')}`,
    decimal: String(codePoint),
    hex: codePoint.toString(16).toUpperCase().padStart(codePoint > 0xffff ? 5 : 4, '0'),
    htmlDecimal: `&#${codePoint};`,
    htmlHex: `&#x${codePoint.toString(16).toUpperCase()};`,
    urlComponent: encodeCharUrl(char, urlStyle),
    utf8Bytes: Array.from(bytes, (b) => b.toString(16).toUpperCase().padStart(2, '0')).join(' '),
    utf8Length: bytes.length,
    gbkLength,
    byteDiffers: gbkLength > 0 && gbkLength !== bytes.length,
  }
}

/** 整串逐字符拆解 */
export function describeText(text: string, urlStyle: UrlEncodeStyle = 'component'): CharEntry[] {
  // 用 Array.from 按码点切分（emoji 不会被拆成两半）
  return Array.from(text, (char) => describeChar(char, urlStyle))
}

/** 统计摘要 */
export interface CharStats {
  /** 用户感知的字符数（按码点） */
  charCount: number
  /** UTF-16 长度（JS 字符串 length，代理对算 2） */
  codeUnitCount: number
  /** 行数（\n 计数 + 1，空串为 0） */
  lineCount: number
  asciiCount: number
  nonAsciiCount: number
  /** 中文 / 全角字符数 */
  cjkCount: number
  emojiCount: number
  controlCount: number
  /** UTF-8 总字节 */
  utf8Bytes: number
  /** GBK 估算总字节 */
  gbkBytes: number
  /** GBK 不可表示的字符数 */
  gbkUnmappable: number
}

/** 返回摘要。 */
export function summarize(entries: readonly CharEntry[], text: string): CharStats {
  let asciiCount = 0
  let cjkCount = 0
  let emojiCount = 0
  let controlCount = 0
  let utf8Bytes = 0
  let gbkBytes = 0
  let gbkUnmappable = 0

  for (const entry of entries) {
    if (entry.isAscii) asciiCount++
    if (entry.codePoint > 0xffff) emojiCount++
    else if (entry.category === 'Lo' && entry.codePoint >= 0x2e80) cjkCount++
    if (entry.category === 'Cc' && entry.codePoint !== 0x09 && entry.codePoint !== 0x0a && entry.codePoint !== 0x0d) {
      controlCount++
    }
    utf8Bytes += entry.utf8Length
    if (entry.gbkLength === 0) gbkUnmappable++
    else gbkBytes += entry.gbkLength
  }

  return {
    charCount: entries.length,
    codeUnitCount: text.length,
    lineCount: text ? text.split('\n').length : 0,
    asciiCount,
    nonAsciiCount: entries.length - asciiCount,
    cjkCount,
    emojiCount,
    controlCount,
    utf8Bytes,
    gbkBytes,
    gbkUnmappable,
  }
}

/* -------------------------------------------------------------------------- */
/* 整串转换                                                                     */
/* -------------------------------------------------------------------------- */

/** 整串转义口径 */
export type EscapeStyle =
  | 'unicode'
  | 'unicode-braces'
  | 'html'
  | 'html-hex'
  | 'url'
  | 'utf8-hex'
  | 'gbk-hex'

export const ESCAPE_STYLES: readonly { value: EscapeStyle; labelKey: string; hintKey: string }[] = [
  {
    value: 'unicode',
    labelKey: 'pages.charCode.escapeStyles.unicode.label',
    hintKey: 'pages.charCode.escapeStyles.unicode.hint',
  },
  {
    value: 'unicode-braces',
    labelKey: 'pages.charCode.escapeStyles.unicodeBraces.label',
    hintKey: 'pages.charCode.escapeStyles.unicodeBraces.hint',
  },
  {
    value: 'html',
    labelKey: 'pages.charCode.escapeStyles.html.label',
    hintKey: 'pages.charCode.escapeStyles.html.hint',
  },
  {
    value: 'html-hex',
    labelKey: 'pages.charCode.escapeStyles.htmlHex.label',
    hintKey: 'pages.charCode.escapeStyles.htmlHex.hint',
  },
  {
    value: 'url',
    labelKey: 'pages.charCode.escapeStyles.url.label',
    hintKey: 'pages.charCode.escapeStyles.url.hint',
  },
  {
    value: 'utf8-hex',
    labelKey: 'pages.charCode.escapeStyles.utf8Hex.label',
    hintKey: 'pages.charCode.escapeStyles.utf8Hex.hint',
  },
  {
    value: 'gbk-hex',
    labelKey: 'pages.charCode.escapeStyles.gbkHex.label',
    hintKey: 'pages.charCode.escapeStyles.gbkHex.hint',
  },
]

/**
 * 整串转义。
 * 只转义**非 ASCII**（`unicode` / `html` / `html-hex` / `url` 四种口径）——
 * 这是开发者日常真正需要的：ASCII 转义出来满屏 `\u0061` 反而没法读。
 * 需要全量转义时选 `unicode-braces`。
 */
export function escapeText(text: string, style: EscapeStyle): string {
  if (!text) {
    return ''
  }

  switch (style) {
    case 'unicode':
      return Array.from(text, (char) => {
        const cp = char.codePointAt(0) ?? 0
        if (cp <= 0x7f) return char
        return cp > 0xffff
          ? `\\u{${cp.toString(16).toUpperCase()}}`
          : `\\u${cp.toString(16).toUpperCase().padStart(4, '0')}`
      }).join('')

    case 'unicode-braces':
      return Array.from(text, (char) => {
        const cp = char.codePointAt(0) ?? 0
        return `\\u{${cp.toString(16).toUpperCase()}}`
      }).join('')

    case 'html':
      return Array.from(text, (char) => {
        const cp = char.codePointAt(0) ?? 0
        // 保留 HTML 语义字符，否则整串会被实体化得没法用
        if (cp <= 0x7f) return char
        return `&#${cp};`
      }).join('')

    case 'html-hex':
      return Array.from(text, (char) => {
        const cp = char.codePointAt(0) ?? 0
        if (cp <= 0x7f) return char
        return `&#x${cp.toString(16).toUpperCase()};`
      }).join('')

    case 'url':
      return encodeURIComponent(text)

    case 'utf8-hex':
      return Array.from(new TextEncoder().encode(text), (b) =>
        b.toString(16).toUpperCase().padStart(2, '0'),
      ).join(' ')

    case 'gbk-hex':
      return Array.from(text, (char) => {
        const cp = char.codePointAt(0) ?? 0
        const len = estimateGbkLength(cp)
        if (len === 0) return '??'
        if (len === 1) return cp.toString(16).toUpperCase().padStart(2, '0')
        // GBK 双字节无编码器可用，用码点低 16 位做占位并标注
        return `[${cp.toString(16).toUpperCase().padStart(4, '0')}]`
      }).join(' ')

    default:
      return text
  }
}

/** 左侧模式：输入的是普通文本，还是转义后的串 */
export type InputMode = 'text' | 'escape'

/** ASCII 一览表（0x00–0x7F），供「ASCII 表」Tab 直接展示 */
export interface AsciiRow {
  code: number
  hex: string
  octal: string
  binary: string
  char: string
  display: string
  name: string
  /** 常见替代写法：\n \t 等 */
  shorthand: string
}

const ASCII_SHORTHAND: Record<number, string> = {
  0x00: '\\0',
  0x07: '\\a',
  0x08: '\\b',
  0x09: '\\t',
  0x0a: '\\n',
  0x0b: '\\v',
  0x0c: '\\f',
  0x0d: '\\r',
  0x1b: '\\e',
  0x5c: '\\\\',
}

export const ASCII_TABLE: readonly AsciiRow[] = Array.from({ length: 128 }, (_, code) => ({
  code,
  hex: code.toString(16).toUpperCase().padStart(2, '0'),
  octal: code.toString(8).padStart(3, '0'),
  binary: code.toString(2).padStart(8, '0'),
  char: String.fromCharCode(code),
  display: INVISIBLE_DISPLAY[code] ?? String.fromCharCode(code),
  name: ASCII_NAMES[code] ?? (code >= 0x41 && code <= 0x5a ? 'Uppercase Letter' : ''),
  shorthand: ASCII_SHORTHAND[code] ?? '',
}))

/** 演示文本：一眼能看到 ASCII / 中文 / emoji / 代理对 / 不可见字符全在 */
export const DEMO_TEXT = 'Hello 世界 👋 A&B?x=1 　（全角）'

/** 把码点数组（如 "4F60 597D"）还原成文本，供反向查询 */
export function codePointsToText(input: string): string | null {
  const parts = input
    .trim()
    .split(/[\s,;]+/)
    .filter(Boolean)
  if (!parts.length) {
    return ''
  }
  const points: number[] = []
  for (const part of parts) {
    const cleaned = part.replace(/^(0x|U\+|u\+|\\u\{?|&#x?|\\u)/i, '').replace(/[;}]$/, '')
    const value = /^[0-9a-f]+$/i.test(cleaned) && (/^(0x|U\+)/i.test(part) || /[a-f]/i.test(cleaned))
      ? parseInt(cleaned, 16)
      : Number(cleaned)
    if (!Number.isInteger(value) || value < 0 || value > 0x10ffff) {
      return null
    }
    points.push(value)
  }
  try {
    return String.fromCodePoint(...points)
  } catch {
    return null
  }
}
