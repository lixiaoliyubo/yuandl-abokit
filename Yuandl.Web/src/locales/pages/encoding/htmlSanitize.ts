/**
 * HTML 消毒页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  modeBasic: "基础白名单",
  modeKeepSafe: "保留全部安全标签",
  modeTextOnly: "仅文本",
  keepLinks: "保留链接",
  keepImages: "保留图片",
  stripStyle: "去除 style",
  clear: "清空",
  stats: "移除标签 {tags} · 属性 {attrs} · 危险 URL {urls}",
  rawHtml: "原始 HTML",
  inputPlaceholder: "粘贴富文本 HTML…",
  viewHtml: "安全 HTML",
  viewText: "纯文本",
  viewMarkdown: "Markdown",
  copyResult: "复制结果",
  renderPreview: "渲染预览（已清洗，iframe/脚本已移除）",
  copied: "已复制",
  rules: "清洗规则：\n① 直接删除 script/style/iframe/object/embed/form/svg 等执行与嵌入类标签；\n② 去掉所有 on* 事件属性、srcdoc、formaction；\n③ URL 协议白名单（拒 javascript:/vbscript:/data:，图片 data:image/* 除外）；\n④ 外链自动加 rel=\"noopener noreferrer\"；\n⑤ 解析使用 DOMParser 惰性文档，不加载资源也不执行脚本。",
} as const

const en: PageMessages<typeof zh> = {
  modeBasic: "Basic whitelist",
  modeKeepSafe: "Keep all safe tags",
  modeTextOnly: "Text only",
  keepLinks: "Keep links",
  keepImages: "Keep images",
  stripStyle: "Strip style",
  clear: "Clear",
  stats: "Tags removed {tags} · attributes {attrs} · unsafe URLs {urls}",
  rawHtml: "Original HTML",
  inputPlaceholder: "Paste rich-text HTML…",
  viewHtml: "Safe HTML",
  viewText: "Plain text",
  viewMarkdown: "Markdown",
  copyResult: "Copy result",
  renderPreview: "Rendered preview (sanitized)",
  copied: "Copied",
  rules: "Cleaning rules:\n① Execution and embed tags are removed outright: script / style / iframe / object / embed / form / svg;\n② All on* event attributes, srcdoc and formaction are dropped;\n③ A URL protocol allowlist (javascript: / vbscript: / data: are rejected, except data:image/* for images);\n④ External links automatically get rel=\"noopener noreferrer\";\n⑤ Parsing uses a lazy DOMParser document, which loads no resources and runs no scripts.",
}

export default { zh, en }
