<script setup lang="ts">
/**
 * 文件时间戳批量修改（#46）。
 *
 * 交互强制两段式：先「预览」拿到每个文件的原值，确认后「写入」。
 * 原因是时间戳改写**不可撤销**（系统不保留历史），而本页刻意不提供撤销功能 ——
 * 取而代之的是「导出撤销清单」：把原值导成 JSON，需要时可再导入回来改回去。
 */
import { computed, ref } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi } from '@/api/host'
import { formatHostError, isDomainAvailable } from '@/api/bridge'
import type { FileTimeResultDto, FileTimeSampleDto } from '@/types/host'
import { Check, Delete, Download, FolderOpened, View } from '@element-plus/icons-vue'

defineOptions({ name: 'files-file-time' })

const { t } = useI18n()

const hostAvailable = computed(() => isDomainAvailable('native'))

/** 待处理路径（文件或目录） */
const paths = ref<string[]>([])
/** 是否递归子目录 */
const recursive = ref(true)
/** 文件名通配 */
const pattern = ref('*')
/** 时间来源：`set` = 指定时间；`offset` = 基于原值偏移 */
const mode = ref<'set' | 'offset'>('set')
/** 指定的时间（datetime-local 字符串按本地时区解释） */
const targetLocal = ref('')
/** 偏移数量 */
const offsetAmount = ref(-1)
/** 偏移单位 */
const offsetUnit = ref<'minute' | 'hour' | 'day'>('day')
/** 要改哪些时间 */
const targets = ref<string[]>(['modified'])
/** 空闲状态：`idle` / `preview` / `applied` */
const stage = ref<'idle' | 'preview' | 'applied'>('idle')
const running = ref(false)
const result = ref<FileTimeResultDto | null>(null)

/** 偏移秒数 */
const offsetSeconds = computed(() => {
  if (mode.value !== 'offset') {
    return null
  }

  const unit = offsetUnit.value === 'minute' ? 60 : offsetUnit.value === 'hour' ? 3600 : 86400
  return Math.round(offsetAmount.value * unit)
})

/** 请求体（预览与写入共用，只有 dryRun 不同） */
function buildRequest(dryRun: boolean): Parameters<typeof hostApi.native.fileTimeApply>[0] {
  const iso = mode.value === 'set' && targetLocal.value ? new Date(targetLocal.value).toISOString() : null
  const targetsList = targets.value
  return {
    paths: paths.value,
    recursive: recursive.value,
    pattern: pattern.value || '*',
    dryRun,
    targets: targetsList,
    // 绝对模式：三个字段填同一个值，由 targets 决定写哪几个
    createdUtc: targetsList.includes('created') ? iso : null,
    modifiedUtc: targetsList.includes('modified') ? iso : null,
    accessedUtc: targetsList.includes('accessed') ? iso : null,
    offsetSeconds: offsetSeconds.value,
  }
}

/** 选择文件（可多选） */
async function pickFiles(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.fileTime.pickFilesTitle'),
      multiselect: true,
      filter: t('pages.fileTime.filterAll'),
    })
    const list = (picked?.paths ?? []).filter((item) => item.length > 0)
    if (list.length > 0) {
      paths.value = [...new Set([...paths.value, ...list])]
      invalidate()
    }
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

