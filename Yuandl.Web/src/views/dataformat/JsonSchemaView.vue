<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import type { DropLoadOptions } from '@/directives/dropLoad'
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import CodeEditor from '@/components/CodeEditor.vue'
import { hostApi, isDomainAvailable } from '@/api/host'
import {
  DEMO_DATA,
  DEMO_SCHEMA,
  generateSchema,
  validate,
  type GenerateOptions,
  type JsonSchema,
} from '@/utils/jsonSchema'
import { useI18n } from 'vue-i18n'
import { CircleCheck, CopyDocument, Document, DocumentCopy, MagicStick } from '@element-plus/icons-vue'

const { t } = useI18n()
defineOptions({ name: "converters-json-schema" });

/**
 * JSON Schema 生成与校验
 * ----------------------------------------------------------------------------
 * 双 Tab：
 *   · **生成**：贴一段 JSON，反推 draft-07 schema（对象合并所有元素、数组取 required 交集）；
 *   · **校验**：贴 schema + 数据，逐条列出错误（带 JSONPath 定位 + 关键字名）。
 *
 * 生成的口径是「保守推断」：
 *   · 数组元素全扫（≤200）再合并，不会只看第一个；
 *   · 字符串只标「明显是」的格式（日期 / 邮箱 / URL / UUID），靠 description 提示，不写进 format
 *     —— format 在多数实现里默认不校验，写进去是给人看的注释；
 *   · enum 推断只在「同类标量且重复出现」时启用，避免把唯一值烘成枚举。
 */

const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))

const mode = ref<'generate' | 'validate'>('generate')

/* -------------------------------------------------------------------------- */
/* 生成                                                                        */
/* -------------------------------------------------------------------------- */

const dataText = ref('')
const schemaText = ref('')
const generateError = ref('')
const options = ref<GenerateOptions>({
  allRequired: false,
  inferEnum: true,
  enumLimit: 8,
  arrayScanLimit: 200,
  addTitle: true,
})

const parsedData = computed(() => {
  const text = dataText.value.trim()
  if (!text) {
    return { ok: false as const, error: '', value: undefined }
  }
  try {
    return { ok: true as const, error: '', value: JSON.parse(text) as unknown }
  } catch (cause: unknown) {
    return { ok: false as const, error: formatHostError(cause), value: undefined }
  }
})

/** 运行生成。 */
function runGenerate(): void {
  if (!parsedData.value.ok) {
    schemaText.value = ''
    generateError.value = parsedData.value.error
    return
  }
  generateError.value = ''
  const schema = generateSchema(parsedData.value.value, {
    ...options.value,
    allRequired: options.value.allRequired,
  })
  // title 用字段名，给生成结果加个默认标题
  const output: JsonSchema = {
    $schema: 'http://json-schema.org/draft-07/schema#',
    title: options.value.addTitle ? 'GeneratedSchema' : undefined,
    ...schema,
  }
  schemaText.value = JSON.stringify(output, null, 2)
  ElMessage.success(t('pages.jsonSchema.schemaGenerated'))
}

/* -------------------------------------------------------------------------- */
/* 校验                                                                        */
/* -------------------------------------------------------------------------- */

const validateSchemaText = ref('')
const validateDataText = ref('')
const validateErrorText = ref('')

const validateResult = computed(() => {
  validateErrorText.value = ''
  const schemaRaw = validateSchemaText.value.trim()
  const dataRaw = validateDataText.value.trim()
  if (!schemaRaw || !dataRaw) {
    return null
  }
  let schema: JsonSchema
  let data: unknown
  try {
    schema = JSON.parse(schemaRaw) as JsonSchema
  } catch (cause: unknown) {
    validateErrorText.value = t('pages.jsonSchema.schemaNotJson', { p0: formatHostError(cause) })
    return null
  }
  try {
    data = JSON.parse(dataRaw)
  } catch (cause: unknown) {
    validateErrorText.value = t('pages.jsonSchema.dataNotJson', { p0: formatHostError(cause) })
    return null
  }
  return validate(data, schema)
})

/* -------------------------------------------------------------------------- */
/* 通用动作                                                                     */
/* -------------------------------------------------------------------------- */

