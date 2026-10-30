<script setup lang="ts">
/**
 * GitHub Actions workflow 生成器 —— 纯前端：选模板 + 填表单，右侧实时生成 YAML，
 * 可复制或存成 `.yml`。
 *
 * 🔴 生成逻辑全在 `utils/ghActionsTemplates.ts`（零依赖、可单测）；本页只做表单
 *    与展示，不拼 YAML。
 */
import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import CodeEditor from '@/components/CodeEditor.vue'
import { hostApi, isDomainAvailable } from '@/api/host'
import { buildWorkflow } from '@/utils/ghActionsTemplates'
import type { PackageManager, WorkflowOptions, WorkflowTemplate } from '@/utils/ghActionsTemplates'
import { CopyDocument, DocumentChecked } from '@element-plus/icons-vue'

defineOptions({ name: 'utility-gh-actions' })

const { t } = useI18n()

const fileBridgeAvailable = computed(() => isDomainAvailable('file'))

/** 各模板的默认运行时版本（切换模板时自动带出，避免出现空版本号） */
const DEFAULT_VERSIONS: Record<WorkflowTemplate, string> = {
  node: '20',
  dotnet: '8.0.x',
  docker: '',
  deploy: '',
}

const template = ref<WorkflowTemplate>('node')
const workflowName = ref('CI')
const branches = ref('main')
const onPullRequest = ref(true)
const onDispatch = ref(true)
const runsOn = ref('ubuntu-latest')
const versions = ref(DEFAULT_VERSIONS.node)
const packageManager = ref<PackageManager>('npm')
const cache = ref(true)
const workingDirectory = ref('')
const deployPort = ref('22')
const deployPath = ref('/var/www/app')
const deployCommand = ref('git pull\ndocker compose up -d --build')

/** 表单 → 生成器参数 */
const options = computed<WorkflowOptions>(() => ({
  template: template.value,
  name: workflowName.value,
  branches: branches.value,
  onPullRequest: onPullRequest.value,
  onDispatch: onDispatch.value,
  runsOn: runsOn.value,
  versions: versions.value,
  packageManager: packageManager.value,
  cache: cache.value,
  workingDirectory: workingDirectory.value,
  deployPort: deployPort.value,
  deployPath: deployPath.value,
  deployCommand: deployCommand.value,
}))

/** 生成的 YAML */
const yaml = computed(() => buildWorkflow(options.value))

/** 保存时用的文件名：由 workflow 名称派生，非法字符折成连字符 */
const fileName = computed(() => {
  const slug = workflowName.value
    .trim()
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-+|-+$/g, '')
  return `${slug || 'ci'}.yml`
})

/** 切模板：带出该模板的默认版本号 */
watch(template, (value) => {
  versions.value = DEFAULT_VERSIONS[value]
})

/** 复制 YAML */
async function copyYaml(): Promise<void> {
  try {
    await navigator.clipboard.writeText(yaml.value)
    ElMessage.success(t('pages.ghActions.copied'))
  } catch (error) {
    ElMessage.error(t('pages.ghActions.copyFailed', { msg: error instanceof Error ? error.message : String(error) }))
  }
}

/** 另存为 .yml */
async function saveYaml(): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning(t('pages.ghActions.saveUnavailable'))
    return
  }
  try {
    const picked = await hostApi.file.pickSave({
      title: t('pages.ghActions.pickSaveTitle'),
      filter: [
        t('pages.ghActions.filterYamlDesc'),
        t('pages.ghActions.filterYamlPattern'),
        t('pages.ghActions.filterAllDesc'),
        t('pages.ghActions.filterAllPattern'),
      ].join('|'),
      fileName: fileName.value,
    })
    if (picked.canceled || !picked.path) return
    const written = await hostApi.file.writeText(picked.path, yaml.value)
    ElMessage.success(t('pages.ghActions.saved', { path: written.path }))
  } catch (error) {
    ElMessage.error(t('pages.ghActions.saveFailed', { msg: error instanceof Error ? error.message : String(error) }))
  }
}
</script>

