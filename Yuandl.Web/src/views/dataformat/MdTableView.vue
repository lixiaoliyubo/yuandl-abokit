<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import type { DropLoadOptions } from '@/directives/dropLoad'
import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import CodeEditor from '@/components/CodeEditor.vue'
import { hostApi, isDomainAvailable } from '@/api/host'
import {
  DEFAULT_OPTIONS,
  DEMO_CSV,
  DEMO_WIDE_CSV,
  buildMarkdownTable,
  displayWidth,
  guessDelimiter,
  parseDelimited,
  parseMarkdownTable,
  type ColumnAlign,
  type MdTableNote,
  type MdTableOptions,
} from '@/utils/mdTable'
import { CopyDocument, Delete, Document, DocumentChecked, DocumentCopy, FolderOpened } from '@element-plus/icons-vue'
defineOptions({ name: "dataformat-md-table" });

/**
 * Markdown 表格生成器
 * ----------------------------------------------------------------------------
 * 三块：
 *   1. **数据源**：从 Excel / WPS 直接复制（Tab 分隔）、CSV、TSV，或已有 Markdown 表格；
 *   2. **列控制**：每列可单独设对齐（左/中/右/无），也可一键全设；
 *   3. **结果**：按显示宽度（CJK 算 2 列）补齐空格，生成的源码贴到 md 里就是对齐的。
 *
 * 之所以专门做「对齐」：Markdown 表格渲染不依赖空格，但**人读源码**时要靠对齐。
 * 十几列时手数几乎不可能，而用 `String.length` 数又会在中文上算错 —— 这是本页的核心价值。
 */

const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const fileBridgeAvailable = computed(() => isDomainAvailable('file'))
const { t } = useI18n()

const sourceMode = ref<'delimited' | 'markdown'>('delimited')

/**
 * 结果栏视图（UX 方案 #6，2026-10-30）：预览并入结果栏后用切换代替并排。
 * 🔴 默认「结果」—— 与旧行为一致；切「预览」看渲染表格，状态保留在会话内。
 */
const resultView = ref<'result' | 'preview'>('result')
const input = ref('')
const delimiter = ref('\t')
const options = ref<MdTableOptions>({ ...DEFAULT_OPTIONS })
const aligns = ref<ColumnAlign[]>([])
const notes = ref<MdTableNote[]>([])

/** 转换为消息。 */
function toMessage(cause: unknown): string {
  return formatHostError(cause)
}

/** 复制文本。 */
async function copyText(text: string, label?: string): Promise<void> {
  if (!text) {
    return
  }
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success(t('pages.mdTable.copied', { label: label ?? t('pages.mdTable.contentLabel') }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.mdTable.copyFailed', { msg: toMessage(cause) }))
  }
}

/* -------------------------------------------------------------------------- */
/* 解析                                                                        */
/* -------------------------------------------------------------------------- */

const table = computed(() => {
  if (!input.value.trim()) {
    return { rows: [], columns: 0, notes: [] }
  }
  if (sourceMode.value === 'markdown') {
    return parseMarkdownTable(input.value)
  }
  return parseDelimited(input.value, delimiter.value)
})

// 列数变化时重置对齐数组（保留已有的对齐设置）
watch(
  () => table.value.columns,
  (columns) => {
    if (aligns.value.length === columns) {
      return
    }
    const next: ColumnAlign[] = []
    for (let index = 0; index < columns; index++) {
      next.push(aligns.value[index] ?? options.value.align)
    }
    aligns.value = next
  },
  { immediate: true },
)

watch(
  () => table.value.notes,
  (value) => {
    notes.value = [...value]
  },
  { immediate: true },
)
const output = computed(() => {
  if (table.value.rows.length === 0) {
    return ''
  }
  return buildMarkdownTable(table.value, options.value, aligns.value)
})

const hasOutput = computed(() => output.value.length > 0)

/** 设置全部对齐。 */
function setAllAlign(align: ColumnAlign): void {
  options.value.align = align
  aligns.value = aligns.value.map(() => align)
}

/** 设置列对齐。 */
function setColumnAlign(index: number, align: ColumnAlign): void {
  const next = [...aligns.value]
  next[index] = align
  aligns.value = next
}

/** 表头预览（第一行内容 + 宽度） */
const headers = computed(() => (table.value.rows[0] ?? []).map((cell) => cell.trim()))

/* -------------------------------------------------------------------------- */
/* 输入动作                                                                     */
/* -------------------------------------------------------------------------- */

function loadDemo(kind: 'simple' | 'wide'): void {
  sourceMode.value = 'delimited'
  input.value = kind === 'simple' ? DEMO_CSV : DEMO_WIDE_CSV
  delimiter.value = ','
  ElMessage.success(t('pages.mdTable.demoLoaded'))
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
      ElMessage.info(t('pages.mdTable.clipboardEmpty'))
      return
    }
    input.value = text
    if (sourceMode.value === 'delimited') {
      delimiter.value = guessDelimiter(text)
    }
    ElMessage.success(t('pages.mdTable.pasted'))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.mdTable.readClipboardFailed', { msg: toMessage(cause) }))
  }
}

