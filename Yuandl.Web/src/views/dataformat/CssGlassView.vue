<!--
  工具：毛玻璃效果生成器（菜单：数据格式）
  路由：/dataformat/glass
  前后端链路：无（纯前端实现）
-->

<script setup lang="ts">
/**
 * 毛玻璃效果生成器 —— 纯前端。
 *
 * · 核心是 backdrop-filter（对元素**背后**的内容做磨砂），预览里卡片浮在
 *   彩色渐变背景上，效果一眼可见；filter: blur 是把元素自身糊掉，不是毛玻璃。
 * · 预览与产物同源：玻璃卡片的内联样式与复制的 CSS 由同一组 computed 派生。
 * · backdrop-filter 需要 -webkit- 前缀覆盖旧 Safari（TitleBar 同款写法）。
 */

import CodeEditor from '@/components/CodeEditor.vue'
import { CopyDocument, RefreshLeft } from '@element-plus/icons-vue'

defineOptions({ name: 'dataformat-glass' })

const { t } = useI18n()

/** 预览背景（页面装饰，不进产物） */
type Backdrop = 'aurora' | 'sunset' | 'mesh'

/** 磨砂参数 */
const frost = reactive({ blur: 20, saturate: 150, brightness: 100 })
/** 底色（决定浅磨砂 / 深烟熏的观感） */
const tint = ref('rgba(255, 255, 255, 0.18)')
/** 描边 */
const border = reactive({ enabled: true, width: 1, color: 'rgba(255, 255, 255, 0.35)' })
/** 投影 */
const shadow = reactive({ enabled: true, y: 8, blur: 32, color: 'rgba(0, 0, 0, 0.15)' })
/** 圆角 */
const radius = ref(16)
/** 兼容性：-webkit- 前缀 */
const webkitPrefix = ref(true)

/** 当前预览背景 */
const backdrop = ref<Backdrop>('aurora')

/** 预览背景样式（渐变属装饰，固定色板） */
const backdropStyle = computed(() => {
  switch (backdrop.value) {
    case 'aurora':
      return { background: 'linear-gradient(135deg, #667eea 0%, #764ba2 35%, #f093fb 100%)' }
    case 'sunset':
      return { background: 'linear-gradient(135deg, #fa709a 0%, #fee140 100%)' }
    case 'mesh':
      return {
        background:
          'radial-gradient(circle at 20% 30%, #ff9a9e 0 18%, transparent 40%), radial-gradient(circle at 75% 20%, #a18cd1 0 20%, transparent 45%), radial-gradient(circle at 60% 75%, #84fab0 0 18%, transparent 42%), linear-gradient(120deg, #fbc2eb 0%, #a6c1ee 100%)',
      }
    default:
      return {}
  }
})

/** backdrop-filter 声明值（预览与产物同源） */
const backdropValue = computed(() => {
  const parts = [`blur(${frost.blur}px)`]
  if (frost.saturate !== 100) parts.push(`saturate(${frost.saturate}%)`)
  if (frost.brightness !== 100) parts.push(`brightness(${frost.brightness}%)`)
  return parts.join(' ')
})

/** 判断底色是浅是深：决定玻璃卡片上的文字颜色（纯演示辅助，不进产物） */
function isLightTint(value: string): boolean {
  const match = value.match(/(\d+)\s*,\s*(\d+)\s*,\s*(\d+)/)
  if (!match) return true
  const [red, green, blue] = [Number(match[1]), Number(match[2]), Number(match[3])]
  return 0.299 * red + 0.587 * green + 0.114 * blue > 140
}

/** 玻璃卡片预览样式 */
const glassStyle = computed(() => {
  const style: Record<string, string> = {
    background: tint.value,
    backdropFilter: backdropValue.value,
    borderRadius: `${radius.value}px`,
    // 深色底配浅字、浅色底配深字，演示时两种预设都看得清
    color: isLightTint(tint.value) ? 'var(--el-text-color-primary)' : '#fff',
  }
  if (border.enabled) style.border = `${border.width}px solid ${border.color}`
  if (shadow.enabled) style.boxShadow = `0 ${shadow.y}px ${shadow.blur}px ${shadow.color}`
  return style
})

/** 产物 CSS 块 */
const cssBlock = computed(() => {
  const lines = ['.glass {', `  background: ${tint.value};`]
  if (webkitPrefix.value) lines.push(`  -webkit-backdrop-filter: ${backdropValue.value};`)
  lines.push(`  backdrop-filter: ${backdropValue.value};`)
  if (border.enabled) lines.push(`  border: ${border.width}px solid ${border.color};`)
  lines.push(`  border-radius: ${radius.value}px;`)
  if (shadow.enabled) lines.push(`  box-shadow: 0 ${shadow.y}px ${shadow.blur}px ${shadow.color};`)
  lines.push('}')
  return lines.join('\n')
})

