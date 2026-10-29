/**
 * GitHub Actions workflow 生成器（GhActionsView）词条（中文 / English 成对）。
 *
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 生成的 YAML 是**数据**，不进词条；
 * - `runs-on` / 包管理器 / 动作名（actions/checkout@v4）都是 GitHub 的固定标识，
 *   不翻译，只翻字段标签与说明。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  template: '模板',
  templateNode: 'Node.js',
  templateDotnet: '.NET',
  templateDocker: 'Docker 镜像',
  templateDeploy: 'SSH 部署',
  workflowName: 'workflow 名称',
  namePlaceholder: 'CI',
  branches: '触发分支',
  branchesHint: '逗号分隔，如 main, release',
  onPullRequest: '在 Pull Request 上触发',
  onDispatch: '允许手动触发',
  runsOn: '运行环境',
  versions: '运行时版本',
  versionsHint: '逗号分隔；多个版本会自动生成 matrix 并行构建',
  packageManager: '包管理器',
  cache: '缓存依赖',
  workingDirectory: '工作目录',
  workingDirectoryHint: 'monorepo 子项目路径，留空为仓库根目录',
  deployPort: 'SSH 端口',
  deployPath: '远端目录',
  deployCommand: '部署命令',
  deployCommandHint: '每行一条，在远端目录内依次执行',
  output: 'workflow YAML',
  copy: '复制',
  copied: '已复制',
  copyFailed: '复制失败：{msg}',
  save: '保存',
  saved: '已保存到 {path}',
  saveFailed: '保存失败：{msg}',
  saveUnavailable: '当前不在宿主中运行，无法保存到本地文件',
  pickSaveTitle: '保存 workflow',
  filterYamlDesc: 'YAML 文件',
  filterYamlPattern: '*.yml;*.yaml',
  filterAllDesc: '所有文件',
  filterAllPattern: '*.*',
  noteTitle: '说明',
  noteMatrix: '填多个版本会生成 matrix 并行任务，单版本则直接写死版本号',
  noteCache: '启用缓存会带上 cache 与缓存依赖文件路径，命中后可显著缩短安装时间',
  noteSecrets: '部署凭据一律走仓库 Secrets（DEPLOY_HOST / DEPLOY_USER / DEPLOY_SSH_KEY），不要写进 YAML',
  notePath: '文件需放在仓库的 .github/workflows/ 目录下才会被 GitHub 识别',
}

const en: PageMessages<typeof zh> = {
  template: 'Template',
  templateNode: 'Node.js',
  templateDotnet: '.NET',
  templateDocker: 'Docker image',
  templateDeploy: 'SSH deploy',
  workflowName: 'Workflow name',
  namePlaceholder: 'CI',
  branches: 'Branches',
  branchesHint: 'Comma separated, e.g. main, release',
  onPullRequest: 'Run on pull requests',
  onDispatch: 'Allow manual trigger',
  runsOn: 'Runner',
  versions: 'Runtime versions',
  versionsHint: 'Comma separated; multiple versions produce a build matrix',
  packageManager: 'Package manager',
  cache: 'Cache dependencies',
  workingDirectory: 'Working directory',
  workingDirectoryHint: 'Sub-project path in a monorepo; empty means repo root',
  deployPort: 'SSH port',
  deployPath: 'Remote directory',
  deployCommand: 'Deploy commands',
  deployCommandHint: 'One per line, executed in the remote directory',
  output: 'Workflow YAML',
  copy: 'Copy',
  copied: 'Copied',
  copyFailed: 'Copy failed: {msg}',
  save: 'Save',
  saved: 'Saved to {path}',
  saveFailed: 'Save failed: {msg}',
  saveUnavailable: 'Not running in the desktop host, cannot save to a local file',
  pickSaveTitle: 'Save workflow',
  filterYamlDesc: 'YAML files',
  filterYamlPattern: '*.yml;*.yaml',
  filterAllDesc: 'All files',
  filterAllPattern: '*.*',
  noteTitle: 'Notes',
  noteMatrix: 'Multiple versions create a matrix job; a single version is written inline',
  noteCache: 'Caching adds the cache option and lockfile path, greatly shortening installs',
  noteSecrets: 'Deploy credentials must come from repository secrets (DEPLOY_HOST / DEPLOY_USER / DEPLOY_SSH_KEY)',
  notePath: 'The file must live in .github/workflows/ for GitHub to pick it up',
}

export default { zh, en }
