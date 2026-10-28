/**
 * jsFormat 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 原生文件对话框的 filter 用 `|` 分隔多个「描述|通配符」，
 *   而 `|` 又是 vue-i18n 的复数分隔符 —— 所以**拆成不含 `|` 的词条**，
 *   由页面用 `join('|')` 拼回去（见 `pickFilter`）。
 * - 解析器（JavaScript / TypeScript / JSON）本身是**技术名词**，不翻译；
 *   只有说明文字（`hint`）进词条表。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  language: "语言",
  indent: "缩进",
  indent2: "2 空格",
  indent4: "4 空格",
  useTabs: "用 Tab",
  quotes: "引号",
  singleQuote: "单引号",
  doubleQuote: "双引号",
  semi: "结尾分号",
  printWidth: "行宽",
  trailingComma: "尾逗号",
  trailingCommaNone: "不加",
  trailingCommaAll: "全部",
  format: "格式化",
  copy: "复制",
  resultToInput: "结果 → 输入",
  clear: "清空",
  inputPane: "输入代码",
  charCount: "{count} 字符",
  sample: "示例",
  paste: "粘贴",
  openFile: "打开文件",
  resultPane: "格式化结果",
  resultCharCount: "{count} 字符 · {ms} ms",
  editorPlaceholder: "粘贴 JS / TS / JSON，选择选项后点击「格式化」（也可直接把文件拖进页面）",
  resultPlaceholder: "格式化结果显示在这里",
  emptyInput: "请输入要格式化的代码",
  formatDone: "格式化完成（{ms} ms）",
  formatFailed: "格式化失败：{msg}",
  /** 语法错误定位：有行列号时带出来，方便直接定位 */
  errorAtLine: "第 {line} 行：{message}",
  errorAtLineColumn: "第 {line} 行 第 {column} 列：{message}",
  copied: "已复制",
  copyFailed: "复制失败：{msg}",
  pasteFailed: "粘贴失败：{msg}",
  notInHost: "当前不在宿主中，无法调用原生文件对话框",
  pickTitle: "选择代码文件",
  /** filter 的每一段都是「描述|通配符」，拆开存，页面用 `|` 拼接 */
  pickFilterCode: "代码文件 (*.js;*.mjs;*.cjs;*.jsx;*.ts;*.tsx;*.json)",
  pickFilterCodePattern: "*.js;*.mjs;*.cjs;*.jsx;*.ts;*.tsx;*.json",
  pickFilterAll: "所有文件 (*.*)",
  pickFilterAllPattern: "*.*",
  readOk: "已读取 {path}",
  readFailed: "读取失败：{msg}",
  /** 解析器说明（语言名本身是技术名词，不进词条表） */
  parserBabelHint: "含 JSX、ESM、可选链等新语法",
  parserTsHint: "含 TSX、类型注解、装饰器",
  parserJsonHint: "严格 JSON（不接受注释与尾逗号）",
  dropHint: "松开载入代码文件",
} as const

const en: PageMessages<typeof zh> = {
  language: "Language",
  indent: "Indent",
  indent2: "2 spaces",
  indent4: "4 spaces",
  useTabs: "Use Tab",
  quotes: "Quotes",
  singleQuote: "Single quotes",
  doubleQuote: "Double quotes",
  semi: "Semicolons",
  printWidth: "Print width",
  trailingComma: "Trailing comma",
  trailingCommaNone: "None",
  trailingCommaAll: "All",
  format: "Format",
  copy: "Copy",
  resultToInput: "Result → Input",
  clear: "Clear",
  inputPane: "Input code",
  charCount: "{count} chars",
  sample: "Sample",
  paste: "Paste",
  openFile: "Open file",
  resultPane: "Formatted result",
  resultCharCount: "{count} chars · {ms} ms",
  editorPlaceholder: "Paste JS / TS / JSON, pick the options, then click Format (you can also drop a file onto the page)",
  resultPlaceholder: "The formatted result shows up here",
  emptyInput: "Enter the code you want to format",
  formatDone: "Formatting complete ({ms} ms)",
  formatFailed: "Formatting failed: {msg}",
  errorAtLine: "Line {line}: {message}",
  errorAtLineColumn: "Line {line}, column {column}: {message}",
  copied: "Copied",
  copyFailed: "Copy failed: {msg}",
  pasteFailed: "Paste failed: {msg}",
  notInHost: "Not running inside the host, so the native file dialog is unavailable",
  pickTitle: "Select a code file",
  pickFilterCode: "Code files (*.js;*.mjs;*.cjs;*.jsx;*.ts;*.tsx;*.json)",
  pickFilterCodePattern: "*.js;*.mjs;*.cjs;*.jsx;*.ts;*.tsx;*.json",
  pickFilterAll: "All files (*.*)",
  pickFilterAllPattern: "*.*",
  readOk: "Read {path}",
  readFailed: "Failed to read: {msg}",
  parserBabelHint: "Supports JSX, ESM, optional chaining and other modern syntax",
  parserTsHint: "Supports TSX, type annotations and decorators",
  parserJsonHint: "Strict JSON (no comments, no trailing commas)",
  dropHint: "Release to load the code file",
}

export default { zh, en }
