/**
 * cssFormat 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 原生文件对话框的 filter 用 `|` 分隔多个「描述|通配符」，
 *   而 `|` 又是 vue-i18n 的复数分隔符 —— 所以**拆成不含 `|` 的词条**，
 *   由页面用 `join('|')` 拼回去（见 `pickFilter*`）。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  removeComments: "删除注释",
  toLowerCase: "属性转小写",
  horizontal: "横向排列",
  format: "格式化",
  pack: "压缩",
  packAdv: "完全压缩",
  copy: "复制",
  resultToInput: "结果 → 输入",
  clear: "清空",
  inputPane: "输入 CSS",
  resultPane: "结果",
  charCount: "{count} 字符",
  sample: "示例",
  paste: "粘贴",
  openFile: "打开文件",
  editorPlaceholder: "粘贴 CSS，选择开关后点击「格式化」/「压缩」/「完全压缩」",
  resultPlaceholder: "结果显示在这里",
  emptyInput: "请输入 CSS 内容",
  formatDone: "格式化完成",
  packDone: "压缩完成",
  packAdvDone: "完全压缩完成",
  processFailed: "处理失败：{msg}",
  copied: "已复制",
  copyFailed: "复制失败：{msg}",
  pasteFailed: "粘贴失败：{msg}",
  notInHost: "当前不在宿主中，无法调用原生文件对话框",
  pickTitle: "选择 CSS 文件",
  /** filter 的每一段都是「描述|通配符」，拆开存，页面用 `|` 拼接 */
  pickFilterCss: "CSS 文件 (*.css)",
  pickFilterCssPattern: "*.css",
  pickFilterAll: "所有文件 (*.*)",
  pickFilterAllPattern: "*.*",
  readOk: "已读取 {path}",
  readFailed: "读取失败：{msg}",
} as const

const en: PageMessages<typeof zh> = {
  removeComments: "Remove comments",
  toLowerCase: "Lowercase properties",
  horizontal: "Horizontal layout",
  format: "Format",
  pack: "Minify",
  packAdv: "Minify (aggressive)",
  copy: "Copy",
  resultToInput: "Result → Input",
  clear: "Clear",
  inputPane: "Input CSS",
  resultPane: "Result",
  charCount: "{count} chars",
  sample: "Sample",
  paste: "Paste",
  openFile: "Open file",
  editorPlaceholder: "Paste CSS, pick the switches, then click Format / Minify / Minify (aggressive)",
  resultPlaceholder: "The result shows up here",
  emptyInput: "Enter some CSS",
  formatDone: "Formatting complete",
  packDone: "Minifying complete",
  packAdvDone: "Aggressive minifying complete",
  processFailed: "Processing failed: {msg}",
  copied: "Copied",
  copyFailed: "Copy failed: {msg}",
  pasteFailed: "Paste failed: {msg}",
  notInHost: "Not running inside the host, so the native file dialog is unavailable",
  pickTitle: "Select CSS file",
  pickFilterCss: "CSS files (*.css)",
  pickFilterCssPattern: "*.css",
  pickFilterAll: "All files (*.*)",
  pickFilterAllPattern: "*.*",
  readOk: "Read {path}",
  readFailed: "Failed to read: {msg}",
}

export default { zh, en }
