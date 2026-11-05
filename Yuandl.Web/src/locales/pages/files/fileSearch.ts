/**
 * fileSearch 页的词条（中文 / English 成对）。
 *
 * 🔴 与其它页面一样：两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  // 工具栏
  searchPlaceholder: "搜索关键字（如 python / *.txt）",
  exact: "精确",
  fuzzy: "模糊",
  startSearch: "开始搜索",
  stopSearch: "停止搜索",

  // 搜索位置
  searchLocation: "搜索位置：",
  customPathPlaceholder: "或自定义路径",
  browse: "浏览",

  // 过滤目录
  expandFilters: "展开",
  collapseFilters: "收起",
  filterDirsSummary: "过滤目录（{enabled} / {total} 启用）",
  addFilterPlaceholder: "添加过滤目录（如 node_modules）",
  add: "添加",
  resetDefaults: "恢复默认",
  remove: "删除",

  // 结果表格
  emptyText: "暂无结果，选择位置后开始搜索",
  colType: "类型",
  colName: "名称",
  colPath: "路径",
  colSize: "大小",
  colModified: "修改时间",
  colActions: "操作",
  typeDirectory: "目录",
  typeFile: "文件",
  openLocation: "打开位置",

  // 提示消息
  bridgeUnavailable: "宿主桥接不可用",
  needKeyword: "请输入搜索关键字",
  needLocation: "请选择至少一个搜索位置",
  pickFolderFailed: "选择文件夹失败：{msg}",
  searchFailed: "搜索失败：{msg}",
  openFailed: "打开失败：{msg}",
  foundCount: "已找到 {count} 项",
  searchingIn: "正在搜索：{path}",
  searchDoneCount: "搜索完成，共找到 {count} 个文件",
  searchDone: "搜索完成",
  /** 任务注册名：关闭标签页前的确认框里展示 */
  taskSearching: "文件搜索进行中",
  loadDrivesFailed: "加载驱动器失败：{msg}",

  // 远程库错误（不用共享层 describeDataError，它写死了中文）
  dbNotConfigured: "数据库未配置 —— {msg}",
  unknownTable: "数据表未登记 —— {msg}",
  loadFilterDirsFailed: "加载过滤目录失败：{msg}",
  addFilterDirFailed: "添加过滤目录失败：{msg}",
  removeFilterDirFailed: "删除过滤目录失败：{msg}",
  updateFilterDirFailed: "更新过滤目录失败：{msg}",
  resetFilterDirsFailed: "恢复默认过滤目录失败：{msg}",
  filterDirsRestored: "已恢复默认过滤目录",
} as const

const en: PageMessages<typeof zh> = {
  searchPlaceholder: "Search keyword (e.g. python / *.txt)",
  exact: "Exact",
  fuzzy: "Fuzzy",
  startSearch: "Start search",
  stopSearch: "Stop search",

  searchLocation: "Search locations:",
  customPathPlaceholder: "Or a custom path",
  browse: "Browse",

  expandFilters: "Expand",
  collapseFilters: "Collapse",
  filterDirsSummary: "Filter directories ({enabled} / {total} enabled)",
  addFilterPlaceholder: "Add a filter directory (e.g. node_modules)",
  add: "Add",
  resetDefaults: "Restore defaults",
  remove: "Remove",

  emptyText: "No results yet — pick a location and start searching",
  colType: "Type",
  colName: "Name",
  colPath: "Path",
  colSize: "Size",
  colModified: "Modified",
  colActions: "Actions",
  typeDirectory: "Directory",
  typeFile: "File",
  openLocation: "Open location",

  bridgeUnavailable: "The host bridge is unavailable",
  needKeyword: "Enter a search keyword",
  needLocation: "Select at least one search location",
  pickFolderFailed: "Failed to pick a folder: {msg}",
  searchFailed: "Search failed: {msg}",
  openFailed: "Failed to open: {msg}",
  foundCount: "{count} items found so far",
  searchingIn: "Searching: {path}",
  searchDoneCount: "Search finished, {count} files found",
  searchDone: "Search finished",
  /** Task label shown in the close-confirmation dialog */
  taskSearching: "File search in progress",
  loadDrivesFailed: "Failed to load drives: {msg}",

  dbNotConfigured: "The database is not configured — {msg}",
  unknownTable: "The data table is not registered — {msg}",
  loadFilterDirsFailed: "Failed to load filter directories: {msg}",
  addFilterDirFailed: "Failed to add a filter directory: {msg}",
  removeFilterDirFailed: "Failed to remove a filter directory: {msg}",
  updateFilterDirFailed: "Failed to update a filter directory: {msg}",
  resetFilterDirsFailed: "Failed to restore the default filter directories: {msg}",
  filterDirsRestored: "The default filter directories have been restored",
}

export default { zh, en }
