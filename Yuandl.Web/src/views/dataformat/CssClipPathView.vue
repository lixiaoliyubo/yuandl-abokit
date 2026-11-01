<!--
  工具：clip-path 形状裁剪（菜单：数据格式）
  路由：/dataformat/clip-path
  前后端链路：无（纯前端实现）
-->

<script setup lang="ts">
/**
 * clip-path 形状裁剪生成器 —— 纯前端。
 *
 * ## 设计要点
 * · **内部坐标统一存像素**：画布固定 400×300，顶点、圆心、半径全部按这个基准
 *   存绝对值，输出时才按当前单位（%、px）换算。若内部存百分比，px 模式下
 *   每次拖动都要反向求画布尺寸，单位切换时还会累积舍入误差。
 * · **预览与产物同源**：`clipValue` 是唯一的形状定义，舞台的 `clip-path`、
 *   复制的 CSS、Tailwind 类名、SVG 片段全部由它派生，不存在「看到的不等于复制的」。
 * · **手柄层是独立 SVG**：被裁掉的区域不会渲染，所以顶点手柄不能放在被裁剪的
 *   元素内部，否则拖到边缘外就点不到了。SVG 层整体 `pointer-events: none`，
 *   只放行顶点圆点，空白区域仍能触发双击加点。
 * · **顶点带稳定 id**：增删点时列表项不能靠下标复用，否则输入框状态会错位。
 */

import CodeEditor from '@/components/CodeEditor.vue'
import { CopyDocument, Delete, RefreshLeft } from '@element-plus/icons-vue'

defineOptions({ name: 'dataformat-clip-path' })

const { t } = useI18n()

/** 画布基准尺寸（内部坐标与它同单位，即像素） */
const STAGE_WIDTH = 400
const STAGE_HEIGHT = 300

/** 形状类型 */
type ShapeType = 'polygon' | 'circle' | 'ellipse' | 'inset' | 'path'

/** 输出格式 */
type OutputFormat = 'css' | 'tailwind' | 'svg'

/** 顶点（内部坐标基于画布像素） */
interface VertexPoint {
  /** 稳定 id：只用于列表 key，不参与输出 */
  id: number
  /** 横坐标 */
  x: number
  /** 纵坐标 */
  y: number
}

/** 预设形状定义（顶点按画布像素给出） */
interface ShapePreset {
  /** 词条后缀 */
  key: string
  /** 顶点序列 */
  points: Array<[number, number]>
}

/** 顶点 id 自增计数 */
let nextPointId = 5

/** 预设形状 */
const PRESETS: ShapePreset[] = [
  { key: 'triangle', points: [[200, 0], [400, 300], [0, 300]] },
  { key: 'triangleDown', points: [[0, 0], [400, 0], [200, 300]] },
  { key: 'diamond', points: [[200, 0], [400, 150], [200, 300], [0, 150]] },
  { key: 'parallelogram', points: [[80, 0], [400, 0], [320, 300], [0, 300]] },
  { key: 'trapezoid', points: [[80, 0], [320, 0], [400, 300], [0, 300]] },
  {
    key: 'hexagon',
    points: [[100, 0], [300, 0], [400, 150], [300, 300], [100, 300], [0, 150]],
  },
  {
    key: 'octagon',
    points: [[116, 0], [284, 0], [400, 88], [400, 212], [284, 300], [116, 300], [0, 212], [0, 88]],
  },
  { key: 'star', points: starShape(5) },
  { key: 'arrow', points: [[0, 88], [240, 88], [240, 0], [400, 150], [240, 300], [240, 212], [0, 212]] },
  { key: 'bubble', points: [[0, 0], [400, 0], [400, 220], [120, 220], [0, 300]] },
  { key: 'bevel', points: [[0, 0], [344, 0], [400, 56], [400, 300], [0, 300]] },
  {
    key: 'cross',
    points: [
      [150, 0], [250, 0], [250, 100], [400, 100], [400, 200], [250, 200],
      [250, 300], [150, 300], [150, 200], [0, 200], [0, 100], [150, 100],
    ],
  },
  { key: 'saw', points: sawShape(8) },
]

/** 生成正多角星顶点（外接椭圆避免画布拉伸导致视觉变形） */
function starShape(spikes: number): Array<[number, number]> {
  const centerX = STAGE_WIDTH / 2
  const centerY = STAGE_HEIGHT / 2
  const outerX = STAGE_WIDTH / 2
  const outerY = STAGE_HEIGHT / 2
  const innerRatio = 0.42
  const step = Math.PI / spikes
  const result: Array<[number, number]> = []
  let angle = -Math.PI / 2
  for (let index = 0; index < spikes * 2; index += 1) {
    const ratio = index % 2 === 0 ? 1 : innerRatio
    result.push([
      centerX + Math.cos(angle) * outerX * ratio,
      centerY + Math.sin(angle) * outerY * ratio,
    ])
    angle += step
  }
  return result
}

