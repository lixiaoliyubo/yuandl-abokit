<script setup lang="ts">

import type { DropLoadOptions } from '@/directives/dropLoad'
import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import {
  DEFAULT_PORTS_UI,
  DEMO_URLS,
  SCHEME_HINTS,
  buildUrl,
  distinctKeys,
  duplicateKeys,
  parseUrl,
  pairsToQueryString,
  type BuildOptions,
  type QueryPair,
} from '@/utils/urlParser'
defineOptions({ name: "utility-url-parser" });

/**
 * URL 解析与构建器
 * ----------------------------------------------------------------------------
 * 与「URL 编码/解码」的区别：那个只管 `encodeURIComponent` 来回，本页管**结构**。
 *
 * 三块：
 *   1. **结构表**：协议 / 账号 / 主机 / 端口 / 路径 / 锚点 逐段可改，改完即时重拼；
 *   2. **查询参数表**：有序键值对，支持增删、启用开关（试参数时不用删）、值编辑；
 *   3. **重拼结果**：实时显示规范化后的 URL，一键复制；编码开关可对比「编码前/后」。
 *
 * 解析走 `utils/urlParser.ts` 的宽松正则（缺协议、含中文都能拆），
 * 同时用原生 `URL` 复核并给出提示（notes），两类信息都在页面里可见。
 */

const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const fileBridgeAvailable = computed(() => isDomainAvailable('file'))

const input = ref('')
const parsed = computed(() => parseUrl(input.value))

/** 结构表的可编辑副本：解析结果变化时同步过来，用户编辑后以此为准 */
const scheme = ref('')
const username = ref('')
const password = ref('')
const host = ref('')
const port = ref('')
const path = ref('')
const hash = ref('')

const options = ref<BuildOptions>({ encodePath: true, encodeQuery: true, bareEmptyValue: true })

const pairs = ref<QueryPair[]>([])

/** 解析结果 → 编辑态。用 watch 而不是 computed，让用户能直接改 */
watch(
  parsed,
  (value) => {
    scheme.value = value.scheme
    username.value = value.username
    password.value = value.password
    host.value = value.host
    port.value = value.port
    path.value = value.path
    hash.value = value.hash
    pairs.value = value.query.map((pair) => ({ ...pair }))
  },
  { immediate: true },
)

const built = computed(() =>
  buildUrl(
    {
      scheme: scheme.value,
      username: username.value,
      password: password.value,
      host: host.value,
      port: port.value,
      path: path.value,
      query: pairs.value,
      hash: hash.value,
      relative: parsed.value.relative,
    },
    options.value,
  ),
)

/** 关闭编码后的对比结果 —— 用来直观看出哪些字符被编码了 */
const rawBuilt = computed(() =>
  buildUrl(
    {
      scheme: scheme.value,
      username: username.value,
      password: password.value,
      host: host.value,
      port: port.value,
      path: path.value,
      query: pairs.value,
      hash: hash.value,
      relative: parsed.value.relative,
    },
    { encodePath: false, encodeQuery: false, bareEmptyValue: options.value.bareEmptyValue },
  ),
)

const hasInput = computed(() => input.value.trim().length > 0)
const schemeHint = computed(() => SCHEME_HINTS[scheme.value] ?? '')
const dupKeys = computed(() => duplicateKeys(pairs.value))
const keys = computed(() => distinctKeys(pairs.value))
const defaultPort = computed(() => DEFAULT_PORTS_UI[scheme.value] ?? '')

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

/* -------------------------------------------------------------------------- */
/* 输入动作                                                                     */
/* -------------------------------------------------------------------------- */

function loadDemo(value: string): void {
  input.value = value
  ElMessage.success('已载入示例')
}

async function pasteInput(): Promise<void> {
  try {
    let text = ''
    if (nativeBridgeAvailable.value) {
      const clip = await hostApi.native.readClipboardText()
      text = clip.text ?? ''
    } else {
      text = await navigator.clipboard.readText()
    }
    if (!text.trim()) {
      ElMessage.info('剪贴板里没有文本')
      return
    }
    input.value = text.trim().split(/\r?\n/)[0]
  } catch (cause: unknown) {
    ElMessage.error(`读取剪贴板失败：${toMessage(cause)}`)
  }
}

