/**
 * Gitee Go emitter —— 渲染 `.workflow/<branch>-pipeline.yml`。
 * ---------------------------------------------------------------------------
 * 以本仓库实战跑通的流水线为黄金样本，把踩过的坑固化成生成规则：
 * - 新版**平铺 stages**（`- name:` + `steps:`），旧版 `- stage:` 嵌套会报
 *   「stages[N] 的 steps 配置缺失或格式错误」；
 * - runner 逐条执行 commands，`set -e` 单独一条**不生效** → 整个构建脚本必须包成
 *   一个 `- |` 多行块，`set -e` 才管得住后续行（防「编译失败仍发版」的假绿）；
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
 * 🔴 多平台：Gitee Go 的构建机固定 Linux，Windows / macOS 目标需要自建构建节点
 *    （在流水线设置里指定），生成的文件会逐个目标开 stage 并标注。
 */

import { OS_META } from './matrix'
import { publishBlocks } from './publish'
import { configPath, hasArtifactSource, resolveOptions, taskCommand } from './shared'
import type { ResolvedPipeline } from './shared'
import type { PipelineOptions } from './types'
import { headerBlock, pad, scalar, tidy } from './yaml'

/** 安装 Node 的命令块（Gitee 官方镜像不带 node/npm；国内源优先） */
function nodeInstallLines(useMirror: boolean, version: string): string[] {
  // 🔴 用户填的是主版本（如 20），但镜像**只按完整补丁号存目录**：
  //    https://cdn.npmmirror.com/binaries/node/v20/node-v20-linux-x64.tar.gz → 404（实测）
  //    https://mirrors.huaweicloud.com/nodejs/v20/node-v20-linux-x64.tar.gz → 404（实测）
  //    所以必须先从镜像的 index.json 解析出 v20.x 的最新补丁号再拼下载地址。
  const major = (version || '20').trim().replace(/^v/, '').split('.')[0] || '20'
  const lines = [
    '# 安装 Node（Gitee Go 构建镜像不带 node/npm）',
    '# 版本号必须解析到完整补丁号：镜像只按 vX.Y.Z 存目录，填 v20 这种简写是 404',
    `NODE_MAJOR=${major}`,
    'NODE_VER=$(curl -fsSL --max-time 30 https://cdn.npmmirror.com/binaries/node/index.json 2>/dev/null | grep -oE "v$NODE_MAJOR\\.[0-9]+\\.[0-9]+" | head -1 | tr -d v || true)',
    'if [ -z "$NODE_VER" ]; then',
    '  echo "无法从镜像索引解析 Node $NODE_MAJOR.x 版本号，请检查构建机网络"',
    '  exit 1',
    'fi',
    'NODE_TARBALL="node-v$NODE_VER-linux-x64.tar.gz"',
  ]
  if (useMirror) {
    lines.push(
      'curl -fSsL --max-time 300 "https://cdn.npmmirror.com/binaries/node/v$NODE_VER/$NODE_TARBALL" -o /tmp/node.tar.gz \\',
      '  || curl -fSsL --max-time 300 "https://mirrors.huaweicloud.com/nodejs/latest-v$NODE_MAJOR.x/$NODE_TARBALL" -o /tmp/node.tar.gz \\',
      '  || curl -fSsL --max-time 300 "https://nodejs.org/dist/v$NODE_VER/$NODE_TARBALL" -o /tmp/node.tar.gz',
    )
  } else {
    lines.push('curl -fSsL --max-time 300 "https://nodejs.org/dist/v$NODE_VER/$NODE_TARBALL" -o /tmp/node.tar.gz')
  }
  lines.push(
    'mkdir -p "$HOME/node" && tar -xzf /tmp/node.tar.gz -C "$HOME/node" --strip-components=1',
    'export PATH="$HOME/node/bin:$PATH"',
    'node -v && npm -v',
  )
  if (useMirror) {
    // 构建机在国内，默认 registry.npmjs.org 拉依赖经常几十秒一个包甚至超时
    lines.push('export NPM_CONFIG_REGISTRY=https://registry.npmmirror.com')
  }
  return lines
}

/** 判断命令里是否用到 Node 工具链（决定要不要装 Node） */
function needsNode(commands: string[]): boolean {
  return commands.some((command) => /\b(npm|pnpm|yarn|npx|node)\b/.test(command))
}

/** 给以 `dotnet ` 开头的命令补 EnableWindowsTargeting（Linux 编 Windows 目标不加会 NETSDK1100） */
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

