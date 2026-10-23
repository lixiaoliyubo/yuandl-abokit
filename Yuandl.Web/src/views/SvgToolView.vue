<script setup lang="ts">

/**
 * SVG 工具 —— 查看 / 代码编辑 / **可视化绘制**
 * ----------------------------------------------------------------------------
 * 三个 Tab：
 *   1. 预览：拖入或粘贴 SVG，缩放查看（支持 img 隔离渲染 / 内联渲染切换）；
 *   2. 代码：直接改 SVG 源码，属性面板可批量替换 fill/stroke；
 *   3. 绘制：所见即所得画布 —— 矩形/圆/椭圆/直线/路径/文字，画完可**选中拖动、
 *      拉伸、改属性、删层**，最后导出为 SVG 代码。
 *
 * 🔴 绘制部分的设计取舍（参考 svgtool.cn 的交互，但不引第三方库）：
 *   · 用原生 SVG 元素 + `v-for` 渲染对象数组，而不是 v-html 拼字符串 ——
 *     字符串方案没法给每个图形绑事件，选中/拖动都做不到；
 *   · 选中后显示 8 个控制点，边角缩放（shift 保持比例）；
 *   · 撤销/重做用对象数组快照（深拷贝），不是命令模式 —— 图形数量很少（几十个），
 *     快照成本可以忽略，代码量却少一个量级；
 *   · 坐标一律换算到 viewBox 空间（0..DRAW_SIZE），导出时才与屏幕分辨率解耦。
 *
 * 🔴 安全：代码 Tab 的预览走 blob URL（隔离上下文）+ sanitize 去掉 script/on*，
 *   内联渲染也只喂净化后的字符串。
 */
import { ref, computed, watch, onBeforeUnmount, nextTick } from 'vue'
import { ElMessage } from 'element-plus'
import { CopyDocument, Delete, Download } from '@element-plus/icons-vue'
defineOptions({ name: "mediaing-svg-tool" });

/* ============================ 代码 / 预览 ============================ */
const code = ref(`<svg xmlns="http://www.w3.org/2000/svg" width="120" height="120" viewBox="0 0 120 120">
  <circle cx="60" cy="60" r="44" fill="#409EFF"/>
  <text x="60" y="68" text-anchor="middle" font-size="28" fill="#fff">SVG</text>
</svg>`)

function sanitize(src: string): string {
  return src
    .replace(/<script[\s\S]*?<\/script\s*>/gi, '')
    .replace(/\son\w+\s*=\s*("[^"]*"|'[^']*'|[^\s>]+)/gi, '')
    .replace(/javascript:/gi, '')
}

const cleanCode = computed(() => sanitize(code.value))

const previewUrl = ref('')
const svgError = ref('')
function refreshPreview() {
  if (previewUrl.value) URL.revokeObjectURL(previewUrl.value)
  previewUrl.value = ''
  svgError.value = ''
  const src = cleanCode.value.trim()
  if (!src) return
  if (!/<svg[\s>]/i.test(src)) {
    svgError.value = '内容不含 <svg> 根元素'
    return
  }
  try {
    const blob = new Blob([src], { type: 'image/svg+xml' })
    previewUrl.value = URL.createObjectURL(blob)
  } catch (e) {
    svgError.value = (e as Error).message
  }
}
watch(cleanCode, () => refreshPreview(), { immediate: true })
onBeforeUnmount(() => previewUrl.value && URL.revokeObjectURL(previewUrl.value))

const svgSize = computed(() => {
  const w = /<svg[^>]*\bwidth\s*=\s*"([^"]+)"/i.exec(cleanCode.value)?.[1]
  const h = /<svg[^>]*\bheight\s*=\s*"([^"]+)"/i.exec(cleanCode.value)?.[1]
  const vb = /<svg[^>]*\bviewBox\s*=\s*"([^"]+)"/i.exec(cleanCode.value)?.[1]
  return { w: w ?? '—', h: h ?? '—', vb: vb ?? '—' }
})

const activeTab = ref<'preview' | 'code' | 'draw'>('draw')
const zoom = ref(1)
const checker = ref(true)
const inlineRender = ref(false)

function downloadSvg() {
  const blob = new Blob([cleanCode.value], { type: 'image/svg+xml' })
  const a = document.createElement('a')
  a.href = URL.createObjectURL(blob)
  a.download = 'image.svg'
  a.click()
  URL.revokeObjectURL(a.href)
}

async function downloadPng(scale = 2) {
  if (!previewUrl.value) return
  const img = new Image()
  img.onload = () => {
    const w = img.naturalWidth || 300
    const h = img.naturalHeight || 300
    const canvas = document.createElement('canvas')
    canvas.width = w * scale
    canvas.height = h * scale
    const ctx = canvas.getContext('2d')!
    ctx.drawImage(img, 0, 0, canvas.width, canvas.height)
    canvas.toBlob((b) => {
      if (!b) return
      const a = document.createElement('a')
      a.href = URL.createObjectURL(b)
      a.download = `image@${scale}x.png`
      a.click()
      URL.revokeObjectURL(a.href)
    })
  }
  img.onerror = () => ElMessage.error('渲染失败，无法导出 PNG')
  img.src = previewUrl.value
}

