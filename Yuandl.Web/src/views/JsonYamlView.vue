<script setup lang="ts">

import type { DropLoadOptions } from '@/directives/dropLoad'
import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import CodeEditor from '@/components/CodeEditor.vue'
import type { CodeLanguage } from '@/utils/codeLanguages'
import {
  INDENT_OPTIONS,
  isValidJson,
  isValidYaml,
  jsonToYaml,
  yamlToJson,
  type ConvertDirection,
  type IndentSize,
} from '@/utils/jsonYaml'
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
 */

const direction = ref<ConvertDirection>('json-to-yaml')
const indent = ref<IndentSize>(2)

const input = ref('')
const output = ref('')
const error = ref('')

const fileBridgeAvailable = computed(() => isDomainAvailable('file'))
const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const hasInput = computed(() => input.value.trim().length > 0)
const hasOutput = computed(() => output.value.length > 0)

const inputLanguage = computed<CodeLanguage>(() => (direction.value === 'json-to-yaml' ? 'json' : 'yaml'))
const outputLanguage = computed<CodeLanguage>(() => (direction.value === 'json-to-yaml' ? 'yaml' : 'json'))
const inputTitle = computed(() => (inputLanguage.value === 'json' ? '输入 JSON' : '输入 YAML'))
const outputTitle = computed(() => (outputLanguage.value === 'json' ? '输出 JSON' : '输出 YAML'))

const SAMPLE_JSON = `{
  "id": 1,
  "name": "张三",
  "age": 25,
  "isActive": true,
  "address": { "city": "北京", "zipCode": "100000" },
  "hobbies": ["读书", "游泳"]
}`

function toMessage(cause: unknown): string {
  return cause instanceof Error ? cause.message : String(cause)
}

function runConvert(): void {
  if (!hasInput.value) {
    output.value = ''
    error.value = ''
    return
  }

  try {
    const result =
      direction.value === 'json-to-yaml'
        ? jsonToYaml(input.value, indent.value)
        : yamlToJson(input.value, indent.value)

    output.value = result
    // 转换函数返回空串表示"没有可输出的内容"（空文档、只有注释、裸 null 等）
    error.value = result === '' ? `没有可转换的内容（输入不是有效的 ${inputLanguage.value.toUpperCase()}）` : ''
  } catch (cause: unknown) {
    output.value = ''
    error.value = toMessage(cause)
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
    ElMessage.success('已复制')
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${toMessage(cause)}`)
  }
}

async function pasteInput(): Promise<void> {
  try {
    input.value = nativeBridgeAvailable.value
      ? (await hostApi.native.readClipboardText()).text
      : await navigator.clipboard.readText()
  } catch (cause: unknown) {
    ElMessage.error(`粘贴失败：${toMessage(cause)}`)
  }
}

async function openFile(): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning('当前不在宿主中，无法调用原生文件对话框')
    return
  }

  try {
    const picked = await hostApi.file.pickOpen({
      title: '选择文件',
      filter:
        '所有文件 (*.*)|*.*|JSON 文件 (*.json)|*.json|YAML 文件 (*.yaml;*.yml)|*.yaml;*.yml|文本文件 (*.txt)|*.txt',
    })
    if (picked.canceled || picked.paths.length === 0) {
      return
    }

    const file = await hostApi.file.readText(picked.paths[0])
    input.value = file.text
    ElMessage.success(`已读取 ${file.path}`)
  } catch (cause: unknown) {
    ElMessage.error(`读取失败：${toMessage(cause)}`)
  }
}

function useOutputAsInput(): void {
  if (hasOutput.value) {
    input.value = output.value
  }
}

function clearAll(): void {
  input.value = ''
  output.value = ''
  error.value = ''
}

// 拖入文件载入（v-drop-load，全局指令）：见 directives/dropLoad.ts
const dropLoad: DropLoadOptions = { exts: ['.json', '.yaml', '.yml', '.txt'], onLoad: (content) => { input.value = content } }
</script>

<template>
  <div class="json-yaml" v-drop-load="dropLoad">
    <el-card shadow="never" class="options">
      <div class="option-row">
        <span class="option-label">转换</span>
        <el-radio-group v-model="directionModel">
          <el-radio-button value="json-to-yaml">JSON → YAML</el-radio-button>
          <el-radio-button value="yaml-to-json">YAML → JSON</el-radio-button>
        </el-radio-group>

        <span class="option-label">缩进</span>
        <el-radio-group v-model="indent">
          <el-radio-button v-for="item in INDENT_OPTIONS" :key="item.value" :value="item.value">
            {{ item.label }}
          </el-radio-button>
        </el-radio-group>

        <div class="option-actions">
          <!-- 页面级动作条统一用默认尺寸：与其它页头部按钮一致 -->
          <el-button :disabled="!hasOutput" @click="useOutputAsInput">结果 → 输入</el-button>
          <el-button :disabled="!input && !output" @click="clearAll">清空</el-button>
        </div>
      </div>
    </el-card>

    <el-alert
      v-if="error"
      class="error"
      type="error"
      :closable="false"
      show-icon
      title="转换失败"
      :description="error"
    />

    <div class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ inputTitle }}</span>
            <span class="pane-actions">
              <el-tag v-if="hasInput" size="small" effect="plain">{{ input.length }} 字符</el-tag>
              <el-button size="small" text @click="input = SAMPLE_JSON">示例</el-button>
              <el-button size="small" text @click="pasteInput">粘贴</el-button>
              <el-button size="small" text :disabled="!fileBridgeAvailable" @click="openFile">
                打开文件
              </el-button>
            </span>
          </div>
        </template>
        <CodeEditor
          v-model="input"
          class="editor"
          :language="inputLanguage"
          placeholder="输入内容，自动转换"
        />
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ outputTitle }}</span>
            <span class="pane-actions">
              <el-tag v-if="hasOutput" size="small" effect="plain">{{ output.length }} 字符</el-tag>
              <el-button size="small" text :disabled="!hasOutput" @click="copyOutput">复制</el-button>
            </span>
          </div>
        </template>
        <CodeEditor
          class="editor"
          :model-value="output"
          :language="outputLanguage"
          placeholder="转换结果显示在这里"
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
  font-size: 13px;
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.option-actions {
  display: flex;
  gap: 8px;
  margin-left: auto;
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
}

.editor {
  flex: 1;
  min-height: 0;
}
</style>
