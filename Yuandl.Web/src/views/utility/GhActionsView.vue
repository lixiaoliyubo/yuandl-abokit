<script setup lang="ts">
/**
 * 流水线配置生成器 —— 通用版：平台（GitHub / Gitee / GitLab）× 技术栈 × 任务组合。
 *
 * 🔴 本页不含任何平台语法：表单只产出 `PipelineOptions`（见 `utils/pipeline/types.ts`），
 *    三个平台各自的 YAML 由 `utils/pipeline/{github,gitee,gitlab}.ts` 渲染。
 *    要改生成结果去改 emitter，要加技术栈去改 `presets.ts` —— 都不用动这里。
 */

import CodeEditor from '@/components/CodeEditor.vue'
import {
  buildPipeline,
  configFileName,
  configLocation,
  defaultOptions,
  PLATFORMS,
  stackPreset,
  STACK_PRESETS,
} from '@/utils/pipeline'
import type { PipelineOptions, StackId, TaskId } from '@/utils/pipeline'
import { CopyDocument, DocumentChecked } from '@element-plus/icons-vue'
import { supportsFileSystemAccess, pickSave, writeText, copyText } from '@/api/web'

defineOptions({ name: 'utility-gh-actions' })

const { t } = useI18n()

/** 表单模型（整体 reactive，避免十几个 ref 互相 watch） */
const options = reactive<PipelineOptions>(defaultOptions('github'))

/** 生成结果 */
const yaml = computed(() => buildPipeline(options))

const fileBridgeAvailable = computed(() => supportsFileSystemAccess())

/** 任务顺序（与生成器一致，勾选顺序不影响输出） */
const TASKS: readonly TaskId[] = ['install', 'lint', 'build', 'test', 'package', 'docker', 'deploy', 'release']

/** 任务 → 词条 key */
const TASK_LABELS: Record<TaskId, string> = {
  install: 'taskInstall',
  lint: 'taskLint',
  build: 'taskBuild',
  test: 'taskTest',
  package: 'taskPackage',
  docker: 'taskDocker',
  deploy: 'taskDeploy',
  release: 'taskRelease',
}

/** 当前技术栈预设（决定缓存目录等能力的显隐） */
const preset = computed(() => stackPreset(options.stack))

/** 任务是否勾选 */
function has(task: TaskId): boolean {
  return options.tasks.includes(task)
}

/** 切换平台：只重置与平台绑定的默认值，不覆盖用户已经改过的字段 */
watch(
  () => options.platform,
  (value, old) => {
    const prev = defaultOptions(old)
    const next = defaultOptions(value)
    if (options.branches === prev.branches) options.branches = next.branches
    if (options.imageName === prev.imageName) options.imageName = next.imageName
    if (options.registry === prev.registry) options.registry = next.registry
    // Gitee 的构建容器只有 2GiB，防坑参数跟着平台走
    options.useMirror = next.useMirror
    options.heapMb = next.heapMb
    options.rayonSingle = next.rayonSingle
  },
)

/** 切换技术栈：整组带入该栈的默认命令与默认任务 */
watch(
  () => options.stack,
  (value) => {
    const next = stackPreset(value as StackId)
    options.runtimeVersions = next.runtime
    options.installCommand = next.install
    options.lintCommand = next.lint
    options.buildCommand = next.build
    options.testCommand = next.test
    options.artifactPaths = next.artifact
    options.tasks = [...next.tasks]
  },
)

/** 落盘位置（顶部提示 + 另存为默认值） */
const location = computed(() => configLocation(options))

/** 复制 YAML */
async function copyYaml(): Promise<void> {
  try {
    await copyText(yaml.value)
    ElMessage.success(t('pages.ghActions.copied'))
  } catch (error) {
    ElMessage.error(t('pages.ghActions.copyFailed', { msg: error instanceof Error ? error.message : String(error) }))
  }
}

