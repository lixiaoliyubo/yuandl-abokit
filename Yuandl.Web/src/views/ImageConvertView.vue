<script setup lang="ts">

/**
 * 图片格式转换 —— 等尺寸、不缩放、质量优先的纯转格式，支持批量
 * ----------------------------------------------------------------------------
 * 复用 `utils/imageCompress.ts` 的 Canvas 链路（EXIF 方向修正、透明底处理都在里面），
 * 但把"缩放 / 水印 / 降质"全部关掉，定位与「图片压缩」页互补：
 * 这页只回答"换成另一种格式"，不回答"换小一点"。
 */
import { ref, computed } from 'vue'
import { ElMessage } from 'element-plus'
import { FolderOpened, Download, Delete, Refresh } from '@element-plus/icons-vue'
import { hostApi, isDomainAvailable, isHostAvailable } from '@/api/host'
import { processBatch, outputName, formatBytes, savingText, type ProcessedImage } from '@/utils/imageCompress'
defineOptions({ name: "mediaing-image-convert" });

type TargetFormat = 'png' | 'jpeg' | 'webp'

interface FormatMeta {
  value: TargetFormat
  label: string
  mime: string
  ext: string
  /** 是否支持透明 */
  alpha: boolean
  /** 是否有损（需要质量参数） */
  lossy: boolean
  hint: string
}

const FORMATS: FormatMeta[] = [
  { value: 'png', label: 'PNG', mime: 'image/png', ext: 'png', alpha: true, lossy: false, hint: '无损、支持透明，体积最大' },
  { value: 'jpeg', label: 'JPEG', mime: 'image/jpeg', ext: 'jpg', alpha: false, lossy: true, hint: '有损、不支持透明，照片首选' },
  { value: 'webp', label: 'WebP', mime: 'image/webp', ext: 'webp', alpha: true, lossy: true, hint: '同体积更清晰，现代浏览器全支持' },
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

async function pickFiles(): Promise<void> {
  if (!hostReady) {
    ElMessage.warning('宿主桥接不可用，无法选择文件')
    return
  }
  try {
    const r = await hostApi.file.pickOpen({
      filter: '图片 (*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif;*.avif)|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif;*.avif|所有文件 (*.*)|*.*',
      multiselect: true,
    })
    if (r.canceled || r.paths.length === 0) return
    await convertPaths(r.paths)
  } catch (e) {
    ElMessage.error(`选择文件失败：${(e as Error).message}`)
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
        ElMessage.warning(`读取失败：${p}（${(e as Error).message}）`)
      }
    }
    if (files.length === 0) return

    const converted = await processBatch(files, buildOptions(meta), (done, total, item) => {
      progressText.value = `${done}/${total}${item.error ? ` · ${item.file.name} 失败` : ''}`
    })
    results.value = [...converted, ...results.value]
    ElMessage.success(`已转换 ${converted.filter((c) => !c.error).length} 张`)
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
    ElMessage.warning('没有可处理的图片文件')
    return
  }
  busy.value = true
  try {
    const converted = await processBatch(dropped, buildOptions(targetMeta.value))
    results.value = [...converted, ...results.value]
    ElMessage.success(`已转换 ${converted.filter((c) => !c.error).length} 张`)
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
    ElMessage.success('已按新参数重新转换')
  } finally {
    busy.value = false
  }
}

function removeOne(index: number): void {
  const item = results.value[index]
  if (item?.url) URL.revokeObjectURL(item.url)
  results.value.splice(index, 1)
}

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
    ElMessage.warning('宿主桥接不可用')
    return
  }
  try {
    const picked = await hostApi.file.pickFolder({ title: '选择输出目录' })
    if (picked.canceled || !picked.path) return
    let saved = 0
    for (const item of ok) {
      const base64 = await blobToBase64(item.blob)
      const path = `${picked.path}\\${outputName(item.file.name, targetMeta.value.ext)}`
      await hostApi.file.writeBase64(path, base64)
      saved++
    }
    ElMessage.success(`已导出 ${saved} 张到 ${picked.path}`)
  } catch (e) {
    ElMessage.error(`导出失败：${(e as Error).message}`)
  }
}

