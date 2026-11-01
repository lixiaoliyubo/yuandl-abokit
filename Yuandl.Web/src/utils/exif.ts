/**
 * JPEG EXIF 解析与隐私清除（纯前端，无依赖）：
 * - 解析 APP1/Exif IFD0 + ExifIFD 常用标签（相机/时间/GPS/朝向等）+ XMP 摘要
 * - 产出「剥离敏感段后的新 JPEG 字节」：删除全部 APPn（除 APP0/JFIF）与 APP1-XMP、COM 注释段
 * 解析失败（非 JPEG / 无 EXIF）安全返回空 Map，绝不抛异常。
 *
 * 🔴 i18n 说明：`name` / `unitKey` 存的是**稳定的 ASCII key**（不是成品文案），
 *    由页面用 `t('pages.exif.tags.' + row.name)` 渲染 —— 这样切语言时
 *    表格能即时刷新，而不需要重新解析文件。
 */

export interface ExifItem {
  /** 行主键（解析时按出现顺序自增，仅用于表格 key，无业务含义） */
  id: number
  /** 稳定的 ASCII 词条 key 后缀（展示文案由页面翻译） */
  name: string
  /** 补充信息（如 PNG 文本块的 keyword），原样展示 */
  detail?: string
  /** 值的形态：text=原样文本 / binary=二进制字节数 / compressed=压缩字节数 / ppm=物理分辨率 */
  valueKind?: 'text' | 'binary' | 'compressed' | 'ppm'
  /** ppm 形态下的两个数值（X × Y） */
  dims?: [number, number]
  /** ppm 形态下的单位 key */
  unitKey?: 'pixelsPerMeter' | 'unknownUnit'
  /** 值文本（已格式化为可直接展示的字符串，如 `2026:10:12 09:31:00`） */
  value: string
  /** 标签来源分组：`IFD0` 主图信息 / `ExifIFD` 拍摄参数 / `GPS` 定位 / `Other` 其它段 */
  group: 'IFD0' | 'ExifIFD' | 'GPS' | 'Other'
  /** 是否属于隐私敏感项（GPS 坐标、相机序列号等），清除时会被高亮提示 */
  sensitive: boolean
}

/** EXIF tag id → 词条 key 后缀（见 `src/locales/pages/exif.ts` 的 `tags`） */
const TAG_NAMES: Record<number, string> = {
  // IFD0
  0x010f: 'cameraMake', 0x0110: 'cameraModel', 0x0131: 'software', 0x013b: 'artist',
  0x8298: 'copyright', 0x0112: 'orientation', 0x011a: 'xResolution', 0x011b: 'yResolution',
  0x0128: 'resolutionUnit', 0x8769: 'exifIfd', 0x8825: 'gpsIfd',
  0x010e: 'imageDescription', 0x0213: 'ycbcrPositioning', 0x4746: 'ranking',
  // ExifIFD
  0x9003: 'dateTimeOriginal', 0x9004: 'dateTimeDigitized', 0x0132: 'dateTime',
  0x829a: 'exposureTime', 0x829d: 'fNumber', 0x8827: 'iso',
  0x920a: 'focalLength', 0xa405: 'focalLength35', 0xa432: 'lensInfo',
  0x9209: 'flash', 0xa002: 'exifWidth', 0xa003: 'exifHeight',
  0x9286: 'userComment', 0xa430: 'ownerName', 0xa433: 'firmwareVersion',
  0x927c: 'makerNote', 0xa420: 'imageUniqueId',
  // GPS
  0x0001: 'gpsLatitudeRef', 0x0002: 'gpsLatitude', 0x0003: 'gpsLongitudeRef',
  0x0004: 'gpsLongitude', 0x0006: 'gpsAltitude', 0x0007: 'gpsTimeStamp', 0x0012: 'gpsMapDatum',
  0x001d: 'gpsDop',
}

