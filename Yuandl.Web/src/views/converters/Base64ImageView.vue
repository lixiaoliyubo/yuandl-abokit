<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi, isDomainAvailable } from '@/api/host'
import { CopyDocument, Delete, DocumentChecked, FolderOpened } from '@element-plus/icons-vue'
defineOptions({ name: "utility-base64-image" });

/**
 * 🔴 本页所有面向用户的文案都走 vue-i18n（`$t` / `t`），
 *    词条在 `locales/pages/base64Image.ts` 的 `base64Image` 命名空间下。
 */
const { t } = useI18n()

/**
 * Base64 图片互转
 * ----------------------------------------------------------------------------
 * 两个方向：
 *   · **图片 → Base64**：拖入 / 选文件 / 直接粘贴截图（Ctrl+V），输出可嵌进
 *     HTML/CSS/Markdown 的 data URL 或纯 Base64；
 *   · **Base64 → 图片**：粘贴 data URL 或裸 Base64，实时预览并可另存为文件。
 *
 * 为什么单独成页而不并入「Base64 加密/解密」：
 *   图片场景需要**图片尺寸、原始体积、压缩后体积、MIME 嗅探、DataURL 包裹**
 *   这些额外信息，混在文本编解码页里会把那个页面拖成四不像。
 */
const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const fileBridgeAvailable = computed(() => isDomainAvailable('file'))

/** 当前方向：图片转 Base64 / Base64 转图片 */
const direction = ref<'encode' | 'decode'>('encode')

/** 转换为消息。 */
function toMessage(cause: unknown): string {
  return formatHostError(cause)
}

