/**
 * 文本差异对比（行级 LCS + 行内字符级差异）
 * 为什么自己写而不引 diff 库：
 *   · 需求只有「按行比较 + 行内高亮」两件事，`diff` 库（9.x）带出来的 API 面远大于此；
 *   · 行内差异要在**字符级**给区间，第三方库返回的是 `changed` 片段，还要二次拼装；
 *   · 本文件纯函数、零依赖，能被单测直接覆盖，也不会多一个懒加载 chunk。
 *
 * ## 算法
 * 1. 两个文本按 `\n` 切成行数组（`\r` 在切分前统一去掉，避免 CRLF/LF 混用造成"整篇全变"）；
 * 2. 行级 LCS 动态规划 → 得到 equal / delete / insert 序列；
 *    单元格数超过 `MAX_CELLS` 时退化为「整块替换」，防止 5000×5000 = 2500 万格把主线程卡死；
 * 3. 相邻的 delete+insert 配对成「修改」，再在**行内**做一次字符级 LCS，产出高亮区间。
 *
 * ## 边界
 * · 行尾空白差异不算差异（`trimEnd` 后再比）—— 否则从 Windows 复制到 Linux 的文件会满屏红绿；
 * · 空文本 vs 空文本 = 无差异；空 vs 非空 = 整篇新增。
 */
/** 单行内的差异区间（字符下标，左闭右开） */
export interface DiffRange {
  /** 区间起点（含） */
  from: number
  /** 区间终点（不含） */
  to: number
}

/** 统一视图的一行 */
export interface DiffLine {
  /** 行号（原文件 / 新文件）；缺失表示该侧没有这一行 */
  leftNo: number | null
  /** 新文件行号；`delete` 行没有对应行，为 null */
  rightNo: number | null
  /** 行的类型 */
  kind: 'equal' | 'delete' | 'insert' | 'modify'
  /** 左侧文本（insert 时为空串） */
  left: string
  /** 右侧文本（delete 时为空串） */
  right: string
  /** 左侧行内差异区间 */
  leftRanges: DiffRange[]
  /** 右侧行内差异区间 */
  rightRanges: DiffRange[]
}

/** 差异统计 */
export interface DiffStats {
  /** 未变化的行数 */
  equal: number
  /** 仅左侧存在的行数 */
  delete: number
  /** 仅右侧存在的行数 */
  insert: number
  /** 两侧配对后判定为修改的行数 */
  modify: number
  /** 左文件行数 / 右文件行数 */
  leftLines: number
  /** 右文本行数（用于规模判断与统计展示） */
  rightLines: number
  /** 是否完全相同 */
  identical: boolean
  /** 是否因为规模过大而退化为整块替换 */
  degraded: boolean
}

/** 比对输出：逐行结果 + 统计 */
export interface DiffResult {
  /** 统一视图的逐行结果，顺序即展示顺序 */
  lines: DiffLine[]
  /** 汇总统计（含降级标记） */
  stats: DiffStats
}

export interface DiffOptions {
  /** 忽略行尾空白（默认 true） */
  ignoreTrailingWhitespace?: boolean
  /** 忽略大小写（默认 false） */
  ignoreCase?: boolean
}

/** LCS 表的单元格上限：超过就退化成整块替换，避免卡死界面 */
const MAX_CELLS = 4_000_000

/** 拆分行。 */
function splitLines(text: string): string[] {
  if (text === '') {
    return []
  }
  // 统一换行：CRLF / CR 都当 LF 处理，否则"整篇全变"
  return text.replace(/\r\n?/g, '\n').split('\n')
}

/** 比较键：忽略行尾空白 / 大小写时在这里抹平 */
function compareKey(line: string, options: Required<DiffOptions>): string {
  let key = options.ignoreTrailingWhitespace ? line.trimEnd() : line
  if (options.ignoreCase) {
    key = key.toLowerCase()
  }
  return key
}

/** 行级 LCS：返回每一步的操作序列 */
type Step = { op: 'equal' | 'delete' | 'insert'; leftIndex: number; rightIndex: number }

