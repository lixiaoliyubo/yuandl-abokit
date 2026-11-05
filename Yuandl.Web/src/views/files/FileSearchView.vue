<!--
  工具：文件搜索（菜单：文件工具）
  路由：/management/file-search
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：hostApi.data、hostApi.file、hostApi.native、@/api/bridge、@/api/appData、@/api/messages
-->

<script setup lang="ts">

import {
  Delete,
  Filter,
  FolderOpened,
  Loading,
  Plus,
  RefreshLeft,
  Search,
} from '@element-plus/icons-vue'
import { hostApi, isDomainAvailable } from '@/api/host'
import { HostCallError, onHostEvent, formatHostError } from '@/api/bridge'
import { APP_TABLES, nowLocalIso } from '@/api/appData'
import type { CheckedItemDto } from '@/types/host'
import {
  HostMessageNames,
  type FileSearchDonePayload,
  type FileSearchProgressPayload,
  type FileSearchResultsPayload,
} from '@/api/messages'
import { DEFAULT_FILTER_DIRS } from '@/utils/fileSearchFilterDirs'
import { usePageLoading } from '@/composables/usePageLoading'
import { usePageTask } from '@/composables/usePageTask'
defineOptions({ name: "management-file-search" });

/**
 * 文件搜索
 * 核心是递归搜索文件/目录名 → 走桥接（`native.SearchFilesStart` 异步递归，结果经消息通道回推）。
 *
 * 🔴 持久化：过滤目录落**远程库** `CheckedItem`
 * （`FilterType = CheckedTypeEnum.FilterDir`）。经宿主通用表桥接读写，不再用 `localStorage`。
 *
 * 三点说明：
 *   ① 「库里没有则写入默认值」的种子逻辑保留；
 *   ② 每个过滤目录带**启用勾选框**：搜索时只跳过
 *      `IsChecked` 为真的项；
 *   ③ 简化：目录大小不递归计算。
 *
 * 「添加 / 删除 / 勾选」实时落库。
 */

const nativeBridgeAvailable = isDomainAvailable('native')
const { t } = useI18n()

/**
 * 远程库操作失败的话术。
 *
 * 🔴 不用 `api/appData.ts` 的 `describeDataError` —— 它是给尚未迁移的页面用的，
 *    文案写死在共享层（含中文），本页改走自己的词条。
 */
function dataError(cause: unknown, messageKey: string): string {
  const detail = formatHostError(cause)
  if (cause instanceof HostCallError) {
    if (cause.code === 'DbNotConfigured') {
      return t('pages.fileSearch.dbNotConfigured', { msg: detail })
    }
    if (cause.code === 'UnknownTable') {
      return t('pages.fileSearch.unknownTable', { msg: detail })
    }
  }
  return t(`pages.fileSearch.${messageKey}`, { msg: detail })
}

/** `CheckedTypeEnum.FilterDir` 的数值（须与 C# `Yuandl.Entity/Enums/CheckedTypeEnum.cs` 一致） */
const FILTER_TYPE_FILTER_DIR = 1

const drives = ref<string[]>([])
const checkedDrives = ref<string[]>([])
const customPath = ref('')
const searchPattern = ref('python')
const isExact = ref(true)
/** 过滤目录行（远程库 `CheckedItem`） */
const filterRows = ref<CheckedItemDto[]>([])
const newFilterDir = ref('')
const showFilters = ref(false)

const isRunning = ref(false)
const statusText = ref('')
/** 宿主当前正在遍历的目录（进度消息，200ms 节流；空串表示还没收到） */
const searchingDir = ref('')

/**
 * 状态行里显示的目录：路径太长时保留尾部（尾部才是"现在在哪"的有效信息），
 * 完整路径放 `title` 供悬停查看。
 */
const searchingDirLabel = computed(() => {
  const dir = searchingDir.value
  if (!dir) return ''
  return dir.length > 64 ? `…${dir.slice(-63)}` : dir
})

