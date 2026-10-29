/**
 * 行级 diff（LCS）—— 纯函数，可单测。
 * ----------------------------------------------------------------------------
 * 移植自 GitDiffReviewer app.js 的 renderDiffHtml：上下文行 / 删除行 / 新增行
 * 三类 op，供 diff 表格与 minimap 共用（minimap 只消费 op 类型）。
 *
 * 与源实现的差别：源用 `Array(n+1) × Int32Array(m+1)` 的整型矩阵（5000×5000 ≈ 100MB），
 * 这里改为 **一维 Uint8 方向位图**（每格 1 字节存回溯方向，≈ 25MB），
 * 内存降为 1/4，回溯逻辑不变。
 */

/** 单个 diff 操作：ctx=上下文行 / del=旧侧删除行 / add=新侧新增行 */
export interface GitDiffOp {
  t: 'ctx' | 'del' | 'add'
  /** del/ctx：旧侧行文本 */
  o?: string
  /** add/ctx：新侧行文本 */
  n?: string
}

/** diff 行数上限（超出直接拒渲染，避免主线程卡死；与源实现一致） */
export const GIT_DIFF_MAX_LINES = 5000

/**
 * 计算两段文本的行级 diff。
 * 末尾的空行（文件结尾换行产生的空串）不参与对比，与源实现一致。
 */
export function computeLineDiff(oldText: string, newText: string): GitDiffOp[] {
  const oldLines = oldText.replace(/\r\n/g, '\n').split('\n')
  const newLines = newText.replace(/\r\n/g, '\n').split('\n')
  while (oldLines.length > 0 && oldLines[oldLines.length - 1] === '') oldLines.pop()
  while (newLines.length > 0 && newLines[newLines.length - 1] === '') newLines.pop()

  const n = oldLines.length
  const m = newLines.length
  if (n === 0) return newLines.map((l) => ({ t: 'add', n: l }) as GitDiffOp)
  if (m === 0) return oldLines.map((l) => ({ t: 'del', o: l }) as GitDiffOp)

  // 方向位图：1=来自左上（相等），2=来自上，3=来自左
  const dir = new Uint8Array(n * m)
  // len 用两行滚动：只存「下一行」与「当前行」
  let prev = new Int32Array(m + 1)
  let curr = new Int32Array(m + 1)
  for (let i = n - 1; i >= 0; i--) {
    for (let j = m - 1; j >= 0; j--) {
      if (oldLines[i] === newLines[j]) {
        curr[j] = prev[j + 1] + 1
        dir[i * m + j] = 1
      } else if (prev[j] >= curr[j + 1]) {
        curr[j] = prev[j]
        dir[i * m + j] = 2
      } else {
        curr[j] = curr[j + 1]
        dir[i * m + j] = 3
      }
    }
    const tmp = prev
    prev = curr
    curr = tmp
    curr.fill(0)
  }

  // 回溯生成 ops
  const ops: GitDiffOp[] = []
  let i = 0
  let j = 0
  while (i < n && j < m) {
    const d = dir[i * m + j]
    if (d === 1) {
      ops.push({ t: 'ctx', o: oldLines[i], n: newLines[j] })
      i++
      j++
    } else if (d === 2) {
      ops.push({ t: 'del', o: oldLines[i] })
      i++
    } else {
      ops.push({ t: 'add', n: newLines[j] })
      j++
    }
  }
  while (i < n) ops.push({ t: 'del', o: oldLines[i++] })
  while (j < m) ops.push({ t: 'add', n: newLines[j++] })
  return ops
}
