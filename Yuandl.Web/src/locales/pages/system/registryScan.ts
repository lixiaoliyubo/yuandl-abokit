/**
 * registryScan 页的词条（中文 / English 成对）。
 *
 * 🔴 与其它页面一样：两种语言在同一文件里对照，改的时候不可能漏改一边。 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  searchPlaceholder: "搜索关键字",
  startScan: "开始扫描",
  scanning: "扫描中…",
  deleteSelected: "删除选中",
  deleteSelectedCount: "删除选中（{count}）",
  toggleSelectAll: "全选 / 取消全选",
  totalCount: "共 {count} 项",
  colValueName: "值名",
  colValueData: "值数据",
  colAddress: "地址",
  colActions: "操作",
  actionLocate: "定位位置",
  actionCopyAddress: "复制地址",
  actionDelete: "删除",
  bridgeUnavailable: "宿主桥接不可用",
  keywordRequired: "请输入要搜索的关键字",
  rootRequired: "至少选中一个根键",
  scanDone: "扫描完成：共找到 {count} 项",
  /** 停止按钮 */
  stopScan: "停止扫描",
  /** 手动停止后的提示（{count} = 停止前已扫到的命中数） */
  scanStopped: "扫描已停止，已找到 {count} 项",
  /** 任务注册名：关闭标签页前的确认框里展示 */
  taskScanning: "注册表扫描进行中",
  scanFailed: "扫描失败：{msg}",
  deleteOk: "删除成功",
  deleteFailed: "删除失败：{msg}",
  selectBeforeDelete: "请先勾选要删除的项",
  confirmDeleteTitle: "删除确认",
  confirmDeleteMessage: "确定删除选中的 {count} 项？此操作不可撤销。",
  deletedCount: "已删除 {count} 项",
  deletePartial: "删除完成：成功 {ok} 项，失败 {failed} 项（{detail}）",
  /** 失败明细里「值名 + 原因」的拼接 */
  failedItem: "{name}：{msg}",
  locateOk: "已打开注册表并定位到该项",
  locateFailed: "定位失败：{msg}",
  copyOk: "复制成功",
  copyFailed: "复制失败：{msg}",
} as const

const en: PageMessages<typeof zh> = {
  searchPlaceholder: "Search keyword",
  startScan: "Start scan",
  scanning: "Scanning…",
  deleteSelected: "Delete selected",
  deleteSelectedCount: "Delete selected ({count})",
  toggleSelectAll: "Select all / clear selection",
  totalCount: "{count} item(s) in total",
  colValueName: "Value name",
  colValueData: "Value data",
  colAddress: "Address",
  colActions: "Actions",
  actionLocate: "Locate",
  actionCopyAddress: "Copy address",
  actionDelete: "Delete",
  bridgeUnavailable: "Host bridge is unavailable",
  keywordRequired: "Enter a keyword to search for",
  rootRequired: "Select at least one root key",
  scanDone: "Scan complete: {count} item(s) found",
  /** Stop button */
  stopScan: "Stop scanning",
  /** Shown after a manual stop ({count} = matches found before stopping) */
  scanStopped: "Scan stopped, {count} item(s) found so far",
  /** Task label shown in the close-confirmation dialog */
  taskScanning: "Registry scan in progress",
  scanFailed: "Scan failed: {msg}",
  deleteOk: "Deleted",
  deleteFailed: "Delete failed: {msg}",
  selectBeforeDelete: "Select the items to delete first",
  confirmDeleteTitle: "Confirm delete",
  confirmDeleteMessage: "Delete the {count} selected item(s)? This cannot be undone.",
  deletedCount: "Deleted {count} item(s)",
  deletePartial: "Delete finished: {ok} succeeded, {failed} failed ({detail})",
  failedItem: "{name}: {msg}",
  locateOk: "Registry opened and located the item",
  locateFailed: "Locate failed: {msg}",
  copyOk: "Copied",
  copyFailed: "Copy failed: {msg}",
}

export default { zh, en }
