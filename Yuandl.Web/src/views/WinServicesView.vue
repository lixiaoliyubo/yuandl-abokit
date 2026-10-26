<script setup lang="ts">

/**
 * Windows 服务 / 计划任务管理 —— 服务走宿主 ServiceController（native.ServiceList/ServiceAction），
 * 计划任务走 schtasks CSV（native.TaskList/TaskAction）
 *
 * 🔴 本页所有面向用户的文案都走 vue-i18n，词条在 `locales/pages/winServices.ts`
 *    的 `winServices` 命名空间下。
 */
import { ref, computed, onMounted } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { Refresh, VideoPlay, VideoPause, SwitchButton, CaretRight, CircleClose } from '@element-plus/icons-vue'
import { winServices } from '@/api/host'
import type { WinServiceItem, WinTaskItem } from '@/types/host'
defineOptions({ name: "management-win-services" });

const { t } = useI18n()

const tab = ref<'services' | 'tasks'>('services')
const loading = ref(false)
const keyword = ref('')

/* ---------- 服务 ---------- */
const services = ref<WinServiceItem[]>([])
const filteredServices = computed(() => {
  const k = keyword.value.trim().toLowerCase()
  if (!k) return services.value
  return services.value.filter(
    (s) => s.name.toLowerCase().includes(k) || s.displayName.toLowerCase().includes(k),
  )
})

const statusTag = (s: string): 'success' | 'info' | 'danger' | 'warning' =>
  s === 'Running' ? 'success' : s === 'Stopped' ? 'info' : s === 'Paused' ? 'warning' : 'danger'

/**
 * 服务状态文案。
 *
 * 🔴 宿主给的是原始枚举值（Running / Stopped / …），中文态与英文态各有一套说法，
 *    映射表的取值走 `t()` —— 切语言时表格里的状态标签会跟着刷新。
 */
const statusText = (s: string): string =>
  ({
    Running: t('pages.winServices.statusRunning'),
    Stopped: t('pages.winServices.statusStopped'),
    Paused: t('pages.winServices.statusPaused'),
    StartPending: t('pages.winServices.statusStarting'),
    StopPending: t('pages.winServices.statusStopping'),
  })[s] ?? s

/** 加载服务。 */
async function loadServices(): Promise<void> {
  loading.value = true
  try {
    services.value = (await winServices.list()).services
  } catch (e) {
    ElMessage.error(t('pages.winServices.loadServicesFailed', { msg: (e as Error).message }))
  } finally {
    loading.value = false
  }
}

/** 服务动作的动词（确认框 / 提示语里用） */
const SERVICE_VERBS = {
  start: 'pages.winServices.actionStart',
  stop: 'pages.winServices.actionStop',
  restart: 'pages.winServices.actionRestart',
} as const

/** 返回服务动作。 */
async function svcAction(row: WinServiceItem, action: keyof typeof SERVICE_VERBS): Promise<void> {
  const verb = t(SERVICE_VERBS[action])
  try {
    await ElMessageBox.confirm(
      t('pages.winServices.confirmService', { verb, name: row.displayName, id: row.name }),
      t('pages.winServices.confirmTitle'),
      { type: 'warning' },
    )
  } catch {
    return
  }
  try {
    const r = await winServices.action(row.name, action)
    ElMessage.success(t('pages.winServices.serviceOk', { verb, status: statusText(r.status ?? '') }))
    await loadServices()
  } catch (e) {
    ElMessage.error(t('pages.winServices.serviceFailed', { verb, msg: (e as Error).message }))
  }
}

/* ---------- 计划任务 ---------- */
const tasks = ref<WinTaskItem[]>([])
const filteredTasks = computed(() => {
  const k = keyword.value.trim().toLowerCase()
  if (!k) return tasks.value
  return tasks.value.filter((task) => task.name.toLowerCase().includes(k))
})

/** 加载任务。 */
async function loadTasks(): Promise<void> {
  loading.value = true
  try {
    tasks.value = (await winServices.taskList()).tasks
  } catch (e) {
    ElMessage.error(t('pages.winServices.loadTasksFailed', { msg: (e as Error).message }))
  } finally {
    loading.value = false
  }
}

const taskStatusTag = (s: string): 'success' | 'info' | 'danger' =>
  s.includes(t('pages.winServices.readyState')) || /Ready/i.test(s) ? 'success' : /禁用|Disabled/i.test(s) ? 'danger' : 'info'

/** 计划任务动作的动词（确认框 / 提示语里用） */
const TASK_VERBS = {
  run: 'pages.winServices.actionRun',
  end: 'pages.winServices.actionEnd',
  enable: 'pages.winServices.actionEnable',
  disable: 'pages.winServices.actionDisable',
  delete: 'pages.winServices.actionDelete',
} as const

