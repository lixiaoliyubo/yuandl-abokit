<script setup lang="ts">
/**
 * HTML → Markdown —— 纯前端：turndown + GFM 插件（按需动态 import，不进首屏 chunk）。
 *
 * 🔴 turndown 的链接风格枚举值是 **`inlined`**（不是 `inline`），引用是 `referenced`。
 * 🔴 GFM 聚合插件 = highlightedCodeBlock + strikethrough + tables + taskListItems，
 *    关掉 GFM 时按 turndown 原生行为输出（表格会退化为 HTML 块）。
 * 🔴 「在 Markdown 编辑器中打开」走一次性交接：写入 sessionStorage 固定键后
 *    路由跳转，Markdown 编辑器页在初始化时读取并清除（见 MarkdownEditorView）。
 */
import { ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { useRouter } from 'vue-router'
import CodeEditor from '@/components/CodeEditor.vue'
import { CopyDocument, FolderOpened, Switch } from '@element-plus/icons-vue'

defineOptions({ name: 'dataformat-html-to-md' })

const { t } = useI18n()
const router = useRouter()

/* ---- 输入 ---- */
const source = ref('')
const dropActive = ref(false)
const converting = ref(false)
const output = ref('')
const hasResult = ref(false)

/* ---- 选项 ---- */
const useGfm = ref(true)
const headingStyle = ref<'setext' | 'atx'>('atx')
const codeBlockStyle = ref<'fenced' | 'indented'>('fenced')
const bullet = ref<'-' | '*' | '+'>('-')
const emDelimiter = ref<'_' | '*'>('_')
const strongDelimiter = ref<'**' | '__'>('**')
const linkStyle = ref<'inlined' | 'referenced'>('inlined')

/** Markdown 编辑器的交接键（MarkdownEditorView 消费后立即清除） */
const HANDOFF_KEY = 'yuandl-html-to-md-handoff'

/** 执行转换 */
async function convert(): Promise<void> {
  if (!source.value.trim()) {
    ElMessage.warning(t('pages.htmlToMd.emptyInput'))
    return
  }
  converting.value = true
  try {
    const { default: TurndownService } = await import('turndown')
    const service = new TurndownService({
      headingStyle: headingStyle.value,
      codeBlockStyle: codeBlockStyle.value,
      bulletListMarker: bullet.value,
      emDelimiter: emDelimiter.value,
      strongDelimiter: strongDelimiter.value,
      linkStyle: linkStyle.value,
    })
    if (useGfm.value) {
      const gfm = await import('turndown-plugin-gfm')
      service.use(gfm.gfm)
    }
    output.value = service.turndown(source.value)
    hasResult.value = true
  } catch (error) {
    ElMessage.error(t('pages.htmlToMd.convertFailed', { msg: error instanceof Error ? error.message : String(error) }))
  } finally {
    converting.value = false
  }
}

/* ---- 拖入 .html ---- */
async function onDrop(event: DragEvent): Promise<void> {
  dropActive.value = false
  const file = event.dataTransfer?.files?.[0]
  if (!file) return
  if (!/\.html?$/i.test(file.name)) {
    ElMessage.warning(t('pages.htmlToMd.dropInvalid'))
    return
  }
  try {
    source.value = await file.text()
  } catch (error) {
    ElMessage.error(t('pages.htmlToMd.dropReadFailed', { msg: error instanceof Error ? error.message : String(error) }))
  }
}

/** 复制结果 */
async function copyOutput(): Promise<void> {
  try {
    await navigator.clipboard.writeText(output.value)
    ElMessage.success(t('pages.htmlToMd.copied'))
  } catch (error) {
    ElMessage.error(t('pages.htmlToMd.copyFailed', { msg: error instanceof Error ? error.message : String(error) }))
  }
}

/** 交接给 Markdown 编辑器页 */
function openInEditor(): void {
  if (!output.value) return
  sessionStorage.setItem(HANDOFF_KEY, output.value)
  router.push('/dataformat/markdown')
}
</script>

<template>
  <div class="html-md-page" @dragover.prevent="dropActive = true" @dragleave="dropActive = false" @drop.prevent="onDrop">
    <div class="columns-wrap">
      <!-- 左：输入 + 选项 -->
      <div class="col">
        <el-card shadow="never" class="panel input-panel">
          <template #header>
            <span class="panel-title">{{ t('pages.htmlToMd.input') }}</span>
          </template>
          <div class="code-wrap">
            <CodeEditor v-model="source" language="xml" :placeholder="t('pages.htmlToMd.inputPlaceholder')" />
          </div>
          <div v-if="dropActive" class="drop-mask">{{ t('pages.htmlToMd.inputPlaceholder') }}</div>
        </el-card>

        <el-card shadow="never" class="panel">
          <template #header>
            <span class="panel-title">{{ t('pages.htmlToMd.options') }}</span>
          </template>
          <div class="rows">
            <div class="row">
              <el-checkbox v-model="useGfm" size="small">{{ t('pages.htmlToMd.gfm') }}</el-checkbox>
            </div>
            <div class="row">
              <span class="lb">{{ t('pages.htmlToMd.headingStyle') }}</span>
              <el-radio-group v-model="headingStyle" size="small">
                <el-radio-button value="atx">atx (#)</el-radio-button>
                <el-radio-button value="setext">setext (===)</el-radio-button>
              </el-radio-group>
            </div>
            <div class="row">
              <span class="lb">{{ t('pages.htmlToMd.codeBlockStyle') }}</span>
              <el-radio-group v-model="codeBlockStyle" size="small">
                <el-radio-button value="fenced">fenced (```)</el-radio-button>
                <el-radio-button value="indented">indented</el-radio-button>
              </el-radio-group>
            </div>
            <div class="row">
              <span class="lb">{{ t('pages.htmlToMd.bullet') }}</span>
              <el-radio-group v-model="bullet" size="small">
                <el-radio-button v-for="mark in (['-', '*', '+'] as const)" :key="mark" :value="mark">{{ mark }}</el-radio-button>
              </el-radio-group>
            </div>
            <div class="row">
              <span class="lb">{{ t('pages.htmlToMd.emDelimiter') }}</span>
              <el-radio-group v-model="emDelimiter" size="small">
                <el-radio-button value="_">_</el-radio-button>
                <el-radio-button value="*">*</el-radio-button>
              </el-radio-group>
            </div>
            <div class="row">
              <span class="lb">{{ t('pages.htmlToMd.strongDelimiter') }}</span>
              <el-radio-group v-model="strongDelimiter" size="small">
                <el-radio-button value="**">**</el-radio-button>
                <el-radio-button value="__">__</el-radio-button>
              </el-radio-group>
            </div>
            <div class="row">
              <span class="lb">{{ t('pages.htmlToMd.linkStyle') }}</span>
              <el-radio-group v-model="linkStyle" size="small">
                <el-radio-button value="inlined">{{ t('pages.htmlToMd.linkInline') }}</el-radio-button>
                <el-radio-button value="referenced">{{ t('pages.htmlToMd.linkReferenced') }}</el-radio-button>
              </el-radio-group>
            </div>
          </div>
          <div class="convert-bar">
            <el-button type="primary" size="small" :loading="converting" :icon="Switch" @click="convert">
              {{ converting ? t('pages.htmlToMd.converting') : t('pages.htmlToMd.convert') }}
            </el-button>
          </div>
        </el-card>
      </div>

      <!-- 右：输出 -->
      <div class="col">
        <el-card shadow="never" class="panel output-panel">
          <template #header>
            <div class="panel-header">
              <span class="panel-title">{{ t('pages.htmlToMd.output') }}</span>
              <span v-if="hasResult" class="panel-actions">
                <el-button size="small" text :icon="CopyDocument" @click="copyOutput">{{ t('pages.htmlToMd.copy') }}</el-button>
                <el-button size="small" text :icon="FolderOpened" @click="openInEditor">{{ t('pages.htmlToMd.openEditor') }}</el-button>
              </span>
            </div>
          </template>
          <div v-if="hasResult" class="code-wrap">
            <CodeEditor :model-value="output" :language="null" readonly />
          </div>
          <div v-else class="empty">{{ t('pages.htmlToMd.noResult') }}</div>
        </el-card>
      </div>
    </div>

    <div class="note">
      <span class="note-title">{{ t('pages.htmlToMd.noteTitle') }}</span>
      <ul class="note-list">
        <li>{{ t('pages.htmlToMd.noteGfm') }}</li>
        <li>{{ t('pages.htmlToMd.noteRules') }}</li>
        <li>{{ t('pages.htmlToMd.noteHandoff') }}</li>
        <li>{{ t('pages.htmlToMd.noteNoUpload') }}</li>
      </ul>
    </div>
  </div>
</template>

<style scoped lang="scss">
.html-md-page {
  position: relative;
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
  overflow: auto;
}

.columns-wrap {
  display: grid;
  grid-template-columns: minmax(0, 1fr) minmax(0, 1fr);
  gap: 12px;
  align-items: start;
}

.col {
  display: flex;
  flex-direction: column;
  gap: 12px;
  min-width: 0;
}

.panel {
  min-width: 0;

  :deep(.el-card__body) {
    padding: 12px 16px;
  }
}

.panel-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.panel-actions {
  display: flex;
  gap: 4px;
}

.panel-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.input-panel {
  :deep(.el-card__body) {
    position: relative;
  }
}

.drop-mask {
  position: absolute;
  inset: 4px;
  display: flex;
  align-items: center;
  justify-content: center;
  border: 1px dashed var(--el-color-primary);
  border-radius: 6px;
  background: var(--el-color-primary-light-9);
  font-size: var(--yd-font-xs);
  color: var(--el-color-primary);
  pointer-events: none;
}

.code-wrap {
  height: 380px;
  min-height: 0;
}

.rows {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.row {
  display: flex;
  align-items: center;
  gap: 12px;
  min-height: 30px;
}

.lb {
  flex: 0 0 110px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  white-space: nowrap;
}

.convert-bar {
  margin-top: 12px;
  display: flex;
  justify-content: flex-end;
}

.output-panel {
  display: flex;
  flex-direction: column;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
    padding-top: 0;
  }
}

.empty {
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 200px;
  font-size: var(--yd-font-sm);
  color: var(--el-text-color-secondary);
}

.note {
  flex-shrink: 0;
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.note-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-secondary);
}

.note-list {
  margin: 0;
  padding-left: 18px;
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}
</style>
