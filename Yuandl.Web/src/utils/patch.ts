/**
 * 标准 unified diff（补丁）的生成与解析、应用
 * ----------------------------------------------------------------------------
 * `utils/textDiff.ts` 里已经有一个 `toUnifiedDiff`，但它是给「界面展示」用的：
 * 修改行用 `±` 前缀（一行代表左右两条），这对人眼友好，对 `git apply` / `patch`
 * 完全不合法。本文件只做**标准格式**，能被 git / patch / GNU diff 直接吃下：
 *
 *   --- a/file.txt
 *   +++ b/file.txt
 *   @@ -1,3 +1,4 @@
 *    context
 *   -old
 *   +new
 *    context
 *
 * 三件事：
 *   1. `createPatch(left, right, opts)` —— 由两段文本生成补丁（LCS + 上下文合并）；
 *   2. `parsePatch(text)` —— 把任意一段 unified diff 文本解析成结构化 hunk，
 *      容错处理 `\ No newline at end of file`、`diff --git` 头、多文件；
 *   3. `applyPatch(source, patch, opts)` —— 把补丁打到原文上，带**模糊匹配**与
 *      偏移搜索（原始行号对不上时向下/向上找 context），失败给出可读原因。
 *
 * 为什么自己写应用逻辑而不引 `diff` 包：
 *   · 只用到 unified 一种格式，`diff` 包的 applyPatch 对 CRLF / 尾行无换行很挑；
 *   · 这里需要"为什么失败"的具体原因（第几个 hunk、期望哪一行、实际是哪一行），
 *     第三方库只抛一个 `Patch does not apply`。
 */

/**
 * 🔴 i18n 说明：解析 / 应用过程中产生的问题**不直接写死中文**，而是产出
 *    `{ key, params }` 结构，由页面用
 *    `t('pages.unifiedDiff.' + key, params)` 渲染。
 *    `key` 自带分组前缀（`problems.` / `errors.`）。
 */
export interface PatchProblem {
  /** 词条 key 后缀（拼在 `pages.unifiedDiff.` 之后） */
  key: string
  /** 词条插值参数 */
  params?: Record<string, unknown>
}

/** 一个 hunk 内的一行 */
export interface PatchHunkLine {
  /** ' ' 上下文 / '-' 删除 / '+' 新增 */
  kind: ' ' | '-' | '+'
  /** 行内容（不含前缀、不含换行符） */
  text: string
  /** 原文件该行末尾没有换行（`\ No newline at end of file` 出现在 '-' 或 ' ' 之后） */
  noNewlineBefore?: boolean
  /** 新文件该行末尾没有换行（出现在 '+' 或 ' ' 之后） */
  noNewlineAfter?: boolean
}

/** 一个 hunk（@@ 段落） */
export interface PatchHunk {
  /** 原文起始行（1 基）；0 表示插在文件开头 */
  oldStart: number
  oldCount: number
  newStart: number
  newCount: number
  /** @@ 行尾的附加说明（`@@ -1,3 +1,4 @@ function foo()` 里的函数名） */
  section: string
  lines: PatchHunkLine[]
}

/** 一个文件的补丁 */
export interface FilePatch {
  /** 旧文件名（`--- a/x.txt` 的 `a/x.txt`，去掉前缀后的原样） */
  oldPath: string
  newPath: string
  /** `diff --git a/x b/x` 行存在时记录原始行 */
  gitHeader: string | null
  /** 头部扩展行（`index abc..def 100644`、`new file mode` 等） */
  headers: string[]
  hunks: PatchHunk[]
}

export interface ParsePatchResult {
  files: FilePatch[]
  /** 解析中遇到的问题（不影响已有结果的可用性） */
  problems: PatchProblem[]
  /** 统计 */
  stats: { files: number; hunks: number; additions: number; deletions: number }
}

/* -------------------------------------------------------------------------- */
/* 生成                                                                        */
/* -------------------------------------------------------------------------- */

export interface CreatePatchOptions {
  /** 上下文行数，默认 3（git 默认值） */
  context?: number
  oldPath?: string
  newPath?: string
  /** 是否输出 `diff --git` 头（默认 false，纯 unified 格式更通用） */
  gitHeader?: boolean
  /**
   * 原始文件末尾是否有换行。不传则按「有」处理；
   * 差分后若末行无换行，会补 `\ No newline at end of file`。
   */
  leftNoFinalNewline?: boolean
  rightNoFinalNewline?: boolean
}

