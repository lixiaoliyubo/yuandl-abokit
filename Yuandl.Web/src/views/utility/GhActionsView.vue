<script setup lang="ts">
/**
 * 流水线配置生成器 —— 纯前端：选平台（GitHub Actions / Gitee Go）+ 模板 + 填表单，
 * 右侧实时生成 YAML，可复制或存成 `.yml`。
 *
 * 🔴 生成逻辑全在 `utils/ghActionsTemplates.ts`（GitHub）与 `utils/giteePipeline.ts`
 *    （Gitee Go，以本仓库实战跑通的 master-pipeline.yml 为黄金样本，内置 OOM 防坑
 *    参数）；本页只做表单与展示，不拼 YAML。
 */

import CodeEditor from '@/components/CodeEditor.vue'
import { buildWorkflow } from '@/utils/ghActionsTemplates'
import type { PackageManager, WorkflowOptions, WorkflowTemplate } from '@/utils/ghActionsTemplates'
import { buildGiteePipeline } from '@/utils/giteePipeline'
import type { GiteePipelineOptions } from '@/utils/giteePipeline'
import { CopyDocument, DocumentChecked } from '@element-plus/icons-vue'
import { supportsFileSystemAccess, pickSave, writeText, copyText } from '@/api/web'

defineOptions({ name: 'utility-gh-actions' })

const { t } = useI18n()

const fileBridgeAvailable = computed(() => supportsFileSystemAccess())

/** 目标平台 */
type PipelinePlatform = 'github' | 'gitee'
const platform = ref<PipelinePlatform>('github')
const isGitee = computed(() => platform.value === 'gitee')

/** 各模板的默认运行时版本（切换模板/平台时自动带出，避免出现空版本号） */
const DEFAULT_VERSIONS: Record<WorkflowTemplate, string> = {
  node: '20',
  dotnet: '8.0.x',
  docker: '',
  deploy: '',
}
/** Gitee 侧的版本默认值：node 模板填 Node 版本，dotnet 模板填 SDK 版本 */
const GITEE_VERSIONS: Record<'node' | 'dotnet', string> = {
  node: '20.19.0',
  dotnet: '8.0',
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

// ---- Gitee Go 专用字段 ----
const solution = ref('MyApp.sln')
const project = ref('src/MyApp/MyApp.csproj')
const rid = ref('win-x64')
const selfContained = ref(false)
const enableWindowsTargeting = ref(true)
const buildFrontend = ref(true)
const buildScript = ref('npm run build')
const useMirror = ref(true)
const heapMb = ref(1280)
const rayonSingle = ref(true)
const useCache = ref(false)
const versionPrefix = ref('0.1')
const createRelease = ref(true)

/** 切平台：带出对应平台的默认版本；Gitee 没有 docker/deploy 模板，回落 node */
watch(platform, (value) => {
  if (value === 'gitee') {
    if (template.value === 'docker' || template.value === 'deploy') template.value = 'node'
    versions.value = GITEE_VERSIONS[template.value as 'node' | 'dotnet']
    if (branches.value === 'main') branches.value = 'master'
  } else {
    versions.value = DEFAULT_VERSIONS[template.value]
  }
})

/** 切模板：带出该平台默认版本号 */
watch(template, (value) => {
  versions.value = isGitee.value ? GITEE_VERSIONS[value as 'node' | 'dotnet'] : DEFAULT_VERSIONS[value]
})

/** 表单 → GitHub 生成器参数 */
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

/** 表单 → Gitee 生成器参数 */
const giteeOptions = computed<GiteePipelineOptions>(() => ({
  template: template.value as 'node' | 'dotnet',
  name: workflowName.value,
  branches: branches.value,
  versions: versions.value,
  workingDirectory: workingDirectory.value,
  buildScript: buildScript.value,
  solution: solution.value,
  project: project.value,
  rid: rid.value,
  selfContained: selfContained.value,
  enableWindowsTargeting: enableWindowsTargeting.value,
  buildFrontend: buildFrontend.value,
  useMirror: useMirror.value,
  heapMb: heapMb.value,
  rayonSingle: rayonSingle.value,
  useCache: useCache.value,
  versionPrefix: versionPrefix.value,
  createRelease: createRelease.value,
}))

/** 生成的 YAML */
const yaml = computed(() => (isGitee.value ? buildGiteePipeline(giteeOptions.value) : buildWorkflow(options.value)))

/** 保存时用的文件名：GitHub 按 workflow 名派生；Gitee 按「分支-pipeline.yml」 */
const fileName = computed(() => {
  if (isGitee.value) {
    const branch = branches.value.split(',')[0]?.trim() || 'master'
    return `${branch}-pipeline.yml`
  }
  const slug = workflowName.value
    .trim()
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-+|-+$/g, '')
  return `${slug || 'ci'}.yml`
})

