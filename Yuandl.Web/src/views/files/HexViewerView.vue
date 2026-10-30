<script setup lang="ts">
/**
 * 十六进制查看器 —— 虚拟滚动 + 跳转偏移 + 字节搜索（`??` 通配）+ 双文件字节级对比（§2.10）。
 *
 * 🔴 取数模型：按 64KB 分块向宿主要（native.HexFileRead，单请求 ≤1MB 上限远未触到），
 *   已取分块缓存在 Map；滚动只渲染可见 ± overscan 行（16 字节/行）。
 * 🔴 对比：B 文件同偏移分块也按需取；两个字节都在缓存时逐字节比较，差异标红。
 *    任一侧未加载完成时不标（避免"假差异"）。
 * 🔴 搜索在宿主流式完成（500 命中上限）；truncated 时给「续扫」按钮。
 */
import { computed, nextTick, onBeforeUnmount, onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi, isDomainAvailable } from '@/api/host'
import type { HexFileInfoDto } from '@/types/host'
import { FolderOpened, Search } from '@element-plus/icons-vue'

defineOptions({ name: 'management-hex-viewer' })

const { t } = useI18n()

const nativeAvailable = isDomainAvailable('native')

/* ---- 虚拟滚动常量 ---- */
const BYTES_PER_ROW = 16
const ROW_HEIGHT = 21
const CHUNK_BYTES = 64 * 1024
/** 上下多渲染的行数（滚动时不露白） */
const OVERSCAN_ROWS = 12
/** 缓存分块数上限（超过整体清空，防长会话内存膨胀） */
const MAX_CHUNKS = 256

/* ---- 文件状态 ---- */
const fileA = ref<HexFileInfoDto | null>(null)
const fileB = ref<HexFileInfoDto | null>(null)
const compareOn = ref(false)

/* ---- 分块缓存（key = chunkIndex；value = 字节；Promise 进行中不放进来） ---- */
const chunksA = ref(new Map<number, Uint8Array>())
const chunksB = ref(new Map<number, Uint8Array>())
const pendingA = new Map<number, Promise<Uint8Array | null>>()
const pendingB = new Map<number, Promise<Uint8Array | null>>()

/* ---- 视口 ---- */
const scrollerRef = ref<HTMLElement | null>(null)
const firstRow = ref(0)
const visibleCount = ref(40)
/** 缓存更新计数：触发行渲染重新求值 */
const cacheVersion = ref(0)

/* ---- 工具条 ---- */
const jumpText = ref('')
const searchPattern = ref('')
const searching = ref(false)
const searchHits = ref<number[]>([])
const searchTruncated = ref(false)
const searchCursor = ref(0)

/** 总行数 */
const totalRows = computed(() =>
  fileA.value ? Math.ceil(fileA.value.size / BYTES_PER_ROW) : 0,
)

/** 可见行窗口（含 overscan） */
const windowRows = computed(() => {
  void cacheVersion.value
  const start = Math.max(0, firstRow.value - OVERSCAN_ROWS)
  const end = Math.min(totalRows.value, firstRow.value + visibleCount.value + OVERSCAN_ROWS)
  const rows: Array<{ index: number; top: number; bytes: Uint8Array | undefined; bytesB: Uint8Array | undefined }> = []
  for (let row = start; row < end; row++) {
    rows.push({
      index: row,
      top: row * ROW_HEIGHT,
      bytes: rowBytes('a', row),
      bytesB: compareOn.value ? rowBytes('b', row) : undefined,
    })
  }
  return rows
})

/* ---- 取数 ---- */

/** 取某行 16 字节（未加载则触发加载并返回 undefined） */
function rowBytes(which: 'a' | 'b', row: number): Uint8Array | undefined {
  const cache = which === 'a' ? chunksA.value : chunksB.value
  const chunkIndex = Math.floor((row * BYTES_PER_ROW) / CHUNK_BYTES)
  const chunk = cache.get(chunkIndex)
  if (chunk) {
    const within = (row * BYTES_PER_ROW) % CHUNK_BYTES
    return chunk.subarray(within, within + BYTES_PER_ROW)
  }

  void ensureChunk(which, chunkIndex)
  return undefined
}

