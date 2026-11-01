<!--
  工具：流水线配置生成（菜单：其他工具）
  路由：/utility/gh-actions
  前后端链路：@/api/web
-->

<script setup lang="ts">
/**
 * 流水线配置生成器 —— 通用版：CI 宿主 × 场景 × 构建矩阵 × 发布渠道。
 *
 * 🔴 本页不含任何平台语法：表单只产出 `PipelineOptions`（见 `utils/pipeline/types.ts`），
 *    三个平台各自的 YAML 由 `utils/pipeline/{github,gitee,gitlab}.ts` 渲染。
 *    要改生成结果去改 emitter，要加技术栈/场景去改 `presets.ts` —— 都不用动这里。
 *
 * 表单按「用户的心智顺序」分组：
 *   场景（一键预置）→ 仓库信息 → 构建矩阵（出几个平台的包）→ 任务 → 发布渠道（发到哪）
 */

import CodeEditor from '@/components/CodeEditor.vue'
import {
  applyScenario,
  applyStack,
  ARCH_LABEL,
  ARCH_ORDER,
  buildPipeline,
  buildTargets,
  configFileName,
  configLocation,
  defaultOptions,
  OS_META,
  OS_ORDER,
  PLATFORMS,
  PUBLISH_TARGETS,
  SCENARIOS,
  scenarioMeta,
  stackPreset,
  STACK_PRESETS,
} from '@/utils/pipeline'
import type { PipelineOptions, PublishTargetId, ScenarioId, StackId, TaskId } from '@/utils/pipeline'
import { CopyDocument, DocumentChecked } from '@element-plus/icons-vue'
import { copyText, pickSave, supportsFileSystemAccess, writeText } from '@/api/web'

defineOptions({ name: 'utility-gh-actions' })

const { t } = useI18n()

/** 表单模型（整体 reactive，避免二十几个 ref 互相 watch） */
const options = reactive<PipelineOptions>(defaultOptions('github', 'desktop'))

/** 生成结果 */
const yaml = computed(() => buildPipeline(options))

const fileBridgeAvailable = computed(() => supportsFileSystemAccess())

/** 构建矩阵展开结果（OS × 架构） */
const targets = computed(() => buildTargets(options.oses, options.arches))

/** 当前技术栈 / 场景预设 */
const preset = computed(() => stackPreset(options.stack))
const scene = computed(() => scenarioMeta(options.scenario))

/** 任务顺序（与生成器一致，勾选顺序不影响输出） */
const TASKS: readonly TaskId[] = ['install', 'lint', 'build', 'test', 'package']

/** 任务 → 词条 key */
const TASK_LABELS: Record<TaskId, string> = {
  install: 'taskInstall',
  lint: 'taskLint',
  build: 'taskBuild',
  test: 'taskTest',
  package: 'taskPackage',
}

/** 发布渠道 → 模型字段（八个开关字段名不统一，用映射收敛） */
const PUB_FIELD: Record<PublishTargetId, keyof PipelineOptions> = {
  release: 'publishRelease',
  docker: 'publishDocker',
  npm: 'publishNpm',
  nuget: 'publishNuget',
  pypi: 'publishPypi',
  pages: 'publishPages',
  oss: 'publishOss',
  ssh: 'publishSsh',
}

/** 渠道是否勾选 */
function pubEnabled(id: PublishTargetId): boolean {
  return options[PUB_FIELD[id]] === true
}

/** 切换渠道 */
function setPub(id: PublishTargetId, value: boolean): void {
  ;(options as unknown as Record<string, boolean>)[PUB_FIELD[id] as string] = value
}

/** 任务是否勾选 */
function has(task: TaskId): boolean {
  return options.tasks.includes(task)
}

/** 切换场景：整组带入默认值（名称、分支不动） */
watch(
  () => options.scenario,
  (value) => applyScenario(options, value),
)

/** 切换技术栈：只换命令与产物 */
watch(
  () => options.stack,
  (value) => applyStack(options, value as StackId),
)

/** 切换平台：重置与平台绑定的默认值（分支、镜像仓库、Gitee 防坑参数） */
watch(
  () => options.platform,
  (value, old) => {
    const prev = defaultOptions(old, options.scenario)
    const next = defaultOptions(value, options.scenario)
    if (options.branches === prev.branches) options.branches = next.branches
    if (options.registries === prev.registries) options.registries = next.registries
    if (options.imageName === prev.imageName) options.imageName = next.imageName
    if (options.releaseHosts.length === 1 && options.releaseHosts[0] === old) options.releaseHosts = [value]
    options.useMirror = next.useMirror
    options.heapMb = next.heapMb
    options.rayonSingle = next.rayonSingle
    options.enableWindowsTargeting = next.enableWindowsTargeting
  },
)

