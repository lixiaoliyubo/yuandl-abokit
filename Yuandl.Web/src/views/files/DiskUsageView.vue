<script setup lang="ts">

import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import { HostMessageNames } from '@/api/messages'
import { HostCallError, onHostEvent, formatHostError } from '@/api/bridge'
import PageSkeleton from '@/components/PageSkeleton.vue'
import { usePageTask } from '@/composables/usePageTask'
import type { DiskUsageDrive, DiskUsageNode, DiskUsageOutcome } from '@/types/host'
import { rectCanLabel, squarify, type TreemapRect } from '@/utils/treemap'
import { FolderOpened, Position } from '@element-plus/icons-vue'
defineOptions({ name: "management-disk-usage" });

/**
 * 磁盘空间分析（Treemap 下钻）
 * ----------------------------------------------------------------------------
 * 交互模型：**一次只扫一层**。点一个目录 → 把它设为根再请求一次；
 * 面包屑回退。宿主侧的 `native.DiskUsageScan` 内部递归累加体积，
 * 但只把该层的直接子项回给前端 —— 整棵树序列化进渲染进程会直接卡死。
 *
 * 树图算法在 `utils/treemap.ts`（squarified，纯函数）。
 * 颜色不按"文件夹/文件"区分，而按**体积分档**：一眼能看出谁是大头，
 * 比五花八门的分类色更有信息量（分类信息在图标与后缀里已经有了）。
 */

const { t } = useI18n()

const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const fileBridgeAvailable = computed(() => isDomainAvailable('file'))

/** 当前根路径（空串 = 「此电脑」虚拟根） */
const currentPath = ref('')
const loading = ref(false)
/** 是否正在「停止中」——已点停止、但宿主还没真正打断递归遍历 */
const stopping = ref(false)
const outcome = ref<DiskUsageOutcome | null>(null)
const drives = ref<DiskUsageDrive[]>([])

/** 面包屑（从磁盘根到当前节点的路径段） */
const crumbs = computed(() => {
  const path = currentPath.value
  if (!path) {
    return [] as Array<{ label: string; path: string }>
  }
  const parts = path.replace(/\\/g, '/').split('/').filter(Boolean)
  const list: Array<{ label: string; path: string }> = []
  let acc = ''
  for (const part of parts) {
    // 第一段形如 `C:` 时不加分隔符
    acc = acc === '' ? part : `${acc}/${part}`
    list.push({ label: part, path: acc })
  }
  return list
})

/** 子项（按大小降序，宿主已排好） */
const children = computed<DiskUsageNode[]>(() => outcome.value?.children ?? [])

/** 树图容器尺寸（用 ResizeObserver 跟随） */
const canvasBox = ref<HTMLElement | null>(null)
const boxWidth = ref(0)
const boxHeight = ref(0)
let observer: ResizeObserver | null = null

/** 当前悬停项（用于右侧/下方详情） */
const hoverIndex = ref(-1)
const hoverNode = computed<DiskUsageNode | null>(() => (hoverIndex.value >= 0 ? children.value[hoverIndex.value] ?? null : null))

/** 落选"其它"的合计（宿主合并的尾部项） */
const othersCount = computed(() => outcome.value?.othersCount ?? 0)
const othersSize = computed(() => outcome.value?.othersSize ?? 0)

const totalSize = computed(() => outcome.value?.totalSize ?? 0)

/* -------------------------------------------------------------------------- */
/* 数据                                                                         */
/* -------------------------------------------------------------------------- */

function toMessage(cause: unknown): string {
  return formatHostError(cause)
}

/** 加载磁盘。 */
async function loadDrives(): Promise<void> {
  if (!nativeBridgeAvailable.value) {
    return
  }
  try {
    drives.value = await hostApi.native.diskUsageDrives()
  } catch (cause: unknown) {
    ElMessage.error(t('pages.diskUsage.drivesFailed', { msg: toMessage(cause) }))
  }
}

