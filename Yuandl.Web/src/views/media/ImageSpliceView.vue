<!--
  工具：图片拼接（菜单：多媒体）
  路由：/mediaing/image-splice
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：hostApi.file
-->

<script setup lang="ts">

/**
 * 图片拼接（长图合成）—— 纯前端 Canvas：
 * 纵向/横向/九宫格三种布局，统一宽度/间距/背景/圆角/边距可调，实时预览 + 导出 PNG
 *
 * 🔴 本页所有面向用户的文案都走 vue-i18n，词条在 `locales/pages/imageSplice.ts`
 *    的 `imageSplice` 命名空间下。
 */

import { Plus, Delete, Download, FolderOpened, Top, Bottom } from '@element-plus/icons-vue'
import { hostApi } from '@/api/host'
defineOptions({ name: "mediaing-image-splice" });

const { t } = useI18n()

type Layout = 'vertical' | 'horizontal' | 'grid'

interface Item {
  /** 本地自增序号，列表 key 与排序定位用 */
  key: number
  /** 原文件名，列表中展示 */
  name: string
  /** 已解码的图片对象，绘制时直接 drawImage */
  img: HTMLImageElement
  /** 源文件 objectURL（移除/卸载时需 revoke） */
  url: string
  /** 原图宽度（像素），用于等比换算 */
  w: number
  /** 原图高度（像素），用于等比换算 */
  h: number
}
let seed = 1

const items = ref<Item[]>([])
const layout = ref<Layout>('vertical')
const targetWidth = ref(750)
const gap = ref(8)
const padding = ref(0)
const radius = ref(0)
const bgColor = ref('#FFFFFF') // 拼接画布底色，导出成图的物件配色不随主题
const gridCols = ref(3)
const exporting = ref(false)

/** 添加文件。 */
async function addFiles(files: FileList | File[]): Promise<void> {
  for (const f of Array.from(files)) {
    if (!f.type.startsWith('image/')) continue
    const url = URL.createObjectURL(f)
    const img = new Image()
    await new Promise<void>((resolve) => {
      img.onload = () => resolve()
      img.onerror = () => resolve()
      img.src = url
    })
    if (img.naturalWidth === 0) {
      ElMessage.error(t('pages.imageSplice.decodeFailed', { name: f.name }))
      continue
    }
    items.value.push({ key: seed++, name: f.name, img, url, w: img.naturalWidth, h: img.naturalHeight })
  }
}

/** 响应文件改变事件。 */
function onFileChange(e: Event): void {
  const files = (e.target as HTMLInputElement).files
  if (files?.length) void addFiles(files)
}

/** 响应丢弃事件。 */
function onDrop(e: DragEvent): void {
  e.preventDefault()
  const files = e.dataTransfer?.files
  if (files?.length) void addFiles(files)
}

/** 移除条目。 */
function removeItem(key: number): void {
  const it = items.value.find((i) => i.key === key)
  if (it) URL.revokeObjectURL(it.url)
  items.value = items.value.filter((i) => i.key !== key)
}

/** 移动目标。 */
function move(key: number, dir: -1 | 1): void {
  const i = items.value.findIndex((x) => x.key === key)
  const j = i + dir
  if (i < 0 || j < 0 || j >= items.value.length) return
  const arr = [...items.value]
  ;[arr[i], arr[j]] = [arr[j], arr[i]]
  items.value = arr
}

/** 每张图按目标宽度等比缩放后的尺寸 */
const scaled = computed(() =>
  items.value.map((it) => {
    if (layout.value === 'horizontal') {
      const h = targetWidth.value
      return { it, w: Math.round((h * it.w) / it.h), h }
    }
    if (layout.value === 'grid') {
      const cell = Math.floor((targetWidth.value - gap.value * (gridCols.value - 1)) / gridCols.value)
      return { it, w: cell, h: Math.round((cell * it.h) / it.w) }
    }
    const w = targetWidth.value
    return { it, w, h: Math.round((w * it.h) / it.w) }
  }),
)

