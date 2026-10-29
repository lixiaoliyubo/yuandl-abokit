/**
 * GitHub Actions workflow 模板与 YAML 生成 —— 纯逻辑，零依赖、零文案。
 * ---------------------------------------------------------------------------
 * 四个模板（Node / .NET / Docker / SSH 部署）共用一套表单参数，各自只负责
 * 「jobs 里的步骤」，`name` / `on` / `runs-on` / `matrix` 由公共部分拼装，
 * 新增模板只需往 `TEMPLATES` 里加一项，不需要改生成流程。
 *
 * 🔴 YAML 是手写拼装的（不引 js-yaml —— 输出是给人抄的，保留注释与空行比
 *    结构化序列化更实用），所以每个模板的缩进必须自己负责对齐：统一用 6 空格
 *    进 steps，步骤内部再用 8 / 10 空格。
 */

/** 可选模板 */
export type WorkflowTemplate = 'node' | 'dotnet' | 'docker' | 'deploy'

/** 包管理器（仅 Node 模板用） */
export type PackageManager = 'npm' | 'pnpm' | 'yarn'

/** 表单参数 */
export interface WorkflowOptions {
  /** 模板 */
  template: WorkflowTemplate
  /** workflow 名称 */
  name: string
  /** 触发分支（逗号分隔） */
  branches: string
  /** 是否在 PR 上触发 */
  onPullRequest: boolean
  /** 是否允许手动触发 */
  onDispatch: boolean
  /** 运行环境 */
  runsOn: string
  /** 语言/运行时版本（逗号分隔，多个则走 matrix） */
  versions: string
  /** 包管理器 */
  packageManager: PackageManager
  /** 是否启用依赖缓存 */
  cache: boolean
  /** 工作目录（monorepo 场景） */
  workingDirectory: string
  /** 部署目标主机（写成 secrets 占位时留空即可） */
  deployPort: string
  /** 部署目录 */
  deployPath: string
  /** 部署后执行的命令 */
  deployCommand: string
}

/** 一个模板的构建结果：steps 片段 + 需要额外声明的 job 级字段 */
interface TemplateResult {
  /** steps 的 YAML 行（缩进到 6 空格起） */
  steps: string[]
  /** job 级附加字段（如 container / services），缩进 4 空格起 */
  jobExtras?: string[]
}

/** 把逗号分隔的版本串拆成数组（去空、去重、保序） */
export function splitVersions(input: string): string[] {
  const seen = new Set<string>()
  const out: string[] = []
  for (const part of input.split(',')) {
    const value = part.trim()
    if (!value || seen.has(value)) continue
    seen.add(value)
    out.push(value)
  }
  return out.length > 0 ? out : ['latest']
}

/** 把逗号分隔的分支串拆成数组 */
export function splitBranches(input: string): string[] {
  const list = input
    .split(',')
    .map((item) => item.trim())
    .filter(Boolean)
  return list.length > 0 ? list : ['main']
}

/** 缩进每一行（空行保持空） */
function pad(lines: string[], spaces: number): string[] {
  const prefix = ' '.repeat(spaces)
  return lines.map((line) => (line ? prefix + line : line))
}

/** Node 模板：checkout → 包管理器 → setup-node（带缓存）→ 安装 → 构建 → 测试 */
function nodeTemplate(options: WorkflowOptions, versions: string[]): TemplateResult {
  const steps: string[] = ['- uses: actions/checkout@v4', '']
  const cwd = options.workingDirectory.trim()
  // `run` 步骤的目录用 working-directory 属性（不是 with:），monorepo 场景必填
  const cwdLine = cwd ? `\n        working-directory: ${cwd}` : ''
  const lockFile =
    options.packageManager === 'pnpm' ? 'pnpm-lock.yaml' : options.packageManager === 'yarn' ? 'yarn.lock' : 'package-lock.json'

  if (options.packageManager === 'pnpm') {
    steps.push('- uses: pnpm/action-setup@v4', '  with:', '    version: 9', '')
  }
  if (options.packageManager === 'yarn') {
    steps.push('- run: corepack enable', '')
  }

  steps.push('- uses: actions/setup-node@v4', '  with:')
  steps.push(`    node-version: ${versions.length > 1 ? '${{ matrix.version }}' : versions[0]}`)
  if (options.cache) {
    steps.push(`    cache: ${options.packageManager}`)
    if (cwd) steps.push(`    cache-dependency-path: ${cwd}/${lockFile}`)
  }
  steps.push('')

  const install =
    options.packageManager === 'pnpm'
      ? 'pnpm install --frozen-lockfile'
      : options.packageManager === 'yarn'
        ? 'yarn install --immutable'
        : 'npm ci'
  const runScript = options.packageManager === 'npm' ? 'npm run' : options.packageManager

  steps.push('- name: Install', `  run: ${install}${cwdLine}`, '')
  steps.push(`- name: Build`, `  run: ${runScript} build${cwdLine}`, '')
  steps.push(`- name: Test`, `  run: ${options.packageManager === 'npm' ? 'npm test' : `${options.packageManager} test`}${cwdLine}`)
  return { steps }
}