function toMessage(cause: unknown): string {
  return formatHostError(cause)
}

/** 复制文本。 */
async function copyText(text: string, label = t('pages.jsonSchema.content')): Promise<void> {
  if (!text) {
    return
  }
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success(t('pages.jsonSchema.copiedSuffix', { p0: label }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.jsonSchema.copyFailed', { p0: toMessage(cause) }))
  }
}

/** 格式化 JSON。 */
function formatJson(target: 'data' | 'schema' | 'validateSchema' | 'validateData'): void {
  const map = {
    data: dataText,
    schema: schemaText,
    validateSchema: validateSchemaText,
    validateData: validateDataText,
  } as const
  const holder = map[target]
  try {
    holder.value = JSON.stringify(JSON.parse(holder.value), null, 2)
    ElMessage.success(t('pages.jsonSchema.formatted'))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.jsonSchema.notValidJson', { p0: toMessage(cause) }))
  }
}

/** 粘贴到目标位置。 */
async function pasteInto(target: 'data' | 'validateData'): Promise<void> {
  try {
    let text = ''
    if (nativeBridgeAvailable.value) {
      const clip = await hostApi.native.readClipboardText()
      text = clip.text ?? ''
    } else {
      text = await navigator.clipboard.readText()
    }
    if (!text.trim()) {
      ElMessage.info(t('pages.jsonSchema.clipboardEmpty'))
      return
    }
    if (target === 'data') {
      dataText.value = text
    } else {
      validateDataText.value = text
    }
  } catch (cause: unknown) {
    ElMessage.error(t('pages.jsonSchema.readClipboardFailed', { p0: toMessage(cause) }))
  }
}

/** 加载示例。 */
function loadDemo(): void {
  dataText.value = DEMO_DATA
  validateSchemaText.value = DEMO_SCHEMA
  validateDataText.value = DEMO_DATA
  ElMessage.success(t('pages.jsonSchema.demoLoaded'))
}

/** 生成后直接切到校验页，schema 带过去 —— 最常见的动作就是「生成完马上验证」 */
function generateThenValidate(): void {
  runGenerate()
  if (schemaText.value) {
    validateSchemaText.value = schemaText.value
    validateDataText.value = dataText.value
    mode.value = 'validate'
  }
}

const dropLoad = computed<DropLoadOptions>(() => ({
  exts: ['.json'],
  onLoad: (content) => {
    if (mode.value === 'generate') {
      dataText.value = content
    } else {
      // 校验页：先填 schema（含 "$schema"/"properties" 特征），否则填数据
      if (/"\$schema"|"properties"\s*:/.test(content)) {
        validateSchemaText.value = content
      } else {
        validateDataText.value = content
      }
    }
    ElMessage.success(t('pages.jsonSchema.jsonFileLoaded'))
  },
  hintKey: 'pages.jsonSchema.dropJsonHint',
}))

/* -------------------------------------------------------------------------- */
/* 展示辅助                                                                     */
/* -------------------------------------------------------------------------- */

const errorCount = computed(() => validateResult.value?.errors.length ?? 0)
const isPass = computed(() => validateResult.value?.ok ?? false)

/** 错误列表按路径排序，同路径的错误挨在一起 */
const sortedErrors = computed(() => {
  const list = validateResult.value?.errors ?? []
  return [...list].sort((a, b) => (a.path === b.path ? a.keyword.localeCompare(b.keyword) : a.path < b.path ? -1 : 1))
})
</script>

<template>
  <div class="json-schema" v-drop-load="dropLoad">
    <el-card shadow="never" class="bar">
      <div class="bar-row">
        <el-radio-group v-model="mode">
          <el-radio-button value="generate">{{ t('pages.jsonSchema.genFromData') }}</el-radio-button>
          <el-radio-button value="validate">{{ t('pages.jsonSchema.validateBySchema') }}</el-radio-button>
        </el-radio-group>

        <template v-if="mode === 'generate'">
          <el-checkbox v-model="options.allRequired" size="small">{{ t('pages.jsonSchema.allRequired') }}</el-checkbox>
          <el-checkbox v-model="options.inferEnum" size="small">{{ t('pages.jsonSchema.inferEnum') }}</el-checkbox>
          <el-input-number
            v-if="options.inferEnum"
            v-model="options.enumLimit"
            :min="2"
            :max="32"
            size="small"
            controls-position="right"
            class="w-100"
          />
          <span class="bar-label">{{ t('pages.jsonSchema.arrayScan') }}</span>
          <el-input-number v-model="options.arrayScanLimit" :min="1" :max="5000" size="small" controls-position="right" class="w-110" />
        </template>

        <div class="bar-actions">
          <el-button size="small" :icon="Document" @click="loadDemo">{{ t('pages.jsonSchema.example') }}</el-button>
          <el-button v-if="mode === 'generate'" size="small" type="primary" :disabled="!parsedData.ok" :icon="CircleCheck" @click="generateThenValidate">{{ t('pages.jsonSchema.genAndValidate') }}
          </el-button>
        </div>
      </div>

      <div class="hint">
        <template v-if="mode === 'generate'">{{ t('pages.jsonSchema.arrayMerges') }}<strong>{{ t('pages.jsonSchema.allElements') }}</strong>{{ t('pages.jsonSchema.mergedInference') }}
          <code>required</code>{{ t('pages.jsonSchema.intersectRequired') }}。
        </template>
        <template v-else>{{ t('pages.jsonSchema.draftSubset') }}lOf·anyOf·oneOf·not / <code>$ref</code>{{ t('pages.jsonSchema.onlyIn') }}
          <code>#/definitions</code>{{ t('pages.jsonSchema.unsupportedNote') }}<strong>{{ t('pages.jsonSchema.listedExplicitly') }}</strong>{{ t('pages.jsonSchema.notSilentlySkipped') }}
        </template>
      </div>
    </el-card>

    <!-- 生成模式 -->
    <div v-if="mode === 'generate'" class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.jsonSchema.jsonData') }}</span>
            <span class="pane-actions">
              <el-tag v-if="dataText" size="small" effect="plain">{{ dataText.length }}{{ t('pages.jsonSchema.chars') }}</el-tag>
              <el-button size="small" text :icon="DocumentCopy" @click="pasteInto('data')">{{ t('pages.jsonSchema.paste') }}</el-button>
              <el-button size="small" text :icon="MagicStick" @click="formatJson('data')">{{ t('pages.jsonSchema.format') }}</el-button>
              <el-button size="small" text :disabled="!parsedData.ok" :icon="MagicStick" @click="runGenerate">{{ t('pages.jsonSchema.generate') }}</el-button>
            </span>
          </div>
        </template>
        <el-alert v-if="generateError" type="error" :closable="false" show-icon :title="t('pages.jsonSchema.jsonSyntaxError')" :description="generateError" />
        <CodeEditor v-model="dataText" class="editor" language="json" :placeholder="t('pages.jsonSchema.pasteJsonHint')" />
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.jsonSchema.generatedSchema') }}</span>
            <span class="pane-actions">
              <el-button size="small" text :disabled="!schemaText" :icon="CopyDocument" @click="copyText(schemaText, 'schema')">{{ t('pages.jsonSchema.copy') }}</el-button>
            </span>
          </div>
        </template>
        <CodeEditor :model-value="schemaText" class="editor" language="json" :placeholder="t('pages.jsonSchema.generatedSchemaHint')" readonly />
      </el-card>
    </div>

    <!-- 校验模式 -->
    <div v-else class="validate-layout">
      <div class="panes">
        <el-card shadow="never" class="pane">
          <template #header>
            <div class="pane-header">
              <span class="pane-title">Schema</span>
              <span class="pane-actions">
                <el-button size="small" text :icon="CopyDocument" @click="copyText(validateSchemaText, 'schema')">{{ t('pages.jsonSchema.copy') }}</el-button>
                <el-button size="small" text :icon="MagicStick" @click="formatJson('validateSchema')">{{ t('pages.jsonSchema.format') }}</el-button>
              </span>
            </div>
          </template>
          <CodeEditor v-model="validateSchemaText" class="editor" language="json" :placeholder="t('pages.jsonSchema.pasteSchemaPlaceholder')" />
        </el-card>

        <el-card shadow="never" class="pane">
          <template #header>
            <div class="pane-header">
              <span class="pane-title">{{ t('pages.jsonSchema.dataToValidate') }}</span>
              <span class="pane-actions">
                <el-button size="small" text :icon="DocumentCopy" @click="pasteInto('validateData')">{{ t('pages.jsonSchema.paste') }}</el-button>
                <el-button size="small" text :icon="MagicStick" @click="formatJson('validateData')">{{ t('pages.jsonSchema.format') }}</el-button>
              </span>
            </div>
          </template>
          <CodeEditor v-model="validateDataText" class="editor" language="json" :placeholder="t('pages.jsonSchema.pasteDataPlaceholder')" />
        </el-card>
      </div>

      <el-card shadow="never" class="result">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.jsonSchema.validationResult') }}</span>
            <span class="pane-actions">
              <el-tag v-if="validateResult" size="small" :type="isPass ? 'success' : 'danger'" effect="plain">
                {{ isPass ? t('pages.jsonSchema.passed') : t('pages.jsonSchema.failedCount', { p0: errorCount }) }}
              </el-tag>
              <el-tag v-if="validateResult" size="small" effect="plain">{{ validateResult.elapsed }} ms</el-tag>
              <el-button size="small" text :disabled="!errorCount" @click="copyText(sortedErrors.map((e) => `${e.path} [${e.keyword}] ${e.message}`).join('\n'), t('pages.jsonSchema.errorList'))">{{ t('pages.jsonSchema.copyErrors') }}
              </el-button>
            </span>
          </div>
        </template>

        <el-alert v-if="validateErrorText" type="error" :closable="false" show-icon :title="validateErrorText" />
        <el-empty v-else-if="!validateResult" :description="t('pages.jsonSchema.autoValidateHint')" :image-size="70" />

        <template v-else>
          <el-alert v-if="isPass" type="success" :closable="false" show-icon :title="t('pages.jsonSchema.dataMatches')" />

          <el-alert
            v-if="validateResult.unsupported.length"
            type="warning"
            :closable="false"
            show-icon
            :title="t('pages.jsonSchema.inactiveKeywords')"
            :description="t('pages.jsonSchema.unsupportedCount', { p0: validateResult.unsupported.join('、') })"
          />

          <el-table v-if="errorCount" :data="sortedErrors" class="yd-zebra" size="small" stripe max-height="360">
            <el-table-column prop="path" :label="t('pages.jsonSchema.location')" min-width="180" show-overflow-tooltip>
              <template #default="{ row }">
                <code class="path-code">{{ row.path }}</code>
              </template>
            </el-table-column>
            <el-table-column prop="keyword" :label="t('pages.jsonSchema.keyword')" width="140">
              <template #default="{ row }">
                <el-tag size="small" type="danger" effect="plain">{{ row.keyword }}</el-tag>
              </template>
            </el-table-column>
            <el-table-column prop="message" :label="t('pages.jsonSchema.description')" min-width="220" show-overflow-tooltip />
            <el-table-column :label="t('pages.jsonSchema.expectedActual')" min-width="180" show-overflow-tooltip>
              <template #default="{ row }">
                <span v-if="row.expected || row.actual" class="expect">
                  {{ row.expected ?? '—' }} <span class="arrow">/</span> {{ row.actual ?? '—' }}
                </span>
                <span v-else>—</span>
              </template>
            </el-table-column>
          </el-table>
        </template>
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.json-schema {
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
  color: var(--el-text-color-secondary);
}

.bar-actions {
  display: flex;
  gap: 8px;
  margin-left: auto;
}

.w-100 {
  width: 100px;
}

.w-110 {
  width: 110px;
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

.validate-layout {
  display: flex;
  flex-direction: column;
  gap: 12px;
  flex: 1;
  min-height: 0;

  .panes {
    flex: 1;
    min-height: 220px;
  }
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

.result {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 8px;
    max-height: 420px;
    overflow: auto;
    padding: 10px 12px;
  }
}

.path-code {
  font-family: 'Cascadia Mono', Consolas, monospace;
  font-size: var(--yd-font-xs);
}

.expect {
  font-family: 'Cascadia Mono', Consolas, monospace;
  font-size: var(--yd-font-xs);
}

.arrow {
  color: var(--el-text-color-placeholder);
}
</style>
