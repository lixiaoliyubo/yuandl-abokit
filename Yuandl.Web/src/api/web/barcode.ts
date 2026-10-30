import { toCanvas as bwipToCanvas } from 'bwip-js/browser'
import { prepareZXingModule, readBarcodes } from 'zxing-wasm/reader'
import zxingWasmUrl from 'zxing-wasm/reader/zxing_reader.wasm?url'
import { HostCallError } from '@/api/bridge'
import { hostApi } from '@/api/host'
import { isHostAvailable } from '@/api/web/fs'
import { parseHexColor } from '@/utils/color'
import type {
  BarcodeDecodeInput,
  BarcodeDecodeResultDto,
  BarcodeFormatCatalogDto,
  BarcodeGenerateInput,
  BarcodeImageResultDto,
} from '@/types/host'

/**
 * 二维码 / 条形码能力层（Web-First 方案 §6 第四批 · 二维码解耦）
 * ----------------------------------------------------------------------------
 * 目标：把「出图 / 识别」从宿主 ZXing + GDI+ 搬到前端 canvas，**删掉宿主的图片仓库链路**
 * （`barcode.storeImage` / `readImage` / `deleteImage` / `saveToFile`）。
 *
 * 三条链路的分工：
 * - **生成**：`bwip-js`（纯 JS 的 PostScript 引擎移植）覆盖 ZXing `MultiFormatWriter`
 *   的全部符号系统 —— QR / CODE_128 / CODE_39 / CODE_93 / CODABAR / EAN_8 / EAN_13 /
 *   UPC_A / UPC_E / ITF / PDF_417 / DATA_MATRIX / AZTEC / MAXICODE / RSS_14 / RSS_EXPANDED，
 *   故**格式清单零缩水**，桌面端不再为出图调宿主。
 * - **识别**：`zxing-wasm`（zxing-cpp 的 wasm 构建，与 zxing-cpp 同源）读 canvas 像素，
 *   开了 `tryHarder / tryRotate / tryDownscale`（宿主的 `BarcodeReader` 一个都没开），
 *   另有三轮「白底合成 / 补静区 / 放大」重试。
 * - **图片仓库**：宿主可用时照旧落 `%LOCALAPPDATA%\Yuandl.DevTools\BarCode\`
 *   （**已有的库行与文件不能失去关联**）；无宿主时落 IndexedDB，
 *   入库值仍是 `BarCode\<hash>.png` 形状，两条链路对上层同形。
 *
 * 🔴 **为什么图片仓库不做成"一律前端"**：`BarCode_Info.ImgSource` 列是 `varchar(255)`，
 *    存不下 PNG 的 Base64，只能存一个「取图句柄」。宿主侧的句柄是相对路径、
 *    文件已经在用户机器上；把这批行改去 IndexedDB 会让历史记录里的老图全部读不出来。
 *    所以能力层的判据是「宿主在不在」，而不是「谁更快」。
 *
 * 🔴 **渲染尺寸语义**：宿主是「先按 ZXing 的 margin（模块数）出图，再缩放到 width×height」，
 *    本层完全照此实现（最后一律 `drawImage` 拉伸到目标尺寸），
 *    这样同一组参数在桌面端与浏览器端得到**尺寸一致**的图。
 */

/* -------------------------------------------------------------------------- */
/* 常量                                                                        */
/* -------------------------------------------------------------------------- */

/**
 * 纠错级别清单。
 *
 * 🔴 顺序 `M → L → H → Q` 是旧 XAML 的非自然序，不能"修正"成 L→M→Q→H。
 */
export const WEB_ERROR_LEVELS: readonly string[] = ['M', 'L', 'H', 'Q']

/**
 * ZXing 格式名 → bwip-js 的符号系统名（`bcid`）。
 *
 * 键取自 ZXing 的 `BarcodeFormat` 枚举（宿主 `barcode.formats` 返回的就是这套名字），
 * 目的是让页面与 `BarCode_Info.barcodeType` 列的取值**一个字都不用改**。
 *
 * 未列出的两个：
 * - `PLESSEY`：ZXing 独有的旧格式，bwip-js 无对应符号系统（现实中无使用者）；
 * - `UPC_EAN_EXTENSION`：不是独立码制（是 EAN/UPC 后面的附加码），不能单独生成。
 */
const BCID_BY_FORMAT: Readonly<Record<string, string>> = {
  QR_CODE: 'qrcode',
  CODE_128: 'code128',
  CODE_39: 'code39',
  CODE_93: 'code93',
  CODABAR: 'rationalizedCodabar',
  EAN_8: 'ean8',
  EAN_13: 'ean13',
  UPC_A: 'upca',
  UPC_E: 'upce',
  ITF: 'interleaved2of5',
  PDF_417: 'pdf417',
  DATA_MATRIX: 'datamatrix',
  AZTEC: 'azteccode',
  MAXICODE: 'maxicode',
  RSS_14: 'databaromni',
  RSS_EXPANDED: 'databarexpanded',
}

