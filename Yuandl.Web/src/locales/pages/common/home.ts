/**
 * 首页（HomeView）—— 页面文案
 * ---------------------------------------------------------------------------
 * 命名空间：`home`
 *
 * 🔴 **卡片文案已全部归前端**：宿主只回 `titleKey`（`pages.routeTitles.<key>`）
 *    与热键摘要的 `key + 参数`，卡片标题 / 描述 / 热键摘要都由前端按当前语言渲染
 *    （描述词条见 `pages.homeCardDesc`）。本表覆盖首页自己的 UI 文案：
 *    工具条、分类标签、空状态、快捷键对话框与提示消息。
 */

import type { PageMessages } from "../../catalog-types/types";

const zh = {
  // ---- 工具条 ----
  /** 卡片统计（占位符拼接，英文态不会被拆散） */
  cardStats: "共 {cards} 张卡片 · 已设快捷键 {shortcuts}",
  cardStatsUnmigrated:
    "共 {cards} 张卡片 · 已设快捷键 {shortcuts} · 未迁移 {unmigrated}",
  /** 热键摘要的入口（摘要内容由 key + 参数拼出，见 hotkeysSummary） */
  globalHotkeys: "全局热键",
  /** 卡片热键重建摘要（占位符名与宿主 `NavCardHotkeyStats.Params` 一致） */
  hotkeysSummary:
    "卡片热键：注册 {registered}，未设快捷键 {notSet}，页面未迁移 {notMigrated}，组合无效 {badCombo}，被占用 {blocked}",
  /** 卡片库不可用时的热键摘要 */
  hotkeysUnavailable: "卡片库不可用，卡片热键未注册（{error}）",
  refresh: "刷新",

  // ---- 分类筛选 chips ----
  categoryAll: "全部",
  categoryDev: "开发",
  categoryNetwork: "网络",
  categoryUtility: "工具",
  categorySystem: "系统",
  categoryMedia: "自媒体",
  categoryCommon: "常用",

  // ---- 卡片墙 ----
  /** 加载失败时的目标库说明（库名来自宿主） */
  dbTarget: "目标库：{db}",
  /** 空状态：整个卡片墙为空（说清「为什么空 + 下一步」） */
  emptyAll: "还没有收藏任何工具。在任意页面点右上角的星标即可加入收藏。",
  /** 空状态：当前分类筛选下为空 */
  emptyFiltered: "当前分类下还没有收藏的工具",
  /** 空状态操作：清空分类筛选 */
  showAll: "显示全部",
  /** 未迁移卡片的后缀（接在宿主给的描述后面） */
  notMigratedSuffix: "（该页尚未迁移）",
  /** 卡片右下角徽标 */
  notMigratedBadge: "未迁移",

  // ---- 快捷键设置对话框 ----
  activateShortcut: "激活快捷键",
  dialogHint: "按组合键可更改此快捷方式",
  waitingKeys: "等待按键…",
  invalidShortcut: "无效快捷键",
  /** 🔴 键数不足下限（两个键的组合，如 Ctrl+F）—— 用户明确要求拦截 */
  tooFewKeys:
    "至少需要三个键（如 Ctrl+Shift+F）：两个键的组合（如 Ctrl+F）几乎必然与系统或软件的快捷键冲突",
  altGrWarning: "Alt Gr 可能干扰快捷键",
  dialogTip:
    "快捷键需以 Windows 键、Ctrl、Alt 或 Shift 开头，且至少三个键（如 Ctrl+Shift+F）。",
  /** 目标卡片（卡片名来自宿主） */
  dialogTarget: "目标：{title}",
  /** 目标卡片下的快捷键原文（内容来自宿主；括号按各自语言的习惯） */
  dialogTargetDetail: "（{text}）",
  reset: "重置",
  cancel: "取消",
  save: "保存",

  // ---- 快捷键：系统保留组合 ----
  /** 系统级保留组合（不能占用） */
  systemReserved: "该快捷键被系统占用",
  /** 该组合已被别的程序注册（真值探测的结果） */
  shortcutOccupied: "该快捷键已被其他程序占用",
  /** 键鼠录制进行中：全局钩子那条通道的按键不参与快捷键设置 */
  globalHookActive: "键鼠录制进行中，全局钩子捕获的按键不参与快捷键设置",

  // ---- 提示消息 ----
  loadErrorHost: "宿主桥接不可用（请从应用内打开本页）",
  /** 卡片未迁移（卡片名来自宿主） */
  cardNotMigrated: "「{title}」尚未迁移到新工程",
  hostUnavailable: "宿主桥接不可用",
  parseFailed: "解析按键失败：{msg}",
  shortcutSaved: "快捷键设置已保存",
  shortcutDuplicate: "快捷键设置重复",
  saveFailed: "保存失败：{msg}",
} as const;

const en: PageMessages<typeof zh> = {
  cardStats: "{cards} cards in total · {shortcuts} with a shortcut",
  cardStatsUnmigrated:
    "{cards} cards in total · {shortcuts} with a shortcut · {unmigrated} not migrated yet",
  globalHotkeys: "Global hotkeys",
  hotkeysSummary:
    "Card hotkeys: {registered} registered, {notSet} without a shortcut, {notMigrated} on unmigrated pages, {badCombo} invalid, {blocked} taken",
  hotkeysUnavailable:
    "The card database is unavailable, so card hotkeys are not registered ({error})",
  refresh: "Refresh",

  categoryAll: "All",
  categoryDev: "Development",
  categoryNetwork: "Network",
  categoryUtility: "Utilities",
  categorySystem: "System",
  categoryMedia: "Media",
  categoryCommon: "Common",

  dbTarget: "Target database: {db}",
  emptyAll:
    "No tools saved yet. Click the star in the top-right of any page to add one.",
  emptyFiltered: "No saved tools in this category",
  showAll: "Show all",
  notMigratedSuffix: " (this page has not been migrated yet)",
  notMigratedBadge: "Not migrated",

  activateShortcut: "Assign shortcut",
  dialogHint: "Press a key combination to change this shortcut",
  waitingKeys: "Waiting for a key…",
  invalidShortcut: "Invalid shortcut",
  tooFewKeys:
    "Use at least three keys (e.g. Ctrl+Shift+F) — two-key combos like Ctrl+F almost always clash with system or app shortcuts",
  altGrWarning: "Alt Gr may interfere with shortcuts",
  dialogTip:
    "Shortcuts must start with the Windows key, Ctrl, Alt or Shift, and use at least three keys (e.g. Ctrl+Shift+F).",
  dialogTarget: "Target: {title}",
  dialogTargetDetail: "({text})",
  reset: "Reset",
  cancel: "Cancel",
  save: "Save",

  systemReserved: "This shortcut is reserved by the system",
  shortcutOccupied: "This shortcut is already taken by another program",
  globalHookActive:
    "Key and mouse recording is running — keys captured by the global hook are not used for shortcuts",

  loadErrorHost:
    "The host bridge is unavailable (open this page from inside the app)",
  cardNotMigrated: "{title} has not been migrated to the new project yet",
  hostUnavailable: "The host bridge is unavailable",
  parseFailed: "Failed to parse the key press: {msg}",
  shortcutSaved: "Shortcut saved",
  shortcutDuplicate: "This shortcut is already in use",
  saveFailed: "Failed to save: {msg}",
};

export default { zh, en };

