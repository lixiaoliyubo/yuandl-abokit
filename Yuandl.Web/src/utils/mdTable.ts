/**
 * Markdown 表格生成
 * ----------------------------------------------------------------------------
 * 从 CSV / TSV（或从 Excel 直接复制）生成 Markdown 表格。
 * 需求很具体：**列宽对齐**。手写 `|---|---|` 之后每列还要数字符数补齐，
 * 十几列时几乎不可能手做，而对了齐的表格在源码里可读性差一个量级。
 *
 * ## 对齐的宽度按什么算
 * 按 `string-width` 的口径 —— **中日韩字符算 2 列**（全角），其余算 1 列。
 * 为什么不用 `String.length`：Markdown 源码里 `| 中文 |` 的视觉宽度是 ASCII 的两倍，
 * 按码点补空格会得到歪的表格。emoji 等宽字符统一按 2 处理（近似即可，Markdown 里少用）。
 *
 * ## 转义
 * 单元格里的 `|` 必须转义成 `\|`，否则会把表格撑裂；换行统一换成 `<br>`（Markdown 表格
 * 不支持单元格内换行）。这两条是「粘进去就裂」的最常见原因，故默认开启。
 */

/* -------------------------------------------------------------------------- */
/* 类型                                                                        */
/* -------------------------------------------------------------------------- */

/** 列对齐方式 */
export type ColumnAlign = 'left' | 'center' | 'right' | 'none'

/** 生成选项 */
export interface MdTableOptions {
  /** 是否把第一行当表头 */
  headerRow: boolean
  /** 是否对齐（补齐空格）。关掉后输出最紧凑的写法 */
  pad: boolean
  /** 默认对齐 */
  align: ColumnAlign
  /** 是否转义单元格里的 `|` */
  escapePipe: boolean
  /** 单元格内换行替换成这个标记 */
  lineBreakMark: string
  /** 是否删除空行 */
  skipEmpty: boolean
  /** 首尾是否保留 `|`（有的风格不写首尾竖线） */
  leadingPipe: boolean
}

/* -------------------------------------------------------------------------- */
/* 宽度                                                                        */
/* -------------------------------------------------------------------------- */

/**
 * 显示宽度：CJK / 全角 / emoji 算 2，其余算 1。
 *
 * 判断依据是 Unicode 区段（不引 `string-width` 包，那会带进 emoji 正则表 ~12KB）。
 * 覆盖本项目会遇到的场景：中日韩、全角标点、常见 emoji 与符号。
 */
export function displayWidth(text: string): number {
  let width = 0
  for (const char of text) {
    const code = char.codePointAt(0) ?? 0
    width += isWide(code) ? 2 : 1
  }
  return width
}

/** 判断是否宽。 */
function isWide(code: number): boolean {
  return (
    // CJK 统一表意文字
    (code >= 0x4e00 && code <= 0x9fff) ||
    // 扩展 A
    (code >= 0x3400 && code <= 0x4dbf) ||
    // 扩展 B 及以后（星形平面）
    (code >= 0x20000 && code <= 0x3ffff) ||
    // 中文标点 + 全角字符
    (code >= 0x3000 && code <= 0x303f) ||
    (code >= 0xff00 && code <= 0xffef) ||
    // 平假名 / 片假名
    (code >= 0x3040 && code <= 0x30ff) ||
    // 韩文
    (code >= 0xac00 && code <= 0xd7af) ||
    // 常见符号与 emoji（粗略：把 0x1F300 起的 emoji 段都算宽）
    (code >= 0x1f300 && code <= 0x1faff) ||
    (code >= 0x2600 && code <= 0x27bf) ||
    // 全角空格之外的各种「宽度歧义」字符按窄处理，避免过度补位
    false
  )
}

/* -------------------------------------------------------------------------- */
/* 解析分隔文本                                                                 */
/* -------------------------------------------------------------------------- */

export interface ParsedTable {
  rows: string[][]
  /** 列数（取最宽行） */
  columns: number
  /** 各行列数不一致的提示（词条 key + 插值参数，由页面翻译） */
  notes: MdTableNote[]
}

/**
 * 解析提示。
 *
 * 🔴 只存**词条 key**与插值参数，不存文案 —— 文案在 `locales/pages/mdTable.ts`
 *    里成对维护（中/英），页面用 `t(note.key, note.params)` 渲染。
 */
export interface MdTableNote {
  /** 词条 key，如 `pages.mdTable.notesUnevenColumns` */
  key: string
  /** 插值参数 */
  params?: Record<string, unknown>
}

/**
 * 解析 CSV / TSV / 管道分隔的行文本。
 *
 * 支持 RFC 4180 的引号内分隔符与换行（Excel 复制出来的单元格含逗号时会带引号）。
 * 不做类型推断 —— 表格生成只要字符串。
 */
