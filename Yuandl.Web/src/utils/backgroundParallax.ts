/**
 * 背景星空的鼠标视差。
 *
 * 写法要点（与 `styles/_bgfx.scss` 的层级约定配套）：
 * - 只写两个 CSS 变量到 `.app-bgfx`（`--ydl-par-x` / `--ydl-par-y`），
 *   具体每层放大多少由 CSS 的 `--ydl-par-k` 决定 —— JS 不认层级，样式随时可调。
 * - 位移在一个 rAF 循环里做**缓动跟随**（不是直接跟鼠标），差值收进 EPSILON 就停掉
 *   循环，等下一次鼠标移动再启动：静止时零开销，不空转耗电。
 * - 桌面应用为主，窗口内不会触发 pointerleave 的概率低，但仍然兜底归零，
 *   避免鼠标移出窗口后星空停在偏移状态。
 */

/** 鼠标移到窗口边缘时背景的最大位移（px）；再大会让星点"跑出画面"的错觉变强 */
const MAX_SHIFT = 14

/** 跟随缓动系数（0~1）：越小越"重"，拖尾感越明显 */
const EASE = 0.12

/** 判定已到位的阈值（px）：小于它就停 rAF */
const EPSILON = 0.05

/**
 * 挂载背景视差，返回卸载函数。
 *
 * 以下情况直接返回空函数（不建监听、不占 rAF）：
 * - 找不到 `.app-bgfx` 装饰层（比如页面被替换掉）；
 * - 系统开启了「减少动态效果」—— 与 `_base.scss` 里压停 CSS 动画的策略保持一致。
 */
export function mountBackgroundParallax(): () => void {
  const layer = document.querySelector<HTMLElement>('.app-bgfx')
  if (!layer) {
    return () => {}
  }
  if (window.matchMedia?.('(prefers-reduced-motion: reduce)').matches) {
    return () => {}
  }

  /** 目标位移（鼠标位置映射而来） */
  let targetX = 0
  let targetY = 0
  /** 当前实际位移（缓动跟随 target） */
  let curX = 0
  let curY = 0
  /** 正在跑的 rAF 句柄，0 表示循环已停 */
  let raf = 0

  /** 把当前位移写进 CSS 变量（两位小数，避免每帧产生超长字符串） */
  const flush = (): void => {
    layer.style.setProperty('--ydl-par-x', `${curX.toFixed(2)}px`)
    layer.style.setProperty('--ydl-par-y', `${curY.toFixed(2)}px`)
  }

  /** rAF 步进：缓动靠近目标，到位就停循环 */
  const step = (): void => {
    curX += (targetX - curX) * EASE
    curY += (targetY - curY) * EASE
    if (
      Math.abs(targetX - curX) < EPSILON &&
      Math.abs(targetY - curY) < EPSILON
    ) {
      curX = targetX
      curY = targetY
      flush()
      raf = 0
      return
    }
    flush()
    raf = requestAnimationFrame(step)
  }

  /** 确保循环在跑（已在跑就什么都不做） */
  const schedule = (): void => {
    if (raf === 0) {
      raf = requestAnimationFrame(step)
    }
  }

  /**
   * 鼠标移动：把窗口坐标归一化到 -1~1（中心为 0）再映射成像素位移。
   *
   * 取负号是有意的 —— 鼠标右移读作「视角右转」，背景与近景光点向左让位，
   * 正向会让人觉得星点被鼠标"推着走"，反而不自然。
   */
  const onMove = (event: PointerEvent): void => {
    const halfW = window.innerWidth / 2
    const halfH = window.innerHeight / 2
    targetX = -((event.clientX - halfW) / halfW) * MAX_SHIFT
    targetY = -((event.clientY - halfH) / halfH) * MAX_SHIFT
    schedule()
  }

  /** 鼠标离开窗口：星空回正 */
  const onLeave = (): void => {
    targetX = 0
    targetY = 0
    schedule()
  }

  window.addEventListener('pointermove', onMove, { passive: true })
  document.addEventListener('pointerleave', onLeave)

  return () => {
    window.removeEventListener('pointermove', onMove)
    document.removeEventListener('pointerleave', onLeave)
    if (raf !== 0) {
      cancelAnimationFrame(raf)
    }
    raf = 0
    layer.style.removeProperty('--ydl-par-x')
    layer.style.removeProperty('--ydl-par-y')
  }
}
