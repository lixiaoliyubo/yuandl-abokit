<!--
  工具：响应式图片 srcset（菜单：多媒体）
  路由：/mediaing/srcset
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：hostApi.file、@/api/bridge
-->

<script setup lang="ts">
/**
 * 响应式图片 srcset 生成器 —— 纯前端 Canvas 缩放，图片不出本机。
 *
 * 三块：源图与参数、生成结果表、代码片段。
 *
 * ## 几个必须做对的地方
 *
 * 1. **不放大小图**：档位过滤到「不超过原图宽度」，否则 `<img>` 拿去 1920 的结果
 *    其实是把 800 宽的图放大，文件更大还更糊。
 * 2. **JPEG 先铺白底**：canvas 默认透明，`toBlob('image/jpeg')` 会把透明压成黑。
 * 3. **文件名带宽度**：`photo-768.webp` 这种命名让 CDN 缓存与人工排查都省事；
 *    srcset 里的 URL 必须与保存下来的文件名一致，否则上线就是 404。
 */

import CodeEditor from '@/components/CodeEditor.vue'
import { hostApi, isHostAvailable } from '@/api/host'
import { formatHostError } from '@/api/bridge'
import { bytesToBase64 } from '@/utils/ico'
import { formatBytes } from '@/utils/imageCompress'
import { CopyDocument, Download, MagicStick } from '@element-plus/icons-vue'

defineOptions({ name: 'mediaing-srcset' })

const { t } = useI18n()

/** 可选宽度档位（覆盖移动端到 2K 屏的常见断点） */
const ALL_WIDTHS = [320, 480, 640, 768, 1024, 1280, 1536, 1920, 2560]

/** 输出格式 */
type OutputFormat = 'webp' | 'jpeg' | 'png' | 'original'

/** 源图信息 */
interface SourceImage {
  /** 原始 File 对象（读取 MIME 与字节数用） */
  file: File
  /** 由 File 创建的 objectURL，供预览与 canvas 解码；换图/卸载时必须 revoke */
  url: string
  /** 原始像素宽度（`naturalWidth`），同时是档位过滤与「不放大」的上限 */
  width: number
  /** 原始像素高度（`naturalHeight`），缩放时按它算等比高度 */
  height: number
  /** 原始文件字节数，仅用于展示 */
  size: number
  /** 不含扩展名的文件名（输出文件名以它开头） */
  baseName: string
}

/** 一档生成结果 */
interface SrcsetItem {
  /** 该档实际输出宽度（已钳制到不超过原图宽度），对应 srcset 描述符里的 `Nw` */
  width: number
  /** 按原图比例算出的输出高度，至少 1 像素 */
  height: number
  /** 编码后的字节数，用于展示与对比体积 */
  bytes: number
  /** 输出 Blob 的 objectURL，预览用；替换结果或卸载时 revoke */
  url: string
  /** 编码后的图片数据，保存到磁盘时转 Base64 写入 */
  blob: Blob
  /** 落盘文件名，形如 `photo-768.webp`；srcset 里的 URL 必须与之完全一致 */
  fileName: string
}

/** 源图 */
const source = ref<SourceImage | null>(null)

/** 选中的宽度档位 */
const selectedWidths = ref<number[]>([])

/** 输出格式 */
const format = ref<OutputFormat>('webp')

/** 质量（仅 JPEG / WebP） */
const quality = ref(82)

/** sizes 属性（可编辑，直接进代码片段） */
const sizes = ref('(max-width: 768px) 100vw, 768px')

/** 生成结果（按宽度升序） */
const results = ref<SrcsetItem[]>([])

/** 生成中 */
const busy = ref(false)

/** 保存中 */
const saving = ref(false)

/** 拖拽悬停 */
const dragging = ref(false)

/** 代码片段切换项 */
type CodeTab = 'srcset' | 'img' | 'picture'

/** 当前代码片段 */
const activeCode = ref<CodeTab>('srcset')

/** 当前可用的宽度档位（不超过原图宽度） */
const usableWidths = computed<number[]>(() => {
  if (!source.value) {
    return []
  }
  const list = ALL_WIDTHS.filter((width) => width <= source.value!.width)
  // 原图比最小档还窄：至少给它一档（原宽），否则一个选项都没有
  return list.length > 0 ? list : [source.value.width]
})

