<script setup lang="ts">
/**
 * 贝塞尔缓动编辑器 —— 纯前端：拖动两个控制点调 cubic-bezier，
 * 实时预览运动效果并输出 CSS / Tailwind / animation 片段。
 *
 * 坐标系：SVG 内 y 轴**向下**，而缓动曲线的 y 是「进度」向上增长，
 * 所以所有换算都在 `yPix()` / `fromPixY()` 里做一次反向映射，
 * 其余地方一律用缓动坐标（0–1）思考，避免正负号散落在模板里。
 */
import { ref, computed, onBeforeUnmount } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { CopyDocument, RefreshRight, VideoPlay } from '@element-plus/icons-vue'

defineOptions({ name: 'dataformat-easing' })

const { t } = useI18n()

/** 预设：只存控制点坐标，名字单独走词条 key（不存文案快照）。 */
interface Preset {
  nameKey: string
  x1: number
  y1: number
  x2: number
  y2: number
}

const PRESETS: Preset[] = [
  { nameKey: 'pages.easing.presetLinear', x1: 0, y1: 0, x2: 1, y2: 1 },
  { nameKey: 'pages.easing.presetEase', x1: 0.25, y1: 0.1, x2: 0.25, y2: 1 },
  { nameKey: 'pages.easing.presetEaseIn', x1: 0.42, y1: 0, x2: 1, y2: 1 },
  { nameKey: 'pages.easing.presetEaseOut', x1: 0, y1: 0, x2: 0.58, y2: 1 },
  { nameKey: 'pages.easing.presetEaseInOut', x1: 0.42, y1: 0, x2: 0.58, y2: 1 },
  { nameKey: 'pages.easing.presetMaterial', x1: 0.4, y1: 0, x2: 0.2, y2: 1 },
  { nameKey: 'pages.easing.presetOvershoot', x1: 0.34, y1: 1.56, x2: 0.64, y2: 1 },
  { nameKey: 'pages.easing.presetSharp', x1: 0.9, y1: 0.05, x2: 0.95, y2: 0.2 },
]

const x1 = ref(0.25)
const y1 = ref(0.1)
const x2 = ref(0.25)
const y2 = ref(1)
/** 预览时长（毫秒）；只影响预览与生成的片段，不参与曲线计算 */
const duration = ref(400)
/** 重播令牌：改 key 触发动画重新播放（比清 animation 再设回去可靠） */
const runId = ref(0)

/* -------------------------------------------------------------------------- */
/* 坐标换算                                                                    */
/* -------------------------------------------------------------------------- */

/** SVG 画布尺寸与内边距（px，viewBox 与渲染尺寸同比例） */
const BOX = { size: 320, pad: 34 }
/** 绘图区的 y 方向可视范围：留出上下各 0.35，回弹曲线才不会跑出画布 */
const Y_MIN = -0.35
const Y_MAX = 1.35

/** 缓动 x（0–1）→ SVG 像素 x */
function xPix(x: number): number {
  return BOX.pad + x * (BOX.size - BOX.pad * 2)
}

/** 缓动 y（可超出 0–1）→ SVG 像素 y（y 轴翻转） */
function yPix(y: number): number {
  const span = Y_MAX - Y_MIN
  return BOX.size - BOX.pad - ((y - Y_MIN) / span) * (BOX.size - BOX.pad * 2)
}

/** SVG 像素 → 缓动 x，并夹到 0–1（CSS 规范要求 x 必须在 [0,1]） */
function fromPixX(px: number): number {
  const raw = (px - BOX.pad) / (BOX.size - BOX.pad * 2)
  return Math.min(1, Math.max(0, raw))
}

/** SVG 像素 → 缓动 y，允许超出 0–1（回弹），但限制在可视范围内 */
function fromPixY(py: number): number {
  const span = Y_MAX - Y_MIN
  const raw = Y_MIN + ((BOX.size - BOX.pad - py) / (BOX.size - BOX.pad * 2)) * span
  return Math.min(Y_MAX, Math.max(Y_MIN, raw))
}

/* -------------------------------------------------------------------------- */
/* 曲线与输出                                                                  */
/* -------------------------------------------------------------------------- */