/** 扫描。 */
async function scan(path: string): Promise<void> {
  if (!nativeBridgeAvailable.value) {
    ElMessage.warning(t('pages.diskUsage.needHost'))
    return
  }
  loading.value = true
  stopping.value = false
  progress.value = null
  try {
    outcome.value = await hostApi.native.diskUsageScan(path)
    currentPath.value = outcome.value.path
    hoverIndex.value = -1
    if (outcome.value.drives && outcome.value.drives.length > 0) {
      drives.value = outcome.value.drives
    }
  } catch (cause: unknown) {
    // 🔴 取消不是错误：用户主动点的「停止」，不该弹红色错误条。
    //    已有的结果保持不变（不清空 outcome），用户还能继续看之前扫出来的内容。
    if (isScanCancelled(cause)) {
      ElMessage.info(t('pages.diskUsage.scanCancelled'))
      return
    }
    ElMessage.error(t('pages.diskUsage.scanFailed', { msg: toMessage(cause) }))
  } finally {
    loading.value = false
    stopping.value = false
    progress.value = null
  }
}

/**
 * 停止当前正在进行的扫描。
 *
 * 🔴 为什么要有「停止中」中间态：宿主收到取消请求后，递归遍历要在下一个
 *    检查点（每处理一个文件）才真正停下 —— 大目录里可能有几十万文件，
 *    但检查点是文件级的，实际延迟在毫秒级。把「正在停止」显式画出来，
 *    用户不会以为按钮没生效而连点。
 */
async function stopScan(): Promise<void> {
  if (!loading.value || stopping.value) {
    return
  }
  stopping.value = true
  try {
    await hostApi.native.diskUsageCancel()
  } catch (cause: unknown) {
    // 停止失败不该阻断流程：扫描最终仍会因超时或完成而结束
    ElMessage.warning(t('pages.diskUsage.stopFailed', { msg: toMessage(cause) }))
    stopping.value = false
  }
}

/**
 * 判断异常是否是「扫描被取消」。
 *
 * 宿主用 `code = "ScanCancelled"` 区分取消与真实失败（见 NativeBridge.DiskUsage.cs）。
 */
function isScanCancelled(cause: unknown): boolean {
  return cause instanceof HostCallError && cause.code === 'ScanCancelled'
}

/* ------------------------------ 实时进度 ------------------------------ */
/**
 * 扫描进度（宿主 `diskusage.progress` 事件回推）。
 *
 * 🔴 为什么要它：扫 `C:\` 这类根目录要几秒到几十秒，原来只有一颗转圈 loading，
 * 用户看不出到底在动还是卡死。现在实时显示「正在统计哪个目录 + 已扫字节/文件数 + 进度条」。
 * 事件由宿主侧节流（400 文件 / 120ms），前端直接渲染即可，不必再做防抖。
 */
interface ScanProgressPayload {
  currentDir: string
  scannedBytes: number
  scannedFiles: number
  scannedDirs: number
  scannedEntries: number
  totalBudget: number
  percent: number
  elapsedMs: number
}

const progress = ref<ScanProgressPayload | null>(null)

let offProgress: (() => void) | null = null

onMounted(() => {
  offProgress = onHostEvent<ScanProgressPayload>(HostMessageNames.DiskUsageProgress, (payload) => {
    progress.value = payload
  })
})

onBeforeUnmount(() => {
  offProgress?.()
  offProgress = null
})

/**
 * 扫描在跑 → 登记为页面任务：关闭标签页前确认，并立即让宿主取消遍历。
 */
usePageTask({
  id: 'disk-usage-scan',
  label: 'pages.diskUsage.taskScanning',
  active: computed(() => loading.value),
  stop: stopScan,
})

/** 下钻到目标位置。 */
function drillInto(node: DiskUsageNode): void {
  if (!node.isDirectory) {
    return
  }
  void scan(node.path)
}

