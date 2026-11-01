<!--
  工具：日历信息（菜单：时间与日程）
  路由：/utility/calendar
  前后端链路：无（纯前端实现）
-->

<script setup lang="ts">

/**
 * 日历信息 —— 纯前端（lunar-typescript）：月历视图 + 选中日详情
 * （农历/干支/节气/节日/宜忌/生肖星座/节假日调休），月历含法定节假日标记
 */
import { Solar, Lunar, SolarWeek, HolidayUtil, type Holiday } from 'lunar-typescript'
defineOptions({ name: "utility-calendar" });

const { t, locale } = useI18n()

const current = ref(new Date())
const selected = ref(new Date())

const year = computed(() => current.value.getFullYear())
const month = computed(() => current.value.getMonth() + 1)

/* 农历术语 → 词条 key                                                          */

/**
 * 🔴 `lunar-typescript` **只输出中文、没有英文 API**，
 *    所以把库返回的中文术语直接当作**词条 key**（`pages.calendarLunar.*`），
 *    词条表见 `src/locales/pages/calendarLunar.ts` —— 那里是穷尽清单。
 */

const LUNAR_NS = 'pages.calendarLunar'

/** 处理乙键。 */
const yiKey = (term: string): string => `${LUNAR_NS}.yi.${term}`
/** 处理吉键。 */
const jiKey = (term: string): string => `${LUNAR_NS}.ji.${term}`
/** 处理干支键。 */
const ganZhiKey = (term: string): string => `${LUNAR_NS}.ganZhi.${term}`
/** 处理午行键。 */
const wuXingKey = (term: string): string => `${LUNAR_NS}.wuXing.${term}`
/** 处理 jie Qi 键。 */
const jieQiKey = (term: string): string => `${LUNAR_NS}.jieQi.${term}`
/** 处理生肖键。 */
const shengXiaoKey = (term: string): string => `${LUNAR_NS}.shengXiao.${term}`
/** 处理行 Zuo 键。 */
const xingZuoKey = (term: string): string => `${LUNAR_NS}.xingZuo.${term}`
/** 处理节日键。 */
const festivalKey = (term: string): string => `${LUNAR_NS}.festival.${term}`
/** 处理节日键。 */
const holidayKey = (term: string): string => `${LUNAR_NS}.holiday.${term}`
/** 处理农历月份键。 */
const lunarMonthKey = (term: string): string => `${LUNAR_NS}.lunarMonth.${term}`
/** 处理农历天键。 */
const lunarDayKey = (term: string): string => `${LUNAR_NS}.lunarDay.${term}`
/** 处理星期键。 */
const weekdayKey = (term: string): string => `${LUNAR_NS}.weekday.${term}`
/** 处理星期短键。 */
const weekdayShortKey = (term: string): string => `${LUNAR_NS}.weekdayShort.${term}`
/** 处理彭足干键。 */
const pengZuGanKey = (term: string): string => `${LUNAR_NS}.pengZu.gan.${term}`
/** 处理彭足支键。 */
const pengZuZhiKey = (term: string): string => `${LUNAR_NS}.pengZu.zhi.${term}`

/** 值神的类别前缀（库返回「类别 + 具体」两段，最长前缀匹配用） */
const ZHI_SHEN_CATEGORIES = [t('pages.calendar.zhiShenWarehouse'), t('pages.calendar.zhiShenDominate'), t('pages.calendar.zhiShenKitchen'), t('pages.calendar.zhiShenBedroom'), t('pages.calendar.zhiShenMill')]

/**
 * 值神 —— 库返回形如「仓库厕 外正西」。
 *
 * 🔴 前半是**神煞**（类别 + 具体），后半是**方位**：
 *   - 神煞先按整串查表；查不到就用**最长前缀匹配**退到类别前缀，
 *     剩下的后缀原样带出（库里若新增组合，至少还认得出类别）；
 *   - 方位单独查表。
 */
