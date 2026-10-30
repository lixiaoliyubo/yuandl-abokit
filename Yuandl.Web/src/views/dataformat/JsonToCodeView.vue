<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import type { DropLoadOptions } from '@/directives/dropLoad'
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi, isDomainAvailable } from '@/api/host'
import CodeEditor from '@/components/CodeEditor.vue'
import type { CodeLanguage } from '@/utils/codeLanguages'
import {
  DEFAULT_CLASS_NAME,
  DEFAULT_NAME_SPACE,
  DEMO_JSON,
  TARGET_LANGUAGES,
  convertJsonToCode,
  type TargetLanguage,
} from '@/utils/jsonToCode'
import SqlToEntityPanel from '@/components/entity/SqlToEntityPanel.vue'
import { CopyDocument, Delete, Document, DocumentChecked, DocumentCopy, FolderOpened, Switch } from '@element-plus/icons-vue'
defineOptions({ name: "converters-json-to-code" });

/**
 * 实体类生成（两 Tab）
 * ----------------------------------------------------------------------------
 * Tab 1 JSON 转代码：支持 **7 种目标语言**（C# / Java / C++ / Go / PHP / TypeScript / XML）。
 * Tab 2 SQL 转实体：粘贴 CREATE TABLE 生成 C#(SqlSugar) / Java / TS / Go / Python，见 SqlToEntityPanel。
 * 生成逻辑在前端（`utils/jsonToCode.ts` + `utils/jsonParser.ts` / `utils/sqlToEntity.ts`）。
 *
 * 本页只保留真正需要原生的两件事，走桥接：
 *   · 打开文件（网页 `<input type=file>` 拿不到完整路径）
 *   · 保存文件（浏览器只能触发"下载"，不能落到用户指定路径）
 *
 * 「转换」是**按钮触发**而非输入即转换。
 *
 * 🔴 界面文案全部走 vue-i18n（词条在 `src/locales/pages/jsonToCode.ts`）；
 *    生成的代码是**产物**，不翻译。
 */

const { t } = useI18n()

const activeTab = ref('json')

const nameSpace = ref(DEFAULT_NAME_SPACE)
const className = ref(DEFAULT_CLASS_NAME)
const language = ref<TargetLanguage>('csharp')

const input = ref('')
const output = ref('')
const error = ref('')

const fileBridgeAvailable = computed(() => isDomainAvailable('file'))
const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const hasInput = computed(() => input.value.trim().length > 0)
const hasOutput = computed(() => output.value.length > 0)

const currentLanguage = computed(
  () => TARGET_LANGUAGES.find((item) => item.id === language.value) ?? TARGET_LANGUAGES[0],
)

/** 目标语言 → 编辑器语法高亮语言（C# 借用 Java 语法，见 utils/codeLanguages.ts） */
const OUTPUT_LANGUAGE: Record<TargetLanguage, CodeLanguage> = {
  csharp: 'csharp',
  java: 'java',
  cpp: 'cpp',
  go: 'go',
  php: 'php',
  typescript: 'typescript',
  xml: 'xml',
}
const outputLanguage = computed<CodeLanguage>(() => OUTPUT_LANGUAGE[language.value])

/** 转换为消息。 */
function toMessage(cause: unknown): string {
  return formatHostError(cause)
}

/** 执行转换。 */
function doConvert(): void {
  if (!hasInput.value) {
    ElMessage.warning(t('pages.jsonToCode.emptyInput'))
    return
  }

  try {
    output.value = convertJsonToCode(input.value, language.value, {
      className: className.value,
      nameSpace: nameSpace.value,
    })
    error.value = ''
    ElMessage.success(t('pages.jsonToCode.convertDone'))
  } catch (cause: unknown) {
    output.value = ''
    error.value = toMessage(cause)
    ElMessage.error(t('pages.jsonToCode.convertFailed'))
  }
}