/**
 * 无宿主时「条形码」下拉框的格式清单。
 *
 * 顺序刻意与 `BCID_BY_FORMAT` 的书写顺序一致（一维在前、二维在后），
 * 因为 ZXing `SupportedWriters` 的枚举顺序是它的内部实现细节，不该被前端复刻。
 */
export const WEB_BARCODE_FORMATS: readonly string[] = Object.keys(BCID_BY_FORMAT).filter(
  (name) => name !== 'QR_CODE',
)

/**
 * zxing-wasm 的格式名（canonical 枚举名）→ 宿主的 `BarcodeFormat` 名。
 *
 * 🔴 两边命名不是一套：C++ 侧是 `QRCode` / `Code128` / `EAN13` / `UPCE`，
 *    而 `BarCode_Info.barcodeType` 列与页面下拉里用的是 .NET 的 `QR_CODE` / `CODE_128` / `EAN_13` / `UPC_E`。
 *    识别结果要**原样**落进那一列，故必须映射回去；不映射的话历史记录里会出现两种拼法的同一格式。
 */
const FORMAT_NAME_BY_ZXING: Readonly<Record<string, string>> = {
  QRCode: 'QR_CODE',
  QRCodeModel1: 'QR_CODE',
  QRCodeModel2: 'QR_CODE',
  MicroQRCode: 'QR_CODE',
  RMQRCode: 'QR_CODE',
  Code128: 'CODE_128',
  Code39: 'CODE_39',
  Code39Std: 'CODE_39',
  Code39Ext: 'CODE_39',
  Code93: 'CODE_93',
  Codabar: 'CODABAR',
  EAN13: 'EAN_13',
  EAN8: 'EAN_8',
  ISBN: 'EAN_13',
  EAN5: 'UPC_EAN_EXTENSION',
  EAN2: 'UPC_EAN_EXTENSION',
  UPCA: 'UPC_A',
  UPCE: 'UPC_E',
  ITF: 'ITF',
  ITF14: 'ITF',
  DataBar: 'RSS_14',
  DataBarOmni: 'RSS_14',
  DataBarStk: 'RSS_14',
  DataBarStkOmni: 'RSS_14',
  DataBarLtd: 'RSS_14',
  DataBarExp: 'RSS_EXPANDED',
  DataBarExpStk: 'RSS_EXPANDED',
  PDF417: 'PDF_417',
  CompactPDF417: 'PDF_417',
  MicroPDF417: 'PDF_417',
  Aztec: 'AZTEC',
  AztecCode: 'AZTEC',
  DataMatrix: 'DATA_MATRIX',
  MaxiCode: 'MAXICODE',
}

/** 识别前把过大图片缩到这个长边以内：ZXing 的识别耗时与像素数成正比，2000px 以上没有收益 */
const DECODE_MAX_SIDE = 1600

/** 一次生成的请求体（在宿主入参上补一个前端专用的 Logo Base64） */
export interface WebBarcodeGenerateInput extends BarcodeGenerateInput {
  /**
   * Logo 的 Base64（可带 `data:` 前缀）。
   *
   * 宿主的 `logoPath` 是**绝对路径**，纯前端拿不到文件句柄；页面已有 Logo 的 Base64 预览，
   * 顺手传给本层即可。宿主可用时忽略此字段（走 `logoPath`，行为与今天一致）。
   */
  logoBase64?: string | null
}

/**
 * bwip-js 的渲染选项（只声明本层用到的字段）。
 *
 * 🔴 **刻意不声明 `barcolor` / `backgroundcolor`**：实测 bwip-js 4.11 对 8 位十六进制
 *    （`RRGGBBAA`）解析不对 —— 传 `FFFFFFFF`（不透明白）会整张渲染成**不透明的黑**，
 *    连白底都吃掉。改成「让 bwip-js 出黑前景 + 透明背景的掩膜，再用 canvas 着色」，
 *    既绕开这条解析路径，又顺带支持了 alpha（宿主那版用 GDI+ 直画是天然支持的）。
 */