/** 生成顶部锯齿边（下方保留矩形主体） */
function sawShape(teeth: number): Array<[number, number]> {
  const depth = 26
  const step = STAGE_WIDTH / teeth
  const result: Array<[number, number]> = []
  for (let index = 0; index < teeth; index += 1) {
    result.push([index * step, depth])
    result.push([index * step + step / 2, 0])
  }
  result.push([STAGE_WIDTH, depth], [STAGE_WIDTH, STAGE_HEIGHT], [0, STAGE_HEIGHT])
  return result
}

/** 当前形状类型（默认多边形，编辑器价值最高） */
const shapeType = ref<ShapeType>('polygon')
/** 坐标单位：只作用于多边形与内缩矩形 */
const unit = ref<'%' | 'px'>('%')
/** 输出格式 */
const outputFormat = ref<OutputFormat>('css')
/** 当前选中的预设（切到手动编辑后置空，避免下拉显示与实际顶点不符） */
const presetKey = ref('diamond')

/** 多边形顶点（默认菱形，拖动后立刻能看到形状变化） */
const points = ref<VertexPoint[]>([
  { id: 1, x: 200, y: 0 },
  { id: 2, x: 400, y: 150 },
  { id: 3, x: 200, y: 300 },
  { id: 4, x: 0, y: 150 },
])

/** 圆形参数 */
const circle = reactive({ cx: 200, cy: 150, r: 130 })
/** 椭圆参数 */
const ellipse = reactive({ cx: 200, cy: 150, rx: 170, ry: 120 })
/** 内缩矩形参数 */
const inset = reactive({ top: 30, right: 30, bottom: 30, left: 30, round: 12 })
/** 自定义 path 数据 */
const pathValue = ref('M 200 0 L 400 150 L 200 300 L 0 150 Z')

/**
 * 阴影参数（filter: drop-shadow）。
 * 🔴 不能输出 box-shadow：clip-path 会把它一起裁掉，阴影只能由**外层元素**的
 *    filter 生成 —— 与 TitleBar 的做法一致（见 components/TitleBar.vue）。
 *    drop-shadow 没有扩展半径（spread），所以只有偏移 / 模糊 / 颜色三项。
 */
const shadow = reactive({ enabled: false, x: 0, y: 10, blur: 22, color: 'rgba(0, 0, 0, 0.28)' })

/** 兼容性选项：-webkit- 前缀 + @supports 兜底 */
const compat = reactive({ webkitPrefix: true, fallback: true, radius: 12 })

/** 舞台画布（拖动时用它把指针位置换算成画布坐标） */
const canvasRef = ref<HTMLElement | null>(null)
/** 正在拖动的顶点下标，-1 表示未拖动 */
const dragIndex = ref(-1)

/** 数值格式化：最多两位小数，去掉尾随零与负零 */
function trimNumber(value: number): string {
  const rounded = Math.round(value * 100) / 100
  return String(Object.is(rounded, -0) ? 0 : rounded)
}

/** 横坐标按当前单位输出 */
function formatX(value: number): string {
  return unit.value === 'px' ? `${trimNumber(value)}px` : `${trimNumber((value / STAGE_WIDTH) * 100)}%`
}

/** 纵坐标按当前单位输出 */
function formatY(value: number): string {
  return unit.value === 'px' ? `${trimNumber(value)}px` : `${trimNumber((value / STAGE_HEIGHT) * 100)}%`
}

/** 顶点编号位置：贴边时挪到画布内侧，避免编号被画框裁掉一半 */
function labelX(point: VertexPoint): number {
  if (point.x < 18) return point.x + 16
  if (point.x > STAGE_WIDTH - 18) return point.x - 16
  return point.x
}

/** 顶点编号的纵向位置：贴顶边时挪到点下方，否则编号会被画布上沿挡掉 */
function labelY(point: VertexPoint): number {
  return point.y < 22 ? point.y + 21 : point.y - 13
}

/** 顶点串（多边形内部复用：拖动预览与产物同源） */
const polygonValue = computed(() =>
  points.value.length < 3
    ? ''
    : points.value.map((point) => `${formatX(point.x)} ${formatY(point.y)}`).join(', '),
)

/** 完整 clip-path 值 */
const clipValue = computed<string>(() => {
  switch (shapeType.value) {
    case 'polygon':
      return polygonValue.value ? `polygon(${polygonValue.value})` : 'none'
    case 'circle':
      return `circle(${circle.r}px at ${circle.cx}px ${circle.cy}px)`
    case 'ellipse':
      return `ellipse(${ellipse.rx}px ${ellipse.ry}px at ${ellipse.cx}px ${ellipse.cy}px)`
    case 'inset': {
      const sides =
        unit.value === 'px'
          ? [`${inset.top}px`, `${inset.right}px`, `${inset.bottom}px`, `${inset.left}px`]
          : [formatY(inset.top), formatX(inset.right), formatY(inset.bottom), formatX(inset.left)]
      const round = inset.round > 0 ? ` round ${unit.value === 'px' ? `${inset.round}px` : formatX(inset.round)}` : ''
      return `inset(${sides.join(' ')}${round})`
    }
    case 'path':
      return pathValue.value.trim() ? `path('${pathValue.value.trim()}')` : 'none'
    default:
      return 'none'
  }
})

