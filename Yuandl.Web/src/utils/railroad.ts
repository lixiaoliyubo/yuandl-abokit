/**
 * 正则 railroad 语法图 —— 纯前端零依赖
 * 自写解析器（支持常用子集：字面量 / 转义类 \d\w\s\b、字符类 [...]、
 * 分组 ( ) (?: ) (?<name> ) (?= ) (?! ) (?<= ) (?<! )、锚 ^ $、
 * 量词 * + ? {n} {n,} {n,m}（含懒惰 ?）、「或」|）→ 布局成 SVG 片段。
 *
 * 布局模型：每个节点产出 { width, height, svg(x, y) }；
 * 进出点统一在节点左/右垂直中点，节点间用水平线连接。
 */

/**
 * 解析器产出的**语义标签**（分组类型 / 断言类型 / 通配符 …）。
 *
 * 🔴 这些是「界面文案」而不是被展示的数据 —— 英文态必须翻译，
 *    否则图里会残留中文。工具函数拿不到组件里的 `t()`，
 *    所以由调用方**显式传入**译文（见 `RailroadLabels`），
 *    不传时用内置中文兜底（工具单独使用时不至于出乱码）。
 */
export const RAILROAD_LABEL_KEYS = [
  'captureGroup',
  'anyChar',
  'lookbehindPositive',
  'lookbehindNegative',
  'atomicGroup',
  'namedCapture',
  'lookaheadPositive',
  'lookaheadNegative',
  'nonCapturing',
  'inlineFlags',
  'flaggedGroup',
  'conditionalGroup',
  'extendedGroup',
  'defaultFlags',
] as const

export type RailroadLabelKey = (typeof RAILROAD_LABEL_KEYS)[number]

/** 标签译文表（缺失的键退回内置中文） */
export type RailroadLabels = Partial<Record<RailroadLabelKey, string>>

/**
 * 解析错误 —— 携带**词条 key** 与插值参数，
 * 由调用方按当前语言拼出文案（工具里不写死语言）。
 */
export class RailroadParseError extends Error {
  constructor(
    readonly key: string,
    readonly params: Record<string, string> = {},
  ) {
    super(key)
    this.name = 'RailroadParseError'
  }
}

/** 语法树叶子/节点：终端字符、字符类、分组、序列、或（分支） */
type Atom =
  /** 终端节点：单个字面量 / 转义类（`\d`）/ 锚点（`^ $`），`cls` 决定配色 */
  | { kind: 'terminal'; label: string; cls?: 'anchor' | 'escape' | 'literal' }
  /** 字符类 `[...]`，`negated` 表示 `[^...]` */
  | { kind: 'charclass'; label: string; negated: boolean }
  /** 分组 `( )`，`capture` 表示是否为捕获组 */
  | { kind: 'group'; label: string; body: Alt; capture: boolean }
  /** 顺序连接（无分支的串） */
  | { kind: 'sequence'; items: Quantified[] }
  /** 或分支 `a|b|c`，每项是一条可选路径 */
  | { kind: 'alternation'; branches: Quantified[][] }

interface Quantified {
  /** 被量词修饰的原子节点 */
  atom: Atom
  /** 量词约束；`null` 表示恰好一次（无 `*` `+` `?` `{n,m}`） */
  quant: { min: number; max: number; lazy: boolean } | null
}

/* 解析                                                                        */

class Parser {
  private pos = 0

  constructor(
    private readonly src: string,
    private readonly labels: RailroadLabels = {},
  ) {}

  /**
   * 取标签译文 —— 有译文就用译文（并替换 `{占位符}`），没有就退回内置中文。
   */
  private L(key: RailroadLabelKey, fallback: string, params?: Record<string, string>): string {
    const translated = this.labels[key]
    if (!translated) return fallback
    if (!params) return translated
    return translated.replace(/\{(\w+)\}/g, (m, k) => params[k] ?? m)
  }

