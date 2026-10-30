<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import { computed, reactive, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi, isDomainAvailable } from '@/api/host'
import {
  ADVANCED_FORMATS,
  BINARY,
  CUSTOM_FORMAT,
  DECIMAL,
  DEFAULT_CUSTOM_DICTIONARY,
  HEXADECIMAL,
  OCTAL,
  RFC4648_BASE16,
  RFC4648_BASE64,
  bigintToBase,
  buildCustomFormat,
  formatNumberString,
  stringToBase,
  type NumberBaseFormat,
} from '@/utils/numberBase'
import { CopyDocument, Delete, DocumentCopy } from '@element-plus/icons-vue'
defineOptions({ name: "converters-number-base" });

/**
 * 数字进制转换
 * ----------------------------------------------------------------------------
 *
 * 两个模式：
 *   - **基础模式**：十六 / 十 / 八 / 二进制四框联动，改任意一框即以其为输入进制重算其余三框。
 *   - **高级模式**：任意字典（含 RFC-4648 Base16/32/32Hex/64/64Url 与自定义字典）互转。
 *
 * 算法本身（`utils/numberBase.ts`）在前端实现：
 * 它不触碰系统边界，走桥接只会平白多一次 COM 往返。
 *
 * 状态通知用普通响应式状态 —— 单页面内不需要消息广播那层解耦。
 */

type BasicKey = 'hexadecimal' | 'decimal' | 'octal' | 'binary'

interface BasicField {
  key: BasicKey
  format: NumberBaseFormat
}

/** 顺序：十六 → 十 → 八 → 二 */
const BASIC_FIELDS: readonly BasicField[] = [
  { key: 'hexadecimal', format: HEXADECIMAL },
  { key: 'decimal', format: DECIMAL },
  { key: 'octal', format: OCTAL },
  { key: 'binary', format: BINARY },
]

/* ------------------------------ 公共状态 ------------------------------ */

const isFormatted = ref(true)
const advancedMode = ref(false)
const error = ref('')

const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const { t } = useI18n()

/** 转换为消息。 */
function toMessage(cause: unknown): string {
  return formatHostError(cause)
}

/* ------------------------------ 基础模式 ------------------------------ */

const values = reactive<Record<BasicKey, string>>({
  hexadecimal: '',
  decimal: '',
  octal: '',
  binary: '',
})

/** 当前输入框对应的进制 —— 决定"以谁为准"以及失焦时格式化哪一框 */
const inputBase = ref<NumberBaseFormat>(DECIMAL)

/** 转换基础。 */
function convertBasic(formatAll: boolean): void {
  const active = BASIC_FIELDS.find((f) => f.format.id === inputBase.value.id) ?? BASIC_FIELDS[1]
  const raw = values[active.key]

  // 出错或输入为空时，其余三框一律清空（而不是保留上一次结果）
  const outputs: Record<BasicKey, string> = {
    hexadecimal: '',
    decimal: '',
    octal: '',
    binary: '',
  }
  let message = ''

  try {
    const parsed = stringToBase(raw, inputBase.value)
    if (parsed !== null) {
      outputs.hexadecimal = bigintToBase(parsed, HEXADECIMAL, isFormatted.value)
      outputs.decimal = bigintToBase(parsed, DECIMAL, isFormatted.value)
      outputs.octal = bigintToBase(parsed, OCTAL, isFormatted.value)
      outputs.binary = bigintToBase(parsed, BINARY, isFormatted.value)
    }
  } catch (cause: unknown) {
    message = toMessage(cause)
  }

  error.value = message

  for (const field of BASIC_FIELDS) {
    // 正在编辑的那一框不回填 —— 否则光标与用户输入会被"规范形式"顶掉
    if (formatAll || field.format.id !== inputBase.value.id) {
      values[field.key] = outputs[field.key]
    }
  }
}

/** 响应基础输入事件。 */
function onBasicInput(field: BasicField): void {
  inputBase.value = field.format
  convertBasic(false)
}

