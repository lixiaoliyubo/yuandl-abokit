/**
 * codeShot 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  languageLabel: "语言：",
  titleLabel: "窗口标题：",
  titlePlaceholder: "greet.ts",
  showLineNumbers: "行号",
  paddingLabel: "内边距：",
  scaleLabel: "清晰度：",
  scale2Recommended: "2x（推荐）",
  exportPng: "导出 PNG",
  copyToClipboard: "复制到剪贴板",
  codePane: "代码",
  previewPane: "预览（{count} 行）",
  editorPlaceholder: "粘贴要截图的代码",
  codeRequired: "请先输入代码",
  exported: "已导出 PNG（浏览器下载）",
  copiedToClipboard: "PNG 已复制到剪贴板（可直接粘贴到聊天/文档）",
  canvasFailed: "画布转换失败",
  exportFailed: "导出失败：{msg}",
} as const

const en: PageMessages<typeof zh> = {
  languageLabel: "Language:",
  titleLabel: "Window title:",
  titlePlaceholder: "greet.ts",
  showLineNumbers: "Line numbers",
  paddingLabel: "Padding:",
  scaleLabel: "Resolution:",
  scale2Recommended: "2x (recommended)",
  exportPng: "Export PNG",
  copyToClipboard: "Copy to clipboard",
  codePane: "Code",
  previewPane: "Preview ({count} lines)",
  editorPlaceholder: "Paste the code to capture",
  codeRequired: "Please enter some code first",
  exported: "PNG exported (browser download)",
  copiedToClipboard: "PNG copied to the clipboard (paste it straight into a chat or document)",
  canvasFailed: "Canvas conversion failed",
  exportFailed: "Export failed: {msg}",
}

export default { zh, en }
