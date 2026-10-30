<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import type { DropLoadOptions } from '@/directives/dropLoad'
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi, isDomainAvailable } from '@/api/host'
import {
  applyTransform,
  computeStatisticsFromLf,
  computeSelectionFromLf,
  type TextStatistics,
  type TransformOp,
} from '@/utils/stringUtils'
import { CopyDocument, DocumentCopy } from '@element-plus/icons-vue'
defineOptions({ name: "string-utilities" });

/**
 * 字符串工具
 * ----------------------------------------------------------------------------
 * 行为要点：
 * - 20 个命令：14 个大小写/命名转换 + 6 个排序（含「原始字符串」恢复）。
 * - **备份语义**：所有转换都基于「上一次用户输入」（`_textBackup`），而不是上一次转换结果。
 *   所以连点两个转换，第二个仍以原始输入为起点 —— 这里用 `backup` 保存用户输入、转换不更新它。
 * - 统计基于**当前文本框值**（`InputValue`），选择统计基于光标位置（`SelectionStart`）。
 * - 换行在 `<textarea>` 是 LF —— 内部逻辑统一走 LF（`utils/stringUtils.ts` 会转 CRLF 处理），
 *   结果显示回 textarea 时浏览器自动规范化。
 *
 * 🔴 本页所有面向用户的文案都走 vue-i18n，词条在 `locales/pages/stringUtilitiesTool.ts`
 *    的 `stringUtilitiesTool` 命名空间下。
 */

const { t } = useI18n()

/**
 * 转换 / 排序按钮 —— 存的是**词条 key**，不是已拼好的文案。
 *
 * 🔴 存 key 而不是字符串：切语言时按钮文字要跟着变，
 *    存成品字符串则永远停在旧语言上。
 */
const TRANSFORM_BUTTONS: { labelKey: string; op: TransformOp | null }[] = [
  { labelKey: 'pages.stringUtilitiesTool.ops.original', op: null },
  { labelKey: 'pages.stringUtilitiesTool.ops.sentenceCase', op: 'sentenceCase' },
  { labelKey: 'pages.stringUtilitiesTool.ops.lowerCase', op: 'lowerCase' },
  { labelKey: 'pages.stringUtilitiesTool.ops.upperCase', op: 'upperCase' },
  { labelKey: 'pages.stringUtilitiesTool.ops.titleCase', op: 'titleCase' },
  { labelKey: 'pages.stringUtilitiesTool.ops.camelCase', op: 'camelCase' },
  { labelKey: 'pages.stringUtilitiesTool.ops.pascalCase', op: 'pascalCase' },
  { labelKey: 'pages.stringUtilitiesTool.ops.snakeCase', op: 'snakeCase' },
  { labelKey: 'pages.stringUtilitiesTool.ops.constantCase', op: 'constantCase' },
  { labelKey: 'pages.stringUtilitiesTool.ops.kebabCase', op: 'kebabCase' },
  { labelKey: 'pages.stringUtilitiesTool.ops.cobolCase', op: 'cobolCase' },
  { labelKey: 'pages.stringUtilitiesTool.ops.trainCase', op: 'trainCase' },
  { labelKey: 'pages.stringUtilitiesTool.ops.alternatingCase', op: 'alternatingCase' },
  { labelKey: 'pages.stringUtilitiesTool.ops.inverseCase', op: 'inverseCase' },
]

const SORT_BUTTONS: { labelKey: string; op: TransformOp }[] = [
  { labelKey: 'pages.stringUtilitiesTool.sorts.alphabetize', op: 'alphabetize' },
  { labelKey: 'pages.stringUtilitiesTool.sorts.reverseAlphabetize', op: 'reverseAlphabetize' },
  { labelKey: 'pages.stringUtilitiesTool.sorts.alphabetizeLast', op: 'alphabetizeLast' },
  { labelKey: 'pages.stringUtilitiesTool.sorts.reverseAlphabetizeLast', op: 'reverseAlphabetizeLast' },
  { labelKey: 'pages.stringUtilitiesTool.sorts.reverse', op: 'reverse' },
  { labelKey: 'pages.stringUtilitiesTool.sorts.randomize', op: 'randomize' },
]

