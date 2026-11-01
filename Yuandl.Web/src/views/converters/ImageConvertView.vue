<!--
  工具：图片格式转换（菜单：转换器）
  路由：/mediaing/image-convert
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：hostApi.file
-->

<script setup lang="ts">

/**
 * 图片格式转换 —— 等尺寸、不缩放、质量优先的纯转格式，支持批量
 * 复用 `utils/imageCompress.ts` 的 Canvas 链路（EXIF 方向修正、透明底处理都在里面），
 * 但把"缩放 / 水印 / 降质"全部关掉，定位与「图片压缩」页互补：
 * 这页只回答"换成另一种格式"，不回答"换小一点"。
 */

import { Delete, Download, FolderOpened, Refresh } from '@element-plus/icons-vue'
import RowActionMenu from '@/components/RowActionMenu.vue'
import { hostApi, isDomainAvailable, isHostAvailable } from '@/api/host'
import { processBatch, outputName, formatBytes, type ProcessedImage } from '@/utils/imageCompress'
defineOptions({ name: "mediaing-image-convert" });

const { t } = useI18n()

/** 输出格式：仅这三种浏览器 canvas 能直接编码（gif / avif 编码器不通用，故不支持） */
type TargetFormat = 'png' | 'jpeg' | 'webp'

interface FormatMeta {
  /** 目标格式标识，也是 `canvas.toBlob` 时选择的编码分支 */
  value: TargetFormat
  /** 下拉 / 卡片上显示的格式名（产品名，不翻译） */
  label: string
  /** 输出 MIME 类型，写进下载用的 Blob 类型 */
  mime: string
  /** 输出文件扩展名（不含点），用于拼下载文件名 */
  ext: string
  /** 是否支持透明 */
  alpha: boolean
  /** 是否有损（需要质量参数） */
  lossy: boolean
  /** 格式说明的词条 key */
  hintKey: string
}

const FORMATS: FormatMeta[] = [
  { value: 'png', label: 'PNG', mime: 'image/png', ext: 'png', alpha: true, lossy: false, hintKey: 'pages.imageConvert.hints.png' },
  { value: 'jpeg', label: 'JPEG', mime: 'image/jpeg', ext: 'jpg', alpha: false, lossy: true, hintKey: 'pages.imageConvert.hints.jpeg' },
  { value: 'webp', label: 'WebP', mime: 'image/webp', ext: 'webp', alpha: true, lossy: true, hintKey: 'pages.imageConvert.hints.webp' },
]

const results = ref<ProcessedImage[]>([])
const busy = ref(false)
const progressText = ref('')
const target = ref<TargetFormat>('png')
const quality = ref(0.92)
const background = ref('#ffffff')
const skipSameFormat = ref(true)

const bridgeReady = isDomainAvailable('native')
const hostReady = isHostAvailable()

const targetMeta = computed(() => FORMATS.find((f) => f.value === target.value)!)

/** 目标格式不支持透明且原图是带 alpha 的格式时，提示会加底色 */
const alphaWarning = computed(() => !targetMeta.value.alpha)

const stats = computed(() => {
  const ok = results.value.filter((r) => !r.error)
  const totalOriginal = ok.reduce((s, r) => s + r.originalSize, 0)
  const totalOutput = ok.reduce((s, r) => s + r.outputSize, 0)
  return { count: ok.length, failed: results.value.length - ok.length, totalOriginal, totalOutput }
})

/**
 * 压缩率描述（正数 = 变小了多少百分比）。
 * 🔴 `utils/imageCompress.ts` 的同名函数写死了中文，而它还被**未迁移**的
 *    图片压缩页共用 —— 按迁移规范「共享常量若被未迁移页面使用则不动」，
 *    这里在本页自己定义一份走词条的。
 */
function savingText(original: number, output: number): string {
  if (original <= 0) return '—'
  const ratio = (1 - output / original) * 100
  return ratio >= 0
    ? t('pages.imageConvert.savingLess', { ratio: ratio.toFixed(0) })
    : t('pages.imageConvert.savingMore', { ratio: Math.abs(ratio).toFixed(0) })
}

/** 构造 options：关闭所有缩放与水印，只保留格式与质量 */
function buildOptions(meta: FormatMeta) {
  return {
    format: meta.value,
    quality: meta.lossy ? quality.value : 1,
    maxWidth: 0,
    maxHeight: 0,
    background: background.value,
    flattenAlpha: !meta.alpha,
    watermark: '',
    watermarkPosition: 'bottom-right' as const,
    watermarkOpacity: 0.35,
    watermarkScale: 5,
  }
}

