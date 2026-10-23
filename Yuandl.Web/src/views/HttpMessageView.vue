<script setup lang="ts">

import { computed, ref, watch } from 'vue'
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
const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))

function toMessage(cause: unknown): string {
  return cause instanceof Error ? cause.message : String(cause)
}

async function copyText(text: string, label = '内容'): Promise<void> {
  if (!text) {
    return
  }
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success(`${label}已复制`)
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${toMessage(cause)}`)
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

function loadRequestDemo(): void {
  rawInput.value = REQUEST_DEMO
}

function loadResponseDemo(): void {
  rawInput.value = RESPONSE_DEMO
}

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
    ElMessage.error(`粘贴失败：${toMessage(cause)}`)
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
        <el-button size="small" text @click="loadRequestDemo">请求示例</el-button>
        <el-button size="small" text @click="loadResponseDemo">响应示例</el-button>
        <el-button size="small" text @click="pasteRaw">粘贴</el-button>
        <el-button size="small" text @click="clearAll">清空</el-button>
        <template v-if="hasResult">
          <el-divider direction="vertical" />
          <el-tag size="small" :type="parsed.kind === 'request' ? 'primary' : 'success'" effect="plain">
            {{ parsed.kind === 'request' ? '请求' : parsed.kind === 'response' ? '响应' : '未知' }}
          </el-tag>
          <el-tag v-if="parsed.version" size="small" effect="plain">{{ parsed.version }}</el-tag>
          <el-tag v-if="parsed.method" size="small" type="warning" effect="plain">
            {{ parsed.method }}
          </el-tag>
          <el-tag v-if="parsed.statusCode" size="small" :type="statusTone(parsed.statusCode)" effect="plain">
            {{ parsed.statusCode }} {{ parsed.statusText }}
          </el-tag>
          <el-tag size="small" effect="plain">{{ parsed.headers.length }} 个头部</el-tag>
          <el-tag v-if="parsed.bodyBytes" size="small" effect="plain">
            body {{ parsed.bodyBytes }} 字节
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
      :title="note"
    />

    <el-card shadow="never" class="input-card">
      <template #header>
        <div class="card-header">
          <span class="card-title">原始报文</span>
          <span class="card-actions">
            <span class="hint">支持 CRLF/LF、头部折行、chunked</span>
          </span>
        </div>
      </template>
      <el-input
        v-model="rawInput"
        type="textarea"
        class="mono"
        :rows="8"
        resize="none"
        placeholder="粘贴 HTTP 原始报文，例如：
GET /api/users HTTP/1.1
Host: example.com
Accept: application/json

（空行之后是 body）"
      />
    </el-card>

    <template v-if="hasResult">
      <el-card shadow="never" class="panel">
        <template #header>
          <div class="card-header">
            <span class="card-title">
              {{ parsed.kind === 'request' ? '请求行' : '状态行' }}
            </span>
            <span class="card-actions">
              <el-button size="small" text @click="copyText(parsed.startLine, '首行')">复制</el-button>
            </span>
          </div>
        </template>
        <div class="start-line mono selectable">{{ parsed.startLine }}</div>
        <div v-if="parsed.kind === 'request'" class="start-facts">
          <div class="fact">
            <span class="fact-label">方法</span>
            <span class="fact-value mono">{{ parsed.method }}</span>
          </div>
          <div class="fact">
            <span class="fact-label">路径</span>
            <span class="fact-value mono">{{ parsed.path }}</span>
          </div>
          <div class="fact">
            <span class="fact-label">Host</span>
            <span class="fact-value mono">{{ headerValue(parsed.headers, 'host') || '—' }}</span>
          </div>
        </div>
        <div v-else-if="parsed.kind === 'response'" class="start-facts">
          <div class="fact">
            <span class="fact-label">状态码</span>
            <el-tag size="small" :type="statusTone(parsed.statusCode)" effect="plain">
              {{ parsed.statusCode }}
            </el-tag>
          </div>
          <div class="fact">
            <span class="fact-label">原因短语</span>
            <span class="fact-value">{{ parsed.statusText || '—' }}</span>
          </div>
        </div>
      </el-card>

      <el-card shadow="never" class="panel">
        <template #header>
          <div class="card-header">
            <span class="card-title">头部（{{ filteredHeaders.length }}）</span>
            <span class="card-actions">
              <el-input
                v-model="headerKeyword"
                class="search"
                size="small"
                placeholder="筛选头部"
                clearable
              />
              <el-button size="small" text @click="copyText(allHeadersText, '全部头部')">
                复制全部
              </el-button>
            </span>
          </div>
        </template>
        <el-empty v-if="!filteredHeaders.length" description="没有匹配的头部" :image-size="64" />
        <div v-else class="headers yd-zebra">
          <div
            v-for="(header, index) in filteredHeaders"
            :key="`${header.name}-${index}`"
            class="header-row"
            :title="`点击复制 ${header.name}`"
            @click="copyText(headerLine(header.name, header.value), header.name)"
          >
            <span class="header-name mono">{{ header.name }}</span>
            <span class="header-value mono">{{ header.value }}</span>
          </div>
        </div>
      </el-card>

      <el-card v-if="parsed.body" shadow="never" class="panel">
        <template #header>
          <div class="card-header">
            <span class="card-title">Body</span>
            <span class="card-actions">
              <el-tag v-if="bodyContentType" size="small" effect="plain mono">
                {{ bodyContentType }}
              </el-tag>
              <el-tag v-if="parsed.dechunked" size="small" type="warning" effect="plain">
                已解 chunked
              </el-tag>
              <el-button size="small" text @click="copyText(parsed.body, 'Body')">复制原始</el-button>
              <el-button size="small" text @click="copyText(prettyBody, '美化后的 Body')">
                复制美化
              </el-button>
            </span>
          </div>
        </template>
        <CodeEditor
          :model-value="prettyBody"
          :language="bodyLanguage"
          readonly
          :line-numbers="true"
        />
      </el-card>

      <el-card v-if="curl" shadow="never" class="panel">
        <template #header>
          <div class="card-header">
            <span class="card-title">curl 命令</span>
            <span class="card-actions">
              <el-button size="small" text @click="copyText(curl, 'curl 命令')">复制</el-button>
            </span>
          </div>
        </template>
        <pre class="curl mono selectable">{{ curl }}</pre>
        <div class="hint">
          已自动剔除 Host / Content-Length / Connection（curl 会自行处理）。
          URL 按报文里的 Host 与路径拼接，如与实际协议不符请手动改成 https。
        </div>
      </el-card>
    </template>
  </div>
</template>

<style scoped lang="scss">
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
  font-size: 12px;
  line-height: 1.6;
  color: var(--el-text-color-secondary);
}

.start-line {
  padding: 8px 12px;
  font-size: 13px;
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
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.fact-value {
  font-size: 12.5px;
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
  font-size: 12.5px;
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
  font-size: 12.5px;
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