/** 返回任务动作。 */
async function taskAction(row: WinTaskItem, action: keyof typeof TASK_VERBS): Promise<void> {
  const verb = t(TASK_VERBS[action])
  if (action === 'delete' || action === 'run') {
    try {
      await ElMessageBox.confirm(
        t('pages.winServices.confirmTask', { name: row.name, verb }),
        t('pages.winServices.confirmTitle'),
        { type: 'warning' },
      )
    } catch {
      return
    }
  }
  try {
    await winServices.taskAction(`\\${row.name}`, action)
    ElMessage.success(t('pages.winServices.taskOk', { verb }))
    if (action !== 'run') await loadTasks()
  } catch (e) {
    ElMessage.error(t('pages.winServices.serviceFailed', { verb, msg: (e as Error).message }))
  }
}

/** 加载内容。 */
function load(): void {
  void (tab.value === 'services' ? loadServices() : loadTasks())
}

onMounted(loadServices)

/** 切换标签页。 */
function switchTab(name: string | number): void {
  tab.value = name as 'services' | 'tasks'
  keyword.value = ''
  load()
}
</script>

<template>
  <div class="svc-page">
    <el-card shadow="never" class="main-card">
      <template #header>
        <div class="head">
          <el-tabs :model-value="tab" @tab-change="switchTab">
            <el-tab-pane :label="t('pages.winServices.tabServices')" name="services" />
            <el-tab-pane :label="t('pages.winServices.tabTasks')" name="tasks" />
          </el-tabs>
          <div class="tools">
            <el-input v-model="keyword" :placeholder="t('pages.winServices.searchPlaceholder')" clearable style="width: 200px" />
            <el-button :icon="Refresh" :loading="loading" @click="load">{{ t('pages.winServices.refresh') }}</el-button>
          </div>
        </div>
      </template>

      <el-table v-if="tab === 'services'" v-loading="loading" :data="filteredServices" size="small" height="100%">
        <el-table-column :label="t('pages.winServices.colDisplayName')" min-width="220" show-overflow-tooltip>
          <template #default="{ row }">{{ row.displayName }}</template>
        </el-table-column>
        <el-table-column prop="name" :label="t('pages.winServices.colServiceName')" min-width="180" show-overflow-tooltip />
        <el-table-column :label="t('pages.winServices.colStatus')" width="90">
          <template #default="{ row }">
            <el-tag :type="statusTag(row.status)" size="small">{{ statusText(row.status) }}</el-tag>
          </template>
        </el-table-column>
        <el-table-column prop="startType" :label="t('pages.winServices.colStartType')" width="100" />
        <el-table-column :label="t('pages.winServices.colActions')" width="170" align="center">
          <template #default="{ row }">
            <el-button :icon="VideoPlay" link type="success" :disabled="row.status === 'Running'" @click="svcAction(row, 'start')">{{ t('pages.winServices.actionStart') }}</el-button>
            <el-button :icon="VideoPause" link type="warning" :disabled="!row.canStop" @click="svcAction(row, 'stop')">{{ t('pages.winServices.actionStop') }}</el-button>
            <el-button :icon="SwitchButton" link type="primary" :disabled="row.status !== 'Running' || !row.canStop" @click="svcAction(row, 'restart')">{{ t('pages.winServices.actionRestart') }}</el-button>
          </template>
        </el-table-column>
      </el-table>

      <el-table v-else v-loading="loading" :data="filteredTasks" size="small" height="100%">
        <el-table-column prop="name" :label="t('pages.winServices.colTaskName')" min-width="300" show-overflow-tooltip />
        <el-table-column prop="nextRun" :label="t('pages.winServices.colNextRun')" width="180" />
        <el-table-column :label="t('pages.winServices.colStatus')" width="130">
          <template #default="{ row }">
            <el-tag :type="taskStatusTag(row.status)" size="small">{{ row.status }}</el-tag>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.winServices.colActions')" width="230" align="center">
          <template #default="{ row }">
            <el-button :icon="CaretRight" link type="success" @click="taskAction(row, 'run')">{{ t('pages.winServices.actionRun') }}</el-button>
            <el-button :icon="CircleClose" link type="warning" @click="taskAction(row, 'end')">{{ t('pages.winServices.actionEnd') }}</el-button>
            <el-button link type="primary" @click="taskAction(row, 'enable')">{{ t('pages.winServices.actionEnable') }}</el-button>
            <el-button link type="info" @click="taskAction(row, 'disable')">{{ t('pages.winServices.actionDisable') }}</el-button>
            <el-button link type="danger" @click="taskAction(row, 'delete')">{{ t('pages.winServices.actionDelete') }}</el-button>
          </template>
        </el-table-column>
      </el-table>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.svc-page {
  height: 100%;
  display: flex;

  .main-card {
    flex: 1;
    min-width: 0;
    display: flex;
    flex-direction: column;

    :deep(.el-card__body) {
      flex: 1;
      min-height: 0;
    }
  }
}

.head {
  display: flex;
  align-items: center;
  gap: 16px;

  :deep(.el-tabs) {
    flex: 1;

    .el-tabs__header {
      margin-bottom: 0;
    }
  }

  .tools {
    display: flex;
    gap: 8px;
  }
}
</style>
