/**
 * 发布渠道 → shell 脚本片段（三平台共用）。
 * ---------------------------------------------------------------------------
 * 为什么统一成 shell 而不是「各平台各写一套 action/插件」：
 * - 发布动作本质是**调 API / 跑 CLI**，与 CI 宿主无关；
 * - 三个宿主里只有部分渠道有官方 action（GitHub Release 有，Gitee 有
 *   release@ 插件，GitLab 有 release-cli），其余渠道全得写脚本；
 * - 一份脚本三平台复用，新增渠道 = 加一个 block 函数，emitter 零改动。
 *
 * 🔴 目录约定（三个 emitter 都必须遵守，否则脚本对不上）：
 * - 每个构建 job 结束时把产物收进 `artifacts/<target-slug>/`；
 * - 发布阶段工作目录 = 仓库根，`artifacts/` 下每个目标一个子目录；
 * - 发布阶段把包统一打到 `dist-out/`，Release 附件 / 上传都取这个目录。
 *
 * 🔴 凭据一律走仓库 secret / 环境变量，生成的文件里只出现变量名，绝不出现值。
 */

import type { ResolvedPipeline } from './shared'
import type { PipelinePlatform, PublishTargetId } from './types'

/** 发布阶段统一输出目录 */
export const OUT_DIR = 'dist-out'
/** 构建产物下载目录（每个目标一个子目录，子目录名 = target.slug） */
export const ARTIFACT_DIR = 'artifacts'

/** 一个发布步骤块 */
export interface PublishBlock {
  id: PublishTargetId
  /** 步骤名（英文，保持一致便于对照日志） */
  title: string
  /** 渲染方式：shell 脚本，或由宿主原生能力（action / 插件 / release-cli）完成 */
  kind: 'shell' | 'github-release' | 'gitee-release' | 'gitlab-release'
  /** 说明行（注释，排在步骤前） */
  note: string
  /** shell 行（不含缩进与列表符号） */
  lines: string[]
  /** 需要的 Linux 工具（发布 job 的安装步骤据此生成） */
  tools: string[]
}

/** 打包扩展名（Release 必须有可下载文件，none 时回落 tar.gz） */
function packExt(r: ResolvedPipeline): string {
  return r.archiveExt || '.tar.gz'
}

/**
 * 打包步骤：每个构建目标打一个包到 `dist-out/`。
 * 多目标时包名带平台后缀，单目标时保持干净。
 * 空目录直接失败 —— 杜绝「发了个空包出去」。
 */
export function packBlock(r: ResolvedPipeline): PublishBlock {
  const ext = packExt(r)
  const lines: string[] = [`mkdir -p ${OUT_DIR}`]
  for (const target of r.targets) {
    const dir = `${ARTIFACT_DIR}/${target.slug}`
    const name = `${r.packageName(r.multiTarget ? target : null)}${ext}`
    const archive = `${OUT_DIR}/${name}`
    lines.push(
      '',
      `# ${target.os} / ${target.arch}`,
      `test -n "$(ls -A ${dir} 2>/dev/null)" || { echo "${dir} 为空，构建阶段没有产出任何文件"; exit 1; }`,
      ext === '.zip'
        ? `(cd ${dir} && zip -rq "../../${archive}" .)`
        : `tar -czf ${archive} -C ${dir} .`,
      `ls -lh ${archive}`,
    )
  }
  return {
    id: 'release',
    title: 'Pack artifacts',
    kind: 'shell',
    note: `把每个构建目标的产物打成独立压缩包（${ext}），包名带平台后缀`,
    lines,
    tools: ext === '.zip' ? ['zip'] : [],
  }
}