/** 🔴 Gitee Go 的 plugin-24 构建镜像不带 .NET（官方 issue IK0ANV：镜像升级后 dotnet 环境消失），dotnetVersion 参数只是声明；检测到缺失就用官方脚本装到用户目录 */
function dotnetInstallLines(version: string): string[] {
  const channel = (version || '8.0').replace(/\.x$/, '')
  return [
    '# 🔴 Gitee Go 构建镜像（plugin-24）实际不带 dotnet，检测到缺失时自行安装 SDK',
    'if ! command -v dotnet >/dev/null 2>&1; then',
    '  echo "未检测到 dotnet，安装 .NET SDK 到 $HOME/.dotnet"',
    '  curl -sSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh 2>/dev/null || wget -qO /tmp/dotnet-install.sh https://dot.net/v1/dotnet-install.sh',
    `  bash /tmp/dotnet-install.sh --channel ${channel} --install-dir "$HOME/.dotnet"`,
    '  export PATH="$HOME/.dotnet:$PATH"',
    '  export DOTNET_ROOT="$HOME/.dotnet"',
    'fi',
  ]
}

/** 单个构建目标的完整 shell 脚本（一个 `- |` 块，set -e 才有效） */
function targetScript(r: ResolvedPipeline, slug: string): string[] {
  // 🔴 Gitee Go 没有全局 env，VERSION 必须在脚本里自己 export，否则 $VERSION 全是空
  const commands: string[] = [`export TARGET=${slug}`, 'set -e', `export VERSION=${r.version}`]
  const steps: string[] = []

  for (const task of r.tasks) {
    if (task === 'package') continue
    const command = taskCommand(r, task)
    if (!command) {
      steps.push(`echo "TODO: ${task} 命令未填写，按需补上"`)
      continue
    }
    steps.push(withDotnetFlags(command.replace(/\n+/g, ' && '), r.options))
  }

  // .NET：镜像不带 dotnet 时先自装（见 dotnetInstallLines），$TARGET 即 RID，输出目录与其它栈统一
  if (r.options.stack === 'dotnet') {
    commands.push('', ...dotnetInstallLines(r.versions[0]))
  }
  if (r.options.stack === 'dotnet' && (r.options.project || '').trim() && r.tasks.includes('package')) {
    steps.push(
      `dotnet publish ${(r.options.project || '').trim()} -c Release -r "$TARGET" --self-contained ${r.options.selfContained ? 'true' : 'false'} \\`,
      '  -p:Version="$VERSION" -p:InformationalVersion="$VERSION" \\',
      '  -o "artifacts/$TARGET"',
      'test -d "artifacts/$TARGET" || { echo "publish 输出为空"; exit 1; }',
    )
  } else if (r.tasks.includes('package') && hasArtifactSource(r)) {
    steps.push('mkdir -p "$PWD/artifacts/$TARGET"')
    for (const path of r.artifacts) {
      steps.push(`if [ -d ${scalar(path)} ]; then cp -r ${scalar(path)}/. "artifacts/$TARGET"/; else cp -r ${scalar(path)} "artifacts/$TARGET"/; fi`)
    }
  } else if (r.tasks.includes('package')) {
    steps.push('# TODO: 未填「产物路径」或 .NET 的「发布项目」，跳过产物收集')
  }

  // Node：命令用到 npm 等工具时才装（Gitee 镜像不带 Node）
  if (needsNode(steps)) {
    commands.push('', ...nodeInstallLines(r.options.useMirror, r.versions[0]))
    const guard: string[] = []
    if (r.options.heapMb > 0) guard.push(`export NODE_OPTIONS="--max-old-space-size=${r.options.heapMb}"`)
    if (r.options.rayonSingle) guard.push('export RAYON_NUM_THREADS=1')
    if (guard.length > 0) commands.push('# OOM 防坑（2GiB 容器实测）：rolldown 的 Rust 渲染不受 NODE_OPTIONS 管', ...guard)
  }

  if (steps.length > 0) {
    commands.push('', r.workDir ? `cd ${r.workDir}` : '# 在仓库根目录执行', ...steps)
  }
  // 勾了 release 渠道：发布包在本阶段直接产出（见 packLines 的坑位说明）
  if (r.publishes.includes('release') && hasArtifactSource(r) && r.tasks.includes('package')) {
    commands.push('', ...packLines(r, slug))
  }
  commands.push('', 'echo "===== $TARGET 构建完成：v$VERSION ====="')
  return commands
}

/** artifacts 名称（Gitee 用大写蛇形，下游 stage 靠它引用） */
function artifactName(slug: string): string {
  return `ARTIFACT_${slug.toUpperCase().replace(/[^A-Z0-9]+/g, '_')}`
}

