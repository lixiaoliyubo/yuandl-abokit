<script setup lang="ts">
/**
 * 日志时间线对齐（#55）。
 *
 * 三份日志（前端 / 后端 / 网关）各有各的时间戳格式与时钟。这里把它们统一成 UTC 排序，
 * 画成「按文件分道」的时间轴，并算出每份文件相对最早文件的偏移 ——
 * 偏移恰好是整小时，基本就是时区没统一，而不是机器时钟真的差了那么多。
 */
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi } from '@/api/host'
import { formatHostError, isDomainAvailable } from '@/api/bridge'
import type { LogEntryDto, LogSourceDto, LogTimelineResultDto } from '@/types/host'
import { FolderOpened } from '@element-plus/icons-vue'

defineOptions({ name: 'files-log-timeline' })

const { t } = useI18n()

const hostAvailable = computed(() => isDomainAvailable('native'))

const sources = ref<LogSourceDto[]>([])
const maxEntries = ref(3000)
const showAdvanced = ref(false)
const timePattern = ref('')
const timeFormat = ref('')
const tracePattern = ref('')

const loading = ref(false)
const data = ref<LogTimelineResultDto | null>(null)

const levelFilter = ref('')
const traceFilter = ref('')
const selectedKey = ref('')

/** 每条日志的配色（按序号循环） */
const LANE_COLORS = [
  'var(--el-color-primary)',
  'var(--el-color-success)',
  'var(--el-color-warning)',
  'var(--el-color-danger)',
  'var(--el-color-info)',
]

/** 时间轴跨度（毫秒） */
const span = computed(() => {
  const first = data.value?.firstTimeUtc
  const last = data.value?.lastTimeUtc
  if (!first || !last) {
    return 0
  }

  return Math.max(1, new Date(last).getTime() - new Date(first).getTime())
})

/** 时间轴刻度（5 格） */
const ticks = computed(() => {
  const first = data.value?.firstTimeUtc
  if (!first) {
    return []
  }

  const base = new Date(first).getTime()
  return Array.from({ length: 5 }, (_, index) => ({
    percent: index * 25,
    label: formatClock(base + (span.value * index) / 4),
  }))
})

/** 按文件分道 */
const lanes = computed(() => {
  const files = data.value?.files ?? []
  const entries = data.value?.entries ?? []
  const base = data.value?.firstTimeUtc ? new Date(data.value.firstTimeUtc).getTime() : 0

  return files.map((file) => {
    const dots = entries
      .filter((entry) => entry.fileIndex === file.index)
      .slice(0, 400)
      .map((entry) => ({
        entry,
        left: ((entry.epochMs - base) / span.value) * 100,
        color: LANE_COLORS[file.index % LANE_COLORS.length],
      }))

    return {
      file,
      dots,
      color: LANE_COLORS[file.index % LANE_COLORS.length],
    }
  })
})

/** 合并列表（带级别 / traceId 过滤） */
const rows = computed(() => {
  const entries = data.value?.entries ?? []
  return entries.filter((entry) => {
    if (levelFilter.value && entry.level !== levelFilter.value) {
      return false
    }

    if (traceFilter.value && entry.traceId !== traceFilter.value) {
      return false
    }

    return true
  })
})

/** 出现过的日志级别（做过滤下拉） */
const levels = computed(() => {
  const set = new Set<string>()
  for (const entry of data.value?.entries ?? []) {
    if (entry.level) {
      set.add(entry.level)
    }
  }

  return Array.from(set)
})

/** 选择日志文件（可多选） */
async function addFiles(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.logTimeline.pickTitle'),
      multiselect: true,
      filter: t('pages.logTimeline.filterLog'),
    })

    const list = (picked?.paths ?? []).filter((item) => item.length > 0)
    if (list.length === 0) {
      return
    }

    for (const path of list) {
      if (sources.value.some((item) => item.path === path)) {
        continue
      }

      const name = path.split(/[\\/]/).pop() ?? path
      sources.value.push({ path, label: name })
    }

    await run()
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

/** 移除一份来源 */
function removeSource(path: string): void {
  sources.value = sources.value.filter((item) => item.path !== path)
  if (sources.value.length === 0) {
    data.value = null
  }
}

