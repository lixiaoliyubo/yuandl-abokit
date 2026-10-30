<script setup lang="ts">
/**
 * Windows 事件日志查看器 —— 列日志 → 级别/来源/关键字/起始时间过滤 → 分页加载 →
 * 详情抽屉 → 导出 CSV/JSON（§2.2）。
 *
 * 🔴 过滤与分页在宿主完成（native.EventLogQuery，时间倒序），翻页不重扫。
 * 🔴 Security 日志非管理员时宿主回稳定码 accessDenied，本页明确提示需要提权，
 *    不静默降级。
 * 🔴 导出只包含当前已加载页（说明区明示）—— 不在 UI 层假装"导出全部"。
 */
import { computed, onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi, isDomainAvailable } from '@/api/host'
import { formatHostError } from '@/api/bridge'
import type { EventLogEntryDto } from '@/types/host'
import { Download, Search } from '@element-plus/icons-vue'

defineOptions({ name: 'management-event-log' })

const { t } = useI18n()

const nativeAvailable = isDomainAvailable('native')

/** 日志定义（key 对应词条，value 是 Windows 日志名） */
const LOGS = [
  { key: 'logApplication', name: 'Application' },
  { key: 'logSystem', name: 'System' },
  { key: 'logSecurity', name: 'Security' },
] as const

/** 级别定义（value 是 EventLogEntryType 原文） */
const LEVELS = [
  { key: 'levelError', value: 'Error' },
  { key: 'levelWarning', value: 'Warning' },
  { key: 'levelInformation', value: 'Information' },
  { key: 'levelSuccessAudit', value: 'SuccessAudit' },
  { key: 'levelFailureAudit', value: 'FailureAudit' },
] as const

/* ---- 过滤条件 ---- */
const logName = ref<string>('Application')
const levels = ref<string[]>([])
const source = ref('')
const keywords = ref('')
const sinceEnabled = ref(false)
const sinceValue = ref('')
const pageSize = ref(50)

/* ---- 结果 ---- */
const busy = ref(false)
const items = ref<EventLogEntryDto[]>([])
const totalHits = ref(0)
const page = ref(1)
const totalPages = ref(0)
const hasResult = ref(false)

/* ---- 详情抽屉 ---- */
const detailVisible = ref(false)
const detailEntry = ref<EventLogEntryDto | null>(null)

/** 级别标签色 */
function levelTagType(level: string): 'danger' | 'warning' | 'info' | 'success' {
  if (level === 'Error') return 'danger'
  if (level === 'Warning') return 'warning'
  if (level === 'Information') return 'info'
  return 'success'
}

/** 级别词条 */
function levelText(level: string): string {
  const found = LEVELS.find((item) => item.value === level)
  return found ? t(`pages.eventLog.${found.key}`) : level
}

/** 执行查询 */
async function runQuery(targetPage = 1): Promise<void> {
  busy.value = true
  try {
    const result = await hostApi.native.eventLogQuery({
      logName: logName.value,
      levels: levels.value,
      source: source.value.trim(),
      keywords: keywords.value.trim(),
      since: sinceEnabled.value && sinceValue.value ? new Date(sinceValue.value).toISOString() : '',
      page: targetPage,
      pageSize: pageSize.value,
    })
    items.value = result.items
    totalHits.value = result.totalHits
    page.value = result.page
    totalPages.value = result.totalPages
    hasResult.value = true
  } catch (error) {
    ElMessage.error(formatHostError(error, 'pages.eventLog.queryFailed'))
  } finally {
    busy.value = false
  }
}

/** 翻页 */
function gotoPage(delta: number): void {
  const target = page.value + delta
  if (target < 1 || target > totalPages.value) return
  void runQuery(target)
}

/** 打开详情抽屉 */
function openDetail(row: EventLogEntryDto): void {
  detailEntry.value = row
  detailVisible.value = true
}

/** 当前结果导出为文本 */
async function exportAs(kind: 'csv' | 'json'): Promise<void> {
  if (!isDomainAvailable('file')) {
    ElMessage.warning(t('pages.eventLog.exportUnavailable'))
    return
  }
  try {
    const content = kind === 'json'
      ? JSON.stringify(items.value, null, 2)
      : toCsv(items.value)
    const picked = await hostApi.file.pickSave({
      title: t('pages.eventLog.exportPickTitle'),
      filter: [
        kind === 'csv' ? t('pages.eventLog.filterCsvDesc') : t('pages.eventLog.filterJsonDesc'),
        kind === 'csv' ? t('pages.eventLog.filterCsvPattern') : t('pages.eventLog.filterJsonPattern'),
        t('pages.eventLog.filterAllDesc'),
        t('pages.eventLog.filterAllPattern'),
      ].join('|'),
      fileName: `${logName.value}-events.${kind}`,
    })
    if (picked.canceled || !picked.path) return
    const written = await hostApi.file.writeText(picked.path, content)
    ElMessage.success(t('pages.eventLog.exportSaved', { path: written.path }))
  } catch (error) {
    ElMessage.error(t('pages.eventLog.exportFailed', { msg: error instanceof Error ? error.message : String(error) }))
  }
}

