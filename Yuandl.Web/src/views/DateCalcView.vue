<script setup lang="ts">

import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi, isDomainAvailable } from '@/api/host'
import {

  addDays,
  addMonths,
  addWorkdays,
  addYears,
  ageInfo,
  countWorkdays,
  dayOfYear,
  daysInMonth,
  diffDays,
  distance,
  formatDate,
  formatDateCn,
  isLeapYear,
  parseDate,
  quarterOf,
  quickRange,
  today,
  weekdayName,
  weekdayOf,
  weekEnd,
  weekStart,
  type PlainDate,
} from '@/utils/dateRange'
defineOptions({ name: "utility-date-calc" });

/**
 * 🔴 这些页面上的日期文案是**运行时拼接**的（含动态数字、含"第 N 天"这类量词），
 *    词典级 DOM 翻译治不了 —— 整句每次都不同。只能由生成端按当前语言产出。
 */
const { locale } = useI18n()
const isEnLocale = computed(() => locale.value === 'en-US')
/** 窄化后的语言标识（供工具函数按语言分支） */
const localeName = computed(() => (locale.value === 'en-US' ? 'en-US' : 'zh-CN') as 'zh-CN' | 'en-US')

/**
 * 日期区间计算器
 * ----------------------------------------------------------------------------
 * 三类需求合成一页，都是「两个日期之间」的变体：
 *   1. **区间**：相差多少天 / 工作周 / 满月 / 满年，含首尾的工作日与周末；
 *   2. **推算**：从某天起加 N 天或 N 个工作日（跳周末、可排除自定义日期）；
 *   3. **生日**：周岁、下次生日倒数、生肖星座、当年第几天。
 *
 * 所有计算走 `utils/dateRange.ts` 的纯函数，页面只管选日期与展示。
 * 关键口径写在页脚提示里：工作日**不含法定节假日**（要每年更新的数据表，中国还有调休），
 * 需要时用「额外排除日期」手工补，比内置一份会过期的表可靠。
 */

const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))

