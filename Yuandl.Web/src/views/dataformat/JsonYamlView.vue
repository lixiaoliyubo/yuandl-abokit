<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import type { DropLoadOptions } from '@/directives/dropLoad'
import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi, isDomainAvailable } from '@/api/host'
import CodeEditor from '@/components/CodeEditor.vue'
import type { CodeLanguage } from '@/utils/codeLanguages'
import {
  INDENT_OPTIONS,
  isValidJson,
  isValidYaml,
  jsonToYaml,
  yamlToJson,
  JsonYamlParseError,
  type ConvertDirection,
  type IndentSize,
} from '@/utils/jsonYaml'
import { CopyDocument, Delete, Document, DocumentCopy, FolderOpened, Top } from '@element-plus/icons-vue'
defineOptions({ name: "converters-json-yaml" });

/**
 * JSON / YAML 互转
 * ----------------------------------------------------------------------------
 *
 * 行为要点：
 *   · **输入即转换**（不是按钮触发）；
 *   · 切换方向时，若当前**输出**恰好是新方向的合法输入，就把它搬到输入框
 *     （见 `switchDirection`）；
 *   · 缩进只提供 2 / 4 两种。
 *
 * 转换本身在 `utils/jsonYaml.ts`，用 `js-yaml` 实现 —— 理由与差异见该文件头注释。
 *
 * 🔴 本页所有面向用户的文案都走 vue-i18n，词条在 `locales/pages/jsonYaml.ts` 的 `jsonYaml` 命名空间下。
 */

const { t } = useI18n()

const direction = ref<ConvertDirection>('json-to-yaml')
const indent = ref<IndentSize>(2)

const input = ref('')
const output = ref('')
/**
 * 错误描述 —— 存的是**词条 key + 插值参数**，不是已拼好的文案。
 *
 * 🔴 存 key 而不是字符串：切语言时提示要跟着变（`computed` 会重算），
 *    存成品字符串则永远停在旧语言上。
 */
const errorKey = ref('')
const errorParams = ref<Record<string, string | number>>({})
/** 错误文案（跟随当前语言） */
const error = computed(() => (errorKey.value ? t(errorKey.value, errorParams.value) : ''))

const fileBridgeAvailable = computed(() => isDomainAvailable('file'))
const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const hasInput = computed(() => input.value.trim().length > 0)
const hasOutput = computed(() => output.value.length > 0)

const inputLanguage = computed<CodeLanguage>(() => (direction.value === 'json-to-yaml' ? 'json' : 'yaml'))
const outputLanguage = computed<CodeLanguage>(() => (direction.value === 'json-to-yaml' ? 'yaml' : 'json'))
const inputTitle = computed(() =>
  inputLanguage.value === 'json' ? t('pages.jsonYaml.inputJson') : t('pages.jsonYaml.inputYaml'),
)
const outputTitle = computed(() =>
  outputLanguage.value === 'json' ? t('pages.jsonYaml.outputJson') : t('pages.jsonYaml.outputYaml'),
)

/** 示例 JSON —— 是**示例数据**本身，不翻译 */
const SAMPLE_JSON = `{
  "id": 1,
  "name": "张三",
  "age": 25,
  "isActive": true,
  "address": { "city": "北京", "zipCode": "100000" },
  "hobbies": ["读书", "游泳"]
}`

/** 转换为消息。 */
function toMessage(cause: unknown): string {
  return formatHostError(cause)
}

/** 设置错误描述（词条 key + 参数） */
function setError(key: string, params: Record<string, string | number> = {}): void {
  errorKey.value = key
  errorParams.value = params
}

/** 运行转换。 */
function runConvert(): void {
  if (!hasInput.value) {
    output.value = ''
    setError('')
    return
  }

  try {
    const result =
      direction.value === 'json-to-yaml'
        ? jsonToYaml(input.value, indent.value)
        : yamlToJson(input.value, indent.value)

    output.value = result
    // 转换函数返回空串表示"没有可输出的内容"（空文档、只有注释、裸 null 等）
    if (result === '') {
      setError('pages.jsonYaml.emptyResult', { lang: inputLanguage.value.toUpperCase() })
    } else {
      setError('')
    }
  } catch (cause: unknown) {
    output.value = ''
    if (cause instanceof JsonYamlParseError) {
      setError(`pages.jsonYaml.errors.${cause.key}`, cause.params)
    } else {
      setError('pages.jsonYaml.errors.unknown', { msg: toMessage(cause) })
    }
  }
}

/** 输入、方向、缩进任一变化即重算（输入即转换） */
watch([input, direction, indent], runConvert)

/**
 * 切换方向时，如果当前输出正好是新方向的合法输入，就搬到输入框接着转
 */
function switchDirection(next: ConvertDirection): void {
  if (next === direction.value) {
    return
  }

  const carryOver = next === 'json-to-yaml' ? isValidJson(output.value) : isValidYaml(output.value)
  if (carryOver) {
    input.value = output.value
  }

  direction.value = next
}

/** 用可写计算属性承接 radio-group 的 v-model，顺带把「切换方向」的副作用收进来 */
const directionModel = computed({
  get: () => direction.value,
  set: (next: ConvertDirection) => switchDirection(next),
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
    ElMessage.success(t('pages.jsonYaml.copied'))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.jsonYaml.copyFailed', { msg: toMessage(cause) }))
  }
}

