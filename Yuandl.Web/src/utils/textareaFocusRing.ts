/**
 * textarea 焦点描边环（沿边框填充进度 / 未满回弹清空）
 *
 * 🔴 为什么用 SVG stroke-dasharray，而不是 conic-gradient（用户 2026-11-17 反馈）：
 *    conic-gradient 是「按中心角度」扫描的，矩形边框上「角度 → 周长」严重非线性——
 *    四条边的中段角度动一点点、描边点却跳很远（看起来「前面 80% 直接描完」），
 *    到了四个角又几乎不动（「剩下 20% 才缓慢描边」）。而且环叠在 EP 自带 1px 边框上，
 *    描到的边 = 1px 边框 + 环、没描到的边 = 1px 边框，出现「左上 2px、右下 1px」的宽度差。
 *    SVG 的 rect 路径长度是真实周长，dasharray/dashoffset 天然按周长均匀推进、
 *    stroke-width 恒定，且让环与 EP 边框精确重合（描边只是给边框局部换色，宽度始终一致）。
 *
 * 实现要点（沿用 buttonRipple 的全局注入范式，组件侧零改动）：
 *  - 一个 document 级 focusin（capture）委托：首次聚焦某 textarea 时，往它的
 *    `.el-textarea` 容器注入一个绝对定位的 SVG 描边环，之后由 CSS :focus-within 驱动；
 *  - 注入当帧先让环处于 idle（dashoffset=100 = 整圈隐藏），下一帧才挂 is-ready，
 *    这样浏览器会记录「100 → 0」的起点并播放 transition；若注入即带 ready，
 *    新元素的初始样式就是终态（0），动画会被跳过、直接显示画满。
 */

/** 注入的 SVG 类名（样式见 _fluent.scss `.ydl-textarea-ring`） */
const RING_CLASS = 'ydl-textarea-ring'

/** SVG 命名空间 */
const SVG_NS = 'http://www.w3.org/2000/svg'

/**
 * 给聚焦的 textarea 容器注入描边环 SVG（每个容器只注入一次）。
 *
 * @param host textarea 外层的 .el-textarea 容器（已 position:relative）
 */
function injectRing(host: HTMLElement): void {
  if (host.querySelector(`.${RING_CLASS}`)) return

  const svg = document.createElementNS(SVG_NS, 'svg')
  svg.setAttribute('class', RING_CLASS)
  svg.setAttribute('aria-hidden', 'true')

  const rect = document.createElementNS(SVG_NS, 'rect')
  // pathLength=100 把真实周长归一化，配合 CSS 里 dasharray:100 / dashoffset:100→0，
  // 使得「填充进度」与 textarea 的实际尺寸无关，也不需要 JS 计算周长。
  rect.setAttribute('pathLength', '100')
  svg.appendChild(rect)
  host.appendChild(svg)

  // 🔴 下一帧才挂 is-ready：让浏览器先落一帧 idle 态（dashoffset=100），
  //    否则新注入元素直接套用 :focus-within 的终态（0），transition 不播、瞬间画满。
  requestAnimationFrame(() => svg.classList.add('is-ready'))
}

/**
 * 装配全局 textarea 焦点描边监听。
 *
 * 在 main.ts 挂载前调用一次；focusin 用 capture + passive，不干扰任何组件事件。
 */
export function installTextareaFocusRing(): void {
  document.addEventListener(
    'focusin',
    (event: FocusEvent) => {
      const target = event.target
      if (!(target instanceof HTMLTextAreaElement)) return
      const host = target.closest<HTMLElement>('.el-textarea')
      if (host) injectRing(host)
    },
    { capture: true, passive: true },
  )
}
