<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import type { DropLoadOptions } from '@/directives/dropLoad'
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { ElMessage } from 'element-plus'
import CodeEditor from '@/components/CodeEditor.vue'
import { hostApi, isDomainAvailable } from '@/api/host'
import {
  DEFAULT_OPTIONS,
  DEMO_TEXT,
  REGEX_PRESETS,
  computeStats,
  describeVolume,
  frequency,
  processLines,
  regexGroup,
  splitLines,
  type DedupCase,
  type FrequencyRow,
  type LineProcessOptions,
  type RegexGroupResult,
  type SortMode,
} from '@/utils/textSort'
import { CopyDocument, Delete, Document, DocumentChecked, DocumentCopy, FolderOpened, RefreshLeft } from '@element-plus/icons-vue'
defineOptions({ name: "utility-text-sort" });

/**
 * 文本排序 / 去重 / 统计
 * ----------------------------------------------------------------------------
 * 一个页面覆盖「拿到一堆行之后最常做的六件事」：
 *   1. **排序**：字典序 / 自然序（item2 < item10）/ 长度 / 随机 / 反转；
 *   2. **去重**：保留首次 / 保留末次，可比对时忽略大小写与首尾空格；
 *   3. **清洗**：修剪首尾空格、删空行 / 全空白行；
 *   4. **前后缀**：统一加前缀（拼 SQL IN）、加后缀（拼 JSON 数组）、去掉已有前缀、左右包裹；
 *   5. **行号**：`1.` / `1)` / 制表符三种风格；
 *   6. **统计**：行/词/字/字节 + 重复行数 + 最长行 + 词频 Top N + 正则分组统计。
 *
 * 结果面板永远由「输入 + 选项」实时推导（computed），没有「转换」按钮 ——
 * 这类操作都是纯计算，光标动一下就出结果的交互比点按钮更顺手。
 */

const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const fileBridgeAvailable = computed(() => isDomainAvailable('file'))

const { t } = useI18n()

const input = ref('')
const output = ref('')
const options = ref<LineProcessOptions>({ ...DEFAULT_OPTIONS })
const newline = ref<'\n' | '\r\n'>('\n')

/** 面板 Tab：清洗结果 / 统计 / 词频 / 正则分组 */
const activeTab = ref<'result' | 'stats' | 'freq' | 'regex'>('result')

