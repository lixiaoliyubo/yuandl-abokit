<script setup lang="ts">
/**
 * CSS Grid / Flexbox 可视化生成器 —— 纯前端：调容器与子项参数，实时预览，
 * 输出可直接粘贴的 CSS。
 *
 * 🔴 预览用的是**真实 CSS**（同一批声明直接绑到 style 上），不是模拟图：
 *    所见即所得，预览与输出不可能走样。
 * 🔴 多行对齐（align-content）只在允许换行时有意义，Flex 不换行时该参数隐藏，
 *    避免输出一条永不生效的声明。
 */
import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import CodeEditor from '@/components/CodeEditor.vue'
import { CopyDocument, RefreshLeft } from '@element-plus/icons-vue'

defineOptions({ name: 'dataformat-css-layout' })

const { t } = useI18n()

/** 布局模式 */
type Mode = 'flex' | 'grid'

/** 单个子项的覆盖设置（与默认值不同才写进 CSS） */
interface ItemSetting {
  /** Grid：跨列数 */
  spanCol: number
  /** Grid：跨行数 */
  spanRow: number
  /** Flex：伸展比例 */
  grow: number
  /** Flex：基准尺寸 */
  basis: string
  /** 自身对齐（auto = 跟随容器） */
  alignSelf: string
}

/** 子项默认值：任意一项与它不同才输出 `:nth-child(n)` 覆盖规则 */
const DEFAULT_ITEM: ItemSetting = { spanCol: 1, spanRow: 1, grow: 1, basis: 'auto', alignSelf: 'auto' }

const mode = ref<Mode>('flex')
const count = ref(5)

/* ---- Flex 容器 ---- */
const direction = ref('row')
const wrap = ref('nowrap')
const justify = ref('flex-start')
const alignItems = ref('stretch')
const alignContent = ref('stretch')
const gap = ref(12)

/* ---- Grid 容器 ---- */
const columns = ref('repeat(3, 1fr)')
const rows = ref('')
const autoFlow = ref('row')
const justifyItems = ref('stretch')
const gridAlignItems = ref('stretch')
const gapRow = ref(12)
const gapColumn = ref(12)

/* ---- 子项 ---- */
const items = ref<ItemSetting[]>(Array.from({ length: count.value }, () => ({ ...DEFAULT_ITEM })))
const selected = ref(0)

/** 对齐枚举（值即 CSS 关键字，不翻译） */
const JUSTIFY_OPTIONS = ['flex-start', 'flex-end', 'center', 'space-between', 'space-around', 'space-evenly']
/** align-items（Flex） */
const ALIGN_ITEMS_OPTIONS = ['stretch', 'flex-start', 'flex-end', 'center', 'baseline']
/** align-content（Flex，多行） */
const ALIGN_CONTENT_OPTIONS = ['stretch', 'flex-start', 'flex-end', 'center', 'space-between', 'space-around']
/** Grid 的 justify-items / align-items */
const GRID_ALIGN_OPTIONS = ['stretch', 'start', 'end', 'center']
/** 子项 align-self（Flex 与 Grid 取值不同，取并集即可） */
const SELF_OPTIONS = ['auto', 'stretch', 'flex-start', 'flex-end', 'center', 'start', 'end', 'baseline']
/** Flex 基准尺寸候选 */
const BASIS_OPTIONS = ['auto', '0%', '25%', '50%', '100%', '120px', '200px', 'content']

/** 当前选中的子项设置（未选中时回落到默认值） */
const currentItem = computed<ItemSetting>(() => items.value[selected.value] ?? DEFAULT_ITEM)

/** 预览容器样式（真实 CSS 声明直绑） */
const containerStyle = computed<Record<string, string>>(() => {
  if (mode.value === 'flex') {
    const style: Record<string, string> = {
      display: 'flex',
      'flex-direction': direction.value,
      'flex-wrap': wrap.value,
      'justify-content': justify.value,
      'align-items': alignItems.value,
      gap: `${gap.value}px`,
    }
    if (wrap.value !== 'nowrap') style['align-content'] = alignContent.value
    return style
  }
  const style: Record<string, string> = {
    display: 'grid',
    'grid-auto-flow': autoFlow.value,
    gap: `${gapRow.value}px ${gapColumn.value}px`,
  }
  if (columns.value.trim()) style['grid-template-columns'] = columns.value.trim()
  if (rows.value.trim()) style['grid-template-rows'] = rows.value.trim()
  if (justifyItems.value !== 'stretch') style['justify-items'] = justifyItems.value
  if (gridAlignItems.value !== 'stretch') style['align-items'] = gridAlignItems.value
  return style
})

