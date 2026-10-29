/**
 * directoryDiff 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - `kinds.*` 是四种差异类型（新增 / 删除 / 修改 / 相同）；
 * - `reasons.*` 是「为什么不一样」的三种原因（宿主给的 reason key 查表）；
 * - `report.*` 是复制报告的正文（Markdown 风格的纯文本）；
 * - 文件路径、大小、时间戳、宿主返回的警告正文都是**数据**，不入词条。
 */

import type { PageMessages } from "../../catalog-types/types";

const zh = {
  placeholderLeft: "旧版本目录或文件（可直接粘贴路径）",
  placeholderRight: "新版本目录或文件",
  btnFolder: "目录",
  btnFile: "文件",
  optCompareContent: "比对文件内容（SHA-256）",
  optIgnoreCase: "路径忽略大小写",
  optIncludeSame: "结果包含「相同」项",
  labelExclude: "排除",
  placeholderExclude: "node_modules, .git, dist（逗号分隔，支持 * 与 ?）",
  labelMaxEntries: "上限",
  btnSwap: "交换",
  btnReset: "清空结果",
  btnCompare: "开始对比",
  btnStop: "停止",
  compareCancelledPartial: '已停止：本次结果为部分结果，保留已比对出的 {count} 条差异',
  hint: "「只比大小」是默认：目录树动辄上千文件，逐个读字节在 GB 级目录上是分钟级 IO。要严格结果就勾上「比对文件内容」。符号链接 / 联接点不会被跟随，避免成环与重复计数。",
  summaryAdded: "新增",
  summaryRemoved: "删除",
  summaryModified: "修改",
  summarySame: "相同",
  summaryLeftTotal: "左侧合计",
  summaryRightTotal: "右侧合计",
  summaryElapsed: "耗时",
  btnCopyPaths: "复制路径",
  btnCopyReport: "复制报告",
  truncatedTitle: "结果被截断",
  truncatedDesc:
    "条目数超过上限，统计与列表都不完整。缩小对比范围，或调高「上限」后重跑。",
  unreadableTitle: "有 {count} 个路径没能读取",
  unreadableMore: "…还有 {count} 条",
  paneTitle: "差异明细",
  filterChanged: "全部差异",
  filterAll: "全部",
  placeholderKeyword: "按路径筛选…",
  colKind: "类型",
  colPath: "路径",
  colLeft: "左侧",
  colRight: "右侧",
  colDelta: "变化",
  colReason: "原因",
  colLeftTime: "左侧时间",
  colRightTime: "右侧时间",
  emptyDescription: "选好左右两侧后点「开始对比」",
  emptyHint:
    "典型用法：把两次发布产物（publish-old / publish-new）对一遍，或者比对本地目录与备份目录。双击结果行可在资源管理器里定位。",
  kinds: {
    added: "新增",
    removed: "删除",
    modified: "修改",
    same: "相同",
  },
  reasons: {
    size: "大小不同",
    content: "内容不同",
    timeOnly: "仅时间不同",
  },
  folderDialogUnsupported: "当前环境不支持系统文件夹对话框",
  pickFolderTitleLeft: "选择左侧目录",
  pickFolderTitleRight: "选择右侧目录",
  pickFolderFailed: "选择目录失败：{msg}",
  pickFileTitleLeft: "选择左侧文件",
  pickFileTitleRight: "选择右侧文件",
  pickFileFailed: "选择文件失败：{msg}",
  hostRequired: "目录对比需要宿主环境（浏览器里无法遍历本地目录）",
  identical: "两侧完全一致",
  diffFound: "发现 {count} 处差异",
  compareFailed: "对比失败：{msg}",
  revealFailed: "定位失败：{msg}",
  copiedPaths: "已复制 {count} 条路径",
  copyFailed: "复制失败：{msg}",
  reportCopied: "报告已复制",
  report: {
    title: "目录对比报告",
    left: "左侧：{path}",
    right: "右侧：{path}",
    mode: "模式：{mode}",
    modeContent: "比对内容（SHA-256）",
    modeSize: "只比大小",
    exclude: "排除：{globs}",
    excludeNone: "（无）",
    counts: "新增 {added} / 删除 {removed} / 修改 {modified} / 相同 {same}",
    totals: "左侧合计 {left}，右侧合计 {right}",
  },
  warnings: {
    readFailed: "无法读取（{reason}）：{path}",
    contentCompareFailed: "内容比对失败（{reason}），按大小判定：{path}",
    contentSkippedTooLarge:
      "超过 512MB，跳过了内容比对（按大小判定相同）：{path}",
  },
  errors: {
    pathsRequired: "请填写左侧和右侧目录路径",
    leftNotExist: "左侧路径不存在：{path}",
    rightNotExist: "右侧路径不存在：{path}",
    typeMismatch: "两侧类型不一致：一侧是目录、另一侧是文件",
  },
} as const;