/** 转换为消息。 */
function toMessage(cause: unknown): string {
  return formatHostError(cause)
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
    ElMessage.success(t('pages.textSort.copied', { label }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.textSort.copyFailed', { msg: toMessage(cause) }))
  }
}

/* -------------------------------------------------------------------------- */
/* 实时处理                                                                     */
/* -------------------------------------------------------------------------- */

const result = computed(() => processLines(input.value, options.value, newline.value))
const stats = computed(() => computeStats(input.value))
const outputStats = computed(() => computeStats(output.value))

// 结果单向写回 output。用 watch + immediate 而不是直接绑定 computed：
// CodeEditor 的只读视图靠「外部赋值 → 对比文档 → dispatch」，给它一个稳定的 ref 更省事。
watch(
  result,
  (value) => {
    output.value = value.text
  },
  { immediate: true },
)

const hasInput = computed(() => input.value.length > 0)
const removedLines = computed(() => Math.max(0, result.value.before - result.value.after))

const SORT_OPTIONS: Array<{ value: SortMode; labelKey: string; hintKey: string }> = [
  { value: 'none', labelKey: 'pages.textSort.sort.none', hintKey: 'pages.textSort.sort.noneHint' },
  { value: 'asc', labelKey: 'pages.textSort.sort.asc', hintKey: 'pages.textSort.sort.ascHint' },
  { value: 'desc', labelKey: 'pages.textSort.sort.desc', hintKey: 'pages.textSort.sort.descHint' },
  { value: 'natural', labelKey: 'pages.textSort.sort.natural', hintKey: 'pages.textSort.sort.naturalHint' },
  { value: 'length-asc', labelKey: 'pages.textSort.sort.lengthAsc', hintKey: 'pages.textSort.sort.lengthAscHint' },
  { value: 'length-desc', labelKey: 'pages.textSort.sort.lengthDesc', hintKey: 'pages.textSort.sort.lengthDescHint' },
  { value: 'random', labelKey: 'pages.textSort.sort.random', hintKey: 'pages.textSort.sort.randomHint' },
  { value: 'reverse', labelKey: 'pages.textSort.sort.reverse', hintKey: 'pages.textSort.sort.reverseHint' },
]

const DEDUP_CASE_OPTIONS: Array<{ value: DedupCase; labelKey: string }> = [
  { value: 'exact', labelKey: 'pages.textSort.dedupCase.exact' },
  { value: 'ignore-case', labelKey: 'pages.textSort.dedupCase.ignoreCase' },
  { value: 'trim', labelKey: 'pages.textSort.dedupCase.trim' },
  { value: 'trim-ignore-case', labelKey: 'pages.textSort.dedupCase.trimIgnoreCase' },
]

/** 有选项被改动过（用于「恢复默认」按钮的禁用态） */
const optionsDirty = computed(
  () => JSON.stringify(options.value) !== JSON.stringify(DEFAULT_OPTIONS) || newline.value !== '\n',
)

/** 重置选项。 */
function resetOptions(): void {
  options.value = { ...DEFAULT_OPTIONS }
  newline.value = '\n'
  ElMessage.success(t('pages.textSort.optionsReset'))
}

/* -------------------------------------------------------------------------- */
/* 输入动作                                                                     */
/* -------------------------------------------------------------------------- */

async function loadDemo(): Promise<void> {
  input.value = DEMO_TEXT
  activeTab.value = 'result'
  // 示例里混着大小写与重复行，顺手演示「排序去重」的效果
  ElMessage.success(t('pages.textSort.demoLoaded'))
}

/** 清空全部。 */
function clearAll(): void {
  input.value = ''
  ElMessage.info(t('pages.textSort.cleared'))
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
    if (!text) {
      ElMessage.info(t('pages.textSort.clipboardEmpty'))
      return
    }
    input.value = text
    ElMessage.success(t('pages.textSort.clipboardLoaded'))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.textSort.readClipboardFailed', { msg: toMessage(cause) }))
  }
}

/** 打开文件。 */
async function openFile(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.textSort.pickOpenTitle'),
      // 🔴 原生 filter 用 `|` 分隔「描述|通配符」，而 `|` 又是 vue-i18n 的复数分隔符
      //    → 词条里拆成不含 `|` 的短句，这里再拼回去。
      filter: [
        t('pages.textSort.filterTextDesc'),
        t('pages.textSort.filterTextPattern'),
        t('pages.textSort.filterAllDesc'),
        t('pages.textSort.filterAllPattern'),
      ].join('|'),
    })
    if (picked.canceled || picked.paths.length === 0) {
      return
    }
    const read = await hostApi.file.readText(picked.paths[0])
    input.value = read.text
    ElMessage.success(t('pages.textSort.fileLoaded', { path: picked.paths[0] }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.textSort.openFileFailed', { msg: toMessage(cause) }))
  }
}

