<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import type { DropLoadOptions } from '@/directives/dropLoad'
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { ElMessage } from 'element-plus'
import CodeEditor from '@/components/CodeEditor.vue'
import type { CodeLanguage } from '@/utils/codeLanguages'
import { hostApi, isDomainAvailable } from '@/api/host'
import {
  CSV_DEMO,
  DEFAULT_CSV_BUILD,
  DEFAULT_CSV_PARSE,
  DELIMITERS,
  JSON_DEMO,
  csvToJson,
  jsonToCsv,
  type CsvWarning,
} from '@/utils/csvJson'
import { CopyDocument, Delete, Document, DocumentChecked, DocumentCopy, FolderOpened } from '@element-plus/icons-vue'
defineOptions({ name: "converters-csv-json" });

/**
 * CSV / JSON 互转
 * ----------------------------------------------------------------------------
 * 方向决定编辑器语言与选项面板：
 *   · CSV → JSON：分隔符 / 表头 / 类型推断 / 跳过空行；结果带行列数统计；
 *   · JSON → CSV：分隔符 / 表头 / 换行符 / 嵌套对象 JSON 化。
 *
 * 两个默认值刻意「保守」，都是踩过坑之后的选择：
 *   · **类型推断默认关**：Excel 导出的订单号、身份证号是 18 位数字，转 number 会丢精度；
 *   · **换行默认 CRLF**：生成的文件多半要给 Excel 打开，LF 在部分 Excel 版本里整列粘在一起。
 */

const { t } = useI18n()

const direction = ref<'csv-to-json' | 'json-to-csv'>('csv-to-json')

const csvText = ref('')
const jsonText = ref('')
const error = ref('')
const warnings = ref<CsvWarning[]>([])

const parseOptions = ref({ ...DEFAULT_CSV_PARSE })
const buildOptions = ref({ ...DEFAULT_CSV_BUILD })
const indent = ref(2)

const input = computed({
  get: () => (direction.value === 'csv-to-json' ? csvText.value : jsonText.value),
  set: (value: string) => {
    if (direction.value === 'csv-to-json') {
      csvText.value = value
    } else {
      jsonText.value = value
    }
  },
})
const output = computed(() => (direction.value === 'csv-to-json' ? jsonText.value : csvText.value))

const inputLanguage = computed<CodeLanguage>(() =>
  direction.value === 'csv-to-json' ? 'json' : 'json',
)
const outputLanguage = computed<CodeLanguage>(() => (direction.value === 'csv-to-json' ? 'json' : 'json'))
const inputTitle = computed(() => (direction.value === 'csv-to-json' ? t('pages.csvJson.titleInputCsv') : t('pages.csvJson.titleInputJson')))
const outputTitle = computed(() => (direction.value === 'csv-to-json' ? t('pages.csvJson.titleOutputJson') : t('pages.csvJson.titleOutputCsv')))
const hasInput = computed(() => input.value.trim().length > 0)
const hasOutput = computed(() => output.value.length > 0)
const stats = ref<{ rows: number; columns: number }>({ rows: 0, columns: 0 })

const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const fileBridgeAvailable = computed(() => isDomainAvailable('file'))

/** 转换为消息。 */
function toMessage(cause: unknown): string {
  return formatHostError(cause)
}

/** 运行转换。 */
function runConvert(): void {
  if (!hasInput.value) {
    if (direction.value === 'csv-to-json') {
      jsonText.value = ''
    } else {
      csvText.value = ''
    }
    error.value = ''
    warnings.value = []
    stats.value = { rows: 0, columns: 0 }
    return
  }

  try {
    if (direction.value === 'csv-to-json') {
      const result = csvToJson(input.value, { ...parseOptions.value, indent: indent.value })
      jsonText.value = result.output
      warnings.value = result.warnings
      stats.value = { rows: result.rowCount, columns: result.columnCount }
    } else {
      const result = jsonToCsv(input.value, { ...buildOptions.value, indent: indent.value })
      csvText.value = result.output
      warnings.value = result.warnings
      stats.value = { rows: result.rowCount, columns: result.columnCount }
    }
    error.value = ''
  } catch (cause: unknown) {
    if (direction.value === 'csv-to-json') {
      jsonText.value = ''
    } else {
      csvText.value = ''
    }
    warnings.value = []
    stats.value = { rows: 0, columns: 0 }
    error.value = toMessage(cause)
  }
}

watch([input, direction, indent, parseOptions, buildOptions], runConvert, { deep: true })

/** 切换 Direction。 */
function switchDirection(next: 'csv-to-json' | 'json-to-csv'): void {
  if (next === direction.value) {
    return
  }
  const carry = output.value
  direction.value = next
  if (carry.trim()) {
    input.value = carry
  } else {
    if (next === 'csv-to-json') {
      csvText.value = ''
    } else {
      jsonText.value = ''
    }
  }
}