async function openFile(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: '选择含 URL 的文件',
      filter: '文本文件 (*.txt;*.log;*.json;*.csv;*.md)|*.txt;*.log;*.json;*.csv;*.md|所有文件 (*.*)|*.*',
    })
    if (picked.canceled || picked.paths.length === 0) {
      return
    }
    const read = await hostApi.file.readText(picked.paths[0])
    // 文件里通常一行一个 URL，取第一行有效内容
    const first = read.text
      .split(/\r?\n/)
      .map((line) => line.trim())
      .find((line) => line.length > 0)
    input.value = first ?? ''
    ElMessage.success(first ? '已载入文件中的第一条 URL' : '文件里没有可用内容')
  } catch (cause: unknown) {
    ElMessage.error(`打开文件失败：${toMessage(cause)}`)
  }
}

function clearAll(): void {
  input.value = ''
}

const dropLoad: DropLoadOptions = {
  exts: ['.txt', '.log', '.json', '.csv', '.md', '.http'],
  onLoad: (content) => {
    const first = content
      .split(/\r?\n/)
      .map((line) => line.trim())
      .find((line) => line.length > 0)
    if (first) {
      input.value = first
    }
  },
  hint: '松开载入文件中的 URL',
}

/* -------------------------------------------------------------------------- */
/* 参数表操作                                                                   */
/* -------------------------------------------------------------------------- */

function addPair(): void {
  pairs.value.push({ key: '', value: '', enabled: true })
}

function removePair(index: number): void {
  pairs.value.splice(index, 1)
}

function clearPairs(): void {
  pairs.value = []
}

function toggleAll(enabled: boolean): void {
  for (const pair of pairs.value) {
    pair.enabled = enabled
  }
}

/** 把 query 按 key 排序（方便对比两段 URL 的参数差异） */
function sortPairs(): void {
  pairs.value = [...pairs.value].sort((a, b) => (a.key < b.key ? -1 : a.key > b.key ? 1 : 0))
}

/** 快速把 host 换成同域名的常用变体（http/https、本地/线上），调试时高频 */
function switchScheme(target: string): void {
  scheme.value = target
  if (port.value && port.value === defaultPort.value) {
    port.value = ''
  }
}

const quickHosts = ['localhost', '127.0.0.1']
function setHost(value: string): void {
  host.value = value
}
</script>

