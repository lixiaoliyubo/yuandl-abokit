/**
 * Tailwind ↔ CSS 互转页（TailwindView）词条（中文 / English 成对）。
 *
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 生成的 CSS / 类名是**数据**，不进词条；
 * - 分组名（layout / spacing …）与 Tailwind 工具名一样属于术语，页面内映射成
 *   简短英文标签，不翻译（Tailwind 用户认的就是这些词）；
 * - 未识别类名、未转换声明都原样展示，不做二次加工。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  toCss: '类名 → CSS',
  toClasses: 'CSS → 类名',
  inputClass: 'Tailwind 类名',
  inputCss: 'CSS 声明',
  outputCss: 'CSS 声明块',
  outputClasses: 'Tailwind 类名',
  classPlaceholder: '粘贴一整串类名，例如 flex items-center p-4',
  cssPlaceholder: '粘贴 CSS 声明或整段样式表',
  sample: '示例',
  clear: '清空',
  copy: '复制',
  copied: '已复制',
  copyFailed: '复制失败：{msg}',
  emptyHint: '在左侧输入后，右侧会实时显示转换结果',
  unknownTitle: '未识别的类名（{count}）',
  unknownHint: '不在内置映射表内：插件类、自定义主题、或本页尚未覆盖的工具类，请手写对应声明',
  unmatchedTitle: '未转换的声明（{count}）',
  unmatchedHint:
    '没有完全等价的类名。为免布局走样，这里不做近似猜测 —— 请保留原声明，或自行改用任意值语法',
  formatGrouped: '分组输出',
  formatSingle: '单行输出',
  groupLayout: '布局',
  groupFlexGrid: '弹性 / 网格',
  groupSpacing: '间距',
  groupSizing: '尺寸',
  groupTypography: '排版',
  groupBackgroundBorder: '背景 / 边框',
  groupEffects: '效果',
  groupOther: '其它',
  noteTitle: '说明',
  noteArbitrary: '支持任意值语法，如 w-[13px]、px-[2.5rem]',
  noteVariant: '支持 hover: / focus: / md: / lg: 等变体前缀，输出为 SCSS 嵌套写法',
  noteReverse: '反向只做等价转换：命中标准档位给标准类，否则用任意值，绝不猜「最接近」',
}

const en: PageMessages<typeof zh> = {
  toCss: 'Classes → CSS',
  toClasses: 'CSS → Classes',
  inputClass: 'Tailwind classes',
  inputCss: 'CSS declarations',
  outputCss: 'CSS block',
  outputClasses: 'Tailwind classes',
  classPlaceholder: 'Paste a class list, e.g. flex items-center p-4',
  cssPlaceholder: 'Paste CSS declarations or a whole stylesheet',
  sample: 'Sample',
  clear: 'Clear',
  copy: 'Copy',
  copied: 'Copied',
  copyFailed: 'Copy failed: {msg}',
  emptyHint: 'Type on the left — the conversion appears here as you type',
  unknownTitle: 'Unrecognized classes ({count})',
  unknownHint: 'Not in the built-in map: plugin utilities, custom themes, or utilities not covered yet',
  unmatchedTitle: 'Unconverted declarations ({count})',
  unmatchedHint:
    'No exactly equivalent class. To avoid changing layout, no nearest-match guessing is done — keep the declaration or use arbitrary-value syntax',
  formatGrouped: 'Grouped',
  formatSingle: 'Single line',
  groupLayout: 'Layout',
  groupFlexGrid: 'Flex / Grid',
  groupSpacing: 'Spacing',
  groupSizing: 'Sizing',
  groupTypography: 'Typography',
  groupBackgroundBorder: 'Background / Border',
  groupEffects: 'Effects',
  groupOther: 'Other',
  noteTitle: 'Notes',
  noteArbitrary: 'Arbitrary values are supported, e.g. w-[13px], px-[2.5rem]',
  noteVariant: 'Variant prefixes such as hover: / focus: / md: / lg: are emitted as nested SCSS',
  noteReverse: 'Reverse mode converts equivalents only: standard class when it matches, arbitrary value otherwise',
}

export default { zh, en }