const canvasSize = computed(() => {
  const p = padding.value
  const g = gap.value
  const list = scaled.value
  if (list.length === 0) return { w: 0, h: 0 }
  if (layout.value === 'vertical') {
    return {
      w: targetWidth.value + p * 2,
      h: list.reduce((s, x) => s + x.h, 0) + g * (list.length - 1) + p * 2,
    }
  }
  if (layout.value === 'horizontal') {
    return {
      w: list.reduce((s, x) => s + x.w, 0) + g * (list.length - 1) + p * 2,
      h: targetWidth.value + p * 2,
    }
  }
  // grid
  const rows: number[] = []
  for (let i = 0; i < list.length; i += gridCols.value) {
    rows.push(Math.max(...list.slice(i, i + gridCols.value).map((x) => x.h)))
  }
  return {
    w: targetWidth.value + p * 2,
    h: rows.reduce((s, h) => s + h, 0) + g * (rows.length - 1) + p * 2,
  }
})

/** 绘制。 */
function draw(ctx: CanvasRenderingContext2D): void {
  const { w, h } = canvasSize.value
  const g = gap.value
  const p = padding.value
  ctx.fillStyle = bgColor.value
  ctx.fillRect(0, 0, w, h)

  /** 处理圆角。 */
  const rounded = (x: number, y: number, ww: number, hh: number, r: number) => {
    ctx.beginPath()
    ctx.moveTo(x + r, y)
    ctx.arcTo(x + ww, y, x + ww, y + hh, r)
    ctx.arcTo(x + ww, y + hh, x, y + hh, r)
    ctx.arcTo(x, y + hh, x, y, r)
    ctx.arcTo(x, y, x + ww, y, r)
    ctx.closePath()
  }

  const list = scaled.value
  if (layout.value === 'vertical') {
    let y = p
    for (const s of list) {
      ctx.save()
      if (radius.value > 0) {
        rounded(p, y, s.w, s.h, radius.value)
        ctx.clip()
      }
      ctx.drawImage(s.it.img, p, y, s.w, s.h)
      ctx.restore()
      y += s.h + g
    }
  } else if (layout.value === 'horizontal') {
    let x = p
    for (const s of list) {
      ctx.save()
      if (radius.value > 0) {
        rounded(x, p, s.w, s.h, radius.value)
        ctx.clip()
      }
      ctx.drawImage(s.it.img, x, p, s.w, s.h)
      ctx.restore()
      x += s.w + g
    }
  } else {
    let y = p
    for (let i = 0; i < list.length; i += gridCols.value) {
      const row = list.slice(i, i + gridCols.value)
      const rowH = Math.max(...row.map((x) => x.h))
      let x = p
      for (const s of row) {
        ctx.save()
        if (radius.value > 0) {
          rounded(x, y, s.w, s.h, radius.value)
          ctx.clip()
        }
        ctx.drawImage(s.it.img, x, y, s.w, s.h)
        ctx.restore()
        x += s.w + g
      }
      y += rowH + g
    }
  }
}

const previewUrl = ref('')
let previewTimer: ReturnType<typeof setTimeout> | null = null

/** 渲染预览。 */
function renderPreview(): void {
  const { w, h } = canvasSize.value
  if (w === 0 || h === 0) {
    previewUrl.value = ''
    return
  }
  // 预览限制最大边 1200，避免超大长图卡顿
  const scale = Math.min(1, 1200 / Math.max(w, h))
  const canvas = document.createElement('canvas')
  canvas.width = Math.max(1, Math.round(w * scale))
  canvas.height = Math.max(1, Math.round(h * scale))
  const ctx = canvas.getContext('2d')!
  if (scale < 1) ctx.scale(scale, scale)
  draw(ctx)
  previewUrl.value = canvas.toDataURL('image/png')
}

watch([items, layout, targetWidth, gap, padding, radius, bgColor, gridCols], () => {
  if (previewTimer) clearTimeout(previewTimer)
  previewTimer = setTimeout(renderPreview, 180)
}, { deep: false })

onBeforeUnmount(() => {
  if (previewTimer) clearTimeout(previewTimer)
  for (const it of items.value) URL.revokeObjectURL(it.url)
})

