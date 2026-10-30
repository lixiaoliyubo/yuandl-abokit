<script setup lang="ts">
/**
 * OpenAPI → TS / axios 客户端（#53）。
 *
 * 左侧粘 spec，右侧直接出两段能落盘的代码：`types.ts`（组件类型 + 请求/响应载荷）
 * 与 `client.ts`（每个接口一个函数）。解析复用「OpenAPI 查看器」的 `parseOpenApi`，
 * 不写第二套 spec 解析器。
 */
import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import CodeEditor from '@/components/CodeEditor.vue'
import { hostApi } from '@/api/host'
import { formatHostError, isDomainAvailable } from '@/api/bridge'
import { DEMO_OPENAPI_YAML, parseOpenApi } from '@/utils/openapi'
import type { OpenApiDocument } from '@/utils/openapi'
import { DEFAULT_CLIENT_OPTIONS, generateClient } from '@/utils/openApiClient'
import { CopyDocument, Document, DocumentChecked, MagicStick } from '@element-plus/icons-vue'

defineOptions({ name: 'converters-openapi-client' })

const { t } = useI18n()

const hostAvailable = computed(() => isDomainAvailable('native'))

const source = ref('')
const doc = ref<OpenApiDocument | null>(null)
const parseError = ref('')
const activeTab = ref<'types' | 'client'>('types')

const options = ref({ ...DEFAULT_CLIENT_OPTIONS })

const result = computed(() => {
  if (!doc.value) {
    return null
  }

  return generateClient(doc.value, {
    ...options.value,
    baseUrl: options.value.baseUrl || doc.value.servers[0] || '',
  })
})

/** 解析 spec（失焦 / 点按钮时触发，不逐键解析避免大 spec 卡顿） */
function parseSpec(): void {
  parseError.value = ''
  doc.value = null

  const text = source.value.trim()
  if (!text) {
    return
  }

  try {
    doc.value = parseOpenApi(text)
    if (doc.value.operations.length === 0) {
      parseError.value = t('pages.openApiClient.noOperations')
    }
  } catch (error) {
    parseError.value = error instanceof Error ? error.message : String(error)
  }
}

/** 载入示例 */
function loadDemo(): void {
  source.value = DEMO_OPENAPI_YAML
  parseSpec()
}

/** 当前 tab 的代码 */
const currentCode = computed(() => {
  if (!result.value) {
    return ''
  }

  return activeTab.value === 'types' ? result.value.types : result.value.client
})

/** 统计 */
const stats = computed(() => result.value?.stats ?? null)

/** 命名冲突 / 跳过提示 */
const notes = computed(() => result.value?.notes ?? [])

