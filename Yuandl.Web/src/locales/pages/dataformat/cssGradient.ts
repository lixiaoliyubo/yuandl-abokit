/**
 * cssGradient 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 说明：预设渐变的**名字**是界面文案（要翻译）；
 *      预设里的颜色 / 角度 / 色标位置是数据（不翻译）。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  kindLinear: "线性 linear",
  kindRadial: "径向 radial",
  kindConic: "圆锥 conic",
  angle: "角度",
  shape: "形状",
  center: "圆心",
  startAngle: "起始角",
  reset: "重置",
  presetsLabel: "预设",
  presetBluePurple: "蓝紫",
  presetSunset: "日落",
  presetAurora: "极光",
  presetDeepSea: "深海",
  presetNeon: "霓虹",
  presetGrayscale: "灰阶",
  addStop: "添加色标",
  codeTitle: "生成代码",
  tailwindTitle: "Tailwind 任意值",
  gradientValue: "渐变值",
  copy: "复制",
  tip: "色标按位置自动排序后输出；透明度 < 100% 时自动转 rgba 写法。圆锥渐变可做多段色环/雷达图底。",
  minStops: "至少保留两个色标",
  copied: "已复制",
} as const

const en: PageMessages<typeof zh> = {
  kindLinear: "Linear",
  kindRadial: "Radial",
  kindConic: "Conic",
  angle: "Angle",
  shape: "Shape",
  center: "Center",
  startAngle: "Start angle",
  reset: "Reset",
  presetsLabel: "Presets",
  presetBluePurple: "Blue purple",
  presetSunset: "Sunset",
  presetAurora: "Aurora",
  presetDeepSea: "Deep sea",
  presetNeon: "Neon",
  presetGrayscale: "Grayscale",
  addStop: "Add stop",
  codeTitle: "Generated code",
  tailwindTitle: "Tailwind arbitrary value",
  gradientValue: "Gradient value",
  copy: "Copy",
  tip: "Stops are sorted by position before output; when the opacity is below 100% the rgba() form is used. Conic gradients can be used for multi-color rings and radar chart backgrounds.",
  minStops: "Keep at least two color stops",
  copied: "Copied",
}

export default { zh, en }
