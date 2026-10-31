/**
 * GitHub Actions emitter —— 把统一选项渲染成 workflow YAML。
 *
 * 结构：`on` + job 级 `env`（VERSION / APP_NAME / WORKDIR）+ 单个 `build` job。
 * 只有多运行时版本时才生成 `strategy.matrix`（GitHub 是三个平台里唯一原生支持
 * 构建矩阵的，另两个平台的 emitter 会退化成单版本）。
 *
 * 🔴 GitHub 特有坑：
 * - `run:` 里可以直接用 `$VERSION`（job env 已注入），但 `with:` 里**必须**用
 *   `${{ env.VERSION }}` / 表达式，shell 变量不会被展开；
 * - 以星号开头的 glob（如 `**` 加斜杠的锁文件路径）在 YAML 里是 alias 语法，
 *   必须加引号（`scalar()` 会处理）；
 * - `actions/upload-artifact` 的 path 不受 `working-directory` 影响，要自己拼前缀。
 */

import type { PipelineOptions } from './types'
import type { ResolvedPipeline } from './shared'
import { resolveOptions, taskCommand, configPath } from './shared'
import { headerBlock, pad, scalar, tidy } from './yaml'

/** setup-* 步骤（返回未缩进的步骤行；null 表示该栈无需安装运行时） */
function setupStep(r: ResolvedPipeline): string[] | null {
  const version = r.versions.length > 1 ? '${{ matrix.version }}' : r.versions[0]
  const lockPath = r.workDir ? `${r.workDir}/${r.preset.lockFile}` : r.preset.lockFile

  switch (r.options.stack) {
    case 'node':
      return [
        '- uses: actions/setup-node@v4',
        '  with:',
        `    node-version: ${scalar(version)}`,
        ...(r.options.cache ? [`    cache: ${r.preset.cacheKind}`, `    cache-dependency-path: ${scalar(lockPath)}`] : []),
      ]
    case 'dotnet':
      return [
        '- uses: actions/setup-dotnet@v4',
        '  with:',
        `    dotnet-version: ${scalar(version)}`,
        ...(r.options.cache ? [`    cache: true`, `    cache-dependency-path: ${scalar(lockPath)}`] : []),
      ]
    case 'maven':
    case 'gradle':
      return [
        '- uses: actions/setup-java@v4',
        '  with:',
        '    distribution: temurin',
        `    java-version: ${scalar(version)}`,
        ...(r.options.cache ? [`    cache: ${r.preset.cacheKind}`] : []),
      ]
    case 'python':
      return [
        '- uses: actions/setup-python@v5',
        '  with:',
        `    python-version: ${scalar(version)}`,
        ...(r.options.cache ? [`    cache: ${r.preset.cacheKind}`, `    cache-dependency-path: ${scalar(lockPath)}`] : []),
      ]
    case 'go':
      return ['- uses: actions/setup-go@v5', '  with:', `    go-version: ${scalar(version)}`, ...(r.options.cache ? ['    cache: true'] : [])]
    case 'rust':
      return ['- uses: dtolnay/rust-toolchain@stable', ...(r.options.cache ? ['', '- uses: Swatinem/rust-cache@v2'] : [])]
    default:
      return null
  }
}

/** 一条 run 步骤（自动带 working-directory） */
function runStep(r: ResolvedPipeline, name: string, command: string): string[] {
  if (!command) return [`# TODO: ${name} —— 未填写命令，按需补上`, `- name: ${name}`, '  run: echo "skip"']
  const lines = [`- name: ${name}`]
  if (r.workDir) lines.push(`  working-directory: ${r.workDir}`)
  if (command.includes('\n')) {
    lines.push('  run: |')
    lines.push(...command.split('\n').map((line) => (line ? `    ${line}` : line)))
  } else {
    lines.push(`  run: ${scalar(command)}`)
  }
  return lines
}

/** 归档步骤（压缩包 + upload-artifact），返回步骤行 */
function packageSteps(r: ResolvedPipeline): string[] {
  const lines: string[] = []
  const paths = r.artifacts.map((path) => (r.workDir ? `${r.workDir}/${path}` : path))

  if (r.options.packageFormat !== 'none') {
    const archive = r.options.packageFormat === 'zip' ? `${r.packageName}.zip` : `${r.packageName}.tar.gz`
    const pack =
      r.options.packageFormat === 'zip'
        ? `zip -rq "${archive}" ${r.artifacts.map((a) => `"${a}"`).join(' ')}`
        : `tar -czf "${archive}" ${r.artifacts.map((a) => `"${a}"`).join(' ')}`
    lines.push(
      '- name: Package artifact',
      ...(r.workDir ? [`  working-directory: ${r.workDir}`] : []),
      '  run: |',
      `    ${pack}`,
      `    ls -lh "${archive}"`,
      '',
    )
  }

  if (paths.length > 0) {
    lines.push('- name: Upload artifact', '  uses: actions/upload-artifact@v4', '  with:', `    name: ${r.id}`, '    path: |')
    for (const path of paths) lines.push(`      ${path}`)
    lines.push('    if-no-files-found: error')
  }
  return lines
}

