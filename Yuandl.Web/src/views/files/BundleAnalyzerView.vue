<!--
  工具：Bundle 体积分析（菜单：文件工具）
  路由：/management/bundle-analyzer
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：hostApi.file、hostApi.native
-->

<script setup lang="ts">
/**
 * Bundle 体积分析器（#26）。
 *
 * 数据来源二选一：
 * 1. 宿主扫描目录（native.BundleStatsScan —— 全部文件的「相对路径 + 字节」平铺清单）；
 * 2. 拖入 stats.json（纯前端解析 webpack assets/modules 或通用 {name|path, size|value} 数组）。
 *
 * 聚合/树图/排序全在前端（宿主只出原始清单），维度切换不过桥。
 * 树图复用 `utils/treemap.ts` 的 squarify；填充色全部走 CSS 变量（色值门禁）。
 */

import { squarify } from '@/utils/treemap'
import { hostApi, isDomainAvailable } from '@/api/host'
import type { BundleFileEntryDto } from '@/types/host'
import { FolderOpened, VideoPause } from '@element-plus/icons-vue'

defineOptions({ name: 'files-bundle-analyzer' })

const { t } = useI18n()

const fileBridgeAvailable = computed(() => isDomainAvailable('file'))

/* 数据 */
const analyzing = ref(false)
/** 停止中：已点停止、宿主还没在下一个检查点真正打断 */
const stopping = ref(false)
/** 被用户停止（数据为部分结果，界面给出明确标注） */
const canceled = ref(false)
const scannedFolder = ref('')
const totalBytes = ref(0)
const truncated = ref(false)
/** 统一数据形状：宿主与 stats.json 解析共用 */
const entries = ref<BundleFileEntryDto[]>([])
const dropActive = ref(false)
const sourceLabel = ref('')

/* 视图 */
/** 分组维度：`ext` 按文件扩展名分组、`dir` 按顶层目录分组 */
type GroupMode = 'ext' | 'dir'
const groupMode = ref<GroupMode>('dir')

const TREE_W = 860
const TREE_H = 380

/** 分组结果（树图 + 列表共用） */
interface GroupItem {
  /** 分组键：`ext` 模式下是扩展名（无扩展名为 `(none)`），`dir` 模式下是顶层目录名 */
  key: string
  /** 该组内所有文件的字节数之和 */
  bytes: number
  /** 该组包含的文件数 */
  count: number
}

/** 取路径最后一段的扩展名（小写）；无扩展名返回 `(none)`，桶里自成一类。 */
function extensionOf(path: string): string {
  const name = path.slice(path.lastIndexOf('/') + 1)
  const dot = name.lastIndexOf('.')
  return dot > 0 ? name.slice(dot + 1).toLowerCase() : '(none)'
}

const groups = computed<GroupItem[]>(() => {
  const map = new Map<string, GroupItem>()
  for (const entry of entries.value) {
    const key = groupMode.value === 'ext' ? extensionOf(entry.path) : topLevelOf(entry.path)
    const item = map.get(key) ?? { key, bytes: 0, count: 0 }
    item.bytes += entry.size
    item.count += 1
    map.set(key, item)
  }
  return [...map.values()].sort((a, b) => b.bytes - a.bytes)
})

/** 取路径的第一段作为顶层目录名；根目录下的文件归到「根目录」桶。 */
function topLevelOf(path: string): string {
  const slash = path.indexOf('/')
  return slash < 0 ? t('pages.bundleAnalyzer.rootLabel') : path.slice(0, slash)
}

const treeRects = computed(() =>
  squarify(
    groups.value.slice(0, 40).map((group) => ({ value: group.bytes })),
    TREE_W,
    TREE_H,
  ),
)

const treeTotal = computed(() => groups.value.reduce((sum, group) => sum + group.bytes, 0))

/** 树图配色索引（CSS 变量循环，色值门禁安全） */
const PALETTE_VARS = [
  'var(--el-color-primary-light-7)',
  'var(--el-color-success-light-7)',
  'var(--el-color-warning-light-7)',
  'var(--el-color-danger-light-7)',
  'var(--el-color-primary-light-8)',
  'var(--el-color-success-light-8)',
]

