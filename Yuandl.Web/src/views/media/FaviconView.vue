<!--
  工具：favicon / PWA 图标（菜单：多媒体）
  路由：/mediaing/favicon
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：hostApi.file、hostApi.native、@/api/bridge
-->

<script setup lang="ts">
/**
 * favicon / PWA 图标生成器 —— 纯前端 Canvas 缩放 + 自写 ICO 打包，图片不出本机。
 *
 * 产出四样东西，一次到位：
 * ① 多尺寸 PNG（16/32/48/96/180/192/256/512，按需勾选）
 * ② 多尺寸 `favicon.ico`（16/32/48 打进一个文件，`encodeIcoMulti`）
 * ③ `manifest` 的 icons 片段
 * ④ HTML 注入片段（link / apple-touch-icon / manifest）
 *
 * ## 留白的用途
 *
 * PWA 的 `maskable` 图标会被系统按不同形状裁剪，图内容必须落在中心安全区内。
 * 留白就是在画布四周留出空边，让内容缩进安全区 —— 所以留白对普通图标也会生效，
 * 这是有意的：一套图只做一次，不要在两种留白间来回切。
 */

import CodeEditor from '@/components/CodeEditor.vue'
import { hostApi, isHostAvailable } from '@/api/host'
import { formatHostError } from '@/api/bridge'
import { bytesToBase64, encodeIcoMulti } from '@/utils/ico'
import { formatBytes } from '@/utils/imageCompress'
import { CopyDocument, Download, FolderOpened, MagicStick } from '@element-plus/icons-vue'

defineOptions({ name: 'mediaing-favicon' })

const { t } = useI18n()

/** 可选的 PNG 尺寸 */
const PNG_SIZES = [16, 32, 48, 96, 180, 192, 256, 512]

/** ICO 可容纳的尺寸（规范上限 256） */
const ICO_SIZES = [16, 24, 32, 48, 64, 128, 256]

/** 留白档位（每边百分比） */
const PADDING_OPTIONS = [0, 10, 20]

/** 源图信息 */
interface SourceImage {
  /** 源图的 objectURL（卸载或换图时需 revoke） */
  url: string
  /** 源图原始宽度（像素） */
  width: number
  /** 源图原始高度（像素） */
  height: number
  /** 源文件字节数 */
  size: number
}

/** 一个输出文件 */
interface IconItem {
  /** 展示用标签（尺寸或 ico 内含尺寸） */
  label: string
  /** 保存时的默认文件名，如 `icon-192.png` / `favicon.ico` */
  fileName: string
  /** 文件字节数，表格里按 B/KB 展示 */
  bytes: number
  /** 文件内容，保存到磁盘时转 Base64 */
  blob: Blob
  /** 预览用的 objectURL（重新生成时需 revoke） */
  url: string
  /** 预览用的像素尺寸 */
  previewSize: number
}

/** 源图 */
const source = ref<SourceImage | null>(null)

/** 勾选的 PNG 尺寸 */
const pngSizes = ref<number[]>([16, 32, 180, 192, 512])

/** 勾选的 ICO 内含尺寸 */
const icoSizes = ref<number[]>([16, 32, 48])

/** 每边留白百分比 */
const padding = ref(0)

/** 底色 */
const background = ref<'transparent' | 'white'>('transparent')

/** 资源路径前缀 */
const prefix = ref('/icons/')

/** 生成结果 */
const results = ref<IconItem[]>([])

/** 生成中 */
const busy = ref(false)

/** 保存中 */
const saving = ref(false)

/**
 * 最近一次保存到的目录。
 *
 * 🔴 生成结果只存在内存（Blob），不落盘 —— 用户看到表格却不知道文件在哪，
 *    所以保存成功时记下目录，结果卡片里给一个「打开文件夹」按钮直达。
 */
const lastSavedDir = ref('')

/** 拖拽悬停 */
const dragging = ref(false)

/** 当前代码片段 */
const activeCode = ref<'manifest' | 'html'>('manifest')

/** 规范化后的路径前缀（保证 `/` 开头、`/` 结尾） */
const assetPrefix = computed(() => {
  let value = prefix.value.trim()
  if (value.length === 0) {
    return '/'
  }
  if (!value.startsWith('/')) {
    value = `/${value}`
  }
  if (!value.endsWith('/')) {
    value = `${value}/`
  }
  return value
})

