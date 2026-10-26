/**
 * SQL 方言互转 + Mongo 查询生成
 * ----------------------------------------------------------------------------
 * 不是 SQL 解析器，是**改写器**：认得住 SELECT/INSERT/UPDATE/DELETE 的骨架与常见子句，
 * 把"换个数据库就得手改"的那几处差异照规则换掉：
 *
 * | 差异点 | MySQL | PostgreSQL | SQL Server | Oracle |
 * |---|---|---|---|---|
 * | 标识符引用 | `` `x` `` | `"x"` | `[x]` | `"X"` |
 * | 分页 | `LIMIT n OFFSET m` | 同 MySQL | `OFFSET m ROWS FETCH NEXT n ROWS ONLY` | `OFFSET m ROWS FETCH NEXT n ROWS ONLY` |
 * | 字符串拼接 | `CONCAT(a,b)` | `a \|\| b` | `a + b` | `a \|\| b` |
 * | 当前时间 | `NOW()` | `NOW()` | `GETDATE()` | `SYSDATE` |
 * | 空值替换 | `IFNULL` | `COALESCE` | `ISNULL` | `NVL` |
 * | 布尔 | `1/0` | `TRUE/FALSE` | `1/0` | `1/0` |
 * | 自增主键 | `AUTO_INCREMENT` | `SERIAL` / identity | `IDENTITY(1,1)` | `GENERATED ... AS IDENTITY` |
 *
 * 设计上**刻意保守**：只改它能确信的地方，改不了的（如方言独有的窗口函数写法）
 * 原样保留并在 `warnings` 里点名 —— 静默改错比不改更糟。
 */

import { translate } from '@/locales'

/** 支持的目标方言 */
export type SqlDialect = 'mysql' | 'postgresql' | 'sqlserver' | 'oracle'

export const DIALECT_LABELS: Record<SqlDialect, string> = {
  mysql: 'MySQL',
  postgresql: 'PostgreSQL',
  sqlserver: 'SQL Server',
  oracle: 'Oracle',
}

/** 转义规则 */
interface DialectSpec {
  /** 标识符引用符 */
  quote: [string, string]
  /** 字符串拼接函数/运算符（函数名或 null 表示用运算符） */
  concat: (parts: string[]) => string
  /** 当前时间 */
  now: string
  /** 空值替换 */
  ifnull: string
  /** 是否支持 TRUE/FALSE 字面量 */
  booleanLiterals: boolean
  /** 分页风格 */
  pagination: 'limit' | 'offset-fetch'
  /** 字符串转数字 */
  toNumber: (expr: string) => string
  /** 字符串转日期 */
  toDate: (expr: string, format: string) => string
}

const SPECS: Record<SqlDialect, DialectSpec> = {
  mysql: {
    quote: ['`', '`'],
    concat: (parts) => `CONCAT(${parts.join(', ')})`,
    now: 'NOW()',
    ifnull: 'IFNULL',
    booleanLiterals: false,
    pagination: 'limit',
    toNumber: (expr) => `CAST(${expr} AS DECIMAL(20,6))`,
    toDate: (expr, format) => `STR_TO_DATE(${expr}, '${format}')`,
  },
  postgresql: {
    quote: ['"', '"'],
    concat: (parts) => parts.join(' || '),
    now: 'NOW()',
    ifnull: 'COALESCE',
    booleanLiterals: true,
    pagination: 'offset-fetch',
    toNumber: (expr) => `CAST(${expr} AS NUMERIC)`,
    toDate: (expr, format) => `TO_DATE(${expr}, '${format}')`,
  },
  sqlserver: {
    quote: ['[', ']'],
    concat: (parts) => parts.join(' + '),
    now: 'GETDATE()',
    ifnull: 'ISNULL',
    booleanLiterals: false,
    pagination: 'offset-fetch',
    toNumber: (expr) => `CAST(${expr} AS DECIMAL(20,6))`,
    toDate: (expr, format) => `CONVERT(DATE, ${expr}, 120) /* 原格式 ${format} */`,
  },
  oracle: {
    quote: ['"', '"'],
    concat: (parts) => parts.join(' || '),
    now: 'SYSDATE',
    ifnull: 'NVL',
    booleanLiterals: false,
    pagination: 'offset-fetch',
    toNumber: (expr) => `TO_NUMBER(${expr})`,
    toDate: (expr, format) => `TO_DATE(${expr}, '${format}')`,
  },
}

