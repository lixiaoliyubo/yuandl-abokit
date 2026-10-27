/**
 * colorPicker 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 界面文案（按钮 / 右键菜单 / 提示）在本文件；
 * - **颜色名不入词条** —— 它是颜色本身的数据（中文名 / WPF 名 / hex / RGB），
 *   由 `utils/color.ts` 的 `getColorNameIdentifier` 给出标识符，
 *   视图按当前语言挑一个显示（中文态显示中文名，英文态显示英文分桶名，
 *   见 `utils/colorFormats.ts` 的 `getColorNameFromIdentifierEn`）；
 * - 14 种格式的**标签与数值**（HEX / RGB / HSL…）是技术名词与数据，不翻译；
 * - 导出文件（TXT / JSON）的内容是数据格式，不随界面语言变；
 * - 原生文件对话框的 filter 拆成「描述 + 掩码」两条（见 `pickFilter*`）——
 *   🔴 filter 串里的 `|` 是 vue-i18n 的复数分隔符，词条值里不能直接出现，
 *      否则整条消息会被截断成第一段。正确做法是拆开再在视图里 `join('|')` 拼回去。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  pickColor: "取色",
  openSettings: "打开设置",
  copy: "复制",
  copied: "复制成功",
  copyFailed: "复制失败：{msg}",
  noColors: "还没有颜色",
  delete: "删除",
  export: "导出",
  groupByColor: "按颜色分组",
  groupByFormat: "按格式分组",
  exportOk: "导出成功",
  exportFailed: "导出失败：{msg}",
  saveTitle: "保存所选颜色到",
  pickFilterText: "文本文件 (*.txt)",
  pickFilterJson: "JSON 文件 (*.json)",
  bridgeUnavailable: "宿主桥接不可用，屏幕取色需要桌面宿主",
  pickFailed: "无法开始取色：{msg}",
  selectColor: "选择颜色",
  adjustColor: "调整颜色",
  select: "选择",
} as const

const en: PageMessages<typeof zh> = {
  pickColor: "Pick color",
  openSettings: "Open settings",
  copy: "Copy",
  copied: "Copied",
  copyFailed: "Copy failed: {msg}",
  noColors: "No colors yet",
  delete: "Delete",
  export: "Export",
  groupByColor: "Group by color",
  groupByFormat: "Group by format",
  exportOk: "Exported",
  exportFailed: "Export failed: {msg}",
  saveTitle: "Save the selected colors to",
  pickFilterText: "Text files (*.txt)",
  pickFilterJson: "JSON files (*.json)",
  bridgeUnavailable: "The host bridge is unavailable — screen color picking needs the desktop host",
  pickFailed: "Could not start the color picker: {msg}",
  selectColor: "Select color",
  adjustColor: "Adjust color",
  select: "Select",
}

export default { zh, en }
