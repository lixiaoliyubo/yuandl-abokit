<script setup lang="ts">
/**
 * 图片打码 / 局部遮挡 —— 框选区域应用马赛克 / 纯色 / 模糊，导出 PNG
 * 全程 Canvas 本机处理
 */
import { ref, onMounted, onBeforeUnmount } from 'vue'
import { ElMessage } from 'element-plus'
import { Download, CopyDocument, Delete, RefreshLeft } from '@element-plus/icons-vue'

type Mode = 'mosaic' | 'solid' | 'blur'

const imgEl = new Image()
const imgLoaded = ref(false)
const showOriginal = ref(false)
const mode = ref<Mode>('mosaic')
const blockSize = ref(14)
const solidColor = ref('#000000')
const blurRadius = ref(8)
const MAX_DISPLAY = 760

const displayW = ref(0)
const displayH = ref(0)
const scale = ref(1)

const canvasEl = ref<HTMLCanvasElement | null>(null)

// 框选（显示坐标），rects 存显示坐标，重绘时按 scale 转原图
interface Rect { x: number; y: number; w: number; h: number }
const rects = ref<Rect[]>([])
const dragging = ref(false)
const dragStart = ref<{ x: number; y: number } | null>(null)
const dragCur = ref<{ x: number; y: number } | null>(null)

function pickFile(file: File) {
  if (!file.type.startsWith('image/')) {
    ElMessage.warning('请选择图片文件')
    return
  }
  const url = URL.createObjectURL(file)
  imgEl.onload = () => {
    scale.value = Math.min(1, MAX_DISPLAY / imgEl.naturalWidth)
    displayW.value = Math.round(imgEl.naturalWidth * scale.value)
    displayH.value = Math.round(imgEl.naturalHeight * scale.value)
    rects.value = []
    imgLoaded.value = true
    URL.revokeObjectURL(url)
    requestAnimationFrame(render)
  }
  imgEl.onerror = () => ElMessage.error('图片加载失败')
  imgEl.src = url
}

function dropLoad(ev: DragEvent) {
  ev.preventDefault()
  const f = ev.dataTransfer?.files?.[0]
  if (f) pickFile(f)
}
function fileChange(ev: Event) {
  const f = (ev.target as HTMLInputElement).files?.[0]
  if (f) pickFile(f)
}

function toDisplay(ev: PointerEvent): { x: number; y: number } {
  const r = canvasEl.value!.getBoundingClientRect()
  return {
    x: Math.max(0, Math.min(displayW.value, ev.clientX - r.left)),
    y: Math.max(0, Math.min(displayH.value, ev.clientY - r.top)),
  }
}

function stageDown(ev: PointerEvent) {
  if (!imgLoaded.value) return
  dragging.value = true
  dragStart.value = toDisplay(ev)
  dragCur.value = dragStart.value
  ;(ev.currentTarget as Element).setPointerCapture(ev.pointerId)
}
function stageMove(ev: PointerEvent) {
  if (dragging.value) dragCur.value = toDisplay(ev)
}
function stageUp() {
  const s = dragStart.value, c = dragCur.value
  dragging.value = false
  if (!s || !c) return
  const x = Math.min(s.x, c.x), y = Math.min(s.y, c.y)
  const w = Math.abs(c.x - s.x), h = Math.abs(c.y - s.y)
  if (w > 4 && h > 4) rects.value.push({ x, y, w, h })
  dragStart.value = null
  dragCur.value = null
  render()
}