/** 确保分块已请求（去重并发；完成后写缓存并 bump 版本） */
async function ensureChunk(which: 'a' | 'b', chunkIndex: number): Promise<void> {
  if (!fileA.value) return
  const pending = which === 'a' ? pendingA : pendingB
  if (pending.has(chunkIndex)) return

  const file = which === 'a' ? fileA.value : fileB.value
  if (!file) return
  const offset = chunkIndex * CHUNK_BYTES
  if (offset >= file.size) return

  const task = hostApi.native
    .hexFileRead(file.path, offset, Math.min(CHUNK_BYTES, file.size - offset))
    .then((dto) => {
      const bytes = base64ToBytes(dto.base64)
      const cache = which === 'a' ? chunksA.value : chunksB.value
      if (cache.size >= MAX_CHUNKS) {
        cache.clear()
      }
      cache.set(chunkIndex, bytes)
      cacheVersion.value += 1
      pending.delete(chunkIndex)
      return bytes
    })
    .catch(() => {
      pending.delete(chunkIndex)
      return null
    })
  pending.set(chunkIndex, task)
}

/** Base64 → 字节（桥接不含 data: 前缀） */
function base64ToBytes(base64: string): Uint8Array {
  if (!base64) return new Uint8Array(0)
  const binary = atob(base64)
  const bytes = new Uint8Array(binary.length)
  for (let index = 0; index < binary.length; index += 1) {
    bytes[index] = binary.charCodeAt(index)
  }
  return bytes
}

/* ---- 视口滚动 ---- */

function onScroll(): void {
  const scroller = scrollerRef.value
  if (!scroller) return
  firstRow.value = Math.floor(scroller.scrollTop / ROW_HEIGHT)
}

/** 更新视口高度（容器尺寸变化时行数重算） */
function refreshViewport(): void {
  const scroller = scrollerRef.value
  if (!scroller) return
  visibleCount.value = Math.ceil(scroller.clientHeight / ROW_HEIGHT) + 1
}

/** 容器尺寸变化时重算可见行数（防窗口缩放后露白） */
function onResize(): void {
  refreshViewport()
}

onMounted(() => {
  refreshViewport()
  window.addEventListener('resize', onResize)
})

onBeforeUnmount(() => {
  window.removeEventListener('resize', onResize)
})

/** 跳转到偏移（支持 0x 前缀十六进制 / 纯十六进制） */
function jump(): void {
  if (!fileA.value) return
  const raw = jumpText.value.trim().toLowerCase().replace(/^0x/, '')
  if (!/^[0-9a-f]+$/.test(raw)) {
    ElMessage.warning(t('pages.hexViewer.offsetInvalid'))
    return
  }
  const offset = parseInt(raw, 16)
  const row = Math.floor(offset / BYTES_PER_ROW)
  const scroller = scrollerRef.value
  if (scroller) {
    scroller.scrollTop = Math.min(row * ROW_HEIGHT, Math.max(0, totalRows.value * ROW_HEIGHT - scroller.clientHeight))
  }
}

/* ---- 打开 / 对比 ---- */

async function pickFile(which: 'a' | 'b'): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: which === 'a' ? t('pages.hexViewer.pickOpenTitle') : t('pages.hexViewer.comparePickTitle'),
      filter: [t('pages.hexViewer.filterAllDesc'), t('pages.hexViewer.filterAllPattern')].join('|'),
    })
    if (picked.canceled || picked.paths.length === 0) return
    const info = await hostApi.native.hexFileOpen(picked.paths[0]!)
    if (which === 'a') {
      fileA.value = info
      chunksA.value = new Map()
      pendingA.clear()
      searchHits.value = []
      searchTruncated.value = false
      await nextTick()
      refreshViewport()
      if (scrollerRef.value) scrollerRef.value.scrollTop = 0
      firstRow.value = 0
    } else {
      fileB.value = info
      chunksB.value = new Map()
      pendingB.clear()
      cacheVersion.value += 1
    }
  } catch (error) {
    ElMessage.error(t('pages.hexViewer.openFailed', { msg: error instanceof Error ? error.message : String(error) }))
  }
}

