/**
 * mdTable 页的词条（中文 / English 成对）。
 *
 * 🔴 与其它页面一样：两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 * 🔴 **文件对话框 filter 的竖线**：`|` 是 vue-i18n 的复数分隔符，
 *    所以 filter 拆成不含 `|` 的若干条词条，由页面用 `join('|')` 拼回去
 *    （见 `MdTableView.vue` 的 `pickFilter`）。
 *
 * 🔴 **示例数据不翻译**：`utils/mdTable.ts` 的 `DEMO_CSV` / `DEMO_WIDE_CSV`
 *    是「工具要处理的内容本身」，按迁移指南属数据而非文案，保持原样。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  // ---- 数据源切换 ----
  sourceDelimited: "CSV / TSV / Excel 粘贴",
  sourceMarkdown: "已有 Markdown 表格",

  // ---- 分隔符 ----
  delimiterLabel: "分隔符",
  delimiterComma: "逗号",
  delimiterSemicolon: "分号",
  delimiterPipe: "竖线",

  // ---- 选项 ----
  headerRow: "首行是表头",
  padColumns: "对齐列宽",
  escapePipe: "转义竖线",
  leadingPipe: "首尾竖线",

  // ---- 操作 ----
  demo: "示例",
  demoWide: "宽表示例",
  paste: "粘贴",
  openFile: "打开文件",
  save: "保存",
  copy: "复制",
  clear: "清空",

  // ---- 提示说明（拆成片段，模板里保留 <strong> / <code> 标记）----
  hintIntro: "从 Excel / WPS 直接选中区域复制，粘进来就是 Tab 分隔（分隔符会自动识别）。",
  hintWidthBefore: "列宽按",
  hintWidthStrong: "显示宽度",
  hintWidthAfter: "补齐：中日韩字符与全角标点算 2 列，所以中文表格也能对得齐。",
  hintCellBefore: "单元格内的",
  hintCellAfter: "会转义成",
  hintBreakBefore: "，换行会换成",
  hintBreakAfter: "。",

  // ---- 列对齐 ----
  alignTitle: "列对齐",
  alignAllNone: "全无",
  alignAllLeft: "全左",
  alignAllCenter: "全中",
  alignAllRight: "全右",
  alignNone: "—",
  alignLeft: "左",
  alignCenter: "中",
  alignRight: "右",
  columnFallback: "列 {index}",

  // ---- 面板 ----
  paneSource: "数据源",
  paneResult: "Markdown 结果",
  viewResult: "结果",
  viewPreview: "预览",
  rowColumnCount: "{rows} 行 × {columns} 列",
  lineCount: "{count} 行",
  maxWidthNote: "最长行显示宽度 {width} 列",

  // ---- 占位符 ----
  placeholderMarkdown: "粘贴已有 Markdown 表格，可改列宽与对齐",
  placeholderDelimited: "从 Excel 复制后直接粘贴，或贴 CSV / TSV",
  placeholderResult: "生成结果",

  // ---- 拖放提示 ----
  dropHint: "松开载入表格文件",

  // ---- 提示消息 ----
  contentLabel: "内容",
  tableLabel: "表格",
  copied: "{label}已复制",
  copyFailed: "复制失败：{msg}",
  demoLoaded: "已载入示例",
  clipboardEmpty: "剪贴板里没有文本",
  pasted: "已粘贴",
  readClipboardFailed: "读取剪贴板失败：{msg}",
  pickTitle: "选择表格或文本文件",
  loaded: "已载入 {path}",
  openFailed: "打开文件失败：{msg}",
  saveTitle: "保存 Markdown 表格",
  saved: "已保存到 {path}",
  saveFailed: "保存失败：{msg}",

  // ---- 原生「打开文件」对话框 ----
  /** filter 的每一段都是「描述|通配符」，拆开存，页面用 `|` 拼接 */
  pickFilterTable: "表格与文本 (*.csv;*.tsv;*.txt;*.md)",
  pickFilterTablePattern: "*.csv;*.tsv;*.txt;*.md",
  pickFilterAll: "所有文件 (*.*)",
  pickFilterAllPattern: "*.*",

  // ---- 原生「另存为」对话框 ----
  saveFilterMarkdown: "Markdown (*.md)",
  saveFilterMarkdownPattern: "*.md",
  saveFilterText: "文本 (*.txt)",
  saveFilterTextPattern: "*.txt",

  // ---- 解析提示（utils/mdTable.ts 返回词条 key，由页面翻译）----
  notesUnevenColumns: "{uneven} 行的列数与最宽行（{columns} 列）不一致，已按空单元格补齐",
  notesUnevenRows: "原表格各行列数不一致，已按空单元格补齐",
} as const

