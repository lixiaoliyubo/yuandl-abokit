/**
 * ICO 容器构建 —— **纯逻辑**，不碰文件系统、不碰 canvas。
 * ----------------------------------------------------------------------------
 * 逐字节对齐桌面端图标转换的两件事：
 *   ① `ICON_HEAD_TEMPLATE` —— 22 字节头（含 1 个目录项）
 *   ② 往头里回填宽高与 PNG 长度的写法
 *
 * 🔴 **偏移字段照留 0**：ICP 规范要求目录项的"图像数据偏移"= 6 + 16×count = 22，
 *    但模板里那 4 个字节是 `00 00 00 00` 且**从未回填**（基准 `tools/oracle-ico` 证实）。
 *    单图标 ICO 的偏移字段被 Windows 图标加载器忽略，故照留 0 保持输出字节一致。
 *
 * 缩放与 PNG 编码不在本模块（那需要 canvas），见 `rasterizeToPng` 的说明。
 */

/**
 * ICO 文件头模板（22 字节 = 6 字节 ICONDIR + 16 字节 ICONDIRENTRY）。
 *
 * 字段逐一标注，方便对照规范核对（回填的两个字段用 🔴 标出）。
 */
const ICON_HEAD_TEMPLATE = new Uint8Array([
  0x00, 0x00, // 0-1    保留字
  0x01, 0x00, // 2-3    资源类型：1 = 图标
  0x01, 0x00, // 4-5    图像数量：1
  0x00, // 6    🔴 宽度（单字节，由尺寸回填）
  0x00, // 7    🔴 高度（单字节，由尺寸回填）
  0x00, // 8      颜色数：0 = 真彩
  0x00, // 9      保留
  0x01, 0x00, // 10-11  色彩平面数：1
  0x20, 0x00, // 12-13  位深度：32
  0x00, 0x00, 0x00, 0x00, // 14-17 🔴 图像数据大小（PNG 字节数，小端）
  0x00, 0x00, 0x00, 0x00, // 18-21  图像数据偏移（恒为 0，照留）
])

/** 尺寸下拉的 7 档（`16x16` … `256x256`）。 */
export const ICO_SIZES = [16, 24, 32, 48, 64, 128, 256] as const

/** 尺寸上限。 */
export const ICO_MAX_SIZE = 256

/** 拖拽/选择时允许的图片扩展名。 */
export const ICO_SOURCE_EXTENSIONS = ['.png', '.jpg', '.jpeg', '.bmp'] as const

/** 选择图片对话框的过滤器。 */
export const ICO_OPEN_FILTER = 'Image Files|*.png;*.jpg;*.jpeg;*.bmp|All Files|*.*'

/** 另存为对话框的过滤器。 */
export const ICO_SAVE_FILTER = 'Icon Files|*.ico|All Files|*.*'

/**
 * 构建 22 字节 ICO 头。
 *
 * @param size      边长（本工具只出正方形）
 * @param pngLength 内嵌 PNG 的字节长度
 *
 * 🔴 256 的处理（有意修正）：按规范把目录项宽高记为 **0**
 * （单字节字段里 256 表示为 0），避免 256 被静默拒绝。
 */
export function buildIcoHeader(size: number, pngLength: number): Uint8Array {
  if (!Number.isInteger(size) || size <= 0 || size > ICO_MAX_SIZE) {
    // 🔴 消息用**词条 key**：该错误会经视图直接显示给用户，视图按 `$t()` 翻译
    throw new RangeError('pages.icoConverter.errSizeInvalid')
  }

  const header = ICON_HEAD_TEMPLATE.slice()

  const dimension = size === ICO_MAX_SIZE ? 0 : size
  header[6] = dimension
  header[7] = dimension

  header[14] = pngLength & 0xff
  header[15] = (pngLength >>> 8) & 0xff
  header[16] = (pngLength >>> 16) & 0xff
  header[17] = (pngLength >>> 24) & 0xff

  return header
}

/**
 * 编码 ICO。
 *
 * 单图标专用（22 字节头）。要打包多个尺寸请用 {@link encodeIcoMulti}。
 */
export function encodeIco(pngBytes: Uint8Array, size: number): Uint8Array {
  const header = buildIcoHeader(size, pngBytes.length)
  const result = new Uint8Array(header.length + pngBytes.length)
  result.set(header, 0)
  result.set(pngBytes, header.length)
  return result
}

/**
 * 编码**多尺寸** ICO（favicon 常用：16 / 32 / 48 打进一个文件）。
 *
 * 与单图的区别不只是数量：
 * - 目录项是 `6 + 16 × count` 字节的头，每项 16 字节；
 * - 🔴 **图像数据偏移必须回填真实值**（`6 + 16×count + 前面所有 PNG 长度`）。
 *   单图标时 Windows 会忽略偏移（模板里留 0 也能用），多图标时浏览器按偏移找数据，
 *   留 0 会让除第一张以外的尺寸全部读成垃圾 —— 这是手写 ICO 最容易踩的坑。
 * - 256 仍按规范记为 0（单字节字段放不下 256）。
 *
 * @param entries 尺寸与对应的 PNG 字节（顺序即目录项顺序）
 */