interface BwipOptions {
  bcid: string
  text: string
  scale?: number
  /** 一维码的条高，单位 pt（dpi=72 时 1pt = 1px），会随 `scale` 一起放大 */
  height?: number
  /** 静区，单位**模块数**（与 ZXing 的 `Margin` 同义） */
  paddingwidth?: number
  paddingheight?: number
  /**
   * 是否写入校验位。
   *
   * 🔴 CODE 93 的规范**强制**两个校验字符（C/K），而 bwip-js 的 `code93` 默认不写 ——
   *    出来的图任何阅读器都读不出（校验失败）。ZXing 的 `Code93Writer` 默认写，
   *    故这里对齐 ZXing：CODE_93 一律 `includecheck: true`。
   */
  includecheck?: boolean
  /** 二维码纠错级别（bwip-js 的类型声明里漏了这个键，但 `qrcode` 符号系统认它） */
  eclevel?: string
}

/* -------------------------------------------------------------------------- */
/* 内容归一化                                                                   */
/* -------------------------------------------------------------------------- */

/**
 * 按符号系统补齐内容（目前只有 CODABAR 需要）。
 *
 * @param bcid 符号系统名。
 * @param content 用户输入。
 * @returns 可交给 bwip-js 的内容。
 *
 * 🔴 CODABAR 的起止符（A/B/C/D）是**符号本身的一部分**，bwip-js 不会自动补，
 *    少一个就直接抛 `rationalizedCodabarBadStartStop`。ZXing 的 `CodabarWriter`
 *    则是"没写就默认补 A"—— 本层对齐 ZXing，用户输 `1234567890` 也能出图。
 */
function normalizeContent(bcid: string, content: string): string {
  if (bcid !== 'rationalizedCodabar') return content

  const startStop = /^[A-Da-d]/
  const tail = /[A-Da-d]$/
  const head = startStop.test(content) ? content.slice(0, 1) : 'A'
  const body = startStop.test(content) ? content.slice(1) : content
  const end = tail.test(body) && body.length > 0 ? body.slice(-1) : 'A'
  const middle = tail.test(body) && body.length > 0 ? body.slice(0, -1) : body
  return `${head}${middle}${end}`
}

/* -------------------------------------------------------------------------- */
/* 颜色与画布小工具                                                             */
/* -------------------------------------------------------------------------- */

/**
 * 建一张指定尺寸的 canvas 并铺好底色。
 *
 * @param width 目标宽。
 * @param height 目标高。
 * @param backgroundCss 背景色（CSS 颜色串）。
 * @returns 新 canvas。
 */
function createCanvas(width: number, height: number, backgroundCss: string): HTMLCanvasElement {
  const canvas = document.createElement('canvas')
  canvas.width = Math.max(1, Math.round(width))
  canvas.height = Math.max(1, Math.round(height))

  const ctx = canvas.getContext('2d')
  if (ctx) {
    ctx.fillStyle = backgroundCss
    ctx.fillRect(0, 0, canvas.width, canvas.height)
  }
  return canvas
}

/**
 * `#AARRGGBB` → `rgba(r, g, b, a)`（canvas 的 fillStyle 用）。
 *
 * 🔴 入参是 WPF 的 **ARGB** 序，`rgba()` 要的是 RGB + 0~1 的 alpha，两者不能直接透传。
 */
function toCssColor(text: string, fallback: string): string {
  const rgba = parseHexColor(text) ?? parseHexColor(fallback)
  if (!rgba) return 'rgba(0, 0, 0, 1)'
  return `rgba(${rgba.r}, ${rgba.g}, ${rgba.b}, ${rgba.a / 255})`
}

/**
 * 剥掉 `data:` 前缀，只留 Base64 本体。
 *
 * 宿主的所有图像入参 / 出参都是**裸 Base64**，本层保持同一形态；
 * 用户从页面传进来的可能是 Data URL，故统一归一化。
 */
function stripDataUrl(value: string): string {
  const comma = value.indexOf(',')
  return value.startsWith('data:') && comma >= 0 ? value.slice(comma + 1) : value
}

/** canvas → 裸 PNG Base64。 */
function toPngBase64(canvas: HTMLCanvasElement): string {
  return stripDataUrl(canvas.toDataURL('image/png'))
}

/**
 * 把 bwip-js 的黑白掩膜缩放、并按用户选的颜色着色到目标画布。
 *
 * @param source bwip-js 画出来的临时 canvas（默认配色：**不透明黑前景 + 全透明背景**）。
 * @param input 原始请求（取目标宽高与颜色）。
 * @param backgroundCss 背景色（`rgba(...)`，可带 alpha）。
 * @param foregroundCss 前景色（`rgba(...)`，可带 alpha）。
 * @returns 恰好 `width × height` 的 canvas。
 *
 * 着色分三步（这也是"为什么不用 bwip-js 自带的 barcolor"的答案，见 {@link BwipOptions}）：
 * 1. 目标画布铺**背景色**（含 alpha）；
 * 2. 另建一层铺**前景色**，用 `destination-in` 把掩膜的不透明部分剪出来 ——
 *    相当于"给黑条上色"，同时把前景自己的 alpha 也带过去；
 * 3. 把这一层叠到背景上。
 *
 * 🔴 **与宿主同口径**：ZXing 的 `BitmapRenderer` 也是把 `BitMatrix` 缩放到
 *    `Options.Width × Options.Height`。缩放会让模块宽度出现 ±1px 的差异，
 *    但这是两侧一致的行为，且实测不影响扫描（识别器按模块中心取样）。
 */
