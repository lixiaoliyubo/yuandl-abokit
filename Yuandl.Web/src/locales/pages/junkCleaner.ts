/**
 * junkCleaner 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 类别分组标签（浏览器 / 开发工具 …）是**界面文案**，在本文件；
 * - 宿主下发的命令名、明细路径、扫描日志是**数据**，不翻译；
 * - `status.*` 是状态栏文案，用 key + params 结构存，切换语言时自动重算。
 */

import type { PageMessages } from '../catalog-types/types'

const zh = {
  tabFile: "文件清理",
  tabRegistry: "注册表清理",
  hintFile: "选择清理类别后一键扫描，再确认清理——全部本机执行",
  hintRegistry: "注册表清理默认扫描全部类别，勾选扫描结果后执行清理",

  groups: {
    browser: "浏览器",
    dev: "开发工具",
    app: "应用缓存",
    report: "日志与报告",
    cache: "系统缓存",
    misc: "系统清理",
    registry: "注册表",
  },

  categoriesTitle: "清理类别（{selected}/{total}）",
  toggleAll: "全选/反选",
  searchPlaceholder: "搜索清理类别…",
  btnOneClickScan: "一键扫描",
  statSelected: "已选类别",
  statAll: "全部类别",
  statCoverage: "覆盖范围",
  heroTip: "扫描不会删除任何文件；扫描完成后可逐项勾选确认，清理前还会再次确认。",
  viewLastScan: "查看上次扫描结果（{count} 类 / {size}）",

  status: {
    ready: "准备就绪",
    scanning: "正在扫描...",
    cleaning: "正在清理...",
    stopping: "正在停止...",
    scanStopped: "扫描已停止",
    scanDone: "扫描完成，共发现可清理垃圾 {size}",
    cleanStopped: "清理已停止",
    cleanDone: "清理完成：成功 {success} 项，失败 {failed} 项",
  },

  msg: {
    loadFailed: "加载清理类别失败：{msg}",
    waitTaskEnd: "请先等待当前任务结束",
    bridgeUnavailable: "宿主桥接不可用",
    selectScanOptions: "请先选择要扫描的清理选项",
    scanFailed: "扫描失败：{msg}",
    selectCleanOptions: "请先选择要执行的清理选项",
    cleanFailed: "清理失败：{msg}",
    locateFailed: "定位失败：{msg}",
    operationFailed: "操作失败：{msg}",
  },

  cleanConfirmBody:
    "即将清理 {categories} 个类别、共 {items} 项（约 {size}），清理后不可恢复。是否继续？",
  cleanConfirmTitle: "确认清理",
  btnStartClean: "开始清理",
  btnCancel: "取消",

  runCleaning: "正在清理",
  runScanning: "正在扫描",
  btnStop: "停止",
  cardCleanLog: "清理动态",
  cardScanLog: "扫描动态",
  foundSummary: "已发现 {count} 类 / {size}",
  logWaiting: "等待宿主输出…",
  itemCount: "{count} 项",

  scanResultTitle: "扫描结果（{count} 类 / {items} 项）",
  btnRescan: "重新扫描",
  groupMeta: "{size} · {count} 类",
  barTitle: "{label}：{size}",
  totalLabel: "可清理总量 · {items} 项",
  sensitiveAlert: "{name}（{size}）含个人信息或近期数据，请确认后再清理",
  detailMore: "仅显示前 {shown} 条（共 {total} 条，全选/勾选仍作用于全部）",

  doneTitle: "清理完成",
  doneSub: "已清理 {size} · 成功 {success} 项",
  doneSubFailed: " · 失败 {failed} 项",
  btnScanAgain: "再扫一次",
  btnViewKept: "查看保留项（{count} 类）",
  btnExportReport: "导出报告",
  remainingTitle: "未清理项（{count} 类，通常为被占用或新产生）",
  emptyAllClean: "全部清理干净，没有残留项",

  btnScanJunk: "扫描垃圾",
  btnBack: "返回",
  btnStartCleanWith: "开始清理（已选 {size} / {items} 项）",

  report: {
    title: "垃圾清理报告  {date}",
    tab: "页签：{tab}",
    cleanedSize: "清理量：{size}",
    summary: "成功：{success} 项    失败：{failed} 项",
    detailsTitle: "—— 各类别明细 ——",
    categoryLine: "  {name}：保留 {count} 项 / {size}",
    fileName: "清理报告_{timestamp}.txt",
  },
} as const

