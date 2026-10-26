/**
 * SQL 表结构 → 实体类（纯前端）
 * ----------------------------------------------------------------------------
 * 方言自动识别（MySQL / PostgreSQL / SQL Server / Oracle），
 * 解析 CREATE TABLE 的列定义 → 按目标语言映射生成实体类。
 * 支持：列名、类型、可空、主键、注释（COMMENT / -- 注释）；数值类型长度标注。
 */

export type SqlDialect = 'mysql' | 'postgresql' | 'sqlserver' | 'oracle'
export type EntityLanguage = 'csharp' | 'java' | 'typescript' | 'go' | 'python'

export interface SqlColumn {
  name: string
  sqlType: string
  nullable: boolean
  isPrimaryKey: boolean
  comment: string
  /** 原始类型里的长度，如 varchar(64) 的 64 */
  length?: number
  precision?: number
  scale?: number
}

export interface ParsedTable {
  tableName: string
  dialect: SqlDialect
  columns: SqlColumn[]
  /** 表级注释（MySQL COMMENT='...' 或解析到的首个表注释） */
  comment: string
}

/**
 * 解析失败的语言中立错误码。
 *
 * 🔴 工具层不写死语言 —— 这里只给出**稳定的语义 id**，
 *    完整话术由调用方按当前语言翻译（见 `src/locales/pages/jsonToCode.ts`
 *    的 `sql.errors` 子树）。
 */
export type SqlEntityErrorCode = 'noCreateTable' | 'noColumns'

/** 带错误码的解析异常（`message` 只是给日志看的，界面文案走词条） */
export class SqlEntityError extends Error {
  readonly code: SqlEntityErrorCode

  constructor(code: SqlEntityErrorCode) {
    super(`SqlEntityError:${code}`)
    this.name = 'SqlEntityError'
    this.code = code
  }
}

/* -------------------------------------------------------------------------- */
/* 方言识别                                                                    */
/* -------------------------------------------------------------------------- */

