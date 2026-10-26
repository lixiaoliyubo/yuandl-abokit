/**
 * QRCodePage（二维码 / 条形码）的**纯逻辑**移植（§6.54）。
 * ----------------------------------------------------------------------------
 * 判据（「是否触碰系统边界」）：生成 / 识别 / 落盘 / 查库要碰 GDI+、ZXing 原生位图、
 * 文件系统与数据库，故归宿主；**本文件只管"不碰边界"的那一层** ——
 * 模型与默认值、格式与纠错级别、颜色串规范化、两个转换器的往返、输入校验与提示文案。
 *
 * 基准来自 `tools/oracle-qrcode`（把旧 `.cs` 原样 Compile Include 出来的预言机），
 * 产物是 `tools/fixtures/qrcode.reference.json`：`vmDefaults` / `errorLevelNames` /
 * `colorToString` / `toInfo` / `numberValidation` 几段即本文件的逐条依据，
 * 端到端由 `tools/verify-qrcode.mjs` 逐项比对。
 */

import { parseHexColor, toArgbHex } from '@/utils/color'
import { NAMED_COLORS } from '@/utils/colorData'
import type { AuditDto, BarcodeInfoDto } from '@/types/host'

/* -------------------------------------------------------------------------- */
/* 类型与常量                                                                   */
/* -------------------------------------------------------------------------- */

/**
 * `CodeTypeEnum` 的数值 —— 🔴 **顺序不可改**，库里 `CodeType` 是 `int`，落的就是序号。
 */
export const BARCODE_CODE_TYPES = {
  None: 0,
  BarCode: 1,
  QrCode: 2,
} as const

/** 记录类型（0 识别结果 / 1 条形码 / 2 二维码） */
export type BarcodeCodeType = (typeof BARCODE_CODE_TYPES)[keyof typeof BARCODE_CODE_TYPES]

/** ZXing 的纠错级别名 */
export type BarcodeErrorLevel = 'L' | 'M' | 'Q' | 'H'

/**
 * 纠错级别下拉的**顺序**（`errorLevelNames` 基准）。
 *
 * 🔴 旧 XAML 就是 `M → L → H → Q` 这个非自然序，用户看到的默认项与列表次序都不能变。
 * 实际清单由宿主 `barcode.formats` 给出（唯一来源是 ZXing 版本），这里只用于兜底与单测。
 */
export const ERROR_LEVEL_ORDER: BarcodeErrorLevel[] = ['M', 'L', 'H', 'Q']

/**
 * 三个页签的「识别类型」文案（旧 XAML 三处固定文案）。
 *
 * 🔴 存的是**词条 key** —— 展示文案由页面 `t()` 解析（`pages.qrCode.tab.*`）。
 */
export const BARCODE_TAB_LABEL_KEYS = [
  'pages.qrCode.tab.bar',
  'pages.qrCode.tab.qr',
  'pages.qrCode.tab.az',
] as const

/**
 * 待识别图片 / Logo 图片的文件对话框过滤器。
 *
 * 🔴 原生 filter 的格式是「描述|通配符」用 `|` 分隔，而 `|` 又是 vue-i18n 的
 *    复数分隔符 —— 描述里若带未转义的 `|`，整条 filter 会被静默截断
 *    （用户选不到文件类型，**功能损坏**）。
 *    所以：描述存**词条 key**、通配符是纯数据，页面再 `join('|')` 拼回去。
 */
export const BARCODE_IMAGE_FILTER_DESC_KEYS = [
  'pages.qrCode.filter.pngDesc',
  'pages.qrCode.filter.bmpDesc',
  'pages.qrCode.filter.jpgDesc',
  'pages.qrCode.filter.allDesc',
] as const

/** 与 {@link BARCODE_IMAGE_FILTER_DESC_KEYS} 一一对应的通配符（纯数据，不翻译） */
export const BARCODE_IMAGE_FILTER_PATTERNS = ['*.png', '*.bmp', '*.jpg', '*.*'] as const

/** 打开图片对话框标题（词条 key） */
export const BARCODE_OPEN_TITLE_KEY = 'pages.qrCode.dialog.openTitle'

/** 另存为对话框标题（词条 key） */
export const BARCODE_SAVE_TITLE_KEY = 'pages.qrCode.dialog.saveTitle'

/**
 * 全部用户可见文案 —— 🔴 这里存的是**词条 key**，不是成品文案。
 *
 * 含笔误的两条务必别"顺手改对"（中文版保留了旧版拼写）：
 * - `noCameraSelected`：原文就是「请选选择…」（多一个"选"）；
 * - `saveSuccess`：旧版是 `seve successful!`（`save` 拼错）。
 */