interface SearchEntry {
  /** 是否目录（宿主回传的 `isDirectory`，决定图标与是否可展开） */
  isDirectory: boolean
  /** 文件名（不含路径），匹配高亮针对它 */
  fileName: string
  /** 完整绝对路径，点击「打开所在位置」时原样传给宿主 */
  filePath: string
  /** 文件大小（宿主已格式化好的带单位文本，如 `1.2 MB`；目录为空） */
  fileSize: string
  /** 最后修改时间（宿主本地化的日期时间文本，不参与排序计算） */
  lastModified: string
}

const results = ref<SearchEntry[]>([])

let currentTaskId: string | null = null
let unsubscribeResults: (() => void) | null = null
let unsubscribeProgress: (() => void) | null = null
let unsubscribeDone: (() => void) | null = null

/** 生效的过滤目录（仅勾选项；对齐旧 `filterDirsCopy.Any(a => a.IsChecked && …)`） */
const filterDirs = computed(() => filterRows.value.filter((r) => r.isChecked).map((r) => r.value))

/** 从远程库加载过滤目录；库里为空时写入默认值（对齐旧 `InitializeData`） */
async function loadFilterDirs(): Promise<void> {
  if (!nativeBridgeAvailable) return
  try {
    const rows = await loadFilterRows()
    if (rows.length > 0) {
      filterRows.value = rows
      return
    }

    const now = nowLocalIso()
    await hostApi.data.insertMany(
      APP_TABLES.checkedItem,
      DEFAULT_FILTER_DIRS.map((value) => ({
        content: '',
        isChecked: true,
        value,
        filterType: FILTER_TYPE_FILTER_DIR,
        createTime: now,
      })),
    )
    filterRows.value = await loadFilterRows()
  } catch (cause: unknown) {
    filterRows.value = []
    ElMessage.error(dataError(cause, 'loadFilterDirsFailed'))
  }
}

/** 取「过滤目录」类型的行，按 `Id` 升序（复刻旧库自然序） */
async function loadFilterRows(): Promise<CheckedItemDto[]> {
  const rows = await hostApi.data.list<CheckedItemDto>(APP_TABLES.checkedItem)
  return rows.filter((r) => r.filterType === FILTER_TYPE_FILTER_DIR).sort((a, b) => a.id - b.id)
}

/** 添加过滤目录。 */
async function addFilterDir(): Promise<void> {
  const value = newFilterDir.value.trim()
  if (!value) return
  if (filterRows.value.some((d) => d.value.toLowerCase() === value.toLowerCase())) {
    newFilterDir.value = ''
    return
  }

  try {
    const createTime = nowLocalIso()
    const row = { content: '', isChecked: true, value, filterType: FILTER_TYPE_FILTER_DIR, createTime }
    const id = await hostApi.data.insert(APP_TABLES.checkedItem, row)
    filterRows.value = [...filterRows.value, { id, ...row }]
    newFilterDir.value = ''
  } catch (cause: unknown) {
    ElMessage.error(dataError(cause, 'addFilterDirFailed'))
  }
}

/** 移除过滤目录。 */
async function removeFilterDir(row: CheckedItemDto): Promise<void> {
  try {
    await hostApi.data.remove(APP_TABLES.checkedItem, row.id)
    filterRows.value = filterRows.value.filter((r) => r.id !== row.id)
  } catch (cause: unknown) {
    ElMessage.error(dataError(cause, 'removeFilterDirFailed'))
  }
}

/** 勾选/取消勾选（只提交 `isChecked`，宿主按 PATCH 语义更新） */
async function toggleFilterDir(row: CheckedItemDto, checked: boolean): Promise<void> {
  try {
    await hostApi.data.update(APP_TABLES.checkedItem, { id: row.id, isChecked: checked })
    filterRows.value = filterRows.value.map((r) => (r.id === row.id ? { ...r, isChecked: checked } : r))
  } catch (cause: unknown) {
    ElMessage.error(dataError(cause, 'updateFilterDirFailed'))
  }
}