/** 形状是否可预览（无可视化数据时给提示而不是空白舞台） */
const shapeReady = computed(() => clipValue.value !== 'none')

/** 预览用的多边形顶点串（原始像素，不走单位换算） */
const stagePolygon = computed(() =>
  points.value.length < 3 ? '' : points.value.map((point) => `${point.x},${point.y}`).join(' '),
)

/** 预览用的内缩矩形（负宽高时 SVG 不渲染，与 CSS inset 的表现一致） */
const stageInsetRect = computed(() => ({
  x: inset.left,
  y: inset.top,
  width: STAGE_WIDTH - inset.left - inset.right,
  height: STAGE_HEIGHT - inset.top - inset.bottom,
  radius: inset.round,
}))

/** 是否支持 SVG 导出（只有多边形的归一化映射是精确的） */
const svgSupported = computed(() => shapeType.value === 'polygon' && points.value.length >= 3)

/** 归一化到 0~1（objectBoundingBox 坐标系） */
function normalize(value: number, total: number): string {
  return String(Math.round((value / total) * 10000) / 10000)
}

/** SVG 片段：用 objectBoundingBox 归一化，随元素尺寸缩放 */
const svgSnippet = computed(() => {
  if (!svgSupported.value) return ''
  const vertexText = points.value
    .map((point) => `${normalize(point.x, STAGE_WIDTH)} ${normalize(point.y, STAGE_HEIGHT)}`)
    .join(', ')
  return [
    '<svg width="0" height="0" aria-hidden="true">',
    '  <clipPath id="clip-shape" clipPathUnits="objectBoundingBox">',
    `    <polygon points="${vertexText}" />`,
    '  </clipPath>',
    '</svg>',
    '',
    '/* 用法：clip-path: url(#clip-shape); */',
  ].join('\n')
})

/** Tailwind 任意值：空格写作下划线 */
const tailwindClass = computed(() => {
  if (clipValue.value === 'none') return ''
  const parts = [`[clip-path:${clipValue.value.replace(/\s+/g, '_')}]`]
  // drop-shadow 的任意值同样是「空格转下划线、下划线本身写成下划线转义」
  if (shadow.enabled) {
    parts.push(
      `drop-shadow-[${shadow.x}px_${shadow.y}px_${shadow.blur}px_${shadow.color.replace(/\s+/g, '_')}]`,
    )
  }
  return parts.join(' ')
})

/** 阴影声明值（预览与产物同源） */
const dropShadowValue = computed(() =>
  shadow.enabled ? `drop-shadow(${shadow.x}px ${shadow.y}px ${shadow.blur}px ${shadow.color})` : 'none',
)

/** 完整 CSS 块：阴影挂外层 → 裁剪本体 → @supports 兜底 */
const cssSnippet = computed(() => {
  if (clipValue.value === 'none') {
    return '/* 当前没有可用的形状数据 */'
  }
  const lines: string[] = []
  if (shadow.enabled) {
    lines.push(
      '/* 阴影必须挂在外层：clip-path 会把元素自身的 box-shadow 一起裁掉 */',
      '.clip-shadow {',
      `  filter: ${dropShadowValue.value};`,
      '}',
      '',
    )
  }
  lines.push('.clip {')
  if (compat.webkitPrefix) {
    lines.push(`  -webkit-clip-path: ${clipValue.value};`)
  }
  lines.push(`  clip-path: ${clipValue.value};`, '}')
  if (compat.fallback) {
    lines.push(
      '',
      '/* 不支持 clip-path 的旧浏览器：退化成圆角矩形，形状信息丢失 */',
      '@supports not (clip-path: polygon(0 0)) {',
      '  .clip {',
      `    border-radius: ${compat.radius}px;`,
      '  }',
      '}',
    )
  }
  return lines.join('\n')
})

/** 当前输出格式的代码块 */
const outputCode = computed(() => {
  switch (outputFormat.value) {
    case 'tailwind':
      return tailwindClass.value
    case 'svg':
      return svgSnippet.value
    case 'css':
    default:
      return cssSnippet.value
  }
})

/** 代码区语言：CSS / SVG 走 xml 高亮，Tailwind 类名按纯文本 */
const outputLanguage = computed(() => {
  if (outputFormat.value === 'css') return 'css' as const
  if (outputFormat.value === 'svg') return 'xml' as const
  return null
})

/** 形状类型选项 */
const shapeOptions: Array<{ value: ShapeType; label: string }> = [
  { value: 'polygon', label: 'shapePolygon' },
  { value: 'circle', label: 'shapeCircle' },
  { value: 'ellipse', label: 'shapeEllipse' },
  { value: 'inset', label: 'shapeInset' },
  { value: 'path', label: 'shapePath' },
]

