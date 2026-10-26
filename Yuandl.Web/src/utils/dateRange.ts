/**
 * 日期区间 / 工作日 / 推算
 * ----------------------------------------------------------------------------
 * 全部用「本地日期 + 纯整数运算」，不引 dayjs：
 *   · 只做日期（year/month/day）粒度，不涉及时刻与时区，`Date` 的时区陷阱不适用；
 *   · 但**构造 Date 一律用 `new Date(y, m, d)`**（本地午夜），不用 `new Date('2024-01-01')`
 *     —— 后者按 UTC 解析，东八区会退到前一天。
 *
 * ## 为什么月差要单独写
 * 天数差直接 `(b - a) / 86400000` 就够（同为本地的午夜，夏令时切换会有 ±1 小时误差，
 * 用 `Math.round` 兜住）。但「相差几个月」没有唯一定义：1 月 31 日到 2 29 日算不算一个月？
 * 这里采用「**满月计数**」：累加到「不满一个自然月为止」，再要求剩余天数 ≥ 0，
 * 是最符合人直觉的口径（不足月不算）。
 *
 * ## 工作日
 * 只跳周六周日，**不含法定节假日**（那需要每年更新的数据表，且中国有调休）。
 * 调休可在页面上用「额外排除日期」手动补，这比内置一份会过期的表更可靠。
 */

/* -------------------------------------------------------------------------- */
/* 类型                                                                        */
/* -------------------------------------------------------------------------- */

/** 纯日期（无时区） */
export interface PlainDate {
  year: number
  month: number
  /** 1–12 */
  day: number
}

/** 两个日期之间的各项差 */
export interface DateDistance {
  /** 日历天数（b − a），可为负 */
  days: number
  /** 周数（向下取整）+ 余天数 */
  weeks: number
  weeksRemainder: number
  /** 满月数 + 余天数 */
  months: number
  monthsRemainder: number
  /** 整周差（对齐到周一起算，可为负的绝对值） */
  weekDiff: number
  /** 满年数 + 余月数 + 余天数 */
  years: number
  yearsMonths: number
  yearsDays: number
  /** 两个日期各自是周几（1=周一 … 7=周日） */
  weekdayA: number
  weekdayB: number
  /** 区间内（含首尾）的工作日 / 周末天数 */
  workdays: number
  weekends: number
  /** 两个日期是否落在同一周 / 同一年 / 同一月 */
  sameWeek: boolean
  sameMonth: boolean
  sameYear: boolean
  /** 区间覆盖的季度列表，如 `2024Q1–2024Q2` */
  quarters: string[]
}

/** 加 N 天 / 工作日后推算的结果 */
export interface DateShiftResult {
  /** 推算出的目标日期 */
  target: PlainDate
  /** 中间经过的工作日数（加工作日时用于核对） */
  workdaysCrossed: number
  /** 目标日期是周几 */
  weekday: number
  /** 是否因为输入不合法而未计算 */
  ok: boolean
}

/* -------------------------------------------------------------------------- */
/* 基础换算                                                                    */
/* -------------------------------------------------------------------------- */

const MS_PER_DAY = 86_400_000

/**
 * 星期名的**词条 key**（索引 1–7，对应周一…周日）。
 *
 * 🔴 存 key 而不是字面量 —— 星期名要跟着语言走，页面用 `t(key)` 取值。
 */
export const WEEKDAY_LABEL_KEYS = [
  '',
  'pages.dateCalc.weekdays.mon',
  'pages.dateCalc.weekdays.tue',
  'pages.dateCalc.weekdays.wed',
  'pages.dateCalc.weekdays.thu',
  'pages.dateCalc.weekdays.fri',
  'pages.dateCalc.weekdays.sat',
  'pages.dateCalc.weekdays.sun',
] as const

/** 构造本地 Date（月份 1–12 入参，内部转 0–11） */
export function toDate(value: PlainDate): Date {
  return new Date(value.year, value.month - 1, value.day)
}

/** 从 Date 取纯日期 */
export function fromDate(date: Date): PlainDate {
  return { year: date.getFullYear(), month: date.getMonth() + 1, day: date.getDate() }
}

/** 今天（本地） */
export function today(): PlainDate {
  return fromDate(new Date())
}

