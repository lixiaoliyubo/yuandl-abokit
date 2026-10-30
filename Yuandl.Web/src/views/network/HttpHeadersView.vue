<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { ElMessage } from 'element-plus'
import CodeEditor from '@/components/CodeEditor.vue'
import type { DropLoadOptions } from '@/directives/dropLoad'
import { hostApi, isDomainAvailable } from '@/api/host'
import {
  DEMO_HEADERS_CORS_FAIL,
  DEMO_HEADERS_GOOD,
  diagnose,
  type Diagnosis,
  type Severity,
} from '@/utils/httpHeaders'
import { CopyDocument, Delete, Document, DocumentCopy } from '@element-plus/icons-vue'
defineOptions({ name: "dataformat-http-headers" });

/**
 * HTTP 头 / CORS 诊断
 * ----------------------------------------------------------------------------
 * 粘贴 curl -I 或浏览器 Network 里复制出来的响应头，直接给结论：
 *   CORS 为什么不通 · 缓存为什么没生效 · 安全头缺哪条 · 有哪些头泄露了技术栈。
 *
 * 所有规则在 `utils/httpHeaders.ts`；本页只负责输入、筛选与展示。
 * 判定的口径尽量"能落到修法"——不写"建议配置恰当"，只写"改成什么"。
 *
 * 🔴 诊断的标题/详述由 util 用 `translate()` 产出（那里拿不到组件的 `useI18n()`）。
 */

const { t } = useI18n()

const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))

const input = ref(DEMO_HEADERS_CORS_FAIL)
const requestOrigin = ref('https://app.example.com')
const credentials = ref(true)

const result = computed(() => diagnose(input.value, requestOrigin.value, credentials.value))

/** 分组筛选 */
const GROUP_TABS = [
  { value: 'all', labelKey: 'pages.httpHeaders.ui.groupAll' },
  { value: 'cors', labelKey: 'pages.httpHeaders.ui.groupCors' },
  { value: 'cache', labelKey: 'pages.httpHeaders.ui.groupCache' },
  { value: 'security', labelKey: 'pages.httpHeaders.ui.groupSecurity' },
  { value: 'general', labelKey: 'pages.httpHeaders.ui.groupGeneral' },
] as const

const activeGroup = ref<'all' | 'cors' | 'cache' | 'security' | 'general'>('all')

const SEVERITY_ORDER: Record<Severity, number> = { error: 0, warn: 1, info: 2, ok: 3 }

const filtered = computed(() => {
  const list = result.value.diagnoses.filter((item) => activeGroup.value === 'all' || item.group === activeGroup.value)
  // 严重问题排前面；同级保持原有顺序（CORS → 缓存 → 安全 → 通用）
  return [...list].sort((a, b) => SEVERITY_ORDER[a.severity] - SEVERITY_ORDER[b.severity])
})

const groupCounts = computed(() => {
  const counts: Record<string, number> = { cors: 0, cache: 0, security: 0, general: 0 }
  for (const item of result.value.diagnoses) {
    if (item.severity === 'error' || item.severity === 'warn') {
      counts[item.group] = (counts[item.group] ?? 0) + 1
    }
  }
  return counts
})

const SEVERITY_META: Record<Severity, { labelKey: string; type: 'danger' | 'warning' | 'info' | 'success' }> = {
  error: { labelKey: 'pages.httpHeaders.ui.severityError', type: 'danger' },
  warn: { labelKey: 'pages.httpHeaders.ui.severityWarn', type: 'warning' },
  info: { labelKey: 'pages.httpHeaders.ui.severityInfo', type: 'info' },
  ok: { labelKey: 'pages.httpHeaders.ui.severityOk', type: 'success' },
}

const GROUP_LABEL: Record<Diagnosis['group'], string> = {
  cors: 'pages.httpHeaders.ui.groupCors',
  cache: 'pages.httpHeaders.ui.groupCache',
  security: 'pages.httpHeaders.ui.groupSecurity',
  general: 'pages.httpHeaders.ui.groupGeneral',
}

/** 转换为消息。 */
function toMessage(cause: unknown): string {
  return formatHostError(cause)
}