export const BARCODE_MESSAGE_KEYS = {
  /** `Notification` 的统一标题 */
  tipTitle: 'pages.qrCode.msg.tipTitle',
  errorTitle: 'pages.qrCode.msg.errorTitle',
  /** `NumberValidationRule` 的校验失败文案（也是 `numberTextBox` 的 ToolTip） */
  numericOnly: 'pages.qrCode.msg.numericOnly',
  /** 生成条形码的长度校验（注意结尾是**英文句点**） */
  need12: 'pages.qrCode.msg.need12',
  need7: 'pages.qrCode.msg.need7',
  need11: 'pages.qrCode.msg.need11',
  /** 🔴 旧原文**开头有一个空格** */
  upcENeed7: 'pages.qrCode.msg.upcENeed7',
  /** 保存时没有图 */
  emptyImageSource: 'pages.qrCode.msg.emptyImageSource',
  /** 右上角「保存」按钮保存失败时的兜底话术 */
  saveFailed: 'pages.qrCode.msg.saveFailed',
  /** 删除历史前未选中 */
  needSelectRow: 'pages.qrCode.msg.needSelectRow',
  /** 解析前未选图片 */
  needSelectImage: 'pages.qrCode.msg.needSelectImage',
  /** 识别未命中 */
  decodeNotFound: 'pages.qrCode.msg.decodeNotFound',
  /** 刷新摄像头后一台都没有 */
  noCameraFound: 'pages.qrCode.msg.noCameraFound',
  /** 点开关时没选设备（🔴 笔误「选选择」照原样保留） */
  noCameraSelected: 'pages.qrCode.msg.noCameraSelected',
  /** 摄像头打不开 */
  cameraOpenFailedTitle: 'pages.qrCode.msg.cameraOpenFailedTitle',
  cameraOpenFailed: 'pages.qrCode.msg.cameraOpenFailed',
} as const

/** 校验 `NumberValidationRule` 用的正则（见 {@link numberValidationError} 的语义备注） */
const NUMERIC_TAIL_LF = /^\p{Nd}+\n$/u
const NUMERIC = /^\p{Nd}+$/u

/** EAN/UPC 的长度校验规则（`.Length != n` 即拒绝） */
const ENCODE_LENGTH_RULES: Record<string, { length: number; messageKey: string }> = {
  EAN_13: { length: 12, messageKey: BARCODE_MESSAGE_KEYS.need12 },
  EAN_8: { length: 7, messageKey: BARCODE_MESSAGE_KEYS.need7 },
  UPC_A: { length: 11, messageKey: BARCODE_MESSAGE_KEYS.need11 },
  UPC_E: { length: 7, messageKey: BARCODE_MESSAGE_KEYS.upcENeed7 },
}

/* -------------------------------------------------------------------------- */
/* 模型与默认值                                                                 */
/* -------------------------------------------------------------------------- */

/**
 * 页面上的条码配置模型（对应旧 `BarCodeModel`）。
 *
 * ⚠️ `foreground` / `background` 一律是 WPF `Color.ToString()` 的 `#AARRGGBB`（**大写**）：
 * 它同时是界面上显示的颜色、发给宿主生成用的颜色、以及落库的颜色 —— 三处同一个串，
 * 历史上不做任何二次转换（`BarCodeModelConverter` 两个方向都直接 `ToString()` /
 * `ConvertFromString`），保持这一点能避免"界面上是这个色、库里是那个色"。
 */
export interface BarcodeModel {
  id: number
  content: string
  /** 待识别图片的绝对路径 */
  picUrl: string
  codeType: BarcodeCodeType
  width: number
  height: number
  margin: number
  /** `#AARRGGBB` */
  foreground: string
  /** `#AARRGGBB` */
  background: string
  errorLevel: BarcodeErrorLevel | null
  /** Logo 图片路径；`null` / 空表示不带 Logo */
  logoSource: string | null
  /** 当前生成的图的 PNG Base64（**只在内存**，入库的是 {@link BarcodeModel.imgPath} 指的文件） */
  imgSource: string | null
  /** `BarcodeFormat` 名 */
  barcodeType: string
  /** 入库时的本地图片相对路径（`BarCode\xxx.png`）；由宿主 `barcode.storeImage` 返回 */
  imgPath: string | null
}

/** 生成类页签 */
export type BarcodeTab = 'bar' | 'qr' | 'az'