/** ISO 周几：1=周一 … 7=周日 */
export function weekdayOf(value: PlainDate): number {
  const day = toDate(value).getDay()
  return day === 0 ? 7 : day
}

/** `yyyy-MM-dd` 格式化（补零） */
export function formatDate(value: PlainDate): string {
  const month = String(value.month).padStart(2, '0')
  const day = String(value.day).padStart(2, '0')
  return `${value.year}-${month}-${day}`
}

/**
 * 当地语言的日期长格式（如「2024 年 1 月 1 日」/「January 1, 2024」）。
 *
 * 🔴 传 `locale` 参数（由组件传**响应式**的 `locale.value`）——
 *    模块级放 locale 变量会导致切语言不刷新。
 */
export function formatDateLocalized(value: PlainDate, locale: string): string {
  const date = new Date(value.year, value.month - 1, value.day)
  return date.toLocaleDateString(locale, { year: 'numeric', month: 'long', day: 'numeric' })
}

/**
 * 解析 `yyyy-MM-dd` / `yyyy/MM/dd` / `yyyyMMdd`。
 * 解析失败返回 `null`；同时校验日期真实存在（`2024-02-31` 会被拒）。
 */
export function parseDate(input: string): PlainDate | null {
  const text = input.trim()
  if (!text) {
    return null
  }
  const match =
    /^(\d{4})[-/.](\d{1,2})[-/.](\d{1,2})$/.exec(text) ?? /^(\d{4})(\d{2})(\d{2})$/.exec(text)
  if (!match) {
    return null
  }
  const year = Number(match[1])
  const month = Number(match[2])
  const day = Number(match[3])
  if (month < 1 || month > 12 || day < 1 || day > 31) {
    return null
  }
  const probe = new Date(year, month - 1, day)
  // 溢出校验：2 月 31 日会被 Date 静默滚到 3 月 2 日
  if (probe.getFullYear() !== year || probe.getMonth() + 1 !== month || probe.getDate() !== day) {
    return null
  }
  return { year, month, day }
}

/** 闰年 */
export function isLeapYear(year: number): boolean {
  return (year % 4 === 0 && year % 100 !== 0) || year % 400 === 0
}

/** 该月天数 */
export function daysInMonth(year: number, month: number): number {
  if (month === 2) {
    return isLeapYear(year) ? 29 : 28
  }
  return [31, 0, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31][month - 1] ?? 30
}

/** 年内第几天（1 基） */
export function dayOfYear(value: PlainDate): number {
  let total = value.day
  for (let month = 1; month < value.month; month++) {
    total += daysInMonth(value.year, month)
  }
  return total
}

/** 季度（1–4） */
export function quarterOf(value: PlainDate): number {
  return Math.floor((value.month - 1) / 3) + 1
}

/** 日期加减天数 */
export function addDays(value: PlainDate, days: number): PlainDate {
  const date = toDate(value)
  date.setDate(date.getDate() + days)
  return fromDate(date)
}

/** 日期加减月数；目标月天数不足时钳到当月最后一天（1 月 31 日 +1 月 → 2 月 28/29 日） */
export function addMonths(value: PlainDate, months: number): PlainDate {
  const totalMonth = value.year * 12 + (value.month - 1) + months
  const year = Math.floor(totalMonth / 12)
  const month = (totalMonth % 12) + 1
  const day = Math.min(value.day, daysInMonth(year, month))
  return { year, month, day }
}

/** 日期加减年数（2 月 29 日 +1 年 → 2 月 28 日） */
export function addYears(value: PlainDate, years: number): PlainDate {
  return addMonths(value, years * 12)
}

/* -------------------------------------------------------------------------- */
/* 日期间隔                                                                    */
/* -------------------------------------------------------------------------- */

/** 日历天数差（b − a），用四舍五入吃掉夏令时的 ±1 小时 */
export function diffDays(a: PlainDate, b: PlainDate): number {
  return Math.round((toDate(b).getTime() - toDate(a).getTime()) / MS_PER_DAY)
}

/** 是否为工作日（只跳周末，不含法定节假日） */
export function isWorkday(value: PlainDate): boolean {
  const day = weekdayOf(value)
  return day >= 1 && day <= 5
}