  /** 解析内容。 */
  parse(): Alt {
    const alt = this.parseAlt()
    if (this.pos < this.src.length) {
      throw new RailroadParseError('parseErrorAt', {
        pos: this.src.slice(this.pos, this.pos + 10) + '…',
      })
    }
    return alt
  }

  /** 解析 Alt。 */
  private parseAlt(): Alt {
    const branches: Quantified[][] = [this.parseSeq()]
    while (this.peek() === '|') {
      this.pos++
      branches.push(this.parseSeq())
    }
    return branches
  }

  /** 解析 Seq。 */
  private parseSeq(): Quantified[] {
    const items: Quantified[] = []
    while (this.pos < this.src.length && this.peek() !== '|' && this.peek() !== ')') {
      items.push(this.parseQuantified())
    }
    return items
  }

  /** 解析 Quantified。 */
  private parseQuantified(): Quantified {
    const atom = this.parseAtom()
    let quant: Quantified['quant'] = null
    const ch = this.peek()
    if (ch === '*' || ch === '+' || ch === '?') {
      this.pos++
      quant = ch === '*' ? { min: 0, max: Infinity, lazy: false } : ch === '+' ? { min: 1, max: Infinity, lazy: false } : { min: 0, max: 1, lazy: false }
    } else if (ch === '{') {
      const m = /^\{(\d+)(?:,(\d*))?\}/.exec(this.src.slice(this.pos))
      if (m) {
        this.pos += m[0].length
        const min = Number(m[1])
        const max = m[2] === undefined ? min : m[2] === '' ? Infinity : Number(m[2])
        if (max < min) throw new RailroadParseError('invalidRange', { range: `{${m[1]},${m[2]}}` })
        quant = { min, max, lazy: false }
      }
    }
    if (quant && this.peek() === '?') {
      this.pos++
      quant = { ...quant, lazy: true }
    }
    return { atom, quant }
  }

  /** 解析 Atom。 */
  private parseAtom(): Atom {
    const ch = this.next()
    if (ch === undefined) throw new RailroadParseError('unexpectedEnd')
    if (ch === '(') {
      // 分组前缀
      let label = this.L('captureGroup', '捕获组')
      let capture = true
      if (this.peek() === '?') {
        const prefix = this.readGroupPrefix()
        capture = prefix.capture
        label = prefix.label
      }
      const body = this.parseAlt()
      if (this.next() !== ')') throw new RailroadParseError('unclosedParen')
      return { kind: 'group', label, body, capture }
    }
    if (ch === '[') {
      let label = '['
      let negated = false
      if (this.peek() === '^') {
        negated = true
        label += this.next()
      }
      // 吃到未转义的 ]
      while (this.pos < this.src.length) {
        const c = this.next() as string
        label += c
        if (c === '\\' && this.pos < this.src.length) {
          label += this.next()
          continue
        }
        if (c === ']') break
      }
      if (!label.endsWith(']')) throw new RailroadParseError('unclosedCharClass')
      return { kind: 'charclass', label, negated }
    }
    if (ch === '\\') {
      const esc = this.next()
      if (esc === undefined) throw new RailroadParseError('danglingBackslash')
      // \p{Lu} / \P{Han} 这类 Unicode 属性转义要把「{…}」一起吃掉，
      // 否则 {Lu} 会被当成量词，报「无法解析的位置」。
      if ((esc === 'p' || esc === 'P') && this.peek() === '{') {
        const m = /^\{[^{}]*\}/.exec(this.src.slice(this.pos))
        if (m) {
          this.pos += m[0].length
          return { kind: 'terminal', label: `\\${esc}${m[0]}`, cls: 'escape' }
        }
      }
      return { kind: 'terminal', label: `\\${esc}`, cls: 'escape' }
    }
    if (ch === '^' || ch === '$') {
      return { kind: 'terminal', label: ch, cls: 'anchor' }
    }
    if (ch === '.') {
      return { kind: 'terminal', label: this.L('anyChar', '任意字符'), cls: 'escape' }
    }
    // 普通字符（含转义的元字符展示）
    return { kind: 'terminal', label: ch === ch ? (ch === ' ' ? '␣' : ch) : ch }
  }

