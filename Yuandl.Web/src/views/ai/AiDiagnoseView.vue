<!--
  工具：AI 报错诊断（菜单：AI 助手）
  路由：/ai/diagnose
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：@/api/messages
-->

<script setup lang="ts">
/**
 * AI 报错诊断（P4，方案 §5.3）。
 *
 * 输入：异常栈（必填）+ 相关代码 / 日志（可选）。
 * 输出：按概率排序的根因候选（依据 / 验证 / 修复）+ 排查步骤 + 修复示例。
 *
 * 🔴 **支持多轮追问**：追问时把「上一轮的问题与回答」当历史一起送上去
 * （宿主只取最近 8 条），模型才知道"别的办法"是在问什么。
 * 追问记录单独列出来，避免只看到最新一条回答时前后文丢失。
 */

import CodeEditor from '@/components/CodeEditor.vue'
import AiPanel from '@/components/ai/AiPanel.vue'
import { useAiModel, useAiTask } from '@/composables/useAiTask'
import { normalizeDiagnose, severityTagType } from '@/utils/aiFormatters'
import type { AiDonePayload } from '@/api/messages'
import type { AiHistoryMessage } from '@/types/host'
import { CopyDocument, Delete } from '@element-plus/icons-vue'

defineOptions({ name: 'ai-diagnose' })

const { t } = useI18n()

/** 异常栈 / 错误日志 */
const errorText = ref('')
/** 相关代码 / 日志 */
const context = ref('')
/** 追问输入框 */
const followUp = ref('')

/** 最近一次"这一轮是追问"的标记（收尾时用它决定要不要写进记录） */
let pendingQuestion = ''
/** 送给模型的历史（一问一答各一条） */
const history = ref<AiHistoryMessage[]>([])
/** 页面上展示的追问记录 */
const qa = ref<Array<{ question: string; answer: string }>>([])

const { running, raw, elapsedMs, truncated, errorCode, errorDetail, run, stop, reset } = useAiTask(
  (payload: AiDonePayload) => {
    if (!pendingQuestion) return
    qa.value.push({ question: pendingQuestion, answer: payload.content })
    history.value.push(
      { role: 'user', content: pendingQuestion },
      { role: 'assistant', content: payload.content },
    )
    pendingQuestion = ''
  },
)
const { platform, model } = useAiModel()

/** 结构化结果；生成中不解析 */
const parsed = computed(() => (running.value ? null : normalizeDiagnose(raw.value)))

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
const canRun = computed(() => errorText.value.trim().length > 0 && model.value.length > 0)
/** 能否追问：得先有结果，且不是在生成中 */
const canAsk = computed(() => !running.value && followUp.value.trim().length > 0 && parsed.value !== null)

/**
 * 首次诊断。
 */
async function runTask(): Promise<void> {
  pendingQuestion = ''
  history.value = []
  qa.value = []
  await run({
    tool: 'diagnose',
    platform: platform.value,
    model: model.value,
    text: errorText.value,
    context: context.value,
  })
}

/**
 * 追问：把历史与本次问题一起送上，仍是同一个工具与提示词。
 */