/** 导出 PNG。 */
async function exportPng(): Promise<void> {
  const { w, h } = canvasSize.value
  if (w === 0) {
    ElMessage.warning(t('pages.imageSplice.noImages'))
    return
  }
  if (w * h > 40_000_000) {
    ElMessage.warning(t('pages.imageSplice.canvasTooLarge', { w, h }))
    return
  }
  exporting.value = true
  try {
    const canvas = document.createElement('canvas')
    canvas.width = w
    canvas.height = h
    draw(canvas.getContext('2d')!)
    const base64 = canvas.toDataURL('image/png').split(',')[1]!
    const a = document.createElement('a')
    a.href = `data:image/png;base64,${base64}`
    a.download = `spliced-${w}x${h}.png`
    a.click()
    ElMessage.success(t('pages.imageSplice.exported', { w, h }))
  } catch (e) {
    ElMessage.error(t('pages.imageSplice.exportFailed', { msg: (e as Error).message }))
  } finally {
    exporting.value = false
  }
}

/** 将导出转换为主机。 */
async function exportToHost(): Promise<void> {
  const { w, h } = canvasSize.value
  if (w === 0) return
  const canvas = document.createElement('canvas')
  canvas.width = w
  canvas.height = h
  draw(canvas.getContext('2d')!)
  const base64 = canvas.toDataURL('image/png').split(',')[1]!
  const pick = await hostApi.file.pickSave({
    title: t('pages.imageSplice.saveTitle'),
    fileName: `spliced-${w}x${h}.png`,
    // 🔴 filter 串里的 `|` 必须在这里拼 —— 词条值里直接写 `|` 会被
    //    vue-i18n 当成复数分隔符，整条消息被截断成第一段。
    filter: [t('pages.imageSplice.pickFilterPng'), '*.png', t('pages.imageSplice.pickFilterAll'), '*.*'].join('|'),
  })
  if (!pick.path) return
  await hostApi.file.writeBase64(pick.path, base64)
  ElMessage.success(t('pages.imageSplice.savedTo', { path: pick.path }))
}
</script>

<template>
  <div class="splice-page">
    <el-card shadow="never">
      <div class="toolbar">
        <label class="pick-btn">{{ t('pages.imageSplice.addImages') }}<input type="file" accept="image/*" multiple hidden @change="onFileChange" /></label>
        <el-radio-group v-model="layout">
          <el-radio-button value="vertical">{{ t('pages.imageSplice.layoutVertical') }}</el-radio-button>
          <el-radio-button value="horizontal">{{ t('pages.imageSplice.layoutHorizontal') }}</el-radio-button>
          <el-radio-button value="grid">{{ t('pages.imageSplice.layoutGrid') }}</el-radio-button>
        </el-radio-group>
        <span class="lb">{{ layout === 'horizontal' ? t('pages.imageSplice.unifiedHeight') : t('pages.imageSplice.targetWidth') }}</span>
        <el-input-number v-model="targetWidth" :min="100" :max="4000" :step="50" style="width: 110px" />
        <span class="lb">{{ t('pages.imageSplice.gap') }}</span>
        <el-input-number v-model="gap" :min="0" :max="80" style="width: 90px" />
        <span class="lb">{{ t('pages.imageSplice.padding') }}</span>
        <el-input-number v-model="padding" :min="0" :max="200" style="width: 90px" />
        <span class="lb">{{ t('pages.imageSplice.radius') }}</span>
        <el-input-number v-model="radius" :min="0" :max="80" style="width: 90px" />
        <template v-if="layout === 'grid'">
          <span class="lb">{{ t('pages.imageSplice.columns') }}</span>
          <el-input-number v-model="gridCols" :min="2" :max="6" style="width: 80px" />
        </template>
        <span class="lb">{{ t('pages.imageSplice.background') }}</span>
        <el-color-picker v-model="bgColor" />
        <el-button type="primary" :icon="Download" :loading="exporting" :disabled="!previewUrl" @click="exportPng">{{ t('pages.imageSplice.exportPng') }}</el-button>
        <el-button :icon="FolderOpened" :disabled="!previewUrl" @click="exportToHost">{{ t('pages.imageSplice.saveAs') }}</el-button>
        <span class="dim">{{ canvasSize.w }}×{{ canvasSize.h }}</span>
      </div>
    </el-card>

    <div class="main">
      <el-card shadow="never" class="list-card">
        <template #header>{{ t('pages.imageSplice.imageOrder', { count: items.length }) }}</template>
        <div
          class="drop-hint"
          v-if="items.length === 0"
          @drop="onDrop($event)"
          @dragover.prevent
        >
          {{ t('pages.imageSplice.dropHint') }}
        </div>
        <div v-else class="thumbs selectable" @drop="onDrop($event)" @dragover.prevent>
          <div v-for="it in items" :key="it.key" class="thumb">
            <img :src="it.url" :alt="it.name" />
            <div class="ops">
              <el-button :icon="Top" link size="small" @click="move(it.key, -1)" />
              <el-button :icon="Bottom" link size="small" @click="move(it.key, 1)" />
              <el-button :icon="Delete" link type="danger" size="small" @click="removeItem(it.key)" />
            </div>
          </div>
          <label class="add-tile"><el-icon><Plus /></el-icon><input type="file" accept="image/*" multiple hidden @change="onFileChange" /></label>
        </div>
      </el-card>

      <el-card shadow="never" class="preview-card">
        <div class="preview">
          <img v-if="previewUrl" :src="previewUrl" :alt="t('pages.imageSplice.previewAlt')" />
          <el-empty v-else :description="t('pages.imageSplice.previewArea')" :image-size="60" />
        </div>
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.splice-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
}