/** 跨平台发 Release 的脚本（当前 CI 不是那个平台时用） */
function releaseScript(host: PipelinePlatform, r: ResolvedPipeline): string[] {
  const pre = r.options.prerelease ? 'true' : 'false'
  if (host === 'github') {
    return [
      '# 需要 GH_TOKEN（repo 权限的 PAT）与 GITHUB_REPOSITORY（owner/repo）',
      'GH_REPO="${GITHUB_REPOSITORY:?请设置 GITHUB_REPOSITORY=owner/repo}"',
      'curl -fsSL -X POST "https://api.github.com/repos/${GH_REPO}/releases" \\',
      '  -H "Authorization: Bearer ${GH_TOKEN:?请设置 GH_TOKEN}" \\',
      '  -H "Accept: application/vnd.github+json" \\',
      `  -d "{\\"tag_name\\":\\"${r.tag}\\",\\"name\\":\\"${r.tag}\\",\\"prerelease\\":${pre}}" \\`,
      '  -o release-gh.json',
      'GH_RELEASE_ID=$(grep -o \'"id":[ ]*[0-9]*\' release-gh.json | head -1 | grep -o \'[0-9]*\')',
      `test -n "$GH_RELEASE_ID" || { cat release-gh.json; exit 1; }`,
      `for f in ${OUT_DIR}/*; do`,
      '  curl -fsSL -X POST "https://uploads.github.com/repos/${GH_REPO}/releases/${GH_RELEASE_ID}/assets?name=$(basename "$f")" \\',
      '    -H "Authorization: Bearer ${GH_TOKEN}" \\',
      '    -H "Content-Type: application/octet-stream" \\',
      '    --data-binary @"$f" -o /dev/null',
      'done',
    ]
  }
  if (host === 'gitee') {
    return [
      '# 需要 GITEE_TOKEN（私人令牌）与 GITEE_REPOSITORY（owner/repo）',
      'GITEE_REPO="${GITEE_REPOSITORY:?请设置 GITEE_REPOSITORY=owner/repo}"',
      'curl -fsSL -X POST "https://gitee.com/api/v5/repos/${GITEE_REPO}/releases" \\',
      '  -d "access_token=${GITEE_TOKEN:?请设置 GITEE_TOKEN}" \\',
      `  -d "tag_name=${r.tag}" -d "name=${r.tag}" \\`,
      '  -d "target_commitish=${CI_COMMIT_BRANCH:-${GITHUB_REF_NAME:-main}}" \\',
      `  -d "prerelease=${pre}" -o release-gitee.json`,
      'GITEE_RELEASE_ID=$(grep -o \'"id":[0-9]*\' release-gitee.json | head -1 | grep -o \'[0-9]*\')',
      `test -n "$GITEE_RELEASE_ID" || { cat release-gitee.json; exit 1; }`,
      `for f in ${OUT_DIR}/*; do`,
      '  curl -fsSL -X POST "https://gitee.com/api/v5/repos/${GITEE_REPO}/releases/${GITEE_RELEASE_ID}/attach_files" \\',
      '    -F "access_token=${GITEE_TOKEN}" -F "file=@$f" -o /dev/null',
      'done',
    ]
  }
  return [
    '# 需要 GITLAB_TOKEN（api 权限）与 GITLAB_PROJECT（group/project）',
    'GL_PATH=$(printf \'%s\' "${GITLAB_PROJECT:?请设置 GITLAB_PROJECT=group/project}" | sed \'s|/|%2F|g\')',
    'curl -fsSL -X POST "https://gitlab.com/api/v4/projects/${GL_PATH}/releases" \\',
    '  -H "PRIVATE-TOKEN: ${GITLAB_TOKEN:?请设置 GITLAB_TOKEN}" \\',
    `  --data-urlencode "tag_name=${r.tag}" --data-urlencode "name=${r.tag}" \\`,
    `  --data-urlencode "description=Release ${r.tag}" -o /dev/null`,
  ]
}

/** GitHub Release 专用 action 的参数行（仅当 CI 宿主就是 GitHub 时使用；不含 uses/with） */
export function githubReleaseWithAction(r: ResolvedPipeline): string[] {
  const files = r.targets.map((target) => `${OUT_DIR}/${r.packageName(r.multiTarget ? target : null)}${packExt(r)}`)
  return [
    `tag_name: ${r.tag}`,
    `name: ${r.tag}`,
    `prerelease: ${r.options.prerelease ? 'true' : 'false'}`,
    'generate_release_notes: true',
    'files: |',
    ...files.map((file) => `  ${file}`),
  ]
}