const directionModel = computed({
  get: () => direction.value,
  set: (next: 'csv-to-json' | 'json-to-csv') => switchDirection(next),
})

/** 分隔符随方向取对应选项组（v-model 不支持三元表达式，改 getter/setter 函数） */
const delimiterModel = computed(() =>
  direction.value === 'csv-to-json'
    ? parseOptions.value.delimiter
    : buildOptions.value.delimiter,
)

/** 设置 Delimiter。 */
function setDelimiter(value: string): void {
  if (direction.value === 'csv-to-json') {
    parseOptions.value.delimiter = value
  } else {
    buildOptions.value.delimiter = value
  }
}

/* ------------------------------ 剪贴板 / 文件 ------------------------------ */

async function copyOutput(): Promise<void> {
  if (!hasOutput.value) {
    return
  }
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(output.value)
    } else {
      await navigator.clipboard.writeText(output.value)
    }
    ElMessage.success(t('pages.csvJson.copied'))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.csvJson.copyFailed', { msg: toMessage(cause) }))
  }
}

/** 粘贴输入。 */
async function pasteInput(): Promise<void> {
  try {
    input.value = nativeBridgeAvailable.value
      ? (await hostApi.native.readClipboardText()).text
      : await navigator.clipboard.readText()
  } catch (cause: unknown) {
    ElMessage.error(t('pages.csvJson.pasteFailed', { msg: toMessage(cause) }))
  }
}

/** 打开文件。 */
async function openFile(): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning(t('pages.csvJson.notInHost'))
    return
  }
  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.csvJson.pickOpenTitle'),
      filter: [
        t('pages.csvJson.filterCsvJsonDesc'),
        t('pages.csvJson.filterCsvJsonPattern'),
        t('pages.csvJson.filterAllDesc'),
        t('pages.csvJson.filterAllPattern'),
      ].join('|'),
    })
    if (picked.canceled || picked.paths.length === 0) {
      return
    }
    const file = await hostApi.file.readText(picked.paths[0])
    input.value = file.text
    ElMessage.success(t('pages.csvJson.readOk', { path: file.path }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.csvJson.readFailed', { msg: toMessage(cause) }))
  }
}

