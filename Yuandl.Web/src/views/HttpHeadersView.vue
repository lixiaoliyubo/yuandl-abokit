<script setup lang="ts">

import { computed, ref } from 'vue'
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
defineOptions({ name: "dataformat-http-headers" });

/**
 * HTTP 头 / CORS 诊断
 * ----------------------------------------------------------------------------
 * 粘贴 curl -I 或浏览器 Network 里复制出来的响应头，直接给结论：
 *   CORS 为什么不通 · 缓存为什么没生效 · 安全头缺哪条 · 有哪些头泄露了技术栈。
 *
 * 所有规则在 `utils/httpHeaders.ts`；本页只负责输入、筛选与展示。
 * 判定的口径尽量"能落到修法"——不写"建议配置恰当"，只写"改成什么"。
 */

const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))

const input = ref(DEMO_HEADERS_CORS_FAIL)
const requestOrigin = ref('https://app.example.com')
const credentials = ref(true)

const result = computed(() => diagnose(input.value, requestOrigin.value, credentials.value))

/** 分组筛选 */
const GROUP_TABS = [
  { value: 'all', label: '全部' },
  { value: 'cors', label: 'CORS' },
  { value: 'cache', label: '缓存' },
  { value: 'security', label: '安全' },
  { value: 'general', label: '通用' },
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

const SEVERITY_META: Record<Severity, { label: string; type: 'danger' | 'warning' | 'info' | 'success' }> = {
  error: { label: '阻断', type: 'danger' },
  warn: { label: '建议', type: 'warning' },
  info: { label: '提示', type: 'info' },
  ok: { label: '正常', type: 'success' },
}

const GROUP_LABEL: Record<Diagnosis['group'], string> = {
  cors: 'CORS',
  cache: '缓存',
  security: '安全',
  general: '通用',
}

function toMessage(cause: unknown): string {
  return cause instanceof Error ? cause.message : String(cause)
}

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
    ElMessage.success(`${label}已复制`)
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${toMessage(cause)}`)
  }
}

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
      ElMessage.info('剪贴板里没有文本')
      return
    }
    input.value = text
    ElMessage.success('已粘贴')
  } catch (cause: unknown) {
    ElMessage.error(`读取剪贴板失败：${toMessage(cause)}`)
  }
}

const dropLoad: DropLoadOptions = {
  exts: ['.txt', '.http', '.log', '.json'],
  onLoad: (content) => {
    input.value = content
  },
  hint: '松开载入响应头',
}

/** 导出为 Markdown 报告 */
async function copyReport(): Promise<void> {
  const lines: string[] = ['# HTTP 头诊断报告', '']
  if (result.value.parsed.statusLine) {
    lines.push(`状态行：\`${result.value.parsed.statusLine}\``, '')
  }
  lines.push(
    `请求来源：${requestOrigin.value || '（未填）'}　携带凭据：${credentials.value ? '是' : '否'}`,
    '',
    `合计 ${result.value.diagnoses.length} 条结论：阻断 ${result.value.counts.error} / 建议 ${result.value.counts.warn} / 提示 ${result.value.counts.info} / 正常 ${result.value.counts.ok}`,
    '',
  )
  for (const group of ['cors', 'cache', 'security', 'general'] as const) {
    const list = result.value.diagnoses.filter((item) => item.group === group && item.severity !== 'ok')
    if (list.length === 0) {
      continue
    }
    lines.push(`## ${GROUP_LABEL[group]}`, '')
    for (const item of list) {
      lines.push(`- **${SEVERITY_META[item.severity].label}** ${item.title}`, `  ${item.detail.replace(/\n/g, ' ')}`, '')
    }
  }
  await copyText(lines.join('\n'), '报告')
}

const headerCount = computed(() => result.value.parsed.entries.length)
</script>

