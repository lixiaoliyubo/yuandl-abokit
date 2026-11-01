<!--
  工具：AI SQL 优化（菜单：AI 助手）
  路由：/ai/sql-optimize
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：无（纯前端实现）
-->

<script setup lang="ts">
/**
 * AI SQL 优化（P4，方案 §5.3）。
 *
 * 输入：SQL（必填）+ 表结构 / 索引 / 执行计划（可选，但对索引建议的可信度影响很大）。
 * 输出：问题清单 + 重写后的 SQL + 索引建议 + 风险提示。
 *
 * 🔴 **不执行任何 SQL**：本页只做文本分析，连数据库都不连 —— 重写建议要不要上线由人决定。
 * 结果里的 `rewrittenSql` 为空是**正常情况**：模型判断无法等价重写时会给空串并在 risks 说明原因。
 */

import CodeEditor from '@/components/CodeEditor.vue'
import AiPanel from '@/components/ai/AiPanel.vue'
import { useAiModel, useAiTask } from '@/composables/useAiTask'
import { normalizeSql, severityTagType } from '@/utils/aiFormatters'
import { CopyDocument, Delete } from '@element-plus/icons-vue'

defineOptions({ name: 'ai-sql-optimize' })

const { t } = useI18n()

/** 待优化的 SQL */
const sql = ref('')
/** 表结构 / 索引 / 执行计划 */
const schema = ref('')

const { running, raw, elapsedMs, truncated, errorCode, errorDetail, run, stop, reset } = useAiTask()
const { platform, model } = useAiModel()

/** 结构化结果；生成中不解析 */
const parsed = computed(() => (running.value ? null : normalizeSql(raw.value)))

/** 结果区状态文字 */
const meta = computed(() => {
  if (!parsed.value) return ''
  const parts: string[] = []
  if (elapsedMs.value > 0) {
    parts.push(t('pages.aiPanel.metaElapsed', { sec: (elapsedMs.value / 1000).toFixed(1) }))
  }
  if (truncated.value) parts.push(t('pages.aiPanel.metaTruncated'))
  return parts.join(' · ')
})

/** 能否发起 */
const canRun = computed(() => sql.value.trim().length > 0 && model.value.length > 0)

/**
 * 发起优化。
 */
async function runTask(): Promise<void> {
  await run({
    tool: 'sqlOptimize',
    platform: platform.value,
    model: model.value,
    text: sql.value,
    context: schema.value,
  })
}

/**
 * 复制文本到剪贴板。
 * @param text 待复制内容
 */
async function copy(text: string): Promise<void> {
  await navigator.clipboard.writeText(text)
  ElMessage.success(t('pages.aiPanel.copied'))
}

/**
 * 清空输入并复位结果。
 */
function clear(): void {
  sql.value = ''
  schema.value = ''
  reset()
}

/**
 * 取严重级别的本地化名称。
 * @param severity `high` / `medium` / `low`
 */
function severityLabel(severity: string): string {
  return t(`pages.aiPanel.severity.${severity}`)
}
</script>

