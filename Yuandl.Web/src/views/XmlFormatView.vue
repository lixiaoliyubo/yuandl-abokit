<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import { formatXml, type XmlIndentMode } from '@/utils/format'

/**
 * XML 格式化
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/DataFormat/XmlFormatPage`（XAML 111 + code-behind 19 + ViewModel 177 行）。
 *
 * 旧版选项来自 .NET `XmlWriterSettings`：缩进 2 空格 / 4 空格 / 1 制表符 / 不缩进，
 * 以及 `NewLineOnAttributes`（每个属性单独一行）。这里一一对应。
 */

const INDENT_OPTIONS: { label: string; value: XmlIndentMode }[] = [
  { label: '2 空格', value: 'two' },
  { label: '4 空格', value: 'four' },
  { label: 'Tab', value: 'tab' },
  { label: '不缩进', value: 'minified' },
]

const input = ref('')
const output = ref('')
const error = ref('')

const indent = ref<XmlIndentMode>('two')
const newLineOnAttributes = ref(false)

const fileBridgeAvailable = computed(() => isDomainAvailable('file'))

// 输入或选项变化即重新格式化 —— 旧版是点按钮触发，但实时反馈更好用
watch([input, indent, newLineOnAttributes], runFormat)

function runFormat(): void {
  if (!input.value.trim()) {
    output.value = ''
    error.value = ''
    return
  }

  try {
    output.value = formatXml(input.value, {
      indent: indent.value,
      newLineOnAttributes: newLineOnAttributes.value,
    })
    error.value = ''
  } catch (cause: unknown) {
    output.value = ''
    error.value = cause instanceof Error ? cause.message : String(cause)
  }
}

async function copyOutput(): Promise<void> {
  if (!output.value) {
    return
  }

  try {
    if (isDomainAvailable('native')) {
      await hostApi.native.copyText(output.value)
    } else {
      await navigator.clipboard.writeText(output.value)
    }
    ElMessage.success('已复制')
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

async function pasteInput(): Promise<void> {
  try {
    if (isDomainAvailable('native')) {
      const result = await hostApi.native.readClipboardText()
      input.value = result.text
    } else {
      input.value = await navigator.clipboard.readText()
    }
  } catch (cause: unknown) {
    ElMessage.error(`粘贴失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

async function openFile(): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning('当前不在宿主中，无法调用原生文件对话框')
    return
  }

  try {
    const picked = await hostApi.file.pickOpen({
      title: '选择 XML 文件',
      filter: 'XML 文件 (*.xml;*.xsd;*.xsl;*.svg;*.config)|*.xml;*.xsd;*.xsl;*.svg;*.config|所有文件 (*.*)|*.*',
    })

    if (picked.canceled || picked.paths.length === 0) {
      return
    }

    const file = await hostApi.file.readText(picked.paths[0])
    input.value = file.text
    ElMessage.success(`已读取 ${file.path}`)
  } catch (cause: unknown) {
    ElMessage.error(`读取失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

function useOutputAsInput(): void {
  input.value = output.value
}

function clearAll(): void {
  input.value = ''
  output.value = ''
  error.value = ''
}
</script>

<template>
  <div class="xml-format">
    <el-card shadow="never">
      <div class="toolbar">
        <div class="group">
          <span class="label">缩进</span>
          <el-radio-group v-model="indent" size="small">
            <el-radio-button v-for="item in INDENT_OPTIONS" :key="item.value" :value="item.value">
              {{ item.label }}
            </el-radio-button>
          </el-radio-group>

          <el-checkbox v-model="newLineOnAttributes" size="small">属性换行</el-checkbox>
        </div>

        <div class="group">
          <el-button size="small" text @click="pasteInput">粘贴</el-button>
          <el-button size="small" text :disabled="!fileBridgeAvailable" @click="openFile">
            打开文件
          </el-button>
          <el-button size="small" text :disabled="!output" @click="copyOutput">复制结果</el-button>
          <el-button size="small" text :disabled="!output" @click="useOutputAsInput">
            结果 → 输入
          </el-button>
          <el-button size="small" text :disabled="!input && !output" @click="clearAll">
            清空
          </el-button>
        </div>
      </div>
    </el-card>

    <div class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">输入</span>
            <el-tag size="small" effect="plain">{{ input.length }} 字符</el-tag>
          </div>
        </template>
        <el-input
          v-model="input"
          class="editor"
          type="textarea"
          resize="none"
          placeholder='粘贴 XML，例如 <root><item id="1">值</item></root>'
        />
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">格式化结果</span>
            <el-tag v-if="output" size="small" effect="plain">{{ output.length }} 字符</el-tag>
          </div>
        </template>
        <el-input
          class="editor"
          type="textarea"
          resize="none"
          readonly
          :model-value="output"
          placeholder="格式化结果会显示在这里"
        />
      </el-card>
    </div>

    <el-alert
      v-if="error"
      class="error"
      type="error"
      :closable="false"
      show-icon
      title="XML 解析失败"
      :description="error"
    />
  </div>
</template>

<style scoped lang="scss">
.xml-format {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
}

.toolbar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
}

.group {
  display: flex;
  align-items: center;
  gap: 10px;
}

.label {
  font-size: 13px;
  color: var(--el-text-color-regular);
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
  min-height: 24px;
}

.pane-title {
  font-weight: 600;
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

.error {
  flex-shrink: 0;
}
</style>
