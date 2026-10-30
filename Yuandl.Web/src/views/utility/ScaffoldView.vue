<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import {
  ENV_GROUPS,
  IGNORE_GROUPS,
  buildEnv,
  buildEnvExample,
  buildGitignore,
  countRules,
} from '@/utils/scaffold'
import { CopyDocument, Delete, DocumentChecked, Select } from '@element-plus/icons-vue'
defineOptions({ name: "utility-scaffold" });

/**
 * 脚手架文件生成（.gitignore / .env）
 * ----------------------------------------------------------------------------
 * 新项目开工第一步总要手写这两个文件，且每次都漏东西。这里把常见技术栈的
 * 规则与变量做成可勾选清单，勾完直接复制走。
 *
 * 保存走宿主 `file.saveText`（有"另存为"对话框），浏览器降级为下载 Blob。
 */
const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const { t } = useI18n()

const activeTab = ref<'gitignore' | 'env'>('gitignore')
const error = ref('')

/**
 * 原生「另存为」对话框的过滤器。
 *
 * 🔴 `|` 是 vue-i18n 的**复数分隔符** —— 词条里不能直接写竖线，
 *    所以拆成「描述」「通配符」两条，再由页面拼回去（见 `pages.scaffold.pickFilter*`）。
 */
const pickFilter = computed(() =>
  [t('pages.scaffold.pickFilterAll'), t('pages.scaffold.pickFilterAllPattern')].join('|'),
)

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
    ElMessage.success(
      t('pages.scaffold.copied', { label: label ?? t('pages.scaffold.contentLabel') }),
    )
  } catch (cause: unknown) {
    ElMessage.error(t('pages.scaffold.copyFailed', { msg: toMessage(cause) }))
  }
}

/** 保存文本文件：宿主有保存对话框就走宿主，否则下载 */
async function saveText(content: string, fileName: string): Promise<void> {
  if (!content) {
    return
  }
  if (nativeBridgeAvailable.value) {
    try {
      const picked = await hostApi.file.pickSave({
        title: t('pages.scaffold.saveTitle'),
        filter: pickFilter.value,
        fileName,
      })
      if (picked.canceled || !picked.path) {
        return
      }
      const written = await hostApi.file.writeText(picked.path, content)
      ElMessage.success(t('pages.scaffold.saved', { path: written.path }))
      return
    } catch (cause: unknown) {
      ElMessage.error(t('pages.scaffold.saveFailed', { msg: toMessage(cause) }))
      return
    }
  }
  const blob = new Blob([content], { type: 'text/plain;charset=utf-8' })
  const url = URL.createObjectURL(blob)
  const link = document.createElement('a')
  link.href = url
  link.download = fileName
  link.click()
  URL.revokeObjectURL(url)
  ElMessage.success(t('pages.scaffold.downloaded', { fileName }))
}

/* -------------------------------------------------------------------------- */
/* .gitignore                                                                  */
/* -------------------------------------------------------------------------- */

const selectedIgnoreGroups = ref<string[]>(
  IGNORE_GROUPS.filter((group) => group.defaultOn).map((group) => group.id),
)
const trailingNewline = ref(true)

const gitignoreText = computed(() =>
  buildGitignore({
    selectedGroups: selectedIgnoreGroups.value,
    trailingNewline: trailingNewline.value,
  }),
)

const gitignoreRuleCount = computed(() => countRules(selectedIgnoreGroups.value))

/** 切换忽略分组。 */
function toggleIgnoreGroup(id: string): void {
  const index = selectedIgnoreGroups.value.indexOf(id)
  if (index >= 0) {
    selectedIgnoreGroups.value.splice(index, 1)
  } else {
    selectedIgnoreGroups.value.push(id)
  }
}

/** 选择全部忽略。 */
function selectAllIgnore(): void {
  selectedIgnoreGroups.value = IGNORE_GROUPS.map((group) => group.id)
}

/** 清空全部忽略。 */
function clearAllIgnore(): void {
  selectedIgnoreGroups.value = []
}

/* -------------------------------------------------------------------------- */
/* .env                                                                        */
/* -------------------------------------------------------------------------- */

