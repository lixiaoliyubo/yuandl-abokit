<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi, isDomainAvailable } from '@/api/host'
import {
  WEEKDAY_LABEL_KEYS,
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
  formatDateLocalized,
  isLeapYear,
  parseDate,
  quarterOf,
  quickRange,
  today,
  weekdayOf,
  weekEnd,
  weekStart,
  type PlainDate,
} from '@/utils/dateRange'
import { CopyDocument, VideoPlay } from '@element-plus/icons-vue'
defineOptions({ name: "utility-date-calc" });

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
const { t, locale } = useI18n()

/** 列表分隔符：中文「、」/ 英文「, 」 */
const listSeparator = computed(() => (locale.value === 'en-US' ? ', ' : '、'))

/** 复制文本。 */
async function copyText(text: string, label?: string): Promise<void> {
  if (!text) {
    return
  }
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success(t('pages.dateCalc.copied', { label: label ?? t('pages.dateCalc.contentLabel') }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.dateCalc.copyFailed', { msg: formatHostError(cause) }))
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
    return t('pages.dateCalc.invalidStart')
  }
  if (!endDate.value && endText.value.trim()) {
    return t('pages.dateCalc.invalidEnd')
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

const quickRanges: Array<{ kind: Parameters<typeof quickRange>[0]; labelKey: string }> = [
  { kind: 'today', labelKey: 'pages.dateCalc.quickToday' },
  { kind: 'yesterday', labelKey: 'pages.dateCalc.quickYesterday' },
  { kind: 'this-week', labelKey: 'pages.dateCalc.quickThisWeek' },
  { kind: 'last-week', labelKey: 'pages.dateCalc.quickLastWeek' },
  { kind: 'this-month', labelKey: 'pages.dateCalc.quickThisMonth' },
  { kind: 'last-month', labelKey: 'pages.dateCalc.quickLastMonth' },
  { kind: 'quarter', labelKey: 'pages.dateCalc.quickQuarter' },
  { kind: 'this-year', labelKey: 'pages.dateCalc.quickThisYear' },
  { kind: 'last-7', labelKey: 'pages.dateCalc.quickLast7' },
  { kind: 'last-30', labelKey: 'pages.dateCalc.quickLast30' },
]

/** 应用 Quick。 */
function applyQuick(kind: Parameters<typeof quickRange>[0]): void {
  const [from, to] = quickRange(kind, todayDate)
  startText.value = formatDate(from)
  endText.value = formatDate(to)
}

/** 处理交换。 */
function swap(): void {
  const tmp = startText.value
  startText.value = endText.value
  endText.value = tmp
}

/** 设置启动今天。 */
function setStartToday(): void {
  startText.value = formatDate(todayDate)
}

/** 设置 End 今天。 */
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

function weekdayName(value: number): string {
  const key = WEEKDAY_LABEL_KEYS[value]
  return key ? t(key) : '—'
}

/** 单个日期的信息卡：周几 / 年内第几天 / 季度 / 是否闰年 */
function describeDate(value: PlainDate | null): string {
  if (!value) {
    return '—'
  }
  const parts = [
    weekdayName(weekdayOf(value)),
    t('pages.dateCalc.dayOfYearLabel', { days: dayOfYear(value) }),
    `Q${quarterOf(value)}`,
    isLeapYear(value.year) ? t('pages.dateCalc.leapYear') : t('pages.dateCalc.commonYear'),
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
  return [
    o.reversed
      ? t('pages.dateCalc.summaryRangeSorted', { start: formatDate(o.early), end: formatDate(o.late) })
      : t('pages.dateCalc.summaryRange', { start: formatDate(o.early), end: formatDate(o.late) }),
    t('pages.dateCalc.summaryCalendarDays', { days: Math.abs(r.days) }),
    t('pages.dateCalc.summaryWorkdays', { days: r.workdays }),
    t('pages.dateCalc.summaryWeekends', { days: r.weekends }),
    t('pages.dateCalc.summaryFullWeeks', { weeks: r.weekDiff, days: r.weeksRemainder }),
    t('pages.dateCalc.summaryFullMonths', { months: r.months, days: r.monthsRemainder }),
    t('pages.dateCalc.summaryFullYears', {
      years: r.years,
      months: r.yearsMonths,
      days: r.yearsDays,
    }),
    t('pages.dateCalc.summaryQuarters', { quarters: r.quarters.join(listSeparator.value) }),
  ].join('\n')
})
</script>

<template>
  <div class="date-range">
    <el-card shadow="never" class="block">
      <div class="block-header">
        <span class="block-title">{{ t('pages.dateCalc.rangeTitle') }}</span>
        <span class="block-actions">
          <el-button size="small" text :icon="VideoPlay" @click="setStartToday">{{ t('pages.dateCalc.startIsToday') }}</el-button>
          <el-button size="small" text @click="setEndToday">{{ t('pages.dateCalc.endIsToday') }}</el-button>
          <el-button size="small" text @click="swap">{{ t('pages.dateCalc.swap') }}</el-button>
          <el-button size="small" text :disabled="!summary" :icon="CopyDocument" @click="copyText(summary, t('pages.dateCalc.rangeResultLabel'))">
            {{ t('pages.dateCalc.copyResult') }}
          </el-button>
        </span>
      </div>

      <div class="row">
        <span class="row-label">{{ t('pages.dateCalc.labelStart') }}</span>
        <el-input v-model="startText" class="w-160" placeholder="yyyy-MM-dd" clearable />
        <span class="row-note">{{ describeDate(startDate) }}</span>

        <span class="row-label">{{ t('pages.dateCalc.labelEnd') }}</span>
        <el-input v-model="endText" class="w-160" placeholder="yyyy-MM-dd" clearable />
        <span class="row-note">{{ describeDate(endDate) }}</span>
      </div>

      <div class="row quick-row">
        <span class="row-label">{{ t('pages.dateCalc.labelQuick') }}</span>
        <el-button v-for="item in quickRanges" :key="item.kind" size="small" @click="applyQuick(item.kind)">
          {{ t(item.labelKey) }}
        </el-button>
      </div>

      <el-alert v-if="invalidHint" type="warning" :closable="false" show-icon :title="invalidHint" />

      <div v-if="result && ordered" class="cards">
        <div class="card highlight">
          <span class="card-label">{{ t('pages.dateCalc.cardCalendarDays') }}</span>
          <span class="card-value">
            {{ Math.abs(result.days) }}<em>{{ t('pages.dateCalc.unitDay') }}</em>
          </span>
          <span class="card-sub">
            {{ t('pages.dateCalc.cardCalendarDaysSub', { days: Math.abs(result.days) + 1 }) }}
          </span>
        </div>
        <div class="card highlight">
          <span class="card-label">{{ t('pages.dateCalc.cardWorkdays') }}</span>
          <span class="card-value">
            {{ result.workdays }}<em>{{ t('pages.dateCalc.unitDay') }}</em>
          </span>
          <span class="card-sub">
            {{
              excludeSet.size
                ? t('pages.dateCalc.cardWorkdaysSubExcluded', { days: excludeSet.size })
                : t('pages.dateCalc.cardWorkdaysSub')
            }}
          </span>
        </div>
        <div class="card">
          <span class="card-label">{{ t('pages.dateCalc.cardWeekends') }}</span>
          <span class="card-value">
            {{ result.weekends }}<em>{{ t('pages.dateCalc.unitDay') }}</em>
          </span>
          <span class="card-sub">{{ t('pages.dateCalc.cardWeekendsSub') }}</span>
        </div>
        <div class="card">
          <span class="card-label">{{ t('pages.dateCalc.cardFullWeeks') }}</span>
          <span class="card-value">
            {{ result.weekDiff }}<em>{{ t('pages.dateCalc.unitWeek') }}</em>
          </span>
          <span class="card-sub">{{ t('pages.dateCalc.cardFullMonthsSub', { days: result.weeksRemainder }) }}</span>
        </div>
        <div class="card">
          <span class="card-label">{{ t('pages.dateCalc.cardFullMonths') }}</span>
          <span class="card-value">
            {{ result.months }}<em>{{ t('pages.dateCalc.unitMonth') }}</em>
          </span>
          <span class="card-sub">{{ t('pages.dateCalc.cardFullMonthsSub', { days: result.monthsRemainder }) }}</span>
        </div>
        <div class="card">
          <span class="card-label">{{ t('pages.dateCalc.cardFullYears') }}</span>
          <span class="card-value">
            {{ result.years }}<em>{{ t('pages.dateCalc.unitYear') }}</em>
          </span>
          <span class="card-sub">
            {{ t('pages.dateCalc.cardFullYearsSub', { months: result.yearsMonths, days: result.yearsDays }) }}
          </span>
        </div>
      </div>

      <el-descriptions v-if="result && ordered" :column="2" border size="small" class="detail">
        <el-descriptions-item :label="t('pages.dateCalc.descRange')">
          {{ formatDate(ordered.early) }} → {{ formatDate(ordered.late) }}
        </el-descriptions-item>
        <el-descriptions-item :label="t('pages.dateCalc.descOrder')">
          {{ ordered.reversed ? t('pages.dateCalc.descOrderReversed') : t('pages.dateCalc.descOrderNormal') }}
        </el-descriptions-item>
        <el-descriptions-item :label="t('pages.dateCalc.descQuarters')">
          {{ result.quarters.join(listSeparator) || '—' }}
        </el-descriptions-item>
        <el-descriptions-item :label="t('pages.dateCalc.descSamePeriod')">
          {{ result.sameWeek ? t('pages.dateCalc.sameWeek') : t('pages.dateCalc.crossWeek') }} ·
          {{ result.sameMonth ? t('pages.dateCalc.sameMonth') : t('pages.dateCalc.crossMonth') }} ·
          {{ result.sameYear ? t('pages.dateCalc.sameYear') : t('pages.dateCalc.crossYear') }}
        </el-descriptions-item>
      </el-descriptions>

      <div class="row">
        <span class="row-label">{{ t('pages.dateCalc.labelExclude') }}</span>
        <el-input
          v-model="excludeText"
          type="textarea"
          :rows="2"
          class="flex-1"
          :placeholder="t('pages.dateCalc.excludePlaceholder')"
        />
      </div>
      <div class="hint">{{ t('pages.dateCalc.workdaysHint') }}</div>
    </el-card>

    <el-card shadow="never" class="block">
      <div class="block-header">
        <span class="block-title">{{ t('pages.dateCalc.shiftTitle') }}</span>
        <span class="block-actions">
          <el-button
            size="small"
            text
            :disabled="!shiftNormalized"
            :icon="CopyDocument"
            @click="
              shiftNormalized &&
              copyText(formatDate(shiftNormalized.target), t('pages.dateCalc.targetDateLabel'))
            "
          >
            {{ t('pages.dateCalc.copyDate') }}
          </el-button>
        </span>
      </div>

      <div class="row">
        <span class="row-label">{{ t('pages.dateCalc.labelBaseDate') }}</span>
        <el-input v-model="baseText" class="w-160" placeholder="yyyy-MM-dd" clearable />
        <span class="row-note">{{ describeDate(baseDate) }}</span>
        <el-input-number v-model="shiftAmount" :min="-36500" :max="36500" :step="1" controls-position="right" class="w-140" />
        <el-radio-group v-model="shiftUnit">
          <el-radio-button value="day">{{ t('pages.dateCalc.unitDay') }}</el-radio-button>
          <el-radio-button value="workday">{{ t('pages.dateCalc.cardWorkdays') }}</el-radio-button>
          <el-radio-button value="week">{{ t('pages.dateCalc.unitWeek') }}</el-radio-button>
          <el-radio-button value="month">{{ t('pages.dateCalc.unitMonthShort') }}</el-radio-button>
          <el-radio-button value="year">{{ t('pages.dateCalc.unitYear') }}</el-radio-button>
        </el-radio-group>
      </div>

      <div v-if="shiftUnit === 'workday'" class="row">
        <span class="row-label">{{ t('pages.dateCalc.labelExclude') }}</span>
        <el-input
          v-model="shiftExcludeText"
          type="textarea"
          :rows="2"
          class="flex-1"
          :placeholder="t('pages.dateCalc.shiftExcludePlaceholder')"
        />
      </div>

      <div v-if="shiftNormalized" class="shift-result">
        <div class="shift-main">
          <span class="shift-date">{{ shiftNormalized.target.year }}-{{ String(shiftNormalized.target.month).padStart(2, '0') }}-{{ String(shiftNormalized.target.day).padStart(2, '0') }}</span>
          <span class="shift-weekday">{{ weekdayName(shiftNormalized.weekday) }}</span>
        </div>
        <div class="shift-detail">
          <el-tag size="small" effect="plain">{{ formatDateLocalized(shiftNormalized.target, locale) }}</el-tag>
          <el-tag v-if="shiftUnit === 'workday'" size="small" effect="plain">
            {{ t('pages.dateCalc.shiftCrossedWorkdays', { count: shiftNormalized.workdaysCrossed }) }}
          </el-tag>
          <el-tag v-if="baseDate" size="small" effect="plain">
            {{ t('pages.dateCalc.shiftDiffDays', { count: Math.abs(diffDays(baseDate, shiftNormalized.target)) }) }}
          </el-tag>
        </div>
      </div>
      <div class="hint">{{ t('pages.dateCalc.shiftHint') }}</div>
    </el-card>

    <el-card shadow="never" class="block">
      <div class="block-header">
        <span class="block-title">{{ t('pages.dateCalc.ageTitle') }}</span>
        <span class="block-actions">
          <el-button size="small" text @click="birthText = formatDate(todayDate)">
            {{ t('pages.dateCalc.setToday') }}
          </el-button>
        </span>
      </div>

      <div class="row">
        <span class="row-label">{{ t('pages.dateCalc.labelBirthDate') }}</span>
        <el-input v-model="birthText" class="w-160" placeholder="yyyy-MM-dd" clearable />
      </div>

      <div v-if="age" class="cards">
        <div class="card highlight">
          <span class="card-label">{{ t('pages.dateCalc.cardYearsOld') }}</span>
          <span class="card-value">
            {{ age.years }}<em>{{ t('pages.dateCalc.unitYearOld') }}</em>
          </span>
          <span class="card-sub">{{ t('pages.dateCalc.cardYearsOldSub') }}</span>
        </div>
        <div class="card highlight">
          <span class="card-label">{{ t('pages.dateCalc.cardNextBirthday') }}</span>
          <span class="card-value">
            {{ age.daysToNext }}<em>{{ t('pages.dateCalc.unitDay') }}</em>
          </span>
          <span class="card-sub">
            {{ formatDate(age.next) }}（{{ weekdayName(weekdayOf(age.next)) }}）
          </span>
        </div>
        <div class="card">
          <span class="card-label">{{ t('pages.dateCalc.cardZodiac') }}</span>
          <span class="card-value">{{ t(age.zodiac) }}</span>
          <span class="card-sub">{{ t('pages.dateCalc.cardZodiacSub') }}</span>
        </div>
        <div class="card">
          <span class="card-label">{{ t('pages.dateCalc.cardConstellation') }}</span>
          <span class="card-value small">{{ t(age.constellation) }}</span>
          <span class="card-sub">{{ t('pages.dateCalc.cardConstellationSub') }}</span>
        </div>
        <div class="card">
          <span class="card-label">{{ t('pages.dateCalc.cardDayOfYear') }}</span>
          <span class="card-value">
            {{ age.dayOfYear }}<em>{{ t('pages.dateCalc.unitDay') }}</em>
          </span>
          <span class="card-sub">{{ t('pages.dateCalc.cardDayOfYearSub') }}</span>
        </div>
        <div class="card">
          <span class="card-label">{{ t('pages.dateCalc.cardBirthWeekday') }}</span>
          <span class="card-value small">{{ weekdayName(age.weekday) }}</span>
          <span class="card-sub">{{ birthDate ? formatDateLocalized(birthDate, locale) : '' }}</span>
        </div>
      </div>
      <el-empty v-else :description="t('pages.dateCalc.ageEmpty')" :image-size="70" />
    </el-card>

    <el-card shadow="never" class="block reference">
      <div class="block-header">
        <span class="block-title">{{ t('pages.dateCalc.refTitle') }}</span>
      </div>
      <div class="ref-grid">
        <div class="ref-item">
          <span class="ref-key">{{ t('pages.dateCalc.quickToday') }}</span>
          <span class="ref-value">{{ formatDate(todayDate) }} · {{ weekdayName(weekdayOf(todayDate)) }}</span>
        </div>
        <div class="ref-item">
          <span class="ref-key">{{ t('pages.dateCalc.quickThisWeek') }}</span>
          <span class="ref-value">{{ formatDate(weekStart(todayDate)) }} → {{ formatDate(weekEnd(todayDate)) }}</span>
        </div>
        <div class="ref-item">
          <span class="ref-key">{{ t('pages.dateCalc.refMonthDays') }}</span>
          <span class="ref-value">
            {{ daysInMonth(todayDate.year, todayDate.month) }} {{ t('pages.dateCalc.unitDay') }}
          </span>
        </div>
        <div class="ref-item">
          <span class="ref-key">{{ t('pages.dateCalc.refThisYear') }}</span>
          <span class="ref-value">
            {{ isLeapYear(todayDate.year) ? t('pages.dateCalc.refLeapYear') : t('pages.dateCalc.refCommonYear') }} ·
            {{ t('pages.dateCalc.refDaysPassed', { days: dayOfYear(todayDate) }) }}
          </span>
        </div>
        <div class="ref-item">
          <span class="ref-key">{{ t('pages.dateCalc.refQuarterLeft') }}</span>
          <span class="ref-value">
            {{
              t('pages.dateCalc.refWorkdays', {
                count: countWorkdays(todayDate, {
                  year: todayDate.year,
                  month: quarterOf(todayDate) * 3,
                  day: daysInMonth(todayDate.year, quarterOf(todayDate) * 3),
                }).workdays,
              })
            }}
          </span>
        </div>
        <div class="ref-item">
          <span class="ref-key">{{ t('pages.dateCalc.refYearLeft') }}</span>
          <span class="ref-value">
            {{
              t('pages.dateCalc.refWorkdaysWithDays', {
                count: countWorkdays(todayDate, { year: todayDate.year, month: 12, day: 31 }).workdays,
                days: diffDays(todayDate, { year: todayDate.year, month: 12, day: 31 }),
              })
            }}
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
  font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.row-note {
  font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.card-value {
  font-size: var(--yd-font-xl);
  font-weight: 600;
  line-height: 1.2;
  font-variant-numeric: tabular-nums;
  color: var(--el-color-primary);

  em {
    margin-left: 3px;
    font-size: var(--yd-font-xs);
    font-style: normal;
    font-weight: 400;
    color: var(--el-text-color-secondary);
  }

  &.small {
    font-size: var(--yd-font-md);
  }
}

.card-sub {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
}

.detail {
  flex-shrink: 0;
}

.hint {
  font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-stat);
  font-weight: 600;
  font-variant-numeric: tabular-nums;
  letter-spacing: 0.5px;
  color: var(--el-color-primary);
}

.shift-weekday {
  font-size: var(--yd-font-base);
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
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
  }

  .ref-value {
    font-size: var(--yd-font-xs);
    font-variant-numeric: tabular-nums;
    color: var(--el-text-color-primary);
  }
}
</style>
