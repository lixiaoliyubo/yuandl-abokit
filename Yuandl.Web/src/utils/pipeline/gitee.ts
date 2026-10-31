/**
 * Gitee Go emitter —— 把统一选项渲染成 `.workflow/<branch>-pipeline.yml`。
 * ---------------------------------------------------------------------------
 * 以本仓库实战跑通的流水线为黄金样本，把踩过的坑固化成生成规则：
 * - 新版**平铺 stages**（`- name:` + `steps:`），旧版 `- stage:` 嵌套会报
 *   「stages[N] 的 steps 配置缺失或格式错误」；
 * - runner **单行失败不中止**，命令一律 `set -e` + `&&` 串联，防「编译失败仍发版」；
 * - Linux 镜像编 Windows 目标必须 `-p:EnableWindowsTargeting=true`（NETSDK1100）；
 * - 镜像里不带 Node：检测到命令用到 npm/pnpm/yarn 时自动插入 Node 安装块
 *   （国内优先 npmmirror，回退华为云）；
 * - 2GiB 容器 OOM：NODE_OPTIONS 堆上限 + RAYON_NUM_THREADS=1
 *   （rolldown 的 Rust 渲染不受 NODE_OPTIONS 管）；
 * - `caches` 默认关闭（NuGet 缓存上 GB 时回传缓存服务会挂死）。
 *
 * 🔴 Gitee Go 没有构建矩阵、没有 PR 级的 `pull_request` 语义（用 `triggers.pr`），
 *    也不支持 `secrets` —— 凭据走「仓库设置 → 环境变量」，生成的文件里按
 *    `$DEPLOY_HOST` 这类环境变量引用。
 */

import type { PipelineOptions } from './types'
import { configPath, resolveOptions, taskCommand } from './shared'
import { headerBlock, pad, scalar, tidy } from './yaml'

/** 安装 Node 的命令块（Gitee 官方镜像不带 npm；国内源优先） */
function nodeInstallLines(useMirror: boolean, version: string): string[] {
  const v = (version || '20').trim().replace(/^v/, '')
  const tarball = `node-v${v}-linux-x64.tar.gz`
  const lines = [`# 安装 Node（镜像不带 npm）`]
  if (useMirror) {
    lines.push(
      `curl -fSsL --connect-timeout 10 --max-time 180 https://cdn.npmmirror.com/binaries/node/v${v}/${tarball} -o /tmp/node.tar.gz || curl -fSsL --connect-timeout 10 --max-time 180 https://mirrors.huaweicloud.com/nodejs/v${v}/${tarball} -o /tmp/node.tar.gz`,
    )
  } else {
    lines.push(`curl -fSsL --connect-timeout 10 --max-time 180 https://nodejs.org/dist/v${v}/${tarball} -o /tmp/node.tar.gz`)
  }
  lines.push(
    'mkdir -p "$HOME/node" && tar -xzf /tmp/node.tar.gz -C "$HOME/node" --strip-components=1',
    'export PATH="$HOME/node/bin:$PATH"',
    'node -v && npm -v',
  )
  return lines
}

/** 判断命令里是否用到 Node 工具链（决定要不要装 Node） */
function needsNode(commands: string[]): boolean {
  return commands.some((command) => /\b(npm|pnpm|yarn|npx|node)\b/.test(command))
}

/**
 * 给以 `dotnet ` 开头的命令补 EnableWindowsTargeting。
 * 🔴 只补 dotnet 命令：Linux 构建机编 Windows 目标不加这个参数会直接 NETSDK1100。
 */
function withDotnetFlags(command: string, options: PipelineOptions): string {
  if (options.stack !== 'dotnet' || !options.enableWindowsTargeting) return command
  return command.replace(/\bdotnet (restore|build|publish)\b(?!.*EnableWindowsTargeting)/g, (match) => `${match} -p:EnableWindowsTargeting=true`)
}