function applyRegion(src: HTMLCanvasElement, r: Rect) {
  const cv = canvasEl.value!
  const ctx = cv.getContext('2d')!
  const sx = r.x / scale.value, sy = r.y / scale.value
  const sw = r.w / scale.value, sh = r.h / scale.value
  if (mode.value === 'solid') {
    ctx.fillStyle = solidColor.value
    ctx.fillRect(sx, sy, sw, sh)
    return
  }
  if (mode.value === 'blur') {
    // 降采样再放大 + canvas filter 模糊
    const small = document.createElement('canvas')
    const k = Math.max(2, Math.round(blurRadius.value / 2))
    small.width = Math.max(1, Math.round(sw / k))
    small.height = Math.max(1, Math.round(sh / k))
    const sctx = small.getContext('2d')!
    sctx.drawImage(src, sx, sy, sw, sh, 0, 0, small.width, small.height)
    ctx.save()
    ctx.filter = `blur(${blurRadius.value / 4}px)`
    ctx.drawImage(small, sx, sy, sw, sh)
    ctx.restore()
    return
  }
  // mosaic：按块取平均色
  const b = Math.max(4, blockSize.value)
  const off = src.getContext('2d', { willReadFrequently: true })!
  const bx0 = Math.floor(sx / b) * b, by0 = Math.floor(sy / b) * b
  const bx1 = Math.ceil((sx + sw) / b) * b, by1 = Math.ceil((sy + sh) / b) * b
  for (let by = by0; by < by1; by += b) {
    for (let bx = bx0; bx < bx1; bx += b) {
      const cx0 = Math.max(0, bx), cy0 = Math.max(0, by)
      const cx1 = Math.min(src.width, bx + b), cy1 = Math.min(src.height, by + b)
      if (cx1 <= cx0 || cy1 <= cy0) continue
      let data: Uint8ClampedArray
      try {
        data = off.getImageData(cx0, cy0, cx1 - cx0, cy1 - cy0).data
      } catch {
        return
      }
      let rr = 0, gg = 0, bb = 0, n = 0
      for (let i = 0; i < data.length; i += 4) {
        rr += data[i]!; gg += data[i + 1]!; bb += data[i + 2]!; n++
      }
      ctx.fillStyle = `rgb(${Math.round(rr / n)},${Math.round(gg / n)},${Math.round(bb / n)})`
      ctx.fillRect(cx0, cy0, cx1 - cx0, cy1 - cy0)
    }
  }
}

function render() {
  const cv = canvasEl.value
  if (!cv || !imgLoaded.value) return
  cv.width = imgEl.naturalWidth
  cv.height = imgEl.naturalHeight
  const ctx = cv.getContext('2d')!
  ctx.drawImage(imgEl, 0, 0)
  if (!showOriginal.value) {
    const tmp = document.createElement('canvas')
    tmp.width = cv.width
    tmp.height = cv.height
    tmp.getContext('2d')!.drawImage(imgEl, 0, 0)
    for (const r of rects.value) applyRegion(tmp, r)
    ctx.drawImage(tmp, 0, 0)
  }
  // 框选中的预览框
  if (dragging.value && dragStart.value && dragCur.value) {
    const s = dragStart.value, c = dragCur.value
    ctx.strokeStyle = '#FF4D4F'
    ctx.lineWidth = 2 / scale.value
    ctx.setLineDash([6 / scale.value, 4 / scale.value])
    ctx.strokeRect(Math.min(s.x, c.x) / scale.value, Math.min(s.y, c.y) / scale.value,
      Math.abs(c.x - s.x) / scale.value, Math.abs(c.y - s.y) / scale.value)
    ctx.setLineDash([])
  }
}

function undo() {
  rects.value.pop()
  render()
}
function clearRects() {
  rects.value = []
  render()
}

function outCanvas(): HTMLCanvasElement {
  const cv = document.createElement('canvas')
  cv.width = imgEl.naturalWidth
  cv.height = imgEl.naturalHeight
  const ctx = cv.getContext('2d')!
  ctx.drawImage(imgEl, 0, 0)
  const tmp = document.createElement('canvas')
  tmp.width = cv.width
  tmp.height = cv.height
  tmp.getContext('2d')!.drawImage(imgEl, 0, 0)
  for (const r of rects.value) applyRegion(tmp, r)
  ctx.drawImage(tmp, 0, 0)
  return cv
}

function download() {
  if (!imgLoaded.value) return
  outCanvas().toBlob((b) => {
    if (!b) return
    const a = document.createElement('a')
    a.href = URL.createObjectURL(b)
    a.download = '打码图片.png'
    a.click()
    URL.revokeObjectURL(a.href)
  })
}

async function copyOut() {
  if (!imgLoaded.value) return
  try {
    const blob = await new Promise<Blob | null>((res) => outCanvas().toBlob(res))
    if (!blob) throw new Error('导出失败')
    await navigator.clipboard.write([new ClipboardItem({ 'image/png': blob })])
    ElMessage.success('已复制到剪贴板')
  } catch {
    ElMessage.error('复制失败（可改用下载）')
  }
}

onMounted(() => window.addEventListener('resize', render))
onBeforeUnmount(() => window.removeEventListener('resize', render))
</script>