/** 预览子项样式：按模式给出跨度或伸展 */
function itemStyle(index: number): Record<string, string> {
  const item = items.value[index] ?? DEFAULT_ITEM
  const style: Record<string, string> = {}
  if (mode.value === 'grid') {
    if (item.spanCol !== 1) style['grid-column'] = `span ${item.spanCol}`
    if (item.spanRow !== 1) style['grid-row'] = `span ${item.spanRow}`
  } else {
    style['flex'] = `${item.grow} 1 ${item.basis}`
  }
  if (item.alignSelf !== 'auto') style['align-self'] = item.alignSelf
  return style
}

/** 生成的 CSS 文本 */
const cssOutput = computed(() => {
  const lines: string[] = ['.container {']
  if (mode.value === 'flex') {
    lines.push('  display: flex;')
    lines.push(`  flex-direction: ${direction.value};`)
    lines.push(`  flex-wrap: ${wrap.value};`)
    lines.push(`  justify-content: ${justify.value};`)
    lines.push(`  align-items: ${alignItems.value};`)
    if (wrap.value !== 'nowrap') lines.push(`  align-content: ${alignContent.value};`)
    lines.push(`  gap: ${gap.value}px;`)
  } else {
    lines.push('  display: grid;')
    if (columns.value.trim()) lines.push(`  grid-template-columns: ${columns.value.trim()};`)
    if (rows.value.trim()) lines.push(`  grid-template-rows: ${rows.value.trim()};`)
    if (autoFlow.value !== 'row') lines.push(`  grid-auto-flow: ${autoFlow.value};`)
    if (justifyItems.value !== 'stretch') lines.push(`  justify-items: ${justifyItems.value};`)
    if (gridAlignItems.value !== 'stretch') lines.push(`  align-items: ${gridAlignItems.value};`)
    lines.push(
      `  gap: ${gapRow.value === gapColumn.value ? `${gapRow.value}px` : `${gapRow.value}px ${gapColumn.value}px`};`,
    )
  }
  lines.push('}')

  // Flex 的默认子项：均分剩余空间（与预览默认行为一致）
  if (mode.value === 'flex') {
    lines.push('', '.item {', '  flex: 1 1 auto;', '}')
  }

  items.value.forEach((item, index) => {
    const declarations: string[] = []
    if (mode.value === 'grid') {
      if (item.spanCol !== 1) declarations.push(`  grid-column: span ${item.spanCol};`)
      if (item.spanRow !== 1) declarations.push(`  grid-row: span ${item.spanRow};`)
    } else if (item.grow !== 1 || item.basis !== 'auto') {
      declarations.push(`  flex: ${item.grow} 1 ${item.basis};`)
    }
    if (item.alignSelf !== 'auto') declarations.push(`  align-self: ${item.alignSelf};`)
    if (declarations.length === 0) return
    lines.push('', `.item:nth-child(${index + 1}) {`, ...declarations, '}')
  })

  return lines.join('\n')
})

/** 子项数量变化时补齐/裁剪设置数组 */
watch(count, (value) => {
  const next = items.value.slice(0, value)
  while (next.length < value) next.push({ ...DEFAULT_ITEM })
  items.value = next
  if (selected.value >= value) selected.value = value - 1
})

/** 切模式时把选中项收敛到合法范围（两种模式的子项设置字段共用一份） */
watch(mode, () => {
  selected.value = Math.min(selected.value, items.value.length - 1)
})

/** 设置选中子项的跨列数（el-input-number 的 v-model 是只读 computed，走 patch） */
function setSpanCol(value: number | undefined): void {
  patchItem({ spanCol: Number(value ?? 1) })
}

/** 设置选中子项的跨行数 */
function setSpanRow(value: number | undefined): void {
  patchItem({ spanRow: Number(value ?? 1) })
}