/**
 * 原生「打开文件」对话框的过滤器。
 *
 * 🔴 `|` 是 vue-i18n 的**复数分隔符** —— 词条里不能直接写竖线，
 *    所以拆成「描述」「通配符」两条，再由页面拼回去（见 `pages.mdTable.pickFilter*`）。
 */
const pickFilter = computed(() =>
  [
    t('pages.mdTable.pickFilterTable'),
    t('pages.mdTable.pickFilterTablePattern'),
    t('pages.mdTable.pickFilterAll'),
    t('pages.mdTable.pickFilterAllPattern'),
  ].join('|'),
)

/** 原生「另存为」对话框的过滤器（同样拆开竖线） */
const saveFilter = computed(() =>
  [
    t('pages.mdTable.saveFilterMarkdown'),
    t('pages.mdTable.saveFilterMarkdownPattern'),
    t('pages.mdTable.saveFilterText'),
    t('pages.mdTable.saveFilterTextPattern'),
  ].join('|'),
)

/** 打开文件。 */
async function openFile(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.mdTable.pickTitle'),
      filter: pickFilter.value,
    })
    if (picked.canceled || picked.paths.length === 0) {
      return
    }
    const read = await hostApi.file.readText(picked.paths[0])
    input.value = read.text
    if (picked.paths[0].toLowerCase().endsWith('.md')) {
      sourceMode.value = 'markdown'
    } else {
      sourceMode.value = 'delimited'
      delimiter.value = picked.paths[0].toLowerCase().endsWith('.tsv') ? '\t' : guessDelimiter(read.text)
    }
    ElMessage.success(t('pages.mdTable.loaded', { path: picked.paths[0] }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.mdTable.openFailed', { msg: toMessage(cause) }))
  }
}

