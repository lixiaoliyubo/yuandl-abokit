<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import type { DropLoadOptions } from '@/directives/dropLoad'
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { ElMessage } from 'element-plus'
import CodeEditor from '@/components/CodeEditor.vue'
import { hostApi, isDomainAvailable } from '@/api/host'
import {
  YAML_BROKEN_DEMO,
  YAML_DEMO,
  formatYaml,
  parseYamlWithIssue,
  topLevelKeys,
  YamlFormatError,
  type YamlFormatOptions,
  type YamlNote,
} from '@/utils/jsonYaml'
import { Check, CopyDocument, Delete, Document, DocumentChecked, DocumentCopy, FolderOpened, Switch } from '@element-plus/icons-vue'
defineOptions({ name: "converters-yaml-format" });

/**
 * YAML 格式化与校验
 * ----------------------------------------------------------------------------
 * 与「JSON / YAML 互转」的区别：那个是**换格式**，本页是**修格式**。
 *
 * 关键设计：**默认保留注释**。
 * `js-yaml` 的 `dump` 会丢掉所有注释，而配置文件里注释恰恰最有价值（为什么要这个值）。
 * 所以「保留注释」模式下走**原地规整**（缩进归层、Tab → 空格、空行压缩、行尾空白），
 * 不解析、不重新序列化；只有关掉开关才走 parse → dump 的完全规范化。
 *
 * 校验错误会给到「第几行第几列 + 该行内容 + 怎么改」，其中「怎么改」由
 * `suggestYamlFix` 按 js-yaml 的 reason 映射出具体动作（Tab 缩进、缺冒号空格、缩进不一致…）。
 */

const { t } = useI18n()

const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const fileBridgeAvailable = computed(() => isDomainAvailable('file'))

const input = ref('')
const output = ref('')
const notes = ref<YamlNote[]>([])
const formatError = ref('')

const options = ref<YamlFormatOptions>({
  indent: 2,
  keepComments: true,
  quotes: "'",
  forceQuotes: false,
  dropDocStart: false,
  lineWidth: -1,
})

/** 转换为消息。 */
function toMessage(cause: unknown): string {
  return formatHostError(cause)
}

/**
 * 把 `YamlFormatError` 渲染成品文案。
 * 🔴 错误是**结构化**抛出的（reason + 行号 + 建议的词条 key），
 *    这里按当前语言拼成一句话 —— 这样切语言时文案能跟着变。
 */
function formatErrorText(cause: unknown): string {
  if (cause instanceof YamlFormatError) {
    return t('pages.yamlFormat.formatError', {
      reason: cause.reason,
      line: cause.line,
      advice: t(`pages.yamlFormat.advice.${cause.adviceKey}`),
    })
  }
  return toMessage(cause)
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
    ElMessage.success(t('pages.yamlFormat.copied', { label }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.yamlFormat.copyFailed', { msg: toMessage(cause) }))
  }
}

/* -------------------------------------------------------------------------- */
/* 校验                                                                        */
/* -------------------------------------------------------------------------- */

const check = computed(() => {
  if (!input.value.trim()) {
    return null
  }
  return parseYamlWithIssue(input.value)
})

const issue = computed(() => (check.value && !check.value.ok ? check.value.issue : null))
const keys = computed(() => (check.value?.ok ? topLevelKeys(check.value.value) : []))
const rootKind = computed(() => {
  if (!check.value?.ok) {
    return ''
  }
  const value = check.value.value
  if (value === null || value === undefined) {
    return t('pages.yamlFormat.rootEmpty')
  }
  if (Array.isArray(value)) {
    return t('pages.yamlFormat.rootArray', { count: value.length })
  }
  if (typeof value === 'object') {
    return t('pages.yamlFormat.rootObject', { count: keys.value.length })
  }
  return t('pages.yamlFormat.rootScalar', { type: typeof value })
})

/* -------------------------------------------------------------------------- */
/* 格式化                                                                      */
/* -------------------------------------------------------------------------- */

function runFormat(): void {
  formatError.value = ''
  notes.value = []
  if (!input.value.trim()) {
    output.value = ''
    return
  }
  try {
    const result = formatYaml(input.value, options.value)
    output.value = result.output
    notes.value = result.notes
    ElMessage.success(t('pages.yamlFormat.formatted'))
  } catch (cause: unknown) {
    output.value = ''
    formatError.value = formatErrorText(cause)
  }
}

// 输入或选项变化时自动重跑（纯计算，成本低；用户不必点按钮）
watch(
  [input, options],
  () => {
    if (input.value.trim()) {
      try {
        const result = formatYaml(input.value, options.value)
        output.value = result.output
        notes.value = result.notes
        formatError.value = ''
      } catch (cause: unknown) {
        // 有语法错误时不覆盖输入，只在错误区提示（保留用户在写的状态）
        formatError.value = formatErrorText(cause)
      }
    } else {
      output.value = ''
      notes.value = []
      formatError.value = ''
    }
  },
  { deep: true, immediate: true },
)

/** 把格式化结果写回输入（「应用」而不是「复制」） */
function applyOutput(): void {
  if (!output.value) {
    return
  }
  input.value = output.value
  ElMessage.success(t('pages.yamlFormat.applied'))
}

/* -------------------------------------------------------------------------- */
/* 输入动作                                                                     */
/* -------------------------------------------------------------------------- */

function loadDemo(kind: 'ok' | 'broken'): void {
  input.value = kind === 'ok' ? YAML_DEMO : YAML_BROKEN_DEMO
  ElMessage.success(t(kind === 'ok' ? 'pages.yamlFormat.demoLoaded' : 'pages.yamlFormat.demoBrokenLoaded'))
}

/** 粘贴输入。 */
async function pasteInput(): Promise<void> {
  try {
    let text = ''
    if (nativeBridgeAvailable.value) {
      const clip = await hostApi.native.readClipboardText()
      text = clip.text ?? ''
    } else {
      text = await navigator.clipboard.readText()
    }
    if (!text.trim()) {
      ElMessage.info(t('pages.yamlFormat.clipboardEmpty'))
      return
    }
    input.value = text
  } catch (cause: unknown) {
    ElMessage.error(t('pages.yamlFormat.readClipboardFailed', { msg: toMessage(cause) }))
  }
}

/** 打开文件。 */
async function openFile(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.yamlFormat.pickOpenTitle'),
      filter: [
        t('pages.yamlFormat.filterYamlDesc'),
        t('pages.yamlFormat.filterYamlPattern'),
        t('pages.yamlFormat.filterAllDesc'),
        t('pages.yamlFormat.filterAllPattern'),
      ].join('|'),
    })
    if (picked.canceled || picked.paths.length === 0) {
      return
    }
    const read = await hostApi.file.readText(picked.paths[0])
    input.value = read.text
    ElMessage.success(t('pages.yamlFormat.loaded', { path: picked.paths[0] }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.yamlFormat.openFailed', { msg: toMessage(cause) }))
  }
}

