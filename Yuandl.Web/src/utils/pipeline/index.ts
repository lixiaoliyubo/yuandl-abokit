/**
 * 流水线配置生成器 —— 统一入口。
 * ---------------------------------------------------------------------------
 * 对外只有三个东西：
 * - `buildPipeline(options)`：按平台分发到对应 emitter，返回 YAML 文本；
 * - `defaultOptions(platform)`：表单初值（切换平台时重新取一份）；
 * - 类型与预设：`PipelineOptions` / `STACK_PRESETS` / `PLATFORMS`。
 *
 * 新增平台 = 写一个 emitter 并在这里加一行 dispatch；新增技术栈 = 往
 * `presets.ts` 加一项。表单本身不需要知道任何平台语法。
 */

import { buildGiteePipeline } from './gitee'
import { buildGithubWorkflow } from './github'
import { buildGitlabPipeline } from './gitlab'
import { configPath, defaultImageName, defaultRegistry } from './shared'
import { platformMeta } from './types'
import type { PipelineOptions, PipelinePlatform } from './types'
import { slug } from './yaml'

export * from './types'
export { STACK_PRESETS, stackPreset } from './presets'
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

/** 表单初值（平台/技术栈切换时也用它重置） */
export function defaultOptions(platform: PipelinePlatform = 'github'): PipelineOptions {
  const meta = platformMeta(platform)
  return {
    platform,
    stack: 'node',
    name: 'CI',
    branches: meta.defaultBranch,
    onPullRequest: true,
    onManual: true,
    workingDirectory: '',
    runtimeVersions: '20',
    tasks: ['install', 'build', 'test', 'package'],
    installCommand: 'npm ci',
    lintCommand: 'npm run lint',
    buildCommand: 'npm run build',
    testCommand: 'npm test',
    artifactPaths: 'dist',
    packageFormat: 'zip',
    // 🔴 Gitee 的 caches 默认关：NuGet 缓存被 Windows 目标包撑到上 GB 时，回传缓存服务会挂死
    cache: platform !== 'gitee',
    imageName: defaultImageName(platform),
    dockerfile: 'Dockerfile',
    registry: defaultRegistry(platform),
    deployPath: '/var/www/app',
    deployCommand: 'git pull',
    deployPort: '22',
    versionPrefix: '0.1',
    createRelease: false,
    useMirror: platform === 'gitee',
    heapMb: platform === 'gitee' ? 1280 : 0,
    rayonSingle: platform === 'gitee',
    enableWindowsTargeting: platform === 'gitee',
    solution: '',
    project: '',
    rid: 'linux-x64',
    selfContained: false,
  }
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