/** 另存为 YAML 文件 */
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
      fileName: configFileName(options),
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
          <span class="panel-title">{{ t('pages.ghActions.basic') }}</span>
        </template>

        <div class="rows">
          <div class="row">
            <span class="lb">{{ t('pages.ghActions.platform') }}</span>
            <el-radio-group v-model="options.platform" size="small" class="grow">
              <el-radio-button v-for="item in PLATFORMS" :key="item.id" :value="item.id">{{ item.label }}</el-radio-button>
            </el-radio-group>
          </div>

          <div class="row">
            <span class="lb">{{ t('pages.ghActions.stack') }}</span>
            <el-select v-model="options.stack" size="small" class="sel">
              <el-option v-for="item in STACK_PRESETS" :key="item.id" :label="item.label" :value="item.id" />
            </el-select>
          </div>

          <div class="row">
            <span class="lb">{{ t('pages.ghActions.pipelineName') }}</span>
            <el-input v-model="options.name" size="small" :placeholder="t('pages.ghActions.namePlaceholder')" />
          </div>

          <div class="row">
            <span class="lb">{{ t('pages.ghActions.branches') }}</span>
            <el-input v-model="options.branches" size="small" :placeholder="t('pages.ghActions.branchesHint')" />
          </div>

          <div class="row">
            <span class="lb">{{ t('pages.ghActions.env') }}</span>
            <el-checkbox v-model="options.onPullRequest" size="small">{{ t('pages.ghActions.onPullRequest') }}</el-checkbox>
            <el-checkbox v-model="options.onManual" size="small">{{ t('pages.ghActions.onManual') }}</el-checkbox>
          </div>

          <!-- 运行环境 -->
          <div class="group-title">{{ t('pages.ghActions.env') }}</div>

          <div v-if="preset.runtime !== ''" class="row">
            <span class="lb">{{ t('pages.ghActions.runtimeVersions') }}</span>
            <el-input
              v-model="options.runtimeVersions"
              size="small"
              :placeholder="options.platform === 'gitee' ? t('pages.ghActions.versionsHintGitee') : t('pages.ghActions.runtimeVersionsHint')"
            />
          </div>

          <div class="row">
            <span class="lb">{{ t('pages.ghActions.workingDirectory') }}</span>
            <el-input v-model="options.workingDirectory" size="small" :placeholder="t('pages.ghActions.workingDirectoryHint')" />
          </div>

          <div v-if="preset.cachePath !== ''" class="row">
            <span class="lb">{{ t('pages.ghActions.cache') }}</span>
            <el-switch v-model="options.cache" size="small" />
          </div>

          <!-- 任务 -->
          <div class="group-title">{{ t('pages.ghActions.tasks') }}</div>

          <el-checkbox-group v-model="options.tasks" size="small" class="task-group">
            <el-checkbox v-for="task in TASKS" :key="task" :value="task">{{ t(`pages.ghActions.${TASK_LABELS[task]}`) }}</el-checkbox>
          </el-checkbox-group>

          <template v-if="has('install')">
            <div class="row">
              <span class="lb">{{ t('pages.ghActions.installCommand') }}</span>
              <el-input v-model="options.installCommand" size="small" :placeholder="t('pages.ghActions.commandPlaceholder')" />
            </div>
          </template>
          <template v-if="has('lint')">
            <div class="row">
              <span class="lb">{{ t('pages.ghActions.lintCommand') }}</span>
              <el-input v-model="options.lintCommand" size="small" :placeholder="t('pages.ghActions.commandPlaceholder')" />
            </div>
          </template>
          <template v-if="has('build')">
            <div class="row">
              <span class="lb">{{ t('pages.ghActions.buildCommand') }}</span>
              <el-input v-model="options.buildCommand" size="small" :placeholder="t('pages.ghActions.commandPlaceholder')" />
            </div>
          </template>
          <template v-if="has('test')">
            <div class="row">
              <span class="lb">{{ t('pages.ghActions.testCommand') }}</span>
              <el-input v-model="options.testCommand" size="small" :placeholder="t('pages.ghActions.commandPlaceholder')" />
            </div>
          </template>

          <!-- 产物 -->
          <template v-if="has('package')">
            <div class="group-title">{{ t('pages.ghActions.artifact') }}</div>
            <div class="row">
              <span class="lb">{{ t('pages.ghActions.artifactPaths') }}</span>
              <el-input v-model="options.artifactPaths" size="small" :placeholder="t('pages.ghActions.artifactPathsHint')" />
            </div>
            <div class="row">
              <span class="lb">{{ t('pages.ghActions.packageFormat') }}</span>
              <el-select v-model="options.packageFormat" size="small" class="sel">
                <el-option :label="t('pages.ghActions.packageNone')" value="none" />
                <el-option label="zip" value="zip" />
                <el-option label="tar.gz" value="tar" />
              </el-select>
            </div>
            <div v-if="options.stack === 'dotnet'" class="row">
              <span class="lb">{{ t('pages.ghActions.project') }}</span>
              <el-input v-model="options.project" size="small" placeholder="src/App/App.csproj" />
            </div>
            <div v-if="options.stack === 'dotnet'" class="row">
              <span class="lb">{{ t('pages.ghActions.rid') }}</span>
              <el-select v-model="options.rid" size="small" class="sel" filterable allow-create>
                <el-option label="win-x64" value="win-x64" />
                <el-option label="linux-x64" value="linux-x64" />
                <el-option label="linux-arm64" value="linux-arm64" />
                <el-option label="osx-x64" value="osx-x64" />
                <el-option label="osx-arm64" value="osx-arm64" />
              </el-select>
            </div>
            <div v-if="options.stack === 'dotnet'" class="row">
              <span class="lb">{{ t('pages.ghActions.selfContained') }}</span>
              <el-switch v-model="options.selfContained" size="small" />
            </div>
          </template>

          <!-- Docker -->
          <template v-if="has('docker')">
            <div class="group-title">{{ t('pages.ghActions.dockerTitle') }}</div>
            <div class="row">
              <span class="lb">{{ t('pages.ghActions.imageName') }}</span>
              <el-input v-model="options.imageName" size="small" :placeholder="t('pages.ghActions.imageNameHint')" />
            </div>
            <div class="row">
              <span class="lb">{{ t('pages.ghActions.registry') }}</span>
              <el-input v-model="options.registry" size="small" placeholder="ghcr.io / docker.io" />
            </div>
            <div class="row">
              <span class="lb">{{ t('pages.ghActions.dockerfile') }}</span>
              <el-input v-model="options.dockerfile" size="small" placeholder="Dockerfile" />
            </div>
          </template>

          <!-- 部署 -->
          <template v-if="has('deploy')">
            <div class="group-title">{{ t('pages.ghActions.deployTitle') }}</div>
            <div class="row">
              <span class="lb">{{ t('pages.ghActions.deployPort') }}</span>
              <el-input v-model="options.deployPort" size="small" />
            </div>
            <div class="row">
              <span class="lb">{{ t('pages.ghActions.deployPath') }}</span>
              <el-input v-model="options.deployPath" size="small" />
            </div>
            <div class="row row-top">
              <span class="lb">{{ t('pages.ghActions.deployCommand') }}</span>
              <el-input v-model="options.deployCommand" type="textarea" :rows="3" size="small" />
            </div>
            <p class="hint">{{ t('pages.ghActions.deployCommandHint') }}</p>
          </template>

          <!-- 发布 -->
          <template v-if="has('release')">
            <div class="group-title">{{ t('pages.ghActions.releaseTitle') }}</div>
            <div class="row">
              <span class="lb">{{ t('pages.ghActions.versionPrefix') }}</span>
              <el-input v-model="options.versionPrefix" size="small" class="sel" />
            </div>
            <div class="row">
              <span class="lb">{{ t('pages.ghActions.createRelease') }}</span>
              <el-switch v-model="options.createRelease" size="small" />
            </div>
            <p class="hint">{{ t('pages.ghActions.versionHint') }}</p>
          </template>

          <!-- Gitee 防坑 -->
          <template v-if="options.platform === 'gitee'">
            <div class="group-title">{{ t('pages.ghActions.giteeTitle') }}</div>
            <div class="row">
              <span class="lb">{{ t('pages.ghActions.useMirror') }}</span>
              <el-switch v-model="options.useMirror" size="small" />
            </div>
            <div class="row">
              <span class="lb">{{ t('pages.ghActions.heapMb') }}</span>
              <el-select v-model="options.heapMb" size="small" class="sel">
                <el-option :label="t('pages.ghActions.heapMbOff')" :value="0" />
                <el-option label="1024 MB" :value="1024" />
                <el-option label="1280 MB" :value="1280" />
                <el-option label="1536 MB" :value="1536" />
              </el-select>
            </div>
            <div class="row">
              <span class="lb">{{ t('pages.ghActions.rayonSingle') }}</span>
              <el-switch v-model="options.rayonSingle" size="small" />
            </div>
            <div v-if="options.stack === 'dotnet'" class="row">
              <span class="lb">{{ t('pages.ghActions.enableWindowsTargeting') }}</span>
              <el-switch v-model="options.enableWindowsTargeting" size="small" />
            </div>
            <div v-if="options.stack === 'dotnet'" class="row">
              <span class="lb">{{ t('pages.ghActions.solution') }}</span>
              <el-input v-model="options.solution" size="small" placeholder="App.sln" />
            </div>
            <p class="hint">{{ t('pages.ghActions.giteeGuardHint') }}</p>
          </template>
        </div>
      </el-card>

      <!-- 右：输出 -->
      <el-card shadow="never" class="panel output-panel">
        <template #header>
          <div class="panel-header">
            <span class="panel-title">
              {{ t('pages.ghActions.output') }}
              <span class="path">{{ location }}</span>
            </span>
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
        <li>{{ t('pages.ghActions.noteCommands') }}</li>
        <li>{{ t('pages.ghActions.noteSecrets') }}</li>
        <li>{{ t('pages.ghActions.noteMatrix') }}</li>
        <li v-if="options.platform === 'github'">{{ t('pages.ghActions.notePathGithub') }}</li>
        <li v-else-if="options.platform === 'gitee'">{{ t('pages.ghActions.notePathGitee') }}</li>
        <li v-else>{{ t('pages.ghActions.notePathGitlab') }}</li>
        <template v-if="options.platform === 'gitee'">
          <li>{{ t('pages.ghActions.noteGiteeChain') }}</li>
          <li>{{ t('pages.ghActions.noteGiteeOom') }}</li>
          <li>{{ t('pages.ghActions.noteGiteeRelease') }}</li>
        </template>
        <li v-if="options.platform === 'gitlab' && has('docker')">{{ t('pages.ghActions.noteGitlabDocker') }}</li>
      </ul>
    </div>
  </div>
