<!--
  工具：CSS 渐变生成器（菜单：数据格式）
  路由：/dataformat/css-gradient
  前后端链路：无（纯前端实现）
-->

<script setup lang="ts">

/**
 * CSS 渐变生成器 —— 纯前端：线性/径向/圆锥渐变可视化编辑
 * 色标可增删拖动、角度/位置可调，实时输出 CSS 与 Tailwind 任意值写法，预设一键套用
 */

import { CopyDocument, Delete, Plus, RefreshRight } from '@element-plus/icons-vue'
defineOptions({ name: "dataformat-css-gradient" });

/**
 * 🔴 本页所有面向用户的文案都走 vue-i18n，
 *    词条在 `locales/pages/cssGradient.ts` 的 `cssGradient` 命名空间下。
 */
const { t } = useI18n()

/** 渐变类型：`linear` 线性、`radial` 径向、`conic` 圆锥 */
type Kind = 'linear' | 'radial' | 'conic'

interface Stop {
  /** 稳定行 key（自增，仅用于 Vue 列表 diff，改色不重建 DOM） */
  key: number
  /** 色标颜色，`#RRGGBB` 形式（不含 alpha，透明度单独由 `opacity` 控制） */
  color: string
  /** 色标位置，百分比 0–100 */
  pos: number
  /** 颜色不透明度 0–1，输出时换算成 `rgba()` 的 alpha */
  opacity: number
}
let seed = 1

const kind = ref<Kind>('linear')
const angle = ref(135)
const radialShape = ref<'circle' | 'ellipse'>('circle')
const radialPos = ref('center')
const conicFrom = ref(0)
const conicPos = ref('center')

const stops = ref<Stop[]>([
  { key: seed++, color: '#409EFF', pos: 0, opacity: 1 },
  { key: seed++, color: '#8B5CF6', pos: 100, opacity: 1 },
])

/**
 * 预设渐变。
 *
 * 🔴 `nameKey` 存的是**词条 key**（不是文案本身）—— 预设名是界面文案，要翻译；
 *    颜色 / 角度 / 色标位置是数据，不翻译。
 */
interface Preset {
  /** 预设名的 i18n 词条 key（如 `pages.cssGradient.presetBluePurple`），非直接文案 */
  nameKey: string
  /** 套用后使用的渐变类型 */
  kind: Kind
  /** 线性 / 圆锥渐变的角度（度）；径向渐变忽略此值 */
  angle: number
  /** 色标列表，每项为 `[颜色, 位置百分比]`，套用时统一按不透明度 1 还原 */
  stops: [string, number][]
}