<template>
  <div class="url-parser" v-drop-load="dropLoad">
    <el-card shadow="never" class="block">
      <div class="block-header">
        <span class="block-title">原始 URL</span>
        <span class="block-actions">
          <el-button size="small" text @click="pasteInput">粘贴</el-button>
          <el-button size="small" text :disabled="!fileBridgeAvailable" @click="openFile">打开文件</el-button>
          <el-button size="small" text :disabled="!hasInput" @click="clearAll">清空</el-button>
        </span>
      </div>

      <el-input
        v-model="input"
        type="textarea"
        :rows="2"
        resize="none"
        placeholder="粘贴任意形态的 URL：带中文、缺协议、含账号密码都可以"
        class="url-input"
      />

      <div class="row">
        <span class="row-label">示例</span>
        <el-button v-for="demo in DEMO_URLS" :key="demo.label" size="small" @click="loadDemo(demo.value)">
          {{ demo.label }}
        </el-button>
      </div>
    </el-card>

    <div class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">结构</span>
            <span class="pane-actions">
              <el-tag v-if="parsed.relative" size="small" type="warning" effect="plain">相对路径</el-tag>
              <el-tag v-if="schemeHint" size="small" effect="plain">{{ schemeHint }}</el-tag>
            </span>
          </div>
        </template>

        <el-descriptions :column="1" border size="small" class="struct">
          <el-descriptions-item label="协议">
            <div class="field-row">
              <el-input v-model="scheme" size="small" class="w-120" placeholder="https" />
              <el-button size="small" text @click="switchScheme('http')">http</el-button>
              <el-button size="small" text @click="switchScheme('https')">https</el-button>
              <el-button size="small" text @click="switchScheme('ws')">ws</el-button>
              <el-button size="small" text @click="switchScheme('wss')">wss</el-button>
            </div>
          </el-descriptions-item>

          <el-descriptions-item label="账号">
            <div class="field-row">
              <el-input v-model="username" size="small" class="w-140" placeholder="用户名（可空）" />
              <el-input v-model="password" size="small" class="w-140" placeholder="密码（可空）" show-password />
            </div>
          </el-descriptions-item>

          <el-descriptions-item label="主机">
            <div class="field-row">
              <el-input v-model="host" size="small" class="flex-1" placeholder="example.com" />
              <el-button v-for="item in quickHosts" :key="item" size="small" text @click="setHost(item)">
                {{ item }}
              </el-button>
            </div>
          </el-descriptions-item>

          <el-descriptions-item label="端口">
            <div class="field-row">
              <el-input v-model="port" size="small" class="w-120" :placeholder="defaultPort ? `默认 ${defaultPort}` : '可空'" />
              <el-tag v-if="port && defaultPort === port" size="small" type="info" effect="plain">默认端口，可省略</el-tag>
            </div>
          </el-descriptions-item>

          <el-descriptions-item label="路径">
            <el-input v-model="path" size="small" placeholder="/api/v1/users" />
          </el-descriptions-item>

          <el-descriptions-item label="锚点">
            <el-input v-model="hash" size="small" placeholder="（# 之后的部分）" />
          </el-descriptions-item>
        </el-descriptions>

        <el-alert
          v-for="(note, index) in parsed.notes"
          :key="index"
          :title="note"
          type="info"
          :closable="false"
          show-icon
          class="note-alert"
        />
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">查询参数（{{ pairs.filter((p) => p.enabled).length }} / {{ pairs.length }} 启用）</span>
            <span class="pane-actions">
              <el-button size="small" text @click="addPair">添加</el-button>
              <el-button size="small" text :disabled="pairs.length === 0" @click="sortPairs">按名排序</el-button>
              <el-button size="small" text :disabled="pairs.length === 0" @click="clearPairs">清空</el-button>
            </span>
          </div>
        </template>

        <div class="tool-row">
          <el-checkbox :model-value="true" @change="toggleAll(true)">全启用</el-checkbox>
          <el-checkbox :model-value="false" @change="toggleAll(false)">全禁用</el-checkbox>
          <el-tag v-if="keys.length" size="small" effect="plain">{{ keys.length }} 个不同键</el-tag>
          <el-tag v-if="dupKeys.length" size="small" type="warning" effect="plain">
            重复键：{{ dupKeys.join('、') }}
          </el-tag>
          <span class="spacer" />
          <el-checkbox v-model="options.encodeQuery" size="small">编码</el-checkbox>
          <el-checkbox v-model="options.bareEmptyValue" size="small">空值输出裸键</el-checkbox>
        </div>

        <el-empty v-if="pairs.length === 0" description="没有查询参数" :image-size="70" />
        <div v-else class="pair-list">
          <div v-for="(pair, index) in pairs" :key="index" class="pair-row">
            <el-checkbox v-model="pair.enabled" class="pair-enabled" />
            <el-input v-model="pair.key" size="small" class="pair-key" placeholder="键" />
            <span class="pair-eq">=</span>
            <el-input v-model="pair.value" size="small" class="pair-value" placeholder="值" />
            <el-button size="small" text @click="copyText(pair.value, '值')">复制值</el-button>
            <el-button size="small" text type="danger" @click="removePair(index)">删除</el-button>
          </div>
        </div>

        <div class="query-preview">
          <span class="query-label">query 串</span>
          <code class="query-text">{{ pairsToQueryString(pairs) || '（空）' }}</code>
        </div>
      </el-card>
    </div>

    <el-card shadow="never" class="block">
      <div class="block-header">
        <span class="block-title">重拼结果</span>
        <span class="block-actions">
          <el-checkbox v-model="options.encodePath" size="small">编码路径</el-checkbox>
          <el-button size="small" text :disabled="!built" @click="copyText(built, 'URL')">复制 URL</el-button>
        </span>
      </div>

      <div class="result-box">
        <code class="result-text">{{ built || '（无内容）' }}</code>
      </div>

      <div v-if="rawBuilt !== built" class="compare">
        <span class="compare-label">未编码对比</span>
        <code class="compare-text">{{ rawBuilt }}</code>
      </div>

      <div class="hint">
        解析用宽松正则（缺协议自动补 http、中文原样展示），结构由原生 <code>URL</code> 复核。
        query 按<strong>有序键值对</strong>保存，重复键（如 <code>tag=a&amp;tag=b</code>）不会被合并 —— 它们在服务端是两条独立记录。
        取消勾选某行的「启用」可以临时去掉参数试效果，不用删。
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.url-parser {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
  overflow: auto;
}

