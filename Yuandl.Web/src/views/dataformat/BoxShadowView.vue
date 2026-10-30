<script setup lang="ts">
/**
 * 阴影 / 边框生成器（#58）—— 纯前端。
 *
 * 三类属性各管一段：`box-shadow`（多层、可内阴影）、`border-radius`（四角同值 /
 * 八值椭圆 / 正圆 / 胶囊）、`outline`（不占布局的描边）。
 * 页面只维护「一份参数 + 一份生成结果」，预览用的内联样式与复制出来的 CSS
 * 由同一组 computed 派生 —— 预览与复制结果不可能不一致。
 */
import { computed, reactive, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import CodeEditor from '@/components/CodeEditor.vue'
import { CopyDocument, Delete, Plus, RefreshLeft } from '@element-plus/icons-vue'

defineOptions({ name: 'dataformat-box-shadow' })

const { t } = useI18n()

/** 单层阴影参数 */
interface ShadowLayer {
  /** 稳定 key（增删层时不能让 Vue 复用到别的层的输入框状态） */
  id: number
  /** 内阴影 */
  inset: boolean
  /** 水平偏移 */
  x: number
  /** 垂直偏移 */
  y: number
  /** 模糊半径 */
  blur: number
  /** 扩展半径（负值收缩） */
  spread: number
  /** 颜色（支持 alpha） */
  color: string
}

/** 圆角模式 */
type RadiusMode = 'uniform' | 'ellipse' | 'circle' | 'pill'

/** 单个角的水平 / 垂直半径 */
interface Corner {
  h: number
  v: number
}

/** 自增 id（只用于列表 key，不参与输出） */
let nextLayerId = 2

/**
 * 默认阴影：中性黑 12% —— 写进**生成产物**的默认值，不是页面样式的配色。
 * 页面样式全部走主题 token，见文件末尾 style 段。
 */
const DEFAULT_COLOR = 'rgba(0, 0, 0, 0.12)'

/** 阴影层列表 */
const layers = ref<ShadowLayer[]>([
  { id: 1, inset: false, x: 0, y: 4, blur: 12, spread: 0, color: DEFAULT_COLOR },
])

/** 圆角模式（默认四角同值，最常用） */
const radiusMode = ref<RadiusMode>('uniform')
/** 四角同值模式的统一半径 */
const uniformRadius = ref(12)
/** 八值椭圆模式的四个角（顺序：左上、右上、右下、左下） */
const corners = reactive<Corner[]>([
  { h: 12, v: 12 },
  { h: 12, v: 12 },
  { h: 12, v: 12 },
  { h: 12, v: 12 },
])

/** outline 参数 */
const outline = reactive({
  width: 1,
  style: 'solid' as 'solid' | 'dashed' | 'dotted',
  offset: 2,
  color: DEFAULT_COLOR,
})

/** 线型下拉项 */
const outlineStyles: Array<'solid' | 'dashed' | 'dotted'> = ['solid', 'dashed', 'dotted']

/** 四个角的展示顺序与词条后缀 */
const cornerMeta = [
  { key: 'Tl', label: 'cornerTl' },
  { key: 'Tr', label: 'cornerTr' },
  { key: 'Br', label: 'cornerBr' },
  { key: 'Bl', label: 'cornerBl' },
]

/** 单层阴影的 CSS 片段 */
function layerCss(layer: ShadowLayer): string {
  const parts = [
    layer.inset ? 'inset' : '',
    `${layer.x}px`,
    `${layer.y}px`,
    `${layer.blur}px`,
    `${layer.spread}px`,
    layer.color,
  ]
  return parts.filter(Boolean).join(' ')
}

/** 整条 box-shadow 声明值（无层时为空串） */
const shadowValue = computed(() =>
  layers.value.length === 0 ? '' : layers.value.map(layerCss).join(', '),
)

/** 圆角声明值 */
const radiusValue = computed(() => {
  switch (radiusMode.value) {
    case 'uniform':
      return `${uniformRadius.value}px`
    case 'circle':
      return '50%'
    case 'pill':
      return '9999px'
    case 'ellipse': {
      const horizontal = corners.map((corner) => `${corner.h}px`).join(' ')
      const vertical = corners.map((corner) => `${corner.v}px`).join(' ')
      // 八个值完全相同时退化成四值写法，读起来更干净
      return horizontal === vertical
        ? horizontal
        : `${horizontal} / ${vertical}`
    }
    default:
      return ''
  }
})

/** outline 是否启用（线宽为 0 视为不要描边） */
const outlineEnabled = computed(() => outline.width > 0)

/** 完整 CSS 块 */
const cssBlock = computed(() => {
  const lines = ['.box {']
  lines.push(`  border-radius: ${radiusValue.value};`)
  if (shadowValue.value) {
    lines.push(`  box-shadow: ${shadowValue.value};`)
  }
  if (outlineEnabled.value) {
    lines.push(`  outline: ${outline.width}px ${outline.style} ${outline.color};`)
    lines.push(`  outline-offset: ${outline.offset}px;`)
  }
  lines.push('}')
  return lines.join('\n')
})

/** 预览区内联样式：与 cssBlock 同源 */
const previewStyle = computed(() => ({
  borderRadius: radiusValue.value,
  boxShadow: shadowValue.value || 'none',
  outline: outlineEnabled.value
    ? `${outline.width}px ${outline.style} ${outline.color}`
    : 'none',
  outlineOffset: `${outline.offset}px`,
}))

/** 新增一层：沿用最后一层的颜色，偏移取零，避免叠出一坨看不清的阴影 */
function addLayer(): void {
  const last = layers.value[layers.value.length - 1]
  layers.value.push({
    id: nextLayerId,
    inset: false,
    x: 0,
    y: last ? last.y + 2 : 2,
    blur: last ? Math.max(last.blur, 4) : 8,
    spread: 0,
    color: last?.color ?? DEFAULT_COLOR,
  })
  nextLayerId += 1
}

/** 删除指定层 */
function removeLayer(id: number): void {
  layers.value = layers.value.filter((layer) => layer.id !== id)
}

/** 应用预设：直接替换层列表 */
function applyPreset(preset: 'soft' | 'card' | 'float' | 'inset' | 'ring'): void {
  const presets: Record<typeof preset, ShadowLayer[]> = {
    soft: [{ id: 0, inset: false, x: 0, y: 2, blur: 6, spread: 0, color: DEFAULT_COLOR }],
    card: [{ id: 0, inset: false, x: 0, y: 4, blur: 12, spread: 0, color: DEFAULT_COLOR }],
    float: [
      { id: 0, inset: false, x: 0, y: 12, blur: 28, spread: -6, color: DEFAULT_COLOR },
      { id: 0, inset: false, x: 0, y: 2, blur: 6, spread: 0, color: 'rgba(0, 0, 0, 0.08)' },
    ],
    inset: [{ id: 0, inset: true, x: 0, y: 2, blur: 4, spread: 0, color: DEFAULT_COLOR }],
    ring: [{ id: 0, inset: false, x: 0, y: 0, blur: 0, spread: 3, color: 'rgba(0, 0, 0, 0.12)' }],
  }

  layers.value = presets[preset].map((layer) => {
    const copy = { ...layer, id: nextLayerId }
    nextLayerId += 1
    return copy
  })
}

/** 恢复初始参数 */
function reset(): void {
  layers.value = [{ id: nextLayerId, inset: false, x: 0, y: 4, blur: 12, spread: 0, color: DEFAULT_COLOR }]
  nextLayerId += 1
  radiusMode.value = 'uniform'
  uniformRadius.value = 12
  corners.splice(0, corners.length, { h: 12, v: 12 }, { h: 12, v: 12 }, { h: 12, v: 12 }, { h: 12, v: 12 })
  Object.assign(outline, { width: 1, style: 'solid', offset: 2, color: DEFAULT_COLOR })
}

/** 复制 CSS */
async function copyCss(): Promise<void> {
  try {
    await navigator.clipboard.writeText(cssBlock.value)
    ElMessage.success(t('pages.boxShadow.copied'))
  } catch (error) {
    ElMessage.error(
      t('pages.boxShadow.copyFailed', {
        msg: error instanceof Error ? error.message : String(error),
      }),
    )
  }
}
</script>

<template>
  <div class="shadow-page">
    <div class="workspace">
      <el-card shadow="never" class="panel preview-panel">
        <template #header>
          <div class="panel-header">
            <span class="panel-title">{{ t('pages.boxShadow.previewTitle') }}</span>
          </div>
        </template>

        <div class="preview-stage">
          <div class="preview-box" :style="previewStyle">
            <span class="preview-text">{{ t('pages.boxShadow.previewText') }}</span>
          </div>
        </div>

        <div class="code-header">
          <span class="panel-title">{{ t('pages.boxShadow.codeTitle') }}</span>
          <el-button size="small" text :icon="CopyDocument" @click="copyCss">{{ t('pages.boxShadow.copy') }}</el-button>
        </div>
        <div class="code-body">
          <CodeEditor :model-value="cssBlock" language="css" readonly />
        </div>
      </el-card>

      <el-card shadow="never" class="panel controls-panel">
        <template #header>
          <div class="panel-header">
            <span class="panel-title">{{ t('pages.boxShadow.shadowTitle') }}</span>
            <div class="header-actions">
              <el-button size="small" :icon="RefreshLeft" @click="reset">{{ t('pages.boxShadow.reset') }}</el-button>
              <el-button size="small" :icon="Plus" @click="addLayer">{{ t('pages.boxShadow.addLayer') }}</el-button>
            </div>
          </div>
        </template>

        <div class="controls-body">
          <div class="section">
            <div class="section-hint">{{ t('pages.boxShadow.shadowHint') }}</div>
            <div class="preset-row">
              <span class="preset-label">{{ t('pages.boxShadow.presetTitle') }}</span>
              <el-button size="small" text :icon="RefreshLeft" @click="applyPreset('soft')">{{ t('pages.boxShadow.presetSoft') }}</el-button>
              <el-button size="small" text :icon="RefreshLeft" @click="applyPreset('card')">{{ t('pages.boxShadow.presetCard') }}</el-button>
              <el-button size="small" text :icon="RefreshLeft" @click="applyPreset('float')">{{ t('pages.boxShadow.presetFloat') }}</el-button>
              <el-button size="small" text :icon="RefreshLeft" @click="applyPreset('inset')">{{ t('pages.boxShadow.presetInset') }}</el-button>
              <el-button size="small" text :icon="RefreshLeft" @click="applyPreset('ring')">{{ t('pages.boxShadow.presetRing') }}</el-button>
            </div>

            <el-empty
              v-if="layers.length === 0"
              :description="t('pages.boxShadow.addLayer')"
              :image-size="60"
              class="layer-empty"
            />

            <div v-for="(layer, index) in layers" :key="layer.id" class="layer">
              <div class="layer-header">
                <span class="layer-title">{{ t('pages.boxShadow.layer', { index: index + 1 }) }}</span>
                <el-switch v-model="layer.inset" size="small" :active-text="t('pages.boxShadow.inset')" />
                <el-button
                  class="layer-remove"
                  size="small"
                  text
                  type="danger"
                  :icon="Delete"
                  @click="removeLayer(layer.id)"
                >
                  {{ t('pages.boxShadow.removeLayer') }}
                </el-button>
              </div>

              <div class="layer-grid">
                <label class="field">
                  <span class="field-label">{{ t('pages.boxShadow.offsetX') }}</span>
                  <el-input-number v-model="layer.x" :step="1" controls-position="right" size="small" />
                </label>
                <label class="field">
                  <span class="field-label">{{ t('pages.boxShadow.offsetY') }}</span>
                  <el-input-number v-model="layer.y" :step="1" controls-position="right" size="small" />
                </label>
                <label class="field">
                  <span class="field-label">{{ t('pages.boxShadow.blur') }}</span>
                  <el-input-number v-model="layer.blur" :min="0" :step="1" controls-position="right" size="small" />
                </label>
                <label class="field">
                  <span class="field-label">{{ t('pages.boxShadow.spread') }}</span>
                  <el-input-number v-model="layer.spread" :step="1" controls-position="right" size="small" />
                </label>
                <label class="field field-color">
                  <span class="field-label">{{ t('pages.boxShadow.color') }}</span>
                  <el-color-picker v-model="layer.color" show-alpha size="small" />
                </label>
              </div>
            </div>
          </div>

          <el-divider class="divider" />

          <div class="section">
            <div class="section-header">
              <span class="section-title">{{ t('pages.boxShadow.radiusTitle') }}</span>
              <el-radio-group v-model="radiusMode" size="small">
                <el-radio-button value="uniform">{{ t('pages.boxShadow.modeUniform') }}</el-radio-button>
                <el-radio-button value="ellipse">{{ t('pages.boxShadow.modeEllipse') }}</el-radio-button>
                <el-radio-button value="circle">{{ t('pages.boxShadow.modeCircle') }}</el-radio-button>
                <el-radio-button value="pill">{{ t('pages.boxShadow.modePill') }}</el-radio-button>
              </el-radio-group>
            </div>

            <div v-if="radiusMode === 'uniform'" class="field field-inline">
              <span class="field-label">{{ t('pages.boxShadow.uniformRadius') }}</span>
              <el-slider v-model="uniformRadius" :min="0" :max="120" show-input size="small" />
            </div>

            <div v-else-if="radiusMode === 'ellipse'" class="corner-grid">
              <div v-for="(corner, index) in corners" :key="cornerMeta[index].key" class="corner">
                <span class="corner-label">{{ t(`pages.boxShadow.${cornerMeta[index].label}`) }}</span>
                <el-input-number
                  v-model="corner.h"
                  :min="0"
                  :max="200"
                  :step="1"
                  size="small"
                  controls-position="right"
                />
                <el-input-number
                  v-model="corner.v"
                  :min="0"
                  :max="200"
                  :step="1"
                  size="small"
                  controls-position="right"
                />
                <span class="corner-hint">
                  {{ t('pages.boxShadow.horizontal') }} / {{ t('pages.boxShadow.vertical') }}
                </span>
              </div>
            </div>

            <div v-else class="section-hint">{{ t('pages.boxShadow.noteCircle') }}</div>
          </div>

          <el-divider class="divider" />

          <div class="section">
            <div class="section-header">
              <span class="section-title">{{ t('pages.boxShadow.outlineTitle') }}</span>
              <el-radio-group v-model="outline.style" size="small" :disabled="!outlineEnabled">
                <el-radio-button v-for="item in outlineStyles" :key="item" :value="item">
                  {{ t(`pages.boxShadow.style${item.charAt(0).toUpperCase()}${item.slice(1)}`) }}
                </el-radio-button>
              </el-radio-group>
            </div>
            <div class="section-hint">{{ t('pages.boxShadow.outlineHint') }}</div>

            <div class="outline-grid">
              <label class="field">
                <span class="field-label">{{ t('pages.boxShadow.outlineWidth') }}</span>
                <el-input-number v-model="outline.width" :min="0" :max="12" :step="1" size="small" controls-position="right" />
              </label>
              <label class="field">
                <span class="field-label">{{ t('pages.boxShadow.outlineOffset') }}</span>
                <el-input-number v-model="outline.offset" :min="-12" :max="24" :step="1" size="small" controls-position="right" />
              </label>
              <label class="field field-color">
                <span class="field-label">{{ t('pages.boxShadow.color') }}</span>
                <el-color-picker v-model="outline.color" show-alpha size="small" />
              </label>
            </div>
          </div>

          <el-divider class="divider" />

          <div class="note">
            <span class="note-title">{{ t('pages.boxShadow.noteTitle') }}</span>
            <ul class="note-list">
              <li>{{ t('pages.boxShadow.noteLayer') }}</li>
              <li>{{ t('pages.boxShadow.noteSpread') }}</li>
              <li>{{ t('pages.boxShadow.noteRadius') }}</li>
              <li>{{ t('pages.boxShadow.noteOutline') }}</li>
            </ul>
          </div>
        </div>
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.shadow-page {
  display: flex;
  flex-direction: column;
  height: 100%;
  min-height: 0;
}

.workspace {
  display: grid;
  grid-template-columns: minmax(320px, 400px) 1fr;
  gap: 16px;
  flex: 1;
  min-height: 0;
}

.panel {
  display: flex;
  flex-direction: column;
  min-height: 0;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
    padding: 12px 16px;
  }
}

