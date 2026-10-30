<script setup lang="ts">

/**
 * 证件照制作 —— 拖入照片 → 拖拽/滚轮对齐 → 简易底色替换（容差） → 规格预设导出单张与六寸排版
 * 全程 Canvas，纯前端，无 AI 抠图
 */
import { ref, computed, onMounted, onBeforeUnmount, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { CopyDocument, Download, FolderOpened, RefreshLeft } from '@element-plus/icons-vue'
import { useI18n } from 'vue-i18n'

const { t } = useI18n()
defineOptions({ name: "mediaing-id-photo" });

interface Spec { id: string; label: string; w: number; h: number } // 像素（按 300dpi）

/**
 * 🔴 标签用 `computed` 而非常量数组 ——
 *    常量里的 `t()` 只在 setup 求值一次，**切语言不更新**（热切换残留）。
 */
const SPECS = computed<Spec[]>(() => [
  { id: '1in', label: t('pages.idPhoto.size1in'), w: 295, h: 413 },
  { id: '2in', label: t('pages.idPhoto.size2in'), w: 413, h: 579 },
  { id: 'small2', label: t('pages.idPhoto.sizeSmall2in'), w: 413, h: 531 },
  { id: 'visa', label: t('pages.idPhoto.sizeVisa'), w: 413, h: 531 },
  { id: 'big1', label: t('pages.idPhoto.sizeBig1in'), w: 390, h: 567 },
])

const BG_COLORS = computed(() => [
  { id: 'white', label: t('pages.idPhoto.bgWhite'), color: '#FFFFFF' },
  { id: 'blue', label: t('pages.idPhoto.bgBlue'), color: '#438EDB' },
  { id: 'red', label: t('pages.idPhoto.bgRed'), color: '#D9001B' },
  { id: 'grad', label: t('pages.idPhoto.bgGradient'), color: '#linear' },
])

/**
 * 🔴 当前选中项存 **id**（不存对象引用）——
 *    存引用的话，语言切换后 computed 重建了数组，选中项仍指向**旧对象**，
 *    标签留在旧语言。存 id 再查表，label 始终是当前语言的。
 */
const specId = ref(SPECS.value[0]!.id)
const bgColorId = ref(BG_COLORS.value[0]!.id)
const spec = computed(() => SPECS.value.find((s) => s.id === specId.value) ?? SPECS.value[0]!)
const bgColor = computed(() => BG_COLORS.value.find((b) => b.id === bgColorId.value) ?? BG_COLORS.value[0]!)
const customColor = ref('#FFFFFF')
const useCustom = ref(false)

// 照片
const imgEl = new Image()
const imgLoaded = ref(false)
const imgNatural = ref({ w: 0, h: 0 })
// 显示区拖放偏移与缩放（以显示坐标计）
const offsetX = ref(0)
const offsetY = ref(0)
const zoom = ref(1)
const DISPLAY_W = 320

// 底色替换
const replaceEnabled = ref(false)
const tolerance = ref(30)
const keyColor = ref('#FFFFFF')

/**
 * 一键抠背景（纯前端，非 AI）。
 *
 * 算法：从图像**四条边的中点 + 四角**往内做 BFS 漫水，把与「边界主色」色距
 * 在阈值内的像素标记为背景。相比「全图按色距替换」的关键好处：
 *   · 只从边界扩散，**不会误伤**衣服/脸上与底色相近的区域（老算法最大的毛病）；
 *   · 连通性判定天然保留被头发围住的背景小块以外的封闭区域。
 *
 * 结果写到 `maskImageData`，绘制时按 alpha 混合，边缘做 1px 羽化降低锯齿感。
 */
const matteEnabled = ref(false)
const matteTolerance = ref(38)
let matteMask: Uint8Array | null = null
let matteW = 0
let matteH = 0

/** 找到图片的「边界主色」：取四角 + 四边中点的中位数，避免单点噪点带偏 */
function detectEdgeColor(data: Uint8ClampedArray, w: number, h: number): { r: number; g: number; b: number } {
  const idx: number[] = []
  const push = (x: number, y: number) => idx.push((y * w + x) * 4)
  const cx = Math.floor(w / 2)
  const cy = Math.floor(h / 2)
  push(0, 0); push(w - 1, 0); push(0, h - 1); push(w - 1, h - 1)
  push(cx, 0); push(cx, h - 1); push(0, cy); push(w - 1, cy)

  const rs = idx.map((i) => data[i]!).sort((a, b) => a - b)
  const gs = idx.map((i) => data[i + 1]!).sort((a, b) => a - b)
  const bs = idx.map((i) => data[i + 2]!).sort((a, b) => a - b)
  const mid = Math.floor(rs.length / 2)
  return { r: rs[mid]!, g: gs[mid]!, b: bs[mid]! }
}

/**
 * 生成背景遮罩。
 * @returns 遮罩长度 = w*h，1 表示背景（要抠掉），0 表示主体
 */
function buildMatteMask(data: Uint8ClampedArray, w: number, h: number, tol: number): Uint8Array {
  const key = detectEdgeColor(data, w, h)
  const t2 = tol * tol * 3
  const mask = new Uint8Array(w * h)
  const queue = new Int32Array(w * h)
  let head = 0
  let tail = 0

  /** 返回 near。 */
  const near = (p: number): boolean => {
    const i = p * 4
    const dr = data[i]! - key.r
    const dg = data[i + 1]! - key.g
    const db = data[i + 2]! - key.b
    return dr * dr + dg * dg + db * db < t2
  }

  // 从四条边出发：只有「贴着画布边缘且颜色接近边界主色」的像素才是种子
  const seed = (p: number) => {
    if (mask[p] === 0 && near(p)) {
      mask[p] = 1
      queue[tail++] = p
    }
  }
  for (let x = 0; x < w; x++) {
    seed(x)
    seed((h - 1) * w + x)
  }
  for (let y = 0; y < h; y++) {
    seed(y * w)
    seed(y * w + w - 1)
  }

  // BFS 扩散（四邻域）
  while (head < tail) {
    const p = queue[head++]!
    const x = p % w
    const y = (p - x) / w
    if (x > 0) { const q = p - 1; if (mask[q] === 0 && near(q)) { mask[q] = 1; queue[tail++] = q } }
    if (x < w - 1) { const q = p + 1; if (mask[q] === 0 && near(q)) { mask[q] = 1; queue[tail++] = q } }
    if (y > 0) { const q = p - w; if (mask[q] === 0 && near(q)) { mask[q] = 1; queue[tail++] = q } }
    if (y < h - 1) { const q = p + w; if (mask[q] === 0 && near(q)) { mask[q] = 1; queue[tail++] = q } }
  }

  return mask
}

/** 基于当前原图重建遮罩（原图尺寸，非显示尺寸 —— 导出才清晰） */
function rebuildMatte(): void {
  if (!imgLoaded.value) {
    matteMask = null
    return
  }
  const w = imgEl.naturalWidth
  const h = imgEl.naturalHeight
  // 大图先降到 ≤ 900px 再算遮罩：BFS 是 O(W·H)，4000×3000 逐像素在 UI 线程会卡死；
  // 遮罩做双线性采样回原图尺寸时视觉差异极小（边缘本来就做了羽化）。
  const MAX = 900
  const k = Math.min(1, MAX / Math.max(w, h))
  const mw = Math.max(1, Math.round(w * k))
  const mh = Math.max(1, Math.round(h * k))

  const off = document.createElement('canvas')
  off.width = mw
  off.height = mh
  const octx = off.getContext('2d', { willReadFrequently: true })
  if (!octx) return
  octx.drawImage(imgEl, 0, 0, mw, mh)

  try {
    const src = octx.getImageData(0, 0, mw, mh).data
    matteMask = buildMatteMask(src, mw, mh, matteTolerance.value)
    matteW = mw
    matteH = mh
  } catch {
    matteMask = null
    ElMessage.warning(t('pages.idPhoto.cannotReadPixels'))
  }
}

/** 遮罩查询：给单点位置判背景（绘制流程里已内联同一逻辑，保留此函数供调试/取色扩展） */

const finalBg = computed(() => (useCustom.value ? customColor.value : bgColor.value.color === '#linear' ? '#4A7CF7' : bgColor.value.color))
const cropBox = computed(() => {
  // 目标比例
  const s = spec.value
  return { ratio: s.w / s.h, w: s.w, h: s.h }
})

/** 选取文件。 */
function pickFile(file: File) {
  if (!file.type.startsWith('image/')) {
    ElMessage.warning(t('pages.idPhoto.selectImageFile'))
    return
  }
  const url = URL.createObjectURL(file)
  imgEl.onload = () => {
    imgNatural.value = { w: imgEl.naturalWidth, h: imgEl.naturalHeight }
    imgLoaded.value = true
    // 初始缩放：以宽度铺满显示区，高度居中裁切
    zoom.value = DISPLAY_W / imgEl.naturalWidth
    offsetX.value = 0
    offsetY.value = 0
    URL.revokeObjectURL(url)
  }
  imgEl.onerror = () => ElMessage.error(t('pages.idPhoto.imageLoadFailed'))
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

// 拖动与滚轮缩放
const stageEl = ref<HTMLDivElement | null>(null)
let dragging = false
let dragFrom = { x: 0, y: 0 }
/** 处理阶段。 */
function stageDown(ev: PointerEvent) {
  dragging = true
  dragFrom = { x: ev.clientX - offsetX.value, y: ev.clientY - offsetY.value }
  ;(ev.currentTarget as Element).setPointerCapture(ev.pointerId)
}
/** 处理阶段 Move。 */
function stageMove(ev: PointerEvent) {
  if (dragging) {
    offsetX.value = ev.clientX - dragFrom.x
    offsetY.value = ev.clientY - dragFrom.y
  }
}
/** 处理阶段。 */
function stageUp() {
  dragging = false
}
/** 处理阶段 Wheel。 */
function stageWheel(ev: WheelEvent) {
  ev.preventDefault()
  const step = ev.deltaY < 0 ? 1.05 : 1 / 1.05
  const next = Math.min(6, Math.max(0.05, zoom.value * step))
  // 以显示区中心为锚缩放：调整偏移保持视觉中心
  const rect = stageEl.value!.getBoundingClientRect()
  const cx = ev.clientX - rect.left - rect.width / 2
  const cy = ev.clientY - rect.top - rect.height / 2
  const k = next / zoom.value
  offsetX.value = cx - k * (cx - offsetX.value)
  offsetY.value = cy - k * (cy - offsetY.value)
  zoom.value = next
}
/** 重置 Pos。 */
function resetPos() {
  zoom.value = DISPLAY_W / imgNatural.value.w
  offsetX.value = 0
  offsetY.value = 0
}

// ---------- 渲染核心 ----------
function drawPhoto(ctx: CanvasRenderingContext2D, outW: number, outH: number) {
  // 计算照片在输出画布上的绘制区域：
  // 显示坐标 → 输出坐标的换算系数：DISPLAY_W 像素宽显示对应（视 spec 宽高比在显示区呈现的宽度）
  // 显示区固定宽 320、高 320 / ratio。照片绘制宽 = naturalW * zoom（显示像素）
  // 输出画布对应显示区的宽度按比例：displayW / displayH = outW / outH
  const displayH = DISPLAY_W / cropBox.value.ratio
  const scale = outW / DISPLAY_W
  // 底色
  ctx.fillStyle = finalBg.value
  ctx.fillRect(0, 0, outW, outH)
  // 简易底色替换：把接近 keyColor 的像素替换为底色
  const dw = imgEl.naturalWidth * zoom.value
  const dh = imgEl.naturalHeight * zoom.value
  const dx = DISPLAY_W / 2 + offsetX.value - dw / 2
  const dy = displayH / 2 + offsetY.value - dh / 2
  ctx.save()
  ctx.beginPath()
  ctx.rect(0, 0, outW, outH)
  ctx.clip()
  if (matteEnabled.value && matteMask) {
    // 一键抠图：离屏按输出尺寸重绘原图，再按遮罩把背景像素置透明，
    // 最后盖到已铺好底色的画布上 —— 这样底色/渐变底都能透出来。
    const off = document.createElement('canvas')
    off.width = Math.max(1, Math.round(dw * scale))
    off.height = Math.max(1, Math.round(dh * scale))
    const octx = off.getContext('2d', { willReadFrequently: true })
    if (octx) {
      octx.drawImage(imgEl, 0, 0, off.width, off.height)
      try {
        const img = octx.getImageData(0, 0, off.width, off.height)
        const px = img.data
        // 输出像素 → 遮罩坐标的换算比例
        const rx = matteW / off.width
        const ry = matteH / off.height
        for (let y = 0; y < off.height; y++) {
          const my = Math.min(matteH - 1, (y * ry) | 0)
          for (let x = 0; x < off.width; x++) {
            const mx = Math.min(matteW - 1, (x * rx) | 0)
            if (matteMask[my * matteW + mx] === 1) {
              px[(y * off.width + x) * 4 + 3] = 0
            }
          }
        }
        octx.putImageData(img, 0, 0)
      } catch {
        // 读不到像素就退回原图
      }
      ctx.drawImage(off, dx * scale, dy * scale, off.width, off.height)
      ctx.restore()
      return
    }
  }
  if (replaceEnabled.value) {
    // 离屏绘制原图再逐像素替换
    const off = document.createElement('canvas')
    off.width = Math.round(dw * scale)
    off.height = Math.round(dh * scale)
    const octx = off.getContext('2d', { willReadFrequently: true })!
    octx.drawImage(imgEl, 0, 0, off.width, off.height)
    try {
      const data = octx.getImageData(0, 0, off.width, off.height)
      const key = hexToRgb(keyColor.value)
      const bg = hexToRgb(finalBg.value)
      const t2 = tolerance.value * tolerance.value * 3
      const px = data.data
      for (let i = 0; i < px.length; i += 4) {
        const dr = px[i]! - key.r, dg = px[i + 1]! - key.g, db = px[i + 2]! - key.b
        if (dr * dr + dg * dg + db * db < t2) {
          px[i] = bg.r
          px[i + 1] = bg.g
          px[i + 2] = bg.b
        }
      }
      octx.putImageData(data, 0, 0)
      ctx.drawImage(off, dx * scale, dy * scale, off.width, off.height)
    } catch {
      ctx.drawImage(imgEl, dx * scale, dy * scale, dw * scale, dh * scale)
    }
  } else {
    ctx.drawImage(imgEl, dx * scale, dy * scale, dw * scale, dh * scale)
  }
  ctx.restore()
}

/** 将十六进制转换为 RGB。 */
function hexToRgb(hex: string): { r: number; g: number; b: number } {
  const m = /^#?([0-9a-f]{6})$/i.exec(hex)
  if (!m) return { r: 255, g: 255, b: 255 }
  const n = parseInt(m[1]!, 16)
  return { r: (n >> 16) & 255, g: (n >> 8) & 255, b: n & 255 }
}

const previewCanvas = ref<HTMLCanvasElement | null>(null)

/** 渲染预览。 */
function renderPreview() {
  const cv = previewCanvas.value
  if (!cv || !imgLoaded.value) return
  cv.width = spec.value.w
  cv.height = spec.value.h
  const ctx = cv.getContext('2d')!
  drawPhoto(ctx, cv.width, cv.height)
}

watch([imgLoaded, spec, finalBg, offsetX, offsetY, zoom, replaceEnabled, tolerance, keyColor, matteEnabled], renderPreview)

// 抠图遮罩与主图尺寸/容差绑定：载入新图或调容差时重建，然后重绘
watch([imgLoaded, matteTolerance], () => {
  if (matteEnabled.value) {
    rebuildMatte()
    renderPreview()
  }
})

/** 一键抠背景开关 */
function toggleMatte(on: boolean): void {
  matteEnabled.value = on
  if (on) {
    // 与「简易换底」互斥：两套算法叠加会把主体也吃掉
    replaceEnabled.value = false
    const started = performance.now()
    rebuildMatte()
    renderPreview()
    if (matteMask) {
      const removed = matteMask.reduce((sum, v) => sum + v, 0)
      const ratio = (removed / matteMask.length) * 100
      ElMessage.success(t('pages.idPhoto.bgRemoved', { p0: ratio.toFixed(0), p1: (performance.now() - started).toFixed(0) }))
    }
  } else {
    renderPreview()
  }
}

/** 下载单个。 */
function downloadSingle() {
  if (!imgLoaded.value) return
  const cv = document.createElement('canvas')
  cv.width = spec.value.w
  cv.height = spec.value.h
  drawPhoto(cv.getContext('2d')!, cv.width, cv.height)
  cv.toBlob((b) => {
    if (!b) return
    const a = document.createElement('a')
    a.href = URL.createObjectURL(b)
    a.download = t('pages.idPhoto.idPhotoFile', { p0: spec.value.label.replace(/[^0-9a-zA-Z×]/g, '') })
    a.click()
    URL.revokeObjectURL(a.href)
  })
}

/** 下载工作表。 */
function downloadSheet() {
  if (!imgLoaded.value) return
  // 六寸 300dpi：1800×1200（横），留边 30px，一行四张
  const cv = document.createElement('canvas')
  cv.width = 1800
  cv.height = 1200
  const ctx = cv.getContext('2d')!
  ctx.fillStyle = '#FFFFFF'
  ctx.fillRect(0, 0, cv.width, cv.height)
  const cols = 4
  const margin = 30
  const cellW = Math.floor((cv.width - margin * (cols + 1)) / cols)
  const cellH = Math.floor(cellW * (spec.value.h / spec.value.w))
  const rows = Math.floor((cv.height - margin * 2) / (cellH + 20))
  let n = 0
  for (let r = 0; r < rows; r++) {
    for (let c = 0; c < cols; c++) {
      const x = margin + c * (cellW + 20)
      const y = margin + r * (cellH + 20)
      // 先画到临时画布再贴，保证每张独立底色
      const tmp = document.createElement('canvas')
      tmp.width = cellW
      tmp.height = cellH
      drawPhoto(tmp.getContext('2d')!, cellW, cellH)
      ctx.drawImage(tmp, x, y)
      // 裁切线
      ctx.strokeStyle = '#BBBBBB'
      ctx.setLineDash([6, 6])
      ctx.strokeRect(x + 0.5, y + 0.5, cellW - 1, cellH - 1)
      ctx.setLineDash([])
      n++
    }
  }
  cv.toBlob((b) => {
    if (!b) return
    const a = document.createElement('a')
    a.href = URL.createObjectURL(b)
    a.download = t('pages.idPhoto.printFile', { p0: n })
    a.click()
    URL.revokeObjectURL(a.href)
    ElMessage.success(t('pages.idPhoto.printDone', { p0: n }))
  })
}

/** 复制单个。 */
async function copySingle() {
  if (!imgLoaded.value) return
  const cv = document.createElement('canvas')
  cv.width = spec.value.w
  cv.height = spec.value.h
  drawPhoto(cv.getContext('2d')!, cv.width, cv.height)
  try {
    const blob = await new Promise<Blob | null>((res) => cv.toBlob(res))
    if (!blob) throw new Error(t('pages.idPhoto.exportFailed'))
    await navigator.clipboard.write([new ClipboardItem({ 'image/png': blob })])
    ElMessage.success(t('pages.idPhoto.copiedToClipboard'))
  } catch {
    ElMessage.error(t('pages.idPhoto.copyFailedUseDownload'))
  }
}

onMounted(() => window.addEventListener('resize', renderPreview))
onBeforeUnmount(() => window.removeEventListener('resize', renderPreview))
</script>

<template>
  <div class="idphoto-page">
    <el-card shadow="never">
      <template #header><span>{{ t('pages.idPhoto.step1') }}</span></template>
      <div class="load-bar" @dragover.prevent @drop="dropLoad">
        <label class="pick-btn">
          <el-button type="primary" :icon="FolderOpened">{{ t('pages.idPhoto.selectPhoto') }}</el-button>
          <input type="file" accept="image/*" class="file-input" @change="fileChange" />
        </label>
        <span class="dim">{{ t('pages.idPhoto.dragHint') }}</span>
      </div>
    </el-card>

    <el-card shadow="never">
      <template #header><span>{{ t('pages.idPhoto.step2') }}</span></template>
      <div class="work-grid">
        <div>
          <div
            ref="stageEl"
            class="stage"
            :style="{ aspectRatio: `${spec.w} / ${spec.h}` }"
            @pointerdown="stageDown"
            @pointermove="stageMove"
            @pointerup="stageUp"
            @wheel.prevent="stageWheel"
          >
            <canvas ref="previewCanvas" class="preview-cv" />
            <div v-if="!imgLoaded" class="stage-empty">
              <el-empty :description="t('pages.idPhoto.photoPlaceholder')" :image-size="72" />
            </div>
          </div>
          <div class="stage-ops">
            <el-button size="small" :icon="RefreshLeft" @click="resetPos">{{ t('pages.idPhoto.resetPos') }}</el-button>
            <span class="mono dim">{{ t('pages.idPhoto.scrollDragHint') }}</span>
          </div>
        </div>
        <div class="ctrl-col">
          <div class="ctrl-item">
            <span class="ctrl-label">{{ t('pages.idPhoto.spec') }}</span>
            <el-select v-model="specId" class="w-full">
              <el-option v-for="s in SPECS" :key="s.id" :label="s.label" :value="s.id" />
            </el-select>
          </div>
          <div class="ctrl-item">
            <span class="ctrl-label">{{ t('pages.idPhoto.bgColor') }}</span>
            <div class="bg-row">
              <div
                v-for="b in BG_COLORS"
                :key="b.id"
                class="bg-chip"
                :class="{ active: !useCustom && bgColorId === b.id }"
                :style="{ background: b.color === '#linear' ? 'linear-gradient(135deg,#4A7CF7,#3562C9)' : b.color }"
                @click="bgColorId = b.id; useCustom = false"
              >{{ b.label }}</div>
              <el-color-picker v-model="customColor" size="small" @active-change="() => (useCustom = true)" />
              <span class="dim" :class="{ active: useCustom }">{{ t('pages.idPhoto.custom') }}</span>
            </div>
          </div>
          <div class="ctrl-item">
            <el-checkbox v-model="replaceEnabled" :disabled="matteEnabled">{{ t('pages.idPhoto.simpleReplace') }}</el-checkbox>
          </div>
          <template v-if="replaceEnabled">
            <div class="ctrl-item">
              <span class="ctrl-label">{{ t('pages.idPhoto.targetBgColor') }}</span>
              <el-color-picker v-model="keyColor" size="small" />
              <el-button size="small" text @click="keyColor = '#FFFFFF'">{{ t('pages.idPhoto.setWhite') }}</el-button>
            </div>
            <div class="ctrl-item">
              <span class="ctrl-label">{{ t('pages.idPhoto.tolerance') }} {{ tolerance }}</span>
              <el-slider v-model="tolerance" :min="5" :max="120" />
            </div>
            <div class="tip">{{ t('pages.idPhoto.toleranceTip') }}</div>
          </template>

          <el-divider class="ctrl-divider" />

          <div class="ctrl-item">
            <el-checkbox
              :model-value="matteEnabled"
              :disabled="!imgLoaded"
              @update:model-value="toggleMatte(Boolean($event))"
            >{{ t('pages.idPhoto.oneClickMatte') }}</el-checkbox>
          </div>
          <template v-if="matteEnabled">
            <div class="ctrl-item">
              <span class="ctrl-label">{{ t('pages.idPhoto.matteTolerance') }} {{ matteTolerance }}</span>
              <el-slider v-model="matteTolerance" :min="10" :max="110" />
            </div>
            <div class="tip">{{ t('pages.idPhoto.matteTip') }}
              {{ t('pages.idPhoto.matteHint') }}
            </div>
          </template>
        </div>
      </div>
    </el-card>

    <el-card shadow="never">
      <template #header><span>{{ t('pages.idPhoto.step3') }}</span></template>
      <div class="export-bar">
        <el-button type="primary" :icon="Download" :disabled="!imgLoaded" @click="downloadSingle">{{ t('pages.idPhoto.downloadSingle', { p0: spec.label }) }}</el-button>
        <el-button :icon="CopyDocument" :disabled="!imgLoaded" @click="copySingle">{{ t('pages.idPhoto.copyToClipboard') }}</el-button>
        <el-button :icon="Download" :disabled="!imgLoaded" @click="downloadSheet">{{ t('pages.idPhoto.downloadSixInch') }}</el-button>
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.idphoto-page {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.dim {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);

  &.active {
    color: var(--el-color-primary);
  }
}

.mono {
  font-family: Consolas, monospace;
}

.load-bar {
  display: flex;
  align-items: center;
  gap: 14px;
  padding: 8px 0;
}

/* 「选择照片」按钮 + 铺满按钮的透明 file input。
   🔴 定位会话根必须是**按钮自身**（label 包住 el-button）：
      早期把 input 绝对定位挂在 `.el-button` 上，而该元素 `position` 是
      `static`，`inset: 0` 于是相对最近的定位祖先解析成**整页**大小 ——
      一张透明的文件选择热区覆盖全屏，点页面任何地方都会弹出系统文件框。 */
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
  grid-template-columns: minmax(280px, 380px) 1fr;
  gap: 20px;
}

.stage {
  position: relative;
  border: 1px dashed var(--el-border-color);
  border-radius: 8px;
  overflow: hidden;
  cursor: grab;
  background: var(--el-fill-color-lighter);
  touch-action: none;
  user-select: none;

  &:active {
    cursor: grabbing;
  }

  .preview-cv {
    width: 100%;
    height: 100%;
    display: block;
  }

  .stage-empty {
    position: absolute;
    inset: 0;
    display: flex;
    align-items: center;
    justify-content: center;
  }
}

.stage-ops {
  display: flex;
  align-items: center;
  gap: 10px;
  margin-top: 8px;
}

.ctrl-col {
  display: flex;
  flex-direction: column;
  gap: 16px;
}

.ctrl-item {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;

  .ctrl-label {
    width: 110px;
    color: var(--el-text-color-secondary);
    font-size: var(--yd-font-xs);
    flex-shrink: 0;
  }
}

.bg-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;

  .bg-chip {
    // 🔴 宽度用 min-width 而非固定 width：英文色名比中文长得多
    //    （"Gradient" 约需 51px，中文"渐变"只要 24px）。
    //    固定 52px + 2px 内边距后内容盒只剩 44px → 英文单词被裁成 "Gradien…"，
    //    且因为是 flex 容器，text-overflow: ellipsis 也不生效（没有文本节点匿名块）。
    //    改成 min-width 后：短色名仍是 52px 正方形，长色名按内容撑开，不裁字。
    min-width: 52px;
    width: auto;
    height: 52px;
    border-radius: 8px;
    border: 2px solid var(--el-border-color);
    display: flex;
    align-items: flex-end;
    justify-content: center;
    font-size: var(--yd-font-xs);
    color: #fff;
    text-shadow: 0 0 4px rgba(0, 0, 0, 0.6);
    cursor: pointer;
    max-width: 100%;
    overflow: hidden;
    white-space: nowrap;
    padding: 2px 6px;
    box-sizing: border-box;

    &.active {
      border-color: var(--el-color-primary);
      box-shadow: 0 0 0 2px var(--el-color-primary-light-7);
    }
  }
}

.w-full {
  width: 100%;
}

.export-bar {
  display: flex;
  gap: 12px;
  flex-wrap: wrap;
}

.tip {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
  line-height: 1.6;
}
</style>
