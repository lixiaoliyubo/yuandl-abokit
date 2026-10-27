<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import { CircleClose } from '@element-plus/icons-vue'
import PageSkeleton from '@/components/PageSkeleton.vue'
import { useFirstLoad } from '@/composables/useFirstLoad'
import { onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { ElMessage } from 'element-plus'
import FileIcon from '@/components/FileIcon.vue'
import { preloadFileIcons, retryFileIcons } from '@/composables/useFileIcons'
import { hostApi, isDomainAvailable } from '@/api/host'
import { compareZhName } from '@/utils/sort'
import type { ProcessInfo } from '@/types/host'
defineOptions({ name: "management-process" });

const { t } = useI18n()

/**
 * 进程管理
 * ----------------------------------------------------------------------------
 * 核心是进程列表 + 结束进程 → 走桥接（`native.ListProcesses` / `native.KillProcess`）。
 *
 * 进程列表为表格的**首列图标列**，图标像素由 `native.GetFileIcons` 批量取（见 `useFileIcons`）。
 * 简化：枚举用 `Process.GetProcesses()`，不含发布者、启动时间等字段。
 */

const nativeBridgeAvailable = isDomainAvailable('native')

const processes = ref<ProcessInfo[]>([])
const loading = ref(false)

/** 首屏加载态：初次进入显示骨架屏，内部刷新保留表格遮罩。 */
const { firstLoad, markLoaded } = useFirstLoad()

/**
 * 可排序列的循环状态：只留升 / 降两态。
 * el-table 默认是 `['ascending','descending',null]`，第三态会让"点了没反应"（见表内注释）。
 */
const SORT_ORDERS = ['ascending', 'descending'] as const

/** 格式化内存。 */
function formatMemory(bytes: number): string {
  if (bytes >= 1024 * 1024 * 1024) return `${(bytes / 1024 / 1024 / 1024).toFixed(2)} GB`
  if (bytes >= 1024 * 1024) return `${(bytes / 1024 / 1024).toFixed(1)} MB`
  if (bytes >= 1024) return `${(bytes / 1024).toFixed(0)} KB`
  return `${bytes} B`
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
  } catch (cause: unknown) {
    ElMessage.error(t('pages.process.errRefresh', { msg: formatHostError(cause) }))
  } finally {
    loading.value = false
    markLoaded()
  }
}

onMounted(refresh)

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
        <el-button type="primary" :loading="loading" @click="refresh">{{ t('pages.process.refresh') }}</el-button>
        <span class="count">{{ t('pages.process.processCount', { count: processes.length }) }}</span>
      </div>
    </el-card>

    <!-- 🔴 首屏用骨架屏占位；内部刷新保留表格遮罩，不清空结构 -->
    <PageSkeleton v-if="firstLoad" variant="list" :rows="10" />

    <!-- 列表默认由宿主按内存降序返回，故 default-sort 指向内存列（箭头与数据一致） -->
    <el-table
      v-else
      :data="processes"
      size="small"
      border
      height="100%"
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
      <el-table-column :label="t('pages.process.colPath')" prop="path" min-width="200" show-overflow-tooltip />
      <!-- 命令行通常很长：给较大权重 + 溢出用 tooltip 看全文 -->
      <el-table-column :label="t('pages.process.colCommandLine')" prop="commandLine" min-width="280" show-overflow-tooltip>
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

/* 表格占满剩余空间：height=100% 需要确定高度的父级，flex 子项由这里给尺寸 */
.process-page > .el-table {
  flex: 1;
  min-height: 0;
}
</style>
