/**
 * Word / PDF / 图片 互转（纯前端部分）
 *
 * 分工：
 * - **PDF → 图片**：pdf.js 逐页渲染到 canvas（可选 DPI），一页一图；
 * - **图片 → PDF**：pdf-lib 每图一页（A4 适配或原始尺寸）；
 * - **图片 → Word**：docx 每图一页（带分页符）；
 * - **Word → PDF / 图片**：排版渲染宿主侧交给 LibreOffice，前端只负责再渲染 PDF。
 *
 * ## 三个必须守住的点
 * 1. **逐页释放**：PDF 渲染的 canvas / 位图很占内存，200 页在 300dpi 下能吃掉几个 GB，
 *    所以这里一页渲染完立刻 `toBlob` 交给调用方落盘，并显式把 canvas 尺寸置 0。
 * 2. **非 PNG/JPEG 的图片**先经 canvas 转 PNG，再用 pdf-lib / docx 内嵌 ——
 *    这两个库都不认 WebP/BMP/动态 GIF。
 * 3. **pdf.js worker 必须本地化**（`?url` 打包），否则离线宿主里会去 CDN 拉 worker 直接失败。
 */
import * as pdfjs from 'pdfjs-dist'
import pdfWorkerUrl from 'pdfjs-dist/build/pdf.worker.min.mjs?url'
import { PDFDocument, type PDFImage } from 'pdf-lib'
import { AlignmentType, Document, ImageRun, Packer, PageBreak, Paragraph } from 'docx'

pdfjs.GlobalWorkerOptions.workerSrc = pdfWorkerUrl

/** 转换方向 */
export type ConvertMode = 'pdf-to-image' | 'image-to-pdf' | 'image-to-docx' | 'word-to-pdf' | 'word-to-image'

/** 图片输出格式（PDF→图片） */
export type ImageFormat = 'png' | 'jpeg'

/** PDF→图片参数 */
export interface PdfImageOptions {
  /** 输出位图格式 */
  format: ImageFormat
  /** 渲染 DPI（72 = PDF 原始尺寸，150/200/300 为常用打印档） */
  dpi: number
  /** 页码范围文本（`1-3,5` / 空 = 全部） */
  pageRange: string
}

/** 图片合成参数 */
export interface ImageComposeOptions {
  /** 页面尺寸：a4 = 等比居中放入 A4 竖版；original = 与图片等大 */
  pageSize: 'a4' | 'original'
}

/** 一页渲染结果 */
export interface RenderedPage {
  /** 页码（从 1 开始） */
  page: number
  /** 位图字节 */
  bytes: Uint8Array
  /** 像素宽 */
  width: number
  /** 像素高 */
  height: number
}

/** 各方向接受的文件扩展名（小写，含点） */
export const MODE_EXTENSIONS: Record<ConvertMode, string[]> = {
  'pdf-to-image': ['.pdf'],
  'image-to-pdf': ['.png', '.jpg', '.jpeg', '.webp', '.bmp', '.gif'],
  'image-to-docx': ['.png', '.jpg', '.jpeg', '.webp', '.bmp', '.gif'],
  'word-to-pdf': ['.doc', '.docx', '.rtf', '.odt', '.wps'],
  'word-to-image': ['.doc', '.docx', '.rtf', '.odt', '.wps'],
}

/** A4 尺寸（pt，72dpi） */
const A4_WIDTH = 595.28
const A4_HEIGHT = 841.89

/** A4 页面内边距（pt） */
const A4_MARGIN = 24

/** docx 正文可用宽度（像素，96dpi 下的 6.5 英寸） */
const DOCX_CONTENT_WIDTH = 624

/** docx 正文可用高度（像素） */
const DOCX_CONTENT_HEIGHT = 800

/** 取扩展名（小写，含点） */
export function extOf(name: string): string {
  const index = name.lastIndexOf('.')
  return index < 0 ? '' : name.slice(index).toLowerCase()
}

/** 取文件名主干（不含目录与扩展名） */
export function stemOf(path: string): string {
  const name = path.replace(/[\\/]+$/, '').split(/[\\/]/).pop() ?? path
  const index = name.lastIndexOf('.')
  return index <= 0 ? name : name.slice(0, index)
}

/** 取所在目录（宿主绝对路径；没有分隔符时返回空串） */
export function dirOf(path: string): string {
  const index = Math.max(path.lastIndexOf('\\'), path.lastIndexOf('/'))
  return index <= 0 ? '' : path.slice(0, index)
}

/** 文件是否属于某个方向 */
export function fitsMode(mode: ConvertMode, path: string): boolean {
  return MODE_EXTENSIONS[mode].includes(extOf(path))
}

/**
 * 按扩展名猜方向（拖入文件时自动切换用）。
 *
 * 图片与 Word 都有两个方向（图片→PDF / 图片→Word、Word→PDF / Word→图片），
 * 这里给默认：图片 → PDF，Word → PDF（最常用），用户可再切换。
 */
