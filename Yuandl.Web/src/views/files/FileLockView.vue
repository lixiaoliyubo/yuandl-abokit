<script setup lang="ts">
/**
 * 文件占用解锁（#38）。
 *
 * 查占用走 Restart Manager（native.FileLockFind，rstrtmgr.dll P/Invoke）——
 * 系统级正解，比句柄枚举可靠。结束进程是**破坏性操作**：逐个确认、批量走确认框，
 * 结束后宿主自动重查并回报 remainingLockers。
 */
import { ref } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi, isDomainAvailable } from '@/api/host'
import type { FileLockProcessDto } from '@/types/host'
import { FolderOpened, Search } from '@element-plus/icons-vue'

defineOptions({ name: 'files-file-lock' })

const { t } = useI18n()

const nativeAvailable = ref(isDomainAvailable('native'))

const filePath = ref('')
const querying = ref(false)
const lockers = ref<FileLockProcessDto[]>([])
const queried = ref(false)
const selectedPids = ref<number[]>([])
const killing = ref(false)

const TYPE_KEYS: Record<string, string> = {
  console: 'typeConsole',
  windows: 'typeWindows',
  service: 'typeService',
  explorer: 'typeExplorer',
}

/** 占用者进程类型 → 界面文案（控制台 / 窗口程序 / 服务 / 资源管理器，未收录归「其他」）。 */
function typeLabel(type: string): string {
  const key = TYPE_KEYS[type]
  return key ? t(`pages.fileLock.${key}`) : t('pages.fileLock.typeOther')
}

/** 选一个文件并立即查询它的占用进程（省掉用户再点一次查询）。 */
async function pickFile(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen()
    const path = picked?.paths?.[0]
    if (path) {
      filePath.value = path
      await query()
    }
  } catch (error) {
    ElMessage.error(error instanceof Error ? error.message : String(error))
  }
}

/** 查询当前路径被哪些进程占用；每次查询先清空上一次的勾选，避免误杀。 */
async function query(): Promise<void> {
  const path = filePath.value.trim()
  if (!path) {
    return
  }

  querying.value = true
  selectedPids.value = []
  try {
    const result = await hostApi.native.fileLockFind(path)
    lockers.value = result.lockers
    queried.value = true
  } catch (error) {
    ElMessage.error(error instanceof Error ? error.message : String(error))
  } finally {
    querying.value = false
  }
}

/** 结束占用进程：先弹确认（带进程数），部分失败时把失败项逐条提示出来。 */
async function kill(pids: number[]): Promise<void> {
  if (pids.length === 0) {
    return
  }

  try {
    await ElMessageBox.confirm(
      t('pages.fileLock.killConfirm', { count: pids.length }),
      t('pages.fileLock.killTitle'),
      { type: 'warning' },
    )
  } catch {
    return
  }

  killing.value = true
  try {
    const result = await hostApi.native.fileLockKill(filePath.value.trim(), pids)
    if (result.errors.length > 0) {
      ElMessage.warning(result.errors.join('; '))
    }

    if (result.remainingLockers === 0) {
      ElMessage.success(t('pages.fileLock.unlocked'))
    } else {
      ElMessage.info(t('pages.fileLock.stillLocked', { count: result.remainingLockers }))
    }

    await query()
  } catch (error) {
    ElMessage.error(error instanceof Error ? error.message : String(error))
  } finally {
    killing.value = false
  }
}
</script>

<template>
  <div v-loading="killing" class="page">
    <el-card shadow="never" class="panel">
      <template #header>
        <span class="panel-title">{{ t('pages.fileLock.title') }}</span>
      </template>

      <div class="query-row">
        <el-button size="small" :icon="FolderOpened" @click="pickFile">{{ t('pages.fileLock.pickFile') }}</el-button>
        <el-input
          v-model="filePath"
          size="small"
          clearable
          class="path-input"
          :placeholder="t('pages.fileLock.inputPlaceholder')"
          @keyup.enter="query"
        />
        <el-button
          type="primary"
          size="small"
          :loading="querying"
          :disabled="!nativeAvailable || !filePath.trim()"
          :icon="Search"
          @click="query"
        >
          {{ querying ? t('pages.fileLock.querying') : t('pages.fileLock.query') }}
        </el-button>
      </div>

      <div v-if="!queried" class="empty-line">{{ t('pages.fileLock.empty') }}</div>
      <template v-else>
        <div v-if="lockers.length === 0" class="no-locker">{{ t('pages.fileLock.noLocker') }}</div>
        <template v-else>
          <div class="table-head">
            <span class="selected-label">{{ t('pages.fileLock.selectedLabel', { count: selectedPids.length }) }}</span>
            <el-button
              type="danger"
              size="small"
              :disabled="selectedPids.length === 0 || killing"
              :icon="FolderOpened"
              @click="kill(selectedPids)"
            >
              {{ t('pages.fileLock.killSelected') }}
            </el-button>
          </div>
          <el-table
            :data="lockers"
            size="small"
            stripe
            @selection-change="(rows: FileLockProcessDto[]) => (selectedPids = rows.map((r) => r.pid))"
          >
            <el-table-column type="selection" width="42" />
            <el-table-column :label="t('pages.fileLock.colPid')" width="90">
              <template #default="{ row }"><span class="mono">{{ row.pid }}</span></template>
            </el-table-column>
            <el-table-column :label="t('pages.fileLock.colName')" min-width="260" show-overflow-tooltip>
              <template #default="{ row }">{{ row.name }}</template>
            </el-table-column>
            <el-table-column :label="t('pages.fileLock.colType')" width="120">
              <template #default="{ row }">{{ typeLabel(row.type) }}</template>
            </el-table-column>
            <el-table-column :label="t('pages.fileLock.colRestartable')" width="110">
              <template #default="{ row }">
                <el-tag :type="row.restartable ? 'success' : 'info'" size="small" disable-transitions>
                  {{ row.restartable ? t('pages.fileLock.yes') : t('pages.fileLock.no') }}
                </el-tag>
              </template>
            </el-table-column>
            <el-table-column width="100">
              <template #default="{ row }">
                <el-button size="small" link type="danger" @click="kill([row.pid])">
                  {{ t('pages.fileLock.killOne') }}
                </el-button>
              </template>
            </el-table-column>
          </el-table>
        </template>
      </template>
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

.query-row {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
  margin-bottom: var(--yd-space-4);
}

.path-input {
  flex: 1;
  min-width: 0;
}

.empty-line {
  margin: auto;
  color: var(--el-text-color-secondary);
  padding: var(--yd-space-6) 0;
}

.no-locker {
  color: var(--el-color-success);
  padding: var(--yd-space-4) 0;
}

.table-head {
  display: flex;
  align-items: center;
  justify-content: flex-end;
  gap: var(--yd-space-3);
  margin-bottom: var(--yd-space-2);
}

.selected-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.mono {
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--yd-font-xs);
}
</style>