/** 修改显示名 */
function renameSource(item: LogSourceDto, value: string): void {
  item.label = value
}

/** 开始分析 */
async function run(): Promise<void> {
  if (!hostAvailable.value) {
    ElMessage.warning(t('pages.logTimeline.hostUnavailable'))
    return
  }

  if (sources.value.length === 0) {
    ElMessage.warning(t('pages.logTimeline.filesRequired'))
    return
  }

  loading.value = true
  data.value = null
  selectedKey.value = ''
  try {
    data.value = await hostApi.native.logTimelineAnalyze({
      files: sources.value.map((item) => ({ path: item.path, label: item.label })),
      timePattern: timePattern.value.trim(),
      timeFormat: timeFormat.value.trim(),
      tracePattern: tracePattern.value.trim(),
      maxEntries: maxEntries.value,
      maxLinesPerFile: 0,
    })
  } catch (error) {
    ElMessage.error(t('pages.logTimeline.failed', { msg: formatHostError(error) }))
  } finally {
    loading.value = false
  }
}

/** 点击时间轴圆点 → 选中并在列表里过滤 traceId */
function pickEntry(entry: LogEntryDto): void {
  selectedKey.value = entryKey(entry)
  if (entry.traceId) {
    traceFilter.value = entry.traceId
  }
}

/** 条目唯一键 */
function entryKey(entry: LogEntryDto): string {
  return `${entry.fileIndex}-${entry.line}`
}

/** 选中行的样式类（点时间轴圆点后高亮） */
function rowClassName({ row }: { row: LogEntryDto }): string {
  return selectedKey.value === entryKey(row) ? 'is-selected' : ''
}

/** 时间格式化（带毫秒） */
function formatClock(epochMs: number): string {
  const date = new Date(epochMs)
  if (Number.isNaN(date.getTime())) {
    return '—'
  }

  const pad = (value: number, width = 2): string => String(value).padStart(width, '0')
  return `${pad(date.getHours())}:${pad(date.getMinutes())}:${pad(date.getSeconds())}.${pad(date.getMilliseconds(), 3)}`
}

/** 日期时间格式化（入参是 ISO 串） */
function formatFull(iso: string | null | undefined): string {
  if (!iso) {
    return '—'
  }

  const date = new Date(iso)
  if (Number.isNaN(date.getTime())) {
    return '—'
  }

  const pad = (value: number, width = 2): string => String(value).padStart(width, '0')
  return `${pad(date.getMonth() + 1)}-${pad(date.getDate())} ${pad(date.getHours())}:${pad(date.getMinutes())}:${pad(date.getSeconds())}`
}

/** 偏移的人类可读形式 */
function formatOffset(offsetMs: number): string {
  if (!offsetMs) {
    return t('pages.logTimeline.offsetBase')
  }

  const sign = offsetMs > 0 ? '+' : '-'
  const total = Math.abs(offsetMs)
  const seconds = Math.round(total / 1000)
  if (seconds < 60) {
    return `${sign}${seconds}s`
  }

  const minutes = Math.floor(seconds / 60)
  if (minutes < 60) {
    return `${sign}${minutes}m${seconds % 60}s`
  }

  const hours = Math.floor(minutes / 60)
  return `${sign}${hours}h${minutes % 60}m`
}

/** 级别标签色 */
function levelType(level: string): 'danger' | 'warning' | 'info' | 'success' {
  if (level === 'ERROR' || level === 'FATAL' || level === 'CRIT') {
    return 'danger'
  }

  if (level === 'WARN') {
    return 'warning'
  }

  return level === 'INFO' ? 'success' : 'info'
}

