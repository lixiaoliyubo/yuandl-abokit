/**
 * softManage 页的词条（中文 / English 成对）。
 *
 * 🔴 与其它页面一样：两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 */

import type { PageMessages } from '../catalog-types/types'

const zh = {
  // ---- 工具栏 ----
  refresh: "刷新",
  searchPlaceholder: "搜索名称 / 发布者 / 版本…",
  sortByName: "按名称",
  sortByDate: "按日期",
  sortBySize: "按大小",
  showSystem: "显示系统组件",
  totalCount: "共 {count} 项",

  // ---- 表格列 ----
  colIcon: "图标",
  colName: "名称",
  colVersion: "版本",
  colPublisher: "发布者",
  colInstallLocation: "安装位置",
  colInstallDate: "安装日期",
  colSize: "大小",
  colActions: "操作",

  // ---- 行操作 ----
  uninstall: "卸载",
  openLocation: "打开位置",

  // ---- 空状态 ----
  bridgeUnavailable: "原生桥接不可用（需在宿主内运行）",

  // ---- 提示消息 ----
  refreshFailed: "刷新失败：{msg}",
  uninstallConfirm: "您确定要卸载【{name}】吗？",
  confirmTitle: "友情提示",
  confirm: "确定",
  cancel: "取消",
  uninstallStarted: "已启动卸载程序：{name}",
  uninstallFailed: "卸载启动失败：{msg}",
  folderMissing: "所在文件夹不存在",
  openFailed: "打开失败：{msg}",
} as const

const en: PageMessages<typeof zh> = {
  refresh: "Refresh",
  searchPlaceholder: "Search name / publisher / version…",
  sortByName: "By name",
  sortByDate: "By date",
  sortBySize: "By size",
  showSystem: "Show system components",
  totalCount: "{count} items in total",

  colIcon: "Icon",
  colName: "Name",
  colVersion: "Version",
  colPublisher: "Publisher",
  colInstallLocation: "Install location",
  colInstallDate: "Install date",
  colSize: "Size",
  colActions: "Actions",

  uninstall: "Uninstall",
  openLocation: "Open location",

  bridgeUnavailable: "The native bridge is unavailable (run inside the host application)",

  refreshFailed: "Refresh failed: {msg}",
  uninstallConfirm: "Are you sure you want to uninstall {name}?",
  confirmTitle: "Friendly reminder",
  confirm: "OK",
  cancel: "Cancel",
  uninstallStarted: "Uninstaller started for: {name}",
  uninstallFailed: "Failed to start the uninstaller: {msg}",
  folderMissing: "The containing folder does not exist",
  openFailed: "Failed to open: {msg}",
}

export default { zh, en }
