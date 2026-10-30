<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import type { DropLoadOptions } from '@/directives/dropLoad'
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import CodeEditor from '@/components/CodeEditor.vue'
import { hostApi, isDomainAvailable } from '@/api/host'
import { formatCss, packAdvCss, packCss } from '@/utils/cssFormat'
import { CopyDocument, Delete, Document, DocumentCopy, FolderOpened, MagicStick, Top } from '@element-plus/icons-vue'
defineOptions({ name: "dataformat-css" });

/**
 * CSS 格式化 / 压缩
 * ----------------------------------------------------------------------------
 *
 * 三个操作、三个开关：
 *   · **格式化** —— 美化排版（缩进恒为一个制表符）
 *   · **压缩**   —— 去掉空白与注释
 *   · **完全压缩** —— 更激进，连最后一条声明的分号也去不掉
 *
 * 开关：删除注释 / 属性转小写 / 横向排列。
 *
 * ⚠️ 输出框在按下按钮前保持为空，不做"输入即镜像到输出"。
 */

const { t } = useI18n()

const cssText = ref('')
const output = ref('')

const removeComments = ref(false)
const toLowerCase = ref(true)
const horizontal = ref(false)

const fileBridgeAvailable = computed(() => isDomainAvailable('file'))
const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const hasInput = computed(() => cssText.value.trim().length > 0)
const hasOutput = computed(() => output.value.length > 0)

/** 示例 CSS —— **数据**，不翻译 */
const SAMPLE_CSS = `/* 卡片样式 */
.card, .panel { MARGIN: 0; }
.card { COLOR: #333; padding: 12px 16px; border-radius: 6px; }
.card:hover { box-shadow: 0 2px 8px rgba(0,0,0,.12); }
@media (max-width: 600px) {
  .card { padding: 8px; }
}`

/**
 * 原生文件对话框的 filter。
 *
 * 🔴 宿主要求「描述|通配符」交替的格式，而 `|` 又是 vue-i18n 的复数分隔符 ——
 *    所以词条里**不存 `|`**，这里用 `join('|')` 拼回去。
 */
const pickFilter = computed(() =>
  [
    t('pages.cssFormat.pickFilterCss'), t('pages.cssFormat.pickFilterCssPattern'),
    t('pages.cssFormat.pickFilterAll'), t('pages.cssFormat.pickFilterAllPattern'),
  ].join('|'),
)

/** 转换为消息。 */
function toMessage(cause: unknown): string {
  return formatHostError(cause)
}

/** 运行目标。 */
function run(action: 'format' | 'pack' | 'packAdv'): void {
  if (!hasInput.value) {
    ElMessage.warning(t('pages.cssFormat.emptyInput'))
    return
  }

  try {
    output.value =
      action === 'format'
        ? formatCss(cssText.value, removeComments.value, horizontal.value, toLowerCase.value)
        : action === 'pack'
          ? packCss(cssText.value, toLowerCase.value, removeComments.value)
          : packAdvCss(cssText.value)

    ElMessage.success(
      action === 'format'
        ? t('pages.cssFormat.formatDone')
        : action === 'pack'
          ? t('pages.cssFormat.packDone')
          : t('pages.cssFormat.packAdvDone'),
    )
  } catch (cause: unknown) {
    ElMessage.error(t('pages.cssFormat.processFailed', { msg: toMessage(cause) }))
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
    ElMessage.success(t('pages.cssFormat.copied'))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.cssFormat.copyFailed', { msg: toMessage(cause) }))
  }
}

/** 粘贴输入。 */
async function pasteInput(): Promise<void> {
  try {
    cssText.value = nativeBridgeAvailable.value
      ? (await hostApi.native.readClipboardText()).text
      : await navigator.clipboard.readText()
  } catch (cause: unknown) {
    ElMessage.error(t('pages.cssFormat.pasteFailed', { msg: toMessage(cause) }))
  }
}

