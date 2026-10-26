/**
 * 图片压缩 / 转换（纯前端 Canvas）
 * ----------------------------------------------------------------------------
 * 全部在本机完成，不上传 —— 这点比功能本身重要：很多在线压缩站会留图。
 *
 * ## 三个容易做错的地方
 *
 * 1. **画布尺寸与 DPR**：Canvas 的 `width/height` 是像素，CSS 是显示尺寸。
 *    缩放必须按**目标像素**算，不能用 CSS 尺寸，否则导出图会糊。
 * 2. **EXIF 方向**：手机拍的 JPEG 带 `Orientation`，直接 `drawImage` 会躺倒。
 *    现代浏览器用 `createImageBitmap(file, { imageOrientation: 'from-image' })`
 *    一次性修正，比手写 EXIF 解析可靠得多（这里优先用它，不支持时退化为 `<img>`）。
 * 3. **透明通道**：转 JPEG 会把 alpha 压成黑底。这里提供"指定底色"选项，
 *    默认白底 —— 比直接给用户一张黑底图友好。
 */

/** 支持的输出格式 */
export type OutputFormat = 'jpeg' | 'png' | 'webp' | 'original'

/**
 * 输出格式的**词条 key**（不是文案本身）。
 *
 * 🔴 这里只放 key，界面文案由 `ImageCompressView` 用 `t()` 解析 ——
 *    utils 不是组件，拿不到响应式的 `useI18n()`。
 *    （与同页 `WATERMARK_POSITIONS` 的做法一致）
 */
export const FORMAT_LABEL_KEYS: Record<OutputFormat, string> = {
  original: 'pages.imageCompress.fmtOriginal',
  jpeg: 'pages.imageCompress.fmtJpeg',
  png: 'pages.imageCompress.fmtPng',
  webp: 'pages.imageCompress.fmtWebp',
}

/** 处理选项 */
export interface ImageOptions {
  /** 输出格式 */
  format: OutputFormat
  /** 质量 0.1–1（JPEG/WebP 有效） */
  quality: number
  /** 最大宽度（0 = 不限制），按比例缩放 */
  maxWidth: number
  /** 最大高度（0 = 不限制） */
  maxHeight: number
  /** 输出是否加底色（转 JPEG 时用），形如 `#ffffff` */
  background: string
  /** 是否给透明区域加底色（仅在有 alpha 时生效） */
  flattenAlpha: boolean
  /** 水印文字（空 = 不加） */
  watermark: string
  /** 水印位置 */
  watermarkPosition: 'bottom-right' | 'bottom-left' | 'top-right' | 'top-left' | 'center' | 'tile'
  /** 水印不透明度 0–1 */
  watermarkOpacity: number
  /** 水印字号（相对图片短边的百分比，1–20） */
  watermarkScale: number
}

export const DEFAULT_OPTIONS: ImageOptions = {
  format: 'webp',
  quality: 0.82,
  maxWidth: 1920,
  maxHeight: 0,
  background: '#ffffff',
  flattenAlpha: true,
  watermark: '',
  watermarkPosition: 'bottom-right',
  watermarkOpacity: 0.35,
  watermarkScale: 5,
}

/** 单个文件的处理结果 */
export interface ProcessedImage {
  /** 原始文件 */
  file: File
  /** 原图尺寸 */
  originalWidth: number
  originalHeight: number
  /** 输出尺寸 */
  width: number
  height: number
  /** 原大小（字节） */
  originalSize: number
  /** 输出大小 */
  outputSize: number
  /** 输出 MIME */
  mimeType: string
  /** 输出扩展名 */
  extension: string
  /** 预览用 objectURL */
  url: string
  /** 压缩后 Blob */
  blob: Blob
  /** 失败原因（成功时为空） */
  error: string
}

/** 计算目标尺寸（保持宽高比，只缩不放） */
export function computeTargetSize(
  width: number,
  height: number,
  maxWidth: number,
  maxHeight: number,
): { width: number; height: number; scaled: boolean } {
  const limitW = maxWidth > 0 ? maxWidth : Number.POSITIVE_INFINITY
  const limitH = maxHeight > 0 ? maxHeight : Number.POSITIVE_INFINITY
  const scale = Math.min(1, limitW / width, limitH / height)
  if (scale >= 1) {
    return { width, height, scaled: false }
  }
  return { width: Math.max(1, Math.round(width * scale)), height: Math.max(1, Math.round(height * scale)), scaled: true }
}