/** 按序号循环取树图配色（索引取模，超过调色板长度自动回绕）。 */
function fillOf(index: number): string {
  return PALETTE_VARS[index % PALETTE_VARS.length]
}

/** 文件清单（按体积降序，前 300 条） */
const fileList = computed(() =>
  [...entries.value].sort((a, b) => b.size - a.size).slice(0, 300),
)

/* 动作 */

async function pickFolder(): Promise<void> {
  try {
    const picked = await hostApi.file.pickFolder()
    if (!picked?.path) {
      return
    }

    analyzing.value = true
    stopping.value = false
    canceled.value = false
    const result = await hostApi.native.bundleStatsScan(picked.path)
    entries.value = result.files
    scannedFolder.value = result.folder
    totalBytes.value = result.totalBytes
    truncated.value = result.truncated
    canceled.value = result.canceled === true
    sourceLabel.value = result.folder
    if (result.canceled) {
      ElMessage.info(
        t('pages.bundleAnalyzer.scanCancelledPartial', {
          count: result.files.length,
        }),
      )
    }
  } catch (error) {
    ElMessage.error(t('pages.bundleAnalyzer.scanFailed', { msg: describeError(error) }))
  } finally {
    analyzing.value = false
    stopping.value = false
  }
}

/**
 * 停止当前扫描（幂等）。
 *
 * 服务层按目录/文件检查取消令牌，取消后以 `canceled=true` 返回部分清单，
 * 已收集的条目保留并在界面上标注「已停止」。
 */
async function stopScan(): Promise<void> {
  if (stopping.value) {
    return
  }
  stopping.value = true
  try {
    await hostApi.native.bundleStatsStop()
  } catch {
    // 停止失败不阻断流程：扫描最终仍会自然结束
    stopping.value = false
  }
}

onBeforeUnmount(() => {
  // 🔴 关闭页面时取消扫描：不留孤儿线程与文件句柄
  if (analyzing.value) {
    void hostApi.native.bundleStatsStop().catch(() => undefined)
  }
})

/** 把任意异常统一转成可读文案（捕获到的非 Error 值也不会显示成 `[object Object]`）。 */
function describeError(error: unknown): string {
  return error instanceof Error ? error.message : String(error)
}

/** 宽松解析 stats.json：找第一个「对象数组且元素含名称字段 + 数字体积字段」 */
function parseStatsJson(text: string): BundleFileEntryDto[] {
  const root: unknown = JSON.parse(text)
  const found = findEntries(root)
  if (found.length === 0) {
    throw new Error('no-entries')
  }

  return found
}

const NAME_KEYS = ['name', 'path', 'label', 'id', 'file']
const SIZE_KEYS = ['size', 'value', 'gzipSize', 'statSize', 'renderedLength']

/**
 * 递归找出所有「名称字段 + 数字体积字段」同时存在的对象。
 * 限深 6 层防环与深嵌套，按名称键/体积键的候选名依次匹配，兼容 webpack / rollup 多种 stats 结构。
 */
function findEntries(node: unknown, depth = 0): BundleFileEntryDto[] {
  if (depth > 6 || node === null || typeof node !== 'object') {
    return []
  }

  if (Array.isArray(node)) {
    const fromArray = node.flatMap((item) => findEntries(item, depth + 1))
    if (fromArray.length > 0) {
      return fromArray
    }

    return []
  }

  const record = node as Record<string, unknown>
  const name = NAME_KEYS.map((key) => record[key]).find(
    (value) => typeof value === 'string' && value.length > 0,
  )
  const size = SIZE_KEYS.map((key) => record[key]).find(
    (value) => typeof value === 'number' && Number.isFinite(value),
  )
  if (typeof name === 'string' && typeof size === 'number') {
    return [{ path: name, size: Math.round(size) }]
  }

  // webpack stats：assets / modules 命中在子对象里
  for (const value of Object.values(record)) {
    if (Array.isArray(value) && value.length > 0 && typeof value[0] === 'object') {
      const nested = findEntries(value, depth + 1)
      if (nested.length > 0) {
        return nested
      }
    }
  }

  return []
}

