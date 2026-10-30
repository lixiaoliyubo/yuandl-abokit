<script setup lang="ts">
/**
 * JSON Schema → Element Plus 表单（#56）。
 *
 * 后端给一份 schema，左边贴进去，右边直接得到「字段配置 JSON + 可交互预览」。
 * 配置是扁平的点路径数组（`address.city`），能直接喂给 `el-form` 的 `prop` 与校验。
 */
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import type { FormInstance } from 'element-plus'
import CodeEditor from '@/components/CodeEditor.vue'
import { hostApi } from '@/api/host'
import { formatHostError } from '@/api/bridge'
import type { JsonSchema } from '@/utils/jsonSchema'
import { DEMO_SCHEMA } from '@/utils/jsonSchema'
import { buildModel, schemaToForm } from '@/utils/schemaToForm'
import type { FormConfig, FormFieldConfig, FormMessages } from '@/utils/schemaToForm'
import { CircleCheck, CopyDocument, Document, MagicStick, RefreshLeft } from '@element-plus/icons-vue'

defineOptions({ name: 'converters-schema-form' })

const { t } = useI18n()

const source = ref('')
const schemaError = ref('')
const config = ref<FormConfig | null>(null)
const notes = ref<string[]>([])
const columns = ref(2)
const activeTab = ref<'config' | 'preview'>('preview')
const previewModel = ref<Record<string, unknown>>({})
const formRef = ref<FormInstance | null>(null)

/** 本地化校验文案 */
const messages = computed<FormMessages>(() => ({
  required: (label) => t('pages.schemaForm.rule.required', { label }),
  minLength: (label, count) => t('pages.schemaForm.rule.minLength', { label, count }),
  maxLength: (label, count) => t('pages.schemaForm.rule.maxLength', { label, count }),
  email: (label) => t('pages.schemaForm.rule.email', { label }),
  url: (label) => t('pages.schemaForm.rule.url', { label }),
  pattern: (label) => t('pages.schemaForm.rule.pattern', { label }),
  minItems: (label, count) => t('pages.schemaForm.rule.minItems', { label, count }),
  minimum: (label, value) => t('pages.schemaForm.rule.minimum', { label, value }),
  maximum: (label, value) => t('pages.schemaForm.rule.maximum', { label, value }),
}))

/** 配置 JSON 文本 */
const configText = computed(() => (config.value ? JSON.stringify(config.value, null, 2) : ''))

/** 载入示例 */
function loadDemo(): void {
  source.value = DEMO_SCHEMA
  generate()
}

/** 生成配置 */
function generate(): void {
  schemaError.value = ''
  const text = source.value.trim()
  if (!text) {
    config.value = null
    return
  }

  let parsed: unknown
  try {
    parsed = JSON.parse(text)
  } catch (error) {
    schemaError.value = error instanceof Error ? error.message : String(error)
    config.value = null
    return
  }

  try {
    const result = schemaToForm(parsed as JsonSchema, {
      columns: columns.value,
      labelWidth: '110px',
      withPlaceholder: true,
      textareaThreshold: 120,
      messages: messages.value,
    })
    config.value = result.config
    notes.value = result.notes
    previewModel.value = buildModel(result.config)
  } catch (error) {
    schemaError.value = error instanceof Error ? error.message : String(error)
    config.value = null
  } finally {
    formRef.value?.clearValidate()
  }
}

/** 重置预览值 */
function resetPreview(): void {
  if (!config.value) {
    return
  }

  previewModel.value = buildModel(config.value)
  formRef.value?.clearValidate()
}

/** 跑一次校验（让用户确认生成的规则真的能用） */
async function validatePreview(): Promise<void> {
  const form = formRef.value
  if (!form) {
    return
  }

  try {
    await form.validate()
    ElMessage.success(t('pages.schemaForm.validateOk'))
  } catch {
    ElMessage.warning(t('pages.schemaForm.validateFail'))
  }
}

