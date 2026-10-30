<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import type { DropLoadOptions } from '@/directives/dropLoad'
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import CodeEditor from '@/components/CodeEditor.vue'
import { hostApi, isDomainAvailable } from '@/api/host'
import {
  SQL_DIALECTS,
  SQL_INDENT_OPTIONS,
  SQL_SAMPLE,
  SqlParseError,
  formatSql,
  type SqlDialectInfo,
  type SqlIndentMode,
} from '@/utils/sqlFormat'
import { CopyDocument, Delete, Document, DocumentCopy, FolderOpened, MagicStick, Top } from '@element-plus/icons-vue'
defineOptions({ name: "dataformat-sql" });

/**
 * SQL 格式化
 * ----------------------------------------------------------------------------
 *
 * 选项：**10 种方言** + **3 种缩进**；关键字固定大写、语句间空 2 行（写死，不暴露成开关）。
 *
 * ⚠️ 这里是**按钮触发**而非输入即格式化。
 *    因为上游 `sql-formatter` 会严格校验方言语法，边打字边排版会不停闪错误。
 *    详见 `utils/sqlFormat.ts` 的头注释。
 *
 * 🔴 本页所有面向用户的文案都走 vue-i18n，词条在 `locales/pages/sqlFormat.ts`
 *    的 `sqlFormat` 命名空间下。
 */

const { t } = useI18n()

const dialect = ref('sql')
const indent = ref<SqlIndentMode>('two')

const input = ref('')
const output = ref('')
const error = ref('')

const fileBridgeAvailable = computed(() => isDomainAvailable('file'))
const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const hasInput = computed(() => input.value.trim().length > 0)
const hasOutput = computed(() => output.value.length > 0)

/** 方言显示名：自造名（「标准 SQL」）走词条，产品名（MySQL …）不翻译 */
function dialectLabel(item: SqlDialectInfo): string {
  return item.labelKey ? t(item.labelKey) : item.label
}

const currentDialectLabel = computed(
  () => {
    const found = SQL_DIALECTS.find((item) => item.id === dialect.value)
    return found ? dialectLabel(found) : dialect.value
  },
)

/** 转换为消息。 */
function toMessage(cause: unknown): string {
  // 🔴 解析失败的前缀由本页按当前语言加（util 里只留上游原文，语言中立）
  if (cause instanceof SqlParseError) {
    return t('pages.sqlFormat.parseError', { msg: cause.detail })
  }
  return formatHostError(cause)
}

/** 运行格式化。 */
function runFormat(): void {
  if (!hasInput.value) {
    ElMessage.warning(t('pages.sqlFormat.emptyInput'))
    return
  }

  try {
    output.value = formatSql(input.value, dialect.value, indent.value)
    error.value = ''
    ElMessage.success(t('pages.sqlFormat.formatDone'))
  } catch (cause: unknown) {
    output.value = ''
    error.value = toMessage(cause)
    ElMessage.error(t('pages.sqlFormat.formatFailed'))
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
    ElMessage.success(t('pages.sqlFormat.copied'))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.sqlFormat.copyFailed', { msg: toMessage(cause) }))
  }
}

/** 粘贴输入。 */
async function pasteInput(): Promise<void> {
  try {
    input.value = nativeBridgeAvailable.value
      ? (await hostApi.native.readClipboardText()).text
      : await navigator.clipboard.readText()
  } catch (cause: unknown) {
    ElMessage.error(t('pages.sqlFormat.pasteFailed', { msg: toMessage(cause) }))
  }
}