/** 拆分保留。 */
function splitKeep(text: string): string[] {
  if (text === '') {
    return []
  }
  return text.replace(/\r\n?/g, '\n').split('\n')
}

/** 行级 LCS，返回操作序列 */
function lcsSteps(left: string[], right: string[]): Array<{ op: ' ' | '-' | '+'; li: number; ri: number }> {
  const rows = left.length
  const cols = right.length

  // 规模保护：超限直接整块替换（补丁依然合法，只是不精确）
  if ((rows + 1) * (cols + 1) > 16_000_000) {
    const steps: Array<{ op: ' ' | '-' | '+'; li: number; ri: number }> = []
    for (let i = 0; i < rows; i += 1) steps.push({ op: '-', li: i, ri: -1 })
    for (let j = 0; j < cols; j += 1) steps.push({ op: '+', li: -1, ri: j })
    return steps
  }

  const dp: number[][] = Array.from({ length: rows + 1 }, () => new Array<number>(cols + 1).fill(0))
  for (let i = rows - 1; i >= 0; i -= 1) {
    for (let j = cols - 1; j >= 0; j -= 1) {
      dp[i]![j] = left[i] === right[j] ? dp[i + 1]![j + 1]! + 1 : Math.max(dp[i + 1]![j]!, dp[i]![j + 1]!)
    }
  }

  const steps: Array<{ op: ' ' | '-' | '+'; li: number; ri: number }> = []
  let i = 0
  let j = 0
  while (i < rows && j < cols) {
    if (left[i] === right[j]) {
      steps.push({ op: ' ', li: i, ri: j })
      i += 1
      j += 1
    } else if (dp[i + 1]![j]! >= dp[i]![j + 1]!) {
      steps.push({ op: '-', li: i, ri: -1 })
      i += 1
    } else {
      steps.push({ op: '+', li: -1, ri: j })
      j += 1
    }
  }
  while (i < rows) {
    steps.push({ op: '-', li: i, ri: -1 })
    i += 1
  }
  while (j < cols) {
    steps.push({ op: '+', li: -1, ri: j })
    j += 1
  }
  return steps
}

/** 由两段文本生成标准 unified diff 文本 */
export function createPatch(leftText: string, rightText: string, options: CreatePatchOptions = {}): string {
  const context = Math.max(0, options.context ?? 3)
  const oldPath = options.oldPath ?? 'a.txt'
  const newPath = options.newPath ?? 'b.txt'

  const left = splitKeep(leftText)
  const right = splitKeep(rightText)
  const steps = lcsSteps(left, right)

  // 把所有操作按行号展开，方便按上下文窗口切 hunk
  type Item = { op: ' ' | '-' | '+'; text: string; oldBefore: number; newBefore: number }
  const items: Item[] = []
  let oldNo = 0
  let newNo = 0
  for (const step of steps) {
    if (step.op === ' ') {
      items.push({ op: ' ', text: left[step.li] ?? '', oldBefore: oldNo, newBefore: newNo })
      oldNo += 1
      newNo += 1
    } else if (step.op === '-') {
      items.push({ op: '-', text: left[step.li] ?? '', oldBefore: oldNo, newBefore: newNo })
      oldNo += 1
    } else {
      items.push({ op: '+', text: right[step.ri] ?? '', oldBefore: oldNo, newBefore: newNo })
      newNo += 1
    }
  }

  const changedIndexes = items.map((item, index) => (item.op === ' ' ? -1 : index)).filter((index) => index >= 0)
  if (changedIndexes.length === 0) {
    return ''
  }

  // 合并上下文窗口：相邻/重叠的窗口合成同一个 hunk
  const windows: Array<[number, number]> = []
  for (const index of changedIndexes) {
    const from = Math.max(0, index - context)
    const to = Math.min(items.length - 1, index + context)
    const last = windows[windows.length - 1]
    if (last && from <= last[1] + 1) {
      last[1] = Math.max(last[1], to)
    } else {
      windows.push([from, to])
    }
  }

  const out: string[] = []
  if (options.gitHeader) {
    out.push(`diff --git ${oldPath} ${newPath}`)
  }
  out.push(`--- ${oldPath}`)
  out.push(`+++ ${newPath}`)

  const leftNoFinalNewline = options.leftNoFinalNewline ?? false
  const rightNoFinalNewline = options.rightNoFinalNewline ?? false

  for (const [from, to] of windows) {
    const slice = items.slice(from, to + 1)
    const oldCount = slice.filter((item) => item.op !== '+').length
    const newCount = slice.filter((item) => item.op !== '-').length
    const oldStartBase = slice.find((item) => item.op !== '+')?.oldBefore ?? slice[0]?.oldBefore ?? 0
    const newStartBase = slice.find((item) => item.op !== '-')?.newBefore ?? slice[0]?.newBefore ?? 0

    // unified diff 的行号是 1 基；空范围（纯插入/纯删除）惯例写上一行行号
    const oldStart = oldCount === 0 ? oldStartBase : oldStartBase + 1
    const newStart = newCount === 0 ? newStartBase : newStartBase + 1

    out.push(`@@ -${oldStart},${oldCount} +${newStart},${newCount} @@`)

    slice.forEach((item) => {
      out.push(`${item.op}${item.text}`)
    })

    // 尾行无换行标记：只有在片段确实触到文件末尾时才需要
    const touchesEnd = to === items.length - 1
    if (touchesEnd) {
      const tail = slice[slice.length - 1]
      if (tail && (tail.op === '-' || tail.op === '+')) {
        if (tail.op === '-' && leftNoFinalNewline) {
          out.push('\\ No newline at end of file')
        } else if (tail.op === '+' && rightNoFinalNewline) {
          out.push('\\ No newline at end of file')
        }
      } else if (tail && tail.op === ' ' && (leftNoFinalNewline || rightNoFinalNewline)) {
        out.push('\\ No newline at end of file')
      }
    }
  }

  return out.join('\n')
}

