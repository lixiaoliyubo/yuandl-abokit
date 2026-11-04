<!--
  工具：文档转换（菜单：转换工具）
  路由：/converters/doc-convert
  形态：桌面专属（Word 方向需宿主 LibreOffice；PDF / 图片方向纯前端）
  前后端链路：@/api/host（document 域）、@/api/web（文件读写）、utils/docConvert.ts
-->

<script setup lang="ts">
/**
 * Word / PDF / 图片 互转。
 *
 * 五个方向：
 *   PDF → 图片（pdf.js 逐页渲染，可设 DPI / 页码范围）
 *   图片 → PDF（pdf-lib，每图一页）
 *   图片 → Word（docx，每图一页）
 *   Word → PDF（宿主 LibreOffice headless 渲染）
 *   Word → 图片（先 Word→PDF，再逐页渲染）
 *
 * 🔴 全部在本机完成，不上传；输出目录默认与源文件同级。
 */

import { computed, onMounted, ref } from 'vue'
import { Delete, DocumentCopy, FolderOpened, VideoPause, VideoPlay } from '@element-plus/icons-vue'
import { hostApi, isDomainAvailable } from '@/api/host'
import { formatHostError } from '@/api/bridge'
import {
  bytesToBase64,
  downloadBlob,
  isHostAvailable,
  pickFolder,
  pickOpen,
  readBinary,
  refsFromDrop,
  type FsFileRef,
} from '@/api/web'
import { ensureDependencies } from '@/composables/useDependencyGuard'
import {
  MODE_EXTENSIONS,
  dirOf,
  fitsMode,
  guessMode,
  imageExt,
  imagesToDocx,
  imagesToPdf,
  renderPdfPages,
  stemOf,
  type ConvertMode,
  type ImageFormat,
} from '@/utils/docConvert'
import type { DocumentEngineDto } from '@/types/host'
import RowActionMenu from '@/components/RowActionMenu.vue'

defineOptions({ name: 'converters-doc-convert' })

const { t } = useI18n()

/** 宿主是否可用（Word 方向与写盘都依赖它） */
const hostReady = isDomainAvailable('native')

/* 模式与参数 */

/** 方向选项（顺序即界面顺序） */
const MODES: { value: ConvertMode; labelKey: string }[] = [
  { value: 'pdf-to-image', labelKey: 'pages.docConvert.modePdfToImage' },
  { value: 'image-to-pdf', labelKey: 'pages.docConvert.modeImageToPdf' },
  { value: 'image-to-docx', labelKey: 'pages.docConvert.modeImageToDocx' },
  { value: 'word-to-pdf', labelKey: 'pages.docConvert.modeWordToPdf' },
  { value: 'word-to-image', labelKey: 'pages.docConvert.modeWordToImage' },
]

const mode = ref<ConvertMode>('pdf-to-image')

/** PDF 渲染参数（PDF→图片 / Word→图片 共用） */
const pdfOptions = ref<{ format: ImageFormat; dpi: number; pageRange: string }>({
  format: 'png',
  dpi: 150,
  pageRange: '',
})

/** 合成参数（图片→PDF） */
const composeOptions = ref<{ pageSize: 'a4' | 'original' }>({ pageSize: 'a4' })

/** 输出目录（空 = 跟随源文件所在目录） */
const outputDir = ref('')

/** Word 引擎状态 */
const engine = ref<DocumentEngineDto | null>(null)

/** 当前方向是否需要 Word 引擎 */
const needEngine = computed(() => mode.value === 'word-to-pdf' || mode.value === 'word-to-image')

/** 引擎是否可用（未探测完视为可用，避免闪一下引导条） */
const engineReady = computed(() => engine.value === null || engine.value.available)

/** 是否走「整批合成一个产物」的方向 */
const isCompose = computed(() => mode.value === 'image-to-pdf' || mode.value === 'image-to-docx')

/* 文件队列 */

/** 一行任务 */
interface ConvertFile {
  /** 行主键 */
  key: number
  /** 文件引用（宿主路径 / 浏览器 File） */
  ref: FsFileRef
  /** 执行状态 */
  status: 'pending' | 'running' | 'done' | 'failed' | 'canceled'
  /** 状态说明（页码 / 产出数量 / 错误原因） */
  detail: string
  /** 产出的文件路径（完成后可打开） */
  outputs: string[]
}

const files = ref<ConvertFile[]>([])
const dragging = ref(false)
const running = ref(false)
const cancelRequested = ref(false)
const progress = ref({ done: 0, total: 0 })