/** 🔴 按 **tag id** 判定敏感（原来按中文名判定 —— 中文名已改为 ASCII key） */
const SENSITIVE_TAGS = new Set([
  0x013b, 0x8298, 0xa430, 0x9286, 0x010e, 0xa420, 0x0131,
  0x0002, 0x0004, 0x0006, 0x0007, 0x0001, 0x0003, 0x927c,
])

/** 读取 U16。 */
function readU16(v: DataView, o: number, le: boolean): number { return v.getUint16(o, le) }
/** 读取 U32。 */
function readU32(v: DataView, o: number, le: boolean): number { return v.getUint32(o, le) }

/** 解析 IFD。 */
function parseIfd(v: DataView, tiffStart: number, ifdOffset: number, le: boolean, group: ExifItem['group'], out: ExifItem[], gpsOut?: ExifItem[]): void {
  const base = tiffStart + ifdOffset
  if (base + 2 > v.byteLength) return
  const count = readU16(v, base, le)
  for (let i = 0; i < count; i++) {
    const entry = base + 2 + i * 12
    if (entry + 12 > v.byteLength) return
    const tag = readU16(v, entry, le)
    const type = readU16(v, entry + 2, le)
    const num = readU32(v, entry + 4, le)
    const sizes: Record<number, number> = { 1: 1, 2: 1, 3: 2, 4: 4, 5: 8, 7: 1, 9: 4, 10: 8 }
    const unit = sizes[type] ?? 1
    const total = unit * num
    let dataOff = entry + 8
    if (total > 4) dataOff = tiffStart + readU32(v, entry + 8, le)
    if (dataOff + total > v.byteLength) continue

    // 子 IFD 转发
    if (tag === 0x8769 && group === 'IFD0') { parseIfd(v, tiffStart, readU32(v, entry + 8, le), le, 'ExifIFD', out); continue }
    if (tag === 0x8825 && group === 'IFD0' && gpsOut) { parseIfd(v, tiffStart, readU32(v, entry + 8, le), le, 'GPS', gpsOut); continue }

    let value = ''
    let valueKind: ExifItem['valueKind'] = 'text'
    try {
      if (type === 2) {
        // ASCII
        const bytes = new Uint8Array(v.buffer, v.byteOffset + dataOff, Math.min(num, 200))
        value = new TextDecoder('utf-8', { fatal: false }).decode(bytes).replace(/\0+$/, '')
      } else if (type === 3) {
        const vals: number[] = []
        for (let k = 0; k < Math.min(num, 12); k++) vals.push(readU16(v, dataOff + k * 2, le))
        value = vals.join(', ')
      } else if (type === 4) {
        const vals: number[] = []
        for (let k = 0; k < Math.min(num, 12); k++) vals.push(readU32(v, dataOff + k * 4, le))
        value = vals.join(', ')
      } else if (type === 5 || type === 10) {
        // Rational
        const vals: string[] = []
        for (let k = 0; k < Math.min(num, 8); k++) {
          const n = readU32(v, dataOff + k * 8, le)
          const d = readU32(v, dataOff + k * 8 + 4, le)
          vals.push(d === 0 ? `${n}/0` : (n / d).toPrecision(6).replace(/\.?0+$/, ''))
        }
        value = vals.join(', ')
      } else if (type === 7) {
        // 二进制块：只记字节数，渲染文案由页面翻译
        value = String(num)
        valueKind = 'binary'
      } else {
        value = `type${type}`
      }
    } catch { /* 越界等异常按截断处理 */ }

    const name = TAG_NAMES[tag] ?? `tag${tag.toString(16)}`
    if (!value) continue
    out.push({ id: tag, name, value, valueKind, group, sensitive: SENSITIVE_TAGS.has(tag) || group === 'GPS' })
  }
}