/** 返回上一级目录。 */
function goUp(): void {
  const list = crumbs.value
  if (list.length <= 1) {
    void scan('')
    return
  }
  void scan(list[list.length - 2].path)
}

/** 选取文件夹。 */
async function pickFolder(): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning(t('pages.diskUsage.noFolderDialog'))
    return
  }
  try {
    const picked = await hostApi.file.pickFolder({ title: t('pages.diskUsage.pickDirTitle') })
    if (picked.canceled || !picked.path) {
      return
    }
    await scan(picked.path)
  } catch (cause: unknown) {
    ElMessage.error(t('pages.diskUsage.pickDirFailed', { msg: toMessage(cause) }))
  }
}

/** 打开节点。 */
async function openNode(node: DiskUsageNode): Promise<void> {
  if (!nativeBridgeAvailable.value) {
    return
  }
  try {
    await hostApi.native.revealInExplorer(node.path)
  } catch (cause: unknown) {
    ElMessage.error(t('pages.diskUsage.locateFailed', { msg: toMessage(cause) }))
  }
}

/* -------------------------------------------------------------------------- */
/* 树图                                                                         */
/* -------------------------------------------------------------------------- */

const rects = computed<TreemapRect[]>(() => {
  if (boxWidth.value <= 0 || boxHeight.value <= 0) {
    return []
  }
  return squarify(
    children.value.map((node) => ({ value: node.size })),
    boxWidth.value,
    boxHeight.value,
  )
})

/** 体积分档（按当前层最大项的比例），用于配色 */
function sizeTier(node: DiskUsageNode): 0 | 1 | 2 | 3 {
  if (totalSize.value <= 0) {
    return 3
  }
  const ratio = node.size / totalSize.value
  if (ratio >= 0.25) {
    return 0
  }
  if (ratio >= 0.08) {
    return 1
  }
  if (ratio >= 0.02) {
    return 2
  }
  return 3
}

/** 按档位取色 —— 走 Element Plus 的主题色变量，随明暗主题联动 */
const TIER_BG = [
  'var(--el-color-primary)',
  'var(--el-color-primary-light-3)',
  'var(--el-color-primary-light-5)',
  'var(--el-color-primary-light-8)',
]

/** 返回层级样式。 */
function tierStyle(node: DiskUsageNode): Record<string, string> {
  const tier = sizeTier(node)
  return {
    background: TIER_BG[tier],
    // 深底配白字、浅底配深字，保证任何主题下都够对比度
    color: tier <= 2 ? 'var(--el-color-white)' : 'var(--el-text-color-primary)',
  }
}

/** 返回矩形样式。 */
function rectStyle(rect: TreemapRect, node: DiskUsageNode): Record<string, string> {
  const gap = 1
  return {
    left: `${rect.x + gap}px`,
    top: `${rect.y + gap}px`,
    width: `${Math.max(0, rect.width - gap * 2)}px`,
    height: `${Math.max(0, rect.height - gap * 2)}px`,
    ...tierStyle(node),
  }
}

/** 格式化字节。 */
function formatBytes(bytes: number): string {
  if (!bytes || bytes < 0) {
    return '0 B'
  }
  const units = ['B', 'KB', 'MB', 'GB', 'TB']
  let value = bytes
  let index = 0
  while (value >= 1024 && index < units.length - 1) {
    value /= 1024
    index++
  }
  return `${index === 0 ? value : value.toFixed(1)} ${units[index]}`
}

/** 返回百分比。 */
function percentOf(size: number): string {
  if (totalSize.value <= 0) {
    return '0%'
  }
  const pct = (size / totalSize.value) * 100
  return pct >= 10 ? `${pct.toFixed(0)}%` : `${pct.toFixed(1)}%`
}

/** 驱动器用量比（顶部条形图） */
function driveUsedRatio(drive: DiskUsageDrive): number {
  if (drive.totalBytes <= 0) {
    return 0
  }
  return Math.min(1, (drive.totalBytes - drive.freeBytes) / drive.totalBytes)
}