/** 复制某条日志 */
async function copyEntry(entry: LogEntryDto): Promise<void> {
  const text = `${entry.timeUtc} [${entry.file}] ${entry.level} ${entry.traceId} ${entry.message}`.trim()
  try {
    await hostApi.native.copyText(text)
    ElMessage.success(t('pages.logTimeline.copied'))
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

/** 清空 traceId 过滤 */
function clearTrace(): void {
  traceFilter.value = ''
  selectedKey.value = ''
}
</script>

<template>
  <div class="page">
    <el-card shadow="never" class="header-card">
      <div class="toolbar">
        <span class="panel-title">{{ t('pages.logTimeline.title') }}</span>
        <span class="subtitle">{{ t('pages.logTimeline.subtitle') }}</span>
        <div class="toolbar-actions">
          <el-select v-model="maxEntries" size="small" class="top-select">
            <el-option :label="t('pages.logTimeline.entry1000')" :value="1000" />
            <el-option :label="t('pages.logTimeline.entry3000')" :value="3000" />
            <el-option :label="t('pages.logTimeline.entry10000')" :value="10000" />
          </el-select>
          <el-button size="small" :icon="FolderOpened" @click="addFiles">{{ t('pages.logTimeline.addFiles') }}</el-button>
          <el-button size="small" type="primary" :loading="loading" @click="run">
            {{ t('pages.logTimeline.analyze') }}
          </el-button>
        </div>
      </div>

      <div class="sources">
        <div v-if="sources.length === 0" class="source-empty">{{ t('pages.logTimeline.noFiles') }}</div>
        <div v-for="item in sources" :key="item.path" class="source-chip">
          <span class="chip-dot" :style="{ background: LANE_COLORS[sources.indexOf(item) % LANE_COLORS.length] }" />
          <el-input
            :model-value="item.label"
            size="small"
            class="chip-input"
            @update:model-value="(value: string) => renameSource(item, value)"
          />
          <button type="button" class="chip-remove" @click="removeSource(item.path)">×</button>
        </div>
        <el-button link size="small" @click="showAdvanced = !showAdvanced">
          {{ showAdvanced ? t('pages.logTimeline.hideAdvanced') : t('pages.logTimeline.showAdvanced') }}
        </el-button>
      </div>

      <div v-if="showAdvanced" class="advanced">
        <span class="adv-label">{{ t('pages.logTimeline.advTimePattern') }}</span>
        <el-input v-model="timePattern" size="small" class="adv-input" placeholder="(?<time>\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2})" />
        <span class="adv-label">{{ t('pages.logTimeline.advTimeFormat') }}</span>
        <el-input v-model="timeFormat" size="small" class="adv-input narrow" placeholder="yyyy-MM-dd HH:mm:ss" />
        <span class="adv-label">{{ t('pages.logTimeline.advTracePattern') }}</span>
        <el-input v-model="tracePattern" size="small" class="adv-input" :placeholder="t('pages.logTimeline.advTraceHint')" />
      </div>
    </el-card>

    <div v-loading="loading" class="scroll">
      <div v-if="!data" class="placeholder">
        <span>{{ t('pages.logTimeline.placeholder') }}</span>
      </div>

      <div v-else class="stack">
        <!-- 时间轴 -->
        <el-card shadow="never" class="panel">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{ t('pages.logTimeline.axisCard') }}</span>
              <span class="head-right hint">
                {{ t('pages.logTimeline.axisHint', { count: data.parsedLines, ms: data.elapsedMs }) }}
              </span>
            </div>
          </template>

          <div v-if="data.parsedLines === 0" class="empty-line">{{ t('pages.logTimeline.axisEmpty') }}</div>
          <template v-else>
            <div class="axis">
              <div v-for="lane in lanes" :key="lane.file.index" class="lane">
                <span class="lane-label" :title="lane.file.path">
                  <span class="chip-dot" :style="{ background: lane.color }" />
                  {{ lane.file.label }}
                </span>
                <span class="lane-track">
                  <span
                    v-for="dot in lane.dots"
                    :key="entryKey(dot.entry)"
                    class="dot"
                    :class="{ selected: selectedKey === entryKey(dot.entry) }"
                    :style="{ left: `${dot.left}%`, background: lane.color }"
                    :title="`${formatClock(dot.entry.epochMs)} ${dot.entry.level} ${dot.entry.message.slice(0, 80)}`"
                    @click="pickEntry(dot.entry)"
                  />
                </span>
              </div>
            </div>

            <div class="axis-ticks">
              <span v-for="tick in ticks" :key="tick.percent" class="tick" :style="{ left: `${tick.percent}%` }">
                {{ tick.label }}
              </span>
            </div>
          </template>
        </el-card>

        <!-- 文件对齐 -->
        <el-card shadow="never" class="panel">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{ t('pages.logTimeline.fileCard') }}</span>
              <span class="head-right hint">{{ t('pages.logTimeline.fileHint') }}</span>
            </div>
          </template>

          <el-table :data="data.files" size="small" stripe max-height="260">
            <el-table-column :label="t('pages.logTimeline.colFile')" min-width="150" show-overflow-tooltip>
              <template #default="{ row }">
                <span class="chip-dot inline" :style="{ background: LANE_COLORS[row.index % LANE_COLORS.length] }" />
                <span>{{ row.label }}</span>
              </template>
            </el-table-column>
            <el-table-column :label="t('pages.logTimeline.colLines')" width="110">
              <template #default="{ row }">
                <span>{{ row.parsed }}</span>
                <span v-if="row.skipped > 0" class="muted"> / {{ row.skipped }}✗</span>
              </template>
            </el-table-column>
            <el-table-column :label="t('pages.logTimeline.colRange')" width="230">
              <template #default="{ row }">
                <span class="mono">{{ formatFull(row.firstTimeUtc) }} → {{ formatFull(row.lastTimeUtc) }}</span>
              </template>
            </el-table-column>
            <el-table-column :label="t('pages.logTimeline.colOffset')" width="160">
              <template #default="{ row }">
                <el-tag
                  v-if="row.timezoneShiftHours"
                  size="small"
                  type="danger"
                  disable-transitions
                >
                  {{ t('pages.logTimeline.tzShift', { hours: row.timezoneShiftHours }) }}
                </el-tag>
                <span v-else class="mono muted">{{ formatOffset(row.offsetMs) }}</span>
              </template>
            </el-table-column>
            <el-table-column width="80">
              <template #default="{ row }">
                <el-tag v-if="!row.ok" size="small" type="danger" disable-transitions>
                  {{ row.missing ? t('pages.logTimeline.missing') : t('pages.logTimeline.broken') }}
                </el-tag>
              </template>
            </el-table-column>
          </el-table>
        </el-card>

        <!-- traceId -->
        <el-card v-if="data.traces.length > 0" shadow="never" class="panel">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{ t('pages.logTimeline.traceCard') }}</span>
              <span class="head-right hint">{{ t('pages.logTimeline.traceHint') }}</span>
            </div>
          </template>

          <div class="chips">
            <el-tag
              v-for="trace in data.traces"
              :key="trace.traceId"
              size="small"
              class="chip"
              :type="traceFilter === trace.traceId ? 'primary' : 'info'"
              disable-transitions
              @click="traceFilter = trace.traceId"
            >
              {{ trace.traceId }} ×{{ trace.count }}
            </el-tag>
          </div>
        </el-card>

        <!-- 合并列表 -->
        <el-card shadow="never" class="panel">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{ t('pages.logTimeline.listCard') }}</span>
              <el-select
                v-model="levelFilter"
                size="small"
                class="level-select"
                :placeholder="t('pages.logTimeline.allLevels')"
                clearable
              >
                <el-option v-for="level in levels" :key="level" :label="level" :value="level" />
              </el-select>
              <el-tag v-if="traceFilter" size="small" closable disable-transitions @close="clearTrace">
                {{ traceFilter }}
              </el-tag>
              <span class="head-right hint">{{ t('pages.logTimeline.listHint', { count: rows.length }) }}</span>
            </div>
          </template>

          <div v-if="rows.length === 0" class="empty-line">{{ t('pages.logTimeline.listEmpty') }}</div>
          <el-table
            v-else
            :data="rows"
            size="small"
            stripe
            max-height="420"
            :row-class-name="rowClassName"
          >
            <el-table-column :label="t('pages.logTimeline.colTime')" width="120">
              <template #default="{ row }">
                <span class="mono">{{ formatClock(row.epochMs) }}</span>
              </template>
            </el-table-column>
            <el-table-column :label="t('pages.logTimeline.colSource')" width="140" show-overflow-tooltip>
              <template #default="{ row }">
                <span class="chip-dot inline" :style="{ background: LANE_COLORS[row.fileIndex % LANE_COLORS.length] }" />
                <span>{{ row.file }}</span>
              </template>
            </el-table-column>
            <el-table-column :label="t('pages.logTimeline.colLevel')" width="90">
              <template #default="{ row }">
                <el-tag v-if="row.level" size="small" :type="levelType(row.level)" disable-transitions>
                  {{ row.level }}
                </el-tag>
                <span v-else class="muted">—</span>
              </template>
            </el-table-column>
            <el-table-column :label="t('pages.logTimeline.colTrace')" width="150" show-overflow-tooltip>
              <template #default="{ row }">
                <span v-if="row.traceId" class="mono clickable" @click="traceFilter = row.traceId">{{ row.traceId }}</span>
                <span v-else class="muted">—</span>
              </template>
            </el-table-column>
            <el-table-column :label="t('pages.logTimeline.colMessage')" min-width="320" show-overflow-tooltip>
              <template #default="{ row }">
                <span class="mono msg" @dblclick="copyEntry(row)">{{ row.message }}</span>
              </template>
            </el-table-column>
          </el-table>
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
    display: flex;
    flex-direction: column;
    gap: var(--yd-space-2);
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