async function copyText(text: string, label = '内容'): Promise<void> {
  if (!text) {
    return
  }
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success(`${label}已复制`)
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

/* -------------------------------------------------------------------------- */
/* 区间                                                                        */
/* -------------------------------------------------------------------------- */

const todayDate = today()
const startText = ref(formatDate(addDays(todayDate, -30)))
const endText = ref(formatDate(todayDate))
/** 额外排除的日期（法定节假日），一行一个 yyyy-MM-dd */
const excludeText = ref('')

const startDate = computed(() => parseDate(startText.value))
const endDate = computed(() => parseDate(endText.value))

const excludeSet = computed(() => {
  const set = new Set<string>()
  for (const line of excludeText.value.split('\n')) {
    const parsed = parseDate(line)
    if (parsed) {
      set.add(formatDate(parsed))
    }
  }
  return set
})

const invalidHint = computed(() => {
  if (!startDate.value && startText.value.trim()) {
    return '开始日期格式不对，应为 yyyy-MM-dd'
  }
  if (!endDate.value && endText.value.trim()) {
    return '结束日期格式不对，应为 yyyy-MM-dd'
  }
  return ''
})

const result = computed(() => {
  if (!startDate.value || !endDate.value) {
    return null
  }
  return distance(startDate.value, endDate.value, excludeSet.value)
})

/** 方向提示：结束早于开始时把两个日期在展示上换过来，避免出现负的天数让人迷惑 */
const ordered = computed(() => {
  if (!startDate.value || !endDate.value) {
    return null
  }
  return diffDays(startDate.value, endDate.value) >= 0
    ? { early: startDate.value, late: endDate.value, reversed: false }
    : { early: endDate.value, late: startDate.value, reversed: true }
})

const quickRanges: Array<{ kind: Parameters<typeof quickRange>[0]; label: string }> = [
  { kind: 'today', label: '今天' },
  { kind: 'yesterday', label: '昨天' },
  { kind: 'this-week', label: '本周' },
  { kind: 'last-week', label: '上周' },
  { kind: 'this-month', label: '本月' },
  { kind: 'last-month', label: '上月' },
  { kind: 'quarter', label: '本季度' },
  { kind: 'this-year', label: '今年' },
  { kind: 'last-7', label: '近 7 天' },
  { kind: 'last-30', label: '近 30 天' },
]

function applyQuick(kind: Parameters<typeof quickRange>[0]): void {
  const [from, to] = quickRange(kind, todayDate)
  startText.value = formatDate(from)
  endText.value = formatDate(to)
}

function swap(): void {
  const tmp = startText.value
  startText.value = endText.value
  endText.value = tmp
}

function setStartToday(): void {
  startText.value = formatDate(todayDate)
}

function setEndToday(): void {
  endText.value = formatDate(todayDate)
}

/* -------------------------------------------------------------------------- */
/* 推算                                                                        */
/* -------------------------------------------------------------------------- */

const baseText = ref(formatDate(todayDate))
const shiftAmount = ref(30)
const shiftUnit = ref<'day' | 'workday' | 'week' | 'month' | 'year'>('day')
const shiftExcludeText = ref('')

const baseDate = computed(() => parseDate(baseText.value))

const shiftResult = computed(() => {
  if (!baseDate.value) {
    return null
  }
  const amount = Number.isFinite(shiftAmount.value) ? Math.trunc(shiftAmount.value) : 0
  switch (shiftUnit.value) {
    case 'workday': {
      const set = new Set<string>()
      for (const line of shiftExcludeText.value.split('\n')) {
        const parsed = parseDate(line)
        if (parsed) {
          set.add(formatDate(parsed))
        }
      }
      return addWorkdays(baseDate.value, amount, set)
    }
    case 'week':
      return { target: addDays(baseDate.value, amount * 7), workdaysCrossed: 0, weekday: 0, ok: true }
    case 'month':
      return { target: addMonths(baseDate.value, amount), workdaysCrossed: 0, weekday: 0, ok: true }
    case 'year':
      return { target: addYears(baseDate.value, amount), workdaysCrossed: 0, weekday: 0, ok: true }
    default:
      return { target: addDays(baseDate.value, amount), workdaysCrossed: 0, weekday: 0, ok: true }
  }
})

const shiftNormalized = computed(() => {
  if (!shiftResult.value) {
    return null
  }
  const target = shiftResult.value.target
  return { ...shiftResult.value, weekday: weekdayOf(target) }
})

/* -------------------------------------------------------------------------- */
/* 生日 / 年龄                                                                  */
/* -------------------------------------------------------------------------- */

const birthText = ref('')
const birthDate = computed(() => parseDate(birthText.value))
const age = computed(() => (birthDate.value ? ageInfo(birthDate.value, todayDate) : null))

/* -------------------------------------------------------------------------- */
/* 展示                                                                        */
/* -------------------------------------------------------------------------- */

function weekdayLabel(value: number): string {
  // 传入响应式 locale —— computed 依赖它才能在语言切换时重算
  return weekdayName(value, localeName.value)
}

/**
 * 单个日期的信息卡：周几 / 年内第几天 / 季度 / 是否闰年。
 * 🔴 这些是**运行时拼接**的串（含动态数字），词典级 DOM 翻译治不了，
 *    必须按当前语言自己产出。
 * 🔴 显式读 `isEnLocale.value` 是为了让 computed 在语言切换时**失效重算** ——
 *    否则缓存的英文串会一直留在页面上。
 */
function describeDate(value: PlainDate | null): string {
  if (!value) {
    return '—'
  }
  const en = isEnLocale.value
  const parts = [
    weekdayLabel(weekdayOf(value)),
    en ? `Day ${dayOfYear(value)}` : `第 ${dayOfYear(value)} 天`,
    `Q${quarterOf(value)}`,
    isLeapYear(value.year) ? (en ? 'Leap year' : '闰年') : en ? 'Common year' : '平年',
  ]
  return parts.join(' · ')
}

/** 区间摘要的一行文本（给「复制结果」用） */
const summary = computed(() => {
  const r = result.value
  const o = ordered.value
  if (!r || !o) {
    return ''
  }
  const en = isEnLocale.value
  if (en) {
    return [
      `Range: ${formatDate(o.early)} → ${formatDate(o.late)}${o.reversed ? ' (sorted by date)' : ''}`,
      `Calendar days: ${Math.abs(r.days)}`,
      `Workdays: ${r.workdays} (excludes public holidays)`,
      `Weekend days: ${r.weekends}`,
      `Full weeks: ${r.weekDiff} weeks ${r.weeksRemainder} days`,
      `Full months: ${r.months} months ${r.monthsRemainder} days`,
      `Full years: ${r.years} years ${r.yearsMonths} months ${r.yearsDays} days`,
      `Quarters covered: ${r.quarters.join(', ')}`,
    ].join('\n')
  }
  return [
    `区间：${formatDate(o.early)} → ${formatDate(o.late)}${o.reversed ? '（已按先后排序）' : ''}`,
    `日历天数：${Math.abs(r.days)} 天`,
    `工作日：${r.workdays} 天（不含法定节假日）`,
    `周末：${r.weekends} 天`,
    `整周：${r.weekDiff} 周 ${r.weeksRemainder} 天`,
    `满月：${r.months} 个月 ${r.monthsRemainder} 天`,
    `满年：${r.years} 年 ${r.yearsMonths} 个月 ${r.yearsDays} 天`,
    `覆盖季度：${r.quarters.join('、')}`,
  ].join('\n')
})

/* -------------------------------------------------------------------------- */
/* 参考卡：运行时拼接的文案（按语言产出）                                        */
/* -------------------------------------------------------------------------- */

/** 本年信息：`闰年 366 天 · 已过 298 天` / `Common year · 365 days · 298 days elapsed` */
const thisYearText = computed(() => {
  const en = isEnLocale.value
  const label = isLeapYear(todayDate.year)
    ? (en ? 'Leap year 366 days' : '闰年 366 天')
    : (en ? 'Common year 365 days' : '平年 365 天')
  const elapsed = en
    ? `Day ${dayOfYear(todayDate)} elapsed`
    : `已过 ${dayOfYear(todayDate)} 天`
  return `${label} · ${elapsed}`
})

/** 本季度剩余工作日 */
const quarterRemainText = computed(() => {
  const en = isEnLocale.value
  const n = countWorkdays(todayDate, {
    year: todayDate.year,
    month: quarterOf(todayDate) * 3,
    day: daysInMonth(todayDate.year, quarterOf(todayDate) * 3),
  }).workdays
  return en ? `${n} workdays` : `${n} 个工作日`
})

/** 本年度剩余工作日（附日历日） */
const yearRemainText = computed(() => {
  const en = isEnLocale.value
  const n = countWorkdays(todayDate, { year: todayDate.year, month: 12, day: 31 }).workdays
  const cal = diffDays(todayDate, { year: todayDate.year, month: 12, day: 31 })
  return en ? `${n} workdays (${cal} calendar days)` : `${n} 个工作日（${cal} 个日历日）`
})

/** 推算结果标签：`跨过 N 个工作日` */
const crossedWorkdaysText = computed(() => {
  if (!shiftNormalized.value) return ''
  const n = shiftNormalized.value.workdaysCrossed
  return isEnLocale.value ? `Crossed ${n} workdays` : `跨过 ${n} 个工作日`
})

/** 推算结果标签：`相差 N 个日历日` */
const diffCalendarDaysText = computed(() => {
  const base = baseDate.value
  const target = shiftNormalized.value?.target
  if (!base || !target) return ''
  const n = Math.abs(diffDays(base, target))
  return isEnLocale.value ? `${n} calendar days apart` : `相差 ${n} 个日历日`
})
</script>

<template>
  <div class="date-range">
    <el-card shadow="never" class="block">
      <div class="block-header">
        <span class="block-title">区间计算</span>
        <span class="block-actions">
          <el-button size="small" text @click="setStartToday">开始=今天</el-button>
          <el-button size="small" text @click="setEndToday">结束=今天</el-button>
          <el-button size="small" text @click="swap">对调</el-button>
          <el-button size="small" text :disabled="!summary" @click="copyText(summary, '区间结果')">复制结果</el-button>
        </span>
      </div>

      <div class="row">
        <span class="row-label">开始</span>
        <el-input v-model="startText" class="w-160" placeholder="yyyy-MM-dd" clearable />
        <span class="row-note">{{ describeDate(startDate) }}</span>

        <span class="row-label">结束</span>
        <el-input v-model="endText" class="w-160" placeholder="yyyy-MM-dd" clearable />
        <span class="row-note">{{ describeDate(endDate) }}</span>
      </div>

      <div class="row quick-row">
        <span class="row-label">快捷</span>
        <el-button v-for="item in quickRanges" :key="item.kind" size="small" @click="applyQuick(item.kind)">
          {{ item.label }}
        </el-button>
      </div>

      <el-alert v-if="invalidHint" type="warning" :closable="false" show-icon :title="invalidHint" />

      <div v-if="result && ordered" class="cards">
        <div class="card highlight">
          <span class="card-label">日历天数</span>
          <span class="card-value">{{ Math.abs(result.days) }}<em>天</em></span>
          <span class="card-sub">含首尾共 {{ Math.abs(result.days) + 1 }} 天</span>
        </div>
        <div class="card highlight">
          <span class="card-label">工作日</span>
          <span class="card-value">{{ result.workdays }}<em>天</em></span>
          <span class="card-sub">跳过周末{{ excludeSet.size ? `，已排除 ${excludeSet.size} 天` : '，不含法定节假日' }}</span>
        </div>
        <div class="card">
          <span class="card-label">周末</span>
          <span class="card-value">{{ result.weekends }}<em>天</em></span>
          <span class="card-sub">周六 + 周日</span>
        </div>
        <div class="card">
          <span class="card-label">整周</span>
          <span class="card-value">{{ result.weekDiff }}<em>周</em></span>
          <span class="card-sub">余 {{ result.weeksRemainder }} 天</span>
        </div>
        <div class="card">
          <span class="card-label">满月</span>
          <span class="card-value">{{ result.months }}<em>个月</em></span>
          <span class="card-sub">余 {{ result.monthsRemainder }} 天</span>
        </div>
        <div class="card">
          <span class="card-label">满年</span>
          <span class="card-value">{{ result.years }}<em>年</em></span>
          <span class="card-sub">{{ result.yearsMonths }} 个月 {{ result.yearsDays }} 天</span>
        </div>
      </div>

      <el-descriptions v-if="result && ordered" :column="2" border size="small" class="detail">
        <el-descriptions-item label="区间">{{ formatDate(ordered.early) }} → {{ formatDate(ordered.late) }}</el-descriptions-item>
        <el-descriptions-item label="顺序">
          {{ ordered.reversed ? '输入顺序与时间先后相反，展示已自动对齐' : '正常（开始早于结束）' }}
        </el-descriptions-item>
        <el-descriptions-item label="覆盖季度">{{ result.quarters.join('、') || '—' }}</el-descriptions-item>
        <el-descriptions-item label="同期判定">
          {{ result.sameWeek ? '同一周' : '跨周' }} · {{ result.sameMonth ? '同一月' : '跨月' }} ·
          {{ result.sameYear ? '同一年' : '跨年' }}
        </el-descriptions-item>
      </el-descriptions>

      <div class="row">
        <span class="row-label">排除</span>
        <el-input v-model="excludeText" type="textarea" :rows="2" class="flex-1" placeholder="法定节假日，一行一个 yyyy-MM-dd（用于从工作日里扣掉）" />
      </div>
      <div class="hint">
        「工作日」只跳过周六周日，<strong>不含法定节假日</strong> —— 节假日要每年更新的数据表，中国还有调休补班，
        内置一份必然过期。把当年的节假日贴进上面的「排除」，算出来的才是真实工作日。
      </div>
    </el-card>

    <el-card shadow="never" class="block">
      <div class="block-header">
        <span class="block-title">日期推算</span>
        <span class="block-actions">
          <el-button size="small" text :disabled="!shiftNormalized" @click="shiftNormalized && copyText(formatDate(shiftNormalized.target), '目标日期')">
            复制日期
          </el-button>
        </span>
      </div>

      <div class="row">
        <span class="row-label">基准日</span>
        <el-input v-model="baseText" class="w-160" placeholder="yyyy-MM-dd" clearable />
        <span class="row-note">{{ describeDate(baseDate) }}</span>
        <el-input-number v-model="shiftAmount" :min="-36500" :max="36500" :step="1" controls-position="right" class="w-140" />
        <el-radio-group v-model="shiftUnit">
          <el-radio-button value="day">天</el-radio-button>
          <el-radio-button value="workday">工作日</el-radio-button>
          <el-radio-button value="week">周</el-radio-button>
          <el-radio-button value="month">月</el-radio-button>
          <el-radio-button value="year">年</el-radio-button>
        </el-radio-group>
      </div>

      <div v-if="shiftUnit === 'workday'" class="row">
        <span class="row-label">排除</span>
        <el-input v-model="shiftExcludeText" type="textarea" :rows="2" class="flex-1" placeholder="要跳过的节假日，一行一个 yyyy-MM-dd" />
      </div>

      <div v-if="shiftNormalized" class="shift-result">
        <div class="shift-main">
          <span class="shift-date">{{ shiftNormalized.target.year }}-{{ String(shiftNormalized.target.month).padStart(2, '0') }}-{{ String(shiftNormalized.target.day).padStart(2, '0') }}</span>
          <span class="shift-weekday">{{ weekdayName(shiftNormalized.weekday, localeName) }}</span>
        </div>
        <div class="shift-detail">
          <el-tag size="small" effect="plain">{{ formatDateCn(shiftNormalized.target, localeName) }}</el-tag>
          <el-tag v-if="shiftUnit === 'workday'" size="small" effect="plain">{{ crossedWorkdaysText }}</el-tag>
          <el-tag v-if="baseDate" size="small" effect="plain">
            {{ diffCalendarDaysText }}
          </el-tag>
        </div>
      </div>
      <div class="hint">
        加月 / 加年时，目标月天数不足会钳到月末（1 月 31 日 +1 月 = 2 月 28 或 29 日）。
        加工作日时起点落在周末不消耗额度，从下一个工作日开始数。
      </div>
    </el-card>

    <el-card shadow="never" class="block">
      <div class="block-header">
        <span class="block-title">年龄 / 生日</span>
        <span class="block-actions">
          <el-button size="small" text @click="birthText = formatDate(todayDate)">设为今天</el-button>
        </span>
      </div>

      <div class="row">
        <span class="row-label">出生日期</span>
        <el-input v-model="birthText" class="w-160" placeholder="yyyy-MM-dd" clearable />
      </div>

      <div v-if="age" class="cards">
        <div class="card highlight">
          <span class="card-label">周岁</span>
          <span class="card-value">{{ age.years }}<em>岁</em></span>
          <span class="card-sub">按公历生日计算</span>
        </div>
        <div class="card highlight">
          <span class="card-label">距下次生日</span>
          <span class="card-value">{{ age.daysToNext }}<em>天</em></span>
          <span class="card-sub">{{ formatDate(age.next) }}（{{ weekdayName(weekdayOf(age.next), localeName) }}）</span>
        </div>
        <div class="card">
          <span class="card-label">生肖</span>
          <span class="card-value">{{ age.zodiac }}</span>
          <span class="card-sub">按公历年近似</span>
        </div>
        <div class="card">
          <span class="card-label">星座</span>
          <span class="card-value small">{{ age.constellation }}</span>
          <span class="card-sub">按公历日期</span>
        </div>
        <div class="card">
          <span class="card-label">当年第几天</span>
          <span class="card-value">{{ age.dayOfYear }}<em>天</em></span>
          <span class="card-sub">出生那年的序号</span>
        </div>
        <div class="card">
          <span class="card-label">出生星期</span>
          <span class="card-value small">{{ weekdayName(age.weekday, localeName) }}</span>
          <span class="card-sub">{{ birthDate ? formatDateCn(birthDate, localeName) : '' }}</span>
        </div>
      </div>
      <el-empty v-else description="填一个 yyyy-MM-dd 出生日期" :image-size="70" />
    </el-card>

    <el-card shadow="never" class="block reference">
      <div class="block-header">
        <span class="block-title">速查</span>
      </div>
      <div class="ref-grid">
        <div class="ref-item">
          <span class="ref-key">今天</span>
          <span class="ref-value">{{ formatDate(todayDate) }} · {{ weekdayName(weekdayOf(todayDate), localeName) }}</span>
        </div>
        <div class="ref-item">
          <span class="ref-key">本周</span>
          <span class="ref-value">{{ formatDate(weekStart(todayDate)) }} → {{ formatDate(weekEnd(todayDate)) }}</span>
        </div>
        <div class="ref-item">
          <span class="ref-key">本月天数</span>
          <span class="ref-value">{{ daysInMonth(todayDate.year, todayDate.month) }} 天</span>
        </div>
        <div class="ref-item">
          <span class="ref-key">本年</span>
          <span class="ref-value">
            {{ thisYearText }}
          </span>
        </div>
        <div class="ref-item">
          <span class="ref-key">本季度剩余</span>
          <span class="ref-value">
            {{ quarterRemainText }}
          </span>
        </div>
        <div class="ref-item">
          <span class="ref-key">本年度剩余</span>
          <span class="ref-value">
            {{ yearRemainText }}
          </span>
        </div>
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.date-range {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
  overflow: auto;
}

.block {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 10px;
    padding: 14px 16px;
  }
}

