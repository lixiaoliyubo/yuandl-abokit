<script setup lang="ts">
import type { DropLoadOptions } from '@/directives/dropLoad'
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import {
  SQL_DIALECTS,
  SQL_INDENT_OPTIONS,
  SQL_SAMPLE,
  formatSql,
  type SqlIndentMode,
} from '@/utils/sqlFormat'

/**
 * SQL 格式化
 * ----------------------------------------------------------------------------
 *
 * 选项：**10 种方言** + **3 种缩进**；关键字固定大写、语句间空 2 行（写死，不暴露成开关）。
 *
 * ⚠️ 这里是**按钮触发**而非输入即格式化。
 *    因为上游 `sql-formatter` 会严格校验方言语法，边打字边排版会不停闪错误。
 *    详见 `utils/sqlFormat.ts` 的头注释。
 */

const dialect = ref('sql')
const indent = ref<SqlIndentMode>('two')

const input = ref('')
const output = ref('')
const error = ref('')

const fileBridgeAvailable = computed(() => isDomainAvailable('file'))
const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const hasInput = computed(() => input.value.trim().length > 0)
const hasOutput = computed(() => output.value.length > 0)

const currentDialectLabel = computed(
  () => SQL_DIALECTS.find((item) => item.id === dialect.value)?.label ?? dialect.value,
)

function toMessage(cause: unknown): string {
  return cause instanceof Error ? cause.message : String(cause)
}

function runFormat(): void {
  if (!hasInput.value) {
    ElMessage.warning('请输入 SQL 内容')
    return
  }

  try {
    output.value = formatSql(input.value, dialect.value, indent.value)
    error.value = ''
    ElMessage.success('格式化完成')
  } catch (cause: unknown) {
    output.value = ''
    error.value = toMessage(cause)
    ElMessage.error('格式化失败')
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
      title: '选择 SQL 文件',
      filter:
        '所有文件 (*.*)|*.*|SQL 文件 (*.sql)|*.sql|文本文件 (*.txt)|*.txt|JSON 文件 (*.json)|*.json',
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
const dropLoad: DropLoadOptions = { exts: ['.sql', '.txt'], onLoad: (content) => { input.value = content } }
</script>

<template>
  <div class="sql-format" v-drop-load="dropLoad">
    <el-card shadow="never" class="options">
      <div class="option-row">
        <span class="option-label">SQL 方言</span>
        <el-select v-model="dialect" class="w-180" placeholder="请选择">
          <el-option
            v-for="item in SQL_DIALECTS"
            :key="item.id"
            :label="item.label"
            :value="item.id"
          />
        </el-select>

        <span class="option-label">缩进</span>
        <el-radio-group v-model="indent">
          <el-radio-button v-for="item in SQL_INDENT_OPTIONS" :key="item.value" :value="item.value">
            {{ item.label }}
          </el-radio-button>
        </el-radio-group>

        <div class="option-actions">
          <!-- 页面级动作条统一用默认尺寸：与其它页头部按钮一致 -->
          <el-button type="primary" :disabled="!hasInput" @click="runFormat">格式化</el-button>
          <el-button text :disabled="!hasOutput" @click="useOutputAsInput">结果 → 输入</el-button>
          <el-button text :disabled="!input && !output" @click="clearAll">清空</el-button>
        </div>
      </div>
    </el-card>

    <el-alert
      v-if="error"
      class="error"
      type="error"
      :closable="false"
      show-icon
      :title="`${currentDialectLabel} 方言下解析失败`"
      :description="error"
    />

    <div class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">输入 SQL</span>
            <span class="pane-actions">
              <el-tag v-if="hasInput" size="small" effect="plain">{{ input.length }} 字符</el-tag>
              <el-button size="small" text @click="input = SQL_SAMPLE">示例</el-button>
              <el-button size="small" text @click="pasteInput">粘贴</el-button>
              <el-button size="small" text :disabled="!fileBridgeAvailable" @click="openFile">
                打开文件
              </el-button>
            </span>
          </div>
        </template>
        <el-input
          v-model="input"
          class="editor"
          type="textarea"
          resize="none"
          placeholder="粘贴 SQL，选好方言后点击「格式化」"
        />
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">格式化结果</span>
            <span class="pane-actions">
              <el-tag v-if="hasOutput" size="small" effect="plain">{{ output.length }} 字符</el-tag>
              <el-button size="small" text :disabled="!hasOutput" @click="copyOutput">复制</el-button>
            </span>
          </div>
        </template>
        <el-input
          class="editor"
          type="textarea"
          resize="none"
          readonly
          :model-value="output"
          placeholder="格式化结果显示在这里"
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
  font-size: 13px;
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

.editor {
  flex: 1;
  min-height: 0;

  :deep(.el-textarea__inner) {
    height: 100%;
    font-family: var(--el-font-family-mono, monospace);
    font-size: 12px;
    line-height: 1.6;
  }
}
</style>