.block {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 10px;
    padding: 14px 16px;
  }
}

.block-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
}

.block-title {
  font-size: 13px;
  font-weight: 600;
}

.block-actions {
  display: flex;
  align-items: center;
  gap: 6px;
}

.url-input {
  :deep(textarea) {
    font-family: 'Cascadia Mono', Consolas, monospace;
    font-size: 13px;
    line-height: 1.6;
  }
}

.row {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;

  :deep(.el-button + .el-button) {
    margin-left: 0;
  }
}

.row-label {
  font-size: 13px;
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.panes {
  display: grid;
  grid-template-columns: minmax(0, 1fr) minmax(0, 1.1fr);
  gap: 12px;
  flex-shrink: 0;
}

.pane {
  display: flex;
  flex-direction: column;
  min-height: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 10px;
    padding: 12px;
  }
}

.pane-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  flex-wrap: wrap;
}

.pane-title {
  font-size: 13px;
  font-weight: 600;
}

.pane-actions {
  display: flex;
  align-items: center;
  gap: 4px;
}

.struct {
  :deep(.el-descriptions__label) {
    width: 62px;
  }
}

.field-row {
  display: flex;
  align-items: center;
  gap: 6px;
  flex-wrap: wrap;

  :deep(.el-button + .el-button) {
    margin-left: 0;
  }
}

.w-120 {
  width: 120px;
}

.w-140 {
  width: 140px;
}

.flex-1 {
  flex: 1;
  min-width: 160px;
}

.note-alert {
  padding: 4px 10px;

  :deep(.el-alert__title) {
    font-size: 12px;
  }
}

.tool-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.spacer {
  flex: 1;
}

.pair-list {
  display: flex;
  flex-direction: column;
  gap: 6px;
  max-height: 320px;
  overflow: auto;
}

.pair-row {
  display: flex;
  align-items: center;
  gap: 6px;
}

.pair-enabled {
  flex-shrink: 0;
  margin-right: 0;
}

.pair-key {
  width: 30%;
  min-width: 96px;
}

.pair-value {
  flex: 1;
  min-width: 120px;
}

.pair-eq {
  color: var(--el-text-color-placeholder);
}

.query-preview {
  display: flex;
  align-items: baseline;
  gap: 8px;
  padding: 8px 10px;
  background: var(--el-fill-color-light);
  border-radius: 6px;
}

.query-label {
  flex-shrink: 0;
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.query-text {
  flex: 1;
  min-width: 0;
  font-family: 'Cascadia Mono', Consolas, monospace;
  font-size: 12px;
  word-break: break-all;
}

.result-box {
  padding: 10px 14px;
  background: var(--el-color-primary-light-9);
  border-radius: 6px;
}

.result-text {
  font-family: 'Cascadia Mono', Consolas, monospace;
  font-size: 14px;
  word-break: break-all;
  user-select: text;
}

.compare {
  display: flex;
  align-items: baseline;
  gap: 8px;
}

.compare-label {
  flex-shrink: 0;
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.compare-text {
  flex: 1;
  min-width: 0;
  font-family: 'Cascadia Mono', Consolas, monospace;
  font-size: 12px;
  word-break: break-all;
  color: var(--el-text-color-regular);
}

.hint {
  font-size: 12px;
  line-height: 1.7;
  color: var(--el-text-color-secondary);

  code {
    padding: 1px 4px;
    font-family: 'Cascadia Mono', Consolas, monospace;
    background: var(--el-fill-color);
    border-radius: 3px;
  }
}
</style>
