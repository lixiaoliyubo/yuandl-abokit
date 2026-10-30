<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import yaml from 'js-yaml'
import CodeEditor from '@/components/CodeEditor.vue'
import type { DropLoadOptions } from '@/directives/dropLoad'
import { hostApi, isDomainAvailable } from '@/api/host'
import {
  DEMO_OPENAPI_YAML,
  DEMO_SWAGGER_V2_JSON,
  describeSchema,
  parseOpenApi,
  sampleFromSchema,
  toCurl,
  type ApiOperation,
  type OpenApiDocument,
} from '@/utils/openapi'
import { useI18n } from 'vue-i18n'
import { CopyDocument, Delete, Document, Download, FolderOpened, MagicStick } from '@element-plus/icons-vue'

const { t } = useI18n()
defineOptions({ name: "dataformat-openapi" });

/**
 * OpenAPI / Swagger 解析
 * ----------------------------------------------------------------------------
 * 用途很单一：**把一份 spec 变成一张能查的接口清单**。
 * 所以这里不做"在线文档站"那种炫技渲染，只解决三个实际问题：
 *   1. 这服务到底有哪些接口（含已废弃的，标出来）；
 *   2. 每个接口要什么参数、返回什么结构（字段一层层能点开）；
 *   3. 想直接试一下 → 一键生成 cURL。
 *
 * v2 / v3 的差异全在 `utils/openapi.ts` 里归一（body 参数 → requestBody、
 * definitions → components、平铺 type → schema），本页只消费归一结果。
 */

const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const fileBridgeAvailable = computed(() => isDomainAvailable('file'))

const source = ref(DEMO_OPENAPI_YAML)
const doc = ref<OpenApiDocument | null>(null)
const errorText = ref('')

/** 解析（手动触发，因为大文档逐键解析有开销） */
function runParse(text = source.value): void {
  errorText.value = ''
  doc.value = null
  if (!text.trim()) {
    errorText.value = t('pages.openApi.needDoc')
    return
  }
  try {
    // 先按 JSON 试，失败再按 YAML 试 —— YAML 是 JSON 的超集，但 JSON.parse 更快也更严格
    let parsed: unknown
    const trimmed = text.trim()
    if (trimmed.startsWith('{') || trimmed.startsWith('[')) {
      parsed = JSON.parse(trimmed)
    } else {
      parsed = yaml.load(trimmed, { schema: yaml.CORE_SCHEMA })
    }
    doc.value = parseOpenApi(parsed)
    ElMessage.success(t('pages.openApi.parsed', { p0: doc.value.stats.operations }))
  } catch (cause: unknown) {
    errorText.value = formatHostError(cause)
  }
}

/* -------------------------------------------------------------------------- */
/* 筛选                                                                        */
/* -------------------------------------------------------------------------- */

const keyword = ref('')
const activeTag = ref('')
const onlyDeprecated = ref(false)
const hideDeprecated = ref(false)

const operations = computed<ApiOperation[]>(() => doc.value?.operations ?? [])

const filtered = computed(() => {
  const kw = keyword.value.trim().toLowerCase()
  return operations.value.filter((operation) => {
    if (activeTag.value && !operation.tags.includes(activeTag.value)) {
      return false
    }
    if (onlyDeprecated.value && !operation.deprecated) {
      return false
    }
    if (hideDeprecated.value && operation.deprecated) {
      return false
    }
    if (kw) {
      const haystack = `${operation.method} ${operation.path} ${operation.summary} ${operation.operationId ?? ''}`.toLowerCase()
      if (!haystack.includes(kw)) {
        return false
      }
    }
    return true
  })
})

/** 选中接口 */
const selectedKey = ref('')
const selected = computed<ApiOperation | null>(
  () => filtered.value.find((operation) => operation.key === selectedKey.value) ?? operations.value.find((operation) => operation.key === selectedKey.value) ?? null,
)

/** 选择操作。 */
function selectOperation(operation: ApiOperation): void {
  selectedKey.value = operation.key
}

/* -------------------------------------------------------------------------- */
/* 详情面板的 tab                                                               */
/* -------------------------------------------------------------------------- */

const DETAIL_TABS = [
  { value: 'params', label: t('pages.openApi.params') },
  { value: 'body', label: t('pages.openApi.requestBody') },
  { value: 'responses', label: t('pages.openApi.response') },
  { value: 'curl', label: 'cURL' },
] as const

const detailTab = ref<'params' | 'body' | 'responses' | 'curl'>('params')