async function copyCode() {
  try {
    await navigator.clipboard.writeText(cleanCode.value)
    ElMessage.success('已复制净化后的 SVG 代码')
  } catch {
    ElMessage.error('复制失败')
  }
}

/* ============================ 属性编辑（代码 Tab） ============================ */
const editW = ref<number | null>(null)
const editH = ref<number | null>(null)
const replaceFill = ref('#409EFF')
const replaceStroke = ref('#303133')

watch([editW, editH], ([w, h]) => {
  if (!w || !h) return
  let src = code.value
  if (!/<svg[^>]*\bviewBox/i.test(src)) {
    src = src.replace(/<svg/i, `<svg viewBox="0 0 ${w} ${h}"`)
  }
  src = src.replace(/(<svg[^>]*?)\bwidth\s*=\s*"[^"]*"/i, `$1width="${w}"`)
  if (!/\bwidth=/i.test(src)) src = src.replace(/<svg/i, `<svg width="${w}"`)
  src = src.replace(/(<svg[^>]*?)\bheight\s*=\s*"[^"]*"/i, `$1height="${h}"`)
  if (!/\bheight=/i.test(src)) src = src.replace(/<svg/i, `<svg height="${h}"`)
  code.value = src
})

function recolor(kind: 'fill' | 'stroke', color: string) {
  const re = new RegExp(`(\\b${kind}\\s*=\\s*)("[^"]*"|'[^']*'|[\\w#().,%-]+)`, 'gi')
  code.value = code.value.replace(re, `$1"${color}"`)
}

function dropLoad(ev: DragEvent) {
  ev.preventDefault()
  const f = ev.dataTransfer?.files?.[0]
  if (!f) return
  const r = new FileReader()
  r.onload = () => (code.value = String(r.result))
  r.readAsText(f)
}

/* ============================ 可视化绘制 ============================ */
const DRAW_SIZE = 600

type ShapeKind = 'rect' | 'circle' | 'ellipse' | 'line' | 'path' | 'text'

interface Shape {
  id: number
  kind: ShapeKind
  /** 所有图形统一用包围盒描述，拖动/缩放的数学与类型无关 */
  x: number
  y: number
  w: number
  h: number
  fill: string
  stroke: string
  strokeWidth: number
  /** 圆角（仅 rect） */
  radius: number
  /** 文字内容（仅 text） */
  text?: string
  /** 字号（仅 text） */
  fontSize?: number
  /** 自由路径的点（仅 path，相对画布坐标） */
  points?: Array<{ x: number; y: number }>
}

const shapes = ref<Shape[]>([])
const selectedId = ref<number | null>(null)
const tool = ref<ShapeKind>('rect')

/** 当前工具的默认样式（画新图形时取它） */
const brush = ref({ fill: '#409EFF', stroke: '#303133', strokeWidth: 2, radius: 6, fontSize: 28, text: '文字' })

let nextId = 1
let drawing = false
let dragStart: { x: number; y: number } | null = null
let dragCur: { x: number; y: number } | null = null
/** 正在画的自由路径点 */
let penPoints: Array<{ x: number; y: number }> = []

/** 拖动已有图形 / 缩放控制点的会话状态 */
type DragMode = 'move' | 'n' | 's' | 'e' | 'w' | 'ne' | 'nw' | 'se' | 'sw'
interface DragSession {
  mode: DragMode
  id: number
  startPointer: { x: number; y: number }
  origin: Shape
}
const dragSession = ref<DragSession | null>(null)

const drawSvgEl = ref<SVGSVGElement | null>(null)

function screenToCanvas(ev: PointerEvent): { x: number; y: number } {
  const el = drawSvgEl.value
  if (!el) return { x: 0, y: 0 }
  const r = el.getBoundingClientRect()
  return {
    x: Math.round(((ev.clientX - r.left) / r.width) * DRAW_SIZE * 10) / 10,
    y: Math.round(((ev.clientY - r.top) / r.height) * DRAW_SIZE * 10) / 10,
  }
}

const selected = computed<Shape | null>(() => shapes.value.find((s) => s.id === selectedId.value) ?? null)

/* ------------------------------ 撤销 / 重做 ------------------------------ */
const undoStack = ref<string[]>([])
const redoStack = ref<string[]>([])
const MAX_HISTORY = 50

function snapshot(): string {
  return JSON.stringify(shapes.value)
}

function pushHistory(): void {
  undoStack.value.push(snapshot())
  if (undoStack.value.length > MAX_HISTORY) undoStack.value.shift()
  redoStack.value = []
}

function restore(json: string): void {
  shapes.value = JSON.parse(json) as Shape[]
  // id 计数器要跟上，否则新画的图形可能撞 id
  const maxId = shapes.value.reduce((m, s) => Math.max(m, s.id), 0)
  nextId = Math.max(nextId, maxId + 1)
  if (!shapes.value.some((s) => s.id === selectedId.value)) selectedId.value = null
}

function undo(): void {
  const prev = undoStack.value.pop()
  if (prev === undefined) return
  redoStack.value.push(snapshot())
  restore(prev)
}

