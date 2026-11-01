/**
 * xmlFormat 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 界面文案（按钮 / 表头 / 提示）在本文件；
 * - XML 解析器的报错原文、示例 XML、文件路径是**被展示的数据**，不翻译、不入词条；
 * - 原生文件对话框的 filter 拆成「描述 + 掩码」两条（见 `pickFilter*`）——
 *   🔴 filter 串里的 `|` 是 vue-i18n 的复数分隔符，词条值里不能直接出现，
 *      否则整条消息会被截断成第一段（`所有文件 (*.*)|*.*` 会变成 `所有文件 (*.*)`）。
 *      正确做法是拆开再在视图里用 `join('|')` 拼回去。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  labelIndent: "缩进",
  indentTwo: "2 空格",
  indentFour: "4 空格",
  indentTab: "Tab",
  indentMinified: "不缩进",
  attributeNewLine: "属性换行",
  paste: "粘贴",
  openFile: "打开文件",
  copyResult: "复制结果",
  resultToInput: "结果 → 输入",
  clear: "清空",
  paneInput: "输入",
  paneResult: "格式化结果",
  charCount: "{count} 字符",
  inputPlaceholder: "粘贴 XML，例如 ＜root＞＜item id=\"1\"＞值＜/item＞＜/root＞",
  resultPlaceholder: "格式化结果会显示在这里",
  parseErrorTitle: "XML 解析失败",
  copied: "已复制",
  copyFailed: "复制失败：{msg}",
  pasteFailed: "粘贴失败：{msg}",
  notInHost: "当前不在宿主中，无法调用原生文件对话框",
  pickTitle: "选择 XML 文件",
  pickFilterXml: "XML 文件 (*.xml;*.xsd;*.xsl;*.svg;*.config)",
  pickFilterAll: "所有文件 (*.*)",
  readOk: "已读取 {path}",
  readFailed: "读取失败：{msg}",
} as const

const en: PageMessages<typeof zh> = {
  labelIndent: "Indent",
  indentTwo: "2 spaces",
  indentFour: "4 spaces",
  indentTab: "Tab",
  indentMinified: "Minified",
  attributeNewLine: "One attribute per line",
  paste: "Paste",
  openFile: "Open file",
  copyResult: "Copy result",
  resultToInput: "Result → Input",
  clear: "Clear",
  paneInput: "Input",
  paneResult: "Formatted result",
  charCount: "{count} chars",
  inputPlaceholder: "Paste XML, e.g. ＜root＞＜item id=\"1\"＞value＜/item＞＜/root＞",
  resultPlaceholder: "The formatted result shows up here",
  parseErrorTitle: "XML parse failed",
  copied: "Copied",
  copyFailed: "Copy failed: {msg}",
  pasteFailed: "Paste failed: {msg}",
  notInHost: "Not running inside the host, so the native file dialog is unavailable",
  pickTitle: "Select an XML file",
  pickFilterXml: "XML files (*.xml;*.xsd;*.xsl;*.svg;*.config)",
  pickFilterAll: "All files (*.*)",
  readOk: "Read {path}",
  readFailed: "Failed to read: {msg}",
}

export default { zh, en }
