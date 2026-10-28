/**
 * icoConverter 页的词条（中文 / English 成对）。
 *
 * 🔴 与其它页面一样：两种语言在同一文件里对照，改的时候不可能漏改一边。 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  pathPlaceholder: "图片路径（可直接粘贴，或把文件拖进下方区域）",
  pickImage: "选择图片",
  sizeSelect: "输出尺寸",
  convert: "转换",
  saveAs: "另存为",
  previewAlt: "预览",
  dropHint: "把图片拖到这里",
  dropHintSub: "支持 .png / .jpg / .jpeg / .bmp",
  unsupportedFormat: "只支持以下图片格式：.png, .jpg, .jpeg, .bmp",
  /** 状态栏：尺寸（未选时 size 传「未选」） */
  statusSize: "尺寸 {size}",
  sizeUnset: "未选",
  statusZoom: "缩放 {scale}%",
  statusOutput: "输出 {path}",
  pickFileFirst: "请选择一个图像文件。",
  pickSizeFirst: "请选择要输出的Ico大小。",
  converted: "转换成功！文件已保存到 {path}.",
  /** 落盘字节数与内存不一致（内部一致性校验失败） */
  byteMismatch: "落盘字节数不符：写入 {written}，应为 {expected}",
  failed: "Error: {msg}",
  /** utils/ico.ts 抛出的可预期失败 */
  errSizeInvalid: "ICO 尺寸必须是 1~256 的整数",
  errCanvasUnavailable: "无法创建 2D 画布上下文",
  errPngEncodeFailed: "PNG 编码失败",
} as const

const en: PageMessages<typeof zh> = {
  pathPlaceholder: "Image path (paste it, or drop the file into the area below)",
  pickImage: "Select image",
  sizeSelect: "Output size",
  convert: "Convert",
  saveAs: "Save as",
  previewAlt: "Preview",
  dropHint: "Drop the image here",
  dropHintSub: "Supported: .png / .jpg / .jpeg / .bmp",
  unsupportedFormat: "Only these image formats are supported: .png, .jpg, .jpeg, .bmp",
  statusSize: "Size {size}",
  sizeUnset: "not set",
  statusZoom: "Zoom {scale}%",
  statusOutput: "Output {path}",
  pickFileFirst: "Please select an image file.",
  pickSizeFirst: "Please select the output ICO size.",
  converted: "Converted! The file was saved to {path}.",
  byteMismatch: "Byte count mismatch: wrote {written}, expected {expected}",
  failed: "Error: {msg}",
  errSizeInvalid: "The ICO size must be an integer between 1 and 256",
  errCanvasUnavailable: "Could not create a 2D canvas context",
  errPngEncodeFailed: "PNG encoding failed",
}

export default { zh, en }
