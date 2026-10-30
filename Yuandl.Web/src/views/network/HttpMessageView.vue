<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import CodeEditor from '@/components/CodeEditor.vue'
import {
  REQUEST_DEMO,
  RESPONSE_DEMO,
  headerValue,
  parseHttpMessage,
  prettifyBody,
  statusTone,
  toCurl,
} from '@/utils/httpMessage'
import { CopyDocument, Delete, Document, DocumentCopy } from '@element-plus/icons-vue'
defineOptions({ name: "debugging-http-message" });

/**
 * HTTP 报文解析
 * ----------------------------------------------------------------------------
 * 粘贴原始报文（请求或响应），拆成结构化结果：
 *   · 首行判定方向（请求行 / 状态行）；
 *   · 头部表格（含折行拼接、chunked 解码）；
 *   · body 自动 JSON 美化；
 *   · 请求可一键生成 curl。
 *
 * 典型来源：DevTools 的 "Copy as fetch/curl"、`curl -v` 输出、抓包工具导出。
 */
const { t } = useI18n()

const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))

/** 转换为消息。 */
function toMessage(cause: unknown): string {
  return formatHostError(cause)
}

/** 复制并提示；`label` 是被复制内容的名称（走词条） */
async function copyText(text: string, label: string): Promise<void> {
  if (!text) {
    return
  }
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success(t('pages.httpMessage.copied', { label }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.httpMessage.copyFailed', { msg: toMessage(cause) }))
  }
}

const rawInput = ref('')

const parsed = computed(() => parseHttpMessage(rawInput.value))

const hasResult = computed(() => parsed.value.headers.length > 0 || parsed.value.startLine !== '')

const bodyContentType = computed(() => headerValue(parsed.value.headers, 'content-type'))

const prettyBody = computed(() =>
  prettifyBody(parsed.value.body, bodyContentType.value),
)

/** body 语言：按 Content-Type 分派到 CodeEditor 支持的语言；无法判定则纯文本 */
const bodyLanguage = computed<'json' | 'xml' | null>(() => {
  const ct = bodyContentType.value.toLowerCase()
  const trimmed = prettyBody.value.trim()
  if (/json/.test(ct) || trimmed.startsWith('{') || trimmed.startsWith('[')) {
    return 'json'
  }
  if (/xml|html/.test(ct) || trimmed.startsWith('<')) {
    return 'xml'
  }
  return null
})

const curl = computed(() => toCurl(parsed.value))

/** 头部搜索 */
const headerKeyword = ref('')
const filteredHeaders = computed(() => {
  const kw = headerKeyword.value.trim().toLowerCase()
  if (!kw) {
    return parsed.value.headers
  }
  return parsed.value.headers.filter(
    (h) => h.name.toLowerCase().includes(kw) || h.value.toLowerCase().includes(kw),
  )
})

/** 加载请求示例。 */
function loadRequestDemo(): void {
  rawInput.value = REQUEST_DEMO
}

/** 加载响应示例。 */
function loadResponseDemo(): void {
  rawInput.value = RESPONSE_DEMO
}

/** 清空全部。 */
function clearAll(): void {
  rawInput.value = ''
  headerKeyword.value = ''
}

/** 从剪贴板粘贴 */
async function pasteRaw(): Promise<void> {
  try {
    const text = nativeBridgeAvailable.value
      ? (await hostApi.native.readClipboardText()).text
      : await navigator.clipboard.readText()
    rawInput.value = text
  } catch (cause: unknown) {
    ElMessage.error(t('pages.httpMessage.pasteFailed', { msg: toMessage(cause) }))
  }
}

/** 拖入文件 */
function onDropLoad(content: string): void {
  rawInput.value = content
}

/** 头部复制为 "Name: Value" 单行 */
function headerLine(name: string, value: string): string {
  return `${name}: ${value}`
}

/** 用于「复制全部头部」 */
const allHeadersText = computed(() =>
  parsed.value.headers.map((h) => headerLine(h.name, h.value)).join('\n'),
)

/** 方向改变时清空搜索，避免残留 */
watch(rawInput, () => {
  headerKeyword.value = ''
})
</script>

<template>
  <div
    class="http-message"
    v-drop-load="{ exts: ['.txt', '.http', '.md', '.log'], onLoad: onDropLoad }"
  >
    <el-card shadow="never" class="toolbar">
      <div class="toolbar-row">
        <el-button size="small" text :icon="Document" @click="loadRequestDemo">{{ t('pages.httpMessage.requestDemo') }}</el-button>
        <el-button size="small" text :icon="Document" @click="loadResponseDemo">{{ t('pages.httpMessage.responseDemo') }}</el-button>
        <el-button size="small" text :icon="DocumentCopy" @click="pasteRaw">{{ t('pages.httpMessage.paste') }}</el-button>
        <el-button size="small" text :icon="Delete" @click="clearAll">{{ t('pages.httpMessage.clear') }}</el-button>
        <template v-if="hasResult">
          <el-divider direction="vertical" />
          <el-tag size="small" :type="parsed.kind === 'request' ? 'primary' : 'success'" effect="plain">
            {{ t(`pages.httpMessage.kind${parsed.kind === 'request' ? 'Request' : parsed.kind === 'response' ? 'Response' : 'Unknown'}`) }}
          </el-tag>
          <el-tag v-if="parsed.version" size="small" effect="plain">{{ parsed.version }}</el-tag>
          <el-tag v-if="parsed.method" size="small" type="warning" effect="plain">
            {{ parsed.method }}
          </el-tag>
          <el-tag v-if="parsed.statusCode" size="small" :type="statusTone(parsed.statusCode)" effect="plain">
            {{ parsed.statusCode }} {{ parsed.statusText }}
          </el-tag>
          <el-tag size="small" effect="plain">{{ t('pages.httpMessage.headerCount', { count: parsed.headers.length }) }}</el-tag>
          <el-tag v-if="parsed.bodyBytes" size="small" effect="plain">
            {{ t('pages.httpMessage.bodyBytes', { count: parsed.bodyBytes }) }}
          </el-tag>
        </template>
      </div>
    </el-card>

    <el-alert
      v-for="(note, index) in parsed.notes"
      :key="index"
      class="note"
      type="info"
      :closable="false"
      show-icon
      :title="t(`pages.httpMessage.notes.${note.key}`, note.params ?? {})"
    />

    <el-card shadow="never" class="input-card">
      <template #header>
        <div class="card-header">
          <span class="card-title">{{ t('pages.httpMessage.rawMessage') }}</span>
          <span class="card-actions">
            <span class="hint">{{ t('pages.httpMessage.rawHint') }}</span>
          </span>
        </div>
      </template>
      <el-input
        v-model="rawInput"
        type="textarea"
        class="mono"
        :rows="8"
        resize="none"
        :placeholder="t('pages.httpMessage.rawPlaceholder')"
      />
    </el-card>

    <template v-if="hasResult">
      <el-card shadow="never" class="panel">
        <template #header>
          <div class="card-header">
            <span class="card-title">
              {{ parsed.kind === 'request' ? t('pages.httpMessage.startLineRequest') : t('pages.httpMessage.startLineResponse') }}
            </span>
            <span class="card-actions">
              <el-button size="small" text :icon="CopyDocument" @click="copyText(parsed.startLine, t('pages.httpMessage.startLineRequest'))">{{ t('pages.httpMessage.copy') }}</el-button>
            </span>
          </div>
        </template>
        <div class="start-line mono selectable">{{ parsed.startLine }}</div>
        <div v-if="parsed.kind === 'request'" class="start-facts">
          <div class="fact">
            <span class="fact-label">{{ t('pages.httpMessage.factMethod') }}</span>
            <span class="fact-value mono">{{ parsed.method }}</span>
          </div>
          <div class="fact">
            <span class="fact-label">{{ t('pages.httpMessage.factPath') }}</span>
            <span class="fact-value mono">{{ parsed.path }}</span>
          </div>
          <div class="fact">
            <span class="fact-label">{{ t('pages.httpMessage.factHost') }}</span>
            <span class="fact-value mono">{{ headerValue(parsed.headers, 'host') || '—' }}</span>
          </div>
        </div>
        <div v-else-if="parsed.kind === 'response'" class="start-facts">
          <div class="fact">
            <span class="fact-label">{{ t('pages.httpMessage.factStatusCode') }}</span>
            <el-tag size="small" :type="statusTone(parsed.statusCode)" effect="plain">
              {{ parsed.statusCode }}
            </el-tag>
          </div>
          <div class="fact">
            <span class="fact-label">{{ t('pages.httpMessage.factReason') }}</span>
            <span class="fact-value">{{ parsed.statusText || '—' }}</span>
          </div>
        </div>
      </el-card>

      <el-card shadow="never" class="panel headers-panel">
        <template #header>
          <div class="card-header">
            <span class="card-title">{{ t('pages.httpMessage.headersTitle', { count: filteredHeaders.length }) }}</span>
            <span class="card-actions">
              <el-input
                v-model="headerKeyword"
                class="search"
                size="small"
                :placeholder="t('pages.httpMessage.filterPlaceholder')"
                clearable
              />
              <el-button size="small" text :icon="CopyDocument" @click="copyText(allHeadersText, t('pages.httpMessage.headersTitle', { count: parsed.headers.length }))">
                {{ t('pages.httpMessage.copyAll') }}
              </el-button>
            </span>
          </div>
        </template>
        <el-empty v-if="!filteredHeaders.length" :description="t('pages.httpMessage.noMatchedHeaders')" :image-size="64" />
        <div v-else class="headers yd-zebra">
          <div
            v-for="(header, index) in filteredHeaders"
            :key="`${header.name}-${index}`"
            class="header-row"
            :title="t('pages.httpMessage.clickToCopyHeader', { name: header.name })"
            @click="copyText(headerLine(header.name, header.value), header.name)"
          >
            <span class="header-name mono">{{ header.name }}</span>
            <span class="header-value mono">{{ header.value }}</span>
          </div>
        </div>
      </el-card>

      <el-card v-if="parsed.body" shadow="never" class="panel body-panel">
        <template #header>
          <div class="card-header">
            <span class="card-title">{{ t('pages.httpMessage.body') }}</span>
            <span class="card-actions">
              <el-tag v-if="bodyContentType" size="small" effect="plain mono">
                {{ bodyContentType }}
              </el-tag>
              <el-tag v-if="parsed.dechunked" size="small" type="warning" effect="plain">
                {{ t('pages.httpMessage.dechunked') }}
              </el-tag>
              <el-button size="small" text :icon="CopyDocument" @click="copyText(parsed.body, t('pages.httpMessage.body'))">{{ t('pages.httpMessage.copyRaw') }}</el-button>
              <el-button size="small" text :icon="CopyDocument" @click="copyText(prettyBody, t('pages.httpMessage.body'))">
                {{ t('pages.httpMessage.copyPretty') }}
              </el-button>
            </span>
          </div>
        </template>
        <CodeEditor
          class="body-editor"
          :model-value="prettyBody"
          :language="bodyLanguage"
          readonly
          :line-numbers="true"
        />
      </el-card>

      <el-card v-if="curl" shadow="never" class="panel">
        <template #header>
          <div class="card-header">
            <span class="card-title">{{ t('pages.httpMessage.curlTitle') }}</span>
            <span class="card-actions">
              <el-button size="small" text :icon="CopyDocument" @click="copyText(curl, t('pages.httpMessage.curlTitle'))">{{ t('pages.httpMessage.copy') }}</el-button>
            </span>
          </div>
        </template>
        <pre class="curl mono selectable">{{ curl }}</pre>
        <div class="hint">
          {{ t('pages.httpMessage.curlHint') }}
        </div>
      </el-card>
    </template>
  </div>
</template>

<style scoped lang="scss">
/* 高度链：页面根 → body 面板（吃掉剩余高度）→ CodeEditor。
   🔴 根容器保留 overflow:auto —— 本页是「输入 + 起始行 + 头列表 + body + curl」
   多面板纵向堆叠，视口矮时装不下；宁可页面整体滚动，也不要把 body 面板挤成 2px。 */
.http-message {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
  overflow: auto;
}

.toolbar {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 10px 16px;
  }
}

