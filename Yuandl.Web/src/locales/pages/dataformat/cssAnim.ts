/**
 * CSS 动画生成器页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 界面文案（预设名 / 参数名 / 提示）在本文件；
 * - `@keyframes` 片段、`cubic-bezier(...)`、时间函数名（ease / linear …）、
 *   fill-mode 取值是**被展示的数据 / 技术值**，不翻译、不入词条。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  replay: "重播",
  reset: "重置",
  params: "参数",
  animName: "动画名",
  duration: "时长 (s)",
  delay: "延迟 (s)",
  timing: "曲线",
  iteration: "重复",
  fill: "填充",
  genCode: "生成代码",
  copy: "复制",
  shorthand: "animation 简写",
  copied: "已复制",
  tip: "「弹跳/抖动/脉冲/翻转」类循环动效建议把重复设为 infinite；进入类动效配合 fill-mode: both 可避免延迟期间闪回初始态。",
  preset: {
    fadeIn: "淡入",
    slideInLeft: "左侧滑入",
    slideInUp: "底部滑入",
    zoomIn: "缩放进入",
    rotateIn: "旋转进入",
    bounce: "弹跳",
    shake: "抖动",
    pulse: "脉冲",
    flipX: "水平翻转",
    blurIn: "模糊聚焦",
  },
} as const

const en: PageMessages<typeof zh> = {
  replay: "Replay",
  reset: "Reset",
  params: "Parameters",
  animName: "Animation name",
  duration: "Duration (s)",
  delay: "Delay (s)",
  timing: "Timing function",
  iteration: "Iteration count",
  fill: "Fill mode",
  genCode: "Generated code",
  copy: "Copy",
  shorthand: "animation shorthand",
  copied: "Copied",
  tip: "For looping effects such as bounce / shake / pulse / flip, set the iteration count to infinite; for entrance animations, fill-mode: both avoids flashing back to the initial state during the delay.",
  preset: {
    fadeIn: "Fade in",
    slideInLeft: "Slide in from left",
    slideInUp: "Slide in from bottom",
    zoomIn: "Zoom in",
    rotateIn: "Rotate in",
    bounce: "Bounce",
    shake: "Shake",
    pulse: "Pulse",
    flipX: "Flip X",
    blurIn: "Blur into focus",
  },
}

export default { zh, en }