const en: PageMessages<typeof zh> = {
  sourceDelimited: "CSV / TSV / Excel paste",
  sourceMarkdown: "Existing Markdown table",

  delimiterLabel: "Delimiter",
  delimiterComma: "Comma",
  delimiterSemicolon: "Semicolon",
  delimiterPipe: "Pipe",

  headerRow: "First row is the header",
  padColumns: "Align column widths",
  escapePipe: "Escape pipes",
  leadingPipe: "Leading pipes",

  demo: "Sample",
  demoWide: "Wide sample",
  paste: "Paste",
  openFile: "Open file",
  save: "Save",
  copy: "Copy",
  clear: "Clear",

  hintIntro: "Copy a region straight from Excel / WPS and paste it in — it comes in Tab-separated (the delimiter is detected automatically).",
  hintWidthBefore: "Column widths are padded by",
  hintWidthStrong: "display width",
  hintWidthAfter: ": CJK characters and full-width punctuation count as 2 columns, so CJK tables line up too.",
  hintCellBefore: "A",
  hintCellAfter: "inside a cell is escaped to",
  hintBreakBefore: ", and a line break becomes",
  hintBreakAfter: ".",

  alignTitle: "Column alignment",
  alignAllNone: "All none",
  alignAllLeft: "All left",
  alignAllCenter: "All center",
  alignAllRight: "All right",
  alignNone: "—",
  alignLeft: "Left",
  alignCenter: "Center",
  alignRight: "Right",
  columnFallback: "Column {index}",

  paneSource: "Source",
  paneResult: "Markdown result",
  viewResult: "Result",
  viewPreview: "Preview",
  rowColumnCount: "{rows} rows × {columns} columns",
  lineCount: "{count} lines",
  maxWidthNote: "Longest row is {width} columns wide",

  placeholderMarkdown: "Paste an existing Markdown table to adjust its widths and alignment",
  placeholderDelimited: "Paste directly after copying from Excel, or paste CSV / TSV",
  placeholderResult: "Generated result",

  dropHint: "Drop a table file to load it",

  contentLabel: "Content",
  tableLabel: "Table",
  copied: "{label} copied",
  copyFailed: "Copy failed: {msg}",
  demoLoaded: "The sample was loaded",
  clipboardEmpty: "The clipboard has no text",
  pasted: "Pasted",
  readClipboardFailed: "Failed to read the clipboard: {msg}",
  pickTitle: "Select a table or text file",
  loaded: "Loaded {path}",
  openFailed: "Failed to open the file: {msg}",
  saveTitle: "Save the Markdown table",
  saved: "Saved to {path}",
  saveFailed: "Save failed: {msg}",

  pickFilterTable: "Tables and text (*.csv;*.tsv;*.txt;*.md)",
  pickFilterTablePattern: "*.csv;*.tsv;*.txt;*.md",
  pickFilterAll: "All files (*.*)",
  pickFilterAllPattern: "*.*",

  saveFilterMarkdown: "Markdown (*.md)",
  saveFilterMarkdownPattern: "*.md",
  saveFilterText: "Text (*.txt)",
  saveFilterTextPattern: "*.txt",

  notesUnevenColumns: "{uneven} rows have a column count that differs from the widest row ({columns} columns); they were padded with empty cells",
  notesUnevenRows: "The original rows had differing column counts; they were padded with empty cells",
}

export default { zh, en }
