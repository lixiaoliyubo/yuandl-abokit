<script setup lang="ts">

import { isDomainAvailable } from '@/api/host'
import { parseCron, type CronLocale } from '@/utils/cronExpression'
import { cronErrorMessage } from '@/components/cron/cronMessages'
import { CopyDocument } from '@element-plus/icons-vue'
import { copyText } from '@/api/web'

/**
 * Cron 构建器面板（Cron 表达式解析页 Tab 2）
 * 点选 分/时/日/月/周（可选含秒）→ 正向生成表达式 + 下 5 次执行时间预览（复用 parseCron）。
 * 每个字段四种模式：每个(*) / 指定(多选) / 区间(from-to) / 步进(start/step)。
 * 日/周互斥：其一非 * 时另一强制 ?（标准 cron 语义，Quartz 同）。
 *
 * 🔴 本页所有面向用户的文案都走 vue-i18n，
 *    词条在 `locales/pages/cronParser.ts` 的 `cronParser` 命名空间下（与解析页签共用）。
 */

const { t, locale } = useI18n()

/** cron 的六（五）个字段标识；顺序与 cron 表达式中的位置一致 */
type FieldKey = 'second' | 'minute' | 'hour' | 'day' | 'month' | 'week'
/** 单字段的填法：`every` 每值、`list` 枚举、`range` 区间、`step` 步长 */
type FieldMode = 'every' | 'list' | 'range' | 'step'

interface FieldState {
  /** 当前选中的填法，决定下面哪些值真正参与生成表达式 */
  mode: FieldMode
  /** `list` 模式下勾选的取值集合（其余模式下仅作切回时保留） */
  list: number[]
  /** `range` / `step` 模式的区间起点（含） */
  from: number
  /** `range` / `step` 模式的区间终点（含） */
  to: number
  /** `step` 模式的起始值，生成 `start/step` 形式 */
  stepStart: number
  /** `step` 模式的步长，必须 ≥ 1 */
  step: number
}

const includeSeconds = ref(true)

/**
 * 🔴 字段名 / 模式名是界面文案，存**词条 key**，视图里用 `t()` 取值。
 */
const FIELD_DEFS: { key: FieldKey; labelKey: string; min: number; max: number; weekLabels?: boolean }[] = [
  { key: 'second', labelKey: 'pages.cronParser.fieldSecond', min: 0, max: 59 },
  { key: 'minute', labelKey: 'pages.cronParser.fieldMinute', min: 0, max: 59 },
  { key: 'hour', labelKey: 'pages.cronParser.fieldHour', min: 0, max: 23 },
  { key: 'day', labelKey: 'pages.cronParser.fieldDay', min: 1, max: 31 },
  { key: 'month', labelKey: 'pages.cronParser.fieldMonth', min: 1, max: 12 },
  { key: 'week', labelKey: 'pages.cronParser.fieldWeek', min: 0, max: 6, weekLabels: true },
]

/** 返回默认值状态。 */
function defaultState(min: number, max: number): FieldState {
  return { mode: 'every', list: [min], from: min, to: Math.min(min + 1, max), stepStart: min, step: 1 }
}

const states = ref<Record<FieldKey, FieldState>>({
  second: defaultState(0, 59),
  minute: defaultState(0, 59),
  hour: defaultState(0, 23),
  day: defaultState(1, 31),
  month: defaultState(1, 12),
  week: defaultState(0, 6),
})

/** 字段模式下拉项：`value` 是内部枚举值，`labelKey` 是展示文案的 i18n 词条 key */
const MODE_OPTIONS: { value: FieldMode; labelKey: string }[] = [
  { value: 'every', labelKey: 'pages.cronParser.modeEvery' },
  { value: 'list', labelKey: 'pages.cronParser.modeList' },
  { value: 'range', labelKey: 'pages.cronParser.modeRange' },
  { value: 'step', labelKey: 'pages.cronParser.modeStep' },
]

