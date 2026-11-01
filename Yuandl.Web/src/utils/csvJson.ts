/**
 * CSV ↔ JSON 互转
 * 自己实现（不引 papaparse）：需求只有「按 RFC 4180 解析 / 序列化」两件事，
 * 引一个 5 万星的库只为这两百行不划算，而且本项目对第三方体积一直很克制。
 *
 * ## 解析规则（严格按 RFC 4180，外加若干现实妥协）
 *   · 分隔符可配（`,` / `;` / `\t` / `|`）；
 *   · 双引号包裹的字段内可含分隔符与换行；
 *   · 字段内的双引号用两个双引号转义（`""` → `"`）；
 *   · 行尾 CRLF / LF / CR 都吃；
 *   · **BOM 自动剥离** —— Excel 导出的 CSV 十有八九带 BOM，不剥第一列名会变成 `\uFEFFid`；
 *   · 字段数量不齐时按最宽行补齐（并在结果里给出提示），不抛异常。
 *
 * ## 转 JSON 的两个选项
 *   · **表头行**：第一行当字段名（关掉则用 `column1..n`）；
 *   · **类型推断**：纯数字/true/false/null 转成原生类型，否则保留字符串
 *     （Excel 里的身份证号/订单号是长数字，转成 number 会丢精度 —— 所以默认**不推断**）。
 */
import type { CodeLanguage } from './codeLanguages'
import { translate } from '@/locales'

/**
 * 🔴 i18n 说明：本文件的提示文案**不直接写死中文**，而是产出
 *    `{ key, params }` 结构，由页面用 `t('pages.csvJson.warnings.' + key, params)` 渲染。
 */
export interface CsvWarning {
  /** 词条 key 后缀（拼在 `pages.csvJson.warnings.` 之后） */
  key: string
  /** 词条插值参数 */
  params?: Record<string, unknown>
}

/** 分隔符预设（label 是词条 key —— 页面用 `t(labelKey)` 渲染） */
export const DELIMITERS = [
  { value: ',', labelKey: 'pages.csvJson.delimiters.comma' },
  { value: ';', labelKey: 'pages.csvJson.delimiters.semicolon' },
  { value: '\t', labelKey: 'pages.csvJson.delimiters.tab' },
  { value: '|', labelKey: 'pages.csvJson.delimiters.pipe' },
] as const

export type Delimiter = (typeof DELIMITERS)[number]['value']

/** 解析选项 */
export interface CsvParseOptions {
  /** 字段分隔符，单字符（`,` / `;` / 制表符 / `|`），须与文件实际一致 */
  delimiter: string
  /** 第一行是表头 */
  header: boolean
  /** 类型推断（默认关：长数字会丢精度） */
  inferTypes: boolean
  /** 跳过完全空白的行 */
  skipEmptyLines: boolean
  /** 缩进 */
  indent: number
}

export const DEFAULT_CSV_PARSE: CsvParseOptions = {
  delimiter: ',',
  header: true,
  inferTypes: false,
  skipEmptyLines: true,
  indent: 2,
}

/** 序列化选项 */
export interface CsvBuildOptions {
  /** 字段分隔符，单字符；写入时决定字段之间拼什么 */
  delimiter: string
  /** 包含表头行 */
  header: boolean
  /** 换行符 */
  newline: '\n' | '\r\n'
  /** 嵌套对象/数组是否 JSON 化（否则 toString） */
  stringifyNested: boolean
  /** 嵌套对象/数组做 JSON 序列化时的缩进空格数（`stringifyNested` 关闭时不生效） */
  indent: number
}

export const DEFAULT_CSV_BUILD: CsvBuildOptions = {
  delimiter: ',',
  header: true,
  newline: '\r\n',
  stringifyNested: true,
  indent: 2,
}

/** 解析产物 */
export interface CsvTable {
  /** 字段名 */
  columns: string[]
  /** 行数据（按 columns 顺序） */
  rows: string[][]
  /** 提示（列数不齐等） */
  warnings: CsvWarning[]
}

/** JSON 产物 */
export interface CsvToJsonResult {
  /** 生成的 JSON 文本（对象数组，缩进按 `options.indent`） */
  output: string
  /** 解析过程中的提示（列数不齐 / 表头重复 / 无数据行等），供页面渲染 */
  warnings: CsvWarning[]
  /** 生成的对象条数（不含表头行） */
  rowCount: number
  /** 生成的字段个数（= `columns.length`） */
  columnCount: number
}

