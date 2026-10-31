/**
 * 流水线配置生成器（GhActionsView）词条（中文 / English 成对）。
 *
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 生成的 YAML 是**数据**，不进词条；
 * - 平台名 / 技术栈名 / 动作名（actions/checkout@v4、build@nodejs）都是固定
 *   标识，不翻译，只翻字段标签与说明。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  // 分组
  basic: '基础配置',
  env: '运行环境',
  tasks: '任务步骤',
  commands: '任务命令',
  artifact: '产物与打包',
  dockerTitle: 'Docker 镜像',
  deployTitle: 'SSH 部署',
  releaseTitle: '发布 Release',
  giteeTitle: '构建环境防坑（Gitee Go 2GiB 容器实测）',

  // 基础
  platform: '目标平台',
  stack: '技术栈',
  pipelineName: '流水线名称',
  namePlaceholder: 'CI',
  branches: '触发分支',
  branchesHint: '逗号分隔，如 main, release',
  onPullRequest: 'PR / MR 触发',
  onManual: '允许手动触发',

  // 环境
  runtimeVersions: '运行时版本',
  runtimeVersionsHint: '该技术栈对应版本，如 Node 20 / .NET 8.0.x / JDK 17',
  versionsHintGitee: 'Gitee Go 只能用单版本（插件参数），多版本请建多条流水线',
  workingDirectory: '工作目录',
  workingDirectoryHint: 'monorepo 子项目路径，留空为仓库根',
  cache: '缓存依赖',

  // 任务
  taskInstall: '安装依赖',
  taskLint: '代码检查',
  taskBuild: '构建',
  taskTest: '测试',
  taskPackage: '归档产物',
  taskDocker: 'Docker 镜像',
  taskDeploy: '部署',
  taskRelease: '发布 Release',
  installCommand: '安装依赖',
  lintCommand: '代码检查',
  buildCommand: '构建',
  testCommand: '测试',
  commandPlaceholder: '留空则跳过该步骤',

  // 产物
  artifactPaths: '产物路径',
  artifactPathsHint: '逗号分隔，相对工作目录，如 dist, build/libs',
  packageFormat: '打包格式',
  packageNone: '不打包',
  packageZip: 'zip',
  packageTar: 'tar.gz',

  // Docker
  imageName: '镜像名',
  imageNameHint: '不含仓库地址，如 owner/app',
  dockerfile: 'Dockerfile',
  registry: '镜像仓库',

  // 部署
  deployPath: '远端目录',
  deployPort: 'SSH 端口',
  deployCommand: '远端命令',
  deployCommandHint: '每行一条，在远端目录内依次执行；凭据走仓库密钥 / 环境变量',

  // 发布
  versionPrefix: '版本前缀',
  createRelease: '创建平台 Release',
  versionHint: '版本号 = 版本前缀 + 构建号（如 0.1.123），Release 会自动打 tag',

  // Gitee 防坑
  useMirror: 'Node 国内镜像',
  heapMb: 'Node 堆上限',
  heapMbOff: '不限制',
  rayonSingle: 'RAYON 单线程',
  enableWindowsTargeting: 'EnableWindowsTargeting',
  solution: '解决方案',
  project: '发布项目（csproj）',
  rid: '目标 RID',
  selfContained: '自包含发布',
  giteeGuardHint: '堆上限与 RAYON 单线程是 2GiB 构建容器的 OOM 防坑（rolldown 的 Rust 渲染不受 NODE_OPTIONS 管）；构建机内存充足时可关闭',

  // 输出
  output: '流水线 YAML',
  configPathPrefix: '落盘位置：',
  copy: '复制',
  copied: '已复制',
  copyFailed: '复制失败：{msg}',
  save: '保存',
  saved: '已保存到 {path}',
  saveFailed: '保存失败：{msg}',
  saveUnavailable: '当前不在宿主中运行，无法保存到本地文件',
  pickSaveTitle: '保存流水线配置',
  filterYamlDesc: 'YAML 文件',
  filterYamlPattern: '*.yml;*.yaml',
  filterAllDesc: '所有文件',
  filterAllPattern: '*.*',

  // 说明
  noteTitle: '说明',
  noteSecrets: '凭据一律走仓库的密钥 / 环境变量（DEPLOY_HOST、DEPLOY_USER、DEPLOY_SSH_KEY、REGISTRY_USERNAME、REGISTRY_PASSWORD），不要写进 YAML',
  noteCommands: '命令由技术栈带入默认值，可随意改成自己仓库的写法；留空表示跳过该步骤，勾了任务但没填命令会生成 TODO 注释',
  noteMatrix: '填多个运行时版本时，GitHub 会生成 matrix 并行构建；Gitee Go 与 GitLab CI 不支持矩阵，只取第一个版本',
  notePathGithub: '文件需放在 .github/workflows/ 才会被 GitHub 识别',
  notePathGitee: '文件需放在 .workflow/ 目录（如 .workflow/master-pipeline.yml），且必须用新版平铺 stages 格式',
  notePathGitlab: '文件名必须是仓库根目录的 .gitlab-ci.yml 才会被 GitLab 识别',
  noteGiteeChain: 'runner 单行失败不中止脚本，生成器已自动用 set -e + && 串联命令，防止「编译失败仍发版」的假绿',
  noteGiteeOom: 'Node 堆上限 / RAYON 单线程来自 2GiB 构建容器的实测教训，命令里用到 npm 时才会自动安装 Node',
  noteGiteeRelease: '开启发版会生成「构建 + CHANGELOG + Release」双阶段流水线，版本号 = 版本前缀.流水线构建号',
  noteGitlabDocker: 'docker job 用 docker:27-dind 服务，需要 runner 允许 privileged 或已配置 dind',
}

const en: PageMessages<typeof zh> = {
  basic: 'Basics',
  env: 'Runtime',
  tasks: 'Tasks',
  commands: 'Task commands',
  artifact: 'Artifacts & packaging',
  dockerTitle: 'Docker image',
  deployTitle: 'SSH deploy',
  releaseTitle: 'Release',
  giteeTitle: 'Build-environment guards (learned on 2 GiB Gitee containers)',

  platform: 'Target platform',
  stack: 'Stack',
  pipelineName: 'Pipeline name',
  namePlaceholder: 'CI',
  branches: 'Branches',
  branchesHint: 'Comma separated, e.g. main, release',
  onPullRequest: 'Run on PR / MR',
  onManual: 'Allow manual trigger',

  runtimeVersions: 'Runtime version',
  runtimeVersionsHint: 'Version for this stack, e.g. Node 20 / .NET 8.0.x / JDK 17',
  versionsHintGitee: 'Gitee Go takes a single version (plugin parameter); create one pipeline per version',
  workingDirectory: 'Working directory',
  workingDirectoryHint: 'Sub-project path in a monorepo; empty means repo root',
  cache: 'Cache dependencies',

  taskInstall: 'Install',
  taskLint: 'Lint',
  taskBuild: 'Build',
  taskTest: 'Test',
  taskPackage: 'Archive',
  taskDocker: 'Docker image',
  taskDeploy: 'Deploy',
  taskRelease: 'Release',
  installCommand: 'Install',
  lintCommand: 'Lint',
  buildCommand: 'Build',
  testCommand: 'Test',
  commandPlaceholder: 'Empty means skip this step',

  artifactPaths: 'Artifact paths',
  artifactPathsHint: 'Comma separated, relative to the working directory, e.g. dist, build/libs',
  packageFormat: 'Package format',
  packageNone: 'No archive',
  packageZip: 'zip',
  packageTar: 'tar.gz',

  imageName: 'Image name',
  imageNameHint: 'Without registry, e.g. owner/app',
  dockerfile: 'Dockerfile',
  registry: 'Registry',

  deployPath: 'Remote directory',
  deployPort: 'SSH port',
  deployCommand: 'Remote commands',
  deployCommandHint: 'One per line, run inside the remote directory; credentials come from repo secrets / variables',

  versionPrefix: 'Version prefix',
  createRelease: 'Create platform release',
  versionHint: 'Version = prefix + build number (e.g. {v}); the release step tags and attaches the archive',

  useMirror: 'Node China mirror',
  heapMb: 'Node heap limit',
  heapMbOff: 'Unlimited',
  rayonSingle: 'Single-thread RAYON',
  enableWindowsTargeting: 'EnableWindowsTargeting',
  solution: 'Solution',
  project: 'Publish project (csproj)',
  rid: 'Target RID',
  selfContained: 'Self-contained publish',
  giteeGuardHint: 'Heap limit and single-thread RAYON are OOM guards for 2 GiB build containers (rolldown renders in native rayon threads, unaffected by NODE_OPTIONS); disable on beefier runners',

  output: 'Pipeline YAML',
  configPathPrefix: 'Config location: ',
  copy: 'Copy',
  copied: 'Copied',
  copyFailed: 'Copy failed: {msg}',
  save: 'Save',
  saved: 'Saved to {path}',
  saveFailed: 'Save failed: {msg}',
  saveUnavailable: 'Not running in the desktop host, cannot save to a local file',
  pickSaveTitle: 'Save pipeline config',
  filterYamlDesc: 'YAML files',
  filterYamlPattern: '*.yml;*.yaml',
  filterAllDesc: 'All files',
  filterAllPattern: '*.*',

  noteTitle: 'Notes',
  noteSecrets: 'Credentials must come from repository secrets / variables (DEPLOY_HOST, DEPLOY_USER, DEPLOY_SSH_KEY, REGISTRY_USERNAME, REGISTRY_PASSWORD); never inline them',
  noteCommands: 'Commands come from stack defaults and can be edited freely; leaving one empty skips that step, and a task without a command produces a TODO comment',
  noteMatrix: 'With multiple runtime versions GitHub generates a build matrix; Gitee Go and GitLab CI have no matrix and only use the first version',
  notePathGithub: 'The file must live in .github/workflows/ for GitHub to pick it up',
  notePathGitee: 'The file must live in .workflow/ (e.g. .workflow/master-pipeline.yml) using the new flat stages format',
  notePathGitlab: 'The file must be .gitlab-ci.yml at the repository root',
  noteGiteeChain: 'Gitee runners do not abort on a failed line; the generator chains every command with set -e + && to prevent silent "failed build still releases"',
  noteGiteeOom: 'Heap limit / single-thread RAYON come from 2 GiB container incidents; Node is installed automatically only when a command uses npm',
  noteGiteeRelease: 'With release enabled the pipeline gets build + CHANGELOG + Release stages; version = prefix.pipeline build number',
  noteGitlabDocker: 'The docker job uses docker:27-dind, so the runner needs privileged mode or a configured dind',
}

export default { zh, en }