/* -------------------------------------------------------------------------- */
/* 解析                                                                        */
/* -------------------------------------------------------------------------- */

const HUNK_RE = /^@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@\s*(.*)$/

/** 解析 unified diff 文本（支持多文件、`diff --git`、`\ No newline`） */
export function parsePatch(text: string): ParsePatchResult {
  const problems: PatchProblem[] = []
  const files: FilePatch[] = []
  const rawLines = text.replace(/\r\n?/g, '\n').split('\n')

  let current: FilePatch | null = null
  let hunk: PatchHunk | null = null
  /** 等待 `\ No newline at end of file` 归属的上一行 */
  let lastLine: PatchHunkLine | null = null

  /** 冲刷差异块。 */
  const flushHunk = (): void => {
    if (current && hunk) {
      // 行数对不上不致命（手工编辑过的补丁常见），只记一条提示
      const oldCount = hunk.lines.filter((line) => line.kind !== '+').length
      const newCount = hunk.lines.filter((line) => line.kind !== '-').length
      if (hunk.oldCount !== oldCount || hunk.newCount !== newCount) {
        problems.push({
          key: 'problems.countMismatch',
          params: {
            header: `@@ -${hunk.oldStart},${hunk.oldCount} +${hunk.newStart},${hunk.newCount} @@`,
            old: oldCount,
            new: newCount,
          },
        })
        hunk.oldCount = oldCount
        hunk.newCount = newCount
      }
      current.hunks.push(hunk)
    }
    hunk = null
    lastLine = null
  }

  /** 冲刷文件。 */
  const flushFile = (): void => {
    flushHunk()
    if (current && (current.hunks.length > 0 || current.oldPath || current.newPath)) {
      files.push(current)
    }
    current = null
  }

  /** 吃掉 `--- a/x\t2024-01-01` 里制表符后的时间戳 */
  const cleanPath = (raw: string): string => {
    const cut = raw.split('\t')[0] ?? raw
    return cut.trim()
  }

  for (let index = 0; index < rawLines.length; index += 1) {
    const line = rawLines[index]!

    if (line.startsWith('\\')) {
      if (lastLine) {
        if (lastLine.kind === '+') {
          lastLine.noNewlineAfter = true
        } else {
          lastLine.noNewlineBefore = true
          if (lastLine.kind === ' ') {
            lastLine.noNewlineAfter = true
          }
        }
      }
      continue
    }

    if (line.startsWith('diff --git')) {
      flushFile()
      current = { oldPath: '', newPath: '', gitHeader: line, headers: [], hunks: [] }
      const match = /^diff --git (.+?) (.+)$/.exec(line)
      if (match) {
        current.oldPath = cleanPath(match[1]!)
        current.newPath = cleanPath(match[2]!)
      }
      continue
    }

    if (line.startsWith('--- ')) {
      const next = rawLines[index + 1]
      // 只有紧跟 `+++ ` 才算文件头，否则是 hunk 内容里的删除行（理论上不会，防御一下）
      if (next !== undefined && next.startsWith('+++ ')) {
        if (current && current.hunks.length > 0) {
          flushFile()
        }
        if (!current) {
          current = { oldPath: '', newPath: '', gitHeader: null, headers: [], hunks: [] }
        }
        current.oldPath = cleanPath(line.slice(4))
        current.newPath = cleanPath(next.slice(4))
        index += 1
        continue
      }
    }

    const hunkMatch = HUNK_RE.exec(line)
    if (hunkMatch) {
      flushHunk()
      if (!current) {
        current = { oldPath: '', newPath: '', gitHeader: null, headers: [], hunks: [] }
        problems.push({ key: 'problems.missingFileHeader' })
      }
      hunk = {
        oldStart: Number(hunkMatch[1]),
        oldCount: hunkMatch[2] === undefined ? 1 : Number(hunkMatch[2]),
        newStart: Number(hunkMatch[3]),
        newCount: hunkMatch[4] === undefined ? 1 : Number(hunkMatch[4]),
        section: hunkMatch[5] ?? '',
        lines: [],
      }
      continue
    }

    if (hunk) {
      const marker = line[0]
      if (line === '') {
        // 空行：多数是末尾换行残留，也可能是"内容为空的上下文行"被去掉了前缀
        hunk.lines.push({ kind: ' ', text: '' })
        lastLine = hunk.lines[hunk.lines.length - 1]!
        continue
      }
      if (marker === ' ' || marker === '-' || marker === '+') {
        hunk.lines.push({ kind: marker as ' ' | '-' | '+', text: line.slice(1) })
        lastLine = hunk.lines[hunk.lines.length - 1]!
        continue
      }
      problems.push({ key: 'problems.unrecognizedLine', params: { line: index + 1, text: line.slice(0, 40) } })
      continue
    }

    if (current && line.trim() !== '') {
      current.headers.push(line)
    }
  }

  flushFile()

  const stats = {
    files: files.length,
    hunks: files.reduce((sum, file) => sum + file.hunks.length, 0),
    additions: files.reduce(
      (sum, file) => sum + file.hunks.reduce((n, h) => n + h.lines.filter((l) => l.kind === '+').length, 0),
      0,
    ),
    deletions: files.reduce(
      (sum, file) => sum + file.hunks.reduce((n, h) => n + h.lines.filter((l) => l.kind === '-').length, 0),
      0,
    ),
  }

  return { files, problems, stats }
}

