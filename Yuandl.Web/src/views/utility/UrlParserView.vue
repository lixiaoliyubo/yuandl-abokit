<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import type { DropLoadOptions } from '@/directives/dropLoad'
import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi, isDomainAvailable } from '@/api/host'
import {
  DEFAULT_PORTS_UI,
  DEMO_URLS,
  SCHEME_HINT_KEYS,
  buildUrl,
  distinctKeys,
  duplicateKeys,
  parseUrl,
  pairsToQueryString,
  type BuildOptions,
  type QueryPair,
} from '@/utils/urlParser'
import { CopyDocument, Delete, DocumentCopy, FolderOpened, Plus, Sort } from '@element-plus/icons-vue'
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
const { t, locale } = useI18n()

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
const schemeHint = computed(() => {
  const key = SCHEME_HINT_KEYS[scheme.value]
  return key ? t(key) : ''
})
const dupKeys = computed(() => duplicateKeys(pairs.value))
const keys = computed(() => distinctKeys(pairs.value))
const defaultPort = computed(() => DEFAULT_PORTS_UI[scheme.value] ?? '')
/** 列表分隔符：中文用「、」，英文用 ", " */
const listSeparator = computed(() => (locale.value === 'en-US' ? ', ' : '、'))

/** 转换为消息。 */
function toMessage(cause: unknown): string {
  return formatHostError(cause)
}

/** 复制文本。 */
async function copyText(text: string, label?: string): Promise<void> {
  if (!text) {
    return
  }
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success(t('pages.urlParser.copied', { label: label ?? t('pages.urlParser.contentLabel') }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.urlParser.copyFailed', { msg: toMessage(cause) }))
  }
}

/* -------------------------------------------------------------------------- */
/* 输入动作                                                                     */
/* -------------------------------------------------------------------------- */

function loadDemo(value: string): void {
  input.value = value
  ElMessage.success(t('pages.urlParser.demoLoaded'))
}

/** 粘贴输入。 */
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
      ElMessage.info(t('pages.urlParser.clipboardEmpty'))
      return
    }
    input.value = text.trim().split(/\r?\n/)[0]
  } catch (cause: unknown) {
    ElMessage.error(t('pages.urlParser.readClipboardFailed', { msg: toMessage(cause) }))
  }
}

/** 打开文件。 */
async function openFile(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.urlParser.pickTitle'),
      filter: pickFilter.value,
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
    ElMessage.success(first ? t('pages.urlParser.loadedFromFile') : t('pages.urlParser.fileEmpty'))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.urlParser.openFailed', { msg: toMessage(cause) }))
  }
}

/** 清空全部。 */
function clearAll(): void {
  input.value = ''
}

/**
 * 原生「打开文件」对话框的过滤器。
 *
 * 🔴 `|` 是 vue-i18n 的复数分隔符 —— 词条里不能出现裸竖线，
 *    所以拆成「描述 / 通配符」四条词条，这里用 `join('|')` 拼回去。
 */
const pickFilter = computed(() =>
  [
    t('pages.urlParser.pickFilterText'),
    t('pages.urlParser.pickFilterTextPattern'),
    t('pages.urlParser.pickFilterAll'),
    t('pages.urlParser.pickFilterAllPattern'),
  ].join('|'),
)

const dropLoad = computed<DropLoadOptions>(() => ({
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
  hintKey: 'pages.urlParser.dropHint',
}))

/* -------------------------------------------------------------------------- */
/* 参数表操作                                                                   */
/* -------------------------------------------------------------------------- */

function addPair(): void {
  pairs.value.push({ key: '', value: '', enabled: true })
}

/** 移除键值对。 */
function removePair(index: number): void {
  pairs.value.splice(index, 1)
}

/** 清空键值对。 */
function clearPairs(): void {
  pairs.value = []
}

/** 切换全部。 */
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
/** 设置主机。 */
function setHost(value: string): void {
  host.value = value
}
</script>

