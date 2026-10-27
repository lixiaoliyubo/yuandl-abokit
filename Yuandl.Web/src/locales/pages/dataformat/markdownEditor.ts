/**
 * markdownEditor 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 原生文件对话框的 filter 用 `|` 分隔多个「描述|通配符」，而 `|` 是
 *   vue-i18n 的复数分隔符 → filter 拆成不含 `|` 的两条词条，
 *   由页面用 `join('|')` 拼回去（见 `textDiff.ts` / `scaffold.ts`）；
 * - Vditor 自身的 UI 语言（`lang`）随应用语言走，切语言时重建编辑器；
 * - 导出的 HTML 里的 `<title>` / `lang` 也跟着语言走。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {

  title: "Markdown 编辑器",
  modeWysiwyg: "所见即所得",
  modeIr: "即时渲染",
  modeSv: "分屏预览",
  wordCount: "字数：{count}",
  btnCopy: "复制源码",
  btnExportMd: "导出 .md",
  btnExportImage: "导出图片",
  btnExportHtml: "导出 .html",
  dropOverlay: "松开载入 .md / .txt 文件",
  editorPlaceholder: "在此输入 Markdown 内容…",
  initFailedTitle: "编辑器初始化失败",
  initFailedDesc1: "Vditor 的运行时资源（i18n / 图标 / lute 编译器）没有加载成功。若项目刚更新过，请执行一次",
  initFailedDescCmd: "npm run vditor:assets",
  initFailedDesc2: "重新同步本地资源。",
  btnRetry: "重试",
  /** filter 的每一段都是「描述|通配符」，拆开存，页面用 `|` 拼接 */
  filterMdDesc: "Markdown 文件 (*.md)",
  filterMdPattern: "*.md",
  filterPngDesc: "PNG 图片 (*.png)",
  filterPngPattern: "*.png",
  filterHtmlDesc: "HTML 文件 (*.html)",
  filterHtmlPattern: "*.html",
  pickSaveMdTitle: "导出 Markdown",
  pickSaveHtmlTitle: "导出 HTML",
  exportedHtmlTitle: "导出的 Markdown",
  errReadFile: "读取文件失败：{msg}",
  errUnreadable: "无法读取「{name}」的内容，请改用「复制粘贴」载入",
  confirmLoadTitle: "载入文件",
  confirmLoadBody: "载入「{name}」会替换当前内容，是否继续？",
  confirmLoadOk: "替换",
  confirmLoadCancel: "取消",
  msgLoaded: "已载入 {name}",
  infoNothingToCopy: "当前没有内容可复制",
  msgCopied: "已复制 Markdown 源码",
  errCopy: "复制失败",
  infoNothingToExport: "当前没有内容可导出",
  msgExportedMd: "已导出 Markdown 文件",
  msgExportedImage: "已导出图片",
  msgExportedHtml: "已导出 HTML 文件",
  errExport: "导出失败：{msg}",
  errReadImage: "读取图片失败",
  vditorLoadFailed: 'Vditor 运行时资源加载失败（检查 public/vditor/dist 是否存在）',
} as const

const en: PageMessages<typeof zh> = {

  title: "Markdown editor",
  modeWysiwyg: "WYSIWYG",
  modeIr: "Instant rendering",
  modeSv: "Split preview",
  wordCount: "Characters: {count}",
  btnCopy: "Copy the source",
  btnExportMd: "Export .md",
  btnExportImage: "Export an image",
  btnExportHtml: "Export .html",
  dropOverlay: "Drop to load a .md / .txt file",
  editorPlaceholder: "Type your Markdown content here…",
  initFailedTitle: "The editor failed to initialize",
  initFailedDesc1: "The Vditor runtime assets (i18n / icons / lute compiler) did not load. If the project was just updated, run",
  initFailedDescCmd: "npm run vditor:assets",
  initFailedDesc2: "once to sync the local assets again.",
  btnRetry: "Retry",
  filterMdDesc: "Markdown file (*.md)",
  filterMdPattern: "*.md",
  filterPngDesc: "PNG image (*.png)",
  filterPngPattern: "*.png",
  filterHtmlDesc: "HTML file (*.html)",
  filterHtmlPattern: "*.html",
  pickSaveMdTitle: "Export the Markdown",
  pickSaveHtmlTitle: "Export the HTML",
  exportedHtmlTitle: "Exported Markdown",
  errReadFile: "Failed to read the file: {msg}",
  errUnreadable: "The content of “{name}” cannot be read; load it with copy-paste instead",
  confirmLoadTitle: "Load the file",
  confirmLoadBody: "Loading “{name}” replaces the current content. Continue?",
  confirmLoadOk: "Replace",
  confirmLoadCancel: "Cancel",
  msgLoaded: "Loaded {name}",
  infoNothingToCopy: "There is no content to copy",
  msgCopied: "The Markdown source was copied",
  errCopy: "Failed to copy",
  infoNothingToExport: "There is no content to export",
  msgExportedMd: "The Markdown file was exported",
  msgExportedImage: "The image was exported",
  msgExportedHtml: "The HTML file was exported",
  errExport: "Export failed: {msg}",
  errReadImage: "Failed to read the image",
  vditorLoadFailed: 'Failed to load Vditor runtime assets (check whether public/vditor/dist exists)',
}

export default { zh, en }
