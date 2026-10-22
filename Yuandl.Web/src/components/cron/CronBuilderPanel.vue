<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import { parseCron } from '@/utils/cronExpression'

/**
 * Cron 构建器面板（Cron 表达式解析页 Tab 2）
 * ----------------------------------------------------------------------------
 * 点选 分/时/日/月/周（可选含秒）→ 正向生成表达式 + 下 5 次执行时间预览（复用 parseCron）。
 * 每个字段四种模式：每个(*) / 指定(多选) / 区间(from-to) / 步进(start/step)。
 * 日/周互斥：其一非 * 时另一强制 ?（标准 cron 语义，Quartz 同）。
 */

type FieldKey = 'second' | 'minute' | 'hour' | 'day' | 'month' | 'week'
type FieldMode = 'every' | 'list' | 'range' | 'step'

interface FieldState {
  mode: FieldMode
  list: number[]
  from: number
  to: number
  stepStart: number
  step: number
}

const includeSeconds = ref(true)

const WEEK_LABELS = ['日', '一', '二', '三', '四', '五', '六']

const FIELD_DEFS: { key: FieldKey; label: string; min: number; max: number; weekLabels?: boolean }[] = [
  { key: 'second', label: '秒', min: 0, max: 59 },
  { key: 'minute', label: '分', min: 0, max: 59 },
  { key: 'hour', label: '时', min: 0, max: 23 },
  { key: 'day', label: '日', min: 1, max: 31 },
  { key: 'month', label: '月', min: 1, max: 12 },
  { key: 'week', label: '周', min: 0, max: 6, weekLabels: true },
]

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

const MODE_OPTIONS: { value: FieldMode; label: string }[] = [
  { value: 'every', label: '每个' },
  { value: 'list', label: '指定' },
  { value: 'range', label: '区间' },
  { value: 'step', label: '步进' },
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

  let error = ''
  const parts = keys.map((key) => {
    const st = states.value[key]
    let text = fieldText(key, st)
    if (text === null) {
      error = '字段配置不完整（检查列表选择 / 区间起止 / 步长）'
      text = '*'
    }
    // 日/周互斥：一个指定了具体值，另一个用 ?
    if (key === 'day' && weekActive) text = '?'
    if (key === 'week' && dayActive) text = '?'
    return text
  })

  if (error) {
    buildError.value = error
  } else {
    buildError.value = ''
  }
  return parts.join(' ')
})

const buildError = ref('')

/** 构建结果预览：复用解析器的描述 + 下 5 次 */
const preview = computed(() =>
  parseCron(expression.value, 'yyyy-MM-dd ddd HH:mm:ss', includeSeconds.value, 5),
)

watch(includeSeconds, () => {
  // 切换含秒模式时重置秒字段（避免 6 段表达式的秒值混进 5 段）
  states.value.second = defaultState(0, 59)
})

const nativeBridgeAvailable = isDomainAvailable('native')

async function copyExpression(): Promise<void> {
  try {
    const text = expression.value
    if (nativeBridgeAvailable) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success('表达式已复制')
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

/** 数字选项列表（周字段用 0-6） */
function rangeOf(min: number, max: number): number[] {
  return Array.from({ length: max - min + 1 }, (_, i) => min + i)
}

function displayValue(def: (typeof FIELD_DEFS)[number], v: number): string {
  return def.weekLabels ? `${v}（周${WEEK_LABELS[v]})` : String(v)
}
</script>

<template>
  <div class="cron-builder">
    <el-card shadow="never">
      <el-switch
        v-model="includeSeconds"
        active-text="包括秒数（6 段）"
        inactive-text="标准模式（5 段）"
        inline-prompt
      />
    </el-card>

    <el-card v-for="def in FIELD_DEFS" v-show="def.key !== 'second' || includeSeconds" :key="def.key" shadow="never">
      <template #header>
        <div class="field-header">
          <span class="field-title">{{ def.label }}</span>
          <el-radio-group v-model="states[def.key].mode" size="small">
            <el-radio-button v-for="opt in MODE_OPTIONS" :key="opt.value" :value="opt.value">
              {{ opt.label }}
            </el-radio-button>
          </el-radio-group>
        </div>
      </template>

      <div v-if="states[def.key].mode === 'every'" class="field-body muted">任意值（*）</div>

      <el-select
        v-else-if="states[def.key].mode === 'list'"
        v-model="states[def.key].list"
        multiple
        collapse-tags
        class="w-full"
        :placeholder="`选择${def.label}值（可多选）`"
      >
        <el-option v-for="v in rangeOf(def.min, def.max)" :key="v" :label="displayValue(def, v)" :value="v" />
      </el-select>

      <div v-else-if="states[def.key].mode === 'range'" class="range-row">
        <span class="hint">从</span>
        <el-select v-model="states[def.key].from" class="w-120">
          <el-option v-for="v in rangeOf(def.min, def.max)" :key="v" :label="displayValue(def, v)" :value="v" />
        </el-select>
        <span class="hint">到</span>
        <el-select v-model="states[def.key].to" class="w-120">
          <el-option v-for="v in rangeOf(def.min, def.max)" :key="v" :label="displayValue(def, v)" :value="v" />
        </el-select>
        <el-tag v-if="states[def.key].from > states[def.key].to" type="danger" size="small" effect="plain">
          起点不能大于终点
        </el-tag>
      </div>

      <div v-else class="range-row">
        <span class="hint">从</span>
        <el-select v-model="states[def.key].stepStart" class="w-120">
          <el-option v-for="v in rangeOf(def.min, def.max)" :key="v" :label="displayValue(def, v)" :value="v" />
        </el-select>
        <span class="hint">开始，每</span>
        <el-input-number v-model="states[def.key].step" :min="1" :max="def.max - def.min" class="w-120" />
        <span class="hint">{{ def.label }}执行一次</span>
      </div>
    </el-card>

    <el-card shadow="never" class="result-card">
      <template #header>
        <div class="field-header">
          <span class="field-title">生成的表达式</span>
          <el-button size="small" text @click="copyExpression">复制</el-button>
        </div>
      </template>
      <el-alert
        v-if="buildError"
        type="warning"
        :closable="false"
        show-icon
        :title="buildError"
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
          placeholder="接下来的执行时间"
        />
      </template>
      <el-alert
        v-else-if="preview.error"
        type="warning"
        :closable="false"
        show-icon
        title="预览失败"
        :description="preview.error"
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
  font-size: 13px;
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
  font-size: 13px;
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
  font-size: 16px;
  font-weight: 700;
  background: var(--el-fill-color-light);
  border: 1px solid var(--el-border-color-lighter);
  border-radius: var(--el-border-radius-base);
}

.preview-desc {
  margin-top: 10px;
  font-size: 13px;
  color: var(--el-text-color-regular);
}

.preview-list {
  margin-top: 8px;
}

.mono {
  font-family: Consolas, monospace;
}
</style>