/** 复制当前 tab */
async function copyCurrent(): Promise<void> {
  if (!currentCode.value) {
    return
  }

  try {
    await hostApi.native.copyText(currentCode.value)
    ElMessage.success(t('pages.openApiClient.copied'))
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

/** 保存当前 tab 到文件 */
async function saveCurrent(): Promise<void> {
  if (!currentCode.value) {
    return
  }

  if (!hostAvailable.value) {
    ElMessage.warning(t('pages.openApiClient.hostUnavailable'))
    return
  }

  const suggested = activeTab.value === 'types' ? 'types.ts' : 'client.ts'
  try {
    const picked = await hostApi.file.pickSave({
      title: t('pages.openApiClient.saveTitle'),
      fileName: suggested,
      filter: t('pages.openApiClient.filterTs'),
    })
    if (!picked?.path) {
      return
    }

    await hostApi.file.writeText(picked.path, currentCode.value)
    ElMessage.success(t('pages.openApiClient.saved', { path: picked.path }))
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

// 换 spec 后重新解析（只在改动停止后跑一次，避免大 spec 每键都解析）
let timer: ReturnType<typeof setTimeout> | null = null
watch(source, () => {
  if (timer) {
    clearTimeout(timer)
  }

  timer = setTimeout(() => parseSpec(), 400)
})
</script>

<template>
  <div class="page">
    <el-card shadow="never" class="header-card">
      <div class="toolbar">
        <span class="panel-title">{{ t('pages.openApiClient.title') }}</span>
        <span class="subtitle">{{ t('pages.openApiClient.subtitle') }}</span>
        <div class="toolbar-actions">
          <el-button size="small" :icon="Document" @click="loadDemo">{{ t('pages.openApiClient.demo') }}</el-button>
          <el-button size="small" type="primary" :icon="MagicStick" @click="parseSpec">
            {{ t('pages.openApiClient.generate') }}
          </el-button>
        </div>
      </div>
    </el-card>

    <div class="body">
      <!-- 左：spec 与选项 -->
      <div class="pane left">
        <div class="pane-head">
          <span class="pane-title">{{ t('pages.openApiClient.specTitle') }}</span>
          <el-tag v-if="doc" size="small" type="success" disable-transitions>
            {{ doc.title || 'spec' }} · v{{ doc.version }}
          </el-tag>
        </div>

        <div class="editor-box">
          <CodeEditor v-model="source" :language="null" :placeholder="t('pages.openApiClient.placeholder')" />
        </div>

        <div v-if="parseError" class="error-line">{{ parseError }}</div>

        <div class="options">
          <div class="option-row">
            <span class="option-label">{{ t('pages.openApiClient.optClient') }}</span>
            <el-radio-group v-model="options.client" size="small">
              <el-radio-button value="axios">axios</el-radio-button>
              <el-radio-button value="fetch">fetch</el-radio-button>
            </el-radio-group>
          </div>

          <div class="option-row">
            <span class="option-label">{{ t('pages.openApiClient.optBaseUrl') }}</span>
            <el-input
              v-model="options.baseUrl"
              size="small"
              class="option-input"
              :placeholder="doc?.servers[0] ?? t('pages.openApiClient.baseUrlPlaceholder')"
            />
          </div>

          <div class="option-row">
            <span class="option-label">{{ t('pages.openApiClient.optPrefix') }}</span>
            <el-input
              v-model="options.prefix"
              size="small"
              class="option-input narrow"
              :placeholder="t('pages.openApiClient.prefixPlaceholder')"
            />
          </div>

          <div class="option-row switches">
            <el-checkbox v-model="options.namedPayloads" size="small">
              {{ t('pages.openApiClient.optPayloads') }}
            </el-checkbox>
            <el-checkbox v-model="options.groupByTags" size="small">
              {{ t('pages.openApiClient.optGroup') }}
            </el-checkbox>
            <el-checkbox v-model="options.includeDeprecated" size="small">
              {{ t('pages.openApiClient.optDeprecated') }}
            </el-checkbox>
          </div>
        </div>
      </div>

      <!-- 右：生成结果 -->
      <div class="pane right">
        <div class="pane-head">
          <el-radio-group v-model="activeTab" size="small">
            <el-radio-button value="types">types.ts</el-radio-button>
            <el-radio-button value="client">client.ts</el-radio-button>
          </el-radio-group>

          <span v-if="stats" class="stat-line">
            {{ t('pages.openApiClient.statLine', {
              operations: stats.functions,
              interfaces: stats.interfaces,
              skipped: stats.skipped,
            }) }}
          </span>

          <div class="head-actions">
            <el-button size="small" :disabled="!currentCode" :icon="CopyDocument" @click="copyCurrent">
              {{ t('pages.openApiClient.copy') }}
            </el-button>
            <el-button size="small" type="primary" :disabled="!currentCode" :icon="DocumentChecked" @click="saveCurrent">
              {{ t('pages.openApiClient.save') }}
            </el-button>
          </div>
        </div>

        <div v-if="!currentCode" class="placeholder">
          <span>{{ t('pages.openApiClient.placeholderOutput') }}</span>
        </div>
        <template v-else>
          <div class="editor-box">
            <CodeEditor :model-value="currentCode" language="typescript" readonly />
          </div>
          <div v-if="notes.length > 0" class="notes">
            <span class="notes-title">{{ t('pages.openApiClient.notesTitle') }}</span>
            <span v-for="note in notes" :key="note" class="note mono">{{ note }}</span>
          </div>
        </template>
      </div>
    </div>
  </div>
</template>

<style scoped lang="scss">
.page {
  height: 100%;
  min-height: 0;
  display: flex;
  flex-direction: column;
  gap: var(--yd-space-3);
}

.header-card {
  flex: none;

  :deep(.el-card__body) {
    padding: var(--yd-space-3) var(--el-card-padding, 16px);
  }
}

.toolbar {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
}

.panel-title {
  font-weight: 600;
}

.subtitle {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.toolbar-actions {
  margin-left: auto;
  display: flex;
  gap: var(--yd-space-2);
}

.body {
  flex: 1;
  min-height: 0;
  display: grid;
  grid-template-columns: minmax(0, 1fr) minmax(0, 1fr);
  gap: var(--yd-space-3);
}

.pane {
  min-height: 0;
  min-width: 0;
  display: flex;
  flex-direction: column;
  gap: var(--yd-space-2);
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  padding: var(--yd-space-2) var(--yd-space-3) var(--yd-space-3);
  background: var(--el-bg-color);
}

.pane-head {
  flex: none;
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
}

.pane-title {
  font-weight: 600;
  font-size: var(--yd-font-sm);
}

.head-actions {
  margin-left: auto;
  display: flex;
  gap: var(--yd-space-2);
}

.stat-line {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.editor-box {
  flex: 1;
  min-height: 0;
  min-width: 0;
  display: flex;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  overflow: hidden;
}

.error-line {
  flex: none;
  font-size: var(--yd-font-xs);
  color: var(--el-color-danger);
}

.options {
  flex: none;
  display: flex;
  flex-direction: column;
  gap: var(--yd-space-2);
  padding-top: var(--yd-space-1);
  border-top: 1px solid var(--el-border-color-lighter);
}

.option-row {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);

  &.switches {
    flex-wrap: wrap;
    gap: var(--yd-space-3);
  }
}

.option-label {
  flex: none;
  width: 84px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.option-input {
  flex: 1;
  min-width: 0;

  &.narrow {
    max-width: 120px;
  }
}

.placeholder {
  flex: 1;
  display: flex;
  align-items: center;
  justify-content: center;
  color: var(--el-text-color-placeholder);
  font-size: var(--yd-font-xs);
  border: 1px dashed var(--el-border-color-lighter);
  border-radius: 6px;
}

.notes {
  flex: none;
  display: flex;
  flex-wrap: wrap;
  gap: var(--yd-space-2);
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.notes-title {
  color: var(--el-color-warning);
}

.note {
  color: var(--el-text-color-secondary);
}

.mono {
  font-family: var(--el-font-family-mono, monospace);
}

@media (max-width: 1180px) {
  .body {
    grid-template-columns: minmax(0, 1fr);
  }
}
</style>
