<script setup lang="ts">
import { computed, reactive, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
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

/**
 * 数字进制转换
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/Converters/NumberBaseConverterPage`
 * （XAML 235 行 + code-behind 19 行 + 页面 VM 144 行 + 两个控件 VM 422 行）。
 *
 * 旧版有两个模式：
 *   - **基础模式**：十六 / 十 / 八 / 二进制四框联动，改任意一框即以其为输入进制重算其余三框。
 *   - **高级模式**：任意字典（含 RFC-4648 Base16/32/32Hex/64/64Url 与自定义字典）互转。
 *
 * 算法本身（`utils/numberBase.ts`）已按 README §6.9 判据在前端实现：
 * 它不触碰系统边界，走桥接只会平白多一次 COM 往返。
 *
 * 旧版的 `IsFormatted` / `ChangeNumberFormattingMessage` / `ChangeInfoBarStatusMessage`
 * 三套消息机制（WeakReferenceMessenger 广播）在这里退化为普通响应式状态 ——
 * 单页面内不需要那层解耦。
 */

type BasicKey = 'hexadecimal' | 'decimal' | 'octal' | 'binary'

interface BasicField {
  key: BasicKey
  format: NumberBaseFormat
}

/** 顺序与旧版 XAML 一致：十六 → 十 → 八 → 二 */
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

function toMessage(cause: unknown): string {
  return cause instanceof Error ? cause.message : String(cause)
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

function convertBasic(formatAll: boolean): void {
  const active = BASIC_FIELDS.find((f) => f.format.id === inputBase.value.id) ?? BASIC_FIELDS[1]
  const raw = values[active.key]

  // 与旧版一致：出错或输入为空时，其余三框一律清空（而不是保留上一次结果）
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

function onBasicInput(field: BasicField): void {
  inputBase.value = field.format
  convertBasic(false)
}

/** 失焦时把「当前输入框」的内容规整为分组形式（旧版 `InputFocusChanged`） */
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
  () =>
    BASIC_FIELDS.find((f) => f.format.id === inputBase.value.id)?.format.displayName ?? '十进制',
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

function resolveFormat(
  format: NumberBaseFormat,
  dictionary: string,
): NumberBaseFormat {
  return format.kind === 'custom' ? buildCustomFormat(format, dictionary) : format
}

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

function onOutputFormatChange(value: string): void {
  if (value === CUSTOM_FORMAT.id && !outputDictionary.value) {
    outputDictionary.value = DEFAULT_CUSTOM_DICTIONARY
  }
}

/* ------------------------------ 联动 ------------------------------ */

watch(isFormatted, () => {
  // 与旧版一致：切换格式化开关会重算**全部**四框（含正在编辑的那一框）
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
    ElMessage.success('复制成功')
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${toMessage(cause)}`)
  }
}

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
    ElMessage.error(`粘贴失败：${toMessage(cause)}`)
  }
}

function clearBasic(): void {
  for (const field of BASIC_FIELDS) {
    values[field.key] = ''
  }
  inputBase.value = DECIMAL
  error.value = ''
}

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
          <span class="switch-title">数字格式化</span>
          <span class="switch-desc">
            开启后按进制分组显示（二进制/十六进制每 4 位，十进制/八进制每 3 位）
          </span>
        </div>
      </div>

      <el-divider />

      <div class="switch-row">
        <el-switch v-model="advancedMode" />
        <div class="switch-text">
          <span class="switch-title">高级模式</span>
          <span class="switch-desc">
            支持 RFC-4648 Base16 / Base32 / Base32Hex / Base64 / Base64Url 与自定义字典互转
          </span>
        </div>
      </div>
    </el-card>

    <el-alert
      v-if="error"
      class="error"
      type="warning"
      :closable="false"
      show-icon
      title="转换提示"
      :description="error"
    />

    <!-- ------------------------------ 基础模式 ------------------------------ -->
    <el-card v-if="!advancedMode" shadow="never" class="panel">
      <template #header>
        <div class="panel-header">
          <span class="panel-title">基础转换</span>
          <span class="panel-actions">
            <el-tag size="small" effect="plain">输入进制：{{ activeBaseName }}</el-tag>
            <el-button size="small" text @click="clearBasic">清空</el-button>
          </span>
        </div>
      </template>

      <div class="fields">
        <div v-for="field in BASIC_FIELDS" :key="field.key" class="field">
          <div class="field-head">
            <span class="field-label">{{ field.format.displayName }}</span>
            <el-button size="small" text @click="pasteInto(field.key)">粘贴</el-button>
          </div>
          <el-input
            v-model="values[field.key]"
            class="field-input mono"
            type="textarea"
            :rows="2"
            resize="none"
            :placeholder="`输入${field.format.displayName}数值，其余进制自动换算`"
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
          <span class="panel-title">高级转换</span>
          <span class="panel-actions">
            <el-button size="small" text @click="clearAdvanced">清空</el-button>
          </span>
        </div>
      </template>

      <div class="advanced">
        <div class="advanced-row">
          <span class="advanced-label">输入字典</span>
          <el-select
            v-model="inputFormatId"
            class="advanced-select"
            placeholder="请选择"
            @change="onInputFormatChange"
          >
            <el-option
              v-for="item in ADVANCED_FORMATS"
              :key="item.id"
              :label="item.displayName"
              :value="item.id"
            />
          </el-select>
          <template v-if="useInputCustom">
            <el-input
              v-model="inputDictionary"
              class="advanced-dict mono"
              placeholder="自定义字典，如 0123456789ABCDEF"
            />
            <el-tag size="small" effect="plain">基数 {{ inputCustomBase }}</el-tag>
          </template>
        </div>

        <div class="field">
          <div class="field-head">
            <span class="field-label">输入</span>
            <el-button size="small" text @click="pasteInto('input')">粘贴</el-button>
          </div>
          <el-input
            v-model="advancedInput"
            class="field-input mono"
            type="textarea"
            :rows="3"
            resize="none"
            placeholder="输入待转换的数值"
          />
        </div>

        <div class="advanced-row">
          <span class="advanced-label">输出字典</span>
          <el-select
            v-model="outputFormatId"
            class="advanced-select"
            placeholder="请选择"
            @change="onOutputFormatChange"
          >
            <el-option
              v-for="item in ADVANCED_FORMATS"
              :key="item.id"
              :label="item.displayName"
              :value="item.id"
            />
          </el-select>
          <template v-if="useOutputCustom">
            <el-input
              v-model="outputDictionary"
              class="advanced-dict mono"
              placeholder="自定义字典，如 0123456789ABCDEF"
            />
            <el-tag size="small" effect="plain">基数 {{ outputCustomBase }}</el-tag>
          </template>
        </div>

        <div class="field">
          <div class="field-head">
            <span class="field-label">输出</span>
            <span class="field-actions">
              <el-tag v-if="advancedOutput" size="small" effect="plain">
                {{ advancedOutput.length }} 字符
              </el-tag>
              <el-button
                size="small"
                text
                :disabled="!advancedOutput"
                @click="copyText(advancedOutput)"
              >
                复制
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
            placeholder="转换结果"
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
  font-size: 12px;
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
  font-size: 13px;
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
    font-size: 13px;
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
  font-size: 13px;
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