/**
 * 三个页签的初始模型（`vmDefaults` 基准逐字对应）。
 *
 * 注意三者的差别是设计如此，不是笔误：
 * - `bar`：300×100、CODE_128、无纠错级别；
 * - `qr`：300×300、QR_CODE、纠错级别 **H**；
 * - `az`（识别页签的模型）：300×300，但格式仍是 **CODE_128**、无级别
 *   （它只用来承载"识别结果"，格式由识别结果覆盖）。
 */
export function createBarcodeModel(tab: BarcodeTab = 'az'): BarcodeModel {
  const base: BarcodeModel = {
    id: 0,
    content: '',
    picUrl: '',
    codeType: BARCODE_CODE_TYPES.None,
    width: 300,
    height: 100,
    margin: 2,
    foreground: '#FF000000',
    background: '#FFFFFFFF',
    errorLevel: null,
    logoSource: null,
    imgSource: null,
    barcodeType: 'CODE_128',
    imgPath: null,
  }

  if (tab === 'bar') {
    return { ...base, codeType: BARCODE_CODE_TYPES.BarCode }
  }

  if (tab === 'qr') {
    return {
      ...base,
      codeType: BARCODE_CODE_TYPES.QrCode,
      height: 300,
      barcodeType: 'QR_CODE',
      errorLevel: 'H',
    }
  }

  return { ...base, height: 300 }
}

/* -------------------------------------------------------------------------- */
/* 颜色串（对齐 WPF ColorConverter.ConvertFromString）                          */
/* -------------------------------------------------------------------------- */

/**
 * 把库里的颜色串规范化为 `#AARRGGBB`（大写）；无法识别返回 `null`。
 *
 * 等价于 WPF `ColorConverter.ConvertFromString` 的两条路：
 * `#RGB` / `#ARGB` / `#RRGGBB` / `#AARRGGBB` 十六进制，或 141 个 WPF 命名颜色（不区分大小写）。
 * 旧库里的值由 `Color.ToString()` 写入，恒为 8 位十六进制；命名色与 6 位十六进制的容错
 * 是为了兼容手工改过的行（`toInfo` 基准里有这两条用例）。
 *
 * ⚠️ 与 WPF 一样**不接受**不带 `#` 的十六进制串（那个会被当成色名查不到而失败）。
 */
export function normalizeColorString(text: string | null | undefined): string | null {
  if (!text) return null

  const s = text.trim()
  if (s.length === 0) return null

  if (s.startsWith('#')) {
    const rgba = parseHexColor(s)
    return rgba ? toArgbHex(rgba.a, rgba.r, rgba.g, rgba.b) : null
  }

  const named = NAMED_COLORS.find((c) => c.name.toLowerCase() === s.toLowerCase())
  return named ? named.hex : null
}

/* -------------------------------------------------------------------------- */
/* 纠错级别                                                                     */
/* -------------------------------------------------------------------------- */

/**
 * 级别名 → 枚举（转录旧 `BarCodeModelConverter.FromString`）。
 *
 * 🔴 `null` 与认不出的值（如 `"X"`）都返回 `null` 表示"没有级别"，**不报错**。
 */
export function fromLevelString(level: string | null | undefined): BarcodeErrorLevel | null {
  if (level === null || level === undefined) return null

  const s = level.toUpperCase()
  return s === 'L' || s === 'M' || s === 'Q' || s === 'H' ? (s as BarcodeErrorLevel) : null
}

/**
 * 落库用的级别（转录旧 `ToBarCodeInfo` 的 `(ErrorLevel ?? H).ObjToString()`）。
 *
 * 即"没有级别就按 H 存" —— 于是 `az` 页签识别出来的行在库里也是 `H`。
 */
export function levelForStorage(level: BarcodeErrorLevel | null | undefined): BarcodeErrorLevel {
  return level ?? 'H'
}

/* -------------------------------------------------------------------------- */
/* 两个转换器（转录 BarCodeModelConverter，改"抛异常"为"结果对象"）              */
/* -------------------------------------------------------------------------- */

/** 转换结果（成功带模型，失败带**词条 key**与参数） */
export type BarcodeConvertResult =
  | { ok: true; model: BarcodeModel }
  | { ok: false; errorKey: string; errorParams?: Record<string, unknown> }

/**
 * `BarCode_Info` 行 → {@link BarcodeModel}（转录 `BarCodeModelConverter.ToBarCodeModel`）。
 *
 * 🔴 解析失败（`FromString(null)`、颜色串非法、格式名非法）统一回 `{ ok: false, errorKey }`，
 * 由页面提示，不静默消失。
 */
