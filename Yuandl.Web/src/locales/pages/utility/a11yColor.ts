/**
 * a11yColor 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 * 说明：WCAG 等级（AA / AAA）、对比度数值是标准术语与数据，不翻译；
 *      解释性文字与状态标签要翻译。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  foreground: "前景色（文字）",
  background: "背景色",
  swap: "交换",
  ratio: "对比度",
  ratioUnit: "{ratio}:1",
  normalText: "普通文本",
  largeText: "大号文本（18pt 或 14pt 加粗）",
  uiComponent: "界面组件与图形",
  levelAA: "AA",
  levelAAA: "AAA",
  pass: "通过",
  fail: "不通过",
  previewTitle: "实际观感",
  sampleTitle: "标题文字 Heading",
  sampleBody: "正文示例：这段文字用于判断当前配色在真实排版下是否清晰可读，包含数字 12345 与标点。",
  sampleLarge: "大号文字 24px",
  disabledHint: "说明：装饰性文字、停用态控件、纯 logo 不受对比度要求约束。",
  cvdTitle: "色觉模拟",
  cvdSample: "Aa 文字",
  cvdNone: "正常",
  cvdProtanopia: "红色盲",
  cvdDeuteranopia: "绿色盲",
  cvdTritanopia: "蓝色盲",
  suggestTitle: "达标建议",
  suggestOk: "当前配色已达 AA，无需调整。",
  suggestAction: "把前景色调到 {color} 可达 AA（对比度 {ratio}:1）",
  apply: "应用建议色",
  suggestFail: "在当前背景上无论怎么调亮度都难以达到 AA，建议更换背景色。",
  copy: "复制",
  copied: "已复制",
  tip: "对比度按 WCAG 2.1 相对亮度公式计算：先把 sRGB 分量线性化，再按 0.2126R + 0.7152G + 0.0722B 加权。半透明色需先与背景合成后再计算。",
  thresholdTitle: "判定阈值",
  thresholdAA: "AA：普通文本 4.5、大号文本 3.0",
  thresholdAAA: "AAA：普通文本 7.0、大号文本 4.5",
  thresholdUI: "界面组件/图形：3.0",
}

const en: PageMessages<typeof zh> = {
  foreground: "Foreground (text)",
  background: "Background",
  swap: "Swap",
  ratio: "Contrast",
  ratioUnit: "{ratio}:1",
  normalText: "Normal text",
  largeText: "Large text (18pt or 14pt bold)",
  uiComponent: "UI components & graphics",
  levelAA: "AA",
  levelAAA: "AAA",
  pass: "Pass",
  fail: "Fail",
  previewTitle: "How it looks",
  sampleTitle: "Heading sample",
  sampleBody: "Body sample: this sentence checks whether the pair stays readable in real typography, including digits 12345 and punctuation.",
  sampleLarge: "Large text 24px",
  disabledHint: "Note: decorative text, disabled controls and pure logos are exempt from contrast requirements.",
  cvdTitle: "Color vision simulation",
  cvdSample: "Aa Text",
  cvdNone: "Normal",
  cvdProtanopia: "Protanopia",
  cvdDeuteranopia: "Deuteranopia",
  cvdTritanopia: "Tritanopia",
  suggestTitle: "Suggestion",
  suggestOk: "This pair already meets AA — no change needed.",
  suggestAction: "Set the foreground to {color} to reach AA (contrast {ratio}:1)",
  apply: "Apply suggested color",
  suggestFail: "No lightness adjustment of the foreground reaches AA on this background; consider changing the background.",
  copy: "Copy",
  copied: "Copied",
  tip: "Contrast follows the WCAG 2.1 relative luminance formula: linearize each sRGB channel, then weight by 0.2126R + 0.7152G + 0.0722B. Translucent colors must be composited over the background first.",
  thresholdTitle: "Thresholds",
  thresholdAA: "AA: 4.5 for normal text, 3.0 for large text",
  thresholdAAA: "AAA: 7.0 for normal text, 4.5 for large text",
  thresholdUI: "UI components / graphics: 3.0",
}

export default { zh, en }