/** 保存输出。 */
async function saveOutput(): Promise<void> {
  try {
    const target = await hostApi.file.pickSave({
      title: t('pages.textSort.pickSaveTitle'),
      filter: [
        t('pages.textSort.filterPlainTextDesc'),
        t('pages.textSort.filterPlainTextPattern'),
      ].join('|'),
      fileName: 'result.txt',
    })
    if (target.canceled || !target.path) {
      return
    }
    await hostApi.file.writeText(target.path, output.value)
    ElMessage.success(t('pages.textSort.savedTo', { path: target.path }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.textSort.saveFailed', { msg: toMessage(cause) }))
  }
}

/**
 * 拖放载入参数。
 * 🔴 用 `computed` 而非常量对象 —— 指令不是组件，拿不到响应式 locale，
 *    但指令的 `updated` 钩子会用 `binding.value.hint` 重写遮罩文案，
 *    所以这里必须让 hint 随语言变化重新求值。
 */
const dropLoad = computed<DropLoadOptions>(() => ({
  exts: ['.txt', '.log', '.csv', '.md', '.json', '.sql', '.tsv', '.ini', '.yaml', '.yml'],
  onLoad: (content) => {
    input.value = content
    activeTab.value = 'result'
  },
  hintKey: 'pages.textSort.dropHint',
}))

/* -------------------------------------------------------------------------- */
/* 统计 / 词频 / 正则                                                            */
/* -------------------------------------------------------------------------- */

const freqUnit = ref<'line' | 'word' | 'char'>('word')
const freqIgnoreCase = ref(true)
const freqSplitChars = ref('，、;|')
const freqRows = computed<FrequencyRow[]>(() => frequency(input.value, freqUnit.value, freqSplitChars.value, freqIgnoreCase.value))
const freqTotal = computed(() => freqRows.value.reduce((sum, row) => sum + row.count, 0))
const freqTop = computed(() => freqRows.value.slice(0, 200))

const regexPattern = ref('(\\w+)\\s*[=:]')
const regexFlags = ref('gm')
const regexResult = computed<RegexGroupResult>(() => regexGroup(input.value, regexPattern.value, regexFlags.value))
const regexTop = computed(() => regexResult.value.groups.slice(0, 200))

/** 使用预设。 */
function usePreset(pattern: string): void {
  regexPattern.value = pattern
  // 提取类正则不关心大小写，统一带 m（逐行）+ g
  regexFlags.value = 'gm'
}

/** 把分组统计的「键 → 次数」导出成 CSV，方便丢进 Excel 继续算 */
async function copyRegexTable(): Promise<void> {
  const rows = regexResult.value.groups
  if (rows.length === 0) {
    return
  }
  const lines = [
    t('pages.textSort.csvHeaderRegex'),
    ...rows.map((row) => `"${row.key.replace(/"/g, '""')}",${row.count},"${row.sample.replace(/"/g, '""')}"`),
  ]
  await copyText(lines.join('\n'), t('pages.textSort.copyLabelRegexCsv'))
}

/** 复制 Freq 数据表。 */
async function copyFreqTable(): Promise<void> {
  const rows = freqRows.value
  if (rows.length === 0) {
    return
  }
  const lines = [
    t('pages.textSort.csvHeaderFreq'),
    ...rows.map((row) => `"${row.value.replace(/"/g, '""')}",${row.count},${row.ratio}`),
  ]
  await copyText(lines.join('\n'), t('pages.textSort.copyLabelFreqCsv'))
}

/** 只保留词频 Top N（把结果写回输入，便于再处理） */
function keepTopFreq(limit: number): void {
  const kept = freqRows.value.slice(0, limit).map((row) => row.value)
  if (kept.length === 0) {
    return
  }
  input.value = kept.join('\n')
  activeTab.value = 'result'
  ElMessage.success(t('pages.textSort.topKept', { count: kept.length }))
}

/* -------------------------------------------------------------------------- */
/* 预设：把常见的一次性需求做成按钮                                              */
/* -------------------------------------------------------------------------- */

/** 拼 SQL IN 列表：'a', 'b', 'c' */
function presetSqlIn(): void {
  options.value = { ...DEFAULT_OPTIONS, trim: true, blank: 'remove', dedup: 'keep-first', dedupCase: 'trim', affix: 'wrap', wrapLeft: "'", wrapRight: "'," }
  activeTab.value = 'result'
}

/** 拼 JSON 数组元素："a", */
function presetJsonArray(): void {
  options.value = { ...DEFAULT_OPTIONS, trim: true, blank: 'remove', dedup: 'keep-first', affix: 'wrap', wrapLeft: '"', wrapRight: '",' }
  activeTab.value = 'result'
}

/** 排序去重一条龙（最常用） */
function presetSortUnique(): void {
  options.value = { ...DEFAULT_OPTIONS, trim: true, blank: 'remove', sort: 'natural', sortIgnoreCase: true, dedup: 'keep-first', dedupCase: 'trim-ignore-case' }
  activeTab.value = 'result'
}

/** 行数预览（前 3 行 + 总行数） */
const previewNote = computed(() => {
  const lines = splitLines(output.value)
  if (lines.length === 0) {
    return t('pages.textSort.previewEmpty')
  }
  const head = lines.slice(0, 3).join(' / ')
  return lines.length > 3
    ? t('pages.textSort.previewHead', { head, count: lines.length })
    : head
})
</script>

<template>
  <div class="text-sort" v-drop-load="dropLoad">
    <el-card shadow="never" class="options">
      <div class="option-row">
        <span class="option-label">{{ t('pages.textSort.labelSort') }}</span>
        <el-select v-model="options.sort" class="w-150">
          <el-option v-for="item in SORT_OPTIONS" :key="item.value" :label="t(item.labelKey)" :value="item.value">
            <span>{{ t(item.labelKey) }}</span>
            <span class="option-hint">{{ t(item.hintKey) }}</span>
          </el-option>
        </el-select>

        <span class="option-label">{{ t('pages.textSort.labelDedup') }}</span>
        <el-radio-group v-model="options.dedup">
          <el-radio-button value="off">{{ t('pages.textSort.dedup.off') }}</el-radio-button>
          <el-radio-button value="keep-first">{{ t('pages.textSort.dedup.keepFirst') }}</el-radio-button>
          <el-radio-button value="keep-last">{{ t('pages.textSort.dedup.keepLast') }}</el-radio-button>
        </el-radio-group>

        <el-select v-model="options.dedupCase" class="w-150" :disabled="options.dedup === 'off'">
          <el-option v-for="item in DEDUP_CASE_OPTIONS" :key="item.value" :label="t(item.labelKey)" :value="item.value" />
        </el-select>
      </div>

      <div class="option-row">
        <span class="option-label">{{ t('pages.textSort.labelBlank') }}</span>
        <el-radio-group v-model="options.blank">
          <el-radio-button value="keep">{{ t('pages.textSort.blank.keep') }}</el-radio-button>
          <el-radio-button value="remove">{{ t('pages.textSort.blank.remove') }}</el-radio-button>
          <el-radio-button value="trim-blank">{{ t('pages.textSort.blank.trimBlank') }}</el-radio-button>
        </el-radio-group>

        <el-checkbox v-model="options.trim">{{ t('pages.textSort.optTrim') }}</el-checkbox>
        <el-checkbox v-model="options.sortIgnoreCase">{{ t('pages.textSort.optSortIgnoreCase') }}</el-checkbox>

        <span class="option-label">{{ t('pages.textSort.labelLineNumber') }}</span>
        <el-radio-group v-model="options.lineNumber">
          <el-radio-button value="off">{{ t('pages.textSort.lineNumber.off') }}</el-radio-button>
          <el-radio-button value="dot">{{ t('pages.textSort.lineNumber.dot') }}</el-radio-button>
          <el-radio-button value="paren">{{ t('pages.textSort.lineNumber.paren') }}</el-radio-button>
          <el-radio-button value="tab">{{ t('pages.textSort.lineNumber.tab') }}</el-radio-button>
        </el-radio-group>
        <el-input-number
          v-if="options.lineNumber !== 'off'"
          v-model="options.lineNumberStart"
          :min="0"
          :max="99999"
          :step="1"
          size="small"
          controls-position="right"
          class="w-100"
        />

        <span class="option-label">{{ t('pages.textSort.labelNewline') }}</span>
        <el-radio-group v-model="newline">
          <el-radio-button value="\n">LF</el-radio-button>
          <el-radio-button value="\r\n">CRLF</el-radio-button>
        </el-radio-group>
      </div>

      <div class="option-row">
        <span class="option-label">{{ t('pages.textSort.labelAffix') }}</span>
        <el-select v-model="options.affix" class="w-130">
          <el-option :label="t('pages.textSort.affix.prefixAdd')" value="prefix-add" />
          <el-option :label="t('pages.textSort.affix.suffixAdd')" value="suffix-add" />
          <el-option :label="t('pages.textSort.affix.prefixRemove')" value="prefix-remove" />
          <el-option :label="t('pages.textSort.affix.suffixRemove')" value="suffix-remove" />
          <el-option :label="t('pages.textSort.affix.wrap')" value="wrap" />
        </el-select>

        <template v-if="options.affix === 'wrap'">
          <el-input v-model="options.wrapLeft" class="w-90" :placeholder="t('pages.textSort.placeholderWrapLeft')" />
          <el-input v-model="options.wrapRight" class="w-90" :placeholder="t('pages.textSort.placeholderWrapRight')" />
        </template>
        <el-input
          v-else
          v-model="options.affixText"
          class="w-220"
          :placeholder="
            options.affix.endsWith('add')
              ? t('pages.textSort.placeholderAffixAdd')
              : t('pages.textSort.placeholderAffixRemove')
          "
        />

        <span class="preset-group">
          <el-button size="small" text :icon="RefreshLeft" @click="presetSqlIn">{{ t('pages.textSort.presetSqlIn') }}</el-button>
          <el-button size="small" text :icon="RefreshLeft" @click="presetJsonArray">{{ t('pages.textSort.presetJsonArray') }}</el-button>
          <el-button size="small" text :icon="RefreshLeft" @click="presetSortUnique">{{ t('pages.textSort.presetSortUnique') }}</el-button>
        </span>

        <div class="option-actions">
          <el-button :disabled="optionsDirty === false" :icon="RefreshLeft" @click="resetOptions">{{ t('pages.textSort.btnResetOptions') }}</el-button>
          <el-button :icon="Document" @click="loadDemo">{{ t('pages.textSort.btnDemo') }}</el-button>
          <el-button :disabled="!hasInput" :icon="Delete" @click="clearAll">{{ t('pages.textSort.btnClear') }}</el-button>
        </div>
      </div>

      <div class="hint">
        {{ t('pages.textSort.hint') }}
      </div>
    </el-card>

    <div class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.textSort.paneInput') }}</span>
            <span class="pane-actions">
              <el-tag v-if="hasInput" size="small" effect="plain">{{ t('pages.textSort.inputStats', { lines: stats.lines, chars: stats.chars }) }}</el-tag>
              <el-button size="small" text :icon="DocumentCopy" @click="pasteInput">{{ t('pages.textSort.btnPaste') }}</el-button>
              <el-button size="small" text :disabled="!fileBridgeAvailable" :icon="FolderOpened" @click="openFile">{{ t('pages.textSort.btnOpenFile') }}</el-button>
            </span>
          </div>
        </template>
        <CodeEditor v-model="input" class="editor" :language="null" :placeholder="t('pages.textSort.placeholderInput')" />
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.textSort.copyLabelResult') }}</span>
            <span class="pane-actions">
              <el-tag v-if="removedLines > 0" size="small" type="success" effect="plain">{{ t('pages.textSort.removedLines', { count: removedLines }) }}</el-tag>
              <el-tag v-if="output" size="small" effect="plain">{{ t('pages.textSort.outputStats', { lines: outputStats.lines, size: describeVolume(outputStats.bytes) }) }}</el-tag>
              <el-button size="small" text :disabled="!output" :icon="DocumentChecked" @click="saveOutput">{{ t('pages.textSort.btnSave') }}</el-button>
              <el-button size="small" text :disabled="!output" :icon="CopyDocument" @click="copyText(output, t('pages.textSort.copyLabelResult'))">{{ t('pages.textSort.btnCopy') }}</el-button>
            </span>
          </div>
        </template>
        <div class="tab-bar">
          <el-radio-group v-model="activeTab" size="small">
            <el-radio-button value="result">{{ t('pages.textSort.tabResult') }}</el-radio-button>
            <el-radio-button value="stats">{{ t('pages.textSort.tabStats') }}</el-radio-button>
            <el-radio-button value="freq">{{ t('pages.textSort.tabFreq') }}</el-radio-button>
            <el-radio-button value="regex">{{ t('pages.textSort.tabRegex') }}</el-radio-button>
          </el-radio-group>
          <span class="tab-note">{{ previewNote }}</span>
        </div>

        <CodeEditor
          v-if="activeTab === 'result'"
          class="editor"
          :model-value="output"
          :language="null"
          :placeholder="t('pages.textSort.placeholderResult')"
          readonly
        />

        <div v-else-if="activeTab === 'stats'" class="scroll-body">
          <div class="stat-grid">
            <div class="stat-cell"><span class="stat-label">{{ t('pages.textSort.statLines') }}</span><span class="stat-value">{{ stats.lines }}</span></div>
            <div class="stat-cell"><span class="stat-label">{{ t('pages.textSort.statNonEmptyLines') }}</span><span class="stat-value">{{ stats.nonEmptyLines }}</span></div>
            <div class="stat-cell"><span class="stat-label">{{ t('pages.textSort.labelBlank') }}</span><span class="stat-value">{{ stats.blankLines }}</span></div>
            <div class="stat-cell"><span class="stat-label">{{ t('pages.textSort.statUniqueLines') }}</span><span class="stat-value">{{ stats.uniqueLines }}</span></div>
            <div class="stat-cell"><span class="stat-label">{{ t('pages.textSort.statDuplicateLines') }}</span><span class="stat-value">{{ stats.duplicateLines }}</span></div>
            <div class="stat-cell"><span class="stat-label">{{ t('pages.textSort.statChars') }}</span><span class="stat-value">{{ stats.chars }}</span></div>
            <div class="stat-cell"><span class="stat-label">{{ t('pages.textSort.statCodePoints') }}</span><span class="stat-value">{{ stats.codePoints }}</span></div>
            <div class="stat-cell"><span class="stat-label">{{ t('pages.textSort.statWords') }}</span><span class="stat-value">{{ stats.words }}</span></div>
            <div class="stat-cell"><span class="stat-label">{{ t('pages.textSort.statBytes') }}</span><span class="stat-value">{{ describeVolume(stats.bytes) }}</span></div>
          </div>

          <el-descriptions :column="1" border size="small" class="longest">
            <el-descriptions-item :label="t('pages.textSort.statLongest')">
              <template v-if="stats.longest.length">
                {{ t('pages.textSort.statLongestValue', { length: stats.longest.length, line: stats.longest.line }) }}
              </template>
              <template v-else>—</template>
            </el-descriptions-item>
          </el-descriptions>

          <div class="note">
            {{ t('pages.textSort.noteStats') }}
          </div>
        </div>

        <div v-else-if="activeTab === 'freq'" class="scroll-body">
          <div class="tool-row">
            <el-radio-group v-model="freqUnit" size="small">
              <el-radio-button value="line">{{ t('pages.textSort.freqUnitLine') }}</el-radio-button>
              <el-radio-button value="word">{{ t('pages.textSort.freqUnitWord') }}</el-radio-button>
              <el-radio-button value="char">{{ t('pages.textSort.freqUnitChar') }}</el-radio-button>
            </el-radio-group>
            <el-checkbox v-if="freqUnit !== 'char'" v-model="freqIgnoreCase" size="small">{{ t('pages.textSort.freqIgnoreCase') }}</el-checkbox>
            <template v-if="freqUnit === 'word'">
              <span class="tool-label">{{ t('pages.textSort.freqLabelSeparator') }}</span>
              <el-input v-model="freqSplitChars" size="small" class="w-160" :placeholder="t('pages.textSort.freqPlaceholderSeparator')" />
            </template>
            <span class="tool-total">{{ t('pages.textSort.freqTotal', { kinds: freqRows.length, total: freqTotal }) }}</span>
            <el-button size="small" text :disabled="freqRows.length === 0" @click="keepTopFreq(50)">{{ t('pages.textSort.btnKeepTop50') }}</el-button>
            <el-button size="small" text :disabled="freqRows.length === 0" :icon="CopyDocument" @click="copyFreqTable">{{ t('pages.textSort.btnCopyCsv') }}</el-button>
          </div>

          <el-empty v-if="freqRows.length === 0" :description="t('pages.textSort.freqEmpty')" :image-size="80" />
          <el-table v-else :data="freqTop" class="yd-zebra" size="small" height="100%" stripe>
            <el-table-column type="index" label="#" width="56" />
            <el-table-column prop="value" :label="t('pages.textSort.colValue')" min-width="180" show-overflow-tooltip />
            <el-table-column prop="count" :label="t('pages.textSort.colCount')" width="90" align="right" sortable />
            <el-table-column :label="t('pages.textSort.colRatio')" width="140">
              <template #default="{ row }">
                <div class="ratio-cell">
                  <el-progress :percentage="Math.min(100, row.ratio)" :show-text="false" :stroke-width="6" />
                  <span class="ratio-text">{{ row.ratio }}%</span>
                </div>
              </template>
            </el-table-column>
            <el-table-column width="70" align="right">
              <template #default="{ row }">
                <el-button size="small" text :icon="CopyDocument" @click="copyText(row.value, t('pages.textSort.copyLabelRow'))">{{ t('pages.textSort.btnCopy') }}</el-button>
              </template>
            </el-table-column>
          </el-table>
        </div>

        <div v-else class="scroll-body">
          <div class="tool-row">
            <span class="tool-label">{{ t('pages.textSort.regexLabel') }}</span>
            <el-input v-model="regexPattern" size="small" class="w-260" :placeholder="t('pages.textSort.regexPlaceholder')">
              <template #prepend>/</template>
              <template #append>/{{ regexFlags }}</template>
            </el-input>
            <el-input v-model="regexFlags" size="small" class="w-80" placeholder="gim" />
            <el-select size="small" class="w-150" :placeholder="t('pages.textSort.regexPresetCommon')" :model-value="''" @change="usePreset">
              <el-option v-for="preset in REGEX_PRESETS" :key="preset.labelKey" :label="t(preset.labelKey)" :value="preset.pattern" />
            </el-select>
            <el-tag v-if="regexResult.ok" size="small" effect="plain">{{ t('pages.textSort.regexHits', { matches: regexResult.matches, lines: regexResult.hitLines }) }}</el-tag>
            <el-button size="small" text :disabled="regexResult.groups.length === 0" :icon="CopyDocument" @click="copyRegexTable">{{ t('pages.textSort.btnCopyCsv') }}</el-button>
          </div>

          <el-alert v-if="regexResult.error" type="error" :closable="false" show-icon :title="t('pages.textSort.regexErrorTitle')" :description="regexResult.error" />

          <el-empty v-else-if="regexResult.groups.length === 0" :description="t('pages.textSort.regexEmpty')" :image-size="80" />
          <el-table v-else :data="regexTop" class="yd-zebra" size="small" height="100%" stripe>
            <el-table-column type="index" label="#" width="56" />
            <el-table-column prop="key" :label="t('pages.textSort.colGroupKey')" min-width="160" show-overflow-tooltip />
            <el-table-column prop="count" :label="t('pages.textSort.colCount')" width="90" align="right" sortable />
            <el-table-column prop="sample" :label="t('pages.textSort.colSample')" min-width="220" show-overflow-tooltip />
          </el-table>
          <div class="note">
            {{ t('pages.textSort.noteRegex') }}
          </div>
        </div>
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.text-sort {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.options {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 12px 16px;
  }
}

.option-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.option-label {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.option-hint {
  float: right;
  margin-left: 16px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
}

.option-actions {
  display: flex;
  gap: 8px;
  margin-left: auto;
}

.preset-group {
  display: inline-flex;
  gap: 2px;
  padding-left: 8px;
  border-left: 1px solid var(--el-border-color-lighter);
}

.w-80 {
  width: 80px;
}

.w-90 {
  width: 90px;
}

.w-100 {
  width: 100px;
}

.w-130 {
  width: 130px;
}

.w-150 {
  width: 150px;
}

.w-160 {
  width: 160px;
}

.w-220 {
  width: 220px;
}

.w-260 {
  width: 260px;
}

.hint {
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-secondary);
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
    display: flex;
    flex-direction: column;
    gap: 8px;
    flex: 1;
    min-height: 0;
    padding: 12px;
  }
}

.pane-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
}