const en: PageMessages<typeof zh> = {
  tabFile: "File cleanup",
  tabRegistry: "Registry cleanup",
  hintFile:
    "Pick the cleanup categories, scan with one click, then confirm the cleanup — everything runs on this machine",
  hintRegistry:
    "Registry cleanup scans every category by default; tick the scan results before running the cleanup",

  groups: {
    browser: "Browsers",
    dev: "Developer tools",
    app: "App caches",
    report: "Logs and reports",
    cache: "System cache",
    misc: "System cleanup",
    registry: "Registry",
  },

  categoriesTitle: "Cleanup categories ({selected}/{total})",
  toggleAll: "Select all / invert",
  searchPlaceholder: "Search cleanup categories…",
  btnOneClickScan: "One-click scan",
  statSelected: "Selected categories",
  statAll: "All categories",
  statCoverage: "Coverage",
  heroTip:
    "Scanning never deletes anything; after the scan you can tick the items one by one, and the cleanup asks for a final confirmation.",
  viewLastScan: "View the previous scan result ({count} categories / {size})",

  status: {
    ready: "Ready",
    scanning: "Scanning...",
    cleaning: "Cleaning...",
    stopping: "Stopping...",
    scanStopped: "The scan has been stopped",
    scanDone: "Scan finished, {size} of cleanable junk found",
    cleanStopped: "The cleanup has been stopped",
    cleanDone: "Cleanup finished: {success} succeeded, {failed} failed",
  },

  msg: {
    loadFailed: "Failed to load the cleanup categories: {msg}",
    waitTaskEnd: "Please wait for the current task to finish",
    bridgeUnavailable: "The host bridge is not available",
    selectScanOptions: "Please pick the cleanup options to scan first",
    scanFailed: "The scan failed: {msg}",
    selectCleanOptions: "Please pick the cleanup options to run first",
    cleanFailed: "The cleanup failed: {msg}",
    locateFailed: "Failed to locate the item: {msg}",
    operationFailed: "The operation failed: {msg}",
  },

  cleanConfirmBody:
    "About to clean {categories} categories and {items} items (roughly {size}). This cannot be undone. Continue?",
  cleanConfirmTitle: "Confirm the cleanup",
  btnStartClean: "Start cleaning",
  btnCancel: "Cancel",

  runCleaning: "Cleaning",
  runScanning: "Scanning",
  btnStop: "Stop",
  cardCleanLog: "Cleanup activity",
  cardScanLog: "Scan activity",
  foundSummary: "{count} categories found / {size}",
  logWaiting: "Waiting for the host output…",
  itemCount: "{count} items",

  scanResultTitle: "Scan results ({count} categories / {items} items)",
  btnRescan: "Scan again",
  groupMeta: "{size} · {count} categories",
  barTitle: "{label}: {size}",
  totalLabel: "Total cleanable · {items} items",
  sensitiveAlert:
    "{name} ({size}) holds personal information or recent data — please confirm before cleaning it",
  detailMore:
    "Only the first {shown} entries are shown ({total} in total); select all / tick still applies to every entry",

  doneTitle: "Cleanup finished",
  doneSub: "Cleaned {size} · {success} succeeded",
  doneSubFailed: " · {failed} failed",
  btnScanAgain: "Scan again",
  btnViewKept: "View the remaining items ({count} categories)",
  btnExportReport: "Export the report",
  remainingTitle: "Items not cleaned ({count} categories, usually in use or newly created)",
  emptyAllClean: "Everything has been cleaned, nothing is left",

  btnScanJunk: "Scan for junk",
  btnBack: "Back",
  btnStartCleanWith: "Start cleaning (selected {size} / {items} items)",

  report: {
    title: "Junk cleanup report  {date}",
    tab: "Tab: {tab}",
    cleanedSize: "Cleaned: {size}",
    summary: "Succeeded: {success}    Failed: {failed}",
    detailsTitle: "—— Per-category details ——",
    categoryLine: "  {name}: {count} items kept / {size}",
    fileName: "cleanup-report_{timestamp}.txt",
  },
}

export default { zh, en }
