/**
 * sqlDialect 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 🔴 转义提醒：字面花括号写成 `\\{` `\\}`（源码两个反斜杠），
 *    否则 vue-i18n 会当占位符解析并**静默吞掉**后半段。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {

  dialectConvert: '方言互转',
  source: '源',
  target: '目标',
  demo: '示例',
  openFile: '打开文件',
  resetDefaults: '恢复默认',
  convertPagination: '改写分页',
  convertFunctions: '改写函数（NOW / CONCAT / IFNULL…）',
  uppercaseKeywords: '关键字大写',
  addSemicolon: '补结尾分号',
  identifierCase: '标识符大小写',
  caseKeep: '保留',
  caseUpper: '大写',
  caseLower: '小写',
  unsupportedNote: '改不动的部分（建表里的自增、方言独有的窗口函数等）会原样保留，并在下方「警告」里点名 —— 请务必看一眼再贴进生产脚本。',
  simpleConditionNote: '只直译同级的 AND / OR 简单条件；LIKE 的',
  likeToRegex: '转正则、IN 转',
  complexNote: '。复杂嵌套会提示人工核对。',
  inputPane: '输入（',
  clear: '清空',
  outputPane: '输出（',
  useAsInput: '设为输入',
  copy: '复制',
  changesCount: '已改动（',
  noChanges: '没有需要改动的地方',
  warningsCount: '警告（',
  noWarnings: '没有需要人工确认的地方',
  sqlWithWhere: 'SQL（含 WHERE）',
  mongoQuery: 'Mongo 查询',
  /** 复制提示里的「结果」标签 */
  resultLabel: '结果',
  usableFor: '可用于',
  orDotNet: '或 .NET 里的',
  forComparison: '对照。',
  sqlPlaceholder: '粘贴 SQL，或把 .sql 文件拖进来',
  wherePlaceholder: '粘贴带 WHERE 的查询',
  dropSql: '松开载入 SQL',
  selectSqlFile: '选择 SQL 文件',
  sqlFileFilter: 'SQL 文件 (*.sql)\\|*.sql\\|所有文件 (*.*)\\|*.*',
  resultAsInput: '已把结果设为新的输入',
  copiedSuffix: '{p0}已复制',
  copyFailed: '复制失败：{p0}',
  loaded: '已载入 {p0}',
  openFailed: '打开失败：{p0}',
  readBeforeProd: '必看一眼再贴进生产脚本。',
  simpleCondition: '简单条件；LIKE 的',
  convert: '转',
  of: '的',
  /**
   * `utils/sqlDialect.ts` 产出的「改了什么 / 哪里要人工看」提示。
   * 🔴 这些字符串是**直接上屏的界面文案**（页面的「改动」与「警告」两块），
   *    不是数据 —— utils 不是组件，用 `translate()` 取词条。
   */
  notes: {
    pageToOffsetFetchLimit: '分页改为 OFFSET … FETCH NEXT（LIMIT …）',
    pageToOffsetFetch: '分页改为 OFFSET … FETCH NEXT',
    pageToOffsetFetchMysql: '分页改为 OFFSET … FETCH NEXT（MySQL 的 LIMIT offset, count 写法）',
    pageToLimitOffset: '分页改为 LIMIT … OFFSET',
    topToLimit: 'SELECT TOP n 改为 LIMIT n',
    orderByRequired:
      '目标方言的 OFFSET/FETCH 要求先有 ORDER BY —— 已自动补 `ORDER BY (SELECT NULL)`，分页顺序不确定，建议换成有意义的排序',
    concatRewrite: '字符串拼接改写',
    sqlServerConcat:
      'SQL Server 不支持 `\\|\\|` 拼接：本工具没有自动改成 `+`（可能出现在字符串字面量里），请人工确认',
    boolLiteral: '布尔字面量 → 1/0',
    strToDate: '字符串转日期',
    numCast: '数字转换',
    nowCall: '当前时间 → ',
    nullReplace: '空值替换 → ',
    autoIncrement: '建表语句里的 AUTO_INCREMENT 未自动改写（各库写法差异大，建议人工处理）',
    identity: '建表语句里的 IDENTITY(1,1) 未自动改写',
    oracleUpper:
      'Oracle 标识符默认会转大写；如果库里有小写命名的对象，请把「标识符大小写」设为 lower 并确认',
    noWhere: '没有找到 WHERE 子句',
    parenGroup: '条件里有括号分组 —— 本工具只做同级 AND/OR 的直译，请人工核对嵌套逻辑',
    inBetweenLike: '含 IN / BETWEEN / LIKE / EXISTS 等条件，已按规则直译，请核对正则与边界',
    untranslatable: '这条条件没法直译，已原样保留为注释：{text}',
    orBranch: '$or 分支',
    orFlattened: '含 OR 的分支被扁平处理，复杂组合请人工调整',
    /** 标识符引用改写提示（{quote} = 带引号的示例名，{count} = 处数） */
    identifierQuoted: '标识符引用改为 {quote}（{count} 处）',
  },
}

