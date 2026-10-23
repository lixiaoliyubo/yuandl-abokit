<script setup lang="ts">

import type { DropLoadOptions } from '@/directives/dropLoad'
import { computed, reactive, ref } from 'vue'
import { ElMessage } from 'element-plus'
import CodeEditor from '@/components/CodeEditor.vue'
import { hostApi, isDomainAvailable } from '@/api/host'
import type { CodeLanguage } from '@/utils/codeLanguages'
import {
  DEFAULT_JS_FORMAT_OPTIONS,
  JS_PARSERS,
  detectParser,
  formatJs,
  type JsFormatError,
  type JsFormatErrorInfo,
  type JsFormatOptions,
  type JsParser,
} from '@/utils/jsFormat'
defineOptions({ name: "dataformat-js" });

/**
 * JS / TS / JSON 格式化
 * ----------------------------------------------------------------------------
 * 一个输入框、一份配置、一次格式化：
 *   · **格式化** —— Prettier（standalone）按 AST 重排，语义安全；
 *   · **语法校验** —— 语法错误直接把行列号 + 代码帧摆在结果面板，不输出坏代码；
 *   · **语言** —— JS / TS / JSON 三选一，拖入或打开文件时按扩展名自动切换。
 *
 * ⚠️ 输出框在按下「格式化」前保持为空，不做"输入即镜像到输出"（大文件会卡）。
 */

const PLACEHOLDER = '粘贴 JS / TS / JSON，选择选项后点击「格式化」（也可直接把文件拖进页面）'

const input = ref('')
const output = ref('')
const errorInfo = ref<JsFormatErrorInfo | null>(null)
const formatting = ref(false)
/** 上次格式化耗时（毫秒），给结果面板做提示用 */
const costMs = ref(0)

/** 格式化选项（对象整体交给 formatJs，字段可原地改）。 */
const options = reactive<JsFormatOptions>({ ...DEFAULT_JS_FORMAT_OPTIONS })

const fileBridgeAvailable = computed(() => isDomainAvailable('file'))
const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const hasInput = computed(() => input.value.trim().length > 0)
const hasOutput = computed(() => output.value.length > 0)

/** 示例：刻意保留紧凑写法，便于一眼看出格式化效果。 */
const SAMPLE_JS = `// 购物车小计
const cart=[{name:'键盘',price:399,qty:2},{name:'鼠标',price:129,qty:1}];
function subtotal(items,taxRate=0.06){let sum=0;for(const it of items){sum+=it.price*it.qty}
return {sum,tax:Number((sum*taxRate).toFixed(2))}}
const {sum,tax}=subtotal(cart);console.log(\`小计 \${sum}，税额 \${tax}，合计 \${sum+tax}\`)`

/** 解析器 → 编辑器语法（两个下拉共用一个语言状态） */
const EDITOR_LANGUAGE: Record<JsParser, CodeLanguage> = {
  babel: 'javascript',
  'babel-ts': 'typescript',
  json: 'json',
}

const editorLanguage = computed(() => EDITOR_LANGUAGE[options.parser])

function toMessage(cause: unknown): string {
  return cause instanceof Error ? cause.message : String(cause)
}

/** 语法错误提示：有行列就带上，方便直接定位。 */
function describeError(info: JsFormatErrorInfo): string {
  if (info.line === undefined) {
    return info.message
  }
  return `第 ${info.line} 行${info.column === undefined ? '' : ` 第 ${info.column} 列`}：${info.message}`
}

async function run(): Promise<void> {
  if (!hasInput.value) {
    ElMessage.warning('请输入要格式化的代码')
    return
  }

  formatting.value = true
  errorInfo.value = null
  const startedAt = performance.now()
  try {
    output.value = await formatJs(input.value, options)
    costMs.value = Math.round(performance.now() - startedAt)
    ElMessage.success(`格式化完成（${costMs.value} ms）`)
  } catch (cause: unknown) {
    // 语法错误：保留上一次结果会让用户误判，直接清空并展示错误代码帧
    output.value = ''
    const info = (cause as JsFormatError).info
    errorInfo.value = info ?? { message: toMessage(cause) }
    ElMessage.error(`格式化失败：${describeError(errorInfo.value)}`)
  } finally {
    formatting.value = false
  }
}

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
    errorInfo.value = null
  } catch (cause: unknown) {
    ElMessage.error(`粘贴失败：${toMessage(cause)}`)
  }
}

/** 按文件扩展名切换解析器（拖入 / 打开文件共用；判断不出就保留用户选择）。 */
function applyParserByFileName(fileName: string): void {
  const detected = detectParser(fileName)
  if (detected) {
    options.parser = detected
  }
}

async function openFile(): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning('当前不在宿主中，无法调用原生文件对话框')
    return
  }

  try {
    const picked = await hostApi.file.pickOpen({
      title: '选择代码文件',
      filter:
        '代码文件 (*.js;*.mjs;*.cjs;*.jsx;*.ts;*.tsx;*.json)|*.js;*.mjs;*.cjs;*.jsx;*.ts;*.tsx;*.json|所有文件 (*.*)|*.*',
    })
    if (picked.canceled || picked.paths.length === 0) {
      return
    }
    const file = await hostApi.file.readText(picked.paths[0])
    input.value = file.text
    output.value = ''
    errorInfo.value = null
    applyParserByFileName(file.path)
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
  errorInfo.value = null
  costMs.value = 0
}