/** 复制 YAML */
async function copyYaml(): Promise<void> {
  try {
    await copyText(yaml.value)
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
    const picked = await pickSave({
      title: t('pages.ghActions.pickSaveTitle'),
      filter: [
        t('pages.ghActions.filterYamlDesc'),
        t('pages.ghActions.filterYamlPattern'),
        t('pages.ghActions.filterAllDesc'),
        t('pages.ghActions.filterAllPattern'),
      ].join('|'),
      fileName: fileName.value,
    })
    if (picked.canceled || !picked.item) return
    const written = await writeText(picked.item, yaml.value)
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
          <div class="row">
            <span class="lb">{{ t('pages.ghActions.platform') }}</span>
            <el-radio-group v-model="platform" size="small">
              <el-radio-button value="github">GitHub Actions</el-radio-button>
              <el-radio-button value="gitee">Gitee Go</el-radio-button>
            </el-radio-group>
          </div>

          <el-radio-group v-model="template" size="small" class="template-group">
            <el-radio-button value="node">{{ t('pages.ghActions.templateNode') }}</el-radio-button>
            <el-radio-button value="dotnet">{{ t('pages.ghActions.templateDotnet') }}</el-radio-button>
            <el-radio-button v-if="!isGitee" value="docker">{{ t('pages.ghActions.templateDocker') }}</el-radio-button>
            <el-radio-button v-if="!isGitee" value="deploy">{{ t('pages.ghActions.templateDeploy') }}</el-radio-button>
          </el-radio-group>

          <div class="row">
            <span class="lb">{{ t('pages.ghActions.workflowName') }}</span>
            <el-input v-model="workflowName" size="small" :placeholder="t('pages.ghActions.namePlaceholder')" />
          </div>

          <div class="row">
            <span class="lb">{{ t('pages.ghActions.branches') }}</span>
            <el-input v-model="branches" size="small" :placeholder="t('pages.ghActions.branchesHint')" />
          </div>

          <div v-if="!isGitee" class="row">
            <span class="lb">{{ t('pages.ghActions.runsOn') }}</span>
            <el-select v-model="runsOn" size="small" class="sel">
              <el-option label="ubuntu-latest" value="ubuntu-latest" />
              <el-option label="windows-latest" value="windows-latest" />
              <el-option label="macos-latest" value="macos-latest" />
            </el-select>
          </div>

          <div v-if="template === 'node' || template === 'dotnet'" class="row">
            <span class="lb">{{ t('pages.ghActions.versions') }}</span>
            <el-input v-model="versions" size="small" :placeholder="isGitee ? t('pages.ghActions.versionsHintGitee') : t('pages.ghActions.versionsHint')" />
          </div>

          <!-- Gitee 专用：前端构建与防坑参数 -->
          <template v-if="isGitee">
            <div v-if="template === 'node' || (template === 'dotnet' && buildFrontend)" class="row">
              <span class="lb">{{ t('pages.ghActions.workingDirectory') }}</span>
              <el-input v-model="workingDirectory" size="small" :placeholder="t('pages.ghActions.workingDirectoryHint')" />
            </div>
            <div v-if="template === 'node' || (template === 'dotnet' && buildFrontend)" class="row">
              <span class="lb">{{ t('pages.ghActions.buildScript') }}</span>
              <el-input v-model="buildScript" size="small" />
            </div>

            <template v-if="template === 'dotnet'">
              <div class="row">
                <span class="lb">{{ t('pages.ghActions.solution') }}</span>
                <el-input v-model="solution" size="small" />
              </div>
              <div class="row">
                <span class="lb">{{ t('pages.ghActions.project') }}</span>
                <el-input v-model="project" size="small" />
              </div>
              <div class="row">
                <span class="lb">{{ t('pages.ghActions.rid') }}</span>
                <el-select v-model="rid" size="small" class="sel" filterable allow-create>
                  <el-option label="win-x64" value="win-x64" />
                  <el-option label="win-x86" value="win-x86" />
                  <el-option label="linux-x64" value="linux-x64" />
                  <el-option label="osx-x64" value="osx-x64" />
                </el-select>
              </div>
              <div class="row">
                <span class="lb">{{ t('pages.ghActions.selfContained') }}</span>
                <el-switch v-model="selfContained" size="small" />
              </div>
              <div class="row">
                <span class="lb">{{ t('pages.ghActions.enableWindowsTargeting') }}</span>
                <el-switch v-model="enableWindowsTargeting" size="small" />
              </div>
              <div class="row">
                <span class="lb">{{ t('pages.ghActions.buildFrontend') }}</span>
                <el-switch v-model="buildFrontend" size="small" />
              </div>
            </template>

            <div class="row">
              <span class="lb">{{ t('pages.ghActions.useMirror') }}</span>
              <el-switch v-model="useMirror" size="small" />
            </div>
            <div class="row">
              <span class="lb">{{ t('pages.ghActions.heapMb') }}</span>
              <el-select v-model="heapMb" size="small" class="sel">
                <el-option :label="t('pages.ghActions.heapMbOff')" :value="0" />
                <el-option label="1024 MB" :value="1024" />
                <el-option label="1280 MB（推荐）" :value="1280" />
                <el-option label="1536 MB" :value="1536" />
              </el-select>
            </div>
            <div class="row">
              <span class="lb">{{ t('pages.ghActions.rayonSingle') }}</span>
              <el-switch v-model="rayonSingle" size="small" />
            </div>
            <div class="row">
              <span class="lb">{{ t('pages.ghActions.useCache') }}</span>
              <el-switch v-model="useCache" size="small" />
            </div>
            <p class="hint">{{ t('pages.ghActions.giteeGuardHint') }}</p>

            <div class="row">
              <span class="lb">{{ t('pages.ghActions.versionPrefix') }}</span>
              <el-input v-model="versionPrefix" size="small" class="sel" />
            </div>
            <div class="row">
              <span class="lb">{{ t('pages.ghActions.createRelease') }}</span>
              <el-switch v-model="createRelease" size="small" />
            </div>
          </template>

          <!-- GitHub 专用 -->
          <template v-if="!isGitee">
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
          </template>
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
      <ul v-if="!isGitee" class="note-list">
        <li>{{ t('pages.ghActions.noteMatrix') }}</li>
        <li>{{ t('pages.ghActions.noteCache') }}</li>
        <li>{{ t('pages.ghActions.noteSecrets') }}</li>
        <li>{{ t('pages.ghActions.notePath') }}</li>
      </ul>
      <ul v-else class="note-list">
        <li>{{ t('pages.ghActions.noteGiteePath') }}</li>
        <li>{{ t('pages.ghActions.noteGiteeChain') }}</li>
        <li>{{ t('pages.ghActions.noteGiteeOom') }}</li>
        <li>{{ t('pages.ghActions.noteGiteeCache') }}</li>
        <li>{{ t('pages.ghActions.noteGiteeRelease') }}</li>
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