export function parseDelimited(text: string, delimiter: string): ParsedTable {
  const notes: MdTableNote[] = []
  const source = text.replace(/\r\n?/g, '\n')
  if (!source.trim()) {
    return { rows: [], columns: 0, notes }
  }

  const rows: string[][] = []
  let row: string[] = []
  let field = ''
  let inQuotes = false
  let index = 0

  /** 处理推送字段。 */
  const pushField = (): void => {
    row.push(field)
    field = ''
  }
  /** 处理推送行。 */
  const pushRow = (): void => {
    pushField()
    rows.push(row)
    row = []
  }

  while (index < source.length) {
    const char = source[index]

    if (inQuotes) {
      if (char === '"') {
        if (source[index + 1] === '"') {
          field += '"'
          index += 2
          continue
        }
        inQuotes = false
        index++
        continue
      }
      field += char
      index++
      continue
    }

    if (char === '"' && field.length === 0) {
      inQuotes = true
      index++
      continue
    }
    if (char === delimiter) {
      pushField()
      index++
      continue
    }
    if (char === '\n') {
      pushRow()
      index++
      continue
    }
    field += char
    index++
  }
  // 收尾：最后一行没有换行时也要落
  if (field.length > 0 || row.length > 0) {
    pushRow()
  }

  // 去掉完全空的行
  const cleaned = rows.filter((item) => item.some((cell) => cell.trim().length > 0))
  const columns = cleaned.reduce((max, item) => Math.max(max, item.length), 0)

  const uneven = cleaned.filter((item) => item.length !== columns).length
  if (uneven > 0) {
    notes.push({
      key: 'pages.mdTable.notesUnevenColumns',
      params: { uneven, columns },
    })
  }

  return { rows: cleaned.map((item) => [...item, ...Array(Math.max(0, columns - item.length)).fill('')]), columns, notes }
}

/** 猜测分隔符：看第一行里谁出现得多（Tab > 分号 > 逗号 > 竖线） */
export function guessDelimiter(text: string): string {
  const firstLine = text.split(/\r?\n/).find((line) => line.trim().length > 0) ?? ''
  const candidates: Array<[string, number]> = [
    ['\t', (firstLine.match(/\t/g) ?? []).length],
    [';', (firstLine.match(/;/g) ?? []).length],
    [',', (firstLine.match(/,/g) ?? []).length],
    ['|', (firstLine.match(/\|/g) ?? []).length],
  ]
  candidates.sort((a, b) => b[1] - a[1])
  return candidates[0][1] > 0 ? candidates[0][0] : ','
}

/* -------------------------------------------------------------------------- */
/* 生成                                                                        */
/* -------------------------------------------------------------------------- */

/** 单元格规整：去首尾空白、内部换行替换、转义竖线 */
function normalizeCell(value: string, options: MdTableOptions): string {
  let cell = value.trim()
  // 换行 → 标记（Markdown 表格不支持单元格内换行）
  cell = cell.replace(/\r\n?|\n/g, options.lineBreakMark)
  if (options.escapePipe) {
    // 先保护已有的 `\|`，避免二次转义
    cell = cell.replace(/\\\|/g, '\u0000').replace(/\|/g, '\\|').replace(/\u0000/g, '\\|')
  }
  return cell
}

/** 对齐标记分隔行 */
function alignRow(aligns: ColumnAlign[], widths: number[], pad: boolean, leadingPipe: boolean): string {
  const cells = aligns.map((align, index) => {
    const width = Math.max(3, widths[index] + (pad ? 0 : 0))
    if (align === 'center') {
      return `:${'-'.repeat(Math.max(1, width - 2))}:`
    }
    if (align === 'right') {
      return `${'-'.repeat(Math.max(2, width - 1))}:`
    }
    if (align === 'left') {
      return `:${'-'.repeat(Math.max(2, width - 1))}`
    }
    return '-'.repeat(width)
  })
  return leadingPipe ? `| ${cells.join(' | ')} |` : `${cells.join(' | ')}`
}

/** 补齐到指定显示宽度 */
function padCell(text: string, width: number, align: ColumnAlign): string {
  const current = displayWidth(text)
  const diff = Math.max(0, width - current)
  if (diff === 0) {
    return text
  }
  if (align === 'right') {
    return ' '.repeat(diff) + text
  }
  if (align === 'center') {
    const left = Math.floor(diff / 2)
    return ' '.repeat(left) + text + ' '.repeat(diff - left)
  }
  return text + ' '.repeat(diff)
}

/**
 * 生成 Markdown 表格。
 *
 * `aligns` 可为每列单独指定，缺省用 `options.align`。
 */
