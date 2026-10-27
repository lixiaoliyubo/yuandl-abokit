/**
 * textDiff 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 原生文件对话框的 filter 用 `|` 分隔多个「描述|通配符」，
 *   而 `|` 又是 vue-i18n 的复数分隔符 —— 所以**拆成不含 `|` 的词条**，
 *   由页面用 `join('|')` 拼回去（见 `pickFilter`）。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  view: "视图",
  viewSide: "并排对比",
  viewUnified: "统一 diff",
  onlyDiff: "只看差异",
  ignoreTrailing: "忽略行尾空白",
  ignoreCase: "忽略大小写",
  identical: "完全一致",
  diffCount: "{count} 处差异",
  swap: "左右互换",
  copyDiff: "复制 diff",
  clear: "清空",
  lineCount: "左 {left} 行 / 右 {right} 行",
  degraded: "内容过大，已按整块替换处理（未做行内细化）",
  leftPane: "原文本",
  rightPane: "新文本",
  paste: "粘贴",
  openFile: "打开文件",
  leftPlaceholder: "粘贴原始文本 / 旧版本 / 拖入文件",
  rightPlaceholder: "粘贴新文本 / 新版本 / 拖入文件",
  resultTitle: "差异结果",
  onlyDiffNote: "（只显示差异行）",
  emptyHint: "在上方粘贴两段文本即可对比",
  noDiff: "没有差异",
  copied: "{label} 已复制",
  copyFailed: "复制失败：{msg}",
  pasteFailed: "粘贴失败：{msg}",
  notInHost: "当前不在宿主中，无法调用原生文件对话框",
  pickTitle: "选择文本文件",
  /** filter 的每一段都是「描述|通配符」，拆开存，页面用 `|` 拼接 */
  pickFilterAll: "所有文件 (*.*)",
  pickFilterAllPattern: "*.*",
  readOk: "已读取 {path}",
  readFailed: "读取失败：{msg}",
  dropHint: "松开载入到左侧",
} as const

const en: PageMessages<typeof zh> = {
  view: "View",
  viewSide: "Side by side",
  viewUnified: "Unified diff",
  onlyDiff: "Only differences",
  ignoreTrailing: "Ignore trailing whitespace",
  ignoreCase: "Ignore case",
  identical: "Identical",
  diffCount: "{count} differences",
  swap: "Swap sides",
  copyDiff: "Copy diff",
  clear: "Clear",
  lineCount: "Left {left} lines / Right {right} lines",
  degraded: "The content is too large, so it was handled as one whole-block replacement (no inline refinement)",
  leftPane: "Original text",
  rightPane: "New text",
  paste: "Paste",
  openFile: "Open file",
  leftPlaceholder: "Paste the original text / an old version / drop a file here",
  rightPlaceholder: "Paste the new text / a new version / drop a file here",
  resultTitle: "Diff result",
  onlyDiffNote: "(only the differing lines are shown)",
  emptyHint: "Paste two texts above to compare them",
  noDiff: "No differences",
  copied: "{label} copied",
  copyFailed: "Copy failed: {msg}",
  pasteFailed: "Paste failed: {msg}",
  notInHost: "Not running inside the host, so the native file dialog is unavailable",
  pickTitle: "Select a text file",
  pickFilterAll: "All files (*.*)",
  pickFilterAllPattern: "*.*",
  readOk: "Read {path}",
  readFailed: "Failed to read: {msg}",
  dropHint: "Release to load into the left pane",
}

export default { zh, en }
