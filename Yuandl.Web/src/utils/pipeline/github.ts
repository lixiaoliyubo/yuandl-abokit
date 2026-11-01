/**
 * GitHub Actions emitter —— 把统一选项渲染成 workflow YAML。
 * ---------------------------------------------------------------------------
 * 结构（多平台发布的关键就是这两层）：
 *
 *   jobs.build   → matrix（OS × 架构），每个组合跑一遍构建，产物上传 artifact
 *   jobs.publish → needs: build，下载**全部** artifact，打包后按渠道逐个发布
 *
 * 为什么发布必须独立 job：只有把六个平台的产物聚到同一个工作目录，才能一次
 * 发一个 Release 带六个附件、一次推一个多架构镜像。
 *
 * 🔴 GitHub 特有坑：
 * - 矩阵里有 windows runner 时 `run:` 默认是 pwsh，`mkdir -p` / `cp` 全废 →
 *   含非 Linux 目标的 run 步骤一律显式 `shell: bash`（windows-latest 自带 Git Bash）；
 * - `run:` 里可以直接用 `$VERSION`（job env 已注入），但 `with:` 里**必须**用
 *   `${{ env.VERSION }}` 这类表达式，shell 变量不会被展开；
 * - 以星号开头的 glob（双星号开头的锁文件路径）在 YAML 里是 alias 语法，必须
 *   加引号（`scalar()` 会处理）；
 * - `upload-artifact` 的 path 不受 `working-directory` 影响，要自己拼前缀。
 */

import { OS_META } from './matrix'
import { githubReleaseWithAction, packBlock, publishBlocks } from './publish'
import { configPath, hasArtifactSource, resolveOptions, taskCommand } from './shared'
import type { ResolvedPipeline } from './shared'
import type { PipelineOptions, StackId } from './types'
import { headerBlock, pad, scalar, tidy } from './yaml'

/** 各技术栈的运行时安装步骤（0 缩进，调用方负责 pad） */
function setupSteps(r: ResolvedPipeline): string[] {
  const version = r.versions[0]
  const lockPath = r.workDir ? `${r.workDir}/${r.preset.lockFile}` : r.preset.lockFile
  const cache = r.options.cache
  // 🔴 缓存目录不存在时 setup-* 的**收尾（Post）步骤会硬失败**，不是警告：
  //    实测 .NET 项目没有任何 NuGet 依赖时，~/.nuget/packages 根本不会被创建，
  //    restore 明明成功，job 却以
  //      ##[error]Cache folder path is retrieved for .NET CLI but doesn't exist on disk
  //    判失败。npm / pip 的 cache 同理（Path Validation Error）。
  //    先在 setup 之前把目录建出来，代价是一条 mkdir，换来「零依赖项目也能跑」。
  const prepCache: string[] = []
  if (cache && r.preset.cachePath) {
    // 🔴 不能直接给 ~ 加引号："~/x" 里的 ~ 不会被展开，mkdir 会造出一个名为 ~ 的目录
    const dir = r.preset.cachePath.replace(/^~/, '$HOME')
    prepCache.push('- name: Prepare cache dir', `  run: mkdir -p "${dir}"`, '')
  }

  switch (r.options.stack) {
    case 'node':
      return [
        ...prepCache,
        '- uses: actions/setup-node@v4',
        '  with:',
        `    node-version: ${scalar(version)}`,
        ...(cache ? [`    cache: ${r.preset.cacheKind}`, `    cache-dependency-path: ${scalar(lockPath)}`] : []),
      ]
    case 'dotnet':
      return [
        ...prepCache,
        '- uses: actions/setup-dotnet@v4',
        '  with:',
        `    dotnet-version: ${scalar(version)}`,
        ...(cache ? ['    cache: true', `    cache-dependency-path: ${scalar(lockPath)}`] : []),
      ]
    case 'maven':
    case 'gradle':
      return [
        ...prepCache,
        '- uses: actions/setup-java@v4',
        '  with:',
        '    distribution: temurin',
        `    java-version: ${scalar(version)}`,
        ...(cache ? [`    cache: ${r.preset.cacheKind}`] : []),
      ]
    case 'python':
      return [
        ...prepCache,
        '- uses: actions/setup-python@v5',
        '  with:',
        `    python-version: ${scalar(version)}`,
        ...(cache ? [`    cache: ${r.preset.cacheKind}`, `    cache-dependency-path: ${scalar(lockPath)}`] : []),
      ]
    case 'go':
      return [
        ...prepCache,
        '- uses: actions/setup-go@v5',
        '  with:',
        `    go-version: ${scalar(version)}`,
        ...(cache ? ['    cache: true'] : []),
      ]
    case 'rust':
      return ['- uses: dtolnay/rust-toolchain@stable', ...(cache ? ['', '- uses: Swatinem/rust-cache@v2'] : [])]
    default:
      return []
  }
}