const curlText = computed(() => {
  if (!selected.value || !doc.value) {
    return ''
  }
  return toCurl(doc.value, selected.value)
})

const bodySample = computed(() => {
  const body = selected.value?.requestBody
  if (!body) {
    return ''
  }
  return body.example ?? sampleFromSchema(body.schema)
})

/** 接口用到的鉴权方案名（未声明则继承全局） */
const effectiveSecurity = computed(() => {
  const operation = selected.value
  if (!operation) {
    return []
  }
  return operation.security.length > 0 ? operation.security : doc.value?.globalSecurity ?? []
})

/* -------------------------------------------------------------------------- */
/* 组件 schema 展开                                                             */
/* -------------------------------------------------------------------------- */

const schemaKeyword = ref('')
const componentNames = computed(() => Object.keys(doc.value?.components ?? {}))
const filteredComponents = computed(() => {
  const kw = schemaKeyword.value.trim().toLowerCase()
  return componentNames.value.filter((name) => !kw || name.toLowerCase().includes(kw))
})

const expandedSchema = ref('')
const expandedDetail = computed(() => {
  const schema = doc.value?.components[expandedSchema.value]
  if (!schema) {
    return null
  }
  return schema
})

/* -------------------------------------------------------------------------- */
/* 动作                                                                        */
/* -------------------------------------------------------------------------- */

function toMessage(cause: unknown): string {
  return formatHostError(cause)
}

/** 复制文本。 */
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
    ElMessage.success(t('pages.openApi.copiedSuffix', { p0: label }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.openApi.copyFailed', { p0: toMessage(cause) }))
  }
}

/** 加载示例。 */
function loadDemo(kind: 'v3' | 'v2'): void {
  source.value = kind === 'v3' ? DEMO_OPENAPI_YAML : DEMO_SWAGGER_V2_JSON
  runParse()
}

/** 清空全部。 */
function clearAll(): void {
  source.value = ''
  doc.value = null
  errorText.value = ''
  selectedKey.value = ''
  expandedSchema.value = ''
}

/** 打开文件。 */
async function openFile(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.openApi.selectDoc'),
      filter: t('pages.openApi.docFilter'),
    })
    if (picked.canceled || picked.paths.length === 0) {
      return
    }
    const read = await hostApi.file.readText(picked.paths[0])
    source.value = read.text
    runParse()
  } catch (cause: unknown) {
    ElMessage.error(t('pages.openApi.openFailed', { p0: toMessage(cause) }))
  }
}

const dropLoad: DropLoadOptions = {
  exts: ['.json', '.yaml', '.yml'],
  onLoad: (content) => {
    source.value = content
    runParse(content)
  },
  hintKey: 'pages.openApi.dropParse',
}

/** 导出接口清单为 Markdown（贴进 wiki 或 PR 描述） */
function exportMarkdown(): void {
  if (!doc.value) {
    return
  }
  const lines: string[] = [`# ${doc.value.title}`, '']
  if (doc.value.description) {
    lines.push(doc.value.description, '')
  }
  if (doc.value.servers.length > 0) {
    lines.push(t('pages.openApi.serverAddress', { p0: doc.value.servers.join('、') }), '')
  }
  for (const tag of doc.value.tags) {
    const group = doc.value.operations.filter((operation) => operation.tags.includes(tag))
    if (group.length === 0) {
      continue
    }
    lines.push(`## ${tag}`, '')
    for (const operation of group) {
      lines.push(`### \`${operation.method} ${operation.path}\`${operation.deprecated ? ` ${t('pages.openApi.deprecatedMark')}` : ''}`, '')
      if (operation.summary) {
        lines.push(operation.summary, '')
      }
      const params = operation.parameters.filter((param) => param.location !== 'body')
      if (params.length > 0) {
        lines.push(t('pages.openApi.mdParamHeader'), '|---|---|---|---|---|')
        for (const param of params) {
          lines.push(`| \`${param.name}\` | ${param.location} | ${param.required ? t('pages.openApi.yes') : t('pages.openApi.no')} | ${param.typeText} | ${param.description ?? ''} |`)
        }
        lines.push('')
      }
      if (operation.responses.length > 0) {
        lines.push(t('pages.openApi.mdRespHeader'), '|---|---|---|')
        for (const response of operation.responses) {
          lines.push(`| ${response.code} | ${response.description} | ${describeSchema(response.schema)} |`)
        }
        lines.push('')
      }
    }
  }
  void copyText(lines.join('\n'), t('pages.openApi.mdDocTitle'))
}