/** 解析 JPEG 的 EXIF（含 GPS 与 XMP 存在性）；非 JPEG 或无 EXIF 返回 null */
export function parseExif(buffer: ArrayBuffer): { items: ExifItem[]; hasXmp: boolean } | null {
  const v = new DataView(buffer)
  if (v.byteLength < 4 || v.getUint16(0) !== 0xffd8) return null

  const items: ExifItem[] = []
  const gps: ExifItem[] = []
  let hasXmp = false
  let off = 2
  while (off + 4 < v.byteLength) {
    if (v.getUint8(off) !== 0xff) break
    const marker = v.getUint8(off + 1)
    if (marker === 0xda) break // SOS：后面是压缩数据
    const size = v.getUint16(off + 2)
    if (marker === 0xe1 && size > 8) {
      // EXIF 或 XMP
      const sig = new TextDecoder().decode(new Uint8Array(buffer, off + 4, 6))
      if (sig === 'Exif\0\0') {
        const tiff = off + 10
        const le = v.getUint16(tiff) === 0x4949
        parseIfd(v, tiff, readU32(v, tiff + 4, le), le, 'IFD0', items, gps)
        items.push(...gps)
      } else if (sig.includes('http') || new TextDecoder().decode(new Uint8Array(buffer, off + 4, Math.min(size - 2, 29))).includes('<x:xmpmeta')) {
        hasXmp = true
      }
    } else     if (marker === 0xfe) {
      items.push({ id: -1, name: 'jpegComment', value: new TextDecoder().decode(new Uint8Array(buffer, off + 4, Math.min(size - 2, 120))), group: 'Other', sensitive: true })
    }
    off += 2 + size
  }
  return { items, hasXmp }
}

/** 生成剥离隐私段的新 JPEG 字节：删除 APP1(EXIF/XMP)、其它 APPn、COM，仅保留 APP0/JFIF 与压缩数据 */
export function stripSensitiveSegments(buffer: ArrayBuffer): Uint8Array {
  const v = new DataView(buffer)
  const out: number[] = []
  const push = (b: number) => out.push(b)

  push(0xff); push(0xd8) // SOI
  let off = 2
  while (off + 4 < v.byteLength) {
    if (v.getUint8(off) !== 0xff) break
    const marker = v.getUint8(off + 1)
    if (marker === 0xd8) { off += 2; continue }
    if (marker === 0x01 || (marker >= 0xd0 && marker <= 0xd7)) { push(0xff); push(marker); off += 2; continue }
    const size = v.getUint16(off + 2)
    const keep =
      marker === 0xda || // SOS：连扫描数据整段拷贝后结束
      marker === 0xd9 || // EOI
      marker === 0xc0 || marker === 0xc1 || marker === 0xc2 || marker === 0xc4 || // SOF / DHT
      marker === 0xdb || marker === 0xdd || // DQT / DRI
      marker === 0xe0 // APP0/JFIF
    if (marker === 0xda) {
      // SOS + 熵编码数据直到 EOI
      for (let i = off; i < v.byteLength; i++) push(v.getUint8(i))
      break
    }
    if (keep) {
      for (let i = off; i < off + 2 + size; i++) push(v.getUint8(i))
    }
    off += 2 + size
  }
  return new Uint8Array(out)
}

/** 常用 GPS 十进制转换（度分秒 → 小数度） */
export function gpsToDecimal(dms: string): number {
  const parts = dms.split(',').map((s) => parseFloat(s))
  if (parts.length !== 3 || parts.some((n) => Number.isNaN(n))) return Number.NaN
  return parts[0] + parts[1] / 60 + parts[2] / 3600
}

// PNG 元数据（chunk 结构）：eXIf / tEXt / iTXt / zTXt / tIME

const PNG_SIGNATURE = 0x89504e47

/** 视为敏感、剥离时一并删掉的 PNG meta chunk */
const PNG_META_CHUNKS = new Set(['eXIf', 'tEXt', 'iTXt', 'zTXt', 'tIME'])

