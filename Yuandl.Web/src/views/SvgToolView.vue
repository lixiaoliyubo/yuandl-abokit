<script setup lang="ts">
/**
 * SVG 工具三合一 —— 查看（渲染+缩放+棋盘格）/ 编辑（属性面板）/ 画（简单图形拖放绘制）
 * 渲染走 <img> blob 隔离，代码导出前过滤 <script>，防 XSS
 */
import { ref, computed, watch, onBeforeUnmount } from 'vue'
import { ElMessage } from 'element-plus'
import { CopyDocument, Delete, Download } from '@element-plus/icons-vue'

// ---------- 代码与净化 ----------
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

// 预览 URL：blob 隔离上下文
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

// 尺寸信息
const svgSize = computed(() => {
  const w = /<svg[^>]*\bwidth\s*=\s*"([^"]+)"/i.exec(cleanCode.value)?.[1]
  const h = /<svg[^>]*\bheight\s*=\s*"([^"]+)"/i.exec(cleanCode.value)?.[1]
  const vb = /<svg[^>]*\bviewBox\s*=\s*"([^"]+)"/i.exec(cleanCode.value)?.[1]
  return { w: w ?? '—', h: h ?? '—', vb: vb ?? '—' }
})

const zoom = ref(1)
const checker = ref(true)
const inlineRender = ref(false) // 内联渲染（可见滤镜/字体效果）与 img 隔离渲染切换

// 下载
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

// ---------- 简单绘制 ----------
type ShapeKind = 'rect' | 'circle' | 'ellipse' | 'line'
const drawing = ref(false)
const shapeKind = ref<ShapeKind>('rect')
const fillColor = ref('#409EFF')
const strokeColor = ref('#303133')
const strokeWidth = ref(2)
const drawElems = ref<string[]>([])
const dragStart = ref<{ x: number; y: number } | null>(null)
const dragCur = ref<{ x: number; y: number } | null>(null)
const drawSvgEl = ref<SVGSVGElement | null>(null)
const DRAW_SIZE = 480

function drawPos(ev: PointerEvent) {
  const r = drawSvgEl.value!.getBoundingClientRect()
  return {
    x: Math.round(((ev.clientX - r.left) / r.width) * DRAW_SIZE * 10) / 10,
    y: Math.round(((ev.clientY - r.top) / r.height) * DRAW_SIZE * 10) / 10,
  }
}

function drawStart(ev: PointerEvent) {
  drawing.value = true
  dragStart.value = drawPos(ev)
  dragCur.value = dragStart.value
  ;(ev.target as Element).setPointerCapture(ev.pointerId)
}

function drawMove(ev: PointerEvent) {
  if (drawing.value) dragCur.value = drawPos(ev)
}

function drawEnd() {
  const s = dragStart.value
  const c = dragCur.value
  drawing.value = false
  if (!s || !c) return
  const x = Math.min(s.x, c.x), y = Math.min(s.y, c.y)
  const w = Math.abs(c.x - s.x), h = Math.abs(c.y - s.y)
  let el = ''
  if (shapeKind.value === 'rect' && w > 2 && h > 2) el = `<rect x="${x}" y="${y}" width="${w}" height="${h}" rx="6"/>`
  else if (shapeKind.value === 'ellipse' && w > 2 && h > 2) el = `<ellipse cx="${x + w / 2}" cy="${y + h / 2}" rx="${w / 2}" ry="${h / 2}"/>`
  else if (shapeKind.value === 'circle' && w > 2) el = `<circle cx="${x + w / 2}" cy="${y + w / 2}" r="${w / 2}"/>`
  else if (shapeKind.value === 'line' && (w > 2 || h > 2)) el = `<line x1="${s.x}" y1="${s.y}" x2="${c.x}" y2="${c.y}"/>`
  if (el) drawElems.value.push(el)
  dragStart.value = null
  dragCur.value = null
}

const drawPreview = computed(() => {
  const s = dragStart.value, c = dragCur.value
  if (!drawing.value || !s || !c) return ''
  const x = Math.min(s.x, c.x), y = Math.min(s.y, c.y)
  const w = Math.abs(c.x - s.x), h = Math.abs(c.y - s.y)
  if (shapeKind.value === 'rect') return `<rect x="${x}" y="${y}" width="${w}" height="${h}"/>`
  if (shapeKind.value === 'ellipse') return `<ellipse cx="${x + w / 2}" cy="${y + h / 2}" rx="${w / 2}" ry="${h / 2}"/>`
  if (shapeKind.value === 'circle') return `<circle cx="${x + w / 2}" cy="${y + w / 2}" r="${w / 2}"/>`
  return `<line x1="${s.x}" y1="${s.y}" x2="${c.x}" y2="${c.y}"/>`
})

