<script setup lang="ts">

import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import { onHostEvent } from '@/api/bridge'
import { APP_TABLES, describeDataError, nowLocalIso } from '@/api/appData'
import type { CheckedItemDto } from '@/types/host'
import { HostMessageNames, type FileSearchDonePayload, type FileSearchResultPayload } from '@/api/messages'
import { DEFAULT_FILTER_DIRS } from '@/utils/fileSearchFilterDirs'
defineOptions({ name: "management-file-search" });

/**
 * 文件搜索
 * ----------------------------------------------------------------------------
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

interface SearchEntry {
  isDirectory: boolean
  fileName: string
  filePath: string
  fileSize: string
  lastModified: string
}

const results = ref<SearchEntry[]>([])

let currentTaskId: string | null = null
let unsubscribeResult: (() => void) | null = null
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
    ElMessage.error(describeDataError(cause, '加载过滤目录'))
  }
}

/** 取「过滤目录」类型的行，按 `Id` 升序（复刻旧库自然序） */
async function loadFilterRows(): Promise<CheckedItemDto[]> {
  const rows = await hostApi.data.list<CheckedItemDto>(APP_TABLES.checkedItem)
  return rows.filter((r) => r.filterType === FILTER_TYPE_FILTER_DIR).sort((a, b) => a.id - b.id)
}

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
    ElMessage.error(describeDataError(cause, '添加过滤目录'))
  }
}

async function removeFilterDir(row: CheckedItemDto): Promise<void> {
  try {
    await hostApi.data.remove(APP_TABLES.checkedItem, row.id)
    filterRows.value = filterRows.value.filter((r) => r.id !== row.id)
  } catch (cause: unknown) {
    ElMessage.error(describeDataError(cause, '删除过滤目录'))
  }
}

/** 勾选/取消勾选（只提交 `isChecked`，宿主按 PATCH 语义更新） */
async function toggleFilterDir(row: CheckedItemDto, checked: boolean): Promise<void> {
  try {
    await hostApi.data.update(APP_TABLES.checkedItem, { id: row.id, isChecked: checked })
    filterRows.value = filterRows.value.map((r) => (r.id === row.id ? { ...r, isChecked: checked } : r))
  } catch (cause: unknown) {
    ElMessage.error(describeDataError(cause, '更新过滤目录'))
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
    ElMessage.success('已恢复默认过滤目录')
  } catch (cause: unknown) {
    ElMessage.error(describeDataError(cause, '恢复默认过滤目录'))
  }
}