/** 返回磁盘 Bar 颜色。 */
function driveBarColor(drive: DiskUsageDrive): string {
  const ratio = driveUsedRatio(drive)
  if (ratio >= 0.9) {
    return 'var(--el-color-danger)'
  }
  if (ratio >= 0.75) {
    return 'var(--el-color-warning)'
  }
  return 'var(--el-color-primary)'
}

/* -------------------------------------------------------------------------- */
/* 生命周期                                                                     */
/* -------------------------------------------------------------------------- */

watch(boxWidth, () => {
  // 尺寸变化时清掉悬停态，否则高亮框会停在旧位置
  hoverIndex.value = -1
})

onMounted(async () => {
  if (canvasBox.value) {
    observer = new ResizeObserver((entries) => {
      for (const entry of entries) {
        boxWidth.value = entry.contentRect.width
        boxHeight.value = entry.contentRect.height
      }
    })
    observer.observe(canvasBox.value)
  }
  await loadDrives()
  if (nativeBridgeAvailable.value) {
    await scan('')
  }
})

onBeforeUnmount(() => {
  observer?.disconnect()
  observer = null
})
</script>

<template>
  <div class="disk-usage">
    <el-card shadow="never" class="toolbar">
      <div class="toolbar-row">
        <el-button @click="goUp" :disabled="!outcome && !currentPath">{{ t('pages.diskUsage.up') }}</el-button>
        <el-button :disabled="!fileBridgeAvailable" :icon="FolderOpened" @click="pickFolder">{{ t('pages.diskUsage.pickDir') }}</el-button>
        <!-- 🔴 扫描/停止二选一：同一按钮二态 —— 空闲主色「刷新」，扫描中红色「停止」。
             大目录（几十万文件）要扫几十秒，没有停止键用户只能干等或切页（切页也不会真停）。 -->
        <el-button
          :type="loading ? 'danger' : 'primary'"
          :loading="stopping"
          :disabled="!fileBridgeAvailable && !loading"
          @click="loading ? stopScan() : scan(currentPath)"
        >
          {{ loading ? (stopping ? t('pages.diskUsage.stopping') : t('pages.diskUsage.stop')) : t('pages.diskUsage.refresh') }}
        </el-button>

        <el-divider direction="vertical" />

        <el-breadcrumb separator="/" class="crumbs">
          <el-breadcrumb-item>
            <a class="crumb-link" @click.prevent="scan('')">{{ t('pages.diskUsage.thisPc') }}</a>
          </el-breadcrumb-item>
          <el-breadcrumb-item v-for="(crumb, index) in crumbs" :key="crumb.path">
            <a class="crumb-link" :class="{ current: index === crumbs.length - 1 }" @click.prevent="scan(crumb.path)">
              {{ crumb.label }}
            </a>
          </el-breadcrumb-item>
        </el-breadcrumb>
      </div>

      <div v-if="drives.length > 0" class="drive-row">
        <div v-for="drive in drives" :key="drive.name" class="drive-item" @click="scan(drive.name + '\\')">
          <div class="drive-head">
            <span class="drive-name">{{ drive.name }}<span v-if="drive.label" class="drive-label"> · {{ drive.label }}</span></span>
            <span class="drive-free">{{ t('pages.diskUsage.available', { free: formatBytes(drive.freeBytes), total: formatBytes(drive.totalBytes) }) }}</span>
          </div>
          <div class="drive-bar">
            <div class="drive-bar-fill" :style="{ width: `${driveUsedRatio(drive) * 100}%`, background: driveBarColor(drive) }" />
          </div>
        </div>
      </div>
    </el-card>

    <!-- 扫描中的实时进度：大目录（C:\）要几十秒，光转圈看不出是在干活还是卡死。
         放在 .body 之外因为 .body 是两列 grid，插进去会把树图挤到第三格。 -->
    <el-card v-if="loading && progress" shadow="never" class="progress-card">
      <div class="progress-head">
        <span class="progress-title">{{ t('pages.diskUsage.scanning') }}</span>
        <span class="progress-stat">
          {{ t('pages.diskUsage.scanned', {
            bytes: formatBytes(progress.scannedBytes),
            files: progress.scannedFiles.toLocaleString(),
            dirs: progress.scannedDirs.toLocaleString(),
            elapsed: (progress.elapsedMs / 1000).toFixed(1),
          }) }}
        </span>
      </div>
      <el-progress
        :percentage="progress.percent"
        :stroke-width="8"
        :show-text="false"
        striped
        striped-flow
      />
      <div class="progress-foot">
        <div class="progress-dir mono" :title="progress.currentDir">{{ progress.currentDir }}</div>
        <!-- 🔴 进度卡上的停止入口：扫描时用户视线在进度条上，
             工具栏那个按钮可能在视野之外。 -->
        <el-button
          class="progress-stop"
          type="danger"
          plain
          size="small"
          :loading="stopping"
          :disabled="stopping"
          @click="stopScan"
        >
          {{ stopping ? t('pages.diskUsage.stopping') : t('pages.diskUsage.stop') }}
        </el-button>
      </div>
    </el-card>

    <div class="body">
      <el-card v-loading="loading" shadow="never" class="map-card">
        <template #header>
          <div class="map-header">
            <span class="map-title">{{ outcome?.name || t('pages.diskUsage.thisPc') }}</span>
            <span v-if="outcome" class="map-meta">
              {{ formatBytes(totalSize) }} ·
              {{ t('pages.diskUsage.totalFiles', { count: outcome.totalFiles.toLocaleString() }) }} ·
              {{ t('pages.diskUsage.totalDirs', { count: outcome.totalDirectories.toLocaleString() }) }} ·
              {{ t('pages.diskUsage.elapsed', { ms: outcome.elapsedMs }) }}
            </span>
            <el-tag v-if="outcome?.truncated" size="small" type="warning" effect="plain">{{ t('pages.diskUsage.truncated') }}</el-tag>
          </div>
        </template>

        <div ref="canvasBox" class="map-canvas">
          <!-- 🔴 首次扫描（尚无任何结果）时用骨架屏占位，避免一大片空白 -->
          <PageSkeleton v-if="loading && !outcome" variant="editor" class="map-skeleton" />
          <template v-else>
          <div
            v-for="rect in rects"
            :key="rect.index"
            class="map-cell"
            :style="rectStyle(rect, children[rect.index])"
            :class="{ active: hoverIndex === rect.index, folder: children[rect.index]?.isDirectory }"
            @mouseenter="hoverIndex = rect.index"
            @mouseleave="hoverIndex = -1"
            @dblclick="drillInto(children[rect.index])"
            @click="children[rect.index]?.isDirectory ? drillInto(children[rect.index]) : undefined"
          >
            <template v-if="rectCanLabel(rect, 56, 26)">
              <span class="cell-name">{{ children[rect.index]?.name }}</span>
              <span v-if="rectCanLabel(rect, 56, 40)" class="cell-size">
                {{ formatBytes(children[rect.index]?.size ?? 0) }} · {{ percentOf(children[rect.index]?.size ?? 0) }}
              </span>
            </template>
          </div>

          <el-empty v-if="!loading && rects.length === 0" :description="t('pages.diskUsage.emptyLevel')" class="map-empty" />
          </template>
        </div>

        <div v-if="othersCount > 0" class="others-hint">
          {{ t('pages.diskUsage.othersHint', { count: othersCount, size: formatBytes(othersSize), shown: children.length }) }}
        </div>
      </el-card>

      <el-card shadow="never" class="detail-card">
        <template #header>
          <div class="detail-header">
            <span class="detail-title">{{ hoverNode ? hoverNode.name : t('pages.diskUsage.childRanking') }}</span>
            <el-button v-if="hoverNode" size="small" text :icon="Position" @click="openNode(hoverNode)">{{ t('pages.diskUsage.locate') }}</el-button>
          </div>
        </template>

        <div v-if="hoverNode" class="detail-body">
          <div class="detail-kv"><span>{{ t('pages.diskUsage.size') }}</span><strong>{{ formatBytes(hoverNode.size) }}</strong></div>
          <div class="detail-kv"><span>{{ t('pages.diskUsage.ratio') }}</span><strong>{{ percentOf(hoverNode.size) }}</strong></div>
          <div class="detail-kv"><span>{{ t('pages.diskUsage.type') }}</span><strong>{{ hoverNode.isDirectory ? t('pages.diskUsage.typeDir') : t('pages.diskUsage.typeFile') }}</strong></div>
          <div class="detail-kv"><span>{{ t('pages.diskUsage.fileCount') }}</span><strong>{{ hoverNode.fileCount.toLocaleString() }}</strong></div>
          <div class="detail-kv"><span>{{ t('pages.diskUsage.modified') }}</span><strong>{{ hoverNode.modified || '—' }}</strong></div>
          <div class="detail-path">{{ hoverNode.path }}</div>
          <el-button v-if="hoverNode.isDirectory" size="small" type="primary" plain class="detail-drill" @click="drillInto(hoverNode)">
            {{ t('pages.diskUsage.drillInto') }}
          </el-button>
        </div>

        <div v-else class="rank-list yd-zebra">
          <div v-for="(node, index) in children.slice(0, 40)" :key="node.path" class="rank-item" @click="node.isDirectory ? drillInto(node) : openNode(node)">
            <span class="rank-no">{{ index + 1 }}</span>
            <span class="rank-name" :title="node.path">
              <span class="rank-flags">{{ node.isDirectory ? '📁' : '📄' }}</span>{{ node.name }}
            </span>
            <span class="rank-size">{{ formatBytes(node.size) }}</span>
            <span class="rank-pct">{{ percentOf(node.size) }}</span>
          </div>
          <div v-if="children.length === 0" class="rank-empty">{{ t('pages.diskUsage.rankEmpty') }}</div>
        </div>
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.disk-usage {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.toolbar {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 10px;
    padding: 12px 16px;
  }
}

