/**
 * color 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 界面文案（按钮 / 表头 / 提示）在本文件；
 * - **颜色名**（爱丽丝蓝 / AliceBlue）不是词条 —— 它是颜色本身的数据，
 *   由 `utils/color.ts` 的 `DataColor` 同时携带中文名与 WPF 名，
 *   视图按当前语言挑一个显示（见 `colorNameOf`）。
 * - 导出文件（TXT / JSON）的字段名**不随语言变** —— 它是数据格式，不是界面文案。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  addFavorite: "加入收藏",
  removeFavorite: "取消收藏",
  favoritesTitle: "收藏颜色",
  exportMenu: "导出 ▾",
  exportTxt: "导出为 TXT",
  exportJson: "导出为 JSON",
  noFavorites: "暂无收藏",
  noFavoritesToExport: "暂无收藏颜色",
  /** 收藏色块的悬浮提示 */
  favSwatchTitle: "{name} {value}（右键删除）",
  labelColor: "颜色",
  labelColorName: "颜色名称",
  /**
   * 颜色名那一栏的表头。
   * 🔴 两种语言下这一栏显示的**不是同一种名** —— 中文态显示中文名，英文态显示 WPF 名。
   */
  labelName: "中文名称",
  labelContrast: "反差色",
  searchPlaceholder: "请输入颜色名称或颜色值",
  totalCount: "共 {count} 种颜色",
  copied: "已复制 {label}",
  copyFailed: "复制失败：{msg}",
  bridgeUnavailable: "宿主桥接不可用",
  loadFavoritesFailed: "加载收藏颜色失败：{msg}",
  addFavoriteFailed: "加入收藏失败：{msg}",
  removeFavoriteFailed: "取消收藏失败：{msg}",
  dbNotConfigured: "数据库未配置 —— {msg}",
  unknownTable: "数据表未登记 —— {msg}",
} as const

const en: PageMessages<typeof zh> = {
  addFavorite: "Add to favorites",
  removeFavorite: "Remove from favorites",
  favoritesTitle: "Favorite colors",
  exportMenu: "Export ▾",
  exportTxt: "Export as TXT",
  exportJson: "Export as JSON",
  noFavorites: "No favorites yet",
  noFavoritesToExport: "No favorite colors to export",
  favSwatchTitle: "{name} {value} (right-click to remove)",
  labelColor: "Color",
  labelColorName: "Color name",
  labelName: "WPF name",
  labelContrast: "Contrast color",
  searchPlaceholder: "Enter a color name or value",
  totalCount: "{count} colors in total",
  copied: "Copied {label}",
  copyFailed: "Copy failed: {msg}",
  bridgeUnavailable: "Host bridge is unavailable",
  loadFavoritesFailed: "Failed to load favorite colors: {msg}",
  addFavoriteFailed: "Failed to add to favorites: {msg}",
  removeFavoriteFailed: "Failed to remove from favorites: {msg}",
  dbNotConfigured: "Database is not configured — {msg}",
  unknownTable: "Table is not registered — {msg}",
}

export default { zh, en }
