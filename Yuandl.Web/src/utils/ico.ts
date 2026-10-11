/**
 * ICO 容器构建 —— **纯逻辑**，不碰文件系统、不碰 canvas。
 * ----------------------------------------------------------------------------
 * 逐字节复刻旧 `Yuandl.Extensions/IconManager.cs` 的两件事：
 *   ① `ICON_HEAD_TEMPLATE`（`IconManager.cs:509-513`）—— 22 字节头（含 1 个目录项）
 *   ② `ConvertImageToIcon` 往头里回填宽高与 PNG 长度的写法（`IconManager.cs:541-552`）
 *
 * 🔴 **偏移字段照留 0**：ICP 规范要求目录项的"图像数据偏移"= 6 + 16×count = 22，
 *    但旧版模板里那 4 个字节是 `00 00 00 00` 且**从未回填**。基准（`tools/oracle-ico`，
 *    直接编译旧 `IconManager.cs`）证实 128x128 的头是 `...af9e0000 00000000`。
 *    本轮**照留** —— 单图标 ICO 的偏移字段被 Windows 图标加载器忽略；改成 22 会让
 *    **每一个**输出文件的字节都与旧版不同，违背"行为一致"红线。见 README §6.51 差异登记。
 *
 * 缩放与 PNG 编码不在本模块（那需要 canvas），见 `rasterizeToPng` 的说明。
 */

/**
 * 旧版 ICO 文件头模板（22 字节 = 6 字节 ICONDIR + 16 字节 ICONDIRENTRY）。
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
  0x00, 0x00, 0x00, 0x00, // 18-21  图像数据偏移（旧版恒为 0，照留）
])

/** 旧版尺寸下拉的 7 档（`IcoConverterPageViewModel.cs:44-54`，Text = `16x16` … `256x256`）。 */
export const ICO_SIZES = [16, 24, 32, 48, 64, 128, 256] as const

/** 尺寸上限。 */
export const ICO_MAX_SIZE = 256

/** 拖拽/选择时允许的图片扩展名（旧版两处入口的集合一致）。 */
export const ICO_SOURCE_EXTENSIONS = ['.png', '.jpg', '.jpeg', '.bmp'] as const

/** 选择图片对话框的过滤器（旧版 `IcoConverterPageViewModel.cs:67` 原文）。 */
export const ICO_OPEN_FILTER = 'Image Files|*.png;*.jpg;*.jpeg;*.bmp|All Files|*.*'

/** 另存为对话框的过滤器（旧版 `IcoConverterPageViewModel.cs:130` 原文）。 */
export const ICO_SAVE_FILTER = 'Icon Files|*.ico|All Files|*.*'

/**
 * 构建 22 字节 ICO 头。
 *
 * @param size      边长（本工具只出正方形，与旧版一致）
 * @param pngLength 内嵌 PNG 的字节长度
 *
 * 🔴 256 的处理与旧版**不同**（有意修正）：旧版 `ConvertImageToIcon` 直接
 * `if (iconSize.Width > 255 || iconSize.Height > 255) return false;` 把 256 拒掉，
 * 而 VM 又不检查返回值、照样弹"转换成功"→ 用户选了 256 会看到"成功"但磁盘上没有文件。
 * 新实现允许 256，并按规范把目录项宽高记为 **0**（单字节字段里 256 表示为 0）。
 */
export function buildIcoHeader(size: number, pngLength: number): Uint8Array {
  if (!Number.isInteger(size) || size <= 0 || size > ICO_MAX_SIZE) {
    throw new RangeError(`ICO 尺寸必须是 1~${ICO_MAX_SIZE} 的整数，收到 ${size}`)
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

/** 把 PNG 字节包成完整 ICO（22 字节头 + PNG 原始字节，与旧版拼接顺序一致）。 */
export function encodeIco(pngBytes: Uint8Array, size: number): Uint8Array {
  const header = buildIcoHeader(size, pngBytes.length)
  const result = new Uint8Array(header.length + pngBytes.length)
  result.set(header, 0)
  result.set(pngBytes, header.length)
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

/** 取小写扩展名（含点）。 */
export function extensionOf(path: string): string {
  const dot = path.lastIndexOf('.')
  const separator = Math.max(path.lastIndexOf('/'), path.lastIndexOf('\\'))
  return dot > separator ? path.slice(dot).toLowerCase() : ''
}

/** 路径是否是可接受的源图（旧版拖拽校验的等价实现）。 */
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
 * **这里必须用 canvas，不能用 `createImageBitmap` 之外的任何"近似"手段**：
 * 旧版走 GDI+（`new Bitmap(image, size)`）直接拉伸、不保持宽高比；前端对应的是
 * `ctx.drawImage(image, 0, 0, size, size)`。两者**像素结果必然不同**（缩放核不同），
 * 所以 ICO 头之外的字节不做逐字节比对 —— 见 README §6.51 的判据说明。
 *
 * 解码走 `<img>` + object URL 而不是 `createImageBitmap(blob)`：后者对 BMP 的支持
 * 依浏览器实现而定，`<img>` 的解码路径与旧版 `BitmapImage` 覆盖面一致。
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
      throw new Error('无法创建 2D 画布上下文')
    }

    context.imageSmoothingEnabled = true
    context.imageSmoothingQuality = 'high'
    context.drawImage(image, 0, 0, size, size)

    const blob = await new Promise<Blob | null>((resolve) => {
      canvas.toBlob(resolve, 'image/png')
    })
    if (!blob) {
      throw new Error('PNG 编码失败')
    }

    return new Uint8Array(await blob.arrayBuffer())
  } finally {
    URL.revokeObjectURL(url)
  }
}
