/**
 * jsonYaml 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 界面文案（按钮 / 面板标题 / 提示）在本文件；
 * - 缩进选项的文案（`2 个空格`）在 `utils/jsonYaml.ts` 的 `INDENT_OPTIONS` 里，
 *   那里存的是**词条 key**（`pages.jsonYaml.indent2`），视图用 `t(item.labelKey)` 取值。
 * - 示例 JSON 的内容是**示例数据**，不翻译。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  convert: "转换",
  indent: "缩进",
  indent2: "2 个空格",
  indent4: "4 个空格",
  resultToInput: "结果 → 输入",
  clear: "清空",
  convertFailedTitle: "转换失败",
  inputJson: "输入 JSON",
  inputYaml: "输入 YAML",
  outputJson: "输出 JSON",
  outputYaml: "输出 YAML",
  charCount: "{count} 字符",
  sample: "示例",
  paste: "粘贴",
  openFile: "打开文件",
  copy: "复制",
  inputPlaceholder: "输入内容，自动转换",
  outputPlaceholder: "转换结果显示在这里",
  /** 转换结果为空时的说明（{lang} 是 JSON / YAML） */
  emptyResult: "没有可转换的内容（输入不是有效的 {lang}）",
  copied: "已复制",
  copyFailed: "复制失败：{msg}",
  pasteFailed: "粘贴失败：{msg}",
  notInHost: "当前不在宿主中，无法调用原生文件对话框",
  pickFileTitle: "选择文件",
  pickFilterAll: "所有文件 (*.*)",
  pickFilterJson: "JSON 文件 (*.json)",
  pickFilterYaml: "YAML 文件 (*.yaml;*.yml)",
  pickFilterText: "文本文件 (*.txt)",
  readOk: "已读取 {path}",
  readFailed: "读取失败：{msg}",
  errors: {
    jsonParse: "JSON 解析失败：{msg}",
    yamlParse: "YAML 解析失败：{msg}",
    yamlParseAt: "YAML 解析失败：{msg}（第 {line} 行，第 {column} 列）",
    unknown: "转换失败：{msg}",
  },
} as const

const en: PageMessages<typeof zh> = {
  convert: "Convert",
  indent: "Indent",
  indent2: "2 spaces",
  indent4: "4 spaces",
  resultToInput: "Result → input",
  clear: "Clear",
  convertFailedTitle: "Conversion failed",
  inputJson: "Input JSON",
  inputYaml: "Input YAML",
  outputJson: "Output JSON",
  outputYaml: "Output YAML",
  charCount: "{count} chars",
  sample: "Sample",
  paste: "Paste",
  openFile: "Open file",
  copy: "Copy",
  inputPlaceholder: "Enter content; it converts automatically",
  outputPlaceholder: "The conversion result appears here",
  emptyResult: "Nothing to convert (the input is not valid {lang})",
  copied: "Copied",
  copyFailed: "Copy failed: {msg}",
  pasteFailed: "Paste failed: {msg}",
  notInHost: "Not running in the host, so the native file dialog is unavailable",
  pickFileTitle: "Select a file",
  pickFilterAll: "All files (*.*)",
  pickFilterJson: "JSON files (*.json)",
  pickFilterYaml: "YAML files (*.yaml;*.yml)",
  pickFilterText: "Text files (*.txt)",
  readOk: "Read {path}",
  readFailed: "Read failed: {msg}",
  errors: {
    jsonParse: "JSON parse failed: {msg}",
    yamlParse: "YAML parse failed: {msg}",
    yamlParseAt: "YAML parse failed: {msg} (line {line}, column {column})",
    unknown: "Conversion failed: {msg}",
  },
}

export default { zh, en }