/**
 * 区间内工作日 / 周末天数，含首尾。
 * 用「整周 × 5 + 余数」算，而不是逐日遍历 —— 跨 10 年的区间也是常数时间。
 */
export function countWorkdays(a: PlainDate, b: PlainDate): { workdays: number; weekends: number; total: number } {
  let start = a
  let end = b
  let sign = 1
  if (diffDays(a, b) < 0) {
    start = b
    end = a
    sign = -1
  }
  const total = diffDays(start, end) + 1
  const fullWeeks = Math.floor(total / 7)
  let workdays = fullWeeks * 5
  const remainder = total % 7
  let weekday = weekdayOf(start)
  for (let i = 0; i < remainder; i++) {
    if (weekday <= 5) {
      workdays++
    }
    weekday = weekday === 7 ? 1 : weekday + 1
  }
  // 区间方向不影响「有几天在工作日」这一事实，故 a/b 谁前谁后都返回同一结果
  void sign
  return { workdays, weekends: total - workdays, total }
}

/**
 * 完整的区间描述。
 * `exclude` 用于扣掉法定节假日 / 调休补班之外的自定义日期（`yyyy-MM-dd` 集合）。
 */
export function distance(a: PlainDate, b: PlainDate, exclude: Set<string> = new Set()): DateDistance {
  const days = diffDays(a, b)
  const [early, late] = days >= 0 ? [a, b] : [b, a]

  // 满月 / 满年：逐级累加，超出就回退
  let years = late.year - early.year
  let months = late.month - early.month
  let remDays = late.day - early.day
  if (remDays < 0) {
    months--
    const prevMonth = addMonths({ year: late.year, month: late.month, day: 1 }, -1)
    remDays += daysInMonth(prevMonth.year, prevMonth.month)
  }
  if (months < 0) {
    years--
    months += 12
  }
  if (years < 0) {
    years = 0
    months = 0
    remDays = Math.abs(days)
  }

  // 月差单独算（只到月粒度，不带年）
  const totalMonths = years * 12 + months
  const monthAnchor = addMonths(early, totalMonths)
  const monthRemainder = diffDays(monthAnchor, late)

  const base = countWorkdays(a, b)
  let workdays = base.workdays
  if (exclude.size > 0) {
    for (const key of exclude) {
      const parsed = parseDate(key)
      if (!parsed) {
        continue
      }
      const inRange = diffDays(early, parsed) >= 0 && diffDays(parsed, late) >= 0
      if (!inRange) {
        continue
      }
      // 落在周末的排除日不影响工作日计数
      if (isWorkday(parsed)) {
        workdays--
      }
    }
  }

  const absDays = Math.abs(days)

  // 周差：先对齐到周一再算整周，避免「周四→下周三」被算成 1 周差 1 天
  const weekAnchor = weekStart(early)
  const weekDiff = Math.floor(diffDays(weekAnchor, weekStart(late)) / 7)

  return {
    days,
    weeks: Math.floor(absDays / 7),
    weeksRemainder: absDays % 7,
    months: totalMonths,
    monthsRemainder: monthRemainder,
    years,
    yearsMonths: months,
    yearsDays: remDays,
    weekdayA: weekdayOf(a),
    weekdayB: weekdayOf(b),
    workdays,
    weekends: base.weekends,
    weekDiff,
    sameWeek: weekDiff === 0,
    sameMonth: a.year === b.year && a.month === b.month,
    sameYear: a.year === b.year,
    quarters: listQuarters(early, late),
  }
}

/** 该日期所在周的周一 */
export function weekStart(value: PlainDate): PlainDate {
  const weekday = weekdayOf(value)
  return addDays(value, 1 - weekday)
}

/** 该日期所在周的周日 */
export function weekEnd(value: PlainDate): PlainDate {
  return addDays(weekStart(value), 6)
}

/** 区间覆盖的季度列表（最多列 24 个，超出的用省略号收尾） */
export function listQuarters(from: PlainDate, to: PlainDate): string[] {
  const result: string[] = []
  let cursor = { year: from.year, month: quarterOf(from) * 3 - 2, day: 1 }
  const endKey = to.year * 4 + quarterOf(to)
  while (cursor.year * 4 + quarterOf(cursor) <= endKey) {
    result.push(`${cursor.year}Q${quarterOf(cursor)}`)
    if (result.length >= 24) {
      result.push('…')
      break
    }
    cursor = addMonths(cursor, 3)
  }
  return result
}

