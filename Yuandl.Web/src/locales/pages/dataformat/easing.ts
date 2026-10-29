/**
 * easing 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 * 说明：预设的**名字**是界面文案（要翻译）；预设里的控制点坐标是数据（不翻译）。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  curve: "曲线",
  preview: "预览",
  replay: "重播",
  duration: "时长",
  presets: "预设",
  presetLinear: "线性 linear",
  presetEase: "默认 ease",
  presetEaseIn: "渐入 ease-in",
  presetEaseOut: "渐出 ease-out",
  presetEaseInOut: "渐入渐出 ease-in-out",
  presetMaterial: "Material 标准",
  presetOvershoot: "回弹 overshoot",
  presetSharp: "急促 sharp",
  valueTitle: "缓动值",
  cssTitle: "CSS",
  tailwindTitle: "Tailwind 任意值",
  keyframesTitle: "动画片段",
  copy: "复制",
  copied: "已复制",
  reset: "重置",
  handleHint: "拖动画布上的两个控制点；x 轴限制在 0–1（CSS 规范要求），y 轴可超出 0–1 产生回弹。",
  tip: "同一曲线用于 transition 与 animation 效果一致；回弹曲线（y 超出 0–1）在部分旧版浏览器上会被截断。",
  axisTime: "时间",
  axisProgress: "进度",
}

const en: PageMessages<typeof zh> = {
  curve: "Curve",
  preview: "Preview",
  replay: "Replay",
  duration: "Duration",
  presets: "Presets",
  presetLinear: "Linear",
  presetEase: "Default ease",
  presetEaseIn: "Ease in",
  presetEaseOut: "Ease out",
  presetEaseInOut: "Ease in out",
  presetMaterial: "Material standard",
  presetOvershoot: "Overshoot",
  presetSharp: "Sharp",
  valueTitle: "Easing value",
  cssTitle: "CSS",
  tailwindTitle: "Tailwind arbitrary value",
  keyframesTitle: "Animation snippet",
  copy: "Copy",
  copied: "Copied",
  reset: "Reset",
  handleHint: "Drag the two control points. The x axis is clamped to 0–1 (required by the CSS spec); y may exceed 0–1 to create overshoot.",
  tip: "The same curve behaves identically for transitions and animations. Overshoot curves (y outside 0–1) are clipped by some legacy browsers.",
  axisTime: "Time",
  axisProgress: "Progress",
}

export default { zh, en }