.top-select {
  width: 150px;
}

.sources {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
  flex-wrap: wrap;
}

.source-empty {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
}

.source-chip {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  padding: 1px 4px 1px 6px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--el-fill-color-lighter);
}

.chip-dot {
  width: 8px;
  height: 8px;
  border-radius: 50%;
  display: inline-block;
  flex: none;

  &.inline {
    margin-right: 5px;
  }
}

.chip-input {
  width: 130px;

  :deep(.el-input__wrapper) {
    box-shadow: none;
    background: transparent;
    padding: 0 2px;
  }
}

.chip-remove {
  border: none;
  background: transparent;
  color: var(--el-text-color-secondary);
  cursor: pointer;
  font-size: 14px;
  line-height: 1;
  padding: 0 2px;

  &:hover {
    color: var(--el-color-danger);
  }
}

.advanced {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
  flex-wrap: wrap;
}

.adv-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.adv-input {
  width: 300px;

  &.narrow {
    width: 170px;
  }
}

.scroll {
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.placeholder {
  height: 100%;
  display: flex;
  align-items: center;
  justify-content: center;
  color: var(--el-text-color-placeholder);
  font-size: var(--yd-font-xs);
}

.stack {
  display: flex;
  flex-direction: column;
  gap: var(--yd-space-3);
}

.panel {
  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: var(--yd-space-2);
  }
}

