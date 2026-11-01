/**
 * 页眉（TitleBar）背景的「随机响应点」动效。
 *
 * 观感设计（用户 2026-11-01：淡淡的随机响应点）：
 * - 点在页眉范围内**随机分布**，每个点按自己的相位极慢呼吸（4~9s 周期），整体不闪；
 * - 鼠标进入页眉后，影响半径内的点被**轻轻推开**（最多 7px）并提亮，松手/移开缓慢回位；
 * - 离光标最近的几颗点与光标**拉起一条极淡的细线**，光标处再补一团微弱柔光 ——
 *   读感像「玻璃背后浮起的星尘」，而不是贴在前面的贴纸；
 * - 约 1/3 的点用主题主色，其余跟随正文色 —— 换肤自动跟随，不写死颜色。
 *
 * 性能与克制（🔴 别把这些改掉）：
 * - 帧率锁 24fps（呼吸很慢，看不出差别），页眉隐藏 / 窗口失焦时暂停；
 * - 点数量按页眉面积算，且夹在 16~64 之间：页眉才 40 多像素高，点再多就是噪点；
 * - 坐标存的是归一化值（0~1），窗口缩放 / 最大化时按比例还原，不会重新随机「跳一下」；
 * - 系统开启「减少动态效果」时完全不启动 —— 与全局压停动画的策略一致。
 */

/** 点半径范围（px）：1px 上下，太大会变成雪花 */
const DOT_MIN_R = 0.65
const DOT_MAX_R = 1.45

/** 点的基础透明度：整体「淡」的关键，别往上调 */
const DOT_ALPHA = 0.14
const DOT_ALPHA_ACCENT = 0.18

/** 鼠标影响半径（px）与最大推开距离（px） */
const INFLUENCE_RADIUS = 120
const PUSH_MAX = 7

/** 与光标连线的最大条数 */
const LINK_MAX = 3

/** 每点面积占用（px²）：决定密度 */
const AREA_PER_DOT = 1500

/** 帧间隔（ms）：锁 24fps */
const FRAME_MS = 42

/** 一个点的静态属性（位置是归一化的，位移是像素） */
interface FxDot {
  /** 归一化坐标 0~1 */
  nx: number
  /** 归一化纵坐标 0~1，乘画布高度得像素位置（窗口缩放时无需重算） */
  ny: number
  /** 半径（CSS px） */
  r: number
  /** 呼吸相位 / 角速度 */
  phase: number
  /** 呼吸角速度，单位 弧度/秒（每个点随机，避免整齐划一） */
  speed: number
  /** 是否用主题主色 */
  accent: boolean
  /** 当前推开位移（px） */
  dx: number
  /** 纵向推开位移（px），与 dx 一样按 0.16 的系数平滑逼近目标值 */
  dy: number
}

/**
 * 挂载页眉点阵动效。
 *
 * @param host 页眉根元素（用于取尺寸、取正文色）
 * @param canvas 铺在页眉里、`pointer-events: none` 的画布
 * @returns 卸载函数（移除监听、断开 observer、停 rAF）
 */
