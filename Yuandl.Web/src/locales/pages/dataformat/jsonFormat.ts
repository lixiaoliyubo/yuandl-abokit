/**
 * jsonFormat 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 界面文案（面板标题 / 工具栏按钮 / 状态条 / 提示消息）在本文件；
 * - `utils/format.ts` 的 `friendlyJsonError` 产出 `{ key, params }`，
 *   由页面用 `t('pages.jsonFormat.errors.' + key, params)` 渲染；
 * - 示例 JSON 的**结构**是数据（键名不翻译），但里面的中文**取值**走词条
 *   （`sample.*`）—— 否则英文态下树视图里会残留中文。
 *
 * 🔴 转义提醒：字面花括号写成 `\\{` `\\}`（源码两个反斜杠），
 *    否则 vue-i18n 会当占位符解析并**静默吞掉**后半段。
 *    字面 `@` 同理要写 `\\@`。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  // ---- 顶部统计条 ----
  stats: {
    chars: "{count} 字符",
    lines: "{count} 行",
    nodes: "{count} 节点",
  },
  fullscreen: "全屏",
  fullscreenTitle: "全屏 / 退出全屏",

  // ---- 输入面板 ----
  inputPane: "输入 JSON",
  keepEscape: "保留转义",
  keepEscapeTitle: "解析前对反斜杠与引号做双重转义，兼容粘贴带转义的 JSON",
  example: "示例",
  exampleTitle: "载入一段示例 JSON",
  clear: "清空",
  clearTitle: "清空输入",
  inputPlaceholder: "请输入 JSON 数据，例如：\\{\"name\": \"Tom\"\\}",

  // ---- 输出面板 ----
  outputPane: "解析结果",
  format: "格式化",
  formatTitle: "格式化（恢复 4 空格缩进）",
  minify: "压缩",
  minifyTitle: "压缩为单行 JSON",
  toXml: "转 XML",
  toXmlTitle: "将 JSON 转换为 XML 文本",
  expandAll: "展开",
  expandAllTitle: "展开全部节点",
  foldAll: "折叠",
  foldAllTitle: "折叠全部节点",
  backToTree: "返回结构",
  backToTreeTitle: "返回结构树视图",
  lines: "行号",
  linesTitle: "显示 / 隐藏行号",
  copy: "复制",
  copyTitle: "复制当前结果",
  download: "下载",
  downloadTitle: "下载为 .json / .xml 文件",
  dividerTitle: "拖拽调整分栏",

  // ---- 状态条 ----
  waiting: "等待输入…",
  parseFailed: "JSON 解析失败：{msg}",
  parseOk: "JSON 解析成功，共 {count} 个节点",
  locateError: "点击定位错误位置",
  elapsed: "{ms}ms",

  // ---- 提示消息 ----
  edited: "已修改",
  keyExists: "键名已存在或不可修改：{key}",
  formatted: "已格式化（4 空格缩进）",
  minified: "已压缩为单行 JSON",
  needValidJson: "请先输入合法 JSON",
  toXmlDone: "已转换为 XML",
  cleared: "已清空",
  sampleLoaded: "已载入示例数据",
  copied: "已复制到剪贴板",
  copyFailed: "复制失败，请手动复制",
  nothingToSave: "没有可保存的内容",
  saved: "已保存 {path}",
  saveFailed: "保存失败：{msg}",
  downloaded: "已下载 {file}",

  // ---- 保存对话框 ----
  saveTitle: "保存结果",
  /** 原生对话框过滤器：**不能含竖线**（vue-i18n 拿它当复数分隔符），由视图拼接 */
  saveFilterXml: "XML 文件 (*.xml)",
  saveFilterTxt: "文本文件 (*.txt)",
  saveFilterJson: "JSON 文件 (*.json)",
  saveFilterAll: "所有文件 (*.*)",

  // ---- 结构树 ----
  tree: {
    itemCount: "{count} 项",
    editKeyTitle: "点击编辑键名",
    editValueTitle: "点击编辑值",
  },

  // ---- 示例数据（键名是数据结构，不翻译；中文取值走这里）----
  sample: {
    title: "JSON 在线解析与格式化验证",
    author: "本地工具",
    tagFormat: "格式化",
    tagValidate: "校验",
    tagMinify: "压缩",
    tagToXml: "转 XML",
    deepValue: "最深层的值",
    item1: "第一项",
    item2: "第二项",
    item3: "第三项",
    tip: "顶栏与左栏可拖拽调整宽度",
  },

  // ---- 错误文案（utils/format.ts 的 friendlyJsonError 产出 key + params）----
  errors: {
    unexpectedToken: "存在无法识别的符号 {token}，请检查引号与逗号",
    unexpectedString: "出现未闭合的字符串（缺少结束引号）",
    unexpectedEnd: "JSON 意外结束（可能缺少右括号 \\} 或 ]）",
    expectedQuotedKey: "属性名必须使用英文双引号包裹，如 \"name\"",
    unexpectedNumber: "出现意外的数字，请检查逗号与括号",
    missingComma: "属性值后缺少逗号或右括号",
    illegalChar: "存在多余或非法字符",
    unknown: "无法解析该 JSON：{msg}",
    atPosition: "{base}（第 {line} 行，第 {col} 列）",
  },
} as const