/** 最大的一档（`<img src>` 用它兜底） */
const largest = computed<SrcsetItem | null>(() => results.value[results.value.length - 1] ?? null)

/** srcset 属性值 */
const srcsetText = computed(() =>
  results.value.map((item) => `${item.fileName} ${item.width}w`).join(', '),
)

/** `<img>` 片段 */
const imgSnippet = computed(() => {
  const fallback = largest.value
  if (!fallback || !source.value) {
    return ''
  }
  return [
    '<img',
    `  src="${fallback.fileName}"`,
    `  srcset="${srcsetText.value}"`,
    `  sizes="${sizes.value}"`,
    `  width="${source.value.width}"`,
    `  height="${source.value.height}"`,
    '  alt=""',
    '  loading="lazy"',
    '  decoding="async"',
    '>',
  ].join('\n')
})

/** `<picture>` 片段（含同格式 source + img 兜底） */
const pictureSnippet = computed(() => {
  const fallback = largest.value
  if (!fallback || !source.value) {
    return ''
  }
  return [
    '<picture>',
    '  <source',
    `    type="${mimeLabel.value}"`,
    `    srcset="${srcsetText.value}"`,
    `    sizes="${sizes.value}"`,
    '  >',
    `  <img src="${fallback.fileName}" width="${source.value.width}" height="${source.value.height}" alt="" loading="lazy" decoding="async">`,
    '</picture>',
  ].join('\n')
})

/** 片段里声明的 MIME（与输出格式一致） */
const mimeLabel = computed(() => resolveMime())

/** 质量滑块是否可用（PNG 无损，原格式为 PNG 时同样无效） */
const qualityDisabled = computed(
  () => format.value === 'png' || (format.value === 'original' && resolveMime() === 'image/png'),
)

/** 当前展示的代码 */
const codeText = computed(() => {
  if (activeCode.value === 'srcset') {
    return srcsetText.value
  }
  return activeCode.value === 'img' ? imgSnippet.value : pictureSnippet.value
})

/** 代码高亮语言：srcset 是纯文本，两个片段是 HTML（用 xml 语言包） */
const codeLanguage = computed(() => (activeCode.value === 'srcset' ? null : ('xml' as const)))

/** 解码图片（`<img>` 而非 `createImageBitmap`：BMP 等格式的覆盖更一致） */
async function loadImage(url: string): Promise<HTMLImageElement> {
  const image = new Image()
  image.src = url
  await image.decode()
  return image
}

/** 由路径/文件名取不含扩展名的部分 */
function baseNameOf(name: string): string {
  const dot = name.lastIndexOf('.')
  return dot > 0 ? name.slice(0, dot) : name
}

/** 决定输出 MIME */
function resolveMime(): string {
  if (format.value === 'original') {
    const type = source.value?.file.type ?? ''
    return ['image/jpeg', 'image/png', 'image/webp'].includes(type) ? type : 'image/png'
  }
  if (format.value === 'jpeg') {
    return 'image/jpeg'
  }
  return format.value === 'png' ? 'image/png' : 'image/webp'
}

/** 由 MIME 取扩展名（`image/jpeg` → `jpg`） */
function extensionFor(mime: string): string {
  if (mime === 'image/jpeg') {
    return 'jpg'
  }
  return mime === 'image/webp' ? 'webp' : 'png'
}

