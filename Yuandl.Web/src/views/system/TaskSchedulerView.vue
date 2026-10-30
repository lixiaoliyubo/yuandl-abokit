<script setup lang="ts">
/**
 * 计划任务管理（#37）—— 独立页面。
 *
 * 宿主能力已有（NativeBridge.Services.cs）：枚举走 Task Scheduler COM
 * （Schedule.Service，结构化数据，不解析 schtasks CSV），动作走 schtasks.exe
 * 子进程（run/end/enable/disable/delete，注意 SysWOW64 重定向已在宿主处理）。
 * 本页只做列表 + 过滤 + 动作下发；权限不足时把宿主错误原样透出并提示提权。
 */
import { computed, onMounted, ref } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { winServices } from '@/api/host'
import type { WinTaskItem } from '@/types/host'
import { Refresh } from '@element-plus/icons-vue'

defineOptions({ name: 'management-task-scheduler' })

const { t } = useI18n()

const loading = ref(false)
const tasks = ref<WinTaskItem[]>([])
const filterText = ref('')

const filtered = computed(() => {
  const keyword = filterText.value.trim().toLowerCase()
  if (!keyword) {
    return tasks.value
  }

  return tasks.value.filter(
    (task) => task.name.toLowerCase().includes(keyword) || task.location.toLowerCase().includes(keyword),
  )
})

/** 任务全路径（location + name，Task Scheduler 的 /tn 参数要完整路径） */
function taskFullPath(task: WinTaskItem): string {
  const folder = task.location.replace(/\\+$/, '')
  return `${folder}\\${task.name}`
}

const STATUS_KEYS: Record<string, string> = {
  Ready: 'statusReady',
  Running: 'statusRunning',
  Disabled: 'statusDisabled',
  Queued: 'statusQueued',
}

const TRIGGER_KEYS: Record<string, string> = {
  Daily: 'triggerDaily',
  Weekly: 'triggerWeekly',
  Monthly: 'triggerMonthly',
  Once: 'triggerOnce',
  Logon: 'triggerLogon',
  Boot: 'triggerBoot',
  Idle: 'triggerIdle',
  Time: 'triggerTime',
  Event: 'triggerEvent',
}

/** 计划任务状态码 → 界面文案；未知状态兜底成「未知」而不是显示原始英文枚举。 */
function statusLabel(status: string): string {
  const key = STATUS_KEYS[status]
  return key ? t(`pages.taskScheduler.${key}`) : t('pages.taskScheduler.statusUnknown')
}

/** 状态码 → 标签配色（运行中绿、已禁用灰、排队中黄，其余按可用处理）。 */
function statusTagType(status: string): 'success' | 'warning' | 'info' | 'danger' {
  switch (status) {
    case 'Running':
      return 'success'
    case 'Disabled':
      return 'info'
    case 'Queued':
      return 'warning'
    default:
      return 'success'
  }
}

/** 触发器类型列表 → 可读文案：逗号分隔逐个翻译，未收录的原样保留，多条用斜杠连接。 */
function triggerLabels(triggers: string): string {
  if (!triggers) {
    return '—'
  }

  return triggers
    .split(',')
    .map((raw) => {
      const key = TRIGGER_KEYS[raw.trim()]
      return key ? t(`pages.taskScheduler.${key}`) : raw.trim()
    })
    .join(' / ')
}

/** 重新拉取本机全部计划任务。 */
async function refresh(): Promise<void> {
  loading.value = true
  try {
    tasks.value = (await winServices.taskList()).tasks
  } catch (error) {
    ElMessage.error(t('pages.taskScheduler.loadFailed', { msg: error instanceof Error ? error.message : String(error) }))
  } finally {
    loading.value = false
  }
}

type TaskAction = 'run' | 'end' | 'enable' | 'disable' | 'delete'

/**
 * 执行单个任务的操作（运行 / 结束 / 启用 / 禁用 / 删除）。
 * 删除属不可逆操作，先弹确认框；确认后统一走 `taskAction`，成功再刷新列表。
 */
async function runAction(task: WinTaskItem, action: TaskAction): Promise<void> {
  if (action === 'delete') {
    try {
      await ElMessageBox.confirm(
        t('pages.taskScheduler.deleteConfirm', { name: task.name }),
        t('pages.taskScheduler.deleteTitle'),
        { type: 'warning', confirmButtonText: t('pages.taskScheduler.delete'), cancelButtonText: t('pages.taskScheduler.refresh') },
      )
    } catch {
      return
    }
  }

  try {
    await winServices.taskAction(taskFullPath(task), action)
    ElMessage.success(t('pages.taskScheduler.actionDone'))
    await refresh()
  } catch (error) {
    ElMessage.error(t('pages.taskScheduler.actionFailed', { msg: error instanceof Error ? error.message : String(error) }))
  }
}

