/**
 * textStats 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - `metrics.*` 是统计报告与指标卡的**指标名**（会随语言变）；
 * - `readTime.*` 是阅读时长的单位（秒 / 分钟 / 小时）；
 * - 统计出来的**数值与被统计的文本**是被展示的数据，不入词条。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  title: "文本统计",
  hint: "字数（Word 口径）/ 字符 / 句子 / 段落 / 阅读时长 / 字符 Top，输入即统计",
  sample: "示例",
  clear: "清空",
  placeholder: "粘贴或输入文本…",
  copyReport: "复制报告",
  emptyDescription: "输入文本后显示统计",
  topTitle: "字符 Top 12（不含空白）",
  metricWordCount: "字数（汉字 + 英文词）",
  metricChars: "字符数",
  metricCharsNoWs: "不含空白",
  metricCjk: "汉字",
  metricWords: "英文单词",
  metricSentences: "句子",
  metricParagraphs: "段落",
  metricLines: "行",
  descAvgSentence: "句子平均长度",
  descAvgWordLen: "英文单词平均长度",
  descSpaces: "空格 / 数字 / 标点",
  descReadTime: "预计阅读时长",
  descLongest: "最长句",
  descShortest: "最短句",
  unitChar: "字符",
  unitLetter: "字母",
  formatPlain: "纯文本",
  formatMarkdown: "Markdown",
  formatJson: "JSON",
  /** 纯文本报告里「指标名: 值」的分隔符 */
  reportSeparator: "：",
  /** Markdown 报告的表头（两列） */
  reportTableHeadMetric: "指标",
  reportTableHeadValue: "值",
  copied: "统计报告已复制",
  readTimeSeconds: "{count} 秒",
  readTimeMinutes: "{count} 分钟",
  readTimeHours: "{count} 小时 {minutes} 分钟",
  /** 报告里的指标名（按语言取） */
  report: {
    wordCount: "字数（Word 口径）",
    charCount: "字符数",
    charCountNoWs: "字符数（不含空白）",
    cjk: "中文/日文汉字",
    words: "英文单词",
    avgWordLen: "英文单词平均长度",
    sentences: "句子数",
    avgSentence: "句子平均长度",
    paragraphs: "段落数",
    lines: "行数",
    spaces: "空格",
    digits: "数字字符",
    punct: "标点符号",
    readTime: "预计阅读时长",
  },
  /** 示例文本（会随语言变，让用户看到本语言下的统计效果） */
  sampleText: "工具箱是一款面向开发者的 Windows 桌面应用，内置 137 个工具页面，覆盖编码、字符串、数据格式、转换、调试与管理等九大分组。\n\n它基于 WPF + WebView2 混合架构：纯逻辑在 Vue 前端实现，触达系统边界的能力（剪贴板、窗口、钩子、原生网络）由 C# 宿主完成。Everything runs locally —— 数据不出网。",
  sampleTextEn: "The Toolbox is a Windows desktop app for developers. It ships 137 tool pages covering encoding, strings, data formats, converters, debugging and management.\n\nIt runs on a WPF + WebView2 hybrid architecture: pure logic lives in the Vue front end, while anything that touches system boundaries (clipboard, windows, hooks, native networking) is handled by the C# host. Everything runs locally — no data leaves your machine.",
} as const

const en: PageMessages<typeof zh> = {
  title: "Text statistics",
  hint: "Word count / characters / sentences / paragraphs / reading time / character top — updated as you type",
  sample: "Sample",
  clear: "Clear",
  placeholder: "Paste or type text…",
  copyReport: "Copy report",
  emptyDescription: "Statistics appear once you enter some text",
  topTitle: "Top 12 characters (whitespace excluded)",
  metricWordCount: "Word count (CJK chars + English words)",
  metricChars: "Characters",
  metricCharsNoWs: "Excluding whitespace",
  metricCjk: "CJK characters",
  metricWords: "English words",
  metricSentences: "Sentences",
  metricParagraphs: "Paragraphs",
  metricLines: "Lines",
  descAvgSentence: "Average sentence length",
  descAvgWordLen: "Average word length",
  descSpaces: "Spaces / digits / punctuation",
  descReadTime: "Estimated reading time",
  descLongest: "Longest sentence",
  descShortest: "Shortest sentence",
  unitChar: "chars",
  unitLetter: "letters",
  formatPlain: "Plain text",
  formatMarkdown: "Markdown",
  formatJson: "JSON",
  reportSeparator: ": ",
  reportTableHeadMetric: "Metric",
  reportTableHeadValue: "Value",
  copied: "Statistics report copied",
  readTimeSeconds: "{count} sec",
  readTimeMinutes: "{count} min",
  readTimeHours: "{count} h {minutes} min",
  report: {
    wordCount: "Word count (Word metric)",
    charCount: "Characters",
    charCountNoWs: "Characters (excluding whitespace)",
    cjk: "Chinese / Japanese characters",
    words: "English words",
    avgWordLen: "Average English word length",
    sentences: "Sentences",
    avgSentence: "Average sentence length",
    paragraphs: "Paragraphs",
    lines: "Lines",
    spaces: "Spaces",
    digits: "Digit characters",
    punct: "Punctuation marks",
    readTime: "Estimated reading time",
  },
  sampleText: "The Toolbox is a Windows desktop app for developers. It ships 137 tool pages covering encoding, strings, data formats, converters, debugging and management.\n\nIt runs on a WPF + WebView2 hybrid architecture: pure logic lives in the Vue front end, while anything that touches system boundaries (clipboard, windows, hooks, native networking) is handled by the C# host. Everything runs locally — no data leaves your machine.",
  sampleTextEn: "The Toolbox is a Windows desktop app for developers. It ships 137 tool pages covering encoding, strings, data formats, converters, debugging and management.\n\nIt runs on a WPF + WebView2 hybrid architecture: pure logic lives in the Vue front end, while anything that touches system boundaries (clipboard, windows, hooks, native networking) is handled by the C# host. Everything runs locally — no data leaves your machine.",
}

export default { zh, en }