function scaleToTarget(
  source: HTMLCanvasElement,
  input: WebBarcodeGenerateInput,
  backgroundCss: string,
  foregroundCss: string,
): HTMLCanvasElement {
  const target = createCanvas(input.width, input.height, backgroundCss)

  const layer = createCanvas(input.width, input.height, 'rgba(0, 0, 0, 0)')
  const layerCtx = layer.getContext('2d')
  if (!layerCtx) return target

  layerCtx.fillStyle = foregroundCss
  layerCtx.fillRect(0, 0, layer.width, layer.height)
  layerCtx.globalCompositeOperation = 'destination-in'
  // 缩小用平滑（避免摩尔纹），放大用最近邻（保持模块边缘锐利）
  layerCtx.imageSmoothingEnabled = source.width > layer.width
  layerCtx.imageSmoothingQuality = 'high'
  layerCtx.drawImage(source, 0, 0, layer.width, layer.height)

  target.getContext('2d')?.drawImage(layer, 0, 0)
  return target
}

/**
 * 加载一张图片（Logo 合图用）。
 *
 * @param src Data URL 或绝对路径（宿主场景）。
 * @returns 加载完成的 `<img>`。
 */
function loadImage(src: string): Promise<HTMLImageElement> {
  return new Promise((resolve, reject) => {
    const image = new Image()
    image.onload = () => resolve(image)
    image.onerror = () => reject(new Error(`ImageLoadFailed: ${src.slice(0, 64)}`))
    image.src = src
  })
}

/* -------------------------------------------------------------------------- */
/* 生成                                                                        */
/* -------------------------------------------------------------------------- */

/**
 * 按目标宽度试探一次 bwip-js 的输出尺寸，据此挑一个够清晰的 `scale`。
 *
 * @param canvas 复用的临时 canvas。
 * @param base 基础选项（不含 `scale`）。
 * @param targetWidth 目标宽度。
 * @param minScale 兜底最小 scale。
 * @returns 建议的 `scale`。
 *
 * 为什么要试探：bwip-js 的 `scale` 是「每模块像素数」，而模块数由内容与符号系统决定
 * （128 位内容的 CODE_128 可能是 40 个模块，也可能是 400 个）。先按 1 出一次图量宽度，
 * 再按比例取整，比"猜一个固定 scale 再拉伸"清晰得多。
 */
function pickScale(
  canvas: HTMLCanvasElement,
  base: BwipOptions,
  targetWidth: number,
  minScale: number,
): number {
  try {
    bwipToCanvas(canvas, { ...base, scale: 1 } as never)
    return Math.max(minScale, Math.min(24, Math.round(targetWidth / Math.max(1, canvas.width))))
  } catch {
    return Math.max(minScale, 2)
  }
}

/**
 * 出图（纯前端）。
 *
 * @param input 生成请求。
 * @returns 恰好 `width × height`、背景铺满、已合成 Logo 的 canvas。
 * @throws {HostCallError} `EmptyContent` —— 内容为空；
 * @throws {HostCallError} `UnknownFormat` —— 该格式前端不支持且宿主不可用；
 * @throws {HostCallError} `BarcodeError` —— bwip-js 拒绝生成（内容超出容量、字符不合法等）。
 */
