/**
 * 最小 ZIP 打包（store 模式，不压缩）
 * ----------------------------------------------------------------------------
 * 为什么自己写而不用 jszip：
 *   1. 只需要"把几张图打进一个 zip"，jszip 的流式/加密/读 zip 全用不上；
 *   2. 引入一个 ~100KB 的依赖只为了拼几个本地头，不划算；
 *   3. 图片本身已经是压缩数据，再套 deflate 几乎不减小体积、只多花 CPU
 *      —— 所以用 **store（method = 0）** 是正确选择，不是偷懒。
 *
 * 输出是标准 ZIP（本地文件头 + 中央目录 + 结束记录），
 * Windows 资源管理器、macOS 归档工具、7-Zip 都能直接打开。
 *
 * 结构（PKWARE APPNOTE 6.3）：
 *   [本地文件头][文件名][数据]…  →  [中央目录项][文件名]…  →  [EOCD]
 * CRC32 必须正确，否则解压会报"数据损坏"。
 */

/** CRC32 查表（多项式 0xEDB88320，与 zip 规范一致） */
const CRC_TABLE = (() => {
  const table = new Uint32Array(256)
  for (let i = 0; i < 256; i++) {
    let value = i
    for (let bit = 0; bit < 8; bit++) {
      value = value & 1 ? 0xedb88320 ^ (value >>> 1) : value >>> 1
    }
    table[i] = value >>> 0
  }
  return table
})()

/** 计算 CRC32 */
export function crc32(bytes: Uint8Array): number {
  let crc = 0xffffffff
  for (let i = 0; i < bytes.length; i++) {
    crc = CRC_TABLE[(crc ^ bytes[i]) & 0xff] ^ (crc >>> 8)
  }
  return (crc ^ 0xffffffff) >>> 0
}

/** DOS 时间/日期（zip 用的老式格式） */
function dosDateTime(date: Date): { time: number; date: number } {
  const time = ((date.getHours() & 0x1f) << 11) | ((date.getMinutes() & 0x3f) << 5) | ((date.getSeconds() / 2) & 0x1f)
  const dateValue = (((date.getFullYear() - 1980) & 0x7f) << 9) | (((date.getMonth() + 1) & 0x0f) << 5) | (date.getDate() & 0x1f)
  return { time, date: dateValue }
}

/** 待打包的一项 */
export interface ZipEntry {
  /** 包内路径（可用 `/` 分目录） */
  name: string
  data: Uint8Array
}

/**
 * 打包成 ZIP。
 *
 * @param entries 文件列表
 * @returns       ZIP 的 Blob（`application/zip`）
 */
export function createZip(entries: ZipEntry[]): Blob {
  const encoder = new TextEncoder()
  const { time, date } = dosDateTime(new Date())

  const chunks: Uint8Array[] = []
  const centralRecords: Uint8Array[] = []
  let offset = 0

  for (const entry of entries) {
    const nameBytes = encoder.encode(entry.name)
    const crc = crc32(entry.data)
    const size = entry.data.length

    // ---- 本地文件头（30 字节 + 文件名）----
    const local = new Uint8Array(30 + nameBytes.length)
    const localView = new DataView(local.buffer)
    localView.setUint32(0, 0x04034b50, true) // PK\x03\x04
    localView.setUint16(4, 20, true) // 解压所需版本 2.0
    localView.setUint16(6, 0x0800, true) // 通用标志：bit 11 = UTF-8 文件名
    localView.setUint16(8, 0, true) // 压缩方法：0 = store
    localView.setUint16(10, time, true)
    localView.setUint16(12, date, true)
    localView.setUint32(14, crc, true)
    localView.setUint32(18, size, true) // 压缩后大小
    localView.setUint32(22, size, true) // 原始大小
    localView.setUint16(26, nameBytes.length, true)
    localView.setUint16(28, 0, true) // 扩展字段长度
    local.set(nameBytes, 30)

    chunks.push(local, entry.data)

    // ---- 中央目录项（46 字节 + 文件名）----
    const central = new Uint8Array(46 + nameBytes.length)
    const centralView = new DataView(central.buffer)
    centralView.setUint32(0, 0x02014b50, true) // PK\x01\x02
    centralView.setUint16(4, 20, true) // 创建版本
    centralView.setUint16(6, 20, true) // 解压所需版本
    centralView.setUint16(8, 0x0800, true) // 同上 UTF-8
    centralView.setUint16(10, 0, true) // store
    centralView.setUint16(12, time, true)
    centralView.setUint16(14, date, true)
    centralView.setUint32(16, crc, true)
    centralView.setUint32(20, size, true)
    centralView.setUint32(24, size, true)
    centralView.setUint16(28, nameBytes.length, true)
    centralView.setUint16(30, 0, true) // 扩展字段
    centralView.setUint16(32, 0, true) // 注释长度
    centralView.setUint16(34, 0, true) // 起始磁盘
    centralView.setUint16(36, 0, true) // 内部属性
    centralView.setUint32(38, 0, true) // 外部属性
    centralView.setUint32(42, offset, true) // 本地头偏移
    central.set(nameBytes, 46)
    centralRecords.push(central)

    offset += local.length + size
  }

  const centralSize = centralRecords.reduce((sum, record) => sum + record.length, 0)

  // ---- 中央目录结束记录（22 字节）----
  const end = new Uint8Array(22)
  const endView = new DataView(end.buffer)
  endView.setUint32(0, 0x06054b50, true) // PK\x05\x06
  endView.setUint16(4, 0, true) // 当前磁盘号
  endView.setUint16(6, 0, true) // 中央目录起始磁盘
  endView.setUint16(8, entries.length, true) // 本磁盘条目数
  endView.setUint16(10, entries.length, true) // 总条目数
  endView.setUint32(12, centralSize, true)
  endView.setUint32(16, offset, true) // 中央目录偏移
  endView.setUint16(20, 0, true) // 注释长度

  // Blob 接受 Uint8Array 段数组；分片避免大数组一次拷贝
  const parts: BlobPart[] = [...chunks, ...centralRecords, end].map((chunk) => chunk as unknown as BlobPart)
  return new Blob(parts, { type: 'application/zip' })
}
