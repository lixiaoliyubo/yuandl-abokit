/**
 * 预览图的「拖拽 + 滚轮缩放」。
 * 做成组合式函数：每次调用 `useElementDragZoom()` 得到一份独立状态，
 * 多个预览图各自绑定自己的事件与变换状态，互不干扰。
 *
 * 🔴 **缩放坐标口径（屏幕单位）**
 * 新实现按"屏幕单位"落地（CSS `translate(...) scale(...)` + `transform-origin: 0 0`），
 * 滚轮缩放**锚定在光标位置**，拖拽边界为屏幕单位的画布比较。
 *
 * ⚠️ **边界约束**：最小缩放 0.5、且**缩放后不得大于容器**。
 * 容器越小可放大的余地越小（容器约 300 px 宽、图最大也是 300 px，实际几乎放不大）。
 */

import { type CSSProperties, type ComputedRef, type Ref } from 'vue'

/** 最小缩放 */
const MIN_SCALE = 0.5

/** WPF 一个滚轮刻度是 `Delta = 120`，代码里再乘 0.001 → 每格 0.12 */
const WHEEL_STEP_PER_NOTCH = 0.12

/** 浏览器一个滚轮刻度通常是 `deltaY = 100`（`deltaMode = 0` 像素）或 3 行（`deltaMode = 1`） */
const PIXELS_PER_NOTCH = 100
const LINES_PER_NOTCH = 3

export interface ElementDragZoom {
  /** 当前缩放（1 为原始大小） */
  scale: Ref<number>
  /** 屏幕单位的平移量 */
  translateX: Ref<number>
  /** 屏幕单位的平移量 */
  translateY: Ref<number>
  /** 直接绑到可拖拽元素上的 `style`（含 `transform` 与 `transform-origin`） */
  style: ComputedRef<CSSProperties>
  /** 是否正在拖拽（用于切光标） */
  dragging: Ref<boolean>
  /**
   * 模板里 `v-on="…handlers"` 绑定的处理器。
   *
   * 🔴 **键名必须是原生事件名**（`wheel` / `pointerdown` / …），
   * 不能写成 `onWheel` / `onPointerDown`。`v-on="obj"` 会被编译成
   * `toHandlers(obj, true)`：键里只要含大写字母，就被转成 `on:<key>` 这种
   * **逐字事件名**（`on:onPointerDown`），于是听的是一个永远不存在的 DOM 事件
   * —— 页面看上去"什么也没坏"，只是拖不动、缩放不动，且不报任何错。
   * 这个坑由 `tools/verify-qrcode.mjs` 的 pointerdown 探针抓到。
   */
  handlers: {
    /** 滚轮缩放：以指针位置为锚点，按刻度累加/衰减 `scale` */
    wheel: (event: WheelEvent) => void
    /** 按下左键开始拖拽（记录起点与当前平移量） */
    pointerdown: (event: PointerEvent) => void
    /** 拖拽中按位移量更新 `translateX/Y`，并夹在容器边界内 */
    pointermove: (event: PointerEvent) => void
    /** 松开按键结束拖拽，释放指针捕获 */
    pointerup: (event: PointerEvent) => void
    /**
     * 指针被系统取消（手势 / 失焦 / 触控被打断）时收尾。
     * 捕获一旦丢失就显式把拖拽结束掉，
     * 免得下次不按键移动鼠标就把图拖走。
     */
    pointercancel: (event: PointerEvent) => void
  }
  /** 复位到 100% 且对齐左上角 */
  reset: () => void
}

/**
 * @param target 可拖拽元素（预览图）
 * @param container 作为"画布"的容器元素；其**布局尺寸**就是缩放上限的来源（对应旧 `Parent.ActualWidth/Height`）
 */
