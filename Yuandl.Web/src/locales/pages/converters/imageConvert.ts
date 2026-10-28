/**
 * imageConvert 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 格式元信息（PNG / JPEG / WebP 的说明）在本文件，页面用 `hintKey` 查表；
 * - 文件名、体积、尺寸是**被展示的数据**，不翻译、不入词条；
 * - 🔴 文件对话框的 filter 用 `|` 分隔「描述|通配符」，而 `|` 又是 vue-i18n 的
 *   复数分隔符 —— 所以拆成不含 `|` 的词条，页面用 `join('|')` 拼回去。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  targetFormat: "目标格式",
  quality: "质量",
  alphaBackground: "透明底色",
  pickImages: "选择图片",
  reconvert: "按当前参数重转",
  exportAll: "导出全部",
  clear: "清空",
  alphaWarn: "目标格式不支持透明，透明区域会填充所选底色",
  processing: "处理中 {progress}",
  sameSizeNote: "等尺寸转换，不缩放、不加水印；需要缩小体积请用「图片压缩」页",
  bridgeUnavailable: "宿主桥接不可用：拖入图片仍可转换，但无法从磁盘选择或导出到目录",
  headerSummary: "共 {total} 项 · 成功 {ok} · 失败 {failed}",
  headerTotal: "· 合计 {original} → {output}（{saving}）",
  hideSameFormat: "隐藏格式未变的项",
  colPreview: "预览",
  colFileName: "文件名",
  colSize: "尺寸",
  colFormat: "格式",
  colVolume: "体积",
  colActions: "操作",
  scaled: "已缩放",
  unknownFormat: "未知",
  download: "下载",
  remove: "移除",
  usageTitle: "用法",
  usageIntro: "把图片拖进本页，或点「选择图片」从磁盘批量选取。",
  usageSeparator: "：",
  tipConvertOnly: "这页只做换格式：保持原尺寸，不缩放、不加水印",
  tipAlpha: "PNG / WebP 支持透明；转 JPEG / BMP 时透明区域会填充所选底色（默认白）",
  tipExif: "手机照片的 EXIF 方向会自动修正，导出的图不会躺倒",
  tipGif: "GIF 只取首帧（Canvas 无法保留动画），需要完整动图转换请用 FFConverter",
  tipLocal: "全部在本机完成，图片不上传任何服务器",
  errHostUnavailable: "宿主桥接不可用，无法选择文件",
  errPick: "选择文件失败：{msg}",
  errRead: "读取失败：{path}（{msg}）",
  errReadBlob: "读取图片数据失败",
  errExport: "导出失败：{msg}",
  warnNoImages: "没有可处理的图片文件",
  warnHostUnavailable: "宿主桥接不可用",
  progressItemFailed: "{name} 失败",
  converted: "已转换 {count} 张",
  reconverted: "已按新参数重新转换",
  exported: "已导出 {count} 张到 {path}",
  pickFolderTitle: "选择输出目录",
  /** 压缩率描述：正数 = 变小了多少百分比 */
  savingLess: "省 {ratio}%",
  savingMore: "增 {ratio}%",
  /** 各目标格式的说明 */
  hints: {
    png: "无损、支持透明，体积最大",
    jpeg: "有损、不支持透明，照片首选",
    webp: "同体积更清晰，现代浏览器全支持",
  },
  /** 文件对话框 filter（拆开存，页面用 `|` 拼接） */
  filterImagesDesc: "图片 (*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif;*.avif)",
  filterImagesPattern: "*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif;*.avif",
  filterAllDesc: "所有文件 (*.*)",
  filterAllPattern: "*.*",
} as const

const en: PageMessages<typeof zh> = {
  targetFormat: "Target format",
  quality: "Quality",
  alphaBackground: "Background for transparency",
  pickImages: "Choose images",
  reconvert: "Re-convert with current settings",
  exportAll: "Export all",
  clear: "Clear",
  alphaWarn: "The target format has no alpha channel — transparent areas will be filled with the selected background",
  processing: "Processing {progress}",
  sameSizeNote: "Conversion keeps the original size: no scaling, no watermark — use the Image Compress page if you need smaller files",
  bridgeUnavailable: "The host bridge is unavailable: dropping images in still works, but you cannot pick files from disk or export to a folder",
  headerSummary: "{total} items in total · {ok} succeeded · {failed} failed",
  headerTotal: "· {original} → {output} in total ({saving})",
  hideSameFormat: "Hide items whose format did not change",
  colPreview: "Preview",
  colFileName: "File name",
  colSize: "Size",
  colFormat: "Format",
  colVolume: "Volume",
  colActions: "Actions",
  scaled: "Scaled",
  unknownFormat: "Unknown",
  download: "Download",
  remove: "Remove",
  usageTitle: "Usage",
  usageIntro: "Drop images onto this page, or click “Choose images” to pick a batch from disk.",
  usageSeparator: ": ",
  tipConvertOnly: "This page only changes the format: the original size is kept, nothing is scaled and no watermark is added",
  tipAlpha: "PNG / WebP support transparency; when converting to JPEG / BMP, transparent areas are filled with the selected background (white by default)",
  tipExif: "The EXIF orientation of phone photos is corrected automatically, so exported images are not lying sideways",
  tipGif: "Only the first frame of a GIF is taken (Canvas cannot keep animations) — use FFConverter for full animated conversions",
  tipLocal: "Everything runs on your machine — no image is uploaded to any server",
  errHostUnavailable: "The host bridge is unavailable, so files cannot be picked",
  errPick: "Failed to pick files: {msg}",
  errRead: "Failed to read: {path} ({msg})",
  errReadBlob: "Failed to read the image data",
  errExport: "Export failed: {msg}",
  warnNoImages: "No processable image files",
  warnHostUnavailable: "The host bridge is unavailable",
  progressItemFailed: "{name} failed",
  converted: "{count} image(s) converted",
  reconverted: "Re-converted with the new settings",
  exported: "{count} image(s) exported to {path}",
  pickFolderTitle: "Choose the output folder",
  savingLess: "{ratio}% smaller",
  savingMore: "{ratio}% larger",
  hints: {
    png: "Lossless, supports transparency, largest file size",
    jpeg: "Lossy, no transparency, the usual choice for photos",
    webp: "Sharper at the same size, supported by all modern browsers",
  },
  filterImagesDesc: "Images (*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif;*.avif)",
  filterImagesPattern: "*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif;*.avif",
  filterAllDesc: "All files (*.*)",
  filterAllPattern: "*.*",
}

export default { zh, en }