const PRESETS: Preset[] = [
  // —— 双色线性 ——
  { nameKey: 'pages.cssGradient.presetBluePurple', kind: 'linear', angle: 135, stops: [['#409EFF', 0], ['#8B5CF6', 100]] },
  { nameKey: 'pages.cssGradient.presetSunset', kind: 'linear', angle: 120, stops: [['#FF7E5F', 0], ['#FEB47B', 100]] },
  { nameKey: 'pages.cssGradient.presetAurora', kind: 'linear', angle: 160, stops: [['#00C9FF', 0], ['#92FE9D', 100]] },
  { nameKey: 'pages.cssGradient.presetGrayscale', kind: 'linear', angle: 180, stops: [['#F5F7FA', 0], ['#C3CFE2', 100]] },
  { nameKey: 'pages.cssGradient.presetEmerald', kind: 'linear', angle: 120, stops: [['#0BA360', 0], ['#3CBA92', 100]] },
  { nameKey: 'pages.cssGradient.presetOcean', kind: 'linear', angle: 135, stops: [['#1A2980', 0], ['#26D0CE', 100]] },
  { nameKey: 'pages.cssGradient.presetMango', kind: 'linear', angle: 120, stops: [['#FFE259', 0], ['#FFA751', 100]] },
  { nameKey: 'pages.cssGradient.presetGrape', kind: 'linear', angle: 135, stops: [['#654EA3', 0], ['#EAAFC8', 100]] },
  { nameKey: 'pages.cssGradient.presetCandy', kind: 'linear', angle: 90, stops: [['#FF9A9E', 0], ['#FECFEF', 100]] },
  { nameKey: 'pages.cssGradient.presetMint', kind: 'linear', angle: 90, stops: [['#A8FF78', 0], ['#78FFD6', 100]] },
  { nameKey: 'pages.cssGradient.presetFire', kind: 'linear', angle: 90, stops: [['#F12711', 0], ['#F5AF19', 100]] },
  { nameKey: 'pages.cssGradient.presetSky', kind: 'linear', angle: 180, stops: [['#2980B9', 0], ['#6DD5FA', 100]] },
  { nameKey: 'pages.cssGradient.presetVine', kind: 'linear', angle: 135, stops: [['#134E5E', 0], ['#71B280', 100]] },
  { nameKey: 'pages.cssGradient.presetDusk', kind: 'linear', angle: 135, stops: [['#2C3E50', 0], ['#FD746C', 100]] },
  { nameKey: 'pages.cssGradient.presetRoyal', kind: 'linear', angle: 135, stops: [['#141E30', 0], ['#243B55', 100]] },
  { nameKey: 'pages.cssGradient.presetSakura', kind: 'linear', angle: 135, stops: [['#FBC2EB', 0], ['#A6C1EE', 100]] },
  // —— 多色 / 径向 / 圆锥 ——
  { nameKey: 'pages.cssGradient.presetIndigo', kind: 'linear', angle: 135, stops: [['#3A1C71', 0], ['#D76D77', 50], ['#FFAF7B', 100]] },
  { nameKey: 'pages.cssGradient.presetPurpleHaze', kind: 'radial', angle: 0, stops: [['#7F00FF', 0], ['#E100FF', 100]] },
  { nameKey: 'pages.cssGradient.presetDeepSea', kind: 'radial', angle: 0, stops: [['#2E3192', 0], ['#1BFFFF', 100]] },
  { nameKey: 'pages.cssGradient.presetNeon', kind: 'conic', angle: 0, stops: [['#FDEB71', 0], ['#F8D800', 25], ['#F76B1C', 50], ['#AB1CE9', 75], ['#FDEB71', 100]] },
  { nameKey: 'pages.cssGradient.presetSpectrum', kind: 'conic', angle: 0, stops: [['#FF4040', 0], ['#FFC82E', 25], ['#3DBB4A', 50], ['#2E7CFF', 75], ['#B04CE0', 90], ['#FF4040', 100]] },
]

/** 应用预设。 */
function applyPreset(p: Preset): void {
  kind.value = p.kind
  angle.value = p.angle
  stops.value = p.stops.map(([c, pos]) => ({ key: seed++, color: c, pos, opacity: 1 }))
}

const sorted = computed(() => [...stops.value].sort((a, b) => a.pos - b.pos))

/** 将十六进制转换为 RGBA。 */
function hexToRgba(hex: string, alpha: number): string {
  const h = hex.replace('#', '')
  const r = parseInt(h.slice(0, 2), 16)
  const g = parseInt(h.slice(2, 4), 16)
  const b = parseInt(h.slice(4, 6), 16)
  return alpha >= 1 ? hex.toUpperCase() : `rgba(${r}, ${g}, ${b}, ${alpha})`
}

const stopText = computed(() => sorted.value.map((s) => `${hexToRgba(s.color, s.opacity)} ${s.pos}%`).join(', '))

const cssValue = computed(() => {
  if (kind.value === 'linear') return `linear-gradient(${angle.value}deg, ${stopText.value})`
  if (kind.value === 'radial') return `radial-gradient(${radialShape.value} at ${radialPos.value}, ${stopText.value})`
  return `conic-gradient(from ${conicFrom.value}deg at ${conicPos.value}, ${stopText.value})`
})