/** 开关对比模式；打开时若还没选第二个文件就顺手弹选择框，用户取消则把开关退回关闭。 */
function toggleCompare(enabled: boolean): void {
  compareOn.value = enabled
  if (enabled && !fileB.value) {
    void pickFile('b').then(() => {
      if (!fileB.value) compareOn.value = false
    })
  }
}

/* ---- 搜索 ---- */

async function runSearch(): Promise<void> {
  if (!fileA.value) return
  searching.value = true
  searchCursor.value = 0
  try {
    const result = await hostApi.native.hexFileSearch(fileA.value.path, searchPattern.value.trim(), 0)
    searchHits.value = result.offsets
    searchTruncated.value = result.truncated
    if (result.offsets.length === 0) {
      ElMessage.info(t('pages.hexViewer.searchNoHit'))
    } else {
      jumpToOffset(result.offsets[0]!)
    }
  } catch (error) {
    if (error instanceof Error && error.message.includes('pattern')) {
      ElMessage.warning(t('pages.hexViewer.searchInvalid'))
    } else {
      ElMessage.error(t('pages.hexViewer.searchFailed', { msg: error instanceof Error ? error.message : String(error) }))
    }
  } finally {
    searching.value = false
  }
}

/** 在已有命中里跳下一处（到尾则回到第一个） */
function nextHit(): void {
  if (searchHits.value.length === 0) return
  searchCursor.value = (searchCursor.value + 1) % searchHits.value.length
  jumpToOffset(searchHits.value[searchCursor.value]!)
}

/** 续扫：从上次扫描覆盖到的末尾继续（truncated 时末位命中之后） */
async function resumeSearch(): Promise<void> {
  if (!fileA.value || searchHits.value.length === 0) return
  searching.value = true
  try {
    const from = searchHits.value[searchHits.value.length - 1]! + 1
    const result = await hostApi.native.hexFileSearch(fileA.value.path, searchPattern.value.trim(), from)
    searchHits.value = [...searchHits.value, ...result.offsets]
    searchTruncated.value = result.truncated
    if (result.offsets.length > 0) {
      searchCursor.value = searchHits.value.length - result.offsets.length
      jumpToOffset(result.offsets[0]!)
    }
  } catch (error) {
    ElMessage.error(t('pages.hexViewer.searchFailed', { msg: error instanceof Error ? error.message : String(error) }))
  } finally {
    searching.value = false
  }
}

/** 滚动到指定字节偏移所在的行，并让它落在视口垂直居中位置。 */
function jumpToOffset(offset: number): void {
  const row = Math.floor(offset / BYTES_PER_ROW)
  const scroller = scrollerRef.value
  if (scroller) {
    scroller.scrollTop = Math.max(0, row * ROW_HEIGHT - scroller.clientHeight / 2)
  }
}

/* ---- 单元格渲染辅助 ---- */

const HEX_DIGITS = '0123456789ABCDEF'

/** 单字节 → 两位大写十六进制（高位在前，不足补 0）。 */
function toHex(byte: number): string {
  return HEX_DIGITS[(byte >> 4) & 0xf] + HEX_DIGITS[byte & 0xf]
}


/** 行号 → 8 位大写十六进制偏移地址（左侧地址列显示用）。 */
function toOffsetHex(row: number): string {
  return (row * BYTES_PER_ROW).toString(16).toUpperCase().padStart(8, '0')
}

/** ASCII 列渲染（可打印字符原样，其余点号；未取到分块留空） */
function asciiOf(bytes: Uint8Array | undefined): string {
  if (!bytes) return ''
  let out = ''
  for (let index = 0; index < 16; index += 1) {
    const byte = bytes[index]
    out += byte === undefined ? ' ' : byte >= 0x20 && byte < 0x7f ? String.fromCharCode(byte) : '·'
  }
  return out
}