<template>
  <div class="page">
    <AiPanel
      :title="t('pages.aiSqlOptimize.title')"
      :subtitle="t('pages.aiSqlOptimize.subtitle')"
      :running="running"
      :can-run="canRun"
      :raw="raw"
      :structured="!!parsed?.structured"
      :error-code="errorCode"
      :error-detail="errorDetail"
      :meta="meta"
      :empty-hint="t('pages.aiSqlOptimize.subtitle')"
      @run="runTask"
      @stop="stop"
    >
      <el-card shadow="never" class="panel">
        <template #header>
          <div class="bar">
            <span class="panel-title">{{ t('pages.aiSqlOptimize.sqlLabel') }}</span>
            <el-button size="small" text :icon="Delete" @click="clear">{{ t('pages.aiPanel.clear') }}</el-button>
          </div>
        </template>

        <div class="code-wrap">
          <CodeEditor v-model="sql" language="sql" :placeholder="t('pages.aiSqlOptimize.sqlPlaceholder')" />
        </div>

        <div class="schema-head">{{ t('pages.aiSqlOptimize.schemaLabel') }}</div>
        <div class="code-wrap code-wrap-sm">
          <CodeEditor
            v-model="schema"
            language="sql"
            :placeholder="t('pages.aiSqlOptimize.schemaPlaceholder')"
          />
        </div>
      </el-card>

      <template #result>
        <div class="result">
          <div v-if="parsed?.value.summary" class="summary">
            <span class="summary-label">{{ t('pages.aiSqlOptimize.summaryLabel') }}</span>
            <span>{{ parsed.value.summary }}</span>
          </div>

          <div class="block-title">{{ t('pages.aiSqlOptimize.issuesTitle') }}</div>
          <div v-if="parsed?.value.issues.length === 0" class="muted">{{ t('pages.aiSqlOptimize.noIssues') }}</div>
          <div v-for="(issue, index) in parsed?.value.issues ?? []" :key="index" class="issue">
            <div class="issue-head">
              <el-tag :type="severityTagType(issue.severity)" size="small" effect="light">
                {{ severityLabel(issue.severity) }}
              </el-tag>
              <span class="issue-title">{{ issue.title }}</span>
            </div>
            <div v-if="issue.detail" class="line">{{ issue.detail }}</div>
            <div v-if="issue.suggestion" class="line line-hint">{{ issue.suggestion }}</div>
          </div>

          <div class="block">
            <div class="block-title">{{ t('pages.aiSqlOptimize.rewrittenTitle') }}</div>
            <div v-if="!parsed?.value.rewrittenSql" class="muted">{{ t('pages.aiSqlOptimize.noRewrite') }}</div>
            <div v-else class="sql-block">
              <div class="sql-head">
                <el-button size="small" text type="primary" :icon="CopyDocument" @click="copy(parsed.value.rewrittenSql)">
                  {{ t('pages.aiSqlOptimize.copySql') }}
                </el-button>
              </div>
              <pre class="sql">{{ parsed.value.rewrittenSql }}</pre>
            </div>
          </div>

          <div class="block">
            <div class="block-title">{{ t('pages.aiSqlOptimize.indexesTitle') }}</div>
            <div v-if="!(parsed?.value.indexes.length)" class="muted">{{ t('pages.aiSqlOptimize.noIndexes') }}</div>
            <el-table v-else :data="parsed.value.indexes" size="small" border class="table">
              <el-table-column prop="table" :label="t('pages.aiSqlOptimize.indexTable')" width="160">
                <template #default="{ row }">
                  <code class="mono">{{ row.table }}</code>
                </template>
              </el-table-column>
              <el-table-column :label="t('pages.aiSqlOptimize.indexColumns')" min-width="200">
                <template #default="{ row }">
                  <code class="mono">{{ row.columns.join(', ') }}</code>
                </template>
              </el-table-column>
              <el-table-column prop="type" :label="t('pages.aiSqlOptimize.indexType')" width="110" />
              <el-table-column prop="reason" :label="t('pages.aiSqlOptimize.indexReason')" min-width="220" />
            </el-table>
          </div>

          <div v-if="parsed?.value.risks.length" class="block">
            <div class="block-title">{{ t('pages.aiSqlOptimize.risksTitle') }}</div>
            <ul class="tail-list">
              <li v-for="(item, index) in parsed.value.risks" :key="index">{{ item }}</li>
            </ul>
          </div>
        </div>
      </template>
    </AiPanel>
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
  min-height: 0;

  :deep(.el-card__body) {
    padding: 12px 16px;
  }
}

.bar {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.panel-title {
  font-weight: 600;
}

.code-wrap {
  height: 220px;
  min-height: 0;
}

.code-wrap-sm {
  height: 160px;
}

.schema-head {
  margin: var(--ydl-space-3) 0 var(--ydl-space-2);
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.result {
  display: flex;
  flex-direction: column;
  gap: var(--ydl-space-3);
}

.summary {
  display: flex;
  gap: var(--ydl-space-2);
  padding: var(--ydl-space-2) var(--ydl-space-3);
  border-left: 2px solid var(--el-color-primary-light-5);
  background: var(--ydl-surface);
  border-radius: 4px;
  font-size: var(--ydl-font-sm);
  color: var(--el-text-color-regular);
  line-height: 1.6;
}

.summary-label {
  flex: none;
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.block {
  display: flex;
  flex-direction: column;
  gap: var(--ydl-space-2);
}

.block-title {
  font-size: var(--ydl-font-sm);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.muted {
  font-size: var(--ydl-font-sm);
  color: var(--el-text-color-secondary);
}

.issue {
  display: flex;
  flex-direction: column;
  gap: 6px;
  padding: var(--ydl-space-3);
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--el-bg-color);
}

.issue-head {
  display: flex;
  align-items: center;
  gap: var(--ydl-space-2);
  flex-wrap: wrap;
}

.issue-title {
  font-size: var(--ydl-font-sm);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.line {
  font-size: var(--ydl-font-sm);
  line-height: 1.65;
  color: var(--el-text-color-regular);
  white-space: pre-wrap;
  word-break: break-word;
}

.line-hint {
  color: var(--el-text-color-secondary);
}

.sql-block {
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 4px;
  overflow: hidden;
}

.sql-head {
  display: flex;
  justify-content: flex-end;
  padding: 2px var(--ydl-space-2);
  background: var(--el-fill-color-light);
}

.sql {
  margin: 0;
  padding: var(--ydl-space-2);
  max-height: 300px;
  overflow: auto;
  font-family: var(--ydl-font-mono);
  font-size: var(--ydl-font-xs);
  line-height: 1.6;
  white-space: pre;
  color: var(--el-text-color-regular);
}

.table {
  width: 100%;
}

.mono {
  font-family: var(--ydl-font-mono);
  font-size: var(--ydl-font-xs);
}

.tail-list {
  margin: 0;
  padding-left: 18px;
  font-size: var(--ydl-font-sm);
  line-height: 1.7;
  color: var(--el-text-color-regular);
}
</style>