/** 单字段 → cron 片段；非法配置返回 null 并由汇总层提示 */
function fieldText(key: FieldKey, st: FieldState): string | null {
  const def = FIELD_DEFS.find((d) => d.key === key)!
  switch (st.mode) {
    case 'every':
      return '*'
    case 'list': {
      const values = [...st.list].filter((v) => v >= def.min && v <= def.max).sort((a, b) => a - b)
      if (!values.length) return null
      return values.join(',')
    }
    case 'range':
      return st.from > st.to ? null : `${st.from}-${st.to}`
    case 'step':
      return st.step < 1 ? null : `${st.stepStart}/${st.step}`
  }
}

const expression = computed(() => {
  const keys: FieldKey[] = includeSeconds.value
    ? ['second', 'minute', 'hour', 'day', 'month', 'week']
    : ['minute', 'hour', 'day', 'month', 'week']

  const daySt = states.value.day
  const weekSt = states.value.week
  const dayActive = daySt.mode !== 'every'
  const weekActive = weekSt.mode !== 'every'

  let incomplete = false
  const parts = keys.map((key) => {
    const st = states.value[key]
    let text = fieldText(key, st)
    if (text === null) {
      incomplete = true
      text = '*'
    }
    // 日/周互斥：一个指定了具体值，另一个用 ?
    if (key === 'day' && weekActive) text = '?'
    if (key === 'week' && dayActive) text = '?'
    return text
  })

  buildError.value = incomplete
  return parts.join(' ')
})

/** 字段配置不完整（列表为空 / 区间起止颠倒 / 步长非法） */
const buildError = ref(false)

/**
 * 工具层要的语言。
 *
 * 🔴 `locale` 是响应式的 —— 切语言后预览的描述与日期要按新语言重算。
 */
const cronLocale = computed<CronLocale>(() => (locale.value === 'en-US' ? 'en-US' : 'zh-CN'))

/** 构建结果预览：复用解析器的描述 + 下 5 次 */
const preview = computed(() =>
  parseCron(expression.value, 'yyyy-MM-dd ddd HH:mm:ss', includeSeconds.value, 5, new Date(), cronLocale.value),
)

/** 预览失败的话术（按词条拼，工具层只给错误码） */
const previewError = computed(() =>
  preview.value.ok ? '' : cronErrorMessage(preview.value, t),
)

watch(includeSeconds, () => {
  // 切换含秒模式时重置秒字段（避免 6 段表达式的秒值混进 5 段）
  states.value.second = defaultState(0, 59)
})

const nativeBridgeAvailable = isDomainAvailable('native')

