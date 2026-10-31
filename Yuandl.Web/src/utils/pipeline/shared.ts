/**
 * 选项规范化 —— 三个 emitter 的公共前置步骤。
 * ---------------------------------------------------------------------------
 * 表单是「人填的」：空白、多余逗号、没勾的任务、留空的产物目录都可能出现。
 * 这里统一收敛成干净结构（命令 trim、任务按固定顺序排序、产物回落预设），
 * 平台性差异（版本号变量、镜像默认地址）由 `buildNumberExpr` / `defaultImageName`
 * 这类小函数按平台给出，emitter 只负责排版。
 */

import { stackPreset } from './presets'
import { TASK_ORDER } from './types'
import type { PipelineOptions, PipelinePlatform, TaskId } from './types'
import { slug, splitList } from './yaml'

/** 规范化后的生成输入 */
export interface ResolvedPipeline {
  /** 原始选项（emitter 里还要读很多细项） */
  options: PipelineOptions
  /** 技术栈预设（默认值来源） */
  preset: ReturnType<typeof stackPreset>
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
  lint: string
  build: string
  test: string
  /** 产物路径列表（相对工作目录） */
  artifacts: string[]
  /** 版本号表达式（含平台变量，如 `0.1.${{ github.run_number }}`） */
  version: string
  /** Release 的 tag 名（`v<version>`） */
  tag: string
  /** 压缩包文件名（不含平台变量，用 $VERSION 占位） */
  packageName: string
  /** 镜像完整引用（不含 tag） */
  image: string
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
  const branches = splitList(options.branches, [options.platform === 'gitee' ? 'master' : 'main'])
  const versions = splitList(options.runtimeVersions, preset.runtime ? [preset.runtime] : [])
  const picked = new Set(options.tasks)
  const tasks = TASK_ORDER.filter((task) => picked.has(task))
  const artifacts = splitList(options.artifactPaths, preset.artifact ? [preset.artifact] : [])
  const versionPrefix = (options.versionPrefix || '0.1').replace(/[^0-9.]/g, '') || '0.1'
  const version = `${versionPrefix}.${buildNumberExpr(options.platform)}`
  const id = slug(options.name)
  const registry = (options.registry || '').trim() || defaultRegistry(options.platform)
  const imageName = (options.imageName || '').trim() || defaultImageName(options.platform) || id
  const image = registry ? `${registry}/${imageName}` : imageName

  return {
    options,
    preset,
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
    version,
    tag: `v${version}`,
    packageName: `${id}-v$VERSION`,
    image,
  }
}

/** 任务是否有可用命令（空命令的步骤只输出注释占位） */
export function taskCommand(resolved: ResolvedPipeline, task: TaskId): string {
  switch (task) {
    case 'install':
      return resolved.install
    case 'lint':
      return resolved.lint
    case 'build':
      return resolved.build
    case 'test':
      return resolved.test
    default:
      return ''
  }
}
