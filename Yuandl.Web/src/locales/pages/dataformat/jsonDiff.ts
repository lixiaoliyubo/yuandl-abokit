/**
 * jsonDiff 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 差异类型标签（新增 / 删除 / 修改 / 类型变化）在 `kinds` 下；
 * - 示例 JSON 的内容是**示例数据**，不翻译；
 * - 键路径、旧值 / 新值预览是**被比较的数据**，不翻译。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  oldVersion: "旧版本",
  newVersion: "新版本",
  invalidJson: "JSON 无效",
  pasteOldPlaceholder: "粘贴旧版本 JSON",
  pasteNewPlaceholder: "粘贴新版本 JSON",
  sample: "示例",
  clear: "清空",
  demoLoaded: "演示数据已加载",
  sameStructure: "两个版本结构一致 🎉",
  diffTitle: "差异（{count} 处）",
  columns: {
    path: "键路径",
    type: "类型",
    oldValue: "旧值",
    newValue: "新值",
  },
  kinds: {
    added: "新增",
    removed: "删除",
    changed: "修改",
    typechanged: "类型变化",
  },
  legend: {
    added: "新增 {count}",
    removed: "删除 {count}",
    changed: "修改 {count}",
    typechanged: "类型变化 {count}",
  },
} as const

const en: PageMessages<typeof zh> = {
  oldVersion: "Old version",
  newVersion: "New version",
  invalidJson: "Invalid JSON",
  pasteOldPlaceholder: "Paste the old JSON",
  pasteNewPlaceholder: "Paste the new JSON",
  sample: "Sample",
  clear: "Clear",
  demoLoaded: "Demo data loaded",
  sameStructure: "Both versions have the same structure 🎉",
  diffTitle: "Differences ({count})",
  columns: {
    path: "Key path",
    type: "Type",
    oldValue: "Old value",
    newValue: "New value",
  },
  kinds: {
    added: "Added",
    removed: "Removed",
    changed: "Changed",
    typechanged: "Type changed",
  },
  legend: {
    added: "Added {count}",
    removed: "Removed {count}",
    changed: "Changed {count}",
    typechanged: "Type changed {count}",
  },
}

export default { zh, en }