/* -------------------------------------------------------------------------- */
/* 工作日推算                                                                  */
/* -------------------------------------------------------------------------- */

/**
 * 加 N 个工作日（N 可为负）。
 *
 * 算法不是「天数 + 溢出后按周补偿」，而是逐日推进 + 跳周末。
 * 表面上看慢，但 N 一般在几百以内，逐日推进最不容易出错，且能正确处理
 * 起点本身是周末的情况（起算点落在周末时不消耗 N）。
 */
export function addWorkdays(value: PlainDate, count: number, exclude: Set<string> = new Set()): DateShiftResult {
  if (!Number.isFinite(count)) {
    return { target: value, workdaysCrossed: 0, weekday: weekdayOf(value), ok: false }
  }
  const step = count >= 0 ? 1 : -1
  let remaining = Math.abs(Math.trunc(count))
  let cursor = value
  let crossed = 0
  // 上限保护：极端输入（如 100 万个工作日 ≈ 3800 年）不至于卡死界面
  const maxIterations = Math.min(4_000_000, Math.abs(Math.trunc(count)) * 3 + 14)
  let guard = 0

  while (remaining > 0 && guard < maxIterations) {
    cursor = addDays(cursor, step)
    guard++
    if (!isWorkday(cursor)) {
      continue
    }
    if (exclude.size > 0 && exclude.has(formatDate(cursor))) {
      continue
    }
    remaining--
    crossed++
  }

  return { target: cursor, workdaysCrossed: crossed, weekday: weekdayOf(cursor), ok: true }
}

/** 第 N 个某星期几（如「2024 年第 10 个周五」），用于算复活节之类的场景 */
export function nthWeekday(year: number, month: number, weekday: number, nth: number): PlainDate | null {
  if (nth < 1) {
    return null
  }
  const first: PlainDate = { year, month, day: 1 }
  const offset = (weekday - weekdayOf(first) + 7) % 7
  const day = 1 + offset + (nth - 1) * 7
  if (day > daysInMonth(year, month)) {
    return null
  }
  return { year, month, day }
}

/* -------------------------------------------------------------------------- */
/* 生日 / 年龄                                                                 */
/* -------------------------------------------------------------------------- */

/** 周岁 + 下次生日的天数（2 月 29 日出生按 2 月 28 日过） */
export function ageInfo(birth: PlainDate, at: PlainDate): {
  years: number
  daysToNext: number
  next: PlainDate
  zodiac: string
  constellation: string
  dayOfYear: number
  /** 出生那天是周几 */
  weekday: number
} {
  let years = at.year - birth.year
  const beforeBirthday = at.month < birth.month || (at.month === birth.month && at.day < birth.day)
  if (beforeBirthday) {
    years--
  }
  let next: PlainDate = { year: at.year, month: birth.month, day: Math.min(birth.day, daysInMonth(at.year, birth.month)) }
  if (diffDays(at, next) < 0) {
    const nextYear = at.year + 1
    next = { year: nextYear, month: birth.month, day: Math.min(birth.day, daysInMonth(nextYear, birth.month)) }
  }
  return {
    years,
    daysToNext: diffDays(at, next),
    next,
    zodiac: zodiacOf(birth.year),
    constellation: constellationOf(birth.month, birth.day),
    dayOfYear: dayOfYear(birth),
    weekday: weekdayOf(birth),
  }
}

/** 生肖的**词条 key**（按农历年近似：以当年立春为界的细节不处理，这里按公历年展示） */
const ZODIAC_LABEL_KEYS = [
  'pages.dateCalc.zodiac.rat',
  'pages.dateCalc.zodiac.ox',
  'pages.dateCalc.zodiac.tiger',
  'pages.dateCalc.zodiac.rabbit',
  'pages.dateCalc.zodiac.dragon',
  'pages.dateCalc.zodiac.snake',
  'pages.dateCalc.zodiac.horse',
  'pages.dateCalc.zodiac.goat',
  'pages.dateCalc.zodiac.monkey',
  'pages.dateCalc.zodiac.rooster',
  'pages.dateCalc.zodiac.dog',
  'pages.dateCalc.zodiac.pig',
] as const