/** 某格是否与对比文件不同（两侧都就绪才判，避免假差异） */
function isDiff(a: Uint8Array | undefined, b: Uint8Array | undefined, column: number): boolean {
  if (!compareOn.value || !a || !b) return false
  return column < a.length && column < b.length && a[column] !== b[column]
}

/** 字节数转人类可读单位（B / KB / MB / GB，按 1024 进制）。 */
function formatSize(size: number): string {
  if (size < 1024) return `${size} B`
  if (size < 1024 * 1024) return `${(size / 1024).toFixed(1)} KB`
  if (size < 1024 * 1024 * 1024) return `${(size / 1024 / 1024).toFixed(2)} MB`
  return `${(size / 1024 / 1024 / 1024).toFixed(2)} GB`
}
</script>

<template>
  <div class="hex-page">
    <!-- 工具条 -->
    <el-card shadow="never" class="panel toolbar">
      <div class="toolbar-rows">
        <div class="row">
          <span class="lb">{{ t('pages.hexViewer.fileName') }}</span>
          <template v-if="fileA">
            <span class="file-path">{{ fileA.path }}</span>
            <span class="file-size">{{ t('pages.hexViewer.fileSize') }}: {{ formatSize(fileA.size) }}</span>
          </template>
          <span v-else class="hint">{{ t('pages.hexViewer.noFile') }}</span>
          <el-button size="small" type="primary" :disabled="!nativeAvailable" :icon="FolderOpened" @click="pickFile('a')">
            {{ t('pages.hexViewer.open') }}
          </el-button>
        </div>
        <div class="row">
          <el-checkbox :model-value="compareOn" size="small" @change="toggleCompare">
            {{ compareOn && fileB ? t('pages.hexViewer.compareOn') : t('pages.hexViewer.compare') }}
          </el-checkbox>
          <span v-if="compareOn && fileB" class="file-path file-path-sm">{{ fileB.path }}</span>
          <span v-if="compareOn" class="hint diff-legend">{{ t('pages.hexViewer.diffLegend') }}</span>
        </div>
        <div class="row">
          <span class="lb">{{ t('pages.hexViewer.jumpLabel') }}</span>
          <el-input
            v-model="jumpText"
            size="small"
            class="jump-input"
            :placeholder="t('pages.hexViewer.jumpHint')"
            :disabled="!fileA"
            @keyup.enter="jump"
          />
          <el-button size="small" :disabled="!fileA" @click="jump">{{ t('pages.hexViewer.jump') }}</el-button>
          <span class="lb lb-search">{{ t('pages.hexViewer.searchLabel') }}</span>
          <el-input
            v-model="searchPattern"
            size="small"
            class="search-input"
            :placeholder="t('pages.hexViewer.searchHint')"
            :disabled="!fileA"
            @keyup.enter="runSearch"
          />
          <el-button size="small" :loading="searching" :disabled="!fileA" :icon="Search" @click="runSearch">
            {{ searching ? t('pages.hexViewer.searching') : t('pages.hexViewer.search') }}
          </el-button>
          <template v-if="searchHits.length > 0">
            <el-button size="small" :icon="Search" @click="nextHit">{{ t('pages.hexViewer.searchNext') }}</el-button>
            <span class="hint">
              {{ t('pages.hexViewer.searchHits', { count: searchHits.length }) }}
            </span>
            <el-button v-if="searchTruncated" size="small" text :icon="Search" @click="resumeSearch">
              {{ t('pages.hexViewer.searchResume') }}
            </el-button>
          </template>
        </div>
      </div>
    </el-card>

    <!-- 十六进制主体 -->
    <el-card shadow="never" class="panel view-panel">
      <div ref="scrollerRef" class="hex-scroller" @scroll.passive="onScroll">
        <div class="hex-inner" :style="{ height: `${Math.max(totalRows, 1) * ROW_HEIGHT}px` }">
          <div class="header-row">
            <span class="cell-offset">{{ t('pages.hexViewer.colOffset') }}</span>
            <span class="cell-hex">{{ t('pages.hexViewer.colHex') }}</span>
            <span class="cell-ascii">{{ t('pages.hexViewer.colAscii') }}</span>
          </div>
          <template v-if="fileA">
            <div
              v-for="row in windowRows"
              :key="row.index"
              class="hex-row"
              :style="{ transform: `translateY(${row.top}px)` }"
            >
              <span class="cell-offset">{{ toOffsetHex(row.index) }}</span>
              <span class="cell-hex">
                <span
                  v-for="column in BYTES_PER_ROW"
                  :key="column"
                  class="byte"
                  :class="{ 'is-diff': isDiff(row.bytes, row.bytesB, column - 1), 'is-gap': column === 8 }"
                >
                  {{ row.bytes && column - 1 < row.bytes.length ? toHex(row.bytes[column - 1]!) : '  ' }}
                </span>
              </span>
              <span class="cell-ascii">{{ asciiOf(row.bytes) }}</span>
            </div>
          </template>
          <div v-else class="empty">{{ t('pages.hexViewer.noFile') }}</div>
        </div>
      </div>
    </el-card>

    <div class="note">
      <span class="note-title">{{ t('pages.hexViewer.noteTitle') }}</span>
      <ul class="note-list">
        <li>{{ t('pages.hexViewer.noteChunk') }}</li>
        <li>{{ t('pages.hexViewer.noteSearch') }}</li>
        <li>{{ t('pages.hexViewer.noteCompare') }}</li>
      </ul>
    </div>
  </div>