export function encodeIcoMulti(
  entries: ReadonlyArray<{ size: number; png: Uint8Array }>,
): Uint8Array<ArrayBuffer> {
  if (entries.length === 0) {
    throw new RangeError('pages.favicon.errNoSizes')
  }
  for (const entry of entries) {
    if (!Number.isInteger(entry.size) || entry.size <= 0 || entry.size > ICO_MAX_SIZE) {
      throw new RangeError('pages.icoConverter.errSizeInvalid')
    }
    if (entry.png.length === 0) {
      throw new RangeError('pages.favicon.errEmptyPng')
    }
  }

  const headerLength = 6 + entries.length * 16
  const totalLength = entries.reduce((sum, entry) => sum + entry.png.length, headerLength)
  const result = new Uint8Array(totalLength)
  const view = new DataView(result.buffer)

  view.setUint16(0, 0, true) // 保留字
  view.setUint16(2, 1, true) // 类型：图标
  view.setUint16(4, entries.length, true)

  let offset = headerLength
  entries.forEach((entry, index) => {
    const base = 6 + index * 16
    const dimension = entry.size === ICO_MAX_SIZE ? 0 : entry.size
    view.setUint8(base, dimension)
    view.setUint8(base + 1, dimension)
    view.setUint8(base + 2, 0) // 颜色数：真彩
    view.setUint8(base + 3, 0) // 保留
    view.setUint16(base + 4, 1, true) // 色彩平面
    view.setUint16(base + 6, 32, true) // 位深度
    view.setUint32(base + 8, entry.png.length, true)
    view.setUint32(base + 12, offset, true)
    result.set(entry.png, offset)
    offset += entry.png.length
  })

  return result
}

/**
 * 二进制 → Base64。
 *
 * 与 `utils/apiClient/model.ts` 的 `utf8ToBase64` 不同：那个先把**文本**编码成 UTF-8，
 * 这个是对**已有字节**直接编码（ICO / 图片不能经过任何文本转换）。
 * 按块处理而不是 `String.fromCharCode(...bytes)` —— 后者在几万个参数时会爆调用栈。
 */
export function bytesToBase64(bytes: Uint8Array): string {
  const CHUNK = 8192
  let binary = ''
  for (let offset = 0; offset < bytes.length; offset += CHUNK) {
    const chunk = bytes.subarray(offset, offset + CHUNK)
    let piece = ''
    for (let i = 0; i < chunk.length; i += 1) {
      piece += String.fromCharCode(chunk[i]!)
    }
    binary += piece
  }
  return btoa(binary)
}

/**
 * Base64 → 二进制。
 *
 * 是 `bytesToBase64` 的逆运算，供"宿主读回源图字节 → 交给 canvas 解码"这条链使用。
 *
 * 返回类型显式写成 `Uint8Array<ArrayBuffer>`：TS 5.7 起 `Uint8Array` 带缓冲区泛型，
 * 而 `Blob` 的构造参数只接受 `ArrayBuffer` 背书的视图 —— 不加这个标注，
 * `new Blob([base64ToBytes(...)])` 会报 `ArrayBufferLike` 不可赋值给 `BlobPart`。
 */
export function base64ToBytes(base64: string): Uint8Array<ArrayBuffer> {
  const binary = atob(base64)
  const bytes = new Uint8Array(binary.length)
  for (let i = 0; i < binary.length; i += 1) {
    bytes[i] = binary.charCodeAt(i)
  }
  return bytes
}

/**
 * 换扩展名（等价 `Path.ChangeExtension`）。
 *
 * 关键点：小数点必须位于**最后一个路径分隔符之后**才算扩展名，
 * 否则 `C:\data.v2\icon` 会被切成 `C:\data.ico`。
 */
export function replaceExtension(path: string, extension: string): string {
  const dot = path.lastIndexOf('.')
  const separator = Math.max(path.lastIndexOf('/'), path.lastIndexOf('\\'))
  return dot > separator ? `${path.slice(0, dot)}${extension}` : `${path}${extension}`
}

/** 返回扩展名。 */
export function extensionOf(path: string): string {
  const dot = path.lastIndexOf('.')
  const separator = Math.max(path.lastIndexOf('/'), path.lastIndexOf('\\'))
  return dot > separator ? path.slice(dot).toLowerCase() : ''
}

/** 判断是否支持的图片路径。 */
export function isSupportedImagePath(path: string): boolean {
  return (ICO_SOURCE_EXTENSIONS as readonly string[]).includes(extensionOf(path))
}

/**
 * 从路径取文件名（无目录部分）。
 */
export function fileNameOf(path: string): string {
  const separator = Math.max(path.lastIndexOf('/'), path.lastIndexOf('\\'))
  return separator >= 0 ? path.slice(separator + 1) : path
}

/**
 * 缩放并编码为 PNG。
 *
 * **这里必须用 canvas**：缩放用 `ctx.drawImage(image, 0, 0, size, size)`
 * 直接拉伸、不保持宽高比。ICO 头之外的字节不做逐字节比对（缩放核不同结果必然不同）。
 *
 * 解码走 `<img>` + object URL 而不是 `createImageBitmap(blob)`：后者对 BMP 的支持
 * 依浏览器实现而定，`<img>` 的解码路径覆盖面一致。
 */
export async function rasterizeToPng(source: Blob, size: number): Promise<Uint8Array> {
  const url = URL.createObjectURL(source)
  try {
    const image = new Image()
    image.src = url
    await image.decode()

    const canvas = document.createElement('canvas')
    canvas.width = size
    canvas.height = size

    const context = canvas.getContext('2d')
    if (!context) {
      throw new Error('pages.icoConverter.errCanvasUnavailable')
    }

    context.imageSmoothingEnabled = true
    context.imageSmoothingQuality = 'high'
    context.drawImage(image, 0, 0, size, size)

    const blob = await new Promise<Blob | null>((resolve) => {
      canvas.toBlob(resolve, 'image/png')
    })
    if (!blob) {
      throw new Error('pages.icoConverter.errPngEncodeFailed')
    }

    return new Uint8Array(await blob.arrayBuffer())
  } finally {
    URL.revokeObjectURL(url)
  }
}