.toolbar-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.crumbs {
  flex: 1;
  min-width: 0;
  overflow: hidden;
}

.crumb-link {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-regular);
  cursor: pointer;

  &:hover {
    color: var(--el-color-primary);
  }

  &.current {
    font-weight: 600;
    color: var(--el-text-color-primary);
  }
}

.drive-row {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(220px, 1fr));
  gap: 10px;
}

.drive-item {
  display: flex;
  flex-direction: column;
  gap: 4px;
  padding: 8px 10px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  cursor: pointer;
  transition: border-color 0.15s;

  &:hover {
    border-color: var(--el-color-primary);
  }
}

.drive-head {
  display: flex;
  align-items: baseline;
  justify-content: space-between;
  gap: 8px;
}

.drive-name {
  font-size: var(--yd-font-xs);
  font-weight: 600;
}

.drive-label {
  font-weight: 400;
  color: var(--el-text-color-secondary);
}

.drive-free {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.drive-bar {
  height: 6px;
  overflow: hidden;
  background: var(--el-fill-color);
  border-radius: 3px;
}

.drive-bar-fill {
  height: 100%;
  border-radius: 3px;
  transition: width 0.2s;
}

.body {
  display: grid;
  grid-template-columns: 1fr 320px;
  gap: 12px;
  flex: 1;
  min-height: 0;
}

/* 扫描进度卡：横向铺满，压在树图上方 */
.progress-card {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 12px 16px;
  }
}