/** 缩放并编码 */
async function render(
  image: HTMLImageElement,
  width: number,
  height: number,
  mime: string,
): Promise<Blob> {
  const canvas = document.createElement('canvas')
  canvas.width = width
  canvas.height = height

  const context = canvas.getContext('2d')
  if (!context) {
    throw new Error(t('pages.srcset.canvasFailed'))
  }

  context.imageSmoothingEnabled = true
  context.imageSmoothingQuality = 'high'

  // 🔴 JPEG 没有 alpha 通道，不铺底色透明区会变黑
  if (mime === 'image/jpeg') {
    context.fillStyle = 'white'
    context.fillRect(0, 0, width, height)
  }

  context.drawImage(image, 0, 0, width, height)

  return await new Promise<Blob>((resolve, reject) => {
    canvas.toBlob(
      (blob) => {
        if (blob) {
          resolve(blob)
        } else {
          reject(new Error('pages.srcset.canvasFailed'))
        }
      },
      mime,
      quality.value / 100,
    )
  })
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

/** 按当前档位重新生成 */
async function run(): Promise<void> {
  if (!source.value || busy.value) {
    return
  }
  const current = source.value
  busy.value = true
  releaseResults()

  try {
    const image = await loadImage(current.url)
    const mime = resolveMime()
    const extension = extensionFor(mime)
    const widths = [...selectedWidths.value].sort((left, right) => left - right)

    for (const width of widths) {
      // 双保险：勾选后原图被换掉时，档位可能超过当前原图宽度
      const target = Math.min(width, current.width)
      const height = Math.max(1, Math.round((current.height * target) / current.width))
      const blob = await render(image, target, height, mime)
      results.value.push({
        width: target,
        height,
        bytes: blob.size,
        url: URL.createObjectURL(blob),
        blob,
        fileName: `${current.baseName}-${target}.${extension}`,
      })
    }
  } catch (error: unknown) {
    ElMessage.error(
      t('pages.srcset.readFailed', { msg: formatHostError(error) }),
    )
  } finally {
    busy.value = false
  }
}

/** 接收一个文件（选择 / 拖拽 / 宿主对话框共用） */
async function acceptFile(file: File): Promise<void> {
  if (!file.type.startsWith('image/')) {
    ElMessage.warning(t('pages.srcset.notImage'))
    return
  }

  releaseSource()
  releaseResults()

  const url = URL.createObjectURL(file)
  try {
    const image = await loadImage(url)
    source.value = {
      file,
      url,
      width: image.naturalWidth,
      height: image.naturalHeight,
      size: file.size,
      baseName: baseNameOf(file.name),
    }
    selectedWidths.value = ALL_WIDTHS.filter((width) => width <= image.naturalWidth)
    if (selectedWidths.value.length === 0) {
      selectedWidths.value = [image.naturalWidth]
    }
    await run()
  } catch (error: unknown) {
    URL.revokeObjectURL(url)
    ElMessage.error(
      t('pages.srcset.readFailed', { msg: formatHostError(error) }),
    )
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

/** 从系统对话框选图（桌面端；读回来再交给 canvas） */
async function pickFromSystem(): Promise<void> {
  if (!isHostAvailable()) {
    // 降级：点隐藏的 file input
    document.getElementById('srcset-input')?.click()
    return
  }
  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.srcset.pickImage'),
      filter: t('pages.srcset.filterImages'),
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
    ElMessage.error(
      t('pages.srcset.readFailed', { msg: formatHostError(error) }),
    )
  }
}

/** Blob → Base64（宿主写二进制只收 Base64） */
async function blobToBase64(blob: Blob): Promise<string> {
  return bytesToBase64(new Uint8Array(await blob.arrayBuffer()))
}

/** 浏览器下载（非桌面端降级） */
function browserDownload(item: SrcsetItem): void {
  const link = document.createElement('a')
  link.href = item.url
  link.download = item.fileName
  link.click()
}

/** 保存单档 */
async function saveOne(item: SrcsetItem): Promise<void> {
  if (!isHostAvailable()) {
    browserDownload(item)
    return
  }
  try {
    const picked = await hostApi.file.pickSave({
      title: t('pages.srcset.saveTitleOne'),
      fileName: item.fileName,
      filter: t('pages.srcset.filterImages'),
    })
    if (!picked?.path) {
      return
    }
    await hostApi.file.writeBase64(picked.path, await blobToBase64(item.blob))
    ElMessage.success(t('pages.srcset.savedOne', { path: picked.path }))
  } catch (error: unknown) {
    ElMessage.error(t('pages.srcset.saveFailed', { msg: formatHostError(error) }))
  }
}

/** 全部保存到一个文件夹（逐张写，命名与 srcset 里的 URL 一致） */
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
    const folder = await hostApi.file.pickFolder({ title: t('pages.srcset.pickFolder') })
    if (!folder?.path) {
      return
    }
    for (const item of results.value) {
      await hostApi.file.writeBase64(
        `${folder.path}/${item.fileName}`,
        await blobToBase64(item.blob),
      )
    }
    ElMessage.success(
      t('pages.srcset.savedAll', { count: results.value.length, path: folder.path }),
    )
  } catch (error: unknown) {
    ElMessage.error(t('pages.srcset.saveFailed', { msg: formatHostError(error) }))
  } finally {
    saving.value = false
  }
}

