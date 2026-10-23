<script setup lang="ts">

/**
 * PDF 工具箱 —— 纯前端 pdf-lib：合并 / 拆分 / 删页 / 旋转 / 重排（提取所选页为新文件）
 * 全程本地处理不上传；输出走浏览器下载与宿主另存
 */
import { ref, computed } from 'vue'
import { ElMessage } from 'element-plus'
import { Plus, Delete, RefreshRight, Download, FolderOpened, DArrowRight } from '@element-plus/icons-vue'
import { PDFDocument, degrees } from 'pdf-lib'
import { hostApi } from '@/api/host'
defineOptions({ name: "dataformat-pdf-toolbox" });

interface PdfItem {
  key: number
  file: File
  name: string
  bytes: ArrayBuffer
  pageCount: number
}
interface PageItem {
  key: string // `${pdfKey}-${pageIndex}`
  pdfKey: number
  pdfName: string
  pageIndex: number
  rotate: number
}

let keySeed = 1
const pdfs = ref<PdfItem[]>([])
const pages = ref<PageItem[]>([])
const busy = ref(false)
const selection = ref<number[]>([]) // pages 索引多选

const pageLabels = computed(() =>
  pages.value.map((p, i) => ({ index: i, text: `${p.pdfName} · 第 ${p.pageIndex + 1} 页${p.rotate ? `（转${p.rotate}°）` : ''}` })),
)