/** 清空全部。 */
function clearAll(): void {
  input.value = ''
  output.value = ''
  error.value = ''
}

/** 加载示例。 */
function loadDemo(): void {
  input.value = DEMO_JSON
  ElMessage.success(t('pages.jsonToCode.demoLoaded'))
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
    ElMessage.success(t('pages.jsonToCode.copyDone', { label }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.jsonToCode.copyFailed', { msg: toMessage(cause) }))
  }
}

/** 粘贴输入。 */
async function pasteInput(): Promise<void> {
  try {
    input.value = nativeBridgeAvailable.value
      ? (await hostApi.native.readClipboardText()).text
      : await navigator.clipboard.readText()
  } catch (cause: unknown) {
    ElMessage.error(t('pages.jsonToCode.pasteFailed', { msg: toMessage(cause) }))
  }
}

/** 打开文件。 */
async function openFile(): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning(t('pages.jsonToCode.notInHost'))
    return
  }

  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.jsonToCode.pickFileTitle'),
      // 原生过滤器格式是「显示名|模式|显示名|模式」—— 竖线由视图拼，
      // 词条本身绝不能带竖线（vue-i18n 拿它当复数分隔符）。
      filter: [
        `${t('pages.jsonToCode.pickFilterJson')}|*.json`,
        `${t('pages.jsonToCode.pickFilterAll')}|*.*`,
      ].join('|'),
    })
    if (picked.canceled || picked.paths.length === 0) {
      return
    }

    const file = await hostApi.file.readText(picked.paths[0])
    input.value = file.text
    ElMessage.success(t('pages.jsonToCode.readOk', { path: file.path }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.jsonToCode.readFailed', { msg: toMessage(cause) }))
  }
}

