<script setup lang="ts">

/**
 * 图片打码 / 局部遮挡 —— 框选区域应用马赛克 / 纯色 / 模糊，导出 PNG
 * 全程 Canvas 本机处理
 */
import { ref, onMounted, onBeforeUnmount } from 'vue'
import { useI18n } from 'vue-i18n'
import { ElMessage } from 'element-plus'
import { CopyDocument, Delete, Download, FolderOpened, RefreshLeft } from '@element-plus/icons-vue'
defineOptions({ name: "mediaing-image-mask" });

type Mode = 'mosaic' | 'solid' | 'blur'

const { t } = useI18n()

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

/**
 * 工具：框选（拉矩形）或画笔（自由涂抹）。
 *
 * 为什么加画笔：用户反馈"画笔没出现" —— 早期版本只做了矩形框选，
 * 想涂抹细节（比如证件上的小字）时只能框一堆小方块。画笔按笔刷直径逐段打码，
 * 拖动即时出效果，配合笔刷粗细调节。
 */
const tool = ref<'rect' | 'brush'>('rect')
/** 笔刷直径（原图像素） */
const brushSize = ref(28)
const painting = ref(false)
let lastPaint: { x: number; y: number } | null = null

/** 选取文件。 */
function pickFile(file: File) {
  if (!file.type.startsWith('image/')) {
    ElMessage.warning(t('pages.imageMask.notImage'))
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
  imgEl.onerror = () => ElMessage.error(t('pages.imageMask.loadFailed'))
  imgEl.src = url
}

/** 丢弃加载。 */
function dropLoad(ev: DragEvent) {
  ev.preventDefault()
  const f = ev.dataTransfer?.files?.[0]
  if (f) pickFile(f)
}
/** 处理文件 Change。 */
function fileChange(ev: Event) {
  const f = (ev.target as HTMLInputElement).files?.[0]
  if (f) pickFile(f)
}

/** 转换为显示。 */
function toDisplay(ev: PointerEvent): { x: number; y: number } {
  const r = canvasEl.value!.getBoundingClientRect()
  return {
    x: Math.max(0, Math.min(displayW.value, ev.clientX - r.left)),
    y: Math.max(0, Math.min(displayH.value, ev.clientY - r.top)),
  }
}

/** 返回阶段。 */
function stageDown(ev: PointerEvent) {
  if (!imgLoaded.value) return
  ;(ev.currentTarget as Element).setPointerCapture(ev.pointerId)
  const pt = toDisplay(ev)
  if (tool.value === 'brush') {
    painting.value = true
    lastPaint = pt
    // 单击也要落一个点（不拖动时点一下就该有笔迹）
    paintAt(pt, pt)
    render()
    return
  }
  dragging.value = true
  dragStart.value = pt
  dragCur.value = pt
}

/** 返回阶段 Move。 */
function stageMove(ev: PointerEvent) {
  if (painting.value) {
    const pt = toDisplay(ev)
    paintAt(lastPaint ?? pt, pt)
    lastPaint = pt
    render()
    return
  }
  if (dragging.value) dragCur.value = toDisplay(ev)
}

/** 返回阶段。 */
function stageUp() {
  if (painting.value) {
    painting.value = false
    lastPaint = null
    return
  }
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

/**
 * 画笔落笔：把「上一采样点 → 当前点」这一小段矩形追加进 rects。
 *
 * 为什么按线段切矩形而不是圆形笔刷：处理管线（马赛克/模糊/纯色）都是按矩形区域实现的，
 * 切成小方块可以**完全复用**现有管线，不用为画笔单独写一套像素处理。
 * 采样间距取笔刷的 1/3，既不会断层也不会产生过多碎片。
 */
function paintAt(from: { x: number; y: number }, to: { x: number; y: number }): void {
  const r = Math.max(2, brushSize.value / 2)
  const step = Math.max(2, r / 3)
  const dx = to.x - from.x
  const dy = to.y - from.y
  const dist = Math.hypot(dx, dy)
  const steps = Math.max(1, Math.ceil(dist / step))
  for (let i = 0; i <= steps; i++) {
    const t = i / steps
    const cx = from.x + dx * t
    const cy = from.y + dy * t
    rects.value.push({
      x: Math.max(0, cx - r),
      y: Math.max(0, cy - r),
      w: Math.min(displayW.value, cx + r) - Math.max(0, cx - r),
      h: Math.min(displayH.value, cy + r) - Math.max(0, cy - r),
    })
  }
}

/** 应用区域。 */
function applyRegion(src: HTMLCanvasElement, r: Rect) {
  // 🔴 效果必须画进 src（tmp 离屏画布）自己的上下文：
  //    原实现画到主画布 cv 上，而 render()/outCanvas() 最后又 drawImage(tmp)
  //    把未处理的原图整个盖回去 —— 区域加了、像素操作也跑了，但结果全被覆盖，
  //    表现为"框选/画笔/任何模式都没效果"。
  const ctx = src.getContext('2d')!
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

/** 渲染视图。 */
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
    // willReadFrequently：马赛克按块 getImageData，标记读优化避免逐块警告
    tmp.getContext('2d', { willReadFrequently: true })!.drawImage(imgEl, 0, 0)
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

/** 处理撤销。 */
function undo() {
  rects.value.pop()
  render()
}
/** 清空矩形。 */
function clearRects() {
  rects.value = []
  render()
}

/** 返回画布。 */
function outCanvas(): HTMLCanvasElement {
  const cv = document.createElement('canvas')
  cv.width = imgEl.naturalWidth
  cv.height = imgEl.naturalHeight
  const ctx = cv.getContext('2d')!
  ctx.drawImage(imgEl, 0, 0)
  const tmp = document.createElement('canvas')
  tmp.width = cv.width
  tmp.height = cv.height
  tmp.getContext('2d', { willReadFrequently: true })!.drawImage(imgEl, 0, 0)
  for (const r of rects.value) applyRegion(tmp, r)
  ctx.drawImage(tmp, 0, 0)
  return cv
}

/** 下载文件。 */
function download() {
  if (!imgLoaded.value) return
  outCanvas().toBlob((b) => {
    if (!b) return
    const a = document.createElement('a')
    a.href = URL.createObjectURL(b)
    a.download = t('pages.imageMask.fileName')
    a.click()
    URL.revokeObjectURL(a.href)
  })
}

/** 复制输出。 */
async function copyOut() {
  if (!imgLoaded.value) return
  try {
    const blob = await new Promise<Blob | null>((res) => outCanvas().toBlob(res))
    if (!blob) throw new Error(t('pages.imageMask.exportFailed'))
    await navigator.clipboard.write([new ClipboardItem({ 'image/png': blob })])
    ElMessage.success(t('pages.imageMask.copied'))
  } catch {
    ElMessage.error(t('pages.imageMask.copyFailed'))
  }
}

onMounted(() => window.addEventListener('resize', render))
onBeforeUnmount(() => window.removeEventListener('resize', render))
</script>

<template>
  <div class="mask-page">
    <el-card shadow="never">
      <template #header><span>{{ t('pages.imageMask.loadTitle') }}</span></template>
      <div class="load-bar" @dragover.prevent @drop="dropLoad">
        <label class="pick-btn">
          <el-button type="primary" :icon="FolderOpened">{{ t('pages.imageMask.pickImage') }}</el-button>
          <input type="file" accept="image/*" class="file-input" @change="fileChange" />
        </label>
        <span class="dim">
          {{ t('pages.imageMask.loadHint') }}
        </span>
      </div>
    </el-card>

    <el-card v-if="imgLoaded" shadow="never">
      <template #header>
        <div class="head">
            <span>{{ t('pages.imageMask.processing', { count: rects.length }) }}</span>          <div class="ops">
            <el-checkbox v-model="showOriginal" @change="render">{{ t('pages.imageMask.showOriginal') }}</el-checkbox>
            <el-button :icon="RefreshLeft" size="small" :disabled="!rects.length" @click="undo">{{ t('pages.imageMask.undo') }}</el-button>
            <el-button :icon="Delete" size="small" :disabled="!rects.length" @click="clearRects">{{ t('pages.imageMask.clearRegions') }}</el-button>
            <el-button type="primary" :icon="Download" size="small" @click="download">{{ t('pages.imageMask.downloadPng') }}</el-button>
            <el-button :icon="CopyDocument" size="small" @click="copyOut">{{ t('pages.imageMask.copy') }}</el-button>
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
            <span class="ctrl-label">{{ t('pages.imageMask.tool') }}</span>
            <el-radio-group v-model="tool">
              <el-radio-button value="rect">{{ t('pages.imageMask.toolRect') }}</el-radio-button>
              <el-radio-button value="brush">{{ t('pages.imageMask.toolBrush') }}</el-radio-button>
            </el-radio-group>
          </div>
          <div v-if="tool === 'brush'" class="ctrl-item">
            <span class="ctrl-label">{{ t('pages.imageMask.brushSize', { size: brushSize }) }}</span>
            <el-slider v-model="brushSize" :min="6" :max="120" :step="2" class="slider" />
          </div>
          <div class="ctrl-item">
            <span class="ctrl-label">{{ t('pages.imageMask.mode') }}</span>
            <el-radio-group v-model="mode" @change="render">
              <el-radio-button value="mosaic">{{ t('pages.imageMask.modeMosaic') }}</el-radio-button>
              <el-radio-button value="blur">{{ t('pages.imageMask.modeBlur') }}</el-radio-button>
              <el-radio-button value="solid">{{ t('pages.imageMask.modeSolid') }}</el-radio-button>
            </el-radio-group>
          </div>
          <div v-if="mode === 'mosaic'" class="ctrl-item">
            <span class="ctrl-label">{{ t('pages.imageMask.blockSize', { size: blockSize }) }}</span>
            <el-slider v-model="blockSize" :min="4" :max="60" @change="render" class="slider" />
          </div>
          <div v-if="mode === 'blur'" class="ctrl-item">
            <span class="ctrl-label">{{ t('pages.imageMask.blurRadius', { value: blurRadius }) }}</span>
            <el-slider v-model="blurRadius" :min="2" :max="30" @change="render" class="slider" />
          </div>
          <div v-if="mode === 'solid'" class="ctrl-item">
            <span class="ctrl-label">{{ t('pages.imageMask.solidColor') }}</span>
            <el-color-picker v-model="solidColor" @change="render" />
          </div>
          <div class="tip">
            {{ t('pages.imageMask.tip') }}
          </div>
        </div>
      </div>
    </el-card>
    <el-empty v-else :description="t('pages.imageMask.empty')" />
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
  font-size: var(--yd-font-xs);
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
  /* 🔴 尺寸**只由内联 :style 决定**（displayW/displayH 按 scale 算好）。
     以前这里写 `max-width:100%; height:auto !important`：canvas 的 width/height
     属性是原图像素、显示尺寸又被 CSS 二次缩放，而 toDisplay() 用的是
     getBoundingClientRect()（缩放后的尺寸）—— 两者一旦不等，框选坐标就整体错位，
     用户看到的就是"框了但没效果 / 效果出现在别处"。
     user-select + touch-action 防拖拽时选中文字、防触屏滚动抢手势。 */
  user-select: none;
  -webkit-user-select: none;
  touch-action: none;
  border-radius: 4px;
  box-shadow: 0 1px 6px rgb(0 0 0 / 12%);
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
      font-size: var(--yd-font-xs);
    }

    .slider {
      width: 100%;
    }
  }
}

.tip {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
  line-height: 1.7;
}
</style>