/** 落盘位置（顶部提示 + 另存为默认值） */
const location = computed(() => configLocation(options))

/** 场景下拉的显示名 */
function scenarioLabel(id: ScenarioId): string {
  return t(`pages.ghActions.${scenarioMeta(id).labelKey}`)
}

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
          <span class="panel-title">{{ t('pages.ghActions.panelConfig') }}</span>
        </template>

        <div class="rows">
          <!-- 场景 -->
          <div class="row">
            <span class="lb">{{ t('pages.ghActions.scenario') }}</span>
            <el-select v-model="options.scenario" class="sel">
              <el-option v-for="item in SCENARIOS" :key="item.id" :label="scenarioLabel(item.id)" :value="item.id" />
            </el-select>
          </div>
          <p class="hint">{{ t(`pages.ghActions.${scene.hintKey}`) }}</p>

          <!-- 平台与仓库 -->
          <div class="group-title">{{ t('pages.ghActions.groupRepo') }}</div>

          <div class="row">
            <span class="lb">{{ t('pages.ghActions.platform') }}</span>
            <el-radio-group v-model="options.platform" class="grow" size="small">
              <el-radio-button v-for="item in PLATFORMS" :key="item.id" :value="item.id">{{ item.label }}</el-radio-button>
            </el-radio-group>
          </div>

          <div class="row">
            <span class="lb">{{ t('pages.ghActions.pipelineName') }}</span>
            <el-input v-model="options.name" :placeholder="t('pages.ghActions.namePlaceholder')" />
          </div>

          <div class="row">
            <span class="lb">{{ t('pages.ghActions.branches') }}</span>
            <el-input v-model="options.branches" :placeholder="t('pages.ghActions.branchesHint')" />
          </div>

          <div class="row">
            <span class="lb">{{ t('pages.ghActions.trigger') }}</span>
            <el-checkbox v-model="options.onPullRequest">{{ t('pages.ghActions.onPullRequest') }}</el-checkbox>
            <el-checkbox v-model="options.onManual">{{ t('pages.ghActions.onManual') }}</el-checkbox>
          </div>

          <!-- 构建矩阵 -->
          <div class="group-title">{{ t('pages.ghActions.groupMatrix') }}</div>

          <div class="row">
            <span class="lb">{{ t('pages.ghActions.stack') }}</span>
            <el-select v-model="options.stack" class="sel">
              <el-option v-for="item in STACK_PRESETS" :key="item.id" :label="item.label" :value="item.id" />
            </el-select>
          </div>

          <div v-if="preset.runtime !== ''" class="row">
            <span class="lb">{{ t('pages.ghActions.runtimeVersions') }}</span>
            <el-input
              v-model="options.runtimeVersions"
              :placeholder="options.platform === 'gitee' ? t('pages.ghActions.versionsHintGitee') : t('pages.ghActions.runtimeVersionsHint')"
            />
          </div>

          <div class="row">
            <span class="lb">{{ t('pages.ghActions.oses') }}</span>
            <el-checkbox-group v-model="options.oses" class="grow">
              <el-checkbox v-for="os in OS_ORDER" :key="os" :value="os">{{ OS_META[os].label }}</el-checkbox>
            </el-checkbox-group>
          </div>

          <div class="row">
            <span class="lb">{{ t('pages.ghActions.arches') }}</span>
            <el-checkbox-group v-model="options.arches" class="grow">
              <el-checkbox v-for="arch in ARCH_ORDER" :key="arch" :value="arch">{{ ARCH_LABEL[arch] }}</el-checkbox>
            </el-checkbox-group>
          </div>

          <p class="hint matrix-hint">
            {{ t('pages.ghActions.matrixResult', { count: targets.length }) }}
            <span class="chips">
              <span v-for="item in targets" :key="item.slug" class="chip">{{ item.slug }}</span>
            </span>
          </p>

          <div class="row">
            <span class="lb">{{ t('pages.ghActions.workingDirectory') }}</span>
            <el-input v-model="options.workingDirectory" :placeholder="t('pages.ghActions.workingDirectoryHint')" />
          </div>

          <div v-if="preset.cachePath !== ''" class="row">
            <span class="lb">{{ t('pages.ghActions.cache') }}</span>
            <el-switch v-model="options.cache" />
          </div>

          <!-- 任务 -->
          <div class="group-title">{{ t('pages.ghActions.tasks') }}</div>

          <el-checkbox-group v-model="options.tasks" class="task-group">
            <el-checkbox v-for="task in TASKS" :key="task" :value="task">{{ t(`pages.ghActions.${TASK_LABELS[task]}`) }}</el-checkbox>
          </el-checkbox-group>

          <div v-if="has('install')" class="row">
            <span class="lb">{{ t('pages.ghActions.installCommand') }}</span>
            <el-input v-model="options.installCommand" :placeholder="t('pages.ghActions.commandPlaceholder')" />
          </div>
          <div v-if="has('lint')" class="row">
            <span class="lb">{{ t('pages.ghActions.lintCommand') }}</span>
            <el-input v-model="options.lintCommand" :placeholder="t('pages.ghActions.commandPlaceholder')" />
          </div>
          <div v-if="has('build')" class="row">
            <span class="lb">{{ t('pages.ghActions.buildCommand') }}</span>
            <el-input v-model="options.buildCommand" :placeholder="t('pages.ghActions.commandPlaceholder')" />
          </div>
          <div v-if="has('test')" class="row">
            <span class="lb">{{ t('pages.ghActions.testCommand') }}</span>
            <el-input v-model="options.testCommand" :placeholder="t('pages.ghActions.commandPlaceholder')" />
          </div>

          <!-- 产物 -->
          <template v-if="has('package')">
            <div class="group-title">{{ t('pages.ghActions.artifact') }}</div>
            <div class="row">
              <span class="lb">{{ t('pages.ghActions.artifactPaths') }}</span>
              <el-input v-model="options.artifactPaths" :placeholder="t('pages.ghActions.artifactPathsHint')" />
            </div>
            <div class="row">
              <span class="lb">{{ t('pages.ghActions.packageFormat') }}</span>
              <el-select v-model="options.packageFormat" class="sel">
                <el-option :label="t('pages.ghActions.packageNone')" value="none" />
                <el-option label="zip" value="zip" />
                <el-option label="tar.gz" value="tar" />
              </el-select>
            </div>
            <template v-if="options.stack === 'dotnet'">
              <div class="row">
                <span class="lb">{{ t('pages.ghActions.project') }}</span>
                <el-input v-model="options.project" placeholder="src/App/App.csproj" />
              </div>
              <div class="row">
                <span class="lb">{{ t('pages.ghActions.selfContained') }}</span>
                <el-switch v-model="options.selfContained" />
              </div>
              <p class="hint">{{ t('pages.ghActions.ridHint') }}</p>
            </template>
          </template>

          <!-- 发布渠道 -->
          <div class="group-title">{{ t('pages.ghActions.groupPublish') }}</div>
          <p class="hint">{{ t('pages.ghActions.publishHint') }}</p>

          <div class="pub-list">
            <template v-for="item in PUBLISH_TARGETS" :key="item.id">
              <div class="pub-head">
                <el-checkbox :model-value="pubEnabled(item.id)" @update:model-value="(v: unknown) => setPub(item.id, Boolean(v))">
                  {{ item.label }}
                </el-checkbox>
                <span class="pub-desc">{{ t(`pages.ghActions.${item.descKey}`) }}</span>
              </div>

              <div v-if="pubEnabled(item.id)" class="pub-params">
                <!-- Release -->
                <template v-if="item.id === 'release'">
                  <div class="row">
                    <span class="lb">{{ t('pages.ghActions.releaseHosts') }}</span>
                    <el-checkbox-group v-model="options.releaseHosts" class="grow">
                      <el-checkbox v-for="p in PLATFORMS" :key="p.id" :value="p.id">{{ p.label.split(' ')[0] }}</el-checkbox>
                    </el-checkbox-group>
                  </div>
                  <div class="row">
                    <span class="lb">{{ t('pages.ghActions.prerelease') }}</span>
                    <el-switch v-model="options.prerelease" />
                  </div>
                  <p class="hint">{{ t('pages.ghActions.releaseHostsHint') }}</p>
                </template>

                <!-- Docker -->
                <template v-else-if="item.id === 'docker'">
                  <div class="row">
                    <span class="lb">{{ t('pages.ghActions.registries') }}</span>
                    <el-input v-model="options.registries" placeholder="ghcr.io, registry.cn-hangzhou.aliyuncs.com" />
                  </div>
                  <div class="row">
                    <span class="lb">{{ t('pages.ghActions.imageName') }}</span>
                    <el-input v-model="options.imageName" :placeholder="t('pages.ghActions.imageNameHint')" />
                  </div>
                  <div class="row">
                    <span class="lb">{{ t('pages.ghActions.dockerfile') }}</span>
                    <el-input v-model="options.dockerfile" placeholder="Dockerfile" />
                  </div>
                  <p class="hint">{{ t('pages.ghActions.registriesHint') }}</p>
                </template>

                <!-- Pages -->
                <template v-else-if="item.id === 'pages'">
                  <div class="row">
                    <span class="lb">{{ t('pages.ghActions.pagesDir') }}</span>
                    <el-input v-model="options.pagesDir" placeholder="dist" />
                  </div>
                </template>

                <!-- OSS -->
                <template v-else-if="item.id === 'oss'">
                  <div class="row">
                    <span class="lb">{{ t('pages.ghActions.ossBucket') }}</span>
                    <el-input v-model="options.ossBucket" placeholder="my-bucket" />
                  </div>
                  <div class="row">
                    <span class="lb">{{ t('pages.ghActions.ossEndpoint') }}</span>
                    <el-input v-model="options.ossEndpoint" placeholder="https://oss-cn-hangzhou.aliyuncs.com" />
                  </div>
                  <div class="row">
                    <span class="lb">{{ t('pages.ghActions.ossPrefix') }}</span>
                    <el-input v-model="options.ossPrefix" placeholder="app/" />
                  </div>
                </template>

                <!-- SSH -->
                <template v-else-if="item.id === 'ssh'">
                  <div class="row">
                    <span class="lb">{{ t('pages.ghActions.deployPort') }}</span>
                    <el-input v-model="options.deployPort" />
                  </div>
                  <div class="row">
                    <span class="lb">{{ t('pages.ghActions.deployPath') }}</span>
                    <el-input v-model="options.deployPath" />
                  </div>
                  <div class="row row-top">
                    <span class="lb">{{ t('pages.ghActions.deployCommand') }}</span>
                    <el-input v-model="options.deployCommand" type="textarea" :rows="2" />
                  </div>
                </template>

                <p v-else class="hint">{{ t('pages.ghActions.pubNoParams') }}</p>
              </div>
            </template>
          </div>

          <div class="row">
            <span class="lb">{{ t('pages.ghActions.versionPrefix') }}</span>
            <el-input v-model="options.versionPrefix" class="sel" />
          </div>

          <!-- Gitee 防坑 -->
          <template v-if="options.platform === 'gitee'">
            <div class="group-title">{{ t('pages.ghActions.giteeTitle') }}</div>
            <div class="row">
              <span class="lb">{{ t('pages.ghActions.useMirror') }}</span>
              <el-switch v-model="options.useMirror" />
            </div>
            <div class="row">
              <span class="lb">{{ t('pages.ghActions.heapMb') }}</span>
              <el-select v-model="options.heapMb" class="sel">
                <el-option :label="t('pages.ghActions.heapMbOff')" :value="0" />
                <el-option label="1024 MB" :value="1024" />
                <el-option label="1280 MB" :value="1280" />
                <el-option label="1536 MB" :value="1536" />
              </el-select>
            </div>
            <div class="row">
              <span class="lb">{{ t('pages.ghActions.rayonSingle') }}</span>
              <el-switch v-model="options.rayonSingle" />
            </div>
            <div v-if="options.stack === 'dotnet'" class="row">
              <span class="lb">{{ t('pages.ghActions.enableWindowsTargeting') }}</span>
              <el-switch v-model="options.enableWindowsTargeting" />
            </div>
            <div v-if="options.stack === 'dotnet'" class="row">
              <span class="lb">{{ t('pages.ghActions.solution') }}</span>
              <el-input v-model="options.solution" placeholder="App.sln" />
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
        <li v-if="options.platform === 'gitee'">{{ t('pages.ghActions.noteGiteeChain') }}</li>
        <li v-if="options.platform === 'gitee'">{{ t('pages.ghActions.noteGiteeOom') }}</li>
        <li v-if="options.publishRelease">{{ t('pages.ghActions.noteRelease') }}</li>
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
  font-size: var(--ydl-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.path {
  overflow: hidden;
  font-family: var(--ydl-font-mono, monospace);
  font-size: var(--ydl-font-xs);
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
  font-size: var(--ydl-font-xs);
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
  font-size: var(--ydl-font-xs);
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
  font-size: var(--ydl-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-secondary);
}

.matrix-hint {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 6px;
}

.chips {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
}

.chip {
  padding: 1px 6px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 4px;
  background: var(--el-fill-color-light);
  font-family: var(--ydl-font-mono, monospace);
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-regular);
}

.pub-list {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.pub-head {
  display: flex;
  align-items: center;
  gap: 8px;
  min-height: 26px;
}

.pub-desc {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
  text-overflow: ellipsis;
  white-space: nowrap;
}

.pub-params {
  display: flex;
  flex-direction: column;
  gap: 8px;
  margin-left: 20px;
  padding: 8px 10px;
  border-left: 2px solid var(--el-border-color-lighter);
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
  font-size: var(--ydl-font-xs);
  font-weight: 600;
  color: var(--el-text-color-secondary);
}

.note-list {
  margin: 0;
  padding-left: 18px;
  font-size: var(--ydl-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}
</style>