/** 选取文件。 */
async function pickFiles(): Promise<void> {
  if (!hostReady) {
    ElMessage.warning(t('pages.imageConvert.errHostUnavailable'))
    return
  }
  try {
    const r = await hostApi.file.pickOpen({
      filter: [
        t('pages.imageConvert.filterImagesDesc'),
        t('pages.imageConvert.filterImagesPattern'),
        t('pages.imageConvert.filterAllDesc'),
        t('pages.imageConvert.filterAllPattern'),
      ].join('|'),
      multiselect: true,
    })
    if (r.canceled || r.paths.length === 0) return
    await convertPaths(r.paths)
  } catch (e) {
    ElMessage.error(t('pages.imageConvert.errPick', { msg: (e as Error).message }))
  }
}

/** 把宿主路径读成 File（宿主读 Base64，前端转 Blob，避免大图走 dataURL 卡顿） */
async function convertPaths(paths: string[]): Promise<void> {
  busy.value = true
  progressText.value = ''
  const meta = targetMeta.value
  try {
    const files: File[] = []
    for (const p of paths) {
      try {
        const r = await hostApi.file.readBase64(p)
        const raw = r.base64
        const binary = atob(raw)
        const bytes = new Uint8Array(binary.length)
        for (let i = 0; i < binary.length; i++) bytes[i] = binary.charCodeAt(i)
        const name = p.split(/[\\/]/).pop() ?? 'image'
        // 用宿主猜出的 MIME，便于后续判断"格式是否真的变了"
        files.push(new File([bytes], name, { type: r.mimeType.startsWith('image/') ? r.mimeType : '' }))
      } catch (e) {
        ElMessage.warning(t('pages.imageConvert.errRead', { path: p, msg: (e as Error).message }))
      }
    }
    if (files.length === 0) return

    const converted = await processBatch(files, buildOptions(meta), (done, total, item) => {
      progressText.value = `${done}/${total}${item.error ? ` · ${t('pages.imageConvert.progressItemFailed', { name: item.file.name })}` : ''}`
    })
    results.value = [...converted, ...results.value]
    ElMessage.success(t('pages.imageConvert.converted', { count: converted.filter((c) => !c.error).length }))
  } finally {
    busy.value = false
    progressText.value = ''
  }
}

/** 拖入文件（DOM File 对象，无需宿主读取） */
async function onDrop(event: DragEvent): Promise<void> {
  event.preventDefault()
  const dropped = Array.from(event.dataTransfer?.files ?? []).filter((f) => f.type.startsWith('image/') || /\.(png|jpe?g|webp|bmp|gif|avif)$/i.test(f.name))
  if (dropped.length === 0) {
    ElMessage.warning(t('pages.imageConvert.warnNoImages'))
    return
  }
  busy.value = true
  try {
    const converted = await processBatch(dropped, buildOptions(targetMeta.value))
    results.value = [...converted, ...results.value]
    ElMessage.success(t('pages.imageConvert.converted', { count: converted.filter((c) => !c.error).length }))
  } finally {
    busy.value = false
  }
}

/** 重新用当前格式与质量处理已选中的文件（改参数后不用重新拖） */
async function reconvert(): Promise<void> {
  const sourceFiles = results.value.map((r) => r.file)
  if (sourceFiles.length === 0) return
  busy.value = true
  try {
    const converted = await processBatch(sourceFiles, buildOptions(targetMeta.value))
    // 释放旧 objectURL，避免内存泄漏
    for (const old of results.value) {
      if (old.url) URL.revokeObjectURL(old.url)
    }
    results.value = converted
    ElMessage.success(t('pages.imageConvert.reconverted'))
  } finally {
    busy.value = false
  }
}

/** 移除 One。 */
function removeOne(index: number): void {
  const item = results.value[index]
  if (item?.url) URL.revokeObjectURL(item.url)
  results.value.splice(index, 1)
}

/** 操作列下拉分发（下载 / 移除）。 */
function onRowAction(command: string, item: ProcessedImage, index: number): void {
  if (command === 'download') downloadOne(item)
  else if (command === 'remove') removeOne(index)
}

/** 清空全部。 */
function clearAll(): void {
  for (const r of results.value) {
    if (r.url) URL.revokeObjectURL(r.url)
  }
  results.value = []
}

