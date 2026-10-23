<script setup lang="ts">

import { computed, ref } from 'vue'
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

const activeTab = ref<'gitignore' | 'env'>('gitignore')
const error = ref('')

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

/** 保存文本文件：宿主有保存对话框就走宿主，否则下载 */
async function saveText(content: string, fileName: string): Promise<void> {
  if (!content) {
    return
  }
  if (nativeBridgeAvailable.value) {
    try {
      const picked = await hostApi.file.pickSave({
        title: '保存文件',
        filter: '所有文件 (*.*)|*.*',
        fileName,
      })
      if (picked.canceled || !picked.path) {
        return
      }
      const written = await hostApi.file.writeText(picked.path, content)
      ElMessage.success(`已保存 ${written.path}`)
      return
    } catch (cause: unknown) {
      ElMessage.error(`保存失败：${toMessage(cause)}`)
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
  ElMessage.success(`已下载 ${fileName}`)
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

function toggleIgnoreGroup(id: string): void {
  const index = selectedIgnoreGroups.value.indexOf(id)
  if (index >= 0) {
    selectedIgnoreGroups.value.splice(index, 1)
  } else {
    selectedIgnoreGroups.value.push(id)
  }
}

function selectAllIgnore(): void {
  selectedIgnoreGroups.value = IGNORE_GROUPS.map((group) => group.id)
}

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
          <el-radio-button value="env">.env 模板</el-radio-button>
        </el-radio-group>
      </div>
    </el-card>

    <el-alert v-if="error" class="warn" type="warning" :closable="false" show-icon :title="error" />

    <!-- ==================== .gitignore ==================== -->
    <div v-if="activeTab === 'gitignore'" class="layout">
      <el-card shadow="never" class="picker">
        <template #header>
          <div class="card-header">
            <span class="card-title">选择技术栈</span>
            <span class="card-actions">
              <el-button size="small" text @click="selectAllIgnore">全选</el-button>
              <el-button size="small" text @click="clearAllIgnore">清空</el-button>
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
            @click="toggleIgnoreGroup(group.id)"
          >
            <span class="chip-label">{{ group.label }}</span>
            <span class="chip-count">{{ group.entries.filter((e) => e.rule && !e.rule.startsWith('#')).length }}</span>
          </button>
        </div>

        <div class="hint">
          已选 {{ selectedIgnoreGroups.length }} / {{ IGNORE_GROUPS.length }} 组，共
          {{ gitignoreRuleCount }} 条规则（去重后）。
        </div>

        <el-checkbox v-model="trailingNewline" class="nl-switch">末尾保留换行</el-checkbox>

        <div class="picker-actions">
          <el-button type="primary" size="small" @click="copyText(gitignoreText, '.gitignore')">
            复制
          </el-button>
          <el-button size="small" @click="saveText(gitignoreText, '.gitignore')">保存为文件</el-button>
        </div>
      </el-card>

      <el-card shadow="never" class="preview">
        <template #header>
          <div class="card-header">
            <span class="card-title">预览</span>
            <span class="card-actions">
              <el-tag size="small" effect="plain">{{ gitignoreText.split('\n').length }} 行</el-tag>
            </span>
          </div>
        </template>
        <pre class="code mono selectable">{{ gitignoreText || '（未选择任何技术栈）' }}</pre>
      </el-card>
    </div>

    <!-- ==================== .env ==================== -->
    <div v-else class="layout">
      <el-card shadow="never" class="picker">
        <template #header>
          <div class="card-header">
            <span class="card-title">选择服务分组</span>
            <span class="card-actions">
              <el-tag size="small" effect="plain">{{ envKeyCount }} 个变量</el-tag>
            </span>
          </div>
        </template>

        <div class="field-row">
          <span class="field-label">项目名</span>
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
            <span class="chip-label">{{ group.label }}</span>
            <span class="chip-count">{{ group.entries.length }}</span>
          </button>
        </div>

        <el-checkbox v-model="blankValues" class="nl-switch">
          生成 .env.example（值全部留空）
        </el-checkbox>

        <div class="picker-actions">
          <el-button type="primary" size="small" @click="copyText(envText, '.env')">复制</el-button>
          <el-button size="small" @click="saveText(envText, blankValues ? '.env.example' : '.env')">
            保存为文件
          </el-button>
        </div>

        <div class="hint">
          勾「生成 .env.example」时输出可入库的模板；否则输出带示例值的 .env。
          记得把 .env 加进 .gitignore。
        </div>
      </el-card>

      <el-card shadow="never" class="preview">
        <template #header>
          <div class="card-header">
            <span class="card-title">预览</span>
            <span class="card-actions">
              <el-tag size="small" effect="plain">{{ envText.split('\n').length }} 行</el-tag>
            </span>
          </div>
        </template>
        <pre class="code mono selectable">{{ envText || '（未选择任何分组）' }}</pre>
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
  font-size: 13px;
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
  font-size: 11px;
  color: var(--el-text-color-secondary);
}

.field-row {
  display: flex;
  align-items: center;
  gap: 10px;
}

.field-label {
  font-size: 13px;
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
  font-size: 12px;
  line-height: 1.6;
  color: var(--el-text-color-secondary);
}

.code {
  margin: 0;
  padding: 12px 16px;
  font-size: 12.5px;
  line-height: 1.7;
  color: var(--el-text-color-regular);
  white-space: pre;
}

.mono {
  font-family: var(--el-font-family-mono, monospace);
}
</style>
