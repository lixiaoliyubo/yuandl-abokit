/**
 * textReplace 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 */

import type { PageMessages } from "../../catalog-types/types";

const zh = {
  bridgeUnavailable: "宿主桥接不可用",
  pickTitle: "选择文件夹",
  pickFailed: "选择文件夹失败：{msg}",
  needFolder: "请先选择文件夹",
  needText: "请输入要查找或要替换的内容",
  runFailed: "执行失败：{msg}",
  stopFailed: "停止失败：{msg}",
  openFailed: "打开文件失败：{msg}",
  canceled: "已停止：找到 {count} 个文件，耗时 {seconds} 秒",
  done: "执行完成：共找到 {count} 个符合条件的文件，耗时 {seconds} 秒",
  labelFolder: "文件夹路径：",
  pickButton: "选择...",
  start: "立即开始",
  stop: "停止执行",
  labelMatch: "匹配模式：",
  ignoreCase: "忽略大小写",
  singleline: "单行模式",
  multiline: "多行模式",
  compiled: "编辑模式",
  explicitCapture: "分割模式",
  labelCoding: "更改编码：",
  codingPlaceholder: "请选择（默认自动检测）",
  regularCheck: "以正则表达式进行",
  labelOptions: "选项：",
  childCheck: "包括下级文件夹",
  beforeBackup: "替换前备份",
  labelMode: "执行模式：",
  modeSearch: "查找模式",
  modeReplace: "替换模式",
  modeRestore: "还原备份模式",
  labelFileType: "文件类型：",
  beforePlaceholder: "请在这里输入你要查找或替换的内容",
  afterPlaceholder: "替换为（替换模式）",
  processing: "正在处理：{path}",
  matchedFiles: "匹配文件（{count}）",
  elapsed: "耗时 {seconds}s",
  colPath: "文件路径",
  openHint: "双击打开",
  /** 宿主失败回推的模板文案（宿主只回 messageKey + 参数） */
  errors: {
    folderRequired: "请先选择文件夹",
    folderNotExist: "文件夹不存在：{path}",
    textRequired: "请输入要查找或替换的文本",
  },
} as const;

const en: PageMessages<typeof zh> = {
  bridgeUnavailable: "The host bridge is unavailable",
  pickTitle: "Select a folder",
  pickFailed: "Failed to select the folder: {msg}",
  needFolder: "Select a folder first",
  needText: "Enter the text you want to search for or replace",
  runFailed: "Execution failed: {msg}",
  stopFailed: "Failed to stop: {msg}",
  openFailed: "Failed to open the file: {msg}",
  canceled: "Stopped: found {count} files in {seconds} s",
  done: "Finished: found {count} matching files in {seconds} s",
  labelFolder: "Folder path:",
  pickButton: "Select...",
  start: "Start now",
  stop: "Stop",
  labelMatch: "Match mode:",
  ignoreCase: "Ignore case",
  singleline: "Single-line mode",
  multiline: "Multi-line mode",
  compiled: "Edit mode",
  explicitCapture: "Split mode",
  labelCoding: "Change encoding:",
  codingPlaceholder: "Select one (auto-detected by default)",
  regularCheck: "Use regular expressions",
  labelOptions: "Options:",
  childCheck: "Include subfolders",
  beforeBackup: "Back up before replacing",
  labelMode: "Execution mode:",
  modeSearch: "Search mode",
  modeReplace: "Replace mode",
  modeRestore: "Restore backups mode",
  labelFileType: "File types:",
  beforePlaceholder: "Enter the text you want to search for or replace here",
  afterPlaceholder: "Replace with (replace mode)",
  processing: "Processing: {path}",
  matchedFiles: "Matched files ({count})",
  elapsed: "Elapsed {seconds}s",
  colPath: "File path",
  openHint: "Double-click to open",
  /** 宿主失败回推的模板文案（宿主只回 messageKey + 参数） */
  errors: {
    folderRequired: "Select a folder first",
    folderNotExist: "The folder does not exist: {path}",
    textRequired: "Enter the text to find or replace",
  },
};

export default { zh, en };

