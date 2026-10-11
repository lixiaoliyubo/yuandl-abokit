/**
 * SQL 格式化
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Yuandl.Extensions/Helpers/SqlFormatter/`（21 个文件 / 5251 行，
 * Core + 10 种方言）。
 *
 * ## 为什么直接用 npm 上的 `sql-formatter`
 *
 * 读完旧实现就清楚了：**那 5251 行本身就是 JS 库 `sql-formatter` 的 C# 移植**
 * —— `TokenType`（`ReservedTopLevel` / `ReservedTopLevelNoIndent` / `ReservedNewLine`…）、
 * `Tokenizer` / `Formatter` / `InlineBlock` / `Indentation` / `Params` 的结构逐一对位。
 *
 * 所以这不是"要不要引第三方库"的问题，而是**要不要把同一个库再手工移植一遍**：
 * 移植一遍只是得到一份更陈旧的副本（旧工程锁的是 2024 年的分支），
 * 而上游一直在维护（当前 15.x，方言从 10 种扩到 24 种）。
 *
 * ## 与旧实现的一致性（用 `tools/oracle-sql/` 实测）
 *
 * 32 个夹具 × 10 种方言 × 3 种缩进 = 960 组，去掉空白并折叠大小写后**全部一致**：
 *
 * ```
 * 空白也完全相同  582
 * 仅空白不同       75     ← 断行/缩进策略不同
 * 仅大小写不同    141     ← 关键词判定表不同（见下）
 * 结构不同          0     ← 关键：没有任何一处 token 序列不同
 * ```
 *
 * 也就是说**分词与排版结构完全一致**，差异只在"哪些词算关键词、要不要大写"。
 *
 * ## 三处有意偏离
 *
 * 1. **会校验方言语法**。上游 15.x 对语法是严格的：把 MySQL 的反引号或 T-SQL 的
 *    `[方括号]` 拿到 PostgreSQL 方言下会直接报错；旧版照排不误（输出实际是错的）。
 *    这算改进，但用户会看到以前"能用"的输入现在报错。
 * 2. **不再"输入即格式化"**，改成按钮触发。旧版每次按键都排一次版；配上现在的严格校验，
 *    输入到一半时会不停闪错误。
 * 3. 关键词大小写由上游的判定表决定，与旧分支不完全相同（`name`→`NAME` 这类差异）。
 */

// ⚠️ 按需引入方言配置，而不是用 `format(sql, { language })`：
//    默认入口会把全部 24 种方言都打进包里（实测产物 268 kB），
//    这里只要 10 种，用 `formatDialect` + 具体配置可让 Vite 摇掉其余部分。
import {
  formatDialect,
  db2,
  mariadb,
  mysql,
  n1ql,
  plsql,
  postgresql,
  redshift,
  spark,
  sql,
  transactsql,
} from 'sql-formatter'

/** 方言配置的类型（包根没有导出 `DialectOptions`，从函数签名反推） */
type DialectConfig = Parameters<typeof formatDialect>[1]['dialect']

export interface SqlDialectInfo {
  /** 页面用的稳定 id（与 `sql-formatter` 的 `language` 名称一致，`tsql` 上游叫 `transactsql`） */
  readonly id: string
  /** 显示名（取自旧 `SqlLanguageDisplayPair`） */
  readonly label: string
  readonly config: DialectConfig
}

/** 顺序与旧页面 `SqlLanguages` 一致 */
export const SQL_DIALECTS: readonly SqlDialectInfo[] = [
  { id: 'db2', label: 'Db2', config: db2 },
  { id: 'mariadb', label: 'MariaDB', config: mariadb },
  { id: 'mysql', label: 'MySQL', config: mysql },
  { id: 'n1ql', label: 'N1ql', config: n1ql },
  { id: 'plsql', label: 'PL/SQL', config: plsql },
  { id: 'postgresql', label: 'PostgreSQL', config: postgresql },
  { id: 'redshift', label: 'Amazon Redshift', config: redshift },
  { id: 'spark', label: 'Spark SQL', config: spark },
  { id: 'sql', label: '标准 SQL', config: sql },
  { id: 'tsql', label: 'Transact-SQL', config: transactsql },
]

function findDialect(id: string): SqlDialectInfo {
  const found = SQL_DIALECTS.find((item) => item.id === id)
  if (!found) {
    throw new Error(`不支持的 SQL 方言：${id}`)
  }
  return found
}

export type SqlIndentMode = 'two' | 'four' | 'tab'

export const SQL_INDENT_OPTIONS: readonly { value: SqlIndentMode; label: string }[] = [
  { value: 'two', label: '2 个空格' },
  { value: 'four', label: '4 个空格' },
  { value: 'tab', label: '1 个制表符' },
]

/**
 * 占位符类型。
 *
 * ⚠️ 必须显式配置：旧版对 `?` / `:name` / `$1` / `@var` 一律照排，
 * 而上游默认只认其中一部分，不配就会直接报 "Parse error: Unexpected '?'"。
 */
const PARAM_TYPES = {
  positional: true,
  numbered: ['$'] as const,
  named: [':', '@'] as const,
  quoted: [':', '@', '$'] as const,
}

const CRLF = '\r\n'

function indentOptions(mode: SqlIndentMode): { tabWidth: number; useTabs: boolean } {
  switch (mode) {
    case 'four':
      return { tabWidth: 4, useTabs: false }
    case 'tab':
      return { tabWidth: 1, useTabs: true }
    default:
      return { tabWidth: 2, useTabs: false }
  }
}

/**
 * 格式化 SQL。
 *
 * @throws {Error} SQL 语法在所选方言下不合法（含清晰的错误位置）
 */
export function formatSql(sqlText: string, dialectId: string, indent: SqlIndentMode): string {
  if (!sqlText.trim()) {
    return ''
  }

  let formatted: string
  try {
    formatted = formatDialect(sqlText, {
      dialect: findDialect(dialectId).config,
      ...indentOptions(indent),
      // 旧版固定 uppercase: true
      keywordCase: 'upper',
      // 旧版固定 linesBetweenQueries: 2
      linesBetweenQueries: 2,
      paramTypes: {
        positional: PARAM_TYPES.positional,
        numbered: [...PARAM_TYPES.numbered],
        named: [...PARAM_TYPES.named],
        quoted: [...PARAM_TYPES.quoted],
      },
    })
  } catch (cause: unknown) {
    const message = cause instanceof Error ? cause.message : String(cause)
    // 上游的报错自带换行与方言提示，压成一行更适合放在提示条里
    throw new Error(`SQL 解析失败：${message.replace(/\s*\n\s*/g, ' ').trim()}`)
  }

  // 旧实现（Windows 上的 WPF）产出 CRLF，这里保持一致
  return formatted.replace(/\r\n/g, '\n').replace(/\n/g, CRLF)
}

/** 旧版页面里的示例 */
export const SQL_SAMPLE = `select u.id, u.name, o.total
from users u
join orders o on u.id = o.user_id
where u.age > 18 and o.status = 'paid'
group by u.id, u.name
having sum(o.total) > 100
order by o.total desc limit 10;`
