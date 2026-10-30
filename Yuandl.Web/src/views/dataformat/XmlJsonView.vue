<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import type { DropLoadOptions } from '@/directives/dropLoad'
import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import CodeEditor from '@/components/CodeEditor.vue'
import type { CodeLanguage } from '@/utils/codeLanguages'
import { hostApi, isDomainAvailable } from '@/api/host'
import {
  DEFAULT_JSON_TO_XML,
  DEFAULT_XML_TO_JSON,
  XML_DEMO,
  jsonToXml,
  xmlToJson,
} from '@/utils/xmlJson'
import { useI18n } from 'vue-i18n'
import { CopyDocument, Delete, Document, DocumentCopy, FolderOpened } from '@element-plus/icons-vue'

const { t } = useI18n()
defineOptions({ name: "converters-xml-json" });

/**
 * XML / JSON 互转
 * ----------------------------------------------------------------------------
 * 与「JSON 格式化」页里的「转 XML」分工：
 *   · 那个是单向附带功能（JSON → XML 一份固定格式）；
 *   · 本页是**双向**，且把互转中最容易出问题的三处策略暴露成选项
 *     （属性前缀 / 文本节点键名 / 是否丢属性），并明确提示"JSON 侧无法还原"的地方。
 *
 * 单方向设计（而不是"两个框都能输入"）：XML 与 JSON 的表达力不同，
 * 同时双向编辑会让人分不清哪边是源。切换方向时把当前输出搬到输入，
 * 与「JSON / YAML 互转」页保持同一套交互习惯。
 */

const direction = ref<'xml-to-json' | 'json-to-xml'>('xml-to-json')
const indent = ref(2)

const xmlText = ref('')
const jsonText = ref('')
const error = ref('')
const warnings = ref<string[]>([])

const xmlOptions = ref({ ...DEFAULT_XML_TO_JSON })
const jsonOptions = ref({ ...DEFAULT_JSON_TO_XML })

/** 当前方向的输入 / 输出（统一在 computed 里取，模板只认这两个） */
const input = computed({
  get: () => (direction.value === 'xml-to-json' ? xmlText.value : jsonText.value),
  set: (value: string) => {
    if (direction.value === 'xml-to-json') {
      xmlText.value = value
    } else {
      jsonText.value = value
    }
  },
})
const output = computed(() => (direction.value === 'xml-to-json' ? jsonText.value : xmlText.value))

const inputLanguage = computed<CodeLanguage>(() => (direction.value === 'xml-to-json' ? 'xml' : 'json'))
const outputLanguage = computed<CodeLanguage>(() => (direction.value === 'xml-to-json' ? 'json' : 'xml'))
const inputTitle = computed(() => (direction.value === 'xml-to-json' ? t('pages.xmlJson.inputXml') : t('pages.xmlJson.inputJson')))
const outputTitle = computed(() => (direction.value === 'xml-to-json' ? t('pages.xmlJson.outputJson') : t('pages.xmlJson.outputXml')))
const hasInput = computed(() => input.value.trim().length > 0)
const hasOutput = computed(() => output.value.length > 0)

const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const fileBridgeAvailable = computed(() => isDomainAvailable('file'))

/** 转换为消息。 */
function toMessage(cause: unknown): string {
  return formatHostError(cause)
}

/** 运行转换。 */
function runConvert(): void {
  if (!hasInput.value) {
    if (direction.value === 'xml-to-json') {
      jsonText.value = ''
    } else {
      xmlText.value = ''
    }
    error.value = ''
    warnings.value = []
    return
  }

  try {
    const result =
      direction.value === 'xml-to-json'
        ? xmlToJson(input.value, { ...xmlOptions.value, indent: indent.value })
        : jsonToXml(input.value, { ...jsonOptions.value, indent: indent.value })

    if (direction.value === 'xml-to-json') {
      jsonText.value = result.output
    } else {
      xmlText.value = result.output
    }
    warnings.value = result.warnings
    error.value = ''
  } catch (cause: unknown) {
    if (direction.value === 'xml-to-json') {
      jsonText.value = ''
    } else {
      xmlText.value = ''
    }
    warnings.value = []
    error.value = toMessage(cause)
  }
}

