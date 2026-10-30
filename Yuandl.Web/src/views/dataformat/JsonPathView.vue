<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import type { DropLoadOptions } from '@/directives/dropLoad'
import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import CodeEditor from '@/components/CodeEditor.vue'
import { hostApi, isDomainAvailable } from '@/api/host'
import {
  JSONPATH_DEMO_JSON,
  JSONPATH_SAMPLES,
  formatHitValue,
  queryJsonPath,
  valueKind,
  type JsonPathHit,
} from '@/utils/jsonPath'
import { CopyDocument, Delete, Document, DocumentCopy, FolderOpened } from '@element-plus/icons-vue'
defineOptions({ name: "dataformat-json-path" });

/**
 * JSONPath 查询
 * ----------------------------------------------------------------------------
 * 左：JSON（CodeEditor，高亮 + 行号），右上：表达式 + 常用表达式速查，
 * 下：命中结果列表（值 + 出处路径，逐条可复制）。
 *
 * 交互取舍：
 *   · **输入即查询**（不做"点查询"按钮）—— 改一个字符就能看到结果变化，
 *     这才是查 JSON 时真正想要的反馈速度；
 *   · 表达式非法时**保留上一次结果**不清空，只在下面提示错误，
 *     避免打一半就闪成空白；
 *   · 结果只在**点行时**展示详情，不预先渲染全部大对象（1000 条命中也不会卡）。
 *
 * 🔴 界面文案全部走 vue-i18n（词条在 `src/locales/pages/jsonPath.ts`）；
 *    示例 JSON 是**数据**，不翻译。
 */

const { t } = useI18n()

/** 输入框占位符里的示例 JSON —— 是数据，不进词条表 */
const JSONPATH_PLACEHOLDER_EXAMPLE = '{"data":{"items":[{"name":"张三","price":120}]}}'

const input = ref('')
const expression = ref('$..price')

const hits = ref<JsonPathHit[]>([])
const error = ref('')
const selectedIndex = ref(-1)

const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const fileBridgeAvailable = computed(() => isDomainAvailable('file'))
const hasInput = computed(() => input.value.trim().length > 0)

/** 输入框占位符：提示文案走词条，示例 JSON 是数据（作为具名参数插值） */
const inputPlaceholder = computed(() =>
  t('pages.jsonPath.inputPlaceholder', { example: JSONPATH_PLACEHOLDER_EXAMPLE }),
)

/** 解析 + 查询（输入、表达式任一变化即重算） */
function runQuery(): void {
  if (!hasInput.value) {
    hits.value = []
    error.value = ''
    selectedIndex.value = -1
    return
  }

  let data: unknown
  try {
    data = JSON.parse(input.value)
  } catch (cause: unknown) {
    error.value = t('pages.jsonPath.errors.jsonParse', {
      msg: formatHostError(cause),
    })
    return
  }

  try {
    hits.value = queryJsonPath(data, expression.value)
    error.value = ''
    selectedIndex.value = hits.value.length > 0 ? 0 : -1
  } catch (cause: unknown) {
    // 表达式写一半必然报错，这里不清空结果，否则每敲一个字符就闪一下
    error.value = t('pages.jsonPath.errors.expression', {
      msg: formatHostError(cause),
    })
  }
}

watch([input, expression], runQuery)

const selectedHit = computed<JsonPathHit | null>(() =>
  selectedIndex.value >= 0 ? (hits.value[selectedIndex.value] ?? null) : null,
)

const selectedText = computed(() => (selectedHit.value ? formatHitValue(selectedHit.value.value) : ''))

/** 结果整体导出：命中值数组（多条）或单个值 */
function resultJson(): string {
  if (hits.value.length === 0) {
    return ''
  }
  const values = hits.value.map((hit) => hit.value)
  return JSON.stringify(values.length === 1 ? values[0] : values, null, 2)
}

/* ------------------------------ 剪贴板 / 文件 ------------------------------ */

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
    ElMessage.success(t('pages.jsonPath.copyDone', { label }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.jsonPath.copyFailed', {
      msg: formatHostError(cause),
    }))
  }
}

/** 粘贴 JSON。 */
async function pasteJson(): Promise<void> {
  try {
    input.value = nativeBridgeAvailable.value
      ? (await hostApi.native.readClipboardText()).text
      : await navigator.clipboard.readText()
  } catch (cause: unknown) {
    ElMessage.error(t('pages.jsonPath.pasteFailed', {
      msg: formatHostError(cause),
    }))
  }
}

