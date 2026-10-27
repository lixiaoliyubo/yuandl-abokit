/**
 * gzipCodec 页的词条（中文 / English 成对）。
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
  mode: "模式",
  compress: "压缩",
  decompress: "解压缩",
  outputIsBase64: "输出为 GZip 字节的 Base64",
  resultToInput: "结果 → 输入",
  clear: "清空",
  plainText: "原文",
  base64Data: "Base64（GZip 数据）",
  charCount: "{count} 字符",
  paste: "粘贴",
  openFile: "打开文件",
  inputPlaceholderCompress: "输入待压缩的文本",
  inputPlaceholderDecompress: "粘贴 GZip 数据的 Base64",
  decompressResult: "解压结果",
  outputPlaceholder: "结果显示在这里",
  ratioCompress: "压缩率",
  ratioDecompress: "体积变化",
  copy: "复制",
  copied: "已复制",
  copyFailed: "复制失败：{msg}",
  pasteFailed: "粘贴失败：{msg}",
  notInHost: "当前不在宿主中，无法调用原生文件对话框",
  pickTitle: "选择文件",
  /** filter 的每一段都是「描述|通配符」，拆开存，页面用 `|` 拼接 */
  pickFilterAll: "所有文件 (*.*)",
  pickFilterAllPattern: "*.*",
  pickFilterText: "文本文件 (*.txt)",
  pickFilterTextPattern: "*.txt",
  pickFilterJson: "JSON 文件 (*.json)",
  pickFilterJsonPattern: "*.json",
  readOk: "已读取 {path}",
  readFailed: "读取失败：{msg}",
  invalidGzip: "不是合法的 GZip 数据",
} as const

const en: PageMessages<typeof zh> = {
  mode: "Mode",
  compress: "Compress",
  decompress: "Decompress",
  outputIsBase64: "The output is the Base64 of the GZip bytes",
  resultToInput: "Result → Input",
  clear: "Clear",
  plainText: "Plain text",
  base64Data: "Base64 (GZip data)",
  charCount: "{count} chars",
  paste: "Paste",
  openFile: "Open file",
  inputPlaceholderCompress: "Text to compress",
  inputPlaceholderDecompress: "Paste the Base64 of GZip data",
  decompressResult: "Decompressed result",
  outputPlaceholder: "The result shows up here",
  ratioCompress: "Compression ratio",
  ratioDecompress: "Size change",
  copy: "Copy",
  copied: "Copied",
  copyFailed: "Copy failed: {msg}",
  pasteFailed: "Paste failed: {msg}",
  notInHost: "Not running inside the host, so the native file dialog is unavailable",
  pickTitle: "Select file",
  pickFilterAll: "All files (*.*)",
  pickFilterAllPattern: "*.*",
  pickFilterText: "Text files (*.txt)",
  pickFilterTextPattern: "*.txt",
  pickFilterJson: "JSON files (*.json)",
  pickFilterJsonPattern: "*.json",
  readOk: "Read {path}",
  readFailed: "Failed to read: {msg}",
  invalidGzip: "Not valid GZip data",
}

export default { zh, en }