/** PNG 结果（按尺寸升序，manifest 片段要用） */
const pngItems = computed(() =>
  results.value
    .filter((item) => item.fileName.endsWith('.png'))
    .sort((left, right) => left.previewSize - right.previewSize),
)

/** manifest 的 icons 片段 */
const manifestText = computed(() => {
  const icons = pngItems.value.map((item) => {
    const entry: Record<string, string> = {
      src: `${assetPrefix.value}${item.fileName}`,
      sizes: `${item.previewSize}x${item.previewSize}`,
      type: 'image/png',
    }
    // 留白 > 0 的 512 图才适合声明 maskable（有安全区才不会被裁掉内容）
    if (item.previewSize === 512 && padding.value > 0) {
      entry.purpose = 'any maskable'
    }
    return entry
  })
  return JSON.stringify({ icons }, null, 2)
})

/** HTML 注入片段 */
const htmlText = computed(() => {
  const lines: string[] = []
  if (results.value.some((item) => item.fileName === 'favicon.ico')) {
    lines.push('<link rel="icon" href="/favicon.ico" sizes="any">')
  }
  for (const size of [16, 32]) {
    if (pngSizes.value.includes(size)) {
      lines.push(
        `<link rel="icon" type="image/png" sizes="${size}x${size}" href="${assetPrefix.value}icon-${size}.png">`,
      )
    }
  }
  if (pngSizes.value.includes(180)) {
    lines.push(
      `<link rel="apple-touch-icon" sizes="180x180" href="${assetPrefix.value}icon-180.png">`,
    )
  }
  lines.push('<link rel="manifest" href="/site.webmanifest">')
  return lines.join('\n')
})

/** 当前展示的代码 */
const codeText = computed(() => (activeCode.value === 'manifest' ? manifestText.value : htmlText.value))

/** 代码高亮语言 */
const codeLanguage = computed(() => (activeCode.value === 'manifest' ? ('json' as const) : ('xml' as const)))

/** 解码图片 */
async function loadImage(url: string): Promise<HTMLImageElement> {
  const image = new Image()
  image.src = url
  await image.decode()
  return image
}

/**
 * 把源图渲染成指定尺寸的 PNG。
 *
 * 两侧留白 = `padding%`，内容按剩余区域等比缩放到中心（不拉伸变形）。
 */
async function renderPng(
  image: HTMLImageElement,
  size: number,
): Promise<{ blob: Blob; png: Uint8Array<ArrayBuffer> }> {
  const canvas = document.createElement('canvas')
  canvas.width = size
  canvas.height = size

  const context = canvas.getContext('2d')
  if (!context) {
    throw new Error(t('pages.favicon.canvasFailed'))
  }

  if (background.value === 'white') {
    context.fillStyle = 'white'
    context.fillRect(0, 0, size, size)
  }

  const ratio = padding.value / 100
  const inner = Math.max(1, Math.round(size * (1 - ratio * 2)))
  const offset = (size - inner) / 2

  context.imageSmoothingEnabled = true
  context.imageSmoothingQuality = 'high'
  context.drawImage(image, offset, offset, inner, inner)

  const blob = await new Promise<Blob>((resolve, reject) => {
    canvas.toBlob((value) => {
      if (value) {
        resolve(value)
      } else {
        reject(new Error(t('pages.favicon.canvasFailed')))
      }
    }, 'image/png')
  })

  return { blob, png: new Uint8Array(await blob.arrayBuffer()) }
}

/**
 * 把异常翻成当前语言的文案。
 *
 * 🔴 `utils/ico.ts` 抛的是**词条 key**（`pages.favicon.errNoSizes`），
 *    直接用 `formatHostError` 会把 key 原样显示在界面上。
 */
function errorText(error: unknown): string {
  const raw = error instanceof Error ? error.message : ''
  if (raw.startsWith('pages.')) {
    return t(raw)
  }
  return formatHostError(error)
}

/** 释放结果占用的 objectURL */
function releaseResults(): void {
  for (const item of results.value) {
    URL.revokeObjectURL(item.url)
  }
  results.value = []
}

/** 释放源图占用的 objectURL */
function releaseSource(): void {
  if (source.value) {
    URL.revokeObjectURL(source.value.url)
    source.value = null
  }
}