/** 一条 run 步骤 */
function runStep(name: string, command: string, bash: boolean, workDir: string): string[] {
  if (!command) return [`# TODO: ${name} —— 未填写命令，按需补上`, `- name: ${name}`, '  run: echo "skip"']
  const lines = [`- name: ${name}`]
  if (bash) lines.push('  shell: bash')
  if (workDir) lines.push(`  working-directory: ${workDir}`)
  if (command.includes('\n')) {
    lines.push('  run: |')
    lines.push(...command.split('\n').map((line) => (line ? `    ${line}` : line)))
  } else {
    lines.push(`  run: ${scalar(command)}`)
  }
  return lines
}

/** .NET 发布：每个目标用自己的 RID 输出到 artifacts/<slug> */
function dotnetPublishStep(r: ResolvedPipeline, targetExpr: string, bash: boolean): string[] {
  const project = (r.options.project || '').trim()
  if (r.options.stack !== 'dotnet' || !project || !r.tasks.includes('package')) return []
  const out = `artifacts/${targetExpr}`
  return [
    `- name: Publish ${targetExpr}`,
    ...(bash ? ['  shell: bash'] : []),
    '  run: |',
    `    dotnet publish ${project} -c Release -r ${targetExpr} --self-contained ${r.options.selfContained ? 'true' : 'false'} \\`,
    '      -p:Version="$VERSION" -p:InformationalVersion="$VERSION" \\',
    `      -o "${out}"`,
    `    test -d "${out}" || { echo "publish 输出为空"; exit 1; }`,
    // 🔴 不能用 `| head -30`：GitHub 的 bash 默认 -e -o pipefail，head 提前退出会让 ls
    //    收到 SIGPIPE（退出码 141），整个步骤被判失败。用 sed 读完输入即可避免
    `    ls -lh "${out}" | sed -n '1,30p'`,
  ]
}

/** 收集产物到 artifacts/<slug>（跨 OS 统一用 bash，cp 语义一致） */
function collectStep(r: ResolvedPipeline, targetExpr: string, bash: boolean): string[] {
  if (!r.tasks.includes('package')) return []
  if (r.options.stack === 'dotnet' && (r.options.project || '').trim()) {
    return ['- name: Artifacts ready', ...(bash ? ['  shell: bash'] : []), `  run: ls -lh "artifacts/${targetExpr}"`]
  }
  const lines = ['- name: Collect artifacts', ...(bash ? ['  shell: bash'] : []), '  run: |', `    mkdir -p "artifacts/${targetExpr}"`]
  for (const path of r.artifacts) {
    // 目录取其内容（包里不要多一层 dist/），文件直接复制
    lines.push(`    if [ -d ${scalar(path)} ]; then cp -r ${scalar(path)}/. "artifacts/${targetExpr}/"; else cp -r ${scalar(path)} "artifacts/${targetExpr}/"; fi`)
  }
  return lines
}