export function useElementDragZoom(
  target: Ref<HTMLElement | null>,
  container: () => HTMLElement | null,
): ElementDragZoom {
  const scale = ref(1)
  const translateX = ref(0)
  const translateY = ref(0)
  const dragging = ref(false)

  /** 拖拽上一帧的指针位置（屏幕坐标；对应旧 `startPoint`） */
  let lastX = 0
  let lastY = 0
  let activePointerId: number | null = null

  const style = computed<CSSProperties>(() => ({
    // 🔴 顺序即语义：CSS 从右往左应用 → 先 scale 再 translate，等价于"平移量在屏幕单位"。
    // 写成 translate 在前会变成"平移量随缩放放大"，与旧代码的公式对不上（见文件头备注）。
    transform: `translate(${translateX.value}px, ${translateY.value}px) scale(${scale.value})`,
    transformOrigin: '0 0',
  }))

  /** 画布布局尺寸（每次手势开始时重新量） */
  function measureCanvas(): { width: number; height: number } {
    const box = container()
    return {
      width: box?.clientWidth ?? 0,
      height: box?.clientHeight ?? 0,
    }
  }

  /**
   * 边界钳制（两个分支对 `translate` 用了不同单位）。
   *
   * ⚠️ 两个分支的单位口径：
   * - 「图比画布大」分支把 `canvasWidth - scaledWidth` 直接当 `translate` 的上界（屏幕单位）；
   * - 「图比画布小」分支既用 `translate * scale` 做比较、又除以 `scale` 赋值（本地单位）。
   * **照搬**不"顺手统一" —— 拖拽边界属既有观感，改了就是行为差异。
   */
  function checkBounds(): void {
    const element = target.value
    if (!element) return

    const { width: canvasWidth, height: canvasHeight } = measureCanvas()
    const scaledWidth = element.offsetWidth * scale.value
    const scaledHeight = element.offsetHeight * scale.value

    if (scaledWidth > canvasWidth) {
      if (translateX.value > 0) translateX.value = 0
      if (translateX.value < canvasWidth - scaledWidth) {
        translateX.value = canvasWidth - scaledWidth
      }
    } else {
      if (translateX.value < 0) translateX.value = 0
      if (translateX.value * scale.value > canvasWidth - scaledWidth) {
        translateX.value = (canvasWidth - scaledWidth) / scale.value
      }
    }

    if (scaledHeight > canvasHeight) {
      if (translateY.value > 0) translateY.value = 0
      if (translateY.value < canvasHeight - scaledHeight) {
        translateY.value = canvasHeight - scaledHeight
      }
    } else {
      if (translateY.value < 0) translateY.value = 0
      if (translateY.value * scale.value > canvasHeight - scaledHeight) {
        translateY.value = (canvasHeight - scaledHeight) / scale.value
      }
    }
  }

  /** 响应滚动事件。 */
  function onWheel(event: WheelEvent): void {
    const element = target.value
    if (!element) return

    // 把浏览器的 deltaY 归一成"滚轮刻度"，再乘每格步长
    // （向上滚 = 放大）。deltaMode=1 时 deltaY 是行数而非像素。
    const notches =
      event.deltaMode === 1 ? -event.deltaY / LINES_PER_NOTCH : -event.deltaY / PIXELS_PER_NOTCH
    const delta = notches * WHEEL_STEP_PER_NOTCH
    if (delta === 0) return

    const newScale = scale.value + delta
    const { width: canvasWidth, height: canvasHeight } = measureCanvas()

    // 两个否决条件：不能小于 0.5，缩放后不得超出画布
    if (
      newScale < MIN_SCALE ||
      element.offsetWidth * newScale > canvasWidth ||
      element.offsetHeight * newScale > canvasHeight
    ) {
      return
    }

    // 光标在元素**本地坐标**里的位置：`(屏幕点 - 视觉左上角) / scale`
    // （视觉左上角 = 布局左上角 + 平移量，两处抵消后就是这个式子，与平移量的单位口径无关）
    const rect = element.getBoundingClientRect()
    const localX = (event.clientX - rect.left) / scale.value
    const localY = (event.clientY - rect.top) / scale.value

    scale.value = newScale
    translateX.value += -1 * localX * delta
    translateY.value += -1 * localY * delta

    checkBounds()
  }

  /** 响应指针 Down 事件。 */
  function onPointerDown(event: PointerEvent): void {
    const element = target.value
    if (!element || event.button !== 0) return

    dragging.value = true
    activePointerId = event.pointerId
    lastX = event.clientX
    lastY = event.clientY
    // 指针捕获：拖出元素范围也能继续收到 move/up（对应旧 `element.CaptureMouse()`）
    element.setPointerCapture(event.pointerId)
  }

  /** 响应指针移动事件。 */
  function onPointerMove(event: PointerEvent): void {
    const element = target.value
    if (!element) return
    if (!dragging.value || activePointerId !== event.pointerId) return

    translateX.value += event.clientX - lastX
    translateY.value += event.clientY - lastY

    checkBounds()

    lastX = event.clientX
    lastY = event.clientY
  }

  /** 响应指针 Up 事件。 */
  function onPointerUp(event: PointerEvent): void {
    const element = target.value
    if (!element) return
    if (activePointerId !== event.pointerId) return

    dragging.value = false
    activePointerId = null
    if (element.hasPointerCapture(event.pointerId)) {
      element.releasePointerCapture(event.pointerId)
    }
  }

  /** 重置状态。 */
  function reset(): void {
    scale.value = 1
    translateX.value = 0
    translateY.value = 0
  }

  return {
    scale,
    translateX,
    translateY,
    style,
    dragging,
    // 🔴 键名是**原生事件名**（不是 onXxx）—— 理由见 ElementDragZoom.handlers 的备注
    handlers: {
      wheel: onWheel,
      pointerdown: onPointerDown,
      pointermove: onPointerMove,
      pointerup: onPointerUp,
      pointercancel: onPointerUp,
    },
    reset,
  }
}
