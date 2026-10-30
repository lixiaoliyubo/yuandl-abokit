<script setup lang="ts">
/**
 * AI 工具公共外壳（方案 §5.2）。
 * ---------------------------------------------------------------------------
 * 5 个 AI 页面长得一样：顶部一条「模型 + 动作」工具条，中间是各页自己的输入面板
 * （通过默认插槽塞进来），底部是结果区。差异只在输入字段与结果渲染，故外壳收在这里。
 *
 * 🔴 外壳**不持有**任务状态：发起 / 停止由页面通过 `run` / `stop` 事件驱动，
 *    状态由 `useAiTask()` 维护 —— 否则 5 个页面要各写一遍状态机。
 *
 * 🔴 平台 / 模型选择走 `useAiModel()`（模块级单例）：在审查页选好的模型，
 *    切到 SQL 页仍是它，不必每页重选。
 */
import { computed, onMounted } from 'vue'
import { useI18n } from 'vue-i18n'
import { Refresh, VideoPause, VideoPlay } from '@element-plus/icons-vue'
import { useAiModel } from '@/composables/useAiTask'
import { CHAT_PLATFORMS } from '@/utils/chat'

defineOptions({ name: 'ai-panel' })

const props = withDefaults(
  defineProps<{
    /** 工具名（页面标题） */
    title: string
    /** 一句话说明（工具条下方淡字） */
    subtitle?: string
    /** 是否正在生成 */
    running: boolean
    /** 「生成」是否可点（输入为空时禁用） */
    canRun: boolean
    /** 流式过程中的原始正文 */
    raw: string
    /** 结果是否已按结构渲染（false 时外壳直接显示 raw） */
    structured?: boolean
    /** 稳定错误码 */
    errorCode?: string
    /** 错误详情（上游原文） */
    errorDetail?: string
    /** 结果区右上角的状态文字（耗时 / 输入字数 / 已截断） */
    meta?: string
    /** 结果区空态文案 */
    emptyHint?: string
  }>(),
  {
    subtitle: '',
    structured: false,
    errorCode: '',
    errorDetail: '',
    meta: '',
    emptyHint: '',
  },
)

const emit = defineEmits<{
  /** 点「生成」 */
  run: []
  /** 点「停止」 */
  stop: []
}>()

const { t } = useI18n()
const { platform, model, models, loadingModels, modelError, loadModels } = useAiModel()

/** 错误码 → 词条尾名（未知码统一按上游错误展示） */
const ERROR_TAILS: Record<string, string> = {
  'ai.notConfigured': 'notConfigured',
  'ai.rateLimited': 'rateLimited',
  'ai.contentTooLong': 'contentTooLong',
  'ai.invalidPayload': 'invalidPayload',
}

/** 错误提示正文（词条 + 可选上游原文） */
const errorText = computed(() => {
  if (!props.errorCode) return ''
  const tail = ERROR_TAILS[props.errorCode] ?? 'upstreamError'
  const base = t(`pages.aiPanel.errors.${tail}`)
  return props.errorDetail ? `${base}（${props.errorDetail}）` : base
})

/** 结果区该显示什么：结构化视图 / 原始文本 / 空态 */
const resultMode = computed<'structured' | 'raw' | 'empty'>(() => {
  if (props.running && !props.raw.trim()) return 'empty'
  if (props.structured) return 'structured'
  return props.raw.trim() ? 'raw' : 'empty'
})

onMounted(() => {
  // 5 个页面共享一份模型列表：已经有了就不必每个页面都打一次接口
  if (models.value.length === 0) void loadModels()
})
</script>