onMounted(() => {
  void refresh()
})
</script>

<template>
  <div v-loading="loading" class="page">
    <el-card shadow="never" class="panel">
      <template #header>
        <div class="toolbar">
          <span class="panel-title">{{ t('pages.taskScheduler.title') }}</span>
          <el-button type="primary" size="small" :loading="loading" :icon="Refresh" @click="refresh">
            {{ loading ? t('pages.taskScheduler.refreshing') : t('pages.taskScheduler.refresh') }}
          </el-button>
          <el-input
            v-model="filterText"
            size="small"
            clearable
            class="filter-input"
            :placeholder="t('pages.taskScheduler.filterPlaceholder')"
          />
          <span class="stat">{{ t('pages.taskScheduler.totalLabel') }}: {{ tasks.length }}</span>
        </div>
      </template>

      <div class="admin-hint">{{ t('pages.taskScheduler.adminHint') }}</div>

      <div v-if="tasks.length === 0 && !loading" class="empty-line">{{ t('pages.taskScheduler.empty') }}</div>
      <el-table v-else :data="filtered" size="small" stripe max-height="560">
        <el-table-column :label="t('pages.taskScheduler.colName')" min-width="220" show-overflow-tooltip>
          <template #default="{ row }">
            <span class="task-name" :title="row.description">{{ row.name }}</span>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.taskScheduler.colFolder')" min-width="150" show-overflow-tooltip>
          <template #default="{ row }">
            <span class="mono">{{ row.location }}</span>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.taskScheduler.colNextRun')" width="160">
          <template #default="{ row }">{{ row.nextRun || '—' }}</template>
        </el-table-column>
        <el-table-column :label="t('pages.taskScheduler.colTriggers')" min-width="130">
          <template #default="{ row }">{{ triggerLabels(row.triggers) }}</template>
        </el-table-column>
        <el-table-column :label="t('pages.taskScheduler.colStatus')" width="100">
          <template #default="{ row }">
            <el-tag :type="statusTagType(row.status)" size="small" disable-transitions>
              {{ statusLabel(row.status) }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.taskScheduler.colActions')" width="100" fixed="right">
          <template #default="{ row }">
            <el-dropdown
              trigger="click"
              @command="(command: string) => runAction(row, command as TaskAction)"
            >
              <el-button size="small" link type="primary">
                {{ t('pages.taskScheduler.actionsLabel') }} ▾
              </el-button>
              <template #dropdown>
                <el-dropdown-menu>
                  <el-dropdown-item command="run">{{ t('pages.taskScheduler.runNow') }}</el-dropdown-item>
                  <el-dropdown-item command="end">{{ t('pages.taskScheduler.endNow') }}</el-dropdown-item>
                  <el-dropdown-item command="enable">{{ t('pages.taskScheduler.enable') }}</el-dropdown-item>
                  <el-dropdown-item command="disable">{{ t('pages.taskScheduler.disable') }}</el-dropdown-item>
                  <el-dropdown-item command="delete" divided class="danger-item">
                    {{ t('pages.taskScheduler.delete') }}
                  </el-dropdown-item>
                </el-dropdown-menu>
              </template>
            </el-dropdown>
          </template>
        </el-table-column>
      </el-table>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.page {
  height: 100%;
  min-height: 0;
  display: flex;
  flex-direction: column;
}

.panel {
  display: flex;
  flex-direction: column;
  min-height: 0;
  flex: 1;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    min-height: 0;
    flex: 1;
    overflow: auto;
  }
}

.panel-title {
  font-weight: 600;
}

.toolbar {
  display: flex;
  align-items: center;
  gap: var(--yd-space-3);
  flex-wrap: wrap;
}

.filter-input {
  margin-left: auto;
  width: 240px;
}

.stat {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-sm);
}

.admin-hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
  margin-bottom: var(--yd-space-2);
}

.task-name {
  font-weight: 500;
}

.mono {
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.empty-line {
  margin: auto;
  color: var(--el-text-color-secondary);
  padding: var(--yd-space-6) 0;
}

:deep(.danger-item) {
  color: var(--el-color-danger);
}
</style>
