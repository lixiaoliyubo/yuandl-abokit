/**
 * calendar 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 界面文案（按钮 / 表头 / 明细行的标题）在本文件；
 * - **农历术语**（宜 / 忌 / 干支 / 纳音 / 值神 / 节气 / 彭祖 / 农历月日 /
 *   生肖 / 星座 / 节日 / 假期 / 星期）在 `calendarLunar.ts` ——
 *   那份是 `lunar-typescript` 库输出术语的穷尽清单。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {

  prevMonth: "‹ 上月",
  nextMonth: "下月 ›",
  title: "{year}年{month}",
  goToday: "回到今天",
  detailTitle: "{date} 详情",
  badgeWork: "班",
  badgeRest: "休",
  noSolarTerm: "（当日无节气）",
  none: "无",
  dash: "—",
  listSeparator: "、",
  monthName: {
    "1": "1月",
    "2": "2月",
    "3": "3月",
    "4": "4月",
    "5": "5月",
    "6": "6月",
    "7": "7月",
    "8": "8月",
    "9": "9月",
    "10": "10月",
    "11": "11月",
    "12": "12月",
  },
  labels: {
    solar: "公历",
    lunar: "农历",
    ganZhi: "干支",
    shengXiao: "生肖",
    xingZuo: "星座",
    jieQi: "节气",
    festival: "节日",
    holiday: "法定假期",
    yi: "宜",
    ji: "忌",
    pengZu: "彭祖百忌",
    wuXing: "五行",
    zhiShen: "值神",
  },
  formats: {
    solar: "{ymd} 星期{weekday}",
    lunar: "{year}年{month}{day}",
    ganZhi: "{year}年 {month}月 {day}日",
    holidayRest: "{name}（休）",
    holidayWork: "{name}（调休上班）",
  },
  zhiShenWarehouse: '仓库',
  zhiShenDominate: '占大',
  zhiShenKitchen: '厨灶',
  zhiShenBedroom: '房床',
  zhiShenMill: '碓磨',
  weekdayChars: '日一二三四五六',
} as const

const en: PageMessages<typeof zh> = {

  prevMonth: "‹ Previous month",
  nextMonth: "Next month ›",
  title: "{month} {year}",
  goToday: "Back to today",
  detailTitle: "{date} details",
  badgeWork: "Work",
  badgeRest: "Off",
  noSolarTerm: "(no solar term today)",
  none: "None",
  dash: "—",
  listSeparator: ", ",
  monthName: {
    "1": "January",
    "2": "February",
    "3": "March",
    "4": "April",
    "5": "May",
    "6": "June",
    "7": "July",
    "8": "August",
    "9": "September",
    "10": "October",
    "11": "November",
    "12": "December",
  },
  labels: {
    solar: "Gregorian",
    lunar: "Lunar",
    ganZhi: "Sexagenary cycle",
    shengXiao: "Chinese zodiac",
    xingZuo: "Zodiac sign",
    jieQi: "Solar term",
    festival: "Festivals",
    holiday: "Statutory holidays",
    yi: "Suitable",
    ji: "Unsuitable",
    pengZu: "Peng Zu taboos",
    wuXing: "Na Yin",
    zhiShen: "Day deity",
  },
  formats: {
    solar: "{ymd} ({weekday})",
    lunar: "{month}, {day} ({year})",
    ganZhi: "Year {year}, Month {month}, Day {day}",
    holidayRest: "{name} (day off)",
    holidayWork: "{name} (shifted working day)",
  },
  zhiShenWarehouse: 'Warehouse',
  zhiShenDominate: 'Dominance',
  zhiShenKitchen: 'Kitchen',
  zhiShenBedroom: 'Bedroom',
  zhiShenMill: 'Mill',
  weekdayChars: '日一二三四五六',
}

export default { zh, en }