/** 容器镜像：构建一次，按仓库逐个打标推送 */
function dockerBlock(r: ResolvedPipeline): PublishBlock {
  const imageName = (r.options.imageName || '').trim() || 'app'
  const refs = r.registries.map((reg) => (reg ? `${reg}/${imageName}` : imageName))
  const primary = refs[0] || imageName
  const dockerfile = (r.options.dockerfile || 'Dockerfile').replace(/^\.\//, '')
  const context = r.workDir || '.'

  // 🔴 镜像只能装 Linux 目标；把矩阵里的 ubuntu 目标映射成 docker 平台名。
  const platforms = r.targets.filter((t) => t.os === 'ubuntu').map((t) => (t.arch === 'arm64' ? 'linux/arm64' : 'linux/amd64'))
  const multiArch = platforms.length > 1

  const lines: string[] = []
  // 登录必须放在构建之前：buildx --push 是「构建即推送」，没有单独的 push 步骤
  refs.forEach((_registry, index) => {
    const reg = r.registries[index] || 'docker.io'
    const isGhcr = reg === 'ghcr.io'
    if (index === 0) lines.push('# 登录所有目标仓库')
    lines.push(
      isGhcr
        ? 'echo "${GHCR_TOKEN:?请设置 GHCR_TOKEN（GitHub 上填 secrets.GITHUB_TOKEN）}" | docker login -u "${GHCR_ACTOR:-github-actions}" --password-stdin ghcr.io'
        : `echo "$REGISTRY_PASSWORD" | docker login -u "$REGISTRY_USERNAME" --password-stdin ${reg || 'docker.io'}`,
    )
  })

  if (multiArch) {
    // 单架构只需要 docker build；多架构必须 buildx（普通 docker build 一次只能出一个架构，
    // 打出来的 tag 也只是单架构镜像，推上去没有被 arm 机器拉起来的一天）
    lines.push(
      '',
      `# 多架构镜像（${platforms.join(' / ')}）：buildx + QEMU`,
      '# 🔴 编译型项目在 QEMU 下极慢（.NET 镜像内 build 可能超过 10 分钟）：',
      '#    更快的做法是在 build job 里交叉编译，Dockerfile 只 COPY 对应架构的产物',
      'docker run --privileged --rm tonistiigi/binfmt --install all',
      'docker buildx create --name ci-multi --use --bootstrap >/dev/null 2>&1 || docker buildx use ci-multi',
      `docker buildx build -f ${dockerfile} --platform ${platforms.join(',')} \\`,
      `  -t "${primary}:$VERSION" -t "${primary}:latest" --push ${context}`,
    )
    refs.forEach((ref, index) => {
      if (index === 0) return
      lines.push(
        '',
        `# 复制多架构清单到 ${r.registries[index] || 'docker.io'}`,
        `docker buildx imagetools create -t "${ref}:$VERSION" "${primary}:$VERSION"`,
        `docker buildx imagetools create -t "${ref}:latest" "${primary}:latest"`,
      )
    })
  } else {
    lines.push(
      `# 构建一次镜像，再按仓库逐个打标推送（共 ${refs.length} 个仓库）`,
      `docker build -f ${dockerfile} -t "${primary}:$VERSION" -t "${primary}:latest" ${context}`,
    )
    refs.forEach((ref, index) => {
      if (index === 0) return
      lines.push(`docker tag "${primary}:$VERSION" "${ref}:$VERSION"`, `docker tag "${primary}:latest" "${ref}:latest"`)
    })
    for (const ref of refs) lines.push(`docker push "${ref}:$VERSION"`, `docker push "${ref}:latest"`)
  }

  // 实测（真 GitHub Actions）：仓库默认 Workflow permissions 是 read，
  // 此时首次推送 ghcr 会在 manifest 提交阶段被拒（layers 全部 Pushed 之后才 denied）。
  // 一旦包已存在，job 里的 packages: write 就足够，改回 read 也能继续推。
  const ghcrFirstPushHint = refs.some((ref) => ref.startsWith('ghcr.io/'))
    ? '；首次推 ghcr 需先把仓库 Settings → Actions → General → Workflow permissions 设为 Read and write，否则首次创建包会 denied'
    : ''
  return {
    id: 'docker',
    title: 'Push image',
    kind: 'shell',
    note: (multiArch ? `多架构构建（${platforms.join(' / ')}）后推送` : '构建一次镜像，按仓库逐个打标推送') +
      '（凭据：REGISTRY_USERNAME / REGISTRY_PASSWORD）' + ghcrFirstPushHint,
    lines,
    tools: [],
  }
}

/** npm 包 */
function npmBlock(r: ResolvedPipeline): PublishBlock {
  const dir = r.workDir ? `${r.workDir}/` : ''
  return {
    id: 'npm',
    title: 'Publish npm',
    kind: 'shell',
    note: '需要 NPM_TOKEN（npm Automation token）；私有包请在 package.json 里加 publishConfig',
    lines: [
      'echo "//registry.npmjs.org/:_authToken=${NPM_TOKEN}" > ~/.npmrc',
      `npm publish ${dir ? `./${dir}` : ''}--access public`,
    ],
    tools: ['node'],
  }
}

/** NuGet 包 */
function nugetBlock(): PublishBlock {
  return {
    id: 'nuget',
    title: 'Publish NuGet',
    kind: 'shell',
    note: '需要 NUGET_API_KEY；.nupkg 由 dotnet pack 产出，构建阶段请把 pack 加进构建命令',
    lines: [
      'dotnet nuget push "**/*.nupkg" \\',
      '  --api-key "${NUGET_API_KEY:?请设置 NUGET_API_KEY}" \\',
      '  --source https://api.nuget.org/v3/index.json \\',
      '  --skip-duplicate',
    ],
    tools: ['dotnet'],
  }
}

/** PyPI 包 */
function pypiBlock(r: ResolvedPipeline): PublishBlock {
  const dir = r.workDir ? `${r.workDir}/` : ''
  return {
    id: 'pypi',
    title: 'Publish PyPI',
    kind: 'shell',
    note: '需要 PYPI_API_TOKEN；构建阶段请确保产出了 wheel / sdist',
    lines: [
      'python -m pip install --upgrade twine',
      `python -m twine upload --skip-existing --non-interactive --username __token__ \\`,
      '  --password "${PYPI_API_TOKEN:?请设置 PYPI_API_TOKEN}" \\',
      `${dir}dist/*`,
    ],
    tools: ['python'],
  }
}

/** 静态站点：GitHub / Gitee Pages 走 gh-pages 分支 */
function pagesBlock(r: ResolvedPipeline): PublishBlock {
  // 🔴 发布 job 里没有源码树：build 的产物已经被收进 artifacts/<slug>，
  //    当初按 pagesDir（如 dist）取文件必然 test -d 失败。pagesDir 只在 build 收集阶段生效。
  const dir = pagesSource(r)
  return {
    id: 'pages',
    title: 'Deploy pages',
    kind: 'shell',
    note: '把站点文件推到 gh-pages 分支；GitLab 请改用 pages job（生成器已在 GitLab 输出里单独处理）',
    lines: [
      `test -d ${dir} || { echo "${dir} 不存在，请检查「站点目录」"; exit 1; }`,
      // 🔴 必须在 cd 之前取：cd 进 .pages-work 后 git init 出来的新仓库没有 origin，
      //    此时再 `git remote get-url origin` 必然失败。
      //    checkout 已把带凭据的 origin 写在 .git/config（persist-credentials 默认 true），
      //    直接推 origin 就够，不必让用户额外配 PAGES_TOKEN / PAGES_REMOTE。
      'PAGES_DEFAULT_URL=$(git remote get-url origin)',
      // 🔴 actions/checkout 的凭据不是塞在 remote URL 里，而是 .git/config 的
      //    http.<host>/.extraheader（base64 basic auth）。新 git init 的仓库没有这条配置，
      //    只推裸 URL 会 401 —— 必须把它一起搬过去。
      "PAGES_AUTH_HEADER=$(git config --get-regexp '^http\\..*extraheader$' 2>/dev/null || true)",
      'rm -rf .pages-work && mkdir -p .pages-work',
      `cp -r ${dir}/. .pages-work/`,
      'touch .pages-work/.nojekyll',
      'cd .pages-work',
      'git init -q -b gh-pages',
      // 🔴 身份必须在**新仓库里**设置：git config 写的是当前仓库的 .git/config，
      //    在原仓库里设完再 cd 进 .pages-work（全新 git init）等于没设，commit 直接
      //    报 'Author identity unknown'。
      'git config user.name "ci-bot"',
      'git config user.email "ci-bot@users.noreply.github.com"',
      'PAGES_AUTH_KEY=$(printf "%s" "$PAGES_AUTH_HEADER" | head -1 | cut -d" " -f1)',
      'PAGES_AUTH_VAL=$(printf "%s" "$PAGES_AUTH_HEADER" | head -1 | cut -d" " -f2-)',
      'if [ -n "$PAGES_AUTH_KEY" ]; then git config "$PAGES_AUTH_KEY" "$PAGES_AUTH_VAL"; fi',
      'git add -A',
      'git commit -qm "deploy $VERSION"',
      '# 推到独立仓库（如专门放站点的 pages 仓库）时再配 PAGES_TOKEN + PAGES_REMOTE；留空则推回本仓库',
      'PAGES_PUSH_URL="$PAGES_DEFAULT_URL"',
      'if [ -n "${PAGES_TOKEN:-}" ] && [ -n "${PAGES_REMOTE:-}" ]; then',
      '  PAGES_PUSH_URL="https://${PAGES_TOKEN}@${PAGES_REMOTE}"',
      'fi',
      'git push -f "$PAGES_PUSH_URL" gh-pages',
    ],
    tools: [],
  }
}

/**
 * Pages 渠道的源目录。
 * 🔴 必须指向聚合后的产物目录：发布 stage 与 build 不在同一个 job，源码目录已不存在。
 */
export function pagesSource(r: ResolvedPipeline): string {
  return `${ARTIFACT_DIR}/${r.targets[0].slug}`
}

/** 对象存储：S3 兼容接口（AWS S3 / 阿里云 OSS / 腾讯云 COS / MinIO） */
function ossBlock(r: ResolvedPipeline): PublishBlock {
  const src = ARTIFACT_DIR
  const bucket = r.options.ossBucket || 'your-bucket'
  const prefix = r.options.ossPrefix || ''
  const endpoint = r.options.ossEndpoint
  const lines = [
    `aws s3 sync ${src} "s3://${bucket}/${prefix}" --delete \\`,
    ...(endpoint ? [`  --endpoint-url "${endpoint}" \\`] : []),
    '  --only-show-errors',
  ]
  return {
    id: 'oss',
    title: 'Upload to object storage',
    kind: 'shell',
    note: '需要 OSS_ACCESS_KEY_ID / OSS_SECRET_ACCESS_KEY；OSS / COS / MinIO 都走 S3 兼容接口，填 endpoint 即可',
    lines: [
      'export AWS_ACCESS_KEY_ID="${OSS_ACCESS_KEY_ID:?请设置 OSS_ACCESS_KEY_ID}"',
      'export AWS_SECRET_ACCESS_KEY="${OSS_SECRET_ACCESS_KEY:?请设置 OSS_SECRET_ACCESS_KEY}"',
      'export AWS_DEFAULT_REGION="${OSS_REGION:-us-east-1}"',
      ...lines,
    ],
    tools: ['awscli'],
  }
}

/** SSH 部署 */
function sshBlock(r: ResolvedPipeline): PublishBlock {
  const port = (r.options.deployPort || '22').trim()
  const target = (r.options.deployPath || '/var/www/app').trim()
  const remote = (r.options.deployCommand || 'echo deployed').trim().replace(/\n+/g, ' && ')
  return {
    id: 'ssh',
    title: 'Deploy over SSH',
    kind: 'shell',
    note: '需要 DEPLOY_HOST / DEPLOY_USER / DEPLOY_SSH_KEY；先传包再在远端解压执行',
    lines: [
      'mkdir -p ~/.ssh && chmod 700 ~/.ssh',
      'printf "%s\\n" "${DEPLOY_SSH_KEY:?请设置 DEPLOY_SSH_KEY}" > ~/.ssh/id_ed25519',
      'chmod 600 ~/.ssh/id_ed25519',
      'ssh-keyscan -p "${DEPLOY_PORT:-' + port + '}" "${DEPLOY_HOST:?请设置 DEPLOY_HOST}" >> ~/.ssh/known_hosts 2>/dev/null',
      `scp -P "\${DEPLOY_PORT:-${port}}" -r ${OUT_DIR}/* "\${DEPLOY_USER}@\${DEPLOY_HOST}:/tmp/"`,
      `ssh -p "\${DEPLOY_PORT:-${port}}" "\${DEPLOY_USER}@\${DEPLOY_HOST}" "cd ${target} && ${remote}"`,
    ],
    tools: [],
  }
}

/**
 * 按启用的渠道生成全部发布块（顺序与 PUBLISH_TARGETS 一致）。
 * @param r 规范化选项
 * @param platform 当前 CI 宿主（决定是否用原生 action / 打防坑注释）
 */
export function publishBlocks(r: ResolvedPipeline, platform: PipelinePlatform): PublishBlock[] {
  const blocks: PublishBlock[] = []
  for (const id of r.publishes) {
    switch (id) {
      case 'release':
        for (const host of r.releaseHosts) {
          if (host === platform) {
            // 宿主就是该平台时交给它的原生能力，比裸调 API 稳（token、tag、附件都自动处理）
            const kind = platform === 'github' ? 'github-release' : platform === 'gitlab' ? 'gitlab-release' : 'gitee-release'
            blocks.push({
              id: 'release',
              title: 'Create release',
              kind,
              note: `发布到当前平台（${host}）的 Release`,
              lines: [],
              tools: [],
            })
            continue
          }
          blocks.push({
            id: 'release',
            title: `Create ${host} release`,
            kind: 'shell',
            note: `跨平台发布到 ${host}：需要该平台 token 与仓库标识`,
            lines: releaseScript(host, r),
            tools: [],
          })
        }
        break
      case 'docker':
        blocks.push(dockerBlock(r))
        break
      case 'npm':
        blocks.push(npmBlock(r))
        break
      case 'nuget':
        blocks.push(nugetBlock())
        break
      case 'pypi':
        blocks.push(pypiBlock(r))
        break
      case 'pages':
        blocks.push(pagesBlock(r))
        break
      case 'oss':
        blocks.push(ossBlock(r))
        break
      case 'ssh':
        blocks.push(sshBlock(r))
        break
    }
  }
  return blocks
}

/** 发布阶段需要的包管理器指令（Debian / Alpine 两套） */
export function toolInstallLines(tools: string[], family: 'debian' | 'alpine'): string[] {
  const map: Record<string, { debian: string; alpine: string }> = {
    zip: { debian: 'zip', alpine: 'zip' },
    awscli: { debian: 'awscli', alpine: 'aws-cli' },
    python: { debian: 'python3 python3-pip', alpine: 'python3 py3-pip' },
    node: { debian: 'nodejs npm', alpine: 'nodejs npm' },
    dotnet: { debian: '', alpine: '' },
  }
  const names = tools
    .map((tool) => map[tool]?.[family] || '')
    .filter(Boolean)
    .join(' ')
  if (!names) return []
  // 裸镜像 + --no-install-recommends 时 ca-certificates 不会随 curl 装进来，curl 会报 error 77
  return family === 'debian'
    ? ['apt-get update -qq && apt-get install -y -qq --no-install-recommends ca-certificates ' + names]
    : ['apk add --no-cache ca-certificates ' + names]
}
