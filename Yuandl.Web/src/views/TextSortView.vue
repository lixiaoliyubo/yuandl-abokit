<script setup lang="ts">

import type { DropLoadOptions } from '@/directives/dropLoad'
import { computed, ref, watch } from 'vue'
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

const input = ref('')
const output = ref('')
const options = ref<LineProcessOptions>({ ...DEFAULT_OPTIONS })
const newline = ref<'\n' | '\r\n'>('\n')

/** 面板 Tab：清洗结果 / 统计 / 词频 / 正则分组 */
const activeTab = ref<'result' | 'stats' | 'freq' | 'regex'>('result')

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

const SORT_OPTIONS: Array<{ value: SortMode; label: string; hint: string }> = [
  { value: 'none', label: '不排序', hint: '保持原始顺序' },
  { value: 'asc', label: '升序 A→Z', hint: '按码位比较' },
  { value: 'desc', label: '降序 Z→A', hint: '按码位比较' },
  { value: 'natural', label: '自然序', hint: 'item2 排在 item10 前' },
  { value: 'length-asc', label: '长度 短→长', hint: '等长保持原序' },
  { value: 'length-desc', label: '长度 长→短', hint: '等长保持原序' },
  { value: 'random', label: '随机打乱', hint: 'Fisher–Yates 洗牌' },
  { value: 'reverse', label: '反转', hint: '行序倒过来' },
]

const DEDUP_CASE_OPTIONS: Array<{ value: DedupCase; label: string }> = [
  { value: 'exact', label: '完全相同' },
  { value: 'ignore-case', label: '忽略大小写' },
  { value: 'trim', label: '忽略首尾空格' },
  { value: 'trim-ignore-case', label: '两者都忽略' },
]

/** 有选项被改动过（用于「恢复默认」按钮的禁用态） */
const optionsDirty = computed(
  () => JSON.stringify(options.value) !== JSON.stringify(DEFAULT_OPTIONS) || newline.value !== '\n',
)

function resetOptions(): void {
  options.value = { ...DEFAULT_OPTIONS }
  newline.value = '\n'
  ElMessage.success('已恢复默认处理选项')
}

/* -------------------------------------------------------------------------- */
/* 输入动作                                                                     */
/* -------------------------------------------------------------------------- */

async function loadDemo(): Promise<void> {
  input.value = DEMO_TEXT
  activeTab.value = 'result'
  // 示例里混着大小写与重复行，顺手演示「排序去重」的效果
  ElMessage.success('已载入示例文本')
}

function clearAll(): void {
  input.value = ''
  ElMessage.info('已清空')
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
    if (!text) {
      ElMessage.info('剪贴板里没有文本')
      return
    }
    input.value = text
    ElMessage.success('已从剪贴板载入')
  } catch (cause: unknown) {
    ElMessage.error(`读取剪贴板失败：${toMessage(cause)}`)
  }
}

async function openFile(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: '选择文本文件',
      filter: '文本与数据文件 (*.txt;*.log;*.csv;*.md;*.json)|*.txt;*.log;*.csv;*.md;*.json|所有文件 (*.*)|*.*',
    })
    if (picked.canceled || picked.paths.length === 0) {
      return
    }
    const read = await hostApi.file.readText(picked.paths[0])
    input.value = read.text
    ElMessage.success(`已载入 ${picked.paths[0]}`)
  } catch (cause: unknown) {
    ElMessage.error(`打开文件失败：${toMessage(cause)}`)
  }
}