/** 生成全部图标 */
async function run(): Promise<void> {
  if (!source.value || busy.value) {
    return
  }
  const current = source.value
  busy.value = true
  releaseResults()

  try {
    const image = await loadImage(current.url)

    for (const size of [...pngSizes.value].sort((left, right) => left - right)) {
      const { blob } = await renderPng(image, size)
      results.value.push({
        label: `${size}×${size}`,
        fileName: `icon-${size}.png`,
        bytes: blob.size,
        blob,
        url: URL.createObjectURL(blob),
        previewSize: size,
      })
    }

    const icoSizesSorted = [...icoSizes.value].sort((left, right) => left - right)
    if (icoSizesSorted.length > 0) {
      const entries: { size: number; png: Uint8Array }[] = []
      for (const size of icoSizesSorted) {
        const { png } = await renderPng(image, size)
        entries.push({ size, png })
      }
      const ico = encodeIcoMulti(entries)
      const blob = new Blob([ico], { type: 'image/x-icon' })
      results.value.push({
        label: `ico ${icoSizesSorted.join('/')}`,
        fileName: 'favicon.ico',
        bytes: blob.size,
        blob,
        url: URL.createObjectURL(blob),
        previewSize: 48,
      })
    }
  } catch (error: unknown) {
    ElMessage.error(t('pages.favicon.readFailed', { msg: errorText(error) }))
  } finally {
    busy.value = false
    // 生成结果只在内存里 —— 明说数量与「下一步要保存」，否则用户不知道文件去哪了
    if (results.value.length > 0) {
      ElMessage.success(t('pages.favicon.generatedTip', { count: results.value.length }))
    }
  }
}

/** 接收一个文件（选择 / 拖拽 / 宿主对话框共用） */
async function acceptFile(file: File): Promise<void> {
  if (!file.type.startsWith('image/')) {
    ElMessage.warning(t('pages.favicon.notImage'))
    return
  }

  releaseSource()
  releaseResults()

  const url = URL.createObjectURL(file)
  try {
    const image = await loadImage(url)
    source.value = {
      url,
      width: image.naturalWidth,
      height: image.naturalHeight,
      size: file.size,
    }
    await run()
  } catch (error: unknown) {
    URL.revokeObjectURL(url)
    ElMessage.error(t('pages.favicon.readFailed', { msg: errorText(error) }))
  }
}

/** 本地选择文件 */
function onPick(event: Event): void {
  const input = event.target as HTMLInputElement
  const file = input.files?.[0]
  if (file) {
    void acceptFile(file)
  }
  input.value = ''
}

/** 拖拽投放 */
function onDrop(event: DragEvent): void {
  dragging.value = false
  const file = event.dataTransfer?.files?.[0]
  if (file) {
    void acceptFile(file)
  }
}

/** 从系统对话框选图 */
async function pickFromSystem(): Promise<void> {
  if (!isHostAvailable()) {
    document.getElementById('favicon-input')?.click()
    return
  }
  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.favicon.pickImage'),
      filter: t('pages.favicon.filterOpen'),
    })
    const path = picked.paths?.[0]
    if (picked.canceled || !path) {
      return
    }
    const read = await hostApi.file.readBase64(path)
    const mime = read.mimeType || 'image/png'
    const binary = atob(read.base64)
    const bytes = new Uint8Array(binary.length)
    for (let index = 0; index < binary.length; index += 1) {
      bytes[index] = binary.charCodeAt(index)
    }
    const name = path.split(/[\\/]/).pop() ?? 'image'
    await acceptFile(new File([bytes], name, { type: mime }))
  } catch (error: unknown) {
    ElMessage.error(t('pages.favicon.readFailed', { msg: errorText(error) }))
  }
}

/** Blob → Base64 */
async function blobToBase64(blob: Blob): Promise<string> {
  return bytesToBase64(new Uint8Array(await blob.arrayBuffer()))
}

/** 浏览器下载（非桌面端降级） */
function browserDownload(item: { url: string; fileName: string }): void {
  const link = document.createElement('a')
  link.href = item.url
  link.download = item.fileName
  link.click()
}