function zhiShenText(raw: string): string {
  const [building = '', direction = ''] = raw.split(' ')
  const buildingKey = `${LUNAR_NS}.zhiShen.building.${building}`
  let head = t(buildingKey)
  if (head === buildingKey) {
    const category = ZHI_SHEN_CATEGORIES.filter((c) => building.startsWith(c)).sort(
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

/**
 * 农历年 —— 中文用汉字数字（与库里 `toString()` 一致），英文用阿拉伯数字。
 * 🔴 `locale` 是响应式的 —— 切语言会重算。
 */
function lunarYearText(lunar: Lunar): string {
  return locale.value === 'en-US' ? String(lunar.getYear()) : lunar.getYearInChinese()
}

interface DayCell {
  /** 该格的公历日期（本地时区零点） */
  date: Date
  /** 是否属于当前查看的月份（false 为补齐网格的前后月日期，样式置灰） */
  inMonth: boolean
  /** 公历日数字，如 `1`、`31` */
  solarText: string
  /** 农历显示文本：初一显示月份名，其余显示日名（如「十五」） */
  lunarText: string
  /** 当天第一个节日名（公历或农历），无则为空串 */
  festival: string
  /** 法定假期/调休标记的目标日期，无则为空串 */
  holiday: string
  /** 是否就是系统当前日期（高亮圈出） */
  isToday: boolean
  isRest: boolean // 休息日（周末或法定休）
  isWork: boolean // 法定调休上班
}

const GRID_START = 1 // 周一开头（lunar-typescript：1=周一）

const weeks = computed<DayCell[][]>(() => {
  const first = new Date(year.value, month.value - 1, 1)
  const start: Solar = SolarWeek.fromDate(first, GRID_START).getFirstDay()
  const cells: DayCell[] = []
  const today = new Date()
  for (let i = 0; i < 42; i++) {
    const d: Solar = start.next(i)
    const lunar = Lunar.fromDate(new Date(d.getYear(), d.getMonth() - 1, d.getDay()))
    const inMonth = d.getMonth() === month.value
    const festivals: string[] = d.getFestivals().concat(lunar.getFestivals())
    const holidays: Holiday[] = HolidayUtil.getHolidays(d.toYmd()) // 法定假期/调休标记
    const dow = (d.getWeek() + 6) % 7 // 0=周一
    cells.push({
      date: new Date(d.getYear(), d.getMonth() - 1, d.getDay()),
      inMonth,
      solarText: String(d.getDay()),
      lunarText:
        lunar.getDay() === 1
          ? t(lunarMonthKey(lunar.getMonthInChinese()))
          : t(lunarDayKey(lunar.getDayInChinese())),
      festival: festivals[0] ? t(festivalKey(festivals[0])) : '',
      holiday: holidays.length > 0 ? holidays[0].getTarget() : '',
      isToday:
        d.getYear() === today.getFullYear() && d.getMonth() === today.getMonth() + 1 && d.getDay() === today.getDate(),
      isRest: inMonth && (dow >= 5 || holidays.some((h) => !h.isWork())),
      isWork: holidays.some((h) => h.isWork()),
    })
  }
  const out: DayCell[][] = []
  for (let i = 0; i < 6; i++) out.push(cells.slice(i * 7, i * 7 + 7))
  return out
})

const detail = computed(() => {
  const solar = Solar.fromDate(selected.value)
  const lunar = Lunar.fromDate(selected.value)
  const weekday = t('pages.calendar.weekdayChars')[solar.getWeek()]
  const festivals = [...solar.getFestivals(), ...lunar.getFestivals()]
  const holidays = HolidayUtil.getHolidays(solar.toYmd())
  const sep = t('pages.calendar.listSeparator')
  const yi = lunar.getDayYi()
  const ji = lunar.getDayJi()
  const jieQi = lunar.getJieQi()
  return [
    {
      k: t('pages.calendar.labels.solar'),
      v: t('pages.calendar.formats.solar', { ymd: solar.toYmd(), weekday: t(weekdayKey(weekday)) }),
    },
    {
      k: t('pages.calendar.labels.lunar'),
      v: t('pages.calendar.formats.lunar', {
        year: lunarYearText(lunar),
        month: t(lunarMonthKey(lunar.getMonthInChinese())),
        day: t(lunarDayKey(lunar.getDayInChinese())),
      }),
    },
    {
      k: t('pages.calendar.labels.ganZhi'),
      v: t('pages.calendar.formats.ganZhi', {
        year: t(ganZhiKey(lunar.getYearInGanZhi())),
        month: t(ganZhiKey(lunar.getMonthInGanZhiExact())),
        day: t(ganZhiKey(lunar.getDayInGanZhi())),
      }),
    },
    { k: t('pages.calendar.labels.shengXiao'), v: t(shengXiaoKey(lunar.getYearShengXiao())) },
    { k: t('pages.calendar.labels.xingZuo'), v: t(xingZuoKey(solar.getXingZuo())) },
    {
      k: t('pages.calendar.labels.jieQi'),
      v: jieQi ? t(jieQiKey(jieQi)) : t('pages.calendar.noSolarTerm'),
    },
    {
      k: t('pages.calendar.labels.festival'),
      v: festivals.length ? festivals.map((f) => t(festivalKey(f))).join(sep) : t('pages.calendar.none'),
    },
    {
      k: t('pages.calendar.labels.holiday'),
      v: holidays.length
        ? holidays
            .map((h) =>
              t(
                h.isWork() ? 'pages.calendar.formats.holidayWork' : 'pages.calendar.formats.holidayRest',
                { name: t(holidayKey(h.getName())) },
              ),
            )
            .join(sep)
        : t('pages.calendar.none'),
    },
    {
      k: t('pages.calendar.labels.yi'),
      v: yi.length ? yi.map((x) => t(yiKey(x))).join(' ') : t('pages.calendar.dash'),
    },
    {
      k: t('pages.calendar.labels.ji'),
      v: ji.length ? ji.map((x) => t(jiKey(x))).join(' ') : t('pages.calendar.dash'),
    },
    {
      k: t('pages.calendar.labels.pengZu'),
      v: `${t(pengZuGanKey(lunar.getPengZuGan()))} ${t(pengZuZhiKey(lunar.getPengZuZhi()))}`,
    },
    { k: t('pages.calendar.labels.wuXing'), v: t(wuXingKey(lunar.getDayNaYin())) },
    { k: t('pages.calendar.labels.zhiShen'), v: zhiShenText(lunar.getDayPositionTai()) },
  ]
})

const title = computed(() =>
  t('pages.calendar.title', { year: year.value, month: t(`pages.calendar.monthName.${month.value}`) }),
)

const selectedDateText = computed(() => selected.value.toLocaleDateString(locale.value))

/** 处理上一个月份。 */
function prevMonth(): void {
  current.value = new Date(year.value, month.value - 2, 1)
}
/** 处理下一个月份。 */
function nextMonth(): void {
  current.value = new Date(year.value, month.value, 1)
}
/** 处理今天。 */
function goToday(): void {
  current.value = new Date()
  selected.value = new Date()
}

watch(selected, () => {
  const s = Solar.fromDate(selected.value)
  current.value = new Date(s.getYear(), s.getMonth() - 1, 1)
})
</script>

<template>
  <div class="cal-page">
    <el-card shadow="never" class="cal-card">
      <template #header>
        <div class="head">
          <el-button @click="prevMonth">{{ t('pages.calendar.prevMonth') }}</el-button>
          <span class="title">{{ title }}</span>
          <el-button @click="nextMonth">{{ t('pages.calendar.nextMonth') }}</el-button>
          <el-button type="primary" plain size="small" @click="goToday">{{ t('pages.calendar.goToday') }}</el-button>
        </div>
      </template>

      <div class="weekday-row">
        <span v-for="w in ['一', '二', '三', '四', '五', '六', '日']" :key="w">{{ t(weekdayShortKey(w)) }}</span>
      </div>
      <div v-for="(row, ri) in weeks" :key="ri" class="week-row">
        <div
          v-for="c in row"
          :key="c.date.toISOString()"
          class="day"
          :class="{
            out: !c.inMonth,
            today: c.isToday,
            sel: c.date.toDateString() === selected.toDateString(),
            rest: c.isRest && c.inMonth,
          }"
          @click="selected = c.date"
        >
          <div class="solar">
            {{ c.solarText }}
            <span v-if="c.isWork" class="badge work">{{ t('pages.calendar.badgeWork') }}</span>
            <span v-else-if="c.holiday && !c.isWork" class="badge off">{{ t('pages.calendar.badgeRest') }}</span>
          </div>
          <div class="lunar" :class="{ fest: c.festival }">
            {{ c.festival || c.lunarText }}
          </div>
        </div>
      </div>
    </el-card>

    <el-card shadow="never" class="detail-card" :class="{ 'detail-card--wide': locale === 'en-US' }">
      <template #header>{{ t('pages.calendar.detailTitle', { date: selectedDateText }) }}</template>
      <div class="kv" v-for="d in detail" :key="d.k">
        <div class="k">{{ d.k }}</div>
        <div class="v">{{ d.v }}</div>
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.cal-page {
  display: grid;
  grid-template-columns: 1.6fr 1fr;
  gap: 12px;
  align-items: start;
}

.head {
  display: flex;
  align-items: center;
  gap: 12px;

  .title {
    font-size: var(--ydl-font-md);
    font-weight: 700;
    min-width: 130px;
    text-align: center;
  }
}

.weekday-row,
.week-row {
  display: grid;
  grid-template-columns: repeat(7, 1fr);
  gap: 6px;
}

.weekday-row {
  margin-bottom: 6px;

  span {
    text-align: center;
    font-size: var(--ydl-font-xs);
    color: var(--el-text-color-secondary);
  }
}

.day {
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 8px;
  padding: 6px 8px;
  min-height: 58px;
  cursor: pointer;
  transition: border-color 0.15s;

  &:hover {
    border-color: var(--el-color-primary);
  }

  &.out {
    opacity: 0.4;
  }

  &.rest {
    background: var(--el-color-success-light-9);
  }

  &.today {
    border-color: var(--el-color-danger);
    border-width: 1.5px;
  }

  &.sel {
    border-color: var(--el-color-primary);
    background: var(--el-color-primary-light-9);
  }

  .solar {
    font-size: var(--ydl-font-base);
    font-weight: 700;
    display: flex;
    align-items: center;
    gap: 4px;

    .badge {
      font-size: var(--ydl-font-xs);
      padding: 0 4px;
      border-radius: 4px;
      font-weight: 400;

      &.work {
        background: var(--el-color-warning);
        color: var(--el-color-white);
      }

      &.off {
        background: var(--el-color-success);
        color: var(--el-color-white);
      }
    }
  }

  .lunar {
    font-size: var(--ydl-font-xs);
    color: var(--el-text-color-secondary);
    margin-top: 2px;

    &.fest {
      color: var(--el-color-danger);
    }
  }
}

.detail-card .kv {
  display: flex;
  gap: 12px;
  padding: 2px 0;
  border-bottom: 1px dashed var(--el-border-color-lighter);
  font-size: var(--ydl-font-xs);
  line-height: 1.4;
  align-items: flex-start;

  .k {
    width: 96px;
    flex-shrink: 0;
    color: var(--el-text-color-secondary);
  }

  .v {
    flex: 1;
    min-width: 0;
    word-break: break-word;
  }
}

/*
 * 🔴 英文的明细标题更长（"Statutory holidays" 19 字符），
 *    80px 会被挤到值列上 —— 英文态把标题列加宽。
 */
.detail-card--wide .kv .k {
  width: 132px;
}
</style>