let rowSeq = 0

/** 当前方向接受的文件扩展名 */
const acceptExtensions = computed(() => MODE_EXTENSIONS[mode.value])

/** 文件对话框过滤器（Win32 语法） */
const dialogFilter = computed(() => {
  const patterns = acceptExtensions.value.map((ext) => `*${ext}`).join(';')
  return `${t('pages.docConvert.filterLabel')} (${patterns})|${patterns}|${t('pages.docConvert.filterAll')} (*.*)|*.*`
})

/** 已完成数量 */
const doneCount = computed(() => files.value.filter((item) => item.status === 'done').length)

/** 能否开始转换 */
const canRun = computed(
  () =>
    files.value.length > 0 &&
    !running.value &&
    files.value.some((item) => item.status !== 'done') &&
    (!needEngine.value || engineReady.value),
)

/* 引擎探测 */

/** 探测 LibreOffice（挂载时 + 安装引导回填后） */
async function probeEngine(): Promise<void> {
  if (!hostReady) {
    return
  }

  try {
    engine.value = await hostApi.document.probe()
  } catch {
    // 探测失败按「不可用」处理（页面显示引导条），不再弹错
    engine.value = { available: false, path: '', version: '', downloadUrl: '' }
  }
}

onMounted(() => {
  void probeEngine()
})

/** 走 #12 依赖引导安装 LibreOffice，装完重新探测 */
async function installEngine(): Promise<void> {
  if (await ensureDependencies(['libreoffice'])) {
    await probeEngine()
  }
}

/** 打开引擎官方下载页（引导条兜底） */
function openEngineSite(): void {
  const url = engine.value?.downloadUrl
  if (url) {
    void hostApi.native.openExternal(url)
  }
}

/* 选择文件 */

/** 系统文件对话框选文件 */
async function pickFiles(): Promise<void> {
  try {
    const picked = await pickOpen({
      title: t('pages.docConvert.addFiles'),
      filter: dialogFilter.value,
      multiselect: true,
    })
    if (!picked.canceled) {
      accept(picked.items)
    }
  } catch (cause) {
    ElMessage.error(formatHostError(cause))
  }
}

/** 拖拽投放 */
async function onDrop(event: DragEvent): Promise<void> {
  dragging.value = false
  const dropped = Array.from(event.dataTransfer?.files ?? [])
  if (dropped.length === 0) {
    return
  }

  try {
    accept(await refsFromDrop(dropped))
  } catch (cause) {
    ElMessage.error(formatHostError(cause))
  }
}

/**
 * 收下一批文件：全部不匹配时按第一个文件自动切换方向，再过滤掉仍不匹配的。
 *
 * @param items 待加入的文件引用
 */
function accept(items: FsFileRef[]): void {
  if (items.length === 0) {
    return
  }

  let list = items
  const matched = list.filter((item) => fitsMode(mode.value, item.name))

  if (matched.length === 0) {
    const guessed = guessMode(list[0].name)
    if (guessed) {
      mode.value = guessed
      ElMessage.info(t('pages.docConvert.modeSwitched', { mode: t(modeLabelKey(guessed)) }))
      list = list.filter((item) => fitsMode(mode.value, item.name))
    } else {
      ElMessage.warning(t('pages.docConvert.unsupported'))
      return
    }
  } else if (matched.length < list.length) {
    const skipped = list.length - matched.length
    ElMessage.warning(t('pages.docConvert.skipped', { count: skipped }))
    list = matched
  }

  const existing = new Set(files.value.map((row) => row.ref.path))
  for (const item of list) {
    if (existing.has(item.path)) {
      continue
    }
    files.value.push({ key: ++rowSeq, ref: item, status: 'pending', detail: '', outputs: [] })
  }
}

/**
 * 方向 → 词条 key。
 *
 * @param value 方向
 */
function modeLabelKey(value: ConvertMode): string {
  return MODES.find((item) => item.value === value)?.labelKey ?? ''
}

/** 选择输出目录 */
async function chooseOutputDir(): Promise<void> {
  try {
    const picked = await pickFolder({ title: t('pages.docConvert.outputPick') })
    if (!picked.canceled && picked.dir) {
      outputDir.value = picked.dir.path
    }
  } catch (cause) {
    ElMessage.error(formatHostError(cause))
  }
}

/** 清空队列 */
function clearFiles(): void {
  if (running.value) {
    return
  }
  files.value = []
  progress.value = { done: 0, total: 0 }
}