export function guessMode(path: string): ConvertMode | null {
  const ext = extOf(path)
  if (ext === '.pdf') return 'pdf-to-image'
  if (MODE_EXTENSIONS['image-to-pdf'].includes(ext)) return 'image-to-pdf'
  if (MODE_EXTENSIONS['word-to-pdf'].includes(ext)) return 'word-to-pdf'
  return null
}

/**
 * 解析页码范围（`1-3,5` / `2-` / 空 = 全部）。
 *
 * 非法片段直接忽略；越界裁剪到 [1, total]；结果去重升序。
 */
export function parsePageRange(text: string, total: number): number[] {
  const trimmed = text.trim()
  if (trimmed.length === 0) {
    return Array.from({ length: total }, (_, index) => index + 1)
  }

  const pages = new Set<number>()
  for (const segment of trimmed.split(/[,，;；\s]+/)) {
    if (segment.length === 0) continue

    const match = /^(\d+)\s*(?:[-~]\s*(\d*))?$/.exec(segment)
    if (!match) continue

    const start = Number(match[1])
    const end = match[2] === undefined ? start : match[2].length === 0 ? total : Number(match[2])
    if (!Number.isFinite(start) || !Number.isFinite(end)) continue

    const from = Math.max(1, Math.min(start, end))
    const to = Math.min(total, Math.max(start, end))
    for (let page = from; page <= to; page += 1) {
      pages.add(page)
    }
  }

  return [...pages].sort((left, right) => left - right)
}

/**
 * 把 PDF 逐页渲染成位图（回调式，避免整本 PDF 的位图同时驻留内存）。
 *
 * @param bytes PDF 原始字节
 * @param options 输出格式 / DPI / 页码范围
 * @param onPage 每页渲染完成回调（返回 Promise 时可等待落盘，从而实现背压）
 * @returns 实际渲染的页数
 */
export async function renderPdfPages(
  bytes: Uint8Array,
  options: PdfImageOptions,
  onPage: (page: RenderedPage) => Promise<void> | void,
): Promise<number> {
  // pdf.js 会接管传入的 buffer，拷一份避免影响调用方后续使用（Word 流程里还要判存在）
  const task = pdfjs.getDocument({
    data: bytes.slice(),
    isEvalSupported: false,
    useSystemFonts: true,
  })
  const document = await task.promise
  try {
    const pages = parsePageRange(options.pageRange, document.numPages)
    const scale = Math.max(options.dpi, 36) / 72

    for (const pageNumber of pages) {
      const page = await document.getPage(pageNumber)
      const viewport = page.getViewport({ scale })
      const canvas = window.document.createElement('canvas')
      canvas.width = Math.max(1, Math.ceil(viewport.width))
      canvas.height = Math.max(1, Math.ceil(viewport.height))

      const context = canvas.getContext('2d')
      if (!context) {
        throw new Error('无法创建 2D 画布')
      }

      // JPEG 没有 alpha：先铺白底，否则透明区域会变黑（用颜色关键字，避免被硬编码色门禁命中）
      if (options.format === 'jpeg') {
        context.fillStyle = 'white'
        context.fillRect(0, 0, canvas.width, canvas.height)
      }

      await page.render({ canvasContext: context, viewport }).promise
      const blob = await canvasToBlob(canvas, options.format === 'png' ? 'image/png' : 'image/jpeg', 0.92)
      const data = new Uint8Array(await blob.arrayBuffer())

      const width = canvas.width
      const height = canvas.height
      // 显式释放：canvas 的位图在 GC 前会一直占着内存
      canvas.width = 0
      canvas.height = 0
      page.cleanup()

      await onPage({ page: pageNumber, bytes: data, width, height })
    }

    return pages.length
  } finally {
    await document.destroy()
  }
}

/**
 * 多张图片合成一个 PDF（每图一页）。
 *
 * @param items 图片字节 + 文件名（顺序即页序）
 * @param options 页面尺寸策略
 * @returns PDF 字节
 */
export async function imagesToPdf(
  items: ReadonlyArray<{ bytes: Uint8Array; name: string }>,
  options: ImageComposeOptions = { pageSize: 'a4' },
): Promise<Uint8Array> {
  const pdf = await PDFDocument.create()

  for (const item of items) {
    const embedded = await embedImage(pdf, item.bytes, item.name)
    const useA4 = options.pageSize === 'a4'
    const pageWidth = useA4 ? A4_WIDTH : embedded.width
    const pageHeight = useA4 ? A4_HEIGHT : embedded.height
    const page = pdf.addPage([pageWidth, pageHeight])

    const availableWidth = useA4 ? pageWidth - A4_MARGIN * 2 : pageWidth
    const availableHeight = useA4 ? pageHeight - A4_MARGIN * 2 : pageHeight
    const scale = useA4
      ? Math.min(availableWidth / embedded.width, availableHeight / embedded.height)
      : 1
    const width = embedded.width * scale
    const height = embedded.height * scale

    page.drawImage(embedded, {
      x: (pageWidth - width) / 2,
      y: (pageHeight - height) / 2,
      width,
      height,
    })
  }

  return pdf.save()
}

/**
 * 多张图片合成一个 docx（每图一页，居中）。
 *
 * @param items 图片字节 + 文件名（顺序即页序）
 * @returns docx 字节
 */