/** 设置选中子项的伸展比例 */
function setGrow(value: number | undefined): void {
  patchItem({ grow: Number(value ?? 1) })
}

/** 设置选中子项的基准尺寸 */
function setBasis(value: unknown): void {
  patchItem({ basis: String(value) })
}

/** 设置选中子项的自身对齐 */
function setAlignSelf(value: unknown): void {
  patchItem({ alignSelf: String(value) })
}

/** 改选中子项的某个字段 */
function patchItem(patch: Partial<ItemSetting>): void {
  const index = selected.value
  const current = items.value[index]
  if (!current) return
  items.value[index] = { ...current, ...patch }
}

/** 恢复全部默认值 */
function reset(): void {
  mode.value = 'flex'
  count.value = 5
  direction.value = 'row'
  wrap.value = 'nowrap'
  justify.value = 'flex-start'
  alignItems.value = 'stretch'
  alignContent.value = 'stretch'
  gap.value = 12
  columns.value = 'repeat(3, 1fr)'
  rows.value = ''
  autoFlow.value = 'row'
  justifyItems.value = 'stretch'
  gridAlignItems.value = 'stretch'
  gapRow.value = 12
  gapColumn.value = 12
  items.value = Array.from({ length: 5 }, () => ({ ...DEFAULT_ITEM }))
  selected.value = 0
}

/** 复制生成的 CSS */
async function copyCss(): Promise<void> {
  try {
    await navigator.clipboard.writeText(cssOutput.value)
    ElMessage.success(t('pages.cssLayout.copied'))
  } catch (error) {
    ElMessage.error(t('pages.cssLayout.copyFailed', { msg: error instanceof Error ? error.message : String(error) }))
  }
}
</script>

