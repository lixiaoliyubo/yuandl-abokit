/**
 * 正则 railroad 语法图 —— 纯前端零依赖
 * ----------------------------------------------------------------------------
 * 自写解析器（支持常用子集：字面量 / 转义类 \d\w\s\b、字符类 [...]、
 * 分组 ( ) (?: ) (?<name> ) (?= ) (?! ) (?<= ) (?<! )、锚 ^ $、
 * 量词 * + ? {n} {n,} {n,m}（含懒惰 ?）、「或」|）→ 布局成 SVG 片段。
 *
 * 布局模型：每个节点产出 { width, height, svg(x, y) }；
 * 进出点统一在节点左/右垂直中点，节点间用水平线连接。
 */

export interface RailroadParseError {
  message: string
}

type Atom =
  | { kind: 'terminal'; label: string; cls?: 'anchor' | 'escape' | 'literal' }
  | { kind: 'charclass'; label: string; negated: boolean }
  | { kind: 'group'; label: string; body: Alt; capture: boolean }
  | { kind: 'sequence'; items: Quantified[] }
  | { kind: 'alternation'; branches: Quantified[][] }

interface Quantified {
  atom: Atom
  quant: { min: number; max: number; lazy: boolean } | null
}

/* -------------------------------------------------------------------------- */
/* 解析                                                                        */
/* -------------------------------------------------------------------------- */

class Parser {
  private pos = 0

  constructor(private readonly src: string) {}

  parse(): Alt {
    const alt = this.parseAlt()
    if (this.pos < this.src.length) {
      throw new Error(`无法解析的位置：${this.src.slice(this.pos, this.pos + 10)}…（多为不配对的括号）`)
    }
    return alt
  }

  private parseAlt(): Alt {
    const branches: Quantified[][] = [this.parseSeq()]
    while (this.peek() === '|') {
      this.pos++
      branches.push(this.parseSeq())
    }
    return branches
  }

  private parseSeq(): Quantified[] {
    const items: Quantified[] = []
    while (this.pos < this.src.length && this.peek() !== '|' && this.peek() !== ')') {
      items.push(this.parseQuantified())
    }
    return items
  }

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
        if (max < min) throw new Error(`量词区间无效：{${m[1]},${m[2]}}`)
        quant = { min, max, lazy: false }
      }
    }
    if (quant && this.peek() === '?') {
      this.pos++
      quant = { ...quant, lazy: true }
    }
    return { atom, quant }
  }

  private parseAtom(): Atom {
    const ch = this.next()
    if (ch === undefined) throw new Error('表达式意外结束')
    if (ch === '(') {
      // 分组前缀
      let label = '捕获组'
      let capture = true
      if (this.peek() === '?') {
        const m = /^\(\?((?:<[A-Za-z0-9_-]+>)|[:=!>]|<=|<!)/.exec(this.src.slice(this.pos))
        if (!m) throw new Error(`无法识别的分组语法：${this.src.slice(this.pos, this.pos + 8)}`)
        this.pos += m[0].length - 1 // 已消费 '(' 与前缀
        const head = m[1]
        if (head.startsWith('<')) {
          if (head.startsWith('<=') || head.startsWith('<!')) {
            label = head.startsWith('<=') ? '正向后顾断言' : '负向后顾断言'
            capture = false
          } else {
            label = `命名捕获组 ${head.slice(1, -1)}`
          }
        } else {
          capture = false
          label =
            head === ':' ? '非捕获组' : head === '=' ? '正向前瞻断言' : head === '!' ? '负向前瞻断言' : '原子分组'
        }
      }
      const body = this.parseAlt()
      if (this.next() !== ')') throw new Error('括号不配对：缺少 )')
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
      if (!label.endsWith(']')) throw new Error('字符类不配对：缺少 ]')
      return { kind: 'charclass', label, negated }
    }
    if (ch === '\\') {
      const esc = this.next()
      if (esc === undefined) throw new Error('反斜杠后缺少字符')
      return { kind: 'terminal', label: `\\${esc}`, cls: 'escape' }
    }
    if (ch === '^' || ch === '$') {
      return { kind: 'terminal', label: ch, cls: 'anchor' }
    }
    if (ch === '.') {
      return { kind: 'terminal', label: '任意字符', cls: 'escape' }
    }
    // 普通字符（含转义的元字符展示）
    return { kind: 'terminal', label: ch === ch ? (ch === ' ' ? '␣' : ch) : ch }
  }

  private peek(): string | undefined {
    return this.src[this.pos]
  }

  private next(): string | undefined {
    return this.src[this.pos++]
  }
}

type Alt = Quantified[][]

export function parseRailroad(pattern: string): Alt {
  if (!pattern) throw new Error('请输入正则表达式')
  return new Parser(pattern).parse()
}

/* -------------------------------------------------------------------------- */
/* 布局与 SVG 生成                                                             */
/* -------------------------------------------------------------------------- */

const BOX_PAD_X = 8
const CHAR_W = 8 // 单字符估算宽（标签都是短文本，不做精确测宽）
const ROW_GAP = 12
const COL_GAP = 10
const PATH_COLOR = 'var(--el-color-primary)'
const BOX_STROKE = 'var(--el-border-color)'
const TEXT_COLOR = 'var(--el-text-color-primary)'

interface Box {
  width: number
  height: number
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
  width: number
  height: number
  svg: string
}

/** 解析 + 布局：直接产出可插入 SVG 的内容（含外边距）。 */
export function renderRailroad(pattern: string, maxWidth = 980): RailroadLayout {
  const alt = parseRailroad(pattern)
  const box = layoutAlt(alt)
  const pad = 14
  const height = box.height + pad * 2

  // 宽度超限时横向缩放（railroad 图不做换行，缩放保可读）
  const contentWidth = box.width + pad * 2
  const scale = contentWidth > maxWidth ? maxWidth / contentWidth : 1

  const svg = `<g transform="translate(${pad}, ${pad}) scale(${scale})">${box.svg(0, 0)}</g>`
  return { width: Math.round(contentWidth * scale), height: Math.round(height), svg }
}
