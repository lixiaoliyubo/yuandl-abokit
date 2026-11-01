<!--
  工具：PDF 工具箱（菜单：数据格式）
  路由：/dataformat/pdf-toolbox
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：hostApi.file
-->

<script setup lang="ts">

/**
 * PDF 工具箱 —— 纯前端 pdf-lib：合并 / 拆分 / 删页 / 旋转 / 重排（提取所选页为新文件）
 * 全程本地处理不上传；输出走浏览器下载与宿主另存
 *
 * 🔴 本页所有面向用户的文案都走 vue-i18n，词条在 `locales/pages/pdfToolbox.ts`
 *    的 `pdfToolbox` 命名空间下。
 */

import { Plus, Delete, RefreshRight, Download, FolderOpened, DArrowRight } from '@element-plus/icons-vue'
import { PDFDocument, degrees } from 'pdf-lib'
import { hostApi } from '@/api/host'
defineOptions({ name: "dataformat-pdf-toolbox" });

const { t } = useI18n()

interface PdfItem {
  /** 前端行主键（自增，仅用于列表 key 与页 key 拼装） */
  key: number
  /** 用户选中的原始文件对象（保存时按它再读一次字节） */
  file: File
  /** 文件名（不带路径），用于列表展示与导出命名 */
  name: string
  /** 文件字节（页面首次解析时缓存，避免重复读取） */
  bytes: ArrayBuffer
  /** 该 PDF 的总页数（由 pdf-lib 解析得到） */
  pageCount: number
}
interface PageItem {
  /** 页主键，格式 `${pdfKey}-${pageIndex}`，全局唯一用于列表 key */
  key: string // `${pdfKey}-${pageIndex}`
  /** 所属 PDF 的 `PdfItem.key` */
  pdfKey: number
  /** 所属 PDF 的文件名（展示用，导出命名也用它） */
  pdfName: string
  /** 在所属 PDF 内的页序号（0 起） */
  pageIndex: number
  /** 旋转角度（度，顺时针；0 / 90 / 180 / 270） */
  rotate: number
}

let keySeed = 1
const pdfs = ref<PdfItem[]>([])
const pages = ref<PageItem[]>([])
const busy = ref(false)
const selection = ref<number[]>([]) // pages 索引多选

const pageLabels = computed(() =>
  pages.value.map((p, i) => ({
    index: i,
    text:
      `${p.pdfName} · ` +
      (p.rotate
        ? t('pages.pdfToolbox.pageLabelRotated', { index: p.pageIndex + 1, deg: p.rotate })
        : t('pages.pdfToolbox.pageLabel', { index: p.pageIndex + 1 })),
  })),
)

/** 添加文件。 */
async function addFiles(files: FileList | File[]): Promise<void> {
  for (const f of Array.from(files)) {
    if (f.type !== 'application/pdf' && !f.name.toLowerCase().endsWith('.pdf')) {
      ElMessage.warning(t('pages.pdfToolbox.skippedNonPdf', { name: f.name }))
      continue
    }
    const bytes = await f.arrayBuffer()
    let pageCount = 0
    try {
      const doc = await PDFDocument.load(bytes, { ignoreEncryption: true })
      pageCount = doc.getPageCount()
    } catch {
      ElMessage.error(t('pages.pdfToolbox.cannotParse', { name: f.name }))
      continue
    }
    const key = keySeed++
    pdfs.value.push({ key, file: f, name: f.name, bytes, pageCount })
    for (let i = 0; i < pageCount; i++) {
      pages.value.push({ key: `${key}-${i}`, pdfKey: key, pdfName: f.name, pageIndex: i, rotate: 0 })
    }
  }
  pages.value = [...pages.value]
}

/** 响应文件改变事件。 */
function onFileChange(e: Event): void {
  const files = (e.target as HTMLInputElement).files
  if (files?.length) void addFiles(files)
}

/** 移除 PDF。 */
function removePdf(key: number): void {
  pdfs.value = pdfs.value.filter((p) => p.key !== key)
  pages.value = pages.value.filter((p) => p.pdfKey !== key)
}

/** 处理旋转页面。 */
function rotatePages(delta: number): void {
  const targets = selection.value.length > 0 ? selection.value : pages.value.map((_, i) => i)
  for (const i of targets) {
    const p = pages.value[i]
    p.rotate = ((p.rotate + delta) % 360 + 360) % 360
  }
  pages.value = [...pages.value]
}

/** 移动选中项。 */
function moveSelection(dir: -1 | 1): void {
  if (selection.value.length === 0) return
  const sel = new Set(selection.value)
  const arr = [...pages.value]
  if (dir === -1) {
    for (let i = 0; i < arr.length; i++) {
      if (sel.has(i) && i > 0 && !sel.has(i - 1)) {
        [arr[i - 1], arr[i]] = [arr[i], arr[i - 1]]
      }
    }
  } else {
    for (let i = arr.length - 1; i >= 0; i--) {
      if (sel.has(i) && i < arr.length - 1 && !sel.has(i + 1)) {
        [arr[i + 1], arr[i]] = [arr[i], arr[i + 1]]
      }
    }
  }
  pages.value = arr
  selection.value = [] // 位置变化后清空避免错位
}