/** 曲线采样点（60 段足够平滑，且不会让 DOM 属性过长） */
const curvePoints = computed(() => {
  const pts: string[] = []
  const steps = 60
  for (let i = 0; i <= steps; i++) {
    const p = i / steps
    const px = bezier(p, x1.value, x2.value)
    const py = bezier(p, y1.value, y2.value)
    pts.push(`${xPix(px).toFixed(2)},${yPix(py).toFixed(2)}`)
  }
  return pts.join(' ')
})

/** 三次贝塞尔单轴求值（P0 = 0，P3 = 1，只有两个控制点参与） */
function bezier(t: number, c1: number, c2: number): number {
  const u = 1 - t
  return 3 * u * u * t * c1 + 3 * u * t * t * c2 + t * t * t
}

/** 数字去掉多余的 0：0.25 → 0.25、0.100 → 0.1、1.0 → 1 */
function num(v: number): string {
  return String(Number(v.toFixed(3)))
}

/** 缓动函数文本，如 cubic-bezier(0.25, 0.1, 0.25, 1) */
const easeValue = computed(
  () => `cubic-bezier(${num(x1.value)}, ${num(y1.value)}, ${num(x2.value)}, ${num(y2.value)})`,
)

/** transition 片段 */
const cssCode = computed(() => `transition: all ${duration.value}ms ${easeValue.value};`)

/** Tailwind 任意值写法 */
const tailwindCode = computed(() => `ease-[${easeValue.value.replace(/,\s+/g, ',')}]`)

/** animation 完整示例（含 keyframes，便于直接粘贴试用） */
const keyframesCode = computed(
  () =>
    `@keyframes slide-in {\n` +
    `  from { opacity: 0; transform: translateX(-16px); }\n` +
    `  to   { opacity: 1; transform: translateX(0); }\n` +
    `}\n\n` +
    `.slide-in {\n` +
    `  animation: slide-in ${duration.value}ms ${easeValue.value} both;\n` +
    `}`,
)

/** 应用预设。 */
function applyPreset(p: Preset): void {
  x1.value = p.x1
  y1.value = p.y1
  x2.value = p.x2
  y2.value = p.y2
  replay()
}

/** 重播预览动画。 */
function replay(): void {
  runId.value += 1
}

/** 复制文本到剪贴板。 */
async function copy(text: string): Promise<void> {
  await navigator.clipboard.writeText(text)
  ElMessage.success(t('pages.easing.copied'))
}

/* -------------------------------------------------------------------------- */
/* 拖动控制点                                                                  */
/* -------------------------------------------------------------------------- */

/** 当前正在拖的控制点：1 / 2；null 表示没有拖动 */
const dragging = ref<1 | 2 | null>(null)
/** 画布元素引用（取 getBoundingClientRect 换算指针位置） */
const canvas = ref<SVGSVGElement | null>(null)

/** 按下控制点，开始拖动。 */
function onHandleDown(which: 1 | 2, event: PointerEvent): void {
  dragging.value = which
  ;(event.target as Element).setPointerCapture?.(event.pointerId)
  event.preventDefault()
}

/** 拖动中：把指针位置换算成缓动坐标写回对应控制点。 */
function onPointerMove(event: PointerEvent): void {
  if (dragging.value === null || !canvas.value) {
    return
  }
  const rect = canvas.value.getBoundingClientRect()
  // viewBox 与渲染尺寸同比例缩放 → 先换算回 0–320 的视图坐标
  const scale = BOX.size / rect.width
  const px = (event.clientX - rect.left) * scale
  const py = (event.clientY - rect.top) * scale
  const nx = fromPixX(px)
  const ny = fromPixY(py)
  if (dragging.value === 1) {
    x1.value = nx
    y1.value = ny
  } else {
    x2.value = nx
    y2.value = ny
  }
}

/** 松开：结束拖动并重播一次，让改动立刻可见。 */
function onPointerUp(): void {
  if (dragging.value === null) {
    return
  }
  dragging.value = null
  replay()
}

/** 卸载时兜底清状态（指针可能停在画布外松开）。 */
onBeforeUnmount(() => {
  dragging.value = null
})
</script>

