<script setup lang="ts">
/**
 * AI 代码解释 / 注释生成（#39，方案 §5.3）。
 *
 * 输入：一段代码 + 可选调用方上下文 / 语言提示。
 * 输出：整体说明、逐段解释、复杂度、风险，以及补全中文注释后的完整代码。
 *
 * 🔴 **注释版代码要能直接替换**：提示词里已要求"只补注释、不改逻辑"，
 * 本页只负责原样展示 + 复制，不做任何格式化（改了就未必还能编译）。
 */
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import CodeEditor from '@/components/CodeEditor.vue'
import AiPanel from '@/components/ai/AiPanel.vue'
import { useAiModel, useAiTask } from '@/composables/useAiTask'
import { normalizeExplain } from '@/utils/aiFormatters'
import { CopyDocument, Delete } from '@element-plus/icons-vue'

defineOptions({ name: 'ai-explain' })

const { t } = useI18n()

/** 待解释的代码 */
const code = ref('')
/** 调用方上下文 */
const context = ref('')
/** 语言提示（空串 = 自动识别） */
const language = ref('')

/** 可选语言提示（值即送给模型的文字） */
const LANGUAGE_OPTIONS = ['TypeScript', 'JavaScript', 'C#', 'Java', 'Go', 'Rust', 'Python', 'SQL', 'PHP']

const { running, raw, elapsedMs, truncated, errorCode, errorDetail, run, stop, reset } = useAiTask()
const { platform, model } = useAiModel()

/** 结构化结果；生成中不解析 */
const parsed = computed(() => (running.value ? null : normalizeExplain(raw.value)))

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
const canRun = computed(() => code.value.trim().length > 0 && model.value.length > 0)

/**
 * 发起解释。
 */