/** 生肖（返回**词条 key**，页面用 `t(key)` 取本地化名称） */
export function zodiacOf(year: number): string {
  // 公元 4 年为鼠年，(year - 4) % 12 即索引
  const index = ((year - 4) % 12 + 12) % 12
  return ZODIAC_LABEL_KEYS[index]
}

const CONSTELLATIONS: Array<{ labelKey: string; from: [number, number]; to: [number, number] }> = [
  { labelKey: 'pages.dateCalc.constellation.capricorn', from: [12, 22], to: [1, 19] },
  { labelKey: 'pages.dateCalc.constellation.aquarius', from: [1, 20], to: [2, 18] },
  { labelKey: 'pages.dateCalc.constellation.pisces', from: [2, 19], to: [3, 20] },
  { labelKey: 'pages.dateCalc.constellation.aries', from: [3, 21], to: [4, 19] },
  { labelKey: 'pages.dateCalc.constellation.taurus', from: [4, 20], to: [5, 20] },
  { labelKey: 'pages.dateCalc.constellation.gemini', from: [5, 21], to: [6, 21] },
  { labelKey: 'pages.dateCalc.constellation.cancer', from: [6, 22], to: [7, 22] },
  { labelKey: 'pages.dateCalc.constellation.leo', from: [7, 23], to: [8, 22] },
  { labelKey: 'pages.dateCalc.constellation.virgo', from: [8, 23], to: [9, 22] },
  { labelKey: 'pages.dateCalc.constellation.libra', from: [9, 23], to: [10, 23] },
  { labelKey: 'pages.dateCalc.constellation.scorpio', from: [10, 24], to: [11, 22] },
  { labelKey: 'pages.dateCalc.constellation.sagittarius', from: [11, 23], to: [12, 21] },
]

/** 星座（返回**词条 key**，页面用 `t(key)` 取本地化名称） */
export function constellationOf(month: number, day: number): string {
  const key = month * 100 + day
  for (const item of CONSTELLATIONS) {
    const from = item.from[0] * 100 + item.from[1]
    const to = item.to[0] * 100 + item.to[1]
    if (from <= to) {
      if (key >= from && key <= to) {
        return item.labelKey
      }
    } else if (key >= from || key <= to) {
      // 摩羯座跨年
      return item.labelKey
    }
  }
  return '—'
}

/* -------------------------------------------------------------------------- */
/* 快捷区间                                                                    */
/* -------------------------------------------------------------------------- */

/** 常用区间预设，返回 [起点, 终点] */
export function quickRange(
  kind: 'today' | 'yesterday' | 'this-week' | 'last-week' | 'this-month' | 'last-month' | 'this-year' | 'last-30' | 'last-7' | 'quarter',
  now: PlainDate = today(),
): [PlainDate, PlainDate] {
  switch (kind) {
    case 'today':
      return [now, now]
    case 'yesterday': {
      const d = addDays(now, -1)
      return [d, d]
    }
    case 'this-week':
      return [weekStart(now), weekEnd(now)]
    case 'last-week': {
      const start = addDays(weekStart(now), -7)
      return [start, addDays(start, 6)]
    }
    case 'this-month':
      return [{ year: now.year, month: now.month, day: 1 }, { year: now.year, month: now.month, day: daysInMonth(now.year, now.month) }]
    case 'last-month': {
      const prev = addMonths({ year: now.year, month: now.month, day: 1 }, -1)
      return [prev, { year: prev.year, month: prev.month, day: daysInMonth(prev.year, prev.month) }]
    }
    case 'this-year':
      return [{ year: now.year, month: 1, day: 1 }, { year: now.year, month: 12, day: 31 }]
    case 'last-7':
      return [addDays(now, -6), now]
    case 'last-30':
      return [addDays(now, -29), now]
    case 'quarter': {
      const q = quarterOf(now)
      const startMonth = (q - 1) * 3 + 1
      return [
        { year: now.year, month: startMonth, day: 1 },
        { year: now.year, month: startMonth + 2, day: daysInMonth(now.year, startMonth + 2) },
      ]
    }
    default:
      return [now, now]
  }
}