/** 运行时 step 类型与本平台要求的版本参数 */
function buildStepMeta(stack: string, version: string): { step: string; params: string[]; note?: string } {
  switch (stack) {
    case 'node':
      return { step: 'build@nodejs', params: [`nodeVersion: '${version || '20'}'`] }
    case 'dotnet':
      return { step: 'build@dotnet', params: [`dotnetVersion: '${version || '8.0'}'`] }
    case 'maven':
      return { step: 'build@maven', params: [`jdkVersion: '${version || '17'}'`, "mavenVersion: '3.6.3'"] }
    case 'gradle':
      return { step: 'build@gradle', params: [`jdkVersion: '${version || '17'}'`, "gradleVersion: '8.5'"] }
    default:
      return {
        step: 'build@nodejs',
        params: ["nodeVersion: '20'"],
        note: '当前技术栈没有专用构建插件，这里借 Node 构建镜像的 Linux 环境执行命令；若组织内有自定义镜像请替换 step',
      }
  }
}

/** 收集 build 阶段要执行的 shell 命令（顺序与 TASK_ORDER 一致） */
function buildCommands(options: PipelineOptions): string[] {
  const r = resolveOptions(options)
  const cmds: string[] = ['set -e', `export VERSION=${r.version}`, 'echo "===== 构建 v$VERSION（提交 ${GITEE_COMMIT}） ====="']
  const wd = r.workDir
  const steps: string[] = []

  for (const task of r.tasks) {
    const command = taskCommand(r, task)
    if (task === 'install' || task === 'lint' || task === 'build' || task === 'test') {
      // 勾了任务但没填命令 → 留一条可读提示，不静默跳过（用户可能是想先占位）
      if (!command) steps.push(`echo "TODO: ${task} 命令未填写，按需补上"`)
      else steps.push(withDotnetFlags(command.replace(/\n+/g, ' && '), options))
    }
  }

  // Node：命令用到 npm 等工具时才装（Gitee 镜像不带 Node）
  if (needsNode(steps)) {
    cmds.push('', ...nodeInstallLines(options.useMirror, r.versions[0]))
    const guard: string[] = []
    if (options.heapMb > 0) guard.push(`export NODE_OPTIONS="--max-old-space-size=${options.heapMb}"`)
    if (options.rayonSingle) guard.push('export RAYON_NUM_THREADS=1')
    if (guard.length > 0) {
      cmds.push('# OOM 防坑（2GiB 容器实测）：rolldown 的 Rust 渲染不受 NODE_OPTIONS 管', ...guard)
    }
  }

  if (steps.length > 0) {
    cmds.push('', wd ? `cd ${wd}` : '# 在仓库根目录执行', ...steps)
  }

  // .NET 发布：填了 csproj 才走 publish（否则按普通产物归档）
  const isDotnet = options.stack === 'dotnet'
  const wt = options.enableWindowsTargeting ? ' -p:EnableWindowsTargeting=true' : ''
  if (isDotnet && r.tasks.includes('package') && options.project.trim()) {
    const rid = (options.rid || 'win-x64').trim()
    const out = `publish/${r.id}-${rid}`
    cmds.push(
      '',
      `# 发布 ${rid}${options.selfContained ? '（自包含）' : '（框架依赖）'}`,
      `dotnet publish ${options.project.trim()} -c Release -r ${rid} --self-contained ${options.selfContained ? 'true' : 'false'} -p:PublishSingleFile=false -p:Version=$VERSION -p:InformationalVersion=$VERSION -o ${out}${wt}`,
      '# 产物自检：目录为空就退出，杜绝发空包',
      `test -d ${out}`,
      `ls -lh ${out} | head -40`,
    )
  }

  // 打包：Release 附件（zip 体积小、下载快）
  if (r.tasks.includes('package') && r.options.packageFormat !== 'none') {
    const targets = r.artifacts.length > 0 ? r.artifacts.map((path) => `"${path}"`).join(' ') : ''
    if (r.options.packageFormat === 'zip') {
      cmds.push(
        '',
        'command -v zip >/dev/null 2>&1 || (apt-get install -y zip 2>/dev/null || yum install -y zip 2>/dev/null || true)',
        `zip -rq "${r.id}-v$VERSION.zip" ${targets || '.'}`,
        `test -f "${r.id}-v$VERSION.zip"`,
      )
    } else {
      cmds.push('', `tar -czf "${r.id}-v$VERSION.tar.gz" ${targets || '.'}`, `test -f "${r.id}-v$VERSION.tar.gz"`)
    }
  }

  // Docker
  if (r.tasks.includes('docker')) {
    const image = r.image
    cmds.push(
      '',
      '# 需要构建环境里有可用的 docker（不自带请换自定义镜像）',
      `docker build -f ${(options.dockerfile || 'Dockerfile').replace(/^\.\//, '')} -t "${image}:$VERSION" -t "${image}:latest" ${wd || '.'}`,
      'docker login -u "$REGISTRY_USERNAME" -p "$REGISTRY_PASSWORD"',
      `docker push "${image}:$VERSION"`,
      `docker push "${image}:latest"`,
    )
  }

  // SSH 部署
  if (r.tasks.includes('deploy')) {
    const port = (options.deployPort || '22').trim()
    const target = (options.deployPath || '/var/www/app').trim()
    const script = (options.deployCommand || 'git pull').trim().replace(/\n+/g, ' && ')
    cmds.push(
      '',
      '# 凭据走「仓库设置 → 环境变量」：DEPLOY_HOST / DEPLOY_USER / DEPLOY_SSH_KEY / DEPLOY_PORT',
      'mkdir -p ~/.ssh && printf "%s\\n" "$DEPLOY_SSH_KEY" > ~/.ssh/id_rsa && chmod 600 ~/.ssh/id_rsa',
      `ssh -o StrictHostKeyChecking=no -p "\${DEPLOY_PORT:-${port}}" "$DEPLOY_USER@$DEPLOY_HOST" "cd ${target} && ${script}"`,
    )
  }

  return cmds
}