/** 保存单个文件 */
async function saveOne(item: IconItem): Promise<void> {
  if (!isHostAvailable()) {
    browserDownload(item)
    return
  }
  try {
    const picked = await hostApi.file.pickSave({
      title: t('pages.favicon.saveTitleOne'),
      fileName: item.fileName,
      filter: t('pages.favicon.filterImages'),
    })
    if (!picked?.path) {
      return
    }
    await hostApi.file.writeBase64(picked.path, await blobToBase64(item.blob))
    lastSavedDir.value = picked.path.replace(/[\\/][^\\/]+$/, '')
    ElMessage.success(t('pages.favicon.savedOne', { path: picked.path }))
  } catch (error: unknown) {
    ElMessage.error(t('pages.favicon.saveFailed', { msg: errorText(error) }))
  }
}

/** 全部保存到一个文件夹（图标 + ico + manifest 片段） */
async function saveAll(): Promise<void> {
  if (results.value.length === 0 || saving.value) {
    return
  }
  if (!isHostAvailable()) {
    for (const item of results.value) {
      browserDownload(item)
    }
    return
  }

  saving.value = true
  try {
    const folder = await hostApi.file.pickFolder({ title: t('pages.favicon.pickFolder') })
    if (!folder?.path) {
      return
    }
    for (const item of results.value) {
      await hostApi.file.writeBase64(
        `${folder.path}/${item.fileName}`,
        await blobToBase64(item.blob),
      )
    }
    // manifest 片段单独落一个文件，方便直接并入已有的 site.webmanifest
    await hostApi.file.writeText(
      `${folder.path}/${t('pages.favicon.manifestFileName')}`,
      `${manifestText.value}\n`,
    )
    lastSavedDir.value = folder.path
    ElMessage.success(
      t('pages.favicon.savedAll', { count: results.value.length + 1, path: folder.path }),
    )
  } catch (error: unknown) {
    ElMessage.error(t('pages.favicon.saveFailed', { msg: errorText(error) }))
  } finally {
    saving.value = false
  }
}

/** 在资源管理器中打开最近一次保存的目录 */
async function openLastDir(): Promise<void> {
  if (!lastSavedDir.value) {
    return
  }
  if (!isHostAvailable()) {
    ElMessage.warning(t('pages.favicon.openFolderNoHost'))
    return
  }
  try {
    await hostApi.native.openPath(lastSavedDir.value)
  } catch (error: unknown) {
    ElMessage.error(formatHostError(error))
  }
}

/** 复制代码片段 */
async function copy(): Promise<void> {  try {
    await navigator.clipboard.writeText(codeText.value)
    ElMessage.success(t('pages.favicon.copied'))
  } catch (error: unknown) {
    ElMessage.error(
      t('pages.favicon.copyFailed', {
        msg: error instanceof Error ? error.message : String(error),
      }),
    )
  }
}

/** 卸载时释放 objectURL */
onBeforeUnmount(() => {
  releaseResults()
  releaseSource()
})
</script>