/** 打开文件。 */
async function openFile(): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning(t('pages.cssFormat.notInHost'))
    return
  }

  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.cssFormat.pickTitle'),
      filter: pickFilter.value,
    })
    if (picked.canceled || picked.paths.length === 0) {
      return
    }
    const file = await hostApi.file.readText(picked.paths[0])
    cssText.value = file.text
    ElMessage.success(t('pages.cssFormat.readOk', { path: file.path }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.cssFormat.readFailed', { msg: toMessage(cause) }))
  }
}

/** 使用输出 As 输入。 */
function useOutputAsInput(): void {
  if (hasOutput.value) {
    cssText.value = output.value
  }
}

/** 清空全部。 */
function clearAll(): void {
  cssText.value = ''
  output.value = ''
}

// 拖入文件载入（v-drop-load，全局指令）：见 directives/dropLoad.ts
const dropLoad: DropLoadOptions = { exts: ['.css', '.scss', '.less', '.txt'], onLoad: (content) => { cssText.value = content } }
</script>

<template>
  <div class="css-format" v-drop-load="dropLoad">
    <el-card shadow="never" class="options">
      <div class="option-row">
        <el-checkbox v-model="removeComments">{{ t('pages.cssFormat.removeComments') }}</el-checkbox>
        <el-checkbox v-model="toLowerCase">{{ t('pages.cssFormat.toLowerCase') }}</el-checkbox>
        <el-checkbox v-model="horizontal">{{ t('pages.cssFormat.horizontal') }}</el-checkbox>

        <el-divider direction="vertical" />

        <!-- 页面级动作条统一用默认尺寸：与其它页头部按钮一致 -->
        <el-button type="primary" :disabled="!hasInput" :icon="MagicStick" @click="run('format')">{{ t('pages.cssFormat.format') }}</el-button>
        <el-button type="primary" plain :disabled="!hasInput" @click="run('pack')">{{ t('pages.cssFormat.pack') }}</el-button>
        <el-button type="warning" plain :disabled="!hasInput" @click="run('packAdv')">
          {{ t('pages.cssFormat.packAdv') }}
        </el-button>

        <div class="option-actions">
          <el-button text :disabled="!hasOutput" :icon="CopyDocument" @click="copyOutput">{{ t('pages.cssFormat.copy') }}</el-button>
          <el-button text :disabled="!hasOutput" :icon="Top" @click="useOutputAsInput">{{ t('pages.cssFormat.resultToInput') }}</el-button>
          <el-button text :disabled="!cssText && !output" :icon="Delete" @click="clearAll">{{ t('pages.cssFormat.clear') }}</el-button>
        </div>
      </div>
    </el-card>

    <div class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.cssFormat.inputPane') }}</span>
            <span class="pane-actions">
              <el-tag v-if="hasInput" size="small" effect="plain">{{ t('pages.cssFormat.charCount', { count: cssText.length }) }}</el-tag>
              <el-button size="small" text :icon="Document" @click="cssText = SAMPLE_CSS">{{ t('pages.cssFormat.sample') }}</el-button>
              <el-button size="small" text :icon="DocumentCopy" @click="pasteInput">{{ t('pages.cssFormat.paste') }}</el-button>
              <el-button size="small" text :disabled="!fileBridgeAvailable" :icon="FolderOpened" @click="openFile">
                {{ t('pages.cssFormat.openFile') }}
              </el-button>
            </span>
          </div>
        </template>
        <CodeEditor
          v-model="cssText"
          class="editor"
          language="css"
          :placeholder="t('pages.cssFormat.editorPlaceholder')"
        />
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.cssFormat.resultPane') }}</span>
            <span class="pane-actions">
              <el-tag v-if="hasOutput" size="small" effect="plain">{{ t('pages.cssFormat.charCount', { count: output.length }) }}</el-tag>
            </span>
          </div>
        </template>
        <CodeEditor
          class="editor"
          :model-value="output"
          language="css"
          readonly
          :placeholder="t('pages.cssFormat.resultPlaceholder')"
        />
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.css-format {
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
  flex-shrink: 0;
}

/* 编辑器本体尺寸交给 CodeEditor（内部 .code-editor 已是 flex:1），这里只管占位 */
.editor {
  flex: 1;
  min-height: 0;
}
</style>
