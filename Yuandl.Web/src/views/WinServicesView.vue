<script setup lang="ts">

/**
 * Windows 服务 / 计划任务管理 —— 服务走宿主 ServiceController（native.ServiceList/ServiceAction），
 * 计划任务走 schtasks CSV（native.TaskList/TaskAction）
 */
import { ref, computed, onMounted } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { Refresh, VideoPlay, VideoPause, SwitchButton, CaretRight, CircleClose } from '@element-plus/icons-vue'
import { winServices } from '@/api/host'
import type { WinServiceItem, WinTaskItem } from '@/types/host'
defineOptions({ name: "management-win-services" });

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
const statusText = (s: string): string =>
  ({ Running: '运行中', Stopped: '已停止', Paused: '已暂停', StartPending: '启动中', StopPending: '停止中' })[s] ?? s

async function loadServices(): Promise<void> {
  loading.value = true
  try {
    services.value = (await winServices.list()).services
  } catch (e) {
    ElMessage.error(`读取服务失败：${(e as Error).message}`)
  } finally {
    loading.value = false
  }
}

async function svcAction(row: WinServiceItem, action: 'start' | 'stop' | 'restart'): Promise<void> {
  const verb = { start: '启动', stop: '停止', restart: '重启' }[action]
  try {
    await ElMessageBox.confirm(`确定${verb}服务「${row.displayName}」（${row.name}）？`, '确认', { type: 'warning' })
  } catch {
    return
  }
  try {
    const r = await winServices.action(row.name, action)
    ElMessage.success(`${verb}成功，当前状态：${statusText(r.status ?? '')}`)
    await loadServices()
  } catch (e) {
    ElMessage.error(`${verb}失败：${(e as Error).message}`)
  }
}

/* ---------- 计划任务 ---------- */
const tasks = ref<WinTaskItem[]>([])
const filteredTasks = computed(() => {
  const k = keyword.value.trim().toLowerCase()
  if (!k) return tasks.value
  return tasks.value.filter((t) => t.name.toLowerCase().includes(k))
})

async function loadTasks(): Promise<void> {
  loading.value = true
  try {
    tasks.value = (await winServices.taskList()).tasks
  } catch (e) {
    ElMessage.error(`读取计划任务失败：${(e as Error).message}`)
  } finally {
    loading.value = false
  }
}

const taskStatusTag = (s: string): 'success' | 'info' | 'danger' =>
  s.includes('准备就绪') || /Ready/i.test(s) ? 'success' : /禁用|Disabled/i.test(s) ? 'danger' : 'info'

async function taskAction(row: WinTaskItem, action: 'run' | 'end' | 'enable' | 'disable' | 'delete'): Promise<void> {
  const verb = { run: '立即运行', end: '结束', enable: '启用', disable: '禁用', delete: '删除' }[action]
  if (action === 'delete' || action === 'run') {
    try {
      await ElMessageBox.confirm(`确定对任务「${row.name}」执行「${verb}」？`, '确认', { type: 'warning' })
    } catch {
      return
    }
  }
  try {
    await winServices.taskAction(`\\${row.name}`, action)
    ElMessage.success(`${verb}成功`)
    if (action !== 'run') await loadTasks()
  } catch (e) {
    ElMessage.error(`${verb}失败：${(e as Error).message}`)
  }
}

function load(): void {
  void (tab.value === 'services' ? loadServices() : loadTasks())
}

onMounted(loadServices)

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
            <el-tab-pane label="Windows 服务" name="services" />
            <el-tab-pane label="计划任务" name="tasks" />
          </el-tabs>
          <div class="tools">
            <el-input v-model="keyword" placeholder="搜索名称…" clearable style="width: 200px" />
            <el-button :icon="Refresh" :loading="loading" @click="load">刷新</el-button>
          </div>
        </div>
      </template>

      <el-table v-if="tab === 'services'" v-loading="loading" :data="filteredServices" size="small" height="100%">
        <el-table-column label="显示名" min-width="220" show-overflow-tooltip>
          <template #default="{ row }">{{ row.displayName }}</template>
        </el-table-column>
        <el-table-column prop="name" label="服务名" min-width="180" show-overflow-tooltip />
        <el-table-column label="状态" width="90">
          <template #default="{ row }">
            <el-tag :type="statusTag(row.status)" size="small">{{ statusText(row.status) }}</el-tag>
          </template>
        </el-table-column>
        <el-table-column prop="startType" label="启动类型" width="100" />
        <el-table-column label="操作" width="170" align="center">
          <template #default="{ row }">
            <el-button :icon="VideoPlay" link type="success" :disabled="row.status === 'Running'" @click="svcAction(row, 'start')">启动</el-button>
            <el-button :icon="VideoPause" link type="warning" :disabled="!row.canStop" @click="svcAction(row, 'stop')">停止</el-button>
            <el-button :icon="SwitchButton" link type="primary" :disabled="row.status !== 'Running' || !row.canStop" @click="svcAction(row, 'restart')">重启</el-button>
          </template>
        </el-table-column>
      </el-table>

      <el-table v-else v-loading="loading" :data="filteredTasks" size="small" height="100%">
        <el-table-column prop="name" label="任务名" min-width="300" show-overflow-tooltip />
        <el-table-column prop="nextRun" label="下次运行" width="180" />
        <el-table-column label="状态" width="130">
          <template #default="{ row }">
            <el-tag :type="taskStatusTag(row.status)" size="small">{{ row.status }}</el-tag>
          </template>
        </el-table-column>
        <el-table-column label="操作" width="230" align="center">
          <template #default="{ row }">
            <el-button :icon="CaretRight" link type="success" @click="taskAction(row, 'run')">运行</el-button>
            <el-button :icon="CircleClose" link type="warning" @click="taskAction(row, 'end')">结束</el-button>
            <el-button link type="primary" @click="taskAction(row, 'enable')">启用</el-button>
            <el-button link type="info" @click="taskAction(row, 'disable')">禁用</el-button>
            <el-button link type="danger" @click="taskAction(row, 'delete')">删除</el-button>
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
