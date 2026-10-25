/**
 * cheatSheet 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 🔴 本页的**数据**（状态码含义 / UA 说明 / Content-Type 用途 / MIME 描述）
 *    是静态表，中英两份文案都放在数据源里（`utils/cheatSheet.ts`、`utils/mimeType.ts`），
 *    视图按当前语言二选一渲染 —— 不进词条表。
 */

import type { PageMessages } from '../catalog-types/types'

const zh = {
  tabStatus: "HTTP 状态码",
  tabUa: "User-Agent",
  tabContent: "Content-Type",
  tabMime: "MIME 类型",
  searchPlaceholder: "搜索码值 / 名称 / 说明，例如 401、上传、json、.png",
  count: "{count} 条",
  hint: "单击任意一行即可复制主要字段。",
  emptyStatus: "没有匹配的状态码",
  emptyUa: "没有匹配的 UA",
  emptyContent: "没有匹配的 Content-Type",
  emptyMime: "没有匹配的 MIME 类型",
  tipCopyCode: "点击复制 {code}",
  tipCopyUa: "点击复制完整 UA",
  tipCopyContent: "点击复制 Content-Type",
  tipCopyMime: "点击复制 {mime}",
  labelStatusCode: "状态码 {code}",
  labelUa: "UA",
  labelContent: "Content-Type",
  labelMime: "MIME（{ext}）",
  copied: "{label}已复制",
  copyFailed: "复制失败：{msg}",
} as const

const en: PageMessages<typeof zh> = {
  tabStatus: "HTTP status codes",
  tabUa: "User-Agent",
  tabContent: "Content-Type",
  tabMime: "MIME types",
  searchPlaceholder: "Search by code / name / note, e.g. 401, upload, json, .png",
  count: "{count} items",
  hint: "Click any row to copy its main fields.",
  emptyStatus: "No matching status codes",
  emptyUa: "No matching User-Agents",
  emptyContent: "No matching Content-Types",
  emptyMime: "No matching MIME types",
  tipCopyCode: "Click to copy {code}",
  tipCopyUa: "Click to copy the full User-Agent",
  tipCopyContent: "Click to copy the Content-Type",
  tipCopyMime: "Click to copy {mime}",
  labelStatusCode: "Status code {code}",
  labelUa: "UA",
  labelContent: "Content-Type",
  labelMime: "MIME ({ext})",
  copied: "{label} copied",
  copyFailed: "Copy failed: {msg}",
}

export default { zh, en }
