/**
 * 流水线配置生成器 —— 统一入口。
 * ---------------------------------------------------------------------------
 * 对外接口：
 * - `buildPipeline(options)`：按平台分发到对应 emitter，返回 YAML 文本；
 * - `defaultOptions(platform, scenario)`：表单初值；
 * - `applyScenario(options, id)` / `applyStack(options, id)`：切换时的整组重置
 *   （只改「默认值字段」，不动名称、分支这类用户已经填过的内容）；
 * - 类型与预设：`PipelineOptions` / `STACK_PRESETS` / `SCENARIOS` / `PLATFORMS`。
 *
 * 新增平台 = 写一个 emitter 并这里加一行 dispatch；新增技术栈/场景 = 往
 * `presets.ts` 加一项。表单本身不需要知道任何平台语法。
 */

import { buildGiteePipeline } from './gitee'
import { buildGithubWorkflow } from './github'
import { buildGitlabPipeline } from './gitlab'
import { scenarioMeta, stackPreset } from './presets'
import { configPath, defaultImageName, defaultRegistry } from './shared'
import { platformMeta } from './types'
import type { PipelineOptions, PipelinePlatform, PublishTargetId, ScenarioId, StackId } from './types'
import { slug } from './yaml'

export * from './types'
export { SCENARIOS, STACK_PRESETS, scenarioMeta, stackPreset } from './presets'
export { ARCH_LABEL, ARCH_ORDER, OS_META, OS_ORDER, buildTargets, targetLabel } from './matrix'
export { ARTIFACT_DIR, OUT_DIR, packBlock, publishBlocks } from './publish'
export { buildGithubWorkflow } from './github'
export { buildGiteePipeline } from './gitee'
export { buildGitlabPipeline } from './gitlab'
export { configPath, defaultImageName, defaultRegistry } from './shared'

/** 生成流水线 YAML（不会抛错：未知平台回落 GitHub） */
export function buildPipeline(options: PipelineOptions): string {
  switch (options.platform) {
    case 'gitee':
      return buildGiteePipeline(options)
    case 'gitlab':
      return buildGitlabPipeline(options)
    default:
      return buildGithubWorkflow(options)
  }
}

/** 场景 → 发布渠道开关（发布字段分散，逐个对齐） */
function publishSwitches(publish: readonly PublishTargetId[]): Pick<
  PipelineOptions,
  'publishRelease' | 'publishDocker' | 'publishNpm' | 'publishNuget' | 'publishPypi' | 'publishPages' | 'publishOss' | 'publishSsh'
> {
  return {
    publishRelease: publish.includes('release'),
    publishDocker: publish.includes('docker'),
    publishNpm: publish.includes('npm'),
    publishNuget: publish.includes('nuget'),
    publishPypi: publish.includes('pypi'),
    publishPages: publish.includes('pages'),
    publishOss: publish.includes('oss'),
    publishSsh: publish.includes('ssh'),
  }
}

/** 表单初值（平台/场景切换时也用它重置） */
export function defaultOptions(platform: PipelinePlatform = 'github', scenario: ScenarioId = 'desktop'): PipelineOptions {
  const meta = platformMeta(platform)
  const scene = scenarioMeta(scenario)
  const preset = stackPreset(scene.stack)
  return {
    platform,
    scenario,
    stack: scene.stack,
    name: 'app',
    branches: meta.defaultBranch,
    onPullRequest: true,
    onManual: true,
    workingDirectory: '',
    runtimeVersions: preset.runtime,
    oses: [...scene.oses],
    arches: [...scene.arches],
    tasks: [...scene.tasks],
    installCommand: preset.install,
    lintCommand: preset.lint,
    buildCommand: preset.build,
    testCommand: preset.test,
    artifactPaths: scene.artifact,
    packageFormat: scene.packageFormat,
    // 🔴 Gitee 的 caches 默认关：NuGet 缓存被 Windows 目标包撑到上 GB 时，回传缓存服务会挂死
    cache: platform !== 'gitee',
    project: '',
    solution: '',
    selfContained: scene.selfContained,
    ...publishSwitches(scene.publish),
    // 默认只发当前平台的 Release（跨平台发版要用户自己勾，因为需要额外 token）
    releaseHosts: [platform],
    registries: defaultRegistry(platform),
    imageName: defaultImageName(platform),
    dockerfile: 'Dockerfile',
    pagesDir: 'dist',
    ossBucket: '',
    ossEndpoint: '',
    ossPrefix: '',
    deployPath: '/var/www/app',
    deployCommand: 'echo deployed',
    deployPort: '22',
    versionPrefix: '0.1',
    prerelease: false,
    useMirror: platform === 'gitee',
    heapMb: platform === 'gitee' ? 1280 : 0,
    rayonSingle: platform === 'gitee',
    enableWindowsTargeting: platform === 'gitee',
  }
}

/**
 * 套用场景：整组带入技术栈、构建矩阵、任务、产物与发布渠道。
 * 不动 name / branches / workingDirectory —— 那是用户自己的仓库信息。
 */
export function applyScenario(options: PipelineOptions, scenario: ScenarioId): void {
  const scene = scenarioMeta(scenario)
  const preset = stackPreset(scene.stack)
  options.scenario = scenario
  options.stack = scene.stack
  options.oses = [...scene.oses]
  options.arches = [...scene.arches]
  options.tasks = [...scene.tasks]
  options.runtimeVersions = preset.runtime
  options.installCommand = preset.install
  options.lintCommand = preset.lint
  options.buildCommand = preset.build
  options.testCommand = preset.test
  options.artifactPaths = scene.artifact
  options.packageFormat = scene.packageFormat
  options.selfContained = scene.selfContained
  Object.assign(options, publishSwitches(scene.publish))
  if (!options.releaseHosts.includes(options.platform)) options.releaseHosts = [options.platform, ...options.releaseHosts]
}

/** 套用技术栈：只换命令、产物与默认任务，不动矩阵与发布渠道 */
export function applyStack(options: PipelineOptions, stack: StackId): void {
  const preset = stackPreset(stack)
  options.stack = stack
  options.runtimeVersions = preset.runtime
  options.installCommand = preset.install
  options.lintCommand = preset.lint
  options.buildCommand = preset.build
  options.testCommand = preset.test
  if (preset.artifact) options.artifactPaths = preset.artifact
}

/** 配置文件完整落盘路径（输出面板顶部展示用） */
export function configLocation(options: PipelineOptions): string {
  const branches = (options.branches || '')
    .split(',')
    .map((item) => item.trim())
    .filter(Boolean)
  return configPath(options.platform, branches, slug(options.name))
}

/** 配置文件落盘名（另存为时的默认文件名） */
export function configFileName(options: PipelineOptions): string {
  return configLocation(options).split('/').pop() || 'ci.yml'
}
