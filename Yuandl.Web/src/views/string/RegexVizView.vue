<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { renderRailroad, RailroadParseError, type RailroadLabels } from '@/utils/railroad'
import { COMMON_PATTERNS } from '@/utils/regexMatch'
import { CopyDocument } from '@element-plus/icons-vue'
defineOptions({ name: "string-regex-viz" });

/**
 * 正则表达式可视化（railroad 语法图）
 * ----------------------------------------------------------------------------
 * 粘贴正则 → 铁路图（输入即渲染）；看不懂别人的正则时一眼看清结构。
 * 解析与布局在 `utils/railroad.ts`（自写解析器，零依赖）。
 * 颜色语义：蓝=连接线，绿=转义类/字符类，橙=锚点，红=否定字符类，虚线=非捕获。
 */

const { t } = useI18n()

const pattern = ref('^(?:https?:\\/\\/)?([\\w-]+\\.)+[a-z]{2,6}(\\/[^?#]*)?(\\?[^#]*)?(#.*)?$')
const errorMsg = ref('')

/**
 * railroad 语义标签的译文 —— 工具函数拿不到 `t()`，由组件显式传入。
 */
const railroadLabels = computed<RailroadLabels>(() => ({
  captureGroup: t('pages.regexViz.railroad.captureGroup'),
  anyChar: t('pages.regexViz.railroad.anyChar'),
  lookbehindPositive: t('pages.regexViz.railroad.lookbehindPositive'),
  lookbehindNegative: t('pages.regexViz.railroad.lookbehindNegative'),
  atomicGroup: t('pages.regexViz.railroad.atomicGroup'),
  namedCapture: t('pages.regexViz.railroad.namedCapture'),
  lookaheadPositive: t('pages.regexViz.railroad.lookaheadPositive'),
  lookaheadNegative: t('pages.regexViz.railroad.lookaheadNegative'),
  nonCapturing: t('pages.regexViz.railroad.nonCapturing'),
  inlineFlags: t('pages.regexViz.railroad.inlineFlags'),
  flaggedGroup: t('pages.regexViz.railroad.flaggedGroup'),
  conditionalGroup: t('pages.regexViz.railroad.conditionalGroup'),
  extendedGroup: t('pages.regexViz.railroad.extendedGroup'),
  defaultFlags: t('pages.regexViz.railroad.defaultFlags'),
}))

/**
 * 可视化布局宽度：短表达式用舒适宽度，长表达式线性放宽（上限 8000）。
 *
 * 🔴 2026-10-27 按 UI/UX 优化方案：原先固定 980，长表达式会被压缩排布
 *    （节点变窄、文字被挤）。现在按长度放宽 → 容器横向滚动，文字保持 12px。
 */
const layoutWidth = computed(() => {
  const len = pattern.value.length
  return Math.min(8000, Math.max(980, len * 26))
})

const layout = computed(() => {
  try {
    const result = renderRailroad(pattern.value, layoutWidth.value, railroadLabels.value)
    errorMsg.value = ''
    return result
  } catch (cause: unknown) {
    errorMsg.value =
      cause instanceof RailroadParseError
        ? t(`pages.regexViz.errors.${cause.key}`, cause.params)
        : formatHostError(cause)
    return null
  }
})

/** 显示缩放（不改变布局，只改显示比例）。 */
const zoom = ref(1)

/** 应用示例。 */
function applyExample(p: { label: string; pattern: string }): void {
  pattern.value = p.pattern
}

/**
 * 「常用正则」按钮的标题词条 slug。
 *
 * 🔴 `COMMON_PATTERNS` 与 `RegexMatchView` 共用，**不改动它**，
 *    所以这里用「下标 → slug」的映射把它的 label 换成词条 key。
 *    顺序必须与 `COMMON_PATTERNS` 一致（18 条）。
 */
const PRESET_SLUGS = [
  'chinese',
  'doubleByte',
  'blankLine',
  'email',
  'url',
  'phone',
  'qq',
  'zipCode',
  'idCard',
  'ipv4',
  'date',
  'positiveInt',
  'negativeInt',
  'integer',
  'nonNegativeInt',
  'nonPositiveInt',
  'positiveFloat',
  'negativeFloat',
] as const

