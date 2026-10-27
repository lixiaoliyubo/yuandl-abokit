/**
 * dateCalc 页的词条（中文 / English 成对）。
 *
 * 🔴 与其它页面一样：两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 * 🔴 **星期名 / 生肖 / 星座** 由 `utils/dateRange.ts` 以**词条 key** 的形式返回
 *    （`WEEKDAY_LABEL_KEYS` / `zodiacOf()` / `constellationOf()`），
 *    页面用 `t(key)` 取本地化名称。
 *
 * 🔴 **列表分隔符**按 locale 分支：中文「、」/ 英文「, 」
 *    （见 `DateCalcView.vue` 的 `listSeparator`）。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  // ---- 星期名（utils/dateRange.ts 的 WEEKDAY_LABEL_KEYS 指向这里）----
  weekdays: {
    mon: "周一",
    tue: "周二",
    wed: "周三",
    thu: "周四",
    fri: "周五",
    sat: "周六",
    sun: "周日",
  },

  // ---- 生肖（utils/dateRange.ts 的 ZODIAC_LABEL_KEYS 指向这里）----
  zodiac: {
    rat: "鼠",
    ox: "牛",
    tiger: "虎",
    rabbit: "兔",
    dragon: "龙",
    snake: "蛇",
    horse: "马",
    goat: "羊",
    monkey: "猴",
    rooster: "鸡",
    dog: "狗",
    pig: "猪",
  },

  // ---- 星座（utils/dateRange.ts 的 CONSTELLATIONS 指向这里）----
  constellation: {
    capricorn: "摩羯座",
    aquarius: "水瓶座",
    pisces: "双鱼座",
    aries: "白羊座",
    taurus: "金牛座",
    gemini: "双子座",
    cancer: "巨蟹座",
    leo: "狮子座",
    virgo: "处女座",
    libra: "天秤座",
    scorpio: "天蝎座",
    sagittarius: "射手座",
  },

  // ---- 区间计算 ----
  rangeTitle: "区间计算",
  startIsToday: "开始=今天",
  endIsToday: "结束=今天",
  swap: "对调",
  copyResult: "复制结果",
  rangeResultLabel: "区间结果",
  labelStart: "开始",
  labelEnd: "结束",
  labelQuick: "快捷",
  invalidStart: "开始日期格式不对，应为 yyyy-MM-dd",
  invalidEnd: "结束日期格式不对，应为 yyyy-MM-dd",

  // ---- 快捷区间 ----
  quickToday: "今天",
  quickYesterday: "昨天",
  quickThisWeek: "本周",
  quickLastWeek: "上周",
  quickThisMonth: "本月",
  quickLastMonth: "上月",
  quickQuarter: "本季度",
  quickThisYear: "今年",
  quickLast7: "近 7 天",
  quickLast30: "近 30 天",

  // ---- 日期描述（describeDate）----
  dayOfYearLabel: "第 {days} 天",
  leapYear: "闰年",
  commonYear: "平年",

  // ---- 区间结果卡 ----
  cardCalendarDays: "日历天数",
  cardWorkdays: "工作日",
  cardWeekends: "周末",
  cardFullWeeks: "整周",
  cardFullMonths: "满月",
  cardFullYears: "满年",
  unitDay: "天",
  unitWeek: "周",
  unitMonth: "个月",
  unitYear: "年",
  unitYearOld: "岁",
  cardCalendarDaysSub: "含首尾共 {days} 天",
  cardWorkdaysSub: "跳过周末，不含法定节假日",
  cardWorkdaysSubExcluded: "跳过周末，已排除 {days} 天",
  cardWeekendsSub: "周六 + 周日",
  cardFullMonthsSub: "余 {days} 天",
  cardFullYearsSub: "{months} 个月 {days} 天",

  // ---- 区间明细 ----
  descRange: "区间",
  descOrder: "顺序",
  descOrderNormal: "正常（开始早于结束）",
  descOrderReversed: "输入顺序与时间先后相反，展示已自动对齐",
  descQuarters: "覆盖季度",
  descSamePeriod: "同期判定",
  sameWeek: "同一周",
  crossWeek: "跨周",
  sameMonth: "同一月",
  crossMonth: "跨月",
  sameYear: "同一年",
  crossYear: "跨年",

  // ---- 排除日期 ----
  labelExclude: "排除",
  excludePlaceholder: "法定节假日，一行一个 yyyy-MM-dd（用于从工作日里扣掉）",
  workdaysHint: "「工作日」只跳过周六周日，不含法定节假日 —— 节假日要每年更新的数据表，中国还有调休补班，内置一份必然过期。把当年的节假日贴进上面的「排除」，算出来的才是真实工作日。",

  // ---- 日期推算 ----
  shiftTitle: "日期推算",
  copyDate: "复制日期",
  targetDateLabel: "目标日期",
  labelBaseDate: "基准日",
  unitMonthShort: "月",
  shiftExcludePlaceholder: "要跳过的节假日，一行一个 yyyy-MM-dd",
  shiftCrossedWorkdays: "跨过 {count} 个工作日",
  shiftDiffDays: "相差 {count} 个日历日",
  shiftHint: "加月 / 加年时，目标月天数不足会钳到月末（1 月 31 日 +1 月 = 2 月 28 或 29 日）。加工作日时起点落在周末不消耗额度，从下一个工作日开始数。",

  // ---- 年龄 / 生日 ----
  ageTitle: "年龄 / 生日",
  setToday: "设为今天",
  labelBirthDate: "出生日期",
  cardYearsOld: "周岁",
  cardYearsOldSub: "按公历生日计算",
  cardNextBirthday: "距下次生日",
  cardZodiac: "生肖",
  cardZodiacSub: "按公历年近似",
  cardConstellation: "星座",
  cardConstellationSub: "按公历日期",
  cardDayOfYear: "当年第几天",
  cardDayOfYearSub: "出生那年的序号",
  cardBirthWeekday: "出生星期",
  ageEmpty: "填一个 yyyy-MM-dd 出生日期",

  // ---- 速查 ----
  refTitle: "速查",
  refMonthDays: "本月天数",
  refThisYear: "本年",
  refLeapYear: "闰年 366 天",
  refCommonYear: "平年 365 天",
  refDaysPassed: "已过 {days} 天",
  refQuarterLeft: "本季度剩余",
  refYearLeft: "本年度剩余",
  refWorkdays: "{count} 个工作日",
  refWorkdaysWithDays: "{count} 个工作日（{days} 个日历日）",

  // ---- 提示消息 ----
  contentLabel: "内容",
  copied: "{label}已复制",
  copyFailed: "复制失败：{msg}",

  // ---- 复制摘要（summary）----
  summaryRange: "区间：{start} → {end}",
  summaryRangeSorted: "区间：{start} → {end}（已按先后排序）",
  summaryCalendarDays: "日历天数：{days} 天",
  summaryWorkdays: "工作日：{days} 天（不含法定节假日）",
  summaryWeekends: "周末：{days} 天",
  summaryFullWeeks: "整周：{weeks} 周 {days} 天",
  summaryFullMonths: "满月：{months} 个月 {days} 天",
  summaryFullYears: "满年：{years} 年 {months} 个月 {days} 天",
  summaryQuarters: "覆盖季度：{quarters}",
} as const

const en: PageMessages<typeof zh> = {
  weekdays: {
    mon: "Mon",
    tue: "Tue",
    wed: "Wed",
    thu: "Thu",
    fri: "Fri",
    sat: "Sat",
    sun: "Sun",
  },

  zodiac: {
    rat: "Rat",
    ox: "Ox",
    tiger: "Tiger",
    rabbit: "Rabbit",
    dragon: "Dragon",
    snake: "Snake",
    horse: "Horse",
    goat: "Goat",
    monkey: "Monkey",
    rooster: "Rooster",
    dog: "Dog",
    pig: "Pig",
  },

  constellation: {
    capricorn: "Capricorn",
    aquarius: "Aquarius",
    pisces: "Pisces",
    aries: "Aries",
    taurus: "Taurus",
    gemini: "Gemini",
    cancer: "Cancer",
    leo: "Leo",
    virgo: "Virgo",
    libra: "Libra",
    scorpio: "Scorpio",
    sagittarius: "Sagittarius",
  },

  rangeTitle: "Date range",
  startIsToday: "Start = today",
  endIsToday: "End = today",
  swap: "Swap",
  copyResult: "Copy result",
  rangeResultLabel: "Range result",
  labelStart: "Start",
  labelEnd: "End",
  labelQuick: "Quick",
  invalidStart: "The start date is malformed — it should be yyyy-MM-dd",
  invalidEnd: "The end date is malformed — it should be yyyy-MM-dd",

  quickToday: "Today",
  quickYesterday: "Yesterday",
  quickThisWeek: "This week",
  quickLastWeek: "Last week",
  quickThisMonth: "This month",
  quickLastMonth: "Last month",
  quickQuarter: "This quarter",
  quickThisYear: "This year",
  quickLast7: "Last 7 days",
  quickLast30: "Last 30 days",

  dayOfYearLabel: "Day {days}",
  leapYear: "Leap year",
  commonYear: "Common year",

  cardCalendarDays: "Calendar days",
  cardWorkdays: "Workdays",
  cardWeekends: "Weekend days",
  cardFullWeeks: "Full weeks",
  cardFullMonths: "Full months",
  cardFullYears: "Full years",
  unitDay: "days",
  unitWeek: "weeks",
  unitMonth: "months",
  unitYear: "years",
  unitYearOld: "years old",
  cardCalendarDaysSub: "{days} days including both ends",
  cardWorkdaysSub: "Weekends skipped, public holidays not included",
  cardWorkdaysSubExcluded: "Weekends skipped, {days} days excluded",
  cardWeekendsSub: "Saturday + Sunday",
  cardFullMonthsSub: "{days} days left over",
  cardFullYearsSub: "{months} months {days} days",

  descRange: "Range",
  descOrder: "Order",
  descOrderNormal: "Normal (the start is earlier than the end)",
  descOrderReversed: "The input order is reversed relative to the dates — the display has been aligned automatically",
  descQuarters: "Quarters covered",
  descSamePeriod: "Same period",
  sameWeek: "Same week",
  crossWeek: "Crosses weeks",
  sameMonth: "Same month",
  crossMonth: "Crosses months",
  sameYear: "Same year",
  crossYear: "Crosses years",

  labelExclude: "Exclude",
  excludePlaceholder: "Public holidays, one yyyy-MM-dd per line (subtracted from the workday count)",
  workdaysHint: "「Workdays」only skips Saturday and Sunday — public holidays need a table that is updated every year, and China also shifts some weekends to weekdays, so any built-in list inevitably goes stale. Paste this year's holidays into the exclude box above to get the real workday count.",

  shiftTitle: "Date arithmetic",
  copyDate: "Copy date",
  targetDateLabel: "Target date",
  labelBaseDate: "Base date",
  unitMonthShort: "Month",
  shiftExcludePlaceholder: "Holidays to skip, one yyyy-MM-dd per line",
  shiftCrossedWorkdays: "Crossed {count} workdays",
  shiftDiffDays: "{count} calendar days apart",
  shiftHint: "When adding months or years, a target month that is too short is clamped to its last day (January 31 + 1 month = February 28 or 29). When adding workdays, a start date that falls on a weekend does not consume any of the quota — counting begins on the next workday.",

  ageTitle: "Age / birthday",
  setToday: "Set to today",
  labelBirthDate: "Date of birth",
  cardYearsOld: "Age",
  cardYearsOldSub: "Counted by the Gregorian birthday",
  cardNextBirthday: "Days to next birthday",
  cardZodiac: "Chinese zodiac",
  cardZodiacSub: "Approximated from the Gregorian year",
  cardConstellation: "Constellation",
  cardConstellationSub: "Based on the Gregorian date",
  cardDayOfYear: "Day of the birth year",
  cardDayOfYearSub: "The ordinal in the year of birth",
  cardBirthWeekday: "Weekday of birth",
  ageEmpty: "Enter a yyyy-MM-dd date of birth",

  refTitle: "Quick reference",
  refMonthDays: "Days this month",
  refThisYear: "This year",
  refLeapYear: "Leap year — 366 days",
  refCommonYear: "Common year — 365 days",
  refDaysPassed: "{days} days elapsed",
  refQuarterLeft: "Left in this quarter",
  refYearLeft: "Left this year",
  refWorkdays: "{count} workdays",
  refWorkdaysWithDays: "{count} workdays ({days} calendar days)",

  contentLabel: "Content",
  copied: "{label} copied",
  copyFailed: "Copy failed: {msg}",

  summaryRange: "Range: {start} → {end}",
  summaryRangeSorted: "Range: {start} → {end} (already sorted)",
  summaryCalendarDays: "Calendar days: {days} days",
  summaryWorkdays: "Workdays: {days} days (public holidays not included)",
  summaryWeekends: "Weekend days: {days} days",
  summaryFullWeeks: "Full weeks: {weeks} weeks {days} days",
  summaryFullMonths: "Full months: {months} months {days} days",
  summaryFullYears: "Full years: {years} years {months} months {days} days",
  summaryQuarters: "Quarters covered: {quarters}",
}

export default { zh, en }