</template>

<style scoped lang="scss">
.hex-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.panel {
  min-width: 0;

  :deep(.el-card__body) {
    padding: 12px 16px;
  }
}

.toolbar {
  flex-shrink: 0;
}

.toolbar-rows {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.row {
  display: flex;
  align-items: center;
  gap: 10px;
  min-height: 30px;
  flex-wrap: wrap;
}

.lb {
  flex: 0 0 auto;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  white-space: nowrap;
}

.lb-search {
  margin-left: 16px;
}

.jump-input {
  width: 200px;
}

.search-input {
  width: 280px;
}

.file-path {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-regular);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.file-path-sm {
  max-width: 420px;
}

.file-size {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  font-variant-numeric: tabular-nums;
}

.hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.diff-legend {
  color: var(--el-color-danger);
}

.view-panel {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    padding-top: 0;
  }
}

.hex-scroller {
  height: 100%;
  overflow: auto;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--el-fill-color-blank);
}

.hex-inner {
  position: relative;
  min-height: 100%;
  font-family: var(--el-font-family, monospace);
  font-variant-numeric: tabular-nums;
}

.header-row {
  position: sticky;
  top: 0;
  z-index: 1;
  display: flex;
  gap: 16px;
  padding: 4px 12px;
  background: var(--el-fill-color-light);
  border-bottom: 1px solid var(--el-border-color-lighter);
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.hex-row {
  position: absolute;
  left: 0;
  right: 0;
  display: flex;
  gap: 16px;
  padding: 2px 12px;
  font-size: var(--yd-font-xs);
  line-height: 17px;
  white-space: pre;
  color: var(--el-text-color-primary);
}

.cell-offset {
  flex: 0 0 88px;
  color: var(--el-text-color-secondary);
}

.cell-hex {
  flex: 0 0 auto;
}

.cell-ascii {
  flex: 1;
  color: var(--el-text-color-regular);
}

.byte {
  display: inline-block;
  width: 2.4em;
  border-radius: 2px;

  &.is-gap {
    margin-right: 0.8em;
  }

  &.is-diff {
    background: var(--el-color-danger-light-7);
    color: var(--el-color-danger);
    font-weight: 600;
  }
}

.empty {
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 300px;
  font-size: var(--yd-font-sm);
  color: var(--el-text-color-secondary);
}

.note {
  flex-shrink: 0;
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.note-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-secondary);
}

.note-list {
  margin: 0;
  padding-left: 18px;
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}
</style>