/** 保存输出。 */
async function saveOutput(): Promise<void> {
  try {
    const target = await hostApi.file.pickSave({
      title: t('pages.yamlFormat.pickSaveTitle'),
      filter: [
        t('pages.yamlFormat.filterYamlDesc'),
        t('pages.yamlFormat.filterYamlPattern'),
        t('pages.yamlFormat.filterAllDesc'),
        t('pages.yamlFormat.filterAllPattern'),
      ].join('|'),
      fileName: 'formatted.yml',
    })
    if (target.canceled || !target.path) {
      return
    }
    await hostApi.file.writeText(target.path, output.value)
    ElMessage.success(t('pages.yamlFormat.saved', { path: target.path }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.yamlFormat.saveFailed', { msg: toMessage(cause) }))
  }
}

const dropLoad: DropLoadOptions = {
  exts: ['.yml', '.yaml', '.txt'],
  onLoad: (content) => {
    input.value = content
  },
  hintKey: 'pages.yamlFormat.dropHint',
}

/** 跳到出错行：靠 CodeEditor 的光标定位能力做不到跨组件，这里把该行复制出来供定位 */
function copyIssueLine(): void {
  if (issue.value?.snippet) {
    void copyText(issue.value.snippet, t('pages.yamlFormat.issueLineLabel'))
  }
}
</script>

<template>
  <div class="yaml-format" v-drop-load="dropLoad">
    <el-card shadow="never" class="bar">
      <div class="bar-row">
        <span class="bar-label">{{ t('pages.yamlFormat.labelIndent') }}</span>
        <el-radio-group v-model="options.indent" size="small">
          <el-radio-button :value="2">{{ t('pages.yamlFormat.indent2') }}</el-radio-button>
          <el-radio-button :value="4">{{ t('pages.yamlFormat.indent4') }}</el-radio-button>
        </el-radio-group>

        <el-checkbox v-model="options.keepComments" size="small">{{ t('pages.yamlFormat.optKeepComments') }}</el-checkbox>
        <el-checkbox v-model="options.dropDocStart" size="small">{{ t('pages.yamlFormat.optDropDocStart') }}</el-checkbox>
        <template v-if="!options.keepComments">
          <el-checkbox v-model="options.forceQuotes" size="small">{{ t('pages.yamlFormat.optForceQuotes') }}</el-checkbox>
          <el-radio-group v-model="options.quotes" size="small">
            <el-radio-button value="'">{{ t('pages.yamlFormat.quoteSingle') }}</el-radio-button>
            <el-radio-button value='"'>{{ t('pages.yamlFormat.quoteDouble') }}</el-radio-button>
          </el-radio-group>
        </template>

        <div class="bar-actions">
          <el-button size="small" :icon="Document" @click="loadDemo('ok')">{{ t('pages.yamlFormat.btnSample') }}</el-button>
          <el-button size="small" :icon="Document" @click="loadDemo('broken')">{{ t('pages.yamlFormat.btnBrokenSample') }}</el-button>
          <el-button size="small" :disabled="!input" :icon="Check" @click="applyOutput">{{ t('pages.yamlFormat.btnApply') }}</el-button>
          <el-button size="small" :disabled="!input" :icon="Delete" @click="input = ''">{{ t('pages.yamlFormat.btnClear') }}</el-button>
        </div>
      </div>

      <div class="hint">
        {{ t('pages.yamlFormat.hint') }}
      </div>
    </el-card>

    <el-alert
      v-if="issue"
      class="issue"
      type="error"
      :closable="false"
      show-icon
      :title="t('pages.yamlFormat.issueTitle', { line: issue.line, column: issue.column, message: issue.message })"
    >
      <div class="issue-body">
        <div v-if="issue.snippet" class="issue-snippet">
          <code>{{ issue.snippet }}</code>
          <el-button size="small" text :icon="CopyDocument" @click="copyIssueLine">{{ t('pages.yamlFormat.btnCopyLine') }}</el-button>
        </div>
        <div v-if="issue.adviceKey" class="issue-advice">{{ t('pages.yamlFormat.adviceLabel') }}{{ t(`pages.yamlFormat.advice.${issue.adviceKey}`) }}</div>
      </div>
    </el-alert>

    <el-alert
      v-else-if="formatError"
      class="issue"
      type="warning"
      :closable="false"
      show-icon
      :title="t('pages.yamlFormat.cannotFormatTitle')"
      :description="formatError"
    />

    <div class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.yamlFormat.titleInput') }}</span>
            <span class="pane-actions">
              <el-tag v-if="check?.ok" size="small" type="success" effect="plain">{{ t('pages.yamlFormat.tagValid') }}</el-tag>
              <el-tag v-if="rootKind" size="small" effect="plain">{{ rootKind }}</el-tag>
              <el-button size="small" text :icon="DocumentCopy" @click="pasteInput">{{ t('pages.yamlFormat.btnPaste') }}</el-button>
              <el-button size="small" text :disabled="!fileBridgeAvailable" :icon="FolderOpened" @click="openFile">{{ t('pages.yamlFormat.btnOpenFile') }}</el-button>
            </span>
          </div>
        </template>
        <CodeEditor v-model="input" class="editor" language="yaml" :placeholder="t('pages.yamlFormat.placeholderInput')" />
        <div v-if="keys.length" class="key-row">
          <span class="key-label">{{ t('pages.yamlFormat.topLevelKeys') }}</span>
          <el-tag v-for="key in keys.slice(0, 16)" :key="key" size="small" effect="plain">{{ key }}</el-tag>
          <el-tag v-if="keys.length > 16" size="small" type="info" effect="plain">+{{ keys.length - 16 }}</el-tag>
        </div>
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.yamlFormat.placeholderOutput') }}</span>
            <span class="pane-actions">
              <el-button size="small" text :icon="Switch" @click="runFormat">{{ t('pages.yamlFormat.btnReformat') }}</el-button>
              <el-button size="small" text :disabled="!output" :icon="DocumentChecked" @click="saveOutput">{{ t('pages.yamlFormat.btnSave') }}</el-button>
              <el-button size="small" text :disabled="!output" :icon="CopyDocument" @click="copyText(output, t('pages.yamlFormat.resultLabel'))">{{ t('pages.yamlFormat.btnCopy') }}</el-button>
            </span>
          </div>
        </template>
        <CodeEditor :model-value="output" class="editor" language="yaml" :placeholder="t('pages.yamlFormat.placeholderOutput')" readonly />
        <div v-if="notes.length" class="notes">
          <div v-for="(note, index) in notes" :key="index" class="note-item">· {{ t(`pages.yamlFormat.notes.${note.key}`, note.params ?? {}) }}</div>
        </div>
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.yaml-format {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.bar {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 12px 16px;
  }
}

.bar-row {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}

.bar-label {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.bar-actions {
  display: flex;
  gap: 8px;
  margin-left: auto;
}

.hint {
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}

.issue {
  flex-shrink: 0;
}

.issue-body {
  display: flex;
  flex-direction: column;
  gap: 4px;
  margin-top: 4px;
}

.issue-snippet {
  display: flex;
  align-items: center;
  gap: 8px;

  code {
    padding: 2px 8px;
    font-family: 'Cascadia Mono', Consolas, monospace;
    font-size: var(--yd-font-xs);
    background: var(--el-fill-color);
    border-radius: 3px;
  }
}

.issue-advice {
  font-size: var(--yd-font-xs);
  line-height: 1.6;
}

.panes {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 12px;
  flex: 1;
  min-height: 0;
}

.pane {
  display: flex;
  flex-direction: column;
  min-height: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 8px;
    flex: 1;
    min-height: 0;
    padding: 10px 12px;
  }
}

.pane-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  flex-wrap: wrap;
}

.pane-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
}

.pane-actions {
  display: flex;
  align-items: center;
  gap: 4px;
}

.editor {
  flex: 1;
  min-height: 0;
}

.key-row {
  display: flex;
  align-items: center;
  gap: 6px;
  flex-wrap: wrap;
  flex-shrink: 0;
}

.key-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.notes {
  flex-shrink: 0;
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.note-item {
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-secondary);
}
</style>