function redo(): void {
  const next = redoStack.value.pop()
  if (next === undefined) return
  undoStack.value.push(snapshot())
  restore(next)
}

/* ------------------------------ 绘制交互 ------------------------------ */
function onPointerDown(ev: PointerEvent): void {
  if (ev.button !== 0) return
  const p = screenToCanvas(ev)
  ;(ev.currentTarget as Element).setPointerCapture(ev.pointerId)

  if (tool.value === 'path') {
    drawing = true
    penPoints = [p]
    dragCur = p
    return
  }

  if (tool.value === 'text') {
    pushHistory()
    const s: Shape = {
      id: nextId++,
      kind: 'text',
      x: p.x,
      y: p.y,
      w: 0,
      h: 0,
      fill: brush.value.fill,
      stroke: 'none',
      strokeWidth: 0,
      radius: 0,
      text: brush.value.text,
      fontSize: brush.value.fontSize,
    }
    shapes.value.push(s)
    selectedId.value = s.id
    return
  }

  drawing = true
  dragStart = p
  dragCur = p
}

function onPointerMove(ev: PointerEvent): void {
  const p = screenToCanvas(ev)
  if (dragSession.value) {
    applyDrag(p, ev.shiftKey)
    return
  }
  if (!drawing) return
  dragCur = p
  if (tool.value === 'path') penPoints.push(p)
}

function onPointerUp(): void {
  if (dragSession.value) {
    dragSession.value = null
    return
  }
  if (!drawing) return
  drawing = false
  const s = dragStart
  const c = dragCur
  dragStart = null
  dragCur = null

  if (tool.value === 'path') {
    if (penPoints.length > 1) {
      pushHistory()
      const xs = penPoints.map((p) => p.x)
      const ys = penPoints.map((p) => p.y)
      const shape: Shape = {
        id: nextId++,
        kind: 'path',
        x: Math.min(...xs),
        y: Math.min(...ys),
        w: Math.max(...xs) - Math.min(...xs),
        h: Math.max(...ys) - Math.min(...ys),
        fill: 'none',
        stroke: brush.value.stroke,
        strokeWidth: brush.value.strokeWidth,
        radius: 0,
        points: penPoints.slice(),
      }
      shapes.value.push(shape)
      selectedId.value = shape.id
    }
    penPoints = []
    return
  }

  if (!s || !c) return
  const x = Math.min(s.x, c.x)
  const y = Math.min(s.y, c.y)
  const w = Math.abs(c.x - s.x)
  const h = Math.abs(c.y - s.y)
  if (w < 2 && h < 2) return

  pushHistory()
  const shape: Shape = {
    id: nextId++,
    kind: tool.value,
    x,
    y,
    w,
    h,
    fill: brush.value.fill,
    stroke: brush.value.stroke,
    strokeWidth: brush.value.strokeWidth,
    radius: brush.value.radius,
  }
  shapes.value.push(shape)
  selectedId.value = shape.id
}

/** 正在拖出的新图形（预览用） */
const draftShape = computed<Shape | null>(() => {
  if (tool.value === 'path') {
    if (!drawing || penPoints.length < 2) return null
    const xs = penPoints.map((p) => p.x)
    const ys = penPoints.map((p) => p.y)
    return {
      id: -1, kind: 'path',
      x: Math.min(...xs), y: Math.min(...ys),
      w: Math.max(...xs) - Math.min(...xs), h: Math.max(...ys) - Math.min(...ys),
      fill: 'none', stroke: brush.value.stroke, strokeWidth: brush.value.strokeWidth,
      radius: 0, points: penPoints.slice(),
    }
  }
  if (!drawing || !dragStart || !dragCur) return null
  const s = dragStart
  const c = dragCur
  return {
    id: -1,
    kind: tool.value,
    x: Math.min(s.x, c.x),
    y: Math.min(s.y, c.y),
    w: Math.abs(c.x - s.x),
    h: Math.abs(c.y - s.y),
    fill: brush.value.fill,
    stroke: brush.value.stroke,
    strokeWidth: brush.value.strokeWidth,
    radius: brush.value.radius,
  }
})

/* ------------------------------ 选中 / 拖动 / 缩放 ------------------------------ */
function selectShape(s: Shape, ev: PointerEvent): void {
  ev.stopPropagation()
  selectedId.value = s.id
  if (tool.value === 'text') return // 文字工具下点选不进入拖动，避免误操作
  dragSession.value = {
    mode: 'move',
    id: s.id,
    startPointer: screenToCanvas(ev),
    origin: { ...s },
  }
  ;(ev.currentTarget as Element).setPointerCapture?.(ev.pointerId)
}

/** 开始拖某个控制点 */
function startResize(mode: DragMode, ev: PointerEvent): void {
  const s = selected.value
  if (!s) return
  ev.stopPropagation()
  dragSession.value = { mode, id: s.id, startPointer: screenToCanvas(ev), origin: { ...s } }
  ;(ev.currentTarget as Element).setPointerCapture?.(ev.pointerId)
}

