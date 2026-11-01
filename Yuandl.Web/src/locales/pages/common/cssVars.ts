/**
 * cssVars 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 界面文案（标题 / 按钮 / 提示）在本文件；
 * - 变量名（`--el-color-primary`）、变量值（`#409eff`）是**被展示的数据**，
 *   随主题实时解析，不翻译、不入词条。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  title: "CSS 变量管理",
  hint: "读取本应用当前主题下生效的全部 --el-* / --ydl-* 变量，点击任意行复制声明",
  reload: "重新读取",
  reloaded: "已刷新，共 {count} 个",
  filterPlaceholder: "按名称或值过滤（如 primary、14px、border）…",
  copyElGroup: "复制 --el- 组",
  copyYdGroup: "复制 --ydl- 组",
  totalCount: "共 {count} 个（el {el} / yd {yd}）",
  groupYd: "应用设计令牌 --ydl-*",
  groupEl: "Element Plus --el-*",
  noMatch: "无匹配",
  tip: "切换主题后再点「重新读取」即可拿到另一套主题的解析值；值随主题实时解析，与 DevTools 里看到的一致。",
  copiedOne: "已复制 {name}",
  copiedGroupEl: "已复制 {count} 个 Element Plus 变量",
  copiedGroupYd: "已复制 {count} 个设计令牌变量",
} as const

const en: PageMessages<typeof zh> = {
  title: "CSS variable manager",
  hint: "Reads every --el-* / --ydl-* variable in effect under the current theme; click any row to copy its declaration",
  reload: "Reload",
  reloaded: "Reloaded, {count} in total",
  filterPlaceholder: "Filter by name or value (e.g. primary, 14px, border)…",
  copyElGroup: "Copy --el- group",
  copyYdGroup: "Copy --ydl- group",
  totalCount: "{count} in total (el {el} / yd {yd})",
  groupYd: "App design tokens --ydl-*",
  groupEl: "Element Plus --el-*",
  noMatch: "No matches",
  tip: "Switch the theme and click “Reload” to get the other theme's resolved values; values resolve live and match what you see in DevTools.",
  copiedOne: "Copied {name}",
  copiedGroupEl: "Copied {count} Element Plus variables",
  copiedGroupYd: "Copied {count} design token variables",
}

export default { zh, en }
