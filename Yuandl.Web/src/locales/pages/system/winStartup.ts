/**
 * winStartup 页的词条（中文 / English 成对）。
 *
 * 🔴 与其它页面一样：两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 * 🔴 **文件对话框 filter 的竖线**：`|` 是 vue-i18n 的复数分隔符，
 *    所以 filter 拆成不含 `|` 的若干条词条，由页面用 `join('|')` 拼回去
 *    （见 `WinStartupView.vue` 的 `pickFilter`）。
 */

import type { PageMessages } from "../../catalog-types/types";

const zh = {
  // ---- 工具栏 ----
  addStartup: "添加启动项",
  refresh: "刷新",

  // ---- 表格列 ----
  colIcon: "图标",
  colName: "名称",
  colCommand: "命令",
  colScope: "范围",
  colEnabled: "启用",
  colActions: "操作",
  scopeAllUsers: "所有用户",
  scopeCurrentUser: "当前用户",

  // ---- 行操作菜单 ----
  actionEdit: "编辑",
  actionOpenRegistry: "打开所在注册表",
  actionOpenFileLocation: "打开所在文件位置",
  actionOpenFileProperties: "打开文件属性",
  actionFileDetails: "文件详细信息",
  actionDelete: "删除",

  // ---- 添加 / 编辑对话框 ----
  dialogTitleEdit: "修改启动项",
  namePlaceholder: "启动项名称",
  fieldPath: "程序路径",
  pathPlaceholder: "完整程序路径，如 C:\\path\\app.exe",
  browse: "浏览...",
  fieldArguments: "启动参数",
  argumentsPlaceholder: "可留空，如 -arg1 -arg2",
  scopeHklm: "所有用户（HKLM）",
  cancel: "取消",
  confirm: "确定",
  save: "保存",

  // ---- 详情对话框 ----
  detailsTitle: "启动项详细信息",
  detailFileType: "文件类型",
  detailProductName: "产品名称",
  detailCopyright: "版权",
  detailDescription: "描述",
  detailLanguage: "语言",
  detailSize: "大小",
  detailFileVersion: "文件版本",
  detailProductVersion: "产品版本",
  detailOriginalFilename: "原始文件名",
  detailLocation: "位置",
  detailCreationTime: "创建时间",
  detailLastWriteTime: "修改时间",
  detailLastAccessTime: "访问时间",
  detailReadOnly: "只读",
  yes: "是",
  no: "否",

  // ---- 原生「打开文件」对话框 ----
  pickTitle: "选择启动程序",
  /** filter 的每一段都是「描述|通配符」，拆开存，页面用 `|` 拼接 */
  pickFilterExe: "可执行文件(*.exe)",
  pickFilterExePattern: "*.exe",
  pickFilterDll: "DLL文件(*.dll)",
  pickFilterDllPattern: "*.dll",
  pickFilterBatch: "批处理文件(*.bat;*.cmd)",
  pickFilterBatchPattern: "*.bat;*.cmd",
  pickFilterLink: "快捷方式(*.lnk)",
  pickFilterLinkPattern: "*.lnk",
  pickFilterAll: "所有文件(*.*)",
  pickFilterAllPattern: "*.*",

  // ---- 提示消息 ----
  refreshFailed: "刷新失败：{msg}",
  pickFailed: "选择文件失败：{msg}",
  needNameAndPath: "请输入名称和程序路径",
  addSucceeded: "启动项「{name}」添加成功",
  editSucceeded: "启动项「{oldName}」已修改为「{newName}」",
  addFailed: "添加失败：{msg}",
  editFailed: "修改失败：{msg}",
  deleteConfirm: "确定删除启动项「{name}」？",
  deleteConfirmTitle: "删除确认",
  deleteSucceeded: "启动项「{name}」删除成功",
  deleteFailed: "删除失败：{msg}",
  toggleFailed: "设置失败：{msg}",
  registryOpened: "已打开注册表并定位到该项",
  openRegistryFailed: "打开注册表失败：{msg}",
  openLocationFailed: "打开文件位置失败：{msg}",
  comFallback: "无法通过 COM 打开属性窗口，已改用资源管理器定位该文件",
  openPropertiesFailed: "打开文件属性失败：{msg}",
  readDetailsFailed: "读取文件详细信息失败：{msg}",
  /** 文件类型（宿主只回受控标识：exe/dll/lnk/bat/扩展名/unknown） */
  fileType: {
    exe: "应用程序（.exe）",
    dll: "动态链接库（.dll）",
    lnk: "快捷方式（.lnk）",
    bat: "批处理文件",
    unknown: "未知文件类型",
    generic: "{ext} 文件",
  },
} as const;

