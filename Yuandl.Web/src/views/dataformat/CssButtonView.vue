<!--
  工具：CSS 按钮生成器（菜单：数据格式）
  路由：/dataformat/css-button
  前后端链路：无（纯前端实现）
-->

<script setup lang="ts">
/**
 * CSS 按钮生成器 —— 纯前端。
 *
 * · 预览是**真按钮**：基础态走内联样式；hover / active 用 CSS 变量桥接 ——
 *   内联样式只能写静态值，伪类必须靠样式表，把动态值挂到自定义属性上，
 *   固定的 :hover 规则读变量即可，两端各取所长。
 * · 产物与预览同源：一份参数同时派生内联样式与 CSS 文本。
 */

import CodeEditor from '@/components/CodeEditor.vue'
import { CopyDocument, RefreshLeft } from '@element-plus/icons-vue'

defineOptions({ name: 'dataformat-css-button' })

const { t } = useI18n()

/** 默认配色：写进产物的初值，不是页面配色 */
const PRIMARY = '#409eff'

/** 背景模式 */
type BgMode = 'solid' | 'gradient'

const text = ref('按 钮')
const fontSize = ref(14)
const textColor = ref('#ffffff')
const paddingX = ref(20)
const paddingY = ref(10)
const radius = ref(8)
const borderWidth = ref(0)
const borderColor = ref(PRIMARY)

const bgMode = ref<BgMode>('solid')
const bgColor = ref(PRIMARY)
const bgFrom = ref(PRIMARY)
const bgTo = ref('#67c23a')
const bgAngle = ref(135)

const shadow = reactive({ enabled: true, y: 2, blur: 8, color: 'rgba(64, 158, 255, 0.4)' })
const hover = reactive({ enabled: true, lift: 2, scale: 103, brightness: 108 })
const transitionMs = ref(200)

/** 背景声明值（预览与产物同源） */
const bgValue = computed(() =>
  bgMode.value === 'solid'
    ? bgColor.value
    : `linear-gradient(${bgAngle.value}deg, ${bgFrom.value}, ${bgTo.value})`,
)

/** 阴影声明值 */
const shadowValue = computed(() =>
  shadow.enabled ? `0 ${shadow.y}px ${shadow.blur}px ${shadow.color}` : 'none',
)

/** hover 变换值 */
const hoverTransform = computed(() => {
  if (!hover.enabled) return 'none'
  const parts: string[] = []
  if (hover.lift !== 0) parts.push(`translateY(-${hover.lift}px)`)
  if (hover.scale !== 100) parts.push(`scale(${(hover.scale / 100).toFixed(2)})`)
  return parts.length > 0 ? parts.join(' ') : 'none'
})

/** hover 亮度过滤值 */
const hoverFilter = computed(() =>
  hover.enabled && hover.brightness !== 100 ? `brightness(${(hover.brightness / 100).toFixed(2)})` : 'none',
)

/** 预览按钮样式：基础态 + 伪类用的自定义属性 */
const buttonStyle = computed(() => ({
  padding: `${paddingY.value}px ${paddingX.value}px`,
  fontSize: `${fontSize.value}px`,
  color: textColor.value,
  background: bgValue.value,
  border: borderWidth.value > 0 ? `${borderWidth.value}px solid ${borderColor.value}` : 'none',
  borderRadius: `${radius.value}px`,
  boxShadow: shadowValue.value,
  transition: `all ${transitionMs.value}ms ease`,
  // 伪类桥接变量：内联样式写不了 :hover，把动态值挂到自定义属性上
  '--btn-hover-transform': hoverTransform.value,
  '--btn-hover-filter': hoverFilter.value,
}))

/** 产物 CSS 块 */
const cssBlock = computed(() => {
  const lines = ['.yd-btn {']
  lines.push(`  padding: ${paddingY.value}px ${paddingX.value}px;`)
  lines.push(`  font-size: ${fontSize.value}px;`)
  lines.push(`  color: ${textColor.value};`)
  lines.push(`  background: ${bgValue.value};`)
  if (borderWidth.value > 0) lines.push(`  border: ${borderWidth.value}px solid ${borderColor.value};`)
  lines.push(`  border-radius: ${radius.value}px;`)
  if (shadow.enabled) lines.push(`  box-shadow: ${shadowValue.value};`)
  lines.push('  cursor: pointer;')
  if (hover.enabled) lines.push(`  transition: all ${transitionMs.value}ms ease;`)
  lines.push('}')

  if (hover.enabled) {
    lines.push('')
    lines.push('.yd-btn:hover {')
    if (hoverTransform.value !== 'none') lines.push(`  transform: ${hoverTransform.value};`)
    if (hoverFilter.value !== 'none') lines.push(`  filter: ${hoverFilter.value};`)
    lines.push('}')
    lines.push('')
    lines.push('.yd-btn:active {')
    lines.push('  transform: scale(0.97);')
    lines.push('}')
  }
  return lines.join('\n')
})