<template>
  <div class="mask-page">
    <el-card shadow="never">
      <template #header><span>载入图片（拖入或点选；全部本机处理，不上传）</span></template>
      <div class="load-bar" @dragover.prevent @drop="dropLoad">
        <label class="pick-btn">
          <el-button type="primary">选择图片</el-button>
          <input type="file" accept="image/*" class="file-input" @change="fileChange" />
        </label>
        <span class="dim">在图上拖拽框选要处理的区域，可多次框选；模式与参数可随时切换重打</span>
      </div>
    </el-card>

    <el-card v-if="imgLoaded" shadow="never">
      <template #header>
        <div class="head">
          <span>处理（{{ rects.length }} 个区域）</span>
          <div class="ops">
            <el-checkbox v-model="showOriginal" @change="render">查看原图</el-checkbox>
            <el-button :icon="RefreshLeft" size="small" :disabled="!rects.length" @click="undo">撤销上一步</el-button>
            <el-button :icon="Delete" size="small" :disabled="!rects.length" @click="clearRects">清空区域</el-button>
            <el-button type="primary" :icon="Download" size="small" @click="download">下载 PNG</el-button>
            <el-button :icon="CopyDocument" size="small" @click="copyOut">复制</el-button>
          </div>
        </div>
      </template>
      <div class="work-grid">
        <div class="stage">
          <canvas
            ref="canvasEl"
            class="mask-canvas"
            :style="{ width: displayW + 'px', height: displayH + 'px' }"
            @pointerdown="stageDown"
            @pointermove="stageMove"
            @pointerup="stageUp"
          />
        </div>
        <div class="ctrl-col">
          <div class="ctrl-item">
            <span class="ctrl-label">处理模式</span>
            <el-radio-group v-model="mode" @change="render">
              <el-radio-button value="mosaic">马赛克</el-radio-button>
              <el-radio-button value="blur">模糊</el-radio-button>
              <el-radio-button value="solid">纯色遮盖</el-radio-button>
            </el-radio-group>
          </div>
          <div v-if="mode === 'mosaic'" class="ctrl-item">
            <span class="ctrl-label">马赛克块 {{ blockSize }}px</span>
            <el-slider v-model="blockSize" :min="4" :max="60" @change="render" class="slider" />
          </div>
          <div v-if="mode === 'blur'" class="ctrl-item">
            <span class="ctrl-label">模糊强度 {{ blurRadius }}</span>
            <el-slider v-model="blurRadius" :min="2" :max="30" @change="render" class="slider" />
          </div>
          <div v-if="mode === 'solid'" class="ctrl-item">
            <span class="ctrl-label">遮盖颜色</span>
            <el-color-picker v-model="solidColor" @change="render" />
          </div>
          <div class="tip">
            马赛克按块取平均色（块越大越糊）；模糊为降采样 + 高斯混合；纯色直接覆盖。区域按后画覆盖先画。
            注意：本工具是视觉打码，马赛克/模糊存在被还原的理论风险，敏感信息建议用纯色遮盖。
          </div>
        </div>
      </div>
    </el-card>
    <el-empty v-else description="载入图片后开始处理" />
  </div>
</template>

<style scoped lang="scss">
.mask-page {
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

.dim {
  color: var(--el-text-color-secondary);
  font-size: 12px;
}

.load-bar {
  display: flex;
  align-items: center;
  gap: 14px;
}

/* 同 IdPhotoView：定位会话根必须是按钮包装体，不是 .el-button（它是 static，
   inset:0 会相对整页解析，导致透明热区盖住全屏、点哪都弹文件框）。 */
.pick-btn {
  position: relative;
  display: inline-flex;

  .file-input {
    position: absolute;
    inset: 0;
    width: 100%;
    height: 100%;
    opacity: 0;
    cursor: pointer;
  }
}

.work-grid {
  display: grid;
  grid-template-columns: minmax(0, 1fr) 280px;
  gap: 18px;
}

.stage {
  display: flex;
  justify-content: center;
  overflow: auto;
  touch-action: none;
}

.mask-canvas {
  display: block;
  cursor: crosshair;
  max-width: 100%;
  height: auto !important;
}

.ctrl-col {
  display: flex;
  flex-direction: column;
  gap: 18px;

  .ctrl-item {
    display: flex;
    align-items: center;
    gap: 10px;
    flex-wrap: wrap;

    .ctrl-label {
      width: 100%;
      color: var(--el-text-color-secondary);
      font-size: 13px;
    }

    .slider {
      width: 100%;
    }
  }
}

.tip {
  color: var(--el-text-color-secondary);
  font-size: 12px;
  line-height: 1.7;
}
</style>