.block-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
}

.block-title {
  font-size: 13px;
  font-weight: 600;
}

.block-actions {
  display: flex;
  gap: 4px;
}

.row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.row-label {
  font-size: 13px;
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.row-note {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.quick-row {
  gap: 6px;

  :deep(.el-button + .el-button) {
    margin-left: 0;
  }
}

.w-140 {
  width: 140px;
}

.w-160 {
  width: 160px;
}

.flex-1 {
  flex: 1;
  min-width: 260px;
}

.cards {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(150px, 1fr));
  gap: 10px;
}

.card {
  display: flex;
  flex-direction: column;
  gap: 2px;
  padding: 10px 14px;
  background: var(--el-fill-color-light);
  border-radius: 8px;
}

.card.highlight {
  background: var(--el-color-primary-light-9);
}

.card-label {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.card-value {
  font-size: 24px;
  font-weight: 600;
  line-height: 1.2;
  font-variant-numeric: tabular-nums;
  color: var(--el-color-primary);

  em {
    margin-left: 3px;
    font-size: 13px;
    font-style: normal;
    font-weight: 400;
    color: var(--el-text-color-secondary);
  }

  &.small {
    font-size: 18px;
  }
}

.card-sub {
  font-size: 12px;
  color: var(--el-text-color-placeholder);
}

.detail {
  flex-shrink: 0;
}

.hint {
  font-size: 12px;
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}

.shift-result {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 16px;
  flex-wrap: wrap;
  padding: 12px 16px;
  background: var(--el-color-primary-light-9);
  border-radius: 8px;
}

.shift-main {
  display: flex;
  align-items: baseline;
  gap: 10px;
}

.shift-date {
  font-size: 26px;
  font-weight: 600;
  font-variant-numeric: tabular-nums;
  letter-spacing: 0.5px;
  color: var(--el-color-primary);
}

.shift-weekday {
  font-size: 14px;
  color: var(--el-text-color-regular);
}

.shift-detail {
  display: flex;
  gap: 6px;
  flex-wrap: wrap;
}

.reference {
  .ref-grid {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(300px, 1fr));
    gap: 8px;
  }

  .ref-item {
    display: flex;
    align-items: baseline;
    gap: 10px;
    padding: 8px 12px;
    background: var(--el-fill-color-light);
    border-radius: 6px;
  }

  .ref-key {
    flex-shrink: 0;
    width: 84px;
    font-size: 12px;
    color: var(--el-text-color-secondary);
  }

  .ref-value {
    font-size: 13px;
    font-variant-numeric: tabular-nums;
    color: var(--el-text-color-primary);
  }
}
</style>