<template>
  <div class="layout-page">
    <el-card shadow="never" class="bar">
      <div class="bar-row">
        <el-radio-group v-model="mode" size="small">
          <el-radio-button value="flex">{{ t('pages.cssLayout.modeFlex') }}</el-radio-button>
          <el-radio-button value="grid">{{ t('pages.cssLayout.modeGrid') }}</el-radio-button>
        </el-radio-group>

        <div class="bar-actions">
          <el-button :icon="RefreshLeft" @click="reset">{{ t('pages.cssLayout.reset') }}</el-button>
        </div>
      </div>
    </el-card>

    <div class="columns-wrap">
      <!-- 左：容器参数 + 子项参数 -->
      <div class="col">
        <el-card shadow="never" class="panel">
          <template #header>
            <span class="panel-title">{{ mode === 'flex' ? 'Flexbox' : 'Grid' }}</span>
          </template>

          <div class="rows">
            <div class="row">
              <span class="lb">{{ t('pages.cssLayout.itemCount') }}</span>
              <el-slider v-model="count" :min="1" :max="12" :step="1" show-input size="small" class="slider" />
            </div>

            <template v-if="mode === 'flex'">
              <div class="row">
                <span class="lb">{{ t('pages.cssLayout.direction') }}</span>
                <el-select v-model="direction" size="small" class="sel">
                  <el-option label="row" value="row" />
                  <el-option label="row-reverse" value="row-reverse" />
                  <el-option label="column" value="column" />
                  <el-option label="column-reverse" value="column-reverse" />
                </el-select>
              </div>

              <div class="row">
                <span class="lb">{{ t('pages.cssLayout.wrap') }}</span>
                <el-select v-model="wrap" size="small" class="sel">
                  <el-option label="nowrap" value="nowrap" />
                  <el-option label="wrap" value="wrap" />
                  <el-option label="wrap-reverse" value="wrap-reverse" />
                </el-select>
              </div>

              <div class="row">
                <span class="lb">{{ t('pages.cssLayout.justify') }}</span>
                <el-select v-model="justify" size="small" class="sel">
                  <el-option v-for="value in JUSTIFY_OPTIONS" :key="value" :label="value" :value="value" />
                </el-select>
              </div>

              <div class="row">
                <span class="lb">{{ t('pages.cssLayout.alignItems') }}</span>
                <el-select v-model="alignItems" size="small" class="sel">
                  <el-option v-for="value in ALIGN_ITEMS_OPTIONS" :key="value" :label="value" :value="value" />
                </el-select>
              </div>

              <div v-if="wrap !== 'nowrap'" class="row">
                <span class="lb">{{ t('pages.cssLayout.alignContent') }}</span>
                <el-select v-model="alignContent" size="small" class="sel">
                  <el-option v-for="value in ALIGN_CONTENT_OPTIONS" :key="value" :label="value" :value="value" />
                </el-select>
              </div>

              <div class="row">
                <span class="lb">{{ t('pages.cssLayout.gap') }}</span>
                <el-slider v-model="gap" :min="0" :max="48" :step="2" show-input size="small" class="slider" />
              </div>
            </template>

            <template v-else>
              <div class="row">
                <span class="lb">{{ t('pages.cssLayout.columns') }}</span>
                <el-input v-model="columns" size="small" class="text" :placeholder="t('pages.cssLayout.columnsPlaceholder')" />
              </div>

              <div class="row">
                <span class="lb">{{ t('pages.cssLayout.rows') }}</span>
                <el-input v-model="rows" size="small" class="text" :placeholder="t('pages.cssLayout.rowsPlaceholder')" />
              </div>

              <div class="row">
                <span class="lb">{{ t('pages.cssLayout.autoFlow') }}</span>
                <el-select v-model="autoFlow" size="small" class="sel">
                  <el-option label="row" value="row" />
                  <el-option label="column" value="column" />
                  <el-option label="row dense" value="row dense" />
                  <el-option label="column dense" value="column dense" />
                </el-select>
              </div>

              <div class="row">
                <span class="lb">{{ t('pages.cssLayout.justifyItems') }}</span>
                <el-select v-model="justifyItems" size="small" class="sel">
                  <el-option v-for="value in GRID_ALIGN_OPTIONS" :key="value" :label="value" :value="value" />
                </el-select>
              </div>

              <div class="row">
                <span class="lb">{{ t('pages.cssLayout.alignItemsGrid') }}</span>
                <el-select v-model="gridAlignItems" size="small" class="sel">
                  <el-option v-for="value in GRID_ALIGN_OPTIONS" :key="value" :label="value" :value="value" />
                </el-select>
              </div>

              <div class="row">
                <span class="lb">{{ t('pages.cssLayout.gapRow') }}</span>
                <el-slider v-model="gapRow" :min="0" :max="48" :step="2" show-input size="small" class="slider" />
              </div>

              <div class="row">
                <span class="lb">{{ t('pages.cssLayout.gapColumn') }}</span>
                <el-slider v-model="gapColumn" :min="0" :max="48" :step="2" show-input size="small" class="slider" />
              </div>
            </template>
          </div>
        </el-card>

        <el-card shadow="never" class="panel">
          <template #header>
            <span class="panel-title">
              {{ t('pages.cssLayout.itemTitle', { index: selected + 1 }) }}
            </span>
          </template>

          <div class="rows">
            <template v-if="mode === 'grid'">
              <div class="row">
                <span class="lb">{{ t('pages.cssLayout.spanColumn') }}</span>
                <el-input-number
                  :model-value="currentItem.spanCol"
                  :min="1"
                  :max="12"
                  size="small"
                  controls-position="right"
                  class="num"
                  @update:model-value="setSpanCol"
                />
              </div>
              <div class="row">
                <span class="lb">{{ t('pages.cssLayout.spanRow') }}</span>
                <el-input-number
                  :model-value="currentItem.spanRow"
                  :min="1"
                  :max="12"
                  size="small"
                  controls-position="right"
                  class="num"
                  @update:model-value="setSpanRow"
                />
              </div>
            </template>

            <template v-else>
              <div class="row">
                <span class="lb">{{ t('pages.cssLayout.grow') }}</span>
                <el-input-number
                  :model-value="currentItem.grow"
                  :min="0"
                  :max="5"
                  :step="1"
                  size="small"
                  controls-position="right"
                  class="num"
                  @update:model-value="setGrow"
                />
              </div>
              <div class="row">
                <span class="lb">{{ t('pages.cssLayout.basis') }}</span>
                <el-select :model-value="currentItem.basis" size="small" class="sel" @update:model-value="setBasis">
                  <el-option v-for="value in BASIS_OPTIONS" :key="value" :label="value" :value="value" />
                </el-select>
              </div>
            </template>

            <div class="row">
              <span class="lb">{{ t('pages.cssLayout.alignSelf') }}</span>
              <el-select :model-value="currentItem.alignSelf" size="small" class="sel" @update:model-value="setAlignSelf">
                <el-option v-for="value in SELF_OPTIONS" :key="value" :label="value" :value="value" />
              </el-select>
            </div>

            <p class="hint">{{ t('pages.cssLayout.itemHint') }}</p>
          </div>
        </el-card>
      </div>

      <!-- 右：预览 + 输出 -->
      <div class="col">
        <el-card shadow="never" class="panel">
          <template #header>
            <span class="panel-title">{{ t('pages.cssLayout.preview') }}</span>
          </template>
          <div class="preview-box" :style="containerStyle">
            <div
              v-for="index in count"
              :key="index"
              class="preview-item"
              :class="{ 'is-selected': selected === index - 1 }"
              :style="itemStyle(index - 1)"
              @click="selected = index - 1"
            >
              {{ index }}
            </div>
          </div>
          <p class="hint">{{ t('pages.cssLayout.previewHint') }}</p>
        </el-card>

        <el-card shadow="never" class="panel output-panel">
          <template #header>
            <div class="panel-header">
              <span class="panel-title">{{ t('pages.cssLayout.output') }}</span>
              <el-button size="small" text :icon="CopyDocument" @click="copyCss">{{ t('pages.cssLayout.copy') }}</el-button>
            </div>
          </template>
          <div class="code-wrap">
            <CodeEditor :model-value="cssOutput" language="css" readonly />
          </div>
        </el-card>
      </div>
    </div>

    <div class="note">
      <span class="note-title">{{ t('pages.cssLayout.noteTitle') }}</span>
      <ul class="note-list">
        <li>{{ t('pages.cssLayout.noteRender') }}</li>
        <li>{{ t('pages.cssLayout.noteFlexAlign') }}</li>
        <li>{{ t('pages.cssLayout.noteGridPlaceholder') }}</li>
      </ul>
    </div>
  </div>