/** Docker 步骤：buildx → login → build-push */
function dockerSteps(r: ResolvedPipeline): string[] {
  const registry = r.image.split('/')[0]
  const passwordFree = registry === 'ghcr.io' ? '${{ secrets.GITHUB_TOKEN }}' : '${{ secrets.REGISTRY_PASSWORD }}'
  const username = registry === 'ghcr.io' ? '${{ github.actor }}' : '${{ secrets.REGISTRY_USERNAME }}'
  return [
    '- uses: docker/setup-buildx-action@v3',
    '',
    '- uses: docker/login-action@v3',
    '  with:',
    `    registry: ${registry}`,
    `    username: ${username}`,
    `    password: ${passwordFree}`,
    '',
    '- uses: docker/build-push-action@v6',
    '  with:',
    `    context: ${r.workDir || '.'}`,
    `    file: ${r.workDir ? `${r.workDir}/` : ''}${(r.options.dockerfile || 'Dockerfile').replace(/^\.\//, '')}`,
    '    push: true',
    '    tags: |',
    `      ${r.image}:latest`,
    `      ${r.image}:${r.version}`,
    '    cache-from: type=gha',
    '    cache-to: type=gha,mode=max',
  ]
}

/** SSH 部署步骤：可选先传压缩包，再远端执行命令 */
function deploySteps(r: ResolvedPipeline): string[] {
  const host = '${{ secrets.DEPLOY_HOST }}'
  const user = '${{ secrets.DEPLOY_USER }}'
  const key = '${{ secrets.DEPLOY_SSH_KEY }}'
  const port = (r.options.deployPort || '22').trim()
  const lines: string[] = []

  if (r.options.packageFormat !== 'none') {
    const archive = r.options.packageFormat === 'zip' ? `${r.packageName}.zip` : `${r.packageName}.tar.gz`
    lines.push(
      '- name: Upload archive',
      '  uses: appleboy/scp-action@v0.1.7',
      '  with:',
      `    host: ${host}`,
      `    username: ${user}`,
      `    key: ${key}`,
      `    port: ${port}`,
      `    source: ${archive}`,
      '    target: /tmp',
      '',
    )
  }

  const script = [(r.options.deployCommand || 'git pull').trim(), 'echo "deploy done"'].join('\n')
  lines.push(
    '- name: Deploy over SSH',
    '  uses: appleboy/ssh-action@v1',
    '  with:',
    `    host: ${host}`,
    `    username: ${user}`,
    `    key: ${key}`,
    `    port: ${port}`,
    '    script: |',
    `      cd ${(r.options.deployPath || '/var/www/app').trim()}`,
    ...script.split('\n').map((line) => `      ${line}`),
  )
  return lines
}

/** Release 步骤：用 GITHUB_TOKEN 建 tag + Release，附上压缩包 */
function releaseSteps(r: ResolvedPipeline): string[] {
  const files = r.options.packageFormat !== 'none' ? [`${r.packageName}.${r.options.packageFormat === 'zip' ? 'zip' : 'tar.gz'}`] : []
  const lines = [
    '- name: Create release',
    '  uses: softprops/action-gh-release@v2',
    '  with:',
    `    tag_name: ${r.tag}`,
    `    name: ${scalar(`${r.displayName} ${r.tag}`)}`,
    '    generate_release_notes: true',
  ]
  if (files.length > 0) {
    lines.push('    files: |')
    for (const file of files) lines.push(`      ${file}`)
  }
  return lines
}

/** 按任务顺序收集全部步骤 */
function collectSteps(r: ResolvedPipeline): string[] {
  const steps: string[] = ['- uses: actions/checkout@v4', '']
  const setup = setupStep(r)
  if (setup) steps.push(...setup, '')

  const entries: Array<() => string[]> = []
  for (const task of r.tasks) {
    switch (task) {
      case 'install':
        entries.push(() => runStep(r, 'Install dependencies', taskCommand(r, 'install')))
        break
      case 'lint':
        entries.push(() => runStep(r, 'Lint', taskCommand(r, 'lint')))
        break
      case 'build':
        entries.push(() => runStep(r, 'Build', taskCommand(r, 'build')))
        break
      case 'test':
        entries.push(() => runStep(r, 'Test', taskCommand(r, 'test')))
        break
      case 'package':
        entries.push(() => packageSteps(r))
        break
      case 'docker':
        entries.push(() => dockerSteps(r))
        break
      case 'deploy':
        entries.push(() => deploySteps(r))
        break
      case 'release':
        entries.push(() => releaseSteps(r))
        break
    }
  }

  for (const entry of entries) steps.push(...entry(), '')
  return steps
}

/** 生成 GitHub Actions workflow */
export function buildGithubWorkflow(options: PipelineOptions): string {
  const r = resolveOptions(options)
  const lines: string[] = []

  lines.push(
    ...headerBlock(`${r.displayName} · GitHub Actions`, [
      `放置位置：${configPath('github', r.branches, r.id)}`,
      `触发方式：push 到 ${r.branches.join(' / ')}${r.options.onPullRequest ? '，以及 Pull Request' : ''}`,
      `版本规则：${r.tag}（版本前缀 + run_number）`,
      '本文件由「流水线配置生成」工具生成，请按仓库实际情况调整命令与路径',
    ]),
  )

  lines.push(`name: ${scalar(r.displayName)}`, '')

  // on
  lines.push('on:', '  push:', `    branches: [${r.branches.join(', ')}]`)
  if (r.options.onPullRequest) lines.push('  pull_request:')
  if (r.options.onManual) lines.push('  workflow_dispatch:')
  lines.push('')

  // env
  lines.push('env:', `  VERSION: ${r.version}`, `  APP_NAME: ${r.id}`)
  if (r.workDir) lines.push(`  WORKDIR: ${r.workDir}`)
  lines.push('')

  // job
  lines.push('jobs:', '  build:', '    runs-on: ubuntu-latest')
  if (r.versions.length > 1) {
    lines.push('    strategy:', '      fail-fast: false', '      matrix:', `        version: [${r.versions.join(', ')}]`)
  }
  lines.push('    steps:')
  lines.push(...pad(collectSteps(r), 6))

  return tidy(lines)
}