async function renderBarcode(input: WebBarcodeGenerateInput): Promise<HTMLCanvasElement> {
  if (!input.content) {
    throw new HostCallError('EmptyContent', '', 'pages.qrCode.err.contentRequired')
  }

  const bcid = BCID_BY_FORMAT[input.format.toUpperCase()]
  if (!bcid) {
    throw new HostCallError('UnknownFormat', '', 'pages.host.errors.UnknownFormat')
  }

  const backgroundCss = toCssColor(input.background, '#FFFFFFFF')
  const foregroundCss = toCssColor(input.foreground, '#FF000000')
  const options: BwipOptions = {
    bcid,
    text: normalizeContent(bcid, input.content),
    paddingwidth: Math.max(0, input.margin),
    paddingheight: Math.max(0, input.margin),
  }

  const isMatrix = bcid === 'qrcode' || bcid === 'datamatrix' || bcid === 'azteccode'
    || bcid === 'pdf417' || bcid === 'maxicode'
  if (bcid === 'qrcode' && input.errorLevel) {
    options.eclevel = input.errorLevel.toUpperCase()
  }
  if (bcid === 'code93') {
    options.includecheck = true
  }

  const scratch = document.createElement('canvas')
  // 二维码类按模块出图（scale 至少 1），一维码至少 2px/模块才扫得动
  const scale = pickScale(scratch, options, input.width, isMatrix ? 1 : 2)
  if (!isMatrix) {
    // 🔴 条高要跟 scale 反比：bwip-js 的 `height` 是 pt，实际像素 = height × scale。
    //    直接给目标高度会让条高被放大 scale 倍，再被整体缩放压扁到目标高度 —— 条码变形。
    options.height = Math.max(1, Math.round(input.height / scale))
  }

  let rendered: HTMLCanvasElement
  try {
    rendered = bwipToCanvas(scratch, { ...options, scale } as never) as HTMLCanvasElement
  } catch (cause: unknown) {
    const detail = cause instanceof Error ? cause.message : String(cause)
    throw new HostCallError('BarcodeError', detail, 'pages.host.detail.failed', { detail })
  }

  const target = scaleToTarget(rendered, input, backgroundCss, foregroundCss)

  // Logo 只在二维码页签出现（一维码放 Logo 会盖住条码本身，宿主也只对 QR 合成）
  if (input.logoBase64) {
    await drawLogo(target, input.logoBase64)
  }
  return target
}

/**
 * 在图上居中盖 Logo（20% 边长）。
 *
 * @param target 目标 canvas。
 * @param logoBase64 Logo 的 Base64（可带 `data:` 前缀）。
 * @returns 绘制完成的 Promise（图片加载失败时静默放行 —— 出图不该被 Logo 拖挂）。
 *
 * 🔴 比例口径照抄宿主：`logoSize = 出图宽 × 0.2`，X 用宽居中、Y 用高居中。
 *    宿主对非正方形 Logo 直接 `DrawImage(rect)` 拉伸，本层也用 `drawImage(w,h)` 拉伸，保持一致。
 */
async function drawLogo(target: HTMLCanvasElement, logoBase64: string): Promise<void> {
  const ctx = target.getContext('2d')
  if (!ctx) return

  const src = logoBase64.startsWith('data:')
    ? logoBase64
    : `data:image/png;base64,${stripDataUrl(logoBase64)}`

  let image: HTMLImageElement
  try {
    image = await loadImage(src)
  } catch {
    return
  }

  const size = Math.max(1, Math.round(target.width * 0.2))
  ctx.drawImage(image, (target.width - size) / 2, (target.height - size) / 2, size, size)
}

/**
 * 取可选格式与纠错级别清单。
 *
 * 宿主可用时用宿主清单（唯一来源是所引 ZXing 版本，不能在前端写死）；
 * 无宿主时用 {@link WEB_BARCODE_FORMATS}（bwip-js 的覆盖面，与 ZXing 基本等价）。
 */
export async function barcodeFormats(): Promise<BarcodeFormatCatalogDto> {
  if (isHostAvailable()) {
    try {
      return await hostApi.barcode.formats()
    } catch {
      // 宿主没起来（selftest / 桥接半通）时不要卡住页面初始化，退回前端清单
    }
  }

  return { formats: [...WEB_BARCODE_FORMATS], errorLevels: [...WEB_ERROR_LEVELS] }
}

/**
 * 生成二维码 / 条形码。
 *
 * @param input 生成请求（可带 `logoBase64`）。
 * @returns PNG 的**裸 Base64** 与实际像素尺寸（本层恒等于请求的 `width × height`）。
 *
 * 🔴 纯前端优先：格式在 {@link BCID_BY_FORMAT} 里就直接用 canvas 出图，
 *    只有 `PLESSEY` 这类前端没有对应符号系统的格式才回落宿主（且宿主可用才行）。
 */
export async function barcodeGenerate(
  input: WebBarcodeGenerateInput,
): Promise<BarcodeImageResultDto> {
  const supported = Boolean(BCID_BY_FORMAT[input.format.toUpperCase()])

  if (!supported) {
    if (isHostAvailable()) {
      return hostApi.barcode.generate(input)
    }
    throw new HostCallError('UnknownFormat', input.format, 'pages.host.errors.UnknownFormat')
  }

  const canvas = await renderBarcode(input)
  return {
    base64: toPngBase64(canvas),
    width: canvas.width,
    height: canvas.height,
  }
}

/* -------------------------------------------------------------------------- */
/* 识别                                                                        */
/* -------------------------------------------------------------------------- */