const inputValue = ref('')
const backup = ref('')
const selectionStart = ref(0)

const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))

const statistics = computed<TextStatistics>(() => computeStatisticsFromLf(inputValue.value))
const selection = computed(() => computeSelectionFromLf(inputValue.value, selectionStart.value))

const canRestore = computed(() => backup.value.length > 0 && inputValue.value !== backup.value)

/** 响应用户输入事件。 */
function onUserInput(event: Event): void {
  const value = (event.target as HTMLTextAreaElement).value
  inputValue.value = value
  backup.value = value
}

/** 更新选中项。 */
function updateSelection(event: Event): void {
  selectionStart.value = (event.target as HTMLTextAreaElement).selectionStart
}

/** 应用配置。 */
function apply(op: TransformOp | null): void {
  if (op === null) {
    inputValue.value = backup.value
    return
  }
  // applyTransform 返回 CRLF，这里转回 LF 交给 textarea 显示
  inputValue.value = applyTransform(backup.value, op).replace(/\r\n/g, '\n')
}

/** 复制文本。 */
async function copyText(): Promise<void> {
  if (!inputValue.value) {
    return
  }
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(inputValue.value)
    } else {
      await navigator.clipboard.writeText(inputValue.value)
    }
    ElMessage.success(t('pages.stringUtilitiesTool.copied'))
  } catch (cause: unknown) {
    ElMessage.error(
      t('pages.stringUtilitiesTool.copyFailed', {
        msg: formatHostError(cause),
      }),
    )
  }
}

/** 粘贴文本。 */
async function pasteText(): Promise<void> {
  try {
    const text = nativeBridgeAvailable.value
      ? (await hostApi.native.readClipboardText()).text
      : await navigator.clipboard.readText()
    inputValue.value = text
    backup.value = text
  } catch (cause: unknown) {
    ElMessage.error(
      t('pages.stringUtilitiesTool.pasteFailed', {
        msg: formatHostError(cause),
      }),
    )
  }
}

// 拖入文件载入（v-drop-load，全局指令）：见 directives/dropLoad.ts
const dropLoad: DropLoadOptions = { onLoad: (content) => { inputValue.value = content } }
</script>