/**
 * 移除单行。
 *
 * @param row 目标行
 */
function removeRow(row: ConvertFile): void {
  if (running.value) {
    return
  }
  files.value = files.value.filter((item) => item.key !== row.key)
}

/**
 * 打开产物：单个文件直接打开，多页产物打开所在目录。
 *
 * @param row 目标行
 */
async function openOutput(row: ConvertFile): Promise<void> {
  const first = row.outputs[0] ?? ''
  const target = row.outputs.length === 1 ? first : dirOf(first)
  if (!target) {
    return
  }

  try {
    await hostApi.native.openPath(target)
  } catch (cause) {
    ElMessage.error(formatHostError(cause))
  }
}

/**
 * 行操作菜单（超过 1 个动作统一走下拉）。
 *
 * @param row 目标行
 */
function rowActions(row: ConvertFile): { command: string; label: string; danger?: boolean; disabled?: boolean }[] {
  return [
    { command: 'open', label: t('pages.docConvert.actionOpen'), disabled: row.outputs.length === 0 },
    { command: 'remove', label: t('pages.docConvert.actionRemove'), danger: true, disabled: running.value },
  ]
}

/**
 * 行操作分发。
 *
 * @param command 动作 key
 * @param row 目标行
 */
function onRowAction(command: string, row: ConvertFile): void {
  if (command === 'open') {
    void openOutput(row)
  } else if (command === 'remove') {
    removeRow(row)
  }
}

/* 执行 */

/** 开始 / 取消（运行中再点即取消） */
async function onRun(): Promise<void> {
  if (running.value) {
    cancelRequested.value = true
    if (needEngine.value && hostReady) {
      try {
        await hostApi.document.stopWordToPdf()
      } catch {
        /* 停止失败不弹错：转换请求会随进程终止返回 */
      }
    }
    return
  }

  if (!canRun.value) {
    return
  }

  running.value = true
  cancelRequested.value = false
  progress.value = { done: 0, total: files.value.length }

  try {
    if (isCompose.value) {
      await compose()
    } else {
      await convertEach()
    }
  } finally {
    running.value = false
    if (files.value.length > 0 && doneCount.value === files.value.length) {
      ElMessage.success(t('pages.docConvert.allDone'))
    }
  }
}

/** 逐文件转换（PDF→图片 / Word→PDF / Word→图片） */
async function convertEach(): Promise<void> {
  for (const row of files.value) {
    if (row.status === 'done') {
      continue
    }

    if (cancelRequested.value) {
      row.status = 'canceled'
      row.detail = t('pages.docConvert.statusCanceled')
      progress.value.done += 1
      continue
    }

    row.status = 'running'
    row.detail = ''
    row.outputs = []

    try {
      await convertOne(row)
      row.status = 'done'
    } catch (cause) {
      if (cancelRequested.value) {
        row.status = 'canceled'
        row.detail = t('pages.docConvert.statusCanceled')
      } else {
        row.status = 'failed'
        row.detail = formatHostError(cause)
      }
    }

    progress.value.done += 1
  }
}

/**
 * 转换单个文件（按当前方向分派）。
 *
 * @param row 目标行
 */
async function convertOne(row: ConvertFile): Promise<void> {
  switch (mode.value) {
    case 'pdf-to-image':
      await pdfToImages(row)
      return
    case 'word-to-pdf':
      await wordToPdf(row)
      return
    case 'word-to-image':
      await wordToImages(row)
      return
    default:
      return
  }
}

/**
 * PDF → 图片（逐页落盘）。
 *
 * @param row 目标行
 */
async function pdfToImages(row: ConvertFile): Promise<void> {
  const bytes = await readBinary(row.ref)
  const targetDir = outputDir.value.trim() || dirOf(row.ref.path)
  const ext = imageExt(pdfOptions.value.format)
  const stem = stemOf(row.ref.name)

  const count = await renderPdfPages(bytes, pdfOptions.value, async (page) => {
    row.detail = t('pages.docConvert.statusPage', { page: page.page })
    const path = await writeOutput(targetDir, `${stem}_p${String(page.page).padStart(2, '0')}.${ext}`, page.bytes)
    row.outputs.push(path)
  })

  row.detail = t('pages.docConvert.statusPagesDone', { count })
}

/**
 * Word → PDF（宿主 LibreOffice）。
 *
 * @param row 目标行
 * @returns 生成的 PDF 路径
 */