watch([input, direction, indent, xmlOptions, jsonOptions], runConvert, { deep: true })

/** 切换方向：把当前输出搬到输入，接着转（能转才搬，转不了就清空） */
function switchDirection(next: 'xml-to-json' | 'json-to-xml'): void {
  if (next === direction.value) {
    return
  }
  const carry = output.value
  direction.value = next
  if (carry.trim()) {
    input.value = carry
  } else {
    if (next === 'xml-to-json') {
      xmlText.value = ''
    } else {
      jsonText.value = ''
    }
  }
}

const directionModel = computed({
  get: () => direction.value,
  set: (next: 'xml-to-json' | 'json-to-xml') => switchDirection(next),
})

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
    ElMessage.success(t('pages.xmlJson.copied'))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.xmlJson.copyFailed', { p0: toMessage(cause) }))
  }
}

/** 粘贴输入。 */
async function pasteInput(): Promise<void> {
  try {
    input.value = nativeBridgeAvailable.value
      ? (await hostApi.native.readClipboardText()).text
      : await navigator.clipboard.readText()
  } catch (cause: unknown) {
    ElMessage.error(t('pages.xmlJson.pasteFailed', { p0: toMessage(cause) }))
  }
}

/** 打开文件。 */
async function openFile(): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning(t('pages.xmlJson.notInHost'))
    return
  }
  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.xmlJson.selectFile'),
      filter: t('pages.xmlJson.fileFilter'),
    })
    if (picked.canceled || picked.paths.length === 0) {
      return
    }
    const file = await hostApi.file.readText(picked.paths[0])
    input.value = file.text
    ElMessage.success(t('pages.xmlJson.readDone', { p0: file.path }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.xmlJson.readFailed', { p0: toMessage(cause) }))
  }
}

/** 加载示例。 */
function loadDemo(): void {
  if (direction.value === 'xml-to-json') {
    xmlText.value = XML_DEMO
  } else {
    jsonText.value = JSON.stringify(
      { bookstore: { book: [{ '@category': 'reference', title: { '#text': 'Sayings', '@lang': 'en' } }] } },
      null,
      2,
    )
  }
}

/** 清空全部。 */
function clearAll(): void {
  xmlText.value = ''
  jsonText.value = ''
  error.value = ''
  warnings.value = []
}

// 拖入文件：按扩展名自动切方向
const dropLoad: DropLoadOptions = {
  exts: ['.xml', '.json', '.txt'],
  onLoad: (content, fileName) => {
    const lower = fileName.toLowerCase()
    if (lower.endsWith('.xml')) {
      direction.value = 'xml-to-json'
    } else if (lower.endsWith('.json')) {
      direction.value = 'json-to-xml'
    }
    input.value = content
  },
}
</script>