/** 保存输出。 */
async function saveOutput(): Promise<void> {
  if (!hasOutput.value) {
    ElMessage.warning(t('pages.jsonToCode.nothingToSave'))
    return
  }
  if (!fileBridgeAvailable.value) {
    ElMessage.warning(t('pages.jsonToCode.noSaveDialog'))
    return
  }

  try {
    const info = currentLanguage.value
    const picked = await hostApi.file.pickSave({
      title: t('pages.jsonToCode.saveTitle'),
      // 同上：过滤器显示名走词条，竖线由视图拼
      filter: [
        `${t(info.filterLabelKey)} (${info.extension})|${info.extension.replace(/^\./, '*')}`,
        `${t('pages.jsonToCode.pickFilterAll')}|*.*`,
      ].join('|'),
      fileName: `${className.value}${info.extension}`,
    })
    if (picked.canceled || !picked.path) {
      return
    }

    const written = await hostApi.file.writeText(picked.path, output.value)
    ElMessage.success(t('pages.jsonToCode.savedOk', { path: written.path }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.jsonToCode.saveFailed', { msg: toMessage(cause) }))
  }
}

// 拖入文件载入（v-drop-load，全局指令）：见 directives/dropLoad.ts
const dropLoad: DropLoadOptions = { exts: ['.json', '.txt'], onLoad: (content) => { input.value = content } }
</script>

<template>
  <div class="json-to-code">
    <el-tabs v-model="activeTab" class="page-tabs">
      <el-tab-pane :label="t('pages.jsonToCode.tabJson')" name="json">
        <div class="json-tab" v-drop-load="dropLoad">
    <el-card shadow="never" class="options">
      <div class="option-row">
        <span class="option-label">{{ t('pages.jsonToCode.nameSpace') }}</span>
        <el-input
          v-model="nameSpace"
          class="w-220"
          :placeholder="t('pages.jsonToCode.nameSpacePlaceholder')"
        />

        <span class="option-label">{{ t('pages.jsonToCode.targetLanguage') }}</span>
        <el-select v-model="language" class="w-160">
          <el-option
            v-for="item in TARGET_LANGUAGES"
            :key="item.id"
            :label="item.label"
            :value="item.id"
          />
        </el-select>

        <span class="option-label">{{ t('pages.jsonToCode.className') }}</span>
        <el-input v-model="className" class="w-180" placeholder="RootObject" />

        <div class="option-actions">
          <el-button type="primary" :disabled="!hasInput" :icon="Switch" @click="doConvert">
            {{ t('pages.jsonToCode.convert') }}
          </el-button>
          <el-button type="danger" plain :disabled="!input && !output" :icon="Delete" @click="clearAll">
            {{ t('pages.jsonToCode.clear') }}
          </el-button>
          <el-button type="warning" plain :disabled="!hasOutput" :icon="DocumentChecked" @click="saveOutput">
            {{ t('pages.jsonToCode.save') }}
          </el-button>
        </div>
      </div>
    </el-card>

    <el-alert
      v-if="error"
      class="error"
      type="error"
      :closable="false"
      show-icon
      :title="t('pages.jsonToCode.convertFailed')"
      :description="error"
    />

    <div class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.jsonToCode.inputJson') }}</span>
            <span class="pane-actions">
              <el-tag v-if="hasInput" size="small" effect="plain">
                {{ t('pages.jsonToCode.charCount', { count: input.length }) }}
              </el-tag>
              <el-button size="small" text :icon="Document" @click="loadDemo">{{ t('pages.jsonToCode.sample') }}</el-button>
              <el-button size="small" text :icon="DocumentCopy" @click="pasteInput">{{ t('pages.jsonToCode.paste') }}</el-button>
              <el-button size="small" text :disabled="!fileBridgeAvailable" :icon="FolderOpened" @click="openFile">
                {{ t('pages.jsonToCode.openFile') }}
              </el-button>
            </span>
          </div>
        </template>
        <CodeEditor
          v-model="input"
          class="editor"
          language="json"
          :placeholder="t('pages.jsonToCode.inputPlaceholder')"
        />
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">
              {{ t('pages.jsonToCode.outputPane', { lang: currentLanguage.label }) }}
            </span>
            <span class="pane-actions">
              <el-tag v-if="hasOutput" size="small" effect="plain">
                {{ t('pages.jsonToCode.charCount', { count: output.length }) }}
              </el-tag>
              <el-button size="small" text :disabled="!hasOutput" :icon="CopyDocument" @click="copyText(output, t('pages.jsonToCode.labels.code'))">
                {{ t('pages.jsonToCode.copy') }}
              </el-button>
            </span>
          </div>
        </template>
        <CodeEditor
          class="editor"
          :model-value="output"
          :language="outputLanguage"
          :placeholder="t('pages.jsonToCode.outputPlaceholder')"
          readonly
        />
      </el-card>
    </div>
    </div>
      </el-tab-pane>

      <el-tab-pane :label="t('pages.jsonToCode.tabSql')" name="sql" lazy>
        <SqlToEntityPanel />
      </el-tab-pane>
    </el-tabs>
  </div>
</template>

<style scoped lang="scss">
.json-to-code {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

/* 🔴 el-tabs 本身要成为纵向 flex 容器，content 才能吃到剩余高度。
   少了这层高度链，.json-tab / SqlToEntityPanel 的 height:100% 找不到参照，
   会塌陷成内容高度（SQL→实体页编辑器撑不满、底部留白）。 */
.json-to-code :deep(.el-tabs) {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;
}

.json-to-code :deep(.el-tabs__content) {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;
}

.json-to-code :deep(.el-tab-pane) {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;
}

.json-tab {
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

.w-160 {
  width: 160px;
}

.w-180 {
  width: 180px;
}

.w-220 {
  width: 260px;
}

.error {
  flex-shrink: 0;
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
  white-space: nowrap;
}

.pane-actions {
  display: flex;
  align-items: center;
  gap: 4px;
  flex-wrap: wrap;
  justify-content: flex-end;
}

.editor {
  flex: 1;
  min-height: 0;
}
</style>