/** 保存输出。 */
async function saveOutput(): Promise<void> {
  try {
    const target = await hostApi.file.pickSave({
      title: t('pages.mdTable.saveTitle'),
      filter: saveFilter.value,
      fileName: 'table.md',
    })
    if (target.canceled || !target.path) {
      return
    }
    await hostApi.file.writeText(target.path, output.value)
    ElMessage.success(t('pages.mdTable.saved', { path: target.path }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.mdTable.saveFailed', { msg: toMessage(cause) }))
  }
}

const dropLoad = computed<DropLoadOptions>(() => ({
  exts: ['.md', '.csv', '.tsv', '.txt'],
  onLoad: (content, fileName) => {
    input.value = content
    const lower = fileName.toLowerCase()
    if (lower.endsWith('.md')) {
      sourceMode.value = 'markdown'
    } else if (lower.endsWith('.tsv')) {
      sourceMode.value = 'delimited'
      delimiter.value = '\t'
    } else {
      sourceMode.value = 'delimited'
      delimiter.value = guessDelimiter(content)
    }
  },
  hintKey: 'pages.mdTable.dropHint',
}))

const alignLabel = computed<Record<ColumnAlign, string>>(() => ({
  none: t('pages.mdTable.alignNone'),
  left: t('pages.mdTable.alignLeft'),
  center: t('pages.mdTable.alignCenter'),
  right: t('pages.mdTable.alignRight'),
}))

const alignOptions: ColumnAlign[] = ['none', 'left', 'center', 'right']

/** 预览用的 CSS text-align（'none' 按左对齐渲染） */
function cellAlign(index: number): 'left' | 'center' | 'right' {
  const align = aligns.value[index] ?? options.value.align
  return align === 'none' ? 'left' : align
}
</script>

<template>
  <div class="md-table" v-drop-load="dropLoad">
    <el-card shadow="never" class="bar">
      <div class="bar-row">
        <el-radio-group v-model="sourceMode" size="small">
          <el-radio-button value="delimited">{{ t('pages.mdTable.sourceDelimited') }}</el-radio-button>
          <el-radio-button value="markdown">{{ t('pages.mdTable.sourceMarkdown') }}</el-radio-button>
        </el-radio-group>

        <template v-if="sourceMode === 'delimited'">
          <span class="bar-label">{{ t('pages.mdTable.delimiterLabel') }}</span>
          <el-radio-group v-model="delimiter" size="small">
            <el-radio-button value="\t">Tab</el-radio-button>
            <el-radio-button value=",">{{ t('pages.mdTable.delimiterComma') }}</el-radio-button>
            <el-radio-button value=";">{{ t('pages.mdTable.delimiterSemicolon') }}</el-radio-button>
            <el-radio-button value="|">{{ t('pages.mdTable.delimiterPipe') }}</el-radio-button>
          </el-radio-group>
        </template>

        <el-checkbox v-model="options.headerRow" size="small">{{ t('pages.mdTable.headerRow') }}</el-checkbox>
        <el-checkbox v-model="options.pad" size="small">{{ t('pages.mdTable.padColumns') }}</el-checkbox>
        <el-checkbox v-model="options.escapePipe" size="small">{{ t('pages.mdTable.escapePipe') }}</el-checkbox>
        <el-checkbox v-model="options.leadingPipe" size="small">{{ t('pages.mdTable.leadingPipe') }}</el-checkbox>

        <div class="bar-actions">
          <el-button size="small" :icon="Document" @click="loadDemo('simple')">{{ t('pages.mdTable.demo') }}</el-button>
          <el-button size="small" :icon="Document" @click="loadDemo('wide')">{{ t('pages.mdTable.demoWide') }}</el-button>
          <el-button size="small" text :icon="DocumentCopy" @click="pasteInput">{{ t('pages.mdTable.paste') }}</el-button>
          <el-button size="small" text :disabled="!fileBridgeAvailable" :icon="FolderOpened" @click="openFile">
            {{ t('pages.mdTable.openFile') }}
          </el-button>
          <el-button size="small" :disabled="!hasOutput" :icon="DocumentChecked" @click="saveOutput">{{ t('pages.mdTable.save') }}</el-button>
          <el-button size="small" :disabled="!hasOutput" :icon="CopyDocument" @click="copyText(output, t('pages.mdTable.tableLabel'))">
            {{ t('pages.mdTable.copy') }}
          </el-button>
        </div>
      </div>

      <div class="hint">
        {{ t('pages.mdTable.hintIntro') }}
        {{ t('pages.mdTable.hintWidthBefore') }}<strong>{{ t('pages.mdTable.hintWidthStrong') }}</strong>{{
          t('pages.mdTable.hintWidthAfter')
        }}
        {{ t('pages.mdTable.hintCellBefore') }} <code>|</code> {{ t('pages.mdTable.hintCellAfter') }} <code>\\|</code>{{
          t('pages.mdTable.hintBreakBefore')
        }}
        <code>{{ options.lineBreakMark }}</code>{{ t('pages.mdTable.hintBreakAfter') }}
      </div>
    </el-card>

    <el-card v-if="table.columns > 0" shadow="never" class="align-card">
      <div class="align-row">
        <span class="bar-label">{{ t('pages.mdTable.alignTitle') }}</span>
        <el-button size="small" text @click="setAllAlign('none')">{{ t('pages.mdTable.alignAllNone') }}</el-button>
        <el-button size="small" text @click="setAllAlign('left')">{{ t('pages.mdTable.alignAllLeft') }}</el-button>
        <el-button size="small" text @click="setAllAlign('center')">{{ t('pages.mdTable.alignAllCenter') }}</el-button>
        <el-button size="small" text @click="setAllAlign('right')">{{ t('pages.mdTable.alignAllRight') }}</el-button>
        <span class="divider" />
        <div class="column-list">
          <div v-for="(name, index) in headers" :key="index" class="column-item">
            <span class="column-name" :title="name">
              {{ name || t('pages.mdTable.columnFallback', { index: index + 1 }) }}
            </span>
            <el-radio-group
              :model-value="aligns[index] ?? options.align"
              size="small"
              @update:model-value="(value: string | number | boolean | undefined) => setColumnAlign(index, value as ColumnAlign)"
            >
              <el-radio-button v-for="align in alignOptions" :key="align" :value="align">
                {{ alignLabel[align] }}
              </el-radio-button>
            </el-radio-group>
          </div>
        </div>
      </div>
    </el-card>

    <div class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.mdTable.paneSource') }}</span>
            <span class="pane-actions">
              <el-tag v-if="table.rows.length" size="small" effect="plain">
                {{ t('pages.mdTable.rowColumnCount', { rows: table.rows.length, columns: table.columns }) }}
              </el-tag>
              <el-button size="small" text :disabled="!input" :icon="Delete" @click="input = ''">
                {{ t('pages.mdTable.clear') }}
              </el-button>
            </span>
          </div>
        </template>
        <CodeEditor
          v-model="input"
          class="editor"
          :language="null"
          :placeholder="
            sourceMode === 'markdown'
              ? t('pages.mdTable.placeholderMarkdown')
              : t('pages.mdTable.placeholderDelimited')
          "
        />
        <div v-if="notes.length" class="notes">
          <div v-for="(note, index) in notes" :key="index" class="note-item">
            · {{ t(note.key, note.params ?? {}) }}
          </div>
        </div>
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.mdTable.paneResult') }}</span>
            <span class="pane-actions">
              <span v-if="resultView === 'preview' && output" class="width-note">
                {{ t('pages.mdTable.maxWidthNote', { width: Math.max(...output.split('\n').map((line) => displayWidth(line))) }) }}
              </span>
              <el-tag v-if="output && resultView === 'result'" size="small" effect="plain">
                {{ t('pages.mdTable.lineCount', { count: output.split('\n').length }) }}
              </el-tag>
              <!-- UX 方案 #6：结果 / 预览切换（预览从独立卡片并入结果栏） -->
              <el-radio-group v-model="resultView" size="small">
                <el-radio-button value="result">{{ t('pages.mdTable.viewResult') }}</el-radio-button>
                <el-radio-button value="preview" :disabled="!hasOutput">{{ t('pages.mdTable.viewPreview') }}</el-radio-button>
              </el-radio-group>
              <el-button size="small" text :disabled="!hasOutput || resultView !== 'result'" :icon="CopyDocument" @click="copyText(output, t('pages.mdTable.tableLabel'))">
                {{ t('pages.mdTable.copy') }}
              </el-button>
            </span>
          </div>
        </template>
        <CodeEditor
          v-if="resultView === 'result'"
          :model-value="output"
          class="editor"
          :language="null"
          :placeholder="t('pages.mdTable.placeholderResult')"
          readonly
        />
        <div v-else class="preview-scroll">
          <table class="md-preview">
            <thead v-if="options.headerRow">
              <tr>
                <th
                  v-for="(cell, index) in table.rows[0]"
                  :key="index"
                  :style="{ textAlign: cellAlign(index) }"
                >
                  {{ cell }}
                </th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="(row, rowIndex) in options.headerRow ? table.rows.slice(1) : table.rows" :key="rowIndex">
                <td
                  v-for="(cell, index) in row"
                  :key="index"
                  :style="{ textAlign: cellAlign(index) }"
                >
                  {{ cell }}
                </td>
              </tr>
            </tbody>
          </table>
        </div>
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.md-table {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.bar,
.align-card,
.block {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 12px 16px;
  }
}

.bar-row,
.align-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.bar-label {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.bar-actions {
  display: flex;
  gap: 6px;
  margin-left: auto;
}

.divider {
  width: 1px;
  height: 20px;
  background: var(--el-border-color-lighter);
}

.column-list {
  display: flex;
  gap: 12px;
  flex-wrap: wrap;
  flex: 1;
  min-width: 0;
}

.column-item {
  display: flex;
  align-items: center;
  gap: 6px;
  padding: 2px 8px;
  background: var(--el-fill-color-light);
  border-radius: 4px;
}

.column-name {
  max-width: 110px;
  overflow: hidden;
  font-size: var(--yd-font-xs);
  text-overflow: ellipsis;
  white-space: nowrap;
  color: var(--el-text-color-regular);
}

.hint {
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);

  code {
    padding: 1px 4px;
    font-family: 'Cascadia Mono', Consolas, monospace;
    background: var(--el-fill-color);
    border-radius: 3px;
  }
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

.block-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
}

.block-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
}

.width-note {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.preview-scroll {
  overflow: auto;
  max-height: 280px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
}

.md-preview {
  width: 100%;
  border-collapse: collapse;
  font-size: var(--yd-font-xs);

  th,
  td {
    padding: 6px 12px;
    border-bottom: 1px solid var(--el-border-color-lighter);
    white-space: nowrap;
  }

  th {
    font-weight: 600;
    background: var(--el-fill-color-light);
    position: sticky;
    top: 0;
  }

  tbody tr:nth-child(even) {
    background: var(--el-fill-color-lighter);
  }

  tbody tr:hover {
    background: var(--el-fill-color);
  }
}
</style>