.progress-head {
  display: flex;
  align-items: baseline;
  gap: 12px;
  flex-wrap: wrap;
}

.progress-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.progress-stat {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  font-variant-numeric: tabular-nums;
}

/* 当前目录单行省略：路径可能很长，不能让它把卡片撑宽 */
.progress-dir {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

/* 进度卡底部：路径占满剩余宽度，停止按钮靠右固定 */
.progress-foot {
  display: flex;
  align-items: center;
  gap: var(--yd-space-3);
  margin-top: var(--yd-space-2);

  .progress-dir {
    flex: 1 1 auto;
    min-width: 0;
  }
}

.progress-stop {
  flex: none;
}

/* 工具栏的停止按钮：与「刷新」留一点间距，别贴死 */
.stop-btn {
  margin-left: var(--yd-space-2);
}

.map-card {
  display: flex;
  flex-direction: column;
  min-height: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 6px;
    flex: 1;
    min-height: 0;
    padding: 10px;
  }
}

.map-header {
  display: flex;
  align-items: center;
  gap: 12px;
}

.map-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
}

.map-meta {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  text-overflow: ellipsis;
  white-space: nowrap;
}

.map-canvas {
  position: relative;
  flex: 1;
  min-height: 220px;
  overflow: hidden;
  background: var(--el-fill-color-lighter);
  border-radius: 4px;
}

