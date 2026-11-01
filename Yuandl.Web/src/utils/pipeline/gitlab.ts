/**
 * GitLab CI emitter —— 渲染 `.gitlab-ci.yml`。
 * ---------------------------------------------------------------------------
 * 结构：
 * - `workflow.rules`（分支 / MR / 手动）+ `variables`（VERSION / TAG / APP_NAME）；
 * - `.build-base` 模板 + 每个构建目标一个 job（`build-linux-x64`、`build-win-x64`…），
 *   目标差异只体现在 `variables.TARGET` —— GitLab 没有 GitHub 那种原生矩阵，只能展开；
 * - `publish` job：`needs` 全部 build job 拿到所有产物，再按渠道逐个发布；
 * - `docker` job：单独用 dind 服务（镜像与 build 不同）；
 * - `release` job：release-cli 镜像，用 `release:` 关键字建 tag + Release；
 * - `pages` job：GitLab Pages 只认 `public/` 目录。
 *
 * 🔴 GitLab 的坑：
 * - `default.before_script` 会被**所有** job 继承，所以 `cd 子目录` 只能写在
 *   build 模板自己的 `before_script` 里，否则 docker / release job 也会 cd 进去；
 * - `.build-base` 以点开头是「模板」，不会被执行；`extends` 做深合并；
 * - script 一律包成**一个多行块**（`- |`）：拆成多个 `- 行` 时，`for ... done`
 *   这类跨行结构很容易被 Runner 的逐条执行打散；
 * - job 名避免用冒号，统一 `build-<slug>`。
 */

import { OS_META } from './matrix'
import { pagesSource, publishBlocks } from './publish'
import { configPath, hasArtifactSource, resolveOptions, taskCommand } from './shared'
import type { ResolvedPipeline } from './shared'
import type { PipelineOptions, StackId } from './types'
import { headerBlock, pad, scalar, tidy } from './yaml'

/** 技术栈 → 默认构建镜像（用户可自行替换） */
function stackImage(stack: string, version: string): string {
  const v = (version || '').trim()
  switch (stack) {
    case 'node':
      return `node:${v || '20'}`
    case 'dotnet':
      return `mcr.microsoft.com/dotnet/sdk:${v.replace(/\.x$/, '') || '8.0'}`
    case 'maven':
      return `maven:3.9-eclipse-temurin-${v || '17'}`
    case 'gradle':
      return `gradle:8-jdk${v || '17'}`
    case 'python':
      return `python:${v || '3.12'}`
    case 'go':
      return `golang:${v || '1.22'}`
    case 'rust':
      return 'rust:1'
    default:
      return 'ubuntu:24.04'
  }
}

/** 正则转义（分支名拼 workflow 规则用） */
function escapeRegExp(input: string): string {
  return input.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')
}

/** build 阶段的 shell 行 */
function buildScript(r: ResolvedPipeline): string[] {
  const script: string[] = ['set -e']
  for (const task of r.tasks) {
    if (task === 'package') continue
    const command = taskCommand(r, task)
    if (!command) {
      script.push(`echo "TODO: ${task} 命令未填写，按需补上"`)
      continue
    }
    for (const part of command.split('\n')) if (part.trim()) script.push(part.trim())
  }

  // .NET：$TARGET 恰好等于 RID，输出目录与其它栈统一到 artifacts/<slug>
  if (r.options.stack === 'dotnet' && (r.options.project || '').trim() && r.tasks.includes('package')) {
    script.push(
      `dotnet publish ${(r.options.project || '').trim()} -c Release -r "$TARGET" --self-contained ${r.options.selfContained ? 'true' : 'false'} \\`,
      '  -p:Version="$VERSION" -p:InformationalVersion="$VERSION" \\',
      '  -o "artifacts/$TARGET"',
      'test -d "artifacts/$TARGET" || { echo "publish 输出为空"; exit 1; }',
    )
  } else if (r.tasks.includes('package') && hasArtifactSource(r)) {
    script.push('mkdir -p "$PWD/artifacts/$TARGET"')
    for (const path of r.artifacts) {
      script.push(`if [ -d ${scalar(path)} ]; then cp -r ${scalar(path)}/. "artifacts/$TARGET"/; else cp -r ${scalar(path)} "artifacts/$TARGET"/; fi`)
    }
  } else if (r.tasks.includes('package')) {
    script.push('# TODO: 未填「产物路径」或 .NET 的「发布项目」，跳过产物收集')
  }
  return script
}