/** 转换选项 */
export interface ConvertOptions {
  /** 目标方言 */
  target: SqlDialect
  /** 标识符大小写：保留 / 大写 / 小写 */
  identifierCase: 'keep' | 'upper' | 'lower'
  /** 关键字大写 */
  uppercaseKeywords: boolean
  /** 把 `LIMIT/OFFSET` 改写为目标方言的分页写法 */
  convertPagination: boolean
  /** 转换函数（NOW/CONCAT/IFNULL 等） */
  convertFunctions: boolean
  /** 补上结尾分号 */
  addSemicolon: boolean
}

export const DEFAULT_OPTIONS: ConvertOptions = {
  target: 'postgresql',
  identifierCase: 'keep',
  uppercaseKeywords: true,
  convertPagination: true,
  convertFunctions: true,
  addSemicolon: true,
}

export interface ConvertResult {
  output: string
  /** 改动了什么（逐条，便于核对） */
  changes: string[]
  /** 改不了/可能有风险的地方 */
  warnings: string[]
}

/** SQL 关键字（用于大写化，避免误伤标识符与字符串） */
const KEYWORDS = [
  'select', 'from', 'where', 'group', 'by', 'order', 'having', 'limit', 'offset', 'insert', 'into', 'values',
  'update', 'set', 'delete', 'join', 'inner', 'left', 'right', 'full', 'outer', 'cross', 'on', 'as', 'and', 'or',
  'not', 'in', 'exists', 'between', 'like', 'is', 'null', 'distinct', 'union', 'all', 'case', 'when', 'then',
  'else', 'end', 'asc', 'desc', 'fetch', 'next', 'rows', 'only', 'top', 'with', 'create', 'table', 'primary',
  'key', 'foreign', 'references', 'default', 'index', 'unique', 'drop', 'alter', 'add', 'column', 'count',
  'sum', 'avg', 'min', 'max', 'coalesce', 'cast', 'over', 'partition', 'row_number', 'rank',
]

/**
 * 按"字符串 / 注释 / 其它"切分成片段，避免在字符串里做关键字替换。
 * 这是所有改写操作的前提 —— 直接对整段做正则替换会改坏 `'select from'` 这种字面量。
 */
interface Token {
  type: 'string' | 'comment' | 'ident' | 'word' | 'other'
  text: string
}

