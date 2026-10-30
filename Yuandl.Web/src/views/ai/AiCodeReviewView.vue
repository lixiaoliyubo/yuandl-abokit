<script setup lang="ts">
/**
 * AI 代码审查（P0，方案 §5.3）。
 *
 * 输入：diff 或整段代码 + 可选上下文 / 语言提示。
 * 输出：按严重级别分组的问题列表（原因 + 建议 + 可复制补丁）。
 *
 * 🔴 **只读**：本页不写文件、不应用补丁 —— 审查结果由人决定怎么用。
 * 解析走 `normalizeReview`，模型没按结构返回时降级为原始文本（外壳负责展示）。
 */
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import CodeEditor from '@/components/CodeEditor.vue'
import AiPanel from '@/components/ai/AiPanel.vue'
import { useAiModel, useAiTask } from '@/composables/useAiTask'
import { REVIEW_SEVERITIES, normalizeReview, severityTagType } from '@/utils/aiFormatters'
import { CopyDocument, Delete } from '@element-plus/icons-vue'

defineOptions({ name: 'ai-code-review' })

const { t } = useI18n()

/** 待审查内容（diff 或整段代码） */
const code = ref('')
/** 附加上下文（调用方 / 类型定义 / 报错） */
const context = ref('')
/** 语言提示（空串 = 自动识别，只作为文字提示交给模型） */
const language = ref('')

/** 可选语言提示（值即送给模型的文字，保持英文原名） */
const LANGUAGE_OPTIONS = [
  'TypeScript',
  'JavaScript',
  'C#',
  'Java',
  'Go',
  'Rust',
  'Python',
  'SQL',
  'PHP',
]

const { running, raw, elapsedMs, truncated, errorCode, errorDetail, run: startTask, stop, reset } =
  useAiTask()
const { platform, model } = useAiModel()

/** 结构化结果；生成中不做解析（半截 JSON 必然失败，白耗 CPU） */
const parsed = computed(() => (running.value ? null : normalizeReview(raw.value)))

/** 按严重级别分组（只保留有内容的组，顺序 = 从严重到轻微） */
const groups = computed(() =>
  REVIEW_SEVERITIES.map((severity) => ({
    severity,
    items: parsed.value?.value.issues.filter((issue) => issue.severity === severity) ?? [],
  })).filter((group) => group.items.length > 0),
)

/** 结果区状态文字：耗时 / 截断提示 */
const meta = computed(() => {
  if (!parsed.value) return ''
  const parts: string[] = []
  if (elapsedMs.value > 0) {
    parts.push(t('pages.aiPanel.metaElapsed', { sec: (elapsedMs.value / 1000).toFixed(1) }))
  }
  if (truncated.value) parts.push(t('pages.aiPanel.metaTruncated'))
  return parts.join(' · ')
})

/** 能否发起：有代码且选了模型 */
const canRun = computed(() => code.value.trim().length > 0 && model.value.length > 0)

/**
 * 发起审查。
 */
