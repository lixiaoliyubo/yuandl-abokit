<!--
  工具：文件 / 文件夹监控（菜单：文件工具）
  路由：/management/file-watcher
  形态：桌面专属（浏览器不可用：FileSystemWatcher 是操作系统级能力）
  前后端链路：hostApi.fileWatcher.start/stop/status → native.FileWatcherStart/Stop/Status
             → Yuandl.Services/FileSystem/FileWatcherService.cs；事件经 file-watcher.events 消息通道回推
-->

<script setup lang="ts">
/**
 * 文件 / 文件夹监控页。
 *
 * 监控指定目录的新增 / 修改 / 删除 / 重命名事件：宿主 FileSystemWatcher 攒批回推，
 * 前端列表实时滚动（上限 1000 条，最新在上）。支持子目录开关、类型过滤、通配符、暂停与清空。
 */

import { hostApi } from '@/api/host'
import { formatHostError, onHostEvent } from '@/api/bridge'
import { FolderOpened, VideoPause, VideoPlay } from '@element-plus/icons-vue'
import type { FileWatcherEventDto, FileWatcherEventsPayload } from '@/types/host'

defineOptions({ name: 'management-file-watcher' })

const { t } = useI18n()

/** 监控目录 */
const dir = ref('')
/** 包含子目录 */
const includeSubdirs = ref(true)
/** 类型开关 */
const watchFlags = ref({ created: true, changed: true, deleted: true, renamed: true })
/** 文件名过滤 */
const pattern = ref('')
/** 攒批间隔 */
const batchMs = ref(800)

/** 是否在监控 */
const running = ref(false)
/** 已暂停（暂停 = 前端不再把新事件加进列表，后台仍在收） */
const paused = ref(false)

/** 事件列表（最新在上，上限 1000） */
const events = ref<(FileWatcherEventDto & { seq: number })[]>([])
/** 事件序号 */
let seq = 0
/** 列表上限 */
const MAX_EVENTS = 1000
/** 溢出摘要（最近一批被折叠掉的条数） */
const lastOverflow = ref(0)

/** 类型统计 */
const counts = computed(() => {
  const c = { created: 0, changed: 0, deleted: 0, renamed: 0, error: 0 }
  for (const e of events.value) {
    if (e.type in c) c[e.type as keyof typeof c]++
  }
  return c
})

/** 类型过滤（空 = 全部显示） */
const typeFilter = ref<string[]>([])

/** 过滤后的列表 */
const visibleEvents = computed(() =>
  typeFilter.value.length === 0
    ? events.value
    : events.value.filter((e) => typeFilter.value.includes(e.type)),
)

/** 事件类型标签色 */
const TYPE_TAG: Record<string, 'success' | 'primary' | 'danger' | 'warning'> = {
  created: 'success',
  changed: 'primary',
  deleted: 'danger',
  renamed: 'warning',
  error: 'danger',
}

/**
 * 启动监控。
 */
async function start(): Promise<void> {
  if (!dir.value.trim()) {
    ElMessage.warning(t('pages.fileWatcher.dirRequired'))
    return
  }
  try {
    await hostApi.fileWatcher.start({
      path: dir.value.trim(),
      includeSubdirs: includeSubdirs.value,
      watchCreated: watchFlags.value.created,
      watchChanged: watchFlags.value.changed,
      watchDeleted: watchFlags.value.deleted,
      watchRenamed: watchFlags.value.renamed,
      pattern: pattern.value.trim(),
      batchMs: batchMs.value,
    })
    running.value = true
    paused.value = false
    ElMessage.success(t('pages.fileWatcher.started'))
  } catch (cause) {
    ElMessage.error(formatHostError(cause))
  }
}

/**
 * 停止监控（页面卸载也走这里）。
 */
async function stop(): Promise<void> {
  try {
    await hostApi.fileWatcher.stop()
  } catch (cause) {
    // 页面卸载场景下失败只能静默（消息框无人看）
    if (!paused.value) ElMessage.error(formatHostError(cause))
  } finally {
    running.value = false
    paused.value = false
  }
}

/**
 * 选目录。
 */
async function pickDir(): Promise<void> {
  try {
    const res = await hostApi.file.pickFolder()
    if (res.path) dir.value = res.path
  } catch (cause) {
    ElMessage.error(formatHostError(cause))
  }
}