/** 复制文本。 */
async function copyText(text: string, label: string): Promise<void> {
  if (!text) {
    return
  }
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success(t('pages.httpHeaders.ui.copied', { label }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.httpHeaders.ui.copyFailed', { msg: toMessage(cause) }))
  }
}

/** 由剪贴板得到粘贴。 */
async function pasteFromClipboard(): Promise<void> {
  try {
    let text = ''
    if (nativeBridgeAvailable.value) {
      const clip = await hostApi.native.readClipboardText()
      text = clip.text ?? ''
    } else {
      text = await navigator.clipboard.readText()
    }
    if (!text.trim()) {
      ElMessage.info(t('pages.httpHeaders.ui.clipboardEmpty'))
      return
    }
    input.value = text
    ElMessage.success(t('pages.httpHeaders.ui.pasted'))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.httpHeaders.ui.readClipboardFailed', { msg: toMessage(cause) }))
  }
}

const dropLoad: DropLoadOptions = {
  exts: ['.txt', '.http', '.log', '.json'],
  onLoad: (content) => {
    input.value = content
  },
  hintKey: 'pages.httpHeaders.ui.dropHint',
}

/** 导出为 Markdown 报告 */
async function copyReport(): Promise<void> {
  const lines: string[] = [t('pages.httpHeaders.ui.reportTitle'), '']
  if (result.value.parsed.statusLine) {
    lines.push(t('pages.httpHeaders.ui.reportStatusLine', { status: result.value.parsed.statusLine }), '')
  }
  lines.push(
    t('pages.httpHeaders.ui.reportOrigin', {
      origin: requestOrigin.value || t('pages.httpHeaders.ui.reportEmptyOrigin'),
      credentials: credentials.value
        ? t('pages.httpHeaders.ui.reportCredentialsYes')
        : t('pages.httpHeaders.ui.reportCredentialsNo'),
    }),
    '',
    t('pages.httpHeaders.ui.reportSummary', {
      total: result.value.diagnoses.length,
      error: result.value.counts.error,
      warn: result.value.counts.warn,
      info: result.value.counts.info,
      ok: result.value.counts.ok,
    }),
    '',
  )
  for (const group of ['cors', 'cache', 'security', 'general'] as const) {
    const list = result.value.diagnoses.filter((item) => item.group === group && item.severity !== 'ok')
    if (list.length === 0) {
      continue
    }
    lines.push(`## ${t(GROUP_LABEL[group])}`, '')
    for (const item of list) {
      lines.push(`- **${t(SEVERITY_META[item.severity].labelKey)}** ${item.title}`, `  ${item.detail.replace(/\n/g, ' ')}`, '')
    }
  }
  await copyText(lines.join('\n'), t('pages.httpHeaders.ui.reportLabel'))
}

const headerCount = computed(() => result.value.parsed.entries.length)
</script>

<template>
  <div class="http-headers">
    <el-card shadow="never" class="input-card">
      <div class="input-row">
        <span class="field-label">{{ t('pages.httpHeaders.ui.labelResponse') }}</span>
        <div class="input-main">
          <CodeEditor
            v-model="input"
            v-drop-load="dropLoad"
            class="header-editor"
            :language="null"
            :placeholder="t('pages.httpHeaders.ui.placeholder')"
          />
          <div class="input-actions">
            <el-button size="small" text :icon="DocumentCopy" @click="pasteFromClipboard">{{ t('pages.httpHeaders.ui.btnPaste') }}</el-button>
            <el-button size="small" text :icon="Document" @click="input = DEMO_HEADERS_CORS_FAIL">{{ t('pages.httpHeaders.ui.demoCorsFail') }}</el-button>
            <el-button size="small" text :icon="Document" @click="input = DEMO_HEADERS_GOOD">{{ t('pages.httpHeaders.ui.demoGood') }}</el-button>
            <el-button size="small" text :icon="Delete" @click="input = ''">{{ t('pages.httpHeaders.ui.btnClear') }}</el-button>
          </div>
        </div>
      </div>

      <div class="option-row">
        <span class="field-label">{{ t('pages.httpHeaders.ui.labelOrigin') }}</span>
        <el-input v-model="requestOrigin" class="w-280" :placeholder="t('pages.httpHeaders.ui.placeholderOrigin')" clearable />
        <el-checkbox v-model="credentials">{{ t('pages.httpHeaders.ui.optCredentials') }}</el-checkbox>
        <span class="field-hint">{{ t('pages.httpHeaders.ui.hintCredentials') }}</span>
      </div>
    </el-card>

    <el-card shadow="never" class="summary-card">
      <div class="summary-row">
        <div class="summary-cell">
          <span class="summary-label">{{ t('pages.httpHeaders.ui.parsedLabel') }}</span>
          <span class="summary-value">{{ t('pages.httpHeaders.ui.parsedCount', { count: headerCount }) }}</span>
        </div>
        <el-divider direction="vertical" />
        <div class="summary-cell">
          <span class="summary-label">{{ t('pages.httpHeaders.ui.severityError') }}</span>
          <span class="summary-value c-error">{{ result.counts.error }}</span>
        </div>
        <div class="summary-cell">
          <span class="summary-label">{{ t('pages.httpHeaders.ui.severityWarn') }}</span>
          <span class="summary-value c-warn">{{ result.counts.warn }}</span>
        </div>
        <div class="summary-cell">
          <span class="summary-label">{{ t('pages.httpHeaders.ui.severityInfo') }}</span>
          <span class="summary-value">{{ result.counts.info }}</span>
        </div>
        <div class="summary-cell">
          <span class="summary-label">{{ t('pages.httpHeaders.ui.severityOk') }}</span>
          <span class="summary-value c-ok">{{ result.counts.ok }}</span>
        </div>
        <div class="summary-actions">
          <el-button size="small" text :icon="CopyDocument" @click="copyReport">{{ t('pages.httpHeaders.ui.btnCopyReport') }}</el-button>
        </div>
      </div>

      <div v-if="result.parsed.statusLine" class="status-line">{{ result.parsed.statusLine }}</div>
      <div v-if="result.parsed.problems.length > 0" class="problems">
        <div v-for="(problem, index) in result.parsed.problems" :key="index" class="problem-line">{{ problem }}</div>
      </div>
    </el-card>

    <el-card shadow="never" class="result-card">
      <template #header>
        <div class="pane-header">
          <span class="pane-title">{{ t('pages.httpHeaders.ui.resultTitle') }}</span>
          <el-radio-group v-model="activeGroup" size="small">
            <el-radio-button v-for="tab in GROUP_TABS" :key="tab.value" :value="tab.value">
              {{ t(tab.labelKey) }}
              <template v-if="tab.value !== 'all' && groupCounts[tab.value] > 0">{{ t('pages.httpHeaders.ui.groupCountSuffix', { count: groupCounts[tab.value] }) }}</template>
            </el-radio-button>
          </el-radio-group>
        </div>
      </template>

      <div class="diagnosis-list yd-zebra">
        <div v-for="(item, index) in filtered" :key="index" class="diagnosis-item" :class="`sev-${item.severity}`">
          <el-tag :type="SEVERITY_META[item.severity].type" size="small" effect="plain" class="diag-tag">
            {{ t(SEVERITY_META[item.severity].labelKey) }}
          </el-tag>
          <el-tag size="small" effect="plain" class="diag-group">{{ t(GROUP_LABEL[item.group]) }}</el-tag>
          <div class="diag-body">
            <div class="diag-title">{{ item.title }}</div>
            <div class="diag-detail">{{ item.detail }}</div>
            <div class="diag-headers">
              <code v-for="name in item.headers" :key="name" class="header-chip">{{ name }}</code>
            </div>
          </div>
        </div>
        <div v-if="filtered.length === 0" class="diag-empty">{{ t('pages.httpHeaders.ui.emptyGroup') }}</div>
      </div>
    </el-card>

    <el-card shadow="never" class="table-card">
      <template #header>
        <div class="pane-header">
          <span class="pane-title">{{ t('pages.httpHeaders.ui.rawTitle', { count: headerCount }) }}</span>
          <span class="pane-note">{{ t('pages.httpHeaders.ui.rawNote') }}</span>
        </div>
      </template>
      <div class="table-fill">
        <el-table :data="result.parsed.entries" class="yd-zebra" size="small" height="100%" stripe>
          <el-table-column prop="name" :label="t('pages.httpHeaders.ui.colName')" width="280" show-overflow-tooltip>
            <template #default="{ row }"><code class="header-name">{{ row.name }}</code></template>
          </el-table-column>
          <el-table-column prop="value" :label="t('pages.httpHeaders.ui.colValue')" min-width="360" show-overflow-tooltip />
          <el-table-column label="" width="70" align="center">
            <template #default="{ row }">
              <el-button size="small" text :icon="CopyDocument" @click="copyText(`${row.name}: ${row.value}`, t('pages.httpHeaders.ui.rowLabel'))">{{ t('pages.httpHeaders.ui.btnCopyRow') }}</el-button>
            </template>
          </el-table-column>
        </el-table>
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
/* 高度链：页面根 → 诊断卡 + 原始表卡（两者按比例吃掉剩余高度，内部各自滚动）。
   输入区 / 摘要卡按内容自然高度。
   🔴 根容器保留 overflow:auto —— 视口太矮时让页面整体滚动，
      而不是把 flex:1 的卡片挤成 2px（不可见）。 */
.http-headers {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
  overflow: auto;
}

.input-card {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 12px 16px;
  }
}