  /**
   * 读分组前缀（`(?…` 里 `?` 之后、分组体之前的那一截），并返回语义标签。
   *
   * 🔴 关键原则：**永远不抛错**。早期版本用一个严格正则匹配，匹配不上就抛
   *    `无法识别的分组语法`，于是任何它没预料到的合法语法（`(?P<name>`、
   *    `(?<name>` 带标记的扩展写法、`(?i:…)` 内联标志…）都让整张图渲染失败 ——
   *    用户看到的就是「任何正则都显示无法解析」。
   *    现在的做法是：能识别的给出精确标签，识别不了的按「未知扩展分组」渲染，
   *    只要分组体本身能解析，图就画得出来。解析器的职责是**尽量画出来**，
   *    而不是当语法警察。
   *
   * @returns 标签与是否为捕获组
   */
  private readGroupPrefix(): { label: string; capture: boolean } {
    // 当前 this.pos 指向 '?'（调用方已确认）
    const rest = this.src.slice(this.pos)

    /** 消费 `len` 个字符（相对 rest 的偏移） */
    const consume = (len: number): void => {
      this.pos += len
    }

    // ① 后顾断言 / 原子分组：(?<= (?<! (?>
    if (rest.startsWith('?<=')) {
      consume(3)
      return { label: this.L('lookbehindPositive', '正向后顾断言'), capture: false }
    }
    if (rest.startsWith('?<!')) {
      consume(3)
      return { label: this.L('lookbehindNegative', '负向后顾断言'), capture: false }
    }
    if (rest.startsWith('?>')) {
      consume(2)
      return { label: this.L('atomicGroup', '原子分组（不回溯）'), capture: false }
    }

    // ② 命名捕获：(?<name> 与 Python / .NET 风格 (?P<name>
    const named = /^\?(?:P)?<([^>]*)>/.exec(rest)
    if (named) {
      consume(named[0].length)
      return { label: this.L('namedCapture', `命名捕获组 ${named[1]}`, { name: named[1] }), capture: true }
    }

    // ③ 前瞻：(?= (?! —— 必须在命名捕获之后判断（`?<=` 已先处理）
    if (rest.startsWith('?=')) {
      consume(2)
      return { label: this.L('lookaheadPositive', '正向前瞻断言'), capture: false }
    }
    if (rest.startsWith('?!')) {
      consume(2)
      return { label: this.L('lookaheadNegative', '负向前瞻断言'), capture: false }
    }

    // ④ 非捕获 / 内联标志：(?: 与 (?imsx-imsx: 与 (?imsx-imsx)
    if (rest.startsWith('?:')) {
      consume(2)
      return { label: this.L('nonCapturing', '非捕获组'), capture: false }
    }
    const inlineFlags = /^\?([imnsxU]*[-]?[imnsxU]*)(:|\))/.exec(rest)
    if (inlineFlags) {
      const flags = inlineFlags[1]
      // 只消费到 ':'，让分组体的解析照常进行；`)` 结尾的「空组」也当 0 宽处理
      consume(flags.length > 0 ? flags.length + 1 : 1)
      if (inlineFlags[2] === ')') {
        // (?i) 这种没有分组体的形式：把闭括号「还回去」，外层 parseAlt 会立刻结束
        this.pos -= 1
        return { label: this.L('inlineFlags', `内联标志 ${flags || this.L('defaultFlags', '默认')}`, { flags: flags || this.L('defaultFlags', '默认') }), capture: false }
      }
      return { label: this.L('flaggedGroup', `带标志组 ${flags}`, { flags }), capture: false }
    }