<template>
  <div class="ease-page">
    <el-card shadow="never">
      <div class="toolbar">
        <el-button :icon="VideoPlay" size="small" type="primary" @click="replay">
          {{ t('pages.easing.replay') }}
        </el-button>
        <span class="lb">{{ t('pages.easing.duration') }}</span>
        <el-slider
          v-model="duration"
          :min="100"
          :max="2000"
          :step="50"
          size="small"
          style="width: 200px"
          show-input
        />
        <el-button :icon="RefreshRight" size="small" @click="applyPreset(PRESETS[1])">
          {{ t('pages.easing.reset') }}
        </el-button>
      </div>

      <div class="presets">
        <span class="lb">{{ t('pages.easing.presets') }}</span>
        <span v-for="p in PRESETS" :key="p.nameKey" class="preset" @click="applyPreset(p)">
          {{ t(p.nameKey) }}
        </span>
      </div>
    </el-card>

    <div class="main">
      <el-card shadow="never" class="left">
        <template #header>{{ t('pages.easing.curve') }}</template>
        <svg
          ref="canvas"
          class="canvas"
          :viewBox="`0 0 ${BOX.size} ${BOX.size}`"
          @pointermove="onPointerMove"
          @pointerup="onPointerUp"
          @pointercancel="onPointerUp"
        >
          <!-- 绘图区边框与 0/1 基准线：回弹曲线超出时靠它们对照 -->
          <rect
            :x="xPix(0)"
            :y="yPix(1)"
            :width="xPix(1) - xPix(0)"
            :height="yPix(0) - yPix(1)"
            class="plot"
          />
          <line :x1="xPix(0)" :y1="yPix(1)" :x2="xPix(1)" :y2="yPix(1)" class="guide" />
          <line :x1="xPix(0)" :y1="yPix(0)" :x2="xPix(1)" :y2="yPix(0)" class="guide" />

          <!-- 对角线：线性参照 -->
          <line :x1="xPix(0)" :y1="yPix(0)" :x2="xPix(1)" :y2="yPix(1)" class="diagonal" />

          <!-- 控制臂 -->
          <line :x1="xPix(0)" :y1="yPix(0)" :x2="xPix(x1)" :y2="yPix(y1)" class="arm" />
          <line :x1="xPix(1)" :y1="yPix(1)" :x2="xPix(x2)" :y2="yPix(y2)" class="arm" />

          <!-- 曲线本体 -->
          <polyline :points="curvePoints" class="curve" />

          <!-- 端点 -->
          <circle :cx="xPix(0)" :cy="yPix(0)" r="3" class="anchor" />
          <circle :cx="xPix(1)" :cy="yPix(1)" r="3" class="anchor" />

          <!-- 控制点：area 加大命中范围，方便鼠标抓取 -->
          <g class="handle" @pointerdown="onHandleDown(1, $event)">
            <circle :cx="xPix(x1)" :cy="yPix(y1)" r="14" class="hit" />
            <circle :cx="xPix(x1)" :cy="yPix(y1)" r="6" class="knob" />
          </g>
          <g class="handle" @pointerdown="onHandleDown(2, $event)">
            <circle :cx="xPix(x2)" :cy="yPix(y2)" r="14" class="hit" />
            <circle :cx="xPix(x2)" :cy="yPix(y2)" r="6" class="knob" />
          </g>

          <text :x="BOX.size - BOX.pad" :y="BOX.size - 8" class="axis" text-anchor="end">
            {{ t('pages.easing.axisTime') }}
          </text>
          <text :x="BOX.pad" :y="BOX.pad - 12" class="axis">{{ t('pages.easing.axisProgress') }}</text>
        </svg>

        <div class="preview">
          <div class="track">
            <div
              :key="runId"
              class="ball"
              :style="{ animationDuration: `${duration}ms`, animationTimingFunction: easeValue }"
            />
          </div>
        </div>

        <div class="hint">{{ t('pages.easing.handleHint') }}</div>
      </el-card>

      <el-card shadow="never" class="right">
        <div class="code-block">
          <div class="code-head">
            {{ t('pages.easing.valueTitle') }}
            <el-button link type="primary" :icon="CopyDocument" @click="copy(easeValue)">{{ t('pages.easing.copy') }}</el-button>
          </div>
          <pre class="selectable">{{ easeValue }}</pre>
        </div>
        <div class="code-block">
          <div class="code-head">
            {{ t('pages.easing.cssTitle') }}
            <el-button link type="primary" :icon="CopyDocument" @click="copy(cssCode)">{{ t('pages.easing.copy') }}</el-button>
          </div>
          <pre class="selectable">{{ cssCode }}</pre>
        </div>
        <div class="code-block">
          <div class="code-head">
            {{ t('pages.easing.tailwindTitle') }}
            <el-button link type="primary" :icon="CopyDocument" @click="copy(tailwindCode)">{{ t('pages.easing.copy') }}</el-button>
          </div>
          <pre class="selectable">{{ tailwindCode }}</pre>
        </div>
        <div class="code-block">
          <div class="code-head">
            {{ t('pages.easing.keyframesTitle') }}
            <el-button link type="primary" :icon="CopyDocument" @click="copy(keyframesCode)">{{ t('pages.easing.copy') }}</el-button>
          </div>
          <pre class="selectable">{{ keyframesCode }}</pre>
        </div>
        <div class="tip">{{ t('pages.easing.tip') }}</div>
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.ease-page {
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
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.presets {
  display: flex;
  align-items: center;
  gap: 8px;
  margin-top: 10px;
  flex-wrap: wrap;

  .preset {
    padding: 2px 8px;
    font-size: var(--yd-font-xs);
    border: 1px solid var(--el-border-color-lighter);
    border-radius: 6px;
    cursor: pointer;

    &:hover {
      color: var(--el-color-primary);
      border-color: var(--el-color-primary);
    }
  }
}

.main {
  display: grid;
  grid-template-columns: 1.4fr 1fr;
  gap: 12px;
  align-items: start;
}

.canvas {
  width: 100%;
  max-width: 420px;
  height: auto;
  display: block;
  margin: 0 auto;
  touch-action: none;
  user-select: none;

  .plot {
    fill: var(--el-fill-color-lighter);
    stroke: var(--el-border-color-lighter);
  }

  .guide {
    stroke: var(--el-border-color);
    stroke-dasharray: 3 3;
  }

  .diagonal {
    stroke: var(--el-border-color);
    stroke-dasharray: 2 4;
  }

  .arm {
    stroke: var(--el-color-primary-light-5);
    stroke-width: 1;
  }

  .curve {
    fill: none;
    stroke: var(--el-color-primary);
    stroke-width: 2.5;
    stroke-linecap: round;
  }

  .anchor {
    fill: var(--el-text-color-secondary);
  }

  .hit {
    fill: transparent;
    cursor: grab;
  }

  .knob {
    fill: var(--el-bg-color);
    stroke: var(--el-color-primary);
    stroke-width: 2;
    pointer-events: none;
  }

  .axis {
    font-size: 9px;
    fill: var(--el-text-color-placeholder);
  }
}

.preview {
  margin-top: 14px;

  .track {
    position: relative;
    height: 34px;
    border-radius: 8px;
    background: var(--el-fill-color-light);
  }

  .ball {
    position: absolute;
    top: 5px;
    left: 0;
    width: 24px;
    height: 24px;
    border-radius: 6px;
    background: var(--el-color-primary);
    animation-name: ease-run;
    animation-fill-mode: both;
  }
}

@keyframes ease-run {
  from {
    left: 0;
  }

  to {
    left: calc(100% - 24px);
  }
}

.hint {
  margin-top: 10px;
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}

.code-block {
  margin-bottom: 12px;

  .code-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
    margin-bottom: 4px;
  }

  pre {
    margin: 0;
    padding: 10px 12px;
    border-radius: 8px;
    background: var(--el-fill-color-light);
    font-family: Consolas, monospace;
    font-size: var(--yd-font-xs);
    line-height: 1.6;
    white-space: pre-wrap;
    word-break: break-all;
  }
}

.tip {
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}

@media (max-width: 1100px) {
  .main {
    grid-template-columns: 1fr;
  }
}
</style>