/** 复制代码片段 */
async function copy(): Promise<void> {
  try {
    await navigator.clipboard.writeText(codeText.value)
    ElMessage.success(t('pages.srcset.copied'))
  } catch (error: unknown) {
    ElMessage.error(
      t('pages.srcset.copyFailed', {
        msg: error instanceof Error ? error.message : String(error),
      }),
    )
  }
}

/** 字节数 → 可读大小（复用压缩页的同名工具，避免两套阈值算法不一致） */
const readableBytes = formatBytes

/** 卸载时释放所有 objectURL */
onBeforeUnmount(() => {
  releaseResults()
  releaseSource()
})
</script>

<template>
  <div class="srcset-page">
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
          <div v-else class="drop-hint">{{ t('pages.srcset.dropHint') }}</div>
          <input id="srcset-input" type="file" accept="image/*" hidden @change="onPick" />
        </div>

        <div class="source-meta">
          <div class="meta-line">
            <span class="label">{{ t('pages.srcset.originalSize') }}</span>
            <span v-if="source" class="value">
              {{ source.width }} × {{ source.height }} · {{ readableBytes(source.size) }}
            </span>
            <span v-else class="value muted">{{ t('pages.srcset.noImage') }}</span>
          </div>
          <div class="meta-line">
            <span class="label">{{ t('pages.srcset.fileName') }}</span>
            <span v-if="source" class="value mono">{{ source.baseName }}</span>
            <span v-else class="value muted">—</span>
          </div>
          <div class="meta-actions">
            <el-button size="small" @click="pickFromSystem">
              {{ source ? t('pages.srcset.changeImage') : t('pages.srcset.pickImage') }}
            </el-button>
            <el-button
              type="primary"
              size="small"
              :loading="busy"
              :disabled="!source"
              :icon="MagicStick"
              @click="run"
            >
              {{ busy ? t('pages.srcset.regenerating') : t('pages.srcset.generate') }}
            </el-button>
          </div>

          <div class="field-row">
            <span class="label">{{ t('pages.srcset.format') }}</span>
            <el-select v-model="format" class="sel">
              <el-option label="WebP" value="webp" />
              <el-option label="JPEG" value="jpeg" />
              <el-option label="PNG" value="png" />
              <el-option :label="t('pages.srcset.formatOriginal')" value="original" />
            </el-select>
            <span class="label">{{ t('pages.srcset.quality') }}</span>
            <el-slider
              v-model="quality"
              :min="40"
              :max="100"
              :step="1"
              :disabled="qualityDisabled"
              class="quality"
            />
          </div>

          <div class="field-row">
            <span class="label">{{ t('pages.srcset.sizesLabel') }}</span>
            <el-input v-model="sizes" :placeholder="t('pages.srcset.sizesPlaceholder')" />
          </div>
        </div>
      </div>

      <div class="widths-row">
        <span class="label">{{ t('pages.srcset.widths') }}</span>
        <el-checkbox-group v-model="selectedWidths" class="width-group">
          <el-checkbox v-for="width in usableWidths" :key="width" :value="width">
            {{ width }}
          </el-checkbox>
        </el-checkbox-group>
      </div>
      <div class="hint">{{ t('pages.srcset.widthsHint') }}</div>
      <div class="hint">{{ t('pages.srcset.sizesHint') }}</div>
    </el-card>

    <el-card shadow="never" class="result-card">
      <template #header>
        <div class="card-head">
          <span class="card-title">{{ t('pages.srcset.results') }}</span>
          <span class="card-count">{{ results.length }}</span>
          <el-button
            size="small"
            class="head-action"
            :loading="saving"
            :disabled="results.length === 0"
            @click="saveAll"
          >
            {{ saving ? t('pages.srcset.saving') : t('pages.srcset.downloadAll') }}
          </el-button>
        </div>
      </template>

      <el-empty
        v-if="results.length === 0"
        :description="t('pages.srcset.emptyResults')"
        :image-size="60"
        class="empty"
      />
      <el-table v-else :data="results" size="small" class="result-table">
        <el-table-column :label="t('pages.srcset.colWidth')" width="80">
          <template #default="{ row }">{{ row.width }}</template>
        </el-table-column>
        <el-table-column :label="t('pages.srcset.colActual')" width="120">
          <template #default="{ row }">{{ row.width }} × {{ row.height }}</template>
        </el-table-column>
        <el-table-column :label="t('pages.srcset.colSize')" width="100">
          <template #default="{ row }">{{ readableBytes(row.bytes) }}</template>
        </el-table-column>
        <el-table-column :label="t('pages.srcset.colPreview')" min-width="120">
          <template #default="{ row }">
            <img :src="row.url" class="row-thumb" alt="" />
          </template>
        </el-table-column>
        <el-table-column width="90" align="right">
          <template #default="{ row }">
            <el-button link type="primary" size="small" :icon="Download" @click="saveOne(row)">
              {{ t('pages.srcset.download') }}
            </el-button>
          </template>
        </el-table-column>
      </el-table>
    </el-card>

    <el-card shadow="never" class="code-card">
      <template #header>
        <div class="card-head">
          <el-radio-group v-model="activeCode">
            <el-radio-button value="srcset">srcset</el-radio-button>
            <el-radio-button value="img">&lt;img&gt;</el-radio-button>
            <el-radio-button value="picture">&lt;picture&gt;</el-radio-button>
          </el-radio-group>
          <span class="card-hint">{{ t('pages.srcset.altNote') }}</span>
          <el-button
            size="small"
            class="head-action"
            :disabled="codeText.length === 0"
            :icon="CopyDocument"
            @click="copy"
          >
            {{ t('pages.srcset.copy') }}
          </el-button>
        </div>
      </template>

      <div class="editor-wrap">
        <CodeEditor :model-value="codeText" :language="codeLanguage" readonly />
      </div>
    </el-card>

    <div class="note">
      <span class="note-title">{{ t('pages.srcset.noteTitle') }}</span>
      <ul class="note-list">
        <li>{{ t('pages.srcset.noteWidth') }}</li>
        <li>{{ t('pages.srcset.noteFormat') }}</li>
        <li>{{ t('pages.srcset.noteSizes') }}</li>
      </ul>
    </div>
  </div>