const en: PageMessages<typeof zh> = {
  addStartup: "Add startup item",
  refresh: "Refresh",

  colIcon: "Icon",
  colName: "Name",
  colCommand: "Command",
  colScope: "Scope",
  colEnabled: "Enabled",
  colActions: "Actions",
  scopeAllUsers: "All users",
  scopeCurrentUser: "Current user",

  actionEdit: "Edit",
  actionOpenRegistry: "Open registry location",
  actionOpenFileLocation: "Open file location",
  actionOpenFileProperties: "Open file properties",
  actionFileDetails: "File details",
  actionDelete: "Delete",

  dialogTitleEdit: "Edit startup item",
  namePlaceholder: "Startup item name",
  fieldPath: "Program path",
  pathPlaceholder: "Full program path, e.g. C:\\path\\app.exe",
  browse: "Browse...",
  fieldArguments: "Arguments",
  argumentsPlaceholder: "May be left empty, e.g. -arg1 -arg2",
  scopeHklm: "All users (HKLM)",
  cancel: "Cancel",
  confirm: "OK",
  save: "Save",

  detailsTitle: "Startup item details",
  detailFileType: "File type",
  detailProductName: "Product name",
  detailCopyright: "Copyright",
  detailDescription: "Description",
  detailLanguage: "Language",
  detailSize: "Size",
  detailFileVersion: "File version",
  detailProductVersion: "Product version",
  detailOriginalFilename: "Original file name",
  detailLocation: "Location",
  detailCreationTime: "Created",
  detailLastWriteTime: "Modified",
  detailLastAccessTime: "Accessed",
  detailReadOnly: "Read-only",
  yes: "Yes",
  no: "No",

  pickTitle: "Select the startup program",
  pickFilterExe: "Executable files (*.exe)",
  pickFilterExePattern: "*.exe",
  pickFilterDll: "DLL files (*.dll)",
  pickFilterDllPattern: "*.dll",
  pickFilterBatch: "Batch files (*.bat;*.cmd)",
  pickFilterBatchPattern: "*.bat;*.cmd",
  pickFilterLink: "Shortcuts (*.lnk)",
  pickFilterLinkPattern: "*.lnk",
  pickFilterAll: "All files (*.*)",
  pickFilterAllPattern: "*.*",

  refreshFailed: "Refresh failed: {msg}",
  pickFailed: "Failed to select a file: {msg}",
  needNameAndPath: "Enter both a name and a program path",
  addSucceeded: "Startup item {name} was added",
  editSucceeded: "Startup item {oldName} was changed to {newName}",
  addFailed: "Failed to add: {msg}",
  editFailed: "Failed to edit: {msg}",
  deleteConfirm: "Delete the startup item {name}?",
  deleteConfirmTitle: "Confirm deletion",
  deleteSucceeded: "Startup item {name} was deleted",
  deleteFailed: "Failed to delete: {msg}",
  toggleFailed: "Failed to update: {msg}",
  registryOpened: "The registry was opened and the item was located",
  openRegistryFailed: "Failed to open the registry: {msg}",
  openLocationFailed: "Failed to open the file location: {msg}",
  comFallback:
    "The properties window could not be opened through COM — the file was located in Explorer instead",
  openPropertiesFailed: "Failed to open the file properties: {msg}",
  readDetailsFailed: "Failed to read the file details: {msg}",
  fileType: {
    exe: "Application (.exe)",
    dll: "Dynamic-link library (.dll)",
    lnk: "Shortcut (.lnk)",
    bat: "Batch file",
    unknown: "Unknown file type",
    generic: "{ext} file",
  },
};

export default { zh, en };

