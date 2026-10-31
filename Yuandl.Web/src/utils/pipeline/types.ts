/**
 * 流水线生成器的统一数据模型 —— 纯类型与常量，零运行时依赖。
 * ---------------------------------------------------------------------------
 * 设计要点：**平台无关的任务模型 + 各平台各自渲染**。
 * 表单只产出 `PipelineOptions`，`github / gitee / gitlab` 三个 emitter 各自把
 * 同一份选项翻译成自家 YAML 语法。新增平台 = 加一个 emitter；新增技术栈 =
 * 在 `presets.ts` 里加一项，两边都不用改表单以外的逻辑。
 *
 * 🔴 与「模板」思路的区别：模板把「Node 项目怎么做」写死在 YAML 片段里，换个
 *    仓库就对不上；这里技术栈只是一组**可改的默认值**（安装/构建/测试命令、
 *    产物目录、缓存路径），用户随时按自己仓库覆盖。
 */

/** 支持的代码托管平台 */
export type PipelinePlatform = 'github' | 'gitee' | 'gitlab'

/** 支持的技术栈（决定运行时安装方式与默认命令） */
export type StackId = 'node' | 'dotnet' | 'maven' | 'gradle' | 'python' | 'go' | 'rust' | 'static' | 'custom'

/** 可组合的任务步骤 */
export type TaskId = 'install' | 'lint' | 'build' | 'test' | 'package' | 'docker' | 'deploy' | 'release'

/**
 * 任务固定执行顺序。
 * 🔴 顺序写死而不是让用户拖拽：CI 有内在依赖（先装依赖才能构建，先构建才能打包），
 *    自由排序只会产出跑不通的 YAML。
 */
export const TASK_ORDER: readonly TaskId[] = ['install', 'lint', 'build', 'test', 'package', 'docker', 'deploy', 'release']

/** 产物打包格式 */
export type PackageFormat = 'none' | 'zip' | 'tar'

/** 生成器全部输入 */
export interface PipelineOptions {
  /** 目标平台 */
  platform: PipelinePlatform
  /** 技术栈 */
  stack: StackId
  /** 流水线名称 */
  name: string
  /** 触发分支（逗号分隔） */
  branches: string
  /** PR / MR 触发 */
  onPullRequest: boolean
  /** 允许手动触发 */
  onManual: boolean
  /** 子项目目录（monorepo），留空为仓库根 */
  workingDirectory: string
  /** 运行时版本（逗号分隔；多版本仅 GitHub 生成 matrix） */
  runtimeVersions: string
  /** 勾选的任务（顺序由 TASK_ORDER 决定，与勾选先后无关） */
  tasks: TaskId[]
  /** 依赖安装命令（留空则跳过该任务） */
  installCommand: string
  /** 代码检查命令 */
  lintCommand: string
  /** 构建命令 */
  buildCommand: string
  /** 测试命令 */
  testCommand: string
  /** 产物路径（逗号分隔，相对工作目录） */
  artifactPaths: string
  /** 产物打包格式 */
  packageFormat: PackageFormat
  /** 启用依赖缓存 */
  cache: boolean

  // ---- Docker ----
  /** 镜像名（不含 registry） */
  imageName: string
  /** Dockerfile 路径 */
  dockerfile: string
  /** 镜像仓库地址（留空用平台默认） */
  registry: string

  // ---- SSH 部署 ----
  /** 远端目录 */
  deployPath: string
  /** 部署后执行的命令（每行一条） */
  deployCommand: string
  /** SSH 端口 */
  deployPort: string

  // ---- 发布 ----
  /** 版本前缀，最终版本 = 前缀.构建号 */
  versionPrefix: string
  /** 是否创建平台 Release */
  createRelease: boolean

  // ---- 构建环境防坑（Gitee Go 的 2GiB 容器实测教训，其它平台也可用） ----
  /** Node 走国内镜像下载 */
  useMirror: boolean
  /** Node 堆上限 MB（0 = 不设） */
  heapMb: number
  /** RAYON 单线程（rolldown 原生渲染防 OOM） */
  rayonSingle: boolean
  /** Linux 编 Windows 目标（.NET） */
  enableWindowsTargeting: boolean
  /** 解决方案路径（.NET） */
  solution: string
  /** 发布项目 csproj（.NET） */
  project: string
  /** 目标 RID（.NET） */
  rid: string
  /** 自包含发布（.NET） */
  selfContained: boolean
}

/** 平台的静态元信息（表单选项与落盘路径提示用） */
export interface PlatformMeta {
  id: PipelinePlatform
  /** 品牌名（不翻译） */
  label: string
  /** 配置文件放置位置（词条 key 索引，见 locales） */
  pathKey: 'pathGithub' | 'pathGitee' | 'pathGitlab'
  /** 主分支默认值 */
  defaultBranch: string
  /** 构建号变量（生成 YAML 的版本号后缀） */
  buildNumberVar: string
}

/** 三个平台的元信息（顺序即表单展示顺序） */
export const PLATFORMS: readonly PlatformMeta[] = [
  { id: 'github', label: 'GitHub Actions', pathKey: 'pathGithub', defaultBranch: 'main', buildNumberVar: 'github.run_number' },
  { id: 'gitee', label: 'Gitee Go', pathKey: 'pathGitee', defaultBranch: 'master', buildNumberVar: 'GITEE_PIPELINE_BUILD_NUMBER' },
  { id: 'gitlab', label: 'GitLab CI', pathKey: 'pathGitlab', defaultBranch: 'main', buildNumberVar: 'CI_PIPELINE_IID' },
]

/** 按平台取元信息 */
export function platformMeta(platform: PipelinePlatform): PlatformMeta {
  return PLATFORMS.find((item) => item.id === platform) ?? PLATFORMS[0]
}

/** 技术栈的默认值集合（表单切换技术栈时整体带入，之后用户可随意改） */
export interface StackPreset {
  id: StackId
  /** 显示名（技术名不翻译） */
  label: string
  /** 运行时版本默认值 */
  runtime: string
  /** 安装依赖 */
  install: string
  /** 代码检查 */
  lint: string
  /** 构建 */
  build: string
  /** 测试 */
  test: string
  /** 产物默认路径 */
  artifact: string
  /** 依赖缓存目录（GitLab / Gitee caches 用） */
  cachePath: string
  /** 锁文件（GitHub setup-* 的 cache-dependency-path） */
  lockFile: string
  /** 依赖缓存标识（GitHub setup-* 的 cache 值，空表示不适用） */
  cacheKind: string
  /** 该栈默认勾选的任务 */
  tasks: TaskId[]
}