export function detectDialect(sql: string): SqlDialect {
  const s = sql.toUpperCase()
  if (/\bAUTO_INCREMENT\b|\bENGINE\s*=|`\w+`/.test(s)) return 'mysql'
  if (/\bSERIAL\b|\bBIGSERIAL\b|::|\bIDENTITY\s*\(\s*1\s*,\s*1\s*\)/.test(s)) {
    // IDENTITY(1,1) 是 SQL Server 的；:: 与 SERIAL 是 PostgreSQL 的
    if (/\bIDENTITY\s*\(/.test(s)) return 'sqlserver'
    return 'postgresql'
  }
  if (/\bNVARCHAR2\b|\bVARCHAR2\b|\bNUMBER\s*\(/.test(s)) return 'oracle'
  if (/\bNVARCHAR\b|\bIDENTITY\b|^\s*GO\s*$/m.test(s)) return 'sqlserver'
  return 'mysql'
}

/* -------------------------------------------------------------------------- */
/* 解析                                                                        */
/* -------------------------------------------------------------------------- */

/** 去注释（-- 行注释 与 /* 块注释 ）、去 MySQL 反引号与方括号。 */
function stripComments(sql: string): string {
  return sql
    .replace(/\/\*[\s\S]*?\*\//g, '')
    .replace(/^--.*$/gm, '')
    .replace(/`/g, '')
    .replace(/\[([A-Za-z_][\w]*)\]/g, '$1')
}

/** 提取列 Comments。 */
function extractColumnComments(sql: string): Map<string, string> {
  const map = new Map<string, string>()
  // MySQL 行内：`col` ... COMMENT 'xxx'
  for (const m of sql.matchAll(/`?(\w+)`?[^,\n)]*?COMMENT\s+'((?:[^'\\]|\\.)*)'/gi)) {
    map.set(m[1].toLowerCase(), m[2].replace(/''/g, "'"))
  }
  // Oracle / SQL Server 行尾 -- 注释：列定义行后跟的注释
  for (const m of sql.matchAll(/^\s*`?(\w+)`?\s+\w+.*?--\s*(.+)$/gm)) {
    if (!map.has(m[1].toLowerCase())) map.set(m[1].toLowerCase(), m[2].trim())
  }
  return map
}

/** 类型归一（各方言写法 → 语义类别）。 */
type SqlTypeCategory = 'int' | 'long' | 'short' | 'decimal' | 'bool' | 'float' | 'string' | 'text' | 'date' | 'time' | 'datetime' | 'bytes' | 'guid'

/** 返回 categorize。 */
function categorize(rawType: string): SqlTypeCategory {
  const t = rawType.toUpperCase().trim()
  if (/^(TINYINT|SMALLINT)/.test(t)) return 'short'
  if (/^(BIGINT|SERIAL|BIGSERIAL|INT8)/.test(t)) return 'long'
  if (/^(INT|INTEGER|MEDIUMINT|NUMBER)/.test(t)) return NUMBER_AS_INT(t)
  if (/^(FLOAT|REAL|BINARY_FLOAT)/.test(t)) return 'float'
  if (/^(DOUBLE|BINARY_DOUBLE)/.test(t)) return 'float'
  if (/^(DECIMAL|NUMERIC|MONEY|SMALLMONEY)/.test(t)) return 'decimal'
  if (/^(BIT|BOOLEAN|BOOL)/.test(t)) return 'bool'
  if (/^(CHAR|NCHAR|VARCHAR|NVARCHAR|VARCHAR2|NVARCHAR2|CHARACTER VARYING|STRING)/.test(t)) return 'string'
  if (/^(TEXT|NTEXT|CLOB|NCLOB|LONGTEXT|MEDIUMTEXT|TINYTEXT|CHARACTER LARGE)/.test(t)) return 'text'
  if (/^(DATE)/.test(t)) return 'date'
  if (/^(TIME)/.test(t)) return 'time'
  if (/^(DATETIME|TIMESTAMP|TIMESTAMPTZ|TIMESTAMP WITH|DATETIME2|SMALLDATETIME|INTERVAL)/.test(t)) return 'datetime'
  if (/^(BLOB|BYTEA|BINARY|VARBINARY|RAW|IMAGE|LONG RAW)/.test(t)) return 'bytes'
  if (/^(UUID|UNIQUEIDENTIFIER|GUID)/.test(t)) return 'guid'
  return 'string'
}

/** 返回数字 INT。 */
function NUMBER_AS_INT(t: string): SqlTypeCategory | 'decimal' {
  return /\(\s*\d+\s*,/.test(t) ? 'decimal' : 'int'
}

/** 解析创建数据表。 */
export function parseCreateTable(sql: string, dialectHint?: SqlDialect): ParsedTable {
  const cleaned = stripComments(sql)
  const comments = extractColumnComments(sql)
  const dialect = dialectHint ?? detectDialect(sql)

  const tableMatch = cleaned.match(/CREATE\s+TABLE\s+(?:IF\s+NOT\s+EXISTS\s+)?[\w."[\]]*?\.?(\w+)\s*\(/i)
  if (!tableMatch) throw new SqlEntityError('noCreateTable')
  const tableName = tableMatch[1]

  // 截取括号体（首个 ( 到与之配对的 )）
  const open = cleaned.indexOf('(', cleaned.match(/CREATE\s+TABLE/i)!.index!)
  let depth = 0
  let end = open
  for (let i = open; i < cleaned.length; i++) {
    if (cleaned[i] === '(') depth++
    else if (cleaned[i] === ')') {
      depth--
      if (depth === 0) {
        end = i
        break
      }
    }
  }
  const body = cleaned.slice(open + 1, end)

  // 顶层逗号切分（不切嵌套括号里的 decimal(10,2)）
  const parts: string[] = []
  let current = ''
  depth = 0
  for (const ch of body) {
    if (ch === '(') depth++
    if (ch === ')') depth--
    if (ch === ',' && depth === 0) {
      parts.push(current)
      current = ''
    } else {
      current += ch
    }
  }
  if (current.trim()) parts.push(current)

  const pkColumns = new Set<string>()
  const columns: SqlColumn[] = []

  for (const part of parts) {
    const clause = part.trim()
    if (!clause) continue
    const upper = clause.toUpperCase()

    // 表级主键 / 索引 / 约束 / MySQL 表选项
    if (/^(PRIMARY\s+KEY|UNIQUE|KEY|INDEX|CONSTRAINT|FOREIGN\s+KEY|CHECK|ENGINE|DEFAULT\s+CHARSET|COLLATE|PARTITION)/.test(upper)) {
      const pk = clause.match(/PRIMARY\s+KEY\s*\(([^)]+)\)/i)
      if (pk) for (const name of pk[1].split(',')) pkColumns.add(name.trim().toLowerCase())
      continue
    }

    const colMatch = clause.match(/^([\w"]+)\s+([A-Za-z]+(?:\s+VARYING|WITH\s+TIME\s+ZONE|WITHOUT\s+TIME\s+ZONE)?)\s*(\(\s*(\d+)\s*(?:,\s*(\d+))?\s*\))?/i)
    if (!colMatch) continue

    const name = colMatch[1].replace(/"/g, '')
    const sqlType = colMatch[2]
    const length = colMatch[4] ? Number(colMatch[4]) : undefined
    const scale = colMatch[5] ? Number(colMatch[5]) : undefined

    // 列内主键标记（AUTO_INCREMENT / PRIMARY KEY / IDENTITY / SERIAL 系）
    const isPkInline = /\bPRIMARY\s+KEY\b/i.test(clause)
    if (isPkInline) pkColumns.add(name.toLowerCase())

    columns.push({
      name,
      sqlType: sqlType + (length !== undefined ? `(${length}${scale !== undefined ? `,${scale}` : ''})` : ''),
      nullable: !/\bNOT\s+NULL\b/i.test(clause),
      isPrimaryKey: isPkInline,
      comment: comments.get(name.toLowerCase()) ?? '',
      length,
      scale,
    })
  }

  if (!columns.length) throw new SqlEntityError('noColumns')

  // 表注释：COMMENT '=' 'xxx'（MySQL 表选项）
  const tableComment = sql.match(/COMMENT\s*=\s*'((?:[^'\\]|\\.)*)'/i)?.[1] ?? ''
  for (const col of columns) {
    if (pkColumns.has(col.name.toLowerCase())) col.isPrimaryKey = true
  }

  return { tableName, dialect, columns, comment: tableComment }
}

/* -------------------------------------------------------------------------- */
/* 目标语言映射与生成                                                           */
/* -------------------------------------------------------------------------- */

interface LangSpec {
  label: string
  extension: string
  types: Record<SqlTypeCategory, string>
  /** 可空时包装（如 C# 的 `?` / Go 的指针） */
  optionalWrap?: (type: string, col: SqlColumn) => string
  /** 声明一行字段 */
  render: (ctx: { className: string; columns: SqlColumn[]; spec: LangSpec; nameOf: (c: SqlColumn) => string; typeOf: (c: SqlColumn) => string }) => string
}

/** 返回 Pascal。 */
function pascal(s: string): string {
  return s
    .split(/[_\-\s]+/)
    .filter(Boolean)
    .map((w) => w[0].toUpperCase() + w.slice(1))
    .join('')
}
/** 返回 camel。 */
function camel(s: string): string {
  const p = pascal(s)
  return p ? p[0].toLowerCase() + p.slice(1) : p
}

const LANG_SPECS: Record<EntityLanguage, LangSpec> = {
  csharp: {
    label: 'C# (SqlSugar)',
    extension: '.cs',
    types: {
      int: 'int', long: 'long', short: 'short', decimal: 'decimal', bool: 'bool', float: 'double',
      string: 'string', text: 'string', date: 'DateTime', time: 'TimeSpan', datetime: 'DateTime',
      bytes: 'byte[]', guid: 'Guid',
    },
    optionalWrap: (t, c) => (c.nullable && !c.isPrimaryKey ? (t === 'byte[]' ? t : `${t}?`) : t),
    render: ({ className, columns, spec, nameOf, typeOf }) => {
      const lines = [
        `using SqlSugar;`,
        ``,
        `/// <summary>${className} 实体</summary>`,
        `[SugarTable("${className}")]`,
        `public class ${className}`,
        `{`,
      ]
      for (const col of columns) {
        if (col.comment) lines.push(`    /// <summary>${col.comment}</summary>`)
        if (col.isPrimaryKey) lines.push(`    [SugarColumn(IsPrimaryKey = true)]`)
        lines.push(`    public ${typeOf(col)} ${nameOf(col)} { get; set; }`)
        lines.push(``)
      }
      lines.push(`}`)
      void spec
      return lines.join('\n')
    },
  },
  java: {
    label: 'Java',
    extension: '.java',
    types: {
      int: 'Integer', long: 'Long', short: 'Short', decimal: 'BigDecimal', bool: 'Boolean', float: 'Double',
      string: 'String', text: 'String', date: 'LocalDate', time: 'LocalTime', datetime: 'LocalDateTime',
      bytes: 'byte[]', guid: 'String',
    },
    render: ({ className, columns, typeOf }) => {
      const lines = [`/** ${className} 实体 */`, `public class ${className} {`]
      for (const col of columns) {
        if (col.comment) lines.push(`    /** ${col.comment} */`)
        lines.push(`    private ${typeOf(col)} ${camel(col.name)};`)
        lines.push(``)
      }
      for (const col of columns) {
        const n = camel(col.name)
        const t = typeOf(col)
        const cap = n[0].toUpperCase() + n.slice(1)
        lines.push(`    public ${t} get${cap}() { return ${n}; }`)
        lines.push(`    public void set${cap}(${t} ${n}) { this.${n} = ${n}; }`)
      }
      lines.push(`}`)
      return lines.join('\n')
    },
  },
  typescript: {
    label: 'TypeScript',
    extension: '.ts',
    types: {
      int: 'number', long: 'number', short: 'number', decimal: 'number', bool: 'boolean', float: 'number',
      string: 'string', text: 'string', date: 'string', time: 'string', datetime: 'string',
      bytes: 'Uint8Array', guid: 'string',
    },
    optionalWrap: (t, c) => (c.nullable && !c.isPrimaryKey ? `${t} | null` : t),
    render: () => '', // 渲染实现在下方统一覆盖（见 LANG_SPECS.typescript.render）
  },
  go: {
    label: 'Go',
    extension: '.go',
    types: {
      int: 'int32', long: 'int64', short: 'int16', decimal: 'float64', bool: 'bool', float: 'float64',
      string: 'string', text: 'string', date: 'time.Time', time: 'time.Duration', datetime: 'time.Time',
      bytes: '[]byte', guid: 'string',
    },
    optionalWrap: (t, c) => (c.nullable && !c.isPrimaryKey && !t.startsWith('[]') ? `*${t}` : t),
    render: ({ className, columns, spec, typeOf }) => {
      const lines = [`package model`, ``]
      const needsTime = columns.some((c) => ['date', 'datetime'].includes(categorize(colSqlType(c))))
      if (needsTime) lines.push(`import "time"`, ``)
      lines.push(`// ${className} 实体`)
      lines.push(`type ${className} struct {`)
      for (const col of columns) {
        const tag = [`json:"${camel(col.name)}"`, col.isPrimaryKey ? 'gorm:"primaryKey"' : ''].filter(Boolean).join(' ')
        lines.push(`\t${pascal(col.name)} ${typeOf(col)} \`${tag}\``)
      }
      lines.push(`}`)
      void spec
      return lines.join('\n')
    },
  },
  python: {
    label: 'Python (dataclass)',
    extension: '.py',
    types: {
      int: 'int', long: 'int', short: 'int', decimal: 'float', bool: 'bool', float: 'float',
      string: 'str', text: 'str', date: 'date', time: 'time', datetime: 'datetime',
      bytes: 'bytes', guid: 'str',
    },
    optionalWrap: (t, c) => (c.nullable && !c.isPrimaryKey ? `${t} | None` : t),
    render: ({ className, columns, typeOf }) => {
      const lines = [`from dataclasses import dataclass`, `from datetime import date, datetime, time as dt_time`, ``]
      lines.push('')
      lines.push(`@dataclass`)
      lines.push(`class ${className}:`)
      lines.push(`    """${className} 实体"""`)
      lines.push('')
      for (const col of columns) {
        const suffix = col.nullable && !col.isPrimaryKey ? ' = None' : ''
        lines.push(`    ${camel(col.name)}: ${typeOf(col)}${suffix}`)
      }
      return lines.join('\n')
    },
  },
}

/** 返回 col Sql 类型。 */
function colSqlType(col: SqlColumn): string {
  return col.sqlType
}

// TypeScript 的 interface 渲染单独写（LangSpec.render 签名下没有类型上下文时最直白）
LANG_SPECS.typescript.render = ({ className, columns, spec, nameOf, typeOf }) => {
  const lines = [`/** ${className} 实体（由 SQL 表结构生成） */`, `export interface ${className} {`]
  for (const col of columns) {
    if (col.comment) lines.push(`  /** ${col.comment} */`)
    lines.push(`  ${nameOf(col)}: ${typeOf(col)}`)
  }
  lines.push(`}`)
  void spec
  return lines.join('\n')
}

export const ENTITY_LANGUAGES = (Object.keys(LANG_SPECS) as EntityLanguage[]).map((id) => ({
  id,
  label: LANG_SPECS[id].label,
}))

/** 将转换 Sql 转换为实体。 */
export function convertSqlToEntity(sql: string, language: EntityLanguage, classNameOverride?: string, dialectHint?: SqlDialect): string {
  const table = parseCreateTable(sql, dialectHint)
  const spec = LANG_SPECS[language]
  const className = pascal(classNameOverride?.trim() || table.tableName) || 'MyEntity'

  const nameOf = (col: SqlColumn): string =>
    language === 'csharp' || language === 'go' || language === 'typescript' ? (language === 'csharp' ? pascal(col.name) : camel(col.name)) : camel(col.name)

  /** 返回类型。 */
  const typeOf = (col: SqlColumn): string => {
    const base = spec.types[categorize(col.sqlType)]
    return spec.optionalWrap ? spec.optionalWrap(base, col) : base
  }

  const header =
    language === 'csharp'
      ? ''
      : language === 'go' || language === 'python'
        ? ''
        : `// 来源表：${table.tableName}（${table.dialect}）\n`

  return header + spec.render({ className, columns: table.columns, spec, nameOf, typeOf })
}