<template>
  <div class="url-parser" v-drop-load="dropLoad">
    <el-card shadow="never" class="block">
      <div class="block-header">
        <span class="block-title">{{ t('pages.urlParser.rawUrl') }}</span>
        <span class="block-actions">
          <el-button size="small" text :icon="DocumentCopy" @click="pasteInput">{{ t('pages.urlParser.paste') }}</el-button>
          <el-button size="small" text :disabled="!fileBridgeAvailable" :icon="FolderOpened" @click="openFile">{{
            t('pages.urlParser.openFile')
          }}</el-button>
          <el-button size="small" text :disabled="!hasInput" :icon="Delete" @click="clearAll">{{ t('pages.urlParser.clear') }}</el-button>
        </span>
      </div>

      <el-input
        v-model="input"
        type="textarea"
        :rows="2"
        resize="none"
        :placeholder="t('pages.urlParser.inputPlaceholder')"
        class="url-input"
      />

      <div class="row">
        <span class="row-label">{{ t('pages.urlParser.demo') }}</span>
        <el-button v-for="demo in DEMO_URLS" :key="demo.labelKey" size="small" @click="loadDemo(demo.value)">
          {{ t(demo.labelKey) }}
        </el-button>
      </div>
    </el-card>

    <div class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.urlParser.structure') }}</span>
            <span class="pane-actions">
              <el-tag v-if="parsed.relative" size="small" type="warning" effect="plain">{{
                t('pages.urlParser.relativePath')
              }}</el-tag>
              <el-tag v-if="schemeHint" size="small" effect="plain">{{ schemeHint }}</el-tag>
            </span>
          </div>
        </template>

        <el-descriptions :column="1" border size="small" class="struct">
          <el-descriptions-item :label="t('pages.urlParser.scheme')">
            <div class="field-row">
              <el-input v-model="scheme" size="small" class="w-120" placeholder="https" />
              <el-button size="small" text @click="switchScheme('http')">http</el-button>
              <el-button size="small" text @click="switchScheme('https')">https</el-button>
              <el-button size="small" text @click="switchScheme('ws')">ws</el-button>
              <el-button size="small" text @click="switchScheme('wss')">wss</el-button>
            </div>
          </el-descriptions-item>

          <el-descriptions-item :label="t('pages.urlParser.account')">
            <div class="field-row">
              <el-input
                v-model="username"
                size="small"
                class="w-140"
                :placeholder="t('pages.urlParser.usernamePlaceholder')"
              />
              <el-input
                v-model="password"
                size="small"
                class="w-140"
                :placeholder="t('pages.urlParser.passwordPlaceholder')"
                show-password
              />
            </div>
          </el-descriptions-item>

          <el-descriptions-item :label="t('pages.urlParser.host')">
            <div class="field-row">
              <el-input v-model="host" size="small" class="flex-1" placeholder="example.com" />
              <el-button v-for="item in quickHosts" :key="item" size="small" text @click="setHost(item)">
                {{ item }}
              </el-button>
            </div>
          </el-descriptions-item>

          <el-descriptions-item :label="t('pages.urlParser.port')">
            <div class="field-row">
              <el-input
                v-model="port"
                size="small"
                class="w-120"
                :placeholder="
                  defaultPort
                    ? t('pages.urlParser.defaultPortPlaceholder', { port: defaultPort })
                    : t('pages.urlParser.portOptional')
                "
              />
              <el-tag v-if="port && defaultPort === port" size="small" type="info" effect="plain">{{
                t('pages.urlParser.defaultPortTag')
              }}</el-tag>
            </div>
          </el-descriptions-item>

          <el-descriptions-item :label="t('pages.urlParser.path')">
            <el-input v-model="path" size="small" placeholder="/api/v1/users" />
          </el-descriptions-item>

          <el-descriptions-item :label="t('pages.urlParser.hash')">
            <el-input v-model="hash" size="small" :placeholder="t('pages.urlParser.hashPlaceholder')" />
          </el-descriptions-item>
        </el-descriptions>

        <el-alert
          v-for="(note, index) in parsed.notes"
          :key="index"
          :title="t(note.key, note.params ?? {})"
          type="info"
          :closable="false"
          show-icon
          class="note-alert"
        />
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{
              t('pages.urlParser.queryTitle', {
                enabled: pairs.filter((p) => p.enabled).length,
                total: pairs.length,
              })
            }}</span>
            <span class="pane-actions">
              <el-button size="small" text :icon="Plus" @click="addPair">{{ t('pages.urlParser.add') }}</el-button>
              <el-button size="small" text :disabled="pairs.length === 0" :icon="Sort" @click="sortPairs">{{
                t('pages.urlParser.sortByName')
              }}</el-button>
              <el-button size="small" text :disabled="pairs.length === 0" :icon="Delete" @click="clearPairs">{{
                t('pages.urlParser.clear')
              }}</el-button>
            </span>
          </div>
        </template>

        <div class="tool-row">
          <el-checkbox :model-value="true" @change="toggleAll(true)">{{ t('pages.urlParser.enableAll') }}</el-checkbox>
          <el-checkbox :model-value="false" @change="toggleAll(false)">{{
            t('pages.urlParser.disableAll')
          }}</el-checkbox>
          <el-tag v-if="keys.length" size="small" effect="plain">{{
            t('pages.urlParser.distinctKeys', { count: keys.length })
          }}</el-tag>
          <el-tag v-if="dupKeys.length" size="small" type="warning" effect="plain">
            {{ t('pages.urlParser.duplicateKeys', { keys: dupKeys.join(listSeparator) }) }}
          </el-tag>
          <span class="spacer" />
          <el-checkbox v-model="options.encodeQuery" size="small">{{ t('pages.urlParser.encode') }}</el-checkbox>
          <el-checkbox v-model="options.bareEmptyValue" size="small">{{
            t('pages.urlParser.bareEmptyValue')
          }}</el-checkbox>
        </div>

        <el-empty v-if="pairs.length === 0" :description="t('pages.urlParser.noQueryParams')" :image-size="70" />
        <div v-else class="pair-list">
          <div v-for="(pair, index) in pairs" :key="index" class="pair-row">
            <el-checkbox v-model="pair.enabled" class="pair-enabled" />
            <el-input v-model="pair.key" size="small" class="pair-key" :placeholder="t('pages.urlParser.keyPlaceholder')" />
            <span class="pair-eq">=</span>
            <el-input
              v-model="pair.value"
              size="small"
              class="pair-value"
              :placeholder="t('pages.urlParser.valuePlaceholder')"
            />
            <el-button size="small" text :icon="CopyDocument" @click="copyText(pair.value, t('pages.urlParser.valuePlaceholder'))">{{
              t('pages.urlParser.copyValue')
            }}</el-button>
            <el-button size="small" text type="danger" :icon="Delete" @click="removePair(index)">{{
              t('pages.urlParser.remove')
            }}</el-button>
          </div>
        </div>

        <div class="query-preview">
          <span class="query-label">{{ t('pages.urlParser.queryLabel') }}</span>
          <code class="query-text">{{ pairsToQueryString(pairs) || t('pages.urlParser.emptyParen') }}</code>
        </div>
      </el-card>
    </div>

    <el-card shadow="never" class="block">
      <div class="block-header">
        <span class="block-title">{{ t('pages.urlParser.rebuildTitle') }}</span>
        <span class="block-actions">
          <el-checkbox v-model="options.encodePath" size="small">{{ t('pages.urlParser.encodePath') }}</el-checkbox>
          <el-button size="small" text :disabled="!built" :icon="CopyDocument" @click="copyText(built, 'URL')">{{
            t('pages.urlParser.copyUrl')
          }}</el-button>
        </span>
      </div>

      <div class="result-box">
        <code class="result-text">{{ built || t('pages.urlParser.noContent') }}</code>
      </div>

      <div v-if="rawBuilt !== built" class="compare">
        <span class="compare-label">{{ t('pages.urlParser.unencodedCompare') }}</span>
        <code class="compare-text">{{ rawBuilt }}</code>
      </div>

      <div class="hint">
        {{ t('pages.urlParser.hintIntro') }} <code>URL</code> {{ t('pages.urlParser.hintIntroAfter') }}
        {{ t('pages.urlParser.hintQueryBefore') }}<strong>{{ t('pages.urlParser.hintQueryStrong') }}</strong>{{
          t('pages.urlParser.hintQueryAfter')
        }}
        <code>tag=a&amp;tag=b</code>{{ t('pages.urlParser.hintQueryEnd') }}
        {{ t('pages.urlParser.hintToggle') }}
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
  font-size: var(--yd-font-xs);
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
    font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-xs);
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
    font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.query-text {
  flex: 1;
  min-width: 0;
  font-family: 'Cascadia Mono', Consolas, monospace;
  font-size: var(--yd-font-xs);
  word-break: break-all;
}

.result-box {
  padding: 10px 14px;
  background: var(--el-color-primary-light-9);
  border-radius: 6px;
}

.result-text {
  font-family: 'Cascadia Mono', Consolas, monospace;
  font-size: var(--yd-font-base);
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
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.compare-text {
  flex: 1;
  min-width: 0;
  font-family: 'Cascadia Mono', Consolas, monospace;
  font-size: var(--yd-font-xs);
  word-break: break-all;
  color: var(--el-text-color-regular);
}

.hint {
  font-size: var(--yd-font-xs);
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
