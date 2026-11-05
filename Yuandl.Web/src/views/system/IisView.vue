<!--
  工具：IIS 管理（菜单：系统管理）
  路由：/management/iis
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：hostApi.native、@/api/bridge
-->

<script setup lang="ts">
/**
 * IIS 站点 / 应用池管理（B-10，hostOnly）。
 * 读走 Microsoft.Web.Administration（applicationHost.config）；
 * 启停 / 回收需要管理员。本机未安装 IIS 时整页降级为安装引导。
 */
import { ElMessage, ElMessageBox } from 'element-plus'
import { Refresh, VideoPause, VideoPlay } from '@element-plus/icons-vue'
import { computed, onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { hostApi, isHostAvailable } from '@/api/host'
import { HostCallError, formatHostError } from '@/api/bridge'
import RowActionMenu, { type RowActionItem } from '@/components/RowActionMenu.vue'
import type { IisAppPoolDto, IisOverviewDto, IisSiteDto } from '@/types/host'

const { t } = useI18n()
const hostReady = isHostAvailable()

const loading = ref(false)
const isAdmin = ref(false)
const overview = ref<IisOverviewDto | null>(null)
/** 未安装 IIS 的降级标记（按服务端 messageKey 判定） */
const notInstalled = ref(false)
const loadError = ref('')

/** 当前激活的 tab：sites / pools。 */
const activeTab = ref('sites')

const siteCount = computed(() => overview.value?.sites.length ?? 0)
const poolCount = computed(() => overview.value?.appPools.length ?? 0)

/** 状态词条映射（避免动态 t() 键）。 */
function siteStateText(state: string): string {
  if (state === 'started') return t('pages.iis.siteStarted')
  if (state === 'starting') return t('pages.iis.siteStarting')
  if (state === 'stopping') return t('pages.iis.siteStopping')
  if (state === 'stopped') return t('pages.iis.siteStopped')
  return t('pages.iis.siteUnknown')
}

/** 应用池状态词条。 */
function poolStateText(state: string): string {
  if (state === 'started') return t('pages.iis.poolStarted')
  if (state === 'stopped') return t('pages.iis.poolStopped')
  return t('pages.iis.siteUnknown')
}

/** 加载总览；IIS 未安装时切降级视图而非报错。 */
async function load(): Promise<void> {
  loading.value = true
  loadError.value = ''
  try {
    overview.value = await hostApi.native.iisGetOverview()
    notInstalled.value = false
  } catch (error) {
    if (error instanceof HostCallError && error.messageKey === 'pages.host.errors.IisNotInstalled') {
      notInstalled.value = true
    } else {
      ElMessage.error(formatHostError(error, 'pages.host.unknown'))
      loadError.value = formatHostError(error, 'pages.host.unknown')
    }
  } finally {
    loading.value = false
  }
}

// 站点操作

/** 站点行操作：启动 / 停止。 */
function siteActions(row: IisSiteDto): RowActionItem[] {
  const items: RowActionItem[] = []
  if (row.state === 'stopped') {
    items.push({ command: 'start', label: t('pages.iis.startSite'), icon: VideoPlay, disabled: !isAdmin.value })
  } else if (row.state === 'started') {
    items.push({ command: 'stop', label: t('pages.iis.stopSite'), icon: VideoPause, danger: true, disabled: !isAdmin.value })
  }
  return items
}

/** 分发站点行命令。 */
async function onSiteCommand(command: string, row: IisSiteDto): Promise<void> {
  if (command === 'stop') {
    try {
      await ElMessageBox.confirm(
        t('pages.iis.confirmSiteStop', { name: row.name }),
        t('pages.iis.confirmSiteStopTitle'),
        { type: 'warning' },
      )
    } catch {
      return
    }
  }

  try {
    await hostApi.native.iisSetSiteState(row.name, command === 'start')
    ElMessage.success(command === 'start' ? t('pages.iis.siteStartedTip') : t('pages.iis.siteStoppedTip'))
    await load()
  } catch (error) {
    ElMessage.error(formatHostError(error, 'pages.host.unknown'))
  }
}

// 应用池操作

/** 应用池行操作：启动 / 停止 / 回收。 */
function poolActions(row: IisAppPoolDto): RowActionItem[] {
  const items: RowActionItem[] = []
  if (row.state === 'stopped') {
    items.push({ command: 'start', label: t('pages.iis.startPool'), icon: VideoPlay, disabled: !isAdmin.value })
  } else if (row.state === 'started') {
    items.push({ command: 'recycle', label: t('pages.iis.recyclePool'), icon: Refresh, disabled: !isAdmin.value })
    items.push({ command: 'stop', label: t('pages.iis.stopPool'), icon: VideoPause, danger: true, divided: true, disabled: !isAdmin.value })
  }
  return items
}

/** 分发应用池行命令；回收有独立确认。 */
async function onPoolCommand(command: string, row: IisAppPoolDto): Promise<void> {
  if (command === 'recycle') {
    try {
      await ElMessageBox.confirm(
        t('pages.iis.confirmRecycle', { name: row.name }),
        t('pages.iis.confirmRecycleTitle'),
        { type: 'warning' },
      )
    } catch {
      return
    }
  }

  try {
    await hostApi.native.iisSetAppPoolState(row.name, command)
    ElMessage.success(
      command === 'start'
        ? t('pages.iis.poolStartedTip')
        : command === 'stop'
          ? t('pages.iis.poolStoppedTip')
          : t('pages.iis.poolRecycledTip'),
    )
    await load()
  } catch (error) {
    ElMessage.error(formatHostError(error, 'pages.host.unknown'))
  }
}

/** 托管运行时展示（空 = 无托管代码）。 */
function runtimeText(version: string): string {
  return version || t('pages.iis.noManagedCode')
}

onMounted(async () => {
  if (!hostReady) return
  try {
    isAdmin.value = (await hostApi.native.fwIsAdmin()).isAdmin
  } catch {
    isAdmin.value = false
  }
  await load()
})
</script>

<template>
  <div class="page-shell iis-page">
    <template v-if="hostReady">
      <el-empty v-if="notInstalled" :description="t('pages.iis.notInstalledTitle')">
        <div class="not-installed-hint">
          <p>{{ t('pages.iis.notInstalledHint') }}</p>
          <p class="muted">{{ t('pages.iis.installHintWin11') }}</p>
        </div>
      </el-empty>

      <template v-else>
        <div v-loading="loading" class="summary-row">
          <div class="summary-card">
            <div class="summary-label">{{ t('pages.iis.versionLabel') }}</div>
            <div class="summary-value">{{ overview?.version || '—' }}</div>
          </div>
          <div class="summary-card">
            <div class="summary-label">{{ t('pages.iis.siteCountLabel') }}</div>
            <div class="summary-value">{{ siteCount }}</div>
          </div>
          <div class="summary-card">
            <div class="summary-label">{{ t('pages.iis.poolCountLabel') }}</div>
            <div class="summary-value">{{ poolCount }}</div>
          </div>
          <div class="summary-actions">
            <el-button :icon="Refresh" @click="load">{{ t('pages.iis.refresh') }}</el-button>
          </div>
        </div>

        <el-alert
          v-if="!isAdmin"
          :title="t('pages.iis.adminRequiredHint')"
          type="info"
          :closable="false"
          class="admin-alert"
        />

        <div class="table-card">
          <el-tabs v-model="activeTab" class="iis-tabs">
            <el-tab-pane
              name="sites"
              :label="`${t('pages.iis.sitesCard')} (${siteCount})`"
            >
              <el-table v-loading="loading" :data="overview?.sites" size="default">
                <el-table-column prop="id" :label="t('pages.iis.colSiteId')" width="70" />
                <el-table-column prop="name" :label="t('pages.iis.colSiteName')" min-width="160" />
                <el-table-column :label="t('pages.iis.colSiteState')" width="100">
                  <template #default="{ row }">
                    <el-tag :type="row.state === 'started' ? 'success' : 'info'" size="small">
                      {{ siteStateText(row.state) }}
                    </el-tag>
                  </template>
                </el-table-column>
                <el-table-column prop="appPoolName" :label="t('pages.iis.colAppPool')" min-width="130" />
                <el-table-column :label="t('pages.iis.colPhysicalPath')" min-width="200">
                  <template #default="{ row }">
                    <span class="path-text" :title="row.physicalPath">{{ row.physicalPath }}</span>
                  </template>
                </el-table-column>
                <el-table-column :label="t('pages.iis.colBindings')" min-width="220">
                  <template #default="{ row }">
                    <div class="binding-list">
                      <el-tag v-for="binding in row.bindings" :key="binding" size="small" type="info" class="binding-tag">
                        {{ binding }}
                      </el-tag>
                    </div>
                  </template>
                </el-table-column>
                <el-table-column :label="t('pages.iis.colOps')" width="90" align="center">
                  <template #default="{ row }">
                    <RowActionMenu :items="siteActions(row)" @command="(cmd: string) => onSiteCommand(cmd, row)" />
                  </template>
                </el-table-column>
                <template #empty>
                  <el-empty :description="t('pages.iis.emptySites')" />
                </template>
              </el-table>
            </el-tab-pane>

            <el-tab-pane
              name="pools"
              :label="`${t('pages.iis.poolsCard')} (${poolCount})`"
            >
              <el-table v-loading="loading" :data="overview?.appPools" size="default">
                <el-table-column prop="name" :label="t('pages.iis.colPoolName')" min-width="180" />
                <el-table-column :label="t('pages.iis.colPoolState')" width="100">
                  <template #default="{ row }">
                    <el-tag :type="row.state === 'started' ? 'success' : 'info'" size="small">
                      {{ poolStateText(row.state) }}
                    </el-tag>
                  </template>
                </el-table-column>
                <el-table-column :label="t('pages.iis.colRuntime')" width="140">
                  <template #default="{ row }">{{ runtimeText(row.runtimeVersion) }}</template>
                </el-table-column>
                <el-table-column :label="t('pages.iis.colPipeline')" width="100">
                  <template #default="{ row }">
                    {{ row.pipelineMode === 'integrated' ? t('pages.iis.pipelineIntegrated') : t('pages.iis.pipelineClassic') }}
                  </template>
                </el-table-column>
                <el-table-column :label="t('pages.iis.colStartMode')" width="110">
                  <template #default="{ row }">
                    {{ row.startMode === 'AlwaysRunning' ? t('pages.iis.startModeAlways') : t('pages.iis.startModeOnDemand') }}
                  </template>
                </el-table-column>
                <el-table-column prop="workerProcesses" :label="t('pages.iis.colWorkers')" width="100" />
                <el-table-column :label="t('pages.iis.colOps')" width="90" align="center">
                  <template #default="{ row }">
                    <RowActionMenu :items="poolActions(row)" @command="(cmd: string) => onPoolCommand(cmd, row)" />
                  </template>
                </el-table-column>
                <template #empty>
                  <el-empty :description="t('pages.iis.emptyPools')" />
                </template>
              </el-table>
            </el-tab-pane>
          </el-tabs>
        </div>
      </template>
    </template>

    <el-empty v-else :description="t('pages.iis.hostUnavailable')" />
  </div>
</template>

<style lang="scss" scoped>
.iis-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  min-height: 0;
}