async function addFiles(files: FileList | File[]): Promise<void> {
  for (const f of Array.from(files)) {
    if (f.type !== 'application/pdf' && !f.name.toLowerCase().endsWith('.pdf')) {
      ElMessage.warning(`跳过非 PDF：${f.name}`)
      continue
    }
    const bytes = await f.arrayBuffer()
    let pageCount = 0
    try {
      const doc = await PDFDocument.load(bytes, { ignoreEncryption: true })
      pageCount = doc.getPageCount()
    } catch {
      ElMessage.error(`无法解析：${f.name}`)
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

function onFileChange(e: Event): void {
  const files = (e.target as HTMLInputElement).files
  if (files?.length) void addFiles(files)
}

function removePdf(key: number): void {
  pdfs.value = pdfs.value.filter((p) => p.key !== key)
  pages.value = pages.value.filter((p) => p.pdfKey !== key)
}

function rotatePages(delta: number): void {
  const targets = selection.value.length > 0 ? selection.value : pages.value.map((_, i) => i)
  for (const i of targets) {
    const p = pages.value[i]
    p.rotate = ((p.rotate + delta) % 360 + 360) % 360
  }
  pages.value = [...pages.value]
}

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

/* ---------- 导出 ---------- */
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

function download(bytes: Uint8Array, name: string): void {
  const blob = new Blob([bytes.buffer as ArrayBuffer], { type: 'application/pdf' })
  const a = document.createElement('a')
  a.href = URL.createObjectURL(blob)
  a.download = name
  a.click()
  URL.revokeObjectURL(a.href)
}

function bytesToB64(bytes: Uint8Array): string {
  let s = ''
  const CHUNK = 0x8000
  for (let i = 0; i < bytes.length; i += CHUNK) {
    s += String.fromCharCode(...bytes.subarray(i, Math.min(i + CHUNK, bytes.length)))
  }
  return btoa(s)
}

async function saveToHost(bytes: Uint8Array, name: string): Promise<void> {
  const pick = await hostApi.file.pickSave({ title: '保存 PDF', fileName: name, filter: 'PDF (*.pdf)|*.pdf|所有文件 (*.*)|*.*' })
  if (!pick.path) return
  await hostApi.file.writeBase64(pick.path, bytesToB64(bytes))
  ElMessage.success(`已保存到 ${pick.path}`)
}

async function mergeAll(): Promise<void> {
  if (pdfs.value.length < 2) {
    ElMessage.warning('至少需要两个 PDF')
    return
  }
  busy.value = true
  try {
    const bytes = await newDoc(pages.value.map((_, i) => i))
    download(bytes, 'merged.pdf')
    ElMessage.success('合并完成，已下载 merged.pdf')
  } catch (e) {
    ElMessage.error(`合并失败：${(e as Error).message}`)
  } finally {
    busy.value = false
  }
}

async function mergeToHost(): Promise<void> {
  if (pdfs.value.length < 2) {
    ElMessage.warning('至少需要两个 PDF')
    return
  }
  busy.value = true
  try {
    await saveToHost(await newDoc(pages.value.map((_, i) => i)), 'merged.pdf')
  } catch (e) {
    ElMessage.error(`合并失败：${(e as Error).message}`)
  } finally {
    busy.value = false
  }
}

async function exportSelectionToHost(): Promise<void> {
  if (selection.value.length === 0) {
    ElMessage.warning('请先在下方列表勾选页')
    return
  }
  busy.value = true
  try {
    const idxs = [...selection.value].sort((a, b) => a - b)
    await saveToHost(await newDoc(idxs), 'selected-pages.pdf')
  } catch (e) {
    ElMessage.error(`导出失败：${(e as Error).message}`)
  } finally {
    busy.value = false
  }
}

async function exportSelection(): Promise<void> {
  if (selection.value.length === 0) {
    ElMessage.warning('请先在下方列表勾选页')
    return
  }
  busy.value = true
  try {
    const idxs = [...selection.value].sort((a, b) => a - b)
    const bytes = await newDoc(idxs)
    download(bytes, 'selected-pages.pdf')
    ElMessage.success(`已导出所选 ${idxs.length} 页`)
  } catch (e) {
    ElMessage.error(`导出失败：${(e as Error).message}`)
  } finally {
    busy.value = false
  }
}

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
    ElMessage.success(`已拆分为 ${doc.getPageCount()} 个单页 PDF`)
  } catch (e) {
    ElMessage.error(`拆分失败：${(e as Error).message}`)
  } finally {
    busy.value = false
  }
}

function deleteSelection(): void {
  if (selection.value.length === 0) return
  const sel = new Set(selection.value)
  pages.value = pages.value.filter((_, i) => !sel.has(i))
  selection.value = []
  ElMessage.success('已从输出列表移除所选页（源文件不变）')
}
</script>

<template>
  <div class="pdf-page">
    <el-card shadow="never">
      <div class="tools">
        <label class="pick-btn">
          添加 PDF<input type="file" accept="application/pdf" multiple hidden @change="onFileChange" />
        </label>
        <el-button :icon="RefreshRight" @click="rotatePages(90)">所选右转 90°</el-button>
        <el-button :icon="RefreshRight" style="transform: scaleX(-1)" @click="rotatePages(-90)">左转 90°</el-button>
        <el-button :icon="Plus" @click="moveSelection(-1)">所选上移</el-button>
        <el-button :icon="Plus" @click="moveSelection(1)">所选下移</el-button>
        <el-button :icon="Delete" type="danger" plain :disabled="selection.length === 0" @click="deleteSelection">移除所选</el-button>
        <el-divider direction="vertical" />
        <el-button :icon="DArrowRight" type="primary" :loading="busy" :disabled="pdfs.length < 2" @click="mergeAll">按顺序合并</el-button>
        <el-button :icon="FolderOpened" :loading="busy" :disabled="pdfs.length < 2" @click="mergeToHost">合并→另存到…</el-button>
        <el-button :icon="Download" :loading="busy" :disabled="selection.length === 0" @click="exportSelection">导出所选页</el-button>
        <el-button :icon="FolderOpened" :loading="busy" :disabled="selection.length === 0" @click="exportSelectionToHost">所选页→另存到…</el-button>
        <el-button :icon="Download" :loading="busy" :disabled="pdfs.length !== 1" @click="splitEach">单文件拆单页</el-button>
        <span class="hint">输出顺序即下方列表顺序；不选=对所有页生效</span>
      </div>
    </el-card>

    <el-card shadow="never" v-if="pdfs.length > 0">
      <template #header>已载入文件（{{ pdfs.length }}）</template>
      <div class="file-chips">
        <el-tag v-for="p in pdfs" :key="p.key" closable size="large" @close="removePdf(p.key)">
          {{ p.name }}（{{ p.pageCount }} 页）
        </el-tag>
      </div>
    </el-card>

    <el-card shadow="never" class="pages-card" v-if="pages.length > 0">
      <template #header>页面输出顺序（{{ pages.length }} 页）</template>
      <el-table
        :data="pageLabels"
        size="small"
        height="100%"
        @selection-change="(rows: typeof pageLabels) => (selection = rows.map((r) => r.index))"
      >
        <el-table-column type="selection" width="42" />
        <el-table-column prop="text" label="页" show-overflow-tooltip />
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
    font-size: 12px;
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
  font-size: 13px;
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