<template>
  <div class="favicon-page">
    <el-card shadow="never" class="panel">
      <div class="source-row">
        <div
          class="preview-box"
          :class="{ dragging }"
          @dragover.prevent="dragging = true"
          @dragleave.prevent="dragging = false"
          @drop.prevent="onDrop"
        >
          <img v-if="source" :src="source.url" class="thumb" alt="" />
          <div v-else class="drop-hint">{{ t('pages.favicon.dropHint') }}</div>
          <input id="favicon-input" type="file" accept="image/*" hidden @change="onPick" />
        </div>

        <div class="source-meta">
          <div class="meta-line">
            <span class="label">{{ t('pages.favicon.originalSize') }}</span>
            <span v-if="source" class="value">
              {{ source.width }} × {{ source.height }} · {{ formatBytes(source.size) }}
            </span>
            <span v-else class="value muted">{{ t('pages.favicon.noImage') }}</span>
          </div>

          <div class="meta-actions">
            <el-button size="small" :icon="FolderOpened" @click="pickFromSystem">
              {{ source ? t('pages.favicon.changeImage') : t('pages.favicon.pickImage') }}
            </el-button>
            <el-button
              type="primary"
              size="small"
              :loading="busy"
              :disabled="!source"
              :icon="MagicStick"
              @click="run"
            >
              {{ busy ? t('pages.favicon.regenerating') : t('pages.favicon.generate') }}
            </el-button>
          </div>

          <div class="field-row">
            <span class="label">{{ t('pages.favicon.prefixLabel') }}</span>
            <el-input v-model="prefix" class="prefix-input" />
          </div>
          <div class="hint">{{ t('pages.favicon.prefixHint') }}</div>
        </div>
      </div>

      <div class="options">
        <div class="option-block">
          <span class="label">{{ t('pages.favicon.sizesLabel') }}</span>
          <el-checkbox-group v-model="pngSizes" class="check-group">
            <el-checkbox v-for="size in PNG_SIZES" :key="size" :value="size">
              {{ size }}
            </el-checkbox>
          </el-checkbox-group>
          <div class="hint">{{ t('pages.favicon.sizesHint') }}</div>
        </div>

        <div class="option-block">
          <span class="label">{{ t('pages.favicon.icoLabel') }}</span>
          <el-checkbox-group v-model="icoSizes" class="check-group">
            <el-checkbox v-for="size in ICO_SIZES" :key="size" :value="size">
              {{ size }}
            </el-checkbox>
          </el-checkbox-group>
          <div class="hint">{{ t('pages.favicon.icoHint') }}</div>
        </div>

        <div class="option-block">
          <span class="label">{{ t('pages.favicon.paddingLabel') }}</span>
          <el-radio-group v-model="padding">
            <el-radio-button v-for="item in PADDING_OPTIONS" :key="item" :value="item">
              {{ item }}%
            </el-radio-button>
          </el-radio-group>
          <div class="hint">{{ t('pages.favicon.paddingHint') }}</div>
        </div>

        <div class="option-block">
          <span class="label">{{ t('pages.favicon.backgroundLabel') }}</span>
          <el-radio-group v-model="background">
            <el-radio-button value="transparent">
              {{ t('pages.favicon.backgroundTransparent') }}
            </el-radio-button>
            <el-radio-button value="white">
              {{ t('pages.favicon.backgroundWhite') }}
            </el-radio-button>
          </el-radio-group>
          <div class="hint">{{ t('pages.favicon.backgroundHint') }}</div>
        </div>
      </div>
    </el-card>

    <div class="body-grid">
      <el-card shadow="never" class="result-card">
        <template #header>
          <div class="card-head">
            <span class="card-title">{{ t('pages.favicon.results') }}</span>
            <span class="card-count">{{ results.length }}</span>
            <span v-if="lastSavedDir" class="card-saved" :title="lastSavedDir">
              {{ t('pages.favicon.savedTo', { path: lastSavedDir }) }}
            </span>
            <el-button
              v-if="lastSavedDir"
              size="small"
              :icon="FolderOpened"
              class="head-action"
              @click="openLastDir"
            >
              {{ t('pages.favicon.openFolder') }}
            </el-button>
            <el-button
              size="small"
              :icon="Download"
              class="head-action"
              :loading="saving"
              :disabled="results.length === 0"
              @click="saveAll"
            >
              {{ saving ? t('pages.favicon.saving') : t('pages.favicon.downloadAll') }}
            </el-button>
          </div>
        </template>

        <el-empty
          v-if="results.length === 0"
          :description="t('pages.favicon.emptyResults')"
          :image-size="60"
          class="empty"
        />
        <el-table v-else :data="results" size="small" class="result-table">
          <el-table-column :label="t('pages.favicon.colSize')" width="120">
            <template #default="{ row }">{{ row.label }}</template>
          </el-table-column>
          <el-table-column :label="t('pages.favicon.colFile')" min-width="120">
            <template #default="{ row }">
              <span class="mono">{{ row.fileName }}</span>
            </template>
          </el-table-column>
          <el-table-column :label="t('pages.favicon.colBytes')" width="90">
            <template #default="{ row }">{{ formatBytes(row.bytes) }}</template>
          </el-table-column>
          <el-table-column :label="t('pages.favicon.colPreview')" width="80">
            <template #default="{ row }">
              <span class="icon-preview">
                <img :src="row.url" alt="" />
              </span>
            </template>
          </el-table-column>
          <el-table-column width="80" align="right">
            <template #default="{ row }">
              <el-button link type="primary" size="small" :icon="Download" @click="saveOne(row)">
                {{ t('pages.favicon.download') }}
              </el-button>
            </template>
          </el-table-column>
        </el-table>
      </el-card>

      <el-card shadow="never" class="code-card">
        <template #header>
          <div class="card-head">
            <span class="card-title">{{ t('pages.favicon.codeTitle') }}</span>
            <el-radio-group v-model="activeCode" class="code-tabs">
              <el-radio-button value="manifest">manifest</el-radio-button>
              <el-radio-button value="html">HTML</el-radio-button>
            </el-radio-group>
            <el-button
              size="small"
              class="head-action"
              :disabled="codeText.length === 0"
              :icon="CopyDocument"
              @click="copy"
            >
              {{ t('pages.favicon.copy') }}
            </el-button>
          </div>
        </template>

        <div class="editor-wrap">
          <CodeEditor :model-value="codeText" :language="codeLanguage" readonly />
        </div>
      </el-card>
    </div>

    <div class="note">
      <span class="note-title">{{ t('pages.favicon.noteTitle') }}</span>
      <ul class="note-list">
        <li>{{ t('pages.favicon.notePadding') }}</li>
        <li>{{ t('pages.favicon.noteIco') }}</li>
        <li>{{ t('pages.favicon.noteManifest') }}</li>
        <li>{{ t('pages.favicon.notePath') }}</li>
      </ul>
    </div>
  </div>