/** 打开文件。 */
async function openFile(): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning(t('pages.sqlFormat.notInHost'))
    return
  }

  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.sqlFormat.pickTitle'),
      // 🔴 filter 串里的 `|` 必须在这里拼 —— 词条值里直接写 `|` 会被
      //    vue-i18n 当成复数分隔符，整条消息被截断成第一段。
      filter: [
        t('pages.sqlFormat.filterAll'), '*.*',
        t('pages.sqlFormat.filterSql'), '*.sql',
        t('pages.sqlFormat.filterText'), '*.txt',
        t('pages.sqlFormat.filterJson'), '*.json',
      ].join('|'),
    })
    if (picked.canceled || picked.paths.length === 0) {
      return
    }
    const file = await hostApi.file.readText(picked.paths[0])
    input.value = file.text
    ElMessage.success(t('pages.sqlFormat.readOk', { path: file.path }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.sqlFormat.readFailed', { msg: toMessage(cause) }))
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
  error.value = ''
}

// 拖入文件载入（v-drop-load，全局指令）：见 directives/dropLoad.ts
const dropLoad: DropLoadOptions = { exts: ['.sql', '.txt'], onLoad: (content) => { input.value = content } }
</script>

<template>
  <div class="sql-format" v-drop-load="dropLoad">
    <el-card shadow="never" class="options">
      <div class="option-row">
        <span class="option-label">{{ t('pages.sqlFormat.dialectLabel') }}</span>
        <el-select v-model="dialect" class="w-180" :placeholder="t('pages.sqlFormat.selectPlaceholder')">
          <el-option
            v-for="item in SQL_DIALECTS"
            :key="item.id"
            :label="dialectLabel(item)"
            :value="item.id"
          />
        </el-select>

        <span class="option-label">{{ t('pages.sqlFormat.indentLabel') }}</span>
        <el-radio-group v-model="indent">
          <el-radio-button v-for="item in SQL_INDENT_OPTIONS" :key="item.value" :value="item.value">
            {{ t(item.labelKey) }}
          </el-radio-button>
        </el-radio-group>

        <div class="option-actions">
          <!-- 页面级动作条统一用默认尺寸：与其它页头部按钮一致 -->
          <el-button type="primary" :disabled="!hasInput" :icon="MagicStick" @click="runFormat">{{ t('pages.sqlFormat.format') }}</el-button>
          <el-button text :disabled="!hasOutput" :icon="Top" @click="useOutputAsInput">{{ t('pages.sqlFormat.resultToInput') }}</el-button>
          <el-button text :disabled="!input && !output" :icon="Delete" @click="clearAll">{{ t('pages.sqlFormat.clear') }}</el-button>
        </div>
      </div>
    </el-card>

    <el-alert
      v-if="error"
      class="error"
      type="error"
      :closable="false"
      show-icon
      :title="t('pages.sqlFormat.parseFailed', { dialect: currentDialectLabel })"
      :description="error"
    />

    <div class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.sqlFormat.inputPane') }}</span>
            <span class="pane-actions">
              <el-tag v-if="hasInput" size="small" effect="plain">{{ t('pages.sqlFormat.charCount', { count: input.length }) }}</el-tag>
              <el-button size="small" text :icon="Document" @click="input = SQL_SAMPLE">{{ t('pages.sqlFormat.sample') }}</el-button>
              <el-button size="small" text :icon="DocumentCopy" @click="pasteInput">{{ t('pages.sqlFormat.paste') }}</el-button>
              <el-button size="small" text :disabled="!fileBridgeAvailable" :icon="FolderOpened" @click="openFile">
                {{ t('pages.sqlFormat.openFile') }}
              </el-button>
            </span>
          </div>
        </template>
        <CodeEditor
          v-model="input"
          class="editor"
          language="sql"
          :placeholder="t('pages.sqlFormat.inputPlaceholder')"
        />
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.sqlFormat.outputPane') }}</span>
            <span class="pane-actions">
              <el-tag v-if="hasOutput" size="small" effect="plain">{{ t('pages.sqlFormat.charCount', { count: output.length }) }}</el-tag>
              <el-button size="small" text :disabled="!hasOutput" :icon="CopyDocument" @click="copyOutput">{{ t('pages.sqlFormat.copy') }}</el-button>
            </span>
          </div>
        </template>
        <CodeEditor
          class="editor"
          :model-value="output"
          language="sql"
          readonly
          :placeholder="t('pages.sqlFormat.outputPlaceholder')"
        />
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.sql-format {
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
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.option-actions {
  display: flex;
  align-items: center;
  gap: 8px;
  margin-left: auto;
}

.w-180 {
  width: 180px;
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

/* 编辑器本体尺寸交给 CodeEditor（内部 .code-editor 已是 flex:1），这里只管占位 */
.editor {
  flex: 1;
  min-height: 0;
}
</style>
