/**
 * 选项规范化 —— 三个 emitter 的公共前置步骤。
 * 表单是「人填的」：空白、多余逗号、没勾的任务、留空的产物目录都可能出现。
 * 这里统一收敛成干净结构：
 * - 任务按固定顺序排序、命令 trim；
 * - OS × 架构展开成 `targets` 矩阵；
 * - 发布开关收敛成有序的 `publishes` 渠道列表；
 * - 镜像仓库支持多值（一次推多个 registry）。
 * 平台性差异（版本号变量、镜像默认地址）由 `buildNumberExpr` / `defaultRegistry`
 * 这类小函数按平台给出，emitter 只负责排版。
 */

import { buildTargets, packageBaseName } from './matrix'
import { scenarioMeta, stackPreset } from './presets'
import { PUBLISH_TARGETS, TASK_ORDER } from './types'
import type { BuildTarget, PipelineOptions, PipelinePlatform, PublishTargetId, TaskId } from './types'
import { scalar, slug, splitList } from './yaml'

/** 规范化后的生成输入 */
export interface ResolvedPipeline {
  /** 原始选项（emitter 里还要读很多细项） */
  options: PipelineOptions
  /** 技术栈预设（默认值来源） */
  preset: ReturnType<typeof stackPreset>
  /** 场景预设 */
  scenario: ReturnType<typeof scenarioMeta>
  /** 流水线 ID（kebab-case） */
  id: string
  /** 展示名 */
  displayName: string
  /** 触发分支 */
  branches: string[]
  /** 运行时版本列表 */
  versions: string[]
  /** 工作目录（'' = 仓库根） */
  workDir: string
  /** 生效的任务（按 TASK_ORDER 排序） */
  tasks: TaskId[]
  /** 各步命令（空串表示跳过） */
  install: string
  /** 静态检查命令（ESLint / golangci-lint 等）；空串表示跳过 */
  lint: string
  /** 构建命令；空串表示跳过 */
  build: string
  /** 测试命令；空串表示跳过 */
  test: string
  /** 产物路径列表（相对工作目录） */
  artifacts: string[]
  /** 构建矩阵（至少一项） */
  targets: BuildTarget[]
  /** 是否多目标（决定产物名是否带平台后缀） */
  multiTarget: boolean
  /** 版本号表达式（含平台变量，如 `0.1.${{ github.run_number }}`） */
  version: string
  /** Release 的 tag 名（`v<version>`） */
  tag: string
  /** 包扩展名（含点；packageFormat 为 none 时为空串） */
  archiveExt: string
  /** 某个目标的包名（不含扩展名）；传 null 表示单目标不加平台后缀 */
  packageName: (target: BuildTarget | null) => string
  /** 镜像仓库列表（可能多个，按填写顺序） */
  registries: string[]
  /** 主镜像引用（registry/name，用于展示与单仓库构建） */
  image: string
  /** 启用的发布渠道（按 PUBLISH_TARGETS 顺序） */
  publishes: PublishTargetId[]
  /** Release 要发到哪些平台 */
  releaseHosts: PipelinePlatform[]
  /** 是否有构建 job（勾了构建类任务） */
  hasBuild: boolean
}

/** 各平台“构建号”变量写法 */
export function buildNumberExpr(platform: PipelinePlatform): string {
  switch (platform) {
    case 'github':
      return '${{ github.run_number }}'
    case 'gitee':
      return '${GITEE_PIPELINE_BUILD_NUMBER}'
    case 'gitlab':
      return '${CI_PIPELINE_IID}'
  }
}

/** 各平台镜像仓库默认前缀（空串表示直接用镜像名，即 Docker Hub） */
export function defaultRegistry(platform: PipelinePlatform): string {
  switch (platform) {
    case 'github':
      return 'ghcr.io'
    case 'gitee':
      return ''
    case 'gitlab':
      return '${CI_REGISTRY}'
  }
}

/** 各平台默认镜像名（用户可覆盖） */
export function defaultImageName(platform: PipelinePlatform): string {
  switch (platform) {
    case 'github':
      return '${{ github.repository }}'
    case 'gitee':
      return ''
    case 'gitlab':
      return '${CI_PROJECT_PATH}'
  }
}

/** 各平台配置文件落盘路径（说明区展示） */
export function configPath(platform: PipelinePlatform, branches: string[], id: string): string {
  switch (platform) {
    case 'github':
      return `.github/workflows/${id}.yml`
    case 'gitee':
      return `.workflow/${branches[0] || 'master'}-pipeline.yml`
    case 'gitlab':
      return '.gitlab-ci.yml'
  }
}

/**
 * 规范化选项。
 * 🔴 勾了任务却没填命令时**不自动删任务**：用户可能是想留个占位步骤
 *    （比如 build 之后再手工补），emitter 会为它输出一条注释提示。
 */