async function saveOutput(): Promise<void> {
  try {
    const target = await hostApi.file.pickSave({
      title: '保存处理结果',
      filter: '文本文件 (*.txt)|*.txt',
      fileName: 'result.txt',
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
  exts: ['.txt', '.log', '.csv', '.md', '.json', '.sql', '.tsv', '.ini', '.yaml', '.yml'],
  onLoad: (content) => {
    input.value = content
    activeTab.value = 'result'
  },
  hint: '松开载入文本',
}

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
  const lines = ['值,次数,示例', ...rows.map((row) => `"${row.key.replace(/"/g, '""')}",${row.count},"${row.sample.replace(/"/g, '""')}"`)]
  await copyText(lines.join('\n'), '分组统计 CSV')
}

async function copyFreqTable(): Promise<void> {
  const rows = freqRows.value
  if (rows.length === 0) {
    return
  }
  const lines = ['值,次数,占比%', ...rows.map((row) => `"${row.value.replace(/"/g, '""')}",${row.count},${row.ratio}`)]
  await copyText(lines.join('\n'), '词频 CSV')
}

/** 只保留词频 Top N（把结果写回输入，便于再处理） */
function keepTopFreq(limit: number): void {
  const kept = freqRows.value.slice(0, limit).map((row) => row.value)
  if (kept.length === 0) {
    return
  }
  input.value = kept.join('\n')
  activeTab.value = 'result'
  ElMessage.success(`已保留出现次数最多的 ${kept.length} 项`)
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

/** 行数预览（前 5 行 + 总行数） */
const previewNote = computed(() => {
  const lines = splitLines(output.value)
  if (lines.length === 0) {
    return '（无内容）'
  }
  const head = lines.slice(0, 3).join(' / ')
  return lines.length > 3 ? `前 3 行：${head} … 共 ${lines.length} 行` : head
})
</script>

<template>
  <div class="text-sort" v-drop-load="dropLoad">
    <el-card shadow="never" class="options">
      <div class="option-row">
        <span class="option-label">排序</span>
        <el-select v-model="options.sort" class="w-150">
          <el-option v-for="item in SORT_OPTIONS" :key="item.value" :label="item.label" :value="item.value">
            <span>{{ item.label }}</span>
            <span class="option-hint">{{ item.hint }}</span>
          </el-option>
        </el-select>

        <span class="option-label">去重</span>
        <el-radio-group v-model="options.dedup">
          <el-radio-button value="off">关</el-radio-button>
          <el-radio-button value="keep-first">保留首次</el-radio-button>
          <el-radio-button value="keep-last">保留末次</el-radio-button>
        </el-radio-group>

        <el-select v-model="options.dedupCase" class="w-150" :disabled="options.dedup === 'off'">
          <el-option v-for="item in DEDUP_CASE_OPTIONS" :key="item.value" :label="item.label" :value="item.value" />
        </el-select>
      </div>

      <div class="option-row">
        <span class="option-label">空行</span>
        <el-radio-group v-model="options.blank">
          <el-radio-button value="keep">保留</el-radio-button>
          <el-radio-button value="remove">删空行</el-radio-button>
          <el-radio-button value="trim-blank">删全空白行</el-radio-button>
        </el-radio-group>

        <el-checkbox v-model="options.trim">修剪首尾空格</el-checkbox>
        <el-checkbox v-model="options.sortIgnoreCase">排序忽略大小写</el-checkbox>

        <span class="option-label">行号</span>
        <el-radio-group v-model="options.lineNumber">
          <el-radio-button value="off">无</el-radio-button>
          <el-radio-button value="dot">1.</el-radio-button>
          <el-radio-button value="paren">1)</el-radio-button>
          <el-radio-button value="tab">Tab</el-radio-button>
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

        <span class="option-label">换行</span>
        <el-radio-group v-model="newline">
          <el-radio-button value="\n">LF</el-radio-button>
          <el-radio-button value="\r\n">CRLF</el-radio-button>
        </el-radio-group>
      </div>

      <div class="option-row">
        <span class="option-label">前后缀</span>
        <el-select v-model="options.affix" class="w-130">
          <el-option label="加前缀" value="prefix-add" />
          <el-option label="加后缀" value="suffix-add" />
          <el-option label="去前缀" value="prefix-remove" />
          <el-option label="去后缀" value="suffix-remove" />
          <el-option label="左右包裹" value="wrap" />
        </el-select>

        <template v-if="options.affix === 'wrap'">
          <el-input v-model="options.wrapLeft" class="w-90" placeholder="左" />
          <el-input v-model="options.wrapRight" class="w-90" placeholder="右" />
        </template>
        <el-input
          v-else
          v-model="options.affixText"
          class="w-220"
          :placeholder="options.affix.endsWith('add') ? '要加的文本' : '要去掉的文本'"
        />

        <span class="preset-group">
          <el-button size="small" text @click="presetSqlIn">SQL IN</el-button>
          <el-button size="small" text @click="presetJsonArray">JSON 数组</el-button>
          <el-button size="small" text @click="presetSortUnique">排序去重</el-button>
        </span>

        <div class="option-actions">
          <el-button :disabled="optionsDirty === false" @click="resetOptions">恢复默认</el-button>
          <el-button @click="loadDemo">示例</el-button>
          <el-button :disabled="!hasInput" @click="clearAll">清空</el-button>
        </div>
      </div>

      <div class="hint">
        处理顺序固定为：修剪 → 空行过滤 → 排序 → 去重 → 前后缀 → 行号。去重放在排序之后，
        这样「排序并去重」保留的一定是排序位置上那一条，结果可预期。
      </div>
    </el-card>

    <div class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">输入</span>
            <span class="pane-actions">
              <el-tag v-if="hasInput" size="small" effect="plain">{{ stats.lines }} 行 / {{ stats.chars }} 字符</el-tag>
              <el-button size="small" text @click="pasteInput">粘贴</el-button>
              <el-button size="small" text :disabled="!fileBridgeAvailable" @click="openFile">打开文件</el-button>
            </span>
          </div>
        </template>
        <CodeEditor v-model="input" class="editor" :language="null" placeholder="粘贴文本，每行一条；或直接把 .txt / .csv / .log 拖进来" />
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">结果</span>
            <span class="pane-actions">
              <el-tag v-if="removedLines > 0" size="small" type="success" effect="plain">少 {{ removedLines }} 行</el-tag>
              <el-tag v-if="output" size="small" effect="plain">{{ outputStats.lines }} 行 / {{ describeVolume(outputStats.bytes) }}</el-tag>
              <el-button size="small" text :disabled="!output" @click="saveOutput">保存</el-button>
              <el-button size="small" text :disabled="!output" @click="copyText(output, '结果')">复制</el-button>
            </span>
          </div>
        </template>
        <div class="tab-bar">
          <el-radio-group v-model="activeTab" size="small">
            <el-radio-button value="result">清洗结果</el-radio-button>
            <el-radio-button value="stats">统计</el-radio-button>
            <el-radio-button value="freq">词频</el-radio-button>
            <el-radio-button value="regex">正则分组</el-radio-button>
          </el-radio-group>
          <span class="tab-note">{{ previewNote }}</span>
        </div>

        <CodeEditor
          v-if="activeTab === 'result'"
          class="editor"
          :model-value="output"
          :language="null"
          placeholder="处理结果实时显示在这里"
          readonly
        />

        <div v-else-if="activeTab === 'stats'" class="scroll-body">
          <div class="stat-grid">
            <div class="stat-cell"><span class="stat-label">行数</span><span class="stat-value">{{ stats.lines }}</span></div>
            <div class="stat-cell"><span class="stat-label">非空行</span><span class="stat-value">{{ stats.nonEmptyLines }}</span></div>
            <div class="stat-cell"><span class="stat-label">空行</span><span class="stat-value">{{ stats.blankLines }}</span></div>
            <div class="stat-cell"><span class="stat-label">不同行</span><span class="stat-value">{{ stats.uniqueLines }}</span></div>
            <div class="stat-cell"><span class="stat-label">重复行</span><span class="stat-value">{{ stats.duplicateLines }}</span></div>
            <div class="stat-cell"><span class="stat-label">字符</span><span class="stat-value">{{ stats.chars }}</span></div>
            <div class="stat-cell"><span class="stat-label">码点</span><span class="stat-value">{{ stats.codePoints }}</span></div>
            <div class="stat-cell"><span class="stat-label">词数</span><span class="stat-value">{{ stats.words }}</span></div>
            <div class="stat-cell"><span class="stat-label">字节</span><span class="stat-value">{{ describeVolume(stats.bytes) }}</span></div>
          </div>

          <el-descriptions :column="1" border size="small" class="longest">
            <el-descriptions-item label="最长行">
              <template v-if="stats.longest.length">
                {{ stats.longest.length }} 字符 · {{ stats.longest.line }}
              </template>
              <template v-else>—</template>
            </el-descriptions-item>
          </el-descriptions>

          <div class="note">
            字符数按 UTF-16 码元计（与 JS <code>length</code> 一致，emoji 算 2）；码点按真实字符计（emoji 算 1）。
            字节是 UTF-8 编码后的长度，中文 1 字 = 3 字节。
          </div>
        </div>

        <div v-else-if="activeTab === 'freq'" class="scroll-body">
          <div class="tool-row">
            <el-radio-group v-model="freqUnit" size="small">
              <el-radio-button value="line">按行</el-radio-button>
              <el-radio-button value="word">按词</el-radio-button>
              <el-radio-button value="char">按字符</el-radio-button>
            </el-radio-group>
            <el-checkbox v-if="freqUnit !== 'char'" v-model="freqIgnoreCase" size="small">忽略大小写</el-checkbox>
            <template v-if="freqUnit === 'word'">
              <span class="tool-label">分隔符</span>
              <el-input v-model="freqSplitChars" size="small" class="w-160" placeholder="除空白外额外切分" />
            </template>
            <span class="tool-total">{{ freqRows.length }} 种 / 共 {{ freqTotal }} 项</span>
            <el-button size="small" text :disabled="freqRows.length === 0" @click="keepTopFreq(50)">保留 Top50</el-button>
            <el-button size="small" text :disabled="freqRows.length === 0" @click="copyFreqTable">复制 CSV</el-button>
          </div>

          <el-empty v-if="freqRows.length === 0" description="没有可统计的内容" :image-size="80" />
          <el-table v-else :data="freqTop" class="yd-zebra" size="small" height="100%" stripe>
            <el-table-column type="index" label="#" width="56" />
            <el-table-column prop="value" label="值" min-width="180" show-overflow-tooltip />
            <el-table-column prop="count" label="次数" width="90" align="right" sortable />
            <el-table-column label="占比" width="140">
              <template #default="{ row }">
                <div class="ratio-cell">
                  <el-progress :percentage="Math.min(100, row.ratio)" :show-text="false" :stroke-width="6" />
                  <span class="ratio-text">{{ row.ratio }}%</span>
                </div>
              </template>
            </el-table-column>
            <el-table-column width="70" align="right">
              <template #default="{ row }">
                <el-button size="small" text @click="copyText(row.value, '该项')">复制</el-button>
              </template>
            </el-table-column>
          </el-table>
        </div>

        <div v-else class="scroll-body">
          <div class="tool-row">
            <span class="tool-label">正则</span>
            <el-input v-model="regexPattern" size="small" class="w-260" placeholder="如：(\w+)\s*[=:]">
              <template #prepend>/</template>
              <template #append>/{{ regexFlags }}</template>
            </el-input>
            <el-input v-model="regexFlags" size="small" class="w-80" placeholder="gim" />
            <el-select size="small" class="w-150" placeholder="常用" :model-value="''" @change="usePreset">
              <el-option v-for="preset in REGEX_PRESETS" :key="preset.label" :label="preset.label" :value="preset.pattern" />
            </el-select>
            <el-tag v-if="regexResult.ok" size="small" effect="plain">{{ regexResult.matches }} 次命中 / {{ regexResult.hitLines }} 行</el-tag>
            <el-button size="small" text :disabled="regexResult.groups.length === 0" @click="copyRegexTable">复制 CSV</el-button>
          </div>

          <el-alert v-if="regexResult.error" type="error" :closable="false" show-icon :title="'正则语法错误'" :description="regexResult.error" />

          <el-empty v-else-if="regexResult.groups.length === 0" description="没有命中" :image-size="80" />
          <el-table v-else :data="regexTop" class="yd-zebra" size="small" height="100%" stripe>
            <el-table-column type="index" label="#" width="56" />
            <el-table-column prop="key" label="分组值" min-width="160" show-overflow-tooltip />
            <el-table-column prop="count" label="次数" width="90" align="right" sortable />
            <el-table-column prop="sample" label="示例（首次命中）" min-width="220" show-overflow-tooltip />
          </el-table>
          <div class="note">
            有捕获组时按<strong>第 1 个捕获组</strong>聚合，没有捕获组时按整个匹配聚合。常见用法：用
            <code>^(\w+)\s*[=:]</code> 一把统计配置文件里所有键，用 <code>\[(\w+)\]</code> 统计日志级别。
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
  font-size: 13px;
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.option-hint {
  float: right;
  margin-left: 16px;
  font-size: 12px;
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
  font-size: 12px;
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
  font-size: 13px;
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
  font-size: 12px;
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
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.stat-value {
  font-size: 18px;
  font-weight: 600;
  font-variant-numeric: tabular-nums;
  color: var(--el-color-primary);
}

.longest {
  flex-shrink: 0;
}

.note {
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

.tool-row {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
  flex-shrink: 0;
}

.tool-label {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.tool-total {
  margin-left: auto;
  font-size: 12px;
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
  font-size: 12px;
  font-variant-numeric: tabular-nums;
  text-align: right;
  color: var(--el-text-color-secondary);
}
</style>