/** 失焦时把「当前输入框」的内容规整为分组形式 */
function onBasicBlur(field: BasicField): void {
  if (!isFormatted.value) {
    return
  }
  if (field.format.id !== inputBase.value.id) {
    return
  }
  if (values[field.key].length === 0) {
    return
  }
  values[field.key] = formatNumberString(values[field.key], field.format)
}

const activeBaseName = computed(
  () => t(BASIC_FIELDS.find((f) => f.format.id === inputBase.value.id)?.format.labelKey ?? 'pages.numberBase.formats.decimal'),
)

/* ------------------------------ 高级模式 ------------------------------ */

const inputFormatId = ref(RFC4648_BASE16.id)
const outputFormatId = ref(RFC4648_BASE64.id)
const inputDictionary = ref('')
const outputDictionary = ref('')

const advancedInput = ref('')
const advancedOutput = ref('')

const inputFormat = computed(
  () => ADVANCED_FORMATS.find((f) => f.id === inputFormatId.value) ?? RFC4648_BASE16,
)
const outputFormat = computed(
  () => ADVANCED_FORMATS.find((f) => f.id === outputFormatId.value) ?? RFC4648_BASE64,
)

const useInputCustom = computed(() => inputFormat.value.kind === 'custom')
const useOutputCustom = computed(() => outputFormat.value.kind === 'custom')

/** 自定义字典的基数 = 字典长度，UI 上实时回显，省得用户去数 */
const inputCustomBase = computed(() => inputDictionary.value.length)
const outputCustomBase = computed(() => outputDictionary.value.length)

/** 返回解析结果 Format。 */
function resolveFormat(
  format: NumberBaseFormat,
  dictionary: string,
): NumberBaseFormat {
  return format.kind === 'custom' ? buildCustomFormat(format, dictionary) : format
}

/** 转换 Advanced。 */
function convertAdvanced(): void {
  if (!advancedInput.value) {
    advancedOutput.value = ''
    error.value = ''
    return
  }

  try {
    const inFormat = resolveFormat(inputFormat.value, inputDictionary.value)
    const outFormat = resolveFormat(outputFormat.value, outputDictionary.value)
    const parsed = stringToBase(advancedInput.value, inFormat)
    advancedOutput.value = parsed === null ? '' : bigintToBase(parsed, outFormat, isFormatted.value)
    error.value = ''
  } catch (cause: unknown) {
    advancedOutput.value = ''
    error.value = toMessage(cause)
  }
}

// 选中自定义字典时预填一个默认字典，避免用户面对空串无从下手
function onInputFormatChange(value: string): void {
  if (value === CUSTOM_FORMAT.id && !inputDictionary.value) {
    inputDictionary.value = DEFAULT_CUSTOM_DICTIONARY
  }
}

/** 响应输出格式化改变事件。 */
function onOutputFormatChange(value: string): void {
  if (value === CUSTOM_FORMAT.id && !outputDictionary.value) {
    outputDictionary.value = DEFAULT_CUSTOM_DICTIONARY
  }
}

/* ------------------------------ 联动 ------------------------------ */

watch(isFormatted, () => {
  // 切换格式化开关会重算**全部**四框（含正在编辑的那一框）
  convertBasic(true)
  if (advancedMode.value) {
    convertAdvanced()
  }
})

watch(advancedMode, (enabled) => {
  error.value = ''
  if (enabled) {
    convertAdvanced()
  } else {
    convertBasic(true)
  }
})

watch(
  [advancedInput, inputFormatId, outputFormatId, inputDictionary, outputDictionary],
  () => {
    if (advancedMode.value) {
      convertAdvanced()
    }
  },
)

/* ------------------------------ 剪贴板 ------------------------------ */

async function copyText(text: string): Promise<void> {
  if (!text) {
    return
  }
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success(t('pages.numberBase.copySucceeded'))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.numberBase.copyFailed', { msg: toMessage(cause) }))
  }
}