const cssCode = computed(() => `background: ${cssValue.value};`)
const tailwind = computed(() => `bg-[${cssValue.value.replace(/\s+/g, '_')}]`)

/** 预设里可选的渐变端点位置 */
const POSITIONS = ['center', 'top', 'bottom', 'left', 'right', 'top left', 'top right', 'bottom left', 'bottom right']

/** 添加停止。 */
function addStop(): void {
  const last = sorted.value[sorted.value.length - 1]
  stops.value.push({ key: seed++, color: last?.color ?? '#FFFFFF', pos: 50, opacity: 1 })
}

/** 移除停止。 */
function removeStop(key: number): void {
  if (stops.value.length <= 2) {
    ElMessage.warning(t('pages.cssGradient.minStops'))
    return
  }
  stops.value = stops.value.filter((s) => s.key !== key)
}

/** 复制内容。 */
async function copy(text: string): Promise<void> {
  await navigator.clipboard.writeText(text)
  ElMessage.success(t('pages.cssGradient.copied'))
}
</script>

<template>
  <div class="grad-page">
    <el-card shadow="never">
      <div class="toolbar">
        <el-radio-group v-model="kind">
          <el-radio-button value="linear">{{ t('pages.cssGradient.kindLinear') }}</el-radio-button>
          <el-radio-button value="radial">{{ t('pages.cssGradient.kindRadial') }}</el-radio-button>
          <el-radio-button value="conic">{{ t('pages.cssGradient.kindConic') }}</el-radio-button>
        </el-radio-group>

        <template v-if="kind === 'linear'">
          <span class="lb">{{ t('pages.cssGradient.angle') }}</span>
          <el-slider v-model="angle" :min="0" :max="360" :step="1" style="width: 180px" show-input />
        </template>
        <template v-else-if="kind === 'radial'">
          <span class="lb">{{ t('pages.cssGradient.shape') }}</span>
          <el-select v-model="radialShape" style="width: 100px">
            <el-option label="circle" value="circle" />
            <el-option label="ellipse" value="ellipse" />
          </el-select>
          <span class="lb">{{ t('pages.cssGradient.center') }}</span>
          <el-select v-model="radialPos" style="width: 130px">
            <el-option v-for="p in POSITIONS" :key="p" :label="p" :value="p" />
          </el-select>
        </template>
        <template v-else>
          <span class="lb">{{ t('pages.cssGradient.startAngle') }}</span>
          <el-slider v-model="conicFrom" :min="0" :max="360" style="width: 160px" show-input />
          <span class="lb">{{ t('pages.cssGradient.center') }}</span>
          <el-select v-model="conicPos" style="width: 130px">
            <el-option v-for="p in POSITIONS" :key="p" :label="p" :value="p" />
          </el-select>
        </template>

        <el-button :icon="RefreshRight" size="small" @click="applyPreset(PRESETS[0])">
          {{ t('pages.cssGradient.reset') }}
        </el-button>
      </div>

      <div class="presets">
        <span class="lb">{{ t('pages.cssGradient.presetsLabel') }}</span>
        <span v-for="p in PRESETS" :key="p.nameKey" class="preset" @click="applyPreset(p)">
          <span
            class="swatch"
            :style="{
              background:
                p.kind === 'linear'
                  ? `linear-gradient(${p.angle}deg, ${p.stops.map((s) => `${s[0]} ${s[1]}%`).join(', ')})`
                  : p.kind === 'radial'
                    ? `radial-gradient(circle, ${p.stops.map((s) => `${s[0]} ${s[1]}%`).join(', ')})`
                    : `conic-gradient(${p.stops.map((s) => `${s[0]} ${s[1]}%`).join(', ')})`,
            }"
          />
          {{ t(p.nameKey) }}
        </span>
      </div>
    </el-card>

    <div class="main">
      <el-card shadow="never" class="left">
        <div class="preview" :style="{ background: cssValue }">
          <span class="badge">{{ kind }}</span>
        </div>

        <div class="stops">
          <div v-for="s in sorted" :key="s.key" class="stop-row">
            <el-color-picker v-model="s.color" />
            <span class="mono">{{ s.color.toUpperCase() }}</span>
            <el-slider v-model="s.pos" :min="0" :max="100" style="flex: 1" />
            <span class="mono pos">{{ s.pos }}%</span>
            <el-slider v-model="s.opacity" :min="0" :max="1" :step="0.05" style="width: 90px" />
            <el-button :icon="Delete" link type="danger" @click="removeStop(s.key)" />
          </div>
          <el-button :icon="Plus" size="small" @click="addStop">{{ t('pages.cssGradient.addStop') }}</el-button>
        </div>
      </el-card>

      <el-card shadow="never" class="right">
        <template #header>{{ t('pages.cssGradient.codeTitle') }}</template>
        <div class="code-block">
          <div class="code-head">
            CSS
            <el-button link type="primary" :icon="CopyDocument" @click="copy(cssCode)">{{ t('pages.cssGradient.copy') }}</el-button>
          </div>
          <pre class="selectable">{{ cssCode }}</pre>
        </div>
        <div class="code-block">
          <div class="code-head">
            {{ t('pages.cssGradient.tailwindTitle') }}
            <el-button link type="primary" :icon="CopyDocument" @click="copy(tailwind)">{{ t('pages.cssGradient.copy') }}</el-button>
          </div>
          <pre class="selectable">{{ tailwind }}</pre>
        </div>
        <div class="code-block">
          <div class="code-head">
            {{ t('pages.cssGradient.gradientValue') }}
            <el-button link type="primary" :icon="CopyDocument" @click="copy(cssValue)">{{ t('pages.cssGradient.copy') }}</el-button>
          </div>
          <pre class="selectable">{{ cssValue }}</pre>
        </div>
        <div class="tip">
          {{ t('pages.cssGradient.tip') }}
        </div>
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.grad-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.toolbar {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.lb {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.presets {
  display: flex;
  align-items: center;
  gap: 12px;
  margin-top: 10px;
  flex-wrap: wrap;

  .preset {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    font-size: var(--ydl-font-xs);
    cursor: pointer;

    &:hover {
      color: var(--el-color-primary);
    }
  }

  .swatch {
    width: 22px;
    height: 22px;
    border-radius: 6px;
    border: 1px solid var(--el-border-color-lighter);
  }
}

.main {
  display: grid;
  grid-template-columns: 1.5fr 1fr;
  gap: 12px;
  align-items: start;
}

.preview {
  position: relative;
  height: 260px;
  border-radius: 10px;
  border: 1px solid var(--el-border-color-lighter);

  .badge {
    position: absolute;
    right: 10px;
    bottom: 10px;
    padding: 2px 8px;
    font-size: var(--ydl-font-xs);
    border-radius: 6px;
    background: var(--el-bg-color);
    color: var(--el-text-color-secondary);
    opacity: 0.85;
  }
}

.stops {
  margin-top: 12px;
  display: flex;
  flex-direction: column;
  gap: 8px;

  .stop-row {
    display: flex;
    align-items: center;
    gap: 8px;

    .pos {
      width: 42px;
      text-align: right;
      font-size: var(--ydl-font-xs);
      color: var(--el-text-color-secondary);
    }
  }
}

.code-block {
  margin-bottom: 12px;

  .code-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    font-size: var(--ydl-font-xs);
    color: var(--el-text-color-secondary);
    margin-bottom: 4px;
  }

  pre {
    margin: 0;
    padding: 10px 12px;
    border-radius: 8px;
    background: var(--el-fill-color-light);
    font-family: Consolas, monospace;
    font-size: var(--ydl-font-xs);
    line-height: 1.6;
    word-break: break-all;
    white-space: pre-wrap;
  }
}

.mono {
  font-family: Consolas, monospace;
  font-size: var(--ydl-font-xs);
}

.tip {
  font-size: var(--ydl-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}
</style>