const selectedEnvGroups = ref<string[]>(
  ENV_GROUPS.filter((group) => group.defaultOn).map((group) => group.id),
)
const projectName = ref('my-app')
const blankValues = ref(false)

const envText = computed(() =>
  blankValues.value
    ? buildEnvExample({ selectedGroups: selectedEnvGroups.value, projectName: projectName.value })
    : buildEnv({
        selectedGroups: selectedEnvGroups.value,
        projectName: projectName.value,
        blankValues: false,
      }),
)

const envKeyCount = computed(() =>
  ENV_GROUPS.filter((group) => selectedEnvGroups.value.includes(group.id)).reduce(
    (sum, group) => sum + group.entries.length,
    0,
  ),
)

/** 切换环境变量分组。 */
function toggleEnvGroup(id: string): void {
  const index = selectedEnvGroups.value.indexOf(id)
  if (index >= 0) {
    selectedEnvGroups.value.splice(index, 1)
  } else {
    selectedEnvGroups.value.push(id)
  }
}
</script>

<template>
  <div class="scaffold">
    <el-card shadow="never" class="toolbar">
      <div class="toolbar-row">
        <el-radio-group v-model="activeTab">
          <el-radio-button value="gitignore">.gitignore</el-radio-button>
          <el-radio-button value="env">{{ t('pages.scaffold.tabEnv') }}</el-radio-button>
        </el-radio-group>
      </div>
    </el-card>

    <el-alert v-if="error" class="warn" type="warning" :closable="false" show-icon :title="error" />

    <!-- ==================== .gitignore ==================== -->
    <div v-if="activeTab === 'gitignore'" class="layout">
      <el-card shadow="never" class="picker">
        <template #header>
          <div class="card-header">
            <span class="card-title">{{ t('pages.scaffold.pickStack') }}</span>
            <span class="card-actions">
              <el-button size="small" text :icon="Select" @click="selectAllIgnore">{{ t('pages.scaffold.selectAll') }}</el-button>
              <el-button size="small" text :icon="Delete" @click="clearAllIgnore">{{ t('pages.scaffold.clearAll') }}</el-button>
            </span>
          </div>
        </template>

        <div class="chips">
          <button
            v-for="group in IGNORE_GROUPS"
            :key="group.id"
            type="button"
            class="chip"
            :class="{ 'chip--on': selectedIgnoreGroups.includes(group.id) }"
            :title="t(group.hintKey)"
            @click="toggleIgnoreGroup(group.id)"
          >
            <span class="chip-label">{{ t(group.labelKey) }}</span>
            <span class="chip-count">{{ group.entries.filter((e) => e.rule && !e.rule.startsWith('#')).length }}</span>
          </button>
        </div>

        <div class="hint">
          {{
            t('pages.scaffold.ignoreSummary', {
              selected: selectedIgnoreGroups.length,
              total: IGNORE_GROUPS.length,
              rules: gitignoreRuleCount,
            })
          }}
        </div>

        <el-checkbox v-model="trailingNewline" class="nl-switch">{{ t('pages.scaffold.trailingNewline') }}</el-checkbox>

        <div class="picker-actions">
          <el-button type="primary" size="small" :icon="CopyDocument" @click="copyText(gitignoreText, '.gitignore')">
            {{ t('pages.scaffold.copy') }}
          </el-button>
          <el-button size="small" :icon="DocumentChecked" @click="saveText(gitignoreText, '.gitignore')">{{ t('pages.scaffold.saveAsFile') }}</el-button>
        </div>
      </el-card>

      <el-card shadow="never" class="preview">
        <template #header>
          <div class="card-header">
            <span class="card-title">{{ t('pages.scaffold.preview') }}</span>
            <span class="card-actions">
              <el-tag size="small" effect="plain">{{ t('pages.scaffold.lineCount', { count: gitignoreText.split('\n').length }) }}</el-tag>
            </span>
          </div>
        </template>
        <pre class="code mono selectable">{{ gitignoreText || t('pages.scaffold.emptyStack') }}</pre>
      </el-card>
    </div>

    <!-- ==================== .env ==================== -->
    <div v-else class="layout">
      <el-card shadow="never" class="picker">
        <template #header>
          <div class="card-header">
            <span class="card-title">{{ t('pages.scaffold.pickGroups') }}</span>
            <span class="card-actions">
              <el-tag size="small" effect="plain">{{ t('pages.scaffold.varCount', { count: envKeyCount }) }}</el-tag>
            </span>
          </div>
        </template>

        <div class="field-row">
          <span class="field-label">{{ t('pages.scaffold.projectName') }}</span>
          <el-input v-model="projectName" class="project-input" placeholder="my-app" clearable />
        </div>

        <div class="chips">
          <button
            v-for="group in ENV_GROUPS"
            :key="group.id"
            type="button"
            class="chip"
            :class="{ 'chip--on': selectedEnvGroups.includes(group.id) }"
            @click="toggleEnvGroup(group.id)"
          >
            <span class="chip-label">{{ t(group.labelKey) }}</span>
            <span class="chip-count">{{ group.entries.length }}</span>
          </button>
        </div>

        <el-checkbox v-model="blankValues" class="nl-switch">
          {{ t('pages.scaffold.blankValues') }}
        </el-checkbox>

        <div class="picker-actions">
          <el-button type="primary" size="small" :icon="CopyDocument" @click="copyText(envText, '.env')">{{ t('pages.scaffold.copy') }}</el-button>
          <el-button size="small" :icon="DocumentChecked" @click="saveText(envText, blankValues ? '.env.example' : '.env')">
            {{ t('pages.scaffold.saveAsFile') }}
          </el-button>
        </div>

        <div class="hint">{{ t('pages.scaffold.envHint') }}</div>
      </el-card>

      <el-card shadow="never" class="preview">
        <template #header>
          <div class="card-header">
            <span class="card-title">{{ t('pages.scaffold.preview') }}</span>
            <span class="card-actions">
              <el-tag size="small" effect="plain">{{ t('pages.scaffold.lineCount', { count: envText.split('\n').length }) }}</el-tag>
            </span>
          </div>
        </template>
        <pre class="code mono selectable">{{ envText || t('pages.scaffold.emptyGroups') }}</pre>
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.scaffold {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.toolbar {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 12px 16px;
  }
}

