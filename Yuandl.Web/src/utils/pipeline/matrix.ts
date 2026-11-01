/**
 * 构建矩阵：OS × 架构 → 具体的构建目标。
 * ---------------------------------------------------------------------------
 * 三个平台对矩阵的支持差别很大，这里只负责**展开与命名**，怎么落地由 emitter 决定：
 * - GitHub Actions：原生 `strategy.matrix.include`，一个 job 定义跑遍全部组合；
 * - GitLab CI：没有 include 式矩阵，展开成多个显式 job（`build:win-x64`）；
 * - Gitee Go：没有矩阵，展开成多个串行 stage。
 *
 * 🔴 产物名必须带平台后缀，否则六个平台的包同名，Release 上会互相覆盖。
 *    只有一个目标时故意**不加**后缀（Web 站点这类产物没必要叫 `app-v1-linux-x64.zip`）。
 */

import type { BuildArch, BuildOs, BuildTarget } from './types'

/** 单个 OS 的元信息 */
export interface OsMeta {
  id: BuildOs
  /** 显示名（不翻译：Linux / Windows / macOS） */
  label: string
  /** GitHub runner 标签 */
  runner: string
  /** GitLab runner 需要的 tag 提示 */
  tag: string
  /** RID 前缀（.NET） */
  ridPrefix: string
  /** 平台别名（Go 的 GOOS） */
  goos: string
  /** 架构别名（Go 的 GOARCH） */
  goarch: Record<BuildArch, string>
}

/** 三个操作系统的元信息 */
export const OS_META: Record<BuildOs, OsMeta> = {
  ubuntu: {
    id: 'ubuntu',
    label: 'Linux',
    runner: 'ubuntu-latest',
    tag: 'linux',
    ridPrefix: 'linux',
    goos: 'linux',
    goarch: { x64: 'amd64', arm64: 'arm64' },
  },
  windows: {
    id: 'windows',
    label: 'Windows',
    runner: 'windows-latest',
    tag: 'windows',
    ridPrefix: 'win',
    goos: 'windows',
    goarch: { x64: 'amd64', arm64: 'arm64' },
  },
  macos: {
    id: 'macos',
    label: 'macOS',
    runner: 'macos-latest',
    tag: 'macos',
    ridPrefix: 'osx',
    goos: 'darwin',
    goarch: { x64: 'amd64', arm64: 'arm64' },
  },
}

/** OS 展示顺序 */
export const OS_ORDER: readonly BuildOs[] = ['ubuntu', 'windows', 'macos']

/** 架构展示顺序 */
export const ARCH_ORDER: readonly BuildArch[] = ['x64', 'arm64']

/** 架构显示名 */
export const ARCH_LABEL: Record<BuildArch, string> = { x64: 'x64', arm64: 'ARM64' }

/**
 * 展开构建矩阵（OS × 架构的笛卡尔积，按固定顺序去重）。
 * 空选择回落「Linux x64」—— 生成器永不产出零 job 的流水线。
 */
export function buildTargets(oses: readonly BuildOs[], arches: readonly BuildArch[]): BuildTarget[] {
  const pickedOs = OS_ORDER.filter((os) => oses.includes(os))
  const pickedArch = ARCH_ORDER.filter((arch) => arches.includes(arch))
  const useOs = pickedOs.length > 0 ? pickedOs : [OS_ORDER[0]]
  const useArch = pickedArch.length > 0 ? pickedArch : [ARCH_ORDER[0]]
  const targets: BuildTarget[] = []
  for (const os of useOs) {
    for (const arch of useArch) {
      targets.push({ os, arch, slug: `${OS_META[os].ridPrefix}-${arch}` })
    }
  }
  return targets
}

/**
 * 产物包名（不含扩展名）。
 * 多目标时必须带平台后缀，否则各平台的包在 Release 上同名互覆盖。
 * @param app 应用 ID（kebab-case）
 * @param version 版本号（可能是 `${GITEE_PIPELINE_BUILD_NUMBER}` 这类变量占位）
 * @param target 构建目标；传 null 表示单目标不加后缀
 */
export function packageBaseName(app: string, version: string, target: BuildTarget | null): string {
  const suffix = target ? `-${target.slug}` : ''
  return `${app}-v${version}${suffix}`
}

/** 构建目标在 UI 上的展示名（`Linux · x64`） */
export function targetLabel(target: BuildTarget): string {
  return `${OS_META[target.os].label} · ${ARCH_LABEL[target.arch]}`
}