<template>
  <div class="http-headers">
    <el-card shadow="never" class="input-card">
      <div class="input-row">
        <span class="field-label">响应头</span>
        <div class="input-main">
          <CodeEditor
            v-model="input"
            v-drop-load="dropLoad"
            class="header-editor"
            :language="null"
            placeholder="粘贴 curl -I 的输出，或浏览器 Network 面板里复制的响应头（可含 HTTP/1.1 200 状态行）"
          />
          <div class="input-actions">
            <el-button size="small" text @click="pasteFromClipboard">粘贴</el-button>
            <el-button size="small" text @click="input = DEMO_HEADERS_CORS_FAIL">示例（CORS 不通）</el-button>
            <el-button size="small" text @click="input = DEMO_HEADERS_GOOD">示例（配置良好）</el-button>
            <el-button size="small" text @click="input = ''">清空</el-button>
          </div>
        </div>
      </div>

      <div class="option-row">
        <span class="field-label">请求来源</span>
        <el-input v-model="requestOrigin" class="w-280" placeholder="https://app.example.com（用于比对 Allow-Origin）" clearable />
        <el-checkbox v-model="credentials">请求携带凭据（cookie / Authorization）</el-checkbox>
        <span class="field-hint">带凭据时 Allow-Origin 不能是 `*`，这是最常见的踩坑点</span>
      </div>
    </el-card>

    <el-card shadow="never" class="summary-card">
      <div class="summary-row">
        <div class="summary-cell">
          <span class="summary-label">解析到</span>
          <span class="summary-value">{{ headerCount }} 条头</span>
        </div>
        <el-divider direction="vertical" />
        <div class="summary-cell">
          <span class="summary-label">阻断</span>
          <span class="summary-value c-error">{{ result.counts.error }}</span>
        </div>
        <div class="summary-cell">
          <span class="summary-label">建议</span>
          <span class="summary-value c-warn">{{ result.counts.warn }}</span>
        </div>
        <div class="summary-cell">
          <span class="summary-label">提示</span>
          <span class="summary-value">{{ result.counts.info }}</span>
        </div>
        <div class="summary-cell">
          <span class="summary-label">正常</span>
          <span class="summary-value c-ok">{{ result.counts.ok }}</span>
        </div>
        <div class="summary-actions">
          <el-button size="small" text @click="copyReport">复制报告</el-button>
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
          <span class="pane-title">诊断结论</span>
          <el-radio-group v-model="activeGroup" size="small">
            <el-radio-button v-for="tab in GROUP_TABS" :key="tab.value" :value="tab.value">
              {{ tab.label }}
              <template v-if="tab.value !== 'all' && groupCounts[tab.value] > 0">（{{ groupCounts[tab.value] }}）</template>
            </el-radio-button>
          </el-radio-group>
        </div>
      </template>

      <div class="diagnosis-list yd-zebra">
        <div v-for="(item, index) in filtered" :key="index" class="diagnosis-item" :class="`sev-${item.severity}`">
          <el-tag :type="SEVERITY_META[item.severity].type" size="small" effect="plain" class="diag-tag">
            {{ SEVERITY_META[item.severity].label }}
          </el-tag>
          <el-tag size="small" effect="plain" class="diag-group">{{ GROUP_LABEL[item.group] }}</el-tag>
          <div class="diag-body">
            <div class="diag-title">{{ item.title }}</div>
            <div class="diag-detail">{{ item.detail }}</div>
            <div class="diag-headers">
              <code v-for="name in item.headers" :key="name" class="header-chip">{{ name }}</code>
            </div>
          </div>
        </div>
        <div v-if="filtered.length === 0" class="diag-empty">这个分组下没有结论</div>
      </div>
    </el-card>

    <el-card shadow="never" class="table-card">
      <template #header>
        <div class="pane-header">
          <span class="pane-title">原始头（{{ headerCount }}）</span>
          <span class="pane-note">同名多条会分行显示（如 Set-Cookie）</span>
        </div>
      </template>
      <el-table :data="result.parsed.entries" class="yd-zebra" size="small" height="220" stripe>
        <el-table-column prop="name" label="名称" width="280" show-overflow-tooltip>
          <template #default="{ row }"><code class="header-name">{{ row.name }}</code></template>
        </el-table-column>
        <el-table-column prop="value" label="值" min-width="360" show-overflow-tooltip />
        <el-table-column label="" width="70" align="center">
          <template #default="{ row }">
            <el-button size="small" text @click="copyText(`${row.name}: ${row.value}`, '该行')">复制</el-button>
          </template>
        </el-table-column>
      </el-table>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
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
  font-size: 13px;
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.field-hint {
  font-size: 12px;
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
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.summary-value {
  font-size: 15px;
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
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.problems {
  font-size: 12px;
  line-height: 1.6;
  color: var(--el-color-warning);
}

.problem-line::before {
  content: '· ';
}

.result-card {
  display: flex;
  flex-direction: column;
  min-height: 260px;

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
  font-size: 13px;
  font-weight: 600;
}

.pane-note {
  font-size: 12px;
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
  font-size: 13px;
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.diag-detail {
  font-size: 12px;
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
  font-size: 11px;
  color: var(--el-text-color-regular);
  background: var(--el-fill-color-light);
  border-radius: 3px;
}

.diag-empty {
  padding: 24px 0;
  font-size: 12px;
  color: var(--el-text-color-placeholder);
  text-align: center;
}

.table-card {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 8px 12px;
  }
}

.header-name {
  font-family: var(--el-font-family-mono, monospace);
  font-size: 12px;
}
</style>