.toolbar-row {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}

.warn {
  flex-shrink: 0;
}

.layout {
  display: grid;
  grid-template-columns: minmax(260px, 340px) minmax(0, 1fr);
  gap: 12px;
  flex: 1;
  min-height: 0;
}

.picker {
  display: flex;
  flex-direction: column;
  min-height: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 12px;
    overflow: auto;
  }
}

.preview {
  display: flex;
  flex-direction: column;
  min-height: 0;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    padding: 0;
    overflow: auto;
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
}

.chips {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.chip {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  padding: 8px 12px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-regular);
  text-align: left;
  cursor: pointer;
  background-color: var(--el-fill-color-blank);
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 4px;
  transition: all 0.15s;

  &:hover {
    border-color: var(--el-color-primary-light-5);
  }
}

.chip--on {
  color: var(--el-color-primary);
  background-color: var(--el-color-primary-light-9);
  border-color: var(--el-color-primary-light-5);
  font-weight: 600;
}

.chip-count {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

/* 🔴 英文的分组名比中文长（如 Environment variables and secrets）——
   不允许收缩 + 断词的话会撑破 chip，导致卡片出现横向滚动条 */
.chip-label {
  min-width: 0;
  overflow-wrap: anywhere;
}

.field-row {
  display: flex;
  align-items: center;
  gap: 10px;
}

.field-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-regular);
  white-space: nowrap;
}

.project-input {
  flex: 1;
}

.nl-switch {
  margin: 0;
}

.picker-actions {
  display: flex;
  gap: 8px;
}

.hint {
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-secondary);
}

.code {
  margin: 0;
  padding: 12px 16px;
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-regular);
  white-space: pre;
}

.mono {
  font-family: var(--el-font-family-mono, monospace);
}
</style>
