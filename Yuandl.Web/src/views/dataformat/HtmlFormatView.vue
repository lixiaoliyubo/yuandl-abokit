<script setup lang="ts">

import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import CodeEditor from '@/components/CodeEditor.vue'
import { hostApi, isDomainAvailable } from '@/api/host'
import {
  analyzeHtml,
  formatHtml,
  HTML_MAX_INPUT_CHARS,
  type HtmlIndentMode,
  type HtmlIssue,
  type HtmlIssueKind,
} from '@/utils/htmlFormat'
import { CopyDocument, Delete, DocumentCopy, FolderOpened, Top } from '@element-plus/icons-vue'
defineOptions({ name: "dataformat-html" });

/**
 * HTML 格式化（B3 #7）
 * ----------------------------------------------------------------------------
 * 美化（自写 tokenizer + 标签栈缩进）/ 压缩（去注释 + 折叠空白）/ 校验
 * （未闭合 / 孤儿闭合 / 错配 / 属性引号 / pre·textarea·script·style 内容原样）。
 *
 * 🔴 大文件保护：> 2MB 拒绝处理（tokenizer 是主线程同步跑的）。
 * 🔴 校验结果是结构化的（kind + 行号 + 标签名），文案在本页词条里渲染。
 */

const { t } = useI18n()

/** 缩进选项（只存词条 key，渲染时再 t() —— 存中文会让切语言不刷新）。 */
const INDENT_OPTIONS: { labelKey: string; value: HtmlIndentMode }[] = [
  { labelKey: 'pages.htmlFormat.indentTwo', value: 'two' },
  { labelKey: 'pages.htmlFormat.indentFour', value: 'four' },
  { labelKey: 'pages.htmlFormat.indentTab', value: 'tab' },
]

const input = ref('')
const output = ref('')
const error = ref('')
const mode = ref<'pretty' | 'minify'>('pretty')
const indent = ref<HtmlIndentMode>('two')
const keepBlankLines = ref(false)
const reindentEmbedded = ref(true)

/** 校验问题（输入变化即重算；只读展示，不阻断格式化）。 */
const issues = ref<HtmlIssue[]>([])

const fileBridgeAvailable = computed(() => isDomainAvailable('file'))

/** 一条问题 → 一行可读文案（词条渲染；标签名属于数据，直接拼接）。 */
const issueText = (issue: HtmlIssue): string => {
  const tag = issue.tag ? ` <${issue.tag}>` : ''
  const kindKey: Record<HtmlIssueKind, string> = {
    unclosedTag: 'pages.htmlFormat.issueUnclosed',
    strayClose: 'pages.htmlFormat.issueStrayClose',
    mismatchedTag: 'pages.htmlFormat.issueMismatched',
    unquotedAttr: 'pages.htmlFormat.issueUnquotedAttr',
    scriptEscape: 'pages.htmlFormat.issueScriptEscape',
    invalidTagName: 'pages.htmlFormat.issueInvalidName',
  }
  return `${t('pages.htmlFormat.issueLine', { line: issue.line })}${tag} · ${t(kindKey[issue.kind])}`
}

/** 输入或选项变化：重新格式化输出并重算校验（校验恒针对输入）。 */
const runAll = (): void => {
  if (!input.value.trim()) {
    output.value = ''
    error.value = ''
    issues.value = []
    return
  }

  if (input.value.length > HTML_MAX_INPUT_CHARS) {
    error.value = t('pages.htmlFormat.tooLarge', {
      limit: Math.round(HTML_MAX_INPUT_CHARS / 1024 / 1024),
    })
    output.value = ''
    issues.value = []
    return
  }

  try {
    output.value = formatHtml(input.value, {
      indent: indent.value,
      minify: mode.value === 'minify',
      keepBlankLines: keepBlankLines.value,
      reindentEmbedded: reindentEmbedded.value,
    })
    error.value = ''
  } catch {
    output.value = ''
    error.value = t('pages.htmlFormat.tooLarge', {
      limit: Math.round(HTML_MAX_INPUT_CHARS / 1024 / 1024),
    })
  }

  // 校验永远针对**输入**（压缩模式也会如实报出未闭合标签）
  try {
    issues.value = analyzeHtml(input.value)
  } catch {
    issues.value = []
  }
}

watch([input, mode, indent, keepBlankLines, reindentEmbedded], runAll)

/** 复制输出。 */
async function copyOutput(): Promise<void> {
  if (!output.value) {
    return
  }

  try {
    if (isDomainAvailable('native')) {
      await hostApi.native.copyText(output.value)
    } else {
      await navigator.clipboard.writeText(output.value)
    }
    ElMessage.success(t('pages.htmlFormat.copied'))
  } catch {
    ElMessage.error(t('pages.htmlFormat.copyFailed'))
  }
}

/** 粘贴输入。 */
async function pasteInput(): Promise<void> {
  try {
    if (isDomainAvailable('native')) {
      const result = await hostApi.native.readClipboardText()
      input.value = result.text
    } else {
      input.value = await navigator.clipboard.readText()
    }
  } catch {
    ElMessage.error(t('pages.htmlFormat.pasteFailed'))
  }
}