export function resolveOptions(options: PipelineOptions): ResolvedPipeline {
  const preset = stackPreset(options.stack)
  const scenario = scenarioMeta(options.scenario)
  const branches = splitList(options.branches, [options.platform === 'gitee' ? 'master' : 'main'])
  const versions = splitList(options.runtimeVersions, preset.runtime ? [preset.runtime] : [])
  const picked = new Set(options.tasks)
  const tasks = TASK_ORDER.filter((task) => picked.has(task))
  const artifacts = splitList(options.artifactPaths, preset.artifact ? [preset.artifact] : [])
  const versionPrefix = (options.versionPrefix || '0.1').replace(/[^0-9.]/g, '') || '0.1'
  const version = `${versionPrefix}.${buildNumberExpr(options.platform)}`
  const id = slug(options.name)
  const targets = buildTargets(options.oses, options.arches)
  const registries = splitList(options.registries, [defaultRegistry(options.platform)].filter(Boolean))
  const imageName = (options.imageName || '').trim() || defaultImageName(options.platform) || id
  const image = registries[0] ? `${registries[0]}/${imageName}` : imageName
  const enabled = new Set<PublishTargetId>(enabledPublishes(options))
  const publishes = PUBLISH_TARGETS.map((item) => item.id).filter((item) => enabled.has(item))
  const releaseHosts = options.publishRelease ? uniqPlatforms(options.releaseHosts, options.platform) : []

  return {
    options,
    preset,
    scenario,
    id,
    displayName: (options.name || '').trim() || 'CI',
    branches,
    versions,
    workDir: (options.workingDirectory || '').trim().replace(/^\.\/+|\/+$/g, ''),
    tasks,
    install: (options.installCommand || '').trim(),
    lint: (options.lintCommand || '').trim(),
    build: (options.buildCommand || '').trim(),
    test: (options.testCommand || '').trim(),
    artifacts,
    targets,
    multiTarget: targets.length > 1,
    version,
    tag: `v${version}`,
    archiveExt: options.packageFormat === 'zip' ? '.zip' : options.packageFormat === 'tar' ? '.tar.gz' : '',
    // 🔴 用 r.version 而不是 $VERSION：GitHub action 的 with: 参数与 Gitee 的 assertFiles 里
    //    shell 变量不会被展开，只有写进字面量的表达式才会。
    packageName: (target) => packageBaseName(id, version, target),
    registries,
    image,
    publishes,
    releaseHosts,
    hasBuild: tasks.length > 0,
  }
}

/** 发布渠道：选项开关 → id 列表 */
function enabledPublishes(options: PipelineOptions): PublishTargetId[] {
  const list: PublishTargetId[] = []
  if (options.publishRelease) list.push('release')
  if (options.publishDocker) list.push('docker')
  if (options.publishNpm) list.push('npm')
  if (options.publishNuget) list.push('nuget')
  if (options.publishPypi) list.push('pypi')
  if (options.publishPages) list.push('pages')
  if (options.publishOss) list.push('oss')
  if (options.publishSsh) list.push('ssh')
  return list
}

/** Release 目标平台（空则回落当前平台） */
function uniqPlatforms(input: readonly PipelinePlatform[], fallback: PipelinePlatform): PipelinePlatform[] {
  const seen = new Set<PipelinePlatform>()
  for (const item of input) seen.add(item)
  return seen.size > 0 ? [...seen] : [fallback]
}

/**
 * 是否有可收集的产物来源。
 * .NET 填了 csproj 时由 publish 直接输出到 artifacts；其它栈看产物路径。
 * 🔴 两者都空时**不能**回落「复制整个工作目录」—— 那会把 .git 一起打进发布包。
 */
export function hasArtifactSource(r: ResolvedPipeline): boolean {
  if (r.options.stack === 'dotnet' && (r.options.project || '').trim()) return true
  return r.artifacts.length > 0
}

/** 任务是否有可用命令（空命令的步骤只输出注释占位） */
export function taskCommand(resolved: ResolvedPipeline, task: TaskId): string {
  const raw = task === 'install' ? resolved.install : task === 'lint' ? resolved.lint : task === 'build' ? resolved.build : task === 'test' ? resolved.test : ''
  return withDotnetProject(resolved, raw)
}

/**
 * .NET 的 restore/build/test 默认在仓库根目录执行，根目录没有 .sln/.csproj 时
 * 会直接报 MSB1003。用户填了「发布项目」就把路径补成位置参数。
 * 🔴 publish 命令本身已带路径，这里按「命令里是否已出现该路径」判断，避免重复。
 */
function withDotnetProject(resolved: ResolvedPipeline, command: string): string {
  const project = (resolved.options.project || '').trim()
  if (!project || resolved.options.stack !== 'dotnet') return command
  if (command.includes(project)) return command
  if (!/^dotnet\s+(restore|build|test)\b/.test(command)) return command
  return `${command} ${scalar(project)}`
}