/* -------------------------------------------------------------------------- */
/* 应用                                                                        */
/* -------------------------------------------------------------------------- */

export interface ApplyOptions {
  /** 上下文匹配时是否忽略行尾空白（默认 true，CRLF 混用时不至于全崩） */
  ignoreTrailingWhitespace?: boolean
  /**
   * 原始行号对不上时，允许上下搜索的最大偏移行数（默认 200）。
   * 设 0 表示严格按行号应用。
   */
  fuzz?: number
}

export interface ApplyResult {
  ok: boolean
  /** 应用结果（ok 时有效） */
  output: string
  /** 已应用的 hunk 数 / 总 hunk 数 */
  applied: number
  total: number
  /** 每个 hunk 的实际落点（用于展示"偏移了几行"） */
  placements: Array<{ hunk: number; expectedLine: number; actualLine: number; offset: number }>
  /** 失败原因（词条 key + 参数，由页面渲染） */
  error: PatchProblem | null
}

/** 规范化比较。 */
function normalizeCompare(line: string, ignoreTrailing: boolean): string {
  return ignoreTrailing ? line.trimEnd() : line
}

/** 在某段原文里找 hunk 的落点（从期望位置开始，先向后找再向前找） */
function locateHunk(
  source: string[],
  hunk: PatchHunk,
  expectedIndex: number,
  options: Required<ApplyOptions>,
): { index: number; offset: number } {
  const oldLines = hunk.lines.filter((line) => line.kind !== '+').map((line) => line.text)

  if (oldLines.length === 0) {
    // 纯插入：期望行号就是落点
    return { index: Math.max(0, Math.min(source.length, expectedIndex)), offset: 0 }
  }

  /** 返回匹配项。 */
  const matchesAt = (start: number): boolean => {
    if (start < 0 || start + oldLines.length > source.length) {
      return false
    }
    for (let k = 0; k < oldLines.length; k += 1) {
      const a = normalizeCompare(source[start + k] ?? '', options.ignoreTrailingWhitespace)
      const b = normalizeCompare(oldLines[k]!, options.ignoreTrailingWhitespace)
      if (a !== b) {
        return false
      }
    }
    return true
  }

  const clampStart = Math.max(0, Math.min(source.length - oldLines.length, expectedIndex))
  if (matchesAt(clampStart)) {
    return { index: clampStart, offset: 0 }
  }

  for (let delta = 1; delta <= options.fuzz; delta += 1) {
    const down = clampStart + delta
    if (matchesAt(down)) {
      return { index: down, offset: delta }
    }
    const up = clampStart - delta
    if (matchesAt(up)) {
      return { index: up, offset: -delta }
    }
  }

  return { index: -1, offset: 0 }
}

