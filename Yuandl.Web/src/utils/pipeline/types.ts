/**
 * 流水线生成器的统一数据模型 —— 纯类型与常量，零运行时依赖。
 * 三个**正交维度**，这是本模型的核心：
 *
 * | 维度 | 取值 | 决定什么 |
 * | ---- | ---- | ---- |
 * | `platform` | github / gitee / gitlab | YAML 语法（谁来跑） |
 * | 构建矩阵 | OS × 架构 → N 个 BuildTarget | 产出几个平台的包（矩阵 job） |
 * | 发布渠道 | release / docker / npm / nuget / pypi / pages / oss / ssh | 包发到哪里（可多选并行） |
 *
 * 再加一层 `scenario`（场景）：它不参与渲染，只是**一整套默认值**（技术栈、
 * 矩阵、任务、产物、发布渠道全给你填好），让用户从「桌面应用 / Web 站点 /
 * 服务端 / 类库 / 仅校验」里挑一个最近的起点再改。
 *
 * 🔴 与「模板」思路的区别：模板把「Node 项目怎么做」写死在 YAML 片段里，换个
 *    仓库就对不上；这里技术栈只是一组**可改的默认值**（安装/构建/测试命令、
 *    产物目录、缓存路径），场景同样只是默认值，用户随时按自己仓库覆盖。
 *
 * 🔴 任务（TASK_ORDER）只管**构建阶段**；docker/deploy/release 不属于任务，
 *    它们是发布渠道 —— 因为多平台发布时它们要在**全部产物聚合之后**执行，
 *    和 build 不在同一个 job / stage 里。
 */

/** 支持的代码托管平台（CI 宿主） */
export type PipelinePlatform = 'github' | 'gitee' | 'gitlab'

/** 场景（一键预置整套配置） */
export type ScenarioId = 'desktop' | 'web' | 'service' | 'library' | 'ci'

/** 支持的技术栈（决定运行时安装方式与默认命令） */
export type StackId = 'node' | 'dotnet' | 'maven' | 'gradle' | 'python' | 'go' | 'rust' | 'static' | 'custom'

/** 构建阶段的可组合任务 */
export type TaskId = 'install' | 'lint' | 'build' | 'test' | 'package'

/**
 * 任务固定执行顺序。
 * 🔴 顺序写死而不是让用户拖拽：CI 有内在依赖（先装依赖才能构建，先构建才能打包），
 *    自由排序只会产出跑不通的 YAML。
 */
export const TASK_ORDER: readonly TaskId[] = ['install', 'lint', 'build', 'test', 'package']

/** 产物打包格式 */
export type PackageFormat = 'none' | 'zip' | 'tar'

/** 构建目标的操作系统 */
export type BuildOs = 'ubuntu' | 'windows' | 'macos'

/** 构建目标的 CPU 架构 */
export type BuildArch = 'x64' | 'arm64'

/** 发布渠道 */
export type PublishTargetId = 'release' | 'docker' | 'npm' | 'nuget' | 'pypi' | 'pages' | 'oss' | 'ssh'

/**
 * 一个构建目标（OS × 架构）。
 * `slug` 同时承担两个角色：产物名后缀（`app-v1.0.3-win-x64.zip`）与 .NET RID
 * （`-r win-x64`）—— 二者在六种组合上恰好同名，没必要存两份。
 */
export interface BuildTarget {
  /** 操作系统 */
  os: BuildOs
  /** CPU 架构 */
  arch: BuildArch
  /** 平台标识 / .NET RID，如 `win-x64`、`linux-arm64` */
  slug: string
}

/** 生成器全部输入 */
export interface PipelineOptions {
  /** CI 宿主平台 */
  platform: PipelinePlatform
  /** 场景（只影响默认值，切换时整组带入） */
  scenario: ScenarioId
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
  /** 运行时版本（逗号分隔） */
  runtimeVersions: string

  // 构建矩阵
  /** 目标操作系统（多选，与架构做笛卡尔积） */
  oses: BuildOs[]
  /** 目标架构（多选） */
  arches: BuildArch[]

  // 构建阶段任务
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
  /** 产物打包格式（每个构建目标各打一个包） */
  packageFormat: PackageFormat
  /** 启用依赖缓存 */
  cache: boolean

  // .NET 专用
  /** 发布项目 csproj（.NET） */
  project: string
  /** 解决方案路径（.NET） */
  solution: string
  /** 自包含发布（.NET） */
  selfContained: boolean

  // 发布渠道（可多选，全部在产物聚合后并行执行）
  /** 发布到代码托管平台的 Release */
  publishRelease: boolean
  /** Release 发到哪些平台（可跨平台：GitHub 仓库也能发 Gitee Release） */
  releaseHosts: PipelinePlatform[]
  /** 发布容器镜像 */
  publishDocker: boolean
  /** 镜像仓库列表（逗号分隔，可推多个仓库） */
  registries: string
  /** 镜像名（不含 registry） */
  imageName: string
  /** Dockerfile 路径 */
  dockerfile: string
  /** 发布 npm 包 */
  publishNpm: boolean
  /** 发布 NuGet 包 */
  publishNuget: boolean
  /** 发布 PyPI 包 */
  publishPypi: boolean
  /** 发布静态站点（GitHub Pages / GitLab Pages / Gitee Pages） */
  publishPages: boolean
  /** 静态站点目录 */
  pagesDir: string
  /** 上传到对象存储（S3 兼容 / 阿里云 OSS / 腾讯云 COS） */
  publishOss: boolean
  /** 存储桶 */
  ossBucket: string
  /** 服务端点（留空= AWS 默认；OSS/COS 填自家 endpoint） */
  ossEndpoint: string
  /** 对象键前缀 */
  ossPrefix: string
  /** SSH 部署到服务器 */
  publishSsh: boolean
  /** 远端目录 */
  deployPath: string
  /** 部署后执行的命令（每行一条） */
  deployCommand: string
  /** SSH 端口 */
  deployPort: string
  /** 版本前缀，最终版本 = 前缀.构建号 */
  versionPrefix: string
  /** Release 标记为预发布 */
  prerelease: boolean