</template>

<style scoped lang="scss">
.srcset-page {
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
  width: 132px;
  height: 132px;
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

.mono {
  font-family: var(--ydl-font-mono);
}

.muted {
  color: var(--el-text-color-placeholder);
}

.field-row {
  display: flex;
  align-items: center;
  gap: 8px 10px;
}

.sel {
  width: 108px;
}

.quality {
  flex: 1;
  min-width: 100px;
  max-width: 220px;
}

.widths-row {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 8px 12px;
  margin-top: 10px;
  padding-top: 8px;
  border-top: 1px solid var(--el-border-color-lighter);
}

.width-group {
  display: flex;
  flex-wrap: wrap;
  gap: 2px 12px;
}

.hint {
  margin-top: 4px;
  font-size: var(--ydl-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-secondary);
}

.result-card {
  flex-shrink: 0;
  height: 24vh;
  min-height: 140px;
  display: flex;
  flex-direction: column;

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

.code-card {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;

  :deep(.el-card__header) {
    padding: 6px 16px;
  }

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
    padding: 8px 16px 12px;
  }
}

.card-head {
  display: flex;
  align-items: center;
  gap: 10px;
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

.card-hint {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.head-action {
  margin-left: auto;
}

.result-table {
  width: 100%;

  :deep(.el-table__cell) {
    padding: 3px 0;
  }
}

.row-thumb {
  display: block;
  max-height: 36px;
  max-width: 120px;
  object-fit: contain;
  border-radius: 3px;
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