/** 去掉 UTF-8 BOM */
export function stripBom(text: string): string {
  return text.charCodeAt(0) === 0xfeff ? text.slice(1) : text
}

/**
 * 按 RFC 4180 解析成二维数组。
 * 手写状态机（不用正则）—— 正则处理"引号内的分隔符与换行"会写出不可维护的怪物。
 */
export function parseCsv(text: string, delimiter = ',', options: { skipEmptyLines?: boolean } = {}): string[][] {
  const source = stripBom(text)
  const rows: string[][] = []
  let row: string[] = []
  let field = ''
  let inQuotes = false

  /** 处理推送字段。 */
  const pushField = (): void => {
    row.push(field)
    field = ''
  }
  /** 处理推送行。 */
  const pushRow = (): void => {
    pushField()
    const isEmpty = row.length === 1 && row[0] === ''
    if (!(options.skipEmptyLines ?? true) || !isEmpty) {
      rows.push(row)
    }
    row = []
  }

  for (let index = 0; index < source.length; index += 1) {
    const char = source[index]!

    if (inQuotes) {
      if (char === '"') {
        if (source[index + 1] === '"') {
          field += '"'
          index += 1
        } else {
          inQuotes = false
        }
      } else {
        field += char
      }
      continue
    }

    if (char === '"') {
      inQuotes = true
    } else if (char === delimiter) {
      pushField()
    } else if (char === '\n') {
      pushRow()
    } else if (char === '\r') {
      // CRLF 的 \r 在这里吞掉，单个 \r（老 Mac）同样当换行
      if (source[index + 1] === '\n') {
        index += 1
      }
      pushRow()
    } else {
      field += char
    }
  }

  // 最后一行没有换行结尾
  if (field !== '' || row.length > 0) {
    pushRow()
  }

  return rows
}

/** 解析成「列名 + 行」结构 */
export function parseCsvTable(text: string, options: CsvParseOptions = DEFAULT_CSV_PARSE): CsvTable {
  const warnings: CsvWarning[] = []
  const matrix = parseCsv(text, options.delimiter, { skipEmptyLines: options.skipEmptyLines })

  if (matrix.length === 0) {
    return { columns: [], rows: [], warnings: [{ key: 'noDataRows' }] }
  }

  let columns: string[]
  let dataRows: string[][]

  if (options.header) {
    columns = (matrix[0] ?? []).map((name, index) => name.trim() || `column${index + 1}`)
    dataRows = matrix.slice(1)
    const duplicated = columns.filter((name, index) => columns.indexOf(name) !== index)
    if (duplicated.length > 0) {
      warnings.push({ key: 'duplicateHeaders', params: { names: [...new Set(duplicated)].join(', ') } })
    }
  } else {
    const width = Math.max(...matrix.map((row) => row.length))
    columns = Array.from({ length: width }, (_, index) => `column${index + 1}`)
    dataRows = matrix
  }

  const widths = new Set(dataRows.map((row) => row.length))
  if (widths.size > 1) {
    const expected = columns.length
    warnings.push({
      key: 'raggedRows',
      params: { expected, actual: [...widths].sort((a, b) => a - b).join(' / ') },
    })
  }

  // 补齐 / 截断到列宽，保证下游拿到的每行长度一致
  const normalized = dataRows.map((row) => {
    if (row.length === columns.length) {
      return row
    }
    return Array.from({ length: columns.length }, (_, index) => row[index] ?? '')
  })

  return { columns, rows: normalized, warnings }
}

/** 标量推断：只认最保守的三种 */
function inferScalar(raw: string): unknown {
  const text = raw.trim()
  if (text === '') {
    return ''
  }
  if (text === 'true') {
    return true
  }
  if (text === 'false') {
    return false
  }
  if (text === 'null') {
    return null
  }
  // 只推断**安全整数**与普通小数：超出安全范围的（如 18 位订单号）保留字符串
  if (/^-?\d+$/.test(text)) {
    const value = Number(text)
    return Number.isSafeInteger(value) ? value : raw
  }
  if (/^-?\d+\.\d+$/.test(text)) {
    return Number(text)
  }
  return raw
}

/** CSV → JSON（对象数组） */
export function csvToJson(text: string, options: CsvParseOptions = DEFAULT_CSV_PARSE): CsvToJsonResult {
  const table = parseCsvTable(text, options)

  const objects = table.rows.map((row) => {
    const item: Record<string, unknown> = {}
    table.columns.forEach((column, index) => {
      const raw = row[index] ?? ''
      item[column] = options.inferTypes ? inferScalar(raw) : raw
    })
    return item
  })

  return {
    output: JSON.stringify(objects, null, options.indent),
    warnings: table.warnings,
    rowCount: objects.length,
    columnCount: table.columns.length,
  }
}