/** 拖入 stats.json：读文本 → 宽松解析 → 灌入表格；解析不出条目时只提示不覆盖现有数据。 */
function onDrop(event: DragEvent): void {
  dropActive.value = false
  const file = event.dataTransfer?.files?.[0]
  if (!file) {
    return
  }

  const reader = new FileReader()
  reader.onload = () => {
    try {
      const parsed = parseStatsJson(String(reader.result ?? ''))
      entries.value = parsed
      totalBytes.value = parsed.reduce((sum, entry) => sum + entry.size, 0)
      truncated.value = false
      scannedFolder.value = ''
      sourceLabel.value = file.name
      ElMessage.success(t('pages.bundleAnalyzer.statsLoaded', { count: parsed.length }))
    } catch {
      ElMessage.error(t('pages.bundleAnalyzer.parseFailed'))
    }
  }
  reader.readAsText(file)
}

/** 字节数转人类可读单位（B / KB / MB，按 1024 进制）。 */
function formatBytes(bytes: number): string {
  if (bytes < 1024) {
    return `${bytes} B`
  }

  if (bytes < 1024 * 1024) {
    return `${(bytes / 1024).toFixed(1)} KB`
  }

  return `${(bytes / (1024 * 1024)).toFixed(2)} MB`
}

/** 单条目占总体积的百分比（保留一位小数）；总体积为 0 时返回 `0%` 避免除零。 */
function sharePercent(bytes: number): string {
  if (treeTotal.value <= 0) {
    return '0%'
  }

  return `${((bytes / treeTotal.value) * 100).toFixed(1)}%`
}
</script>

<template>
  <div class="page">
    <el-card shadow="never" class="panel">
      <template #header>
        <div class="toolbar">
          
          <el-button type="primary" size="small" :disabled="!fileBridgeAvailable || analyzing" :icon="FolderOpened" @click="pickFolder">
            {{ t('pages.bundleAnalyzer.pickFolder') }}
          </el-button>
          <el-button v-if="analyzing" type="danger" size="small" plain :loading="stopping" :icon="VideoPause" @click="stopScan">
            {{ t('pages.bundleAnalyzer.stopScan') }}
          </el-button>
          <span v-if="!fileBridgeAvailable" class="warn-text">{{ t('pages.bundleAnalyzer.noNative') }}</span>
          <el-radio-group v-model="groupMode" class="group-switch">
            <el-radio-button value="dir">{{ t('pages.bundleAnalyzer.byDir') }}</el-radio-button>
            <el-radio-button value="ext">{{ t('pages.bundleAnalyzer.byExt') }}</el-radio-button>
          </el-radio-group>
        </div>
      </template>

      <div
        class="drop-zone"
        :class="{ active: dropActive }"
        @dragover.prevent="dropActive = true"
        @dragleave.prevent="dropActive = false"
        @drop.prevent="onDrop"
      >
        <template v-if="entries.length === 0">
          <div v-if="analyzing" class="empty-line">{{ t('pages.bundleAnalyzer.analyzing') }}</div>
          <div v-else class="empty-line">
            <div>{{ t('pages.bundleAnalyzer.empty') }}</div>
            <div class="format-hint">{{ t('pages.bundleAnalyzer.dropHint') }}</div>
          </div>
        </template>
        <template v-else>
          <div class="stats-row">
            <span class="folder-label">{{ sourceLabel }}</span>
            <el-tag v-if="truncated" type="warning" size="small">{{ t('pages.bundleAnalyzer.scanTruncated') }}</el-tag>
            <el-tag v-if="canceled" type="info" size="small">{{ t('pages.bundleAnalyzer.scanCancelled') }}</el-tag>
            <span class="stat">{{ t('pages.bundleAnalyzer.totalLabel') }}: {{ formatBytes(totalBytes) }}</span>
            <span class="stat">{{ t('pages.bundleAnalyzer.filesLabel') }}: {{ entries.length }}</span>
          </div>

          <div class="treemap-wrap">
            <svg :viewBox="`0 0 ${TREE_W} ${TREE_H}`" class="treemap" role="img">
              <g v-for="(rect, index) in treeRects" :key="groups[index]?.key">
                <rect
                  :x="rect.x"
                  :y="rect.y"
                  :width="rect.width"
                  :height="rect.height"
                  :fill="fillOf(index)"
                  stroke="var(--el-bg-color)"
                  stroke-width="1"
                >
                  <title>
                    {{ groups[index]?.key }} — {{ formatBytes(groups[index]?.bytes ?? 0) }}（{{ sharePercent(groups[index]?.bytes ?? 0) }}）
                  </title>
                </rect>
                <text
                  v-if="rect.width > 70 && rect.height > 22"
                  :x="rect.x + 6"
                  :y="rect.y + 16"
                  class="rect-label"
                >
                  {{ groups[index]?.key }}
                </text>
                <text
                  v-if="rect.width > 90 && rect.height > 40"
                  :x="rect.x + 6"
                  :y="rect.y + 32"
                  class="rect-sub"
                >
                  {{ formatBytes(groups[index]?.bytes ?? 0) }} · {{ sharePercent(groups[index]?.bytes ?? 0) }}
                </text>
              </g>
            </svg>
          </div>

          <div class="list-title">{{ t('pages.bundleAnalyzer.listTitle') }}</div>
          <el-table :data="fileList" size="small" stripe max-height="320">
            <el-table-column :label="t('pages.bundleAnalyzer.colPath')" min-width="360">
              <template #default="{ row }">
                <span class="mono">{{ row.path }}</span>
              </template>
            </el-table-column>
            <el-table-column label="Size" width="110" align="right">
              <template #default="{ row }">{{ formatBytes(row.size) }}</template>
            </el-table-column>
            <el-table-column :label="t('pages.bundleAnalyzer.colShare')" width="140">
              <template #default="{ row }">
                <div class="share-cell">
                  <div class="share-bar" :style="{ width: sharePercent(row.size) }" />
                  <span class="share-text">{{ sharePercent(row.size) }}</span>
                </div>
              </template>
            </el-table-column>
          </el-table>
        </template>
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.page {
  display: flex;
  flex-direction: column;
  gap: var(--ydl-space-4);
  min-height: 0;
  height: 100%;
}