/** 打开文件。 */
async function openFile(): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning(t('pages.jsonPath.notInHost'))
    return
  }
  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.jsonPath.pickFileTitle'),
      // 原生过滤器格式是「显示名|模式|显示名|模式」—— 竖线由视图拼，
      // 词条本身绝不能带竖线（vue-i18n 拿它当复数分隔符）。
      filter: [
        `${t('pages.jsonPath.pickFilterJson')}|*.json`,
        `${t('pages.jsonPath.pickFilterAll')}|*.*`,
      ].join('|'),
    })
    if (picked.canceled || picked.paths.length === 0) {
      return
    }
    const file = await hostApi.file.readText(picked.paths[0])
    input.value = file.text
    ElMessage.success(t('pages.jsonPath.readOk', { path: file.path }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.jsonPath.readFailed', {
      msg: formatHostError(cause),
    }))
  }
}

/** 加载示例。 */
function loadDemo(): void {
  input.value = JSONPATH_DEMO_JSON
  expression.value = '$..price'
}

/** 清空全部。 */
function clearAll(): void {
  input.value = ''
  expression.value = ''
  hits.value = []
  error.value = ''
}

// 拖入文件载入（v-drop-load，全局指令）：见 directives/dropLoad.ts
const dropLoad: DropLoadOptions = {
  exts: ['.json', '.txt'],
  onLoad: (content) => {
    input.value = content
  },
}
</script>

<template>
  <div class="jsonpath" v-drop-load="dropLoad">
    <el-card shadow="never" class="options">
      <div class="option-row">
        <span class="option-label">{{ t('pages.jsonPath.expression') }}</span>
        <el-input
          v-model="expression"
          class="w-360 mono"
          placeholder="$.data.items[?(@.price > 100)].name"
          clearable
        />
        <el-tag v-if="hasInput" size="small" effect="plain" :type="hits.length ? 'success' : 'info'">
          {{ t('pages.jsonPath.hitCount', { count: hits.length }) }}
        </el-tag>

        <div class="option-actions">
          <el-button :disabled="!hasInput" :icon="Document" @click="loadDemo">{{ t('pages.jsonPath.sample') }}</el-button>
          <el-button
            :disabled="!hits.length"
            :icon="CopyDocument"
            @click="copyText(resultJson(), t('pages.jsonPath.labels.result'))"
          >
            {{ t('pages.jsonPath.copyResult') }}
          </el-button>
          <el-button :disabled="!input" :icon="Delete" @click="clearAll">{{ t('pages.jsonPath.clear') }}</el-button>
        </div>
      </div>

      <div class="samples">
        <span class="samples-label">{{ t('pages.jsonPath.commonSamples') }}</span>
        <el-button
          v-for="sample in JSONPATH_SAMPLES"
          :key="sample.expression"
          size="small"
          text
          :title="t(sample.hintKey)"
          @click="expression = sample.expression"
        >
          {{ t(sample.labelKey) }}
        </el-button>
      </div>
    </el-card>

    <el-alert
      v-if="error"
      class="error"
      type="error"
      :closable="false"
      show-icon
      :title="t('pages.jsonPath.queryFailed')"
      :description="error"
    />

    <div class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.jsonPath.jsonPane') }}</span>
            <span class="pane-actions">
              <el-tag v-if="hasInput" size="small" effect="plain">
                {{ t('pages.jsonPath.charCount', { count: input.length }) }}
              </el-tag>
              <el-button size="small" text :icon="DocumentCopy" @click="pasteJson">{{ t('pages.jsonPath.paste') }}</el-button>
              <el-button size="small" text :disabled="!fileBridgeAvailable" :icon="FolderOpened" @click="openFile">
                {{ t('pages.jsonPath.openFile') }}
              </el-button>
            </span>
          </div>
        </template>
        <CodeEditor
          v-model="input"
          class="editor"
          language="json"
          :placeholder="inputPlaceholder"
        />
      </el-card>

      <div class="right">
        <el-card shadow="never" class="pane pane--list">
          <template #header>
            <div class="pane-header">
              <span class="pane-title">{{ t('pages.jsonPath.hitPane') }}</span>
              <span class="pane-actions">
                <el-button
                  size="small"
                  text
                  :disabled="!hits.length"
                  @click="copyText(hits.map((hit) => hit.path).join('\n'), t('pages.jsonPath.labels.pathList'))"
                >
                  {{ t('pages.jsonPath.copyPath') }}
                </el-button>
              </span>
            </div>
          </template>
          <div class="hit-list">
            <el-empty v-if="!hits.length" :description="t('pages.jsonPath.noHit')" :image-size="60" />
            <div
              v-for="(hit, index) in hits"
              :key="`${index}-${hit.path}`"
              class="hit-row"
              :class="{ 'is-active': index === selectedIndex }"
              @click="selectedIndex = index"
            >
              <el-tag size="small" effect="plain" class="hit-kind">{{ valueKind(hit.value) }}</el-tag>
              <span class="hit-path mono">{{ hit.path }}</span>
              <span class="hit-value mono">{{ formatHitValue(hit.value).replace(/\s+/g, ' ').slice(0, 80) }}</span>
            </div>
          </div>
        </el-card>

        <el-card shadow="never" class="pane pane--detail">
          <template #header>
            <div class="pane-header">
              <span class="pane-title">{{ t('pages.jsonPath.selectedPane') }}</span>
              <span class="pane-actions">
                <el-button
                  size="small"
                  text
                  :disabled="!selectedHit"
                  :icon="CopyDocument"
                  @click="copyText(selectedHit?.path ?? '', t('pages.jsonPath.labels.path'))"
                >
                  {{ t('pages.jsonPath.copyPath') }}
                </el-button>
                <el-button
                  size="small"
                  text
                  :disabled="!selectedText"
                  :icon="CopyDocument"
                  @click="copyText(selectedText, t('pages.jsonPath.labels.value'))"
                >
                  {{ t('pages.jsonPath.copyValue') }}
                </el-button>
              </span>
            </div>
          </template>
          <CodeEditor
            class="editor"
            :model-value="selectedText"
            language="json"
            :placeholder="t('pages.jsonPath.detailPlaceholder')"
            readonly
          />
        </el-card>
      </div>
    </div>
  </div>