/**
 * 清空列表（监控继续）。
 */
function clearList(): void {
  events.value = []
  lastOverflow.value = 0
}

// 订阅宿主攒批推送
onHostEvent<FileWatcherEventsPayload>('file-watcher.events', (payload) => {
  if (!payload || paused.value) return
  lastOverflow.value = payload.overflow ?? 0
  const incoming = payload.events ?? []
  if (incoming.length === 0) return
  // 最新在上：倒序拼接；超出上限从尾部截断（保留最新）
  const fresh = incoming.map((e) => ({ ...e, seq: ++seq })).reverse()
  events.value = [...fresh, ...events.value].slice(0, MAX_EVENTS)
})

/**
 * 切换类型过滤（点统计标签 = 只看该类型再点取消；全不勾 = 显示全部）。
 * @param type 事件类型
 */
function toggleType(type: string): void {
  const list = typeFilter.value
  const index = list.indexOf(type)
  if (index >= 0) {
    list.splice(index, 1)
  } else {
    // 单选语义：点一个新类型就替换（与"全部"状态形成两态循环）
    typeFilter.value = [type]
  }
}

// 挂载时对账：若宿主已有活动会话（上次页面没关干净），停掉旧的
onMounted(async () => {
  try {
    const res = await hostApi.fileWatcher.status()
    if (res.running) await hostApi.fileWatcher.stop()
  } catch {
    // 对账失败不影响使用
  }
})

// 页面卸载必须停：否则 watch 句柄与推送持续存在
onUnmounted(() => {
  void hostApi.fileWatcher.stop()
})

/** 格式化字节（删除事件 size=0 显示 —） */
function fmtSize(size: number): string {
  return size > 0 ? `${(size / 1024).toFixed(1)} KB` : '—'
}

/** 格式化时间（只显示时分秒） */
function fmtTime(iso: string): string {
  const d = new Date(iso)
  return isNaN(d.getTime()) ? iso : d.toLocaleTimeString('sv-SE')
}
</script>