/**
 * 常用预设（14 种）：整组替换成典型按钮观感。
 * key 即词条后缀（pages.cssButton.<key>），数据不翻译。
 */
interface CssButtonPreset {
  /** 词条后缀，同时用作列表 key 与显示名（`pages.cssButton.<key>`） */
  key: string
  /** 应用该预设：直接改写本页所有样式 `ref` / `reactive` 的当前值 */
  apply: () => void
}

const PRESETS: CssButtonPreset[] = [
  {
    key: 'presetPrimary',
    apply: () => {
      text.value = '按 钮'
      fontSize.value = 14
      textColor.value = '#ffffff'
      paddingX.value = 20
      paddingY.value = 10
      radius.value = 8
      borderWidth.value = 0
      bgMode.value = 'solid'
      bgColor.value = PRIMARY
      Object.assign(shadow, { enabled: true, y: 2, blur: 8, color: 'rgba(64, 158, 255, 0.4)' })
      Object.assign(hover, { enabled: true, lift: 2, scale: 103, brightness: 108 })
      transitionMs.value = 200
    },
  },
  {
    key: 'presetGradient',
    apply: () => {
      text.value = '渐变按钮'
      fontSize.value = 14
      textColor.value = '#ffffff'
      paddingX.value = 22
      paddingY.value = 11
      radius.value = 999
      borderWidth.value = 0
      bgMode.value = 'gradient'
      bgFrom.value = '#409eff'
      bgTo.value = '#9a5cf5'
      bgAngle.value = 135
      Object.assign(shadow, { enabled: true, y: 4, blur: 14, color: 'rgba(154, 92, 245, 0.45)' })
      Object.assign(hover, { enabled: true, lift: 3, scale: 102, brightness: 110 })
      transitionMs.value = 250
    },
  },
  {
    key: 'presetOutline',
    apply: () => {
      text.value = '描边按钮'
      fontSize.value = 14
      textColor.value = PRIMARY
      paddingX.value = 20
      paddingY.value = 10
      radius.value = 8
      borderWidth.value = 1
      borderColor.value = PRIMARY
      bgMode.value = 'solid'
      bgColor.value = 'transparent'
      Object.assign(shadow, { enabled: false, y: 2, blur: 8, color: 'rgba(64, 158, 255, 0.4)' })
      Object.assign(hover, { enabled: true, lift: 1, scale: 100, brightness: 100 })
      transitionMs.value = 200
    },
  },
  {
    key: 'presetPill',
    apply: () => {
      text.value = '胶囊按钮'
      fontSize.value = 13
      textColor.value = '#ffffff'
      paddingX.value = 26
      paddingY.value = 10
      radius.value = 999
      borderWidth.value = 0
      bgMode.value = 'solid'
      bgColor.value = '#67c23a'
      Object.assign(shadow, { enabled: true, y: 2, blur: 10, color: 'rgba(103, 194, 58, 0.4)' })
      Object.assign(hover, { enabled: true, lift: 2, scale: 104, brightness: 106 })
      transitionMs.value = 180
    },
  },
  {
    key: 'presetGhost',
    apply: () => {
      text.value = '幽灵按钮'
      fontSize.value = 14
      textColor.value = 'var(--el-text-color-regular)'
      paddingX.value = 20
      paddingY.value = 10
      radius.value = 6
      borderWidth.value = 1
      borderColor.value = 'rgba(144, 147, 153, 0.5)'
      bgMode.value = 'solid'
      bgColor.value = 'transparent'
      Object.assign(shadow, { enabled: false, y: 2, blur: 8, color: 'rgba(0, 0, 0, 0.2)' })
      Object.assign(hover, { enabled: true, lift: 0, scale: 100, brightness: 100 })
      transitionMs.value = 200
    },
  },
  {
    key: 'presetGlass',
    apply: () => {
      text.value = '玻璃按钮'
      fontSize.value = 14
      textColor.value = PRIMARY
      paddingX.value = 24
      paddingY.value = 11
      radius.value = 12
      borderWidth.value = 1
      borderColor.value = 'rgba(64, 158, 255, 0.45)'
      bgMode.value = 'solid'
      bgColor.value = 'rgba(64, 158, 255, 0.16)'
      Object.assign(shadow, { enabled: true, y: 4, blur: 18, color: 'rgba(64, 158, 255, 0.22)' })
      Object.assign(hover, { enabled: true, lift: 2, scale: 102, brightness: 112 })
      transitionMs.value = 250
    },
  },
  {
    key: 'presetRipple',
    apply: () => {
      text.value = '水波按钮'
      fontSize.value = 14
      textColor.value = '#ffffff'
      paddingX.value = 24
      paddingY.value = 11
      radius.value = 999
      borderWidth.value = 0
      bgMode.value = 'gradient'
      bgFrom.value = '#36d1dc'
      bgTo.value = '#5b86e5'
      bgAngle.value = 120
      Object.assign(shadow, { enabled: true, y: 4, blur: 14, color: 'rgba(54, 209, 220, 0.45)' })
      Object.assign(hover, { enabled: true, lift: 2, scale: 105, brightness: 106 })
      transitionMs.value = 280
    },
  },
  {
    key: 'presetNeon',
    apply: () => {
      text.value = '霓虹按钮'
      fontSize.value = 14
      textColor.value = '#22d3ee'
      paddingX.value = 22
      paddingY.value = 10
      radius.value = 8
      borderWidth.value = 1
      borderColor.value = '#22d3ee'
      bgMode.value = 'solid'
      bgColor.value = '#0f172a'
      Object.assign(shadow, { enabled: true, y: 0, blur: 14, color: 'rgba(34, 211, 238, 0.55)' })
      Object.assign(hover, { enabled: true, lift: 0, scale: 101, brightness: 118 })
      transitionMs.value = 200
    },
  },
  {
    key: 'presetSoft',
    apply: () => {
      text.value = '软糖按钮'
      fontSize.value = 14
      textColor.value = '#ffffff'
      paddingX.value = 24
      paddingY.value = 11
      radius.value = 999
      borderWidth.value = 0
      bgMode.value = 'solid'
      bgColor.value = '#f472b6'
      Object.assign(shadow, { enabled: true, y: 3, blur: 12, color: 'rgba(244, 114, 182, 0.5)' })
      Object.assign(hover, { enabled: true, lift: 2, scale: 105, brightness: 105 })
      transitionMs.value = 220
    },
  },
  {
    key: 'preset3d',
    apply: () => {
      text.value = '立体按钮'
      fontSize.value = 14
      textColor.value = '#ffffff'
      paddingX.value = 22
      paddingY.value = 10
      radius.value = 8
      borderWidth.value = 0
      bgMode.value = 'solid'
      bgColor.value = '#f59e0b'
      Object.assign(shadow, { enabled: true, y: 4, blur: 0, color: 'rgba(180, 83, 9, 0.9)' })
      Object.assign(hover, { enabled: true, lift: 1, scale: 100, brightness: 104 })
      transitionMs.value = 120
    },
  },
  {
    key: 'presetDanger',
    apply: () => {
      text.value = '危险按钮'
      fontSize.value = 14
      textColor.value = '#ffffff'
      paddingX.value = 20
      paddingY.value = 10
      radius.value = 8
      borderWidth.value = 0
      bgMode.value = 'solid'
      bgColor.value = '#f56c6c'
      Object.assign(shadow, { enabled: true, y: 2, blur: 10, color: 'rgba(245, 108, 108, 0.4)' })
      Object.assign(hover, { enabled: true, lift: 2, scale: 103, brightness: 108 })
      transitionMs.value = 200
    },
  },
  {
    key: 'presetDark',
    apply: () => {
      text.value = '暗黑按钮'
      fontSize.value = 14
      textColor.value = '#ffffff'
      paddingX.value = 22
      paddingY.value = 10
      radius.value = 6
      borderWidth.value = 0
      bgMode.value = 'solid'
      bgColor.value = '#303133'
      Object.assign(shadow, { enabled: true, y: 3, blur: 10, color: 'rgba(0, 0, 0, 0.3)' })
      Object.assign(hover, { enabled: true, lift: 2, scale: 102, brightness: 115 })
      transitionMs.value = 200
    },
  },
  {
    key: 'presetVivid',
    apply: () => {
      text.value = '活力按钮'
      fontSize.value = 14
      textColor.value = '#ffffff'
      paddingX.value = 24
      paddingY.value = 11
      radius.value = 10
      borderWidth.value = 0
      bgMode.value = 'gradient'
      bgFrom.value = '#f97316'
      bgTo.value = '#ec4899'
      bgAngle.value = 120
      Object.assign(shadow, { enabled: true, y: 4, blur: 14, color: 'rgba(236, 72, 153, 0.45)' })
      Object.assign(hover, { enabled: true, lift: 3, scale: 103, brightness: 108 })
      transitionMs.value = 250
    },
  },
  {
    key: 'presetForest',
    apply: () => {
      text.value = '自然按钮'
      fontSize.value = 14
      textColor.value = '#ffffff'
      paddingX.value = 22
      paddingY.value = 10
      radius.value = 14
      borderWidth.value = 0
      bgMode.value = 'gradient'
      bgFrom.value = '#11998e'
      bgTo.value = '#38ef7d'
      bgAngle.value = 135
      Object.assign(shadow, { enabled: true, y: 3, blur: 12, color: 'rgba(17, 153, 142, 0.4)' })
      Object.assign(hover, { enabled: true, lift: 2, scale: 103, brightness: 106 })
      transitionMs.value = 240
    },
  },
]

