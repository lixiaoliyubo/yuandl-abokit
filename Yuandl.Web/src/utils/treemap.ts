/**
 * 磁盘空间的树图算法（纯函数，不碰 DOM）
 * 为什么不引 d3 / echarts-treemap：
 *   1. 只要「squarified treemap」一种布局，d3-hierarchy 的其余能力全是负担；
 *   2. 树图要跟主题色（`var(--el-*)`）联动、要能高亮/下钻，自己画反而更短。
 *
 * 算法出处：Bruls / Huizing / van Wijk, "Squarified Treemaps" (2000)。
 * 核心思想：每个矩形都往**当前行**里塞，塞到"再加一个就让行内最扁的变难看了"就换行 ——
 * 这样得到的长宽比接近 1，比朴素 slice-and-dice 好读得多。
 */

/** 树图的一个矩形（对前端可见） */
export interface TreemapRect {
  /** 对应输入项下标 */
  index: number
  /** 矩形左上角 x（容器逻辑坐标，像素） */
  x: number
  /** 矩形左上角 y（容器逻辑坐标，像素） */
  y: number
  /** 矩形宽度（像素） */
  width: number
  /** 矩形高度（像素） */
  height: number
}

/** 参与布局的一项（只需权重，其它字段透传不参与计算） */
export interface TreemapItem {
  /** 权重（通常是字节数）；<= 0 的项不参与布局 */
  value: number
}

/**
 * squarified 布局。
 *
 * @param items      待布局项（调用方应已按 value 降序，本函数不再排序）
 * @param width      容器宽（像素，逻辑坐标）
 * @param height     容器高
 * @returns          与 items 等长的矩形数组；`value <= 0` 的项宽高为 0
 */
export function squarify(items: TreemapItem[], width: number, height: number): TreemapRect[] {
  const result: TreemapRect[] = items.map((_, index) => ({ index, x: 0, y: 0, width: 0, height: 0 }))
  if (width <= 0 || height <= 0) {
    return result
  }

  const positive = items
    .map((item, index) => ({ index, value: item.value }))
    .filter((entry) => entry.value > 0)

  const total = positive.reduce((sum, entry) => sum + entry.value, 0)
  if (total <= 0) {
    return result
  }

  // 归一化成"面积 = 权重 / 总面积 × 容器面积"，后面直接用像素面积算边长
  const area = width * height
  const scale = area / total
  const weights = positive.map((entry) => ({ index: entry.index, area: entry.value * scale }))

  // 剩余可用区域：先占满整块，每切一行就吃掉一条边
  let x = 0
  let y = 0
  let w = width
  let h = height

  let cursor = 0
  while (cursor < weights.length) {
    // 短边决定行高：squarified 的"行"总是贴着当前剩余矩形的短边铺
    const shortSide = Math.min(w, h)

    // 贪心：一直加项，直到行内最差长宽比开始变大
    let rowEnd = cursor
    let rowArea = 0
    let bestRatio = Number.POSITIVE_INFINITY

    while (rowEnd < weights.length) {
      const nextArea = rowArea + weights[rowEnd].area
      const rowThickness = nextArea / shortSide
      if (rowThickness <= 0) {
        break
      }

      // 行内最差长宽比（宽/高 与 高/宽 取大者）
      let worst = 0
      for (let i = cursor; i <= rowEnd; i++) {
        const side = weights[i].area / rowThickness
        const ratio = Math.max(side / rowThickness, rowThickness / side)
        if (ratio > worst) {
          worst = ratio
        }
      }

      if (rowEnd === cursor || worst <= bestRatio) {
        bestRatio = worst
        rowArea = nextArea
        rowEnd++
      } else {
        break
      }
    }

    // 落一行：rowArea 铺满当前矩形的一条边
    const horizontal = w >= h // 宽 >= 高 → 行贴着上边横铺，行高 = rowArea / w
    const rowThickness = horizontal ? rowArea / w : rowArea / h
    let offset = 0

    for (let i = cursor; i < rowEnd; i++) {
      const side = weights[i].area / rowThickness
      if (horizontal) {
        result[weights[i].index] = { index: weights[i].index, x: x + offset, y, width: side, height: rowThickness }
      } else {
        result[weights[i].index] = { index: weights[i].index, x, y: y + offset, width: rowThickness, height: side }
      }
      offset += side
    }

    // 吃掉这一条，剩下的继续
    if (horizontal) {
      y += rowThickness
      h -= rowThickness
    } else {
      x += rowThickness
      w -= rowThickness
    }
    cursor = rowEnd

    if (w <= 0.01 || h <= 0.01) {
      break
    }
  }

  return result
}

/**
 * 判断一个矩形是否值得画文字。
 *
 * 文字是树图的阅读入口，但塞不下就会溢出成噪音 —— 这里给出"能塞下几个字"的粗判。
 */
export function rectCanLabel(rect: TreemapRect, minWidth = 42, minHeight = 20): boolean {
  return rect.width >= minWidth && rect.height >= minHeight
}
