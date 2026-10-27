/**
 * jsonPath 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 界面文案（按钮 / 面板标题 / 提示）在本文件；
 * - 「常用表达式」的说明在 `utils/jsonPath.ts` 的 `JSONPATH_SAMPLES` 里，
 *   那里存的是**词条 key**（`pages.jsonPath.samples.*` / `pages.jsonPath.sampleHints.*`），
 *   视图用 `t(item.labelKey)` 取值；
 * - 示例 JSON 的内容是**示例数据**，不翻译。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  expression: "表达式",
  hitCount: "{count} 条命中",
  sample: "示例",
  copyResult: "复制结果",
  clear: "清空",
  commonSamples: "常用：",
  /** 常用表达式速查条（utils/jsonPath.ts 的 JSONPATH_SAMPLES 按 labelKey 取值） */
  samples: {
    wholeDoc: "整个文档",
    recursiveName: "递归取所有 name",
    arrayItems: "数组所有元素",
    filterPrice: "过滤：price < 10",
    allNodes: "所有节点",
    byPath: "按路径取值",
  },
  /** 速查条按钮的悬浮说明 */
  sampleHints: {
    wholeDoc: "根节点",
    recursiveName: "任意深度的 name 字段",
    arrayItems: "对数组逐个取值",
    filterPrice: "条件筛选（示例字段名按需改）",
    allNodes: "递归展开全文档（数据大时慎用）",
    byPath: "中括号写法，字段名含特殊字符时用",
  },
  queryFailed: "查询失败",
  jsonPane: "JSON 数据",
  charCount: "{count} 字符",
  paste: "粘贴",
  openFile: "打开文件",
  hitPane: "命中结果",
  copyPath: "复制路径",
  copyValue: "复制值",
  noHit: "没有命中，换个表达式试试",
  selectedPane: "选中项",
  /** {example} 是示例 JSON（数据，不是文案） */
  inputPlaceholder: "粘贴 JSON，例如 {example}",
  detailPlaceholder: "在上方结果里点一条查看",
  notInHost: "当前不在宿主中，无法调用原生文件对话框",
  pickFileTitle: "选择 JSON 文件",
  /** 原生对话框过滤器：**不能含竖线**（vue-i18n 拿它当复数分隔符），由视图拼接 */
  pickFilterJson: "JSON 文件 (*.json)",
  pickFilterAll: "所有文件 (*.*)",
  readOk: "已读取 {path}",
  readFailed: "读取失败：{msg}",
  copyDone: "{label}已复制",
  copyFailed: "复制失败：{msg}",
  pasteFailed: "粘贴失败：{msg}",
  /** 复制内容是什么（拼进 copyDone） */
  labels: {
    result: "结果",
    pathList: "路径列表",
    path: "路径",
    value: "值",
  },
  errors: {
    jsonParse: "JSON 解析失败：{msg}",
    expression: "表达式错误：{msg}",
  },
} as const

const en: PageMessages<typeof zh> = {
  expression: "Expression",
  hitCount: "{count} hits",
  sample: "Sample",
  copyResult: "Copy result",
  clear: "Clear",
  commonSamples: "Common:",
  samples: {
    wholeDoc: "Whole document",
    recursiveName: "Every name field",
    arrayItems: "All array items",
    filterPrice: "Filter: price < 10",
    allNodes: "All nodes",
    byPath: "Value by path",
  },
  sampleHints: {
    wholeDoc: "The root node",
    recursiveName: "name fields at any depth",
    arrayItems: "Reads each item of an array",
    filterPrice: "Conditional filter (rename the sample field as needed)",
    allNodes: "Expands the whole document recursively (slow on large data)",
    byPath: "Bracket syntax, useful when a field name has special characters",
  },
  queryFailed: "Query failed",
  jsonPane: "JSON data",
  charCount: "{count} chars",
  paste: "Paste",
  openFile: "Open file",
  hitPane: "Matches",
  copyPath: "Copy path",
  copyValue: "Copy value",
  noHit: "No matches — try another expression",
  selectedPane: "Selection",
  inputPlaceholder: "Paste JSON, e.g. {example}",
  detailPlaceholder: "Click a result above to inspect it",
  notInHost: "Not running in the host, so the native file dialog is unavailable",
  pickFileTitle: "Select a JSON file",
  pickFilterJson: "JSON files (*.json)",
  pickFilterAll: "All files (*.*)",
  readOk: "Read {path}",
  readFailed: "Read failed: {msg}",
  copyDone: "{label} copied",
  copyFailed: "Copy failed: {msg}",
  pasteFailed: "Paste failed: {msg}",
  labels: {
    result: "Result",
    pathList: "Path list",
    path: "Path",
    value: "Value",
  },
  errors: {
    jsonParse: "JSON parse failed: {msg}",
    expression: "Expression error: {msg}",
  },
}

export default { zh, en }
