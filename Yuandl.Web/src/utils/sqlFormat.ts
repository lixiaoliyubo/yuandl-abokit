/**
 * SQL 格式化
 * ----------------------------------------------------------------------------
 * 使用 npm 的 `sql-formatter`（上游持续维护，方言从 10 种扩到 24 种），
 * 本模块只引入需要的 10 种方言。
 *
 * ## 一致性（用 `tools/oracle-sql/` 实测）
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
 *    `[方括号]` 拿到 PostgreSQL 方言下会直接报错。这算改进，但用户会看到以前
 *    "能用"的输入现在报错。
 * 2. **不再"输入即格式化"**，改成按钮触发。避免输入到一半时不停闪错误。
 * 3. 关键词大小写由上游的判定表决定（`name`→`NAME` 这类差异）。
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
  /** 显示名 */
  readonly label: string
  /**
   * 显示名的**词条 key**（可选）。
   *
   * 🔴 方言名绝大多数是产品名（MySQL / PostgreSQL …），不翻译；
   *    只有「标准 SQL」这种自造名需要按语言切换 —— 视图里用
   *    `item.labelKey ? t(item.labelKey) : item.label` 取值。
   */
  readonly labelKey?: string
  readonly config: DialectConfig
}

/** 方言列表 */
export const SQL_DIALECTS: readonly SqlDialectInfo[] = [
  { id: 'db2', label: 'Db2', config: db2 },
  { id: 'mariadb', label: 'MariaDB', config: mariadb },
  { id: 'mysql', label: 'MySQL', config: mysql },
  { id: 'n1ql', label: 'N1ql', config: n1ql },
  { id: 'plsql', label: 'PL/SQL', config: plsql },
  { id: 'postgresql', label: 'PostgreSQL', config: postgresql },
  { id: 'redshift', label: 'Amazon Redshift', config: redshift },
  { id: 'spark', label: 'Spark SQL', config: spark },
  { id: 'sql', label: '标准 SQL', labelKey: 'pages.sqlFormat.dialectStandard', config: sql },
  { id: 'tsql', label: 'Transact-SQL', config: transactsql },
]

/** 查找方言。 */
function findDialect(id: string): SqlDialectInfo {
  const found = SQL_DIALECTS.find((item) => item.id === id)
  if (!found) {
    // 🔴 这条是「程序员错误」（id 来自选项列表，正常不会走到），用语言中立的技术文案；
    //    面向用户的提示由页面按当前语言给出。
    throw new Error(`Unsupported SQL dialect: ${id}`)
  }
  return found
}

/**
 * SQL 解析失败。
 *
 * 🔴 `detail` 是上游 `sql-formatter` 的原文（语言中立），
 *    「SQL 解析失败：」这层前缀由**页面**按当前语言加 —— util 里不写死中文。
 */
export class SqlParseError extends Error {
  constructor(readonly detail: string) {
    super(detail)
    this.name = 'SqlParseError'
  }
}

export type SqlIndentMode = 'two' | 'four' | 'tab'

/**
 * 缩进选项。
 *
 * 🔴 `labelKey` 存的是**词条 key**（不是文案本身）—— 中文「2 个空格」与英文
 *    "2 spaces" 语序不同，不能靠拼字符串凑；视图里用 `t(item.labelKey)` 取值。
 */
export const SQL_INDENT_OPTIONS: readonly { value: SqlIndentMode; labelKey: string }[] = [
  { value: 'two', labelKey: 'pages.sqlFormat.indentTwo' },
  { value: 'four', labelKey: 'pages.sqlFormat.indentFour' },
  { value: 'tab', labelKey: 'pages.sqlFormat.indentTab' },
]

/**
 * 占位符类型。
 *
 * ⚠️ 必须显式配置 `?` / `:name` / `$1` / `@var` 占位符，
 * 否则上游默认只认其中一部分，会直接报 "Parse error: Unexpected '?'"。
 */
const PARAM_TYPES = {
  positional: true,
  numbered: ['$'] as const,
  named: [':', '@'] as const,
  quoted: [':', '@', '$'] as const,
}

const CRLF = '\r\n'

/** 返回 indent 选项。 */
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
 * @throws {SqlParseError} SQL 语法在所选方言下不合法（含清晰的错误位置）
 */
export function formatSql(sqlText: string, dialectId: string, indent: SqlIndentMode): string {
  if (!sqlText.trim()) {
    return ''
  }

  // 方言 id 非法属于「程序员错误」，不进 try —— 否则会被包装成解析失败
  const dialectConfig = findDialect(dialectId).config

  let formatted: string
  try {
    formatted = formatDialect(sqlText, {
      dialect: dialectConfig,
      ...indentOptions(indent),
      keywordCase: 'upper',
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
    throw new SqlParseError(message.replace(/\s*\n\s*/g, ' ').trim())
  }

  // 换行统一为 CRLF
  return formatted.replace(/\r\n/g, '\n').replace(/\n/g, CRLF)
}

/** 示例 SQL */
export const SQL_SAMPLE = `select u.id, u.name, o.total
from users u
join orders o on u.id = o.user_id
where u.age > 18 and o.status = 'paid'
group by u.id, u.name
having sum(o.total) > 100
order by o.total desc limit 10;`