const METHOD_COLOR: Record<string, string> = {
  GET: 'var(--el-color-success)',
  POST: 'var(--el-color-primary)',
  PUT: 'var(--el-color-warning)',
  PATCH: 'var(--el-color-warning)',
  DELETE: 'var(--el-color-danger)',
  HEAD: 'var(--el-text-color-secondary)',
  OPTIONS: 'var(--el-text-color-secondary)',
  TRACE: 'var(--el-text-color-secondary)',
}

/** 返回方法颜色。 */
function methodColor(method: string): string {
  return METHOD_COLOR[method] ?? 'var(--el-text-color-regular)'
}

/** 状态码配色 */
function codeType(code: string): 'success' | 'warning' | 'danger' | 'info' {
  if (code.startsWith('2') || code === 'default') {
    return 'success'
  }
  if (code.startsWith('3')) {
    return 'info'
  }
  if (code.startsWith('4')) {
    return 'warning'
  }
  return 'danger'
}
</script>

<template>
  <div class="openapi">
    <el-card shadow="never" class="source-card">
      <template #header>
        <div class="pane-header">
          <span class="pane-title">{{ t('pages.openApi.docTitle') }}</span>
          <span class="pane-actions">
            <el-button size="small" text :icon="Document" @click="loadDemo('v3')">{{ t('pages.openApi.demoV3') }}</el-button>
            <el-button size="small" text :icon="Document" @click="loadDemo('v2')">{{ t('pages.openApi.demoV2') }}</el-button>
            <el-button size="small" text :disabled="!fileBridgeAvailable" :icon="FolderOpened" @click="openFile">{{ t('pages.openApi.openFile') }}</el-button>
            <el-button size="small" text :disabled="!doc" :icon="Download" @click="exportMarkdown">{{ t('pages.openApi.exportMarkdown') }}</el-button>
            <el-button size="small" text :icon="Delete" @click="clearAll">{{ t('pages.openApi.clear') }}</el-button>
            <el-button size="small" type="primary" :icon="MagicStick" @click="runParse()">{{ t('pages.openApi.parse') }}</el-button>
          </span>
        </div>
      </template>
      <CodeEditor v-model="source" v-drop-load="dropLoad" class="source-editor" :language="null" :placeholder="t('pages.openApi.sourcePlaceholder')" />
      <el-alert v-if="errorText" type="error" :closable="false" show-icon :title="errorText" />
    </el-card>

    <div v-if="doc" class="result">
      <el-card shadow="never" class="overview">
        <div class="overview-row">
          <div class="overview-main">
            <span class="api-title">{{ doc.title }}</span>
            <el-tag size="small" effect="plain">v{{ doc.version || '?' }}</el-tag>
            <span class="overview-meta">{{ doc.stats.operations }}{{ t('pages.openApi.operationCount') }}{{ t('pages.openApi.ops') }}</span>
            <el-tag v-if="doc.stats.deprecated > 0" size="small" type="warning" effect="plain">{{ doc.stats.deprecated }}{{ t('pages.openApi.deprecatedCount') }}{{ t('pages.openApi.deprecatedSuffix') }}</el-tag>
          </div>
          <div class="overview-servers">
            <el-tag v-for="server in doc.servers" :key="server" size="small" effect="plain" class="server-tag">{{ server }}</el-tag>
          </div>
        </div>

        <div v-if="doc.securitySchemes.length > 0" class="security-row">
          <span class="row-label">{{ t('pages.openApi.auth') }}</span>
          <el-tag v-for="scheme in doc.securitySchemes" :key="scheme.name" size="small" effect="plain">
            {{ scheme.name }} · {{ scheme.detail }}
          </el-tag>
        </div>

        <div v-if="doc.notes.length > 0" class="note-list">
          <div v-for="(note, index) in doc.notes" :key="index" class="note-line">{{ note }}</div>
        </div>
      </el-card>

      <div class="body">
        <el-card shadow="never" class="list-card">
          <template #header>
            <div class="pane-header">
              <span class="pane-title">{{ t('pages.openApi.endpoints') }}</span>
              <span class="pane-actions">
                <el-input v-model="keyword" size="small" class="w-180" :placeholder="t('pages.openApi.searchPlaceholder')" clearable />
                <el-checkbox v-model="hideDeprecated" size="small">{{ t('pages.openApi.hideDeprecated') }}</el-checkbox>
                <el-checkbox v-model="onlyDeprecated" size="small">{{ t('pages.openApi.onlyDeprecated') }}</el-checkbox>
              </span>
            </div>
          </template>

          <div class="tag-bar">
            <el-tag :effect="activeTag === '' ? 'dark' : 'plain'" size="small" class="tag-chip" @click="activeTag = ''">{{ t('pages.openApi.all') }} {{ operations.length }}</el-tag>
            <el-tag
              v-for="tag in doc.tags"
              :key="tag"
              :effect="activeTag === tag ? 'dark' : 'plain'"
              size="small"
              class="tag-chip"
              @click="activeTag = tag"
            >
              {{ tag }}
            </el-tag>
          </div>

          <div class="op-list yd-zebra">
            <div
              v-for="operation in filtered"
              :key="operation.key"
              class="op-item"
              :class="{ active: selectedKey === operation.key, deprecated: operation.deprecated }"
              @click="selectOperation(operation)"
            >
              <span class="op-method" :style="{ color: methodColor(operation.method) }">{{ operation.method }}</span>
              <span class="op-path" :title="operation.summary || operation.path">{{ operation.path }}</span>
              <el-tag v-if="operation.deprecated" size="small" type="warning" effect="plain">{{ t('pages.openApi.deprecated') }}</el-tag>
            </div>
            <div v-if="filtered.length === 0" class="op-empty">{{ t('pages.openApi.noMatch') }}</div>
          </div>
        </el-card>

        <el-card shadow="never" class="detail-card">
          <template #header>
            <div v-if="selected" class="detail-header">
              <span class="detail-method" :style="{ color: methodColor(selected.method) }">{{ selected.method }}</span>
              <span class="detail-path">{{ selected.path }}</span>
              <el-tag v-if="selected.deprecated" size="small" type="warning" effect="plain">{{ t('pages.openApi.deprecatedTag') }}</el-tag>
              <el-button size="small" text class="detail-copy" :icon="CopyDocument" @click="copyText(curlText, 'cURL')">{{ t('pages.openApi.copyCurl') }}</el-button>
            </div>
            <span v-else class="detail-placeholder">{{ t('pages.openApi.detailPlaceholder') }}</span>
          </template>

          <template v-if="selected">
            <div class="detail-summary">
              <div v-if="selected.summary" class="sum-title">{{ selected.summary }}</div>
              <div v-if="selected.description" class="sum-desc">{{ selected.description }}</div>
              <div class="sum-tags">
                <el-tag v-for="tag in selected.tags" :key="tag" size="small" effect="plain">{{ tag }}</el-tag>
                <span v-if="selected.operationId" class="sum-opid">operationId: {{ selected.operationId }}</span>
                <span v-if="effectiveSecurity.length > 0" class="sum-opid">{{ t('pages.openApi.authLabel') }}{{ effectiveSecurity.join(', ') }}</span>
              </div>
            </div>

            <div class="detail-tabs">
              <el-radio-group v-model="detailTab" size="small">
                <el-radio-button v-for="tab in DETAIL_TABS" :key="tab.value" :value="tab.value">
                  {{ tab.label }}
                  <template v-if="tab.value === 'params' && selected.parameters.length > 0">({{ selected.parameters.length }})</template>
                  <template v-if="tab.value === 'responses' && selected.responses.length > 0">({{ selected.responses.length }})</template>
                </el-radio-button>
              </el-radio-group>
            </div>

            <div class="detail-body">
              <template v-if="detailTab === 'params'">
                <el-table v-if="selected.parameters.length > 0" :data="selected.parameters" class="yd-zebra" size="small" stripe>
                  <el-table-column prop="name" :label="t('pages.openApi.colName')" width="160" show-overflow-tooltip>
                    <template #default="{ row }">
                      <code class="param-name">{{ row.name }}</code>
                      <span v-if="row.required" class="required-mark">*</span>
                    </template>
                  </el-table-column>
                  <el-table-column :label="t('pages.openApi.colLocation')" width="90" align="center">
                    <template #default="{ row }">
                      <el-tag size="small" effect="plain">{{ row.location }}</el-tag>
                    </template>
                  </el-table-column>
                  <el-table-column prop="typeText" :label="t('pages.openApi.colType')" min-width="180" show-overflow-tooltip />
                  <el-table-column :label="t('pages.openApi.colDescription')" min-width="200" show-overflow-tooltip>
                    <template #default="{ row }">
                      <span class="cell-desc">{{ row.description || row.example || '—' }}</span>
                    </template>
                  </el-table-column>
                </el-table>
                <el-empty v-else :description="t('pages.openApi.noParams')" :image-size="60" />
              </template>

              <template v-else-if="detailTab === 'body'">
                <template v-if="selected.requestBody">
                  <div class="body-meta">
                    <el-tag size="small" effect="plain">{{ selected.requestBody.mediaType ?? 'application/json' }}</el-tag>
                    <el-tag size="small" :type="selected.requestBody.required ? 'danger' : 'info'" effect="plain">
                      {{ selected.requestBody.required ? t('pages.openApi.required') : t('pages.openApi.optional') }}
                    </el-tag>
                    <span class="body-type">{{ describeSchema(selected.requestBody.schema) }}</span>
                  </div>
                  <div v-if="selected.requestBody.description" class="body-desc">{{ selected.requestBody.description }}</div>
                  <CodeEditor class="body-editor" :model-value="bodySample" :language="'json'" readonly />
                </template>
                <el-empty v-else :description="t('pages.openApi.noBody')" :image-size="60" />
              </template>

              <template v-else-if="detailTab === 'responses'">
                <div v-for="response in selected.responses" :key="response.code" class="response-item">
                  <div class="response-head">
                    <el-tag :type="codeType(response.code)" size="small" effect="plain">{{ response.code }}</el-tag>
                    <span class="response-desc">{{ response.description || '—' }}</span>
                    <span class="response-type">{{ describeSchema(response.schema) }}</span>
                  </div>
                  <CodeEditor v-if="response.example" class="response-editor" :model-value="response.example" :language="'json'" readonly />
                </div>
                <el-empty v-if="selected.responses.length === 0" :description="t('pages.openApi.noResponses')" :image-size="60" />
              </template>

              <template v-else>
                <CodeEditor class="curl-editor" :model-value="curlText" :language="null" readonly />
                <div class="curl-hint">{{ t('pages.openApi.placeholderLabel') }}               <code>{{ t('pages.openApi.typePlaceholder') }}</code>{{ t('pages.openApi.needRealValue') }}{{ t('pages.openApi.eg') }} <code>{id}</code>{{ t('pages.openApi.replaceBraces') }}
                </div>
              </template>
            </div>
          </template>

          <el-empty v-else :description="t('pages.openApi.pickEndpoint')" />
        </el-card>
      </div>

      <el-card v-if="componentNames.length > 0" shadow="never" class="schema-card">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.openApi.dataModels') }}{{ componentNames.length }}）</span>
            <el-input v-model="schemaKeyword" size="small" class="w-180" :placeholder="t('pages.openApi.searchModelPlaceholder')" clearable />
          </div>
        </template>
        <div class="schema-bar">
          <el-tag
            v-for="name in filteredComponents"
            :key="name"
            :effect="expandedSchema === name ? 'dark' : 'plain'"
            size="small"
            class="tag-chip"
            @click="expandedSchema = expandedSchema === name ? '' : name"
          >
            {{ name }}
          </el-tag>
        </div>
        <div v-if="expandedDetail" class="schema-detail">
          <div class="schema-summary">{{ describeSchema(expandedDetail) }}</div>
          <el-table v-if="expandedDetail.properties" :data="Object.entries(expandedDetail.properties).map(([key, value]) => ({ key, value }))" class="yd-zebra" size="small" stripe>
            <el-table-column prop="key" :label="t('pages.openApi.colField')" width="200" show-overflow-tooltip>
              <template #default="{ row }">
                <code class="param-name">{{ row.key }}</code>
                <span v-if="expandedDetail.required?.includes(row.key)" class="required-mark">*</span>
              </template>
            </el-table-column>
            <el-table-column :label="t('pages.openApi.colType')" min-width="200" show-overflow-tooltip>
              <template #default="{ row }">{{ describeSchema(row.value) }}</template>
            </el-table-column>
            <el-table-column :label="t('pages.openApi.colDescription')" min-width="220" show-overflow-tooltip>
              <template #default="{ row }">
                <span class="cell-desc">{{ row.value.description || '—' }}</span>
              </template>
            </el-table-column>
          </el-table>
        </div>
      </el-card>
    </div>

    <el-card v-else shadow="never" class="empty-card">
      <el-empty :description="t('pages.openApi.pasteThenParse')" />
      <div class="empty-hint">{{ t('pages.openApi.supportedNote') }}{{ t('pages.openApi.useApiClient') }}
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
/* 高度链：页面根 → 源卡 → 源码编辑器（吃掉源卡剩余高度）。
   .result 内的 .detail-card / .detail-body 已有 flex 链，滚动发生在 detail-body。 */