async function run(): Promise<void> {
  await startTask({
    tool: 'codeReview',
    platform: platform.value,
    model: model.value,
    text: code.value,
    context: context.value,
    language: language.value,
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
 * 清空全部输入（结果由下一次生成覆盖）。
 */
function clear(): void {
  code.value = ''
  context.value = ''
  reset()
}

/**
 * 取某个严重级别的本地化名称。
 * @param severity 级别码
 */
function severityLabel(severity: string): string {
  return t(`pages.aiPanel.severity.${severity}`)
}
</script>

<template>
  <div class="page">
    <AiPanel
      :title="t('pages.aiCodeReview.title')"
      :subtitle="t('pages.aiCodeReview.subtitle')"
      :running="running"
      :can-run="canRun"
      :raw="raw"
      :structured="!!parsed?.structured"
      :error-code="errorCode"
      :error-detail="errorDetail"
      :meta="meta"
      :empty-hint="t('pages.aiCodeReview.subtitle')"
      @run="run"
      @stop="stop"
    >
      <!-- 输入区 -->
      <el-card shadow="never" class="panel">
        <template #header>
          <div class="bar">
            <span class="panel-title">{{ t('pages.aiCodeReview.codeLabel') }}</span>
            <div class="bar-right">
              <el-select v-model="language" size="small" class="lang-select">
                <el-option :value="''" :label="t('pages.aiCodeReview.languageAuto')" />
                <el-option v-for="item in LANGUAGE_OPTIONS" :key="item" :value="item" :label="item" />
              </el-select>
              <el-button size="small" text :icon="Delete" @click="clear">{{ t('pages.aiPanel.clear') }}</el-button>
            </div>
          </div>
        </template>

        <div class="code-wrap">
          <CodeEditor
            v-model="code"
            :language="null"
            :placeholder="t('pages.aiCodeReview.codePlaceholder')"
          />
        </div>

        <div class="context-head">{{ t('pages.aiCodeReview.contextLabel') }}</div>
        <el-input
          v-model="context"
          type="textarea"
          :rows="3"
          resize="none"
          :placeholder="t('pages.aiCodeReview.contextPlaceholder')"
        />
      </el-card>

      <!-- 结果区（结构化） -->
      <template #result>
        <div class="result">
          <div v-if="parsed?.value.summary" class="summary">
            <span class="summary-label">{{ t('pages.aiCodeReview.summaryLabel') }}</span>
            <span>{{ parsed.value.summary }}</span>
          </div>

          <div class="issues-title">
            {{ t('pages.aiCodeReview.issuesTitle') }}
          </div>

          <div v-if="groups.length === 0" class="muted">{{ t('pages.aiCodeReview.noIssues') }}</div>

          <div v-for="group in groups" :key="group.severity" class="group">
            <div class="group-head">
              <el-tag :type="severityTagType(group.severity)" size="small" effect="light">
                {{ severityLabel(group.severity) }}
              </el-tag>
              <span class="group-count">{{ group.items.length }}</span>
            </div>

            <div v-for="(issue, index) in group.items" :key="`${group.severity}-${index}`" class="issue">
              <div class="issue-head">
                <span class="issue-title">{{ issue.title }}</span>
                <span v-if="issue.location" class="issue-loc">{{ issue.location }}</span>
              </div>
              <div v-if="issue.detail" class="line">
                <span class="lab">{{ t('pages.aiCodeReview.detailLabel') }}</span>{{ issue.detail }}
              </div>
              <div v-if="issue.suggestion" class="line">
                <span class="lab">{{ t('pages.aiCodeReview.suggestionLabel') }}</span>{{ issue.suggestion }}
              </div>
              <div v-if="issue.patch" class="patch-block">
                <div class="patch-head">
                  <span>{{ t('pages.aiCodeReview.patchLabel') }}</span>
                  <el-button size="small" text type="primary" :icon="CopyDocument" @click="copy(issue.patch)">
                    {{ t('pages.aiCodeReview.copyPatch') }}
                  </el-button>
                </div>
                <pre class="patch">{{ issue.patch }}</pre>
              </div>
            </div>
          </div>

          <div v-if="parsed?.value.positives.length" class="tail-block">
            <div class="tail-title">{{ t('pages.aiCodeReview.positives') }}</div>
            <ul class="tail-list">
              <li v-for="(item, index) in parsed.value.positives" :key="index">{{ item }}</li>
            </ul>
          </div>

          <div v-if="parsed?.value.nextSteps.length" class="tail-block">
            <div class="tail-title">{{ t('pages.aiCodeReview.nextSteps') }}</div>
            <ul class="tail-list">
              <li v-for="(item, index) in parsed.value.nextSteps" :key="index">{{ item }}</li>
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
  gap: var(--yd-space-3);
}

.bar-right {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
}

.panel-title {
  font-weight: 600;
}

.lang-select {
  width: 140px;
}

.code-wrap {
  height: 260px;
  min-height: 0;
}

.context-head {
  margin: var(--yd-space-3) 0 var(--yd-space-2);
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.result {
  display: flex;
  flex-direction: column;
  gap: var(--yd-space-3);
}

.summary {
  display: flex;
  gap: var(--yd-space-2);
  padding: var(--yd-space-2) var(--yd-space-3);
  border-left: 2px solid var(--el-color-primary-light-5);
  background: var(--el-fill-color-blank);
  border-radius: 4px;
  font-size: var(--yd-font-sm);
  color: var(--el-text-color-regular);
  line-height: 1.6;
}

.summary-label {
  flex: none;
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.issues-title {
  font-size: var(--yd-font-sm);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.muted {
  font-size: var(--yd-font-sm);
  color: var(--el-text-color-secondary);
}

.group {
  display: flex;
  flex-direction: column;
  gap: var(--yd-space-2);
}

.group-head {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
}

.group-count {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.issue {
  display: flex;
  flex-direction: column;
  gap: 6px;
  padding: var(--yd-space-3);
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--el-bg-color);
}

.issue-head {
  display: flex;
  align-items: baseline;
  gap: var(--yd-space-2);
  flex-wrap: wrap;
}

.issue-title {
  font-size: var(--yd-font-sm);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.issue-loc {
  font-family: var(--yd-font-mono);
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.line {
  font-size: var(--yd-font-sm);
  line-height: 1.65;
  color: var(--el-text-color-regular);
  white-space: pre-wrap;
  word-break: break-word;
}

.lab {
  display: inline-block;
  margin-right: 6px;
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.patch-block {
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 4px;
  overflow: hidden;
}

.patch-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 2px var(--yd-space-2);
  background: var(--el-fill-color-light);
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.patch {
  margin: 0;
  padding: var(--yd-space-2);
  max-height: 260px;
  overflow: auto;
  font-family: var(--yd-font-mono);
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  white-space: pre;
  color: var(--el-text-color-regular);
}

.tail-block {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.tail-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.tail-list {
  margin: 0;
  padding-left: 18px;
  font-size: var(--yd-font-sm);
  line-height: 1.7;
  color: var(--el-text-color-regular);
}
</style>