/** 导出到宿主所选目录 */
async function exportAll(): Promise<void> {
  const ok = results.value.filter((r) => !r.error)
  if (ok.length === 0) return
  if (!hostReady) {
    ElMessage.warning(t('pages.imageConvert.warnHostUnavailable'))
    return
  }
  try {
    const picked = await hostApi.file.pickFolder({ title: t('pages.imageConvert.pickFolderTitle') })
    if (picked.canceled || !picked.path) return
    let saved = 0
    for (const item of ok) {
      const base64 = await blobToBase64(item.blob)
      const path = `${picked.path}\\${outputName(item.file.name, targetMeta.value.ext)}`
      await hostApi.file.writeBase64(path, base64)
      saved++
    }
    ElMessage.success(t('pages.imageConvert.exported', { count: saved, path: picked.path }))
  } catch (e) {
    ElMessage.error(t('pages.imageConvert.errExport', { msg: (e as Error).message }))
  }
}

/** 将 blob 转换为 Base64。 */
function blobToBase64(blob: Blob): Promise<string> {
  return new Promise((resolve, reject) => {
    const reader = new FileReader()
    reader.onload = () => {
      const text = String(reader.result)
      resolve(text.includes(',') ? text.slice(text.indexOf(',') + 1) : text)
    }
    reader.onerror = () => reject(new Error(t('pages.imageConvert.errReadBlob')))
    reader.readAsDataURL(blob)
  })
}

/** 浏览器直接下载（不依赖宿主） */
function downloadOne(item: ProcessedImage): void {
  const a = document.createElement('a')
  a.href = item.url
  a.download = outputName(item.file.name, targetMeta.value.ext)
  a.click()
}

/** 返回源码类型。 */
function sameSourceType(item: ProcessedImage): boolean {
  const t = item.file.type || ''
  return t === targetMeta.value.mime
}

const visibleResults = computed(() =>
  skipSameFormat.value ? results.value.filter((r) => r.error || !sameSourceType(r)) : results.value,
)
</script>

