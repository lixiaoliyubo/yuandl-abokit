<script setup lang="ts">

import type { DropLoadOptions } from '@/directives/dropLoad'
import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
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
  type MdTableOptions,
} from '@/utils/mdTable'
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

const sourceMode = ref<'delimited' | 'markdown'>('delimited')
const input = ref('')
const delimiter = ref('\t')
const options = ref<MdTableOptions>({ ...DEFAULT_OPTIONS })
const aligns = ref<ColumnAlign[]>([])
const notes = ref<string[]>([])

function toMessage(cause: unknown): string {
  return cause instanceof Error ? cause.message : String(cause)
}

async function copyText(text: string, label = '内容'): Promise<void> {
  if (!text) {
    return
  }
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success(`${label}已复制`)
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${toMessage(cause)}`)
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

function setAllAlign(align: ColumnAlign): void {
  options.value.align = align
  aligns.value = aligns.value.map(() => align)
}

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
  ElMessage.success('已载入示例')
}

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
      ElMessage.info('剪贴板里没有文本')
      return
    }
    input.value = text
    if (sourceMode.value === 'delimited') {
      delimiter.value = guessDelimiter(text)
    }
    ElMessage.success('已粘贴')
  } catch (cause: unknown) {
    ElMessage.error(`读取剪贴板失败：${toMessage(cause)}`)
  }
}

async function openFile(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: '选择表格或文本文件',
      filter: '表格与文本 (*.csv;*.tsv;*.txt;*.md)|*.csv;*.tsv;*.txt;*.md|所有文件 (*.*)|*.*',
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
    ElMessage.success(`已载入 ${picked.paths[0]}`)
  } catch (cause: unknown) {
    ElMessage.error(`打开文件失败：${toMessage(cause)}`)
  }
}

async function saveOutput(): Promise<void> {
  try {
    const target = await hostApi.file.pickSave({
      title: '保存 Markdown 表格',
      filter: 'Markdown (*.md)|*.md|文本 (*.txt)|*.txt',
      fileName: 'table.md',
    })
    if (target.canceled || !target.path) {
      return
    }
    await hostApi.file.writeText(target.path, output.value)
    ElMessage.success(`已保存到 ${target.path}`)
  } catch (cause: unknown) {
    ElMessage.error(`保存失败：${toMessage(cause)}`)
  }
}

const dropLoad: DropLoadOptions = {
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
  hint: '松开载入表格文件',
}

const alignLabel: Record<ColumnAlign, string> = {
  none: '—',
  left: '左',
  center: '中',
  right: '右',
}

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
          <el-radio-button value="delimited">CSV / TSV / Excel 粘贴</el-radio-button>
          <el-radio-button value="markdown">已有 Markdown 表格</el-radio-button>
        </el-radio-group>

        <template v-if="sourceMode === 'delimited'">
          <span class="bar-label">分隔符</span>
          <el-radio-group v-model="delimiter" size="small">
            <el-radio-button value="\t">Tab</el-radio-button>
            <el-radio-button value=",">逗号</el-radio-button>
            <el-radio-button value=";">分号</el-radio-button>
            <el-radio-button value="|">竖线</el-radio-button>
          </el-radio-group>
        </template>

        <el-checkbox v-model="options.headerRow" size="small">首行是表头</el-checkbox>
        <el-checkbox v-model="options.pad" size="small">对齐列宽</el-checkbox>
        <el-checkbox v-model="options.escapePipe" size="small">转义竖线</el-checkbox>
        <el-checkbox v-model="options.leadingPipe" size="small">首尾竖线</el-checkbox>

        <div class="bar-actions">
          <el-button size="small" @click="loadDemo('simple')">示例</el-button>
          <el-button size="small" @click="loadDemo('wide')">宽表示例</el-button>
          <el-button size="small" text @click="pasteInput">粘贴</el-button>
          <el-button size="small" text :disabled="!fileBridgeAvailable" @click="openFile">打开文件</el-button>
          <el-button size="small" :disabled="!hasOutput" @click="saveOutput">保存</el-button>
          <el-button size="small" :disabled="!hasOutput" @click="copyText(output, '表格')">复制</el-button>
        </div>
      </div>

      <div class="hint">
        从 Excel / WPS 直接选中区域复制，粘进来就是 Tab 分隔（分隔符会自动识别）。
        列宽按<strong>显示宽度</strong>补齐：中日韩字符与全角标点算 2 列，所以中文表格也能对得齐。
        单元格内的 <code>|</code> 会转义成 <code>\\|</code>，换行会换成 <code>{{ options.lineBreakMark }}</code>。
      </div>
    </el-card>

    <el-card v-if="table.columns > 0" shadow="never" class="align-card">
      <div class="align-row">
        <span class="bar-label">列对齐</span>
        <el-button size="small" text @click="setAllAlign('none')">全无</el-button>
        <el-button size="small" text @click="setAllAlign('left')">全左</el-button>
        <el-button size="small" text @click="setAllAlign('center')">全中</el-button>
        <el-button size="small" text @click="setAllAlign('right')">全右</el-button>
        <span class="divider" />
        <div class="column-list">
          <div v-for="(name, index) in headers" :key="index" class="column-item">
            <span class="column-name" :title="name">{{ name || `列 ${index + 1}` }}</span>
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
            <span class="pane-title">数据源</span>
            <span class="pane-actions">
              <el-tag v-if="table.rows.length" size="small" effect="plain">
                {{ table.rows.length }} 行 × {{ table.columns }} 列
              </el-tag>
              <el-button size="small" text :disabled="!input" @click="input = ''">清空</el-button>
            </span>
          </div>
        </template>
        <CodeEditor
          v-model="input"
          class="editor"
          :language="null"
          :placeholder="sourceMode === 'markdown' ? '粘贴已有 Markdown 表格，可改列宽与对齐' : '从 Excel 复制后直接粘贴，或贴 CSV / TSV'"
        />
        <div v-if="notes.length" class="notes">
          <div v-for="(note, index) in notes" :key="index" class="note-item">· {{ note }}</div>
        </div>
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">Markdown 结果</span>
            <span class="pane-actions">
              <el-tag v-if="output" size="small" effect="plain">{{ output.split('\n').length }} 行</el-tag>
              <el-button size="small" text :disabled="!hasOutput" @click="copyText(output, '表格')">复制</el-button>
            </span>
          </div>
        </template>
        <CodeEditor :model-value="output" class="editor" :language="null" placeholder="生成结果" readonly />
      </el-card>
    </div>

    <el-card v-if="hasOutput" shadow="never" class="block">
      <div class="block-header">
        <span class="block-title">预览（渲染效果）</span>
        <span class="block-actions">
          <span class="width-note">最长行显示宽度 {{ Math.max(...output.split('\n').map((line) => displayWidth(line))) }} 列</span>
        </span>
      </div>
      <div class="preview-scroll">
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
  font-size: 13px;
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
  font-size: 12px;
  text-overflow: ellipsis;
  white-space: nowrap;
  color: var(--el-text-color-regular);
}

.hint {
  font-size: 12px;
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
  font-size: 13px;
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
  font-size: 12px;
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
  font-size: 13px;
  font-weight: 600;
}

.width-note {
  font-size: 12px;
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
  font-size: 13px;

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