/** 载入示例（示例是 JS，顺手把解析器拨回 JS）。 */
function useSample(): void {
  input.value = SAMPLE_JS
  output.value = ''
  errorInfo.value = null
  options.parser = 'babel'
}

function onParserChange(value: JsParser): void {
  options.parser = value
}

// 拖入文件载入（v-drop-load，全局指令）：见 directives/dropLoad.ts
const dropLoad: DropLoadOptions = {
  exts: ['.js', '.mjs', '.cjs', '.jsx', '.ts', '.tsx', '.json', '.txt'],
  hint: '松开载入代码文件',
  onLoad: (content, fileName) => {
    input.value = content
    output.value = ''
    errorInfo.value = null
    applyParserByFileName(fileName)
  },
}
</script>

<template>
  <div class="js-format" v-drop-load="dropLoad">
    <el-card shadow="never" class="options">
      <div class="option-row">
        <span class="option-label">语言</span>
        <el-select
          :model-value="options.parser"
          class="parser-select"
          @change="onParserChange"
        >
          <el-option
            v-for="parser in JS_PARSERS"
            :key="parser.value"
            :label="parser.label"
            :value="parser.value"
          >
            <span>{{ parser.label }}</span>
            <span class="option-hint">{{ parser.hint }}</span>
          </el-option>
        </el-select>

        <el-divider direction="vertical" />

        <span class="option-label">缩进</span>
        <el-select v-model="options.indent" class="indent-select">
          <el-option :value="2" label="2 空格" />
          <el-option :value="4" label="4 空格" />
        </el-select>
        <el-checkbox v-model="options.useTabs">用 Tab</el-checkbox>

        <el-divider direction="vertical" />

        <span class="option-label">引号</span>
        <el-select v-model="options.singleQuote" class="quote-select">
          <el-option :value="true" label="单引号" />
          <el-option :value="false" label="双引号" />
        </el-select>
        <el-checkbox v-model="options.semi">结尾分号</el-checkbox>

        <el-divider direction="vertical" />

        <span class="option-label">行宽</span>
        <el-select v-model="options.printWidth" class="width-select">
          <el-option :value="80" label="80" />
          <el-option :value="100" label="100" />
          <el-option :value="120" label="120" />
        </el-select>
        <span class="option-label">尾逗号</span>
        <el-select v-model="options.trailingComma" class="comma-select">
          <el-option value="none" label="不加" />
          <el-option value="es5" label="ES5" />
          <el-option value="all" label="全部" />
        </el-select>

        <!-- 页面级动作条统一用默认尺寸：与其它页头部按钮一致 -->
        <el-button type="primary" :disabled="!hasInput" :loading="formatting" @click="run">
          格式化
        </el-button>

        <div class="option-actions">
          <el-button text :disabled="!hasOutput" @click="copyOutput">复制</el-button>
          <el-button text :disabled="!hasOutput" @click="useOutputAsInput">结果 → 输入</el-button>
          <el-button text :disabled="!input && !output" @click="clearAll">清空</el-button>
        </div>
      </div>
    </el-card>

    <div class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">输入代码</span>
            <span class="pane-actions">
              <el-tag v-if="hasInput" size="small" effect="plain">{{ input.length }} 字符</el-tag>
              <el-button size="small" text @click="useSample">示例</el-button>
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
          :language="editorLanguage"
          :placeholder="PLACEHOLDER"
        />
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">格式化结果</span>
            <span class="pane-actions">
              <el-tag v-if="hasOutput" size="small" effect="plain">
                {{ output.length }} 字符 · {{ costMs }} ms
              </el-tag>
            </span>
          </div>
        </template>

        <!-- 语法错误：行列 + 代码帧就地展示，比一次性 toast 更有用 -->
        <el-alert
          v-if="errorInfo"
          class="error-box"
          type="error"
          :closable="false"
          show-icon
          :title="describeError(errorInfo)"
        >
          <pre v-if="errorInfo.codeFrame" class="error-frame">{{ errorInfo.codeFrame }}</pre>
        </el-alert>

        <CodeEditor
          class="editor"
          :model-value="output"
          :language="editorLanguage"
          readonly
          placeholder="格式化结果显示在这里"
        />
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.js-format {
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
  gap: 10px;
  flex-wrap: wrap;
}

.option-label {
  font-size: 13px;
  color: var(--el-text-color-secondary);
  white-space: nowrap;
}

/* 各选项下拉按内容给最小宽度，避免行内挤成一团 */
.parser-select {
  width: 150px;
}

.indent-select {
  width: 100px;
}

.quote-select {
  width: 100px;
}

.width-select {
  width: 84px;
}

.comma-select {
  width: 92px;
}

.option-hint {
  margin-left: 8px;
  font-size: 12px;
  color: var(--el-text-color-placeholder);
}

.option-actions {
  display: flex;
  gap: 4px;
  margin-left: auto;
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
    gap: 8px;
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

.error-box {
  flex-shrink: 0;

  :deep(.el-alert__content) {
    min-width: 0;
  }
}

.error-frame {
  margin: 6px 0 0;
  max-height: 140px;
  overflow: auto;
  font-family: var(--el-font-family-mono, monospace);
  font-size: 12px;
  line-height: 1.5;
  white-space: pre;
  color: var(--el-text-color-regular);
}

/* 编辑器本体尺寸交给 CodeEditor（内部 .code-editor 已是 flex:1），这里只管占位 */
.editor {
  flex: 1;
  min-height: 0;
}
</style>