    // ⑤ 条件分组（.NET）(?（name）yes|no —— 结构复杂，按未知扩展处理并跳过前缀
    const conditional = /^\?\(([^)]*)\)/.exec(rest)
    if (conditional) {
      consume(conditional[0].length)
      return { label: this.L('conditionalGroup', `条件分组 (${conditional[1]})`, { name: conditional[1] }), capture: false }
    }

    // ⑥ 兜底：未知扩展写法。吃掉 '?'，其余交给分组体解析，避免整图失败。
    consume(1)
    return { label: this.L('extendedGroup', '扩展分组'), capture: false }
  }

  /** 返回预览内容。 */
  private peek(): string | undefined {
    return this.src[this.pos]
  }

  /** 返回下一个。 */
  private next(): string | undefined {
    return this.src[this.pos++]
  }
}

/** or 表达式：外层数组每个元素是一条分支，内层是该分支的原子序列 */
type Alt = Quantified[][]

/** 解析 Railroad。 */
export function parseRailroad(pattern: string, labels: RailroadLabels = {}): Alt {
  if (!pattern) throw new RailroadParseError('emptyPattern')
  return new Parser(pattern, labels).parse()
}

/* 布局与 SVG 生成                                                             */

const BOX_PAD_X = 8
const CHAR_W = 8 // 单字符估算宽（标签都是短文本，不做精确测宽）
const ROW_GAP = 12
const COL_GAP = 10
const PATH_COLOR = 'var(--el-color-primary)'
const BOX_STROKE = 'var(--el-border-color)'
const TEXT_COLOR = 'var(--el-text-color-primary)'

interface Box {
  /** 节点占位宽（像素，按标签字数估算，用于排版不用于测量） */
  width: number
  /** 节点占位高（像素，固定 26） */
  height: number
  /** 以给定左上角坐标生成该节点的 SVG 片段 */
  svg: (x: number, y: number) => string
}

/** 盒子：圆角矩形 + 居中文本 */
function labelBox(label: string, variant: 'plain' | 'anchor' | 'escape' | 'negclass' | 'group-label' = 'plain'): Box {
  const width = Math.max(label.length * CHAR_W + BOX_PAD_X * 2, 34)
  const height = 26
  const stroke =
    variant === 'anchor'
      ? 'var(--el-color-warning)'
      : variant === 'escape'
        ? 'var(--el-color-success)'
        : variant === 'negclass'
          ? 'var(--el-color-danger)'
          : BOX_STROKE
  const fill = variant === 'plain' ? 'var(--el-fill-color-light)' : 'var(--el-bg-color-overlay)'
  return {
    width,
    height,
    svg: (x, y) =>
      `<g><rect x="${x}" y="${y}" width="${width}" height="${height}" rx="6" fill="${fill}" stroke="${stroke}"/>` +
      `<text x="${x + width / 2}" y="${y + height / 2 + 4.5}" text-anchor="middle" font-size="12" fill="${TEXT_COLOR}" font-family="Consolas, monospace">${escapeXml(label)}</text></g>`,
  }
}

/** 转义 XML。 */
function escapeXml(s: string): string {
  return s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;')
}

const hline = (x1: number, y: number, x2: number): string =>
  `<line x1="${x1}" y1="${y}" x2="${x2}" y2="${y}" stroke="${PATH_COLOR}" stroke-width="1.5"/>`

