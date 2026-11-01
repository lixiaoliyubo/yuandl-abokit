/**
 * SQL DDL → Mermaid ER 图
 * 只做一件窄事：把 `CREATE TABLE` / `ALTER TABLE ... FOREIGN KEY` 里
 * **表、字段、主外键、注释** 读出来，产出 Mermaid `erDiagram` 文本。
 *
 * ## 为什么自己写解析而不是引 SQL parser
 * 目标输入是"从 Navicat / DataGrip / mysqldump 里复制出来的建表语句"，
 * 语法集中在 MySQL / PostgreSQL / SQL Server 三家的交集；
 * 完整 AST parser 动辄几百 KB，而这里需要的只有 5 类信息。
 * 因此按"括号深度 + 引号状态"手写扫描，够用且可解释。
 *
 * ## 已知取舍
 * - **不推断**：字段类型里 `(255)` 这类长度信息会被 Mermaid 语法拒绝（entity 属性只允许单词类型），
 *   生成时统一去掉括号，原文保留在解析结果里给表格展示；
 * - **不猜测**：引用了不存在表的 FK 不进图（Mermaid 会画成孤立实体，反而误导），
 *   改为写进 `warnings` 让用户自己判断；
 * - 复合外键全部进 `relations`（每条列一条边），不合并成单边 —— 图里看得更清楚。
 */

/** 单个字段 */
export interface ErColumn {
  /** 字段名（已去引号） */
  name: string
  /** 原始类型文本（含长度，如 `varchar(255)`） */
  type: string
  /** 字段注释（无则空串） */
  comment: string
  /** 是否主键 */
  primaryKey: boolean
  /** 是否外键 */
  foreignKey: boolean
  /** 是否允许 NULL */
  nullable: boolean
  /** 是否自增 */
  autoIncrement: boolean
}

/** 单张表 */
export interface ErTable {
  /** 表名（含 schema 时形如 `dbo.users`） */
  name: string
  /** 表注释 */
  comment: string
  /** 表内字段（按 DDL 中的出现顺序） */
  columns: ErColumn[]
}

/** 外键关系（一条列级边） */
export interface ErRelation {
  /** 被引用表 */
  parent: string
  /** 外键所在表 */
  child: string
  /** 外键字段 */
  column: string
  /** 约束名（可空） */
  constraint: string
}

/** 解析结果 */
export interface SqlErParseResult {
  /** 是否解析成功（false 时看 `error`） */
  ok: boolean
  /** 解析出的表（按建表语句出现顺序） */
  tables: ErTable[]
  /** 已校验的外键边（引用了不存在的表的不在内） */
  relations: ErRelation[]
  /** 非致命问题（引用了未解析到的表等） */
  warnings: ErWarning[]
  /** 致命错误（没有可识别的建表语句等） */
  error: string
}

/** 非致命问题（键 + 占位符，文案由页面渲染） */
export interface ErWarning {
  /** 词条键（如 `pages.sqlEr.warnings.missingTable`） */
  key: string
  /** 词条占位符 */
  params: Record<string, string>
}

/** 扫描过程中的表（内部用，列可变） */
interface MutableTable {
  /** 表名（含 schema 时形如 `dbo.users`） */
  name: string
  /** 表注释（取建表语句尾部 `COMMENT='...'`） */
  comment: string
  /** 已解析出的字段（解析过程中逐步 push） */
  columns: ErColumn[]
  /** 表级主键列名（在列解析完之后回填） */
  primaryKeys: string[]
}

/**
 * 去掉 SQL 注释，但**保留字符串字面量**。
 *
 * `COMMENT '-- 这不是注释'` 里的双横线不能被当注释切掉，
 * 所以扫描时维护单引号 / 双引号 / 反引号三种状态。
 *
 * @param sql 原始 SQL
 */
function stripComments(sql: string): string {
  let output = ''
  let quote = ''
  for (let i = 0; i < sql.length; i += 1) {
    const char = sql[i]
    const next = sql[i + 1]

    if (quote) {
      output += char
      if (char === '\\' && quote !== '`') {
        // 转义字符：原样带上后一个字符
        if (next !== undefined) {
          output += next
          i += 1
        }
      } else if (char === quote) {
        quote = ''
      }
      continue
    }

    if (char === "'" || char === '"' || char === '`') {
      quote = char
      output += char
      continue
    }

    if (char === '-' && next === '-') {
      while (i < sql.length && sql[i] !== '\n') {
        i += 1
      }
      output += '\n'
      continue
    }

    if (char === '#') {
      while (i < sql.length && sql[i] !== '\n') {
        i += 1
      }
      output += '\n'
      continue
    }

    if (char === '/' && next === '*') {
      i += 2
      while (i < sql.length && !(sql[i] === '*' && sql[i + 1] === '/')) {
        i += 1
      }
      i += 1
      output += ' '
      continue
    }

    output += char
  }

  return output
}

