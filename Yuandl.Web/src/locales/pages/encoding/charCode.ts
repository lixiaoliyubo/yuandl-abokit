/**
 * charCode 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 界面文案（按钮 / 面板标题 / 提示 / 提示消息）在本文件；
 * - `utils/charCode.ts` 里的下拉口径常量（`URL_ENCODE_STYLES` / `ESCAPE_STYLES`）
 *   存的是**词条 key**（`labelKey` / `hintKey`），视图用 `t(item.labelKey)` 取值；
 * - 字符的 Unicode 类别说明也是词条（`categories.*`）——
 *   utils 层存 key（`entry.categoryKey`），视图用 `t(entry.categoryKey)` 取值；
 * - 示例文本 / 字符本身 / ASCII 官方名称是**数据**，不翻译。
 *
 * 🔴 转义提醒：
 *   词条值里的字面花括号要写 `\\{` `\\}`（源码两个反斜杠），
 *   否则 vue-i18n 会当占位符解析并**静默吞掉**后半段。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {

  // ---- 页签 ----
  tabChars: "逐字符对照",
  tabEscape: "整串转换",
  tabAscii: "ASCII 表",

  // ---- 工具条 ----
  onlyNonAscii: "只显示非 ASCII",
  sample: "示例",

  // ---- 输入区 ----
  inputTitle: "输入文本",
  inputPlaceholder: "输入或拖入任意文本，下面逐字符列出各种编码",
  stats: {
    charCount: "{count} 字符",
    codeUnitCount: "{count} code unit",
    utf8Bytes: "UTF-8 {count} 字节",
    gbkBytes: "GBK ≈ {count} 字节",
    ascii: "ASCII {count}",
    nonAscii: "非 ASCII {count}",
    cjk: "中文/全角 {count}",
    emoji: "增补平面/emoji {count}",
    control: "控制字符 {count}",
    lines: "行数 {count}",
  },

  // ---- 逐字符表 ----
  noChars: "没有可显示的字符",
  colChar: "字符",
  colCodePoint: "码点",
  colCategoryName: "类别 / 名称",
  colUnicode: "Unicode",
  colHtmlEntity: "HTML 实体",
  colUrlEncoding: "URL 编码",
  colUtf8Gbk: "UTF-8 / GBK",
  copyEscapeTitle: "点击复制 {escape}",
  copyRow: "整行",

  // ---- 整串转换 ----
  modeTextToEscape: "文本 → 转义",
  modeEscapeToText: "转义 → 文本",
  labelRawText: "原始文本",
  labelEscapeString: "转义串",
  labelEscapeResult: "转义结果",
  labelRestoredText: "还原文本",
  clear: "清空",
  copy: "复制",
  sendToRestore: "送去还原",
  resultPlaceholder: "结果",
  outputCharCount: "{count} 字符",
  escapeInputPlaceholder: "输入要转义的文本，如 Hello 世界",
  unescapeInputPlaceholder: "粘贴 \\u4F60 或 &#20320; 或 %E4%BD%A0 或 UTF-8 十六进制字节串",

  // ---- 码点 → 文本 ----
  codePointTitle: "码点 → 文本",
  restore: "还原",
  codePointPlaceholder: "输入码点，如 0x4F60 0x597D 或 U+4F60 U+597D 或 20320 22909",
  codePointHint: "十六进制需带 0x / U+ 前缀或含 a–f 字母；纯数字按十进制解析。",

  // ---- ASCII 表 ----
  asciiSearchPlaceholder: "搜索：65 / 0x41 / A / Letter / \\n",
  asciiHint: "单击任意一行复制其字符的 \\u 转义。",
  noMatch: "没有匹配项",
  colDecimal: "十进制",
  colHex: "十六",
  colOctal: "八进制",
  colBinary: "二进制",
  colName: "名称",
  colShorthand: "简写",

  // ---- 提示消息 ----
  gbkWarning: "有 {count} 个字符在 GBK 下无法表示（emoji / 增补平面字符），存成 GBK 会变成 ? 或乱码。",
  codePointParseFailed: "无法解析：请输入十进制数字，或带 0x / U+ 前缀的十六进制码点",
  copyDone: "{label}已复制",
  copyFailed: "复制失败：{msg}",

  // ---- 复制内容的标签 ----
  labels: {
    content: "内容",
    escape: "转义",
    row: "整行",
    result: "结果",
    text: "文本",
  },

  // ---- 整行复制的内容（每行的标签）----
  rowDump: {
    char: "字符",
    codePoint: "码点",
    name: "名称",
    html: "HTML",
    url: "URL",
    utf8Bytes: "UTF-8",
    gbkBytes: "GBK",
    byteUnit: "字节",
    gbkUnmappable: "不可表示",
  },

  // ---- URL 编码口径（utils/charCode.ts 的 URL_ENCODE_STYLES 按 key 取值）----
  urlStyles: {
    component: {
      label: "encodeURIComponent",
      hint: "JS 标准：空格 → %20，不转义 !'()*",
    },
    form: {
      label: "表单 (application/x-www-form-urlencoded)",
      hint: "空格 → +，!()'* 与 ~ 都转义（.NET HttpUtility / Java URLEncoder 口径）",
    },
    strict: {
      label: "RFC 3986 严格",
      hint: "空格 → %20，额外转义 !'()*（OAuth 1.0 / AWS 签名常用）",
    },
  },

  // ---- 整串转义口径（utils/charCode.ts 的 ESCAPE_STYLES 按 key 取值）----
  escapeStyles: {
    unicode: {
      label: "Unicode 转义 \\uXXXX",
      hint: "Java / C# / JS 字符串字面量，非 ASCII 才转义",
    },
    unicodeBraces: {
      label: "Unicode 全量 \\u\\{XXXXX\\}",
      hint: "所有字符都转义，增补平面用 \\{\\} 包住码点",
    },
    html: {
      label: "HTML 实体（十进制）",
      hint: "非 ASCII 转 &#NNNN;",
    },
    htmlHex: {
      label: "HTML 实体（十六进制）",
      hint: "非 ASCII 转 &#xNNNN;",
    },
    url: {
      label: "URL 编码",
      hint: "encodeURIComponent 口径",
    },
    utf8Hex: {
      label: "UTF-8 十六进制字节",
      hint: "如 E4 BD A0 —— 排查编码问题用",
    },
    gbkHex: {
      label: "GBK 十六进制字节（估算）",
      hint: "仅列出可映射字符，不可映射以 ?? 标记",
    },
  },

  // ---- Unicode 类别说明（utils/charCode.ts 按 category 取 key）----
  categories: {
    uppercase: "大写字母",
    lowercase: "小写字母",
    titlecase: "词首大写字母",
    modifier: "修饰字母",
    otherLetter: "其它字母（汉字/假名等）",
    nonspacingMark: "非间距组合符号",
    spacingMark: "间距组合符号",
    enclosingMark: "包围组合符号",
    decimalDigit: "十进制数字",
    letterNumber: "字母数字",
    otherNumber: "其它数字",
    connector: "连接标点",
    dash: "破折标点",
    openBracket: "开括号",
    closeBracket: "闭括号",
    openQuote: "前引号",
    closeQuote: "后引号",
    otherPunctuation: "其它标点",
    mathSymbol: "数学符号",
    currencySymbol: "货币符号",
    modifierSymbol: "修饰符号",
    otherSymbol: "其它符号",
    spaceSeparator: "空格分隔符",
    lineSeparator: "行分隔符",
    paragraphSeparator: "段分隔符",
    control: "控制字符",
    format: "格式字符",
    surrogate: "代理项（半个字符）",
    privateUse: "私用区字符",
    unassigned: "未分配码点",
    supplementary: "增补平面字符",
    unclassified: "未分类",
  },
  copyUnicode: '点击复制 \\\\u{p0}',
} as const

const en: PageMessages<typeof zh> = {

  tabChars: "Character by character",
  tabEscape: "Whole-string escape",
  tabAscii: "ASCII table",

  onlyNonAscii: "Non-ASCII only",
  sample: "Sample",

  inputTitle: "Input text",
  inputPlaceholder: "Type or drop any text here — every character is listed below with all its encodings",
  stats: {
    charCount: "{count} chars",
    codeUnitCount: "{count} code units",
    utf8Bytes: "UTF-8 {count} bytes",
    gbkBytes: "GBK ≈ {count} bytes",
    ascii: "ASCII {count}",
    nonAscii: "Non-ASCII {count}",
    cjk: "CJK / fullwidth {count}",
    emoji: "Supplementary / emoji {count}",
    control: "Control chars {count}",
    lines: "Lines {count}",
  },

  noChars: "No character to display",
  colChar: "Char",
  colCodePoint: "Code point",
  colCategoryName: "Category / name",
  colUnicode: "Unicode",
  colHtmlEntity: "HTML entity",
  colUrlEncoding: "URL encoding",
  colUtf8Gbk: "UTF-8 / GBK",
  copyEscapeTitle: "Click to copy {escape}",
  copyRow: "Whole row",

  modeTextToEscape: "Text → escape",
  modeEscapeToText: "Escape → text",
  labelRawText: "Raw text",
  labelEscapeString: "Escaped string",
  labelEscapeResult: "Escaped result",
  labelRestoredText: "Restored text",
  clear: "Clear",
  copy: "Copy",
  sendToRestore: "Send to restore",
  resultPlaceholder: "Result",
  outputCharCount: "{count} chars",
  escapeInputPlaceholder: "Enter the text to escape, e.g. Hello world",
  unescapeInputPlaceholder: "Paste \\u4F60 or &#20320; or %E4%BD%A0 or a UTF-8 hex byte string",

  codePointTitle: "Code point → text",
  restore: "Restore",
  codePointPlaceholder: "Enter code points, e.g. 0x4F60 0x597D or U+4F60 U+597D or 20320 22909",
  codePointHint: "Hexadecimal needs a 0x / U+ prefix or an a–f letter; plain digits are read as decimal.",

  asciiSearchPlaceholder: "Search: 65 / 0x41 / A / Letter / \\n",
  asciiHint: "Click any row to copy the \\u escape of its character.",
  noMatch: "No match",
  colDecimal: "Decimal",
  colHex: "Hex",
  colOctal: "Octal",
  colBinary: "Binary",
  colName: "Name",
  colShorthand: "Shorthand",

  gbkWarning: "{count} characters cannot be represented in GBK (emoji / supplementary-plane characters) — saving them as GBK turns them into ? or mojibake.",
  codePointParseFailed: "Cannot parse: enter decimal digits, or hexadecimal code points with a 0x / U+ prefix",
  copyDone: "{label} copied",
  copyFailed: "Copy failed: {msg}",

  labels: {
    content: "Content",
    escape: "Escape",
    row: "Whole row",
    result: "Result",
    text: "Text",
  },

  rowDump: {
    char: "Char",
    codePoint: "Code point",
    name: "Name",
    html: "HTML",
    url: "URL",
    utf8Bytes: "UTF-8",
    gbkBytes: "GBK",
    byteUnit: "bytes",
    gbkUnmappable: "not representable",
  },

  urlStyles: {
    component: {
      label: "encodeURIComponent",
      hint: "JS standard: space → %20, !'()* are left as is",
    },
    form: {
      label: "Form (application/x-www-form-urlencoded)",
      hint: "space → +, !()'* and ~ are escaped too (.NET HttpUtility / Java URLEncoder behaviour)",
    },
    strict: {
      label: "RFC 3986 strict",
      hint: "space → %20, !'()* are escaped too (used by OAuth 1.0 / AWS signing)",
    },
  },

  escapeStyles: {
    unicode: {
      label: "Unicode escape \\uXXXX",
      hint: "Java / C# / JS string literals — only non-ASCII is escaped",
    },
    unicodeBraces: {
      label: "Full Unicode escape \\u\\{XXXXX\\}",
      hint: "Every character is escaped, supplementary-plane code points are wrapped in \\{\\}",
    },
    html: {
      label: "HTML entity (decimal)",
      hint: "Non-ASCII becomes &#NNNN;",
    },
    htmlHex: {
      label: "HTML entity (hexadecimal)",
      hint: "Non-ASCII becomes &#xNNNN;",
    },
    url: {
      label: "URL encoding",
      hint: "encodeURIComponent behaviour",
    },
    utf8Hex: {
      label: "UTF-8 hex bytes",
      hint: "e.g. E4 BD A0 — handy when debugging encoding problems",
    },
    gbkHex: {
      label: "GBK hex bytes (estimated)",
      hint: "Only mappable characters are listed, unmappable ones are marked with ??",
    },
  },

  categories: {
    uppercase: "Uppercase letter",
    lowercase: "Lowercase letter",
    titlecase: "Titlecase letter",
    modifier: "Modifier letter",
    otherLetter: "Other letter (CJK, kana, …)",
    nonspacingMark: "Nonspacing combining mark",
    spacingMark: "Spacing combining mark",
    enclosingMark: "Enclosing combining mark",
    decimalDigit: "Decimal digit",
    letterNumber: "Letter number",
    otherNumber: "Other number",
    connector: "Connector punctuation",
    dash: "Dash punctuation",
    openBracket: "Opening bracket",
    closeBracket: "Closing bracket",
    openQuote: "Opening quote",
    closeQuote: "Closing quote",
    otherPunctuation: "Other punctuation",
    mathSymbol: "Math symbol",
    currencySymbol: "Currency symbol",
    modifierSymbol: "Modifier symbol",
    otherSymbol: "Other symbol",
    spaceSeparator: "Space separator",
    lineSeparator: "Line separator",
    paragraphSeparator: "Paragraph separator",
    control: "Control character",
    format: "Format character",
    surrogate: "Surrogate (half a character)",
    privateUse: "Private-use character",
    unassigned: "Unassigned code point",
    supplementary: "Supplementary-plane character",
    unclassified: "Unclassified",
  },
  copyUnicode: 'Click to copy \\\\u{p0}',
}

export default { zh, en }