/** build job（job 名 2 缩进，steps 项 6 缩进） */
function buildJob(r: ResolvedPipeline): string[] {
  const bash = r.targets.some((target) => target.os !== 'ubuntu')
  const targetExpr = r.multiTarget ? '${{ matrix.target }}' : r.targets[0].slug
  const runner = r.multiTarget ? '${{ matrix.os }}' : OS_META[r.targets[0].os].runner
  const head = ['  build:', `    runs-on: ${runner}`]

  if (r.multiTarget) {
    head.push('    strategy:', '      fail-fast: false', '      matrix:', '        include:')
    for (const target of r.targets) {
      head.push(`          - os: ${OS_META[target.os].runner}`, `            target: ${target.slug}`)
    }
    if (r.versions.length > 1) {
      head.push('    # 多运行时版本：把 include 展开成 os × version 的组合，步骤里用 ${{ matrix.version }}')
    }
  }

  const steps: string[] = ['- uses: actions/checkout@v4']
  const setup = setupSteps(r)
  if (setup.length > 0) steps.push('', ...setup)

  for (const task of r.tasks) {
    if (task === 'package') continue
    const name = task === 'install' ? 'Install dependencies' : task === 'lint' ? 'Lint' : task === 'build' ? 'Build' : 'Test'
    steps.push('', ...runStep(name, taskCommand(r, task), bash, r.workDir))
  }

  const dotnetPublish = dotnetPublishStep(r, targetExpr, bash)
  if (dotnetPublish.length > 0) steps.push('', ...dotnetPublish)

  if (r.tasks.includes('package') && !hasArtifactSource(r)) {
    steps.push(
      '',
      '# TODO: 未填「产物路径」或 .NET 的「发布项目」，这里跳过产物收集 —— 否则会把整个仓库（含 .git）打进去',
      '- name: Skip artifact collection',
      ...(bash ? ['  shell: bash'] : []),
      '  run: echo "no artifact source configured"',
    )
  } else {
    const collect = collectStep(r, targetExpr, bash)
    if (collect.length > 0) {
      steps.push(
        '',
        ...collect,
        '',
        '- uses: actions/upload-artifact@v4',
        '  with:',
        `    name: ${targetExpr}`,
        `    path: artifacts/${targetExpr}`,
        '    if-no-files-found: error',
      )
    }
  }

  return [...head, '    steps:', ...pad(steps, 6)]
}

/** 一个带注释的 run 步骤（0 缩进） */
function shellStep(title: string, note: string, lines: string[]): string[] {
  return [`# ${note}`, `- name: ${title}`, '  run: |', ...pad(lines, 4)]
}

/** 发布阶段需要额外装的运行时（zip / awscli 走 apt，dotnet/node/python 走 setup-*） */
function toolSteps(r: ResolvedPipeline, tools: string[]): string[] {
  const steps: string[] = []
  const apt = tools.filter((tool) => tool === 'zip' || tool === 'awscli')
  if (apt.length > 0) {
    // awscli 只保证 pip 可用（Ubuntu 24.04 的 apt 包里已不稳定）
    const pkgs = [
      ...new Set(['ca-certificates', ...apt.filter((tool) => tool !== 'awscli'), ...(tools.includes('awscli') ? ['python3-pip'] : [])]),
    ]
    const pip = tools.includes('awscli') ? ' && sudo pip3 install --break-system-packages -q awscli' : ''
    steps.push('- name: Install tools', `  run: sudo apt-get update -qq && sudo apt-get install -y -qq ${pkgs.join(' ')}${pip}`)
  }
  /** 当前栈就是该工具时沿用用户填的版本，否则给平台主流版本 */
  const runtimeOf = (stack: StackId, fallback: string): string => (r.options.stack === stack ? r.versions[0] : fallback)
  if (tools.includes('dotnet')) {
    steps.push('', '- uses: actions/setup-dotnet@v4', '  with:', `    dotnet-version: ${scalar(runtimeOf('dotnet', '8.0.x'))}`)
  }
  if (tools.includes('node')) {
    steps.push('', '- uses: actions/setup-node@v4', '  with:', `    node-version: ${scalar(runtimeOf('node', '20'))}`)
  }
  if (tools.includes('python')) {
    steps.push('', '- uses: actions/setup-python@v5', '  with:', `    python-version: ${scalar(runtimeOf('python', '3.12'))}`)
  }
  return steps
}