const presets = computed(() =>
  COMMON_PATTERNS.map((p, i) => {
    const slug = PRESET_SLUGS[i]
    return { pattern: p.pattern, label: slug ? t(`pages.regexViz.presets.${slug}`) : p.label }
  }),
)

const hasPattern = computed(() => pattern.value.trim().length > 0)

/** 复制模式。 */
async function copyPattern(): Promise<void> {
  try {
    await navigator.clipboard.writeText(pattern.value)
    ElMessage.success(t('pages.regexViz.copied'))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.regexViz.copyFailed', { msg: formatHostError(cause) }))
  }
}
</script>

<template>
  <div class="regex-viz">
    <el-card shadow="never">
      <div class="input-row">
        <span class="label">{{ t('pages.regexViz.patternLabel') }}</span>
        <el-input
          v-model="pattern"
          class="pattern-input mono"
          :placeholder="t('pages.regexViz.patternPlaceholder')"
          spellcheck="false"
          clearable
        />
        <el-button :disabled="!hasPattern" :icon="CopyDocument" @click="copyPattern">{{ t('pages.regexViz.copy') }}</el-button>
      </div>
      <div class="presets">
        <span class="presets-label">{{ t('pages.regexViz.presetsLabel') }}</span>
        <el-button
          v-for="(p, i) in presets"
          :key="i"
          size="small"
          text
          :title="p.pattern"
          @click="applyExample(p)"
        >
          {{ p.label }}
        </el-button>
      </div>
      <div class="legend">
        <span><i class="dot dot-line" />{{ t('pages.regexViz.legend.connector') }}</span>
        <span><i class="dot dot-escape" />{{ t('pages.regexViz.legend.escape') }}</span>
        <span><i class="dot dot-anchor" />{{ t('pages.regexViz.legend.anchor') }}</span>
        <span><i class="dot dot-neg" />{{ t('pages.regexViz.legend.negated') }}</span>
        <span><i class="dot dot-dash" />{{ t('pages.regexViz.legend.nonCapturing') }}</span>
      </div>
    </el-card>

    <el-alert
      v-if="errorMsg"
      type="warning"
      :closable="false"
      show-icon
      :title="t('pages.regexViz.parseFailed')"
      :description="errorMsg"
    />

    <el-card v-else-if="layout" shadow="never" class="diagram-card">
      <div class="diagram-toolbar">
        <span class="label">{{ t('pages.regexViz.zoom') }}</span>
        <el-radio-group v-model="zoom" size="small">
          <el-radio-button :value="0.75">75%</el-radio-button>
          <el-radio-button :value="1">100%</el-radio-button>
          <el-radio-button :value="1.25">125%</el-radio-button>
          <el-radio-button :value="1.5">150%</el-radio-button>
        </el-radio-group>
      </div>
      <div class="diagram-scroll">
        <svg
          :width="Math.round(layout.width * zoom)"
          :height="Math.round(layout.height * zoom)"
          :viewBox="`0 0 ${layout.width} ${layout.height}`"
        >
          <!-- eslint-disable-next-line vue/no-v-html -->
          <g v-html="layout.svg" />
        </svg>
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.regex-viz {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.input-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  white-space: nowrap;
}

.pattern-input {
  flex: 1;
  min-width: 320px;
}

.presets {
  display: flex;
  align-items: center;
  gap: 2px;
  flex-wrap: wrap;
  margin-top: 6px;
}

.presets-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.legend {
  display: flex;
  gap: 16px;
  flex-wrap: wrap;
  margin-top: 8px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);

  span {
    display: inline-flex;
    align-items: center;
    gap: 5px;
  }
}

.dot {
  width: 18px;
  height: 0;
  border-top: 2px solid var(--el-color-primary);

  &.dot-escape {
    border-color: var(--el-color-success);
  }

  &.dot-anchor {
    border-color: var(--el-color-warning);
  }

  &.dot-neg {
    border-color: var(--el-color-danger);
  }

  &.dot-dash {
    border-top-style: dashed;
  }
}

.mono {
  :deep(input) {
    font-family: Consolas, monospace;
  }
}

.diagram-card {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;
  overflow: auto;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    overflow: auto;
  }
}

/* 缩放控件条：固定在图上方，不随图的横向滚动走 */
.diagram-toolbar {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-shrink: 0;
  padding-bottom: 8px;
}

.diagram-scroll {
  padding: 8px;
  min-width: max-content;
}
</style>
