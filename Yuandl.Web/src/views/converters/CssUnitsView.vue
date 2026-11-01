<!--
  工具：CSS 单位换算（菜单：转换器）
  路由：/converters/css-units
  前后端链路：无（纯前端实现）
-->

<script setup lang="ts">
/**
 * CSS 单位换算（#57）—— 纯前端，换算逻辑全在 `utils/cssUnits.ts`。
 *
 * 页面职责：收集基准参数（根字号 / 父级字号 / 视口 / 参考宽度 / 设计稿缩放）、
 * 展示整表、并把「每个值是怎么来的」一并摊开 —— 换算工具最容易让人不信任的
 * 就是只给结果不给依据，所以表里固定带一列「依据」。
 */

import {
  DEFAULT_CSS_UNIT_CONTEXT,
  convertAllUnits,
  formatUnitValue,
  isUnitAvailable,
  unitSuffix,
} from '@/utils/cssUnits'
import type { CssUnit, CssUnitContext, CssUnitRow } from '@/utils/cssUnits'
import { CopyDocument, RefreshLeft } from '@element-plus/icons-vue'

defineOptions({ name: 'converters-css-units' })

const { t } = useI18n()

/** 待换算的数值（字符串：允许中途为空，不强行归零） */
const rawValue = ref('16')
/** 原始单位 */
const unit = ref<CssUnit>('px')
/** 基准参数（就地编辑，重置时整体覆盖） */
const context = reactive<CssUnitContext>({ ...DEFAULT_CSS_UNIT_CONTEXT })

/** 单位下拉项（顺序与换算表一致） */
const unitOptions: CssUnit[] = ['px', 'rem', 'em', 'vw', 'vh', 'percent', 'pt']

/** 解析后的数值；空串 / 非法输入为 NaN */
const numericValue = computed(() => {
  const text = rawValue.value.trim()
  if (text === '') {
    return Number.NaN
  }
  return Number(text)
})

/** 换算结果行 */
const rows = computed<CssUnitRow[]>(() =>
  convertAllUnits(numericValue.value, unit.value, context),
)

/** 输入是否可用 */
const valid = computed(
  () => Number.isFinite(numericValue.value) && rows.value.every((row) => row.text !== ''),
)

/** 依据说明：按单位给出当前基准 */
function formulaOf(row: CssUnitRow): string {
  // el-table 内部求值列插槽时会以空上下文调用一次 —— 必须挡掉，否则
  // suffix[undefined] 让 t() 去找 'pages.cssUnits.undefined' 触发告警（2026-11-01）。
  if (row == null || row.unit == null) return ''
  const suffix: Record<CssUnit, string> = {
    px: 'formulaPx',
    rem: 'formulaRem',
    em: 'formulaEm',
    vw: 'formulaVw',
    vh: 'formulaVh',
    percent: 'formulaPercent',
    pt: 'formulaPt',
  }
  const key = suffix[row.unit]
  const size =
    row.unit === 'rem'
      ? context.rootFontSize
      : row.unit === 'em'
        ? context.parentFontSize
        : row.unit === 'vw'
          ? context.viewportWidth
          : row.unit === 'vh'
            ? context.viewportHeight
            : row.unit === 'percent'
              ? context.referenceWidth
              : 0

  if (row.unit === 'px' || row.unit === 'pt') {
    return t(`pages.cssUnits.${key}`)
  }
  return t(`pages.cssUnits.${key}`, { size: formatUnitValue(size, 2) })
}

/** 当前单位是否可用（基准为 0 时该行无法换算） */
function available(item: CssUnit): boolean {
  return isUnitAvailable(item, context)
}

/** 展示串：非法值显示占位符 */
function displayOf(row: CssUnitRow): string {
  return row.text === '' ? '—' : row.text
}

/** 恢复默认基准 */
function reset(): void {
  Object.assign(context, DEFAULT_CSS_UNIT_CONTEXT)
}

/** 复制整表（制表符分隔，可直接贴进表格软件） */
async function copyTable(): Promise<void> {
  if (!valid.value) {
    return
  }

  const lines = [
    t('pages.cssUnits.copyHeader'),
    ...rows.value.map((row) => `${unitSuffix(row.unit)}\t${row.text}`),
  ]

  try {
    await navigator.clipboard.writeText(lines.join('\n'))
    ElMessage.success(t('pages.cssUnits.copied'))
  } catch (error) {
    ElMessage.error(
      t('pages.cssUnits.copyFailed', {
        msg: error instanceof Error ? error.message : String(error),
      }),
    )
  }
}
</script>