/** 比较行。 */
function diffLines(
  left: string[],
  right: string[],
  options: Required<DiffOptions>,
): { steps: Step[]; degraded: boolean } {
  const leftKeys = left.map((line) => compareKey(line, options))
  const rightKeys = right.map((line) => compareKey(line, options))

  const rows = leftKeys.length
  const cols = rightKeys.length
  if (rows * cols > MAX_CELLS) {
    // 退化：左侧全删 + 右侧全插（仍然给出可用的结果，只是没有行内细化）
    const steps: Step[] = []
    for (let i = 0; i < rows; i += 1) {
      steps.push({ op: 'delete', leftIndex: i, rightIndex: -1 })
    }
    for (let j = 0; j < cols; j += 1) {
      steps.push({ op: 'insert', leftIndex: -1, rightIndex: j })
    }
    return { steps, degraded: true }
  }

  // dp[i][j] = leftKeys[i..] 与 rightKeys[j..] 的 LCS 长度
  const dp: number[][] = Array.from({ length: rows + 1 }, () => new Array<number>(cols + 1).fill(0))
  for (let i = rows - 1; i >= 0; i -= 1) {
    for (let j = cols - 1; j >= 0; j -= 1) {
      dp[i]![j] =
        leftKeys[i] === rightKeys[j]
          ? dp[i + 1]![j + 1]! + 1
          : Math.max(dp[i + 1]![j]!, dp[i]![j + 1]!)
    }
  }

  const steps: Step[] = []
  let i = 0
  let j = 0
  while (i < rows && j < cols) {
    if (leftKeys[i] === rightKeys[j]) {
      steps.push({ op: 'equal', leftIndex: i, rightIndex: j })
      i += 1
      j += 1
    } else if (dp[i + 1]![j]! >= dp[i]![j + 1]!) {
      steps.push({ op: 'delete', leftIndex: i, rightIndex: -1 })
      i += 1
    } else {
      steps.push({ op: 'insert', leftIndex: -1, rightIndex: j })
      j += 1
    }
  }
  while (i < rows) {
    steps.push({ op: 'delete', leftIndex: i, rightIndex: -1 })
    i += 1
  }
  while (j < cols) {
    steps.push({ op: 'insert', leftIndex: -1, rightIndex: j })
    j += 1
  }

  return { steps, degraded: false }
}

/**
 * 字符级差异：返回左右两侧的差异区间。
 *
 * 用「最长公共子序列」逐字符比较，行长度通常在 200 以内，O(n·m) 完全够用；
 * 超长行（压缩后的 JSON、base64）直接放弃细化，把整行标成差异，避免卡顿。
 */
function inlineRanges(left: string, right: string): { leftRanges: DiffRange[]; rightRanges: DiffRange[] } {
  const MAX_LINE = 1200
  if (left.length * right.length > MAX_LINE * MAX_LINE) {
    return {
      leftRanges: left ? [{ from: 0, to: left.length }] : [],
      rightRanges: right ? [{ from: 0, to: right.length }] : [],
    }
  }

  const m = left.length
  const n = right.length
  const dp: number[][] = Array.from({ length: m + 1 }, () => new Array<number>(n + 1).fill(0))
  for (let i = m - 1; i >= 0; i -= 1) {
    for (let j = n - 1; j >= 0; j -= 1) {
      dp[i]![j] = left[i] === right[j] ? dp[i + 1]![j + 1]! + 1 : Math.max(dp[i + 1]![j]!, dp[i]![j + 1]!)
    }
  }

  const leftRanges: DiffRange[] = []
  const rightRanges: DiffRange[] = []
  let i = 0
  let j = 0
  let leftStart = -1
  let rightStart = -1

  /** 冲刷。 */
  const flush = (): void => {
    if (leftStart >= 0) {
      leftRanges.push({ from: leftStart, to: i })
      leftStart = -1
    }
    if (rightStart >= 0) {
      rightRanges.push({ from: rightStart, to: j })
      rightStart = -1
    }
  }

  while (i < m && j < n) {
    if (left[i] === right[j]) {
      flush()
      i += 1
      j += 1
    } else if (dp[i + 1]![j]! >= dp[i]![j + 1]!) {
      if (leftStart < 0) {
        leftStart = i
      }
      i += 1
    } else {
      if (rightStart < 0) {
        rightStart = j
      }
      j += 1
    }
  }
  if (i < m) {
    if (leftStart < 0) {
      leftStart = i
    }
    i = m
  }
  if (j < n) {
    if (rightStart < 0) {
      rightStart = j
    }
    j = n
  }
  flush()

  return { leftRanges, rightRanges }
}

