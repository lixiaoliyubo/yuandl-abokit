/**
 * regexViz 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - `presets.<slug>` —— 「常用正则」按钮的标题（正则表达式本身是**数据**，
 *   不进词条表，仍从 `utils/regexMatch.ts` 的 `COMMON_PATTERNS` 取）。
 *   slug 与 `COMMON_PATTERNS` 的顺序一一对应，见视图里的 `PRESET_SLUGS`。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  patternLabel: "正则表达式：",
  patternPlaceholder: "粘贴正则，输入即渲染",
  copy: "复制",
  copied: "已复制",
  copyFailed: "复制失败：{msg}",
  presetsLabel: "常用：",
  zoom: "缩放",
  parseFailed: "无法解析该正则",
  legend: {
    connector: "连接线",
    escape: "转义类 / 字符类",
    anchor: "锚点 ^ $",
    negated: "否定字符类",
    nonCapturing: "虚线框 = 非捕获",
  },
  /** railroad 语法图里解析器产出的语义标签（`utils/railroad.ts` 传入译文） */
  railroad: {
    captureGroup: "捕获组",
    anyChar: "任意字符",
    lookbehindPositive: "正向后顾断言",
    lookbehindNegative: "负向后顾断言",
    atomicGroup: "原子分组（不回溯）",
    namedCapture: "命名捕获组 {name}",
    lookaheadPositive: "正向前瞻断言",
    lookaheadNegative: "负向前瞻断言",
    nonCapturing: "非捕获组",
    inlineFlags: "内联标志 {flags}",
    flaggedGroup: "带标志组 {flags}",
    conditionalGroup: "条件分组 ({name})",
    extendedGroup: "扩展分组",
    defaultFlags: "默认",
  },
  /** 解析失败时的提示（`RailroadParseError` 带 key + 参数） */
  errors: {
    emptyPattern: "请输入正则表达式",
    unexpectedEnd: "表达式意外结束",
    unclosedParen: "括号不配对：缺少 )",
    unclosedCharClass: "字符类不配对：缺少 ]",
    danglingBackslash: "反斜杠后缺少字符",
    invalidRange: "量词区间无效：{range}",
    parseErrorAt: "无法解析的位置：{pos}（多为不配对的括号）",
  },
  presets: {
    chinese: "匹配中文字符",
    doubleByte: "匹配双字节字符 (包括汉字在内)",
    blankLine: "匹配空白行",
    email: "匹配 Email 地址",
    url: "匹配网址 URL",
    phone: "匹配国内电话号码",
    qq: "匹配腾讯 QQ 号",
    zipCode: "匹配中国邮政编码",
    idCard: "匹配 18 位身份证号",
    ipv4: "匹配 IPV4 地址",
    date: "匹配(年-月-日)格式日期",
    positiveInt: "匹配正整数",
    negativeInt: "匹配负整数",
    integer: "匹配整数",
    nonNegativeInt: "匹配非负整数（正整数 + 0）",
    nonPositiveInt: "匹配非正整数（负整数 + 0）",
    positiveFloat: "匹配正浮点数",
    negativeFloat: "匹配负浮点数",
  },
} as const

const en: PageMessages<typeof zh> = {
  patternLabel: "Regular expression:",
  patternPlaceholder: "Paste a regex — it renders as you type",
  copy: "Copy",
  copied: "Copied",
  copyFailed: "Copy failed: {msg}",
  presetsLabel: "Common:",
  zoom: "Zoom",
  parseFailed: "Unable to parse this regex",
  legend: {
    connector: "Connector",
    escape: "Escape / character class",
    anchor: "Anchors ^ $",
    negated: "Negated character class",
    nonCapturing: "Dashed box = non-capturing",
  },
  railroad: {
    captureGroup: "Capture group",
    anyChar: "Any character",
    lookbehindPositive: "Positive lookbehind",
    lookbehindNegative: "Negative lookbehind",
    atomicGroup: "Atomic group (no backtracking)",
    namedCapture: "Named group {name}",
    lookaheadPositive: "Positive lookahead",
    lookaheadNegative: "Negative lookahead",
    nonCapturing: "Non-capturing group",
    inlineFlags: "Inline flags {flags}",
    flaggedGroup: "Flagged group {flags}",
    conditionalGroup: "Conditional group ({name})",
    extendedGroup: "Extended group",
    defaultFlags: "default",
  },
  errors: {
    emptyPattern: "Enter a regular expression",
    unexpectedEnd: "The expression ended unexpectedly",
    unclosedParen: "Unbalanced parentheses: missing )",
    unclosedCharClass: "Unbalanced character class: missing ]",
    danglingBackslash: "Nothing follows the backslash",
    invalidRange: "Invalid quantifier range: {range}",
    parseErrorAt: "Cannot parse at: {pos} (often unbalanced parentheses)",
  },
  presets: {
    chinese: "Match Chinese characters",
    doubleByte: "Match double-byte characters (including CJK)",
    blankLine: "Match blank lines",
    email: "Match email addresses",
    url: "Match URLs",
    phone: "Match mainland China phone numbers",
    qq: "Match QQ numbers",
    zipCode: "Match Chinese postal codes",
    idCard: "Match 18-digit ID card numbers",
    ipv4: "Match IPv4 addresses",
    date: "Match dates in YYYY-MM-DD format",
    positiveInt: "Match positive integers",
    negativeInt: "Match negative integers",
    integer: "Match integers",
    nonNegativeInt: "Match non-negative integers (positive + 0)",
    nonPositiveInt: "Match non-positive integers (negative + 0)",
    positiveFloat: "Match positive floats",
    negativeFloat: "Match negative floats",
  },
}

export default { zh, en }