/* 导出 */
async function newDoc(pageIdxs: number[]): Promise<Uint8Array> {
  const out = await PDFDocument.create()
  const cache = new Map<number, PDFDocument>()
  for (const idx of pageIdxs) {
    const p = pages.value[idx]
    let src = cache.get(p.pdfKey)
    if (!src) {
      const item = pdfs.value.find((x) => x.key === p.pdfKey)!
      src = await PDFDocument.load(item.bytes, { ignoreEncryption: true })
      cache.set(p.pdfKey, src)
    }
    const [copied] = await out.copyPages(src, [p.pageIndex])
    if (p.rotate) copied.setRotation(degrees((copied.getRotation().angle + p.rotate) % 360))
    out.addPage(copied)
  }
  return out.save()
}

/** 下载文件。 */
function download(bytes: Uint8Array, name: string): void {
  const blob = new Blob([bytes.buffer as ArrayBuffer], { type: 'application/pdf' })
  const a = document.createElement('a')
  a.href = URL.createObjectURL(blob)
  a.download = name
  a.click()
  URL.revokeObjectURL(a.href)
}

/** 将字节转换为 Base64。 */
function bytesToB64(bytes: Uint8Array): string {
  let s = ''
  const CHUNK = 0x8000
  for (let i = 0; i < bytes.length; i += CHUNK) {
    s += String.fromCharCode(...bytes.subarray(i, Math.min(i + CHUNK, bytes.length)))
  }
  return btoa(s)
}

/** 将保存转换为主机。 */
async function saveToHost(bytes: Uint8Array, name: string): Promise<void> {
  const pick = await hostApi.file.pickSave({
    title: t('pages.pdfToolbox.saveTitle'),
    fileName: name,
    // 🔴 过滤器串用 `|` 分隔「描述|模式」；vue-i18n 会把消息里的 `|` 当复数分隔符，
    //    所以描述文字拆成独立词条、在这里用 `|` 拼回去。
    filter: [
      `${t('pages.pdfToolbox.pickFilterPdf')}|*.pdf`,
      `${t('pages.pdfToolbox.pickFilterAll')}|*.*`,
    ].join('|'),
  })
  if (!pick.path) return
  await hostApi.file.writeBase64(pick.path, bytesToB64(bytes))
  ElMessage.success(t('pages.pdfToolbox.savedTo', { path: pick.path }))
}

/** 合并全部。 */
async function mergeAll(): Promise<void> {
  if (pdfs.value.length < 2) {
    ElMessage.warning(t('pages.pdfToolbox.needTwoPdfs'))
    return
  }
  busy.value = true
  try {
    const bytes = await newDoc(pages.value.map((_, i) => i))
    download(bytes, 'merged.pdf')
    ElMessage.success(t('pages.pdfToolbox.mergeDone', { name: 'merged.pdf' }))
  } catch (e) {
    ElMessage.error(t('pages.pdfToolbox.mergeFailed', { msg: (e as Error).message }))
  } finally {
    busy.value = false
  }
}

/** 将合并转换为主机。 */
async function mergeToHost(): Promise<void> {
  if (pdfs.value.length < 2) {
    ElMessage.warning(t('pages.pdfToolbox.needTwoPdfs'))
    return
  }
  busy.value = true
  try {
    await saveToHost(await newDoc(pages.value.map((_, i) => i)), 'merged.pdf')
  } catch (e) {
    ElMessage.error(t('pages.pdfToolbox.mergeFailed', { msg: (e as Error).message }))
  } finally {
    busy.value = false
  }
}

/** 将导出选中项转换为主机。 */
async function exportSelectionToHost(): Promise<void> {
  if (selection.value.length === 0) {
    ElMessage.warning(t('pages.pdfToolbox.selectPagesFirst'))
    return
  }
  busy.value = true
  try {
    const idxs = [...selection.value].sort((a, b) => a - b)
    await saveToHost(await newDoc(idxs), 'selected-pages.pdf')
  } catch (e) {
    ElMessage.error(t('pages.pdfToolbox.exportFailed', { msg: (e as Error).message }))
  } finally {
    busy.value = false
  }
}

/** 导出选中项。 */
async function exportSelection(): Promise<void> {
  if (selection.value.length === 0) {
    ElMessage.warning(t('pages.pdfToolbox.selectPagesFirst'))
    return
  }
  busy.value = true
  try {
    const idxs = [...selection.value].sort((a, b) => a - b)
    const bytes = await newDoc(idxs)
    download(bytes, 'selected-pages.pdf')
    ElMessage.success(t('pages.pdfToolbox.exportedPages', { count: idxs.length }))
  } catch (e) {
    ElMessage.error(t('pages.pdfToolbox.exportFailed', { msg: (e as Error).message }))
  } finally {
    busy.value = false
  }
}