/** 打包行（每个构建目标一个包，落到 dist-out/） */
function packLines(r: ResolvedPipeline): string[] {
  const ext = r.archiveExt || '.tar.gz'
  const lines: string[] = ['mkdir -p dist-out']
  for (const target of r.targets) {
    const name = `${r.packageName(r.multiTarget ? target : null)}${ext}`
    lines.push(
      `test -n "$(ls -A artifacts/${target.slug} 2>/dev/null)" || { echo "artifacts/${target.slug} 为空"; exit 1; }`,
      ext === '.zip'
        ? `(cd artifacts/${target.slug} && zip -rq "../../dist-out/${name}" .)`
        : `tar -czf "dist-out/${name}" -C artifacts/${target.slug} .`,
    )
  }
  return lines
}

/** 一个多行 script 块（`- |` 后缩进 6） */
function scriptBlock(lines: string[]): string[] {
  return ['  script:', '    - |', ...pad(lines, 6)]
}

/**
 * 技术栈 → 项目内缓存目录 + 重定向环境变量。
 * 🔴 GitLab Runner 只缓存**项目目录内**的路径。`~/.npm` 在容器里是 /root/.npm，
 *    实际会被丢弃（日志：artifact path is not a subpath of project directory），
 *    所以既要换成项目内相对路径，也要用环境变量把工具真正的缓存位置指过去。
 */
const CACHE_CONF: Partial<Record<StackId, { path: string; env: Record<string, string> }>> = {
  node: { path: '.npm', env: { npm_config_cache: '$CI_PROJECT_DIR/.npm' } },
  dotnet: { path: '.nuget/packages', env: { NUGET_PACKAGES: '$CI_PROJECT_DIR/.nuget/packages' } },
  maven: { path: '.m2/repository', env: { 'MAVEN_OPTS': '-Dmaven.repo.local=$CI_PROJECT_DIR/.m2/repository' } },
  gradle: { path: '.gradle', env: { GRADLE_USER_HOME: '$CI_PROJECT_DIR/.gradle' } },
  python: { path: '.cache/pip', env: { PIP_CACHE_DIR: '$CI_PROJECT_DIR/.cache/pip' } },
  go: { path: 'go/pkg/mod', env: { GOMODCACHE: '$CI_PROJECT_DIR/go/pkg/mod' } },
  rust: { path: '.cargo', env: { CARGO_HOME: '$CI_PROJECT_DIR/.cargo' } },
}