export function mountTitlebarParticles(
  host: HTMLElement,
  canvas: HTMLCanvasElement,
): () => void {
  // 「减少动态效果」：一个字都不画（静止的点阵反而不如没有，页眉本来就干净）
  if (window.matchMedia?.('(prefers-reduced-motion: reduce)').matches) {
    return () => {}
  }

  // 显式标注类型：getContext 的返回值在下面的嵌套函数里不会被窄化
  const ctx2d = canvas.getContext('2d')
  if (!ctx2d) {
    return () => {}
  }
  const ctx: CanvasRenderingContext2D = ctx2d

  let width = 0
  let height = 0
  let dots: FxDot[] = []

  /** 光标状态：active = 在页眉内，坐标是画布内的 CSS px */
  const pointer = { active: false, x: 0, y: 0 }

  /** 颜色：从实际计算样式里读，换肤自动跟随 */
  let dotColor = '#888'
  let accentColor = '#409eff'

  /** rAF 句柄与「上一帧时间」（用于锁 24fps） */
  let raf = 0
  let lastFrameAt = 0

  /** 重新读一遍颜色（主题切换 / 语言无关，只跟样式变量有关） */
  function readColors(): void {
    dotColor = getComputedStyle(host).color || '#888'
    const accent = getComputedStyle(document.documentElement)
      .getPropertyValue('--el-color-primary')
      .trim()
    accentColor = accent || '#409eff'
  }

  /** 按当前尺寸重建点（首次）；已有则按比例缩放归一化坐标即可 */
  function seedDots(): void {
    const count = Math.max(
      16,
      Math.min(64, Math.round((width * height) / AREA_PER_DOT)),
    )
    if (dots.length === count) {
      return
    }
    dots = Array.from({ length: count }, (_, index) => {
      const reuse = dots[index]
      return {
        // 保留已有点的位置（resize 后不跳），新增的点随机
        nx: reuse ? reuse.nx : Math.random(),
        // y 收在 0.16~0.84：避开页眉上下边缘（下沿还有凹槽斜切，贴边会出现半个点）
        ny: reuse ? reuse.ny : 0.16 + Math.random() * 0.68,
        r: DOT_MIN_R + Math.random() * (DOT_MAX_R - DOT_MIN_R),
        phase: Math.random() * Math.PI * 2,
        speed: 0.18 + Math.random() * 0.22,
        // 约 1/3 主色点，位置随机分布
        accent: Math.random() < 0.34,
        dx: 0,
        dy: 0,
      }
    })
  }

  /** 同步画布尺寸（按 DPR 放大，避免高 DPI 下发虚） */
  function resize(): void {
    const rect = host.getBoundingClientRect()
    width = Math.max(1, Math.round(rect.width))
    height = Math.max(1, Math.round(rect.height))
    const dpr = Math.min(window.devicePixelRatio || 1, 2)
    canvas.width = Math.round(width * dpr)
    canvas.height = Math.round(height * dpr)
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0)
    seedDots()
  }

  /** 画一帧 */
  function draw(timestamp: number): void {
    raf = 0
    if (timestamp - lastFrameAt < FRAME_MS) {
      raf = requestAnimationFrame(draw)
      return
    }
    lastFrameAt = timestamp

    const time = timestamp / 1000
    ctx.clearRect(0, 0, width, height)

    /** 收集影响半径内的点，供连线用（只留最近的几颗） */
    const near: Array<{ x: number; y: number; k: number }> = []

    for (const dot of dots) {
      const x = dot.nx * width
      const y = dot.ny * height

      // 目标推离位移：离光标越近推得越多，方向由点指向光标的反方向
      let tx = 0
      let ty = 0
      let k = 0
      if (pointer.active) {
        const ddx = x - pointer.x
        const ddy = y - pointer.y
        const dist = Math.hypot(ddx, ddy)
        if (dist < INFLUENCE_RADIUS) {
          k = 1 - dist / INFLUENCE_RADIUS
          const len = dist || 1
          tx = (ddx / len) * k * PUSH_MAX
          ty = (ddy / len) * k * PUSH_MAX
        }
      }

      // 缓动跟随：0.16 既跟得上鼠标，又不会在高频微动下抖
      dot.dx += (tx - dot.dx) * 0.16
      dot.dy += (ty - dot.dy) * 0.16

      const breathe = 0.62 + 0.38 * Math.sin(time * dot.speed + dot.phase)
      const alpha =
        (dot.accent ? DOT_ALPHA_ACCENT : DOT_ALPHA) * breathe + k * 0.26

      ctx.globalAlpha = Math.min(1, alpha)
      ctx.fillStyle = dot.accent ? accentColor : dotColor
      ctx.beginPath()
      ctx.arc(x + dot.dx, y + dot.dy, dot.r, 0, Math.PI * 2)
      ctx.fill()

      if (k > 0.02) {
        near.push({ x: x + dot.dx, y: y + dot.dy, k })
      }
    }

    if (pointer.active) {
      // 光标处一团微弱柔光（玻璃下的光晕，不是发光点）
      const glow = ctx.createRadialGradient(
        pointer.x,
        pointer.y,
        0,
        pointer.x,
        pointer.y,
        46,
      )
      glow.addColorStop(0, accentColor)
      glow.addColorStop(1, 'transparent')
      ctx.globalAlpha = 0.05
      ctx.fillStyle = glow
      ctx.fillRect(pointer.x - 46, pointer.y - 46, 92, 92)

      // 最近几颗点与光标拉起细线
      near.sort((a, b) => b.k - a.k)
      ctx.strokeStyle = dotColor
      ctx.lineWidth = 1
      for (const item of near.slice(0, LINK_MAX)) {
        ctx.globalAlpha = item.k * 0.16
        ctx.beginPath()
        ctx.moveTo(item.x, item.y)
        ctx.lineTo(pointer.x, pointer.y)
        ctx.stroke()
      }
    }

    ctx.globalAlpha = 1
    raf = requestAnimationFrame(draw)
  }

  /** 启动循环（已在跑则跳过） */
  function start(): void {
    if (raf === 0) {
      raf = requestAnimationFrame(draw)
    }
  }

  /** 停掉循环 */
  function stop(): void {
    if (raf !== 0) {
      cancelAnimationFrame(raf)
    }
    raf = 0
  }

  /** 鼠标在页眉内移动：换算成画布内坐标 */
  function onPointerMove(event: PointerEvent): void {
    const rect = canvas.getBoundingClientRect()
    pointer.active = true
    pointer.x = event.clientX - rect.left
    pointer.y = event.clientY - rect.top
    start()
  }

  /** 鼠标离开页眉：响应元素淡出（位移自己缓动回 0） */
  function onPointerLeave(): void {
    pointer.active = false
    start()
  }

  /** 窗口可见性：隐藏时停帧，回到前台再续（离开后台期间不烧电） */
  function onVisibilityChange(): void {
    if (document.hidden) {
      stop()
    } else {
      start()
    }
  }

  readColors()
  resize()
  start()

  const resizeObserver = new ResizeObserver(() => {
    resize()
  })
  resizeObserver.observe(host)

  // 换肤会改 html 上的 class / data-yd-theme，颜色必须重读（canvas 不吃 CSS 变量）
  const themeObserver = new MutationObserver(() => {
    readColors()
  })
  themeObserver.observe(document.documentElement, {
    attributes: true,
    attributeFilter: ['class', 'data-yd-theme'],
  })

  host.addEventListener('pointermove', onPointerMove, { passive: true })
  host.addEventListener('pointerleave', onPointerLeave)
  document.addEventListener('visibilitychange', onVisibilityChange)

  return () => {
    stop()
    resizeObserver.disconnect()
    themeObserver.disconnect()
    host.removeEventListener('pointermove', onPointerMove)
    host.removeEventListener('pointerleave', onPointerLeave)
    document.removeEventListener('visibilitychange', onVisibilityChange)
    ctx.clearRect(0, 0, width, height)
  }
}