/**
 * Base64 / Data URL → 已加载的图片元素。
 *
 * @param base64 裸 Base64 或 Data URL。
 * @returns 加载完成的 `<img>`。
 */
function loadImageFromBase64(base64: string): Promise<HTMLImageElement> {
  const src = base64.startsWith('data:') ? base64 : `data:image/png;base64,${base64}`
  return loadImage(src)
}

/**
 * 把图片画进识别用的 canvas（长边超过 {@link DECODE_MAX_SIDE} 时等比缩小）。
 *
 * @param image 源图。
 * @returns 只含像素的 canvas。
 */
function drawForDecode(image: HTMLImageElement): HTMLCanvasElement {
  const naturalWidth = image.naturalWidth || image.width
  const naturalHeight = image.naturalHeight || image.height
  const ratio = Math.min(1, DECODE_MAX_SIDE / Math.max(naturalWidth, naturalHeight))

  const canvas = createCanvas(naturalWidth * ratio, naturalHeight * ratio, 'rgba(0, 0, 0, 0)')
  const ctx = canvas.getContext('2d')
  if (ctx) {
    ctx.imageSmoothingEnabled = ratio < 1
    ctx.imageSmoothingQuality = 'high'
    ctx.drawImage(image, 0, 0, canvas.width, canvas.height)
  }
  return canvas
}

/**
 * 把一张画布重绘到指定底色上（可选四周加白边、整体放大）。
 *
 * @param source 源画布（可能含透明像素）。
 * @param background 底线颜色（CSS 串）。
 * @param padRatio 四周各加「长边 × 该比例」的边距；0 表示不加。
 * @param zoom 放大倍数（最近邻，保持条块边缘锐利）；1 表示不放大。
 * @returns 新画布（源画布不被修改）。
 */
function compositeOn(
  source: HTMLCanvasElement,
  background: string,
  padRatio = 0,
  zoom = 1,
): HTMLCanvasElement {
  const pad = Math.round(Math.max(source.width, source.height) * padRatio)
  const scale = Math.max(1, Math.round(zoom))
  const target = createCanvas(
    source.width * scale + pad * 2,
    source.height * scale + pad * 2,
    background,
  )

  const ctx = target.getContext('2d')
  if (ctx) {
    ctx.imageSmoothingEnabled = false
    ctx.drawImage(source, pad, pad, source.width * scale, source.height * scale)
  }
  return target
}

/**
 * 把 zxing-wasm 的格式名收敛成宿主口径。
 *
 * @param format C++ 侧返回的 canonical 名（`QRCode` / `EAN13` / `UPCE` …）。
 * @returns 宿主 `BarcodeFormat` 名；未收录的原样返回（宁可多一个陌生值，也不丢信息）。
 */
function toHostFormatName(format: string): string {
  return FORMAT_NAME_BY_ZXING[format] ?? format
}

/**
 * 识别 canvas 里的码（zxing-cpp 的 wasm 构建）。
 *
 * @param canvas 已画好像素的 canvas。
 * @returns 识别结果；识别不出返回 `null`。
 *
 * 三轮尝试（都是"提高命中率"的通用手法，不改图本身）：
 * 1. **合成白底**：用户可能选了全透明背景，而透明像素在灰度化后等价于纯黑 ——
 *    会把白条吃掉、整张图读成一片黑（宿主那版的"全透明二维码识别不出"就是这个原因）；
 * 2. **白底 + 加一圈静区**：一维码对左右静区宽度很敏感，出图时用户给的 `margin` 常常
 *    小于规范值（EAN/UPC 要 11 个模块），补边就能读出来；
 * 3. **原图**：深色背景上的浅色码，前两轮会把码"洗掉"，这一轮保留最后的机会。
 *
 * 🔴 **为什么是 wasm 而不是 `@zxing/library`**：实测 JS 移植对 UPC-E / ITF 的
 *    reader 明显弱于 C++（同一张图 zxing-cpp 能读出、zxing-js 读不出），
 *    而换库之前这几类码在识别页签里就是"永远识别不出"。wasm 版与 zxing-cpp 同源，
 *    识别能力不低于宿主那套 .NET ZXing。
 */
async function decodeCanvas(
  canvas: HTMLCanvasElement,
): Promise<{ format: string; text: string } | null> {
  const white = 'rgba(255, 255, 255, 1)'
  const attempts: HTMLCanvasElement[] = [
    compositeOn(canvas, white),
    compositeOn(canvas, white, 0.12),
    canvas,
  ]

  // 小图（典型是刚生成的 300×100 一维码）再补一轮 2 倍最近邻放大：
  // 条宽不足 2px 时窄条阈值会失真，放大后能救回细条码。
  const longSide = Math.max(canvas.width, canvas.height)
  if (longSide > 0 && longSide < 800) {
    attempts.push(compositeOn(canvas, white, 0.12, 2))
  }

  for (const attempt of attempts) {
    const hit = await decodeOnce(attempt)
    if (hit) return hit
  }
  return null
}