/** 解析 PNG 的元数据（eXIf 走 TIFF IFD，文本 chunk 直接读）；非 PNG 返回 null */
export function parsePngMeta(buffer: ArrayBuffer): { items: ExifItem[]; hasExifChunk: boolean } | null {
  const v = new DataView(buffer)
  if (v.byteLength < 8 || v.getUint32(0) !== PNG_SIGNATURE) return null

  const u8 = new Uint8Array(buffer)
  const dec = new TextDecoder()
  const items: ExifItem[] = []
  let hasExifChunk = false
  let off = 8
  while (off + 12 <= v.byteLength) {
    const len = v.getUint32(off)
    const type = dec.decode(u8.subarray(off + 4, off + 8))
    const dataStart = off + 8
    if (dataStart + len + 4 > v.byteLength) break

    if (type === 'eXIf' && len >= 8) {
      // eXIf chunk 的 data 就是完整的 TIFF 头（II*/MM* + IFD），复用 JPEG 的 IFD 解析
      hasExifChunk = true
      const tiff = dataStart
      const le = v.getUint16(tiff) === 0x4949
      const gps: ExifItem[] = []
      parseIfd(v, tiff, readU32(v, tiff + 4, le), le, 'IFD0', items, gps)
      items.push(...gps)
    } else if (type === 'tEXt' || type === 'iTXt') {
      // keyword\0text（iTXt 后面还有压缩标志/语言标签，简单取可读部分）
      const text = dec.decode(u8.subarray(dataStart, dataStart + len))
      const nul = text.indexOf('\0')
      const keyword = nul >= 0 ? text.slice(0, nul) : type
      const value = nul >= 0 ? text.slice(nul + 1).split('\0').pop()!.slice(0, 200) : ''
      if (value) {
        items.push({ id: -2, name: 'pngText', detail: keyword, value, group: 'Other', sensitive: true })
      }
    } else if (type === 'zTXt') {
      const head = dec.decode(u8.subarray(dataStart, Math.min(dataStart + len, dataStart + 80)))
      const keyword = head.split('\0')[0] || type
      items.push({ id: -3, name: 'pngZtxt', detail: keyword, value: String(len), valueKind: 'compressed', group: 'Other', sensitive: true })
    } else if (type === 'tIME' && len >= 7) {
      const year = v.getUint16(dataStart)
      const t = `${year}-${v.getUint8(dataStart + 2)}-${v.getUint8(dataStart + 3)} ${v.getUint8(dataStart + 4)}:${v.getUint8(dataStart + 5)}:${v.getUint8(dataStart + 6)}`
      items.push({ id: -4, name: 'pngModifiedTime', value: t, group: 'Other', sensitive: true })
    } else if (type === 'pHYs' && len >= 9) {
      const ppuX = v.getUint32(dataStart)
      const ppuY = v.getUint32(dataStart + 4)
      const unitKey = v.getUint8(dataStart + 8) === 1 ? 'pixelsPerMeter' : 'unknownUnit'
      items.push({ id: -5, name: 'pngPhysicalResolution', value: '', valueKind: 'ppm', dims: [ppuX, ppuY], unitKey, group: 'Other', sensitive: false })
    }

    off = dataStart + len + 4
  }
  return { items, hasExifChunk }
}

/**
 * 生成剥离元数据的新 PNG 字节：删除 eXIf / tEXt / iTXt / zTXt / tIME chunk。
 * 其余 chunk（IHDR/PLTE/IDAT/IEND…）原样拷贝（数据未动，CRC 无需重算）。
 */
export function stripPngMeta(buffer: ArrayBuffer): Uint8Array {
  const v = new DataView(buffer)
  const u8 = new Uint8Array(buffer)
  const dec = new TextDecoder()
  const out: number[] = []

  // 8 字节签名原样保留
  for (let i = 0; i < 8; i++) out.push(u8[i]!)

  let off = 8
  while (off + 12 <= v.byteLength) {
    const len = v.getUint32(off)
    const type = dec.decode(u8.subarray(off + 4, off + 8))
    const chunkEnd = off + 12 + len // 含 CRC
    if (chunkEnd > v.byteLength) {
      // 结构损坏：保留剩余原始字节，避免产出坏文件
      for (let i = off; i < v.byteLength; i++) out.push(u8[i]!)
      break
    }
    if (!PNG_META_CHUNKS.has(type)) {
      for (let i = off; i < chunkEnd; i++) out.push(u8[i]!)
    }
    off = chunkEnd
  }
  return new Uint8Array(out)
}
