<script setup lang="ts">

/**
 * 日历信息 —— 纯前端（lunar-typescript）：月历视图 + 选中日详情
 * （农历/干支/节气/节日/宜忌/生肖星座/节假日调休），月历含法定节假日标记
 */
import { ref, computed, watch } from 'vue'
import { Solar, Lunar, SolarWeek, HolidayUtil, type Holiday } from 'lunar-typescript'
import { useI18n } from 'vue-i18n'
import {
  translateLunarComposite,
  translateLunarList,
  translateLunarTerm,
} from '@/utils/lunarI18n'
defineOptions({ name: "utility-calendar" });

/**
 * 🔴 农历术语由 lunar-typescript 生成（纯中文、无英文 API），
 *    整句匹配翻译不了（列表项是拼接后才上屏）→ 在数据源层逐术语翻译。
 */
const { locale } = useI18n()
const isEn = computed(() => locale.value === 'en-US')

const current = ref(new Date())
const selected = ref(new Date())

const year = computed(() => current.value.getFullYear())
const month = computed(() => current.value.getMonth() + 1)

interface DayCell {
  date: Date
  inMonth: boolean
  solarText: string
  lunarText: string
  festival: string
  holiday: string
  isToday: boolean
  isRest: boolean // 休息日（周末或法定休）
  isWork: boolean // 法定调休上班
}

const GRID_START = 1 // 周一开头（lunar-typescript：1=周一）

/** 星期表头（跟随界面语言） */
const weekdayRow = computed(() =>
  isEn.value
    ? ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun']
    : ['一', '二', '三', '四', '五', '六', '日'],
)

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
          ? translateLunarTerm(lunar.getMonthInChinese() + '月')
          : translateLunarTerm(lunar.getDayInChinese()),
      festival: translateLunarTerm(festivals[0] ?? ''),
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

/** 详情卡标题：`2026/10/25 详情` / `10/25/2026 Details` */
const detailDateText = computed(() => {
  const d = selected.value
  return isEn.value
    ? `${new Intl.DateTimeFormat('en-US', { year: 'numeric', month: 'numeric', day: 'numeric' }).format(d)} Details`
    : `${d.toLocaleDateString('zh-CN')} 详情`
})

const detail = computed(() => {
  const solar = Solar.fromDate(selected.value)
  const lunar = Lunar.fromDate(selected.value)
  const en = isEn.value
  // 星期名：Intl 按 locale 生成（写死 'zh-CN' 会让英文模式仍是中文）
  const weekday = en
    ? new Intl.DateTimeFormat('en-US', { weekday: 'long' }).format(selected.value)
    : `星期${'日一二三四五六'[solar.getWeek()]}`
  return [
    { k: en ? 'Solar Date' : '公历', v: `${solar.toYmd()} ${weekday}` },
    {
      k: en ? 'Lunar Date' : '农历',
      // 🔴 不能用 lunar.toString()：它是「二〇二六年九月十六」——
        //    年份用汉字数字逐字拼成，整串词典匹配必然命中不了。
        //    拆成「年 + 月 + 日」分别取，月份/日期名都能在 lunar-dict 里查到。
        v: en
          ? `${lunar.getYear()} ${translateLunarTerm(lunar.getMonthInChinese())} month, ${translateLunarTerm(lunar.getDayInChinese())} day`
          : lunar.toString(),
    },
    {
      k: en ? 'Gan-Zhi' : '干支',
      v: en
        ? `${translateLunarTerm(lunar.getYearInGanZhi())} year, ${translateLunarTerm(lunar.getMonthInGanZhiExact())} month, ${translateLunarTerm(lunar.getDayInGanZhi())} day`
        : `${lunar.getYearInGanZhi()}年 ${lunar.getMonthInGanZhiExact()}月 ${lunar.getDayInGanZhi()}日`,
    },
    { k: en ? 'Zodiac' : '生肖', v: translateLunarTerm(lunar.getYearShengXiao()) },
    { k: en ? 'Constellation' : '星座', v: en ? translateConstellation(solar.getXingZuo()) : solar.getXingZuo() },
    {
      k: en ? 'Solar Term' : '节气',
      v: lunar.getJieQi()
        ? translateLunarTerm(lunar.getJieQi())
        : en ? '(no solar term today)' : '（当日无节气）',
    },
    {
      k: en ? 'Festivals' : '节日',
      v: translateLunarList([...solar.getFestivals(), ...lunar.getFestivals()], ', ') || (en ? 'None' : '无'),
    },
    {
      k: en ? 'Public Holiday' : '法定假期',
      v:
        HolidayUtil.getHolidays(solar.toYmd())
          .map((h) =>
            h.isWork()
              ? `${h.getName()} (shifted workday)`
              : `${h.getName()} (off)`,
          )
          .join(', ') || (en ? 'None' : '无'),
    },
    { k: en ? 'Suitable' : '宜', v: translateLunarList(lunar.getDayYi()) || '—' },
    { k: en ? 'Avoid' : '忌', v: translateLunarList(lunar.getDayJi()) || '—' },
    {
      k: en ? 'Peng Zu' : '彭祖百忌',
      v: translateLunarComposite(`${lunar.getPengZuGan()} ${lunar.getPengZuZhi()}`),
    },
    { k: en ? 'Five Elements' : '五行', v: translateLunarTerm(lunar.getDayNaYin()) },
    { k: en ? 'Duty Deity' : '值神', v: translateLunarComposite(lunar.getDayPositionTai()) },
  ]
})