/** 粘贴输入。 */
async function pasteInput(): Promise<void> {
  try {
    input.value = nativeBridgeAvailable.value
      ? (await hostApi.native.readClipboardText()).text
      : await navigator.clipboard.readText()
  } catch (cause: unknown) {
    ElMessage.error(t('pages.jsonYaml.pasteFailed', { msg: toMessage(cause) }))
  }
}

/** 打开文件。 */
async function openFile(): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning(t('pages.jsonYaml.notInHost'))
    return
  }

  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.jsonYaml.pickFileTitle'),
      // 🔴 过滤器串用 `|` 分隔「描述|模式」；vue-i18n 会把消息里的 `|` 当复数分隔符，
      //    所以描述文字拆成独立词条、在这里用 `|` 拼回去。
      filter: [
        `${t('pages.jsonYaml.pickFilterAll')}|*.*`,
        `${t('pages.jsonYaml.pickFilterJson')}|*.json`,
        `${t('pages.jsonYaml.pickFilterYaml')}|*.yaml;*.yml`,
        `${t('pages.jsonYaml.pickFilterText')}|*.txt`,
      ].join('|'),
    })
    if (picked.canceled || picked.paths.length === 0) {
      return
    }

    const file = await hostApi.file.readText(picked.paths[0])
    input.value = file.text
    ElMessage.success(t('pages.jsonYaml.readOk', { path: file.path }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.jsonYaml.readFailed', { msg: toMessage(cause) }))
  }
}

/** 使用输出 As 输入。 */
function useOutputAsInput(): void {
  if (hasOutput.value) {
    input.value = output.value
  }
}

/** 清空全部。 */
function clearAll(): void {
  input.value = ''
  output.value = ''
  setError('')
}

// 拖入文件载入（v-drop-load，全局指令）：见 directives/dropLoad.ts
const dropLoad: DropLoadOptions = { exts: ['.json', '.yaml', '.yml', '.txt'], onLoad: (content) => { input.value = content } }
</script>

<template>
  <div class="json-yaml" v-drop-load="dropLoad">
    <el-card shadow="never" class="options">
      <div class="option-row">
        <span class="option-label">{{ t('pages.jsonYaml.convert') }}</span>
        <el-radio-group v-model="directionModel">
          <el-radio-button value="json-to-yaml">JSON → YAML</el-radio-button>
          <el-radio-button value="yaml-to-json">YAML → JSON</el-radio-button>
        </el-radio-group>

        <span class="option-label">{{ t('pages.jsonYaml.indent') }}</span>
        <el-radio-group v-model="indent">
          <el-radio-button v-for="item in INDENT_OPTIONS" :key="item.value" :value="item.value">
            {{ t(item.labelKey) }}
          </el-radio-button>
        </el-radio-group>

        <div class="option-actions">
          <!-- 页面级动作条统一用默认尺寸：与其它页头部按钮一致 -->
          <el-button :disabled="!hasOutput" :icon="Top" @click="useOutputAsInput">{{ t('pages.jsonYaml.resultToInput') }}</el-button>
          <el-button :disabled="!input && !output" :icon="Delete" @click="clearAll">{{ t('pages.jsonYaml.clear') }}</el-button>
        </div>
      </div>
    </el-card>

    <el-alert
      v-if="error"
      class="error"
      type="error"
      :closable="false"
      show-icon
      :title="t('pages.jsonYaml.convertFailedTitle')"
      :description="error"
    />

    <div class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ inputTitle }}</span>
            <span class="pane-actions">
              <el-tag v-if="hasInput" size="small" effect="plain">{{ t('pages.jsonYaml.charCount', { count: input.length }) }}</el-tag>
              <el-button size="small" text :icon="Document" @click="input = SAMPLE_JSON">{{ t('pages.jsonYaml.sample') }}</el-button>
              <el-button size="small" text :icon="DocumentCopy" @click="pasteInput">{{ t('pages.jsonYaml.paste') }}</el-button>
              <el-button size="small" text :disabled="!fileBridgeAvailable" :icon="FolderOpened" @click="openFile">
                {{ t('pages.jsonYaml.openFile') }}
              </el-button>
            </span>
          </div>
        </template>
        <CodeEditor
          v-model="input"
          class="editor"
          :language="inputLanguage"
          :placeholder="t('pages.jsonYaml.inputPlaceholder')"
        />
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ outputTitle }}</span>
            <span class="pane-actions">
              <el-tag v-if="hasOutput" size="small" effect="plain">{{ t('pages.jsonYaml.charCount', { count: output.length }) }}</el-tag>
              <el-button size="small" text :disabled="!hasOutput" :icon="CopyDocument" @click="copyOutput">{{ t('pages.jsonYaml.copy') }}</el-button>
            </span>
          </div>
        </template>
        <CodeEditor
          class="editor"
          :model-value="output"
          :language="outputLanguage"
          :placeholder="t('pages.jsonYaml.outputPlaceholder')"
          readonly
        />
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.json-yaml {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.options {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 12px 16px;
  }
}

.option-row {
  display: flex;
  align-items: center;
  gap: 12px;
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
  /* 英文态按钮更长（Result → input），允许换行 */
  flex-wrap: wrap;
}

.error {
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
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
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
  flex-wrap: wrap;
  justify-content: flex-end;
  /* 英文态按钮更长（Open file），允许换行 */
  min-width: 0;
}

.editor {
  flex: 1;
  min-height: 0;
}
</style>
