/**
 * Markdown → Word（docx）转换（#45）。
 *
 * 只做**结构化转换**（标题 / 段落 / 列表 / 表格 / 代码块 / 引用 / 分隔线 / 行内样式），
 * 不引完整 Markdown 引擎：这里要的是「交给人看的 Word」，
 * 而 CommonMark 里大量边角语义（HTML 块、脚注、定义列表）在 Word 里没有对应物。
 *
 * docx 包**动态 import**（约 400KB），不进首屏 chunk。
 */

/** 解析后的块级节点 */
export type MdBlock =
  | { type: 'heading'; level: number; text: string }
  | { type: 'paragraph'; text: string }
  | { type: 'list'; ordered: boolean; items: { level: number; text: string }[] }
  | { type: 'code'; lang: string; code: string }
  | { type: 'quote'; text: string }
  | { type: 'table'; header: string[]; rows: string[][]; align: MdAlign[] }
  | { type: 'hr' }

/** 表格列对齐 */
export type MdAlign = 'left' | 'center' | 'right'

/** 生成选项 */
export interface MdDocxOptions {
  /** 正文字体（中文名，如「微软雅黑」） */
  font: string
  /** 正文字号（pt） */
  fontSize: number
  /** 是否把第一个一级标题作为文档标题（居中加大） */
  titleFromHeading: boolean
}

/** 文档结构统计（页面右侧展示） */
export interface MdDocStats {
  /** 标题块数量（1~6 级合计） */
  headings: number
  /** 段落块数量 */
  paragraphs: number
  /** 列表项总条数（不是列表块数） */
  listItems: number
  /** 代码块数量 */
  codeBlocks: number
  /** 表格数量 */
  tables: number
  /** 引用块数量 */
  quotes: number
}