const en: PageMessages<typeof zh> = {

  dialectConvert: 'Dialect conversion',
  source: 'Source',
  target: 'Target',
  demo: 'Demo',
  openFile: 'Open file',
  resetDefaults: 'Reset to defaults',
  convertPagination: 'Rewrite pagination',
  convertFunctions: 'Rewrite functions (NOW / CONCAT / IFNULL…)',
  uppercaseKeywords: 'Uppercase keywords',
  addSemicolon: 'Append a trailing semicolon',
  identifierCase: 'Identifier case',
  caseKeep: 'Keep',
  caseUpper: 'Uppercase',
  caseLower: 'Lowercase',
  unsupportedNote: 'Parts that cannot be rewritten (auto-increment in CREATE TABLE, dialect-specific window functions, etc.) are kept as-is and named in the "Warnings" section below — always review them before pasting into a production script.',
  simpleConditionNote: 'Only sibling AND / OR conditions are translated literally; LIKE ',
  likeToRegex: 'becomes a regex, IN becomes ',
  complexNote: '. Complex nesting is flagged for manual review.',
  inputPane: 'Input (',
  clear: 'Clear',
  outputPane: 'Output (',
  useAsInput: 'Use as input',
  copy: 'Copy',
  changesCount: 'Changes (',
  noChanges: 'Nothing to change',
  warningsCount: 'Warnings (',
  noWarnings: 'Nothing to confirm manually',
  sqlWithWhere: 'SQL (with WHERE)',
  mongoQuery: 'Mongo query',
  resultLabel: 'Result',
  usableFor: 'Usable for ',
  orDotNet: ' or the .NET ',
  forComparison: ' for comparison.',
  sqlPlaceholder: 'Paste SQL, or drop a .sql file here',
  wherePlaceholder: 'Paste a query with a WHERE clause',
  dropSql: 'Release to load the SQL',
  selectSqlFile: 'Select SQL file',
  sqlFileFilter: 'SQL files (*.sql)\\|*.sql\\|All files (*.*)\\|*.*',
  resultAsInput: 'The result is now the new input',
  copiedSuffix: '{p0}copied',
  copyFailed: 'Copy failed: {p0}',
  loaded: '{p0} loaded',
  openFailed: 'Open failed: {p0}',
  readBeforeProd: 'Always read it before pasting into a production script.',
  simpleCondition: 'simple condition; LIKE',
  convert: 'convert',
  of: 'of',
  notes: {
    pageToOffsetFetchLimit: 'Pagination changed to OFFSET … FETCH NEXT (LIMIT …)',
    pageToOffsetFetch: 'Pagination changed to OFFSET … FETCH NEXT',
    pageToOffsetFetchMysql: 'Pagination changed to OFFSET … FETCH NEXT (MySQL LIMIT offset, count form)',
    pageToLimitOffset: 'Pagination changed to LIMIT … OFFSET',
    topToLimit: 'SELECT TOP n changed to LIMIT n',
    orderByRequired:
      'The target dialect requires ORDER BY before OFFSET/FETCH — `ORDER BY (SELECT NULL)` was added automatically, so the page order is undefined; use a meaningful sort instead',
    concatRewrite: 'String concatenation rewritten',
    sqlServerConcat:
      'SQL Server does not support `\\|\\|` concatenation: this tool did not rewrite it to `+` (it may appear inside string literals) — please check it manually',
    boolLiteral: 'Boolean literal → 1/0',
    strToDate: 'String to date',
    numCast: 'Number cast',
    nowCall: 'Current time → ',
    nullReplace: 'Null replacement → ',
    autoIncrement: 'AUTO_INCREMENT in the CREATE TABLE statement was not rewritten (each database spells it differently — handle it manually)',
    identity: 'IDENTITY(1,1) in the CREATE TABLE statement was not rewritten',
    oracleUpper:
      'Oracle identifiers are upper-cased by default; if your database has lower-case named objects, set "Identifier case" to lower and confirm',
    noWhere: 'No WHERE clause was found',
    parenGroup:
      'The condition contains parenthesised groups — this tool only translates sibling AND/OR conditions, so please check the nested logic manually',
    inBetweenLike:
      'The condition contains IN / BETWEEN / LIKE / EXISTS and was translated by rule — please check the regex and the boundaries',
    untranslatable: 'This condition cannot be translated literally and was kept as a comment: {text}',
    orBranch: '$or branch',
    orFlattened: 'Branches joined with OR were flattened — adjust complex combinations manually',
    identifierQuoted: 'Identifier quoting changed to {quote} ({count} occurrences)',
  },
}

export default { zh, en }
