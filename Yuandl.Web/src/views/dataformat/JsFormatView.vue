<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import type { DropLoadOptions } from '@/directives/dropLoad'
import { computed, reactive, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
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
import { CopyDocument, Delete, Document, DocumentCopy, FolderOpened, MagicStick, Top } from '@element-plus/icons-vue'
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

const { t } = useI18n()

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

/**
 * 原生文件对话框的 filter。
 *
 * 🔴 宿主要求「描述|通配符」交替的格式，而 `|` 又是 vue-i18n 的复数分隔符 ——
 *    所以词条里**不存 `|`**，这里用 `join('|')` 拼回去。
 */
const pickFilter = computed(() =>
  [
    t('pages.jsFormat.pickFilterCode'), t('pages.jsFormat.pickFilterCodePattern'),
    t('pages.jsFormat.pickFilterAll'), t('pages.jsFormat.pickFilterAllPattern'),
  ].join('|'),
)

/** 转换为消息。 */
function toMessage(cause: unknown): string {
  return formatHostError(cause)
}

/** 描述错误。 */
function describeError(info: JsFormatErrorInfo): string {
  if (info.line === undefined) {
    return info.message
  }
  if (info.column === undefined) {
    return t('pages.jsFormat.errorAtLine', { line: info.line, message: info.message })
  }
  return t('pages.jsFormat.errorAtLineColumn', {
    line: info.line,
    column: info.column,
    message: info.message,
  })
}

/** 运行目标。 */
async function run(): Promise<void> {
  if (!hasInput.value) {
    ElMessage.warning(t('pages.jsFormat.emptyInput'))
    return
  }

  formatting.value = true
  errorInfo.value = null
  const startedAt = performance.now()
  try {
    output.value = await formatJs(input.value, options)
    costMs.value = Math.round(performance.now() - startedAt)
    ElMessage.success(t('pages.jsFormat.formatDone', { ms: costMs.value }))
  } catch (cause: unknown) {
    // 语法错误：保留上一次结果会让用户误判，直接清空并展示错误代码帧
    output.value = ''
    const info = (cause as JsFormatError).info
    errorInfo.value = info ?? { message: toMessage(cause) }
    ElMessage.error(t('pages.jsFormat.formatFailed', { msg: describeError(errorInfo.value) }))
  } finally {
    formatting.value = false
  }
}

/** 复制输出。 */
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
    ElMessage.success(t('pages.jsFormat.copied'))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.jsFormat.copyFailed', { msg: toMessage(cause) }))
  }
}

/** 粘贴输入。 */
async function pasteInput(): Promise<void> {
  try {
    input.value = nativeBridgeAvailable.value
      ? (await hostApi.native.readClipboardText()).text
      : await navigator.clipboard.readText()
    errorInfo.value = null
  } catch (cause: unknown) {
    ElMessage.error(t('pages.jsFormat.pasteFailed', { msg: toMessage(cause) }))
  }
}

/** 应用 Parser 按照文件名称。 */
function applyParserByFileName(fileName: string): void {
  const detected = detectParser(fileName)
  if (detected) {
    options.parser = detected
  }
}

