<script setup lang="ts">
/**
 * 进程句柄查看（#51）。
 *
 * 两种视角共用一套底层能力（宿主 NtQuerySystemInformation）：
 * - 按进程：谁开了多少句柄、这个进程开着哪些文件；
 * - 按文件：这个文件被哪些进程打开（比 #38 的 Restart Manager 更全 —— 共享打开也能看到）。
 * 工具**只读**，不提供关闭别人句柄的入口。
 */
import { computed, onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi } from '@/api/host'
import { formatHostError, isDomainAvailable } from '@/api/bridge'
import type {
  HandleOverviewDto,
  HandlePathSearchResultDto,
  HandleProcessResultDto,
} from '@/types/host'
import { FolderOpened, Refresh, Search } from '@element-plus/icons-vue'

defineOptions({ name: 'system-handle-viewer' })

const { t } = useI18n()

const hostAvailable = computed(() => isDomainAvailable('native'))
const activeTab = ref<'process' | 'file'>('process')

// 概览
const loadingOverview = ref(false)
const overview = ref<HandleOverviewDto | null>(null)

// 按进程
const pidInput = ref('')
const loadingProcess = ref(false)
const processResult = ref<HandleProcessResultDto | null>(null)
const processKeyword = ref('')
const selectedPid = ref(0)

// 按文件
const filePath = ref('')
const scanning = ref(false)
const searchResult = ref<HandlePathSearchResultDto | null>(null)

/** 进程文件列表过滤 */
const filteredFiles = computed(() => {
  const text = processKeyword.value.trim().toLowerCase()
  const items = processResult.value?.items ?? []
  if (!text) {
    return items
  }

  return items.filter((item) => item.path.toLowerCase().includes(text))
})

/** 刷新概览 */
async function refreshOverview(): Promise<void> {
  if (!hostAvailable.value) {
    ElMessage.warning(t('pages.handles.hostUnavailable'))
    return
  }

  loadingOverview.value = true
  try {
    overview.value = await hostApi.native.handlesOverview(20)
  } catch (error) {
    ElMessage.error(t('pages.handles.overviewFailed', { msg: formatHostError(error) }))
  } finally {
    loadingOverview.value = false
  }
}

/** 查某个进程打开的文件 */
async function loadProcess(pid: number): Promise<void> {
  if (pid <= 0) {
    ElMessage.warning(t('pages.handles.pidRequired'))
    return
  }

  selectedPid.value = pid
  loadingProcess.value = true
  processResult.value = null
  try {
    processResult.value = await hostApi.native.handlesListProcess(pid)
  } catch (error) {
    ElMessage.error(t('pages.handles.processFailed', { msg: formatHostError(error) }))
  } finally {
    loadingProcess.value = false
  }
}

/** 从排行里点选进程 */
async function pickRow(row: { processId: number }): Promise<void> {
  pidInput.value = String(row.processId)
  await loadProcess(row.processId)
}

/** 按输入框的 PID 查 */
async function loadFromInput(): Promise<void> {
  const pid = Number(pidInput.value.trim())
  if (!Number.isInteger(pid) || pid <= 0) {
    ElMessage.warning(t('pages.handles.pidRequired'))
    return
  }

  await loadProcess(pid)
}

/** 选择文件 */
async function pickFile(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.handles.pickTitle'),
      filter: t('pages.handles.filterAll'),
    })
    const path = picked?.paths?.[0]
    if (!path) {
      return
    }

    filePath.value = path
    await searchByPath()
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

/** 全系统搜索 */
async function searchByPath(): Promise<void> {
  if (!hostAvailable.value) {
    ElMessage.warning(t('pages.handles.hostUnavailable'))
    return
  }

  const path = filePath.value.trim()
  if (!path) {
    ElMessage.warning(t('pages.handles.pathRequired'))
    return
  }

  scanning.value = true
  searchResult.value = null
  try {
    searchResult.value = await hostApi.native.handlesFindByPath(path, 20_000)
    if (searchResult.value.timedOut) {
      ElMessage.warning(t('pages.handles.partial'))
    }
  } catch (error) {
    ElMessage.error(t('pages.handles.searchFailed', { msg: formatHostError(error) }))
  } finally {
    scanning.value = false
  }
}