/**
 * 各发布渠道在 GitHub Actions 上依赖的凭据名。
 * 🔴 GitHub 的 repository secrets **不会**自动注入成环境变量（GitLab 的 CI/CD variables 会），
 *    而发布脚本都用 `${VAR:?请设置 …}` 直接读环境变量 —— 不显式声明 env 的话，
 *    用户即使在 Settings → Secrets 里配好了，脚本里读到的仍是空值、当场 exit 1。
 */
const PUBLISH_SECRETS: Record<string, string[]> = {
  npm: ['NPM_TOKEN'],
  nuget: ['NUGET_API_KEY'],
  pypi: ['PYPI_API_TOKEN'],
  oss: ['OSS_ACCESS_KEY_ID', 'OSS_SECRET_ACCESS_KEY'],
  ssh: ['DEPLOY_HOST', 'DEPLOY_USER', 'DEPLOY_SSH_KEY'],
}

/** 跨平台 Release（不是当前宿主）需要的 token 与仓库标识 */
const RELEASE_HOST_SECRETS: Record<string, string[]> = {
  github: ['GH_TOKEN', 'GH_REPO'],
  gitee: ['GITEE_TOKEN', 'GITEE_REPOSITORY'],
  gitlab: ['GITLAB_TOKEN', 'GITLAB_PROJECT'],
}

/**
 * 收集 publish job 需要注入的 secret 名（去重、保持稳定顺序）。
 * @param r 规范化选项
 */
function publishSecretNames(r: ResolvedPipeline): string[] {
  const names = new Set<string>()
  /** 把一组 secret 名并入结果集 */
  const allow = (list: string[]) => {
    for (const name of list) names.add(name)
  }
  for (const id of r.publishes) {
    if (id === 'release') {
      // 宿主自身的 Release 走原生 action（softprops / 平台插件），不需要额外 token
      for (const host of r.releaseHosts) if (host !== 'github') allow(RELEASE_HOST_SECRETS[host] || [])
      continue
    }
    if (id === 'docker') {
      // ghcr 用内置 GITHUB_TOKEN（见下方 GHCR_TOKEN）；其它仓库才要账号密码
      if (r.registries.some((reg) => reg !== 'ghcr.io')) allow(['REGISTRY_USERNAME', 'REGISTRY_PASSWORD'])
      continue
    }
    allow(PUBLISH_SECRETS[id] || [])
  }
  return [...names]
}