<template>
  <div class="string-utils" v-drop-load="dropLoad">
    <el-card shadow="never" class="toolbar">
      <!-- 工具调色板统一用默认尺寸：与系统工具页 .tool-grid 一致 -->
      <div class="button-group">
        <el-button
          v-for="item in TRANSFORM_BUTTONS"
          :key="item.labelKey"
          :disabled="item.op === null && !canRestore"
          @click="apply(item.op)"
        >
          {{ t(item.labelKey) }}
        </el-button>
      </div>

      <div class="sort-heading">{{ t('pages.stringUtilitiesTool.sortHeading') }}</div>
      <div class="button-group">
        <el-button v-for="item in SORT_BUTTONS" :key="item.labelKey" @click="apply(item.op)">
          {{ t(item.labelKey) }}
        </el-button>
      </div>
    </el-card>

    <div class="workspace">
      <el-card shadow="never" class="input-pane">
        <template #header>
          <div class="pane-header">
            <span>{{ t('pages.stringUtilitiesTool.stringPane') }}</span>
            <span class="actions">
              <el-button size="small" :icon="DocumentCopy" @click="pasteText">
                {{ t('pages.stringUtilitiesTool.paste') }}
              </el-button>
              <el-button size="small" :icon="CopyDocument" @click="copyText">
                {{ t('pages.stringUtilitiesTool.copy') }}
              </el-button>
            </span>
          </div>
        </template>
        <textarea
          class="text-input"
          :value="inputValue"
          :placeholder="t('pages.stringUtilitiesTool.inputPlaceholder')"
          @input="onUserInput"
          @click="updateSelection"
          @keyup="updateSelection"
          @select="updateSelection"
        />
      </el-card>

      <el-card shadow="never" class="stats-pane">
        <div class="stats-section">
          <div class="stats-title">{{ t('pages.stringUtilitiesTool.selectionTitle') }}</div>
          <div class="stats-grid">
            <span class="label">{{ t('pages.stringUtilitiesTool.stats.line') }}</span><span class="value">{{ selection.line }}</span>
            <span class="label">{{ t('pages.stringUtilitiesTool.stats.column') }}</span><span class="value">{{ selection.column }}</span>
            <span class="label">{{ t('pages.stringUtilitiesTool.stats.position') }}</span><span class="value">{{ selectionStart }}</span>
          </div>
        </div>

        <div class="stats-section">
          <div class="stats-title">{{ t('pages.stringUtilitiesTool.statisticsTitle') }}</div>
          <div class="stats-grid">
            <span class="label">{{ t('pages.stringUtilitiesTool.stats.characters') }}</span><span class="value">{{ statistics.characters }}</span>
            <span class="label">{{ t('pages.stringUtilitiesTool.stats.words') }}</span><span class="value">{{ statistics.words }}</span>
            <span class="label">{{ t('pages.stringUtilitiesTool.stats.lines') }}</span><span class="value">{{ statistics.lines }}</span>
            <span class="label">{{ t('pages.stringUtilitiesTool.stats.sentences') }}</span><span class="value">{{ statistics.sentences }}</span>
            <span class="label">{{ t('pages.stringUtilitiesTool.stats.paragraphs') }}</span><span class="value">{{ statistics.paragraphs }}</span>
            <span class="label">{{ t('pages.stringUtilitiesTool.stats.bytes') }}</span><span class="value">{{ statistics.bytes }}</span>
          </div>
        </div>

        <div class="dist-section">
          <div class="stats-title">{{ t('pages.stringUtilitiesTool.wordDistribution') }}</div>
          <textarea class="dist-box" readonly :value="statistics.wordDistribution" />
        </div>

        <div class="dist-section">
          <div class="stats-title">{{ t('pages.stringUtilitiesTool.charDistribution') }}</div>
          <textarea class="dist-box" readonly :value="statistics.characterDistribution" />
        </div>
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.string-utils {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
}

.toolbar {
  flex: none;
}

.button-group {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
}

.sort-heading {
  margin: 12px 0 8px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.workspace {
  display: flex;
  gap: 12px;
  flex: 1;
  min-height: 0;
}

.input-pane {
  flex: 1;
  display: flex;
  flex-direction: column;
  min-width: 0;
}

.input-pane :deep(.el-card__body) {
  flex: 1;
  display: flex;
  flex-direction: column;
  padding: 0;
}

.pane-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.text-input {
  flex: 1;
  min-height: 240px;
  resize: none;
  border: none;
  outline: none;
  padding: 12px;
  font-family: var(--el-font-family);
  font-size: var(--yd-font-base);
  line-height: 1.6;
  color: var(--el-text-color-primary);
  background: transparent;
}

.stats-pane {
  /* 英文标签比中文长（Characters / Paragraphs），给足宽度避免挤压数值 */
  width: 260px;
  flex: none;
  display: flex;
  flex-direction: column;
  gap: 12px;
  overflow: auto;
}

.stats-title {
  font-size: var(--yd-font-base);
  font-weight: 600;
  margin-bottom: 6px;
}

.stats-grid {
  display: grid;
  grid-template-columns: auto 1fr;
  gap: 2px 8px;
  font-size: var(--yd-font-xs);
}

.stats-grid .label {
  color: var(--el-text-color-secondary);
  /* 英文标签更长，别换行挤压数值列 */
  white-space: nowrap;
}

.stats-grid .value {
  text-align: right;
  font-variant-numeric: tabular-nums;
}

.dist-box {
  width: 100%;
  height: 96px;
  resize: none;
  border: 1px solid var(--el-border-color);
  border-radius: 4px;
  padding: 6px 8px;
  font-size: var(--yd-font-xs);
  line-height: 1.5;
  font-family: var(--el-font-family);
  color: var(--el-text-color-primary);
  background: var(--el-fill-color-light);
}
</style>