/**
 * 从 `openIndex`（指向左括号）开始找配对的右括号位置。
 *
 * @param text 全文
 * @param openIndex 左括号下标
 * @returns 右括号下标；找不到返回 -1
 */
function findClosingParen(text: string, openIndex: number): number {
  let depth = 0
  let quote = ''
  for (let i = openIndex; i < text.length; i += 1) {
    const char = text[i]
    if (quote) {
      if (char === '\\') {
        i += 1
      } else if (char === quote) {
        quote = ''
      }
      continue
    }

    if (char === "'" || char === '"' || char === '`') {
      quote = char
      continue
    }

    if (char === '(') {
      depth += 1
    } else if (char === ')') {
      depth -= 1
      if (depth === 0) {
        return i
      }
    }
  }

  return -1
}

/**
 * 按逗号切分（只在括号深度 0、且不在引号内时切）。
 *
 * @param body 建表语句括号内的内容
 */
function splitTopLevel(body: string): string[] {
  const parts: string[] = []
  let current = ''
  let depth = 0
  let quote = ''
  for (let i = 0; i < body.length; i += 1) {
    const char = body[i]
    if (quote) {
      current += char
      if (char === '\\') {
        if (body[i + 1] !== undefined) {
          current += body[i + 1]
          i += 1
        }
      } else if (char === quote) {
        quote = ''
      }
      continue
    }

    if (char === "'" || char === '"' || char === '`') {
      quote = char
      current += char
      continue
    }

    if (char === '(') {
      depth += 1
    } else if (char === ')') {
      depth -= 1
    }

    if (char === ',' && depth === 0) {
      parts.push(current.trim())
      current = ''
      continue
    }

    current += char
  }

  if (current.trim()) {
    parts.push(current.trim())
  }

  return parts
}

/** 去标识符引号（`x` / "x" / [x]） */
function unquoteIdentifier(value: string): string {
  return value.trim().replace(/^[`"[]/, '').replace(/[`"\]]$/, '')
}

/** 取第一个标识符（可带 schema 前缀） */
function readIdentifier(text: string): { name: string; rest: string } {
  const match = /^([`"[]?[\w$]+[`"\]]?(?:\s*\.\s*[`"[]?[\w$]+[`"\]]?)*)/.exec(text.trim())
  if (!match) {
    return { name: '', rest: text }
  }

  const name = match[1].replace(/\s+/g, '').split('.').map(unquoteIdentifier).join('.')
  return { name, rest: text.trim().slice(match[1].length) }
}

/** 类型后面可能跟着的修饰词（要并入类型展示） */
const TYPE_CONTINUATIONS = ['unsigned', 'zerofill', 'varying', 'precision']

/**
 * 读字段类型（含括号参数与 `unsigned` 之类修饰）。
 *
 * @param text 字段名之后的内容
 */
function readType(text: string): { type: string; rest: string } {
  const trimmed = text.trim()
  const match = /^([a-zA-Z][a-zA-Z0-9_]*)/.exec(trimmed)
  if (!match) {
    return { type: '', rest: trimmed }
  }

  let type = match[1]
  let index = match[1].length
  // 紧邻的括号（decimal(10,2) / enum('a','b')）
  if (trimmed[index] === '(') {
    const close = findClosingParen(trimmed, index)
    if (close > index) {
      type += trimmed.slice(index, close + 1)
      index = close + 1
    }
  }

  let rest = trimmed.slice(index)
  for (;;) {
    const next = /^\s+([a-zA-Z]+)/.exec(rest)
    if (!next) {
      break
    }

    if (!TYPE_CONTINUATIONS.includes(next[1].toLowerCase())) {
      break
    }

    type += ` ${next[1]}`
    rest = rest.slice(next[0].length)
  }

  return { type, rest }
}

/** 读 `COMMENT '...'` 的内容 */
function readComment(text: string): string {
  const match = /comment\s*=?\s*'((?:[^'\\]|\\.|'')*)'/i.exec(text)
  if (!match) {
    return ''
  }

  return match[1].replace(/''/g, "'").replace(/\\(.)/g, '$1')
}

/** 列定义的解析结果（列本身 + 可能的内联外键） */
interface ParsedColumn {
  /** 列本身（名称 / 归一化类型 / 主键与 NOT NULL 标记） */
  column: ErColumn
  /** 内联 `REFERENCES parent(col)` 指向的表 */
  reference: { parent: string; columns: string[] } | null
}

/** 解析列定义 */
function parseColumn(part: string): ParsedColumn | null {
  const { name, rest } = readIdentifier(part)
  if (!name) {
    return null
  }

  const { type, rest: tail } = readType(rest)
  if (!type) {
    return null
  }

  const inline = /\breferences\s+([`"[]?[\w$.]+[`"\]]?)\s*(\([^)]*\))?/i.exec(tail)
  const column: ErColumn = {
    name,
    type,
    comment: readComment(part),
    primaryKey: /\bprimary\s+key\b/i.test(tail),
    foreignKey: inline !== null,
    nullable: !/\bnot\s+null\b/i.test(tail),
    autoIncrement: /\bauto_?increment\b/i.test(tail),
  }

  return {
    column,
    reference: inline
      ? {
          parent: unquoteIdentifier(inline[1]),
          columns: inline[2] ? parseColumnList(inline[2]) : [],
        }
      : null,
  }
}

/** 解析 `(a, b)` 里的列名列表 */
function parseColumnList(text: string): string[] {
  const match = /\(([^)]*)\)/.exec(text)
  if (!match) {
    return []
  }

  return match[1]
    .split(',')
    .map((item) => unquoteIdentifier(item.trim()))
    .filter(Boolean)
}