async function browseFolder(): Promise<void> {
  try {
    const r = await hostApi.file.pickFolder()
    if (!r.canceled && r.path) {
      customPath.value = r.path
    }
  } catch (cause: unknown) {
    ElMessage.error(`选择文件夹失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

function selectedPaths(): string[] {
  const paths = [...checkedDrives.value]
  if (customPath.value.trim()) paths.push(customPath.value.trim())
  return paths
}

async function onSearch(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning('宿主桥接不可用')
    return
  }
  if (isRunning.value) {
    await onStop()
    return
  }
  if (!searchPattern.value.trim()) {
    ElMessage.warning('请输入搜索关键字')
    return
  }
  if (selectedPaths().length === 0) {
    ElMessage.warning('请选择至少一个搜索位置')
    return
  }
  results.value = []
  statusText.value = ''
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
    ElMessage.error(`搜索失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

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
}

function openLocation(entry: SearchEntry): void {
  hostApi.native
    .shellRun('explorer.exe', `/select,"${entry.filePath}"`)
    .catch((cause: unknown) => ElMessage.error(`打开失败：${cause instanceof Error ? cause.message : String(cause)}`))
}

onMounted(async () => {
  void loadFilterDirs()
  unsubscribeResult = onHostEvent<FileSearchResultPayload>(HostMessageNames.FileSearchResult, (payload) => {
    if (currentTaskId && payload?.taskId === currentTaskId) {
      results.value.push({
        isDirectory: payload.isDirectory,
        fileName: payload.fileName,
        filePath: payload.filePath,
        fileSize: payload.fileSize,
        lastModified: payload.lastModified,
      })
      statusText.value = `已找到 ${results.value.length} 项`
    }
  })
  unsubscribeDone = onHostEvent<FileSearchDonePayload>(HostMessageNames.FileSearchDone, (payload) => {
    if (currentTaskId && payload?.taskId === currentTaskId) {
      currentTaskId = null
      isRunning.value = false
      statusText.value = `搜索完成，共找到 ${payload.count} 个文件`
      ElMessage.success('搜索完成')
    }
  })
  if (nativeBridgeAvailable) {
    try {
      drives.value = await hostApi.native.listDrives()
    } catch (cause: unknown) {
      ElMessage.error(`加载驱动器失败：${cause instanceof Error ? cause.message : String(cause)}`)
    }
  }
})

onBeforeUnmount(() => {
  unsubscribeResult?.()
  unsubscribeDone?.()
})
</script>

<template>
  <div class="file-search">
    <el-card shadow="never">
      <div class="toolbar">
        <el-input v-model="searchPattern" placeholder="搜索关键字（如 python / *.txt）" class="pattern" />
        <el-radio-group v-model="isExact">
          <el-radio-button :value="true">精确</el-radio-button>
          <el-radio-button :value="false">模糊</el-radio-button>
        </el-radio-group>
        <el-button type="primary" @click="onSearch">{{ isRunning ? '停止搜索' : '开始搜索' }}</el-button>
      </div>

      <div class="drives">
        <span class="sub-label">搜索位置：</span>
        <!--
          🔴 必须包在 <el-checkbox-group> 里：多个 checkbox 共享一个数组 v-model
             （多选语义）只有 group 能提供 —— 脱离分组时 EP 把每个 checkbox 当
             独立布尔开关处理，数组传给 modelValue 就触发
             「Invalid prop: Expected Number | String | Boolean, got Array」，
             且勾选会把整个数组替换成布尔值，多选实际是坏的。
        -->
        <el-checkbox-group v-model="checkedDrives">
          <el-checkbox v-for="d in drives" :key="d" :value="d" :label="d">{{ d }}</el-checkbox>
        </el-checkbox-group>
        <div class="custom-path">
          <el-input v-model="customPath" placeholder="或自定义路径" class="path-input" />
          <el-button size="small" @click="browseFolder">浏览</el-button>
        </div>
      </div>

      <div class="filters">
        <el-button size="small" text type="primary" @click="showFilters = !showFilters">
          {{ showFilters ? '收起' : '展开' }}过滤目录（{{ filterDirs.length }} / {{ filterRows.length }} 启用）
        </el-button>
        <span v-if="isRunning" class="status">{{ statusText }}</span>
        <span v-else-if="statusText" class="status">{{ statusText }}</span>
      </div>

      <div v-if="showFilters" class="filter-panel">
        <div class="filter-add">
          <el-input v-model="newFilterDir" placeholder="添加过滤目录（如 node_modules）" @keyup.enter="addFilterDir" />
          <el-button size="small" @click="addFilterDir">添加</el-button>
          <el-button size="small" @click="resetFilterDirs">恢复默认</el-button>
        </div>
        <div class="filter-list">
          <div v-for="row in filterRows" :key="row.id" class="filter-row">
            <el-checkbox
              :model-value="row.isChecked"
              @update:model-value="(v: string | number | boolean) => toggleFilterDir(row, Boolean(v))"
            />
            <span class="filter-value">{{ row.value }}</span>
            <el-button size="small" text type="danger" @click="removeFilterDir(row)">删除</el-button>
          </div>
        </div>
      </div>
    </el-card>

    <el-table :data="results" size="small" border height="100%" empty-text="暂无结果，选择位置后开始搜索">
      <el-table-column label="类型" width="70">
        <template #default="{ row }">{{ row.isDirectory ? '目录' : '文件' }}</template>
      </el-table-column>
      <el-table-column label="名称" prop="fileName" width="280" show-overflow-tooltip />
      <el-table-column label="路径" prop="filePath" show-overflow-tooltip />
      <el-table-column label="大小" prop="fileSize" width="100" />
      <el-table-column label="修改时间" prop="lastModified" width="170" />
      <el-table-column label="操作" width="100" fixed="right">
        <template #default="{ row }">
          <el-button size="small" @click="openLocation(row)">打开位置</el-button>
        </template>
      </el-table-column>
    </el-table>
  </div>
</template>

<style scoped>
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
  font-size: 13px;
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
  font-size: 13px;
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
  font-size: 13px;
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
