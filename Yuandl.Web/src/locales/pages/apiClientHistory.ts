/**
 * apiClient 页「请求历史面板」（ApiHistoryPanel）的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 历史条目里的 URL / 方法 / 状态码是**数据**（用户自己发过的请求），不翻译；
 * - 时间戳格式化（`2024-01-02 03:04:05`）是**数据**，不翻译。
 */

import type { PageMessages } from '../catalog-types/types'

const zh = {
  placeholderFilter: "筛选 URL / 方法 / 状态码",
  chkOnlyFailures: "只看失败",
  statsTotal: "共 {total} 条",
  statsFailed: "，失败 ",
  statsLimit: "（上限 {limit} 条）",
  btnClear: "清空",
  emptyHistory: "本集合还没有请求历史",
  emptyFiltered: "没有匹配的历史",
  titleRemoveOne: "删除这一条",
  btnRemove: "删除",
  confirmTitle: "友情提示",
  confirmOk: "确定清空",
  confirmCancel: "取消",
  confirmClearBody: "清空本集合的全部 {count} 条请求历史？",
} as const

const en: PageMessages<typeof zh> = {
  placeholderFilter: "Filter by URL / method / status code",
  chkOnlyFailures: "Failures only",
  statsTotal: "{total} in total",
  statsFailed: ", failed ",
  statsLimit: "(limit {limit})",
  btnClear: "Clear",
  emptyHistory: "This collection has no request history yet",
  emptyFiltered: "No matching history",
  titleRemoveOne: "Delete this entry",
  btnRemove: "Delete",
  confirmTitle: "Friendly reminder",
  confirmOk: "Clear",
  confirmCancel: "Cancel",
  confirmClearBody: "Clear all {count} request history entries of this collection?",
}

export default { zh, en }