/** 复制文本。 */
async function copyText(text: string, label = 'Base64'): Promise<void> {
  if (!text) {
    return
  }
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success(t('pages.base64Image.copied', { label }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.base64Image.copyFailed', { msg: toMessage(cause) }))
  }
}

/* -------------------------------------------------------------------------- */
/* 图片 → Base64                                                               */
/* -------------------------------------------------------------------------- */

interface ImageInfo {
  name: string
  mime: string
  /** 原始文件字节数 */
  size: number
  width: number
  height: number
  /** 纯 Base64（不含 data: 前缀） */
  base64: string
  /** data URL 形式 */
  dataUrl: string
}

const imageInfo = ref<ImageInfo | null>(null)
/** 输出形态：data URL 还是裸 Base64 */
const wrapDataUrl = ref(true)
/** 生成 CSS 简写 */
const asCss = ref(false)
const encoding = ref(false)

const outputText = computed(() => {
  const info = imageInfo.value
  if (!info) {
    return ''
  }
  if (asCss.value) {
    return `background-image: url("${info.dataUrl}");`
  }
  return wrapDataUrl.value ? info.dataUrl : info.base64
})

/** Base64 长度膨胀率：Base64 是 4/3，再加 data URL 前缀 */
const expandRatio = computed(() => {
  const info = imageInfo.value
  if (!info) {
    return 0
  }
  return info.size ? info.base64.length / info.size : 0
})

/** 格式化尺寸。 */
function formatSize(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`
  return `${(bytes / 1024 / 1024).toFixed(2)} MB`
}

/** 从 data URL 里取 mime */
function mimeOfDataUrl(dataUrl: string): string {
  const match = /^data:([^;,]+)/.exec(dataUrl)
  return match ? match[1] : 'image/png'
}

/** 读图片尺寸（解码一次拿 naturalWidth/Height） */
function readImageSize(dataUrl: string): Promise<{ width: number; height: number }> {
  return new Promise((resolve) => {
    const img = new Image()
    img.onload = () => resolve({ width: img.naturalWidth, height: img.naturalHeight })
    img.onerror = () => resolve({ width: 0, height: 0 })
    img.src = dataUrl
  })
}

/** 统一的载入入口：拿到 Blob 后转 Base64 */
async function loadBlob(blob: Blob, name: string): Promise<void> {
  encoding.value = true
  try {
    const buffer = await blob.arrayBuffer()
    const bytes = new Uint8Array(buffer)
    // 大文件用分块拼字符串，避免 String.fromCharCode(...bytes) 爆栈
    let binary = ''
    const chunk = 0x8000
    for (let i = 0; i < bytes.length; i += chunk) {
      binary += String.fromCharCode(...bytes.subarray(i, i + chunk))
    }
    const base64 = btoa(binary)
    const mime = blob.type || 'image/png'
    const dataUrl = `data:${mime};base64,${base64}`
    const size = await readImageSize(dataUrl)
    imageInfo.value = {
      name,
      mime,
      size: bytes.length,
      width: size.width,
      height: size.height,
      base64,
      dataUrl,
    }
  } catch (cause: unknown) {
    ElMessage.error(t('pages.base64Image.convertFailed', { msg: toMessage(cause) }))
  } finally {
    encoding.value = false
  }
}

/** 选取图片。 */
async function pickImage(): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning(t('pages.base64Image.notInHost'))
    return
  }
  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.base64Image.pickImageTitle'),
      filter: t('pages.base64Image.pickImageFilter'),
    })
    if (picked.canceled || picked.paths.length === 0) {
      return
    }
    const path = picked.paths[0]
    const base64Result = await hostApi.file.readBase64(path)
    const binary = atob(base64Result.base64)
    const bytes = new Uint8Array(binary.length)
    for (let i = 0; i < binary.length; i++) {
      bytes[i] = binary.charCodeAt(i)
    }
    const ext = path.split('.').pop()?.toLowerCase() ?? 'png'
    const mime = ext === 'jpg' || ext === 'jpeg' ? 'image/jpeg' : `image/${ext === 'svg' ? 'svg+xml' : ext}`
    await loadBlob(new Blob([bytes], { type: mime }), path.split(/[\\/]/).pop() ?? path)
  } catch (cause: unknown) {
    ElMessage.error(t('pages.base64Image.readFailed', { msg: toMessage(cause) }))
  }
}

/** 处理拖入 / 粘贴的 File */
function handleFile(file: File): void {
  if (!file.type.startsWith('image/')) {
    ElMessage.warning(t('pages.base64Image.onlyImage'))
    return
  }
  void loadBlob(file, file.name)
}

/** 响应丢弃事件。 */
function onDrop(event: DragEvent): void {
  const file = event.dataTransfer?.files?.[0]
  if (file) {
    event.preventDefault()
    handleFile(file)
  }
}

/** 响应粘贴事件。 */
function onPaste(event: ClipboardEvent): void {
  const items = event.clipboardData?.items
  if (!items) {
    return
  }
  for (const item of items) {
    if (item.type.startsWith('image/')) {
      const file = item.getAsFile()
      if (file) {
        event.preventDefault()
        handleFile(file)
        return
      }
    }
  }
}

/** 清空图片。 */
function clearImage(): void {
  imageInfo.value = null
}

/* -------------------------------------------------------------------------- */
/* Base64 → 图片                                                               */
/* -------------------------------------------------------------------------- */

const base64Input = ref('')
const decodeError = ref('')

interface DecodedImage {
  dataUrl: string
  mime: string
  size: number
  width: number
  height: number
}

const decoded = ref<DecodedImage | null>(null)

/** 解码 Base64。 */
async function decodeBase64(): Promise<void> {
  decodeError.value = ''
  decoded.value = null
  const raw = base64Input.value.trim()
  if (!raw) {
    return
  }

  // 支持 data URL 与裸 Base64；裸的按 PNG 处理
  let dataUrl = raw
  if (!raw.startsWith('data:')) {
    // 去掉可能夹带的空白/换行
    const cleaned = raw.replace(/\s+/g, '')
    if (!/^[A-Za-z0-9+/=_-]+$/.test(cleaned)) {
      decodeError.value = t('pages.base64Image.invalidBase64')
      return
    }
    // URL-safe Base64 先归一化
    const normalized = cleaned.replace(/-/g, '+').replace(/_/g, '/')
    dataUrl = `data:image/png;base64,${normalized}`
  }

  try {
    const binary = atob(dataUrl.split(',')[1] ?? '')
    const size = await readImageSize(dataUrl)
    if (!size.width) {
      decodeError.value = t('pages.base64Image.notDecodable')
      return
    }
    decoded.value = {
      dataUrl,
      mime: mimeOfDataUrl(dataUrl),
      size: Math.round((binary.length * 3) / 4),
      width: size.width,
      height: size.height,
    }
  } catch (cause: unknown) {
    decodeError.value = t('pages.base64Image.decodeFailed', { msg: toMessage(cause) })
  }
}

/** 另存为图片文件 */
async function saveDecoded(): Promise<void> {
  const target = decoded.value
  if (!target) {
    return
  }
  const ext = target.mime.split('/')[1]?.replace('+xml', '') ?? 'png'
  const fileName = `image.${ext === 'svg' ? 'svg' : ext}`

  if (!fileBridgeAvailable.value) {
    const link = document.createElement('a')
    link.href = target.dataUrl
    link.download = fileName
    link.click()
    return
  }

  try {
    const picked = await hostApi.file.pickSave({
      title: t('pages.base64Image.saveTitle'),
      filter: t('pages.base64Image.saveFilter'),
      fileName,
    })
    if (picked.canceled || !picked.path) {
      return
    }
    // writeBase64 只接受裸 Base64
    const pureBase64 = target.dataUrl.split(',')[1] ?? ''
    await hostApi.file.writeBase64(picked.path, pureBase64)
    ElMessage.success(t('pages.base64Image.saved', { path: picked.path }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.base64Image.saveFailed', { msg: toMessage(cause) }))
  }
}

/** 从剪贴板读图（宿主内走 native.readClipboardImage 才有；否则提示） */
async function pasteImageFromClipboard(): Promise<void> {
  try {
    if (!navigator.clipboard?.read) {
      ElMessage.warning(t('pages.base64Image.clipboardUnsupported'))
      return
    }
    const items = await navigator.clipboard.read()
    for (const item of items) {
      // 🔴 用 `mime` 而不是 `t` 作变量名 —— `t` 已被 useI18n() 占用（遮蔽会导致翻译失效）
      const mime = item.types.find((x) => x.startsWith('image/'))
      if (mime) {
        const blob = await item.getType(mime)
        await loadBlob(blob, 'clipboard')
        return
      }
    }
    ElMessage.warning(t('pages.base64Image.clipboardEmpty'))
  } catch (cause: unknown) {
    ElMessage.warning(t('pages.base64Image.clipboardFailed', { msg: toMessage(cause) }))
  }
}
</script>

<template>
  <div class="b64-image" @drop="onDrop" @dragover.prevent @paste="onPaste" tabindex="0">
    <el-card shadow="never" class="toolbar">
      <div class="toolbar-row">
        <el-radio-group v-model="direction">
          <el-radio-button value="encode">{{ t('pages.base64Image.dirEncode') }}</el-radio-button>
          <el-radio-button value="decode">{{ t('pages.base64Image.dirDecode') }}</el-radio-button>
        </el-radio-group>
      </div>
    </el-card>

    <!-- ==================== 图片 → Base64 ==================== -->
    <template v-if="direction === 'encode'">
      <el-card shadow="never" class="panel">
        <template #header>
          <div class="card-header">
            <span class="card-title">{{ t('pages.base64Image.cardImage') }}</span>
            <span class="card-actions">
              <el-button size="small" :disabled="!fileBridgeAvailable" :icon="FolderOpened" @click="pickImage">
                {{ t('pages.base64Image.pickFile') }}
              </el-button>
              <el-button size="small" text @click="pasteImageFromClipboard">{{ t('pages.base64Image.readClipboard') }}</el-button>
              <el-button size="small" text :disabled="!imageInfo" :icon="Delete" @click="clearImage">{{ t('pages.base64Image.clear') }}</el-button>
            </span>
          </div>
        </template>

        <div v-if="!imageInfo" class="dropzone">
          <div class="dropzone-icon">PNG / JPG / GIF / WebP / SVG / ICO</div>
          <div class="dropzone-text">{{ t('pages.base64Image.dropzoneText') }}</div>
        </div>

        <template v-else>
          <div class="preview-row">
            <img :src="imageInfo.dataUrl" class="preview-img" :alt="t('pages.base64Image.altPreview')" />
            <div class="preview-meta">
              <div class="meta-item">
                <span class="meta-label">{{ t('pages.base64Image.metaFile') }}</span>
                <span class="meta-value">{{ imageInfo.name }}</span>
              </div>
              <div class="meta-item">
                <span class="meta-label">{{ t('pages.base64Image.metaType') }}</span>
                <span class="meta-value mono">{{ imageInfo.mime }}</span>
              </div>
              <div class="meta-item">
                <span class="meta-label">{{ t('pages.base64Image.metaSize') }}</span>
                <span class="meta-value mono">{{ imageInfo.width }} × {{ imageInfo.height }}</span>
              </div>
              <div class="meta-item">
                <span class="meta-label">{{ t('pages.base64Image.metaRawSize') }}</span>
                <span class="meta-value mono">{{ formatSize(imageInfo.size) }}</span>
              </div>
              <div class="meta-item">
                <span class="meta-label">{{ t('pages.base64Image.metaBase64Length') }}</span>
                <span class="meta-value mono">{{ imageInfo.base64.length.toLocaleString() }}</span>
              </div>
              <div class="meta-item">
                <span class="meta-label">{{ t('pages.base64Image.metaRatio') }}</span>
                <span class="meta-value mono">{{ expandRatio.toFixed(2) }}×</span>
              </div>
            </div>
          </div>
        </template>
      </el-card>

      <el-card v-if="imageInfo" shadow="never" class="panel">
        <template #header>
          <div class="card-header">
            <span class="card-title">{{ t('pages.base64Image.cardBase64Output') }}</span>
            <span class="card-actions">
              <el-checkbox v-model="wrapDataUrl">{{ t('pages.base64Image.withDataUrl') }}</el-checkbox>
              <el-checkbox v-model="asCss">{{ t('pages.base64Image.cssShorthand') }}</el-checkbox>
              <el-button size="small" :icon="CopyDocument" @click="copyText(outputText, 'Base64')">{{ t('pages.base64Image.copy') }}</el-button>
            </span>
          </div>
        </template>
        <el-input
          :model-value="outputText"
          type="textarea"
          class="mono"
          :rows="8"
          resize="none"
          readonly
        />
        <div class="hint">
          {{ t('pages.base64Image.outputHint') }}
        </div>
      </el-card>
    </template>

    <!-- ==================== Base64 → 图片 ==================== -->
    <template v-else>
      <el-card shadow="never" class="panel">
        <template #header>
          <div class="card-header">
            <span class="card-title">{{ t('pages.base64Image.cardBase64Input') }}</span>
            <span class="card-actions">
              <el-button size="small" text :icon="Delete" @click="base64Input = ''; decoded = null">{{ t('pages.base64Image.clear') }}</el-button>
            </span>
          </div>
        </template>
        <el-input
          v-model="base64Input"
          type="textarea"
          class="mono"
          :rows="7"
          resize="none"
          :placeholder="t('pages.base64Image.inputPlaceholder')"
          @input="decodeBase64"
        />
        <el-alert
          v-if="decodeError"
          type="error"
          :closable="false"
          show-icon
          :title="decodeError"
        />
      </el-card>

      <el-card v-if="decoded" shadow="never" class="panel">
        <template #header>
          <div class="card-header">
            <span class="card-title">{{ t('pages.base64Image.altPreview') }}</span>
            <span class="card-actions">
              <el-tag size="small" effect="plain mono">{{ decoded.mime }}</el-tag>
              <el-tag size="small" effect="plain mono">
                {{ decoded.width }} × {{ decoded.height }}
              </el-tag>
              <el-tag size="small" effect="plain mono">{{ formatSize(decoded.size) }}</el-tag>
              <el-button size="small" :icon="DocumentChecked" @click="saveDecoded">{{ t('pages.base64Image.saveAsImage') }}</el-button>
            </span>
          </div>
        </template>
        <div class="preview-row">
          <img :src="decoded.dataUrl" class="preview-img" :alt="t('pages.base64Image.altPreview')" />
        </div>
      </el-card>
    </template>
  </div>
</template>

<style scoped lang="scss">
.b64-image {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
  overflow: auto;
}

.toolbar {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 12px 16px;
  }
}

.toolbar-row {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}

.panel {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 10px;
  }
}

.card-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
  min-height: 24px;
}

.card-title {
  font-weight: 600;
}

.card-actions {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.dropzone {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 8px;
  padding: 40px 16px;
  border: 1px dashed var(--el-border-color);
  border-radius: 6px;
  background-color: var(--el-fill-color-lighter);
}

.dropzone-icon {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-color-primary);
}

.dropzone-text {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.preview-row {
  display: flex;
  gap: 16px;
  align-items: flex-start;
}

.preview-img {
  max-width: 320px;
  max-height: 240px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 4px;
  background-image: linear-gradient(45deg, var(--el-fill-color-light) 25%, transparent 25%),
    linear-gradient(-45deg, var(--el-fill-color-light) 25%, transparent 25%),
    linear-gradient(45deg, transparent 75%, var(--el-fill-color-light) 75%),
    linear-gradient(-45deg, transparent 75%, var(--el-fill-color-light) 75%);
  background-size: 12px 12px;
  background-position: 0 0, 0 6px, 6px -6px, -6px 0;
}

.preview-meta {
  display: grid;
  grid-template-columns: 1fr;
  gap: 4px;
  min-width: 200px;
}

.meta-item {
  display: flex;
  gap: 10px;
  font-size: var(--yd-font-xs);
}

.meta-label {
  min-width: 84px;
  color: var(--el-text-color-secondary);
}

.meta-value {
  color: var(--el-text-color-primary);
  word-break: break-all;
}

.hint {
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-secondary);
}

.mono,
.mono :deep(.el-textarea__inner) {
  font-family: Consolas, monospace;
}

.mono :deep(.el-textarea__inner) {
  font-size: var(--yd-font-xs);
  line-height: 1.6;
}
</style>
