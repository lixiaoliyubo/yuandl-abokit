<script setup lang="ts">

import { computed, onBeforeUnmount, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import {
  DEFAULT_OPTIONS,
  FORMAT_LABELS,
  formatBytes,
  outputName,
  processBatch,
  processImage,
  savingText,
  type ImageOptions,
  type OutputFormat,
  type ProcessedImage,
} from '@/utils/imageCompress'
import { createZip } from '@/utils/zip'
defineOptions({ name: "mediaing-image-compress" });

/**
 * 图片压缩 / 格式转换
 * ----------------------------------------------------------------------------
 * 全程在本机 Canvas 完成，**不上传**（很多在线压缩站会留图，这条比功能本身重要）。
 *
 * 三件事：
 *   1. 批量压缩：转 WebP/JPEG、调质量、限制最大边；
 *   2. 加水印：文字水印，支持平铺（给内部资料打标时最有用）；
 *   3. 一键打包下载：多张时打成一个 zip（`utils/zip.ts`，store 模式）。
 *
 * EXIF 方向在 `createImageBitmap(..., { imageOrientation: 'from-image' })` 里修正，
 * 手机竖拍的照片不会躺倒。
 */

const fileBridgeAvailable = computed(() => isDomainAvailable('file'))

/** 输入文件（保留原始 File 以便"改选项后重新处理"） */
const files = ref<File[]>([])
const results = ref<ProcessedImage[]>([])
const options = ref<ImageOptions>({ ...DEFAULT_OPTIONS })

const busy = ref(false)
const progress = ref({ done: 0, total: 0 })

/** 拖动高亮 */
const dragging = ref(false)

/** 预览选中的结果 */
const activeIndex = ref(0)
const active = computed<ProcessedImage | null>(() => results.value[activeIndex.value] ?? null)

/** 汇总 */
const summary = computed(() => {
  const valid = results.value.filter((item) => !item.error)
  const originalBytes = valid.reduce((sum, item) => sum + item.originalSize, 0)
  const outputBytes = valid.reduce((sum, item) => sum + item.outputSize, 0)
  return {
    count: valid.length,
    failed: results.value.length - valid.length,
    originalBytes,
    outputBytes,
  }
})

const FORMAT_OPTIONS = (Object.keys(FORMAT_LABELS) as OutputFormat[]).map((value) => ({ value, label: FORMAT_LABELS[value] }))

const WATERMARK_POSITIONS = [
  { value: 'bottom-right', label: '右下角' },
  { value: 'bottom-left', label: '左下角' },
  { value: 'top-right', label: '右上角' },
  { value: 'top-left', label: '左上角' },
  { value: 'center', label: '居中' },
  { value: 'tile', label: '平铺' },
] as const

/* -------------------------------------------------------------------------- */
/* 载入                                                                        */
/* -------------------------------------------------------------------------- */

function acceptFiles(incoming: FileList | File[]): void {
  const list = Array.from(incoming).filter((file) => file.type.startsWith('image/') || /\.(png|jpe?g|webp|gif|bmp|avif)$/i.test(file.name))
  if (list.length === 0) {
    ElMessage.warning('没有可处理的图片（支持 PNG / JPEG / WebP / GIF / BMP / AVIF）')
    return
  }
  files.value = list
  void run()
}

function onDrop(event: DragEvent): void {
  dragging.value = false
  if (event.dataTransfer?.files) {
    acceptFiles(event.dataTransfer.files)
  }
}

function onPick(event: Event): void {
  const input = event.target as HTMLInputElement
  if (input.files) {
    acceptFiles(input.files)
  }
  input.value = ''
}

async function pickFromSystem(): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning('当前环境不支持系统文件对话框，请直接拖入或用「选择图片」')
    return
  }
  try {
    const picked = await hostApi.file.pickOpen({
      title: '选择图片',
      filter: '图片 (*.png;*.jpg;*.jpeg;*.webp;*.gif;*.bmp;*.avif)|*.png;*.jpg;*.jpeg;*.webp;*.gif;*.bmp;*.avif|所有文件 (*.*)|*.*',
      multiselect: true,
    })
    if (picked.canceled || picked.paths.length === 0) {
      return
    }
    const loaded: File[] = []
    for (const path of picked.paths) {
      const read = await hostApi.file.readBase64(path)
      const mime = read.mimeType || 'image/png'
      const binary = atob(read.base64)
      const bytes = new Uint8Array(binary.length)
      for (let i = 0; i < binary.length; i++) {
        bytes[i] = binary.charCodeAt(i)
      }
      const name = path.split(/[\\/]/).pop() ?? 'image'
      loaded.push(new File([bytes], name, { type: mime }))
    }
    acceptFiles(loaded)
  } catch (cause: unknown) {
    ElMessage.error(`读取文件失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

/* -------------------------------------------------------------------------- */
/* 处理                                                                        */
/* -------------------------------------------------------------------------- */

/** 释放旧的预览 URL */
function releaseUrls(): void {
  for (const item of results.value) {
    if (item.url) {
      URL.revokeObjectURL(item.url)
    }
  }
}

async function run(): Promise<void> {
  if (files.value.length === 0 || busy.value) {
    return
  }
  busy.value = true
  progress.value = { done: 0, total: files.value.length }
  releaseUrls()
  results.value = []
  activeIndex.value = 0
  try {
    results.value = await processBatch(files.value, options.value, (done, total) => {
      progress.value = { done, total }
    })
    const failed = results.value.filter((item) => item.error).length
    if (failed === 0) {
      ElMessage.success(`已处理 ${results.value.length} 张`)
    } else {
      ElMessage.warning(`${results.value.length - failed} 张成功，${failed} 张失败`)
    }
  } catch (cause: unknown) {
    ElMessage.error(`处理失败：${cause instanceof Error ? cause.message : String(cause)}`)
  } finally {
    busy.value = false
  }
}

/** 只重算单张（改选项后立刻看到效果，不必整批重来） */
async function rerunActive(): Promise<void> {
  const current = active.value
  if (!current) {
    return
  }
  busy.value = true
  try {
    const updated = await processImage(current.file, options.value)
    const index = activeIndex.value
    if (current.url) {
      URL.revokeObjectURL(current.url)
    }
    results.value.splice(index, 1, updated)
  } finally {
    busy.value = false
  }
}

onBeforeUnmount(releaseUrls)

/* -------------------------------------------------------------------------- */
/* 实时预览                                                                     */
/* -------------------------------------------------------------------------- */

/**
 * 参数一变就重算**当前预览这一张**（防抖 260ms）。
 *
 * 🔴 为什么必须做：以前改水印文字/位置/字号，预览图纹丝不动 —— 用户以为水印没生效，
 * 得先点「重新处理」才知道效果（反馈原话"看不到实时效果，比如加了水印"）。
 * 只重算当前选中这张，不碰整批：缩略图是轻量的 1 张 Canvas，260ms 防抖足够跟上手速。
 */
let previewTimer: number | null = null
const previewing = ref(false)

watch(
  () => ({ ...options.value }),
  () => {
    if (!active.value || files.value.length === 0 || busy.value) {
      return
    }
    if (previewTimer !== null) {
      window.clearTimeout(previewTimer)
    }
    previewTimer = window.setTimeout(() => {
      previewTimer = null
      void previewOnly()
    }, 260)
  },
  { deep: true },
)

/** 重算当前选中项的预览（不动其它结果，不弹提示） */
async function previewOnly(): Promise<void> {
  const current = active.value
  if (!current || previewing.value) {
    return
  }
  previewing.value = true
  try {
    const updated = await processImage(current.file, options.value)
    const index = activeIndex.value
    if (current.url) {
      URL.revokeObjectURL(current.url)
    }
    results.value.splice(index, 1, updated)
  } catch {
    // 预览失败不打扰用户：主流程（点处理）会给出明确错误
  } finally {
    previewing.value = false
  }
}

onBeforeUnmount(() => {
  if (previewTimer !== null) {
    window.clearTimeout(previewTimer)
  }
})

/* -------------------------------------------------------------------------- */
/* 输出                                                                        */
/* -------------------------------------------------------------------------- */

function toMessage(cause: unknown): string {
  return cause instanceof Error ? cause.message : String(cause)
}

/** 单张保存（走宿主保存对话框，能直接落盘到用户指定位置） */
async function saveActive(): Promise<void> {
  const current = active.value
  if (!current || current.error) {
    return
  }
  const suggested = outputName(current.file.name, current.extension)
  if (fileBridgeAvailable.value) {
    try {
      const target = await hostApi.file.pickSave({
        title: '保存图片',
        filter: `${current.extension.toUpperCase()} (*.${current.extension})|*.${current.extension}`,
        fileName: suggested,
      })
      if (target.canceled || !target.path) {
        return
      }
      const buffer = await current.blob.arrayBuffer()
      const base64 = btoa(String.fromCharCode(...new Uint8Array(buffer)))
      await hostApi.file.writeBase64(target.path, base64)
      ElMessage.success(`已保存到 ${target.path}`)
      return
    } catch (cause: unknown) {
      ElMessage.error(`保存失败：${toMessage(cause)}`)
    }
  }
  // 浏览器兜底：直接触发下载
  const link = document.createElement('a')
  link.href = current.url
  link.download = suggested
  link.click()
}

/** 全部打包下载 */
async function saveAll(): Promise<void> {
  const valid = results.value.filter((item) => !item.error)
  if (valid.length === 0) {
    return
  }
  busy.value = true
  try {
    const entries = []
    for (const item of valid) {
      const buffer = new Uint8Array(await item.blob.arrayBuffer())
      entries.push({ name: outputName(item.file.name, item.extension), data: buffer })
    }
    const zip = createZip(entries)
    const fileName = `images-${new Date().toISOString().slice(0, 10)}.zip`

    if (fileBridgeAvailable.value) {
      const target = await hostApi.file.pickSave({
        title: '保存压缩包',
        filter: 'ZIP (*.zip)|*.zip',
        fileName,
      })
      if (target.canceled || !target.path) {
        return
      }
      const buffer = await zip.arrayBuffer()
      const base64 = btoa(String.fromCharCode(...new Uint8Array(buffer)))
      await hostApi.file.writeBase64(target.path, base64)
      ElMessage.success(`已保存 ${valid.length} 张到 ${target.path}`)
      return
    }

    const url = URL.createObjectURL(zip)
    const link = document.createElement('a')
    link.href = url
    link.download = fileName
    link.click()
    setTimeout(() => URL.revokeObjectURL(url), 5000)
  } catch (cause: unknown) {
    ElMessage.error(`打包失败：${toMessage(cause)}`)
  } finally {
    busy.value = false
  }
}

function clearAll(): void {
  releaseUrls()
  files.value = []
  results.value = []
  activeIndex.value = 0
}

function resetOptions(): void {
  options.value = { ...DEFAULT_OPTIONS }
  void run()
}

/** 常用预设 */
function applyPreset(preset: 'web' | 'thumb' | 'chat'): void {
  if (preset === 'web') {
    options.value = { ...options.value, format: 'webp', quality: 0.82, maxWidth: 1920, maxHeight: 0 }
  } else if (preset === 'thumb') {
    options.value = { ...options.value, format: 'webp', quality: 0.75, maxWidth: 400, maxHeight: 400 }
  } else {
    options.value = { ...options.value, format: 'jpeg', quality: 0.7, maxWidth: 1280, maxHeight: 0 }
  }
  void run()
}

const supportsWebp = (() => {
  try {
    return document.createElement('canvas').toDataURL('image/webp').startsWith('data:image/webp')
  } catch {
    return false
  }
})()
</script>

<template>
  <div class="image-compress">
    <el-card shadow="never" class="options">
      <div class="option-row">
        <span class="field-label">输出格式</span>
        <el-select v-model="options.format" class="w-200">
          <el-option v-for="item in FORMAT_OPTIONS" :key="item.value" :label="item.label" :value="item.value" />
        </el-select>
        <span v-if="!supportsWebp" class="field-hint warn">当前 WebView 不支持 WebP 导出，会退回 PNG</span>

        <span class="field-label">质量</span>
        <el-slider v-model="options.quality" :min="0.1" :max="1" :step="0.01" class="slider" :format-tooltip="(value: number) => `${Math.round(value * 100)}%`" />
        <span class="field-value">{{ Math.round(options.quality * 100) }}%</span>

        <span class="field-label">最大尺寸</span>
        <el-input-number v-model="options.maxWidth" :min="0" :max="12000" :step="100" controls-position="right" class="w-120" />
        <span class="field-hint">×</span>
        <el-input-number v-model="options.maxHeight" :min="0" :max="12000" :step="100" controls-position="right" class="w-120" />
        <span class="field-hint">像素（0 = 不限制）</span>
      </div>

      <div class="option-row">
        <span class="field-label">水印</span>
        <el-input v-model="options.watermark" class="w-220" placeholder="留空则不加" clearable />
        <el-select v-model="options.watermarkPosition" class="w-120" :disabled="!options.watermark">
          <el-option v-for="item in WATERMARK_POSITIONS" :key="item.value" :label="item.label" :value="item.value" />
        </el-select>
        <span class="field-label">不透明度</span>
        <el-slider v-model="options.watermarkOpacity" :min="0.05" :max="1" :step="0.05" class="slider" :format-tooltip="(value: number) => `${Math.round(value * 100)}%`" />
        <span class="field-label">字号</span>
        <el-slider v-model="options.watermarkScale" :min="1" :max="20" :step="1" class="slider-sm" :format-tooltip="(value: number) => `${value}%`" />
      </div>

      <div class="option-row">
        <el-checkbox v-model="options.flattenAlpha">透明区域填底色</el-checkbox>
        <el-color-picker v-model="options.background" size="small" :disabled="!options.flattenAlpha && options.format !== 'jpeg'" />
        <el-divider direction="vertical" />
        <span class="preset-label">预设</span>
        <el-button size="small" text @click="applyPreset('web')">网页图 1920px</el-button>
        <el-button size="small" text @click="applyPreset('thumb')">缩略图 400px</el-button>
        <el-button size="small" text @click="applyPreset('chat')">聊天图 1280 / JPEG</el-button>

        <div class="option-actions">
          <el-button size="small" text @click="resetOptions">恢复默认</el-button>
          <el-button size="small" text :disabled="results.length === 0" @click="clearAll">清空</el-button>
          <el-button size="small" type="primary" :loading="busy" :disabled="files.length === 0" @click="run">重新处理</el-button>
        </div>
      </div>

      <div class="hint">
        全部在本机 Canvas 完成，**不上传任何文件**。手机竖拍的 JPEG 会按 EXIF 自动摆正；
        转 JPEG 时透明区域会被填上上面的底色（否则会变成黑块）。
      </div>
    </el-card>

    <div v-if="results.length === 0" class="drop-zone" :class="{ dragging }" @dragover.prevent="dragging = true" @dragleave.prevent="dragging = false" @drop.prevent="onDrop">
      <el-empty description="把图片拖到这里，或点下面的按钮">
        <div class="drop-actions">
          <label class="pick-button">
            选择图片
            <input type="file" accept="image/*" multiple hidden @change="onPick" />
          </label>
          <el-button :disabled="!fileBridgeAvailable" @click="pickFromSystem">从系统选…</el-button>
        </div>
        <div class="drop-hint">支持 PNG / JPEG / WebP / GIF / BMP / AVIF，可一次拖入多张</div>
      </el-empty>
    </div>

    <template v-else>
      <el-card shadow="never" class="summary-card">
        <div class="summary-row">
          <div class="summary-cell">
            <span class="summary-label">张数</span>
            <span class="summary-value">{{ summary.count }}</span>
          </div>
          <div class="summary-cell">
            <span class="summary-label">原大小</span>
            <span class="summary-value">{{ formatBytes(summary.originalBytes) }}</span>
          </div>
          <div class="summary-cell">
            <span class="summary-label">处理后</span>
            <span class="summary-value">{{ formatBytes(summary.outputBytes) }}</span>
          </div>
          <div class="summary-cell">
            <span class="summary-label">总变化</span>
            <span class="summary-value c-save">{{ savingText(summary.originalBytes, summary.outputBytes) }}</span>
          </div>
          <el-tag v-if="summary.failed > 0" size="small" type="danger" effect="plain">{{ summary.failed }} 张失败</el-tag>
          <el-tag v-if="busy" size="small" effect="plain">处理中 {{ progress.done }} / {{ progress.total }}</el-tag>

          <div class="summary-actions">
            <el-button size="small" text :disabled="!active || !!active.error" @click="saveActive">保存当前</el-button>
            <el-button size="small" type="primary" :disabled="summary.count === 0" @click="saveAll">全部打包下载</el-button>
          </div>
        </div>
      </el-card>

      <div class="body">
        <el-card shadow="never" class="list-card">
          <div class="file-list yd-zebra">
            <div
              v-for="(item, index) in results"
              :key="item.file.name + index"
              class="file-item"
              :class="{ active: activeIndex === index, failed: !!item.error }"
              @click="activeIndex = index"
            >
              <img v-if="item.url" :src="item.url" class="thumb" :alt="item.file.name" />
              <div v-else class="thumb thumb-empty">!</div>
              <div class="file-info">
                <div class="file-name" :title="item.file.name">{{ item.file.name }}</div>
                <div v-if="item.error" class="file-error">{{ item.error }}</div>
                <div v-else class="file-meta">
                  {{ item.width }}×{{ item.height }} · {{ formatBytes(item.originalSize) }} → {{ formatBytes(item.outputSize) }}
                  <span class="file-saving">{{ savingText(item.originalSize, item.outputSize) }}</span>
                </div>
              </div>
            </div>
          </div>
        </el-card>

        <el-card shadow="never" class="preview-card">
          <template #header>
            <div class="pane-header">
              <span class="pane-title">预览</span>
              <span v-if="active && !active.error" class="pane-note">
                <el-tag v-if="previewing" size="small" type="warning" effect="plain">实时重算中…</el-tag>
                <el-tag v-else size="small" type="success" effect="plain">实时预览</el-tag>
                {{ active.originalWidth }}×{{ active.originalHeight }} → {{ active.width }}×{{ active.height }} ·
                {{ active.mimeType }}
              </span>
            </div>
          </template>
          <div class="preview-body">
            <img v-if="active && !active.error" :src="active.url" class="preview-image" :alt="active.file.name" />
            <el-empty v-else :description="active?.error || '选一张看预览'" :image-size="60" />
          </div>
          <div v-if="active && !active.error" class="preview-actions">
            <span class="preview-name">{{ outputName(active.file.name, active.extension) }}</span>
            <el-button size="small" text @click="rerunActive">按当前选项重算</el-button>
            <el-button size="small" @click="saveActive">保存</el-button>
          </div>
        </el-card>
      </div>

      <div class="drop-strip" :class="{ dragging }" @dragover.prevent="dragging = true" @dragleave.prevent="dragging = false" @drop.prevent="onDrop">
        继续拖入图片可替换当前批次
      </div>
    </template>
  </div>
</template>

<style scoped lang="scss">
.image-compress {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.options {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 12px 16px;
  }
}

.option-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.field-label {
  font-size: 13px;
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.field-hint {
  font-size: 12px;
  color: var(--el-text-color-placeholder);

  &.warn {
    color: var(--el-color-warning);
  }
}

.field-value {
  min-width: 40px;
  font-size: 12px;
  font-variant-numeric: tabular-nums;
  color: var(--el-text-color-secondary);
}

.preset-label {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.slider {
  width: 160px;
}

.slider-sm {
  width: 100px;
}

.w-120 {
  width: 120px;
}

.w-200 {
  width: 200px;
}

.w-220 {
  width: 220px;
}

.option-actions {
  display: flex;
  gap: 8px;
  margin-left: auto;
}

.hint {
  font-size: 12px;
  line-height: 1.6;
  color: var(--el-text-color-placeholder);
}

.drop-zone {
  display: flex;
  align-items: center;
  justify-content: center;
  flex: 1;
  min-height: 220px;
  border: 2px dashed var(--el-border-color);
  border-radius: 8px;
  transition: border-color 0.15s, background 0.15s;

  &.dragging {
    background: var(--el-color-primary-light-9);
    border-color: var(--el-color-primary);
  }
}

.drop-actions {
  display: flex;
  gap: 10px;
  justify-content: center;
  margin-top: 8px;
}

.pick-button {
  display: inline-flex;
  align-items: center;
  height: 32px;
  padding: 0 15px;
  font-size: 14px;
  color: var(--el-color-white);
  background: var(--el-color-primary);
  border-radius: 4px;
  cursor: pointer;
  transition: opacity 0.15s;

  &:hover {
    opacity: 0.85;
  }
}

.drop-hint {
  margin-top: 10px;
  font-size: 12px;
  color: var(--el-text-color-placeholder);
}

.summary-card {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 10px 16px;
  }
}

.summary-row {
  display: flex;
  align-items: center;
  gap: 20px;
  flex-wrap: wrap;
}

.summary-cell {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.summary-label {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.summary-value {
  font-size: 15px;
  font-weight: 600;
}

.c-save {
  color: var(--el-color-success);
}

.summary-actions {
  display: flex;
  gap: 8px;
  margin-left: auto;
}

.body {
  display: grid;
  grid-template-columns: 380px 1fr;
  gap: 12px;
  flex: 1;
  min-height: 0;
}

.list-card,
.preview-card {
  display: flex;
  flex-direction: column;
  min-height: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 6px;
    flex: 1;
    min-height: 0;
    padding: 8px 10px;
    overflow: auto;
  }
}

.file-list {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.file-item {
  display: flex;
  gap: 8px;
  align-items: center;
  padding: 5px 6px;
  border-radius: 4px;
  cursor: pointer;

  &:hover {
    background: var(--el-fill-color-light);
  }

  &.active {
    background: var(--el-color-primary-light-9);
  }

  &.failed .file-name {
    color: var(--el-color-danger);
  }
}

.thumb {
  flex-shrink: 0;
  width: 40px;
  height: 40px;
  object-fit: cover;
  background: var(--el-fill-color);
  border-radius: 4px;
}

.thumb-empty {
  display: flex;
  align-items: center;
  justify-content: center;
  font-weight: 700;
  color: var(--el-color-danger);
}

.file-info {
  display: flex;
  flex-direction: column;
  gap: 2px;
  min-width: 0;
}

.file-name {
  overflow: hidden;
  font-size: 12px;
  font-weight: 600;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.file-meta {
  font-size: 11px;
  color: var(--el-text-color-secondary);
}

.file-saving {
  margin-left: 4px;
  color: var(--el-color-success);
}

.file-error {
  font-size: 11px;
  color: var(--el-color-danger);
}

.pane-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
}

.pane-title {
  font-size: 13px;
  font-weight: 600;
}

.pane-note {
  font-size: 12px;
  color: var(--el-text-color-placeholder);
}

.preview-body {
  display: flex;
  align-items: center;
  justify-content: center;
  flex: 1;
  min-height: 0;
  overflow: auto;
  background: var(--el-fill-color-lighter);
  border-radius: 4px;
}

.preview-image {
  max-width: 100%;
  max-height: 100%;
  object-fit: contain;
}

.preview-actions {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-shrink: 0;
}

.preview-name {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  font-size: 12px;
  color: var(--el-text-color-secondary);
  text-overflow: ellipsis;
  white-space: nowrap;
}

.drop-strip {
  flex-shrink: 0;
  padding: 10px;
  font-size: 12px;
  color: var(--el-text-color-placeholder);
  text-align: center;
  border: 1px dashed var(--el-border-color);
  border-radius: 6px;

  &.dragging {
    background: var(--el-color-primary-light-9);
    border-color: var(--el-color-primary);
  }
}
</style>