</template>

<style scoped lang="scss">
.jsonpath {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.options {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 12px 16px;
  }
}

.option-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.option-label {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.option-actions {
  display: flex;
  gap: 8px;
  margin-left: auto;
}

.samples {
  display: flex;
  align-items: center;
  gap: 2px;
  flex-wrap: wrap;
}

.samples-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.w-360 {
  width: 360px;
}

.error {
  flex-shrink: 0;
}

.panes {
  display: grid;
  grid-template-columns: minmax(0, 1fr) minmax(0, 1fr);
  gap: 16px;
  flex: 1;
  min-height: 0;
}

.right {
  display: grid;
  grid-template-rows: minmax(0, 1.15fr) minmax(0, 1fr);
  gap: 12px;
  min-height: 0;
}

.pane {
  display: flex;
  flex-direction: column;
  min-height: 0;

  :deep(.el-card__body) {
    display: flex;
    flex: 1;
    flex-direction: column;
    gap: 0;
    min-height: 0;
    padding: 0;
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
  white-space: nowrap;
}

.pane-actions {
  display: flex;
  align-items: center;
  gap: 4px;
}

.editor {
  flex: 1;
  min-height: 0;
}

.hit-list {
  flex: 1;
  min-height: 0;
  padding: 4px 8px 8px;
  overflow: auto;
}

.hit-row {
  display: grid;
  grid-template-columns: auto minmax(0, 0.85fr) minmax(0, 1.15fr);
  gap: 8px;
  align-items: center;
  padding: 5px 8px;
  font-size: var(--yd-font-xs);
  border-radius: var(--yd-radius-xs);
  cursor: pointer;

  &:hover {
    background: var(--el-fill-color);
  }

  &.is-active {
    background: var(--el-color-primary-light-9);
  }
}

.hit-kind {
  font-size: var(--yd-font-xs);
}

.hit-path {
  overflow: hidden;
  color: var(--el-text-color-regular);
  text-overflow: ellipsis;
  white-space: nowrap;
}

.hit-value {
  overflow: hidden;
  color: var(--el-text-color-secondary);
  text-overflow: ellipsis;
  white-space: nowrap;
}
</style>