/** 发布包产物名称（构建 stage 直接产出 dist-out，release stage 靠它引用） */
function packArtifactName(slug: string): string {
  return `RELEASE_${slug.toUpperCase().replace(/[^A-Z0-9]+/g, '_')}`
}

/** 发布包打包命令块（在构建 stage 内执行，$TARGET / $VERSION 已 export） */
function packLines(r: ResolvedPipeline, slug: string): string[] {
  const ext = r.archiveExt || '.tar.gz'
  const name = `${r.packageName(r.multiTarget ? (r.targets.find((target) => target.slug === slug) ?? null) : null)}${ext}`
  const lines = [
    '# 🔴 发布包必须由构建阶段直接产出：Gitee Go 的 build@nodejs 插件（plugin-24 镜像缺 npm）',
    '# 下载上游产物会静默失败（产物根本不落盘），不能靠中间 stage 汇总 —— 谁产出谁打包',
    'mkdir -p dist-out',
  ]
  if (ext === '.zip') {
    lines.push(
      'command -v zip >/dev/null 2>&1 || (apt-get update -qq && apt-get install -y -qq zip) || true',
      `if command -v zip >/dev/null 2>&1; then`,
      `  (cd "artifacts/${slug}" && zip -rq "../../dist-out/${name}" .)`,
      'else',
      `  python3 -c "import os,zipfile; z=zipfile.ZipFile('dist-out/${name}','w',zipfile.ZIP_DEFLATED); [z.write(os.path.join(r,f), os.path.relpath(os.path.join(r,f),'artifacts/${slug}')) for r,_,fs in os.walk('artifacts/${slug}') for f in fs]; z.close()"`,
      'fi',
    )
  } else {
    lines.push(`tar -czf "dist-out/${name}" -C artifacts/${slug} .`)
  }
  lines.push(`test -s "dist-out/${name}" || { echo "发布包打包失败"; exit 1; }`)
  return lines
}