.card-head {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
  flex-wrap: wrap;
}

.card-title {
  font-weight: 600;
}

.head-right {
  margin-left: auto;
}

.level-select {
  width: 130px;
}

.axis {
  display: flex;
  flex-direction: column;
  gap: 6px;
  padding: var(--yd-space-2) 0 0;
}

.lane {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
  min-width: 0;
}

.lane-label {
  flex: none;
  width: 150px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-regular);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.lane-track {
  position: relative;
  flex: 1;
  min-width: 0;
  height: 16px;
  border-radius: 3px;
  background: var(--el-fill-color-light);
}

.dot {
  position: absolute;
  top: 50%;
  width: 6px;
  height: 6px;
  margin-left: -3px;
  border-radius: 50%;
  transform: translateY(-50%);
  cursor: pointer;
  opacity: 0.75;

  &:hover {
    opacity: 1;
    outline: 2px solid var(--el-color-primary-light-5);
  }

  &.selected {
    width: 10px;
    height: 10px;
    margin-left: -5px;
    opacity: 1;
    outline: 2px solid var(--el-color-primary);
  }
}

.axis-ticks {
  position: relative;
  height: 16px;
  margin-left: calc(150px + var(--yd-space-2));
}

.tick {
  position: absolute;
  top: 0;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
  transform: translateX(-50%);
  font-family: var(--el-font-family-mono, monospace);
}

.chips {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
}

.chip {
  cursor: pointer;
  max-width: 260px;
  overflow: hidden;
  text-overflow: ellipsis;
}

.mono {
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--yd-font-xs);
}

.muted {
  color: var(--el-text-color-placeholder);
}

.clickable {
  cursor: pointer;

  &:hover {
    color: var(--el-color-primary);
  }
}

.msg {
  color: var(--el-text-color-regular);
}

.hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.empty-line {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
}

:deep(.is-selected) {
  background: var(--el-color-primary-light-9);
}

@media (max-width: 1180px) {
  .lane-label {
    width: 100px;
  }

  .axis-ticks {
    margin-left: calc(100px + var(--yd-space-2));
  }
}
</style>