.openapi {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
  overflow: hidden;
}

.source-card {
  flex: 1;
  min-height: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 12px 16px;
  }
}

/* 源码编辑器：撑满源卡剩余高度（不再固定 200px） */
.source-editor {
  flex: 1;
  min-height: 0;
}

.pane-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
}

.pane-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
}

.pane-actions {
  display: flex;
  align-items: center;
  gap: 6px;
}

.w-180 {
  width: 180px;
}

.result {
  display: flex;
  flex-direction: column;
  gap: 12px;
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.overview {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 12px 16px;
  }
}

.overview-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.overview-main {
  display: flex;
  align-items: center;
  gap: 8px;
}

.api-title {
  font-size: var(--yd-font-base);
  font-weight: 600;
}

.overview-meta {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.overview-servers {
  display: flex;
  gap: 6px;
  margin-left: auto;
  flex-wrap: wrap;
}

.server-tag {
  font-family: var(--el-font-family-mono, monospace);
}

.security-row {
  display: flex;
  align-items: center;
  gap: 6px;
  flex-wrap: wrap;
}

.row-label {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.note-list {
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-secondary);
}

.note-line::before {
  content: '· ';
}

.body {
  display: grid;
  grid-template-columns: 360px 1fr;
  gap: 12px;
  min-height: 420px;
}

.list-card,
.detail-card {
  display: flex;
  flex-direction: column;
  min-height: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 8px;
    flex: 1;
    min-height: 0;
    padding: 10px 12px;
  }
}