<template>
  <div class="ic-page" @dragover.prevent @drop="onDrop">
    <el-card shadow="never">
      <div class="toolbar">
        <span class="label">{{ t('pages.imageConvert.targetFormat') }}</span>
        <el-radio-group v-model="target">
          <el-radio-button v-for="f in FORMATS" :key="f.value" :value="f.value">{{ f.label }}</el-radio-button>
        </el-radio-group>

        <template v-if="targetMeta.lossy">
          <span class="label">{{ t('pages.imageConvert.quality') }}</span>
          <el-slider v-model="quality" :min="0.5" :max="1" :step="0.01" :format-tooltip="(v: number) => v.toFixed(2)" style="width: 130px" />
          <span class="dim">{{ quality.toFixed(2) }}</span>
        </template>

        <template v-if="alphaWarning">
          <span class="label">{{ t('pages.imageConvert.alphaBackground') }}</span>
          <el-color-picker v-model="background" />
        </template>

        <el-button type="primary" :icon="FolderOpened" :loading="busy" @click="pickFiles">{{ t('pages.imageConvert.pickImages') }}</el-button>
        <el-button :icon="Refresh" :disabled="results.length === 0 || busy" @click="reconvert">{{ t('pages.imageConvert.reconvert') }}</el-button>
        <el-button :icon="Download" :disabled="stats.count === 0" @click="exportAll">{{ t('pages.imageConvert.exportAll') }}</el-button>
        <el-button :icon="Delete" :disabled="results.length === 0" @click="clearAll">{{ t('pages.imageConvert.clear') }}</el-button>
      </div>
      <div class="hint">
        <span>{{ t(targetMeta.hintKey) }}</span>
        <span v-if="alphaWarning" class="warn">{{ t('pages.imageConvert.alphaWarn') }}</span>
        <span v-if="progressText" class="dim">{{ t('pages.imageConvert.processing', { progress: progressText }) }}</span>
        <span class="dim right">{{ t('pages.imageConvert.sameSizeNote') }}</span>
      </div>
      <el-alert v-if="!bridgeReady" type="warning" :closable="false" class="mt" :title="t('pages.imageConvert.bridgeUnavailable')" />
    </el-card>

    <el-card v-if="results.length > 0" shadow="never">
      <template #header>
        <div class="hdr">
          <span>
            {{ t('pages.imageConvert.headerSummary', { total: results.length, ok: stats.count, failed: stats.failed }) }}
            <template v-if="stats.count > 0">
              {{ t('pages.imageConvert.headerTotal', {
                original: formatBytes(stats.totalOriginal),
                output: formatBytes(stats.totalOutput),
                saving: savingText(stats.totalOriginal, stats.totalOutput),
              }) }}
            </template>
          </span>
          <el-checkbox v-model="skipSameFormat">{{ t('pages.imageConvert.hideSameFormat') }}</el-checkbox>
        </div>
      </template>

      <el-table :data="visibleResults" size="small" max-height="520">
        <el-table-column :label="t('pages.imageConvert.colPreview')" width="76">
          <template #default="{ row }">
            <img v-if="row.url" :src="row.url" class="thumb" alt="" />
            <span v-else class="dim">—</span>
          </template>
        </el-table-column>
        <el-table-column prop="file.name" :label="t('pages.imageConvert.colFileName')" min-width="180" show-overflow-tooltip />
        <el-table-column :label="t('pages.imageConvert.colSize')" width="130">
          <template #default="{ row }">
            <span class="mono">{{ row.originalWidth }}×{{ row.originalHeight }}</span>
            <el-tag v-if="row.width !== row.originalWidth || row.height !== row.originalHeight" size="small" type="warning" effect="plain" class="ml">{{ t('pages.imageConvert.scaled') }}</el-tag>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.imageConvert.colFormat')" width="120">
          <template #default="{ row }">
            <span v-if="row.error" class="err">{{ row.error }}</span>
            <span v-else class="mono">{{ (row.file.type || t('pages.imageConvert.unknownFormat')).replace('image/', '').toUpperCase() }} → {{ row.extension.toUpperCase() }}</span>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.imageConvert.colVolume')" width="170">
          <template #default="{ row }">
            <template v-if="!row.error">
              <span class="mono">{{ formatBytes(row.originalSize) }} → {{ formatBytes(row.outputSize) }}</span>
              <span class="dim">({{ savingText(row.originalSize, row.outputSize) }})</span>
            </template>
            <span v-else class="dim">—</span>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.imageConvert.colActions')" width="110" align="center">
          <template #default="{ row, $index }">
            <RowActionMenu
              :items="[
                { command: 'download', label: t('pages.imageConvert.download'), icon: Download, disabled: !!row.error },
                { command: 'remove', label: t('pages.imageConvert.remove'), icon: Delete, danger: true, divided: true },
              ]"
              @command="(c: string) => onRowAction(c, row, $index)"
            />
          </template>
        </el-table-column>
      </el-table>
    </el-card>

    <el-card v-else shadow="never">
      <div class="tips">
        <p><b>{{ t('pages.imageConvert.usageTitle') }}</b>{{ t('pages.imageConvert.usageSeparator') }}{{ t('pages.imageConvert.usageIntro') }}</p>
        <ul>
          <li>{{ t('pages.imageConvert.tipConvertOnly') }}</li>
          <li>{{ t('pages.imageConvert.tipAlpha') }}</li>
          <li>{{ t('pages.imageConvert.tipExif') }}</li>
          <li>{{ t('pages.imageConvert.tipGif') }}</li>
          <li>{{ t('pages.imageConvert.tipLocal') }}</li>
        </ul>
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.ic-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  min-height: 100%;
}

.toolbar {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;

  .label {
    font-size: var(--ydl-font-xs);
    color: var(--el-text-color-regular);
  }

  .dim {
    font-size: var(--ydl-font-xs);
    color: var(--el-text-color-secondary);
  }
}

.hint {
  display: flex;
  align-items: center;
  gap: 14px;
  flex-wrap: wrap;
  margin-top: 10px;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);

  .warn {
    color: var(--el-color-warning);
  }

  .right {
    margin-left: auto;
  }
}

.hdr {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  font-size: var(--ydl-font-xs);
}

.thumb {
  width: 56px;
  height: 42px;
  object-fit: cover;
  border-radius: 4px;
  border: 1px solid var(--el-border-color-lighter);
}

.mono {
  font-family: Consolas, monospace;
  font-size: var(--ydl-font-xs);
}

.err {
  font-size: var(--ydl-font-xs);
  color: var(--el-color-danger);
}

.dim {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.ml {
  margin-left: 6px;
}

.mt {
  margin-top: 10px;
}

.tips {
  font-size: var(--ydl-font-xs);
  line-height: 1.9;
  color: var(--el-text-color-secondary);

  p {
    margin: 0 0 6px;
  }

  ul {
    padding-left: 18px;
    margin: 0;
  }
}
</style>