function applyDrag(p: { x: number; y: number }, keepRatio: boolean): void {
  const sess = dragSession.value
  if (!sess) return
  const shape = shapes.value.find((s) => s.id === sess.id)
  if (!shape) return
  const o = sess.origin
  const dx = p.x - sess.startPointer.x
  const dy = p.y - sess.startPointer.y

  if (sess.mode === 'move') {
    const nx = Math.max(0, Math.min(DRAW_SIZE - o.w, o.x + dx))
    const ny = Math.max(0, Math.min(DRAW_SIZE - o.h, o.y + dy))
    if (shape.kind === 'text' || shape.kind === 'path') {
      // 文字/路径按点偏移（它们没有有意义的 w/h 作为缩放基准）
      const ddx = nx - o.x
      const ddy = ny - o.y
      if (shape.kind === 'path' && o.points) {
        shape.points = o.points.map((pt) => ({ x: pt.x + ddx, y: pt.y + ddy }))
      }
      shape.x = nx
      shape.y = ny
    } else {
      shape.x = nx
      shape.y = ny
    }
    return
  }

  let { x, y, w, h } = o
  if (sess.mode.includes('e')) w = Math.max(2, o.w + dx)
  if (sess.mode.includes('s')) h = Math.max(2, o.h + dy)
  if (sess.mode.includes('w')) {
    w = Math.max(2, o.w - dx)
    x = o.x + (o.w - w)
  }
  if (sess.mode.includes('n')) {
    h = Math.max(2, o.h - dy)
    y = o.y + (o.h - h)
  }

  // Shift：等比（以当前边为准，取变化大的那个轴推另一个）
  if (keepRatio && o.w > 0 && o.h > 0) {
    const ratio = o.w / o.h
    if (Math.abs(w - o.w) >= Math.abs(h - o.h)) {
      h = w / ratio
      if (sess.mode.includes('n')) y = o.y + o.h - h
    } else {
      w = h * ratio
      if (sess.mode.includes('w')) x = o.x + o.w - w
    }
  }

  shape.x = Math.round(x)
  shape.y = Math.round(y)
  shape.w = Math.round(w)
  shape.h = Math.round(h)
}

/** 8 个控制点（屏幕无关，viewBox 坐标） */
const handles = computed(() => {
  const s = selected.value
  if (!s || s.kind === 'path') return []
  const { x, y, w, h } = s
  return [
    { mode: 'nw' as DragMode, x, y },
    { mode: 'n' as DragMode, x: x + w / 2, y },
    { mode: 'ne' as DragMode, x: x + w, y },
    { mode: 'e' as DragMode, x: x + w, y: y + h / 2 },
    { mode: 'se' as DragMode, x: x + w, y: y + h },
    { mode: 's' as DragMode, x: x + w / 2, y: y + h },
    { mode: 'sw' as DragMode, x, y: y + h },
    { mode: 'w' as DragMode, x, y: y + h / 2 },
  ]
})

/* ------------------------------ 图形渲染 ------------------------------ */
/** 把 Shape 变成真正的 SVG 属性（模板里逐个 kind 分支会更啰嗦） */
function shapeEl(s: Shape): Record<string, string | number> {
  const base = {
    fill: s.kind === 'line' || s.kind === 'path' ? 'none' : s.fill,
    stroke: s.stroke,
    'stroke-width': s.strokeWidth,
    'stroke-linecap': 'round',
    'stroke-linejoin': 'round',
  }
  if (s.kind === 'rect') {
    return { ...base, x: s.x, y: s.y, width: s.w, height: s.h, rx: s.radius, ry: s.radius }
  }
  if (s.kind === 'circle') {
    // 圆用包围盒的短边做直径，保证拖动时视觉不跳
    const r = Math.min(s.w, s.h) / 2
    return { ...base, cx: s.x + s.w / 2, cy: s.y + s.h / 2, r }
  }
  if (s.kind === 'ellipse') {
    return { ...base, cx: s.x + s.w / 2, cy: s.y + s.h / 2, rx: s.w / 2, ry: s.h / 2 }
  }
  if (s.kind === 'line') {
    return { ...base, x1: s.x, y1: s.y + s.h, x2: s.x + s.w, y2: s.y }
  }
  if (s.kind === 'text') {
    return { ...base, x: s.x, y: s.y, 'font-size': s.fontSize ?? 28, 'font-family': 'system-ui, sans-serif', fill: s.fill, stroke: 'none' }
  }
  return base
}

/** 自由路径 → d 属性（二次贝塞尔平滑，手绘线不会一节一节） */
function pathD(points: Array<{ x: number; y: number }> = []): string {
  if (points.length === 0) return ''
  if (points.length === 1) return `M ${points[0]!.x} ${points[0]!.y}`
  let d = `M ${points[0]!.x} ${points[0]!.y}`
  for (let i = 1; i < points.length - 1; i++) {
    const c = points[i]!
    const nx = (c.x + points[i + 1]!.x) / 2
    const ny = (c.y + points[i + 1]!.y) / 2
    d += ` Q ${c.x} ${c.y} ${nx} ${ny}`
  }
  const last = points[points.length - 1]!
  d += ` L ${last.x} ${last.y}`
  return d
}

/* ------------------------------ 导出到代码 ------------------------------ */
function esc(v: string): string {
  return v.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;')
}

