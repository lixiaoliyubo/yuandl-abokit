/**
 * imageSplice 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 界面文案（按钮 / 标签 / 提示）在本文件；
 * - 图片文件名、画布尺寸数值、导出的 PNG 文件名是**被展示的数据**，不翻译；
 * - 原生文件对话框的 filter 拆成「描述 + 掩码」两条（见 `pickFilter*`）——
 *   🔴 filter 串里的 `|` 是 vue-i18n 的复数分隔符，词条值里不能直接出现，
 *      否则整条消息会被截断成第一段。正确做法是拆开再在视图里 `join('|')` 拼回去。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  addImages: "添加图片",
  layoutVertical: "纵向长图",
  layoutHorizontal: "横向拼接",
  layoutGrid: "九宫格",
  unifiedHeight: "统一高度",
  targetWidth: "目标宽度",
  gap: "间距",
  padding: "边距",
  radius: "圆角",
  columns: "列数",
  background: "背景",
  exportPng: "导出 PNG",
  saveAs: "另存到…",
  imageOrder: "图片顺序（{count}）",
  dropHint: "拖入图片到此处，或点上方「添加图片」",
  previewAlt: "拼接预览",
  previewArea: "预览区",
  decodeFailed: "无法解码：{name}",
  noImages: "请先添加图片",
  canvasTooLarge: "画布 {w}×{h} 过大（超 4000 万像素），请调小目标宽度",
  exported: "已导出 {w}×{h}",
  exportFailed: "导出失败：{msg}",
  saveTitle: "保存拼接长图",
  pickFilterPng: "PNG (*.png)",
  pickFilterAll: "所有文件 (*.*)",
  savedTo: "已保存到 {path}",
} as const

const en: PageMessages<typeof zh> = {
  addImages: "Add images",
  layoutVertical: "Vertical",
  layoutHorizontal: "Horizontal",
  layoutGrid: "Grid",
  unifiedHeight: "Unified height",
  targetWidth: "Target width",
  gap: "Gap",
  padding: "Padding",
  radius: "Corner radius",
  columns: "Columns",
  background: "Background",
  exportPng: "Export PNG",
  saveAs: "Save as…",
  imageOrder: "Image order ({count})",
  dropHint: "Drop images here, or use the Add images button above",
  previewAlt: "Spliced preview",
  previewArea: "Preview",
  decodeFailed: "Cannot decode: {name}",
  noImages: "Add an image first",
  canvasTooLarge: "Canvas {w}×{h} is too large (over 40 million pixels) — reduce the target width",
  exported: "Exported {w}×{h}",
  exportFailed: "Export failed: {msg}",
  saveTitle: "Save the spliced image",
  pickFilterPng: "PNG (*.png)",
  pickFilterAll: "All files (*.*)",
  savedTo: "Saved to {path}",
}

export default { zh, en }