/** 由 MIME 推断扩展名 */
export function extensionOf(mime: string): string {
  const map: Record<string, string> = {
    'image/jpeg': 'jpg',
    'image/png': 'png',
    'image/webp': 'webp',
    'image/gif': 'gif',
    'image/bmp': 'bmp',
    'image/svg+xml': 'svg',
    'image/avif': 'avif',
  }
  return map[mime] ?? 'bin'
}

/** 决定输出 MIME */
function resolveMime(format: OutputFormat, original: string): string {
  if (format === 'original') {
    // GIF 转 canvas 会丢动画，退化成 PNG 更安全
    return original === 'image/gif' ? 'image/png' : original || 'image/png'
  }
  return `image/${format}`
}

/** 把文件读成可绘制对象（优先 createImageBitmap，自带 EXIF 方向修正） */
async function loadDrawable(file: File): Promise<{
  source: ImageBitmap | HTMLImageElement
  width: number
  height: number
  dispose: () => void
}> {
  if (typeof createImageBitmap === 'function') {
    try {
      const bitmap = await createImageBitmap(file, { imageOrientation: 'from-image' })
      return { source: bitmap, width: bitmap.width, height: bitmap.height, dispose: () => bitmap.close() }
    } catch {
      // 某些浏览器/config 不支持该选项，落到 <img>
    }
  }
  const url = URL.createObjectURL(file)
  try {
    const image = await new Promise<HTMLImageElement>((resolve, reject) => {
      const element = new Image()
      element.onload = () => resolve(element)
      element.onerror = () => reject(new Error('图片解码失败（格式不受支持或文件损坏）'))
      element.src = url
    })
    return {
      source: image,
      width: image.naturalWidth,
      height: image.naturalHeight,
      dispose: () => URL.revokeObjectURL(url),
    }
  } catch (cause) {
    URL.revokeObjectURL(url)
    throw cause
  }
}

/** 画水印 */
function drawWatermark(
  ctx: CanvasRenderingContext2D,
  canvasWidth: number,
  canvasHeight: number,
  options: ImageOptions,
): void {
  if (!options.watermark.trim()) {
    return
  }
  const fontSize = Math.max(10, Math.round((Math.min(canvasWidth, canvasHeight) * options.watermarkScale) / 100))
  ctx.save()
  ctx.globalAlpha = Math.min(1, Math.max(0.02, options.watermarkOpacity))
  ctx.font = `600 ${fontSize}px system-ui, -apple-system, "Segoe UI", sans-serif`
  ctx.fillStyle = 'rgba(255, 255, 255, 0.92)'
  ctx.strokeStyle = 'rgba(0, 0, 0, 0.35)'
  ctx.lineWidth = Math.max(1, fontSize / 14)
  ctx.textBaseline = 'middle'
  const text = options.watermark

  const metrics = ctx.measureText(text)
  const padding = Math.round(fontSize * 0.9)

  if (options.watermarkPosition === 'tile') {
    // 平铺：旋转 30°，斜向铺满
    ctx.translate(canvasWidth / 2, canvasHeight / 2)
    ctx.rotate((-30 * Math.PI) / 180)
    const stepX = metrics.width + fontSize * 4
    const stepY = fontSize * 6
    const span = Math.max(canvasWidth, canvasHeight)
    for (let y = -span; y < span; y += stepY) {
      for (let x = -span; x < span; x += stepX) {
        ctx.strokeText(text, x, y)
        ctx.fillText(text, x, y)
      }
    }
    ctx.restore()
    return
  }

  let x = padding
  let y = canvasHeight - padding
  if (options.watermarkPosition.includes('right')) {
    x = canvasWidth - metrics.width - padding
  }
  if (options.watermarkPosition.includes('top')) {
    y = padding
  }
  if (options.watermarkPosition === 'center') {
    x = (canvasWidth - metrics.width) / 2
    y = canvasHeight / 2
  }
  ctx.strokeText(text, x, y)
  ctx.fillText(text, x, y)
  ctx.restore()
}

