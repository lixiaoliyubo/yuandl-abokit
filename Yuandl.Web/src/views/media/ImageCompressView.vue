<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import { computed, onBeforeUnmount, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import {
  DEFAULT_OPTIONS,
  FORMAT_LABEL_KEYS,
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
import { useI18n } from 'vue-i18n'
import { Delete, DocumentChecked, Download, FolderOpened, RefreshLeft } from '@element-plus/icons-vue'

const { t } = useI18n()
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

/**
 * 🔴 选项数组用 `computed` —— 常量里的 `t()` 只求值一次，切语言不更新。
 *    （选中值存的是 `value` 枚举本身，不受语言影响。）
 */
const FORMAT_OPTIONS = computed(() =>
  (Object.keys(FORMAT_LABEL_KEYS) as OutputFormat[]).map((value) => ({
    value,
    label: t(FORMAT_LABEL_KEYS[value]),
  })),
)

const WATERMARK_POSITIONS = computed(() => [
  { value: 'bottom-right', label: t('pages.imageCompress.posBottomRight') },
  { value: 'bottom-left', label: t('pages.imageCompress.posBottomLeft') },
  { value: 'top-right', label: t('pages.imageCompress.posTopRight') },
  { value: 'top-left', label: t('pages.imageCompress.posTopLeft') },
  { value: 'center', label: t('pages.imageCompress.posCenter') },
  { value: 'tile', label: t('pages.imageCompress.posTile') },
] as const)

/* -------------------------------------------------------------------------- */
/* 载入                                                                        */
/* -------------------------------------------------------------------------- */

function acceptFiles(incoming: FileList | File[]): void {
  const list = Array.from(incoming).filter((file) => file.type.startsWith('image/') || /\.(png|jpe?g|webp|gif|bmp|avif)$/i.test(file.name))
  if (list.length === 0) {
    ElMessage.warning(t('pages.imageCompress.noImages'))
    return
  }
  files.value = list
  void run()
}

/** 响应丢弃事件。 */
function onDrop(event: DragEvent): void {
  dragging.value = false
  if (event.dataTransfer?.files) {
    acceptFiles(event.dataTransfer.files)
  }
}

/** 响应选取事件。 */
function onPick(event: Event): void {
  const input = event.target as HTMLInputElement
  if (input.files) {
    acceptFiles(input.files)
  }
  input.value = ''
}

/** 由系统得到选取。 */
async function pickFromSystem(): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning(t('pages.imageCompress.noFileDialog'))
    return
  }
  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.imageCompress.selectImages'),
      filter: t('pages.imageCompress.fileFilter'),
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
    ElMessage.error(t('pages.imageCompress.readFailed', { p0: formatHostError(cause) }))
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

/** 运行目标。 */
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
      ElMessage.success(t('pages.imageCompress.processed', { p0: results.value.length }))
    } else {
      ElMessage.warning(t('pages.imageCompress.okFailed', { p0: results.value.length - failed, p1: failed }))
    }
  } catch (cause: unknown) {
    ElMessage.error(t('pages.imageCompress.processFailed', { p0: formatHostError(cause) }))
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
  return formatHostError(cause)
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
        title: t('pages.imageCompress.saveImage'),
        filter: `${current.extension.toUpperCase()} (*.${current.extension})|*.${current.extension}`,
        fileName: suggested,
      })
      if (target.canceled || !target.path) {
        return
      }
      const buffer = await current.blob.arrayBuffer()
      const base64 = btoa(String.fromCharCode(...new Uint8Array(buffer)))
      await hostApi.file.writeBase64(target.path, base64)
      ElMessage.success(t('pages.imageCompress.savedTo', { p0: target.path }))
      return
    } catch (cause: unknown) {
      ElMessage.error(t('pages.imageCompress.saveFailed', { p0: toMessage(cause) }))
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
        title: t('pages.imageCompress.saveZip'),
        filter: 'ZIP (*.zip)|*.zip',
        fileName,
      })
      if (target.canceled || !target.path) {
        return
      }
      const buffer = await zip.arrayBuffer()
      const base64 = btoa(String.fromCharCode(...new Uint8Array(buffer)))
      await hostApi.file.writeBase64(target.path, base64)
      ElMessage.success(t('pages.imageCompress.savedCount', { p0: valid.length, p1: target.path }))
      return
    }

    const url = URL.createObjectURL(zip)
    const link = document.createElement('a')
    link.href = url
    link.download = fileName
    link.click()
    setTimeout(() => URL.revokeObjectURL(url), 5000)
  } catch (cause: unknown) {
    ElMessage.error(t('pages.imageCompress.zipFailed', { p0: toMessage(cause) }))
  } finally {
    busy.value = false
  }
}