<template>
  <div class="xml-json" v-drop-load="dropLoad">
    <el-card shadow="never" class="options">
      <div class="option-row">
        <span class="option-label">{{ t('pages.xmlJson.conversion') }}</span>
        <el-radio-group v-model="directionModel">
          <el-radio-button value="xml-to-json">XML → JSON</el-radio-button>
          <el-radio-button value="json-to-xml">JSON → XML</el-radio-button>
        </el-radio-group>

        <span class="option-label">{{ t('pages.xmlJson.indent') }}</span>
        <el-radio-group v-model="indent">
          <el-radio-button :value="2">{{ t('pages.xmlJson.indent2') }}</el-radio-button>
          <el-radio-button :value="4">{{ t('pages.xmlJson.indent4') }}</el-radio-button>
        </el-radio-group>

        <template v-if="direction === 'xml-to-json'">
          <span class="option-label">{{ t('pages.xmlJson.attributes') }}</span>
          <el-checkbox v-model="xmlOptions.ignoreAttributes">{{ t('pages.xmlJson.ignoreAttributes') }}</el-checkbox>
          <el-select v-model="xmlOptions.attributePrefix" class="w-110" :disabled="xmlOptions.ignoreAttributes">
            <el-option :label="t('pages.xmlJson.prefixAt')" value="@" />
            <el-option :label="t('pages.xmlJson.prefixUnderscore')" value="_" />
            <el-option :label="t('pages.xmlJson.noPrefix')" value="" />
          </el-select>
          <el-checkbox v-model="xmlOptions.preserveTypes">{{ t('pages.xmlJson.preserveTypes') }}</el-checkbox>
        </template>

        <template v-else>
          <el-checkbox v-model="jsonOptions.declaration">{{ t('pages.xmlJson.outputDeclaration') }}</el-checkbox>
          <span class="option-label">{{ t('pages.xmlJson.rootElement') }}</span>
          <el-input v-model="jsonOptions.rootName" class="w-110" placeholder="root" />
        </template>

        <div class="option-actions">
          <el-button :disabled="!hasInput" :icon="Document" @click="loadDemo">{{ t('pages.xmlJson.demo') }}</el-button>
          <el-button :disabled="!hasOutput" :icon="CopyDocument" @click="copyOutput">{{ t('pages.xmlJson.copy') }}</el-button>
          <el-button :disabled="!input && !output" :icon="Delete" @click="clearAll">{{ t('pages.xmlJson.clear') }}</el-button>
        </div>
      </div>

      <div class="hint">
        <template v-if="direction === 'xml-to-json'">{{ t('pages.xmlJson.attrBecomes') }} <code>{{ t('pages.xmlJson.atAttrName') }}</code>{{ t('pages.xmlJson.textNodeBecomes') }}{{ t('pages.xmlJson.become') }} <code>#text</code>{{ t('pages.xmlJson.sameNameLimit') }}
        </template>
        <template v-else>{{ t('pages.xmlJson.startsWith') }} <code>@</code>{{ t('pages.xmlJson.atPrefixRule') }}。
        </template>
      </div>
    </el-card>

    <el-alert
      v-if="error"
      class="alert"
      type="error"
      :closable="false"
      show-icon
      :title="t('pages.xmlJson.convertFailed')"
      :description="error"
    />
    <el-alert
      v-for="(warn, index) in warnings"
      :key="index"
      class="alert"
      type="warning"
      :closable="false"
      show-icon
      :title="t('pages.xmlJson.hint')"
      :description="warn"
    />

    <div class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ inputTitle }}</span>
            <span class="pane-actions">
              <el-tag v-if="hasInput" size="small" effect="plain">{{ input.length }}{{ t('pages.xmlJson.charCount') }}{{ t('pages.xmlJson.chars') }}</el-tag>
              <el-button size="small" text :icon="DocumentCopy" @click="pasteInput">{{ t('pages.xmlJson.paste') }}</el-button>
              <el-button size="small" text :disabled="!fileBridgeAvailable" :icon="FolderOpened" @click="openFile">{{ t('pages.xmlJson.openFile') }}          
              </el-button>
            </span>
          </div>
        </template>
        <CodeEditor v-model="input" class="editor" :language="inputLanguage" :placeholder="t('pages.xmlJson.inputAutoConvert')" />
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ outputTitle }}</span>
            <span class="pane-actions">
              <el-tag v-if="hasOutput" size="small" effect="plain">{{ output.length }}{{ t('pages.xmlJson.charCount') }}{{ t('pages.xmlJson.chars') }}</el-tag>
            </span>
          </div>
        </template>
        <CodeEditor
          class="editor"
          :model-value="output"
          :language="outputLanguage"
          :placeholder="t('pages.xmlJson.outputPlaceholder')"
          readonly
        />
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.xml-json {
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

.w-110 {
  width: 110px;
}

.hint {
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-secondary);

  code {
    padding: 0 3px;
    background: var(--el-fill-color-light);
    border-radius: var(--yd-radius-xs);
  }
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