/** 应用预设：整组替换成典型观感 */
function applyPreset(preset: 'light' | 'dark' | 'heavy' | 'ios' | 'card'): void {
  const map: Record<typeof preset, () => void> = {
    light: () => {
      Object.assign(frost, { blur: 16, saturate: 150, brightness: 100 })
      tint.value = 'rgba(255, 255, 255, 0.22)'
      Object.assign(border, { enabled: true, width: 1, color: 'rgba(255, 255, 255, 0.4)' })
      Object.assign(shadow, { enabled: true, y: 8, blur: 32, color: 'rgba(0, 0, 0, 0.12)' })
      radius.value = 16
    },
    dark: () => {
      Object.assign(frost, { blur: 14, saturate: 120, brightness: 90 })
      tint.value = 'rgba(15, 15, 20, 0.45)'
      Object.assign(border, { enabled: true, width: 1, color: 'rgba(255, 255, 255, 0.12)' })
      Object.assign(shadow, { enabled: true, y: 10, blur: 36, color: 'rgba(0, 0, 0, 0.35)' })
      radius.value = 14
    },
    heavy: () => {
      Object.assign(frost, { blur: 40, saturate: 180, brightness: 105 })
      tint.value = 'rgba(255, 255, 255, 0.14)'
      Object.assign(border, { enabled: true, width: 1, color: 'rgba(255, 255, 255, 0.3)' })
      Object.assign(shadow, { enabled: true, y: 12, blur: 48, color: 'rgba(0, 0, 0, 0.18)' })
      radius.value = 20
    },
    ios: () => {
      Object.assign(frost, { blur: 30, saturate: 160, brightness: 100 })
      tint.value = 'rgba(250, 250, 250, 0.72)'
      Object.assign(border, { enabled: false, width: 1, color: 'rgba(255, 255, 255, 0.35)' })
      Object.assign(shadow, { enabled: true, y: 18, blur: 50, color: 'rgba(0, 0, 0, 0.22)' })
      radius.value = 22
    },
    card: () => {
      Object.assign(frost, { blur: 12, saturate: 140, brightness: 100 })
      tint.value = 'rgba(255, 255, 255, 0.32)'
      Object.assign(border, { enabled: true, width: 1, color: 'rgba(255, 255, 255, 0.5)' })
      Object.assign(shadow, { enabled: true, y: 6, blur: 24, color: 'rgba(31, 38, 135, 0.2)' })
      radius.value = 12
    },
  }
  map[preset]()
}

/** 恢复初始参数 */
function reset(): void {
  Object.assign(frost, { blur: 20, saturate: 150, brightness: 100 })
  tint.value = 'rgba(255, 255, 255, 0.18)'
  Object.assign(border, { enabled: true, width: 1, color: 'rgba(255, 255, 255, 0.35)' })
  Object.assign(shadow, { enabled: true, y: 8, blur: 32, color: 'rgba(0, 0, 0, 0.15)' })
  radius.value = 16
  webkitPrefix.value = true
}

/** 复制 CSS */
async function copyCss(): Promise<void> {
  try {
    await navigator.clipboard.writeText(cssBlock.value)
    ElMessage.success(t('pages.glass.copied'))
  } catch (error) {
    ElMessage.error(
      t('pages.glass.copyFailed', { msg: error instanceof Error ? error.message : String(error) }),
    )
  }
}
</script>