/** 复制表达式。 */
async function copyExpression(): Promise<void> {
  try {
    const text = expression.value
    if (nativeBridgeAvailable) {
      await copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success(t('pages.cronParser.expressionCopied'))
  } catch (cause: unknown) {
    ElMessage.error(
      t('pages.cronParser.copyFailed', {
        msg: cause instanceof Error ? cause.message : String(cause),
      }),
    )
  }
}

/** 数字选项列表（周字段用 0-6） */
function rangeOf(min: number, max: number): number[] {
  return Array.from({ length: max - min + 1 }, (_, i) => min + i)
}

/** 返回显示值。 */
function displayValue(def: (typeof FIELD_DEFS)[number], v: number): string {
  if (!def.weekLabels) return String(v)
  return t('pages.cronParser.weekOption', {
    index: v,
    name: t(`pages.cronParser.weekLabels.${v}`),
  })
}
</script>

<template>
  <div class="cron-builder">
    <el-card shadow="never">
      <el-switch
        v-model="includeSeconds"
        :active-text="t('pages.cronParser.withSeconds')"
        :inactive-text="t('pages.cronParser.standardMode')"
        inline-prompt
      />
    </el-card>

    <el-card v-for="def in FIELD_DEFS" v-show="def.key !== 'second' || includeSeconds" :key="def.key" shadow="never">
      <template #header>
        <div class="field-header">
          <span class="field-title">{{ t(def.labelKey) }}</span>
          <el-radio-group v-model="states[def.key].mode">
            <el-radio-button v-for="opt in MODE_OPTIONS" :key="opt.value" :value="opt.value">
              {{ t(opt.labelKey) }}
            </el-radio-button>
          </el-radio-group>
        </div>
      </template>

      <div v-if="states[def.key].mode === 'every'" class="field-body muted">
        {{ t('pages.cronParser.anyValue') }}
      </div>

      <el-select
        v-else-if="states[def.key].mode === 'list'"
        v-model="states[def.key].list"
        multiple
        collapse-tags
        class="w-full"
        :placeholder="t('pages.cronParser.pickValues', { field: t(def.labelKey) })"
      >
        <el-option v-for="v in rangeOf(def.min, def.max)" :key="v" :label="displayValue(def, v)" :value="v" />
      </el-select>

      <div v-else-if="states[def.key].mode === 'range'" class="range-row">
        <span class="hint">{{ t('pages.cronParser.from') }}</span>
        <el-select v-model="states[def.key].from" class="w-120">
          <el-option v-for="v in rangeOf(def.min, def.max)" :key="v" :label="displayValue(def, v)" :value="v" />
        </el-select>
        <span class="hint">{{ t('pages.cronParser.to') }}</span>
        <el-select v-model="states[def.key].to" class="w-120">
          <el-option v-for="v in rangeOf(def.min, def.max)" :key="v" :label="displayValue(def, v)" :value="v" />
        </el-select>
        <el-tag v-if="states[def.key].from > states[def.key].to" type="danger" size="small" effect="plain">
          {{ t('pages.cronParser.fromGtTo') }}
        </el-tag>
      </div>

      <div v-else class="range-row">
        <span class="hint">{{ t('pages.cronParser.from') }}</span>
        <el-select v-model="states[def.key].stepStart" class="w-120">
          <el-option v-for="v in rangeOf(def.min, def.max)" :key="v" :label="displayValue(def, v)" :value="v" />
        </el-select>
        <span class="hint">{{ t('pages.cronParser.stepStartEvery') }}</span>
        <el-input-number v-model="states[def.key].step" :min="1" :max="def.max - def.min" class="w-120" />
        <span class="hint">{{ t('pages.cronParser.stepEveryUnit', { field: t(def.labelKey) }) }}</span>
      </div>
    </el-card>

    <el-card shadow="never" class="result-card">
      <template #header>
        <div class="field-header">
          <span class="field-title">{{ t('pages.cronParser.resultTitle') }}</span>
          <el-button size="small" text :icon="CopyDocument" @click="copyExpression">{{ t('pages.cronParser.copy') }}</el-button>
        </div>
      </template>
      <el-alert
        v-if="buildError"
        type="warning"
        :closable="false"
        show-icon
        :title="t('pages.cronParser.buildIncomplete')"
      />
      <div class="expr mono">{{ expression }}</div>
      <template v-if="preview.ok && preview.description">
        <div class="preview-desc">{{ preview.description }}</div>
        <el-input
          class="preview-list mono"
          type="textarea"
          :rows="5"
          resize="none"
          readonly
          :model-value="preview.schedule"
          :placeholder="t('pages.cronParser.schedulePlaceholder')"
        />
      </template>
      <el-alert
        v-else-if="previewError"
        type="warning"
        :closable="false"
        show-icon
        :title="t('pages.cronParser.previewFailed')"
        :description="previewError"
      />
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.cron-builder {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.field-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  flex-wrap: wrap;
}

.field-title {
  font-weight: 600;
}

.field-body {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
  padding: 4px 0;
}

.muted {
  color: var(--el-text-color-placeholder);
}

.range-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.hint {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.w-full {
  width: 100%;
}

.w-120 {
  width: 130px;
}

.result-card {
  position: sticky;
  bottom: 0;
  z-index: 1;
}

.expr {
  padding: 8px 12px;
  font-size: var(--ydl-font-md);
  font-weight: 700;
  background: var(--el-fill-color-light);
  border: 1px solid var(--el-border-color-lighter);
  border-radius: var(--el-border-radius-base);
}

.preview-desc {
  margin-top: 10px;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-regular);
}

.preview-list {
  margin-top: 8px;
}

.mono {
  font-family: Consolas, monospace;
}
</style>
