/**
 * Gitee Go 流水线 YAML 生成 —— 纯逻辑，零依赖、零 UI 文案。
 * ---------------------------------------------------------------------------
 * 以本仓库实战跑通的 `.workflow/master-pipeline.yml` 为黄金样本：
 * - 新版平铺 stages（`- name:` + `steps:`），旧版 `- stage:` 嵌套会报
 *   「stages[N] 的 steps 配置缺失或格式错误」；
 * - runner **单行失败不中止**，全部用 `set -e` + `&&` 串联防「假绿」；
 * - Linux 构建机编 Windows 目标必须 `-p:EnableWindowsTargeting=true`（NETSDK1100）；
 * - 镜像不带 npm，Node 自行下载（国内优先 npmmirror，回退华为云）；
 * - 2GiB 容器 OOM 防坑：NODE_OPTIONS 堆上限 + RAYON_NUM_THREADS=1
 *   （rolldown 的 Rust 渲染不受 NODE_OPTIONS 管）；
 * - caches 默认不开（NuGet 缓存上 GB 时回传缓存服务会挂死）。
 *
 * 🔴 YAML 是手写拼装的（同 ghActionsTemplates 的取舍）：输出是给人抄的，
 *    保留注释与空行比结构化序列化更实用。命令行标量一律按需单引号包裹
 *    （命令里会出现 `${GITEE_*}`、`&&`、`"` 等 YAML 特殊字符）。
 */

/** 把逗号分隔的分支串拆成数组（Gitee 默认主分支是 master，与 GitHub 的 main 不同） */
function splitBranches(input: string): string[] {
  const list = input
    .split(',')
    .map((item) => item.trim())
    .filter(Boolean)
  return list.length > 0 ? list : ['master']
}

/** Gitee 可选模板 */
export type GiteeTemplate = 'node' | 'dotnet'

/** Gitee Go 生成参数 */
export interface GiteePipelineOptions {
  /** 模板 */
  template: GiteeTemplate
  /** 流水线名（同时派生 zip / 产物目录名，转成 kebab-case） */
  name: string
  /** 触发分支（逗号分隔，全部写进 push.precise） */
  branches: string
  /**
   * 运行时版本：node 模板 = Node 版本（如 20.19.0）；dotnet 模板 = .NET SDK（如 8.0）
   */
  versions: string
  /** 前端工作目录（node 模板必填；dotnet 模板 + buildFrontend 时使用） */
  workingDirectory: string
  /** 前端构建命令 */
  buildScript: string

  // ---- .NET 模板专用 ----
  /** 解决方案路径 */
  solution: string
  /** 发布项目（csproj）路径 */
  project: string
  /** 目标 RID（win-x64 / linux-x64 / …） */
  rid: string
  /** 自包含发布 */
  selfContained: boolean
  /** EnableWindowsTargeting（Linux 构建机编 Windows 目标必开） */
  enableWindowsTargeting: boolean
  /** 构建前端并把 dist 拷进发布目录 */
  buildFrontend: boolean

  // ---- 防坑参数（2GiB 容器实测教训）----
  /** Node 用国内镜像下载（npmmirror，回退华为云） */
  useMirror: boolean
  /** Node 堆上限 MB（0 = 不设置；rolldown 项目建议 1280） */
  heapMb: number
  /** RAYON 单线程（rolldown/原生渲染防 OOM） */
  rayonSingle: boolean
  /** 启用 caches（易挂死，默认关） */
  useCache: boolean

  // ---- 发版 ----
  /** 版本前缀，最终版本 = 前缀.${GITEE_PIPELINE_BUILD_NUMBER} */
  versionPrefix: string
  /** 构建后自动创建 Tag + Release 并上传附件 */
  createRelease: boolean
}

/** 把任意名称折成 kebab-case（zip / 产物目录名用） */
function slug(input: string): string {
  return (
    input
      .trim()
      .toLowerCase()
      .replace(/[^a-z0-9]+/g, '-')
      .replace(/^-+|-+$/g, '') || 'app'
  )
}

/**
 * YAML 命令行标量：能安全作为 plain scalar 的原样输出（可读性贴近手写），
 * 否则整体单引号包裹 —— YAML 单引号里 `\` 与 `${}` 都是字面量，
 * 正合 shell 需要，只需把内部的 `'` 翻倍转义。
 */