/** wasm 是否已经配置过 wasm 定位（只配一次，之后 readBarcodes 复用同一个实例）。 */
let wasmReady = false

/**
 * 让 zxing-wasm 从**本地**加载 wasm 而不是默认的 jsDelivr CDN。
 *
 * 🔴 桌面应用可能完全离线，CDN 一挂识别就全废；`?url` 让 Vite 把
 *    `zxing_reader.wasm` 复制进 `dist/assets` 并给出相对 URL（`base: './'` 也成立）。
 */
function ensureWasmLocator(): void {
  if (wasmReady) return
  wasmReady = true
  prepareZXingModule({
    overrides: {
      locateFile: (path: string, prefix: string) =>
        path.endsWith('.wasm') ? zxingWasmUrl : `${prefix}${path}`,
    },
  })
}

/**
 * 对一张画布做一次识别。
 *
 * @param canvas 待识别画布。
 * @returns 命中返回**宿主口径**的格式名与文本，否则 `null`。
 */
async function decodeOnce(
  canvas: HTMLCanvasElement,
): Promise<{ format: string; text: string } | null> {
  const ctx = canvas.getContext('2d', { willReadFrequently: true })
  if (!ctx) return null

  ensureWasmLocator()

  try {
    const results = await readBarcodes(ctx.getImageData(0, 0, canvas.width, canvas.height), {
      // 本页是"用户挑了一张图让程序找码"的一次性场景，多花 CPU 换命中率很划算
      tryHarder: true,
      tryRotate: true,
      tryDownscale: true,
      maxNumberOfSymbols: 1,
    })
    const hit = results.find((result) => result.isValid && result.text)
    return hit ? { format: toHostFormatName(hit.format), text: hit.text } : null
  } catch {
    // wasm 未就绪 / 图像数据异常：都按"这张图没读到码"处理，不把异常抛给页面
    return null
  }
}

/**
 * 识别图片中的二维码 / 条形码。
 *
 * @param input `base64` 优先（纯前端路径）；只给 `path` 时必须有宿主（前端拿不到路径内容）。
 * @returns 识别结果。🔴 识别不出**不是**异常：`found: false` 且照样回传源图 Base64。
 * @throws {HostCallError} `InvalidParams` —— 两个入参都为空；
 * @throws {HostCallError} `ImageLoadFailed` —— 数据不是可解码的图片。
 */
export async function barcodeDecode(
  input: BarcodeDecodeInput,
): Promise<BarcodeDecodeResultDto> {
  const base64 = input.base64 ? stripDataUrl(input.base64) : ''

  if (!base64) {
    // 只有路径：前端读不了宿主路径，只能交给宿主
    if (input.path && isHostAvailable()) {
      return hostApi.barcode.decode({ path: input.path })
    }
    throw new HostCallError('InvalidParams', '', 'pages.qrCode.err.imageSourceRequired')
  }

  let image: HTMLImageElement
  try {
    image = await loadImageFromBase64(base64)
  } catch {
    throw new HostCallError('ImageLoadFailed', '', 'pages.host.errors.ImageLoadFailed')
  }

  const canvas = drawForDecode(image)
  const hit = await decodeCanvas(canvas)

  return {
    found: hit !== null,
    format: hit?.format ?? '',
    text: hit?.text ?? '',
    // 源图已经是 PNG 就原样回传，省一次重编码（页面只拿它做预览）
    base64: base64.startsWith('iVBORw0KGgo') ? base64 : toPngBase64(canvas),
    width: canvas.width,
    height: canvas.height,
  }
}

/* -------------------------------------------------------------------------- */
/* 图片仓库（宿主文件 / 浏览器 IndexedDB）                                       */
/* -------------------------------------------------------------------------- */

/** 无宿主时的图片库名（与 `dataStore` 的 `YuandlWebTools` 分开，避免共用版本升级链） */
const IMAGE_DB_NAME = 'YuandlBarcodeImages'

/** 图片库里的 object store 名 */
const IMAGE_STORE_NAME = 'images'

/** 入库路径前缀（与宿主 `BarcodeImageStore.RelativePrefix` 逐字一致） */
const IMAGE_PATH_PREFIX = 'BarCode'

/**
 * 打开图片库（缺 store 时建库）。
 *
 * @returns 已就绪的数据库连接。
 */