/**
 * 把补丁应用到原文。
 *
 * 逐 hunk 定位 → 重放 → 拼接。某个 hunk 找不到落点就**整体失败**（不做部分应用），
 * 因为部分应用出来的文件既不是原文也不是目标文，比失败更危险。
 */
export function applyPatch(sourceText: string, patchText: string, options: ApplyOptions = {}): ApplyResult {
  const opts: Required<ApplyOptions> = {
    ignoreTrailingWhitespace: options.ignoreTrailingWhitespace ?? true,
    fuzz: options.fuzz ?? 200,
  }

  const parsed = parsePatch(patchText)
  if (parsed.files.length === 0) {
    return {
      ok: false,
      output: '',
      applied: 0,
      total: 0,
      placements: [],
      error: parsed.problems[0] ?? { key: 'errors.noHunk' },
    }
  }

  const totalHunks = parsed.stats.hunks
  const outputLines: string[] = []
  const placements: Array<{ hunk: number; expectedLine: number; actualLine: number; offset: number }> = []

  // 原文行 + 末尾是否有换行
  const srcNoFinalNewline = sourceText.length > 0 && !sourceText.endsWith('\n')
  const source = splitKeep(sourceText)
  let cursor = 0 // 已消费到原文的哪一行

  // 扁平化所有文件的 hunk，按 oldStart 顺序应用。多文件补丁在"合并后的文本"场景下不常见，
  // 这里按出现顺序应用，行号以各 hunk 自己的 oldStart 为准。
  let hunkNo = 0
  let failed: PatchProblem | null = null

  for (const file of parsed.files) {
    for (const hunk of file.hunks) {
      hunkNo += 1
      // 期望下标：unified diff 里 oldStart 为 1 基；oldCount 为 0 表示插在 oldStart 之后
      const expected = hunk.oldCount === 0 ? hunk.oldStart : hunk.oldStart - 1
      const base = Math.max(expected, cursor)
      const found = locateHunk(source, hunk, base, opts)

      if (found.index < 0) {
        const sample = hunk.lines.find((line) => line.kind !== '+')?.text ?? ''
        failed = {
          key: 'errors.hunkNotFound',
          params: {
            hunk: hunkNo,
            header: `@@ -${hunk.oldStart},${hunk.oldCount} +${hunk.newStart},${hunk.newCount} @@`,
            expected: hunk.oldStart,
            expectedText: sample.slice(0, 60),
            actualText: (source[Math.max(0, expected)] ?? '').slice(0, 60),
          },
        }
        break
      }

      // 拷贝 hunk 之前的原文
      for (let k = cursor; k < found.index; k += 1) {
        outputLines.push(source[k] ?? '')
      }

      for (const line of hunk.lines) {
        if (line.kind === ' ') {
          outputLines.push(source[found.index + 0] !== undefined ? line.text : line.text)
          // 上下文行按**原文**拷贝而不是补丁里的文本，保留原文的空白细节
          const srcIndex = findSourceCursor(source, line.text, found.index, opts)
          if (srcIndex >= 0) {
            outputLines[outputLines.length - 1] = source[srcIndex]!
          }
        } else if (line.kind === '+') {
          outputLines.push(line.text)
        }
      }

      placements.push({
        hunk: hunkNo,
        expectedLine: hunk.oldStart,
        actualLine: found.index + 1,
        offset: found.offset,
      })

      // 游标推进到该 hunk 覆盖的原文末尾
      const consumed = hunk.lines.filter((line) => line.kind !== '+').length
      cursor = found.index + consumed
    }
    if (failed) {
      break
    }
  }

  if (failed) {
    return { ok: false, output: '', applied: placements.length, total: totalHunks, placements, error: failed }
  }

  for (let k = cursor; k < source.length; k += 1) {
    outputLines.push(source[k] ?? '')
  }

  // 末尾换行：补丁里最后一个 hunk 若带了 noNewline 标记就按它，否则沿用原文
  let outNoFinalNewline = srcNoFinalNewline
  const lastHunk = parsed.files[parsed.files.length - 1]?.hunks.slice(-1)[0]
  const lastPatchLine = lastHunk?.lines.slice(-1)[0]
  if (lastPatchLine) {
    if (lastPatchLine.noNewlineAfter) {
      outNoFinalNewline = true
    } else if (lastPatchLine.kind === '+' || lastPatchLine.kind === ' ') {
      outNoFinalNewline = false
    }
  }

  let output = outputLines.join('\n')
  if (outNoFinalNewline && output.endsWith('\n')) {
    output = output.slice(0, -1)
  }

  return { ok: true, output, applied: placements.length, total: totalHunks, placements, error: null }
}