const en: PageMessages<typeof zh> = {
  stats: {
    chars: "{count} chars",
    lines: "{count} lines",
    nodes: "{count} nodes",
  },
  fullscreen: "Fullscreen",
  fullscreenTitle: "Enter / leave fullscreen",

  inputPane: "Input JSON",
  keepEscape: "Keep escapes",
  keepEscapeTitle: "Escape backslashes and quotes twice before parsing, so pasted JSON that already carries escapes still works",
  example: "Sample",
  exampleTitle: "Load a sample JSON document",
  clear: "Clear",
  clearTitle: "Clear the input",
  inputPlaceholder: "Enter JSON data, e.g. \\{\"name\": \"Tom\"\\}",

  outputPane: "Parse result",
  format: "Format",
  formatTitle: "Format (restore the 4-space indentation)",
  minify: "Minify",
  minifyTitle: "Minify into a single-line JSON",
  toXml: "To XML",
  toXmlTitle: "Convert the JSON into XML text",
  expandAll: "Expand",
  expandAllTitle: "Expand every node",
  foldAll: "Collapse",
  foldAllTitle: "Collapse every node",
  backToTree: "Back to tree",
  backToTreeTitle: "Go back to the tree view",
  lines: "Line numbers",
  linesTitle: "Show / hide the line numbers",
  copy: "Copy",
  copyTitle: "Copy the current result",
  download: "Download",
  downloadTitle: "Download as a .json / .xml file",
  dividerTitle: "Drag to resize the panes",

  waiting: "Waiting for input…",
  parseFailed: "JSON parse failed: {msg}",
  parseOk: "JSON parsed successfully — {count} nodes in total",
  locateError: "Click to jump to the error position",
  elapsed: "{ms}ms",

  edited: "Edited",
  keyExists: "That key already exists or cannot be renamed: {key}",
  formatted: "Formatted (4-space indentation)",
  minified: "Minified into a single-line JSON",
  needValidJson: "Enter valid JSON first",
  toXmlDone: "Converted to XML",
  cleared: "Cleared",
  sampleLoaded: "Sample data loaded",
  copied: "Copied to the clipboard",
  copyFailed: "Copy failed — please copy it manually",
  nothingToSave: "There is nothing to save",
  saved: "Saved {path}",
  saveFailed: "Save failed: {msg}",
  downloaded: "Downloaded {file}",

  saveTitle: "Save the result",
  saveFilterXml: "XML files (*.xml)",
  saveFilterTxt: "Text files (*.txt)",
  saveFilterJson: "JSON files (*.json)",
  saveFilterAll: "All files (*.*)",

  tree: {
    itemCount: "{count} items",
    editKeyTitle: "Click to edit the key name",
    editValueTitle: "Click to edit the value",
  },

  sample: {
    title: "JSON parsing and formatting demo",
    author: "Local tools",
    tagFormat: "format",
    tagValidate: "validate",
    tagMinify: "minify",
    tagToXml: "to XML",
    deepValue: "the deepest value",
    item1: "the first item",
    item2: "the second item",
    item3: "the third item",
    tip: "The top bar and the left pane can be dragged to resize",
  },

  errors: {
    unexpectedToken: "Unrecognised symbol {token} — check the quotes and commas",
    unexpectedString: "Unterminated string (the closing quote is missing)",
    unexpectedEnd: "The JSON ended unexpectedly (a closing brace \\} or ] may be missing)",
    expectedQuotedKey: "Property names must be wrapped in double quotes, e.g. \"name\"",
    unexpectedNumber: "Unexpected number — check the commas and brackets",
    missingComma: "A comma or a closing brace is missing after the property value",
    illegalChar: "There are extra or illegal characters",
    unknown: "Cannot parse this JSON: {msg}",
    atPosition: "{base} (line {line}, column {col})",
  },
}

export default { zh, en }