/** 恢复默认：删掉非默认项、补回缺失的默认项（保留用户对已有项的勾选状态） */
async function resetFilterDirs(): Promise<void> {
  const defaults = new Set(DEFAULT_FILTER_DIRS.map((d) => d.toLowerCase()))
  const outsiders = filterRows.value.filter((r) => !defaults.has(r.value.toLowerCase()))
  const existing = new Set(filterRows.value.map((r) => r.value.toLowerCase()))
  const missing = DEFAULT_FILTER_DIRS.filter((d) => !existing.has(d.toLowerCase()))

  try {
    if (outsiders.length > 0) {
      await hostApi.data.removeMany(
        APP_TABLES.checkedItem,
        outsiders.map((r) => r.id),
      )
    }
    if (missing.length > 0) {
      const now = nowLocalIso()
      await hostApi.data.insertMany(
        APP_TABLES.checkedItem,
        missing.map((value) => ({
          content: '',
          isChecked: true,
          value,
          filterType: FILTER_TYPE_FILTER_DIR,
          createTime: now,
        })),
      )
    }
    filterRows.value = await loadFilterRows()
    ElMessage.success(t('pages.fileSearch.filterDirsRestored'))
  } catch (cause: unknown) {
    ElMessage.error(dataError(cause, 'resetFilterDirsFailed'))
  }
}

/** 处理浏览文件夹。 */
async function browseFolder(): Promise<void> {
  try {
    const r = await hostApi.file.pickFolder()
    if (!r.canceled && r.path) {
      customPath.value = r.path
    }
  } catch (cause: unknown) {
    ElMessage.error(t('pages.fileSearch.pickFolderFailed', { msg: formatHostError(cause) }))
  }
}

/** 返回选中的路径。 */
function selectedPaths(): string[] {
  const paths = [...checkedDrives.value]
  if (customPath.value.trim()) paths.push(customPath.value.trim())
  return paths
}

/** 响应搜索事件。 */
async function onSearch(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t('pages.fileSearch.bridgeUnavailable'))
    return
  }
  if (isRunning.value) {
    await onStop()
    return
  }
  if (!searchPattern.value.trim()) {
    ElMessage.warning(t('pages.fileSearch.needKeyword'))
    return
  }
  if (selectedPaths().length === 0) {
    ElMessage.warning(t('pages.fileSearch.needLocation'))
    return
  }
  results.value = []
  statusText.value = ''
  searchingDir.value = ''
  isRunning.value = true
  try {
    const r = await hostApi.native.searchFilesStart(
      searchPattern.value.trim(),
      selectedPaths(),
      filterDirs.value,
      isExact.value,
    )
    currentTaskId = r.taskId
  } catch (cause: unknown) {
    isRunning.value = false
    ElMessage.error(t('pages.fileSearch.searchFailed', { msg: formatHostError(cause) }))
  }
}

/** 响应停止事件。 */
async function onStop(): Promise<void> {
  if (currentTaskId) {
    try {
      await hostApi.native.searchFilesCancel(currentTaskId)
    } catch {
      /* 忽略 */
    }
  }
  currentTaskId = null
  isRunning.value = false
  searchingDir.value = ''
}

/** 打开位置。 */
function openLocation(entry: SearchEntry): void {
  hostApi.native
    .shellRun('explorer.exe', `/select,"${entry.filePath}"`)
    .catch((cause: unknown) => ElMessage.error(t('pages.fileSearch.openFailed', { msg: formatHostError(cause) })))
}

const { pageLoading, markLoaded } = usePageLoading()
onMounted(async () => {
  try {
    void loadFilterDirs()
    unsubscribeResults = onHostEvent<FileSearchResultsPayload>(HostMessageNames.FileSearchResults, (payload) => {
      if (currentTaskId && payload?.taskId === currentTaskId && payload.items?.length) {
        // 🔴 整批一次替换（而不是逐条 push）：一批只触发一次表格更新。
        //    宿主已按 200 条 / 120ms 攒批，逐条 push 会让 el-table 每批重排 N 次。
        results.value = results.value.concat(payload.items)
        statusText.value = t('pages.fileSearch.foundCount', { count: results.value.length })
      }
    })
    unsubscribeProgress = onHostEvent<FileSearchProgressPayload>(HostMessageNames.FileSearchProgress, (payload) => {
      if (currentTaskId && payload?.taskId === currentTaskId) {
        searchingDir.value = payload.dir
      }
    })
    unsubscribeDone = onHostEvent<FileSearchDonePayload>(HostMessageNames.FileSearchDone, (payload) => {
      if (currentTaskId && payload?.taskId === currentTaskId) {
        currentTaskId = null
        isRunning.value = false
        searchingDir.value = ''
        statusText.value = t('pages.fileSearch.searchDoneCount', { count: payload.count })
        ElMessage.success(t('pages.fileSearch.searchDone'))
      }
    })
    if (nativeBridgeAvailable) {
      try {
        drives.value = await hostApi.native.listDrives()
      } catch (cause: unknown) {
        ElMessage.error(t('pages.fileSearch.loadDrivesFailed', { msg: formatHostError(cause) }))
      }
    }
  } finally {
    markLoaded()
  }
  })