/* 摘要卡：按内容自然高度 */
.summary-card {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 6px;
    padding: 10px 16px;
  }
}

.input-row {
  display: flex;
  gap: 10px;
}

.input-main {
  display: flex;
  flex-direction: column;
  gap: 4px;
  flex: 1;
  min-width: 0;
}

.header-editor {
  height: 170px;
}

.input-actions {
  display: flex;
  gap: 4px;
  justify-content: flex-end;
}

.field-label {
  flex-shrink: 0;
  width: 70px;
  padding-top: 4px;
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.field-hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
}

.option-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.w-280 {
  width: 280px;
}

.summary-card {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 6px;
    padding: 10px 16px;
  }
}

.summary-row {
  display: flex;
  align-items: center;
  gap: 20px;
  flex-wrap: wrap;
}

.summary-cell {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.summary-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.summary-value {
  font-size: var(--yd-font-base);
  font-weight: 600;
}

.c-error {
  color: var(--el-color-danger);
}

.c-warn {
  color: var(--el-color-warning);
}

.c-ok {
  color: var(--el-color-success);
}

.summary-actions {
  margin-left: auto;
}

.status-line {
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.problems {
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  color: var(--el-color-warning);
}

.problem-line::before {
  content: '· ';
}

/* 诊断卡：吃掉剩余高度，内部列表滚动 */
.result-card {
  display: flex;
  flex-direction: column;
  flex: 1 1 auto;
  /* 矮视口兜底：不低于 180px，宁可让页面整体滚动，也不要把诊断列表压成一条缝 */
  min-height: 180px;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    padding: 8px 12px;
    overflow: auto;
  }
}

.pane-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
}

