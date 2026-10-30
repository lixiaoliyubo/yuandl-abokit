/**
 * duplicateFiles 页的词条（中文 / English 成对）。
 *
 * 🔴 与其它页面一样：两种语言在同一文件里对照，改的时候不可能漏改一边。
 */

import type { PageMessages } from "../../catalog-types/types";

const zh = {
  // ---- 扫描选项 ----
  pathPlaceholder: "要扫描的目录，例如 D:\\Downloads",
  pickFolder: "选择目录",
  pickFolderTitle: "选择要扫描的目录",
  startScan: "开始扫描",
  /** 任务注册名：关闭标签页前的确认框里展示 */
  taskScanning: "重复文件扫描进行中",
  stopScan: "停止",
  scanCancelledPartial:
    "已停止：本次结果为部分结果，保留已扫到的 {count} 组重复",
  minSizeLabel: "最小文件",
  minSizeHint: "字节，小于它的文件不参与比对",
  includeEmpty: "包含 0 字节文件",
  skipSystemDirs: "跳过 Windows / node_modules / obj 等目录",

  // ---- 扫描进度 ----
  scannedFilesBefore: "已扫 ",
  scannedFilesAfter: " 个文件",
  foundGroupsBefore: "· 已发现 ",
  foundGroupsAfter: " 组重复",
  elapsed: "· 耗时 {seconds}s",
  phases: {
    walk: "遍历目录元数据",
    block: "比对首尾块哈希",
    full: "计算全量 SHA-256",
    scanning: "扫描中",
  },

  // ---- 扫描结果摘要 ----
  statScanned: "扫描文件",
  statCandidates: "大小相同候选",
  statBlockMatched: "首尾块相同",
  statGroups: "重复组",
  statDuplicateFiles: "重复文件",
  statReclaimable: "可回收",
  statElapsed: "耗时",
  truncatedTip:
    "目录条目超过上限，已提前结束遍历（统计结果是最小值）。建议缩小扫描范围。",
  moreWarnings: "另有 {count} 条…",

  // ---- 列表工具栏 ----
  filterPlaceholder: "按路径过滤",
  sortByReclaimable: "按可回收空间",
  sortBySize: "按文件大小",
  sortByCount: "按副本数",
  nothingSelected: "未选择任何文件",
  selectionSummary: "已选 {count} 个，共 {size}",
  selectAllButKeep: "每组保留一份，其余全选",
  clearSelection: "清空选择",
  copyPaths: "复制路径",
  recycleButtonWithCount: "移入回收站（{count}）",

  // ---- 分组列表 ----
  groupCopies: "{count} 个副本",
  groupReclaimable: "可回收 {size}",
  collapse: "收起",
  expand: "展开",
  keepBadge: "建议保留",
  moreLocations: "等 {count} 个位置",

  // ---- 空状态 ----
  emptyNoDuplicates: "没有发现重复文件",
  emptyPickFolder: "选择目录后开始扫描",
  emptyHintLine1:
    "扫描分三层：按大小分组 → 读首尾 64KB 比对 → 只对仍然相同的文件算完整 SHA-256。",
  emptyHintLine2: "所以 10 万文件通常几秒内完成，不会把整个目录读一遍。",

  // ---- 提示消息 ----
  notInHostFolder: "当前不在宿主中运行，无法选择目录",
  notInHostScan: "当前不在宿主中运行，无法扫描磁盘",
  needFolder: "请先选择要扫描的目录",
  pickFolderFailed: "选择目录失败：{msg}",
  scanDoneEmpty: "扫描完成，没有发现重复文件（共 {count} 个文件）",
  scanDoneFound: "扫描完成，发现 {count} 组重复，可回收 {size}",
  scanFailed: "扫描失败：{msg}",
  selectedSuggested: "已选 {count} 个建议清理的文件",
  nothingSelectedWarn: "没有选中任何文件",
  confirmTitle: "确认清理",
  confirmButton: "移入回收站",
  cancelButton: "取消",
  confirmBody: "将把 {count} 个文件（{size}）移入回收站。",
  confirmWarn: "可以从回收站恢复，但仍请确认这些路径都是副本。",
  recyclePartial: "已移入回收站 {removed} 个，失败 {failed} 个",
  recycleDone: "已把 {count} 个文件移入回收站",
  recycleFailed: "清理失败：{msg}",
  pathsCopied: "已复制选中文件的路径",
  copyFailed: "复制失败",
  warnings: {
    readFailed: "无法读取（{reason}）：{path}",
    groupsTruncated: "重复组超过上限 {max}，仅返回可回收空间最大的前 {max} 组",
  },
  errors: {
    dirNotAccessible: "目录不存在或不可访问：{path}",
  },
} as const;

