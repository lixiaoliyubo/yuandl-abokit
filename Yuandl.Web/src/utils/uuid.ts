/**
 * UUID 生成器 —— v1 / v4 / v7
 * ----------------------------------------------------------------------------
 * 输出是**随机/随时间变**的（v1 的 node、v4 的随机、v7 的 rand_a/rand_b），
 * 无法逐字节比对 → 判据是**结构验证**：格式（8-4-4-4-12 / 32 字符）、
 * 版本位（第 13 字符：1/4/7）、variant 位（第 17 字符：8/9/a/b）、
 * v7 的时间戳前缀接近当前 Unix 毫秒。
 */

export type UuidVersion = 1 | 4 | 7

/**
 * UUID 版本选项。
 * 🔴 label 用**词条 key** 而非中文原文 —— 这是数据常量，视图层用 `$t()` 取值，
 *    才能随界面语言切换（否则 en-US 下下拉里仍是中文）。
 */
export const UUID_VERSIONS: { labelKey: string; value: UuidVersion }[] = [
  { labelKey: 'pages.uuidGenerator.version1', value: 1 },
  { labelKey: 'pages.uuidGenerator.version4', value: 4 },
  { labelKey: 'pages.uuidGenerator.version7', value: 7 },
]

/** 密码学安全的随机字节（对齐 .NET `RandomNumberGenerator` / `Guid.NewGuid`） */
function randomBytes(length: number): Uint8Array {
  const bytes = new Uint8Array(length)
  crypto.getRandomValues(bytes)
  return bytes
}

/** 16 字节 → UUID 字符串（可选连字符 / 大写） */
function formatUuid(bytes: Uint8Array, hyphens: boolean, uppercase: boolean): string {
  const hex = Array.from(bytes, (b) => b.toString(16).padStart(2, '0')).join('')
  let out = hyphens
    ? `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`
    : hex
  return uppercase ? out.toUpperCase() : out
}

/** UUID v4（随机）—— 对齐 .NET `Guid.NewGuid()` */
function generateV4(): Uint8Array {
  const bytes = randomBytes(16)
  bytes[6] = (bytes[6] & 0x0f) | 0x40 // version 4
  bytes[8] = (bytes[8] & 0x3f) | 0x80 // variant 10xx
  return bytes
}

/** UUID v7（Unix 毫秒时间戳 + 随机）—— 对齐 UuidHelper.GenerateUUIDv7 */
function generateV7(): Uint8Array {
  const bytes = randomBytes(16)
  const timestamp = BigInt(Date.now())

  // 48-bit big-endian Unix 毫秒时间戳（前 6 字节）
  bytes[0] = Number((timestamp >> 40n) & 0xffn)
  bytes[1] = Number((timestamp >> 32n) & 0xffn)
  bytes[2] = Number((timestamp >> 24n) & 0xffn)
  bytes[3] = Number((timestamp >> 16n) & 0xffn)
  bytes[4] = Number((timestamp >> 8n) & 0xffn)
  bytes[5] = Number(timestamp & 0xffn)

  bytes[6] = (bytes[6] & 0x0f) | 0x70 // version 7
  bytes[8] = (bytes[8] & 0x3f) | 0x80 // variant 10xx
  return bytes
}

/**
 * UUID v1（基于时间）—— 对齐 UuidHelper.GenerateTimeBasedGuid。
 * 时间戳是 100ns ticks 自 1582-10-15（Gregorian 历法起点）起，
 * 用 BigInt 计算避免超 2^53 精度丢失。
 */
function generateV1(): Uint8Array {
  const bytes = randomBytes(16)

  const gregorianStartMs = Date.UTC(1582, 9, 15)
  const nowMs = BigInt(Date.now())
  const ticks100ns = (nowMs - BigInt(gregorianStartMs)) * 10000n

  const timeLow = Number(ticks100ns & 0xffffffffn)
  const timeMid = Number((ticks100ns >> 32n) & 0xffffn)
  const timeHi = Number((ticks100ns >> 48n) & 0x0fffn) | 0x1000 // version 1

  bytes[0] = (timeLow >>> 24) & 0xff
  bytes[1] = (timeLow >>> 16) & 0xff
  bytes[2] = (timeLow >>> 8) & 0xff
  bytes[3] = timeLow & 0xff
  bytes[4] = (timeMid >>> 8) & 0xff
  bytes[5] = timeMid & 0xff
  bytes[6] = (timeHi >>> 8) & 0xff
  bytes[7] = timeHi & 0xff

  bytes[8] = (bytes[8] & 0x3f) | 0x80 // variant 10xx（clock_seq_hi）
  // bytes[9] = clock_seq_low（随机）、bytes[10..16] = node（随机，已由 randomBytes 填充）
  return bytes
}

/** 生成指定版本的 UUID（对齐 UuidHelper.GenerateUuid） */
export function generateUuid(version: UuidVersion, hyphens: boolean, uppercase: boolean): string {
  const bytes = version === 1 ? generateV1() : version === 7 ? generateV7() : generateV4()
  return formatUuid(bytes, hyphens, uppercase)
}