<template>
  <div class="glass-page">
    <div class="workspace">
      <el-card shadow="never" class="panel preview-panel">
        <template #header>
          <div class="panel-header">
            <span class="panel-title">{{ t('pages.glass.previewTitle') }}</span>
            <el-radio-group v-model="backdrop">
              <el-radio-button value="aurora">{{ t('pages.glass.bgAurora') }}</el-radio-button>
              <el-radio-button value="sunset">{{ t('pages.glass.bgSunset') }}</el-radio-button>
              <el-radio-button value="mesh">{{ t('pages.glass.bgMesh') }}</el-radio-button>
            </el-radio-group>
          </div>
        </template>

        <div class="preview-stage" :style="backdropStyle">
          <div class="glass-card" :style="glassStyle">
            <span class="glass-title">{{ t('pages.glass.previewText') }}</span>
            <span class="glass-sub">{{ t('pages.glass.previewHint') }}</span>
          </div>
        </div>

        <div class="code-header">
          <span class="panel-title">{{ t('pages.glass.codeTitle') }}</span>
          <el-button size="small" text :icon="CopyDocument" @click="copyCss">{{ t('pages.glass.copy') }}</el-button>
        </div>
        <div class="code-body">
          <CodeEditor :model-value="cssBlock" language="css" readonly />
        </div>
      </el-card>

      <el-card shadow="never" class="panel controls-panel">
        <template #header>
          <div class="panel-header">
            <span class="panel-title">{{ t('pages.glass.blurTitle') }}</span>
            <el-button size="small" :icon="RefreshLeft" @click="reset">{{ t('pages.glass.reset') }}</el-button>
          </div>
        </template>

        <div class="controls-body">
          <div class="section">
            <div class="preset-row">
              <span class="preset-label">{{ t('pages.glass.presetTitle') }}</span>
              <el-button size="small" text @click="applyPreset('light')">{{ t('pages.glass.presetLight') }}</el-button>
              <el-button size="small" text @click="applyPreset('dark')">{{ t('pages.glass.presetDark') }}</el-button>
              <el-button size="small" text @click="applyPreset('heavy')">{{ t('pages.glass.presetFrost') }}</el-button>
              <el-button size="small" text @click="applyPreset('ios')">{{ t('pages.glass.presetIos') }}</el-button>
              <el-button size="small" text @click="applyPreset('card')">{{ t('pages.glass.presetCard') }}</el-button>
            </div>

            <label class="field">
              <span class="field-label">{{ t('pages.glass.blur') }}</span>
              <el-slider v-model="frost.blur" :min="0" :max="60" show-input />
            </label>
            <label class="field">
              <span class="field-label">{{ t('pages.glass.saturate') }}</span>
              <el-slider v-model="frost.saturate" :min="0" :max="300" show-input />
            </label>
            <label class="field">
              <span class="field-label">{{ t('pages.glass.brightness') }}</span>
              <el-slider v-model="frost.brightness" :min="40" :max="160" show-input />
            </label>
            <div class="section-hint">{{ t('pages.glass.blurHint') }}</div>
          </div>

          <el-divider class="divider" />

          <div class="section">
            <div class="section-title">{{ t('pages.glass.tintTitle') }}</div>
            <label class="field">
              <span class="field-label">{{ t('pages.glass.tintColor') }}</span>
              <el-color-picker v-model="tint" show-alpha color-format="rgb" />
              <code class="color-value">{{ tint }}</code>
            </label>
            <div class="section-hint">{{ t('pages.glass.tintHint') }}</div>
          </div>

          <el-divider class="divider" />

          <div class="section">
            <div class="section-header">
              <span class="section-title">{{ t('pages.glass.borderTitle') }}</span>
              <el-switch v-model="border.enabled" :active-text="t('pages.glass.borderEnabled')" />
            </div>
            <div v-if="border.enabled" class="param-grid">
              <label class="field">
                <span class="field-label">{{ t('pages.glass.borderWidth') }}</span>
                <el-input-number v-model="border.width" :min="0" :max="8" :step="1" controls-position="right" />
              </label>
              <label class="field">
                <span class="field-label">{{ t('pages.glass.borderColor') }}</span>
                <el-color-picker v-model="border.color" show-alpha color-format="rgb" />
              </label>
            </div>
          </div>

          <el-divider class="divider" />

          <div class="section">
            <div class="section-header">
              <span class="section-title">{{ t('pages.glass.shadowTitle') }}</span>
              <el-switch v-model="shadow.enabled" :active-text="t('pages.glass.shadowEnabled')" />
            </div>
            <div v-if="shadow.enabled" class="param-grid">
              <label class="field">
                <span class="field-label">{{ t('pages.glass.shadowY') }}</span>
                <el-input-number v-model="shadow.y" :step="1" controls-position="right" />
              </label>
              <label class="field">
                <span class="field-label">{{ t('pages.glass.shadowBlur') }}</span>
                <el-input-number v-model="shadow.blur" :min="0" :step="1" controls-position="right" />
              </label>
              <label class="field">
                <span class="field-label">{{ t('pages.glass.shadowColor') }}</span>
                <el-color-picker v-model="shadow.color" show-alpha color-format="rgb" />
              </label>
            </div>
          </div>

          <el-divider class="divider" />

          <div class="section">
            <div class="section-title">{{ t('pages.glass.radiusTitle') }}</div>
            <label class="field">
              <span class="field-label">{{ t('pages.glass.radius') }}</span>
              <el-slider v-model="radius" :min="0" :max="48" show-input />
            </label>
          </div>

          <el-divider class="divider" />

          <div class="section">
            <div class="section-title">{{ t('pages.glass.compatTitle') }}</div>
            <el-checkbox v-model="webkitPrefix">{{ t('pages.glass.compatPrefix') }}</el-checkbox>
            <div class="section-hint">{{ t('pages.glass.compatHint') }}</div>
          </div>
        </div>
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.glass-page {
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

.section-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  flex-wrap: wrap;
}

.preview-stage {
  flex-shrink: 0;
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 240px;
  padding: 32px;
  border-radius: 6px;
  border: 1px solid var(--el-border-color-lighter);
}

.glass-card {
  display: flex;
  flex-direction: column;
  gap: 8px;
  align-items: flex-start;
  width: 240px;
  padding: 20px;
}

.glass-title {
  font-size: var(--ydl-font-md);
  font-weight: 600;
}

.glass-sub {
  font-size: var(--ydl-font-xs);
  line-height: 1.6;
  opacity: 0.75;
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

.section-hint {
  font-size: var(--ydl-font-xs);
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
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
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

.field :deep(.el-slider) {
  flex: 1;
  min-width: 0;
}

.color-value {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.divider {
  margin: 6px 0;
}
</style>
