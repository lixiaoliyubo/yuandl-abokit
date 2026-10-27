/**
 * pdfToolbox 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 文件对话框的过滤器串用 `|` 分隔「描述|模式」，而 vue-i18n 会把消息里的
 *   `|` 当复数分隔符，所以**描述文字拆成独立词条**、在视图里用 `|` 拼回去。
 * - 页码标签（`第 3 页`）由 `pageLabel` / `pageRotated` 拼成，
 *   同样避开消息值里的 `|`。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  addPdf: "添加 PDF",
  rotateRight: "所选右转 90°",
  rotateLeft: "左转 90°",
  moveUp: "所选上移",
  moveDown: "所选下移",
  removeSelected: "移除所选",
  mergeInOrder: "按顺序合并",
  mergeToHost: "合并→另存到…",
  exportSelected: "导出所选页",
  exportSelectedToHost: "所选页→另存到…",
  splitSingle: "单文件拆单页",
  toolsHint: "输出顺序即下方列表顺序；不选=对所有页生效",
  loadedFiles: "已载入文件（{count}）",
  fileChip: "{name}（{count} 页）",
  pageOrder: "页面输出顺序（{count} 页）",
  pageColumn: "页",
  pageLabel: "第 {index} 页",
  pageLabelRotated: "第 {index} 页（转 {deg}°）",
  skippedNonPdf: "跳过非 PDF：{name}",
  cannotParse: "无法解析：{name}",
  saveTitle: "保存 PDF",
  pickFilterPdf: "PDF (*.pdf)",
  pickFilterAll: "所有文件 (*.*)",
  savedTo: "已保存到 {path}",
  needTwoPdfs: "至少需要两个 PDF",
  mergeDone: "合并完成，已下载 {name}",
  mergeFailed: "合并失败：{msg}",
  selectPagesFirst: "请先在下方列表勾选页",
  exportFailed: "导出失败：{msg}",
  exportedPages: "已导出所选 {count} 页",
  splitDone: "已拆分为 {count} 个单页 PDF",
  splitFailed: "拆分失败：{msg}",
  removedSelected: "已从输出列表移除所选页（源文件不变）",
} as const

const en: PageMessages<typeof zh> = {
  addPdf: "Add PDF",
  rotateRight: "Rotate selected right 90°",
  rotateLeft: "Rotate selected left 90°",
  moveUp: "Move selected up",
  moveDown: "Move selected down",
  removeSelected: "Remove selected",
  mergeInOrder: "Merge in order",
  mergeToHost: "Merge → Save as…",
  exportSelected: "Export selected pages",
  exportSelectedToHost: "Selected pages → Save as…",
  splitSingle: "Split single file into pages",
  toolsHint: "The output order follows the list below; with nothing selected it applies to every page",
  loadedFiles: "Loaded files ({count})",
  fileChip: "{name} ({count} pages)",
  pageOrder: "Page output order ({count} pages)",
  pageColumn: "Page",
  pageLabel: "Page {index}",
  pageLabelRotated: "Page {index} (rotated {deg}°)",
  skippedNonPdf: "Skipped a non-PDF file: {name}",
  cannotParse: "Cannot parse: {name}",
  saveTitle: "Save PDF",
  pickFilterPdf: "PDF (*.pdf)",
  pickFilterAll: "All files (*.*)",
  savedTo: "Saved to {path}",
  needTwoPdfs: "At least two PDFs are required",
  mergeDone: "Merge complete, {name} downloaded",
  mergeFailed: "Merge failed: {msg}",
  selectPagesFirst: "Select pages in the list below first",
  exportFailed: "Export failed: {msg}",
  exportedPages: "Exported {count} selected pages",
  splitDone: "Split into {count} single-page PDFs",
  splitFailed: "Split failed: {msg}",
  removedSelected: "Removed the selected pages from the output list (the source files are unchanged)",
}

export default { zh, en }