</template>

<style scoped lang="scss">
.favicon-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.panel {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 10px 16px 12px;
  }
}

.source-row {
  display: flex;
  gap: 16px;
  min-width: 0;
}

.preview-box {
  flex-shrink: 0;
  display: flex;
  align-items: center;
  justify-content: center;
  width: 120px;
  height: 120px;
  border: 1px dashed var(--el-border-color);
  border-radius: 6px;
  background: var(--el-fill-color-lighter);
  overflow: hidden;

  &.dragging {
    border-color: var(--el-color-primary);
    background: var(--el-color-primary-light-9);
  }
}

.thumb {
  max-width: 100%;
  max-height: 100%;
  object-fit: contain;
}

.drop-hint {
  padding: 8px;
  font-size: var(--ydl-font-xs);
  line-height: 1.6;
  text-align: center;
  color: var(--el-text-color-secondary);
}

.source-meta {
  flex: 1;
  min-width: 0;
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.meta-line {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 0;
}

.meta-actions {
  display: flex;
  gap: 8px;
  margin: 2px 0;
}

.field-row {
  display: flex;
  align-items: center;
  gap: 8px 10px;
}

.prefix-input {
  max-width: 200px;
}

.label {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
  white-space: nowrap;
}

.value {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-regular);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.muted {
  color: var(--el-text-color-placeholder);
}

.mono {
  font-family: var(--ydl-font-mono);
  font-size: var(--ydl-font-xs);
}

.hint {
  margin-top: 4px;
  font-size: var(--ydl-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-secondary);
}

.options {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(220px, 1fr));
  gap: 10px 24px;
  margin-top: 10px;
  padding-top: 8px;
  border-top: 1px solid var(--el-border-color-lighter);
}

.option-block {
  display: flex;
  flex-direction: column;
  gap: 4px;
  min-width: 0;
}

.check-group {
  display: flex;
  flex-wrap: wrap;
  gap: 2px 10px;
}

.body-grid {
  flex: 1;
  min-height: 0;
  display: grid;
  grid-template-columns: minmax(0, 1fr) minmax(0, 1fr);
  gap: 12px;
}

.result-card,
.code-card {
  display: flex;
  flex-direction: column;
  min-height: 0;

  :deep(.el-card__header) {
    padding: 6px 16px;
  }

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    overflow: auto;
    padding: 6px 16px 8px;
  }
}

.code-card :deep(.el-card__body) {
  display: flex;
  flex-direction: column;
  overflow: hidden;
}

.card-head {
  display: flex;
  align-items: center;
  gap: 10px;
}

/* 已保存目录：单行省略，完整路径走 title 提示，不挤压右侧按钮 */
.card-saved {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  text-align: right;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.card-title {
  font-size: var(--ydl-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.card-count {
  padding: 0 7px;
  border-radius: 8px;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
  background: var(--el-fill-color);
}

.head-action {
  margin-left: auto;
}

.code-tabs {
  margin-left: auto;
}

.result-table {
  width: 100%;

  :deep(.el-table__cell) {
    padding: 3px 0;
  }
}

.icon-preview {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 32px;
  height: 32px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 4px;
  background: var(--el-fill-color-lighter);

  img {
    max-width: 26px;
    max-height: 26px;
    object-fit: contain;
  }
}

.empty {
  padding: 8px 0;
}

.editor-wrap {
  flex: 1;
  min-height: 120px;
  min-width: 0;
}

.note {
  flex-shrink: 0;
  display: flex;
  flex-direction: column;
  gap: 4px;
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