/** 主入口：比较两段文本 */
export function diffText(leftText: string, rightText: string, options: DiffOptions = {}): DiffResult {
  const opts: Required<DiffOptions> = {
    ignoreTrailingWhitespace: options.ignoreTrailingWhitespace ?? true,
    ignoreCase: options.ignoreCase ?? false,
  }

  const left = splitLines(leftText)
  const right = splitLines(rightText)
  const { steps, degraded } = diffLines(left, right, opts)

  const lines: DiffLine[] = []
  let leftNo = 0
  let rightNo = 0

  for (let index = 0; index < steps.length; index += 1) {
    const step = steps[index]!

    if (step.op === 'equal') {
      leftNo += 1
      rightNo += 1
      lines.push({
        leftNo,
        rightNo,
        kind: 'equal',
        left: left[step.leftIndex] ?? '',
        right: right[step.rightIndex] ?? '',
        leftRanges: [],
        rightRanges: [],
      })
      continue
    }

    // 把紧邻的「删除块 + 插入块」配对成修改行：逐行对齐做行内差异
    const deletes: number[] = []
    const inserts: number[] = []
    while (index < steps.length && steps[index]!.op !== 'equal') {
      const current = steps[index]!
      if (current.op === 'delete') {
        deletes.push(current.leftIndex)
      } else {
        inserts.push(current.rightIndex)
      }
      index += 1
    }
    index -= 1

    for (let k = 0; k < Math.max(deletes.length, inserts.length); k += 1) {
      const leftIndex = deletes[k]
      const rightIndex = inserts[k]
      const hasLeft = leftIndex !== undefined
      const hasRight = rightIndex !== undefined

      if (hasLeft && hasRight) {
        const leftLine = left[leftIndex] ?? ''
        const rightLine = right[rightIndex] ?? ''
        leftNo += 1
        rightNo += 1
        const { leftRanges, rightRanges } = inlineRanges(leftLine, rightLine)
        lines.push({
          leftNo,
          rightNo,
          kind: 'modify',
          left: leftLine,
          right: rightLine,
          leftRanges,
          rightRanges,
        })
      } else if (hasLeft) {
        leftNo += 1
        lines.push({
          leftNo,
          rightNo: null,
          kind: 'delete',
          left: left[leftIndex] ?? '',
          right: '',
          leftRanges: [{ from: 0, to: (left[leftIndex] ?? '').length }],
          rightRanges: [],
        })
      } else if (hasRight) {
        rightNo += 1
        lines.push({
          leftNo: null,
          rightNo,
          kind: 'insert',
          left: '',
          right: right[rightIndex] ?? '',
          leftRanges: [],
          rightRanges: [{ from: 0, to: (right[rightIndex] ?? '').length }],
        })
      }
    }
  }

  const stats: DiffStats = {
    equal: lines.filter((line) => line.kind === 'equal').length,
    delete: lines.filter((line) => line.kind === 'delete').length,
    insert: lines.filter((line) => line.kind === 'insert').length,
    modify: lines.filter((line) => line.kind === 'modify').length,
    leftLines: left.length,
    rightLines: right.length,
    identical: lines.every((line) => line.kind === 'equal'),
    degraded,
  }

  return { lines, stats }
}

/** 生成统一视图（unified diff，`+` / `-` 前缀，带 @@ 段落头） */
export function toUnifiedDiff(result: DiffResult, context = 3): string {
  const out: string[] = []
  const lines = result.lines
  const keep = new Set<number>()

  lines.forEach((line, index) => {
    if (line.kind !== 'equal') {
      for (let k = Math.max(0, index - context); k <= Math.min(lines.length - 1, index + context); k += 1) {
        keep.add(k)
      }
    }
  })

  let lastKept = -1
  lines.forEach((line, index) => {
    if (!keep.has(index)) {
      return
    }
    if (lastKept !== index - 1) {
      const leftStart = line.leftNo ?? (lines[index - 1]?.leftNo ?? 0) + 1
      const rightStart = line.rightNo ?? (lines[index - 1]?.rightNo ?? 0) + 1
      out.push(`@@ -${leftStart} +${rightStart} @@`)
    }
    const prefix =
      line.kind === 'insert' ? '+' : line.kind === 'delete' ? '-' : line.kind === 'modify' ? '±' : ' '
    out.push(`${prefix}${line.kind === 'insert' ? line.right : line.left}`)
    lastKept = index
  })

  return out.join('\n')
}