/** 打开文件。 */
async function openFile(): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning(t('pages.jsFormat.notInHost'))
    return
  }

  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.jsFormat.pickTitle'),
      filter: pickFilter.value,
    })
    if (picked.canceled || picked.paths.length === 0) {
      return
    }
    const file = await hostApi.file.readText(picked.paths[0])
    input.value = file.text
    output.value = ''
    errorInfo.value = null
    applyParserByFileName(file.path)
    ElMessage.success(t('pages.jsFormat.readOk', { path: file.path }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.jsFormat.readFailed', { msg: toMessage(cause) }))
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
  errorInfo.value = null
  costMs.value = 0
}

/** 使用示例。 */
function useSample(): void {
  input.value = SAMPLE_JS
  output.value = ''
  errorInfo.value = null
  options.parser = 'babel'
}

/** 响应 Parser 改变事件。 */
function onParserChange(value: JsParser): void {
  options.parser = value
}

// 拖入文件载入（v-drop-load，全局指令）：见 directives/dropLoad.ts
const dropLoad: DropLoadOptions = {
  exts: ['.js', '.mjs', '.cjs', '.jsx', '.ts', '.tsx', '.json', '.txt'],
  /**
   * 🔴 用 **getter** 而不是静态字符串：指令在语言切换时会重新读
   *    `binding.value.hint`（见 directives/dropLoad.ts 的 applyHint / overlayHint），
   *    getter 才会拿到**当前**语言的文案；写成静态字符串就永远停在中英文切换前的那一版。
   */
  get hint() {
    return t('pages.jsFormat.dropHint')
  },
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
        <span class="option-label">{{ t('pages.jsFormat.language') }}</span>
        <el-select
          :model-value="options.parser"
          class="parser-select"
          popper-class="js-format-parser-popper"
          @change="onParserChange"
        >
          <el-option
            v-for="parser in JS_PARSERS"
            :key="parser.value"
            :label="parser.label"
            :value="parser.value"
          >
            <span class="option-name">{{ parser.label }}</span>
            <span class="option-hint">{{ t(parser.hintKey) }}</span>
          </el-option>
        </el-select>

        <el-divider direction="vertical" />

        <span class="option-label">{{ t('pages.jsFormat.indent') }}</span>
        <el-select v-model="options.indent" class="indent-select">
          <el-option :value="2" :label="t('pages.jsFormat.indent2')" />
          <el-option :value="4" :label="t('pages.jsFormat.indent4')" />
        </el-select>
        <el-checkbox v-model="options.useTabs">{{ t('pages.jsFormat.useTabs') }}</el-checkbox>

        <el-divider direction="vertical" />

        <span class="option-label">{{ t('pages.jsFormat.quotes') }}</span>
        <el-select v-model="options.singleQuote" class="quote-select">
          <el-option :value="true" :label="t('pages.jsFormat.singleQuote')" />
          <el-option :value="false" :label="t('pages.jsFormat.doubleQuote')" />
        </el-select>
        <el-checkbox v-model="options.semi">{{ t('pages.jsFormat.semi') }}</el-checkbox>

        <el-divider direction="vertical" />

        <span class="option-label">{{ t('pages.jsFormat.printWidth') }}</span>
        <el-select v-model="options.printWidth" class="width-select">
          <el-option :value="80" label="80" />
          <el-option :value="100" label="100" />
          <el-option :value="120" label="120" />
        </el-select>
        <span class="option-label">{{ t('pages.jsFormat.trailingComma') }}</span>
        <el-select v-model="options.trailingComma" class="comma-select">
          <el-option value="none" :label="t('pages.jsFormat.trailingCommaNone')" />
          <el-option value="es5" label="ES5" />
          <el-option value="all" :label="t('pages.jsFormat.trailingCommaAll')" />
        </el-select>

        <!--
          页面级动作条统一用默认尺寸：与其它页头部按钮一致。
          🔴 「格式化」放进 `.option-actions` 而不是单独当兄弟节点 ——
             英文的文案更长，选项行放不下时 flex 会换行；
             单独放的话主按钮会被甩到下一行的**最左边**，和右对齐的动作组脱节。
        -->
        <div class="option-actions">
          <el-button type="primary" :disabled="!hasInput" :loading="formatting" :icon="MagicStick" @click="run">
            {{ t('pages.jsFormat.format') }}
          </el-button>
          <el-button text :disabled="!hasOutput" :icon="CopyDocument" @click="copyOutput">{{ t('pages.jsFormat.copy') }}</el-button>
          <el-button text :disabled="!hasOutput" :icon="Top" @click="useOutputAsInput">
            {{ t('pages.jsFormat.resultToInput') }}
          </el-button>
          <el-button text :disabled="!input && !output" :icon="Delete" @click="clearAll">
            {{ t('pages.jsFormat.clear') }}
          </el-button>
        </div>
      </div>
    </el-card>

    <div class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.jsFormat.inputPane') }}</span>
            <span class="pane-actions">
              <el-tag v-if="hasInput" size="small" effect="plain">
                {{ t('pages.jsFormat.charCount', { count: input.length }) }}
              </el-tag>
              <el-button size="small" text :icon="Document" @click="useSample">{{ t('pages.jsFormat.sample') }}</el-button>
              <el-button size="small" text :icon="DocumentCopy" @click="pasteInput">{{ t('pages.jsFormat.paste') }}</el-button>
              <el-button size="small" text :disabled="!fileBridgeAvailable" :icon="FolderOpened" @click="openFile">
                {{ t('pages.jsFormat.openFile') }}
              </el-button>
            </span>
          </div>
        </template>
        <CodeEditor
          v-model="input"
          class="editor"
          :language="editorLanguage"
          :placeholder="t('pages.jsFormat.editorPlaceholder')"
        />
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.jsFormat.resultPane') }}</span>
            <span class="pane-actions">
              <el-tag v-if="hasOutput" size="small" effect="plain">
                {{ t('pages.jsFormat.resultCharCount', { count: output.length, ms: costMs }) }}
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
          :placeholder="t('pages.jsFormat.resultPlaceholder')"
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
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  white-space: nowrap;
  /* 英文标签更长（"Trailing comma"）—— 不允许被压扁，宁可整块换行 */
  flex-shrink: 0;
}

/* 各选项下拉按内容给最小宽度，避免行内挤成一团 */
.parser-select {
  width: 150px;
}

.indent-select {
  width: 100px;
}

/* 英文 "Single quotes" 比中文「单引号」长 —— 100px 会被截成 "Single ..."，加宽 */
.quote-select {
  width: 132px;
}

.width-select {
  width: 84px;
}

.comma-select {
  width: 92px;
}

/* 解析器下拉的选项内容：语言名一行、说明一行（英文说明更长，单行会被省略号截断） */
.option-name {
  display: block;
  font-weight: 600;
  line-height: 1.4;
}

.option-hint {
  display: block;
  margin-top: 2px;
  font-size: var(--yd-font-xs);
  line-height: 1.4;
  color: var(--el-text-color-placeholder);
}

.option-actions {
  display: flex;
  align-items: center;
  gap: 4px;
  margin-left: auto;

  /* 主操作（格式化）与次操作之间留一道缝 */
  .el-button--primary {
    margin-right: 12px;
  }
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
  /* 英文标题更长 —— 允许折行，别把动作条挤出去 */
  min-width: 0;
  word-break: break-word;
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
  font-size: var(--yd-font-xs);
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

<!--
  解析器下拉的样式必须是**全局**的 ——
  Element Plus 的下拉面板被 teleport 到 body，scoped 的属性选择器够不着它。
  默认 `.el-select-dropdown__item` 是 `height:34px; white-space:nowrap; overflow:hidden`，
  两行内容（语言名 + 说明）会被裁掉；英文说明更长，必须让它能换行 + 自动高度。
-->
<style lang="scss">
.js-format-parser-popper .el-select-dropdown__item {
  height: auto;
  padding: 6px 20px;
  line-height: 1.4;
  white-space: normal;
}
</style>
