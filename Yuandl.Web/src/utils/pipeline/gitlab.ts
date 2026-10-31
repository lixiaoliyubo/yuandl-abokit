/**
 * GitLab CI emitter —— 渲染 `.gitlab-ci.yml`。
 * ---------------------------------------------------------------------------
 * 结构：`workflow.rules`（分支 / MR / 手动）+ `variables`（VERSION 等）+
 * 按任务拆出的 job：
 * - `build`：install/lint/build/test/package 全在一个 job 内按序执行，产物走
 *   `artifacts.paths` 传给下游；
 * - `docker`：独立 job（要 docker:dind 服务，镜像与 build 不同）；
 * - `deploy`：独立 job（alpine + ssh 客户端）；
 * - `release`：独立 job（release-cli 镜像，`release:` 关键字建 tag + Release）。
 *
 * 🔴 GitLab 的坑：
 * - `default.before_script` 会被**所有** job 继承，所以 `cd 子目录` 只能写在
 *   build job 自己的 `before_script` 里，否则 docker/release job 也会 cd 进去；
 * - `variables` 里可以安全引用预定义变量（`${CI_PIPELINE_IID}` 会被展开）；
 * - 没有构建矩阵，多运行时版本会退化为第一个（YAML 里会留注释提示）。
 */

import type { PipelineOptions } from './types'
import { configPath, resolveOptions, taskCommand } from './shared'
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
      return ''
  }
}

/** 正则转义（分支名拼 workflow 规则用） */
function escapeRegExp(input: string): string {
  return input.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')
}

