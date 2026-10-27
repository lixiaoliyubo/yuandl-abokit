/**
 * csvJson 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - `warnings.*` 是解析/导出时产生的**提示**，由 `utils/csvJson.ts` 以
 *   `{ key, params }` 的结构产出，页面拼 key 后用 `t()` 渲染；
 * - CSV / JSON 的**数据本身**（字段名、字段值、示例内容）不翻译、不入词条；
 * - 🔴 文件对话框的 filter 用 `|` 分隔「描述|通配符」，而 `|` 又是 vue-i18n 的
 *   复数分隔符 —— 所以拆成不含 `|` 的词条，页面用 `join('|')` 拼回去。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  labelDirection: "转换",
  labelDelimiter: "分隔符",
  labelNewline: "换行",
  optHeaderFirstRow: "首行是表头",
  optInferTypes: "类型推断",
  optSkipEmptyLines: "跳过空行",
  optOutputHeader: "输出表头",
  optStringifyNested: "嵌套对象 JSON 化",
  btnDemo: "示例",
  btnSave: "保存",
  btnCopy: "复制",
  btnClear: "清空",
  hintCsvToJson: "支持引号内的逗号与换行（RFC 4180）、自动剥离 Excel 的 BOM。类型推断默认关闭：长数字（订单号 / 身份证号）转 number 会丢精度。",
  hintJsonToCsv: "接受对象数组、单个对象，或含数组字段的对象（自动取出该数组）。列取所有出现过的键，缺字段按空值补齐。",
  alertErrorTitle: "转换失败",
  alertWarnTitle: "提示",
  titleInputCsv: "输入 CSV",
  titleInputJson: "输入 JSON",
  titleOutputJson: "输出 JSON",
  titleOutputCsv: "输出 CSV",
  charCount: "{count} 字符",
  rowColumnCount: "{rows} 行 × {columns} 列",
  btnPaste: "粘贴",
  btnOpenFile: "打开文件",
  placeholderCsv: "粘贴 CSV / TSV 内容",
  placeholderJson: "粘贴 JSON 数组",
  placeholderOutput: "转换结果显示在这里",
  copied: "已复制",
  copyFailed: "复制失败：{msg}",
  pasteFailed: "粘贴失败：{msg}",
  notInHost: "当前不在宿主中，无法调用原生文件对话框",
  notInHostSave: "当前不在宿主中，无法弹出保存对话框",
  readOk: "已读取 {path}",
  readFailed: "读取失败：{msg}",
  saved: "已保存 {path}",
  saveFailed: "保存失败：{msg}",
  pickOpenTitle: "选择文件",
  pickSaveTitle: "保存结果",
  /** 文件对话框 filter（拆开存，页面用 `|` 拼接） */
  filterCsvJsonDesc: "CSV / JSON 文件 (*.csv;*.tsv;*.json)",
  filterCsvJsonPattern: "*.csv;*.tsv;*.json",
  filterCsvDesc: "CSV 文件 (*.csv)",
  filterCsvPattern: "*.csv",
  filterJsonDesc: "JSON 文件 (*.json)",
  filterJsonPattern: "*.json",
  filterAllDesc: "所有文件 (*.*)",
  filterAllPattern: "*.*",
  /** 分隔符预设 */
  delimiters: {
    comma: "逗号 ,（标准 CSV）",
    semicolon: "分号 ;（欧洲 CSV）",
    tab: "制表符 Tab（TSV）",
    pipe: "竖线 \\|（管道分隔）",
  },
  /** 解析 / 导出时的提示（key 与 `utils/csvJson.ts` 产出的 `CsvWarning.key` 对应） */
  warnings: {
    noDataRows: "没有解析到任何数据行",
    duplicateHeaders: "表头有重名字段：{names}（后出现的会覆盖先出现的）",
    raggedRows: "存在列数不齐的行（表头 {expected} 列，实际 {actual} 列），缺的字段按空值处理",
    emptyJsonArray: "JSON 是空数组，没有可导出的行",
    notAnObject: "第 {index} 项不是对象（是 {type}），已包成 \\{ value: … \\}",
    topLevelObject: "顶层是对象，已取出其中的数组字段「{key}」作为数据行",
    jsonParseFailed: "JSON 解析失败：{msg}",
    topLevelNotContainer: "JSON 顶层既不是对象也不是数组，无法导出为表格",
  },
} as const

