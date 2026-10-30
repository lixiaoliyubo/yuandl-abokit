/**
 * qrBatch 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  sizeLabel: "尺寸",
  marginLabel: "边距",
  errorLevelLabel: "纠错",
  generateAll: "批量生成",
  exportToDir: "导出到目录（{count} 张）",
  addRow: "加一行",
  importFromClipboard: "从剪贴板导入多行",
  colContent: "二维码内容",
  contentPlaceholder: "URL / 文本 / JSON…",
  colFileName: "文件名",
  fileNamePlaceholder: "导出文件名（不含 .png）",
  colPreview: "预览",
  previewAlt: "二维码",
  previewAltLarge: "二维码大图",
  imported: "已导入 {count} 行",
  clipboardUnreadable: "剪贴板不可读，请手动粘贴",
  needContent: "至少填写一条内容",
  generated: "已生成 {count} 张",
  generateFailed: "生成失败：{msg}",
  generateFirst: "请先生成",
  pickExportDir: "选择导出目录",
  exportDoneTitle: "导出完成",
  exported: "已导出 {count} 张到 {path}",
  exportedZip: "已打包 {count} 张二维码并开始下载（浏览器环境无目录选择器时退化为 zip）",
  exportFailed: "导出失败：{msg}",
} as const

const en: PageMessages<typeof zh> = {
  sizeLabel: "Size",
  marginLabel: "Margin",
  errorLevelLabel: "Error correction",
  generateAll: "Generate all",
  exportToDir: "Export to folder ({count})",
  addRow: "Add row",
  importFromClipboard: "Import lines from clipboard",
  colContent: "QR content",
  contentPlaceholder: "URL / text / JSON…",
  colFileName: "File name",
  fileNamePlaceholder: "Export file name (without .png)",
  colPreview: "Preview",
  previewAlt: "QR code",
  previewAltLarge: "Large QR code",
  imported: "Imported {count} line(s)",
  clipboardUnreadable: "The clipboard is not readable, please paste manually",
  needContent: "Fill in at least one item",
  generated: "Generated {count} image(s)",
  generateFailed: "Generation failed: {msg}",
  generateFirst: "Please generate the codes first",
  pickExportDir: "Select an export folder",
  exportDoneTitle: "Export complete",
  exported: "Exported {count} image(s) to {path}",
  exportedZip: "Packed {count} QR image(s) into a zip download (no directory picker in this environment)",
  exportFailed: "Export failed: {msg}",
}

export default { zh, en }