.toolbar-row {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.note {
  flex-shrink: 0;
}

.input-card,
.panel {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 10px;
  }
}

/* 头部列表面板：内容多时内部滚动，不把 body 面板挤没 */
.headers-panel {
  :deep(.el-card__body) {
    min-height: 0;
    overflow: auto;
  }
}

/* body 面板：吃掉剩余高度，CodeEditor 撑满其内部 */
.body-panel {
  flex: 1 1 auto;
  /* 矮视口兜底：body 编辑器至少 200px 高，否则内容几乎不可见 */
  min-height: 220px;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
  }
}

.body-editor {
  flex: 1;
  min-height: 0;
}

.card-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
  min-height: 24px;
}

.card-title {
  font-weight: 600;
}

.card-actions {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.hint {
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-secondary);
}

.start-line {
  padding: 8px 12px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-primary);
  background-color: var(--el-fill-color-lighter);
  border-radius: 4px;
  word-break: break-all;
}

.start-facts {
  display: flex;
  gap: 24px;
  flex-wrap: wrap;
}

.fact {
  display: flex;
  align-items: center;
  gap: 8px;
}

.fact-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.fact-value {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-primary);
}

.search {
  width: 180px;
}

.headers {
  display: flex;
  flex-direction: column;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 4px;
  overflow: hidden;
}

.header-row {
  display: grid;
  grid-template-columns: minmax(140px, 220px) minmax(0, 1fr);
  gap: 12px;
  padding: 6px 12px;
  font-size: var(--yd-font-xs);
  cursor: pointer;
}

.header-name {
  color: var(--el-color-primary);
  word-break: break-all;
}

.header-value {
  color: var(--el-text-color-regular);
  word-break: break-all;
}

.curl {
  margin: 0;
  padding: 10px 12px;
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-regular);
  background-color: var(--el-fill-color-lighter);
  border-radius: 4px;
  white-space: pre-wrap;
  word-break: break-all;
}

.mono,
.mono :deep(.el-textarea__inner) {
  font-family: Consolas, monospace;
}
</style>
