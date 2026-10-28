/**
 * imageMask 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 工具/模式/参数等界面文案在本文件；
 * - 像素处理结果与图片本身是**数据**，不翻译。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  loadTitle: "载入图片（拖入或点选；全部本机处理，不上传）",
  pickImage: "选择图片",
  loadHint: "「框选」拖矩形打码，「画笔」自由涂抹（笔刷粗细可调）；模式与参数可随时切换重打",
  processing: "处理（{count} 个区域）",
  showOriginal: "查看原图",
  undo: "撤销上一步",
  clearRegions: "清空区域",
  downloadPng: "下载 PNG",
  copy: "复制",
  empty: "载入图片后开始处理",
  tool: "工具",
  toolRect: "框选",
  toolBrush: "画笔",
  brushSize: "笔刷粗细 {size}px",
  mode: "处理模式",
  modeMosaic: "马赛克",
  modeBlur: "模糊",
  modeSolid: "纯色遮盖",
  blockSize: "马赛克块 {size}px",
  blurRadius: "模糊强度 {value}",
  solidColor: "遮盖颜色",
  tip: "马赛克按块取平均色（块越大越糊）；模糊为降采样 + 高斯混合；纯色直接覆盖。区域按后画覆盖先画。\n注意：本工具是视觉打码，马赛克/模糊存在被还原的理论风险，敏感信息建议用纯色遮盖。",
  notImage: "请选择图片文件",
  loadFailed: "图片加载失败",
  copied: "已复制到剪贴板",
  copyFailed: "复制失败（可改用下载）",
  exportFailed: "导出失败",
  fileName: "打码图片.png",
} as const

const en: PageMessages<typeof zh> = {
  loadTitle: "Load an image (drag it in or pick one; everything is processed locally, nothing is uploaded)",
  pickImage: "Pick image",
  loadHint: "“Rectangle” drags out a masked area, “Brush” paints freely (the brush size is adjustable); you can switch modes and parameters at any time and re-mask",
  processing: "Processing ({count} regions)",
  showOriginal: "Show the original",
  undo: "Undo the last step",
  clearRegions: "Clear all regions",
  downloadPng: "Download PNG",
  copy: "Copy",
  empty: "Load an image to start processing",
  tool: "Tool",
  toolRect: "Rectangle",
  toolBrush: "Brush",
  brushSize: "Brush size {size}px",
  mode: "Mode",
  modeMosaic: "Mosaic",
  modeBlur: "Blur",
  modeSolid: "Solid fill",
  blockSize: "Mosaic block {size}px",
  blurRadius: "Blur strength {value}",
  solidColor: "Fill color",
  tip: "Mosaic averages the color of each block (bigger blocks look blurrier); blur downscales and mixes with a Gaussian; solid fill simply covers the pixels. Later regions cover earlier ones.\nNote: this tool masks visually — mosaic and blur can in theory be reversed, so use a solid fill for sensitive information.",
  notImage: "Please pick an image file",
  loadFailed: "Failed to load the image",
  copied: "Copied to the clipboard",
  copyFailed: "Copy failed (you can download it instead)",
  exportFailed: "Export failed",
  fileName: "masked-image.png",
}

export default { zh, en }
