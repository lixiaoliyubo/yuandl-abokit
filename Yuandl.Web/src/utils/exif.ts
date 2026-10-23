/**
 * JPEG EXIF 解析与隐私清除（纯前端，无依赖）：
 * - 解析 APP1/Exif IFD0 + ExifIFD 常用标签（相机/时间/GPS/朝向等）+ XMP 摘要
 * - 产出「剥离敏感段后的新 JPEG 字节」：删除全部 APPn（除 APP0/JFIF）与 APP1-XMP、COM 注释段
 * 解析失败（非 JPEG / 无 EXIF）安全返回空 Map，绝不抛异常。
 */

export interface ExifItem {
  id: number
  name: string
  value: string
  group: 'IFD0' | 'ExifIFD' | 'GPS' | 'Other'
  sensitive: boolean
}

const TAG_NAMES: Record<number, string> = {
  // IFD0
  0x010f: '相机制造商', 0x0110: '相机型号', 0x0131: '软件', 0x013b: '作者',
  0x8298: '版权', 0x0112: '方向', 0x011a: 'X 分辨率', 0x011b: 'Y 分辨率',
  0x0128: '分辨率单位', 0x8769: 'Exif 子 IFD', 0x8825: 'GPS 子 IFD',
  0x010e: '图像描述', 0x0213: 'YCbCr 定位', 0x4746: '_ranking',
  // ExifIFD
  0x9003: '原始拍摄时间', 0x9004: '数字化时间', 0x0132: '修改时间',
  0x829a: '曝光时间', 0x829d: '光圈值', 0x8827: 'ISO 感光度',
  0x920a: '焦距', 0xa405: '等效焦距', 0xa432: '镜头信息',
  0x9209: '闪光灯', 0xa002: ' Exif 宽度', 0xa003: 'Exif 高度',
  0x9286: '用户注释', 0xa430: '相机属主', 0xa433: '固件版本',
  0x927c: 'MakerNote', 0xa420: '图像唯一 ID',
  // GPS
  0x0001: 'GPS 纬度参考', 0x0002: 'GPS 纬度', 0x0003: 'GPS 经度参考',
  0x0004: 'GPS 经度', 0x0006: 'GPS 海拔', 0x0007: 'GPS 时间', 0x0012: 'GPS 卫星图', 0x001d: 'GPS GPSDop',
}

const SENSITIVE = new Set(['作者', '版权', '相机属主', '用户注释', '图像描述', '图像唯一 ID', '软件', 'GPS 纬度', 'GPS 经度', 'GPS 海拔', 'GPS 时间', 'GPS 纬度参考', 'GPS 经度参考', 'MakerNote'])

function readU16(v: DataView, o: number, le: boolean): number { return v.getUint16(o, le) }
function readU32(v: DataView, o: number, le: boolean): number { return v.getUint32(o, le) }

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
        value = `<${num} 字节二进制>`
      } else {
        value = `type${type}`
      }
    } catch { /* 越界等异常按截断处理 */ }

    const name = TAG_NAMES[tag] ?? `Tag 0x${tag.toString(16)}`
    if (!value) continue
    out.push({ id: tag, name, value, group, sensitive: SENSITIVE.has(name) || group === 'GPS' })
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
    } else if (marker === 0xfe) {
      items.push({ id: -1, name: 'JPEG 注释(COM)', value: new TextDecoder().decode(new Uint8Array(buffer, off + 4, Math.min(size - 2, 120))), group: 'Other', sensitive: true })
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