/** 生成 Gitee Go 流水线 */
export function buildGiteePipeline(options: PipelineOptions): string {
  const r = resolveOptions(options)
  const meta = buildStepMeta(options.stack, r.versions[0])
  const blocks = publishBlocks(r, 'gitee')
  const shellBlocks = blocks.filter((block) => block.kind === 'shell' && block.id !== 'docker' && block.id !== 'pages')
  const needDocker = blocks.some((block) => block.id === 'docker')
  const needRelease = blocks.some((block) => block.kind === 'gitee-release')
  // 🔴 release@gitee 要上传附件，而附件包（RELEASE_<目标>）由**构建 stage** 直接产出。
  //    原设计是发布 stage（build@nodejs）下载上游产物后汇总打包，但实测 plugin-24 镜像缺 npm，
  //    node 插件下载上游产物静默失败（产物不落盘），发布 stage 拿到的是空目录 —— 因此改为
  //    谁产出谁打包：构建 stage 里直接 zip/tar 到 dist-out 并声明为 RELEASE_<目标> 产物。
  const needPack = r.publishes.includes('release') && hasArtifactSource(r) && r.tasks.includes('package')
  const needPublish = shellBlocks.length > 0 || needDocker
  // 没有产物来源时不声明 artifact：声明了却为空，下游 stage 会拿不到东西
  const artifacts = r.tasks.includes('package') && hasArtifactSource(r) ? r.targets.map((target) => artifactName(target.slug)) : []
  const lines: string[] = []

  lines.push(
    ...headerBlock(`${r.displayName} · Gitee Go`, [
      `放置位置：${configPath('gitee', r.branches, r.id)}`,
      `触发方式：push 到 ${r.branches.join(' / ')}${options.onPullRequest ? '，以及 Pull Request' : ''}`,
      `版本规则：${r.tag}（版本前缀 + 流水线构建号）`,
      `构建矩阵：${r.targets.map((target) => target.slug).join(' / ')}（共 ${r.targets.length} 个产物，每个目标一个 stage）`,
      `发布渠道：${r.publishes.length > 0 ? r.publishes.join(', ') : '无'}`,
      // 🔴 Gitee Go 没有 pages 插件，Pages 只能在仓库设置里手工部署并点「更新」，
      //    这里必须显式说清楚，否则用户以为勾了就会自动上线。
      ...(r.publishes.includes('pages')
        ? ['⚠️ Pages 渠道未生成：Gitee Go 无 pages 插件，需在仓库「服务 → Gitee Pages」里手工部署并点击更新']
        : []),
      // 🔴 Gitee Go 没有 GitHub 那样的 secrets，凭据要加到仓库「设置 → 通用变量」，
      //    否则脚本里的 ${VAR:?请设置 …} 会在构建时直接 exit 1。
      ...(r.publishes.some((id) => id !== 'release' && id !== 'pages')
        ? ['凭据配置：仓库「设置 → 通用变量」里添加（流水线内可直接读同名环境变量），如 NUGET_API_KEY / NPM_TOKEN / OSS_ACCESS_KEY_ID / DEPLOY_SSH_KEY']
        : []),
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

  lines.push('stages:')

  // 每个构建目标一个 stage
  r.targets.forEach((target, index) => {
    const os = OS_META[target.os]
    if (index > 0) lines.push('')
    lines.push(
      '  # --------------------------------------------------------------------------',
      `  # 构建阶段 ${index + 1}/${r.targets.length}：${os.label} · ${target.arch}`,
      '  # --------------------------------------------------------------------------',
      `  - name: build-${target.slug}`,
      `    displayName: '构建 ${os.label} ${target.arch}'`,
      '    strategy: naturally',
      '    trigger: auto',
      '    steps:',
      `      - step: ${meta.step}`,
      `        name: build_${target.slug.replace(/-/g, '_')}`,
      `        displayName: '构建 ${os.label} ${target.arch}'`,
      ...meta.params.map((param) => `        ${param}`),
    )
    if (meta.note) lines.push(`        # ${meta.note}`)
    if (target.os !== 'ubuntu') {
      lines.push(`        # 🔴 Gitee Go 默认构建机是 Linux，构建 ${os.label} 目标需要在流水线设置里指定${os.label}构建节点`)
    }
    lines.push('        commands:', '          - |', ...pad(targetScript(r, target.slug), 12))
    if (artifacts.length > 0 || needPack) {
      lines.push('        artifacts:')
      if (artifacts.length > 0) {
        lines.push(`          - name: ${artifactName(target.slug)}`, '            path:', `              - artifacts/${target.slug}`)
      }
      if (needPack) {
        lines.push(`          - name: ${packArtifactName(target.slug)}`, '            path:', '              - dist-out')
      }
    }
    if (options.cache && r.preset.cachePath) lines.push('        caches:', `          - ${r.preset.cachePath}`)
    lines.push('        notify: []', '        strategy:', "          retry: '1'")
  })

  // 发布 stage（仅承载 shell / docker 渠道；release 的打包已并入构建 stage，见 needPack 注释）
  if (needPublish) {
    const script: string[] = ['set -e', `export VERSION=${r.version}`, 'echo "===== 发布 v$VERSION ====="']
    for (const block of shellBlocks) script.push('', `# ${block.note}`, ...block.lines)
    if (needDocker) script.push('', '# Docker 发布：Gitee Go 构建机不保证自带 docker，请换带 docker 的自定义镜像')

    lines.push(
      '',
      '  # --------------------------------------------------------------------------',
      '  # 发布阶段：按渠道逐个发布（shell / docker）',
      '  # --------------------------------------------------------------------------',
      '  - name: publish',
      "    displayName: '发布'",
      '    strategy: naturally',
      '    trigger: auto',
      '    steps:',
      '      - step: build@nodejs',
      '        name: publish_all',
      "        displayName: '发布'",
      "        nodeVersion: '20'",
      '        commands:',
      '          - |',
      ...pad(script, 12),
    )
    if (artifacts.length > 0) {
      lines.push('        upstreamArtifact:')
      for (const name of artifacts) lines.push(`          - ${name}`)
    }
    lines.push('        notify: []', '        strategy:', "          retry: '0'")
  }

  // release stage（Gitee 自身 Release）
  if (needRelease) {
    const packNames = needPack ? r.targets.map((target) => `${r.packageName(r.multiTarget ? target : null)}${r.archiveExt || '.tar.gz'}`) : []
    lines.push(
      '',
      '  # --------------------------------------------------------------------------',
      '  # 发行版本（自动创建 Tag + Release + 上传附件）',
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
      // 🔴 描述参数名是 description（不是 body，官方示例为准）：缺失或写错参数名会直接报「release body is empty」
      `        description: ${scalar(`${r.displayName} ${r.tag}（流水线构建号 \${GITEE_PIPELINE_BUILD_NUMBER}）`)}`,
      `        tagName: ${r.tag}`,
    )
    if (packNames.length > 0) {
      lines.push('        upstreamArtifact:')
      for (const target of r.targets) lines.push(`          - ${packArtifactName(target.slug)}`)
      // 🔴 assertFiles 相对工作区根目录：upstreamArtifact 解压后保留产物 path 结构（dist-out/…），
      //    只写文件名会报「file not exists: /root/workspace/.../<file>」（实测 #7）
      lines.push('        assertFiles:', ...packNames.map((file) => `          - dist-out/${file}`))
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