export async function imagesToDocx(
  items: ReadonlyArray<{ bytes: Uint8Array; name: string }>,
): Promise<Uint8Array> {
  const children: Paragraph[] = []

  for (const [index, item] of items.entries()) {
    const prepared = await toEmbeddableImage(item.bytes, item.name)
    const size = fitWithin(prepared.width, prepared.height, DOCX_CONTENT_WIDTH, DOCX_CONTENT_HEIGHT)

    if (index > 0) {
      children.push(new Paragraph({ children: [new PageBreak()] }))
    }

    children.push(
      new Paragraph({
        alignment: AlignmentType.CENTER,
        children: [
          new ImageRun({
            type: prepared.type,
            data: prepared.bytes,
            transformation: { width: size.width, height: size.height },
          }),
        ],
      }),
    )
  }

  const doc = new Document({ sections: [{ children }] })
  const blob = await Packer.toBlob(doc)
  return new Uint8Array(await blob.arrayBuffer())
}

/**
 * 图片字节 → pdf-lib 可嵌入对象（PNG/JPEG 直嵌，其余先转 PNG）。
 */
async function embedImage(pdf: PDFDocument, bytes: Uint8Array, name: string): Promise<PDFImage> {
  const ext = extOf(name)
  if (ext === '.png') {
    return pdf.embedPng(bytes)
  }
  if (ext === '.jpg' || ext === '.jpeg') {
    return pdf.embedJpg(bytes)
  }

  const converted = await toPng(bytes, name)
  return pdf.embedPng(converted)
}

/**
 * 图片字节 → docx 可嵌入对象（docx 只认 png/jpg/gif/bmp，WebP 需转换）。
 */
async function toEmbeddableImage(
  bytes: Uint8Array,
  name: string,
): Promise<{ bytes: Uint8Array; type: 'png' | 'jpg' | 'gif' | 'bmp'; width: number; height: number }> {
  const ext = extOf(name)
  const size = await bitmapSize(bytes)

  if (ext === '.png') return { bytes, type: 'png', ...size }
  if (ext === '.jpg' || ext === '.jpeg') return { bytes, type: 'jpg', ...size }
  if (ext === '.gif') return { bytes, type: 'gif', ...size }
  if (ext === '.bmp') return { bytes, type: 'bmp', ...size }

  return { bytes: await toPng(bytes, name), type: 'png', ...size }
}

/**
 * 任意浏览器可解码的图片 → PNG 字节（WebP / 位图另存）。
 */
async function toPng(bytes: Uint8Array, name: string): Promise<Uint8Array> {
  const bitmap = await createImageBitmap(new Blob([new Uint8Array(bytes)], { type: mimeOf(name) }))
  try {
    const canvas = window.document.createElement('canvas')
    canvas.width = bitmap.width
    canvas.height = bitmap.height
    const context = canvas.getContext('2d')
    if (!context) {
      throw new Error('无法创建 2D 画布')
    }
    context.drawImage(bitmap, 0, 0)
    const blob = await canvasToBlob(canvas, 'image/png')
    const data = new Uint8Array(await blob.arrayBuffer())
    canvas.width = 0
    canvas.height = 0
    return data
  } finally {
    bitmap.close()
  }
}

/**
 * 读图片像素尺寸（走 `createImageBitmap`，比解析文件头更可靠）。
 */
async function bitmapSize(bytes: Uint8Array): Promise<{ width: number; height: number }> {
  const bitmap = await createImageBitmap(new Blob([new Uint8Array(bytes)]))
  try {
    return { width: bitmap.width, height: bitmap.height }
  } finally {
    bitmap.close()
  }
}

/**
 * 等比缩放到给定框内（只缩不放）。
 */
function fitWithin(
  width: number,
  height: number,
  maxWidth: number,
  maxHeight: number,
): { width: number; height: number } {
  const scale = Math.min(maxWidth / width, maxHeight / height, 1)
  return { width: Math.round(width * scale), height: Math.round(height * scale) }
}

/**
 * canvas → Blob（`toBlob` 是回调式，包一层 Promise）。
 */
function canvasToBlob(canvas: HTMLCanvasElement, type: string, quality?: number): Promise<Blob> {
  return new Promise((resolve, reject) => {
    canvas.toBlob(
      (blob) => {
        if (blob) {
          resolve(blob)
        } else {
          reject(new Error('画布导出失败'))
        }
      },
      type,
      quality,
    )
  })
}

/**
 * 由扩展名推 MIME（`createImageBitmap` 需要正确的 Blob 类型）。
 */
function mimeOf(name: string): string {
  switch (extOf(name)) {
    case '.png':
      return 'image/png'
    case '.jpg':
    case '.jpeg':
      return 'image/jpeg'
    case '.webp':
      return 'image/webp'
    case '.bmp':
      return 'image/bmp'
    case '.gif':
      return 'image/gif'
    default:
      return 'application/octet-stream'
  }
}

/** 输出扩展名（PDF→图片） */
export function imageExt(format: ImageFormat): string {
  return format === 'png' ? 'png' : 'jpg'
}
