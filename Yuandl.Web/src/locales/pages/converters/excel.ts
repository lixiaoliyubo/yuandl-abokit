/**
 * Excel ↔ JSON / CSV（ExcelView）词条（中文 / English 成对）。
 *
 * 🔴 两种语言在同一文件里对照，`PageMessages<typeof zh>` 编译期保证同构。
 * 🔴 Sheet 名是数据，不进词条；xlsx / XLSX / CSV 等格式名不翻译。
 * 🔴 示例文案不放具体色值（色值门禁）。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  open: '打开 Excel / CSV',
  pickTitle: '选择 Excel 或 CSV 文件',
  filterExcelDesc: 'Excel / CSV 文件',
  filterExcelPattern: '*.xlsx;*.xls;*.csv',
  filterAllDesc: '所有文件',
  filterAllPattern: '*.*',
  options: '选项',
  openFailed: '读取文件失败：{msg}',
  fileLoaded: '已加载 {name}（{sheets} 个工作表）',
  sheet: '工作表',
  headerRow: '表头行（第几行）',
  typeInference: '类型推断（数字 / 布尔）',
  dropTypeInferenceHint: '关闭后所有单元格按字符串输出',
  outputFormat: '输出格式',
  output: '转换结果',
  noResult: '还没有转换结果',
  copy: '复制',
  copied: '已复制',
  copyFailed: '复制失败：{msg}',
  exportJson: '导出 JSON',
  exportCsv: '导出 CSV',
  exportXlsx: '导出 xlsx',
  exportPickTitle: '导出为 {fmt}',
  exportSaved: '已保存到 {path}',
  exportFailed: '导出失败：{msg}',
  exportUnavailable: '当前不在宿主中运行，无法保存到本地文件',
  convertFailed: '转换失败：{msg}',
  emptySheet: '该工作表没有数据行',
  noteTitle: '说明',
  noteSheets: '读多工作表：加载后从下拉切换，每个表独立转换',
  noteHeader: '表头行可调：第 1 行默认是表头，选 0 则输出 col1/col2… 的自动列名',
  noteTypes: '类型推断把「纯数字 / true / false」转成 JSON 的 number / boolean；关闭则全部按字符串',
  noteDynamic: 'xlsx 解析器按需动态加载，不进首屏 chunk；文件在本机解析，不上传',
}

const en: PageMessages<typeof zh> = {
  open: 'Open Excel / CSV',
  pickTitle: 'Choose an Excel or CSV file',
  filterExcelDesc: 'Excel / CSV files',
  filterExcelPattern: '*.xlsx;*.xls;*.csv',
  filterAllDesc: 'All files',
  filterAllPattern: '*.*',
  options: 'Options',
  openFailed: 'Failed to read file: {msg}',
  fileLoaded: 'Loaded {name} ({sheets} sheet(s))',
  sheet: 'Sheet',
  headerRow: 'Header row (line no.)',
  typeInference: 'Type inference (number / boolean)',
  dropTypeInferenceHint: 'When off, every cell is emitted as a string',
  outputFormat: 'Output format',
  output: 'Result',
  noResult: 'No result yet',
  copy: 'Copy',
  copied: 'Copied',
  copyFailed: 'Copy failed: {msg}',
  exportJson: 'Export JSON',
  exportCsv: 'Export CSV',
  exportXlsx: 'Export xlsx',
  exportPickTitle: 'Export as {fmt}',
  exportSaved: 'Saved to {path}',
  exportFailed: 'Export failed: {msg}',
  exportUnavailable: 'Not running in the host; cannot save to a local file',
  convertFailed: 'Conversion failed: {msg}',
  emptySheet: 'This sheet has no data rows',
  noteTitle: 'Notes',
  noteSheets: 'Multi-sheet: switch with the dropdown after loading; each sheet converts independently',
  noteHeader: 'Header row is adjustable: row 1 is the header by default; pick 0 to emit auto names col1/col2…',
  noteTypes: 'Type inference converts pure numbers / true / false into JSON number / boolean; off means all strings',
  noteDynamic: 'The xlsx parser loads on demand and stays out of the first-screen chunk; files are parsed locally, nothing is uploaded',
}

export default { zh, en }