async function ask(): Promise<void> {
  const question = followUp.value.trim()
  if (!question) return
  pendingQuestion = question
  followUp.value = ''
  await run({
    tool: 'diagnose',
    platform: platform.value,
    model: model.value,
    text: errorText.value,
    context: context.value,
    followUp: question,
    history: [...history.value],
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
 * 清空全部输入与追问记录。
 */
function clear(): void {
  errorText.value = ''
  context.value = ''
  followUp.value = ''
  history.value = []
  qa.value = []
  pendingQuestion = ''
  reset()
}

/**
 * 取概率级别的本地化名称。
 * @param level `high` / `medium` / `low`
 */
function probabilityLabel(level: string): string {
  return t(`pages.aiPanel.severity.${level}`)
}
</script>

<template>
  <div class="page">
    <AiPanel
      :title="t('pages.aiDiagnose.title')"
      :subtitle="t('pages.aiDiagnose.subtitle')"
      :running="running"
      :can-run="canRun"
      :raw="raw"
      :structured="!!parsed?.structured"
      :error-code="errorCode"
      :error-detail="errorDetail"
      :meta="meta"
      :empty-hint="t('pages.aiDiagnose.subtitle')"
      @run="runTask"
      @stop="stop"
    >
      <el-card shadow="never" class="panel">
        <template #header>
          <div class="bar">
            <span class="panel-title">{{ t('pages.aiDiagnose.errorLabel') }}</span>
            <el-button size="small" text :icon="Delete" @click="clear">{{ t('pages.aiPanel.clear') }}</el-button>
          </div>
        </template>

        <div class="code-wrap">
          <CodeEditor
            v-model="errorText"
            :language="null"
            :placeholder="t('pages.aiDiagnose.errorPlaceholder')"
          />
        </div>

        <div class="context-head">{{ t('pages.aiDiagnose.contextLabel') }}</div>
        <el-input
          v-model="context"
          type="textarea"
          :rows="3"
          resize="none"
          :placeholder="t('pages.aiDiagnose.contextPlaceholder')"
        />
      </el-card>

      <template #result>
        <div class="result">
          <div v-if="parsed?.value.summary" class="summary">
            <span class="summary-label">{{ t('pages.aiDiagnose.summaryLabel') }}</span>
            <span>{{ parsed.value.summary }}</span>
          </div>

          <div class="block-title">{{ t('pages.aiDiagnose.causesTitle') }}</div>
          <div v-if="parsed?.value.causes.length === 0" class="muted">{{ t('pages.aiDiagnose.noCauses') }}</div>

          <div
            v-for="(cause, index) in parsed?.value.causes ?? []"
            :key="index"
            class="cause"
          >
            <div class="cause-head">
              <el-tag :type="severityTagType(cause.probability)" size="small" effect="light">
                {{ t('pages.aiDiagnose.probability') }}: {{ probabilityLabel(cause.probability) }}
              </el-tag>
              <span class="cause-title">{{ cause.title }}</span>
            </div>
            <div v-if="cause.reason" class="line">
              <span class="lab">{{ t('pages.aiDiagnose.reasonLabel') }}</span>{{ cause.reason }}
            </div>
            <div v-if="cause.verify" class="line">
              <span class="lab">{{ t('pages.aiDiagnose.verifyLabel') }}</span>{{ cause.verify }}
            </div>
            <div v-if="cause.fix" class="line">
              <span class="lab">{{ t('pages.aiDiagnose.fixLabel') }}</span>{{ cause.fix }}
            </div>
          </div>

          <div v-if="parsed?.value.nextSteps.length" class="block">
            <div class="block-title">{{ t('pages.aiDiagnose.nextSteps') }}</div>
            <ol class="tail-list">
              <li v-for="(item, index) in parsed.value.nextSteps" :key="index">{{ item }}</li>
            </ol>
          </div>

          <div v-if="parsed?.value.patch" class="patch-block">
            <div class="patch-head">
              <span>{{ t('pages.aiDiagnose.patchLabel') }}</span>
              <el-button size="small" text type="primary" :icon="CopyDocument" @click="copy(parsed.value.patch)">
                {{ t('pages.aiDiagnose.copyPatch') }}
              </el-button>
            </div>
            <pre class="patch">{{ parsed.value.patch }}</pre>
          </div>

          <!-- 追问 -->
          <div class="ask-block">
            <div class="block-title">{{ t('pages.aiDiagnose.followUpLabel') }}</div>
            <div class="ask-row">
              <el-input
                v-model="followUp"
                type="textarea"
                :rows="2"
                resize="none"
                :placeholder="t('pages.aiDiagnose.followUpPlaceholder')"
                @keydown.ctrl.enter.prevent="ask"
              />
              <el-button type="primary" size="small" :disabled="!canAsk" :loading="running" @click="ask">
                {{ t('pages.aiDiagnose.ask') }}
              </el-button>
            </div>
          </div>

          <div v-if="qa.length" class="block">
            <div class="block-title">{{ t('pages.aiDiagnose.qaTitle') }}</div>
            <div v-for="(item, index) in qa" :key="index" class="qa-item">
              <div class="qa-q">{{ item.question }}</div>
              <pre class="qa-a">{{ item.answer }}</pre>
            </div>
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
  height: 240px;
  min-height: 0;
}

.context-head {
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

.block-title {
  font-size: var(--ydl-font-sm);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.muted {
  font-size: var(--ydl-font-sm);
  color: var(--el-text-color-secondary);
}

.cause {
  display: flex;
  flex-direction: column;
  gap: 6px;
  padding: var(--ydl-space-3);
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--el-bg-color);
}

.cause-head {
  display: flex;
  align-items: center;
  gap: var(--ydl-space-2);
  flex-wrap: wrap;
}

.cause-title {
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

.lab {
  display: inline-block;
  margin-right: 6px;
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.block {
  display: flex;
  flex-direction: column;
  gap: var(--ydl-space-2);
}

.tail-list {
  margin: 0;
  padding-left: 20px;
  font-size: var(--ydl-font-sm);
  line-height: 1.7;
  color: var(--el-text-color-regular);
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
  padding: 2px var(--ydl-space-2);
  background: var(--el-fill-color-light);
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.patch {
  margin: 0;
  padding: var(--ydl-space-2);
  max-height: 240px;
  overflow: auto;
  font-family: var(--ydl-font-mono);
  font-size: var(--ydl-font-xs);
  line-height: 1.6;
  white-space: pre;
  color: var(--el-text-color-regular);
}

.ask-block {
  display: flex;
  flex-direction: column;
  gap: var(--ydl-space-2);
  padding-top: var(--ydl-space-2);
  border-top: 1px dashed var(--el-border-color-lighter);
}

.ask-row {
  display: flex;
  align-items: flex-end;
  gap: var(--ydl-space-2);
}

.qa-item {
  display: flex;
  flex-direction: column;
  gap: 4px;
  padding: var(--ydl-space-2) var(--ydl-space-3);
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--el-bg-color);
}

.qa-q {
  font-size: var(--ydl-font-sm);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.qa-a {
  margin: 0;
  max-height: 220px;
  overflow: auto;
  font-family: var(--ydl-font-mono);
  font-size: var(--ydl-font-xs);
  line-height: 1.6;
  white-space: pre-wrap;
  word-break: break-word;
  color: var(--el-text-color-regular);
}
</style>