  // 构建环境防坑（Gitee Go 的 2GiB 容器实测教训，其它平台也可用）
  /** Node 走国内镜像下载 */
  useMirror: boolean
  /** Node 堆上限 MB（0 = 不设） */
  heapMb: number
  /** RAYON 单线程（rolldown 原生渲染防 OOM） */
  rayonSingle: boolean
  /** Linux 编 Windows 目标（.NET） */
  enableWindowsTargeting: boolean
}

/** 平台的静态元信息（表单选项与落盘路径提示用） */
export interface PlatformMeta {
  /** 平台标识，与 `PipelineOptions.platform` 同域 */
  id: PipelinePlatform
  /** 品牌名（不翻译） */
  label: string
  /** 配置文件放置位置（词条 key 索引，见 locales） */
  pathKey: 'pathGithub' | 'pathGitee' | 'pathGitlab'
  /** 主分支默认值 */
  defaultBranch: string
  /** 构建号变量（生成 YAML 的版本号后缀） */
  buildNumberVar: string
  /** 发布到此平台 Release 所需的凭据变量名（跨平台发版时用） */
  releaseToken: string
  /** Release API 基址 */
  releaseApi: string
}

/** 三个平台的元信息（顺序即表单展示顺序） */
export const PLATFORMS: readonly PlatformMeta[] = [
  {
    id: 'github',
    label: 'GitHub Actions',
    pathKey: 'pathGithub',
    defaultBranch: 'main',
    buildNumberVar: 'github.run_number',
    releaseToken: 'GH_TOKEN',
    releaseApi: 'https://api.github.com',
  },
  {
    id: 'gitee',
    label: 'Gitee Go',
    pathKey: 'pathGitee',
    defaultBranch: 'master',
    buildNumberVar: 'GITEE_PIPELINE_BUILD_NUMBER',
    releaseToken: 'GITEE_TOKEN',
    releaseApi: 'https://gitee.com/api/v5',
  },
  {
    id: 'gitlab',
    label: 'GitLab CI',
    pathKey: 'pathGitlab',
    defaultBranch: 'main',
    buildNumberVar: 'CI_PIPELINE_IID',
    releaseToken: 'GITLAB_TOKEN',
    releaseApi: 'https://gitlab.com/api/v4',
  },
]

/** 按平台取元信息 */
export function platformMeta(platform: PipelinePlatform): PlatformMeta {
  return PLATFORMS.find((item) => item.id === platform) ?? PLATFORMS[0]
}

/** 发布渠道元信息（表单选项与说明用） */
export interface PublishTargetMeta {
  /** 渠道标识，对应 `PipelineOptions.publishXxx` 那组开关 */
  id: PublishTargetId
  /** 渠道标识（不翻译：Release / Docker / npm …） */
  label: string
  /** 说明词条 key */
  descKey: string
}

/** 发布渠道（顺序即表单展示顺序） */
export const PUBLISH_TARGETS: readonly PublishTargetMeta[] = [
  { id: 'release', label: 'Release', descKey: 'pubReleaseDesc' },
  { id: 'docker', label: 'Docker', descKey: 'pubDockerDesc' },
  { id: 'npm', label: 'npm', descKey: 'pubNpmDesc' },
  { id: 'nuget', label: 'NuGet', descKey: 'pubNugetDesc' },
  { id: 'pypi', label: 'PyPI', descKey: 'pubPypiDesc' },
  { id: 'pages', label: 'Pages', descKey: 'pubPagesDesc' },
  { id: 'oss', label: 'OSS / S3', descKey: 'pubOssDesc' },
  { id: 'ssh', label: 'SSH', descKey: 'pubSshDesc' },
]

/** 技术栈的默认值集合（表单切换技术栈时整体带入，之后用户可随意改） */
export interface StackPreset {
  /** 技术栈标识，对应 `PipelineOptions.stack` */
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
  /** 该栈的发布渠道（npm / NuGet / PyPI 天然绑定到对应语言） */
  publish: PublishTargetId[]
}

/** 场景的默认值集合（切换场景时整组带入） */
export interface ScenarioMeta {
  /** 场景标识，对应 `PipelineOptions.scenario` */
  id: ScenarioId
  /** 场景名词条 key（`scenarioDesktop` …） */
  labelKey: 'scenarioDesktop' | 'scenarioWeb' | 'scenarioService' | 'scenarioLibrary' | 'scenarioCi'
  /** 场景说明词条 key */
  hintKey: 'scenarioDesktopHint' | 'scenarioWebHint' | 'scenarioServiceHint' | 'scenarioLibraryHint' | 'scenarioCiHint'
  /** 默认技术栈 */
  stack: StackId
  /** 默认构建矩阵 */
  oses: readonly BuildOs[]
  /** 默认目标架构（与 oses 做笛卡尔积） */
  arches: readonly BuildArch[]
  /** 默认任务 */
  tasks: readonly TaskId[]
  /** 默认产物路径 */
  artifact: string
  /** 默认打包格式 */
  packageFormat: PackageFormat
  /** 默认启用的发布渠道 */
  publish: readonly PublishTargetId[]
  /** 默认自包含发布（.NET） */
  selfContained: boolean
}