.pane-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
}

.pane-note {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
}

.diagnosis-list {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.diagnosis-item {
  display: grid;
  grid-template-columns: auto auto 1fr;
  gap: 8px;
  align-items: start;
  padding: 8px 10px;
  border-radius: 4px;
  border-left: 3px solid transparent;

  &.sev-error {
    border-left-color: var(--el-color-danger);
  }

  &.sev-warn {
    border-left-color: var(--el-color-warning);
  }

  &.sev-info {
    border-left-color: var(--el-color-info);
  }

  &.sev-ok {
    border-left-color: var(--el-color-success);
  }
}

.diag-tag,
.diag-group {
  margin-top: 1px;
}

.diag-body {
  display: flex;
  flex-direction: column;
  gap: 3px;
  min-width: 0;
}

.diag-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.diag-detail {
  font-size: var(--yd-font-xs);
  line-height: 1.65;
  color: var(--el-text-color-secondary);
}

.diag-headers {
  display: flex;
  gap: 4px;
  flex-wrap: wrap;
}

.header-chip {
  padding: 1px 5px;
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-regular);
  background: var(--el-fill-color-light);
  border-radius: 3px;
}

.diag-empty {
  padding: 24px 0;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
  text-align: center;
}

/* 原始表卡：固定高度（表格内部滚动），不参与剩余高度分配 */
.table-card {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 8px 12px;
  }
}

/* 表格填充容器：给 el-table height="100%" 一个确定高度的父级 */
.table-fill {
  height: 220px;
}

.header-name {
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--yd-font-xs);
}
</style>