<template>
  <div class="css-units-page">
    <el-card shadow="never" class="panel">
      <div class="value-row">
        <span class="field-label">{{ t('pages.cssUnits.value') }}</span>
        <el-input
          v-model="rawValue"
          class="value-input"
          :placeholder="t('pages.cssUnits.valuePlaceholder')"
          clearable
        />
        <span class="field-label">{{ t('pages.cssUnits.unit') }}</span>
        <el-select v-model="unit" class="unit-select">
          <el-option
            v-for="item in unitOptions"
            :key="item"
            :label="unitSuffix(item)"
            :value="item"
            :disabled="!available(item)"
          />
        </el-select>

        <div class="value-actions">
          <el-button text :icon="RefreshLeft" @click="reset">{{ t('pages.cssUnits.reset') }}</el-button>
          <el-button :disabled="!valid" :icon="CopyDocument" @click="copyTable">{{ t('pages.cssUnits.copyTable') }}</el-button>
        </div>
      </div>

      <el-divider class="divider" />

      <div class="basis-title">{{ t('pages.cssUnits.basisTitle') }}</div>
      <div class="basis-grid">
        <div class="basis-item">
          <span class="basis-label">{{ t('pages.cssUnits.rootFontSize') }}</span>
          <el-input-number v-model="context.rootFontSize" :min="1" :max="128" :step="1" controls-position="right" />
          <span class="basis-hint">{{ t('pages.cssUnits.rootFontHint') }}</span>
        </div>
        <div class="basis-item">
          <span class="basis-label">{{ t('pages.cssUnits.parentFontSize') }}</span>
          <el-input-number v-model="context.parentFontSize" :min="1" :max="128" :step="1" controls-position="right" />
          <span class="basis-hint">{{ t('pages.cssUnits.parentFontHint') }}</span>
        </div>
        <div class="basis-item">
          <span class="basis-label">{{ t('pages.cssUnits.viewportWidth') }}</span>
          <el-input-number v-model="context.viewportWidth" :min="1" :step="10" controls-position="right" />
          <span class="basis-hint">{{ t('pages.cssUnits.viewportHint') }}</span>
        </div>
        <div class="basis-item">
          <span class="basis-label">{{ t('pages.cssUnits.viewportHeight') }}</span>
          <el-input-number v-model="context.viewportHeight" :min="1" :step="10" controls-position="right" />
          <span class="basis-hint">{{ t('pages.cssUnits.viewportHint') }}</span>
        </div>
        <div class="basis-item">
          <span class="basis-label">{{ t('pages.cssUnits.referenceWidth') }}</span>
          <el-input-number v-model="context.referenceWidth" :min="1" :step="10" controls-position="right" />
          <span class="basis-hint">{{ t('pages.cssUnits.referenceHint') }}</span>
        </div>
        <div class="basis-item">
          <span class="basis-label">{{ t('pages.cssUnits.designScale') }}</span>
          <el-input-number v-model="context.designScale" :min="0.1" :max="8" :step="0.5" :precision="1" controls-position="right" />
          <span class="basis-hint">{{ t('pages.cssUnits.designScaleHint') }}</span>
        </div>
      </div>
    </el-card>

    <el-card shadow="never" class="panel result">
      <template #header>
        <div class="result-header">
          <span class="result-title">{{ t('pages.cssUnits.resultTitle') }}</span>
          <el-tag v-if="valid" size="small" effect="plain">
            {{ formatUnitValue(numericValue, 4) }}{{ unitSuffix(unit) }}
          </el-tag>
        </div>
      </template>

      <el-empty v-if="!valid" :description="t('pages.cssUnits.invalidTitle')" class="empty">
        <p class="empty-hint">{{ t('pages.cssUnits.invalidHint') }}</p>
      </el-empty>

      <div v-else class="table-wrap">
        <el-table :data="rows" height="100%" stripe>
          <el-table-column :label="t('pages.cssUnits.colUnit')" width="110">
            <template #default="{ row }">
              <span class="unit-name">{{ unitSuffix(row.unit) }}</span>
            </template>
          </el-table-column>
          <el-table-column :label="t('pages.cssUnits.colValue')" width="180">
            <template #default="{ row }">
              <span class="unit-value">{{ displayOf(row) }}</span>
            </template>
          </el-table-column>
          <el-table-column :label="t('pages.cssUnits.colFormula')" min-width="220">
            <template #default="{ row }">
              <span class="unit-formula">{{ formulaOf(row) }}</span>
            </template>
          </el-table-column>
        </el-table>
      </div>
    </el-card>

    <div class="note">
      <span class="note-title">{{ t('pages.cssUnits.noteTitle') }}</span>
      <ul class="note-list">
        <li>{{ t('pages.cssUnits.noteScale') }}</li>
        <li>{{ t('pages.cssUnits.notePercent') }}</li>
        <li>{{ t('pages.cssUnits.noteEm') }}</li>
        <li>{{ t('pages.cssUnits.noteVw') }}</li>
        <li>{{ t('pages.cssUnits.notePt') }}</li>
      </ul>
    </div>
  </div>
</template>

<style scoped lang="scss">
.css-units-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.panel {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 12px 16px;
  }
}

.value-row {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 8px 12px;
}

.field-label {
  font-size: var(--ydl-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.value-input {
  width: 160px;
}

.unit-select {
  width: 120px;
}

.value-actions {
  display: flex;
  gap: 8px;
  margin-left: auto;
}

.divider {
  margin: 12px 0;
}

.basis-title {
  margin-bottom: 8px;
  font-size: var(--ydl-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.basis-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(220px, 1fr));
  gap: 10px 20px;
}

.basis-item {
  display: grid;
  grid-template-columns: 84px 1fr;
  align-items: center;
  gap: 4px 8px;
}

.basis-label {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-regular);
}

.basis-hint {
  grid-column: 2;
  font-size: var(--ydl-font-xs);
  line-height: 1.5;
  color: var(--el-text-color-secondary);
}

.result {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    padding: 0;
    display: flex;
    flex-direction: column;
  }
}

.result-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  min-height: 24px;
}

.result-title {
  font-size: var(--ydl-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.table-wrap {
  flex: 1;
  min-height: 0;
}

.empty {
  flex: 1;
  display: flex;
  flex-direction: column;
  justify-content: center;
}

.empty-hint {
  margin: 0;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.unit-name {
  font-family: var(--ydl-font-mono);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.unit-value {
  font-family: var(--ydl-font-mono);
  font-size: var(--ydl-font-md);
  color: var(--el-color-primary);
}

.unit-formula {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.note {
  flex-shrink: 0;
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.note-title {
  font-size: var(--ydl-font-xs);
  font-weight: 600;
  color: var(--el-text-color-secondary);
}

.note-list {
  margin: 0;
  padding-left: 18px;
  font-size: var(--ydl-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}
</style>