/** 选择目录（宿主只支持单选，多次点击累积） */
async function pickFolders(): Promise<void> {
  try {
    const picked = await hostApi.file.pickFolder({ title: t('pages.fileTime.pickFolderTitle') })
    if (!picked?.path) {
      return
    }

    paths.value = [...new Set([...paths.value, picked.path])]
    invalidate()
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

/** 移除一条路径 */
function removePath(path: string): void {
  paths.value = paths.value.filter((item) => item !== path)
  invalidate()
}

/** 清空路径 */
function clearPaths(): void {
  paths.value = []
  invalidate()
}

/** 参数变化后预览作废（避免「看到旧表却按新参数写入」） */
function invalidate(): void {
  stage.value = 'idle'
  result.value = null
}

/** 预览 */
async function preview(): Promise<void> {
  await run(true)
}

/** 写入（必须先在当前参数下预览过） */
async function apply(): Promise<void> {
  if (stage.value !== 'preview') {
    ElMessage.warning(t('pages.fileTime.previewFirst'))
    return
  }

  try {
    await ElMessageBox.confirm(
      t('pages.fileTime.confirmApply', { count: result.value?.total ?? 0 }),
      t('pages.fileTime.confirmTitle'),
      {
        type: 'warning',
        confirmButtonText: t('pages.fileTime.apply'),
        cancelButtonText: t('pages.fileTime.cancel'),
      },
    )
  } catch {
    return
  }

  await run(false)
}

/** 执行请求 */
async function run(dryRun: boolean): Promise<void> {
  if (!hostAvailable.value) {
    ElMessage.warning(t('pages.fileTime.hostUnavailable'))
    return
  }

  if (paths.value.length === 0) {
    ElMessage.warning(t('pages.fileTime.noPath'))
    return
  }

  if (targets.value.length === 0) {
    ElMessage.warning(t('pages.fileTime.noTarget'))
    return
  }

  if (mode.value === 'set' && !targetLocal.value) {
    ElMessage.warning(t('pages.fileTime.noTime'))
    return
  }

  running.value = true
  try {
    const data = await hostApi.native.fileTimeApply(buildRequest(dryRun))
    result.value = data
    stage.value = dryRun ? 'preview' : 'applied'
    if (dryRun) {
      ElMessage.success(t('pages.fileTime.previewDone', { count: data.total }))
    } else {
      ElMessage.success(t('pages.fileTime.applyDone', { count: data.changed }))
    }
  } catch (error) {
    ElMessage.error(t('pages.fileTime.failed', { msg: formatHostError(error) }))
  } finally {
    running.value = false
  }
}

/** 导出撤销清单（原值 JSON；需要时可按清单再改回去） */
async function exportUndo(): Promise<void> {
  const samples = result.value?.samples ?? []
  if (samples.length === 0) {
    return
  }

  const payload = {
    kind: 'yuandl-file-time-undo',
    version: 1,
    exportedAt: new Date().toISOString(),
    items: samples.map((item: FileTimeSampleDto) => ({
      path: item.path,
      createdUtc: item.createdUtc,
      modifiedUtc: item.modifiedUtc,
      accessedUtc: item.accessedUtc,
    })),
  }

  try {
    const picked = await hostApi.file.pickSave({
      title: t('pages.fileTime.exportTitle'),
      fileName: 'file-time-undo.json',
      filter: 'JSON (*.json)|*.json|' + t('pages.fileTime.filterAll'),
    })
    if (!picked?.path) {
      return
    }

    await hostApi.file.writeText(picked.path, `${JSON.stringify(payload, null, 2)}\n`)
    ElMessage.success(t('pages.fileTime.exported', { path: picked.path }))
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

/** 把 ISO 时间格式化为本地可读文本 */
function formatTime(iso: string | null | undefined): string {
  if (!iso) {
    return '—'
  }

  const date = new Date(iso)
  if (Number.isNaN(date.getTime())) {
    return '—'
  }

  const pad = (value: number): string => String(value).padStart(2, '0')
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())} ${pad(date.getHours())}:${pad(date.getMinutes())}:${pad(date.getSeconds())}`
}

/** 计算某个文件的「将写入」时间（与宿主同口径：绝对优先，其次偏移） */
function projected(original: string): string {
  if (mode.value === 'set') {
    return targetLocal.value ? new Date(targetLocal.value).toISOString() : ''
  }

  const base = new Date(original)
  if (Number.isNaN(base.getTime()) || offsetSeconds.value === null) {
    return ''
  }

  return new Date(base.getTime() + offsetSeconds.value * 1000).toISOString()
}

/** 文件大小 */
function formatSize(bytes: number): string {
  if (bytes < 1024) {
    return `${bytes} B`
  }

  if (bytes < 1024 * 1024) {
    return `${(bytes / 1024).toFixed(1)} KB`
  }

  return `${(bytes / 1024 / 1024).toFixed(2)} MB`
}
</script>

<template>
  <div v-loading="running" class="page">
    <el-card shadow="never" class="header-card">
      <div class="toolbar">
        <span class="panel-title">{{ t('pages.fileTime.title') }}</span>
        <span class="subtitle">{{ t('pages.fileTime.subtitle') }}</span>
        <div class="toolbar-actions">
          <el-button size="small" :disabled="running" :icon="View" @click="preview">{{ t('pages.fileTime.preview') }}</el-button>
          <el-button size="small" type="primary" :disabled="running || stage !== 'preview'" :icon="Check" @click="apply">
            {{ t('pages.fileTime.apply') }}
          </el-button>
        </div>
      </div>
    </el-card>

    <div class="scroll">
      <div class="grid">
        <!-- 路径 -->
        <el-card shadow="never" class="panel">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{ t('pages.fileTime.pathCard') }}</span>
              <div class="head-actions">
                <el-button size="small" text :icon="FolderOpened" @click="pickFiles">{{ t('pages.fileTime.pickFiles') }}</el-button>
                <el-button size="small" text :icon="FolderOpened" @click="pickFolders">{{ t('pages.fileTime.pickFolders') }}</el-button>
                <el-button size="small" text :disabled="paths.length === 0" :icon="Delete" @click="clearPaths">
                  {{ t('pages.fileTime.clear') }}
                </el-button>
              </div>
            </div>
          </template>

          <div v-if="paths.length === 0" class="empty-line">{{ t('pages.fileTime.pathEmpty') }}</div>
          <div v-else class="path-list">
            <div v-for="path in paths" :key="path" class="path-item">
              <span class="path-text mono" :title="path">{{ path }}</span>
              <el-button link size="small" :icon="Delete" @click="removePath(path)">{{ t('pages.fileTime.remove') }}</el-button>
            </div>
          </div>

          <div class="row">
            <el-checkbox v-model="recursive" size="small">{{ t('pages.fileTime.recursive') }}</el-checkbox>
            <span class="k">{{ t('pages.fileTime.pattern') }}</span>
            <el-input v-model="pattern" size="small" class="pattern-input" placeholder="*" />
          </div>
        </el-card>

        <!-- 时间设置 -->
        <el-card shadow="never" class="panel">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{ t('pages.fileTime.timeCard') }}</span>
            </div>
          </template>

          <el-radio-group v-model="mode" size="small" class="mode-group" @change="invalidate">
            <el-radio-button value="set">{{ t('pages.fileTime.modeSet') }}</el-radio-button>
            <el-radio-button value="offset">{{ t('pages.fileTime.modeOffset') }}</el-radio-button>
          </el-radio-group>

          <div v-if="mode === 'set'" class="row">
            <span class="k">{{ t('pages.fileTime.targetTime') }}</span>
            <el-date-picker
              v-model="targetLocal"
              type="datetime"
              size="small"
              class="time-picker"
              :placeholder="t('pages.fileTime.targetTimePlaceholder')"
              @change="invalidate"
            />
          </div>

          <div v-else class="row">
            <span class="k">{{ t('pages.fileTime.offset') }}</span>
            <el-input-number
              v-model="offsetAmount"
              size="small"
              :step="1"
              class="offset-input"
              @change="invalidate"
            />
            <el-select v-model="offsetUnit" size="small" class="unit-select" @change="invalidate">
              <el-option :label="t('pages.fileTime.unitMinute')" value="minute" />
              <el-option :label="t('pages.fileTime.unitHour')" value="hour" />
              <el-option :label="t('pages.fileTime.unitDay')" value="day" />
            </el-select>
            <span class="hint-inline">{{ t('pages.fileTime.offsetHint') }}</span>
          </div>

          <div class="row">
            <span class="k">{{ t('pages.fileTime.targetsLabel') }}</span>
            <el-checkbox-group v-model="targets" size="small" @change="invalidate">
              <el-checkbox value="created">{{ t('pages.fileTime.targetCreated') }}</el-checkbox>
              <el-checkbox value="modified">{{ t('pages.fileTime.targetModified') }}</el-checkbox>
              <el-checkbox value="accessed">{{ t('pages.fileTime.targetAccessed') }}</el-checkbox>
            </el-checkbox-group>
          </div>

          <div class="hint">{{ t('pages.fileTime.warnIrreversible') }}</div>
        </el-card>

        <!-- 结果 -->
        <el-card shadow="never" class="panel result-card">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{ t('pages.fileTime.resultCard') }}</span>
              <el-tag v-if="result" size="small" :type="result.dryRun ? 'info' : 'success'" disable-transitions>
                {{ result.dryRun ? t('pages.fileTime.tagPreview') : t('pages.fileTime.tagApplied') }}
              </el-tag>
              <div class="head-actions">
                <el-button size="small" text :disabled="!result || result.samples.length === 0" :icon="Download" @click="exportUndo">
                  {{ t('pages.fileTime.exportUndo') }}
                </el-button>
              </div>
            </div>
          </template>

          <div v-if="!result" class="empty-line">{{ t('pages.fileTime.resultEmpty') }}</div>
          <template v-else>
            <div class="stats">
              <div class="stat">
                <span class="stat-value">{{ result.total }}</span>
                <span class="stat-label">{{ t('pages.fileTime.statTotal') }}</span>
              </div>
              <div class="stat">
                <span class="stat-value">{{ result.changed }}</span>
                <span class="stat-label">{{ result.dryRun ? t('pages.fileTime.statWillChange') : t('pages.fileTime.statChanged') }}</span>
              </div>
              <div class="stat">
                <span class="stat-value" :class="{ danger: result.failed > 0 }">{{ result.failed }}</span>
                <span class="stat-label">{{ t('pages.fileTime.statFailed') }}</span>
              </div>
            </div>

            <el-table :data="result.samples" size="small" stripe max-height="360">
              <el-table-column :label="t('pages.fileTime.colPath')" min-width="220" show-overflow-tooltip>
                <template #default="{ row }">
                  <span class="mono">{{ row.path }}</span>
                </template>
              </el-table-column>
              <el-table-column :label="t('pages.fileTime.colSize')" width="90">
                <template #default="{ row }">{{ formatSize(row.size) }}</template>
              </el-table-column>
              <el-table-column :label="t('pages.fileTime.colModified')" width="170">
                <template #default="{ row }">
                  <span class="mono">{{ formatTime(row.modifiedUtc) }}</span>
                </template>
              </el-table-column>
              <el-table-column :label="t('pages.fileTime.colWillBe')" width="170">
                <template #default="{ row }">
                  <span class="mono accent">
                    {{ targets.includes('modified') ? formatTime(projected(row.modifiedUtc)) : '—' }}
                  </span>
                </template>
              </el-table-column>
            </el-table>

            <div v-if="result.errors.length > 0" class="errors">
              <div class="errors-title">{{ t('pages.fileTime.errorsTitle') }}</div>
              <div v-for="error in result.errors" :key="error" class="error-line mono">{{ error }}</div>
            </div>
          </template>
        </el-card>
      </div>
    </div>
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
  gap: var(--yd-space-2);
}

.scroll {
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: var(--yd-space-3);
  align-items: start;
}

.panel {
  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: var(--yd-space-2);
  }
}

.result-card {
  grid-column: 1 / -1;
}

.card-head {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
}

.card-title {
  font-weight: 600;
}

.head-actions {
  margin-left: auto;
  display: flex;
  gap: var(--yd-space-1);
}

.path-list {
  display: flex;
  flex-direction: column;
  gap: 4px;
  max-height: 180px;
  overflow: auto;
}

.path-item {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
}

.path-text {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.row {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
  flex-wrap: wrap;
}

.k {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
  white-space: nowrap;
}

.pattern-input {
  width: 140px;
}

.mode-group {
  align-self: flex-start;
}

.time-picker {
  width: 220px;
}

.offset-input {
  width: 130px;
}

.unit-select {
  width: 110px;
}

.hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.hint-inline {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
}

.empty-line {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
  padding: var(--yd-space-2) 0;
}

.stats {
  display: flex;
  gap: var(--yd-space-4);
  margin-bottom: var(--yd-space-2);
}

.stat {
  display: flex;
  flex-direction: column;
}

.stat-value {
  font-size: 20px;
  font-weight: 600;
  color: var(--el-text-color-primary);

  &.danger {
    color: var(--el-color-danger);
  }
}

.stat-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.mono {
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--yd-font-xs);
}

.accent {
  color: var(--el-color-primary);
}

.errors {
  display: flex;
  flex-direction: column;
  gap: 2px;
  max-height: 120px;
  overflow: auto;
}

.errors-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-color-danger);
}

.error-line {
  color: var(--el-text-color-secondary);
}

@media (max-width: 1180px) {
  .grid {
    grid-template-columns: minmax(0, 1fr);
  }
}
</style>
