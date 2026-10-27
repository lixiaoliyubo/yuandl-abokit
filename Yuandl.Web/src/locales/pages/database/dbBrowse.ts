/**
 * dbBrowse 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 🔴 转义提醒：字面花括号写成 `\\{` `\\}`（源码两个反斜杠），
 *    否则 vue-i18n 会当占位符解析并**静默吞掉**后半段。
 */

import type { PageMessages } from "../../catalog-types/types";

const zh = {
  connectDb: "连接数据库",
  connStringHint:
    "粘贴连接字符串，自动识别 MySQL / SQL Server / PostgreSQL / Oracle / SQLite / Access",
  connect: "连接",
  quickConnectLocalMysql: "一键连接本地 MySQL（root/root）",
  bridgeNotReady: "宿主桥未就绪",
  readonlyDefault:
    "默认只读：连上后仅允许查询，需要增删改请在页面顶部开启「读写模式」。",
  total: "共",
  tableCount: "张表",
  /** 连接成功的提示（{dbType} = 数据库类型，{tables} = 「，N 张表」片段） */
  connectSuccess: "连接成功（{dbType}{tables}）",
  /** 连接成功提示里的表数量片段（{p0} = 表数） */
  connectSuccessTables: "，{p0} 张表",
  schema: "模式",
  refreshTables: "刷新表",
  disconnect: "断开",
  view: "视图",
  firstPage: "首页",
  prevPage: "上一页",
  nextPage: "下一页",
  exportWithArrow: "导出 ▾",
  fieldCount: "个字段",
  execute: "执行（Ctrl+Enter）",
  limit: "上限",
  rowCount: "行 /",
  recent: "最近：",
  openTableData: "打开表数据",
  genSelect: "生成 SELECT 语句",
  genCreateTable: "生成 CREATE TABLE 语句",
  copyTableName: "复制表名",
  connStringPlaceholder:
    "例如：Server=localhost;Port=3306;Database=mydb;Uid=root;Pwd=***;",
  readWrite: "读写",
  readOnly: "只读",
  filterTablePlaceholder: "筛选表名 / 注释…",
  noTables: "无表",
  tabData: "表数据",
  selectTableHint: "从左侧选择一张表",
  tabSchema: "字段结构",
  colField: "字段",
  colType: "类型",
  colLength: "长度",
  colNullable: "可空",
  colComment: "说明",
  tabConsole: "SQL 控制台",
  sqlPlaceholder:
    "SELECT * FROM ...（Ctrl+Enter 执行，输入表名 / 字段名有补全提示）",
  expandTableList: "展开表列表",
  collapseTableList: "收起表列表",
  truncatedNote: "（超上限已截断）",
  totalRows: "共 {p0} 行",
  execOk: "执行成功，影响 {p0} 行（{p1} ms）",
  overLimit: "（超出上限，仅显示前 {p0} 行）",
  needConnString: "请粘贴连接字符串",
  disconnected: "已断开",
  enterRwModeTitle: "开启读写模式",
  confirmRwBtn: "我确认，开启读写",
  keepReadOnly: "还是只读吧",
  rwModeEntered: "已进入读写模式，写操作会立即生效",
  readonlyNotice:
    "只读模式：仅允许 SELECT / WITH / SHOW / DESCRIBE / EXPLAIN，写操作会被宿主拒绝。",
  rwWarning:
    "⚠ 读写模式：INSERT / UPDATE / DELETE / CREATE / ALTER 会立即生效；DROP / TRUNCATE / GRANT 仍被拒绝。",
  copyFailed: "复制失败",
  tableName: "表名",
  createTableStmt: "CREATE TABLE 语句",
  nothingToExport: "没有可导出的数据",
  primaryKey: "主键",
  yes: "是",
  enterRwMode:
    "即将进入读写模式，可以对数据库执行 INSERT / UPDATE / DELETE / CREATE / ALTER。\\n",
  destructiveBlocked:
    "DROP / TRUNCATE / GRANT / 多语句等毁灭级操作仍会被拒绝。\\n\\n",
  currentDbConfirm: "当前库：{p0}\\n请确认这不是生产环境，或已做好备份。",
  execOkRows: "执行成功，影响 {p0} 行",
  copiedSuffix: "已复制{p0}",
  readSchemaFailed: "读取字段结构失败：{p0}",
  exported: "已导出 {p0}（{p1}，{p2} 行）",
  openReadWriteMode: "部开启「读写模式」。",
  table: "表",
  column: "段",
  createTableStmtPart: "ATE TABLE 语句",
  errors: {
    noSession: "数据库连接会话不存在或已关闭",
    sqlRequired: "SQL 不能为空",
    multiStatement:
      "不支持一次执行多条语句（请分开执行，便于定位出错的那一条）",
    dangerousStatement:
      "出于安全考虑，{keyword} 一律禁止执行（即使已开启读写模式）",
    unknownStatement:
      "无法识别的语句（{leader}）；支持 SELECT / INSERT / UPDATE / DELETE / REPLACE / CREATE / ALTER / SHOW 等",
    readOnlyOnly:
      "只允许只读查询（{leaders}），当前以 {leader} 开头。需要增删改请先在页面顶部开启「读写模式」",
    writeModeRequired:
      "只读模式下禁止 {keyword} 语句。需要增删改请先在页面顶部开启「读写模式」",
    connectionRequired: "连接字符串不能为空",
    invalidTableName: "表名包含非法字符",
  },
};