/** 布局一个带量词的项 */
function layoutQuantified(item: Quantified): Box {
  const inner = layoutAtom(item.atom)
  const q = item.quant
  if (!q) return inner

  const lazyMark = q.lazy ? '?' : ''
  const quantLabel =
    q.max === Infinity
      ? q.min === 0
        ? `*${lazyMark}`
        : q.min === 1
          ? `+${lazyMark}`
          : `{${q.min},}${lazyMark}`
      : q.max === 1
        ? `?${lazyMark}`
        : `{${q.min},${q.max === Infinity ? '' : q.max}}${lazyMark}`
  const qBox = labelBox(quantLabel, 'plain')

  // 主体 + 顶部回环（重复）+（min=0 时）底部旁路（可跳过）
  const width = inner.width + COL_GAP + qBox.width
  const needLoop = q.max > 1 || q.max === Infinity
  const height = inner.height + (needLoop ? 18 : 0) + (q.min === 0 ? 14 : 0)

  return {
    width,
    height,
    svg: (x, y) => {
      let s = ''
      const topPad = needLoop ? 18 : 0
      const bodyY = y + topPad
      s += inner.svg(x, bodyY)
      const midY = bodyY + inner.height / 2
      s += qBox.svg(x + inner.width + COL_GAP, bodyY + inner.height / 2 - qBox.height / 2)
      if (needLoop) {
        // 顶部回环：从量词盒上边 → 绕到主体上边
        const loopY = y + 6
        const qx = x + inner.width + COL_GAP + qBox.width / 2
        s += `<path d="M ${qx} ${bodyY} L ${qx} ${loopY} L ${x + inner.width / 2} ${loopY} L ${x + inner.width / 2} ${bodyY}" fill="none" stroke="${PATH_COLOR}" stroke-width="1.5"/>`
        s += `<path d="M ${x + inner.width / 2 - 4} ${bodyY - 5} L ${x + inner.width / 2} ${bodyY} L ${x + inner.width / 2 + 4} ${bodyY - 5}" fill="none" stroke="${PATH_COLOR}" stroke-width="1.5"/>`
      }
      if (q.min === 0) {
        // 底部旁路：跳过整个项
        const bypassY = y + height - 6
        s += `<path d="M ${x} ${midY} L ${x} ${bypassY} L ${x + width} ${bypassY} L ${x + width} ${midY}" fill="none" stroke="${PATH_COLOR}" stroke-width="1.5" stroke-dasharray="4 3"/>`
      }
      return s
    },
  }
}

/** 布局一个原子（不含量词） */
function layoutAtom(atom: Atom): Box {
  switch (atom.kind) {
    case 'terminal': {
      const variant = atom.cls === 'anchor' ? 'anchor' : atom.cls === 'escape' ? 'escape' : 'plain'
      return labelBox(atom.label, variant)
    }
    case 'charclass':
      return labelBox(atom.label, atom.negated ? 'negclass' : 'escape')
    case 'group':
      return layoutGroup(atom)
    case 'sequence':
      return layoutRow(atom.items.map(layoutQuantified))
    case 'alternation':
      return layoutAlt(atom.branches)
  }
}

/** 分组：内容外画一个圆角框，左上角小标签 */
function layoutGroup(atom: Extract<Atom, { kind: 'group' }>): Box {
  const body = layoutAlt(atom.body)
  const LABEL_H = 16
  const width = body.width + 16
  const height = body.height + LABEL_H + 10
  const stroke = atom.capture ? 'var(--el-color-primary-light-5)' : 'var(--el-border-color)'
  return {
    width,
    height,
    svg: (x, y) => {
      const bx = x + 8
      const by = y + LABEL_H
      let s = `<rect x="${bx}" y="${by}" width="${body.width}" height="${body.height}" rx="10" fill="none" stroke="${stroke}" stroke-dasharray="${atom.capture ? '' : '4 3'}"/>`
      s += `<text x="${bx + 2}" y="${y + 11}" font-size="10.5" fill="var(--el-text-color-secondary)">${escapeXml(atom.label)}</text>`
      s += body.svg(bx, by)
      return s
    },
  }
}