/** 打开文件。 */
async function openFile(): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning(t('pages.htmlFormat.notInHost'))
    return
  }

  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.htmlFormat.pickTitle'),
      // 🔴 `|` 必须在这里拼 —— 词条值里直接写 `|` 会被 vue-i18n 当成复数分隔符
      filter: [
        t('pages.htmlFormat.pickFilterHtml'),
        '*.html;*.htm;*.vue;*.xml;*.svg',
        t('pages.htmlFormat.pickFilterAll'),
        '*.*',
      ].join('|'),
    })

    if (picked.canceled || picked.paths.length === 0) {
      return
    }

    const file = await hostApi.file.readText(picked.paths[0])
    input.value = file.text
    ElMessage.success(t('pages.htmlFormat.readOk', { path: file.path }))
  } catch {
    ElMessage.error(t('pages.htmlFormat.readFailed'))
  }
}

/** 输出转输入（幂等性自验：美化 → 压缩 → 再美化 结果应一致）。 */
function useOutputAsInput(): void {
  input.value = output.value
}

/** 清空全部。 */
function clearAll(): void {
  input.value = ''
  output.value = ''
  error.value = ''
  issues.value = []
}
</script>

<template>
  <div class="html-format">
    <el-card shadow="never">
      <div class="toolbar">
        <div class="group">
          <el-radio-group v-model="mode">
            <el-radio-button value="pretty">
              {{ t('pages.htmlFormat.modePretty') }}
            </el-radio-button>
            <el-radio-button value="minify">
              {{ t('pages.htmlFormat.modeMinify') }}
            </el-radio-button>
          </el-radio-group>

          <template v-if="mode === 'pretty'">
            <span class="label">{{ t('pages.htmlFormat.labelIndent') }}</span>
            <el-radio-group v-model="indent">
              <el-radio-button v-for="item in INDENT_OPTIONS" :key="item.value" :value="item.value">
                {{ t(item.labelKey) }}
              </el-radio-button>
            </el-radio-group>
            <el-checkbox v-model="keepBlankLines">{{ t('pages.htmlFormat.keepBlankLines') }}</el-checkbox>
            <el-checkbox v-model="reindentEmbedded">{{ t('pages.htmlFormat.reindentEmbedded') }}</el-checkbox>
          </template>
        </div>

        <div class="group">
          <el-button text :icon="DocumentCopy" @click="pasteInput">{{ t('pages.htmlFormat.paste') }}</el-button>
          <el-button text :disabled="!fileBridgeAvailable" :icon="FolderOpened" @click="openFile">{{ t('pages.htmlFormat.openFile') }}</el-button>
          <el-button text :disabled="!output" :icon="CopyDocument" @click="copyOutput">{{ t('pages.htmlFormat.copyResult') }}</el-button>
          <el-button text :disabled="!output" :icon="Top" @click="useOutputAsInput">{{ t('pages.htmlFormat.resultToInput') }}</el-button>
          <el-button text :disabled="!input && !output" :icon="Delete" @click="clearAll">{{ t('pages.htmlFormat.clear') }}</el-button>
        </div>
      </div>
    </el-card>

    <div class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.htmlFormat.paneInput') }}</span>
            <el-tag size="small" effect="plain">{{ t('pages.htmlFormat.charCount', { count: input.length }) }}</el-tag>
          </div>
        </template>
        <CodeEditor
          v-model="input"
          class="editor"
          language="xml"
          :placeholder="t('pages.htmlFormat.inputPlaceholder')"
        />
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.htmlFormat.paneResult') }}</span>
            <el-tag v-if="output" size="small" effect="plain">{{ t('pages.htmlFormat.charCount', { count: output.length }) }}</el-tag>
          </div>
        </template>
        <CodeEditor
          class="editor"
          :model-value="output"
          language="xml"
          readonly
          :placeholder="t('pages.htmlFormat.resultPlaceholder')"
        />
      </el-card>
    </div>

    <el-alert
      v-if="error"
      class="error"
      type="error"
      :closable="false"
      show-icon
      :title="error"
    />

    <!-- 校验结果：问题清单（有内容且有问题才显示） -->
    <el-card v-if="issues.length > 0" shadow="never" class="issues">
      <template #header>
        <div class="pane-header">
          <span class="pane-title">{{ t('pages.htmlFormat.issuesTitle', { count: issues.length }) }}</span>
        </div>
      </template>
      <div class="issues__list">
        <div v-for="(issue, index) in issues.slice(0, 50)" :key="index" class="issues__row yd-zebra">
          <el-tag size="small" type="warning" effect="plain">{{ issueText(issue) }}</el-tag>
        </div>
        <div v-if="issues.length > 50" class="issues__more">
          {{ t('pages.htmlFormat.issuesMore', { count: issues.length - 50 }) }}
        </div>
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.html-format {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  /* 🔴 缺 min-height: 0 时 CodeEditor 按内容撑高顶出滚动条（同 XmlFormatView） */
  min-height: 0;
}

.toolbar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
}

.group {
  display: flex;
  align-items: center;
  gap: 10px;
  /* 英文态文案长 —— 允许换行，别把按钮挤扁 */
  flex-wrap: wrap;
}

.label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-regular);
  flex-shrink: 0;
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
  min-height: 24px;
}

.pane-title {
  font-weight: 600;
}

.editor {
  flex: 1;
  min-height: 0;
}

.error {
  flex-shrink: 0;
}

.issues {
  flex-shrink: 0;

  &__list {
    display: flex;
    flex-direction: column;
    gap: 4px;
    max-height: 220px;
    overflow: auto;
  }

  &__row {
    padding: 4px 8px;
    border-radius: 4px;
  }

  &__more {
    padding: 4px 8px;
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
  }
}
</style>