/** 生成 GitLab CI 配置 */
export function buildGitlabPipeline(options: PipelineOptions): string {
  const r = resolveOptions(options)
  const lines: string[] = []
  const image = stackImage(options.stack, r.versions[0])
  const hasDocker = r.tasks.includes('docker')
  const hasDeploy = r.tasks.includes('deploy')
  const hasRelease = r.tasks.includes('release') && options.createRelease
  const withBuildJob = r.tasks.some((task) => ['install', 'lint', 'build', 'test', 'package'].includes(task))
  const archive =
    options.packageFormat === 'none' ? '' : `${r.id}-v$VERSION.${options.packageFormat === 'zip' ? 'zip' : 'tar.gz'}`

  lines.push(
    ...headerBlock(`${r.displayName} · GitLab CI`, [
      `放置位置：${configPath('gitlab', r.branches, r.id)}`,
      `触发方式：push 到 ${r.branches.join(' / ')}${options.onPullRequest ? '，以及 Merge Request' : ''}`,
      `版本规则：${r.tag}（版本前缀 + CI_PIPELINE_IID）`,
      '本文件由「流水线配置生成」工具生成，请按仓库实际情况调整命令与路径',
    ]),
  )

  // workflow 规则
  lines.push('workflow:', '  rules:')
  if (options.onPullRequest) lines.push('    - if: $CI_PIPELINE_SOURCE == "merge_request_event"')
  lines.push(`    - if: $CI_COMMIT_BRANCH =~ /^(${r.branches.map(escapeRegExp).join('|')})$/)`)
  if (options.onManual) lines.push('    - if: $CI_PIPELINE_SOURCE == "web"')
  lines.push('')

  // 全局变量
  lines.push('variables:', `  VERSION: ${r.version}`, `  APP_NAME: ${r.id}`)
  if (r.image) lines.push(`  IMAGE: ${r.image}`)
  if (r.versions.length > 1) {
    lines.push(`  # GitLab CI 没有构建矩阵，这里只使用第一个版本：${r.versions[0]}`)
  }
  lines.push('')

  // stages（只列出实际用到的）
  const stages = ['build', ...(hasDocker ? ['docker'] : []), ...(hasDeploy ? ['deploy'] : []), ...(hasRelease ? ['release'] : [])]
  lines.push('stages:')
  for (const stage of stages) lines.push(`  - ${stage}`)
  lines.push('')

  // build job
  if (withBuildJob) {
    lines.push('build:', '  stage: build')
    if (image) lines.push(`  image: ${image}`)
    if (r.workDir) {
      lines.push('  before_script:', `    - cd ${r.workDir}`)
    }
    if (options.cache && r.preset.cachePath && r.preset.lockFile) {
      lines.push(
        '  cache:',
        '    key:',
        '      files:',
        // 🔴 锁文件可能是 `**/packages.lock.json` 这类 glob，YAML 里以 * 开头 = alias，必须加引号
        `        - ${scalar(r.preset.lockFile)}`,
        '    paths:',
        `      - ${r.preset.cachePath}`,
      )
    }
    lines.push('  script:')

    const script: string[] = []
    for (const task of r.tasks) {
      const command = taskCommand(r, task)
      if (task === 'install' || task === 'lint' || task === 'build' || task === 'test') {
        // 勾了任务但没填命令 → 留一条可读提示，不静默跳过（用户可能是想先占位）
        if (!command) {
          script.push(`echo "TODO: ${task} 命令未填写，按需补上"`)
          continue
        }
        for (const part of command.split('\n')) if (part.trim()) script.push(part.trim())
      }
    }
    if (r.tasks.includes('package') && options.packageFormat !== 'none') {
      const targets = r.artifacts.length > 0 ? r.artifacts.map((path) => `"${path}"`).join(' ') : '.'
      script.push(
        options.packageFormat === 'zip'
          ? `zip -rq "${archive}" ${targets}`
          : `tar -czf "${archive}" ${targets}`,
      )
    }
    if (script.length === 0) script.push('echo "no task selected"')
    lines.push(...pad(script.map((line) => `- ${scalar(line)}`), 4))

    const artifactPaths = [
      ...(options.stack === 'dotnet' && options.project.trim()
        ? [`publish/${r.id}-${(options.rid || 'win-x64').trim()}`]
        : r.artifacts),
      ...(archive ? [archive] : []),
    ]
    if (artifactPaths.length > 0) {
      lines.push('  artifacts:', '    paths:')
      for (const path of artifactPaths) lines.push(`      - ${path}`)
      lines.push('    expire_in: 1 week')
    }
    lines.push('')
  }

  // docker job
  if (hasDocker) {
    lines.push(
      'docker:',
      '  stage: docker',
      '  image: docker:27',
      '  services:',
      '    - docker:27-dind',
      '  variables:',
      '    # dind 需要 TLS 目录，否则 docker login 会报证书错误',
      '    DOCKER_TLS_CERTDIR: "/certs"',
      '  before_script:',
      '    - echo "$REGISTRY_PASSWORD" | docker login -u "$REGISTRY_USERNAME" --password-stdin "${CI_REGISTRY:-docker.io}"',
      '  script:',
      `    - docker build -f ${(options.dockerfile || 'Dockerfile').replace(/^\.\//, '')} -t "$IMAGE:$VERSION" -t "$IMAGE:latest" ${r.workDir || '.'}`,
      '    - docker push "$IMAGE:$VERSION"',
      '    - docker push "$IMAGE:latest"',
      '',
    )
  }

  // deploy job
  if (hasDeploy) {
    const port = (options.deployPort || '22').trim()
    const target = (options.deployPath || '/var/www/app').trim()
    const remote = (options.deployCommand || 'git pull').trim().replace(/\n+/g, ' && ')
    lines.push(
      'deploy:',
      '  stage: deploy',
      '  image: alpine:3.20',
      '  before_script:',
      '    - apk add --no-cache openssh-client',
      '    - eval $(ssh-agent -s)',
      '    - echo "$DEPLOY_SSH_KEY" | tr -d \'\\r\' | ssh-add -',
      '    - mkdir -p ~/.ssh && chmod 700 ~/.ssh',
      `    - ssh-keyscan -p "\${DEPLOY_PORT:-${port}}" "$DEPLOY_HOST" >> ~/.ssh/known_hosts`,
    )
    lines.push('  script:')
    const deployScript: string[] = []
    if (archive) {
      deployScript.push(`scp -P "\${DEPLOY_PORT:-${port}}" "${archive}" "$DEPLOY_USER@$DEPLOY_HOST:/tmp/"`)
    }
    deployScript.push(`ssh -p "\${DEPLOY_PORT:-${port}}" "$DEPLOY_USER@$DEPLOY_HOST" "cd ${target} && ${remote}"`)
    lines.push(...pad(deployScript.map((line) => `- ${scalar(line)}`), 4))
    lines.push('')
  }

  // release job
  if (hasRelease) {
    lines.push(
      'release:',
      '  stage: release',
      '  image: registry.gitlab.com/gitlab-org/release-cli:latest',
      '  script:',
      `    - echo "creating release $VERSION"`,
      '  release:',
      '    tag_name: v$VERSION',
      '    name: $VERSION',
      '    description: "见仓库提交记录"',
      '    ref: $CI_COMMIT_SHA',
    )
  }

  return tidy(lines)
}