.map-cell {
  position: absolute;
  display: flex;
  flex-direction: column;
  gap: 2px;
  justify-content: center;
  padding: 4px 6px;
  overflow: hidden;
  border-radius: 3px;
  transition: filter 0.12s, box-shadow 0.12s;

  &.folder {
    cursor: pointer;
  }

  &:hover,
  &.active {
    filter: brightness(1.08);
    box-shadow: inset 0 0 0 2px var(--el-color-white);
  }
}

.cell-name {
  overflow: hidden;
  font-size: var(--yd-font-xs);
  font-weight: 600;
  line-height: 1.3;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.cell-size {
  overflow: hidden;
  font-size: var(--yd-font-xs);
  opacity: 0.85;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.map-empty {
  position: absolute;
  inset: 0;
  display: flex;
  align-items: center;
  justify-content: center;
}

.others-hint {
  flex-shrink: 0;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
}

.detail-card {
  display: flex;
  flex-direction: column;
  min-height: 0;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    padding: 8px 10px;
    overflow: auto;
  }
}

.detail-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.detail-title {
  overflow: hidden;
  font-size: var(--yd-font-xs);
  font-weight: 600;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.detail-body {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.detail-kv {
  display: flex;
  justify-content: space-between;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);

  strong {
    font-weight: 600;
    color: var(--el-text-color-primary);
  }
}

.detail-path {
  padding: 6px 8px;
  font-size: var(--yd-font-xs);
  line-height: 1.5;
  color: var(--el-text-color-regular);
  word-break: break-all;
  background: var(--el-fill-color-lighter);
  border-radius: 4px;
}

.detail-drill {
  align-self: flex-start;
}

.rank-list {
  display: flex;
  flex-direction: column;
}

.rank-item {
  display: grid;
  grid-template-columns: 22px 1fr auto auto;
  gap: 8px;
  align-items: center;
  padding: 4px 6px;
  font-size: var(--yd-font-xs);
  border-radius: 4px;
  cursor: pointer;

  &:hover {
    background: var(--el-fill-color-light);
  }
}

.rank-no {
  color: var(--el-text-color-placeholder);
  text-align: right;
}

.rank-name {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.rank-flags {
  margin-right: 4px;
}

.rank-size {
  font-variant-numeric: tabular-nums;
  color: var(--el-text-color-regular);
}

.rank-pct {
  min-width: 42px;
  font-variant-numeric: tabular-nums;
  color: var(--el-text-color-secondary);
  text-align: right;
}

.rank-empty {
  padding: 24px 0;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
  text-align: center;
}
</style>