/** 拆分 Each。 */
async function splitEach(): Promise<void> {
  const pdf = pdfs.value[0]
  if (!pdf) return
  busy.value = true
  try {
    const doc = await PDFDocument.load(pdf.bytes, { ignoreEncryption: true })
    for (let i = 0; i < doc.getPageCount(); i++) {
      const out = await PDFDocument.create()
      const [copied] = await out.copyPages(doc, [i])
      out.addPage(copied)
      download(await out.save(), `${pdf.name.replace(/\.pdf$/i, '')}-${i + 1}.pdf`)
    }
    ElMessage.success(t('pages.pdfToolbox.splitDone', { count: doc.getPageCount() }))
  } catch (e) {
    ElMessage.error(t('pages.pdfToolbox.splitFailed', { msg: (e as Error).message }))
  } finally {
    busy.value = false
  }
}

/** 删除选中项。 */
function deleteSelection(): void {
  if (selection.value.length === 0) return
  const sel = new Set(selection.value)
  pages.value = pages.value.filter((_, i) => !sel.has(i))
  selection.value = []
  ElMessage.success(t('pages.pdfToolbox.removedSelected'))
}
</script>

<template>
  <div class="pdf-page">
    <el-card shadow="never">
      <div class="tools">
        <label class="pick-btn">
          {{ t('pages.pdfToolbox.addPdf') }}<input type="file" accept="application/pdf" multiple hidden @change="onFileChange" />
        </label>
        <el-button :icon="RefreshRight" @click="rotatePages(90)">
          {{ t('pages.pdfToolbox.rotateRight') }}
        </el-button>
        <el-button :icon="RefreshRight" style="transform: scaleX(-1)" @click="rotatePages(-90)">
          {{ t('pages.pdfToolbox.rotateLeft') }}
        </el-button>
        <el-button :icon="Plus" @click="moveSelection(-1)">{{ t('pages.pdfToolbox.moveUp') }}</el-button>
        <el-button :icon="Plus" @click="moveSelection(1)">{{ t('pages.pdfToolbox.moveDown') }}</el-button>
        <el-button :icon="Delete" type="danger" plain :disabled="selection.length === 0" @click="deleteSelection">
          {{ t('pages.pdfToolbox.removeSelected') }}
        </el-button>
        <el-divider direction="vertical" />
        <el-button :icon="DArrowRight" type="primary" :loading="busy" :disabled="pdfs.length < 2" @click="mergeAll">
          {{ t('pages.pdfToolbox.mergeInOrder') }}
        </el-button>
        <el-button :icon="FolderOpened" :loading="busy" :disabled="pdfs.length < 2" @click="mergeToHost">
          {{ t('pages.pdfToolbox.mergeToHost') }}
        </el-button>
        <el-button :icon="Download" :loading="busy" :disabled="selection.length === 0" @click="exportSelection">
          {{ t('pages.pdfToolbox.exportSelected') }}
        </el-button>
        <el-button :icon="FolderOpened" :loading="busy" :disabled="selection.length === 0" @click="exportSelectionToHost">
          {{ t('pages.pdfToolbox.exportSelectedToHost') }}
        </el-button>
        <el-button :icon="Download" :loading="busy" :disabled="pdfs.length !== 1" @click="splitEach">
          {{ t('pages.pdfToolbox.splitSingle') }}
        </el-button>
        <span class="hint">{{ t('pages.pdfToolbox.toolsHint') }}</span>
      </div>
    </el-card>

    <el-card shadow="never" v-if="pdfs.length > 0">
      <template #header>{{ t('pages.pdfToolbox.loadedFiles', { count: pdfs.length }) }}</template>
      <div class="file-chips">
        <el-tag v-for="p in pdfs" :key="p.key" closable size="large" @close="removePdf(p.key)">
          {{ t('pages.pdfToolbox.fileChip', { name: p.name, count: p.pageCount }) }}
        </el-tag>
      </div>
    </el-card>

    <el-card shadow="never" class="pages-card" v-if="pages.length > 0">
      <template #header>{{ t('pages.pdfToolbox.pageOrder', { count: pages.length }) }}</template>
      <el-table
        :data="pageLabels"
        size="small"
        height="100%"
        @selection-change="(rows: typeof pageLabels) => (selection = rows.map((r) => r.index))"
      >
        <el-table-column type="selection" width="42" />
        <el-table-column prop="text" :label="t('pages.pdfToolbox.pageColumn')" show-overflow-tooltip />
      </el-table>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.pdf-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
}

.tools {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;

  .hint {
    font-size: var(--ydl-font-xs);
    color: var(--el-text-color-placeholder);
  }
}

.pick-btn {
  display: inline-flex;
  padding: 7px 14px;
  border-radius: 6px;
  background: var(--el-color-primary);
  color: var(--el-color-white);
  cursor: pointer;
  font-size: var(--ydl-font-xs);
}

.file-chips {
  display: flex;
  gap: 8px;
  flex-wrap: wrap;
}

.pages-card {
  flex: 1;
  min-height: 0;

  :deep(.el-card__body) {
    height: 100%;
  }
}
</style>
