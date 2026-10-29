/**
 * 缺依赖引导弹窗的词条（B3 #12，全局单例组件 DependencyGuard.vue）。
 * 中文 / English 成对，`PageMessages<typeof zh>` 编译期保证同构。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  title: "需要安装缺失依赖",
  intro: "以下工具在本机未检测到（或版本不满足）。安装后原操作会自动继续。",
  reasonMissing: "未检测到",
  reasonVersion: "已检测到 {version}，但版本不满足要求",
  officialSite: "官网",
  installWinget: "一键安装（winget）",
  openDownload: "打开官网下载页",
  postpone: "我稍后自己装",
  installing: "正在安装 {name} …",
  cancelInstall: "取消安装",
  installFailed: "安装未完成或未检测到新装的工具；可从官网手动下载后重试（装完无需重启应用，重新操作即会重新探测）",
  websiteOnlyHint: "已开启「只给官网链接」：一键安装已隐藏，请从官网下载安装。",
}

const en: PageMessages<typeof zh> = {
  title: "Missing dependencies",
  intro: "The following tools were not detected on this machine (or the version is insufficient). The original action will continue once installed.",
  reasonMissing: "Not detected",
  reasonVersion: "Detected {version}, but the version does not meet the requirement",
  officialSite: "Website",
  installWinget: "Install via winget",
  openDownload: "Open download page",
  postpone: "I'll install later",
  installing: "Installing {name} …",
  cancelInstall: "Cancel",
  installFailed: "Installation did not finish or the newly installed tool was not detected; download it manually from the website and retry (no app restart needed — the next attempt re-probes automatically)",
  websiteOnlyHint: "\"Official website links only\" is enabled: winget install is hidden, please download from the official website.",
}

export default { zh, en }