/** .NET 模板：checkout → setup-dotnet（带锁文件缓存）→ restore → build → test */
function dotnetTemplate(options: WorkflowOptions, versions: string[]): TemplateResult {
  const steps: string[] = ['- uses: actions/checkout@v4', '', '- uses: actions/setup-dotnet@v4', '  with:']
  steps.push(`    dotnet-version: ${versions.length > 1 ? '${{ matrix.version }}' : versions[0]}`)
  if (options.cache) {
    steps.push('    cache: true', "    cache-dependency-path: '**/packages.lock.json'")
  }
  steps.push(
    '',
    '- run: dotnet restore',
    '- run: dotnet build --no-restore -c Release',
    '- run: dotnet test --no-build -c Release',
  )
  return { steps }
}

/** Docker 模板：buildx → 登录 GHCR → build & push（GHA 缓存） */
function dockerTemplate(): TemplateResult {
  return {
    steps: [
      '- uses: actions/checkout@v4',
      '',
      '- uses: docker/setup-buildx-action@v3',
      '',
      '- uses: docker/login-action@v3',
      '  with:',
      '    registry: ghcr.io',
      '    username: ${{ github.actor }}',
      '    password: ${{ secrets.GITHUB_TOKEN }}',
      '',
      '- uses: docker/build-push-action@v6',
      '  with:',
      '    context: .',
      '    push: true',
      '    tags: ghcr.io/${{ github.repository }}:latest',
      '    cache-from: type=gha',
      '    cache-to: type=gha,mode=max',
    ],
  }
}

/** SSH 部署模板：checkout → 构建占位 → appleboy/ssh-action 远端执行 */
function deployTemplate(options: WorkflowOptions): TemplateResult {
  const command = options.deployCommand.trim() || 'git pull && docker compose up -d --build'
  return {
    steps: [
      '- uses: actions/checkout@v4',
      '',
      '# 在这里插入构建步骤（构建产物随 rsync 一起上传，或改成远端构建）',
      '- name: Build artifacts',
      '  run: echo "replace with your build command"',
      '',
      '- name: Deploy over SSH',
      '  uses: appleboy/ssh-action@v1',
      '  with:',
      '    host: ${{ secrets.DEPLOY_HOST }}',
      '    username: ${{ secrets.DEPLOY_USER }}',
      '    key: ${{ secrets.DEPLOY_SSH_KEY }}',
      `    port: ${options.deployPort.trim() || '22'}`,
      '    script: |',
      `      cd ${options.deployPath.trim() || '/var/www/app'}`,
      ...command.split('\n').map((line) => `      ${line}`),
    ],
  }
}

/** 模板注册表：新增模板只需在这里加一项 */
const TEMPLATES: Record<WorkflowTemplate, (options: WorkflowOptions, versions: string[]) => TemplateResult> = {
  node: nodeTemplate,
  dotnet: dotnetTemplate,
  docker: dockerTemplate,
  deploy: deployTemplate,
}

/** 生成完整 workflow YAML */
export function buildWorkflow(options: WorkflowOptions): string {
  const versions = splitVersions(options.versions)
  const branches = splitBranches(options.branches)
  const lines: string[] = []

  lines.push(`name: ${options.name.trim() || 'CI'}`, '')

  // on
  lines.push('on:')
  lines.push('  push:')
  lines.push(`    branches: [${branches.join(', ')}]`)
  if (options.onPullRequest) lines.push('  pull_request:')
  if (options.onDispatch) lines.push('  workflow_dispatch:')
  lines.push('')

  // jobs
  lines.push('jobs:')
  lines.push('  build:')
  lines.push(`    runs-on: ${options.runsOn}`)

  const result = TEMPLATES[options.template](options, versions)

  if (versions.length > 1) {
    lines.push('    strategy:')
    lines.push('      fail-fast: false')
    lines.push('      matrix:')
    lines.push(`        version: [${versions.join(', ')}]`)
  }

  if (result.jobExtras && result.jobExtras.length > 0) {
    lines.push(...pad(result.jobExtras, 4))
  }

  lines.push('    steps:')
  lines.push(...pad(result.steps, 6))

  // 末尾统一收一个换行，粘进仓库就是标准格式
  return `${lines.join('\n').replace(/\n{3,}/g, '\n\n')}\n`
}