/** 产物条目（artifacts.path），随技术栈与打包方式变化 */
function artifactPaths(options: PipelineOptions): string[] {
  const r = resolveOptions(options)
  const out: string[] = []
  if (options.stack === 'dotnet' && options.project.trim()) {
    out.push(`publish/${r.id}-${(options.rid || 'win-x64').trim()}`)
  } else {
    out.push(...r.artifacts)
  }
  if (r.tasks.includes('package') && options.packageFormat !== 'none') {
    out.push(`${r.id}-v${r.version}.${options.packageFormat === 'zip' ? 'zip' : 'tar.gz'}`)
  }
  return out
}

/** 生成 Gitee Go 流水线 */
export function buildGiteePipeline(options: PipelineOptions): string {
  const r = resolveOptions(options)
  const meta = buildStepMeta(options.stack, r.versions[0])
  const cmds = buildCommands(options)
  const hasRelease = r.tasks.includes('release') && options.createRelease
  const lines: string[] = []

  lines.push(
    ...headerBlock(`${r.displayName} · Gitee Go`, [
      `放置位置：${configPath('gitee', r.branches, r.id)}`,
      `触发方式：push 到 ${r.branches.join(' / ')}${options.onPullRequest ? '，以及 Pull Request' : ''}`,
      `版本规则：${r.tag}（版本前缀 + 流水线构建号）`,
      '本文件由「流水线配置生成」工具生成，请按仓库实际情况调整命令与路径',
    ]),
  )

  lines.push("version: '1.0'", '', `name: ${r.id}`, `displayName: ${scalar(r.displayName)}`, '')

  // 触发
  lines.push('triggers:', '  trigger: auto', '  push:', '    branches:', '      precise:')
  for (const branch of r.branches) lines.push(`        - ${branch}`)
  if (options.onPullRequest) {
    lines.push('  pr:', '    branches:', '      include:')
    for (const branch of r.branches) lines.push(`        - ${branch}`)
  }
  lines.push('')

  // 阶段一：构建
  lines.push(
    'stages:',
    '  # --------------------------------------------------------------------------',
    '  # 阶段一：构建与校验',
    '  # --------------------------------------------------------------------------',
    '  - name: build',
    `    displayName: '构建与校验'`,
    '    strategy: naturally',
    '    trigger: auto',
    '    steps:',
    `      - step: ${meta.step}`,
    '        name: build_main',
    "        displayName: '构建与校验'",
    ...meta.params.map((param) => `        ${param}`),
  )
  if (meta.note) lines.push(`        # ${meta.note}`)
  lines.push('        commands:')
  lines.push(
    ...pad(
      cmds.map((line) => (line === '' ? '' : line.startsWith('#') ? line : `- ${scalar(line)}`)),
      10,
    ),
  )

  // 产物与缓存
  const paths = artifactPaths(options)
  if (paths.length > 0) {
    lines.push('        artifacts:', '          - name: RELEASE_PACKAGE', '            path:')
    for (const path of paths) lines.push(`              - ${path}`)
  }
  if (options.cache && r.preset.cachePath) {
    lines.push('        caches:', `          - ${r.preset.cachePath}`)
  }
  lines.push('        notify: []', '        strategy:', "          retry: '1'")

  // CHANGELOG（Release 描述来源）
  if (hasRelease) {
    const changelog = [
      '{',
      `  echo "## ${r.displayName} ${r.tag}"`,
      '  echo ""',
      '  echo "构建号：${GITEE_PIPELINE_BUILD_NUMBER}　分支：${GITEE_BRANCH}　提交：${GITEE_COMMIT}"',
      '  echo ""',
      '  echo "### 本次变更"',
      '  echo ""',
      '  git log -20 --no-merges --pretty=format:"- %s（%h）"',
      '  echo ""',
      '} > CHANGELOG.md',
    ]
    lines.push(
      '',
      '      # 收集本次提交记录作为 Release 描述（供 release@gitee 的 description 读取）',
      '      - step: build@nodejs',
      '        name: gen_changelog',
      "        displayName: '生成 CHANGELOG.md'",
      "        nodeVersion: '20'",
      '        commands:',
      '          - |',
      ...pad(changelog, 12),
      '          - cat CHANGELOG.md',
      '        notify: []',
      '        strategy:',
      "          retry: '0'",
    )

    const assertFiles = paths.filter((path) => /\.(zip|tar\.gz)$/.test(path))
    lines.push(
      '',
      '  # --------------------------------------------------------------------------',
      '  # 阶段二：发行版本（自动创建 Tag + Release + 上传附件）',
      '  # --------------------------------------------------------------------------',
      '  - name: release',
      "    displayName: '发行版本'",
      '    strategy: naturally',
      '    trigger: auto',
      '    steps:',
      '      - step: release@gitee',
      '        name: release_gitee',
      "        displayName: '创建 Gitee Release'",
      `        releaseName: ${scalar(`${r.displayName} ${r.tag}`)}`,
      '        description: CHANGELOG.md',
      `        tagName: ${r.tag}`,
      '        upstreamArtifact:',
      '          - RELEASE_PACKAGE',
    )
    if (assertFiles.length > 0) {
      lines.push('        assertFiles:')
      for (const file of assertFiles) lines.push(`          - ${file}`)
    }
    lines.push(
      '        prerelease: false',
      '        # 同一 Tag 重复触发时覆盖，避免重跑流水线报「已存在」',
      '        allowUpdate: true',
      '        notify: []',
      '        strategy:',
      "          retry: '0'",
    )
  }

  return tidy(lines)
}