async function wordToPdf(row: ConvertFile): Promise<string> {
  if (!hostReady) {
    throw new Error(t('pages.docConvert.needHost'))
  }

  const targetDir = outputDir.value.trim() || dirOf(row.ref.path)
  row.detail = t('pages.docConvert.statusRendering')

  const result = await hostApi.document.wordToPdf(row.ref.path, targetDir || undefined)
  if ('canceled' in result) {
    throw new Error(t('pages.docConvert.statusCanceled'))
  }

  row.outputs.push(result.outputPath)
  row.detail = t('pages.docConvert.statusRendered')
  return result.outputPath
}

/**
 * Word → 图片（先转 PDF，再逐页渲染）。
 *
 * @param row 目标行
 */
async function wordToImages(row: ConvertFile): Promise<void> {
  const pdfPath = await wordToPdf(row)
  // 中间 PDF 不是用户要的产物：从 outputs 摘掉，只留图片
  row.outputs = []

  const pdfRef: FsFileRef = {
    kind: 'host',
    path: pdfPath,
    name: pdfPath.split(/[\\/]/).pop() ?? pdfPath,
  }
  const bytes = await readBinary(pdfRef)
  const targetDir = outputDir.value.trim() || dirOf(row.ref.path)
  const ext = imageExt(pdfOptions.value.format)
  const stem = stemOf(row.ref.name)

  const count = await renderPdfPages(bytes, pdfOptions.value, async (page) => {
    row.detail = t('pages.docConvert.statusPage', { page: page.page })
    const path = await writeOutput(targetDir, `${stem}_p${String(page.page).padStart(2, '0')}.${ext}`, page.bytes)
    row.outputs.push(path)
  })

  row.detail = t('pages.docConvert.statusPagesDone', { count })
}

/** 图片整批合成（→ PDF / → Word），产物只有一个 */
async function compose(): Promise<void> {
  const pending = files.value.filter((item) => item.status !== 'done')
  if (pending.length === 0) {
    return
  }

  const inputs: { bytes: Uint8Array; name: string }[] = []
  try {
    for (const row of pending) {
      if (cancelRequested.value) {
        row.status = 'canceled'
        row.detail = t('pages.docConvert.statusCanceled')
        progress.value.done += 1
        continue
      }

      row.status = 'running'
      row.detail = t('pages.docConvert.statusReading')
      inputs.push({ bytes: await readBinary(row.ref), name: row.ref.name })
      row.detail = t('pages.docConvert.statusComposing')
    }

    if (inputs.length === 0) {
      return
    }

    const targetDir = outputDir.value.trim() || dirOf(pending[0].ref.path)
    const isPdf = mode.value === 'image-to-pdf'
    const fileName = `${stemOf(pending[0].ref.name)}_${t('pages.docConvert.composeSuffix')}.${isPdf ? 'pdf' : 'docx'}`
    const bytes = isPdf ? await imagesToPdf(inputs, composeOptions.value) : await imagesToDocx(inputs)
    const path = await writeOutput(targetDir, fileName, bytes)

    for (const row of pending) {
      if (row.status === 'running') {
        row.status = 'done'
        row.detail = t('pages.docConvert.composedTo', { file: fileName })
        row.outputs = [path]
        progress.value.done += 1
      }
    }
  } catch (cause) {
    const message = formatHostError(cause)
    for (const row of pending) {
      if (row.status === 'running') {
        row.status = 'failed'
        row.detail = message
        progress.value.done += 1
      }
    }
  }
}

/**
 * 写产物：宿主写盘，浏览器降级为下载。
 *
 * @param targetDir 目标目录（空串走下载）
 * @param fileName 文件名
 * @param bytes 内容
 * @returns 最终路径（浏览器侧为文件名）
 */
async function writeOutput(targetDir: string, fileName: string, bytes: Uint8Array): Promise<string> {
  if (isHostAvailable() && targetDir.length > 0) {
    const fullPath = `${targetDir}\\${fileName}`
    await hostApi.file.writeBase64(fullPath, bytesToBase64(bytes))
    return fullPath
  }

  downloadBlob(new Blob([new Uint8Array(bytes)]), fileName)
  return fileName
}

/**
 * 行状态 → 标签类型。
 *
 * @param status 状态
 */
function statusType(status: ConvertFile['status']): 'info' | 'primary' | 'success' | 'warning' | 'danger' {
  switch (status) {
    case 'running':
      return 'primary'
    case 'done':
      return 'success'
    case 'failed':
      return 'danger'
    case 'canceled':
      return 'warning'
    default:
      return 'info'
  }
}