/** publish job：汇总全部产物 → 打包 → 逐渠道发布 */
function publishJob(r: ResolvedPipeline): string[] {
  const head = ['  publish:', '    needs: build', '    runs-on: ubuntu-latest', '    permissions:', '      contents: write']
  if (r.registries.includes('ghcr.io')) head.push('      packages: write')

  // 🔴 publish job 与 build job 是两个容器：build 里 export 的 VERSION/TAG 不会传过来。
  //    缺了它们，docker tag ":$VERSION" / git commit "deploy $VERSION" 全是空值。
  const envLines: string[] = [`      VERSION: ${r.version}`, `      TAG: ${r.tag}`]
  if (r.registries.includes('ghcr.io')) {
    // docker login 需要 shell 里能读到 token；secrets 不会自动注入环境变量
    envLines.push('      GHCR_TOKEN: ${{ secrets.GITHUB_TOKEN }}', '      GHCR_ACTOR: ${{ github.actor }}')
  }
  if (r.publishes.includes('pages')) {
    // 只有想推到「独立站点仓库」时才需要这两个 secret；未配置时表达式为空，
    // 脚本自动回落到 checkout 自带的 origin（推回本仓库的 gh-pages 分支）。
    envLines.push('      PAGES_TOKEN: ${{ secrets.PAGES_TOKEN }}', '      PAGES_REMOTE: ${{ secrets.PAGES_REMOTE }}')
  }
  // 其它渠道的凭据同样要显式声明，否则脚本读到的永远是空值
  for (const name of publishSecretNames(r)) envLines.push(`      ${name}: \${{ secrets.${name} }}`)
  head.push('    env:', ...envLines)

  const steps: string[] = [
    '- uses: actions/checkout@v4',
    '',
    '- uses: actions/download-artifact@v4',
    '  with:',
    '    path: artifacts',
  ]

  const blocks = publishBlocks(r, 'github')
  const tools = new Set<string>()
  for (const block of blocks) for (const tool of block.tools) tools.add(tool)
  // 🔴 打包本身就要用 zip：工具必须先装，否则顺序反过来（先 pack 后 install tools）
  //    在没预装 zip 的 runner 上必挂 —— ubuntu-latest 恰好自带才被掩盖。
  if (r.publishes.includes('release') && hasArtifactSource(r)) {
    for (const tool of packBlock(r).tools) tools.add(tool)
  }
  const installSteps = toolSteps(r, [...tools])
  if (installSteps.length > 0) steps.push('', ...installSteps)

  // Release 渠道必须有可下载的包；其它渠道直接用产物目录
  if (r.publishes.includes('release') && hasArtifactSource(r)) {
    const pack = packBlock(r)
    steps.push('', ...shellStep(pack.title, pack.note, pack.lines))
  } else if (r.publishes.includes('release')) {
    steps.push('', '# TODO: 未配置产物来源（产物路径 / .NET 发布项目），Release 没有可上传的附件')
  }

  for (const block of blocks) {
    if (block.kind === 'github-release') {
      steps.push(
        '',
        '# 发布到 GitHub Release（当前平台，用官方 action 免手写 API）',
        '- name: Create GitHub release',
        '  uses: softprops/action-gh-release@v2',
        '  with:',
        ...pad(githubReleaseWithAction(r), 4),
      )
      continue
    }
    steps.push('', ...shellStep(block.title, block.note, block.lines))
  }

  return [...head, '    steps:', ...pad(steps, 6)]
}

/** 生成 GitHub Actions workflow */
export function buildGithubWorkflow(options: PipelineOptions): string {
  const r = resolveOptions(options)
  const lines: string[] = []

  lines.push(
    ...headerBlock(`${r.displayName} · GitHub Actions`, [
      `放置位置：${configPath('github', r.branches, r.id)}`,
      `触发方式：push 到 ${r.branches.join(' / ')}${options.onPullRequest ? '，以及 Pull Request' : ''}`,
      `版本规则：${r.tag}（版本前缀 + run_number）`,
      `构建矩阵：${r.targets.map((target) => target.slug).join(' / ')}（共 ${r.targets.length} 个产物）`,
      `发布渠道：${r.publishes.length > 0 ? r.publishes.join(', ') : '无'}`,
      '本文件由「流水线配置生成」工具生成，请按仓库实际情况调整命令与路径',
    ]),
  )

  lines.push(`name: ${scalar(r.displayName)}`, '')

  lines.push('on:', '  push:', `    branches: [${r.branches.join(', ')}]`)
  if (options.onPullRequest) lines.push('  pull_request:')
  if (options.onManual) lines.push('  workflow_dispatch:')
  lines.push('')

  lines.push('env:', `  VERSION: ${r.version}`, `  TAG: ${r.tag}`, `  APP_NAME: ${r.id}`)
  if (r.workDir) lines.push(`  WORKDIR: ${r.workDir}`)
  lines.push('')

  lines.push('jobs:', ...buildJob(r))
  if (r.publishes.length > 0) lines.push('', ...publishJob(r))

  return tidy(lines)
}