onBeforeUnmount(() => {
  unsubscribeResults?.()
  unsubscribeProgress?.()
  unsubscribeDone?.()
  // 搜索是宿主侧递归遍历：页面没了还继续扫盘，必须取消
  if (isRunning.value) void onStop()
})

/**
 * 搜索在跑 → 登记为页面任务：关闭标签页前确认，并取消宿主侧遍历。
 */
usePageTask({
  id: 'file-search',
  label: 'pages.fileSearch.taskSearching',
  active: computed(() => isRunning.value),
  stop: onStop,
})
</script>

<template>
  <div v-loading="pageLoading" class="file-search">
    <el-card shadow="never">
      <div class="toolbar">
        <el-input v-model="searchPattern" :placeholder="t('pages.fileSearch.searchPlaceholder')" class="pattern" />
        <el-radio-group v-model="isExact">
          <el-radio-button :value="true">{{ t('pages.fileSearch.exact') }}</el-radio-button>
          <el-radio-button :value="false">{{ t('pages.fileSearch.fuzzy') }}</el-radio-button>
        </el-radio-group>
        <el-button
          class="search-btn"
          :type="isRunning ? 'danger' : 'primary'"
          :title="isRunning ? t('pages.fileSearch.stopSearch') : t('pages.fileSearch.startSearch')"
          @click="onSearch"
        >
          <!-- 🔴 不用 el-button 的 loading 属性：loading 会吃掉点击（无法「停止搜索」），
               这里自己放一个旋转图标 —— 运行中的主按钮既要转圈，又必须可点 -->
          <el-icon class="search-btn__icon" :class="{ 'is-loading': isRunning }">
            <Loading v-if="isRunning" />
            <Search v-else />
          </el-icon>
          <span>{{ isRunning ? t('pages.fileSearch.stopSearch') : t('pages.fileSearch.startSearch') }}</span>
        </el-button>
      </div>

      <div class="drives">
        <span class="sub-label">{{ t('pages.fileSearch.searchLocation') }}</span>
        <el-checkbox-group v-model="checkedDrives">
          <el-checkbox v-for="d in drives" :key="d" :value="d" :label="d">{{ d }}</el-checkbox>
        </el-checkbox-group>
        <div class="custom-path">
          <el-input v-model="customPath" :placeholder="t('pages.fileSearch.customPathPlaceholder')" class="path-input" />
          <el-button size="small" :icon="FolderOpened" @click="browseFolder">{{ t('pages.fileSearch.browse') }}</el-button>
        </div>
      </div>

      <div class="filters">
        <el-button size="small" text type="primary" :icon="Filter" @click="showFilters = !showFilters">
          {{ showFilters ? t('pages.fileSearch.collapseFilters') : t('pages.fileSearch.expandFilters')
          }}{{ t('pages.fileSearch.filterDirsSummary', { enabled: filterDirs.length, total: filterRows.length }) }}
        </el-button>
        <span v-if="isRunning" class="status">
          <span class="status-dir" :title="searchingDir">
            {{ t('pages.fileSearch.searchingIn', { path: searchingDirLabel || '…' }) }}
          </span>
          <span v-if="statusText" class="status-count">· {{ statusText }}</span>
        </span>
        <span v-else-if="statusText" class="status">{{ statusText }}</span>
      </div>

      <div v-if="showFilters" class="filter-panel">
        <div class="filter-add">
          <el-input
            v-model="newFilterDir"
            :placeholder="t('pages.fileSearch.addFilterPlaceholder')"
            @keyup.enter="addFilterDir"
          />
          <el-button size="small" :icon="Plus" @click="addFilterDir">{{ t('pages.fileSearch.add') }}</el-button>
          <el-button size="small" :icon="RefreshLeft" @click="resetFilterDirs">{{ t('pages.fileSearch.resetDefaults') }}</el-button>
        </div>
        <div class="filter-list">
          <div v-for="row in filterRows" :key="row.id" class="filter-row">
            <el-checkbox
              :model-value="row.isChecked"
              @update:model-value="(v: string | number | boolean) => toggleFilterDir(row, Boolean(v))"
            />
            <span class="filter-value">{{ row.value }}</span>
            <el-button size="small" text type="danger" :icon="Delete" @click="removeFilterDir(row)">
              {{ t('pages.fileSearch.remove') }}
            </el-button>
          </div>
        </div>
      </div>
    </el-card>

    <el-table
      :data="results"
      border
      height="100%"
      :empty-text="t('pages.fileSearch.emptyText')"
    >
      <el-table-column :label="t('pages.fileSearch.colType')" width="70">
        <template #default="{ row }">
          {{ row.isDirectory ? t('pages.fileSearch.typeDirectory') : t('pages.fileSearch.typeFile') }}
        </template>
      </el-table-column>
      <el-table-column :label="t('pages.fileSearch.colName')" prop="fileName" width="280" show-overflow-tooltip />
      <el-table-column :label="t('pages.fileSearch.colPath')" prop="filePath" show-overflow-tooltip />
      <el-table-column :label="t('pages.fileSearch.colSize')" prop="fileSize" width="100" />
      <el-table-column :label="t('pages.fileSearch.colModified')" prop="lastModified" width="170" />
      <el-table-column :label="t('pages.fileSearch.colActions')" width="110" align="center" fixed="right">
        <template #default="{ row }">
          <el-button :icon="FolderOpened" link type="primary" @click="openLocation(row)">{{ t('pages.fileSearch.openLocation') }}</el-button>
        </template>
      </el-table-column>
    </el-table>
  </div>
