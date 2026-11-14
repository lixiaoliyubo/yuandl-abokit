// 工具：黄历术语翻译共享层
// 链路：lunar-typescript 输出中文术语 → 本文件映射为词条 key → 调用方 t() 渲染
// 使用方：日历页（CalendarView）与桌面挂件（CalendarWidgetView），保持两边措辞一致

import type { Lunar } from 'lunar-typescript'

/** 翻译函数的最小契约（vue-i18n 的 t 满足该签名） */
type TranslateFn = (key: string) => string

/**
 * 农历年 —— 中文用汉字数字（与库里 `toString()` 一致），英文用阿拉伯数字。
 *
 * @param locale 当前语言（如 `zh-CN` / `en-US`，响应式值由调用方传入）
 * @param lunar 农历对象
 * @returns 可直接显示的年份文本
 */
export function lunarYearText(locale: string, lunar: Lunar): string {
  return locale === 'en-US' ? String(lunar.getYear()) : lunar.getYearInChinese()
}

/**
 * 值神 —— 库返回形如「仓库厕 外正西」。
 *
 * 前半是**神煞**（类别 + 具体），后半是**方位**：
 * - 神煞先按整串查表；查不到就用**最长前缀匹配**退到类别前缀，
 *   剩下的后缀原样带出（库里若新增组合，至少还认得出类别）；
 * - 方位单独查表。
 *
 * @param t 翻译函数（传当前语言上下文的 `t`）
 * @param raw `Lunar.getDayPositionTai()` 的原始输出
 * @returns 可直接显示的值神文本
 */
export function zhiShenText(t: TranslateFn, raw: string): string {
  const LUNAR_NS = 'pages.calendarLunar'

  // 类别前缀每次调用实时求值：一次性求值会在切语言后留下旧语言的快照
  const categories = [
    t('pages.calendar.zhiShenWarehouse'),
    t('pages.calendar.zhiShenDominate'),
    t('pages.calendar.zhiShenKitchen'),
    t('pages.calendar.zhiShenBedroom'),
    t('pages.calendar.zhiShenMill'),
  ]

  const [building = '', direction = ''] = raw.split(' ')
  const buildingKey = `${LUNAR_NS}.zhiShen.building.${building}`
  let head = t(buildingKey)
  if (head === buildingKey) {
    const category = categories.filter((c) => building.startsWith(c)).sort(
      (a, b) => b.length - a.length,
    )[0]
    head = category
      ? `${t(`${LUNAR_NS}.zhiShen.category.${category}`)} ${building.slice(category.length)}`.trim()
      : building
  }
  const directionKey = `${LUNAR_NS}.zhiShen.direction.${direction}`
  const dir = direction && t(directionKey) !== directionKey ? t(directionKey) : ''
  return dir ? `${head} · ${dir}` : head
}