function appendDrawing() {
  if (drawElems.value.length === 0) {
    ElMessage.warning('先在画布上拖出图形')
    return
  }
  code.value = `<svg xmlns="http://www.w3.org/2000/svg" width="${DRAW_SIZE}" height="${DRAW_SIZE}" viewBox="0 0 ${DRAW_SIZE} ${DRAW_SIZE}">\n` +
    drawElems.value.map((e) => `  ${e}`).join('\n') + '\n</svg>'
  ElMessage.success('已生成到代码区（图形带统一样式）')
}

// ---------- 属性编辑 ----------
const editW = ref<number | null>(null)
const editH = ref<number | null>(null)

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
</script>

<template>
  <div class="svg-page">
    <el-card shadow="never">
      <template #header>
        <div class="head">
          <span>SVG 查看 / 编辑 / 绘制（代码已自动去除 script 与事件属性，防注入）</span>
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
      <div class="main-grid" @dragover.prevent @drop="dropLoad">
        <div class="code-col">
          <el-input v-model="code" type="textarea" :rows="20" class="mono" placeholder="粘贴 SVG 代码，或拖入 .svg 文件" spellcheck="false" />
          <el-alert v-if="svgError" :title="svgError" type="error" :closable="false" class="mt" />
        </div>
        <div class="preview-col">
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

          <el-divider>属性编辑（作用于代码全局）</el-divider>
          <div class="edit-bar">
            <span>画布</span>
            <el-input-number v-model="editW" :min="1" :max="4096" size="small" placeholder="宽" :controls="false" class="dim-input" />
            <span>×</span>
            <el-input-number v-model="editH" :min="1" :max="4096" size="small" placeholder="高" :controls="false" class="dim-input" />
            <el-color-picker v-model="fillColor" size="small" @change="(c: string | null) => c && recolor('fill', c)" />
            <span class="dim">替换所有 fill</span>
            <el-color-picker v-model="strokeColor" size="small" @change="(c: string | null) => c && recolor('stroke', c)" />
            <span class="dim">替换所有 stroke</span>
          </div>
        </div>
      </div>
    </el-card>

    <el-card shadow="never">
      <template #header>
        <div class="head">
          <span>在线画（拖拽绘制，生成后进入代码区）</span>
          <div class="ops">
            <el-radio-group v-model="shapeKind" size="small">
              <el-radio-button value="rect">矩形</el-radio-button>
              <el-radio-button value="circle">圆</el-radio-button>
              <el-radio-button value="ellipse">椭圆</el-radio-button>
              <el-radio-button value="line">直线</el-radio-button>
            </el-radio-group>
            <el-color-picker v-model="fillColor" size="small" />
            <el-color-picker v-model="strokeColor" size="small" />
            <el-input-number v-model="strokeWidth" :min="0" :max="40" size="small" :controls="false" class="sw-input mono" />
            <el-button type="primary" size="small" @click="appendDrawing">生成到代码区</el-button>
            <el-button :icon="Delete" size="small" @click="drawElems = []">清空</el-button>
          </div>
        </div>
      </template>
      <svg
        ref="drawSvgEl"
        class="draw-canvas"
        :class="{ checker }"
        :viewBox="`0 0 ${DRAW_SIZE} ${DRAW_SIZE}`"
        @pointerdown="drawStart"
        @pointermove="drawMove"
        @pointerup="drawEnd"
      >
        <template v-for="(e, i) in drawElems" :key="i">
          <g v-html="e" :style="`fill:${fillColor};stroke:${strokeColor};stroke-width:${strokeWidth}`" />
        </template>
        <g v-if="drawPreview" v-html="drawPreview" :style="`fill:${fillColor};stroke:${strokeColor};stroke-width:${strokeWidth};opacity:.6`" />
      </svg>
      <div class="tip">已画 {{ drawElems.length }} 个图形；按住左键拖出形状，松开完成；统一样式由右侧取色器与线宽控制</div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.svg-page {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 8px;

  .ops {
    display: flex;
    align-items: center;
    gap: 8px;
    flex-wrap: wrap;
  }
}

.main-grid {
  display: grid;
  grid-template-columns: minmax(320px, 1fr) minmax(360px, 1.2fr);
  gap: 16px;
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

.edit-bar {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;

  .dim-input {
    width: 96px;
  }
}

.draw-canvas {
  width: 100%;
  max-width: 520px;
  aspect-ratio: 1;
  display: block;
  border: 1px solid var(--el-border-color);
  border-radius: 8px;
  touch-action: none;
  cursor: crosshair;

  &.checker {
    background-image:
      linear-gradient(45deg, var(--el-fill-color-darker) 25%, transparent 25%),
      linear-gradient(-45deg, var(--el-fill-color-darker) 25%, transparent 25%),
      linear-gradient(45deg, transparent 75%, var(--el-fill-color-darker) 75%),
      linear-gradient(-45deg, transparent 75%, var(--el-fill-color-darker) 75%);
    background-size: 16px 16px;
    background-position: 0 0, 0 8px, 8px -8px, -8px 0;
  }
}

.sw-input {
  width: 64px;
}

.tip {
  margin-top: 10px;
  color: var(--el-text-color-secondary);
  font-size: 12px;
}
</style>