export function toBarcodeModel(row: BarcodeInfoDto): BarcodeConvertResult {
  const foreground = normalizeColorString(row.foreground)
  if (!foreground) {
    return {
      ok: false,
      errorKey: row.foreground ? 'pages.qrCode.msg.badColor' : 'pages.qrCode.msg.badColorEmpty',
      errorParams: row.foreground ? { value: row.foreground } : undefined,
    }
  }

  const background = normalizeColorString(row.background)
  if (!background) {
    return {
      ok: false,
      errorKey: row.background ? 'pages.qrCode.msg.badColor' : 'pages.qrCode.msg.badColorEmpty',
      errorParams: row.background ? { value: row.background } : undefined,
    }
  }

  // 空值 / 未知的格式名都视为解析失败
  const format = (row.barcodeType ?? '').trim()
  if (format.length === 0) {
    return { ok: false, errorKey: 'pages.qrCode.msg.emptyFormat' }
  }

  return {
    ok: true,
    model: {
      id: row.id ?? 0,
      content: row.content ?? '',
      picUrl: row.picUrl ?? '',
      codeType: (row.codeType ?? BARCODE_CODE_TYPES.None) as BarcodeCodeType,
      width: row.width,
      height: row.height,
      margin: row.margin,
      foreground,
      background,
      errorLevel: fromLevelString(row.errorLevel),
      logoSource: row.logoSource ?? '',
      imgSource: null,
      barcodeType: format,
      // 库里存的是相对路径；页面用它去宿主取图（取不到就按参数重生成）
      imgPath: row.imgSource ?? null,
    },
  }
}

/** 入库载荷（不含自增主键与审计列，与既有页面的 `hostApi.data.insert` 约定一致） */
export type BarcodeInsertPayload = Omit<BarcodeInfoDto, 'id' | keyof AuditDto>

/**
 * {@link BarcodeModel} → 入库载荷（转录 `BarCodeModelConverter.ToBarCodeInfo`）。
 *
 * ⚠️ `barcodeType` 已补列，这里**如实写入**当前格式。
 */
export function toBarcodeInsertPayload(model: BarcodeModel): BarcodeInsertPayload {
  return {
    content: model.content,
    picUrl: model.picUrl === '' ? null : model.picUrl,
    codeType: model.codeType,
    width: model.width,
    height: model.height,
    margin: model.margin,
    foreground: model.foreground,
    background: model.background,
    // 识别得到的记录没有级别，落库按 H
    errorLevel: levelForStorage(model.errorLevel),
    logoSource: model.logoSource === '' ? null : model.logoSource,
    imgSource: model.imgPath,
    barcodeType: model.barcodeType,
  }
}

/* -------------------------------------------------------------------------- */
/* 校验                                                                        */
/* -------------------------------------------------------------------------- */

/**
 * `NumberValidationRule` 的等价实现（转录 `Yuandl.ToolsApp/Validation/NumberValidationRule.cs`）。
 *
 * @returns 合法返回 `null`；不合法返回**词条 key**（展示文案由页面翻译）。
 *
 * 🔴 **语义是 .NET 的，不是 JS 的**，两条都得显式对齐，否则会大面积误判：
 *
 * 1. .NET 的 `\d` 默认是 **Unicode** 数字（`\p{Nd}`），而 JS 的 `\d` 只有 ASCII。
 *    故这里用 `/^\p{Nd}+$/u` —— 与基准一致：`１２３`（全角）、`١٢٣`（阿拉伯-印度）、
 *    `٣4` **判合法**；而 `①`（Nº 类）、`¼`、`²` 判不合法。
 * 2. .NET 的 `$` 允许**结尾的一个 `\n`**，JS 的 `$` 不允许。
 *    故额外放行"数字 + 恰好一个尾 `\n`" → `"12\n"` 合法、
 *    `"12\r\n"` 与 `"12\r"` 不合法（`$` 只容忍 `\n`，不容忍 `\r`）。
 *
 * 空串/空值**合法**（旧规则里这是显式的提前返回）。
 */
export function numberValidationError(value: string | null | undefined): string | null {
  if (value === null || value === undefined || value === '') return null

  return NUMERIC.test(value) || NUMERIC_TAIL_LF.test(value) ? null : BARCODE_MESSAGE_KEYS.numericOnly
}