/** 清空全部。 */
function clearAll(): void {
  releaseUrls()
  files.value = []
  results.value = []
  activeIndex.value = 0
}

/** 重置选项。 */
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
        <span class="field-label">{{ t('pages.imageCompress.outputFormat') }}</span>
        <el-select v-model="options.format" class="w-200">
          <el-option v-for="item in FORMAT_OPTIONS" :key="item.value" :label="item.label" :value="item.value" />
        </el-select>
        <span v-if="!supportsWebp" class="field-hint warn">{{ t('pages.imageCompress.webpUnsupported') }}</span>

        <span class="field-label">{{ t('pages.imageCompress.quality') }}</span>
        <el-slider v-model="options.quality" :min="0.1" :max="1" :step="0.01" class="slider" :format-tooltip="(value: number) => `${Math.round(value * 100)}%`" />
        <span class="field-value">{{ Math.round(options.quality * 100) }}%</span>

        <span class="field-label">{{ t('pages.imageCompress.maxSize') }}</span>
        <el-input-number v-model="options.maxWidth" :min="0" :max="12000" :step="100" controls-position="right" class="w-120" />
        <span class="field-hint">×</span>
        <el-input-number v-model="options.maxHeight" :min="0" :max="12000" :step="100" controls-position="right" class="w-120" />
        <span class="field-hint">{{ t('pages.imageCompress.pixelLimit') }}</span>
      </div>

      <div class="option-row">
        <span class="field-label">{{ t('pages.imageCompress.watermark') }}</span>
        <el-input v-model="options.watermark" class="w-220" :placeholder="t('pages.imageCompress.watermarkPlaceholder')" clearable />
        <el-select v-model="options.watermarkPosition" class="w-120" :disabled="!options.watermark">
          <el-option v-for="item in WATERMARK_POSITIONS" :key="item.value" :label="item.label" :value="item.value" />
        </el-select>
        <span class="field-label">{{ t('pages.imageCompress.opacity') }}</span>
        <el-slider v-model="options.watermarkOpacity" :min="0.05" :max="1" :step="0.05" class="slider" :format-tooltip="(value: number) => `${Math.round(value * 100)}%`" />
        <span class="field-label">{{ t('pages.imageCompress.fontSize') }}</span>
        <el-slider v-model="options.watermarkScale" :min="1" :max="20" :step="1" class="slider-sm" :format-tooltip="(value: number) => `${value}%`" />
      </div>

      <div class="option-row">
        <el-checkbox v-model="options.flattenAlpha">{{ t('pages.imageCompress.flattenAlpha') }}</el-checkbox>
        <el-color-picker v-model="options.background" size="small" :disabled="!options.flattenAlpha && options.format !== 'jpeg'" />
        <el-divider direction="vertical" />
        <span class="preset-label">{{ t('pages.imageCompress.presets') }}</span>
        <el-button size="small" text :icon="RefreshLeft" @click="applyPreset('web')">{{ t('pages.imageCompress.presetWeb') }}</el-button>
        <el-button size="small" text :icon="RefreshLeft" @click="applyPreset('thumb')">{{ t('pages.imageCompress.presetThumb') }}</el-button>
        <el-button size="small" text :icon="RefreshLeft" @click="applyPreset('chat')">{{ t('pages.imageCompress.presetChat') }}</el-button>

        <div class="option-actions">
          <el-button size="small" text :icon="RefreshLeft" @click="resetOptions">{{ t('pages.imageCompress.resetDefaults') }}</el-button>
          <el-button size="small" text :disabled="results.length === 0" :icon="Delete" @click="clearAll">{{ t('pages.imageCompress.clear') }}</el-button>
          <el-button size="small" type="primary" :loading="busy" :disabled="files.length === 0" @click="run">{{ t('pages.imageCompress.reprocess') }}</el-button>
        </div>
      </div>

      <div class="hint">{{ t('pages.imageCompress.localOnlyHint') }}{{ t('pages.imageCompress.filledWithBg') }}
      </div>
    </el-card>

    <div v-if="results.length === 0" class="drop-zone" :class="{ dragging }" @dragover.prevent="dragging = true" @dragleave.prevent="dragging = false" @drop.prevent="onDrop">
      <el-empty :description="t('pages.imageCompress.dropHereHint')">
        <div class="drop-actions">
          <label class="pick-button">{{ t('pages.imageCompress.selectImages') }}      
            <input type="file" accept="image/*" multiple hidden @change="onPick" />
          </label>
          <el-button :disabled="!fileBridgeAvailable" :icon="FolderOpened" @click="pickFromSystem">{{ t('pages.imageCompress.pickFromSystem') }}</el-button>
        </div>
        <div class="drop-hint">{{ t('pages.imageCompress.dropHint') }}</div>
      </el-empty>
    </div>

    <template v-else>
      <el-card shadow="never" class="summary-card">
        <div class="summary-row">
          <div class="summary-cell">
            <span class="summary-label">{{ t('pages.imageCompress.countLabel') }}</span>
            <span class="summary-value">{{ summary.count }}</span>
          </div>
          <div class="summary-cell">
            <span class="summary-label">{{ t('pages.imageCompress.originalSize') }}</span>
            <span class="summary-value">{{ formatBytes(summary.originalBytes) }}</span>
          </div>
          <div class="summary-cell">
            <span class="summary-label">{{ t('pages.imageCompress.processedSize') }}</span>
            <span class="summary-value">{{ formatBytes(summary.outputBytes) }}</span>
          </div>
          <div class="summary-cell">
            <span class="summary-label">{{ t('pages.imageCompress.totalChange') }}</span>
            <span class="summary-value c-save">{{ savingText(summary.originalBytes, summary.outputBytes) }}</span>
          </div>
          <el-tag v-if="summary.failed > 0" size="small" type="danger" effect="plain">{{ summary.failed }}{{ t('pages.imageCompress.failedCount') }}{{ t('pages.imageCompress.failedSuffix') }}</el-tag>
          <el-tag v-if="busy" size="small" effect="plain">{{ t('pages.imageCompress.processing') }} {{ progress.done }} / {{ progress.total }}</el-tag>

          <div class="summary-actions">
            <el-button size="small" text :disabled="!active || !!active.error" :icon="DocumentChecked" @click="saveActive">{{ t('pages.imageCompress.saveCurrent') }}</el-button>
            <el-button size="small" type="primary" :disabled="summary.count === 0" :icon="Download" @click="saveAll">{{ t('pages.imageCompress.downloadAll') }}</el-button>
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
              <span class="pane-title">{{ t('pages.imageCompress.preview') }}</span>
              <span v-if="active && !active.error" class="pane-note">
                <el-tag v-if="previewing" size="small" type="warning" effect="plain">{{ t('pages.imageCompress.recalculating') }}</el-tag>
                <el-tag v-else size="small" type="success" effect="plain">{{ t('pages.imageCompress.livePreview') }}</el-tag>
                {{ active.originalWidth }}×{{ active.originalHeight }} → {{ active.width }}×{{ active.height }} ·
                {{ active.mimeType }}
              </span>
            </div>
          </template>
          <div class="preview-body">
            <img v-if="active && !active.error" :src="active.url" class="preview-image" :alt="active.file.name" />
            <el-empty v-else :description="active?.error || t('pages.imageCompress.pickOneToPreview')" :image-size="60" />
          </div>
          <div v-if="active && !active.error" class="preview-actions">
            <span class="preview-name">{{ outputName(active.file.name, active.extension) }}</span>
            <el-button size="small" text @click="rerunActive">{{ t('pages.imageCompress.rerunActive') }}</el-button>
            <el-button size="small" :icon="DocumentChecked" @click="saveActive">{{ t('pages.imageCompress.save') }}</el-button>
          </div>
        </el-card>
      </div>

      <div class="drop-strip" :class="{ dragging }" @dragover.prevent="dragging = true" @dragleave.prevent="dragging = false" @drop.prevent="onDrop">{{ t('pages.imageCompress.dropMoreHint') }}{{ t('pages.imageCompress.dropHint') }}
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
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.field-hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);

  &.warn {
    color: var(--el-color-warning);
  }
}

.field-value {
  min-width: 40px;
  font-size: var(--yd-font-xs);
  font-variant-numeric: tabular-nums;
  color: var(--el-text-color-secondary);
}

.preset-label {
  font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-base);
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
  font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.summary-value {
  font-size: var(--yd-font-base);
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
  font-size: var(--yd-font-xs);
  font-weight: 600;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.file-meta {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.file-saving {
  margin-left: 4px;
  color: var(--el-color-success);
}

.file-error {
  font-size: var(--yd-font-xs);
  color: var(--el-color-danger);
}

.pane-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
}

.pane-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
}

.pane-note {
  font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  text-overflow: ellipsis;
  white-space: nowrap;
}

.drop-strip {
  flex-shrink: 0;
  padding: 10px;
  font-size: var(--yd-font-xs);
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