const en: PageMessages<typeof zh> = {
  connectDb: "Connect to database",
  connStringHint:
    "Paste a connection string; MySQL / SQL Server / PostgreSQL / Oracle / SQLite / Access are detected automatically",
  connect: "Connect",
  quickConnectLocalMysql: "One-click connect to local MySQL (root/root)",
  bridgeNotReady: "Host bridge not ready",
  readonlyDefault:
    'Read-only by default: only queries are allowed after connecting. Enable "Read/write mode" at the top of the page to allow writes.',
  total: "Total ",
  tableCount: " tables",
  connectSuccess: "Connected ({dbType}{tables})",
  connectSuccessTables: ", {p0} tables",
  schema: "Schema",
  refreshTables: "Refresh tables",
  disconnect: "Disconnect",
  view: "View",
  firstPage: "First page",
  prevPage: "Previous page",
  nextPage: "Next page",
  exportWithArrow: "Export ▾",
  fieldCount: " fields",
  execute: "Execute (Ctrl+Enter)",
  limit: "Limit",
  rowCount: " rows / ",
  recent: "Recent:",
  openTableData: "Open table data",
  genSelect: "Generate SELECT statement",
  genCreateTable: "Generate CREATE TABLE statement",
  copyTableName: "Copy table name",
  connStringPlaceholder:
    "e.g. Server=localhost;Port=3306;Database=mydb;Uid=root;Pwd=***;",
  readWrite: "Read/write",
  readOnly: "Read-only",
  filterTablePlaceholder: "Filter table name / comment…",
  noTables: "No tables",
  tabData: "Table data",
  selectTableHint: "Pick a table on the left",
  tabSchema: "Column structure",
  colField: "Field",
  colType: "Type",
  colLength: "Length",
  colNullable: "Nullable",
  colComment: "Comment",
  tabConsole: "SQL console",
  sqlPlaceholder:
    "SELECT * FROM ... (Ctrl+Enter to run; table / column names are autocompleted)",
  expandTableList: "Expand table list",
  collapseTableList: "Collapse table list",
  truncatedNote: " (truncated at the limit)",
  totalRows: "Total {p0} rows",
  execOk: "Succeeded, {p0} rows affected ({p1} ms)",
  overLimit: " (over the limit, only the first {p0} rows are shown)",
  needConnString: "Please paste a connection string",
  disconnected: "Disconnected",
  enterRwModeTitle: "Enter read/write mode",
  confirmRwBtn: "Yes, enable read/write",
  keepReadOnly: "Keep read-only",
  rwModeEntered:
    "Read/write mode is on; write operations take effect immediately",
  readonlyNotice:
    "Read-only mode: only SELECT / WITH / SHOW / DESCRIBE / EXPLAIN are allowed; writes are rejected by the host.",
  rwWarning:
    "⚠ Read/write mode: INSERT / UPDATE / DELETE / CREATE / ALTER take effect immediately; DROP / TRUNCATE / GRANT are still rejected.",
  copyFailed: "Copy failed",
  tableName: "table name",
  createTableStmt: "CREATE TABLE statement",
  nothingToExport: "No data to export",
  primaryKey: "primary key",
  yes: "Yes",
  enterRwMode:
    "About to enter read/write mode, where INSERT / UPDATE / DELETE / CREATE / ALTER can be run against the database.\n",
  destructiveBlocked:
    "Destructive operations such as DROP / TRUNCATE / GRANT / multi-statement are still rejected.\n\n",
  currentDbConfirm:
    "Current database: {p0}\nMake sure this is not a production environment, or that you have a backup.",
  execOkRows: "Succeeded, {p0} rows affected",
  copiedSuffix: "{p0}copied",
  readSchemaFailed: "Failed to read column structure: {p0}",
  exported: "Exported {p0} ({p1}, {p2} rows)",
  openReadWriteMode: "read/write mode.",
  table: "table",
  column: "columns",
  createTableStmtPart: "ATE TABLE statement",
  errors: {
    noSession: "The database connection session does not exist or was closed",
    sqlRequired: "The SQL must not be empty",
    multiStatement:
      "Running several statements at once is not supported (run them one by one so the failing one is easier to locate)",
    dangerousStatement:
      "For safety, {keyword} is always forbidden (even in read/write mode)",
    unknownStatement:
      "Unrecognized statement ({leader}); supported: SELECT / INSERT / UPDATE / DELETE / REPLACE / CREATE / ALTER / SHOW, etc.",
    readOnlyOnly:
      "Only read-only queries are allowed ({leaders}); the statement starts with {leader}. Turn on read/write mode at the top of the page to add, update or delete data",
    writeModeRequired:
      "The {keyword} statement is forbidden in read-only mode. Turn on read/write mode at the top of the page to add, update or delete data",
    connectionRequired: "The connection string must not be empty",
    invalidTableName: "The table name contains invalid characters",
  },
};

export default { zh, en };