function openImageDb(): Promise<IDBDatabase> {
  return new Promise((resolve, reject) => {
    const request = indexedDB.open(IMAGE_DB_NAME, 1)
    request.onupgradeneeded = () => {
      const db = request.result
      if (!db.objectStoreNames.contains(IMAGE_STORE_NAME)) {
        db.createObjectStore(IMAGE_STORE_NAME)
      }
    }
    request.onsuccess = () => resolve(request.result)
    request.onerror = () => reject(request.error ?? new Error('IndexedDB 打开失败'))
  })
}

/**
 * 在图片库上跑一段事务。
 *
 * @param mode 事务模式。
 * @param action 事务体，返回一个请求（返回值即请求结果）。
 * @returns 请求结果。
 */
async function withImageStore<T>(
  mode: IDBTransactionMode,
  action: (store: IDBObjectStore) => IDBRequest<T>,
): Promise<T> {
  const db = await openImageDb()
  try {
    return await new Promise<T>((resolve, reject) => {
      const tx = db.transaction(IMAGE_STORE_NAME, mode)
      const request = action(tx.objectStore(IMAGE_STORE_NAME))
      tx.oncomplete = () => resolve(request.result)
      tx.onerror = () => reject(tx.error ?? new Error('IndexedDB 事务失败'))
      tx.onabort = () => reject(tx.error ?? new Error('IndexedDB 事务中止'))
    })
  } finally {
    db.close()
  }
}

/**
 * 用 PNG 字节的 SHA-256 前 128 位做文件名（与宿主同名规则）。
 *
 * @param base64 裸 PNG Base64。
 * @returns 32 位小写十六进制串。
 *
 * 与宿主同规则的好处：同一个码在两侧算出的文件名一致，
 * 万一将来做「宿主库 → IndexedDB」的补齐，不会产生重复图。
 */
async function contentHash(base64: string): Promise<string> {
  try {
    const bytes = Uint8Array.from(atob(base64), (ch) => ch.charCodeAt(0))
    const digest = await crypto.subtle.digest('SHA-256', bytes)
    return Array.from(new Uint8Array(digest).slice(0, 16))
      .map((byte) => byte.toString(16).padStart(2, '0'))
      .join('')
  } catch {
    // 非安全上下文里没有 SubtleCrypto：退化成时间戳，功能不受影响（只是不再去重）
    return `t${Date.now().toString(16)}`
  }
}

/**
 * 把 PNG Base64 存进图片仓库，返回**入库用的相对路径**。
 *
 * @param imageBase64 裸 PNG Base64（可带 Data URL 前缀）。
 * @returns 形如 `BarCode\ab12….png` 的相对路径。
 */
export async function barcodeStoreImage(imageBase64: string): Promise<{ path: string }> {
  if (isHostAvailable()) {
    return hostApi.barcode.storeImage(imageBase64)
  }

  const base64 = stripDataUrl(imageBase64)
  const name = `${await contentHash(base64)}.png`
  const path = `${IMAGE_PATH_PREFIX}\\${name}`
  await withImageStore('readwrite', (store) => store.put(`data:image/png;base64,${base64}`, path))
  return { path }
}

/**
 * 按入库路径读回 PNG Base64。
 *
 * @param storedPath 入库值（`BarCode\xxx.png`）。
 * @returns `found: false` 表示这张图不在本机（别的机器写的行，或已被清理）。
 *
 * 🔴 文件不存在**不是**错误：页面会据此回退到「按参数重新生成缩略图」。
 */
export async function barcodeReadImage(
  storedPath: string,
): Promise<{ base64: string; found: boolean }> {
  if (!storedPath) return { base64: '', found: false }
  if (isHostAvailable()) {
    return hostApi.barcode.readImage(storedPath)
  }

  try {
    const value = await withImageStore<string | undefined>('readonly', (store) =>
      store.get(storedPath) as IDBRequest<string | undefined>)
    if (!value) return { base64: '', found: false }
    return { base64: stripDataUrl(value), found: true }
  } catch {
    return { base64: '', found: false }
  }
}

/**
 * 删除图片仓库里的一张图（历史行被删时顺手清理）。
 *
 * @param storedPath 入库值（`BarCode\xxx.png`）。
 * @returns `removed` 表示是否真的删掉了一张。
 */
export async function barcodeDeleteImage(storedPath: string): Promise<{ removed: boolean }> {
  if (!storedPath) return { removed: false }
  if (isHostAvailable()) {
    return hostApi.barcode.deleteImage(storedPath)
  }

  try {
    const existing = await withImageStore<string | undefined>('readonly', (store) =>
      store.get(storedPath) as IDBRequest<string | undefined>)
    if (!existing) return { removed: false }
    await withImageStore('readwrite', (store) => store.delete(storedPath))
    return { removed: true }
  } catch {
    return { removed: false }
  }
}