.not-installed-hint {
  max-width: 520px;
  text-align: left;

  p {
    margin: 0 0 8px;
  }

  .muted {
    color: var(--el-text-color-secondary);
    font-size: var(--ydl-font-sm);
  }
}

.summary-row {
  display: grid;
  grid-template-columns: repeat(3, 1fr) auto;
  gap: 12px;
  align-items: stretch;
}

.summary-card {
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--el-fill-color-extra-light);
  padding: 10px 14px;
}

.summary-label {
  font-size: var(--ydl-font-sm);
  color: var(--el-text-color-secondary);
}

.summary-value {
  font-size: 22px;
  font-weight: 600;
  line-height: 1.3;
}

.summary-actions {
  display: flex;
  align-items: center;
}

.admin-alert {
  --el-alert-padding: 8px 12px;
}

.table-card {
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  padding: 8px 14px 12px;
  display: flex;
  flex-direction: column;
  min-height: 0;
}

.iis-tabs {
  :deep(.el-tabs__header) {
    margin-bottom: 12px;
  }

  :deep(.el-tabs__content) {
    overflow: visible;
  }
}

.path-text {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  display: block;
}

.binding-list {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;

  .binding-tag {
    max-width: 200px;
    overflow: hidden;
    text-overflow: ellipsis;
  }
}
</style>