/** 星座名（lunar-typescript 只出中文） */
function translateConstellation(xz: string): string {
  const map: Record<string, string> = {
    摩羯座: 'Capricorn', 水瓶座: 'Aquarius', 双鱼座: 'Pisces',
    白羊座: 'Aries', 金牛座: 'Taurus', 双子座: 'Gemini',
    巨蟹座: 'Cancer', 狮子座: 'Leo', 处女座: 'Virgo',
    天秤座: 'Libra', 天蝎座: 'Scorpio', 射手座: 'Sagittarius',
    摩蠍座: 'Capricorn',
  }
  return map[xz] ?? xz
}

function prevMonth(): void {
  current.value = new Date(year.value, month.value - 2, 1)
}
function nextMonth(): void {
  current.value = new Date(year.value, month.value, 1)
}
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
          <el-button @click="prevMonth">‹ 上月</el-button>
          <span class="title">{{ year }} 年 {{ month }} 月</span>
          <el-button @click="nextMonth">下月 ›</el-button>
          <el-button type="primary" plain size="small" @click="goToday">回到今天</el-button>
        </div>
      </template>

      <div class="weekday-row">
        <span v-for="w in weekdayRow" :key="w">{{ w }}</span>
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
            <span v-if="c.isWork" class="badge work">{{ isEn ? 'Shift' : '班' }}</span>
            <span v-else-if="c.holiday && !c.isWork" class="badge off">{{ isEn ? 'Off' : '休' }}</span>
          </div>
          <div class="lunar" :class="{ fest: c.festival }">
            {{ c.festival || c.lunarText }}
          </div>
        </div>
      </div>
    </el-card>

    <el-card shadow="never" class="detail-card">
      <template #header>{{ detailDateText }}</template>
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
    font-size: 16px;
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
    font-size: 12px;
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
    font-size: 15px;
    font-weight: 700;
    display: flex;
    align-items: center;
    gap: 4px;

    .badge {
      font-size: 10px;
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
    font-size: 12px;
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
  padding: 6px 0;
  border-bottom: 1px dashed var(--el-border-color-lighter);
  font-size: 13px;

  .k {
    width: 80px;
    flex-shrink: 0;
    color: var(--el-text-color-secondary);
  }

  .v {
    word-break: break-all;
  }
}
</style>