/** 预设下拉项：末尾追加一个走 inset 的圆角矩形 */
const presetOptions = computed(() => [
  ...PRESETS.map((preset) => ({
    value: preset.key,
    label: t(`pages.cssClipPath.preset${preset.key.charAt(0).toUpperCase()}${preset.key.slice(1)}`),
  })),
  { value: 'rounded', label: t('pages.cssClipPath.presetRounded') },
])

/** 应用预设 */
function applyPreset(key: string): void {
  if (key === 'rounded') {
    shapeType.value = 'inset'
    Object.assign(inset, { top: 24, right: 24, bottom: 24, left: 24, round: 24 })
    unit.value = 'px'
    return
  }
  const preset = PRESETS.find((item) => item.key === key)
  if (!preset) return
  shapeType.value = 'polygon'
  points.value = preset.points.map(([x, y]) => {
    const vertex = { id: nextPointId, x: Math.round(x), y: Math.round(y) }
    nextPointId += 1
    return vertex
  })
}

/** 切换形状类型：多边形之外不再显示顶点手柄，重置预设选中态 */
function onShapeChange(): void {
  presetKey.value = ''
  dragIndex.value = -1
}

/** 把指针事件换算成画布坐标 */
function toStagePoint(event: PointerEvent | MouseEvent): { x: number; y: number } {
  const rect = canvasRef.value?.getBoundingClientRect()
  if (!rect || rect.width === 0 || rect.height === 0) return { x: 0, y: 0 }
  const x = ((event.clientX - rect.left) / rect.width) * STAGE_WIDTH
  const y = ((event.clientY - rect.top) / rect.height) * STAGE_HEIGHT
  // 允许拖出画布（做溢出切角），但要拦住离谱的失手值
  return {
    x: Math.min(Math.max(x, -STAGE_WIDTH), STAGE_WIDTH * 2),
    y: Math.min(Math.max(y, -STAGE_HEIGHT), STAGE_HEIGHT * 2),
  }
}

/** 按下顶点手柄：开始拖动 */
function startDrag(event: PointerEvent, index: number): void {
  dragIndex.value = index
  presetKey.value = ''
  const target = event.currentTarget as Element | null
  // 指针捕获后 move / up 都会派发到这个圆点上，手指滑出画布也不会中断
  target?.setPointerCapture?.(event.pointerId)
  event.preventDefault()
}

/** 拖动中：实时更新顶点 */
function onPointerMove(event: PointerEvent): void {
  if (dragIndex.value < 0) return
  const position = toStagePoint(event)
  const current = points.value[dragIndex.value]
  if (!current) return
  points.value[dragIndex.value] = { ...current, x: Math.round(position.x), y: Math.round(position.y) }
}

/** 结束拖动 */
function endDrag(): void {
  dragIndex.value = -1
}

/** 点到线段的距离：双击加点时用来找最近的边 */
function distanceToSegment(
  point: { x: number; y: number },
  from: { x: number; y: number },
  to: { x: number; y: number },
): number {
  const dx = to.x - from.x
  const dy = to.y - from.y
  const lengthSquared = dx * dx + dy * dy
  if (lengthSquared === 0) return Math.hypot(point.x - from.x, point.y - from.y)
  let ratio = ((point.x - from.x) * dx + (point.y - from.y) * dy) / lengthSquared
  ratio = Math.min(Math.max(ratio, 0), 1)
  return Math.hypot(point.x - (from.x + ratio * dx), point.y - (from.y + ratio * dy))
}

/** 双击画布：在最近的边上插入一个顶点 */
function onStageDoubleClick(event: MouseEvent): void {
  if (shapeType.value !== 'polygon' || points.value.length < 2) return
  const position = toStagePoint(event)
  let insertAfter = points.value.length - 1
  let nearest = Number.POSITIVE_INFINITY
  points.value.forEach((point, index) => {
    const next = points.value[(index + 1) % points.value.length]
    const distance = distanceToSegment(position, point, next)
    if (distance < nearest) {
      nearest = distance
      insertAfter = index
    }
  })
  points.value.splice(insertAfter + 1, 0, {
    id: nextPointId,
    x: Math.round(position.x),
    y: Math.round(position.y),
  })
  nextPointId += 1
  presetKey.value = ''
}

/** 删除顶点：少于 3 个就构不成多边形，直接拦住 */
function removePoint(index: number): void {
  if (points.value.length <= 3) return
  points.value.splice(index, 1)
  presetKey.value = ''
}