.pane-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
}

.pane-actions {
  display: flex;
  align-items: center;
  gap: 6px;
}

.editor {
  flex: 1;
  min-height: 0;
}

.tab-bar {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-shrink: 0;
}

.tab-note {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
  text-overflow: ellipsis;
  white-space: nowrap;
}

.scroll-body {
  display: flex;
  flex-direction: column;
  gap: 10px;
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.stat-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(110px, 1fr));
  gap: 8px;
  flex-shrink: 0;
}

.stat-cell {
  display: flex;
  flex-direction: column;
  gap: 2px;
  padding: 8px 12px;
  background: var(--el-fill-color-light);
  border-radius: 6px;
}

.stat-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.stat-value {
  font-size: var(--yd-font-md);
  font-weight: 600;
  font-variant-numeric: tabular-nums;
  color: var(--el-color-primary);
}

.longest {
  flex-shrink: 0;
}

.note {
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

.tool-row {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
  flex-shrink: 0;
}

.tool-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.tool-total {
  margin-left: auto;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  font-variant-numeric: tabular-nums;
}

.ratio-cell {
  display: flex;
  align-items: center;
  gap: 8px;

  :deep(.el-progress) {
    flex: 1;
    min-width: 0;
  }
}

.ratio-text {
  width: 46px;
  font-size: var(--yd-font-xs);
  font-variant-numeric: tabular-nums;
  text-align: right;
  color: var(--el-text-color-secondary);
}
</style>