</template>

<style scoped lang="scss">
.layout-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
  overflow: auto;
}

.bar {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 12px 16px;
  }
}

.bar-row {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 10px 16px;
}

.bar-actions {
  display: flex;
  gap: 8px;
  margin-left: auto;
}

.columns-wrap {
  display: grid;
  grid-template-columns: minmax(360px, 1fr) minmax(360px, 1.1fr);
  gap: 12px;
  align-items: start;
}

.col {
  display: flex;
  flex-direction: column;
  gap: 12px;
  min-width: 0;
}

.panel {
  :deep(.el-card__body) {
    padding: 12px 16px;
  }
}

.panel-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.panel-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.rows {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.row {
  display: flex;
  align-items: center;
  gap: 12px;
  min-height: 32px;
}

.lb {
  flex: 0 0 92px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  white-space: nowrap;
}

.slider {
  flex: 1;
  min-width: 120px;
}

.sel {
  flex: 1;
  min-width: 0;
}

.text {
  flex: 1;
  min-width: 0;
}

.num {
  width: 110px;
}

.hint {
  margin: 0;
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-secondary);
}

.preview-box {
  min-height: 240px;
  padding: 10px;
  border: 1px dashed var(--el-border-color);
  border-radius: 6px;
  background: var(--el-fill-color-lighter);
  overflow: auto;
}

.preview-item {
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 48px;
  min-width: 40px;
  border-radius: 4px;
  border: 1px solid var(--el-border-color-lighter);
  background: var(--el-bg-color);
  color: var(--el-text-color-regular);
  font-size: var(--yd-font-xs);
  cursor: pointer;
  user-select: none;

  &.is-selected {
    border-color: var(--el-color-primary);
    outline: 1px solid var(--el-color-primary);
    outline-offset: -1px;
    color: var(--el-color-primary);
  }
}

.output-panel {
  :deep(.el-card__body) {
    padding-top: 0;
  }
}

.code-wrap {
  height: 260px;
}

.note {
  flex-shrink: 0;
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.note-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-secondary);
}

.note-list {
  margin: 0;
  padding-left: 18px;
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}
</style>