function exportToCode(): void {
  if (shapes.value.length === 0) {
    ElMessage.warning('画布还是空的')
    return
  }
  const lines = shapes.value.map((s) => {
    const common = `fill="${s.kind === 'line' || s.kind === 'path' ? 'none' : s.fill}"`
    const stroke = s.stroke && s.stroke !== 'none' ? ` stroke="${s.stroke}" stroke-width="${s.strokeWidth}"` : ''
    switch (s.kind) {
      case 'rect':
        return `  <rect x="${s.x}" y="${s.y}" width="${s.w}" height="${s.h}" rx="${s.radius}" ${common}${stroke}/>`
      case 'circle':
        return `  <circle cx="${s.x + s.w / 2}" cy="${s.y + s.h / 2}" r="${Math.min(s.w, s.h) / 2}" ${common}${stroke}/>`
      case 'ellipse':
        return `  <ellipse cx="${s.x + s.w / 2}" cy="${s.y + s.h / 2}" rx="${s.w / 2}" ry="${s.h / 2}" ${common}${stroke}/>`
      case 'line':
        return `  <line x1="${s.x}" y1="${s.y + s.h}" x2="${s.x + s.w}" y2="${s.y}" stroke="${s.stroke || s.fill}" stroke-width="${s.strokeWidth}"/>`
      case 'path':
        return `  <path d="${pathD(s.points)}" fill="none" stroke="${s.stroke || s.fill}" stroke-width="${s.strokeWidth}" stroke-linecap="round"/>`
      case 'text':
        return `  <text x="${s.x}" y="${s.y}" font-size="${s.fontSize ?? 28}" font-family="system-ui, sans-serif" fill="${s.fill}">${esc(s.text ?? '')}</text>`
      default:
        return ''
    }
  }).filter(Boolean)

  code.value = `<svg xmlns="http://www.w3.org/2000/svg" width="${DRAW_SIZE}" height="${DRAW_SIZE}" viewBox="0 0 ${DRAW_SIZE} ${DRAW_SIZE}">\n`
    + lines.join('\n') + '\n</svg>'
  activeTab.value = 'code'
  ElMessage.success(`已生成 ${lines.length} 个图形到代码区`)
}

function clearAll(): void {
  if (shapes.value.length === 0) return
  pushHistory()
  shapes.value = []
  selectedId.value = null
}

function deleteSelected(): void {
  if (selectedId.value === null) return
  pushHistory()
  shapes.value = shapes.value.filter((s) => s.id !== selectedId.value)
  selectedId.value = null
}

/** 选中图形后属性面板改动要能撤销：值变化前压一次栈 */
function editSelected(patch: Partial<Shape>): void {
  const s = selected.value
  if (!s) return
  pushHistory()
  Object.assign(s, patch)
}

function bringFront(): void {
  const s = selected.value
  if (!s) return
  pushHistory()
  shapes.value = [...shapes.value.filter((x) => x.id !== s.id), s]
}

function sendBack(): void {
  const s = selected.value
  if (!s) return
  pushHistory()
  shapes.value = [s, ...shapes.value.filter((x) => x.id !== s.id)]
}

/** 键盘：Delete 删除选中，Ctrl+Z/Y 撤销重做 */
function onKeydown(ev: KeyboardEvent): void {
  if (activeTab.value !== 'draw') return
  const tag = (ev.target as HTMLElement | null)?.tagName
  if (tag === 'INPUT' || tag === 'TEXTAREA') return
  if ((ev.key === 'Delete' || ev.key === 'Backspace') && selectedId.value !== null) {
    ev.preventDefault()
    deleteSelected()
  } else if ((ev.ctrlKey || ev.metaKey) && ev.key.toLowerCase() === 'z') {
    ev.preventDefault()
    if (ev.shiftKey) redo()
    else undo()
  } else if ((ev.ctrlKey || ev.metaKey) && ev.key.toLowerCase() === 'y') {
    ev.preventDefault()
    redo()
  }
}

watch(activeTab, async (tab) => {
  if (tab === 'draw') {
    await nextTick()
    window.addEventListener('keydown', onKeydown)
  } else {
    window.removeEventListener('keydown', onKeydown)
  }
})

onBeforeUnmount(() => window.removeEventListener('keydown', onKeydown))

const TOOLS: Array<{ id: ShapeKind; label: string }> = [
  { id: 'rect', label: '矩形' },
  { id: 'circle', label: '圆' },
  { id: 'ellipse', label: '椭圆' },
  { id: 'line', label: '直线' },
  { id: 'path', label: '自由画' },
  { id: 'text', label: '文字' },
]
</script>