/** 单元格值 → CSV 字段文本（必要时加引号） */
export function csvEscape(value: unknown, delimiter: string, stringifyNested: boolean): string {
  let text: string
  if (value === null || value === undefined) {
    text = ''
  } else if (typeof value === 'object') {
    text = stringifyNested ? JSON.stringify(value) : String(value)
  } else {
    text = String(value)
  }

  const needQuote =
    text.includes(delimiter) || text.includes('"') || text.includes('\n') || text.includes('\r')
  if (!needQuote) {
    return text
  }
  return `"${text.replace(/"/g, '""')}"`
}

/**
 * JSON → CSV。
 *
 * 接受的输入形态：
 *   · **对象数组**（最常见）：`[{a:1,b:2}, …]` → 第一行表头；
 *   · **单个对象**：当一行处理；
 *   · **对象套数组**（如接口返回 `{ data: [...] }`）：自动取**第一个数组值**并提示。
 */
export function jsonToCsv(json: string, options: CsvBuildOptions = DEFAULT_CSV_BUILD): {
  /** 生成的 CSV 文本（行间用 `options.newline` 连接） */
  output: string
  /** 转换中的提示（顶层套数组 / 非对象元素 / 空数组等），供页面渲染 */
  warnings: CsvWarning[]
  /** 写出的数据行数（不含表头行） */
  rowCount: number
  /** 列数（= 所有出现过的键去重后的个数） */
  columnCount: number
} {
  const warnings: CsvWarning[] = []

  let data: unknown
  try {
    data = JSON.parse(json)
  } catch (cause: unknown) {
    throw new Error(translate('pages.csvJson.warnings.jsonParseFailed', {
      msg: cause instanceof Error ? cause.message : String(cause),
    }))
  }

  let records: Record<string, unknown>[]

  if (Array.isArray(data)) {
    if (data.length === 0) {
      return { output: '', warnings: [{ key: 'emptyJsonArray' }], rowCount: 0, columnCount: 0 }
    }
    records = data.map((item, index) => {
      if (item === null || typeof item !== 'object' || Array.isArray(item)) {
        warnings.push({
          key: 'notAnObject',
          params: { index: index + 1, type: Array.isArray(item) ? 'array' : typeof item },
        })
        return { value: item }
      }
      return item as Record<string, unknown>
    })
  } else if (data && typeof data === 'object') {
    const objectValue = data as Record<string, unknown>
    const arrayKey = Object.keys(objectValue).find((key) => Array.isArray(objectValue[key]))
    if (arrayKey) {
      warnings.push({ key: 'topLevelObject', params: { key: arrayKey } })
      return jsonToCsv(JSON.stringify(objectValue[arrayKey]), options)
    }
    records = [objectValue]
  } else {
    throw new Error(translate('pages.csvJson.warnings.topLevelNotContainer'))
  }

  // 列 = 所有出现过的键（保序：先出现先排）
  const columns: string[] = []
  for (const record of records) {
    for (const key of Object.keys(record)) {
      if (!columns.includes(key)) {
        columns.push(key)
      }
    }
  }

  const lines: string[] = []
  if (options.header) {
    lines.push(columns.map((column) => csvEscape(column, options.delimiter, options.stringifyNested)).join(options.delimiter))
  }
  for (const record of records) {
    lines.push(
      columns
        .map((column) => csvEscape(record[column], options.delimiter, options.stringifyNested))
        .join(options.delimiter),
    )
  }

  return {
    output: lines.join(options.newline),
    warnings,
    rowCount: records.length,
    columnCount: columns.length,
  }
}

/** 反向语言映射（给 CodeEditor 用） */
export const CSV_EDITOR_LANGUAGE: CodeLanguage = 'json'

/** 示例数据 */
export const CSV_DEMO = `id,name,age,city,note
1,张三,25,北京,"备注里可以有,逗号"
2,李四,30,上海,"换行也可以
在引号里"
3,王五,28,广州,普通文本`

export const JSON_DEMO = `[
  { "id": 1, "name": "张三", "age": 25, "city": "北京", "tags": ["A", "B"] },
  { "id": 2, "name": "李四", "age": 30, "city": "上海", "tags": [] }
]`