/**
 * 行状态 → 词条 key。
 *
 * @param status 状态
 */
function statusLabel(status: ConvertFile['status']): string {
  switch (status) {
    case 'running':
      return t('pages.docConvert.statusRunning')
    case 'done':
      return t('pages.docConvert.statusDone')
    case 'failed':
      return t('pages.docConvert.statusFailed')
    case 'canceled':
      return t('pages.docConvert.statusCanceled')
    default:
      return t('pages.docConvert.statusPending')
  }
}
</script>

<template>
  <div class="page">
    <!-- 模式与参数 -->
    <el-card shadow="never" class="panel">
      <div class="mode-row">
        <span class="field-label">{{ t('pages.docConvert.modeLabel') }}</span>
        <el-radio-group v-model="mode" :disabled="running">
          <el-radio-button v-for="item in MODES" :key="item.value" :value="item.value">
            {{ t(item.labelKey) }}
          </el-radio-button>
        </el-radio-group>
      </div>

      <div class="param-row">
        <template v-if="mode === 'pdf-to-image' || mode === 'word-to-image'">
          <div class="param">
            <span class="field-label">{{ t('pages.docConvert.formatLabel') }}</span>
            <el-select v-model="pdfOptions.format" class="w-sm" :disabled="running">
              <el-option value="png" :label="t('pages.docConvert.fmtPng')" />
              <el-option value="jpeg" :label="t('pages.docConvert.fmtJpg')" />
            </el-select>
          </div>
          <div class="param">
            <span class="field-label">{{ t('pages.docConvert.dpiLabel') }}</span>
            <el-select v-model="pdfOptions.dpi" class="w-sm" :disabled="running">
              <el-option v-for="dpi in [100, 150, 200, 300]" :key="dpi" :value="dpi" :label="`${dpi} DPI`" />
            </el-select>
          </div>
          <div class="param">
            <span class="field-label">{{ t('pages.docConvert.rangeLabel') }}</span>
            <el-input
              v-model="pdfOptions.pageRange"
              class="w-md"
              :placeholder="t('pages.docConvert.rangePlaceholder')"
              :disabled="running"
            />
          </div>
        </template>

        <div v-else-if="mode === 'image-to-pdf'" class="param">
          <span class="field-label">{{ t('pages.docConvert.pageSizeLabel') }}</span>
          <el-select v-model="composeOptions.pageSize" class="w-sm" :disabled="running">
            <el-option value="a4" :label="t('pages.docConvert.pageSizeA4')" />
            <el-option value="original" :label="t('pages.docConvert.pageSizeOriginal')" />
          </el-select>
        </div>

        <div class="param param-grow">
          <span class="field-label">{{ t('pages.docConvert.outputLabel') }}</span>
          <el-input
            v-model="outputDir"
            :placeholder="t('pages.docConvert.outputPlaceholder')"
            clearable
            :disabled="running"
          />
          <el-button :icon="FolderOpened" :disabled="running" @click="chooseOutputDir">
            {{ t('pages.docConvert.outputPick') }}
          </el-button>
        </div>
      </div>

      <el-alert v-if="!hostReady" type="info" :closable="false" class="panel-alert" :title="t('pages.docConvert.needHost')" />

      <el-alert
        v-else-if="needEngine && engine && !engine.available"
        type="warning"
        :closable="false"
        class="panel-alert"
        :title="t('pages.docConvert.engineMissing')"
      >
        <div class="engine-actions">
          <el-button type="primary" @click="installEngine">{{ t('pages.docConvert.engineInstall') }}</el-button>
          <el-button @click="openEngineSite">{{ t('pages.docConvert.engineWebsite') }}</el-button>
        </div>
      </el-alert>
    </el-card>

    <!-- 文件与执行 -->
    <el-card shadow="never" class="panel panel-grow">
      <div class="panel-head">
        <span class="panel-title">{{ t('pages.docConvert.filesTitle') }}</span>
        <div class="panel-actions">
          <el-button :icon="DocumentCopy" :disabled="running" @click="pickFiles">
            {{ t('pages.docConvert.addFiles') }}
          </el-button>
          <el-button :icon="Delete" :disabled="running || files.length === 0" @click="clearFiles">
            {{ t('pages.docConvert.clear') }}
          </el-button>
        </div>
      </div>

      <div
        class="drop-zone"
        :class="{ dragging, compact: files.length > 0 }"
        @dragover.prevent="dragging = true"
        @dragleave.prevent="dragging = false"
        @drop.prevent="onDrop"
        @click="files.length === 0 ? pickFiles() : undefined"
      >
        <template v-if="files.length === 0">
          <span class="drop-title">{{ t('pages.docConvert.dropTitle') }}</span>
          <span class="drop-hint">{{ t('pages.docConvert.dropHint', { exts: acceptExtensions.join(' / ') }) }}</span>
        </template>
        <span v-else class="drop-hint">{{ t('pages.docConvert.dropMoreHint', { exts: acceptExtensions.join(' / ') }) }}</span>
      </div>

      <el-table v-if="files.length > 0" :data="files" stripe class="file-table">
        <el-table-column :label="t('pages.docConvert.colFile')" min-width="260">
          <template #default="{ row }">
            <div class="file-cell">
              <span class="file-name">{{ row.ref.name }}</span>
              <span class="file-dir">{{ dirOf(row.ref.path) }}</span>
            </div>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.docConvert.colStatus')" width="110">
          <template #default="{ row }">
            <el-tag :type="statusType(row.status)" disable-transitions>{{ statusLabel(row.status) }}</el-tag>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.docConvert.colDetail')" min-width="220">
          <template #default="{ row }">
            <span class="detail-text">{{ row.detail || '—' }}</span>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.docConvert.colActions')" width="100" fixed="right">
          <template #default="{ row }">
            <RowActionMenu :items="rowActions(row)" @command="(command: string) => onRowAction(command, row)" />
          </template>
        </el-table-column>
      </el-table>

      <div class="run-bar">
        <div class="run-progress">
          <el-progress
            :percentage="progress.total > 0 ? Math.round((progress.done / progress.total) * 100) : 0"
            :stroke-width="8"
            :show-text="false"
          />
          <span class="run-text">
            {{ t('pages.docConvert.progressText', { done: progress.done, total: progress.total }) }}
          </span>
        </div>
        <el-button :disabled="!running && !canRun" :type="running ? 'warning' : 'primary'" :icon="running ? VideoPause : VideoPlay" @click="onRun">
          {{ running ? t('pages.docConvert.stop') : t('pages.docConvert.start') }}
        </el-button>
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.panel {
  flex-shrink: 0;
}