/** 解析表级约束 */
function parseTableConstraint(part: string): {
  kind: 'primary' | 'foreign'
  columns: string[]
  parent: string
  parentColumns: string[]
  constraint: string
} | null {
  const primary = /^primary\s+key\s*(\([^)]*\))/i.exec(part)
  if (primary) {
    return { kind: 'primary', columns: parseColumnList(primary[1]), parent: '', parentColumns: [], constraint: '' }
  }

  const foreign = /(?:constraint\s+([`"[]?[\w$]+[`"\]]?)\s+)?foreign\s+key\s*(\([^)]*\))\s*references\s+([`"[]?[\w$.]+[`"\]]?)\s*(\([^)]*\))?/i.exec(
    part,
  )
  if (foreign) {
    return {
      kind: 'foreign',
      columns: parseColumnList(foreign[2]),
      parent: unquoteIdentifier(foreign[3]),
      parentColumns: foreign[4] ? parseColumnList(foreign[4]) : [],
      constraint: foreign[1] ? unquoteIdentifier(foreign[1]) : '',
    }
  }

  return null
}

/**
 * 解析建表语句列表。
 *
 * @param sql 原始 SQL 文本
 */
export function parseSqlToEr(sql: string): SqlErParseResult {
  const empty: SqlErParseResult = { ok: false, tables: [], relations: [], warnings: [], error: '' }
  const cleaned = stripComments(sql)
  if (!cleaned.trim()) {
    return { ...empty, error: 'pages.sqlEr.errors.empty' }
  }

  const tables = new Map<string, MutableTable>()
  const relations: ErRelation[] = []
  const warnings: ErWarning[] = []

  const createPattern = /create\s+(?:temporary\s+)?table\s+(?:if\s+not\s+exists\s+)?([`"[]?[\w$]+[`"\]]?(?:\s*\.\s*[`"[]?[\w$]+[`"\]]?)?)\s*\(/gi
  let match: RegExpExecArray | null
  while ((match = createPattern.exec(cleaned)) !== null) {
    const openIndex = match.index + match[0].length - 1
    const closeIndex = findClosingParen(cleaned, openIndex)
    if (closeIndex < 0) {
      continue
    }

    const tableName = match[1].replace(/\s+/g, '').split('.').map(unquoteIdentifier).join('.')
    const body = cleaned.slice(openIndex + 1, closeIndex)
    const trailing = cleaned.slice(closeIndex + 1, cleaned.indexOf(';', closeIndex) >= 0 ? cleaned.indexOf(';', closeIndex) : closeIndex + 400)

    const table: MutableTable = {
      name: tableName,
      comment: readComment(trailing),
      columns: [],
      primaryKeys: [],
    }

    for (const part of splitTopLevel(body)) {
      if (!part) {
        continue
      }

      const constraint = parseTableConstraint(part)
      if (constraint) {
        if (constraint.kind === 'primary') {
          table.primaryKeys.push(...constraint.columns)
        } else {
          for (const column of constraint.columns) {
            relations.push({ parent: constraint.parent, child: tableName, column, constraint: constraint.constraint })
          }
        }

        continue
      }

      // 普通索引 / 检查约束 / 全文索引：与 ER 图无关
      if (/^(unique\s+)?(key|index|fulltext|spatial|check)\b/i.test(part)) {
        continue
      }

      const parsed = parseColumn(part)
      if (parsed) {
        table.columns.push(parsed.column)
        if (parsed.reference) {
          relations.push({
            parent: parsed.reference.parent,
            child: tableName,
            column: parsed.column.name,
            constraint: '',
          })
        }
      }
    }

    // 表级主键回填
    for (const key of table.primaryKeys) {
      const column = table.columns.find((item) => item.name === key)
      if (column) {
        column.primaryKey = true
        column.nullable = false
      }
    }

    tables.set(tableName, table)
  }

  // ALTER TABLE ... ADD [CONSTRAINT x] FOREIGN KEY (col) REFERENCES parent (col)
  const alterPattern =
    /alter\s+table\s+(?:only\s+)?([`"[]?[\w$.]+[`"\]]?)\s+add\s+(?:constraint\s+([`"[]?[\w$]+[`"\]]?)\s+)?foreign\s+key\s*(\([^)]*\))\s*references\s+([`"[]?[\w$.]+[`"\]]?)\s*(\([^)]*\))?/gi
  while ((match = alterPattern.exec(cleaned)) !== null) {
    const child = match[1].split('.').map(unquoteIdentifier).join('.')
    for (const column of parseColumnList(match[3])) {
      relations.push({
        parent: unquoteIdentifier(match[4]),
        child,
        column,
        constraint: match[2] ? unquoteIdentifier(match[2]) : '',
      })
    }
  }

  if (tables.size === 0) {
    return { ...empty, error: 'pages.sqlEr.errors.noCreateTable' }
  }

  // 外键字段标记 + 悬空引用提示
  const known = new Set(tables.keys())
  const validRelations: ErRelation[] = []
  for (const relation of relations) {
    if (!known.has(relation.parent) || !known.has(relation.child)) {
      warnings.push({
        key: 'pages.sqlEr.warnings.missingTable',
        params: { table: relation.child, parent: relation.parent },
      })
      continue
    }

    validRelations.push(relation)
    const column = tables.get(relation.child)?.columns.find((item) => item.name === relation.column)
    if (column) {
      column.foreignKey = true
    }
  }

  return {
    ok: true,
    tables: [...tables.values()].map((table) => ({
      name: table.name,
      comment: table.comment,
      columns: table.columns,
    })),
    relations: validRelations,
    warnings,
    error: '',
  }
}

/** Mermaid 属性类型只允许单词：`varchar(255) unsigned` → `varchar` */
function mermaidType(type: string): string {
  const base = type.replace(/\([^)]*\)/g, '').trim().split(/\s+/)[0].toLowerCase()
  return base.replace(/[^\w]/g, '') || 'string'
}

/** Mermaid 标识符只允许字母数字下划线 */
function mermaidName(name: string): string {
  return name.replace(/\./g, '_').replace(/[^\w]/g, '_')
}

/** Mermaid 注释里不能出现裸双引号 */
function mermaidLabel(text: string): string {
  return text.replace(/"/g, "'")
}

/**
 * 生成 Mermaid `erDiagram` 文本。
 *
 * @param result `parseSqlToEr` 的结果
 */
export function toMermaidEr(result: SqlErParseResult): string {
  const lines: string[] = ['erDiagram']

  for (const table of result.tables) {
    const entityName = mermaidName(table.name)
    if (table.columns.length === 0) {
      lines.push(`  ${entityName} {`)
      lines.push(`    string empty "无字段"`)
      lines.push('  }')
      continue
    }

    lines.push(`  ${entityName} {`)
    const used = new Set<string>()
    for (const column of table.columns) {
      const name = mermaidName(column.name)
      if (used.has(name)) {
        continue
      }

      used.add(name)
      const keys: string[] = []
      if (column.primaryKey) {
        keys.push('PK')
      }

      if (column.foreignKey) {
        keys.push('FK')
      }

      const label = mermaidLabel(column.comment || column.name)
      lines.push(`    ${mermaidType(column.type)} ${name}${keys.length ? ` ${keys.join(',')}` : ''} "${label}"`)
    }

    lines.push('  }')
  }

  for (const relation of result.relations) {
    const label = mermaidLabel(`${relation.column}${relation.constraint ? ` (${relation.constraint})` : ''}`)
    lines.push(`  ${mermaidName(relation.parent)} ||--o{ ${mermaidName(relation.child)} : "${label}"`)
  }

  return lines.join('\n')
}