const en: PageMessages<typeof zh> = {
  placeholderLeft:
    "Old version directory or file (you can paste the path directly)",
  placeholderRight: "New version directory or file",
  btnFolder: "Folder",
  btnFile: "File",
  optCompareContent: "Compare file contents (SHA-256)",
  optIgnoreCase: "Ignore case in paths",
  optIncludeSame: 'Include "identical" entries in the result',
  labelExclude: "Exclude",
  placeholderExclude:
    "node_modules, .git, dist (comma separated, * and ? are supported)",
  labelMaxEntries: "Limit",
  btnSwap: "Swap",
  btnReset: "Clear result",
  btnCompare: "Start comparing",
  btnStop: "Stop",
  compareCancelledPartial:
    'Stopped: partial results — {count} differences found so far are kept',
  hint: '"Compare size only" is the default: a directory tree easily holds thousands of files, and reading every byte is minute-level IO on a GB-sized tree. Tick "Compare file contents" when you need a strict result. Symbolic links and junctions are not followed, which avoids cycles and double counting.',
  summaryAdded: "Added",
  summaryRemoved: "Removed",
  summaryModified: "Modified",
  summarySame: "Identical",
  summaryLeftTotal: "Left total",
  summaryRightTotal: "Right total",
  summaryElapsed: "Elapsed",
  btnCopyPaths: "Copy paths",
  btnCopyReport: "Copy report",
  truncatedTitle: "The result was truncated",
  truncatedDesc:
    "The number of entries exceeded the limit, so both the statistics and the list are incomplete. Narrow the comparison scope, or raise the limit and run it again.",
  unreadableTitle: "{count} paths could not be read",
  unreadableMore: "…and {count} more",
  paneTitle: "Differences",
  filterChanged: "All differences",
  filterAll: "All",
  placeholderKeyword: "Filter by path…",
  colKind: "Type",
  colPath: "Path",
  colLeft: "Left",
  colRight: "Right",
  colDelta: "Change",
  colReason: "Reason",
  colLeftTime: "Left time",
  colRightTime: "Right time",
  emptyDescription: 'Pick both sides and click "Start comparing"',
  emptyHint:
    "Typical use: compare two publish artifacts (publish-old / publish-new), or compare a local directory with its backup. Double-click a result row to locate it in the file explorer.",
  kinds: {
    added: "Added",
    removed: "Removed",
    modified: "Modified",
    same: "Identical",
  },
  reasons: {
    size: "Different size",
    content: "Different content",
    timeOnly: "Different timestamp only",
  },
  folderDialogUnsupported:
    "This environment does not support the system folder picker",
  pickFolderTitleLeft: "Choose the left directory",
  pickFolderTitleRight: "Choose the right directory",
  pickFolderFailed: "Failed to choose a directory: {msg}",
  pickFileTitleLeft: "Choose the left file",
  pickFileTitleRight: "Choose the right file",
  pickFileFailed: "Failed to choose a file: {msg}",
  hostRequired:
    "Directory comparison requires the host environment (a browser cannot walk local directories)",
  identical: "Both sides are identical",
  diffFound: "Found {count} differences",
  compareFailed: "Comparison failed: {msg}",
  revealFailed: "Failed to locate the file: {msg}",
  copiedPaths: "Copied {count} paths",
  copyFailed: "Copy failed: {msg}",
  reportCopied: "The report was copied",
  report: {
    title: "Directory comparison report",
    left: "Left: {path}",
    right: "Right: {path}",
    mode: "Mode: {mode}",
    modeContent: "Compare contents (SHA-256)",
    modeSize: "Compare size only",
    exclude: "Excluded: {globs}",
    excludeNone: "(none)",
    counts:
      "Added {added} / Removed {removed} / Modified {modified} / Identical {same}",
    totals: "Left total {left}, right total {right}",
  },
  warnings: {
    readFailed: "Failed to read ({reason}): {path}",
    contentCompareFailed:
      "Content comparison failed ({reason}), so it was judged by size: {path}",
    contentSkippedTooLarge:
      "Larger than 512MB, so content comparison was skipped (judged identical by size): {path}",
  },
  errors: {
    pathsRequired: "Fill in the left and right directory paths",
    leftNotExist: "The left path does not exist: {path}",
    rightNotExist: "The right path does not exist: {path}",
    typeMismatch:
      "The two sides differ in type: one is a folder and the other is a file",
  },
};

export default { zh, en };