const en: PageMessages<typeof zh> = {
  labelDirection: "Conversion",
  labelDelimiter: "Delimiter",
  labelNewline: "Line ending",
  optHeaderFirstRow: "First row is the header",
  optInferTypes: "Type inference",
  optSkipEmptyLines: "Skip empty lines",
  optOutputHeader: "Output a header row",
  optStringifyNested: "JSON-ify nested objects",
  btnDemo: "Sample",
  btnSave: "Save",
  btnCopy: "Copy",
  btnClear: "Clear",
  hintCsvToJson: "Quoted commas and newlines are supported (RFC 4180), and Excel’s BOM is stripped automatically. Type inference is off by default: long numbers (order IDs, ID card numbers) lose precision when converted to number.",
  hintJsonToCsv: "Accepts an array of objects, a single object, or an object holding an array field (that array is picked up automatically). Columns are every key that appears, and missing fields are filled with empty values.",
  alertErrorTitle: "Conversion failed",
  alertWarnTitle: "Notice",
  titleInputCsv: "Input CSV",
  titleInputJson: "Input JSON",
  titleOutputJson: "Output JSON",
  titleOutputCsv: "Output CSV",
  charCount: "{count} chars",
  rowColumnCount: "{rows} rows × {columns} columns",
  btnPaste: "Paste",
  btnOpenFile: "Open file",
  placeholderCsv: "Paste CSV / TSV content",
  placeholderJson: "Paste a JSON array",
  placeholderOutput: "The converted result shows up here",
  copied: "Copied",
  copyFailed: "Copy failed: {msg}",
  pasteFailed: "Paste failed: {msg}",
  notInHost: "Not running inside the host, so the native file dialog is unavailable",
  notInHostSave: "Not running inside the host, so the native save dialog is unavailable",
  readOk: "Read {path}",
  readFailed: "Failed to read: {msg}",
  saved: "Saved {path}",
  saveFailed: "Save failed: {msg}",
  pickOpenTitle: "Choose a file",
  pickSaveTitle: "Save the result",
  filterCsvJsonDesc: "CSV / JSON files (*.csv;*.tsv;*.json)",
  filterCsvJsonPattern: "*.csv;*.tsv;*.json",
  filterCsvDesc: "CSV files (*.csv)",
  filterCsvPattern: "*.csv",
  filterJsonDesc: "JSON files (*.json)",
  filterJsonPattern: "*.json",
  filterAllDesc: "All files (*.*)",
  filterAllPattern: "*.*",
  delimiters: {
    comma: "Comma , (standard CSV)",
    semicolon: "Semicolon ; (European CSV)",
    tab: "Tab (TSV)",
    pipe: "Pipe \\| (pipe separated)",
  },
  warnings: {
    noDataRows: "No data rows were parsed",
    duplicateHeaders: "The header has duplicate field names: {names} (the later ones overwrite the earlier ones)",
    raggedRows: "Some rows have a different column count (the header has {expected}, the rows actually have {actual}); missing fields are treated as empty",
    emptyJsonArray: "The JSON array is empty, so there is no row to export",
    notAnObject: "Item {index} is not an object (it is a {type}); it was wrapped as \\{ value: … \\}",
    topLevelObject: "The top level is an object; the array field “{key}” inside it was taken as the data rows",
    jsonParseFailed: "Failed to parse the JSON: {msg}",
    topLevelNotContainer: "The top level of the JSON is neither an object nor an array, so it cannot be exported as a table",
  },
}

export default { zh, en }