.toolbar {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;

  .lb {
    font-size: var(--ydl-font-xs);
    color: var(--el-text-color-secondary);
    /* 英文态标签更长（Corner radius / Unified height）—— 不折行 */
    white-space: nowrap;
  }

  .dim {
    font-size: var(--ydl-font-xs);
    color: var(--el-text-color-placeholder);
    margin-left: auto;
  }
}

.pick-btn {
  display: inline-flex;
  padding: 6px 14px;
  border-radius: 6px;
  background: var(--el-color-primary);
  color: var(--el-color-white);
  cursor: pointer;
  font-size: var(--ydl-font-xs);
}

.main {
  flex: 1;
  min-height: 0;
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 12px;
}

.drop-hint {
  display: flex;
  align-items: center;
  justify-content: center;
  height: 180px;
  border: 2px dashed var(--el-border-color);
  border-radius: 10px;
  color: var(--el-text-color-secondary);
  font-size: var(--ydl-font-xs);
}

.thumbs {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;

  .thumb {
    position: relative;
    width: 96px;
    height: 96px;
    border: 1px solid var(--el-border-color-lighter);
    border-radius: 8px;
    overflow: hidden;

    img {
      width: 100%;
      height: 100%;
      object-fit: cover;
    }

    .ops {
      position: absolute;
      inset: auto 0 0 0;
      display: flex;
      justify-content: center;
      background: color-mix(in srgb, var(--el-bg-color) 82%, transparent);
      opacity: 0;
      transition: opacity 0.15s;
    }

    &:hover .ops {
      opacity: 1;
    }
  }

  .add-tile {
    width: 96px;
    height: 96px;
    border: 2px dashed var(--el-border-color);
    border-radius: 8px;
    display: flex;
    align-items: center;
    justify-content: center;
    color: var(--el-text-color-placeholder);
    cursor: pointer;
  }
}

.preview-card {
  min-height: 0;

  .preview {
    height: 100%;
    min-height: 300px;
    display: flex;
    align-items: flex-start;
    justify-content: center;
    overflow: auto;
    background: var(--el-fill-color-lighter);
    border-radius: 8px;
    padding: 8px;

    img {
      max-width: 100%;
      display: block;
      // 带阴影的拼接结果图：方角会让阴影在四角断开（2026-11-02 圆角排查）
      border-radius: var(--ydl-radius-sm);
      box-shadow: 0 2px 12px color-mix(in srgb, var(--el-text-color-primary) 12%, transparent);
    }
  }
}
</style>
