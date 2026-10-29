/**
 * mediaQuery 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 * 说明：断点方案名（Tailwind / Bootstrap）、尺寸数值、生成的 CSS 是数据（不翻译）；
 *      标签、说明、模式名要翻译。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  scheme: "断点方案",
  schemeTailwind: "Tailwind",
  schemeBootstrap: "Bootstrap 5",
  schemeElement: "Element Plus",
  schemeCustom: "自定义",
  breakpoints: "断点表",
  colName: "名称",
  colMin: "最小宽度 (px)",
  add: "添加断点",
  remove: "删除",
  reset: "恢复默认",
  mode: "输出方式",
  modeMobileFirst: "移动优先（min-width）",
  modeDesktopFirst: "桌面优先（max-width）",
  modeRange: "区间（min + max）",
  unit: "单位",
  cssTitle: "媒体查询片段",
  scssTitle: "SCSS 断点变量与 mixin",
  copy: "复制",
  copied: "已复制",
  previewTitle: "断点尺",
  activeRange: "当前宽度 {width}px 命中：{range}",
  noActiveRange: "小于最小断点，命中基础样式",
  dragHint: "拖动滑块模拟视口宽度，观察命中的断点区间",
  tip: "移动优先更适合现代项目：基础样式写给最小屏，断点里只写增量覆盖；桌面优先适合存量项目改造。区间写法用于「只在平板尺寸生效」这类精确控制。",
  cannotRemove: "断点表至少保留一项",
  invalidNumber: "最小宽度需为大于 0 的整数",
}

const en: PageMessages<typeof zh> = {
  scheme: "Breakpoint scheme",
  schemeTailwind: "Tailwind",
  schemeBootstrap: "Bootstrap 5",
  schemeElement: "Element Plus",
  schemeCustom: "Custom",
  breakpoints: "Breakpoints",
  colName: "Name",
  colMin: "Min width (px)",
  add: "Add breakpoint",
  remove: "Remove",
  reset: "Restore defaults",
  mode: "Output mode",
  modeMobileFirst: "Mobile first (min-width)",
  modeDesktopFirst: "Desktop first (max-width)",
  modeRange: "Range (min + max)",
  unit: "Unit",
  cssTitle: "Media query snippet",
  scssTitle: "SCSS breakpoints and mixin",
  copy: "Copy",
  copied: "Copied",
  previewTitle: "Breakpoint ruler",
  activeRange: "At {width}px the active range is: {range}",
  noActiveRange: "Below the smallest breakpoint — base styles apply",
  dragHint: "Drag the slider to simulate the viewport width and see which range is active",
  tip: "Mobile first suits modern projects: write base styles for the smallest screen and only overrides inside breakpoints. Desktop first fits legacy refactors. Range queries give precise control such as tablet-only rules.",
  cannotRemove: "Keep at least one breakpoint",
  invalidNumber: "Min width must be a positive integer",
}

export default { zh, en }