/** 当前选中的预设 key（el-select 的 v-model，保持显示便于滚轮连续切换） */
const presetKey = ref('')

/** 下拉选中预设：应用并保持选中态显示 */
function onPresetChange(key: string): void {
  const preset = PRESETS.find((item) => item.key === key)
  if (preset) preset.apply()
}

/** 滚轮在预设下拉上滚动时同步切换预设（上滚上一个 / 下滚下一个，循环） */
function onPresetWheel(event: WheelEvent): void {
  const delta = event.deltaY > 0 ? 1 : -1
  const current = PRESETS.findIndex((item) => item.key === presetKey.value)
  const next = (current + delta + PRESETS.length) % PRESETS.length
  presetKey.value = PRESETS[next].key
  PRESETS[next].apply()
}

/** 可折叠的配置组（el-collapse 的 v-model，默认全部收起） */
const openSections = ref<string[]>([])

/** 恢复初始参数 */
function reset(): void {
  PRESETS[0].apply()
  bgTo.value = '#67c23a'
  bgAngle.value = 135
}

/** 复制 CSS */
async function copyCss(): Promise<void> {
  try {
    await navigator.clipboard.writeText(cssBlock.value)
    ElMessage.success(t('pages.cssButton.copied'))
  } catch (error) {
    ElMessage.error(
      t('pages.cssButton.copyFailed', { msg: error instanceof Error ? error.message : String(error) }),
    )
  }
}
</script>