/** 复制路径 */
async function copy(text: string): Promise<void> {
  if (!text) {
    return
  }

  try {
    await hostApi.native.copyText(text)
    ElMessage.success(t('pages.handles.copied'))
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

/** 跳转到「文件占用解锁」页（Restart Manager 路线，可直接结束进程） */
function gotoFileLock(): void {
  window.location.hash = '#/management/file-lock'
}

onMounted(() => {
  void refreshOverview()
})
</script>

<template>
  <div class="page">
    <el-card shadow="never" class="header-card">
      <div class="toolbar">
        <span class="panel-title">{{ t('pages.handles.title') }}</span>
        <span class="subtitle">{{ t('pages.handles.subtitle') }}</span>
        <div class="toolbar-actions">
          <el-tag v-if="overview" size="small" :type="overview.elevated ? 'success' : 'info'" disable-transitions>
            {{ overview.elevated ? t('pages.handles.elevated') : t('pages.handles.notElevated') }}
          </el-tag>
          <el-button size="small" :loading="loadingOverview" :icon="Refresh" @click="refreshOverview">
            {{ t('pages.handles.refresh') }}
          </el-button>
          <el-button size="small" text @click="gotoFileLock">{{ t('pages.handles.gotoFileLock') }}</el-button>
        </div>
      </div>
    </el-card>

    <!-- 概览 -->
    <el-card shadow="never" class="overview-card" v-loading="loadingOverview">
      <div class="stats">
        <div class="stat">
          <span class="stat-value">{{ (overview?.totalHandles ?? 0).toLocaleString() }}</span>
          <span class="stat-label">{{ t('pages.handles.statTotal') }}</span>
        </div>
        <div class="stat">
          <span class="stat-value">{{ (overview?.processCount ?? 0).toLocaleString() }}</span>
          <span class="stat-label">{{ t('pages.handles.statProcess') }}</span>
        </div>
        <div class="stat">
          <span class="stat-value">{{ (overview?.accessibleProcesses ?? 0).toLocaleString() }}</span>
          <span class="stat-label">{{ t('pages.handles.statAccessible') }}</span>
        </div>
        <div class="stat">
          <span class="stat-value" :class="{ danger: (overview?.deniedProcesses ?? 0) > 0 }">
            {{ (overview?.deniedProcesses ?? 0).toLocaleString() }}
          </span>
          <span class="stat-label">{{ t('pages.handles.statDenied') }}</span>
        </div>
        <div class="stat hint-stat">
          <span class="stat-label">{{ t('pages.handles.scopeHint') }}</span>
        </div>
      </div>
    </el-card>

    <el-tabs v-model="activeTab" class="tabs">
      <!-- 按进程 -->
      <el-tab-pane :label="t('pages.handles.tabProcess')" name="process">
        <div class="split">
          <el-card shadow="never" class="panel rank-card">
            <template #header>
              <div class="card-head">
                <span class="card-title">{{ t('pages.handles.rankCard') }}</span>
                <div class="head-right">
                  <el-input
                    v-model="pidInput"
                    size="small"
                    class="pid-input"
                    :placeholder="t('pages.handles.pidPlaceholder')"
                    @keyup.enter="loadFromInput"
                  />
                  <el-button size="small" :icon="Search" @click="loadFromInput">{{ t('pages.handles.query') }}</el-button>
                </div>
              </div>
            </template>

            <el-table
              :data="overview?.topProcesses ?? []"
              size="small"
              stripe
              height="100%"
              highlight-current-row
              @row-click="pickRow"
            >
              <template #empty>
                <div class="empty">{{ t('pages.handles.rankEmpty') }}</div>
              </template>
              <el-table-column :label="t('pages.handles.colProcess')" min-width="140" show-overflow-tooltip>
                <template #default="{ row }">
                  <span>{{ row.processName || t('pages.handles.unknownProcess') }}</span>
                </template>
              </el-table-column>
              <el-table-column prop="processId" :label="t('pages.handles.colPid')" width="80" />
              <el-table-column :label="t('pages.handles.colHandles')" width="90" align="right">
                <template #default="{ row }">{{ row.handleCount.toLocaleString() }}</template>
              </el-table-column>
            </el-table>
          </el-card>

          <el-card shadow="never" class="panel files-card" v-loading="loadingProcess">
            <template #header>
              <div class="card-head">
                <span class="card-title">
                  {{ processResult ? t('pages.handles.filesCard', { name: processResult.processName || t('pages.handles.unknownProcess'), pid: processResult.processId }) : t('pages.handles.filesCardEmpty') }}
                </span>
                <div class="head-right">
                  <el-input
                    v-model="processKeyword"
                    size="small"
                    class="filter-input"
                    :placeholder="t('pages.handles.filterPath')"
                    clearable
                  />
                </div>
              </div>
            </template>

            <div v-if="!processResult" class="empty">{{ t('pages.handles.filesHint') }}</div>
            <template v-else>
              <div class="meta">
                <span>{{ t('pages.handles.metaTotal', { count: processResult.totalHandles }) }}</span>
                <span>{{ t('pages.handles.metaFiles', { count: processResult.fileHandles }) }}</span>
                <span v-if="processResult.truncated" class="warn">{{ t('pages.handles.metaTruncated') }}</span>
              </div>

              <el-table :data="filteredFiles" size="small" stripe height="100%">
                <template #empty>
                  <div class="empty">{{ t('pages.handles.noFile') }}</div>
                </template>
                <el-table-column :label="t('pages.handles.colPath')" min-width="320" show-overflow-tooltip>
                  <template #default="{ row }">
                    <span class="mono clickable" @click="copy(row.path)">{{ row.path }}</span>
                  </template>
                </el-table-column>
                <el-table-column :label="t('pages.handles.colHandle')" width="110">
                  <template #default="{ row }">
                    <span class="mono">{{ row.handleHex }}</span>
                  </template>
                </el-table-column>
                <el-table-column :label="t('pages.handles.colAccess')" width="120">
                  <template #default="{ row }">
                    <span class="mono">{{ row.access }}</span>
                  </template>
                </el-table-column>
                <el-table-column :label="t('pages.handles.colCount')" width="80" align="right">
                  <template #default="{ row }">{{ row.count }}</template>
                </el-table-column>
              </el-table>
            </template>
          </el-card>
        </div>
      </el-tab-pane>

      <!-- 按文件 -->
      <el-tab-pane :label="t('pages.handles.tabFile')" name="file">
        <div class="file-pane" v-loading="scanning">
          <el-card shadow="never" class="panel">
            <div class="search-row">
              <el-input
                v-model="filePath"
                size="small"
                class="path-input"
                :placeholder="t('pages.handles.pathPlaceholder')"
                clearable
                @keyup.enter="searchByPath"
              />
              <el-button size="small" :icon="FolderOpened" @click="pickFile">{{ t('pages.handles.pick') }}</el-button>
              <el-button size="small" type="primary" :loading="scanning" :icon="Search" @click="searchByPath">
                {{ t('pages.handles.search') }}
              </el-button>
              <span class="hint">{{ t('pages.handles.searchHint') }}</span>
            </div>
          </el-card>

          <el-card shadow="never" class="panel result-panel">
            <template #header>
              <div class="card-head">
                <span class="card-title">{{ t('pages.handles.matchCard') }}</span>
                <el-tag v-if="searchResult" size="small" type="info" disable-transitions>
                  {{ searchResult.matches.length }}
                </el-tag>
                <span v-if="searchResult" class="head-right hint">
                  {{ t('pages.handles.scanMeta', { handles: searchResult.scannedHandles, processes: searchResult.scannedProcesses }) }}
                </span>
              </div>
            </template>

            <div v-if="!searchResult" class="empty">{{ t('pages.handles.matchEmpty') }}</div>
            <template v-else>
              <div v-if="searchResult.timedOut" class="warn banner">{{ t('pages.handles.partial') }}</div>
              <el-table :data="searchResult.matches" size="small" stripe height="100%">
                <template #empty>
                  <div class="empty">{{ t('pages.handles.noMatch') }}</div>
                </template>
                <el-table-column :label="t('pages.handles.colProcess')" min-width="150" show-overflow-tooltip>
                  <template #default="{ row }">{{ row.processName || t('pages.handles.unknownProcess') }}</template>
                </el-table-column>
                <el-table-column prop="processId" :label="t('pages.handles.colPid')" width="80" />
                <el-table-column :label="t('pages.handles.colHandle')" width="110">
                  <template #default="{ row }">
                    <span class="mono">{{ row.handleHex }}</span>
                  </template>
                </el-table-column>
                <el-table-column :label="t('pages.handles.colAccess')" width="120">
                  <template #default="{ row }">
                    <span class="mono">{{ row.access }}</span>
                  </template>
                </el-table-column>
                <el-table-column :label="t('pages.handles.colPath')" min-width="300" show-overflow-tooltip>
                  <template #default="{ row }">
                    <span class="mono">{{ row.path }}</span>
                  </template>
                </el-table-column>
              </el-table>
            </template>
          </el-card>
        </div>
      </el-tab-pane>
    </el-tabs>
  </div>
</template>

<style scoped lang="scss">
.page {
  height: 100%;
  min-height: 0;
  display: flex;
  flex-direction: column;
  gap: var(--yd-space-3);
}

.header-card {
  flex: none;

  :deep(.el-card__body) {
    padding: var(--yd-space-3) var(--el-card-padding, 16px);
  }
}

.toolbar {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
}

.panel-title {
  font-weight: 600;
}

.subtitle {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.toolbar-actions {
  margin-left: auto;
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
}

.overview-card {
  flex: none;

  :deep(.el-card__body) {
    padding: var(--yd-space-2) var(--el-card-padding, 16px);
  }
}

.stats {
  display: flex;
  align-items: center;
  gap: var(--yd-space-5, 24px);
  flex-wrap: wrap;
}

.stat {
  display: flex;
  flex-direction: column;
  min-width: 90px;
}

.stat-value {
  font-size: 18px;
  font-weight: 600;
  color: var(--el-text-color-primary);

  &.danger {
    color: var(--el-color-warning);
  }
}

.stat-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.hint-stat {
  margin-left: auto;
  max-width: 380px;
}

.tabs {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;

  :deep(.el-tabs__content) {
    flex: 1;
    min-height: 0;
  }

  :deep(.el-tab-pane) {
    height: 100%;
    min-height: 0;
    display: flex;
    flex-direction: column;
  }
}

.split {
  flex: 1;
  min-height: 0;
  display: grid;
  grid-template-columns: minmax(0, 340px) minmax(0, 1fr);
  gap: var(--yd-space-3);
}

.panel {
  min-height: 0;

  :deep(.el-card__body) {
    height: 100%;
    min-height: 0;
    display: flex;
    flex-direction: column;
    gap: var(--yd-space-2);
    padding: var(--yd-space-2) var(--el-card-padding, 16px);
  }
}

.file-pane {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;
  gap: var(--yd-space-3);
}

.result-panel {
  flex: 1;
}

.search-row {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
  flex-wrap: wrap;
}

.path-input {
  width: 380px;
}

.filter-input {
  width: 180px;
}

.pid-input {
  width: 110px;
}

.card-head {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
  min-width: 0;
}

.card-title {
  font-weight: 600;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.head-right {
  margin-left: auto;
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
}

.meta {
  display: flex;
  gap: var(--yd-space-3);
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  flex: none;
}

.warn {
  color: var(--el-color-warning);
}

.banner {
  font-size: var(--yd-font-xs);
  padding: 4px 0;
}

.hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.empty {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
  padding: var(--yd-space-3) 0;
  text-align: center;
}

.mono {
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--yd-font-xs);
}

.clickable {
  cursor: pointer;

  &:hover {
    color: var(--el-color-primary);
  }
}

@media (max-width: 1180px) {
  .split {
    grid-template-columns: minmax(0, 1fr);
    grid-template-rows: minmax(0, 220px) minmax(0, 1fr);
  }

  .path-input {
    width: 240px;
  }

  .hint-stat {
    margin-left: 0;
  }
}
</style>