<template>
  <div class="page">
    <el-card shadow="never" class="panel">
      <template #header>
        <div class="bar">
          <span class="panel-title">{{ t('pages.fileWatcher.title') }}</span>
          <div class="bar-right">
            <el-button
              v-if="!running"
              type="primary"
              :disabled="!dir.trim()"
              @click="start"
            >
              {{ t('pages.fileWatcher.start') }}
            </el-button>
            <template v-else>
              <el-button
                :icon="paused ? VideoPlay : VideoPause"
                @click="paused = !paused"
              >
                {{ paused ? t('pages.fileWatcher.resume') : t('pages.fileWatcher.pause') }}
              </el-button>
              <el-button type="danger" plain @click="stop">
                {{ t('pages.fileWatcher.stop') }}
              </el-button>
            </template>
          </div>
        </div>
      </template>

      <div class="controls">
        <div class="dir-row">
          <el-input
            v-model="dir"
            :placeholder="t('pages.fileWatcher.dirPlaceholder')"
            clearable
            class="dir-input"
            :disabled="running"
          />
          <el-button :icon="FolderOpened" :disabled="running" @click="pickDir">
            {{ t('pages.fileWatcher.pick') }}
          </el-button>
        </div>
        <div class="option-row">
          <el-checkbox v-model="includeSubdirs" :disabled="running">
            {{ t('pages.fileWatcher.includeSubdirs') }}
          </el-checkbox>
          <el-checkbox v-model="watchFlags.created" :disabled="running">
            {{ t('pages.fileWatcher.typeCreated') }}
          </el-checkbox>
          <el-checkbox v-model="watchFlags.changed" :disabled="running">
            {{ t('pages.fileWatcher.typeChanged') }}
          </el-checkbox>
          <el-checkbox v-model="watchFlags.deleted" :disabled="running">
            {{ t('pages.fileWatcher.typeDeleted') }}
          </el-checkbox>
          <el-checkbox v-model="watchFlags.renamed" :disabled="running">
            {{ t('pages.fileWatcher.typeRenamed') }}
          </el-checkbox>
        </div>
        <div class="option-row">
          <el-input
            v-model="pattern"
            :placeholder="t('pages.fileWatcher.patternPlaceholder')"
            clearable
            class="pattern-input"
            :disabled="running"
          />
          <span class="batch-label">{{ t('pages.fileWatcher.batchLabel') }}</span>
          <el-input-number
            v-model="batchMs"
            :min="100"
            :max="5000"
            :step="100"
            :disabled="running"
            class="batch-input"
          />
          <span class="state-tag">
            <el-tag v-if="running && !paused" type="success" size="small" effect="light">
              {{ t('pages.fileWatcher.watching') }}
            </el-tag>
            <el-tag v-else-if="running && paused" type="warning" size="small" effect="light">
              {{ t('pages.fileWatcher.pausedTag') }}
            </el-tag>
          </span>
        </div>
      </div>
    </el-card>

    <el-card shadow="never" class="panel list-panel">
      <template #header>
        <div class="bar">
          <div class="counts">
            <el-check-tag
              v-for="(count, type) in counts"
              :key="type"
              :checked="typeFilter.length === 0 || typeFilter.includes(type)"
              :class="`count-tag count-${type}`"
              @change="toggleType(type)"
            >
              {{ t(`pages.fileWatcher.type_${type}`) }} {{ count }}
            </el-check-tag>
          </div>
          <el-button size="small" text :disabled="events.length === 0" @click="clearList">
            {{ t('pages.fileWatcher.clear') }}
          </el-button>
        </div>
      </template>

      <el-alert
        v-if="lastOverflow > 0"
        type="warning"
        :title="t('pages.fileWatcher.overflow', { n: lastOverflow })"
        :closable="false"
        show-icon
        class="overflow"
      />

      <el-table
        :data="visibleEvents"
        class="yd-zebra"
        height="100%"
        empty-text=""
      >
        <el-table-column :label="t('pages.fileWatcher.colTime')" width="90" column-key="time">
          <template #default="{ row }">
            <span class="mono">{{ fmtTime(row.time) }}</span>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.fileWatcher.colType')" width="90">
          <template #default="{ row }">
            <el-tag size="small" effect="light" :type="TYPE_TAG[row.type] ?? 'info'">
              {{ t(`pages.fileWatcher.type_${row.type}`) }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.fileWatcher.colName')" min-width="220">
          <template #default="{ row }">
            {{ row.name }}
            <span v-if="row.oldName" class="old-name">← {{ row.oldName }}</span>
            <el-tag v-if="row.isDirectory" size="small" effect="plain" class="dir-tag">
              {{ t('pages.fileWatcher.dirTag') }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.fileWatcher.colPath')" min-width="320" show-overflow-tooltip>
          <template #default="{ row }">
            <span class="mono">{{ row.path }}</span>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.fileWatcher.colSize')" width="100" align="right">
          <template #default="{ row }">
            <span class="mono">{{ row.isDirectory ? '—' : fmtSize(row.size) }}</span>
          </template>
        </el-table-column>
        <template #empty>
          <div class="empty">{{ t('pages.fileWatcher.emptyHint') }}</div>
        </template>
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
  gap: 12px;
}

.panel {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 12px 16px;
  }
}

.list-panel {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    padding: 0 8px 8px;
    display: flex;
    flex-direction: column;
  }
}

.bar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
}

.panel-title {
  font-weight: 600;
}

.bar-right {
  display: flex;
  align-items: center;
  gap: 8px;
}

.controls {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.dir-row {
  display: flex;
  gap: 8px;
}

.dir-input {
  flex: 1;
}

.option-row {
  display: flex;
  align-items: center;
  gap: 16px;
  flex-wrap: wrap;
}

.pattern-input {
  width: 220px;
}

.batch-label {
  font-size: var(--ydl-font-sm);
  color: var(--el-text-color-secondary);
}

.batch-input {
  width: 130px;
}

.state-tag {
  margin-left: auto;
}

.counts {
  display: flex;
  align-items: center;
  gap: 4px;
  flex-wrap: wrap;
}

.count-tag {
  font-size: var(--ydl-font-sm);
}

.overflow {
  margin: 8px 8px 0;
}

.mono {
  font-family: var(--el-font-family, monospace);
  font-size: var(--ydl-font-sm);
}

.old-name {
  color: var(--el-text-color-secondary);
  text-decoration: line-through;
}

.dir-tag {
  margin-left: 6px;
}

.empty {
  color: var(--el-text-color-secondary);
}
</style>