.tag-bar {
  display: flex;
  gap: 6px;
  flex-wrap: wrap;
  flex-shrink: 0;
}

.tag-chip {
  cursor: pointer;
}

.op-list {
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.op-item {
  display: grid;
  grid-template-columns: 56px 1fr auto;
  gap: 8px;
  align-items: center;
  padding: 6px 8px;
  font-size: var(--yd-font-xs);
  border-radius: 4px;
  cursor: pointer;

  &:hover {
    background: var(--el-fill-color-light);
  }

  &.active {
    background: var(--el-color-primary-light-9);
  }

  &.deprecated .op-path {
    text-decoration: line-through;
    opacity: 0.65;
  }
}

.op-method {
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--yd-font-xs);
  font-weight: 700;
}

.op-path {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.op-empty {
  padding: 24px 0;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
  text-align: center;
}

.detail-header {
  display: flex;
  align-items: center;
  gap: 8px;
}

.detail-method {
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--yd-font-xs);
  font-weight: 700;
}

.detail-path {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--yd-font-xs);
  text-overflow: ellipsis;
  white-space: nowrap;
}

.detail-summary {
  display: flex;
  flex-direction: column;
  gap: 4px;
  flex-shrink: 0;
}

.sum-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
}

.sum-desc {
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-secondary);
  white-space: pre-wrap;
}

