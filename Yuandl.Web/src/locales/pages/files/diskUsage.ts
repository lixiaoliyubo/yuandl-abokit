/**
 * diskUsage 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 文件名 / 路径 / 体积数值是**数据**，不翻译；
 * - 扫描进度、树图、详情面板的界面文案在本文件。
 */

import type { PageMessages } from "../../catalog-types/types";

const zh = {
  up: "上一级",
  pickDir: "选目录…",
  refresh: "刷新",
  thisPc: "此电脑",
  available: "可用 {free} / {total}",
  scanning: "正在扫描…",
  stop: "停止",
  stopping: "正在停止…",
  scanCancelled: "扫描已停止",
  stopFailed: "停止请求失败：{msg}",
  /** 任务注册名：关闭标签页前的确认框里展示 */
  taskScanning: "磁盘占用扫描进行中",
  scanned: "已扫 {bytes} · {files} 个文件 · {dirs} 个子目录 · {elapsed}s",
  totalFiles: "{count} 个文件",
  totalDirs: "{count} 个子目录",
  elapsed: "{ms} ms",
  truncated: "已达扫描上限",
  emptyLevel: "这一层没有可统计的项",
  othersHint:
    "另有 {count} 项被合并（合计 {size}）—— 本层只展示最大的 {shown} 项，双击大目录下钻可看细节。",
  childRanking: "子项排行",
  locate: "定位",
  size: "大小",
  ratio: "占比",
  type: "类型",
  typeDir: "目录",
  typeFile: "文件",
  fileCount: "文件数",
  modified: "修改时间",
  drillInto: "下钻到此目录",
  rankEmpty: "点上方选一个目录开始分析",
  drivesFailed: "读取驱动器失败：{msg}",
  needHost: "磁盘分析需要宿主环境",
  scanFailed: "扫描失败：{msg}",
  noFolderDialog: "当前环境不支持系统文件夹对话框",
  pickDirTitle: "选择要分析的目录",
  pickDirFailed: "选择目录失败：{msg}",
  locateFailed: "定位失败：{msg}",
  errors: {
    pathNotAccessible: "目录不存在或不可访问：{path}",
    readFailed: "无法读取目录（{reason}）：{path}",
  },
} as const;

const en: PageMessages<typeof zh> = {
  up: "Up one level",
  pickDir: "Pick folder…",
  refresh: "Refresh",
  thisPc: "This PC",
  available: "{free} free of {total}",
  scanning: "Scanning…",
  stop: "Stop",
  stopping: "Stopping…",
  scanCancelled: "Scan stopped",
  stopFailed: "Failed to request stop: {msg}",
  /** Task label shown in the close-confirmation dialog */
  taskScanning: "Disk usage scan in progress",
  scanned:
    "Scanned {bytes} · {files} files · {dirs} subdirectories · {elapsed}s",
  totalFiles: "{count} files",
  totalDirs: "{count} subdirectories",
  elapsed: "{ms} ms",
  truncated: "Scan limit reached",
  emptyLevel: "There is nothing to measure at this level",
  othersHint:
    "{count} more entries were merged ({size} in total) — only the largest {shown} entries are shown here; double-click a folder to drill down.",
  childRanking: "Children ranking",
  locate: "Locate",
  size: "Size",
  ratio: "Share",
  type: "Type",
  typeDir: "Folder",
  typeFile: "File",
  fileCount: "File count",
  modified: "Modified",
  drillInto: "Drill into this folder",
  rankEmpty: "Pick a folder above to start the analysis",
  drivesFailed: "Failed to read the drives: {msg}",
  needHost: "Disk analysis requires the host environment",
  scanFailed: "Scan failed: {msg}",
  noFolderDialog:
    "The system folder dialog is not available in this environment",
  pickDirTitle: "Pick the folder to analyze",
  pickDirFailed: "Failed to pick the folder: {msg}",
  locateFailed: "Failed to locate it: {msg}",
  errors: {
    pathNotAccessible:
      "The folder does not exist or cannot be accessed: {path}",
    readFailed: "Failed to read the folder ({reason}): {path}",
  },
};

export default { zh, en };

