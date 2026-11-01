/**
 * 按钮点击涟漪（Ripple）
 * ----------------------------------------------------------------------------
 * 几何取自 WPF ThemeUI 的 `Controls/Ripple/Ripple.xaml`（用户 2026-11-01 指定参考）：
 *
 *  - **圆心 = 点击点**（RippleX / RippleY），不是按钮中心；
 *  - **直径 = 覆盖到按钮最远角的 2 倍**（RippleSize），保证扩散到边缘时正好铺满；
 *  - **显影**：opacity 0 → 0.26，60ms（瞬间亮起，不跟着放大淡入）；
 *  - **松开**：保持片刻后用 220ms EaseOut 淡出并移除。
 *
 * 🔴 时长**没有**照抄 xaml 的「生长 1200ms + SineEase EaseIn」：
 *    用户 2026-11-01 反馈「点了要按几秒才看到光」——EaseIn 是「先慢后极快」，
 *    前 300ms 半径只长到 10%，圆小到看不见，读感就是「点了没反应，过一会儿突然一片光」。
 *    改成 420ms + EaseOut（cubic-bezier(.16,1,.3,1)）后，前 80ms 半径就到 60%，
 *    点击瞬间就能看到光从指下铺开，收尾也不再拖。
 *
 * 实现要点：
 *  - 一个 document 级 pointerdown（capture）就够了 —— 不在组件里加任何代码；
 *  - 涟漪是按钮内的绝对定位 span（按钮已 position:relative + overflow:hidden）；
 *  - 用 Web Animations API 而不是 CSS animation：CSS 无法表达「按住保持 /
 *    松开后才淡出」这种由指针状态驱动的两段式时序；
 *  - 同一时刻只保留一层涟漪（与 WPF 单 Ellipse 模型一致，快速连点不叠色）。
 */

/** 涟漪类名（样式见 _fluent.scss `.yd-ripple`） */
const RIPPLE_CLASS = 'yd-ripple'

/** 最大不透明度（WPF xaml 里 ClickEllipse 的峰值 0.26） */
const PEAK_OPACITY = 0.26

/** 生长时长（EaseOut，点击瞬间就能看见；WPF 用 1200ms EaseIn，实测太慢） */
const GROW_MS = 420

/** 松开后保持时长 */
const HOLD_MS = 140

/** 淡出时长 */
const FADE_MS = 220

/** 显影时长（WPF：Opacity 0 → .26 用 50ms） */
const FADE_IN_MS = 60

/** 当前活动的涟漪（全局唯一，对应 WPF 模板里单个 ClickEllipse） */
interface ActiveRipple {
  /** 涟漪元素 */
  el: HTMLSpanElement
  /** 生长动画（松开时取消） */
  grow: Animation
  /** 淡出动画（松开后延迟启动） */
  fadeTimer: number
}

/** 当前活动的涟漪；无则 null */
let active: ActiveRipple | null = null

/**
 * 移除当前涟漪（取消淡出定时器 + 移除 DOM）。
 *
 * @param immediate 是否立即移除（不播淡出）
 */
function dispose(immediate = false): void {
  if (!active) return
  const { el, grow, fadeTimer } = active
  window.clearTimeout(fadeTimer)
  active = null
  if (immediate) {
    grow.cancel()
    el.remove()
    return
  }
  // 🔴 不要在这里 cancel 生长动画：它是 fill:'forwards'，cancel 会让涟漪瞬间
  //    缩回 scale(0)，松手那一刻整片光「啪」地消失 —— 用户 2026-11-01 反馈的
  //    「按下去放手会闪一下」有一半来自这里。让它自然跑完，透明度交给淡出接管。
  const out = el.animate([{ opacity: PEAK_OPACITY }, { opacity: 0 }], {
    duration: FADE_MS,
    easing: 'cubic-bezier(0.1, 0.9, 0.2, 1)', // SineEase EaseOut
    fill: 'forwards',
  })
  out.finished.then(
    () => el.remove(),
    () => el.remove(),
  )
}

/**
 * 计算涟漪几何：圆心取点击点，直径取「到按钮四角最远距离 ×2」。
 *
 * @param rect 按钮相对视口的矩形
 * @param x 点击点相对视口 X
 * @param y 点击点相对视口 Y
 */
function rippleGeometry(
  rect: DOMRect,
  x: number,
  y: number,
): { left: number; top: number; size: number } {
  const cx = x - rect.left
  const cy = y - rect.top
  const far = Math.max(
    Math.hypot(cx, cy),
    Math.hypot(rect.width - cx, cy),
    Math.hypot(cx, rect.height - cy),
    Math.hypot(rect.width - cx, rect.height - cy),
  )
  const size = far * 2
  return { left: cx - size / 2, top: cy - size / 2, size }
}

/**
 * 在按钮上启动涟漪（松开由 pointerup / pointercancel 收尾）。
 *
 * @param btn 目标按钮元素
 * @param x 点击点相对视口 X
 * @param y 点击点相对视口 Y
 */
function start(btn: HTMLElement, x: number, y: number): void {
  dispose(true)
  const rect = btn.getBoundingClientRect()
  const { left, top, size } = rippleGeometry(rect, x, y)

  const el = document.createElement('span')
  el.className = RIPPLE_CLASS
  el.style.cssText = `left:${left}px;top:${top}px;width:${size}px;height:${size}px;`
  btn.appendChild(el)

  // 🔴 两段动画分开跑：WPF 里「显影 50ms」是独立的 Opacity 关键帧，
  //    若和生长共用一条带缓动的时间轴，显影会被缓动压到几乎看不见。
  //    所以显影单独 60ms 线性，生长 420ms EaseOut。
  el.animate([{ opacity: 0 }, { opacity: PEAK_OPACITY }], {
    duration: FADE_IN_MS,
    fill: 'forwards',
  })
  const grow = el.animate([{ transform: 'scale(0)' }, { transform: 'scale(1)' }], {
    duration: GROW_MS,
    // 🔴 EaseOut（前快后慢），不是 EaseIn：点击瞬间就要看到光，
    //    EaseIn 会让半径在前 1/3 时间里几乎不动（用户实测「要按几秒才出现」）。
    easing: 'cubic-bezier(0.16, 1, 0.3, 1)',
    fill: 'forwards',
  })

  active = { el, grow, fadeTimer: 0 }
}

/**
 * 收尾：松开后先保持 HOLD_MS，再淡出（对应 xaml 的 MousePressed → Normal 过渡）。
 */
function release(): void {
  if (!active) return
  const { fadeTimer } = active
  window.clearTimeout(fadeTimer)
  active.fadeTimer = window.setTimeout(() => dispose(), HOLD_MS)
}

/**
 * 装配全局涟漪监听。
 *
 * 在 main.ts 挂载前调用一次；内部用 capture + passive，不干扰任何组件事件。
 */
export function installButtonRipple(): void {
  document.addEventListener(
    'pointerdown',
    (event: PointerEvent) => {
      // 只处理主键 / 触摸 / 笔，右键菜单不涟漪
      if (event.button !== 0) return
      const target = event.target
      if (!(target instanceof Element)) return
      const btn = target.closest<HTMLElement>('.el-button')
      if (!btn) return
      if (btn.matches('.is-text, .is-link, .is-disabled, :disabled')) return
      start(btn, event.clientX, event.clientY)
    },
    { capture: true, passive: true },
  )

  // 松开 / 取消 / 拖出窗口：统一进入淡出
  document.addEventListener('pointerup', release, { capture: true, passive: true })
  document.addEventListener('pointercancel', release, { capture: true, passive: true })
  window.addEventListener('blur', () => dispose(true))
}