/** 分词。 */
function tokenize(sql: string, spec: DialectSpec): Token[] {
  const tokens: Token[] = []
  let index = 0
  const [openQuote, closeQuote] = spec.quote

  while (index < sql.length) {
    const char = sql[index]

    // 单引号字符串（'' 转义）
    if (char === "'") {
      let end = index + 1
      while (end < sql.length) {
        if (sql[end] === "'" && sql[end + 1] === "'") {
          end += 2
          continue
        }
        if (sql[end] === "'") {
          end++
          break
        }
        end++
      }
      tokens.push({ type: 'string', text: sql.slice(index, end) })
      index = end
      continue
    }

    // 行注释
    if (char === '-' && sql[index + 1] === '-') {
      const end = sql.indexOf('\n', index)
      const stop = end === -1 ? sql.length : end
      tokens.push({ type: 'comment', text: sql.slice(index, stop) })
      index = stop
      continue
    }

    // 块注释
    if (char === '/' && sql[index + 1] === '*') {
      const end = sql.indexOf('*/', index + 2)
      const stop = end === -1 ? sql.length : end + 2
      tokens.push({ type: 'comment', text: sql.slice(index, stop) })
      index = stop
      continue
    }

    // 引号标识符（含多种引号，因为来源方言可能不同）
    if (char === openQuote || char === '`' || char === '"' || char === '[') {
      const closer = char === '[' ? ']' : char === '`' ? '`' : char === '"' ? '"' : closeQuote
      let end = index + 1
      while (end < sql.length && sql[end] !== closer) {
        end++
      }
      end = Math.min(end + 1, sql.length)
      tokens.push({ type: 'ident', text: sql.slice(index, end) })
      index = end
      continue
    }

    // 普通词
    if (/[A-Za-z_@#$\u4e00-\u9fff]/.test(char)) {
      let end = index + 1
      while (end < sql.length && /[A-Za-z0-9_@#$\u4e00-\u9fff]/.test(sql[end])) {
        end++
      }
      tokens.push({ type: 'word', text: sql.slice(index, end) })
      index = end
      continue
    }

    tokens.push({ type: 'other', text: char })
    index++
  }

  return tokens
}

/** 把标识符按目标方言重新加引号，并按需改大小写 */
function convertIdentifiers(sql: string, spec: DialectSpec, options: ConvertOptions, changes: string[]): string {
  const tokens = tokenize(sql, spec)
  const [open, close] = spec.quote
  let quotedCount = 0
  const out = tokens.map((token) => {
    if (token.type !== 'ident') {
      return token.text
    }
    const inner = token.text.slice(1, -1)
    quotedCount++
    let name = inner
    if (options.identifierCase === 'upper') {
      name = inner.toUpperCase()
    } else if (options.identifierCase === 'lower') {
      name = inner.toLowerCase()
    }
    return `${open}${name}${close}`
  })
  if (quotedCount > 0) {
    changes.push(
      translate('pages.sqlDialect.notes.identifierQuoted', {
        quote: `${open}name${close}`,
        count: quotedCount,
      }),
    )
  }
  return out.join('')
}

/** 关键字大写（只在 word token 上做） */
function uppercaseKeywords(sql: string, spec: DialectSpec): string {
  const tokens = tokenize(sql, spec)
  return tokens
    .map((token) => {
      if (token.type !== 'word') {
        return token.text
      }
      return KEYWORDS.includes(token.text.toLowerCase()) ? token.text.toUpperCase() : token.text
    })
    .join('')
}

/**
 * 分页改写。
 *
 * - 源 `LIMIT n OFFSET m` → SQL Server / Oracle 的 `OFFSET m ROWS FETCH NEXT n ROWS ONLY`
 *   （这两种方言要求先有 `ORDER BY`；没有就补 `ORDER BY (SELECT NULL)`）
 * - 反向同理。
 */
function convertPagination(sql: string, spec: DialectSpec, changes: string[], warnings: string[]): string {
  if (spec.pagination === 'offset-fetch') {
    // LIMIT n OFFSET m / LIMIT m, n / LIMIT n
    let result = sql
    const limitOffset = /LIMIT\s+(\d+)\s+OFFSET\s+(\d+)/gi
    if (limitOffset.test(result)) {
      result = result.replace(limitOffset, (_match, limit: string, offset: string) => `OFFSET ${offset} ROWS FETCH NEXT ${limit} ROWS ONLY`)
      changes.push(translate('pages.sqlDialect.notes.pageToOffsetFetchLimit'))
      if (!/ORDER\s+BY/i.test(result)) {
        // OFFSET/FETCH 在 SQL Server 上必须有 ORDER BY
        result = result.replace(/\bOFFSET\s+\d+\s+ROWS/i, (matched) => `ORDER BY (SELECT NULL)\n${matched}`)
        warnings.push(translate('pages.sqlDialect.notes.orderByRequired'))
      }
    }
    const limitComma = /LIMIT\s+(\d+)\s*,\s*(\d+)/gi
    if (limitComma.test(result)) {
      result = result.replace(limitComma, (_match, offset: string, limit: string) => `OFFSET ${offset} ROWS FETCH NEXT ${limit} ROWS ONLY`)
      changes.push(translate('pages.sqlDialect.notes.pageToOffsetFetchMysql'))
    }
    result = result.replace(/LIMIT\s+(\d+)/gi, (_match, limit: string) => `OFFSET 0 ROWS FETCH NEXT ${limit} ROWS ONLY`)
    if (result !== sql && !changes.some((item) => item.includes('FETCH NEXT'))) {
      changes.push(translate('pages.sqlDialect.notes.pageToOffsetFetch'))
    }
    return result
  }

  // 目标是 MySQL / PG：OFFSET … FETCH NEXT … 或 TOP n → LIMIT
  let result = sql
  const offsetFetch = /OFFSET\s+(\d+)\s+ROWS?\s+FETCH\s+(?:NEXT|FIRST)\s+(\d+)\s+ROWS?\s+ONLY/gi
  if (offsetFetch.test(result)) {
    result = result.replace(offsetFetch, (_match, offset: string, limit: string) => `LIMIT ${limit} OFFSET ${offset}`)
    changes.push(translate('pages.sqlDialect.notes.pageToLimitOffset'))
  }
  const topMatch = /SELECT\s+TOP\s+(\d+)\s+/i.exec(result)
  if (topMatch) {
    result = result.replace(/SELECT\s+TOP\s+\d+\s+/i, 'SELECT ')
    result = `${result.replace(/;?\s*$/, '')}\nLIMIT ${topMatch[1]}`
    changes.push(translate('pages.sqlDialect.notes.topToLimit'))
  }
  return result
}

/** 函数名/内置值改写 */
function convertFunctions(sql: string, spec: DialectSpec, changes: string[], warnings: string[]): string {
  let result = sql
  const applied = new Set<string>()

  /** 替换 Function。 */
  const replaceFunction = (pattern: RegExp, replacement: string | ((...args: string[]) => string), label: string): void => {
    if (pattern.test(result)) {
      result = result.replace(pattern, replacement as string)
      applied.add(label)
    }
  }

  // 当前时间
  replaceFunction(
    /\b(NOW|GETDATE|SYSDATE|CURRENT_TIMESTAMP)\s*(\(\s*\))?/gi,
    spec.now,
    `${translate('pages.sqlDialect.notes.nowCall')}${spec.now}`,
  )

  // 空值替换：IFNULL / ISNULL / NVL / COALESCE → 目标
  const nullFn = spec.ifnull
  replaceFunction(/\bIFNULL\s*\(/gi, `${nullFn}(`, `${translate('pages.sqlDialect.notes.nullReplace')}${nullFn}`)
  replaceFunction(/\bISNULL\s*\(/gi, `${nullFn}(`, `${translate('pages.sqlDialect.notes.nullReplace')}${nullFn}`)
  replaceFunction(/\bNVL\s*\(/gi, `${nullFn}(`, `${translate('pages.sqlDialect.notes.nullReplace')}${nullFn}`)

  // CONCAT(a, b) → 各方言写法（只处理单层、参数不含嵌套括号的简单情形）
  const concatMatch = /\bCONCAT\s*\(([^()]*)\)/gi
  if (concatMatch.test(result)) {
    result = result.replace(concatMatch, (_match, args: string) => {
      const parts = args.split(',').map((item) => item.trim())
      return spec.concat(parts)
    })
    applied.add(translate('pages.sqlDialect.notes.concatRewrite'))
  }
  // a || b 在 SQL Server 里不成立 → 用 + 并提示
  if (spec === SPECS.sqlserver && /\|\|/.test(result)) {
    warnings.push(translate('pages.sqlDialect.notes.sqlServerConcat'))
  }

  // 布尔字面量
  if (!spec.booleanLiterals) {
    const boolPattern = /\b(TRUE|FALSE)\b/gi
    if (boolPattern.test(result)) {
      result = result.replace(/\bTRUE\b/gi, '1').replace(/\bFALSE\b/gi, '0')
      applied.add(translate('pages.sqlDialect.notes.boolLiteral'))
    }
  }

  // 类型转换函数
  replaceFunction(/\bSTR_TO_DATE\s*\(\s*([^,]+)\s*,\s*'([^']+)'\s*\)/gi, (_m, expr, format) => spec.toDate(expr.trim(), format), translate('pages.sqlDialect.notes.strToDate'))
  replaceFunction(/\bTO_DATE\s*\(\s*([^,]+)\s*,\s*'([^']+)'\s*\)/gi, (_m, expr, format) => spec.toDate(expr.trim(), format), translate('pages.sqlDialect.notes.strToDate'))
  replaceFunction(/\bCAST\s*\(\s*([^)]+)\s+AS\s+(?:DECIMAL|NUMERIC)[^)]*\)/gi, (_m, expr) => spec.toNumber(expr.trim()), translate('pages.sqlDialect.notes.numCast'))

  for (const label of applied) {
    if (label !== translate('pages.sqlDialect.notes.nowCall') + spec.now || spec.now !== 'NOW()') {
      changes.push(label)
    }
  }
  return result
}

/**
 * 主转换入口。
 *
 * @param sql  源 SQL
 * @param from 源方言（用于正确切分字符串/引号）
 */
export function convertSql(sql: string, from: SqlDialect, options: ConvertOptions): ConvertResult {
  const changes: string[] = []
  const warnings: string[] = []
  if (!sql.trim()) {
    return { output: '', changes, warnings }
  }
  const targetSpec = SPECS[options.target]

  let result = sql

  // 1. 标识符引号 + 大小写
  result = convertIdentifiers(result, targetSpec, options, changes)

  // 2. 分页
  if (options.convertPagination) {
    const before = result
    result = convertPagination(result, targetSpec, changes, warnings)
    if (result === before && /LIMIT|FETCH\s+NEXT|SELECT\s+TOP/i.test(result)) {
      // 无需改写（目标与源一致）
    }
  }

  // 3. 函数
  if (options.convertFunctions) {
    result = convertFunctions(result, targetSpec, changes, warnings)
  }

  // 4. 关键字大写
  if (options.uppercaseKeywords) {
    result = uppercaseKeywords(result, targetSpec)
  }

  // 5. 结尾分号
  if (options.addSemicolon && !/;\s*$/.test(result)) {
    result = `${result.replace(/\s+$/, '')};`
  }

  // 方言专属语法提醒
  if (from === 'mysql' && /\bAUTO_INCREMENT\b/i.test(sql) && options.target !== 'mysql') {
    warnings.push(translate('pages.sqlDialect.notes.autoIncrement'))
  }
  if (from === 'sqlserver' && /\bIDENTITY\s*\(/i.test(sql) && options.target !== 'sqlserver') {
    warnings.push(translate('pages.sqlDialect.notes.identity'))
  }
  if (targetSpec === SPECS.oracle) {
    warnings.push(translate('pages.sqlDialect.notes.oracleUpper'))
  }

  // 去重（同一类改动可能多次命中）
  return {
    output: result,
    changes: [...new Set(changes)],
    warnings: [...new Set(warnings)],
  }
}

/* -------------------------------------------------------------------------- */
/* SQL WHERE → Mongo 查询                                                       */
/* -------------------------------------------------------------------------- */

export interface MongoResult {
  output: string
  warnings: string[]
}

/** 极简的 WHERE 解析：拆出 `a = 1 AND b > 2` 这类简单条件，生成 Mongo 查询 */
export function sqlWhereToMongo(sql: string): MongoResult {
  const warnings: string[] = []
  const whereMatch = /\bWHERE\b([\s\S]*?)(?:\bGROUP\s+BY\b|\bORDER\s+BY\b|\bLIMIT\b|$)/i.exec(sql)
  const expression = whereMatch ? whereMatch[1].trim() : ''
  if (!expression) {
    return { output: '{}', warnings: [translate('pages.sqlDialect.notes.noWhere')] }
  }
  if (/\(|\)/i.test(expression)) {
    warnings.push(translate('pages.sqlDialect.notes.parenGroup'))
  }
  if (/\b(IN|BETWEEN|LIKE|EXISTS|CASE)\b/i.test(expression)) {
    warnings.push(translate('pages.sqlDialect.notes.inBetweenLike'))
  }

  // 按 AND / OR 切（只切顶层，且不区分大小写）
  const parts = expression.split(/\s+(AND|OR)\s+/i)
  const conditions: string[] = []
  const operators: string[] = []
  for (let i = 0; i < parts.length; i++) {
    if (i % 2 === 1) {
      operators.push(parts[i].toUpperCase())
    } else if (parts[i].trim()) {
      conditions.push(parts[i].trim())
    }
  }

  /** 转换 Condition。 */
  const convertCondition = (condition: string): string | null => {
    const text = condition.trim()

    // LIKE
    const likeMatch = /^([\w.`"\[\]]+)\s+(NOT\s+)?LIKE\s+'([^']*)'$/i.exec(text)
    if (likeMatch) {
      const field = cleanField(likeMatch[1])
      const pattern = likeMatch[3]
      let regex = pattern
        .replace(/[.*+?^${}()|[\]\\]/g, (ch) => (ch === '%' || ch === '_' ? ch : `\\${ch}`))
        .replace(/%/g, '.*')
        .replace(/_/g, '.')
      regex = `^${regex}$`
      return `"${field}": ${likeMatch[2] ? '{ "$not": ' : ''}{ "$regex": "${regex}" }${likeMatch[2] ? ' }' : ''}`
    }

    // IN
    const inMatch = /^([\w.`"\[\]]+)\s+(NOT\s+)?IN\s*\(([^)]*)\)$/i.exec(text)
    if (inMatch) {
      const field = cleanField(inMatch[1])
      const values = inMatch[3]
        .split(',')
        .map((item) => convertLiteral(item.trim()))
        .join(', ')
      return `"${field}": ${inMatch[2] ? '{ "$nin"' : '{ "$in"'}: [${values}] }`
    }

    // BETWEEN
    const betweenMatch = /^([\w.`"\[\]]+)\s+(NOT\s+)?BETWEEN\s+(.+?)\s+AND\s+(.+)$/i.exec(text)
    if (betweenMatch) {
      const field = cleanField(betweenMatch[1])
      const low = convertLiteral(betweenMatch[3].trim())
      const high = convertLiteral(betweenMatch[4].trim())
      return `"${field}": { "${betweenMatch[2] ? '$lt' : '$gte'}": ${low}, "${betweenMatch[2] ? '$lte' : '$lte'}": ${high} }`
    }

    // IS NULL / IS NOT NULL
    const nullMatch = /^([\w.`"\[\]]+)\s+IS\s+(NOT\s+)?NULL$/i.exec(text)
    if (nullMatch) {
      const field = cleanField(nullMatch[1])
      return nullMatch[2] ? `"${field}": { "$ne": null }` : `"${field}": null`
    }

    // 比较运算符
    const compareMatch = /^([\w.`"\[\]]+)\s*(=|<>|!=|>=|<=|>|<)\s*(.+)$/.exec(text)
    if (compareMatch) {
      const field = cleanField(compareMatch[1])
      const operator = compareMatch[2]
      const value = compareLiteral(compareMatch[3].trim())
      const mongoOp: Record<string, string> = {
        '=': '$eq',
        '<>': '$ne',
        '!=': '$ne',
        '>': '$gt',
        '>=': '$gte',
        '<': '$lt',
        '<=': '$lte',
      }
      return `"${field}": { "${mongoOp[operator]}": ${value} }`
    }

    warnings.push(translate('pages.sqlDialect.notes.untranslatable', { text }))
    return null
  }

  const rendered: string[] = []
  conditions.forEach((condition, index) => {
    const converted = convertCondition(condition)
    if (index > 0) {
      rendered.push(operators[index - 1] === 'OR' ? translate('pages.sqlDialect.notes.orBranch') : 'AND')
    }
    if (converted) {
      rendered.push(converted)
    }
  })

  // 简单情形：全是 AND → 平铺一个对象；含 OR → 用 $or 包裹
  const hasOr = operators.includes('OR')
  if (!hasOr) {
    const body = rendered.filter((item) => item !== 'AND' && item !== translate('pages.sqlDialect.notes.orBranch'))
    return { output: `{\n  ${body.join(',\n  ')}\n}`, warnings }
  }
  const branches = rendered
    .filter((item) => item !== 'AND')
    .join(' ')
  return { output: `{ "$or": [ ${branches} ] }`, warnings: [...warnings, translate('pages.sqlDialect.notes.orFlattened')] }
}

/** 返回干净的字段。 */
function cleanField(raw: string): string {
  return raw.replace(/^[`"[]|[`"\]]$/g, '').replace(/^\w+\./, '')
}

/** 转换字面量。 */
function convertLiteral(raw: string): string {
  const text = raw.trim()
  if (/^'.*'$/s.test(text)) {
    return JSON.stringify(text.slice(1, -1).replace(/''/g, "'"))
  }
  return text
}

/** 比较字面量。 */
function compareLiteral(raw: string): string {
  const text = raw.trim()
  if (/^'.*'$/s.test(text)) {
    return JSON.stringify(text.slice(1, -1).replace(/''/g, "'"))
  }
  if (/^(TRUE|FALSE)$/i.test(text)) {
    return text.toLowerCase()
  }
  if (/^-?\d+(\.\d+)?$/.test(text)) {
    return text
  }
  if (/^NOW\s*\(\s*\)$/i.test(text)) {
    return 'new Date()'
  }
  return text
}

/* -------------------------------------------------------------------------- */
/* 示例                                                                        */
/* -------------------------------------------------------------------------- */

export const DEMO_SQL = `SELECT \`u\`.\`id\`, \`u\`.\`name\`, CONCAT(\`u\`.\`city\`, '-', \`u\`.\`district\`) AS region,
       IFNULL(\`u\`.\`phone\`, '未填') AS phone, NOW() AS queried_at
FROM \`users\` AS \`u\`
WHERE \`u\`.\`status\` = 1 AND \`u\`.\`age\` >= 18
ORDER BY \`u\`.\`created_at\` DESC
LIMIT 20 OFFSET 40
`

export const DEMO_WHERE = `SELECT * FROM users WHERE status = 1 AND age >= 18 AND name LIKE '张%' AND city IN ('北京', '上海')`