<template>
  <div class="ai-shell">
    <!-- 工具条：标题 + 平台/模型 + 动作 -->
    <div class="ai-shell__bar">
      <div class="ai-shell__heading">
        <div class="ai-shell__name">{{ title }}</div>
        <div v-if="subtitle" class="ai-shell__subtitle">{{ subtitle }}</div>
      </div>

      <div class="ai-shell__controls">
        <el-select v-model="platform" size="small" class="ai-shell__platform">
          <el-option v-for="item in CHAT_PLATFORMS" :key="item" :label="item" :value="item" />
        </el-select>
        <el-select
          v-model="model"
          size="small"
          filterable
          allow-create
          default-first-option
          :loading="loadingModels"
          :placeholder="t('pages.aiPanel.modelPlaceholder')"
          class="ai-shell__model"
        >
          <el-option v-for="item in models" :key="item" :label="item" :value="item" />
        </el-select>
        <el-button
          size="small"
          :icon="Refresh"
          :loading="loadingModels"
          :title="t('pages.aiPanel.refreshModels')"
          @click="loadModels"
        />
        <el-button v-if="!running" type="primary" size="small" :disabled="!canRun" :icon="VideoPlay" @click="emit('run')">
          {{ t('pages.aiPanel.run') }}
        </el-button>
        <el-button v-else size="small" :icon="VideoPause" @click="emit('stop')">
          {{ t('pages.aiPanel.stop') }}
        </el-button>
      </div>
    </div>

    <div v-if="modelError" class="ai-shell__model-error">
      {{ t('pages.aiPanel.modelsFailed', { msg: modelError }) }}
    </div>

    <el-alert
      v-if="errorCode"
      type="error"
      :title="errorText"
      :closable="false"
      show-icon
      class="ai-shell__alert"
    />

    <!-- 各页自己的输入面板 -->
    <div class="ai-shell__input">
      <slot />
    </div>

    <!-- 结果区 -->
    <div class="ai-shell__result">
      <div class="ai-shell__result-head">
        <span class="ai-shell__result-title">{{ t('pages.aiPanel.result') }}</span>
        <span class="ai-shell__meta">
          <span v-if="running">{{ t('pages.aiPanel.generating') }}</span>
          <span v-else-if="meta">{{ meta }}</span>
        </span>
      </div>

      <div v-if="resultMode === 'empty'" class="ai-shell__empty">
        {{ running ? t('pages.aiPanel.waiting') : (emptyHint || t('pages.aiPanel.emptyHint')) }}
      </div>
      <slot v-else-if="resultMode === 'structured'" name="result" />
      <pre v-else class="ai-shell__raw">{{ raw }}</pre>
    </div>
  </div>
</template>

<style scoped lang="scss">
.ai-shell {
  display: flex;
  flex-direction: column;
  gap: var(--yd-space-3);
  height: 100%;
  min-height: 0;
  overflow: auto;
}

.ai-shell__bar {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: var(--yd-space-4);
  flex-wrap: wrap;
  padding-bottom: var(--yd-space-2);
  border-bottom: 1px solid var(--el-border-color-lighter);
}

.ai-shell__heading {
  display: flex;
  flex-direction: column;
  gap: 2px;
  min-width: 0;
}

.ai-shell__name {
  font-size: var(--yd-font-lg);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.ai-shell__subtitle {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  line-height: 1.5;
}

.ai-shell__controls {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
  flex-wrap: wrap;
}

.ai-shell__platform {
  width: 130px;
}

.ai-shell__model {
  width: 220px;
}

.ai-shell__model-error {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.ai-shell__input {
  display: flex;
  flex-direction: column;
  gap: var(--yd-space-3);
}

.ai-shell__result {
  display: flex;
  flex-direction: column;
  gap: var(--yd-space-2);
  min-height: 0;
  flex: 1;
  padding: var(--yd-space-3);
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--el-fill-color-lighter);
}

.ai-shell__result-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: var(--yd-space-2);
}

.ai-shell__result-title {
  font-size: var(--yd-font-sm);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.ai-shell__meta {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.ai-shell__empty {
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 120px;
  font-size: var(--yd-font-sm);
  color: var(--el-text-color-placeholder);
  text-align: center;
  padding: var(--yd-space-4);
}

.ai-shell__raw {
  margin: 0;
  flex: 1;
  min-height: 120px;
  max-height: 52vh;
  overflow: auto;
  white-space: pre-wrap;
  word-break: break-word;
  font-family: var(--yd-font-mono);
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-regular);
}

.ai-shell__alert {
  margin: 0;
}
</style>
