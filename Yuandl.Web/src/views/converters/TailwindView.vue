<script setup lang="ts">
/**
 * Tailwind ↔ CSS 互转 —— 纯前端，双向转换逻辑全在 `utils/tailwindMap.ts`。
 *
 * 页面只负责：方向切换、输入输出展示、以及把「没转成功的东西」原样摊给用户看
 * —— 未识别类名 / 未转换声明都属于需要用户自己决定的场景，不能悄悄丢掉。
 */
import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import CodeEditor from '@/components/CodeEditor.vue'
import { cssToTailwind, tailwindToCss } from '@/utils/tailwindMap'
import type { UnmatchedDeclaration } from '@/utils/tailwindMap'
import type { CodeLanguage } from '@/utils/codeLanguages'
import { CopyDocument, Delete, Document } from '@element-plus/icons-vue'

defineOptions({ name: 'converters-tailwind' })

const { t } = useI18n()

/** 转换方向 */
type Direction = 'to-css' | 'to-classes'
/** 反向输出格式 */
type OutputFormat = 'grouped' | 'single'

const direction = ref<Direction>('to-css')
const format = ref<OutputFormat>('grouped')
const input = ref('')

/** 示例类名串（含变体与任意值，演示覆盖范围） */
const SAMPLE_CLASSES =
  'flex items-center justify-between gap-3 rounded-lg border border-gray-200 bg-white px-4 py-2 text-sm font-medium text-gray-700 shadow-sm hover:bg-gray-50 md:px-6'

/** 示例 CSS（含标准档位与非标准值，演示反向的两种输出） */
const SAMPLE_CSS = `.card {
  display: flex;
  align-items: center;
  gap: 0.75rem;
  padding: 1rem;
  border: 1px solid #e5e7eb;
  border-radius: 0.5rem;
  background: #fff;
  color: #374151;
  font-size: 0.875rem;
  font-weight: 500;
  width: 320px;
}`

/** 正向结果（类名 → CSS） */
const forward = computed(() => tailwindToCss(input.value))
/** 反向结果（CSS → 类名） */
const reverse = computed(() => cssToTailwind(input.value))

/** 分组标识 → 词条后缀（与 utils/tailwindMap 的 groupOf 输出一一对应） */
const GROUP_SUFFIX: Record<string, string> = {
  'layout': 'Layout',
  'flex-grid': 'FlexGrid',
  'spacing': 'Spacing',
  'sizing': 'Sizing',
  'typography': 'Typography',
  'background-border': 'BackgroundBorder',
  'effects': 'Effects',
  'other': 'Other',
}

/** 输出文本：类名模式按格式拼装，CSS 模式直接用生成块 */
const output = computed(() => {
  if (direction.value === 'to-css') return forward.value.css
  const groups = reverse.value.groups
  if (format.value === 'single') return groups.flatMap((group) => group.classes).join(' ')
  return groups
    .map((group) => `/* ${t(`pages.tailwind.group${GROUP_SUFFIX[group.group] ?? 'Other'}`)} */\n${group.classes.join(' ')}`)
    .join('\n\n')
})

/** 未识别类名（仅正向） */
const unknown = computed(() => (direction.value === 'to-css' ? forward.value.unknown : []))
/** 未转换声明（仅反向） */
const unmatched = computed<UnmatchedDeclaration[]>(() => (direction.value === 'to-classes' ? reverse.value.unmatched : []))

/** 输入框语言：类名串当纯文本，CSS 用 css 高亮 */
const inputLanguage = computed<CodeLanguage | null>(() => (direction.value === 'to-css' ? null : 'css'))
/** 输出框语言 */
const outputLanguage = computed<CodeLanguage | null>(() => (direction.value === 'to-css' ? 'css' : null))

/** 切方向时清空输入：类名和 CSS 的内容互不通用，留着只会误导 */
watch(direction, () => {
  input.value = ''
})

/** 载入与当前方向匹配的示例 */
function loadSample(): void {
  input.value = direction.value === 'to-css' ? SAMPLE_CLASSES : SAMPLE_CSS
}

/** 复制输出到剪贴板 */
async function copyOutput(): Promise<void> {
  if (!output.value) return
  try {
    await navigator.clipboard.writeText(output.value)
    ElMessage.success(t('pages.tailwind.copied'))
  } catch (error) {
    ElMessage.error(t('pages.tailwind.copyFailed', { msg: error instanceof Error ? error.message : String(error) }))
  }
}
</script>