<template>
  <div class="svg-page">
    <el-card shadow="never" class="main-card">
      <template #header>
        <div class="head">
          <el-tabs v-model="activeTab" class="tabs">
            <el-tab-pane label="可视化绘制" name="draw" />
            <el-tab-pane label="预览" name="preview" />
            <el-tab-pane label="代码" name="code" />
          </el-tabs>
          <div class="ops">
            <el-button :icon="CopyDocument" size="small" @click="copyCode">复制代码</el-button>
            <el-button :icon="Download" size="small" @click="downloadSvg">导出 SVG</el-button>
            <el-dropdown @command="downloadPng">
              <el-button :icon="Download" size="small">导出 PNG</el-button>
              <template #dropdown>
                <el-dropdown-menu>
                  <el-dropdown-item :command="1">1x</el-dropdown-item>
                  <el-dropdown-item :command="2">2x</el-dropdown-item>
                  <el-dropdown-item :command="4">4x</el-dropdown-item>
                </el-dropdown-menu>
              </template>
            </el-dropdown>
          </div>
        </div>
      </template>

      <!-- ======================= 绘制 ======================= -->
      <div v-if="activeTab === 'draw'" class="draw-layout">
        <div class="draw-side">
          <div class="side-block">
            <span class="side-label">工具</span>
            <el-radio-group v-model="tool" size="small" class="tool-group">
              <el-radio-button v-for="t in TOOLS" :key="t.id" :value="t.id">{{ t.label }}</el-radio-button>
            </el-radio-group>
          </div>

          <div class="side-block">
            <span class="side-label">样式</span>
            <div class="style-row">
              <span class="style-key">填充</span>
              <el-color-picker v-model="brush.fill" size="small" />
            </div>
            <div class="style-row">
              <span class="style-key">描边</span>
              <el-color-picker v-model="brush.stroke" size="small" />
            </div>
            <div class="style-row">
              <span class="style-key">线宽</span>
              <el-input-number v-model="brush.strokeWidth" :min="0" :max="40" size="small" :controls="false" class="num" />
            </div>
            <div class="style-row">
              <span class="style-key">圆角</span>
              <el-input-number v-model="brush.radius" :min="0" :max="120" size="small" :controls="false" class="num" />
            </div>
            <template v-if="tool === 'text'">
              <div class="style-row">
                <span class="style-key">字号</span>
                <el-input-number v-model="brush.fontSize" :min="8" :max="200" size="small" :controls="false" class="num" />
              </div>
              <el-input v-model="brush.text" size="small" placeholder="要插入的文字" />
            </template>
          </div>

          <div class="side-block">
            <span class="side-label">选中图形</span>
            <el-empty v-if="!selected" description="点画布里的图形来选中" :image-size="48" />
            <template v-else>
              <div class="style-row">
                <span class="style-key">X / Y</span>
                <el-input-number :model-value="selected.x" size="small" :controls="false" class="num" @update:model-value="editSelected({ x: Number($event) })" />
                <el-input-number :model-value="selected.y" size="small" :controls="false" class="num" @update:model-value="editSelected({ y: Number($event) })" />
              </div>
              <div class="style-row">
                <span class="style-key">宽 / 高</span>
                <el-input-number :model-value="selected.w" :min="1" size="small" :controls="false" class="num" @update:model-value="editSelected({ w: Number($event) })" />
                <el-input-number :model-value="selected.h" :min="1" size="small" :controls="false" class="num" @update:model-value="editSelected({ h: Number($event) })" />
              </div>
              <div class="style-row">
                <span class="style-key">填充</span>
                <el-color-picker :model-value="selected.fill" size="small" @update:model-value="(c: string | null) => c && editSelected({ fill: c })" />
              </div>
              <div class="style-row">
                <span class="style-key">描边</span>
                <el-color-picker :model-value="selected.stroke" size="small" @update:model-value="(c: string | null) => c && editSelected({ stroke: c })" />
              </div>
              <div class="style-row">
                <span class="style-key">线宽</span>
                <el-input-number :model-value="selected.strokeWidth" :min="0" :max="40" size="small" :controls="false" class="num" @update:model-value="editSelected({ strokeWidth: Number($event) })" />
              </div>
              <template v-if="selected.kind === 'text'">
                <el-input :model-value="selected.text" size="small" @update:model-value="editSelected({ text: String($event) })" />
                <div class="style-row">
                  <span class="style-key">字号</span>
                  <el-input-number :model-value="selected.fontSize ?? 28" :min="8" :max="200" size="small" :controls="false" class="num" @update:model-value="editSelected({ fontSize: Number($event) })" />
                </div>
              </template>
              <template v-if="selected.kind === 'rect'">
                <div class="style-row">
                  <span class="style-key">圆角</span>
                  <el-input-number :model-value="selected.radius" :min="0" :max="120" size="small" :controls="false" class="num" @update:model-value="editSelected({ radius: Number($event) })" />
                </div>
              </template>
              <div class="sel-ops">
                <el-button size="small" @click="bringFront">置顶</el-button>
                <el-button size="small" @click="sendBack">置底</el-button>
                <el-button size="small" type="danger" plain :icon="Delete" @click="deleteSelected">删除</el-button>
              </div>
            </template>
          </div>

          <div class="side-block">
            <div class="hist-ops">
              <el-button size="small" :disabled="undoStack.length === 0" @click="undo">撤销</el-button>
              <el-button size="small" :disabled="redoStack.length === 0" @click="redo">重做</el-button>
              <el-button size="small" :disabled="shapes.length === 0" :icon="Delete" @click="clearAll">清空</el-button>
            </div>
            <el-button type="primary" class="export-btn" @click="exportToCode">生成 SVG 代码</el-button>
          </div>
        </div>

        <div class="draw-main">
          <svg
            ref="drawSvgEl"
            class="draw-canvas"
            :class="{ checker }"
            :viewBox="`0 0 ${DRAW_SIZE} ${DRAW_SIZE}`"
            @pointerdown="onPointerDown"
            @pointermove="onPointerMove"
            @pointerup="onPointerUp"
            @pointerleave="onPointerUp"
          >
            <!-- 已有图形 -->
            <g
              v-for="s in shapes"
              :key="s.id"
              class="shape"
              :class="{ selected: s.id === selectedId }"
              @pointerdown="selectShape(s, $event)"
            >
              <!-- 🔴 透明命中矩形：细线/无填充图形也能点中选中拖动 -->
              <rect
                class="hit-area"
                :x="s.x"
                :y="s.y"
                :width="Math.max(s.w, 8)"
                :height="Math.max(s.h, 8)"
                fill="transparent"
              />
              <path v-if="s.kind === 'path'" v-bind="shapeEl(s)" :d="pathD(s.points)" />
              <text v-else-if="s.kind === 'text'" v-bind="shapeEl(s)">{{ s.text }}</text>
              <!-- 🔴 不能用 <component :is>：动态字符串在 Vue 中会渲染成 HTML 命名空间元素，SVG 属性/命中全部失效 -->
              <circle v-else-if="s.kind === 'circle'" v-bind="shapeEl(s)" />
              <ellipse v-else-if="s.kind === 'ellipse'" v-bind="shapeEl(s)" />
              <line v-else-if="s.kind === 'line'" v-bind="shapeEl(s)" />
              <rect v-else v-bind="shapeEl(s)" />
            </g>

            <!-- 正在拖出的新图形（半透明预览） -->
            <g v-if="draftShape" class="draft">
              <path v-if="draftShape.kind === 'path'" v-bind="shapeEl(draftShape)" :d="pathD(draftShape.points)" />
              <circle v-else-if="draftShape.kind === 'circle'" v-bind="shapeEl(draftShape)" />
              <ellipse v-else-if="draftShape.kind === 'ellipse'" v-bind="shapeEl(draftShape)" />
              <line v-else-if="draftShape.kind === 'line'" v-bind="shapeEl(draftShape)" />
              <rect v-else v-bind="shapeEl(draftShape)" />
            </g>

            <!-- 选中框与控制点 -->
            <g v-if="selected" class="sel-overlay">
              <rect
                v-if="selected.kind !== 'path'"
                :x="selected.x - 2"
                :y="selected.y - 2"
                :width="Math.max(selected.w, 4) + 4"
                :height="Math.max(selected.h, 4) + 4"
                fill="none"
                stroke="var(--el-color-primary)"
                stroke-width="1"
                stroke-dasharray="4 3"
                class="sel-box"
              />
              <rect
                v-for="h in handles"
                :key="h.mode"
                :x="h.x - 4"
                :y="h.y - 4"
                width="8"
                height="8"
                fill="var(--el-bg-color-overlay)"
                stroke="var(--el-color-primary)"
                stroke-width="1.5"
                class="handle"
                :class="`handle-${h.mode}`"
                @pointerdown="startResize(h.mode, $event)"
              />
            </g>
          </svg>

          <div class="tip">
            {{ tool === 'path' ? '按住左键自由涂抹' : tool === 'text' ? '在画布上单击插入文字' : `按住左键拖出${TOOLS.find((t) => t.id === tool)?.label}` }}
            · 点图形可选中并拖动，拖控制点缩放（Shift 等比）· Delete 删除 · Ctrl+Z 撤销
          </div>
        </div>
      </div>

      <!-- ======================= 预览 ======================= -->
      <div v-else-if="activeTab === 'preview'">
        <div class="preview-bar">
          <el-checkbox v-model="checker">棋盘格底</el-checkbox>
          <el-checkbox v-model="inlineRender">内联渲染</el-checkbox>
          <el-slider v-model="zoom" :min="0.25" :max="4" :step="0.25" class="zoom-slider" />
          <span class="mono dim">{{ zoom }}x</span>
        </div>
        <div class="preview-box" :class="{ checker }">
          <img v-if="previewUrl && !inlineRender" :src="previewUrl" class="preview-img" :style="{ width: `${300 * zoom}px` }" alt="预览" />
          <div v-else-if="inlineRender" class="inline-box" v-html="cleanCode" :style="{ width: `${300 * zoom}px` }" />
          <el-empty v-else description="暂无可渲染内容" />
        </div>
        <div class="size-info mono dim">宽 {{ svgSize.w }} × 高 {{ svgSize.h }} · viewBox {{ svgSize.vb }}</div>
      </div>

      <!-- ======================= 代码 ======================= -->
      <div v-else @dragover.prevent @drop="dropLoad">
        <div class="code-bar">
          <span>画布</span>
          <el-input-number v-model="editW" :min="1" :max="4096" size="small" placeholder="宽" :controls="false" class="dim-input" />
          <span>×</span>
          <el-input-number v-model="editH" :min="1" :max="4096" size="small" placeholder="高" :controls="false" class="dim-input" />
          <span class="grow" />
          <el-color-picker v-model="replaceFill" size="small" @change="(c: string | null) => c && recolor('fill', c)" />
          <span class="dim">替换所有 fill</span>
          <el-color-picker v-model="replaceStroke" size="small" @change="(c: string | null) => c && recolor('stroke', c)" />
          <span class="dim">替换所有 stroke</span>
        </div>
        <el-input v-model="code" type="textarea" :rows="22" class="mono" placeholder="粘贴 SVG 代码，或拖入 .svg 文件" spellcheck="false" />
        <el-alert v-if="svgError" :title="svgError" type="error" :closable="false" class="mt" />
        <div class="tip">代码已自动去除 script 与 on* 事件属性，防注入。</div>
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.svg-page {
  display: flex;
  flex-direction: column;
  gap: 14px;
  height: 100%;
  min-height: 0;
}