/** 是否以 ``` 开头/结尾 */
const FENCE = /^\s*(```+|~~~+)\s*([\w+-]*)\s*$/

/** 标题（# 后必须有空格） */
const HEADING = /^\s{0,3}(#{1,6})\s+(.*)$/

/** 分隔线 */
const HR = /^\s{0,3}([-*_])(?:\s*\1){2,}\s*$/

/** 无序列表项 */
const UL_ITEM = /^(\s*)[-*+]\s+(.*)$/

/** 有序列表项 */
const OL_ITEM = /^(\s*)\d+[.)]\s+(.*)$/

/** 引用 */
const QUOTE = /^\s{0,3}>\s?(.*)$/

/** 表格分隔行（|---|:--:|） */
const TABLE_SEPARATOR = /^\s*\|?[\s:|-]+\|[\s:|-]*$/

/**
 * 把 Markdown 解析成块序列。
 *
 * @param source Markdown 原文。
 * @returns 块序列（顺序与原文一致）。
 */
export function parseMarkdown(source: string): MdBlock[] {
  const lines = source.replace(/\r\n?/g, '\n').split('\n')
  const blocks: MdBlock[] = []
  let index = 0

  while (index < lines.length) {
    const line = lines[index]

    // 空行
    if (line.trim().length === 0) {
      index += 1
      continue
    }

    // 代码块
    const fence = FENCE.exec(line)
    if (fence) {
      const marker = fence[1][0]
      const lang = fence[2] ?? ''
      const buffer: string[] = []
      index += 1
      while (index < lines.length) {
        const current = lines[index]
        const closing = FENCE.exec(current)
        if (closing && closing[1][0] === marker) {
          index += 1
          break
        }

        buffer.push(current)
        index += 1
      }

      blocks.push({ type: 'code', lang, code: buffer.join('\n') })
      continue
    }

    // 标题
    const heading = HEADING.exec(line)
    if (heading) {
      blocks.push({ type: 'heading', level: heading[1].length, text: heading[2].trim() })
      index += 1
      continue
    }

    // 分隔线
    if (HR.test(line)) {
      blocks.push({ type: 'hr' })
      index += 1
      continue
    }

    // 表格（当前行含 |，下一行是分隔行）
    if (line.includes('|') && index + 1 < lines.length && isTableSeparator(lines[index + 1])) {
      const header = splitTableRow(line)
      const align = parseAlign(lines[index + 1])
      const rows: string[][] = []
      index += 2
      while (index < lines.length && lines[index].includes('|') && lines[index].trim().length > 0) {
        rows.push(splitTableRow(lines[index]))
        index += 1
      }

      blocks.push({ type: 'table', header, rows, align })
      continue
    }

    // 引用（连续多行合并）
    if (QUOTE.test(line)) {
      const buffer: string[] = []
      while (index < lines.length) {
        const match = QUOTE.exec(lines[index])
        if (!match) {
          break
        }

        buffer.push(match[1])
        index += 1
      }

      blocks.push({ type: 'quote', text: buffer.join('\n') })
      continue
    }

    // 列表（连续同类项，允许缩进层级）
    const ulMatch = UL_ITEM.exec(line)
    const olMatch = OL_ITEM.exec(line)
    if (ulMatch || olMatch) {
      const ordered = Boolean(olMatch) && !ulMatch
      const items: { level: number; text: string }[] = []
      while (index < lines.length) {
        const current = lines[index]
        const matched = ordered ? OL_ITEM.exec(current) : UL_ITEM.exec(current)
        if (!matched) {
          break
        }

        // 每 2 个空格算一级缩进（与主流 Markdown 习惯一致）
        const level = Math.min(Math.floor(matched[1].length / 2), 5)
        items.push({ level, text: matched[2].trim() })
        index += 1
      }

      blocks.push({ type: 'list', ordered, items })
      continue
    }

    // 段落（连续非空行合并，行间用空格连接以贴合中文断行习惯）
    const buffer: string[] = []
    while (index < lines.length) {
      const current = lines[index]
      if (
        current.trim().length === 0 ||
        FENCE.test(current) ||
        HEADING.test(current) ||
        HR.test(current) ||
        QUOTE.test(current) ||
        UL_ITEM.test(current) ||
        OL_ITEM.test(current) ||
        (current.includes('|') && index + 1 < lines.length && isTableSeparator(lines[index + 1]))
      ) {
        break
      }

      buffer.push(current.trim())
      index += 1
    }

    if (buffer.length > 0) {
      blocks.push({ type: 'paragraph', text: buffer.join(' ') })
    } else {
      // 兜底：这一行既不是块标记也不该被吞掉，按段落推进，避免死循环
      blocks.push({ type: 'paragraph', text: line.trim() })
      index += 1
    }
  }

  return blocks
}

/**
 * 统计块结构（页面展示「转换后会得到什么」）。
 *
 * @param blocks 块序列。
 */
export function statsOf(blocks: MdBlock[]): MdDocStats {
  const stats: MdDocStats = {
    headings: 0,
    paragraphs: 0,
    listItems: 0,
    codeBlocks: 0,
    tables: 0,
    quotes: 0,
  }

  for (const block of blocks) {
    switch (block.type) {
      case 'heading':
        stats.headings += 1
        break
      case 'paragraph':
        stats.paragraphs += 1
        break
      case 'list':
        stats.listItems += block.items.length
        break
      case 'code':
        stats.codeBlocks += 1
        break
      case 'table':
        stats.tables += 1
        break
      case 'quote':
        stats.quotes += 1
        break
      default:
        break
    }
  }

  return stats
}

/**
 * 是否为表格分隔行。
 *
 * @param line 待判定行。
 */
function isTableSeparator(line: string): boolean {
  return TABLE_SEPARATOR.test(line) && line.includes('-')
}

/**
 * 切分表格行（去掉首尾竖线，保留中间空单元格）。
 *
 * @param line 表格行。
 */
function splitTableRow(line: string): string[] {
  let text = line.trim()
  if (text.startsWith('|')) {
    text = text.slice(1)
  }

  if (text.endsWith('|')) {
    text = text.slice(0, -1)
  }

  return text.split('|').map((cell) => cell.trim())
}

/**
 * 解析对齐行（`:---` 左、`:---:` 中、`---:` 右）。
 *
 * @param line 分隔行。
 */
function parseAlign(line: string): MdAlign[] {
  return splitTableRow(line).map((cell) => {
    const left = cell.startsWith(':')
    const right = cell.endsWith(':')
    if (left && right) {
      return 'center'
    }

    return right ? 'right' : 'left'
  })
}

/**
 * 生成 .docx 二进制。
 *
 * @param blocks 解析后的块序列。
 * @param options 排版选项。
 * @returns docx 文件字节。
 */
export async function buildDocx(blocks: MdBlock[], options: MdDocxOptions): Promise<Uint8Array> {
  const docx = await import('docx')
  const {
    AlignmentType,
    BorderStyle,
    Document,
    ExternalHyperlink,
    HeadingLevel,
    LevelFormat,
    Packer,
    Paragraph,
    ShadingType,
    Table,
    TableCell,
    TableRow,
    TextRun,
    WidthType,
  } = docx

  // 空串兜底用字体英文名（Word 内置名，中文系统同样识别得到），避免生成出 font: '' 的非法样式；
  // 具体中文字体名由调用方以 UI 默认值传入，工具函数本身不硬编码语言相关文案
  const bodyFont = options.font.trim() || 'Microsoft YaHei'
  const bodySize = Math.max(8, Math.min(32, options.fontSize || 11)) * 2 // docx 用半磅
  const codeSize = bodySize - 2

  /** 行内解析：**粗体**、*斜体*、`代码`、[链接](url) */
  const inline = (
    text: string,
    extra: { bold?: boolean; italics?: boolean; color?: string; size?: number } = {},
  ): (InstanceType<typeof TextRun> | InstanceType<typeof ExternalHyperlink>)[] => {
    const runs: (InstanceType<typeof TextRun> | InstanceType<typeof ExternalHyperlink>)[] = []
    const pattern = /(\*\*[^*]+\*\*|__[^_]+__|`[^`]+`|\*[^*]+\*|_[^_]+_|\[[^\]]+\]\([^)]+\))/g
    let cursor = 0
    let match: RegExpExecArray | null = pattern.exec(text)
    const size = extra.size ?? bodySize

    while (match) {
      if (match.index > cursor) {
        runs.push(
          new TextRun({
            text: text.slice(cursor, match.index),
            font: bodyFont,
            size,
            bold: extra.bold,
            italics: extra.italics,
            color: extra.color,
          }),
        )
      }

      const token = match[0]
      if (token.startsWith('**') || token.startsWith('__')) {
        runs.push(
          new TextRun({
            text: token.slice(2, -2),
            font: bodyFont,
            size,
            bold: true,
            italics: extra.italics,
            color: extra.color,
          }),
        )
      } else if (token.startsWith('`')) {
        runs.push(
          new TextRun({
            text: token.slice(1, -1),
            font: 'Consolas',
            size,
            color: 'C7254E',
            bold: extra.bold,
          }),
        )
      } else if (token.startsWith('[')) {
        const link = /^\[([^\]]+)\]\(([^)]+)\)$/.exec(token)
        if (link) {
          runs.push(
            new ExternalHyperlink({
              link: link[2],
              children: [
                new TextRun({
                  text: link[1],
                  font: bodyFont,
                  size,
                  color: '0563C1',
                  underline: {},
                }),
              ],
            }),
          )
        } else {
          runs.push(new TextRun({ text: token, font: bodyFont, size, color: extra.color }))
        }
      } else {
        // *斜体* / _斜体_
        runs.push(
          new TextRun({
            text: token.slice(1, -1),
            font: bodyFont,
            size,
            italics: true,
            bold: extra.bold,
            color: extra.color,
          }),
        )
      }

      cursor = match.index + token.length
      match = pattern.exec(text)
    }

    if (cursor < text.length) {
      runs.push(
        new TextRun({
          text: text.slice(cursor),
          font: bodyFont,
          size,
          bold: extra.bold,
          italics: extra.italics,
          color: extra.color,
        }),
      )
    }

    return runs.length > 0 ? runs : [new TextRun({ text: '', font: bodyFont, size })]
  }

  const headingMap = [
    HeadingLevel.HEADING_1,
    HeadingLevel.HEADING_2,
    HeadingLevel.HEADING_3,
    HeadingLevel.HEADING_4,
    HeadingLevel.HEADING_5,
    HeadingLevel.HEADING_6,
  ]

  const children: (InstanceType<typeof Paragraph> | InstanceType<typeof Table>)[] = []
  let titleConsumed = false

  for (const block of blocks) {
    switch (block.type) {
      case 'heading': {
        const level = Math.min(Math.max(block.level, 1), 6)
        const isTitle = options.titleFromHeading && !titleConsumed && level === 1
        if (isTitle) {
          titleConsumed = true
          children.push(
            new Paragraph({
              alignment: AlignmentType.CENTER,
              spacing: { before: 0, after: 240 },
              children: [
                new TextRun({
                  text: block.text,
                  font: bodyFont,
                  size: bodySize + 10,
                  bold: true,
                }),
              ],
            }),
          )
          break
        }

        children.push(
          new Paragraph({
            heading: headingMap[level - 1],
            spacing: { before: level === 1 ? 240 : 200, after: 100 },
            children: inline(block.text),
          }),
        )
        break
      }

      case 'paragraph': {
        children.push(
          new Paragraph({
            spacing: { after: 120, line: 320 },
            children: inline(block.text),
          }),
        )
        break
      }

      case 'list': {
        for (const item of block.items) {
          children.push(
            new Paragraph({
              ...(block.ordered
                ? { numbering: { reference: 'md-ordered', level: item.level } }
                : { bullet: { level: item.level } }),
              spacing: { after: 60, line: 300 },
              children: inline(item.text),
            }),
          )
        }
        break
      }

      case 'code': {
        const codeLines = block.code.length === 0 ? [''] : block.code.split('\n')
        for (const codeLine of codeLines) {
          children.push(
            new Paragraph({
              shading: { type: ShadingType.CLEAR, fill: 'F5F5F5' },
              spacing: { after: 0, line: 260 },
              children: [
                new TextRun({
                  text: codeLine || ' ',
                  font: 'Consolas',
                  size: codeSize,
                }),
              ],
            }),
          )
        }

        // 代码块后留一点空
        children.push(new Paragraph({ spacing: { after: 120 }, children: [new TextRun({ text: '', size: bodySize })] }))
        break
      }

      case 'quote': {
        for (const quoteLine of block.text.split('\n')) {
          children.push(
            new Paragraph({
              indent: { left: 400 },
              spacing: { after: 60, line: 300 },
              border: {
                left: { style: BorderStyle.SINGLE, size: 12, color: 'CCCCCC', space: 8 },
              },
              children: inline(quoteLine, { italics: true, color: '555555' }),
            }),
          )
        }
        break
      }

      case 'table': {
        const columnCount = Math.max(block.header.length, ...block.rows.map((row) => row.length), 1)
        const cellWidth = Math.floor(100 / columnCount)

        const headerRow = new TableRow({
          tableHeader: true,
          children: Array.from({ length: columnCount }, (_, column) => {
            const text = block.header[column] ?? ''
            return new TableCell({
              width: { size: cellWidth, type: WidthType.PERCENTAGE },
              shading: { type: ShadingType.CLEAR, fill: 'F2F2F2' },
              children: [
                new Paragraph({
                  spacing: { after: 0 },
                  alignment: alignOf(block.align[column]),
                  children: inline(text, { bold: true }),
                }),
              ],
            })
          }),
        })

        const bodyRows = block.rows.map(
          (row) =>
            new TableRow({
              children: Array.from({ length: columnCount }, (_, column) => {
                const text = row[column] ?? ''
                return new TableCell({
                  width: { size: cellWidth, type: WidthType.PERCENTAGE },
                  children: [
                    new Paragraph({
                      spacing: { after: 0 },
                      alignment: alignOf(block.align[column]),
                      children: inline(text),
                    }),
                  ],
                })
              }),
            }),
        )

        children.push(
          new Table({
            width: { size: 100, type: WidthType.PERCENTAGE },
            rows: [headerRow, ...bodyRows],
          }),
        )
        children.push(new Paragraph({ spacing: { after: 120 }, children: [new TextRun({ text: '', size: bodySize })] }))
        break
      }

      case 'hr': {
        children.push(
          new Paragraph({
            spacing: { before: 120, after: 120 },
            border: { bottom: { style: BorderStyle.SINGLE, size: 6, color: 'CCCCCC', space: 1 } },
            children: [new TextRun({ text: '', size: bodySize })],
          }),
        )
        break
      }

      default:
        break
    }
  }

  const document = new Document({
    creator: 'Yuandl DevTools',
    title: 'Markdown 转 Word',
    numbering: {
      config: [
        {
          reference: 'md-ordered',
          levels: Array.from({ length: 6 }, (_, level) => ({
            level,
            format: LevelFormat.DECIMAL,
            text: `%${level + 1}.`,
            alignment: AlignmentType.START,
          })),
        },
      ],
    },
    styles: {
      default: {
        document: {
          run: { font: bodyFont, size: bodySize },
          paragraph: { spacing: { line: 320 } },
        },
      },
    },
    sections: [
      {
        properties: {
          page: {
            margin: { top: 1134, right: 1134, bottom: 1134, left: 1134 },
          },
        },
        children,
      },
    ],
  })

  const blob = await Packer.toBlob(document)
  return new Uint8Array(await blob.arrayBuffer())
}

/**
 * 对齐方式映射（Markdown 三档 → docx AlignmentType）。
 *
 * @param align Markdown 对齐。
 */
function alignOf(align: MdAlign | undefined): 'left' | 'center' | 'right' {
  if (align === 'center') {
    return 'center'
  }

  if (align === 'right') {
    return 'right'
  }

  return 'left'
}