/** 粘贴到目标位置。 */
async function pasteInto(key: BasicKey | 'input'): Promise<void> {
  try {
    const text = nativeBridgeAvailable.value
      ? (await hostApi.native.readClipboardText()).text
      : await navigator.clipboard.readText()

    if (key === 'input') {
      advancedInput.value = text
    } else {
      values[key] = text
      const field = BASIC_FIELDS.find((f) => f.key === key)
      if (field) {
        inputBase.value = field.format
        convertBasic(false)
      }
    }
  } catch (cause: unknown) {
    ElMessage.error(t('pages.numberBase.pasteFailed', { msg: toMessage(cause) }))
  }
}

/** 清空基础。 */
function clearBasic(): void {
  for (const field of BASIC_FIELDS) {
    values[field.key] = ''
  }
  inputBase.value = DECIMAL
  error.value = ''
}

/** 清空 Advanced。 */
function clearAdvanced(): void {
  advancedInput.value = ''
  advancedOutput.value = ''
  error.value = ''
}
</script>

<template>
  <div class="number-base">
    <el-card shadow="never" class="switches">
      <div class="switch-row">
        <el-switch v-model="isFormatted" />
        <div class="switch-text">
          <span class="switch-title">{{ t('pages.numberBase.formatToggle') }}</span>
          <span class="switch-desc">{{ t('pages.numberBase.formatToggleHint') }}</span>
        </div>
      </div>

      <el-divider />

      <div class="switch-row">
        <el-switch v-model="advancedMode" />
        <div class="switch-text">
          <span class="switch-title">{{ t('pages.numberBase.advancedToggle') }}</span>
          <span class="switch-desc">{{ t('pages.numberBase.advancedToggleHint') }}</span>
        </div>
      </div>
    </el-card>

    <el-alert
      v-if="error"
      class="error"
      type="warning"
      :closable="false"
      show-icon
      :title="t('pages.numberBase.errorTitle')"
      :description="error"
    />

    <!-- ------------------------------ 基础模式 ------------------------------ -->
    <el-card v-if="!advancedMode" shadow="never" class="panel">
      <template #header>
        <div class="panel-header">
          <span class="panel-title">{{ t('pages.numberBase.basicTitle') }}</span>
          <span class="panel-actions">
            <el-tag size="small" effect="plain">
              {{ t('pages.numberBase.inputBase', { name: activeBaseName }) }}
            </el-tag>
            <el-button size="small" text :icon="Delete" @click="clearBasic">{{ t('pages.numberBase.clear') }}</el-button>
          </span>
        </div>
      </template>

      <div class="fields">
        <div v-for="field in BASIC_FIELDS" :key="field.key" class="field">
          <div class="field-head">
            <span class="field-label">{{ t(field.format.labelKey) }}</span>
            <el-button size="small" text :icon="DocumentCopy" @click="pasteInto(field.key)">{{ t('pages.numberBase.paste') }}</el-button>
          </div>
          <el-input
            v-model="values[field.key]"
            class="field-input mono"
            type="textarea"
            :rows="2"
            resize="none"
            :placeholder="t('pages.numberBase.basicPlaceholder', { name: t(field.format.labelKey) })"
            @input="onBasicInput(field)"
            @blur="onBasicBlur(field)"
          />
        </div>
      </div>
    </el-card>

    <!-- ------------------------------ 高级模式 ------------------------------ -->
    <el-card v-else shadow="never" class="panel">
      <template #header>
        <div class="panel-header">
          <span class="panel-title">{{ t('pages.numberBase.advancedTitle') }}</span>
          <span class="panel-actions">
            <el-button size="small" text :icon="Delete" @click="clearAdvanced">{{ t('pages.numberBase.clear') }}</el-button>
          </span>
        </div>
      </template>

      <div class="advanced">
        <div class="advanced-row">
          <span class="advanced-label">{{ t('pages.numberBase.inputDictionary') }}</span>
          <el-select
            v-model="inputFormatId"
            class="advanced-select"
            :placeholder="t('pages.numberBase.selectPlaceholder')"
            @change="onInputFormatChange"
          >
            <el-option
              v-for="item in ADVANCED_FORMATS"
              :key="item.id"
              :label="t(item.labelKey)"
              :value="item.id"
            />
          </el-select>
          <template v-if="useInputCustom">
            <el-input
              v-model="inputDictionary"
              class="advanced-dict mono"
              :placeholder="t('pages.numberBase.customDictionaryPlaceholder')"
            />
            <el-tag size="small" effect="plain">
              {{ t('pages.numberBase.baseCount', { base: inputCustomBase }) }}
            </el-tag>
          </template>
        </div>

        <div class="field">
          <div class="field-head">
            <span class="field-label">{{ t('pages.numberBase.inputLabel') }}</span>
            <el-button size="small" text :icon="DocumentCopy" @click="pasteInto('input')">{{ t('pages.numberBase.paste') }}</el-button>
          </div>
          <el-input
            v-model="advancedInput"
            class="field-input mono"
            type="textarea"
            :rows="3"
            resize="none"
            :placeholder="t('pages.numberBase.inputValuePlaceholder')"
          />
        </div>

        <div class="advanced-row">
          <span class="advanced-label">{{ t('pages.numberBase.outputDictionary') }}</span>
          <el-select
            v-model="outputFormatId"
            class="advanced-select"
            :placeholder="t('pages.numberBase.selectPlaceholder')"
            @change="onOutputFormatChange"
          >
            <el-option
              v-for="item in ADVANCED_FORMATS"
              :key="item.id"
              :label="t(item.labelKey)"
              :value="item.id"
            />
          </el-select>
          <template v-if="useOutputCustom">
            <el-input
              v-model="outputDictionary"
              class="advanced-dict mono"
              :placeholder="t('pages.numberBase.customDictionaryPlaceholder')"
            />
            <el-tag size="small" effect="plain">
              {{ t('pages.numberBase.baseCount', { base: outputCustomBase }) }}
            </el-tag>
          </template>
        </div>

        <div class="field">
          <div class="field-head">
            <span class="field-label">{{ t('pages.numberBase.outputLabel') }}</span>
            <span class="field-actions">
              <el-tag v-if="advancedOutput" size="small" effect="plain">
                {{ t('pages.numberBase.charCount', { count: advancedOutput.length }) }}
              </el-tag>
              <el-button
                size="small"
                text
                :disabled="!advancedOutput"
                :icon="CopyDocument"
                @click="copyText(advancedOutput)"
              >
                {{ t('pages.numberBase.copy') }}
              </el-button>
            </span>
          </div>
          <el-input
            class="field-input mono"
            type="textarea"
            :rows="3"
            resize="none"
            readonly
            :model-value="advancedOutput"
            :placeholder="t('pages.numberBase.resultPlaceholder')"
          />
        </div>
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.number-base {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.switches {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 12px 16px;
  }

  :deep(.el-divider--horizontal) {
    margin: 10px 0;
  }
}

.switch-row {
  display: flex;
  align-items: center;
  gap: 14px;
}

.switch-text {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.switch-title {
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.switch-desc {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.error {
  flex-shrink: 0;
}

.panel {
  flex: 1;
  min-height: 0;
  overflow: auto;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 14px;
  }
}

.panel-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  min-height: 24px;
}

.panel-title {
  font-weight: 600;
}

.panel-actions {
  display: flex;
  align-items: center;
  gap: 8px;
}

.fields {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 14px;
}

.field {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.field-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  min-height: 24px;
}

.field-label {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.field-actions {
  display: flex;
  align-items: center;
  gap: 6px;
}

.field-input {
  :deep(.el-textarea__inner) {
    font-size: var(--yd-font-xs);
    line-height: 1.6;
  }
}

.mono {
  :deep(.el-textarea__inner),
  :deep(.el-input__inner) {
    font-family: var(--el-font-family-mono, monospace);
  }
}

.advanced {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.advanced-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.advanced-label {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
  min-width: 60px;
}

.advanced-select {
  width: 240px;
}

.advanced-dict {
  width: 280px;
}
</style>