/** 恢复默认（菱形 + 百分比） */
function reset(): void {
  shapeType.value = 'polygon'
  unit.value = '%'
  outputFormat.value = 'css'
  presetKey.value = 'diamond'
  dragIndex.value = -1
  applyPreset('diamond')
  Object.assign(circle, { cx: 200, cy: 150, r: 130 })
  Object.assign(ellipse, { cx: 200, cy: 150, rx: 170, ry: 120 })
  Object.assign(inset, { top: 30, right: 30, bottom: 30, left: 30, round: 12 })
  pathValue.value = 'M 200 0 L 400 150 L 200 300 L 0 150 Z'
  Object.assign(shadow, { enabled: false, x: 0, y: 10, blur: 22, color: 'rgba(0, 0, 0, 0.28)' })
  Object.assign(compat, { webkitPrefix: true, fallback: true, radius: 12 })
}

/** 复制当前产物 */
async function copyOutput(): Promise<void> {
  try {
    await navigator.clipboard.writeText(outputCode.value)
    ElMessage.success(t('pages.cssClipPath.copied'))
  } catch (error) {
    ElMessage.error(
      t('pages.cssClipPath.copyFailed', {
        msg: error instanceof Error ? error.message : String(error),
      }),
    )
  }
}
</script>

<template>
  <div class="clip-page">
    <div class="workspace">
      <el-card shadow="never" class="panel preview-panel">
        <template #header>
          <div class="panel-header">
            <span class="panel-title">{{ t('pages.cssClipPath.previewTitle') }}</span>
          </div>
        </template>

        <div class="stage">
          <div class="stage-canvas">
            <div
              ref="canvasRef"
              class="stage-playfield"
              :class="{ 'stage-dragging': dragIndex >= 0 }"
              @pointermove="onPointerMove"
              @pointerup="endDrag"
              @pointercancel="endDrag"
              @dblclick="onStageDoubleClick"
            >
              <svg
                class="stage-render"
                :style="{ filter: dropShadowValue }"
                :viewBox="`0 0 ${STAGE_WIDTH} ${STAGE_HEIGHT}`"
                preserveAspectRatio="none"
              >
                <defs>
                  <linearGradient id="clip-stage-fill" x1="0" y1="0" x2="1" y2="1">
                    <stop offset="0" style="stop-color: var(--el-color-primary)" />
                    <stop offset="1" style="stop-color: var(--el-color-primary-light-3)" />
                  </linearGradient>
                </defs>

                <polygon
                  v-if="shapeType === 'polygon' && stagePolygon"
                  :points="stagePolygon"
                  fill="url(#clip-stage-fill)"
                />
                <circle
                  v-else-if="shapeType === 'circle'"
                  :cx="circle.cx"
                  :cy="circle.cy"
                  :r="circle.r"
                  fill="url(#clip-stage-fill)"
                />
                <ellipse
                  v-else-if="shapeType === 'ellipse'"
                  :cx="ellipse.cx"
                  :cy="ellipse.cy"
                  :rx="ellipse.rx"
                  :ry="ellipse.ry"
                  fill="url(#clip-stage-fill)"
                />
                <rect
                  v-else-if="shapeType === 'inset'"
                  :x="stageInsetRect.x"
                  :y="stageInsetRect.y"
                  :width="stageInsetRect.width"
                  :height="stageInsetRect.height"
                  :rx="stageInsetRect.radius"
                  :ry="stageInsetRect.radius"
                  fill="url(#clip-stage-fill)"
                />
                <path v-else-if="shapeType === 'path'" :d="pathValue" fill="url(#clip-stage-fill)" />
              </svg>

              <div v-if="!shapeReady" class="stage-empty">{{ t('pages.cssClipPath.pointEmpty') }}</div>

              <svg
                v-if="shapeType === 'polygon' && points.length > 0"
                class="stage-handles"
                :viewBox="`0 0 ${STAGE_WIDTH} ${STAGE_HEIGHT}`"
                preserveAspectRatio="none"
              >
                <polygon class="handle-outline" :points="points.map((p) => `${p.x},${p.y}`).join(' ')" />
                <g v-for="(point, index) in points" :key="point.id">
                  <circle
                    class="handle"
                    :cx="point.x"
                    :cy="point.y"
                    r="7"
                    @pointerdown="startDrag($event, index)"
                    @contextmenu.prevent="removePoint(index)"
                  />
                  <text class="handle-label" :x="labelX(point)" :y="labelY(point)">{{ index + 1 }}</text>
                </g>
              </svg>
            </div>
          </div>
        </div>

        <div class="stage-hint">{{ t('pages.cssClipPath.previewHint') }}</div>

        <div class="code-header">
          <span class="panel-title">{{ t('pages.cssClipPath.codeTitle') }}</span>
          <div class="code-actions">
            <el-radio-group v-model="outputFormat">
              <el-radio-button value="css">{{ t('pages.cssClipPath.formatCss') }}</el-radio-button>
              <el-radio-button value="tailwind">{{ t('pages.cssClipPath.formatTailwind') }}</el-radio-button>
              <el-radio-button value="svg" :disabled="!svgSupported">
                {{ t('pages.cssClipPath.formatSvg') }}
              </el-radio-button>
            </el-radio-group>
            <el-button size="small" text :icon="CopyDocument" @click="copyOutput">
              {{ t('pages.cssClipPath.copy') }}
            </el-button>
          </div>
        </div>
        <div class="code-body">
          <CodeEditor :model-value="outputCode" :language="outputLanguage" readonly />
        </div>
        <div v-if="outputFormat === 'svg' && !svgSupported" class="stage-hint">
          {{ t('pages.cssClipPath.svgUnsupported') }}
        </div>
        <div v-else-if="outputFormat === 'svg'" class="stage-hint">{{ t('pages.cssClipPath.svgHint') }}</div>
      </el-card>

      <el-card shadow="never" class="panel controls-panel">
        <template #header>
          <div class="panel-header">
            <span class="panel-title">{{ t('pages.cssClipPath.shapeTitle') }}</span>
            <el-button size="small" :icon="RefreshLeft" @click="reset">
              {{ t('pages.cssClipPath.reset') }}
            </el-button>
          </div>
        </template>

        <div class="controls-body">
          <div class="section">
            <el-radio-group v-model="shapeType" @change="onShapeChange">
              <el-radio-button v-for="option in shapeOptions" :key="option.value" :value="option.value">
                {{ t(`pages.cssClipPath.${option.label}`) }}
              </el-radio-button>
            </el-radio-group>
          </div>

          <el-divider class="divider" />

          <div class="section">
            <div class="section-header">
              <span class="section-title">{{ t('pages.cssClipPath.presetTitle') }}</span>
              <el-select
                v-model="presetKey"
                class="preset-select"
                :placeholder="t('pages.cssClipPath.presetPlaceholder')"
                @change="applyPreset"
              >
                <el-option v-for="option in presetOptions" :key="option.value" :label="option.label" :value="option.value" />
              </el-select>
            </div>

            <div class="section-header">
              <span class="section-title">{{ t('pages.cssClipPath.unitTitle') }}</span>
              <el-radio-group v-model="unit">
                <el-radio-button value="%">{{ t('pages.cssClipPath.unitPercent') }}</el-radio-button>
                <el-radio-button value="px">{{ t('pages.cssClipPath.unitPixel') }}</el-radio-button>
              </el-radio-group>
            </div>
            <div class="section-hint">{{ t('pages.cssClipPath.unitHint') }}</div>
          </div>

          <el-divider class="divider" />

          <div v-if="shapeType === 'polygon'" class="section">
            <div class="section-header">
              <span class="section-title">{{ t('pages.cssClipPath.pointTitle') }}</span>
              <span class="section-hint">{{ t('pages.cssClipPath.pointCount', { count: points.length }) }}</span>
            </div>

            <div class="point-list">
              <div v-for="(point, index) in points" :key="point.id" class="point-row">
                <span class="point-index">{{ index + 1 }}</span>
                <label class="field">
                  <span class="field-label">{{ t('pages.cssClipPath.pointX') }}</span>
                  <el-input-number
                    v-model="point.x"
                    :step="1"
                    :controls="false"
                    class="point-input"
                    @change="presetKey = ''"
                  />
                </label>
                <label class="field">
                  <span class="field-label">{{ t('pages.cssClipPath.pointY') }}</span>
                  <el-input-number
                    v-model="point.y"
                    :step="1"
                    :controls="false"
                    class="point-input"
                    @change="presetKey = ''"
                  />
                </label>
                <el-button
                  size="small"
                  text
                  type="danger"
                  :icon="Delete"
                  :disabled="points.length <= 3"
                  :title="t('pages.cssClipPath.pointRemove')"
                  @click="removePoint(index)"
                />
              </div>
            </div>
          </div>

          <div v-else-if="shapeType === 'circle'" class="section">
            <div class="param-grid">
              <label class="field">
                <span class="field-label">{{ t('pages.cssClipPath.centerX') }}</span>
                <el-input-number v-model="circle.cx" :min="0" :max="STAGE_WIDTH" :step="1" controls-position="right" />
              </label>
              <label class="field">
                <span class="field-label">{{ t('pages.cssClipPath.centerY') }}</span>
                <el-input-number v-model="circle.cy" :min="0" :max="STAGE_HEIGHT" :step="1" controls-position="right" />
              </label>
              <label class="field">
                <span class="field-label">{{ t('pages.cssClipPath.radius') }}</span>
                <el-input-number v-model="circle.r" :min="0" :max="400" :step="1" controls-position="right" />
              </label>
            </div>
          </div>

          <div v-else-if="shapeType === 'ellipse'" class="section">
            <div class="param-grid">
              <label class="field">
                <span class="field-label">{{ t('pages.cssClipPath.centerX') }}</span>
                <el-input-number v-model="ellipse.cx" :min="0" :max="STAGE_WIDTH" :step="1" controls-position="right" />
              </label>
              <label class="field">
                <span class="field-label">{{ t('pages.cssClipPath.centerY') }}</span>
                <el-input-number v-model="ellipse.cy" :min="0" :max="STAGE_HEIGHT" :step="1" controls-position="right" />
              </label>
              <label class="field">
                <span class="field-label">{{ t('pages.cssClipPath.radiusX') }}</span>
                <el-input-number v-model="ellipse.rx" :min="0" :max="400" :step="1" controls-position="right" />
              </label>
              <label class="field">
                <span class="field-label">{{ t('pages.cssClipPath.radiusY') }}</span>
                <el-input-number v-model="ellipse.ry" :min="0" :max="400" :step="1" controls-position="right" />
              </label>
            </div>
          </div>

          <div v-else-if="shapeType === 'inset'" class="section">
            <div class="param-grid">
              <label class="field">
                <span class="field-label">{{ t('pages.cssClipPath.insetTop') }}</span>
                <el-input-number v-model="inset.top" :min="0" :max="300" :step="1" controls-position="right" />
              </label>
              <label class="field">
                <span class="field-label">{{ t('pages.cssClipPath.insetRight') }}</span>
                <el-input-number v-model="inset.right" :min="0" :max="400" :step="1" controls-position="right" />
              </label>
              <label class="field">
                <span class="field-label">{{ t('pages.cssClipPath.insetBottom') }}</span>
                <el-input-number v-model="inset.bottom" :min="0" :max="300" :step="1" controls-position="right" />
              </label>
              <label class="field">
                <span class="field-label">{{ t('pages.cssClipPath.insetLeft') }}</span>
                <el-input-number v-model="inset.left" :min="0" :max="400" :step="1" controls-position="right" />
              </label>
              <label class="field">
                <span class="field-label">{{ t('pages.cssClipPath.insetRound') }}</span>
                <el-input-number v-model="inset.round" :min="0" :max="200" :step="1" controls-position="right" />
              </label>
            </div>
            <div class="section-hint">{{ t('pages.cssClipPath.insetHint') }}</div>
          </div>

          <div v-else class="section">
            <div class="section-header">
              <span class="section-title">{{ t('pages.cssClipPath.pathTitle') }}</span>
            </div>
            <el-input
              v-model="pathValue"
              type="textarea"
              :rows="4"
              resize="none"
              spellcheck="false"
              :placeholder="t('pages.cssClipPath.pathPlaceholder')"
            />
            <div class="section-hint">{{ t('pages.cssClipPath.pathHint') }}</div>
          </div>

          <el-divider class="divider" />

          <div class="section">
            <div class="section-header">
              <span class="section-title">{{ t('pages.cssClipPath.shadowTitle') }}</span>
              <el-switch v-model="shadow.enabled" />
            </div>

            <div v-if="shadow.enabled" class="param-grid">
              <label class="field">
                <span class="field-label">{{ t('pages.cssClipPath.shadowOffsetX') }}</span>
                <el-input-number v-model="shadow.x" :step="1" controls-position="right" />
              </label>
              <label class="field">
                <span class="field-label">{{ t('pages.cssClipPath.shadowOffsetY') }}</span>
                <el-input-number v-model="shadow.y" :step="1" controls-position="right" />
              </label>
              <label class="field">
                <span class="field-label">{{ t('pages.cssClipPath.shadowBlur') }}</span>
                <el-input-number v-model="shadow.blur" :min="0" :step="1" controls-position="right" />
              </label>
              <label class="field">
                <span class="field-label">{{ t('pages.cssClipPath.shadowColor') }}</span>
                <el-color-picker v-model="shadow.color" show-alpha />
              </label>
            </div>

            <div class="section-hint">{{ t('pages.cssClipPath.shadowHint') }}</div>
          </div>

          <el-divider class="divider" />

          <div class="section">
            <div class="section-header">
              <span class="section-title">{{ t('pages.cssClipPath.compatTitle') }}</span>
            </div>
            <div class="check-row">
              <el-checkbox v-model="compat.webkitPrefix">
                {{ t('pages.cssClipPath.compatPrefix') }}
              </el-checkbox>
              <el-checkbox v-model="compat.fallback">
                {{ t('pages.cssClipPath.compatFallback') }}
              </el-checkbox>
            </div>
            <label v-if="compat.fallback" class="field">
              <span class="field-label">{{ t('pages.cssClipPath.compatRadius') }}</span>
              <el-input-number
                v-model="compat.radius"
                :min="0"
                :max="200"
                :step="1"
                controls-position="right"
              />
            </label>
            <div class="section-hint">{{ t('pages.cssClipPath.compatHint') }}</div>
          </div>

          <el-divider class="divider" />

          <div class="note">
            <span class="note-title">{{ t('pages.cssClipPath.noteTitle') }}</span>
            <ul class="note-list">
              <li>{{ t('pages.cssClipPath.notePolygon') }}</li>
              <li>{{ t('pages.cssClipPath.notePercent') }}</li>
              <li>{{ t('pages.cssClipPath.noteOverflow') }}</li>
              <li>{{ t('pages.cssClipPath.noteTailwind') }}</li>
              <li>{{ t('pages.cssClipPath.noteText') }}</li>
            </ul>
          </div>
        </div>
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.clip-page {
  display: flex;
  flex-direction: column;
  height: 100%;
  min-height: 0;
}