.sum-tags {
  display: flex;
  align-items: center;
  gap: 6px;
  flex-wrap: wrap;
}

.sum-opid {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
}

.detail-tabs {
  flex-shrink: 0;
}

.detail-body {
  display: flex;
  flex-direction: column;
  gap: 8px;
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.param-name {
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--yd-font-xs);
}

.required-mark {
  margin-left: 2px;
  color: var(--el-color-danger);
}

.cell-desc {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.body-meta {
  display: flex;
  align-items: center;
  gap: 6px;
  flex-wrap: wrap;
}

.body-type {
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.body-desc {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.body-editor {
  height: 260px;
}

.response-item {
  display: flex;
  flex-direction: column;
  gap: 6px;
  padding-bottom: 8px;
  border-bottom: 1px solid var(--el-border-color-lighter);

  &:last-child {
    border-bottom: none;
  }
}

.response-head {
  display: flex;
  align-items: center;
  gap: 8px;
}

.response-desc {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-regular);
  text-overflow: ellipsis;
  white-space: nowrap;
}

.response-type {
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.response-editor {
  height: 160px;
}

.curl-editor {
  height: 240px;
}

.curl-hint {
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-placeholder);
}

.schema-card {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 10px 12px;
  }
}

.schema-bar {
  display: flex;
  gap: 6px;
  flex-wrap: wrap;
}

.schema-detail {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.schema-summary {
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.empty-card {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
    gap: 8px;
    flex: 1;
    min-height: 0;
  }
}

.empty-hint {
  max-width: 560px;
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-placeholder);
  text-align: center;
}
</style>
