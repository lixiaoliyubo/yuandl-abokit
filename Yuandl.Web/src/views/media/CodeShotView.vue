<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import { computed, nextTick, onBeforeUnmount, onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import html2canvas from 'html2canvas'
import { useI18n } from 'vue-i18n'
import CodeEditor from '@/components/CodeEditor.vue'
import type { CodeLanguage } from '@/utils/codeLanguages'
import { CopyDocument, Download } from '@element-plus/icons-vue'
defineOptions({ name: "mediaing-code-shot" });

/**
 * 🔴 本页所有面向用户的文案都走 vue-i18n（`$t` / `t`），
 *    词条在 `locales/pages/codeShot.ts` 的 `codeShot` 命名空间下。
 */
const { t } = useI18n()

/**
 * 代码截图生成（CodeShot）
 * ----------------------------------------------------------------------------
 * 贴代码 → 选语言/主题/标题 → macOS 风格窗口卡实时预览 → html2canvas 导出 PNG
 * （下载 + 复制到剪贴板）。卡片是固定深色「物件」配色（与 Markdown 预览的
 * code-block-card 同源），刻意不随应用主题切换。
 */

const code = ref(`function greet(name: string): string {
  // 向世界问好
  const message = \`Hello, \${name}!\`
  console.log(message)
  return message
}

greet('Yuandl')`)
const language = ref<CodeLanguage>('typescript')
const title = ref('greet.ts')
const scale = ref(2)
const padding = ref(24)
const showLineNumbers = ref(false)
const exporting = ref(false)

const LANGUAGES: { value: CodeLanguage; label: string }[] = [
  { value: 'typescript', label: 'TypeScript' },
  { value: 'javascript', label: 'JavaScript' },
  { value: 'csharp', label: 'C#' },
  { value: 'java', label: 'Java' },
  { value: 'go', label: 'Go' },
  { value: 'sql', label: 'SQL' },
  { value: 'json', label: 'JSON' },
  { value: 'css', label: 'CSS' },
  { value: 'xml', label: 'XML' },
  { value: 'yaml', label: 'YAML' },
]

const lineCount = computed(() => code.value.split('\n').length)

/** 行号栏（等宽对齐） */
const lineNumbers = computed(() => Array.from({ length: lineCount.value }, (_, i) => i + 1))

const cardRef = ref<HTMLElement | null>(null)

const shotCodeRef = ref<HTMLElement | null>(null)

/**
 * 预览行选中（纯 DOM 级，编辑器本身 decorative 零高亮）：
 * - 点在某一代码行（.cm-line）上 → 该行高亮，点其它行则切换；
 * - 焦点离开预览（点击页面其它任何地方）→ 全局 mousedown 监听清除高亮。
 */
function onPreviewClick(e: MouseEvent): void {
  const target = e.target as HTMLElement | null
  const line = target?.closest?.('.cm-line') as HTMLElement | null
  const scope = shotCodeRef.value
  if (!scope) return

  scope.querySelectorAll('.shot-line-active').forEach((el) => {
    if (el !== line) el.classList.remove('shot-line-active')
  })

  if (line && scope.contains(line)) {
    line.classList.add('shot-line-active')
  }
}

/** 响应文档鼠标 Down 事件。 */
function onDocMouseDown(e: MouseEvent): void {
  const scope = shotCodeRef.value
  if (!scope) return
  if (!scope.contains(e.target as Node)) {
    scope.querySelectorAll('.shot-line-active').forEach((el) => el.classList.remove('shot-line-active'))
  }
}

onMounted(() => document.addEventListener('mousedown', onDocMouseDown))
onBeforeUnmount(() => document.removeEventListener('mousedown', onDocMouseDown))

/** 清空预览高亮。 */
function clearPreviewHighlight(): void {
  shotCodeRef.value?.querySelectorAll('.shot-line-active').forEach((el) => el.classList.remove('shot-line-active'))
}

/** 导出图片。 */
async function exportImage(mode: 'download' | 'clipboard'): Promise<void> {
  if (!cardRef.value) return
  if (!code.value.trim()) {
    ElMessage.warning(t('pages.codeShot.codeRequired'))
    return
  }
  exporting.value = true
  try {
    // 导出前清除行选中，保证截图内容干净
    clearPreviewHighlight()
    await nextTick()
    const canvas = await html2canvas(cardRef.value, {
      backgroundColor: null,
      scale: scale.value,
      logging: false,
    })
    const dataUrl = canvas.toDataURL('image/png')

    if (mode === 'download') {
      const a = document.createElement('a')
      a.href = dataUrl
      a.download = `${title.value || 'code-shot'}.png`
      a.click()
      ElMessage.success(t('pages.codeShot.exported'))
    } else {
      const blob = await new Promise<Blob | null>((resolve) => canvas.toBlob(resolve, 'image/png'))
      if (!blob) throw new Error(t('pages.codeShot.canvasFailed'))
      await navigator.clipboard.write([new ClipboardItem({ 'image/png': blob })])
      ElMessage.success(t('pages.codeShot.copiedToClipboard'))
    }
  } catch (cause: unknown) {
    ElMessage.error(t('pages.codeShot.exportFailed', { msg: formatHostError(cause) }))
  } finally {
    exporting.value = false
  }
}
</script>

<template>
  <div class="code-shot">
    <el-card shadow="never">
      <div class="options">
        <span class="label">{{ t('pages.codeShot.languageLabel') }}</span>
        <el-select v-model="language" class="w-140">
          <el-option v-for="opt in LANGUAGES" :key="opt.value" :label="opt.label" :value="opt.value" />
        </el-select>
        <span class="label">{{ t('pages.codeShot.titleLabel') }}</span>
        <el-input v-model="title" class="w-200" :placeholder="t('pages.codeShot.titlePlaceholder')" />
        <el-checkbox v-model="showLineNumbers">{{ t('pages.codeShot.showLineNumbers') }}</el-checkbox>
        <span class="label">{{ t('pages.codeShot.paddingLabel') }}</span>
        <el-slider v-model="padding" :min="12" :max="48" class="w-140" />
        <span class="label">{{ t('pages.codeShot.scaleLabel') }}</span>
        <el-select v-model="scale" class="w-100">
          <el-option :value="1" label="1x" />
          <el-option :value="2" :label="t('pages.codeShot.scale2Recommended')" />
          <el-option :value="3" label="3x" />
        </el-select>
        <div class="actions">
          <el-button type="primary" :loading="exporting" :icon="Download" @click="exportImage('download')">{{ t('pages.codeShot.exportPng') }}</el-button>
          <el-button :loading="exporting" :icon="CopyDocument" @click="exportImage('clipboard')">{{ t('pages.codeShot.copyToClipboard') }}</el-button>
        </div>
      </div>
    </el-card>

    <div class="edit-pane">
      <el-card shadow="never" class="code-card">
        <template #header>
          <span class="pane-title">{{ t('pages.codeShot.codePane') }}</span>
        </template>
        <CodeEditor v-model="code" class="editor" :language="language" :placeholder="t('pages.codeShot.editorPlaceholder')" />
      </el-card>

      <div class="preview-pane">
        <div class="pane-title-bar">
          <span class="pane-title">{{ t('pages.codeShot.previewPane', { count: lineCount }) }}</span>
        </div>
        <div class="preview-scroll">
          <!-- 固定深色卡片：导出 PNG 的内容配色，非页面主题 -->
          <div ref="cardRef" class="shot-card" :style="{ padding: `${padding}px` }">
            <div class="shot-titlebar">
              <span class="dot dot-red" />
              <span class="dot dot-yellow" />
              <span class="dot dot-green" />
              <span class="shot-title">{{ title || 'code' }}</span>
            </div>
            <div class="shot-body">
              <div v-if="showLineNumbers" class="shot-lines">
                <span v-for="n in lineNumbers" :key="n" class="shot-line-no">{{ n }}</span>
              </div>
              <div ref="shotCodeRef" class="shot-code" @mousedown.stop="onPreviewClick">
                <CodeEditor class="shot-editor" :model-value="code" :language="language" readonly decorative />
              </div>
            </div>
          </div>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped lang="scss">
.code-shot {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.options {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  white-space: nowrap;
}

.w-140 {
  width: 150px;
}

.w-200 {
  width: 200px;
}

.w-100 {
  width: 120px;
}

.w-140.slider {
  width: 140px;
}

.actions {
  display: flex;
  gap: 8px;
  margin-left: auto;
}

.edit-pane {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 16px;
  flex: 1;
  min-height: 0;
}

.code-card {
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

.pane-title {
  font-weight: 600;
}

.editor {
  flex: 1;
  min-height: 0;
}

.preview-pane {
  display: flex;
  flex-direction: column;
  min-height: 0;

  .pane-title-bar {
    margin-bottom: 8px;
  }
}

.preview-scroll {
  flex: 1;
  min-height: 0;
  padding: 16px;
  overflow: auto;
  background:
    repeating-conic-gradient(var(--el-fill-color) 0% 25%, var(--el-bg-color-overlay) 0% 50%) 0 0 / 20px 20px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: var(--el-border-radius-base);
}

/* 固定深色「物件」卡：与 code-block-card 同源，导出内容配色不随主题 */
.shot-card {
  display: inline-block;
  min-width: 320px;
  max-width: 100%;
  background: #24292e;
  border-radius: 10px;
  box-shadow: 0 12px 32px rgb(0 0 0 / 30%);

  // 预览是截图产物，禁止选中：避免选中行时出现白色高亮背景
  user-select: none;

  ::selection {
    background: transparent;
  }

  // CodeMirror 自绘选中层（.cm-selectionBackground）与文本 ::selection 是两套，
  // 需要一并压掉，否则拖选时仍会出现默认的白色高亮
  :deep(.cm-selectionBackground),
  :deep(.cm-focused .cm-selectionBackground) {
    background: transparent !important;
  }

  :deep(.cm-cursor) {
    display: none;
  }
}

// 点击选中的代码行（柔和浅色高亮，与深卡协调）；失焦/点空白由 JS 清除
.shot-code :deep(.cm-line.shot-line-active) {
  background: rgb(255 255 255 / 12%);
}

.shot-titlebar {
  display: flex;
  align-items: center;
  gap: 7px;
  margin-bottom: 14px;
}

.dot {
  width: 12px;
  height: 12px;
  border-radius: 50%;
}

.dot-red {
  background: #ff5f57;
}

.dot-yellow {
  background: #febc2e;
}

.dot-green {
  background: #28c840;
}

.shot-title {
  margin-left: 8px;
  font-size: var(--yd-font-xs);
  color: #c9d1d9;
  font-family: Consolas, monospace;
}

.shot-body {
  display: flex;
  gap: 12px;
}

.shot-lines {
  display: flex;
  flex-direction: column;
  text-align: right;
  user-select: none;
}

.shot-line-no {
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  color: #6a737d;
  font-family: Consolas, monospace;
}

.shot-code {
  flex: 1;
  min-width: 0;
  min-height: 0;

  // 编辑器在截图卡内固定深色（One Dark 系），与 .shot-card 背景一致
  :deep(.cm-editor) {
    background: transparent;
    font-size: var(--yd-font-xs);
  }

  :deep(.cm-scroller) {
    font-family: Consolas, monospace;
  }

  :deep(.cm-gutters) {
    display: none;
  }

  :deep(.cm-content) {
    padding: 0;
  }

  // 深底浅字（CodeMirror 语法 token 由 code-editor.scss 深色板负责，这里只兜底前景）
  :deep(.cm-line) {
    color: #c9d1d9;
  }

  // 截图卡固定深色：无论应用明暗主题，token 色都强制 One Dark 系
  // （code-editor.scss 的深色板挂在 html.dark 上，卡内需本地覆盖）
  :deep(.cm-hl-keyword) {
    color: #c678dd;
  }

  :deep(.cm-hl-string) {
    color: #98c379;
  }

  :deep(.cm-hl-number) {
    color: #d19a66;
  }

  :deep(.cm-hl-comment) {
    color: #7f848e;
    font-style: italic;
  }

  :deep(.cm-hl-function) {
    color: #61afef;
  }

  :deep(.cm-hl-type) {
    color: #e5c07b;
  }

  :deep(.cm-hl-property) {
    color: #56b6c2;
  }

  :deep(.cm-hl-variable) {
    color: #e06c75;
  }

  :deep(.cm-hl-operator) {
    color: #56b6c2;
  }

  :deep(.cm-hl-definition) {
    color: #c678dd;
  }

  :deep(.cm-hl-meta) {
    color: #61afef;
  }

  :deep(.cm-hl-tag) {
    color: #e06c75;
  }

  :deep(.cm-hl-attribute) {
    color: #d19a66;
  }

  :deep(.cm-hl-atom) {
    color: #d19a66;
  }
}
</style>