/** 简易 CSV（引号包裹 + 内部双写，UTF-8 无 BOM，Excel 打开用数据导入更稳） */
function toCsv(rows: EventLogEntryDto[]): string {
  /** 单个单元格转义：双引号包裹 + 内部引号翻倍（CSV 标准写法） */
  const escape = (value: string): string => `"${value.replace(/"/g, '""')}"`
  const lines = [
    ['time', 'level', 'source', 'eventId', 'message'].join(','),
    ...rows.map((row) => [row.time, row.level, row.source, String(row.instanceId), row.message].map(escape).join(',')),
  ]
  return lines.join('\r\n')
}

const logDenied = ref(false)

/** 探测当前日志是否可读：被拒时标记出来提示用户提权，探测本身失败不拦查询（让查询当唯一错误来源）。 */
async function probeCurrent(): Promise<void> {
  logDenied.value = false
  try {
    const result = await hostApi.native.eventLogProbe([logName.value])
    const first = result.logs[0]
    if (first && !first.ok && first.reason === 'accessDenied') {
      logDenied.value = true
    }
  } catch {
    // 探测失败不拦查询：让查询本身给出错误（保持单一错误来源）
  }
}

/** 切换日志 */
function onLogChange(): void {
  hasResult.value = false
  items.value = []
  void probeCurrent()
}

/** 起始时间快捷文案 */
const sinceText = computed(() => (sinceEnabled.value ? '' : t('pages.eventLog.sinceClear')))

onMounted(() => {
  if (nativeAvailable) {
    void probeCurrent()
  }
})
</script>