</template>

<style scoped lang="scss">
.gha-page {
  display: flex;
  flex-direction: column;
  gap: 10px;
  height: 100%;
  min-height: 0;
}

.columns-wrap {
  flex: 1;
  min-height: 0;
  display: grid;
  grid-template-columns: minmax(340px, 440px) minmax(0, 1fr);
  gap: 12px;
}

.panel {
  min-width: 0;
  min-height: 0;

  :deep(.el-card__body) {
    padding: 12px 16px;
  }
}

.form-panel {
  display: flex;
  flex-direction: column;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    overflow: auto;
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
  flex-shrink: 0;
  gap: 4px;
}

.panel-title {
  display: flex;
  align-items: baseline;
  gap: 8px;
  min-width: 0;
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.path {
  overflow: hidden;
  font-family: var(--yd-font-mono, monospace);
  font-size: var(--yd-font-xs);
  font-weight: 400;
  color: var(--el-text-color-secondary);
  text-overflow: ellipsis;
  white-space: nowrap;
}

.rows {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.group-title {
  margin-top: 4px;
  padding-top: 10px;
  border-top: 1px solid var(--el-border-color-lighter);
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.row {
  display: flex;
  align-items: center;
  gap: 10px;
  min-height: 30px;
}

.row-top {
  align-items: flex-start;
}

.lb {
  flex: 0 0 92px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  white-space: nowrap;
}

.sel {
  flex: 1;
  min-width: 0;
}

.grow {
  flex: 1;
  min-width: 0;
  flex-wrap: wrap;
}

.task-group {
  display: flex;
  flex-wrap: wrap;
  gap: 4px 14px;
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
  min-height: 0;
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