const en: PageMessages<typeof zh> = {
  pathPlaceholder: "The folder to scan, e.g. D:\\Downloads",
  pickFolder: "Pick a folder",
  pickFolderTitle: "Pick the folder to scan",
  startScan: "Start scanning",
  /** Task label shown in the close-confirmation dialog */
  taskScanning: "Duplicate file scan in progress",
  stopScan: "Stop",
  scanCancelledPartial:
    "Stopped: partial results — {count} duplicate groups found so far are kept",
  minSizeLabel: "Minimum size",
  minSizeHint: "bytes — files smaller than this are not compared",
  includeEmpty: "Include 0 byte files",
  skipSystemDirs: "Skip Windows / node_modules / obj folders",

  scannedFilesBefore: "",
  scannedFilesAfter: " files scanned",
  foundGroupsBefore: "· ",
  foundGroupsAfter: " duplicate groups found",
  elapsed: "· {seconds}s elapsed",
  phases: {
    walk: "Walking the folder metadata",
    block: "Comparing the head/tail block hashes",
    full: "Computing the full SHA-256",
    scanning: "Scanning",
  },

  statScanned: "Files scanned",
  statCandidates: "Same size",
  statBlockMatched: "Same head/tail block",
  statGroups: "Duplicate groups",
  statDuplicateFiles: "Duplicate files",
  statReclaimable: "Reclaimable",
  statElapsed: "Elapsed",
  truncatedTip:
    "The folder has more entries than the limit, so the walk ended early (the numbers are a lower bound). Try scanning a smaller folder.",
  moreWarnings: "and {count} more…",

  filterPlaceholder: "Filter by path",
  sortByReclaimable: "By reclaimable space",
  sortBySize: "By file size",
  sortByCount: "By number of copies",
  nothingSelected: "No file selected",
  selectionSummary: "{count} selected, {size} in total",
  selectAllButKeep: "Keep one per group, select the rest",
  clearSelection: "Clear the selection",
  copyPaths: "Copy paths",
  recycleButtonWithCount: "Move to the recycle bin ({count})",

  groupCopies: "{count} copies",
  groupReclaimable: "Reclaimable {size}",
  collapse: "Collapse",
  expand: "Expand",
  keepBadge: "Suggested keeper",
  moreLocations: "and {count} more locations",

  emptyNoDuplicates: "No duplicate files found",
  emptyPickFolder: "Pick a folder to start scanning",
  emptyHintLine1:
    "The scan has three layers: group by size → compare the first and last 64KB → compute the full SHA-256 only for the files that still match.",
  emptyHintLine2:
    "So 100k files usually finish within seconds — the whole folder is never read end to end.",

  notInHostFolder:
    "Not running inside the host, so the folder cannot be picked",
  notInHostScan: "Not running inside the host, so the disk cannot be scanned",
  needFolder: "Pick the folder to scan first",
  pickFolderFailed: "Failed to pick the folder: {msg}",
  scanDoneEmpty:
    "Scan finished, no duplicate files found ({count} files scanned)",
  scanDoneFound:
    "Scan finished, {count} duplicate groups found, {size} can be reclaimed",
  scanFailed: "The scan failed: {msg}",
  selectedSuggested: "{count} files suggested for cleanup are selected",
  nothingSelectedWarn: "No file is selected",
  confirmTitle: "Confirm the cleanup",
  confirmButton: "Move to the recycle bin",
  cancelButton: "Cancel",
  confirmBody: "{count} files ({size}) will be moved to the recycle bin.",
  confirmWarn:
    "You can restore them from the recycle bin, but please make sure these paths really are the copies.",
  recyclePartial: "{removed} moved to the recycle bin, {failed} failed",
  recycleDone: "{count} files moved to the recycle bin",
  recycleFailed: "The cleanup failed: {msg}",
  pathsCopied: "The paths of the selected files were copied",
  copyFailed: "Copy failed",
  warnings: {
    readFailed: "Failed to read ({reason}): {path}",
    groupsTruncated:
      "There are more duplicate groups than the limit of {max}; only the {max} groups with the most reclaimable space are returned",
  },
  errors: {
    dirNotAccessible: "The folder does not exist or cannot be accessed: {path}",
  },
};

export default { zh, en };

