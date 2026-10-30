<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import CodeEditor from '@/components/CodeEditor.vue'
import { hostApi, isDomainAvailable } from '@/api/host'
import { formatXml, type XmlIndentMode } from '@/utils/format'
import { CopyDocument, Delete, DocumentCopy, FolderOpened, Top } from '@element-plus/icons-vue'
defineOptions({ name: "dataformat-xml" });

/**
 * XML 格式化
 * ----------------------------------------------------------------------------
 * 缩进选项：2 空格 / 4 空格 / 1 制表符 / 不缩进，
 * 以及 `NewLineOnAttributes`（每个属性单独一行）。
 *
 * 🔴 本页所有面向用户的文案都走 vue-i18n，词条在 `locales/pages/xmlFormat.ts`
 *    的 `xmlFormat` 命名空间下。
 */

const { t } = useI18n()

/**
 * 缩进选项。
 *
 * 🔴 只存**词条 key**（`labelKey`），渲染时再 `t()` 取值 —— 存中文会让切语言不刷新。
 */
const INDENT_OPTIONS: { labelKey: string; value: XmlIndentMode }[] = [
  { labelKey: 'pages.xmlFormat.indentTwo', value: 'two' },
  { labelKey: 'pages.xmlFormat.indentFour', value: 'four' },
  { labelKey: 'pages.xmlFormat.indentTab', value: 'tab' },
  { labelKey: 'pages.xmlFormat.indentMinified', value: 'minified' },
]

const input = ref('')
const output = ref('')
const error = ref('')

const indent = ref<XmlIndentMode>('two')
const newLineOnAttributes = ref(false)

const fileBridgeAvailable = computed(() => isDomainAvailable('file'))

// 输入或选项变化即重新格式化
watch([input, indent, newLineOnAttributes], runFormat)

/** 运行格式化。 */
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
    error.value = formatHostError(cause)
  }
}

/** 复制输出。 */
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
    ElMessage.success(t('pages.xmlFormat.copied'))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.xmlFormat.copyFailed', { msg: formatHostError(cause) }))
  }
}

/** 粘贴输入。 */
async function pasteInput(): Promise<void> {
  try {
    if (isDomainAvailable('native')) {
      const result = await hostApi.native.readClipboardText()
      input.value = result.text
    } else {
      input.value = await navigator.clipboard.readText()
    }
  } catch (cause: unknown) {
    ElMessage.error(t('pages.xmlFormat.pasteFailed', { msg: formatHostError(cause) }))
  }
}

/** 打开文件。 */
async function openFile(): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning(t('pages.xmlFormat.notInHost'))
    return
  }

  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.xmlFormat.pickTitle'),
      // 🔴 filter 串里的 `|` 必须在这里拼 —— 词条值里直接写 `|` 会被
      //    vue-i18n 当成复数分隔符，整条消息被截断成第一段。
      filter: [
        t('pages.xmlFormat.pickFilterXml'),
        '*.xml;*.xsd;*.xsl;*.svg;*.config',
        t('pages.xmlFormat.pickFilterAll'),
        '*.*',
      ].join('|'),
    })

    if (picked.canceled || picked.paths.length === 0) {
      return
    }

    const file = await hostApi.file.readText(picked.paths[0])
    input.value = file.text
    ElMessage.success(t('pages.xmlFormat.readOk', { path: file.path }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.xmlFormat.readFailed', { msg: formatHostError(cause) }))
  }
}

/** 使用输出 As 输入。 */
function useOutputAsInput(): void {
  input.value = output.value
}

/** 清空全部。 */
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
          <span class="label">{{ t('pages.xmlFormat.labelIndent') }}</span>
          <el-radio-group v-model="indent">
            <el-radio-button v-for="item in INDENT_OPTIONS" :key="item.value" :value="item.value">
              {{ t(item.labelKey) }}
            </el-radio-button>
          </el-radio-group>

          <el-checkbox v-model="newLineOnAttributes">{{ t('pages.xmlFormat.attributeNewLine') }}</el-checkbox>
        </div>

        <!-- 页面级动作条统一用默认尺寸：与其它页头部按钮一致 -->
        <div class="group">
          <el-button text :icon="DocumentCopy" @click="pasteInput">{{ t('pages.xmlFormat.paste') }}</el-button>
          <el-button text :disabled="!fileBridgeAvailable" :icon="FolderOpened" @click="openFile">{{ t('pages.xmlFormat.openFile') }}</el-button>
          <el-button text :disabled="!output" :icon="CopyDocument" @click="copyOutput">{{ t('pages.xmlFormat.copyResult') }}</el-button>
          <el-button text :disabled="!output" :icon="Top" @click="useOutputAsInput">{{ t('pages.xmlFormat.resultToInput') }}</el-button>
          <el-button text :disabled="!input && !output" :icon="Delete" @click="clearAll">{{ t('pages.xmlFormat.clear') }}</el-button>
        </div>
      </div>
    </el-card>

    <div class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.xmlFormat.paneInput') }}</span>
            <el-tag size="small" effect="plain">{{ t('pages.xmlFormat.charCount', { count: input.length }) }}</el-tag>
          </div>
        </template>
        <CodeEditor
          v-model="input"
          class="editor"
          language="xml"
          :placeholder="t('pages.xmlFormat.inputPlaceholder')"
        />
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.xmlFormat.paneResult') }}</span>
            <el-tag v-if="output" size="small" effect="plain">{{ t('pages.xmlFormat.charCount', { count: output.length }) }}</el-tag>
          </div>
        </template>
        <CodeEditor
          class="editor"
          :model-value="output"
          language="xml"
          readonly
          :placeholder="t('pages.xmlFormat.resultPlaceholder')"
        />
      </el-card>
    </div>

    <el-alert
      v-if="error"
      class="error"
      type="error"
      :closable="false"
      show-icon
      :title="t('pages.xmlFormat.parseErrorTitle')"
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
  /* 🔴 缺 min-height: 0 时，flex 子项默认 `min-height: auto`，
     里面的 CodeEditor 会按内容撑高，把整个页面顶出滚动条。
     页面自身的滚动应该只发生在 .cm-scroller 内部。 */
  min-height: 0;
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
  /* 英文态文案更长（One attribute per line / Result → Input）—— 允许换行，别把按钮挤扁 */
  flex-wrap: wrap;
}

.label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-regular);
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
  min-height: 24px;
}

.pane-title {
  font-weight: 600;
}

/* 编辑器本体尺寸交给 CodeEditor（内部 .code-editor 已是 flex:1），这里只管占位 */
.editor {
  flex: 1;
  min-height: 0;
}

.error {
  flex-shrink: 0;
}
</style>
