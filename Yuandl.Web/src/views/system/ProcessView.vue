<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import { CircleClose, Delete, Refresh, Setting } from '@element-plus/icons-vue'
import PageSkeleton from '@/components/PageSkeleton.vue'
import { useFirstLoad } from '@/composables/useFirstLoad'
import { computed, nextTick, onMounted, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { ElMessage } from 'element-plus'
import { useRoute } from 'vue-router'
import FileIcon from '@/components/FileIcon.vue'
import { preloadFileIcons, retryFileIcons } from '@/composables/useFileIcons'
import { hostApi, isDomainAvailable } from '@/api/host'
import { compareZhName } from '@/utils/sort'
import type { ProcessInfo } from '@/types/host'
defineOptions({ name: "management-process" });

const { t } = useI18n()
const route = useRoute()

/**
 * 进程管理
 * ----------------------------------------------------------------------------
 * 核心是进程列表 + 结束进程 → 走桥接（`native.ListProcesses` / `native.KillProcess`）。
 *
 * 进程列表为表格的**首列图标列**，图标像素由 `native.GetFileIcons` 批量取（见 `useFileIcons`）。
 *
 * 排查类字段（父进程 / 启动时间）默认隐藏：
 *   DLL 被谁占用、僵尸壳是哪个进程拉起来的 —— 这类问题才需要看父 PID，
 *   平时它们是噪声。列设置里勾选即可显示，选择记在 localStorage。
 *
 * 外部跳转定位：`?pid=1234` 进来会高亮该行并滚到可视区
 *   （端口管理「按进程聚合」视图的「定位进程」按钮走这里）。
 */

const nativeBridgeAvailable = isDomainAvailable('native')

const processes = ref<ProcessInfo[]>([])
const loading = ref(false)
/** 表格实例（用于按 PID 滚动定位） */
const tableRef = ref<{ $el?: HTMLElement } | null>(null)

/** 首屏加载态：初次进入显示骨架屏，内部刷新保留表格遮罩。 */
const { firstLoad, markLoaded } = useFirstLoad()

/**
 * 可排序列的循环状态：只留升 / 降两态。
 * el-table 默认是 `['ascending','descending',null]`，第三态会让"点了没反应"（见表内注释）。
 */
const SORT_ORDERS = ['ascending', 'descending'] as const

/** 列显隐状态持久化的键 */
const COLUMN_STORE_KEY = 'yd-process-columns'

/** 排查类列（默认隐藏，用户勾选后记住） */
const extraColumns = ref<{ parent: boolean; startTime: boolean }>({ parent: false, startTime: false })

/** 读回上次的列选择（localStorage 不可用时保持默认） */
function loadColumnPreference(): void {
  try {
    const raw = localStorage.getItem(COLUMN_STORE_KEY)
    if (!raw) {
      return
    }
    const saved = JSON.parse(raw) as { parent?: boolean; startTime?: boolean }
    extraColumns.value = { parent: Boolean(saved.parent), startTime: Boolean(saved.startTime) }
  } catch {
    /* 坏数据按默认处理 */
  }
}

/** 记住列选择 */
function saveColumnPreference(): void {
  try {
    localStorage.setItem(COLUMN_STORE_KEY, JSON.stringify(extraColumns.value))
  } catch {
    /* 存不了不影响本次会话 */
  }
}

watch(extraColumns, saveColumnPreference, { deep: true })

/** 是否有排查类列被打开（用于列设置按钮上的小圆点） */
const hasExtraColumn = computed(() => extraColumns.value.parent || extraColumns.value.startTime)

/** 格式化内存。 */
function formatMemory(bytes: number): string {
  if (bytes >= 1024 * 1024 * 1024) return `${(bytes / 1024 / 1024 / 1024).toFixed(2)} GB`
  if (bytes >= 1024 * 1024) return `${(bytes / 1024 / 1024).toFixed(1)} MB`
  if (bytes >= 1024) return `${(bytes / 1024).toFixed(0)} KB`
  return `${bytes} B`
}

/** Unix 毫秒 → `YYYY-MM-DD HH:mm:ss`（不依赖 toLocaleString 的语言差异） */
function formatStartTime(ms: number): string {
  if (!ms) {
    return ''
  }
  const d = new Date(ms)
  const pad = (n: number): string => String(n).padStart(2, '0')
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())} ${pad(d.getHours())}:${pad(d.getMinutes())}:${pad(d.getSeconds())}`
}

/**
 * 已运行时长文案（天/小时/分 → 取最多两级，够判断"刚起来"还是"跑了一周"）。
 * 🔴 单位走词条，不在代码里拼中文。
 */
function formatUptime(ms: number): string {
  if (!ms) {
    return ''
  }
  const totalMinutes = Math.max(0, Math.floor((Date.now() - ms) / 60000))
  const days = Math.floor(totalMinutes / 1440)
  const hours = Math.floor((totalMinutes % 1440) / 60)
  const minutes = totalMinutes % 60
  if (days > 0) {
    return t('pages.process.uptimeDaysHours', { d: days, h: hours })
  }
  if (hours > 0) {
    return t('pages.process.uptimeHoursMinutes', { h: hours, m: minutes })
  }
  return t('pages.process.uptimeMinutes', { m: minutes })
}

/**
 * 名称列的比较器。
 * 🔴 el-table 内置排序对字符串用 UTF-16 码元序，中文会排得"看起来是乱的"；
 * 传入 `sort-method` 后仍走内置机制（箭头、列间互斥都由 EP 管），只是换了比较规则，
 * 与软件管理页的名称排序口径一致（见 `utils/sort.ts`）。
 */
function sortByName(a: ProcessInfo, b: ProcessInfo): number {
  return compareZhName(a.name, b.name)
}

/** 外部定位的进程 ID（`?pid=` 进来时高亮） */
const focusPid = ref(0)
/** 「只看某进程的子进程」筛选：0 表示不筛选 */
const childOf = ref(0)
/** 子进程筛选对应的父进程名（提示条上显示） */
const childOfName = ref('')

/** 表格数据：先按子进程筛选，再按当前搜索无关的原始顺序（排序由表格自己管） */
const tableData = computed(() => {
  if (!childOf.value) {
    return processes.value
  }
  return processes.value.filter((item) => item.parentId === childOf.value)
})

/** 行高亮：外部定位的 PID 给高亮类 */
function rowClassName({ row }: { row: ProcessInfo }): string {
  return focusPid.value && row.id === focusPid.value ? 'row--focused' : ''
}

/** 把定位目标滚到可视区中间 */
async function scrollToFocus(): Promise<void> {
  await nextTick()
  const el = tableRef.value?.$el?.querySelector('.row--focused') as HTMLElement | null
  el?.scrollIntoView({ block: 'center' })
}

/** 清除定位高亮 */
function clearFocus(): void {
  focusPid.value = 0
}

/** 只看某进程的子进程 */
function filterByParent(row: ProcessInfo): void {
  if (!row.parentId) {
    return
  }
  childOf.value = row.parentId
  childOfName.value = row.parentName || `PID ${row.parentId}`
}

/** 取消子进程筛选 */
function clearChildFilter(): void {
  childOf.value = 0
  childOfName.value = ''
}

/** 刷新数据。 */
async function refresh(): Promise<void> {
  // 🔴 宿主不可用时直接返回 —— 但必须结束首屏骨架，否则页面永远停在骨架屏
  if (!nativeBridgeAvailable) {
    markLoaded()
    return
  }
  loading.value = true
  try {
    const list = await hostApi.native.listProcesses()
    processes.value = list
    // 图标是列表的装饰信息：放行上轮失败的路径，并主动批量预取（不等模板逐行入队）。
    // 同一张 exe 会被多个进程引用，宿主与页面两侧都会去重。
    retryFileIcons()
    preloadFileIcons(list.map((item) => item.path))
    if (focusPid.value) {
      await scrollToFocus()
    }
  } catch (cause: unknown) {
    ElMessage.error(t('pages.process.errRefresh', { msg: formatHostError(cause) }))
  } finally {
    loading.value = false
    markLoaded()
  }
}

/** 读取入口 query 里的 pid（端口页「定位进程」跳转过来时带） */
function readFocusFromQuery(): void {
  const raw = route.query.pid
  const pid = Number(Array.isArray(raw) ? raw[0] : raw)
  focusPid.value = Number.isFinite(pid) && pid > 0 ? Math.trunc(pid) : 0
}

watch(
  () => route.query.pid,
  () => {
    readFocusFromQuery()
    void scrollToFocus()
  },
)

onMounted(() => {
  loadColumnPreference()
  readFocusFromQuery()
  void refresh()
})

/** 响应终止事件。 */
async function onKill(process: ProcessInfo): Promise<void> {
  try {
    await hostApi.native.killProcess(process.id)
    ElMessage.success(t('pages.process.killed', { name: process.name, id: process.id }))
    await refresh()
  } catch (cause: unknown) {
    ElMessage.error(t('pages.process.errKill', { msg: formatHostError(cause) }))
  }
}
</script>

<template>
  <div class="process-page">
    <el-card shadow="never">
      <div class="toolbar">
        <el-button type="primary" :loading="loading" :icon="Refresh" @click="refresh">{{ t('pages.process.refresh') }}</el-button>
        <span class="count">{{ t('pages.process.processCount', { count: processes.length }) }}</span>

        <div class="spacer" />

        <!-- 列设置：排查类列默认不显示，勾选后记住 -->
        <el-popover placement="bottom-end" :width="180" trigger="click">
          <template #reference>
            <el-button size="small" :icon="Setting" class="col-btn">
              {{ t('pages.process.columns') }}
              <span v-if="hasExtraColumn" class="dot" />
            </el-button>
          </template>
          <div class="col-panel">
            <div class="col-title">{{ t('pages.process.columnsDiagnostic') }}</div>
            <el-checkbox v-model="extraColumns.parent" size="small">{{ t('pages.process.colParent') }}</el-checkbox>
            <el-checkbox v-model="extraColumns.startTime" size="small">{{ t('pages.process.colStartTime') }}</el-checkbox>
            <div class="col-hint">{{ t('pages.process.columnsHint') }}</div>
          </div>
        </el-popover>
      </div>

      <!-- 筛选 / 定位提示条：有状态时才出现，避免常态占位 -->
      <div v-if="childOf || focusPid" class="banner">
        <span v-if="childOf" class="banner-item">
          {{ t('pages.process.filterChildOf', { name: childOfName }) }}
          <el-button link type="primary" size="small" :icon="Delete" @click="clearChildFilter">{{ t('pages.process.clear') }}</el-button>
        </span>
        <span v-if="focusPid" class="banner-item">
          {{ t('pages.process.focusedPid', { pid: focusPid }) }}
          <el-button link type="primary" size="small" :icon="Delete" @click="clearFocus">{{ t('pages.process.clear') }}</el-button>
        </span>
      </div>
    </el-card>

    <!-- 🔴 首屏用骨架屏占位；内部刷新保留表格遮罩，不清空结构 -->
    <PageSkeleton v-if="firstLoad" variant="list" :rows="10" />

    <!-- 列表默认由宿主按内存降序返回，故 default-sort 指向内存列（箭头与数据一致） -->
    <el-table
      v-else
      ref="tableRef"
      :data="tableData"
      size="small"
      border
      height="100%"
      :row-class-name="rowClassName"
      :default-sort="{ prop: 'memory', order: 'descending' }"
    >
      <!-- 图标列 56px：与 AdbView 的应用列表同宽（项目内既有先例） -->
      <el-table-column :label="t('pages.process.colIcon')" width="56" align="center">
        <template #default="{ row }">
          <FileIcon :source="row.path" />
        </template>
      </el-table-column>
      <!-- ID / 名称 / 内存可点表头排序（el-table 内置客户端排序，不改动 processes 源数组）。
           🔴 `sort-orders` 砍掉第三态「取消排序」：默认值是 升→降→取消，
           而本表默认就按内存降序（见 default-sort），三态会让**第一次点击**变成"箭头消失、
           顺序不变"（用户以为没反应）。限制成两态后，点一次就是明确的一次方向切换。 -->
      <el-table-column :label="t('pages.process.colId')" prop="id" width="90" sortable :sort-orders="SORT_ORDERS" />
      <!-- 数据列用 min-width：窄窗口按比例收缩，不会互相挤压 -->
      <el-table-column
        :label="t('pages.process.colName')"
        prop="name"
        min-width="160"
        sortable
        :sort-orders="SORT_ORDERS"
        :sort-method="sortByName"
        show-overflow-tooltip
      />
      <el-table-column :label="t('pages.process.colMemory')" prop="memory" width="110" sortable :sort-orders="SORT_ORDERS">
        <template #default="{ row }">{{ formatMemory(row.memory) }}</template>
      </el-table-column>

      <!-- 父进程列：点一下只看它的子进程（排查"谁拉起的"） -->
      <el-table-column
        v-if="extraColumns.parent"
        :label="t('pages.process.colParent')"
        prop="parentId"
        width="150"
        sortable
        :sort-orders="SORT_ORDERS"
      >
        <template #default="{ row }">
          <span v-if="!row.parentId" class="muted">—</span>
          <span v-else class="parent-cell" :title="t('pages.process.filterChildOf', { name: row.parentName || row.parentId })" @click="filterByParent(row)">
            <span class="parent-name">{{ row.parentName || t('pages.process.exited') }}</span>
            <span class="parent-pid">{{ row.parentId }}</span>
          </span>
        </template>
      </el-table-column>

      <!-- 启动时间列：悬停看已运行时长 -->
      <el-table-column
        v-if="extraColumns.startTime"
        :label="t('pages.process.colStartTime')"
        prop="startTimeMs"
        width="170"
        sortable
        :sort-orders="SORT_ORDERS"
      >
        <template #default="{ row }">
          <span v-if="!row.startTimeMs" class="muted">—</span>
          <el-tooltip v-else :content="formatUptime(row.startTimeMs)" placement="top">
            <span class="mono">{{ formatStartTime(row.startTimeMs) }}</span>
          </el-tooltip>
        </template>
      </el-table-column>

      <el-table-column :label="t('pages.process.colPath')" prop="path" min-width="200" show-overflow-tooltip />
      <!-- 命令行通常很长：给较大权重 + 溢出用 tooltip 看全文 -->
      <el-table-column :label="t('pages.process.colCommandLine')" prop="commandLine" min-width="240" show-overflow-tooltip>
        <template #default="{ row }">
          <span :class="{ 'cmdline--empty': !row.commandLine }">
            {{ row.commandLine || '—' }}
          </span>
        </template>
      </el-table-column>
      <el-table-column :label="t('pages.process.colActions')" width="110" align="center" fixed="right">
        <template #default="{ row }">
          <el-button :icon="CircleClose" link type="danger" @click="onKill(row)">{{ t('pages.process.kill') }}</el-button>
        </template>
      </el-table-column>
    </el-table>
  </div>
</template>

<style scoped lang="scss">
.process-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
}

.toolbar {
  display: flex;
  align-items: center;
  gap: 12px;

  .spacer {
    flex: 1;
  }

  .col-btn {
    position: relative;

    .dot {
      position: absolute;
      top: 4px;
      right: 4px;
      width: 5px;
      height: 5px;
      border-radius: 50%;
      background: var(--el-color-primary);
    }
  }
}

.col-panel {
  display: flex;
  flex-direction: column;
  gap: 8px;

  .col-title {
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
  }

  .col-hint {
    font-size: var(--yd-font-xs);
    line-height: 1.6;
    color: var(--el-text-color-placeholder);
  }
}

.banner {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 4px 16px;
  margin-top: 10px;
  padding-top: 10px;
  border-top: 1px solid var(--el-border-color-lighter);

  .banner-item {
    display: inline-flex;
    align-items: center;
    gap: 4px;
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
  }
}

.count {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
}

/* 命令行读不到时（权限不足的系统 / 他人进程）用弱化色显示占位符，
   避免一列空白让人以为"没加载出来" */
.cmdline--empty {
  color: var(--el-text-color-placeholder);
}

.muted {
  color: var(--el-text-color-placeholder);
}

.mono {
  font-family: Consolas, monospace;
  font-size: var(--yd-font-xs);
}

.parent-cell {
  display: inline-flex;
  align-items: baseline;
  gap: 6px;
  min-width: 0;
  cursor: pointer;

  .parent-name {
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
    color: var(--el-color-primary);
  }

  .parent-pid {
    font-family: Consolas, monospace;
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-placeholder);
    flex-shrink: 0;
  }

  &:hover .parent-name {
    text-decoration: underline;
  }
}

/* 外部定位的行：整行淡底 + 左侧强调条，滚动定位后一眼能看到 */
:deep(.row--focused) {
  background: var(--el-color-primary-light-9) !important;

  td:first-child {
    box-shadow: inset 3px 0 0 var(--el-color-primary);
  }
}

/* 表格占满剩余空间：height=100% 需要确定高度的父级，flex 子项由这里给尺寸 */
.process-page > .el-table {
  flex: 1;
  min-height: 0;
}
</style>