/**
 * 处理单张图片。
 *
 * @param file    原始文件
 * @param options 选项
 */
export async function processImage(file: File, options: ImageOptions): Promise<ProcessedImage> {
  const base: ProcessedImage = {
    file,
    originalWidth: 0,
    originalHeight: 0,
    width: 0,
    height: 0,
    originalSize: file.size,
    outputSize: 0,
    mimeType: '',
    extension: '',
    url: '',
    blob: new Blob(),
    error: '',
  }

  try {
    if (!file.type.startsWith('image/')) {
      return { ...base, error: '不是图片文件' }
    }
    const drawable = await loadDrawable(file)
    try {
      const target = computeTargetSize(drawable.width, drawable.height, options.maxWidth, options.maxHeight)
      const mime = resolveMime(options.format, file.type)

      const canvas = document.createElement('canvas')
      canvas.width = target.width
      canvas.height = target.height
      const ctx = canvas.getContext('2d')
      if (!ctx) {
        return { ...base, error: '无法创建画布上下文' }
      }

      // 转 JPEG 或显式要求时先铺底色（透明区域会变黑，必须处理）
      const needsBackground = mime === 'image/jpeg' || options.flattenAlpha
      if (needsBackground) {
        ctx.fillStyle = options.background || '#ffffff'
        ctx.fillRect(0, 0, canvas.width, canvas.height)
      }

      // 大比例缩小时开高质量插值，否则细小文字会糊
      ctx.imageSmoothingEnabled = true
      ctx.imageSmoothingQuality = 'high'
      ctx.drawImage(drawable.source, 0, 0, target.width, target.height)

      drawWatermark(ctx, target.width, target.height, options)

      const blob = await new Promise<Blob | null>((resolve) => {
        canvas.toBlob(resolve, mime, mime === 'image/png' ? undefined : options.quality)
      })
      if (!blob) {
        return { ...base, error: '导出失败（浏览器拒绝了该格式）' }
      }

      return {
        ...base,
        originalWidth: drawable.width,
        originalHeight: drawable.height,
        width: target.width,
        height: target.height,
        outputSize: blob.size,
        mimeType: mime,
        extension: extensionOf(mime),
        url: URL.createObjectURL(blob),
        blob,
      }
    } finally {
      drawable.dispose()
    }
  } catch (cause) {
    return { ...base, error: cause instanceof Error ? cause.message : String(cause) }
  }
}

/** 批量处理（串行，避免几十张大图同时占用内存把标签页拖死） */
export async function processBatch(
  files: File[],
  options: ImageOptions,
  onProgress?: (done: number, total: number, item: ProcessedImage) => void,
): Promise<ProcessedImage[]> {
  const results: ProcessedImage[] = []
  for (let index = 0; index < files.length; index++) {
    const item = await processImage(files[index], options)
    results.push(item)
    onProgress?.(index + 1, files.length, item)
  }
  return results
}

/** 输出文件名：原名 + 后缀（避免与源文件同名互相覆盖） */
export function outputName(fileName: string, extension: string): string {
  const dot = fileName.lastIndexOf('.')
  const stem = dot > 0 ? fileName.slice(0, dot) : fileName
  return `${stem}.${extension}`
}

/** 字节 → 人类可读 */
export function formatBytes(bytes: number): string {
  if (!bytes || bytes < 0) {
    return '0 B'
  }
  const units = ['B', 'KB', 'MB', 'GB']
  let value = bytes
  let index = 0
  while (value >= 1024 && index < units.length - 1) {
    value /= 1024
    index++
  }
  return `${index === 0 ? value : value.toFixed(1)} ${units[index]}`
}

/** 压缩率描述（正数 = 变小了多少百分比） */
export function savingText(original: number, output: number): string {
  if (original <= 0) {
    return '—'
  }
  const ratio = (1 - output / original) * 100
  if (ratio >= 0) {
    return `省 ${ratio.toFixed(0)}%`
  }
  return `增 ${Math.abs(ratio).toFixed(0)}%`
}