/**
 * 生成条形码前的长度校验（转录旧 `OnEncodeQRCode` 开头的四条 if/else-if）。
 *
 * @param tabIndex 页签下标（只有 0「生成(条形码)」页签才校验）。
 * @param barcodeType 当前格式名。
 * @param content 当前内容。
 * @returns 通过返回 `null`；否则返回**词条 key**（UPC_E 那条含前导空格）。
 *
 * ⚠️ 只校验**长度**、不校验"是不是数字"（`输入只能为数字！` 那条规则
 * 只挂在输入框上，不在这里）。`\ .Length` 在 JS 里同样是 UTF-16 码元数，故 `content.length`
 * 与 `String.Length` 等价。
 */
export function encodeContentError(
  tabIndex: number,
  barcodeType: string,
  content: string,
): string | null {
  if (tabIndex !== 0) return null

  const rule = ENCODE_LENGTH_RULES[barcodeType]
  if (!rule) return null

  return content.length === rule.length ? null : rule.messageKey
}

/* -------------------------------------------------------------------------- */
/* 发给宿主的请求体                                                            */
/* -------------------------------------------------------------------------- */

/**
 * 组装生成请求。
 *
 * 🔴 `errorLevel` 只在**二维码**页签传：条形码页签一律传空。
 * 原因是 AZTEC 格式一旦带上 `ERROR_CORRECTION` Hint
 * 就必抛 `InvalidCastException`（预言机抓到的实测行为）。
 * 条形码页签的格式下拉里含 AZTEC，`qr` 页签的格式固定是 `QR_CODE`，故按页签分流即可。
 */
export function toGenerateInput(
  model: BarcodeModel,
  tab: BarcodeTab,
): {
  content: string
  format: string
  foreground: string
  background: string
  width: number
  height: number
  margin: number
  errorLevel: string | null
  logoPath: string | null
} {
  return {
    content: model.content,
    format: tab === 'qr' ? 'QR_CODE' : model.barcodeType,
    foreground: model.foreground,
    background: model.background,
    width: model.width,
    height: model.height,
    margin: model.margin,
    errorLevel: tab === 'qr' ? model.errorLevel : null,
    logoPath: tab === 'qr' ? (model.logoSource ?? '') : '',
  }
}

/** 把外部传入的颜色（`#AARRGGBB` 或色名）收敛成 `#AARRGGBB`；识别不了就退回原值 */
export function safeColor(text: string, fallback: string): string {
  return normalizeColorString(text) ?? fallback
}

/** 限制在区间内字节。 */
function clampByte(value: number): number {
  return Math.max(0, Math.min(255, Math.round(value)))
}

/**
 * 取色控件的颜色串 → `#AARRGGBB`（落库的形态）。
 *
 * Element Plus 的 `el-color-picker` 有两种输出：
 * - 不带 `show-alpha`：`#RRGGBB`；
 * - 带 `show-alpha` + `color-format="rgb"`：`rgba(R, G, B, A)`，其中 `A` 是 **0~1 小数**。
 *
 * 🔴 8 位十六进制在这里按 **`#RRGGBBAA`** 解释（Element Plus 的顺序），
 * 而 {@link normalizeColorString}（读库用）按 **`#AARRGGBB`** 解释（WPF 的顺序）——
 * 两个函数服务两条不同的数据链路，**不能互相替代**，也不要"顺手统一"。
 */
export function pickerColorToArgb(text: string | null | undefined, fallback: string): string {
  if (!text) return fallback

  const s = text.trim()

  const func = /^rgba?\(([^)]*)\)$/i.exec(s)
  if (func) {
    const parts = func[1].split(',').map((p) => p.trim())
    const r = Number(parts[0])
    const g = Number(parts[1])
    const b = Number(parts[2])
    // 旧 WPF ColorPicker 是 0~255 的 alpha；Element Plus 是 0~1 小数
    const a = parts.length > 3 ? Number(parts[3]) * 255 : 255
    if ([r, g, b, a].every((n) => Number.isFinite(n))) {
      return toArgbHex(clampByte(a), clampByte(r), clampByte(g), clampByte(b))
    }

    return fallback
  }

  if (/^#[0-9a-fA-F]{8}$/.test(s)) {
    // Element Plus 的 #RRGGBBAA
    return toArgbHex(
      parseInt(s.slice(7, 9), 16),
      parseInt(s.slice(1, 3), 16),
      parseInt(s.slice(3, 5), 16),
      parseInt(s.slice(5, 7), 16),
    )
  }

  const hex = parseHexColor(s)
  return hex ? toArgbHex(hex.a, hex.r, hex.g, hex.b) : fallback
}