.panel {
  display: flex;
  flex-direction: column;
  min-height: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    min-height: 0;
    flex: 1;
  }
}

.panel-title {
  font-weight: 600;
}

.toolbar {
  display: flex;
  align-items: center;
  gap: var(--ydl-space-3);
  flex-wrap: wrap;
}

.warn-text {
  color: var(--el-color-warning);
  font-size: var(--ydl-font-sm);
}

.group-switch {
  margin-left: auto;
}

.drop-zone {
  border: 1px dashed var(--el-border-color);
  border-radius: 6px;
  background: var(--el-fill-color-extra-light);
  padding: var(--ydl-space-4);
  min-height: 420px;
  display: flex;
  flex-direction: column;
  gap: var(--ydl-space-3);
  min-height: 0;
  flex: 1;
  overflow: auto;

  &.active {
    border-color: var(--el-color-primary);
    background: var(--el-color-primary-light-9);
  }
}

.empty-line {
  margin: auto;
  color: var(--el-text-color-secondary);
  text-align: center;
}

.format-hint {
  margin-top: var(--ydl-space-2);
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-placeholder);
}

.stats-row {
  display: flex;
  align-items: center;
  gap: var(--ydl-space-3);
  flex-wrap: wrap;
}

.folder-label {
  font-weight: 600;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.stat {
  color: var(--el-text-color-secondary);
  font-size: var(--ydl-font-sm);
}

.treemap-wrap {
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  overflow: hidden;
}

.treemap {
  display: block;
  width: 100%;
  height: auto;
}

.rect-label {
  font-size: 12px;
  fill: var(--el-text-color-primary);
}

.rect-sub {
  font-size: 11px;
  fill: var(--el-text-color-secondary);
}

.list-title {
  font-size: var(--ydl-font-sm);
  color: var(--el-text-color-secondary);
}

.mono {
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--ydl-font-xs);
  word-break: break-all;
}

.share-cell {
  display: flex;
  align-items: center;
  gap: var(--ydl-space-2);
}

.share-bar {
  height: 8px;
  border-radius: 4px;
  background: var(--el-color-primary-light-5);
  min-width: 2px;
}

.share-text {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}
</style>