<template>
  <div class="tailwind-page">
    <el-card shadow="never" class="bar">
      <div class="bar-row">
        <el-radio-group v-model="direction" size="small">
          <el-radio-button value="to-css">{{ t('pages.tailwind.toCss') }}</el-radio-button>
          <el-radio-button value="to-classes">{{ t('pages.tailwind.toClasses') }}</el-radio-button>
        </el-radio-group>

        <el-radio-group v-if="direction === 'to-classes'" v-model="format" size="small">
          <el-radio-button value="grouped">{{ t('pages.tailwind.formatGrouped') }}</el-radio-button>
          <el-radio-button value="single">{{ t('pages.tailwind.formatSingle') }}</el-radio-button>
        </el-radio-group>

        <div class="bar-actions">
          <el-button :icon="Document" @click="loadSample">{{ t('pages.tailwind.sample') }}</el-button>
          <el-button :disabled="!input" :icon="Delete" @click="input = ''">{{ t('pages.tailwind.clear') }}</el-button>
        </div>
      </div>
    </el-card>

    <div class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">
              {{ direction === 'to-css' ? t('pages.tailwind.inputClass') : t('pages.tailwind.inputCss') }}
            </span>
            <el-tag v-if="input" size="small" effect="plain">{{ input.length }}</el-tag>
          </div>
        </template>
        <div class="editor">
          <CodeEditor
            v-model="input"
            :language="inputLanguage"
            :placeholder="direction === 'to-css' ? t('pages.tailwind.classPlaceholder') : t('pages.tailwind.cssPlaceholder')"
          />
        </div>
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">
              {{ direction === 'to-css' ? t('pages.tailwind.outputCss') : t('pages.tailwind.outputClasses') }}
            </span>
            <el-button size="small" text :disabled="!output" :icon="CopyDocument" @click="copyOutput">
              {{ t('pages.tailwind.copy') }}
            </el-button>
          </div>
        </template>
        <div class="editor">
          <CodeEditor
            :model-value="output"
            :language="outputLanguage"
            readonly
            :placeholder="t('pages.tailwind.emptyHint')"
          />
        </div>
      </el-card>
    </div>

    <el-card v-if="unknown.length || unmatched.length" shadow="never" class="issues">
      <div v-if="unknown.length" class="issue-block">
        <div class="issue-title">{{ t('pages.tailwind.unknownTitle', { count: unknown.length }) }}</div>
        <div class="issue-tags">
          <el-tag v-for="item in unknown" :key="item" type="warning" size="small" effect="plain">
            {{ item }}
          </el-tag>
        </div>
        <p class="issue-hint">{{ t('pages.tailwind.unknownHint') }}</p>
      </div>

      <div v-if="unmatched.length" class="issue-block">
        <div class="issue-title">{{ t('pages.tailwind.unmatchedTitle', { count: unmatched.length }) }}</div>
        <div class="issue-tags">
          <el-tag v-for="item in unmatched" :key="`${item.prop}:${item.value}`" type="info" size="small" effect="plain">
            {{ item.prop }}: {{ item.value }}
          </el-tag>
        </div>
        <p class="issue-hint">{{ t('pages.tailwind.unmatchedHint') }}</p>
      </div>
    </el-card>

    <div class="note">
      <span class="note-title">{{ t('pages.tailwind.noteTitle') }}</span>
      <ul class="note-list">
        <li>{{ t('pages.tailwind.noteArbitrary') }}</li>
        <li>{{ t('pages.tailwind.noteVariant') }}</li>
        <li>{{ t('pages.tailwind.noteReverse') }}</li>
      </ul>
    </div>
  </div>
</template>

<style scoped lang="scss">
.tailwind-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.bar {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 12px 16px;
  }
}

.bar-row {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 10px 16px;
}

.bar-actions {
  display: flex;
  gap: 8px;
  margin-left: auto;
}

.panes {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 16px;
  flex: 1;
  min-height: 0;
}

.pane {
  display: flex;
  flex-direction: column;
  min-height: 0;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
  }
}

.pane-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  min-height: 24px;
}

.pane-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.editor {
  flex: 1;
  min-height: 0;
}

.issues {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 12px;
    padding: 12px 16px;
  }
}

.issue-block {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.issue-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.issue-tags {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
}

.issue-hint {
  margin: 0;
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-secondary);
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