/**
 * 在 source 中从 from 开始找一行内容与 text 相同的下标。
 * 只用于「上下文行保留原文空白」，找不到就返回 -1，调用方退回补丁里的文本。
 */
function findSourceCursor(source: string[], text: string, from: number, options: Required<ApplyOptions>): number {
  const target = normalizeCompare(text, options.ignoreTrailingWhitespace)
  for (let k = from; k < Math.min(source.length, from + 8); k += 1) {
    if (normalizeCompare(source[k] ?? '', options.ignoreTrailingWhitespace) === target) {
      return k
    }
  }
  return -1
}

/* -------------------------------------------------------------------------- */
/* 工具                                                                        */
/* -------------------------------------------------------------------------- */

/** 粗略统计补丁文本本身的信息，用于"还没应用就先给个摘要" */
export function summarizePatch(text: string): { additions: number; deletions: number; hunks: number; files: number } {
  const parsed = parsePatch(text)
  return {
    ...parsed.stats,
  }
}

/** 反向补丁：把 `-` 与 `+` 互换、old/new 互换。用于「撤销已应用的补丁」 */
export function reversePatch(patchText: string): string {
  const parsed = parsePatch(patchText)
  const out: string[] = []
  for (const file of parsed.files) {
    if (file.gitHeader) {
      out.push(`diff --git ${file.newPath} ${file.oldPath}`)
    }
    out.push(`--- ${file.newPath}`)
    out.push(`+++ ${file.oldPath}`)
    for (const hunk of file.hunks) {
      out.push(
        `@@ -${hunk.newStart},${hunk.newCount} +${hunk.oldStart},${hunk.oldCount} @@${hunk.section ? ` ${hunk.section}` : ''}`,
      )
      for (const line of hunk.lines) {
        const marker = line.kind === '-' ? '+' : line.kind === '+' ? '-' : ' '
        out.push(`${marker}${line.text}`)
      }
    }
  }
  return out.join('\n')
}

export const DEMO_PATCH_SOURCE = `function greet(name) {
  const message = 'hello ' + name
  console.log(message)
  return message
}

export { greet }
`

export const DEMO_PATCH_TEXT = `--- a/greet.js
+++ b/greet.js
@@ -1,8 +1,9 @@
-function greet(name) {
-  const message = 'hello ' + name
-  console.log(message)
+function greet(name = 'world') {
+  const message = \`hello \${name}\`
+  console.log(message)
+  console.log('greeted')
   return message
 }
 
 export { greet }
`