<template>
  <div class="button-page">
    <div class="workspace">
      <el-card shadow="never" class="panel preview-panel">
        <template #header>
          <div class="panel-header">
            <span class="panel-title">{{ t('pages.cssButton.previewTitle') }}</span>
          </div>
        </template>

        <div class="preview-stage">
          <button type="button" class="demo-btn" :style="buttonStyle">{{ text }}</button>
          <div class="stage-hint">{{ t('pages.cssButton.previewHint') }}</div>
        </div>

        <div class="code-header">
          <span class="panel-title">{{ t('pages.cssButton.codeTitle') }}</span>
          <el-button size="small" text :icon="CopyDocument" @click="copyCss">{{ t('pages.cssButton.copy') }}</el-button>
        </div>
        <div class="code-body">
          <CodeEditor :model-value="cssBlock" language="css" readonly />
        </div>
      </el-card>

      <el-card shadow="never" class="panel controls-panel">
        <template #header>
          <div class="panel-header">
            <span class="panel-title">{{ t('pages.cssButton.textTitle') }}</span>
            <el-button size="small" :icon="RefreshLeft" @click="reset">{{ t('pages.cssButton.reset') }}</el-button>
          </div>
        </template>

        <div class="controls-body">
          <div class="section">
            <div class="preset-row">
              <span class="preset-label">{{ t('pages.cssButton.presetTitle') }}</span>
              <el-select
                v-model="presetKey"
                class="preset-select"
                filterable
                :placeholder="t('pages.cssButton.presetPick')"
                @change="onPresetChange"
                @wheel.prevent="onPresetWheel"
              >
                <el-option
                  v-for="preset in PRESETS"
                  :key="preset.key"
                  :label="t(`pages.cssButton.${preset.key}`)"
                  :value="preset.key"
                />
              </el-select>
            </div>

            <label class="field">
              <span class="field-label">{{ t('pages.cssButton.textContent') }}</span>
              <el-input v-model="text" :maxlength="20" />
            </label>
            <div class="param-grid">
              <label class="field">
                <span class="field-label">{{ t('pages.cssButton.fontSize') }}</span>
                <el-input-number v-model="fontSize" :min="10" :max="28" :step="1" controls-position="right" />
              </label>
              <label class="field">
                <span class="field-label">{{ t('pages.cssButton.textColor') }}</span>
                <el-color-picker v-model="textColor" />
              </label>
            </div>
          </div>

          <el-collapse v-model="openSections" class="cfg-collapse">
            <el-collapse-item name="size" :title="t('pages.cssButton.sizeTitle')">
              <div class="param-grid">
                <label class="field">
                  <span class="field-label">{{ t('pages.cssButton.paddingX') }}</span>
                  <el-input-number v-model="paddingX" :min="0" :max="64" :step="1" controls-position="right" />
                </label>
                <label class="field">
                  <span class="field-label">{{ t('pages.cssButton.paddingY') }}</span>
                  <el-input-number v-model="paddingY" :min="0" :max="40" :step="1" controls-position="right" />
                </label>
                <label class="field">
                  <span class="field-label">{{ t('pages.cssButton.radius') }}</span>
                  <el-input-number v-model="radius" :min="0" :max="999" :step="1" controls-position="right" />
                </label>
                <label class="field">
                  <span class="field-label">{{ t('pages.cssButton.borderWidth') }}</span>
                  <el-input-number v-model="borderWidth" :min="0" :max="6" :step="1" controls-position="right" />
                </label>
                <label v-if="borderWidth > 0" class="field">
                  <span class="field-label">{{ t('pages.cssButton.borderColor') }}</span>
                  <el-color-picker v-model="borderColor" />
                </label>
              </div>
            </el-collapse-item>

            <el-collapse-item name="bg">
              <template #title>
                <div class="collapse-title">
                  <span>{{ t('pages.cssButton.bgTitle') }}</span>
                  <el-radio-group v-model="bgMode" @click.stop>
                    <el-radio-button value="solid">{{ t('pages.cssButton.bgSolid') }}</el-radio-button>
                    <el-radio-button value="gradient">{{ t('pages.cssButton.bgGradient') }}</el-radio-button>
                  </el-radio-group>
                </div>
              </template>
              <div v-if="bgMode === 'solid'" class="param-grid">
                <label class="field">
                  <span class="field-label">{{ t('pages.cssButton.bgColor') }}</span>
                  <el-color-picker v-model="bgColor" />
                </label>
              </div>
              <div v-else class="param-grid">
                <label class="field">
                  <span class="field-label">{{ t('pages.cssButton.bgColorFrom') }}</span>
                  <el-color-picker v-model="bgFrom" />
                </label>
                <label class="field">
                  <span class="field-label">{{ t('pages.cssButton.bgColorTo') }}</span>
                  <el-color-picker v-model="bgTo" />
                </label>
                <label class="field">
                  <span class="field-label">{{ t('pages.cssButton.gradientAngle') }}</span>
                  <el-input-number v-model="bgAngle" :min="0" :max="360" :step="5" controls-position="right" />
                </label>
              </div>
            </el-collapse-item>

            <el-collapse-item name="shadow">
              <template #title>
                <div class="collapse-title">
                  <span>{{ t('pages.cssButton.shadowTitle') }}</span>
                  <el-switch v-model="shadow.enabled" :active-text="t('pages.cssButton.shadowEnabled')" @click.stop />
                </div>
              </template>
              <div v-if="shadow.enabled" class="param-grid">
                <label class="field">
                  <span class="field-label">{{ t('pages.cssButton.shadowY') }}</span>
                  <el-input-number v-model="shadow.y" :step="1" controls-position="right" />
                </label>
                <label class="field">
                  <span class="field-label">{{ t('pages.cssButton.shadowBlur') }}</span>
                  <el-input-number v-model="shadow.blur" :min="0" :step="1" controls-position="right" />
                </label>
                <label class="field">
                  <span class="field-label">{{ t('pages.cssButton.shadowColor') }}</span>
                  <el-color-picker v-model="shadow.color" show-alpha color-format="rgb" />
                </label>
              </div>
            </el-collapse-item>

            <el-collapse-item name="hover">
              <template #title>
                <div class="collapse-title">
                  <span>{{ t('pages.cssButton.hoverTitle') }}</span>
                  <el-switch v-model="hover.enabled" :active-text="t('pages.cssButton.hoverEnabled')" @click.stop />
                </div>
              </template>
              <div v-if="hover.enabled" class="param-grid">
                <label class="field">
                  <span class="field-label">{{ t('pages.cssButton.hoverLift') }}</span>
                  <el-input-number v-model="hover.lift" :min="0" :max="16" :step="1" controls-position="right" />
                </label>
                <label class="field">
                  <span class="field-label">{{ t('pages.cssButton.hoverScale') }}</span>
                  <el-input-number v-model="hover.scale" :min="100" :max="130" :step="1" controls-position="right" />
                </label>
                <label class="field">
                  <span class="field-label">{{ t('pages.cssButton.hoverBrightness') }}</span>
                  <el-input-number v-model="hover.brightness" :min="100" :max="150" :step="1" controls-position="right" />
                </label>
                <label class="field">
                  <span class="field-label">{{ t('pages.cssButton.transitionMs') }}</span>
                  <el-input-number v-model="transitionMs" :min="0" :max="1000" :step="50" controls-position="right" />
                </label>
              </div>
            </el-collapse-item>
          </el-collapse>
        </div>
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.button-page {
  display: flex;
  flex-direction: column;
  height: 100%;
  min-height: 0;
}