/** 复制配置 JSON */
async function copyConfig(): Promise<void> {
  if (!configText.value) {
    return
  }

  try {
    await hostApi.native.copyText(configText.value)
    ElMessage.success(t('pages.schemaForm.copied'))
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

/** 点路径取值 */
function getValue(path: string): unknown {
  const segments = path.split('.')
  let cursor: unknown = previewModel.value
  for (const segment of segments) {
    if (typeof cursor !== 'object' || cursor === null) {
      return undefined
    }

    cursor = (cursor as Record<string, unknown>)[segment]
  }

  return cursor
}

/** 点路径写值 */
function setValue(path: string, value: unknown): void {
  const segments = path.split('.')
  let cursor: Record<string, unknown> = previewModel.value
  for (let index = 0; index < segments.length - 1; index++) {
    const key = segments[index]
    const next = cursor[key]
    if (typeof next !== 'object' || next === null) {
      cursor[key] = {}
    }

    cursor = cursor[key] as Record<string, unknown>
  }

  cursor[segments[segments.length - 1]] = value
}

/** JSON 控件的文本 */
function jsonText(path: string): string {
  const value = getValue(path)
  if (typeof value === 'string') {
    return value
  }

  try {
    return JSON.stringify(value ?? {}, null, 2)
  } catch {
    return ''
  }
}

/** JSON 控件写回（解析失败就存原文，交给用户自己改） */
function setJsonText(path: string, text: string): void {
  try {
    setValue(path, JSON.parse(text))
  } catch {
    setValue(path, text)
  }
}

/** 日期选择器的 value-format */
function dateFormat(field: FormFieldConfig): string {
  return field.dateType === 'datetime' ? 'YYYY-MM-DD HH:mm:ss' : 'YYYY-MM-DD'
}
</script>

<template>
  <div class="page">
    <el-card shadow="never" class="header-card">
      <div class="toolbar">
        <span class="panel-title">{{ t('pages.schemaForm.title') }}</span>
        <span class="subtitle">{{ t('pages.schemaForm.subtitle') }}</span>
        <div class="toolbar-actions">
          <el-select v-model="columns" size="small" class="col-select" @change="generate">
            <el-option :label="t('pages.schemaForm.col1')" :value="1" />
            <el-option :label="t('pages.schemaForm.col2')" :value="2" />
            <el-option :label="t('pages.schemaForm.col3')" :value="3" />
          </el-select>
          <el-button size="small" :icon="Document" @click="loadDemo">{{ t('pages.schemaForm.demo') }}</el-button>
          <el-button size="small" type="primary" :icon="MagicStick" @click="generate">
            {{ t('pages.schemaForm.generate') }}
          </el-button>
        </div>
      </div>
    </el-card>

    <div class="body">
      <div class="pane">
        <div class="pane-head">
          <span class="pane-title">{{ t('pages.schemaForm.schemaTitle') }}</span>
        </div>
        <div class="editor-box">
          <CodeEditor v-model="source" language="json" :placeholder="t('pages.schemaForm.placeholder')" />
        </div>
        <div v-if="schemaError" class="error-line">{{ schemaError }}</div>
        <div v-if="notes.length > 0" class="notes">
          <span class="notes-title">{{ t('pages.schemaForm.notesTitle') }}</span>
          <span v-for="note in notes" :key="note" class="note mono">{{ note }}</span>
        </div>
      </div>

      <div class="pane">
        <div class="pane-head">
          <el-radio-group v-model="activeTab" size="small">
            <el-radio-button value="preview">{{ t('pages.schemaForm.tabPreview') }}</el-radio-button>
            <el-radio-button value="config">{{ t('pages.schemaForm.tabConfig') }}</el-radio-button>
          </el-radio-group>

          <span v-if="config" class="stat-line">
            {{ t('pages.schemaForm.statLine', { fields: config.fields.length }) }}
          </span>

          <div class="head-actions">
            <el-button size="small" :disabled="!config" :icon="RefreshLeft" @click="resetPreview">
              {{ t('pages.schemaForm.reset') }}
            </el-button>
            <el-button size="small" :disabled="!config" :icon="CircleCheck" @click="validatePreview">
              {{ t('pages.schemaForm.validate') }}
            </el-button>
            <el-button size="small" type="primary" :disabled="!configText" :icon="CopyDocument" @click="copyConfig">
              {{ t('pages.schemaForm.copy') }}
            </el-button>
          </div>
        </div>

        <div v-if="!config" class="placeholder">
          <span>{{ t('pages.schemaForm.placeholderOutput') }}</span>
        </div>

        <template v-else-if="activeTab === 'config'">
          <div class="editor-box">
            <CodeEditor :model-value="configText" language="json" readonly />
          </div>
        </template>

        <div v-else class="preview">
          <el-form
            ref="formRef"
            :model="previewModel"
            :label-width="config.labelWidth"
            label-position="right"
            @submit.prevent
          >
            <el-row :gutter="16">
              <el-col v-for="field in config.fields" :key="field.prop" :span="field.span">
                <el-form-item :label="field.label" :prop="field.prop" :rules="field.rules">
                  <div class="field-wrap" :style="{ paddingLeft: `${field.depth * 10}px` }">
                    <el-input
                      v-if="field.component === 'input'"
                      :model-value="String(getValue(field.prop) ?? '')"
                      size="small"
                      :placeholder="field.placeholder"
                      @update:model-value="(value: string) => setValue(field.prop, value)"
                    />

                    <el-input
                      v-else-if="field.component === 'textarea'"
                      :model-value="String(getValue(field.prop) ?? '')"
                      type="textarea"
                      :rows="3"
                      size="small"
                      :placeholder="field.placeholder"
                      @update:model-value="(value: string) => setValue(field.prop, value)"
                    />

                    <el-input
                      v-else-if="field.component === 'json'"
                      :model-value="jsonText(field.prop)"
                      type="textarea"
                      :rows="4"
                      size="small"
                      @update:model-value="(value: string) => setJsonText(field.prop, value)"
                    />

                    <el-input-number
                      v-else-if="field.component === 'input-number'"
                      :model-value="Number(getValue(field.prop) ?? 0)"
                      size="small"
                      :step="field.step ?? 1"
                      controls-position="right"
                      @update:model-value="(value: number | undefined) => setValue(field.prop, value ?? 0)"
                    />

                    <el-switch
                      v-else-if="field.component === 'switch'"
                      :model-value="Boolean(getValue(field.prop))"
                      @update:model-value="(value: boolean) => setValue(field.prop, value)"
                    />

                    <el-select
                      v-else-if="field.component === 'select'"
                      :model-value="getValue(field.prop)"
                      size="small"
                      clearable
                      :placeholder="field.placeholder"
                      @update:model-value="(value: unknown) => setValue(field.prop, value)"
                    >
                      <el-option
                        v-for="option in field.options ?? []"
                        :key="String(option.value)"
                        :label="option.label"
                        :value="option.value as string | number | boolean"
                      />
                    </el-select>

                    <el-checkbox-group
                      v-else-if="field.component === 'checkbox-group'"
                      :model-value="(getValue(field.prop) as unknown[]) ?? []"
                      size="small"
                      @update:model-value="(value: unknown) => setValue(field.prop, value)"
                    >
                      <el-checkbox
                        v-for="option in field.options ?? []"
                        :key="String(option.value)"
                        :value="option.value as string | number | boolean"
                      >
                        {{ option.label }}
                      </el-checkbox>
                    </el-checkbox-group>

                    <el-date-picker
                      v-else-if="field.component === 'date-picker'"
                      :model-value="getValue(field.prop) as string"
                      size="small"
                      :type="field.dateType ?? 'date'"
                      :value-format="dateFormat(field)"
                      :placeholder="field.placeholder"
                      @update:model-value="(value: unknown) => setValue(field.prop, value)"
                    />

                    <el-time-picker
                      v-else-if="field.component === 'time-picker'"
                      :model-value="getValue(field.prop) as string"
                      size="small"
                      value-format="HH:mm:ss"
                      :placeholder="field.placeholder"
                      @update:model-value="(value: unknown) => setValue(field.prop, value)"
                    />

                    <span v-if="field.description" class="field-desc">{{ field.description }}</span>
                  </div>
                </el-form-item>
              </el-col>
            </el-row>
          </el-form>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped lang="scss">
.page {
  height: 100%;
  min-height: 0;
  display: flex;
  flex-direction: column;
  gap: var(--yd-space-3);
}

.header-card {
  flex: none;

  :deep(.el-card__body) {
    padding: var(--yd-space-3) var(--el-card-padding, 16px);
  }
}

.toolbar {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
}

.panel-title {
  font-weight: 600;
}

.subtitle {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.toolbar-actions {
  margin-left: auto;
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
}

.col-select {
  width: 120px;
}

.body {
  flex: 1;
  min-height: 0;
  display: grid;
  grid-template-columns: minmax(0, 1fr) minmax(0, 1.15fr);
  gap: var(--yd-space-3);
}

.pane {
  min-height: 0;
  min-width: 0;
  display: flex;
  flex-direction: column;
  gap: var(--yd-space-2);
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  padding: var(--yd-space-2) var(--yd-space-3) var(--yd-space-3);
  background: var(--el-bg-color);
}

.pane-head {
  flex: none;
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
}

.pane-title {
  font-weight: 600;
  font-size: var(--yd-font-sm);
}

.head-actions {
  margin-left: auto;
  display: flex;
  gap: var(--yd-space-2);
}

.stat-line {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.editor-box {
  flex: 1;
  min-height: 0;
  min-width: 0;
  display: flex;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  overflow: hidden;
}

.preview {
  flex: 1;
  min-height: 0;
  overflow: auto;
  padding-right: var(--yd-space-1);
}

.error-line {
  flex: none;
  font-size: var(--yd-font-xs);
  color: var(--el-color-danger);
}

.placeholder {
  flex: 1;
  display: flex;
  align-items: center;
  justify-content: center;
  color: var(--el-text-color-placeholder);
  font-size: var(--yd-font-xs);
  border: 1px dashed var(--el-border-color-lighter);
  border-radius: 6px;
}

.notes {
  flex: none;
  display: flex;
  flex-wrap: wrap;
  gap: var(--yd-space-2);
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.notes-title {
  color: var(--el-color-warning);
}

.note {
  color: var(--el-text-color-secondary);
}

.mono {
  font-family: var(--el-font-family-mono, monospace);
}

.field-wrap {
  display: flex;
  flex-direction: column;
  gap: 2px;
  width: 100%;
  min-width: 0;
}

.field-desc {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
  line-height: 1.4;
}

@media (max-width: 1180px) {
  .body {
    grid-template-columns: minmax(0, 1fr);
  }
}
</style>