/** 保存输出。 */
async function saveOutput(): Promise<void> {
  if (!hasOutput.value) {
    return
  }
  if (!fileBridgeAvailable.value) {
    ElMessage.warning(t('pages.csvJson.notInHostSave'))
    return
  }
  const isCsv = direction.value === 'json-to-csv'
  try {
    const picked = await hostApi.file.pickSave({
      title: t('pages.csvJson.pickSaveTitle'),
      filter: isCsv
        ? [
          t('pages.csvJson.filterCsvDesc'),
          t('pages.csvJson.filterCsvPattern'),
          t('pages.csvJson.filterAllDesc'),
          t('pages.csvJson.filterAllPattern'),
        ].join('|')
        : [
          t('pages.csvJson.filterJsonDesc'),
          t('pages.csvJson.filterJsonPattern'),
          t('pages.csvJson.filterAllDesc'),
          t('pages.csvJson.filterAllPattern'),
        ].join('|'),
      fileName: isCsv ? 'data.csv' : 'data.json',
    })
    if (picked.canceled || !picked.path) {
      return
    }
    const written = await hostApi.file.writeText(picked.path, output.value)
    ElMessage.success(t('pages.csvJson.saved', { path: written.path }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.csvJson.saveFailed', { msg: toMessage(cause) }))
  }
}

/** 加载示例。 */
function loadDemo(): void {
  if (direction.value === 'csv-to-json') {
    csvText.value = CSV_DEMO
  } else {
    jsonText.value = JSON_DEMO
  }
}

/** 清空全部。 */
function clearAll(): void {
  csvText.value = ''
  jsonText.value = ''
  error.value = ''
  warnings.value = []
  stats.value = { rows: 0, columns: 0 }
}

// 拖入文件：按扩展名自动切方向
const dropLoad: DropLoadOptions = {
  exts: ['.csv', '.tsv', '.json', '.txt'],
  onLoad: (content, fileName) => {
    const lower = fileName.toLowerCase()
    if (lower.endsWith('.csv') || lower.endsWith('.tsv')) {
      direction.value = 'csv-to-json'
      if (lower.endsWith('.tsv')) {
        parseOptions.value.delimiter = '\t'
      }
    } else if (lower.endsWith('.json')) {
      direction.value = 'json-to-csv'
    }
    input.value = content
  },
}
</script>

<template>
  <div class="csv-json" v-drop-load="dropLoad">
    <el-card shadow="never" class="options">
      <div class="option-row">
        <span class="option-label">{{ t('pages.csvJson.labelDirection') }}</span>
        <el-radio-group v-model="directionModel">
          <el-radio-button value="csv-to-json">CSV → JSON</el-radio-button>
          <el-radio-button value="json-to-csv">JSON → CSV</el-radio-button>
        </el-radio-group>

        <span class="option-label">{{ t('pages.csvJson.labelDelimiter') }}</span>
        <el-select
          :model-value="delimiterModel"
          class="w-190"
          @update:model-value="setDelimiter"
        >
          <el-option v-for="item in DELIMITERS" :key="item.value" :label="t(item.labelKey)" :value="item.value" />
        </el-select>

        <template v-if="direction === 'csv-to-json'">
          <el-checkbox v-model="parseOptions.header">{{ t('pages.csvJson.optHeaderFirstRow') }}</el-checkbox>
          <el-checkbox v-model="parseOptions.inferTypes">{{ t('pages.csvJson.optInferTypes') }}</el-checkbox>
          <el-checkbox v-model="parseOptions.skipEmptyLines">{{ t('pages.csvJson.optSkipEmptyLines') }}</el-checkbox>
        </template>

        <template v-else>
          <el-checkbox v-model="buildOptions.header">{{ t('pages.csvJson.optOutputHeader') }}</el-checkbox>
          <el-checkbox v-model="buildOptions.stringifyNested">{{ t('pages.csvJson.optStringifyNested') }}</el-checkbox>
          <span class="option-label">{{ t('pages.csvJson.labelNewline') }}</span>
          <el-radio-group v-model="buildOptions.newline">
            <el-radio-button value="\r\n">CRLF</el-radio-button>
            <el-radio-button value="\n">LF</el-radio-button>
          </el-radio-group>
        </template>

        <div class="option-actions">
          <el-button :disabled="!hasInput" :icon="Document" @click="loadDemo">{{ t('pages.csvJson.btnDemo') }}</el-button>
          <el-button :disabled="!hasOutput" :icon="DocumentChecked" @click="saveOutput">{{ t('pages.csvJson.btnSave') }}</el-button>
          <el-button :disabled="!hasOutput" :icon="CopyDocument" @click="copyOutput">{{ t('pages.csvJson.btnCopy') }}</el-button>
          <el-button :disabled="!input && !output" :icon="Delete" @click="clearAll">{{ t('pages.csvJson.btnClear') }}</el-button>
        </div>
      </div>

      <div class="hint">
        <template v-if="direction === 'csv-to-json'">
          {{ t('pages.csvJson.hintCsvToJson') }}
        </template>
        <template v-else>
          {{ t('pages.csvJson.hintJsonToCsv') }}
        </template>
      </div>
    </el-card>

    <el-alert
      v-if="error"
      class="alert"
      type="error"
      :closable="false"
      show-icon
      :title="t('pages.csvJson.alertErrorTitle')"
      :description="error"
    />
    <el-alert
      v-for="(warn, index) in warnings"
      :key="index"
      class="alert"
      type="warning"
      :closable="false"
      show-icon
      :title="t('pages.csvJson.alertWarnTitle')"
      :description="t(`pages.csvJson.warnings.${warn.key}`, warn.params ?? {})"
    />

    <div class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ inputTitle }}</span>
            <span class="pane-actions">
              <el-tag v-if="hasInput" size="small" effect="plain">{{ t('pages.csvJson.charCount', { count: input.length }) }}</el-tag>
              <el-button size="small" text :icon="DocumentCopy" @click="pasteInput">{{ t('pages.csvJson.btnPaste') }}</el-button>
              <el-button size="small" text :disabled="!fileBridgeAvailable" :icon="FolderOpened" @click="openFile">
                {{ t('pages.csvJson.btnOpenFile') }}
              </el-button>
            </span>
          </div>
        </template>
        <CodeEditor
          v-model="input"
          class="editor"
          :language="inputLanguage"
          :placeholder="direction === 'csv-to-json' ? t('pages.csvJson.placeholderCsv') : t('pages.csvJson.placeholderJson')"
        />
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ outputTitle }}</span>
            <span class="pane-actions">
              <el-tag v-if="stats.rows" size="small" effect="plain">
                {{ t('pages.csvJson.rowColumnCount', { rows: stats.rows, columns: stats.columns }) }}
              </el-tag>
              <el-tag v-if="hasOutput" size="small" effect="plain">{{ t('pages.csvJson.charCount', { count: output.length }) }}</el-tag>
            </span>
          </div>
        </template>
        <CodeEditor
          class="editor"
          :model-value="output"
          :language="outputLanguage"
          :placeholder="t('pages.csvJson.placeholderOutput')"
          readonly
        />
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.csv-json {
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

.option-actions {
  display: flex;
  gap: 8px;
  margin-left: auto;
}

.w-190 {
  width: 190px;
}

.hint {
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-secondary);
}

.alert {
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
    display: flex;
    flex: 1;
    flex-direction: column;
    min-height: 0;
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
  font-weight: 600;
  white-space: nowrap;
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
</style>