<template>
  <div class="gha-page">
    <div class="columns-wrap">
      <!-- 左：表单 -->
      <el-card shadow="never" class="panel form-panel">
        <template #header>
          <span class="panel-title">{{ t('pages.ghActions.template') }}</span>
        </template>

        <div class="rows">
          <el-radio-group v-model="template" size="small" class="template-group">
            <el-radio-button value="node">{{ t('pages.ghActions.templateNode') }}</el-radio-button>
            <el-radio-button value="dotnet">{{ t('pages.ghActions.templateDotnet') }}</el-radio-button>
            <el-radio-button value="docker">{{ t('pages.ghActions.templateDocker') }}</el-radio-button>
            <el-radio-button value="deploy">{{ t('pages.ghActions.templateDeploy') }}</el-radio-button>
          </el-radio-group>

          <div class="row">
            <span class="lb">{{ t('pages.ghActions.workflowName') }}</span>
            <el-input v-model="workflowName" size="small" :placeholder="t('pages.ghActions.namePlaceholder')" />
          </div>

          <div class="row">
            <span class="lb">{{ t('pages.ghActions.branches') }}</span>
            <el-input v-model="branches" size="small" :placeholder="t('pages.ghActions.branchesHint')" />
          </div>

          <div class="row">
            <span class="lb">{{ t('pages.ghActions.runsOn') }}</span>
            <el-select v-model="runsOn" size="small" class="sel">
              <el-option label="ubuntu-latest" value="ubuntu-latest" />
              <el-option label="windows-latest" value="windows-latest" />
              <el-option label="macos-latest" value="macos-latest" />
            </el-select>
          </div>

          <div v-if="template === 'node' || template === 'dotnet'" class="row">
            <span class="lb">{{ t('pages.ghActions.versions') }}</span>
            <el-input v-model="versions" size="small" :placeholder="t('pages.ghActions.versionsHint')" />
          </div>

          <div v-if="template === 'node'" class="row">
            <span class="lb">{{ t('pages.ghActions.packageManager') }}</span>
            <el-select v-model="packageManager" size="small" class="sel">
              <el-option label="npm" value="npm" />
              <el-option label="pnpm" value="pnpm" />
              <el-option label="yarn" value="yarn" />
            </el-select>
          </div>

          <div v-if="template === 'node'" class="row">
            <span class="lb">{{ t('pages.ghActions.workingDirectory') }}</span>
            <el-input v-model="workingDirectory" size="small" :placeholder="t('pages.ghActions.workingDirectoryHint')" />
          </div>

          <div v-if="template === 'node' || template === 'dotnet'" class="row">
            <span class="lb">{{ t('pages.ghActions.cache') }}</span>
            <el-switch v-model="cache" size="small" />
          </div>

          <template v-if="template === 'deploy'">
            <div class="row">
              <span class="lb">{{ t('pages.ghActions.deployPort') }}</span>
              <el-input v-model="deployPort" size="small" />
            </div>
            <div class="row">
              <span class="lb">{{ t('pages.ghActions.deployPath') }}</span>
              <el-input v-model="deployPath" size="small" />
            </div>
            <div class="row row-top">
              <span class="lb">{{ t('pages.ghActions.deployCommand') }}</span>
              <el-input v-model="deployCommand" type="textarea" :rows="3" size="small" />
            </div>
            <p class="hint">{{ t('pages.ghActions.deployCommandHint') }}</p>
          </template>

          <div class="row">
            <span class="lb">{{ t('pages.ghActions.onPullRequest') }}</span>
            <el-checkbox v-model="onPullRequest" size="small" />
          </div>

          <div class="row">
            <span class="lb">{{ t('pages.ghActions.onDispatch') }}</span>
            <el-checkbox v-model="onDispatch" size="small" />
          </div>
        </div>
      </el-card>

      <!-- 右：输出 -->
      <el-card shadow="never" class="panel output-panel">
        <template #header>
          <div class="panel-header">
            <span class="panel-title">{{ t('pages.ghActions.output') }}</span>
            <span class="panel-actions">
              <el-button size="small" text :icon="CopyDocument" @click="copyYaml">{{ t('pages.ghActions.copy') }}</el-button>
              <el-button size="small" text :disabled="!fileBridgeAvailable" :icon="DocumentChecked" @click="saveYaml">
                {{ t('pages.ghActions.save') }}
              </el-button>
            </span>
          </div>
        </template>
        <div class="code-wrap">
          <CodeEditor :model-value="yaml" language="yaml" readonly />
        </div>
      </el-card>
    </div>

    <div class="note">
      <span class="note-title">{{ t('pages.ghActions.noteTitle') }}</span>
      <ul class="note-list">
        <li>{{ t('pages.ghActions.noteMatrix') }}</li>
        <li>{{ t('pages.ghActions.noteCache') }}</li>
        <li>{{ t('pages.ghActions.noteSecrets') }}</li>
        <li>{{ t('pages.ghActions.notePath') }}</li>
      </ul>
    </div>
  </div>
</template>

<style scoped lang="scss">
.gha-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
  overflow: auto;
}

.columns-wrap {
  display: grid;
  grid-template-columns: minmax(340px, 420px) minmax(0, 1fr);
  gap: 12px;
  align-items: stretch;
}

.panel {
  min-width: 0;

  :deep(.el-card__body) {
    padding: 12px 16px;
  }
}

.panel-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.panel-actions {
  display: flex;
  gap: 4px;
}

.panel-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.template-group {
  flex-wrap: wrap;
}

.rows {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.row {
  display: flex;
  align-items: center;
  gap: 12px;
  min-height: 30px;
}

.row-top {
  align-items: flex-start;
}

.lb {
  flex: 0 0 96px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  white-space: nowrap;
}

.sel {
  flex: 1;
  min-width: 0;
}

.hint {
  margin: 0;
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-secondary);
}

.output-panel {
  display: flex;
  flex-direction: column;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
    padding-top: 0;
  }
}

.code-wrap {
  flex: 1;
  min-height: 420px;
}

.note {
  flex-shrink: 0;
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.note-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-secondary);
}

.note-list {
  margin: 0;
  padding-left: 18px;
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}
</style>