/** 水平串联：垂直居中对齐 */
function layoutRow(boxes: Box[]): Box {
  if (boxes.length === 0) return { width: 12, height: 20, svg: (x, y) => hline(x, y + 10, x + 12) }
  if (boxes.length === 1) return boxes[0]
  const width = boxes.reduce((a, b) => a + b.width, 0) + COL_GAP * (boxes.length - 1)
  const height = Math.max(...boxes.map((b) => b.height))
  const mids = boxes.map((b) => b.height / 2)
  return {
    width,
    height,
    svg: (x, y) => {
      let s = ''
      let cx = x
      const centerY = y + height / 2
      boxes.forEach((b, i) => {
        const by = centerY - mids[i]
        s += b.svg(cx, by)
        if (i < boxes.length - 1) {
          s += hline(cx + b.width, centerY, cx + b.width + COL_GAP)
        }
        cx += b.width + COL_GAP
      })
      return s
    },
  }
}

/** 竖排分支（「或」）：左侧汇聚点 + 右侧分发点 */
function layoutAlt(branches: Quantified[][]): Box {
  const rows = branches.map((branch) => layoutRow(branch.map(layoutQuantified)))
  if (rows.length === 1) return rows[0]
  const width = Math.max(...rows.map((r) => r.width)) + 32
  const height = rows.reduce((a, b) => a + b.height, 0) + ROW_GAP * (rows.length - 1)
  return {
    width,
    height,
    svg: (x, y) => {
      let s = ''
      const midX = x + 16
      const rightX = x + width - 16
      const centerY = y + height / 2
      let cy = y
      rows.forEach((row) => {
        const rowMid = cy + row.height / 2
        s += row.svg(midX, cy)
        s += hline(midX, rowMid, midX + 0.1)
        s += hline(midX + row.width, rowMid, rightX)
        // 斜线连接到中点
        s += `<line x1="${midX}" y1="${rowMid}" x2="${midX}" y2="${rowMid}" stroke="${PATH_COLOR}" stroke-width="1.5"/>`
        s += `<line x1="${midX}" y1="${centerY}" x2="${midX}" y2="${rowMid}" stroke="${PATH_COLOR}" stroke-width="1.5"/>`
        s += `<line x1="${rightX}" y1="${rowMid}" x2="${rightX}" y2="${centerY}" stroke="${PATH_COLOR}" stroke-width="1.5"/>`
        cy += row.height + ROW_GAP
      })
      s += hline(x, centerY, midX)
      s += hline(rightX, centerY, x + width)
      return s
    },
  }
}

export interface RailroadLayout {
  /** 画布内容宽度（像素，含左右 14px 留白；可能超过传入的 maxWidth） */
  width: number
  /** 画布内容高度（像素，含上下 14px 留白） */
  height: number
  /** 完整 SVG 片段文本，由页面直接 v-html 渲染 */
  svg: string
}

/**
 * 渲染 Railroad。
 *
 * @param pattern 正则表达式。
 * @param maxWidth 布局可用宽度。**只用于布局排布，不做任何缩放** ——
 *   长表达式会把节点排得更宽（配合调用方的自适应宽度 → 容器横向滚动），
 *   而不是把整张图压缩。压缩会让文字一起变小，长正则的可视化就废了。
 * @param labels 节点标签文案。
 */
export function renderRailroad(
  pattern: string,
  maxWidth = 980,
  labels: RailroadLabels = {},
): RailroadLayout {
  const alt = parseRailroad(pattern, labels)
  const box = layoutAlt(alt)
  const pad = 14
  const height = box.height + pad * 2
  const contentWidth = box.width + pad * 2

  // 🔴 2026-10-27 按 UI/UX 优化方案：删掉原来的
  //    `const scale = contentWidth > maxWidth ? maxWidth / contentWidth : 1`。
  //    那段会把整张图（含 12px 文字）等比缩小 —— 长正则下文字变得几乎看不清。
  //    现在：**永不缩放**，宽度不够就由容器横向滚动承载；
  //    maxWidth 仅作为布局排布的参考宽度保留。
  void maxWidth

  const svg = `<g transform="translate(${pad}, ${pad})">${box.svg(0, 0)}</g>`
  return { width: Math.round(contentWidth), height: Math.round(height), svg }
}