<template>
  <div class="eventlog-page">
    <el-card shadow="never" class="panel filter-panel">
      <div class="filter-rows">
        <div class="row">
          <span class="lb">{{ t('pages.eventLog.log') }}</span>
          <el-radio-group v-model="logName" size="small" @change="onLogChange">
            <el-radio-button v-for="item in LOGS" :key="item.name" :value="item.name">
              {{ t(`pages.eventLog.${item.key}`) }}
            </el-radio-button>
          </el-radio-group>
          <el-alert
            v-if="logDenied"
            type="warning"
            :closable="false"
            show-icon
            class="deny-alert"
            :title="t('pages.eventLog.errAccessDenied', { log: logName })"
          />
        </div>
        <div class="row">
          <span class="lb">{{ t('pages.eventLog.levels') }}</span>
          <el-checkbox-group v-model="levels" size="small">
            <el-checkbox v-for="item in LEVELS" :key="item.value" :value="item.value">
              {{ t(`pages.eventLog.${item.key}`) }}
            </el-checkbox>
          </el-checkbox-group>
        </div>
        <div class="row">
          <span class="lb">{{ t('pages.eventLog.source') }}</span>
          <el-input v-model="source" size="small" :placeholder="t('pages.eventLog.sourcePlaceholder')" class="grow" />
          <span class="lb">{{ t('pages.eventLog.keywords') }}</span>
          <el-input v-model="keywords" size="small" :placeholder="t('pages.eventLog.keywordsPlaceholder')" class="grow" />
        </div>
        <div class="row">
          <span class="lb">{{ t('pages.eventLog.since') }}</span>
          <el-date-picker
            v-model="sinceValue"
            type="datetime"
            size="small"
            :disabled="!sinceEnabled"
            :placeholder="sinceText"
            class="date"
          />
          <el-checkbox v-model="sinceEnabled" size="small">{{ t('pages.eventLog.since') }}</el-checkbox>
          <span class="grow"></span>
          <el-button size="small" type="primary" :loading="busy" :disabled="!nativeAvailable" :icon="Search" @click="runQuery(1)">
            {{ busy ? t('pages.eventLog.querying') : t('pages.eventLog.query') }}
          </el-button>
        </div>
      </div>
    </el-card>

    <el-card shadow="never" class="panel result-panel">
      <template #header>
        <div class="panel-header">
          <span class="panel-title" data-testid="total">
            {{ hasResult ? t('pages.eventLog.totalHits', { total: totalHits, page, pages: totalPages }) : '' }}
          </span>
          <span v-if="hasResult" class="panel-actions">
            <el-button size="small" text :disabled="page <= 1" @click="gotoPage(-1)">{{ t('pages.eventLog.prevPage') }}</el-button>
            <el-button size="small" text :disabled="page >= totalPages" @click="gotoPage(1)">{{ t('pages.eventLog.nextPage') }}</el-button>
            <el-button size="small" text :icon="Download" @click="exportAs('csv')">{{ t('pages.eventLog.exportCsv') }}</el-button>
            <el-button size="small" text :icon="Download" @click="exportAs('json')">{{ t('pages.eventLog.exportJson') }}</el-button>
          </span>
        </div>
      </template>
      <el-table
        v-if="hasResult"
        :data="items"
        size="small"
        height="100%"
        class="entry-table"
        @row-click="openDetail"
      >
        <el-table-column prop="time" :label="t('pages.eventLog.colTime')" width="170" />
        <el-table-column :label="t('pages.eventLog.colLevel')" width="100">
          <template #default="{ row }">
            <el-tag :type="levelTagType(row.level)" size="small">{{ levelText(row.level) }}</el-tag>
          </template>
        </el-table-column>
        <el-table-column prop="source" :label="t('pages.eventLog.colSource')" width="180" show-overflow-tooltip />
        <el-table-column prop="instanceId" :label="t('pages.eventLog.colEventId')" width="100" />
        <el-table-column prop="message" :label="t('pages.eventLog.colMessage')" min-width="300" show-overflow-tooltip />
        <template #empty>
          <div class="empty">{{ t('pages.eventLog.noHits') }}</div>
        </template>
      </el-table>
      <div v-else class="empty empty-page">{{ t('pages.eventLog.noHits') }}</div>
    </el-card>

    <el-drawer v-model="detailVisible" :title="t('pages.eventLog.detailTitle')" size="45%">
      <div v-if="detailEntry" class="detail">
        <div class="detail-row">
          <span class="lb">{{ t('pages.eventLog.detailTime') }}</span>
          <span>{{ detailEntry.time }}</span>
        </div>
        <div class="detail-row">
          <span class="lb">{{ t('pages.eventLog.detailLevel') }}</span>
          <el-tag :type="levelTagType(detailEntry.level)" size="small">{{ levelText(detailEntry.level) }}</el-tag>
        </div>
        <div class="detail-row">
          <span class="lb">{{ t('pages.eventLog.detailSource') }}</span>
          <span>{{ detailEntry.source }}</span>
        </div>
        <div class="detail-row">
          <span class="lb">{{ t('pages.eventLog.detailEventId') }}</span>
          <span>{{ detailEntry.instanceId }}</span>
        </div>
        <div class="detail-row">
          <span class="lb">{{ t('pages.eventLog.detailIndex') }}</span>
          <span>{{ detailEntry.index }}</span>
        </div>
        <div class="detail-message">
          <div class="lb">{{ t('pages.eventLog.detailMessage') }}</div>
          <pre class="message-pre">{{ detailEntry.message || '—' }}</pre>
        </div>
      </div>
    </el-drawer>

    <div class="note">
      <span class="note-title">{{ t('pages.eventLog.noteTitle') }}</span>
      <ul class="note-list">
        <li>{{ t('pages.eventLog.noteFilter') }}</li>
        <li>{{ t('pages.eventLog.noteSecurity') }}</li>
        <li>{{ t('pages.eventLog.noteExport') }}</li>
      </ul>
    </div>
  </div>
</template>

<style scoped lang="scss">
.eventlog-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
  overflow: auto;
}

.panel {
  min-width: 0;

  :deep(.el-card__body) {
    padding: 12px 16px;
  }
}

.panel-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.panel-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
}

.panel-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
  font-variant-numeric: tabular-nums;
}

.filter-rows {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.row {
  display: flex;
  align-items: center;
  gap: 12px;
  min-height: 30px;
}

.lb {
  flex: 0 0 64px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  white-space: nowrap;
}

.grow {
  flex: 1;
  min-width: 0;
}

.date {
  width: 200px;
}

.deny-alert {
  flex: 1;
  min-width: 0;

  :deep(.el-alert__title) {
    font-size: var(--yd-font-xs);
  }
}

.result-panel {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 380px;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
    padding-top: 0;
  }
}

.entry-table {
  flex: 1;
  min-height: 0;

  :deep(tbody tr) {
    cursor: pointer;
  }
}

.empty {
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 120px;
  font-size: var(--yd-font-sm);
  color: var(--el-text-color-secondary);
}

.empty-page {
  min-height: 320px;
}

.detail {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.detail-row {
  display: flex;
  align-items: center;
  gap: 12px;
}

.detail-message {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.message-pre {
  margin: 0;
  padding: 10px 12px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--el-fill-color-light);
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  white-space: pre-wrap;
  word-break: break-word;
  color: var(--el-text-color-primary);
  font-family: inherit;
}

.note {
  flex-shrink: 0;
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.note-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-secondary);
}

.note-list {
  margin: 0;
  padding-left: 18px;
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}
</style>