/** 生成 GitLab CI 配置 */
export function buildGitlabPipeline(options: PipelineOptions): string {
  const r = resolveOptions(options)
  const lines: string[] = []
  const image = stackImage(options.stack, r.versions[0])
  // 🔴 GitLab 有原生 pages job（只认 public/ 目录），通用 pages 块里的 git push gh-pages
  //    在 GitLab 上既多余、又会因为 publish 镜像没装 git 而直接 127 失败
  const blocks = publishBlocks(r, 'gitlab').filter((block) => block.id !== 'pages')
  const dockerBlock = blocks.find((block) => block.id === 'docker')
  const needRelease = blocks.some((block) => block.kind === 'gitlab-release')
  // pages 已从通用块里剔除，这里直接看开关
  const needPages = options.publishPages
  const shellBlocks = blocks.filter((block) => block.kind === 'shell' && block.id !== 'docker')
  // 🔴 release 渠道即使没有 shell 块也必须走 publish job：GitLab 的 Release 只能挂
  //    「可下载 URL」，包必须先打包并传到 Package Registry，否则 Release 是空的
  const needPackUpload = r.publishes.includes('release') && hasArtifactSource(r)
  const needPublish = shellBlocks.length > 0 || needPackUpload
  const buildJobs = r.tasks.length > 0 ? r.targets.map((target) => `build-${target.slug}`) : []
  const needsLine = buildJobs.length > 0 ? `  needs: [${buildJobs.join(', ')}]` : ''

  lines.push(
    ...headerBlock(`${r.displayName} · GitLab CI`, [
      `放置位置：${configPath('gitlab', r.branches, r.id)}`,
      `触发方式：push 到 ${r.branches.join(' / ')}${options.onPullRequest ? '，以及 Merge Request' : ''}`,
      `版本规则：${r.tag}（版本前缀 + CI_PIPELINE_IID）`,
      `构建矩阵：${r.targets.map((target) => target.slug).join(' / ')}（共 ${r.targets.length} 个产物；GitLab 无原生矩阵，展开成独立 job）`,
      `发布渠道：${r.publishes.length > 0 ? r.publishes.join(', ') : '无'}`,
      '本文件由「流水线配置生成」工具生成，请按仓库实际情况调整命令与路径',
    ]),
  )

  // workflow 规则
  lines.push('workflow:', '  rules:')
  if (options.onPullRequest) lines.push('    - if: $CI_PIPELINE_SOURCE == "merge_request_event"')
  // 🔴 表达式要整体加引号，并且括号必须配对：之前多写了一个 `)`，
  //    gitlab-ci-local 展开 rules 时直接报 "Error attempting to evaluate the following rules"
  lines.push(`    - if: '$CI_COMMIT_BRANCH =~ /^(${r.branches.map(escapeRegExp).join('|')})$/'`)
  if (options.onManual) lines.push('    - if: $CI_PIPELINE_SOURCE == "web"')
  lines.push('')

  // 全局变量
  const cacheConf = options.cache ? CACHE_CONF[options.stack] : undefined
  const cacheVars = cacheConf ? Object.entries(cacheConf.env).map(([key, value]) => `  ${key}: ${value}`) : []
  lines.push('variables:', `  VERSION: ${r.version}`, `  TAG: ${r.tag}`, `  APP_NAME: ${r.id}`, ...cacheVars)
  if (needPackUpload) {
    lines.push('  # Generic Package Registry 前缀：Release 资产的下载地址由它拼出来')
    lines.push('  PACKAGE_REGISTRY_URL: ${CI_API_V4_URL}/projects/${CI_PROJECT_ID}/packages/generic/${APP_NAME}/${VERSION}')
  }
  if (r.versions.length > 1) lines.push(`  # 镜像按单版本构建，多运行时版本请拆成多个 job（这里用 ${r.versions[0]}）`)
  lines.push('')

  // stages（只列实际用到的，去重保序）
  const stageList = ['build', ...(needPublish ? ['publish'] : []), ...(dockerBlock ? ['docker'] : []), ...(needRelease ? ['release'] : []), ...(needPages ? ['deploy'] : [])]
  lines.push('stages:')
  for (const stage of [...new Set(stageList)]) lines.push(`  - ${stage}`)
  lines.push('')

  // build 模板
  lines.push(
    '# ---------------------------------------------------------------------------',
    '# 构建阶段：每个构建目标一个 job，差异只在 variables.TARGET',
    '# ---------------------------------------------------------------------------',
    '.build-base:',
    '  stage: build',
    `  image: ${image}`,
  )
  if (r.workDir) lines.push('  before_script:', `    - cd ${r.workDir}`)
  if (cacheConf && r.preset.lockFile) {
    lines.push(
      '  cache:',
      '    key:',
      '      files:',
      // 🔴 锁文件可能是 `**/packages.lock.json` 这类 glob，YAML 里以 * 开头 = alias，必须加引号
      `        - ${scalar(r.preset.lockFile)}`,
      '    paths:',
      `      - ${cacheConf.path}`,
    )
  }
  lines.push(...scriptBlock(buildScript(r)))
  if (hasArtifactSource(r)) lines.push('  artifacts:', '    paths:', '      - artifacts/$TARGET', '    expire_in: 1 week')
  lines.push('')

  // 每个构建目标一个 job（TARGET 同时是 .NET 的 RID）
  for (const target of r.targets) {
    lines.push(
      `build-${target.slug}:`,
      '  extends: .build-base',
      '  variables:',
      `    TARGET: ${target.slug}`,
      `  # runner 需为 ${OS_META[target.os].label}；自建 runner 请按 tag 补 tags: [${OS_META[target.os].tag}]`,
      '',
    )
  }

  // publish job（脚本类渠道）
  if (needPublish) {
    const tools = new Set<string>()
    for (const block of shellBlocks) for (const tool of block.tools) tools.add(tool)
    const needPack = r.publishes.includes('release') && hasArtifactSource(r)
    // 🔴 ca-certificates 必须显式装：ubuntu:24.04 + --no-install-recommends 时它只是
    //    curl 的 Recommends，不会随之安装，curl 会直接报 error 77（找不到 CA bundle）
    const pkgs = new Set<string>(['curl', 'ca-certificates'])
    for (const tool of tools) {
      if (tool === 'zip' || needPack) pkgs.add('zip')
      if (tool === 'awscli') {
        pkgs.add('python3-pip')
        pkgs.add('awscli-pip')
      }
      if (tool === 'python') {
        pkgs.add('python3')
        pkgs.add('python3-pip')
      }
      if (tool === 'node') {
        pkgs.add('nodejs')
        pkgs.add('npm')
      }
    }
    // 🔴 打包用 zip：shell 块为空时上面的循环一次都不跑，必须单独补
    if (needPack) pkgs.add('zip')
    const needAws = pkgs.has('awscli-pip')
    pkgs.delete('awscli-pip')
    const script: string[] = ['set -e', `apt-get update -qq && apt-get install -y -qq --no-install-recommends ${[...pkgs].join(' ')}`]
    if (needAws) script.push('pip3 install --break-system-packages -q awscli')
    if (needPack) script.push('', ...packLines(r))
    if (needPackUpload) {
      script.push(
        '',
        '# 上传到 Generic Package Registry：Release 的资产链接必须是可下载 URL',
        'for f in dist-out/*; do',
        '  [ -e "$f" ] || continue',
        '  curl --fail --header "JOB-TOKEN: $CI_JOB_TOKEN" --upload-file "$f" "${PACKAGE_REGISTRY_URL}/$(basename "$f")"',
        'done',
      )
    }
    for (const block of shellBlocks) script.push('', `# ${block.note}`, ...block.lines)

    lines.push(
      '# ---------------------------------------------------------------------------',
      '# 发布阶段：汇总全部构建产物，按渠道逐个发布',
      '# ---------------------------------------------------------------------------',
      'publish:',
      '  stage: publish',
      '  image: ubuntu:24.04',
      ...(needsLine ? [needsLine] : []),
      ...scriptBlock(script),
      '',
    )
  }

  // docker job
  if (dockerBlock) {
    lines.push(
      'docker:',
      '  stage: docker',
      ...(needsLine ? [needsLine] : []),
      '  image: docker:27',
      '  services:',
      '    - docker:27-dind',
      '  variables:',
      '    # dind 需要 TLS 目录，否则 docker login 会报证书错误',
      '    DOCKER_TLS_CERTDIR: "/certs"',
      ...scriptBlock(['set -e', ...dockerBlock.lines]),
      '',
    )
  }

  // release job（GitLab 自身，用 release-cli）
  if (needRelease) {
    const releaseNeeds = needPublish ? '  needs: [publish]' : needsLine
    lines.push(
      'release:',
      '  stage: release',
      ...(releaseNeeds ? [releaseNeeds] : []),
      '  image: registry.gitlab.com/gitlab-org/release-cli:latest',
      '  script:',
      '    - echo "creating release $TAG"',
      '  release:',
      '    tag_name: $TAG',
      '    name: $TAG',
      '    description: "Release $TAG"',
    )
    if (needPackUpload) {
      // 每个构建目标一个附件，指向 Package Registry 里的实际文件
      // 用单引号常量拼，避免模板字符串把 ${PACKAGE_REGISTRY_URL} 当成插值
      const registryRef = '${PACKAGE_REGISTRY_URL}'
      lines.push('    assets:', '      links:')
      for (const target of r.targets) {
        const file = `${r.packageName(r.multiTarget ? target : null)}${r.archiveExt || '.tar.gz'}`
        lines.push(`        - name: ${file}`, `          url: ${registryRef}/${file}`, '          link_type: package')
      }
    }
    lines.push('')
  }

  // pages job（GitLab Pages 只认 public/）
  if (needPages) {
    // 同 GitHub：deploy stage 只有 needs 下来的 artifacts/<slug>，没有 dist
    const dir = pagesSource(r)
    lines.push(
      'pages:',
      '  stage: deploy',
      '  image: ubuntu:24.04',
      ...(needsLine ? [needsLine] : []),
      ...scriptBlock([`mkdir -p public && cp -r ${dir}/. public/`]),
      '  artifacts:',
      '    paths:',
      '      - public',
      '',
    )
  }

  return tidy(lines)
}