export function buildMarkdownTable(
  table: ParsedTable,
  options: MdTableOptions,
  aligns: ColumnAlign[] = [],
): string {
  if (table.rows.length === 0 || table.columns === 0) {
    return ''
  }

  const resolvedAlign: ColumnAlign[] = Array.from({ length: table.columns }, (_unused, index) => aligns[index] ?? options.align)

  // 按选项决定表头与数据行
  const headerRow = options.headerRow ? table.rows[0] : undefined
  const bodyRows = options.headerRow ? table.rows.slice(1) : table.rows

  // 单元格规整
  const header = headerRow ? headerRow.map((cell) => normalizeCell(cell, options)) : Array.from({ length: table.columns }, () => '')
  const body = bodyRows.map((row) => row.map((cell) => normalizeCell(cell, options)))

  // 列宽 = 该列所有单元格的最大显示宽度（含表头）
  const widths = Array.from({ length: table.columns }, (_unused, index) => {
    let max = displayWidth(header[index] ?? '')
    for (const row of body) {
      max = Math.max(max, displayWidth(row[index] ?? ''))
    }
    return Math.max(max, 3)
  })

  /** 渲染行。 */
  const renderRow = (cells: string[]): string => {
    const padded = cells.map((cell, index) => (options.pad ? padCell(cell, widths[index], resolvedAlign[index]) : cell))
    if (!options.pad) {
      // 不对齐时也至少留一个空格，否则 `|---|` 与内容粘在一起不好读
      const joined = padded.map((cell) => (cell.length > 0 ? ` ${cell} ` : ' ')).join('|')
      return options.leadingPipe ? `|${joined}|` : joined
    }
    return options.leadingPipe ? `| ${padded.join(' | ')} |` : `${padded.join(' | ')}`
  }

  const lines: string[] = []
  if (options.headerRow) {
    lines.push(renderRow(header))
    // 分隔行按列宽生成，保证两边竖线对齐
    const divider = widths.map((width, index) => {
      const align = resolvedAlign[index]
      if (align === 'center') {
        return `:${'-'.repeat(Math.max(1, width - 2))}:`
      }
      if (align === 'right') {
        return `${'-'.repeat(Math.max(2, width - 1))}:`
      }
      if (align === 'left') {
        return `:${'-'.repeat(Math.max(2, width - 1))}`
      }
      return '-'.repeat(width)
    })
    const dividerLine = options.leadingPipe ? `| ${divider.join(' | ')} |` : divider.join(' | ')
    lines.push(dividerLine)
  }
  for (const row of body) {
    lines.push(renderRow(row))
  }

  // 无表头时补一行对齐标记（Markdown 语法要求表格必须有分隔行）
  if (!options.headerRow) {
    lines.splice(1, 0, alignRow(resolvedAlign, widths, options.pad, options.leadingPipe))
  }

  return lines.join('\n')
}

/* -------------------------------------------------------------------------- */
/* 反向：Markdown 表格 → 数据                                                  */
/* -------------------------------------------------------------------------- */

/**
 * 把 Markdown 表格解析回二维数组（便于「已有表格改列宽/改对齐」）。
 * 只处理标准管道表格，忽略对齐行。
 */
export function parseMarkdownTable(text: string): ParsedTable {
  const lines = text
    .replace(/\r\n?/g, '\n')
    .split('\n')
    .map((line) => line.trim())
    .filter((line) => line.startsWith('|') || line.includes('|'))
  if (lines.length === 0) {
    return { rows: [], columns: 0, notes: [] }
  }

  /** 拆分行。 */
  const splitRow = (line: string): string[] => {
    let body = line
    if (body.startsWith('|')) {
      body = body.slice(1)
    }
    if (body.endsWith('|')) {
      body = body.slice(0, -1)
    }
    // 按未转义的 `|` 切
    const cells: string[] = []
    let cell = ''
    for (let index = 0; index < body.length; index++) {
      const char = body[index]
      if (char === '\\' && body[index + 1] === '|') {
        cell += '|'
        index++
        continue
      }
      if (char === '|') {
        cells.push(cell.trim())
        cell = ''
        continue
      }
      cell += char
    }
    cells.push(cell.trim())
    return cells
  }

  /** 判断是否 Divider。 */
  const isDivider = (line: string): boolean => /^\|?\s*:?-{1,}:?\s*(\|\s*:?-{1,}:?\s*)*\|?$/.test(line)

  const rows: string[][] = []
  const notes: MdTableNote[] = []
  for (const line of lines) {
    if (isDivider(line)) {
      continue
    }
    rows.push(splitRow(line))
  }
  const columns = rows.reduce((max, row) => Math.max(max, row.length), 0)
  if (rows.some((row) => row.length !== columns)) {
    notes.push({ key: 'pages.mdTable.notesUnevenRows' })
  }
  return {
    rows: rows.map((row) => [...row, ...Array(Math.max(0, columns - row.length)).fill('')]),
    columns,
    notes,
  }
}

/* -------------------------------------------------------------------------- */
/* 示例                                                                        */
/* ------------------------------------------------------------------------- */

export const DEFAULT_OPTIONS: MdTableOptions = {
  headerRow: true,
  pad: true,
  align: 'none',
  escapePipe: true,
  lineBreakMark: '<br>',
  skipEmpty: true,
  leadingPipe: true,
}

export const DEMO_CSV = `工具,分类,是否需要宿主,说明
JSON 格式化,数据格式,否,浏览器内完成
端口扫描,调试,是,TCP Connect 探测
磁盘空间分析,管理,是,递归统计 + 树图
哈希生成器,工具,否,MD5/SHA 全套 + CRC32`

export const DEMO_WIDE_CSV = `字段,类型,必填,说明,示例
id,string,是,唯一标识,UUID v4
name,string,是,显示名称,源动力开发者工具箱
tags,string[],否,标签列表,"devtools, wpf, vue3"
author,object,否,"作者信息（见 author 定义）",{"login":"lixiaoliyubo"}`