function cmd(line: string): string {
  const needsQuote =
    line !== line.trim() || // 首尾空白
    /^[-?[\]{}#&*!|>'"%@`,\\]/.test(line) || // YAML 指示符开头
    /: | #/.test(line) || // 映射 / 注释歧义
    line.includes("'") // 单引号需翻倍，直接包起来省心
  if (!needsQuote) return `- ${line}`
  return `- '${line.replace(/'/g, "''")}'`
}

/** 缩进每一行（空行保持空） */
function pad(lines: string[], spaces: number): string[] {
  const prefix = ' '.repeat(spaces)
  return lines.map((line) => (line ? prefix + line : line))
}

/**
 * 生成「在 Linux 构建机上装 Node」的命令块。
 * 🔴 官方镜像不带 npm；国内 nodejs.org 拉不动 → 默认 npmmirror 并回退华为云。
 */
function nodeInstallLines(useMirror: boolean, nodeVersion: string): string[] {
  const v = nodeVersion.trim().replace(/^v/, '') || '20.19.0'
  const tarball = `node-v${v}-linux-x64.tar.gz`
  const lines = [`export NODE_VER=v${v}`]
  if (useMirror) {
    lines.push(
      `curl -fSsL --connect-timeout 10 --max-time 180 https://cdn.npmmirror.com/binaries/node/v${v}/${tarball} -o /tmp/node.tar.gz || curl -fSsL --connect-timeout 10 --max-time 180 https://mirrors.huaweicloud.com/nodejs/v${v}/${tarball} -o /tmp/node.tar.gz`,
    )
  } else {
    lines.push(`curl -fSsL --connect-timeout 10 --max-time 180 https://nodejs.org/dist/v${v}/${tarball} -o /tmp/node.tar.gz`)
  }
  lines.push('mkdir -p "$HOME/node20" && tar -xzf /tmp/node.tar.gz -C "$HOME/node20" --strip-components=1')
  lines.push('export PATH="$HOME/node20/bin:$PATH"')
  lines.push('node -v && npm -v')
  return lines
}

/** OOM 防坑参数（NODE_OPTIONS / RAYON_NUM_THREADS） */
function memoryGuardLines(heapMb: number, rayonSingle: boolean): string[] {
  const lines: string[] = []
  if (heapMb > 0) {
    lines.push(`export NODE_OPTIONS="--max-old-space-size=${heapMb}"`)
  }
  if (rayonSingle) {
    lines.push('export RAYON_NUM_THREADS=1')
  }
  return lines
}

/** 「装 zip」兜底（兼容 Debian 系与 RHEL 系镜像） */
const ZIP_INSTALL_LINE = 'command -v zip >/dev/null 2>&1 || (apt-get install -y zip 2>/dev/null || yum install -y zip 2>/dev/null || true)'

/** EnableWindowsTargeting 后缀（仅 dotnet 命令需要） */
function wt(on: boolean): string {
  return on ? ' -p:EnableWindowsTargeting=true' : ''
}

/** 生成完整 Gitee Go 流水线 YAML */
export function buildGiteePipeline(options: GiteePipelineOptions): string {
  const branches = splitBranches(options.branches)
  const name = slug(options.name)
  const version = `${(options.versionPrefix.trim() || '0.1').replace(/[^0-9.]/g, '') || '0.1'}.\${GITEE_PIPELINE_BUILD_NUMBER}`
  const wd = options.workingDirectory.trim() || '.'
  const buildScript = options.buildScript.trim() || 'npm run build'
  const rid = options.rid.trim() || 'win-x64'
  const outDir = options.template === 'dotnet' ? `publish/${name}-${rid}` : `${wd === '.' ? '.' : wd}/dist`
  const zipName = `${name}-v${version}-${options.template === 'dotnet' ? rid : 'web'}.zip`
  const isDotnet = options.template === 'dotnet'
  const dotnetVersion = options.versions.trim() || '8.0'
  const nodeVersion = options.versions.trim() || '20.19.0'
  const needNode = !isDotnet || options.buildFrontend

  const lines: string[] = []

  // 头部说明
  lines.push(
    '# ============================================================================',
    `# ${options.name.trim() || 'CI'} · Gitee Go 自动构建${options.createRelease ? '发行' : ''}`,
    '# ============================================================================',
    '# 放置位置：仓库根目录 .workflow/<branch>-pipeline.yml',
    '# 触发方式：push 到 ' + branches.join(' / '),
    '# 版本规则：v' + version + '（版本前缀 + 流水线构建号）',
    '# ============================================================================',
    '',
    "version: '1.0'",
    '',
    `name: ${name}`,
    `displayName: '${(options.name.trim() || 'CI').replace(/'/g, "''")}'`,
    '',
    'triggers:',
    '  trigger: auto',
    '  push:',
    '    branches:',
    '      precise:',
  )
  for (const branch of branches) {
    lines.push(`        - ${branch}`)
  }
  lines.push('')

  // 阶段一：构建
  lines.push(
    'stages:',
    '  # --------------------------------------------------------------------------',
    '  # 阶段一：构建与校验',
    '  # --------------------------------------------------------------------------',
    '  - name: build',
    "    displayName: '构建与校验'",
    '    strategy: naturally',
    '    trigger: auto',
    '    steps:',
    '      - step: build@dotnet',
    '        name: build_dotnet',
    `        displayName: '${(isDotnet ? '.NET 构建与产物打包' : '前端构建').replace(/'/g, "''")}'`,
    `        dotnetVersion: '${dotnetVersion}'`,
    '        commands:',
  )

  // 命令：set -e + 版本横幅
  const commands: string[] = ['set -e', `echo "===== 构建 v${version}（提交 \${GITEE_COMMIT}） ====="`]

  if (needNode) {
    commands.push(
      `# 0) 安装 Node（官方 Linux 镜像不带 npm${options.useMirror ? '；国内走 npmmirror，回退华为云' : ''}）`,
      ...nodeInstallLines(options.useMirror, nodeVersion),
    )
    const guard = memoryGuardLines(options.heapMb, options.rayonSingle)
    if (guard.length > 0) {
      commands.push('# OOM 防坑：2GiB 容器实测教训（rolldown 的 Rust 渲染不受 NODE_OPTIONS 管）', ...guard)
    }
  }

  if (isDotnet) {
    const sln = options.solution.trim() || 'app.sln'
    const proj = options.project.trim() || 'src/app/app.csproj'
    const sc = options.selfContained ? 'true' : 'false'
    commands.push(
      `# 1) 还原 + 编译整个解决方案${options.enableWindowsTargeting ? '（Linux 编 Windows 目标必须 EnableWindowsTargeting）' : ''}`,
      `dotnet restore ${sln}${wt(options.enableWindowsTargeting)}`,
      `dotnet build ${sln} -c Release --no-restore${wt(options.enableWindowsTargeting)} -p:WebBuildEnabled=false`,
    )
    if (options.buildFrontend) {
      commands.push(
        '# 2) 前端独立构建（不进 dotnet publish，避免 MSBuild+Node 同驻 OOM）；',
        '#    runner 单行失败不中止，必须 && 串联',
        `cd ${wd} && npm install --no-audit --no-fund && ${buildScript} && cd ..`,
      )
    }
    commands.push(
      `# 3) 发布 ${rid}${options.selfContained ? '（自包含）' : '（框架依赖）'}`,
      `dotnet publish ${proj} -c Release -r ${rid} --self-contained ${sc} -p:PublishSingleFile=false -p:WebBuildEnabled=false${wt(options.enableWindowsTargeting)} -p:Version=${version} -p:InformationalVersion=${version} -o ${outDir}`,
    )
    if (options.buildFrontend) {
      commands.push(`# 3b) 前端产物拷入发布目录`, `mkdir -p ${outDir}/web && cp -r ${wd}/dist/. ${outDir}/web/`)
    }
    commands.push(
      '# 4) 产物自检：目录为空就报错退出，杜绝发空包',
      `test -d ${outDir}`,
      `ls -lh ${outDir} | head -40`,
      '# 5) 打 zip：Release 附件体积更小、下载更快',
      ZIP_INSTALL_LINE,
      `zip -rq ${zipName} ${outDir}`,
      `test -f ${zipName}`,
    )
  } else {
    commands.push(
      '# 1) 安装依赖 + 构建（runner 单行失败不中止，必须 && 串联）',
      `cd ${wd} && npm install --no-audit --no-fund && ${buildScript} && cd ..`,
      '# 2) 产物自检',
      `test -d ${wd}/dist`,
      `ls -lh ${wd}/dist | head -20`,
      '# 3) 打 zip 供 Release 附件',
      ZIP_INSTALL_LINE,
      `zip -rq ${zipName} ${wd}/dist`,
      `test -f ${zipName}`,
    )
  }

  lines.push(...pad(commands.map(cmd), 10))

  // artifacts
  lines.push('        artifacts:', '          - name: RELEASE_PACKAGE', '            path:')
  lines.push(`              - ${outDir}`)
  lines.push(`              - ${zipName}`)

  // caches（默认不开：上 GB 缓存回传挂死）
  if (options.useCache) {
    lines.push('        caches:')
    lines.push(`          - ${isDotnet ? '~/.nuget/packages' : '~/.npm'}`)
  }

  lines.push('        notify: []', '        strategy:', "          # 内存贴边运行，偶发 OOM 自动重跑一次", "          retry: '1'")

  // CHANGELOG（Release 描述）
  if (options.createRelease) {
    const changelog = [
      '{',
      `  echo "## ${options.name.trim() || 'App'} v${version}"`,
      '  echo ""',
      '  echo "构建号：${GITEE_PIPELINE_BUILD_NUMBER}　分支：${GITEE_BRANCH}　提交：${GITEE_COMMIT}"',
      '  echo ""',
      '  echo "### 本次变更"',
      '  echo ""',
      '  git log -20 --no-merges --pretty=format:"- %s（%h）"',
      '  echo ""',
      `} > CHANGELOG.md`,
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
  }

  // 阶段二：发行版本
  if (options.createRelease) {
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
      `        releaseName: '${(options.name.trim() || 'App').replace(/'/g, "''")} v${version}'`,
      '        description: CHANGELOG.md',
      `        tagName: v${version}`,
      '        upstreamArtifact:',
      '          - RELEASE_PACKAGE',
      '        assertFiles:',
      `          - ${zipName}`,
      '        prerelease: false',
      '        # 同一 Tag 重复触发时覆盖，避免重跑流水线报「已存在」',
      '        allowUpdate: true',
      '        notify: []',
      '        strategy:',
      "          retry: '0'",
    )
  }

  return `${lines.join('\n').replace(/\n{3,}/g, '\n\n')}\n`
}