.main-card {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    overflow: auto;
  }
}

.head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 8px;

  .tabs {
    :deep(.el-tabs__header) {
      margin-bottom: 0;
    }
  }

  .ops {
    display: flex;
    align-items: center;
    gap: 8px;
    flex-wrap: wrap;
  }
}

.mono {
  font-family: Consolas, 'Courier New', monospace;
}

.dim {
  color: var(--el-text-color-secondary);
  font-size: 12px;
}

.mt {
  margin-top: 10px;
}

.grow {
  flex: 1;
}

/* ============================ 绘制布局 ============================ */
.draw-layout {
  display: grid;
  grid-template-columns: 260px minmax(320px, 1fr);
  gap: 16px;
  align-items: start;
}

.draw-side {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.side-block {
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 10px 12px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 8px;
  background: var(--el-fill-color-blank);
}

.side-label {
  font-size: 12px;
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.tool-group {
  display: grid;
  grid-template-columns: repeat(3, 1fr);
  gap: 6px;

  :deep(.el-radio-button__inner) {
    width: 100%;
    padding: 5px 0;
    border-radius: 4px;
    border-left: 1px solid var(--el-border-color);
  }
}

.style-row {
  display: flex;
  align-items: center;
  gap: 8px;
}

.style-key {
  flex-shrink: 0;
  width: 42px;
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.num {
  width: 66px;
}

.sel-ops,
.hist-ops {
  display: flex;
  gap: 6px;
  flex-wrap: wrap;
}

.export-btn {
  width: 100%;
}

.draw-main {
  min-width: 0;
}

.draw-canvas {
  width: 100%;
  aspect-ratio: 1;
  display: block;
  border: 1px solid var(--el-border-color);
  border-radius: 8px;
  touch-action: none;
  cursor: crosshair;
  user-select: none;

  &.checker {
    background-image:
      linear-gradient(45deg, var(--el-fill-color-darker) 25%, transparent 25%),
      linear-gradient(-45deg, var(--el-fill-color-darker) 25%, transparent 25%),
      linear-gradient(45deg, transparent 75%, var(--el-fill-color-darker) 75%),
      linear-gradient(-45deg, transparent 75%, var(--el-fill-color-darker) 75%);
    background-size: 16px 16px;
    background-position: 0 0, 0 8px, 8px -8px, -8px 0;
  }

  /* 图形自身不接收指针事件，由 g 内的透明命中矩形统一接收 —— 否则细线/描边
     为 none 的图形几乎点不中（只有笔画路径上有像素才算命中） */
  .shape > :not(.hit-area) {
    pointer-events: none;
  }

  .shape {
    cursor: move;
  }

  .draft {
    opacity: 0.55;
    pointer-events: none;
  }

  .handle {
    cursor: nwse-resize;
  }

  .handle-n,
  .handle-s {
    cursor: ns-resize;
  }

  .handle-e,
  .handle-w {
    cursor: ew-resize;
  }

  .handle-ne,
  .handle-sw {
    cursor: nesw-resize;
  }
}

/* ============================ 预览 ============================ */
.preview-bar {
  display: flex;
  align-items: center;
  gap: 12px;
  margin-bottom: 10px;

  .zoom-slider {
    width: 160px;
  }
}

.preview-box {
  min-height: 240px;
  display: flex;
  align-items: center;
  justify-content: center;
  border: 1px solid var(--el-border-color);
  border-radius: 8px;
  padding: 12px;
  overflow: auto;

  &.checker {
    background-image:
      linear-gradient(45deg, var(--el-fill-color-darker) 25%, transparent 25%),
      linear-gradient(-45deg, var(--el-fill-color-darker) 25%, transparent 25%),
      linear-gradient(45deg, transparent 75%, var(--el-fill-color-darker) 75%),
      linear-gradient(-45deg, transparent 75%, var(--el-fill-color-darker) 75%);
    background-size: 16px 16px;
    background-position: 0 0, 0 8px, 8px -8px, -8px 0;
  }

  .preview-img {
    display: block;
    height: auto;
  }

  .inline-box :deep(svg) {
    width: 100%;
    height: auto;
  }
}

.size-info {
  margin-top: 8px;
}

/* ============================ 代码 ============================ */
.code-bar {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
  margin-bottom: 10px;

  .dim-input {
    width: 96px;
  }
}

.tip {
  margin-top: 10px;
  color: var(--el-text-color-secondary);
  font-size: 12px;
}
</style>