.workspace {
  display: grid;
  grid-template-columns: minmax(380px, 480px) 1fr;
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
  font-size: var(--ydl-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.section-title {
  font-size: var(--ydl-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.preview-stage {
  flex-shrink: 0;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 14px;
  min-height: 170px;
  padding: 24px;
  border-radius: 6px;
  background: var(--el-fill-color-lighter);
  border: 1px solid var(--el-border-color-lighter);
}

// 预览真按钮：基础态全部来自内联样式，伪类只负责读自定义属性
.demo-btn {
  outline: none;
  font-family: inherit;
  line-height: 1;

  &:hover {
    transform: var(--btn-hover-transform, none);
    filter: var(--btn-hover-filter, none);
  }

  &:active {
    transform: scale(0.97);
  }
}

.stage-hint {
  font-size: var(--ydl-font-xs);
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
  min-height: 140px;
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

.preset-row {
  display: flex;
  align-items: center;
  gap: 8px;
}

.preset-select {
  flex: 1;
  min-width: 0;

  // 预设下拉美化：默认高度（不用 small）、圆角、浅底 hover；
  // 焦点态去掉 EP 默认的蓝色描边框，改为中性深描边 + 浅底做轻量指示
  :deep(.el-select__wrapper) {
    border-radius: 6px;
    outline: none;
    transition: box-shadow 0.15s ease, background-color 0.15s ease;

    &:hover {
      background-color: var(--el-fill-color-lighter);
    }

    &.is-focused {
      box-shadow: 0 0 0 1px var(--el-border-color-darker) inset;
      background-color: var(--el-fill-color-light);
    }
  }
}

.preset-label {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

// 配置组折叠：标题行左文右控件
.cfg-collapse {
  border-top: none;
  border-bottom: none;

  :deep(.el-collapse-item__header) {
    height: 34px;
    padding: 0 2px;
    border-bottom: none;
    font-size: var(--ydl-font-xs);
    font-weight: 600;
    color: var(--el-text-color-regular);
  }

  :deep(.el-collapse-item__wrap) {
    border-bottom: none;
    background: transparent;
  }

  :deep(.el-collapse-item__content) {
    padding: 2px 2px 10px;
  }

  :deep(.el-collapse-item__header.is-active) {
    border-bottom: none;
  }
}

.collapse-title {
  display: flex;
  flex: 1;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  padding-right: 8px;
  font-size: var(--ydl-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.param-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(190px, 1fr));
  gap: 8px 16px;
}

.field {
  display: flex;
  align-items: center;
  gap: 8px;
  font-size: var(--ydl-font-xs);
}

.field-label {
  flex-shrink: 0;
  width: 66px;
  color: var(--el-text-color-secondary);
}
</style>