</template>

<style scoped lang="scss">
.file-search {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
}

.toolbar {
  display: flex;
  align-items: center;
  gap: 12px;
  margin-bottom: 12px;
}

.pattern {
  flex: 1;
  min-width: 200px;
}

.drives {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
  margin-bottom: 8px;
}

.sub-label {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.custom-path {
  display: flex;
  align-items: center;
  gap: 8px;
}

.path-input {
  width: 260px;
}

.filters {
  display: flex;
  align-items: center;
  gap: 12px;
}

.status {
  color: var(--el-text-color-secondary);
  font-size: var(--ydl-font-xs);
}

/* 搜索中：目录路径占主位（长路径截断，完整路径走 title），命中数跟在后面 */
.status-dir {
  max-width: 460px;
  overflow: hidden;
  display: inline-block;
  vertical-align: bottom;
  text-overflow: ellipsis;
  white-space: nowrap;
  color: var(--el-text-color-regular);
}

.status-count {
  margin-left: 4px;
}

/* 按钮里的图标：运行中换成旋转的 Loading（自绘，不用 el-button 的 loading 属性） */
.search-btn__icon {
  margin-right: 6px;
  vertical-align: -2px;
}

.filter-panel {
  margin-top: 10px;
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.filter-add {
  display: flex;
  align-items: center;
  gap: 8px;
}

.filter-list {
  display: flex;
  flex-direction: column;
  gap: 2px;
  max-height: 220px;
  overflow: auto;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 4px;
  padding: 4px 8px;
}

.filter-row {
  display: flex;
  align-items: center;
  gap: 8px;
}

.filter-value {
  flex: 1;
  font-size: var(--ydl-font-xs);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

/* 表格占满剩余空间：height=100% 需要确定高度的父级，flex 子项由这里给尺寸 */
.file-search > .el-table {
  flex: 1;
  min-height: 0;
}
</style>