async function runTask(): Promise<void> {
  await run({
    tool: 'explain',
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
 * 清空输入并复位结果。
 */
function clear(): void {
  code.value = ''
  context.value = ''
  reset()
}
</script>

<template>
  <div class="page">
    <AiPanel
      :title="t('pages.aiExplain.title')"
      :subtitle="t('pages.aiExplain.subtitle')"
      :running="running"
      :can-run="canRun"
      :raw="raw"
      :structured="!!parsed?.structured"
      :error-code="errorCode"
      :error-detail="errorDetail"
      :meta="meta"
      :empty-hint="t('pages.aiExplain.subtitle')"
      @run="runTask"
      @stop="stop"
    >
      <el-card shadow="never" class="panel">
        <template #header>
          <div class="bar">
            <span class="panel-title">{{ t('pages.aiExplain.codeLabel') }}</span>
            <div class="bar-right">
              <el-select v-model="language" size="small" class="lang-select">
                <el-option :value="''" :label="t('pages.aiExplain.languageAuto')" />
                <el-option v-for="item in LANGUAGE_OPTIONS" :key="item" :value="item" :label="item" />
              </el-select>
              <el-button size="small" text :icon="Delete" @click="clear">{{ t('pages.aiPanel.clear') }}</el-button>
            </div>
          </div>
        </template>

        <div class="code-wrap">
          <CodeEditor v-model="code" :language="null" :placeholder="t('pages.aiExplain.codePlaceholder')" />
        </div>

        <div class="context-head">{{ t('pages.aiExplain.contextLabel') }}</div>
        <el-input
          v-model="context"
          type="textarea"
          :rows="2"
          resize="none"
          :placeholder="t('pages.aiExplain.contextPlaceholder')"
        />
      </el-card>

      <template #result>
        <div class="result">
          <div v-if="parsed?.value.summary" class="summary">
            <span class="summary-label">{{ t('pages.aiExplain.summaryLabel') }}</span>
            <span>{{ parsed.value.summary }}</span>
          </div>

          <div v-if="parsed?.value.segments.length" class="block">
            <div class="block-title">{{ t('pages.aiExplain.segmentsTitle') }}</div>
            <div v-for="(segment, index) in parsed.value.segments" :key="index" class="segment">
              <div class="segment-head">
                <span class="segment-title">{{ segment.title }}</span>
                <code v-if="segment.lines" class="segment-lines">{{ segment.lines }}</code>
              </div>
              <div class="segment-text">{{ segment.explanation }}</div>
            </div>
          </div>

          <div
            v-if="parsed?.value.complexity.time || parsed?.value.complexity.space || parsed?.value.complexity.note"
            class="block"
          >
            <div class="block-title">{{ t('pages.aiExplain.complexityTitle') }}</div>
            <div class="complexity">
              <span class="chip">
                {{ t('pages.aiExplain.timeLabel') }}：<code>{{ parsed?.value.complexity.time || '—' }}</code>
              </span>
              <span class="chip">
                {{ t('pages.aiExplain.spaceLabel') }}：<code>{{ parsed?.value.complexity.space || '—' }}</code>
              </span>
              <span v-if="parsed?.value.complexity.note" class="note">{{ parsed.value.complexity.note }}</span>
            </div>
          </div>

          <div v-if="parsed?.value.risks.length" class="block">
            <div class="block-title">{{ t('pages.aiExplain.risksTitle') }}</div>
            <ul class="tail-list">
              <li v-for="(item, index) in parsed.value.risks" :key="index">{{ item }}</li>
            </ul>
          </div>

          <div class="block">
            <div class="block-title">{{ t('pages.aiExplain.commentedTitle') }}</div>
            <div v-if="!parsed?.value.commentedCode" class="muted">{{ t('pages.aiExplain.noComments') }}</div>
            <div v-else class="code-block">
              <div class="code-head">
                <el-button size="small" text type="primary" :icon="CopyDocument" @click="copy(parsed.value.commentedCode)">
                  {{ t('pages.aiExplain.copyCode') }}
                </el-button>
              </div>
              <pre class="code">{{ parsed.value.commentedCode }}</pre>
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

.block {
  display: flex;
  flex-direction: column;
  gap: var(--yd-space-2);
}

.block-title {
  font-size: var(--yd-font-sm);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.muted {
  font-size: var(--yd-font-sm);
  color: var(--el-text-color-secondary);
}

.segment {
  display: flex;
  flex-direction: column;
  gap: 4px;
  padding: var(--yd-space-3);
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--el-bg-color);
}

.segment-head {
  display: flex;
  align-items: baseline;
  gap: var(--yd-space-2);
  flex-wrap: wrap;
}

.segment-title {
  font-size: var(--yd-font-sm);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.segment-lines {
  font-family: var(--yd-font-mono);
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.segment-text {
  font-size: var(--yd-font-sm);
  line-height: 1.65;
  color: var(--el-text-color-regular);
  white-space: pre-wrap;
  word-break: break-word;
}

.complexity {
  display: flex;
  align-items: center;
  gap: var(--yd-space-3);
  flex-wrap: wrap;
  font-size: var(--yd-font-sm);
  color: var(--el-text-color-regular);
}

.chip {
  padding: 2px 8px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 4px;
  background: var(--el-fill-color-blank);

  code {
    font-family: var(--yd-font-mono);
  }
}

.note {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.code-block {
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 4px;
  overflow: hidden;
}

.code-head {
  display: flex;
  justify-content: flex-end;
  padding: 2px var(--yd-space-2);
  background: var(--el-fill-color-light);
}

.code {
  margin: 0;
  padding: var(--yd-space-2);
  max-height: 420px;
  overflow: auto;
  font-family: var(--yd-font-mono);
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  white-space: pre;
  color: var(--el-text-color-regular);
}

.tail-list {
  margin: 0;
  padding-left: 18px;
  font-size: var(--yd-font-sm);
  line-height: 1.7;
  color: var(--el-text-color-regular);
}
</style>