.panel-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  min-height: 24px;
}

.panel-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.header-actions {
  display: flex;
  gap: 8px;
}

.preview-stage {
  flex-shrink: 0;
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 220px;
  padding: 24px;
  border-radius: 6px;
  background: var(--el-fill-color-lighter);
  border: 1px solid var(--el-border-color-lighter);
}

.preview-box {
  display: flex;
  align-items: center;
  justify-content: center;
  width: 220px;
  height: 132px;
  background: var(--el-bg-color);
}

.preview-text {
  font-size: var(--yd-font-sm);
  color: var(--el-text-color-secondary);
}

.code-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  margin: 14px 0 6px;
}

.code-body {
  flex: 1;
  min-height: 120px;
  min-width: 0;
  display: flex;
}

.controls-body {
  flex: 1;
  min-height: 0;
  overflow-y: auto;
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding-right: 4px;
}

.section {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.section-header {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 8px 16px;
}

.section-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.section-hint {
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-secondary);
}

.preset-row {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 4px 8px;
}

.preset-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.layer {
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 10px 12px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--el-fill-color-blank);
}

.layer-header {
  display: flex;
  align-items: center;
  gap: 12px;
}

.layer-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.layer-remove {
  margin-left: auto;
}

.layer-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(150px, 1fr));
  gap: 8px 16px;
}

.field {
  display: flex;
  align-items: center;
  gap: 8px;
  font-size: var(--yd-font-xs);
}

.field-label {
  flex-shrink: 0;
  width: 66px;
  color: var(--el-text-color-secondary);
}

.field-color {
  min-width: 120px;
}

.field-inline {
  align-items: center;

  // 滑杆在 flex 行里默认不撑开，显式给增长权重，否则只剩几十像素
  :deep(.el-slider) {
    flex: 1;
    min-width: 0;
    margin-right: 12px;
  }
}

.corner-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(230px, 1fr));
  gap: 10px 20px;
}

.corner {
  display: grid;
  grid-template-columns: 60px 1fr 1fr;
  align-items: center;
  gap: 4px 8px;
}

.corner-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.corner-hint {
  grid-column: 2 / span 2;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
}

.outline-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(180px, 1fr));
  gap: 8px 16px;
}

.divider {
  margin: 8px 0;
}

.layer-empty {
  padding: 8px 0;
}

.note {
  display: flex;
  flex-direction: column;
  gap: 4px;
  padding-bottom: 4px;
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
