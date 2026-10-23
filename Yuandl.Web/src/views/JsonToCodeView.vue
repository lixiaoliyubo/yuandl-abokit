<script setup lang="ts">

import type { DropLoadOptions } from '@/directives/dropLoad'
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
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
 */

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

function toMessage(cause: unknown): string {
  return cause instanceof Error ? cause.message : String(cause)
}

function doConvert(): void {
  if (!hasInput.value) {
    ElMessage.warning('请输入 JSON 内容')
    return
  }

  try {
    output.value = convertJsonToCode(input.value, language.value, {
      className: className.value,
      nameSpace: nameSpace.value,
    })
    error.value = ''
    ElMessage.success('转换完成')
  } catch (cause: unknown) {
    output.value = ''
    error.value = toMessage(cause)
    ElMessage.error('转换失败')
  }
}

function clearAll(): void {
  input.value = ''
  output.value = ''
  error.value = ''
}

function loadDemo(): void {
  input.value = DEMO_JSON
  ElMessage.success('演示数据已加载')
}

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
    ElMessage.success(`${label}已复制`)
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${toMessage(cause)}`)
  }
}

async function pasteInput(): Promise<void> {
  try {
    input.value = nativeBridgeAvailable.value
      ? (await hostApi.native.readClipboardText()).text
      : await navigator.clipboard.readText()
  } catch (cause: unknown) {
    ElMessage.error(`粘贴失败：${toMessage(cause)}`)
  }
}

async function openFile(): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning('当前不在宿主中，无法调用原生文件对话框')
    return
  }

  try {
    const picked = await hostApi.file.pickOpen({
      title: '选择 JSON 文件',
      filter: 'JSON 文件 (*.json)|*.json|所有文件 (*.*)|*.*',
    })
    if (picked.canceled || picked.paths.length === 0) {
      return
    }

    const file = await hostApi.file.readText(picked.paths[0])
    input.value = file.text
    ElMessage.success(`已读取 ${file.path}`)
  } catch (cause: unknown) {
    ElMessage.error(`读取失败：${toMessage(cause)}`)
  }
}

async function saveOutput(): Promise<void> {
  if (!hasOutput.value) {
    ElMessage.warning('没有可保存的内容')
    return
  }
  if (!fileBridgeAvailable.value) {
    ElMessage.warning('当前不在宿主中，无法弹出保存对话框')
    return
  }

  try {
    const info = currentLanguage.value
    const picked = await hostApi.file.pickSave({
      title: '保存生成的代码',
      filter: info.filter,
      fileName: `${className.value}${info.extension}`,
    })
    if (picked.canceled || !picked.path) {
      return
    }

    const written = await hostApi.file.writeText(picked.path, output.value)
    ElMessage.success(`已保存 ${written.path}`)
  } catch (cause: unknown) {
    ElMessage.error(`保存失败：${toMessage(cause)}`)
  }
}

// 拖入文件载入（v-drop-load，全局指令）：见 directives/dropLoad.ts
const dropLoad: DropLoadOptions = { exts: ['.json', '.txt'], onLoad: (content) => { input.value = content } }
</script>

<template>
  <div class="json-to-code">
    <el-tabs v-model="activeTab">
      <el-tab-pane label="JSON 转代码" name="json">
        <div class="json-tab" v-drop-load="dropLoad">
    <el-card shadow="never" class="options">
      <div class="option-row">
        <span class="option-label">命名空间</span>
        <el-input v-model="nameSpace" class="w-220" placeholder="留空则不生成命名空间" />

        <span class="option-label">目标语言</span>
        <el-select v-model="language" class="w-160">
          <el-option
            v-for="item in TARGET_LANGUAGES"
            :key="item.id"
            :label="item.label"
            :value="item.id"
          />
        </el-select>

        <span class="option-label">类名</span>
        <el-input v-model="className" class="w-180" placeholder="RootObject" />

        <div class="option-actions">
          <el-button type="primary" :disabled="!hasInput" @click="doConvert">转换</el-button>
          <el-button type="danger" plain :disabled="!input && !output" @click="clearAll">
            清空
          </el-button>
          <el-button type="warning" plain :disabled="!hasOutput" @click="saveOutput">
            保存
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
      title="转换失败"
      :description="error"
    />

    <div class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">输入 JSON</span>
            <span class="pane-actions">
              <el-tag v-if="hasInput" size="small" effect="plain">{{ input.length }} 字符</el-tag>
              <el-button size="small" text @click="loadDemo">示例</el-button>
              <el-button size="small" text @click="pasteInput">粘贴</el-button>
              <el-button size="small" text :disabled="!fileBridgeAvailable" @click="openFile">
                打开文件
              </el-button>
            </span>
          </div>
        </template>
        <CodeEditor
          v-model="input"
          class="editor"
          language="json"
          placeholder='粘贴 JSON，例如 {"id":1,"name":"张三"}'
        />
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ currentLanguage.label }} 代码</span>
            <span class="pane-actions">
              <el-tag v-if="hasOutput" size="small" effect="plain">
                {{ output.length }} 字符
              </el-tag>
              <el-button size="small" text :disabled="!hasOutput" @click="copyText(output, '代码')">
                复制
              </el-button>
            </span>
          </div>
        </template>
        <CodeEditor
          class="editor"
          :model-value="output"
          :language="outputLanguage"
          placeholder="点击「转换」后在此显示生成的代码"
          readonly
        />
      </el-card>
    </div>
    </div>
      </el-tab-pane>

      <el-tab-pane label="SQL 转实体" name="sql" lazy>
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
  font-size: 13px;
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
  width: 220px;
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