.panel-grow {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;
}

.mode-row {
  display: flex;
  align-items: center;
  gap: 10px;
}

.param-row {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 12px 16px;
  margin-top: 12px;
}

.param {
  display: flex;
  align-items: center;
  gap: 8px;
}

.param-grow {
  flex: 1;
  min-width: 320px;
}

.field-label {
  color: var(--el-text-color-regular);
  font-size: 13px;
  white-space: nowrap;
}

.w-sm {
  width: 120px;
}

.w-md {
  width: 180px;
}

.panel-alert {
  margin-top: 12px;
}

.engine-actions {
  display: flex;
  gap: 8px;
  margin-top: 8px;
}

.panel-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  margin-bottom: 12px;
}

.panel-title {
  font-size: 14px;
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.panel-actions {
  display: flex;
  gap: 8px;
}

.drop-zone {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 6px;
  min-height: 180px;
  padding: 16px;
  border: 2px dashed var(--el-border-color);
  border-radius: 10px;
  background: var(--el-fill-color-lighter);
  transition: border-color 0.15s, background 0.15s;
  cursor: pointer;

  &.dragging {
    border-color: var(--el-color-primary);
    background: var(--el-color-primary-light-9);
  }

  &.compact {
    min-height: unset;
    padding: 12px;
    margin-bottom: 12px;
  }
}

.drop-title {
  font-size: 15px;
  color: var(--el-text-color-primary);
}

.drop-hint {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.file-table {
  flex: 1;
  min-height: 0;
}

.file-cell {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.file-name {
  color: var(--el-text-color-primary);
}

.file-dir {
  font-size: 12px;
  color: var(--el-text-color-secondary);
  word-break: break-all;
}

.detail-text {
  font-size: 13px;
  color: var(--el-text-color-regular);
  word-break: break-all;
}

.run-bar {
  display: flex;
  align-items: center;
  justify-content: flex-end;
  gap: 16px;
  padding-top: 12px;
  margin-top: 4px;
}

.run-progress {
  display: flex;
  align-items: center;
  gap: 10px;
  flex: 1;
}

.run-text {
  font-size: 12px;
  color: var(--el-text-color-secondary);
  white-space: nowrap;
}
</style>