.workspace {
  display: grid;
  grid-template-columns: minmax(420px, 520px) 1fr;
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

// 舞台：棋盘是「画框」，playfield 是「可编辑区」，两者差一圈安全边距
.stage {
  flex-shrink: 0;
}

.stage-canvas {
  position: relative;
  width: 100%;
  max-width: 380px;
  aspect-ratio: 4 / 3;
  margin: 0 auto;
  border-radius: 6px;
  border: 1px solid var(--el-border-color-lighter);
  // 棋盘底：裁剪后能看出透明区域，两色都取自主题 token
  background-color: var(--el-fill-color-lighter);
  background-image:
    linear-gradient(45deg, var(--el-fill-color) 25%, transparent 25%),
    linear-gradient(-45deg, var(--el-fill-color) 25%, transparent 25%),
    linear-gradient(45deg, transparent 75%, var(--el-fill-color) 75%),
    linear-gradient(-45deg, transparent 75%, var(--el-fill-color) 75%);
  background-size: 16px 16px;
  background-position: 0 0, 0 8px, 8px -8px, -8px 0;
}

// 可编辑区向内收 9px（略大于手柄半径）：顶点贴边时锚点圆整颗落在画框内，不会被边框切掉
.stage-playfield {
  position: absolute;
  inset: 9px;
  touch-action: none;
  user-select: none;
}

// 形状用 SVG 矢量绘制：斜边有抗锯齿。
// 🔴 不要退回「div + CSS clip-path」：多层裁剪容器会把裁剪降级成位图 mask，斜边出现明显锯齿。
.stage-render {
  position: absolute;
  inset: 0;
  width: 100%;
  height: 100%;
  overflow: hidden;
  shape-rendering: geometricPrecision;
  pointer-events: none;
}

.stage-dragging {
  cursor: grabbing;
}

.stage-empty {
  position: absolute;
  inset: 0;
  display: flex;
  align-items: center;
  justify-content: center;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

// 手柄层不参与命中测试，只有顶点圆点放行 —— 空白处仍能双击加点。
// 🔴 overflow 必须放行 visible：SVG 根默认 overflow:hidden，顶点贴 viewBox 边缘时
// 锚点圆（r=7）超出视口的部分会被切掉一半；playfield 外还有 9px 画框安全边距，溢出绘制刚好用上。
.stage-handles {
  position: absolute;
  inset: 0;
  width: 100%;
  height: 100%;
  overflow: visible;
  pointer-events: none;
}

.handle-outline {
  fill: none;
  stroke: var(--el-bg-color);
  stroke-width: 1.5;
  stroke-dasharray: 6 4;
  opacity: 0.9;
}

.handle {
  fill: var(--el-bg-color);
  stroke: var(--el-color-primary);
  stroke-width: 2;
  cursor: grab;
  pointer-events: all;

  &:hover {
    fill: var(--el-color-primary-light-7);
  }
}

.handle-label {
  font-size: 13px;
  fill: var(--el-bg-color);
  paint-order: stroke;
  stroke: var(--el-color-primary);
  stroke-width: 3px;
  text-anchor: middle;
  pointer-events: none;
}

.stage-hint {
  flex-shrink: 0;
  margin-top: 8px;
  font-size: var(--ydl-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-secondary);
}

.code-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 8px;
  margin: 12px 0 6px;
}

.code-actions {
  display: flex;
  align-items: center;
  gap: 8px;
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
  font-size: var(--ydl-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.section-hint {
  font-size: var(--ydl-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-secondary);
}

.preset-select {
  width: 200px;
}

.point-list {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.point-row {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 4px 8px;
  border-radius: 6px;
  border: 1px solid var(--el-border-color-lighter);
  background: var(--ydl-surface);
}

.point-index {
  flex-shrink: 0;
  width: 22px;
  height: 22px;
  display: flex;
  align-items: center;
  justify-content: center;
  border-radius: 50%;
  font-size: var(--ydl-font-xs);
  color: var(--el-color-primary);
  background: var(--el-color-primary-light-9);
}

.point-input {
  width: 96px;
}

.param-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(190px, 1fr));
  gap: 8px 16px;
}

// 复选项并排：两个开关一行，英文文案变长时自动换行
.check-row {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 4px 20px;
}

.field {
  display: flex;
  align-items: center;
  gap: 8px;
  font-size: var(--ydl-font-xs);
}

.field-label {
  flex-shrink: 0;
  width: 56px;
  color: var(--el-text-color-secondary);
}

.divider {
  margin: 6px 0;
}

.note {
  display: flex;
  flex-direction: column;
  gap: 4px;
  padding-bottom: 4px;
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