function blobToBase64(blob: Blob): Promise<string> {
  return new Promise((resolve, reject) => {
    const reader = new FileReader()
    reader.onload = () => {
      const text = String(reader.result)
      resolve(text.includes(',') ? text.slice(text.indexOf(',') + 1) : text)
    }
    reader.onerror = () => reject(new Error('读取图片数据失败'))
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
        <span class="label">目标格式</span>
        <el-radio-group v-model="target" size="small">
          <el-radio-button v-for="f in FORMATS" :key="f.value" :value="f.value">{{ f.label }}</el-radio-button>
        </el-radio-group>

        <template v-if="targetMeta.lossy">
          <span class="label">质量</span>
          <el-slider v-model="quality" :min="0.5" :max="1" :step="0.01" :format-tooltip="(v: number) => v.toFixed(2)" style="width: 130px" />
          <span class="dim">{{ quality.toFixed(2) }}</span>
        </template>

        <template v-if="alphaWarning">
          <span class="label">透明底色</span>
          <el-color-picker v-model="background" size="small" />
        </template>

        <el-button type="primary" :icon="FolderOpened" :loading="busy" @click="pickFiles">选择图片</el-button>
        <el-button :icon="Refresh" :disabled="results.length === 0 || busy" @click="reconvert">按当前参数重转</el-button>
        <el-button :icon="Download" :disabled="stats.count === 0" @click="exportAll">导出全部</el-button>
        <el-button :icon="Delete" :disabled="results.length === 0" @click="clearAll">清空</el-button>
      </div>
      <div class="hint">
        <span>{{ targetMeta.hint }}</span>
        <span v-if="alphaWarning" class="warn">目标格式不支持透明，透明区域会填充所选底色</span>
        <span v-if="progressText" class="dim">处理中 {{ progressText }}</span>
        <span class="dim right">等尺寸转换，不缩放、不加水印；需要缩小体积请用「图片压缩」页</span>
      </div>
      <el-alert v-if="!bridgeReady" type="warning" :closable="false" class="mt" title="宿主桥接不可用：拖入图片仍可转换，但无法从磁盘选择或导出到目录" />
    </el-card>

    <el-card v-if="results.length > 0" shadow="never">
      <template #header>
        <div class="hdr">
          <span>
            共 {{ results.length }} 项 · 成功 {{ stats.count }} · 失败 {{ stats.failed }}
            <template v-if="stats.count > 0">
              · 合计 {{ formatBytes(stats.totalOriginal) }} → {{ formatBytes(stats.totalOutput) }}
              （{{ savingText(stats.totalOriginal, stats.totalOutput) }}）
            </template>
          </span>
          <el-checkbox v-model="skipSameFormat" size="small">隐藏格式未变的项</el-checkbox>
        </div>
      </template>

      <el-table :data="visibleResults" size="small" max-height="520">
        <el-table-column label="预览" width="76">
          <template #default="{ row }">
            <img v-if="row.url" :src="row.url" class="thumb" alt="" />
            <span v-else class="dim">—</span>
          </template>
        </el-table-column>
        <el-table-column prop="file.name" label="文件名" min-width="180" show-overflow-tooltip />
        <el-table-column label="尺寸" width="130">
          <template #default="{ row }">
            <span class="mono">{{ row.originalWidth }}×{{ row.originalHeight }}</span>
            <el-tag v-if="row.width !== row.originalWidth || row.height !== row.originalHeight" size="small" type="warning" effect="plain" class="ml">已缩放</el-tag>
          </template>
        </el-table-column>
        <el-table-column label="格式" width="120">
          <template #default="{ row }">
            <span v-if="row.error" class="err">{{ row.error }}</span>
            <span v-else class="mono">{{ (row.file.type || '未知').replace('image/', '').toUpperCase() }} → {{ row.extension.toUpperCase() }}</span>
          </template>
        </el-table-column>
        <el-table-column label="体积" width="170">
          <template #default="{ row }">
            <template v-if="!row.error">
              <span class="mono">{{ formatBytes(row.originalSize) }} → {{ formatBytes(row.outputSize) }}</span>
              <span class="dim">（{{ savingText(row.originalSize, row.outputSize) }}）</span>
            </template>
            <span v-else class="dim">—</span>
          </template>
        </el-table-column>
        <el-table-column label="操作" width="130" align="right">
          <template #default="{ row, $index }">
            <el-button size="small" text :disabled="!!row.error" @click="downloadOne(row)">下载</el-button>
            <el-button size="small" text type="danger" @click="removeOne($index)">移除</el-button>
          </template>
        </el-table-column>
      </el-table>
    </el-card>

    <el-card v-else shadow="never">
      <div class="tips">
        <p><b>用法</b>：把图片拖进本页，或点「选择图片」从磁盘批量选取。</p>
        <ul>
          <li>这页只做<b>换格式</b>：保持原尺寸，不缩放、不加水印</li>
          <li>PNG / WebP 支持透明；转 JPEG / BMP 时透明区域会填充所选底色（默认白）</li>
          <li>手机照片的 EXIF 方向会自动修正，导出的图不会躺倒</li>
          <li>GIF 只取首帧（Canvas 无法保留动画），需要完整动图转换请用 FFConverter</li>
          <li>全部在本机完成，图片不上传任何服务器</li>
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
    font-size: 13px;
    color: var(--el-text-color-regular);
  }

  .dim {
    font-size: 12px;
    color: var(--el-text-color-secondary);
  }
}

.hint {
  display: flex;
  align-items: center;
  gap: 14px;
  flex-wrap: wrap;
  margin-top: 10px;
  font-size: 12px;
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
  font-size: 13px;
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
  font-size: 12px;
}

.err {
  font-size: 12px;
  color: var(--el-color-danger);
}

.dim {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.ml {
  margin-left: 6px;
}

.mt {
  margin-top: 10px;
}

.tips {
  font-size: 13px;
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
