/**
 * worldClock 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 界面文案（标题 / 按钮 / 提示）在本文件；
 * - **城市名**（北京 / Beijing）在 `cities` 下 —— 它随语言变，
 *   故视图按 `zone` 查 `pages.worldClock.cities.*` 取当前语言的写法；
 * - 时区 id（`Asia/Shanghai`）是 IANA 标准值，属技术名词，不翻译。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  title: "世界时钟",
  searchPlaceholder: "搜索 IANA 时区添加，如 Shanghai",
  filterEmpty: "输入关键字过滤（{count} 个时区）",
  add: "添加",
  resetDefault: "恢复默认",
  maxZones: "最多 24 个时区卡片",
  /** 白天 / 夜间标记（emoji 保留） */
  day: "☀ 白天",
  night: "🌙 夜间",
  /** 与基准城市同时（{city} 是基准城市名） */
  offsetSame: "与{city}同时",
  /** 相对基准城市的时差（{city} 是基准城市名，{sign} 是 +/-，{offset} 是 8h / 5h30m） */
  offsetDiff: "{city}{sign}{offset}",
  convTitle: "时差换算（A 时区的墙上时间 → B 时区）",
  convPlaceholder: "YYYY-MM-DD HH:mm，空 = 当前",
  convFormat: "格式：YYYY-MM-DD HH:mm",
  convTip: "正确处理夏令时：按 IANA 规则计算，输入按 A 时区当地墙上时间解释",
  cities: {
    shanghai: "北京",
    hongKong: "中国香港",
    taipei: "中国台北",
    tokyo: "东京",
    singapore: "新加坡",
    newYork: "纽约",
    losAngeles: "洛杉矶",
    london: "伦敦",
    paris: "巴黎",
    sydney: "悉尼",
  },
} as const

const en: PageMessages<typeof zh> = {
  title: "World clock",
  searchPlaceholder: "Search an IANA time zone to add, e.g. Shanghai",
  filterEmpty: "Type to filter ({count} time zones)",
  add: "Add",
  resetDefault: "Restore defaults",
  maxZones: "At most 24 time zone cards",
  day: "☀ Daytime",
  night: "🌙 Night",
  offsetSame: "Same as {city}",
  offsetDiff: "{sign}{offset} vs {city}",
  convTitle: "Time difference conversion (wall time in zone A → zone B)",
  convPlaceholder: "YYYY-MM-DD HH:mm, empty = now",
  convFormat: "Format: YYYY-MM-DD HH:mm",
  convTip: "Daylight saving time is handled correctly: computed by IANA rules, with the input read as local wall time in zone A",
  cities: {
    shanghai: "Beijing",
    hongKong: "Hong Kong",
    taipei: "Taipei",
    tokyo: "Tokyo",
    singapore: "Singapore",
    newYork: "New York",
    losAngeles: "Los Angeles",
    london: "London",
    paris: "Paris",
    sydney: "Sydney",
  },
}

export default { zh, en }
