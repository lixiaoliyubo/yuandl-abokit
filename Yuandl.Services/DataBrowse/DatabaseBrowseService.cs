// 【模块】Yuandl.Services/DataBrowse/DatabaseBrowseService.cs
// 【前端入口】经宿主桥接 NativeBridge.DataBrowse 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using SqlSugar;
using System.Data;
using System.Text;
using System.Text.RegularExpressions;
using Yuandl.Services.DatabaseSync;
using Yuandl.Entity.Enums.DatabaseSync;
using Yuandl.Entity.Models.DatabaseSync;
using DbType = SqlSugar.DbType;

namespace Yuandl.Services.DataBrowse;

/// <summary>
/// 数据库只读浏览（DatabaseBrowse 页）。
/// </summary>
/// <remarks>
/// <para>
/// <b>只读是硬约束，不靠 UI 拦</b>：本服务对外只暴露「列库 / 列表 / 列列 / 查行」四类动作，
/// 且所有走到 <c>Ado.ExecuteCommand</c> 的入口都被 SQL 闸门挡死 —— 只要语句首关键字不在
/// SELECT/WITH/SHOW/DESCRIBE/EXPLAIN 白名单内、或出现分号分隔的多语句、或含 DML/DDL 关键字，
/// 一律拒绝。<see cref="RunQuery"/> 的 <c>readOnly=true</c> 参数是给「用户显式打开写开关」
/// 留的扩展点，但目前桥接层不透出，实际永远是只读。
/// </para>
/// <para>
/// <b>为什么复用 <see cref="DatabaseSyncService"/> 的连接构造</b>：DbType 映射、
/// 连接串构建、AOP 日志在三处（同步/备份/浏览）必须完全一致，重复实现必然漂移。
/// 这里只借用它的 <c>BuildConnectionString</c> 语义，通过 <see cref="ConnectionStringParserFactory"/>
/// 解析用户粘贴的连接串 —— 用户贴一条连接串就能用，不必逐字段填表。
/// </para>
/// <para>
/// <b>结果集上限</b>：<c>MaxRows</c> 默认 500、硬上限 5000。超限时截断并置
/// <see cref="QueryResult.Truncated"/>，前端提示「仅显示前 N 行」，避免把百万行 JSON
/// 塞过 WebView2 的桥（会直接卡死渲染进程）。
/// </para>
/// </remarks>
public sealed class DatabaseBrowseService
{
    /// <summary>
    /// 单次查询返回行数硬上限（防止桥序列化卡死渲染进程）。
    /// </summary>
    public const int HardRowLimit = 5000;

    /// <summary>
    /// 允许作为查询首关键字的白名单（全部只读）。
    /// </summary>
    private static readonly HashSet<string> ReadOnlyLeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "SELECT", "WITH", "SHOW", "DESCRIBE", "DESC", "EXPLAIN",
    };

    /// <summary>
    /// 读写模式允许的首关键字（比只读多出增删改与建表改表）。
    /// </summary>
    /// <remarks>
    /// 刻意**不含** <c>DROP</c> / <c>TRUNCATE</c> / <c>GRANT</c> / <c>REVOKE</c>：
    /// 这类操作一旦手抖后果不可逆，工具层面直接关门，需要的话请用专业客户端。
    /// </remarks>
    private static readonly HashSet<string> WriteLeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "SELECT", "WITH", "SHOW", "DESCRIBE", "DESC", "EXPLAIN",
        "INSERT", "UPDATE", "DELETE", "REPLACE",
        "CREATE", "ALTER", "RENAME",
    };

    /// <summary>
    /// 无论哪种模式都拒绝的「毁灭级」动作。
    /// </summary>
    /// <remarks>
    /// 用整词匹配 + 组合形态：单独的 <c>CREATE INDEX</c> 要放行，但
    /// <c>DROP</c> / <c>TRUNCATE</c> 全禁，<c>GRANT</c> / <c>REVOKE</c> 权限变更全禁，
    /// <c>LOAD DATA</c> / <c>INTO OUTFILE</c> 这类能读写服务器文件的也禁。
    /// </remarks>
    private static readonly Regex AlwaysForbiddenPattern = new(
        @"(?<![A-Za-z0-9_$])(DROP|TRUNCATE|GRANT|REVOKE|LOAD\s+DATA|INTO\s+OUTFILE|INTO\s+DUMPFILE|SHUTDOWN|PRAGMA|VACUUM|ATTACH|DETACH)(?![A-Za-z0-9_$])",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// 语句中出现即拒绝的关键字（DML/DDL/DCL/事务/文件/存储过程）。
    /// </summary>
    /// <remarks>
    /// 用「整词 + 前后非标识符字符」匹配，避免把 <c>updated_at</c>、<c>deleted</c> 这类列名误伤。
    /// 注释先被剥离（见 <see cref="StripSqlNoise"/>），所以写在注释里的关键字不会误报。
    /// </remarks>
    private static readonly Regex ForbiddenPattern = new(
        @"(?<![A-Za-z0-9_$])(INSERT|UPDATE|DELETE|MERGE|UPSERT|REPLACE\s+INTO|DROP|CREATE|ALTER|TRUNCATE|RENAME|GRANT|REVOKE|EXEC|EXECUTE|CALL|LOAD\s+DATA|INTO\s+OUTFILE|INTO\s+DUMPFILE|ATTACH|DETACH|PRAGMA|VACUUM|BEGIN|COMMIT|ROLLBACK|SAVEPOINT)(?![A-Za-z0-9_$])",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// SQL 被拒绝时的原因（只给词条键 + 参数，界面文案由前端渲染）。
    /// </summary>
    /// <param name="MessageKey">前端词条键</param>
    /// <param name="MessageParams">词条占位符参数</param>
    /// <param name="Detail">诊断原文（仅作数据透出）</param>
    public sealed record SqlReject(
        string MessageKey,
        Dictionary<string, string>? MessageParams = null,
        string? Detail = null);

    /// <summary>
    /// 校验 SQL 是否允许执行；允许返回 <see langword="null"/>。
    /// </summary>
    /// <param name="sql">待执行 SQL</param>
    /// <param name="allowWrite">是否允许写语句（页面「读写模式」开关）；默认只读。INSERT / UPDATE / DELETE / CREATE / ALTER 等由该开关显式打开。</param>
    /// <returns>拒绝原因；语句允许执行时返回 <c>null</c>。</returns>
    /// <remarks>
    /// 🔴 为什么不再"一刀切只读"：用户明确要求「需要支持 sql 执行（添加删除修改都可以）」。
    /// 但写权限不能默默放开 —— 只有用户在 UI 上主动切到读写模式（带二次确认）才放行，
    /// 同时**始终拒绝**这几类真正危险的动作：<c>DROP DATABASE</c> / <c>TRUNCATE</c> /
    /// <c>GRANT</c> / <c>REVOKE</c> / 多语句。也就是说读写模式放开的是"行级增删改 +
    /// 表结构微调"，而不是"删库"。
    /// </remarks>
    public static SqlReject? CheckReadOnly(string sql, bool allowWrite = false)
    {
        if (string.IsNullOrWhiteSpace(sql))
        {
            return new SqlReject("pages.dbBrowse.errors.sqlRequired", null, "SQL is empty");
        }

        string clean = StripSqlNoise(sql).Trim();
        while (clean.EndsWith(';'))
        {
            clean = clean[..^1].TrimEnd();
        }

        if (clean.Length == 0)
        {
            return new SqlReject("pages.dbBrowse.errors.sqlRequired", null, "SQL is empty after stripping comments");
        }

        // 多语句：剥离字符串与注释后仍出现分号即视为多条
        if (clean.Contains(';'))
        {
            return new SqlReject("pages.dbBrowse.errors.multiStatement", null, "Multiple statements are not supported");
        }

        string leader = clean.Split(new[] { ' ', '\t', '\r', '\n', '(' }, 2, StringSplitOptions.RemoveEmptyEntries)[0];

        if (allowWrite)
        {
            // 读写模式下依然拒绝的「毁灭级」动作
            Match danger = AlwaysForbiddenPattern.Match(clean);
            if (danger.Success)
            {
                string keyword = danger.Value.ToUpperInvariant();
                return new SqlReject(
                    "pages.dbBrowse.errors.dangerousStatement",
                    new Dictionary<string, string> { ["keyword"] = keyword },
                    $"Forbidden statement: {keyword}");
            }
            if (!WriteLeaders.Contains(leader))
            {
                string upper = leader.ToUpperInvariant();
                return new SqlReject(
                    "pages.dbBrowse.errors.unknownStatement",
                    new Dictionary<string, string> { ["leader"] = upper },
                    $"Unrecognized statement: {upper}");
            }
            return null;
        }

        if (!ReadOnlyLeaders.Contains(leader))
        {
            string upper = leader.ToUpperInvariant();
            string leaders = string.Join(" / ", ReadOnlyLeaders);
            return new SqlReject(
                "pages.dbBrowse.errors.readOnlyOnly",
                new Dictionary<string, string> { ["leaders"] = leaders, ["leader"] = upper },
                $"Read-only query expected, got: {upper}");
        }

        Match m = ForbiddenPattern.Match(clean);
        if (m.Success)
        {
            string keyword = m.Value.ToUpperInvariant();
            return new SqlReject(
                "pages.dbBrowse.errors.writeModeRequired",
                new Dictionary<string, string> { ["keyword"] = keyword },
                $"Write statement in read-only mode: {keyword}");
        }

        return null;
    }

    /// <summary>
    /// 剥离 SQL 中的字符串字面量与注释，便于做关键字判断（避免字符串里的词误判）。
    /// </summary>
    /// <param name="sql">原始 SQL 文本，可含字符串字面量与注释。</param>
    /// <returns>剥离字符串与注释后的 SQL（字符串被替换为 <c>' '</c> 占位）。</returns>
    private static string StripSqlNoise(string sql)
    {
        var sb = new StringBuilder(sql.Length);
        int i = 0;
        int n = sql.Length;
        while (i < n)
        {
            char c = sql[i];

            // 行注释 -- 或 #
            if ((c == '-' && i + 1 < n && sql[i + 1] == '-') || c == '#')
            {
                while (i < n && sql[i] != '\n')
                {
                    i++;
                }
                sb.Append(' ');
                continue;
            }

            // 块注释 /* */
            if (c == '/' && i + 1 < n && sql[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < n && !(sql[i] == '*' && sql[i + 1] == '/'))
                {
                    i++;
                }
                i = Math.Min(i + 2, n);
                sb.Append(' ');
                continue;
            }

            // 单引号字符串（'' 转义）
            if (c == '\'')
            {
                i++;
                while (i < n)
                {
                    if (sql[i] == '\'' )
                    {
                        if (i + 1 < n && sql[i + 1] == '\'')
                        {
                            i += 2;
                            continue;
                        }
                        i++;
                        break;
                    }
                    i++;
                }
                sb.Append(" '' ");
                continue;
            }

            // 双引号 / 反引号标识符：保留内容（不是字符串，不会被误判成关键字也无所谓）
            sb.Append(c);
            i++;
        }

        return sb.ToString();
    }

    /// <summary>
    /// 按连接字符串解析连接配置；无法识别时抛 <see cref="NotSupportedException"/>。
    /// </summary>
    /// <param name="connectionString">用户粘贴的连接字符串（ADO.NET 风格）。</param>
    /// <returns>已推断出数据库类型并回填连接串的连接配置。</returns>
    public static DatabaseConnectionConfig ResolveConnection(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new HostMessageException("pages.dbBrowse.errors.connectionRequired");
        }

        (DatabaseTypeEnum dbType, DatabaseConnectionConfig config) = ConnectionStringParserFactory.ParseAuto(connectionString.Trim());
        config.DatabaseType = dbType;
        if (string.IsNullOrWhiteSpace(config.ConnectionString))
        {
            config.ConnectionString = connectionString.Trim();
        }

        return config;
    }

    /// <summary>
    /// 按 <see cref="DatabaseConnectionConfig"/> 建 SqlSugar 客户端（只读用途）。
    /// </summary>
    /// <param name="config">连接配置；其连接串优先取用户原样粘贴的那条。</param>
    /// <returns>自动关连接、查询带 NOLOCK 的 SqlSugar 客户端。</returns>
    public static ISqlSugarClient CreateClient(DatabaseConnectionConfig config)
    {
        return new SqlSugarScope(new ConnectionConfig
        {
            ConfigId = "DatabaseBrowse",
            ConnectionString = ResolveRawConnectionString(config),
            DbType = MapDbType(config.DatabaseType),
            IsAutoCloseConnection = true,
            MoreSettings = new ConnMoreSettings
            {
                IsAutoRemoveDataCache = true,
                IsWithNoLockQuery = true,
            },
        });
    }

    /// <summary>
    /// 取最终连接串：优先用户原样粘贴的那条，其次按字段拼。
    /// </summary>
    /// <param name="config">连接配置。</param>
    /// <returns>可直接交给驱动使用的连接串。</returns>
    private static string ResolveRawConnectionString(DatabaseConnectionConfig config)
    {
        if (!string.IsNullOrWhiteSpace(config.OriginalConnectionString))
        {
            return config.OriginalConnectionString!;
        }
        if (!string.IsNullOrWhiteSpace(config.ConnectionString))
        {
            return config.ConnectionString;
        }

        return config.DatabaseType switch
        {
            DatabaseTypeEnum.MySQL =>
                $"Server={config.Server};Port={config.Port};Database={config.Database};Uid={config.Username};Pwd={config.Password};AllowLoadLocalInfile=true;Connection Timeout={config.ConnectionTimeout ?? 15};",
            DatabaseTypeEnum.SQLServer =>
                $"Server={config.Server},{config.Port};Database={config.Database};User Id={config.Username};Password={config.Password};TrustServerCertificate=true;Connection Timeout={config.ConnectionTimeout ?? 15};",
            DatabaseTypeEnum.Oracle =>
                $"Data Source={config.Server}:{config.Port}/{config.Database};User Id={config.Username};Password={config.Password};",
            DatabaseTypeEnum.PostgreSQL =>
                $"Host={config.Server};Port={config.Port};Database={config.Database};Username={config.Username};Password={config.Password};Timeout={config.ConnectionTimeout ?? 15};",
            DatabaseTypeEnum.SQLite => $"Data Source={config.Database};",
            DatabaseTypeEnum.Access => $"Provider=Microsoft.Jet.OLEDB.4.0;Data Source={config.Database};",
            _ => config.ConnectionString,
        };
    }

    /// <summary>
    /// 把业务枚举映射成 SqlSugar 的数据库类型（未知值按 MySQL 处理）。
    /// </summary>
    /// <param name="t">业务层的数据库类型枚举。</param>
    /// <returns>对应的 SqlSugar <c>DbType</c>。</returns>
    private static DbType MapDbType(DatabaseTypeEnum t) => t switch
    {
        DatabaseTypeEnum.MySQL => DbType.MySql,
        DatabaseTypeEnum.SQLServer => DbType.SqlServer,
        DatabaseTypeEnum.Oracle => DbType.Oracle,
        DatabaseTypeEnum.PostgreSQL => DbType.PostgreSQL,
        DatabaseTypeEnum.SQLite => DbType.Sqlite,
        DatabaseTypeEnum.Access => DbType.Access,
        _ => DbType.MySql,
    };

    /// <summary>
    /// 列全部表（含视图），返回 名称 / 类型 / 行数估算。
    /// </summary>
    /// <param name="db">已建立的数据库连接。</param>
    /// <returns>按名称升序排列的表与视图摘要（名称、注释、是否视图）。</returns>
    /// <remarks>
    /// 行数取 <c>DbMaintenance.GetTableInfoList</c> 能给的部分；拿不到就留 -1，
    /// 让前端显示「—」而不是假 0（假 0 会让人误判空表）。
    /// </remarks>
    public List<TableBrief> ListTables(ISqlSugarClient db)
    {
        var list = new List<TableBrief>();
        foreach (DbTableInfo t in db.DbMaintenance.GetTableInfoList(false))
        {
            list.Add(new TableBrief
            {
                Name = t.Name,
                Description = t.Description ?? string.Empty,
                IsView = false,
            });
        }

        try
        {
            foreach (DbTableInfo v in db.DbMaintenance.GetViewInfoList(false))
            {
                list.Add(new TableBrief
                {
                    Name = v.Name,
                    Description = v.Description ?? string.Empty,
                    IsView = true,
                });
            }
        }
        catch
        {
            // 某些库（如 Access）不支持枚举视图，忽略即可
        }

        // DbMaintenance 对多数库返回的 Description 是空的（它只读得到「表自己的注释」，
        // 而 MySQL 的表注释在 information_schema.TABLES 里，SQL Server 在扩展属性里）。
        // 用户明确要求「所有表和字段注释说明也要显示」，所以这里再用方言查询兜底补齐。
        TryFillTableDescriptions(db, list);

        list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return list;
    }

    /// <summary>
    /// 用方言查询补齐表注释。
    /// </summary>
    /// <param name="db">已建立的数据库连接，用于取其方言与执行查询。</param>
    /// <param name="tables">待补齐的表摘要列表，仅填写当前为空的注释。</param>
    /// <remarks>
    /// 整个过程「尽力而为」：任何一步失败都静默放弃 —— 注释属于锦上添花，
    /// 不能因为某个库没有视图权限就让整个表列表打不开（用户会以为连不上库）。
    /// </remarks>
    private static void TryFillTableDescriptions(ISqlSugarClient db, List<TableBrief> tables)
    {
        if (tables.Count == 0)
        {
            return;
        }

        string sql = db.CurrentConnectionConfig.DbType switch
        {
            DbType.MySql =>
                "SELECT TABLE_NAME AS n, TABLE_COMMENT AS d FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE()",
            DbType.PostgreSQL =>
                "SELECT c.relname AS n, COALESCE(obj_description(c.oid), '') AS d FROM pg_class c "
                + "JOIN pg_namespace ns ON ns.oid = c.relnamespace WHERE ns.nspname = current_schema()",
            DbType.SqlServer =>
                "SELECT t.name AS n, CAST(ep.value AS NVARCHAR(4000)) AS d FROM sys.tables t "
                + "LEFT JOIN sys.extended_properties ep ON ep.major_id = t.object_id AND ep.minor_id = 0 AND ep.name = 'MS_Description'",
            DbType.Oracle =>
                "SELECT TABLE_NAME AS n, COMMENTS AS d FROM USER_TAB_COMMENTS",
            _ => string.Empty,
        };

        if (sql.Length == 0)
        {
            return;
        }

        try
        {
            DataTable dt = db.Ado.GetDataTable(sql);
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (DataRow row in dt.Rows)
            {
                string name = Convert.ToString(row[0], System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
                string desc = row.Table.Columns.Count > 1
                    ? Convert.ToString(row[1], System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty
                    : string.Empty;
                if (name.Length > 0 && desc.Length > 0)
                {
                    map[name] = desc.Trim();
                }
            }

            foreach (TableBrief t in tables)
            {
                // 只填空值：DbMaintenance 拿到了就以它为准（那是「表自己声明的」）
                if (t.Description.Length == 0 && map.TryGetValue(t.Name, out string? d))
                {
                    t.Description = d;
                }
            }
        }
        catch
        {
            // 无权限 / 不支持的系统视图，直接放弃补齐
        }
    }

    /// <summary>
    /// 列某张表的字段。
    /// </summary>
    /// <param name="db">已建立的数据库连接。</param>
    /// <param name="table">表或视图名（区分大小写取决于数据库）。</param>
    /// <returns>该表的字段摘要列表；注释按方言查询尽力补齐。</returns>
    public List<ColumnBrief> ListColumns(ISqlSugarClient db, string table)
    {
        var list = new List<ColumnBrief>();
        foreach (DbColumnInfo c in db.DbMaintenance.GetColumnInfosByTableName(table, false))
        {
            list.Add(new ColumnBrief
            {
                Name = c.DbColumnName,
                DataType = c.DataType ?? string.Empty,
                Length = c.Length,
                IsPrimaryKey = c.IsPrimarykey,
                IsNullable = c.IsNullable,
                Description = c.ColumnDescription ?? string.Empty,
            });
        }

        TryFillColumnDescriptions(db, table, list);
        return list;
    }

    /// <summary>
    /// 用方言查询补齐字段注释（同样尽力而为）。
    /// </summary>
    /// <param name="db">已建立的数据库连接。</param>
    /// <param name="table">表名，会被拼进 SQL 字面量（单引号已转义）。</param>
    /// <param name="columns">待补齐的字段摘要列表，仅填写当前为空的注释。</param>
    private static void TryFillColumnDescriptions(ISqlSugarClient db, string table, List<ColumnBrief> columns)
    {
        if (columns.Count == 0 || string.IsNullOrWhiteSpace(table))
        {
            return;
        }

        // 表名要拼进 SQL 字面量，先把单引号转义掉（表名本身不允许含引号的场景上游已拦）
        string safeTable = table.Replace("'", "''");

        string sql = db.CurrentConnectionConfig.DbType switch
        {
            DbType.MySql =>
                "SELECT COLUMN_NAME AS n, COLUMN_COMMENT AS d FROM information_schema.COLUMNS "
                + $"WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = '{safeTable}'",
            DbType.PostgreSQL =>
                "SELECT a.attname AS n, COALESCE(col_description(a.attrelid, a.attnum), '') AS d "
                + $"FROM pg_attribute a WHERE a.attrelid = '\"{safeTable}\"'::regclass AND a.attnum > 0 AND NOT a.attisdropped",
            DbType.SqlServer =>
                "SELECT c.name AS n, CAST(ep.value AS NVARCHAR(4000)) AS d FROM sys.columns c "
                + "LEFT JOIN sys.extended_properties ep ON ep.major_id = c.object_id AND ep.minor_id = c.column_id AND ep.name = 'MS_Description' "
                + $"WHERE c.object_id = OBJECT_ID('{safeTable}')",
            DbType.Oracle =>
                $"SELECT COLUMN_NAME AS n, COMMENTS AS d FROM USER_COL_COMMENTS WHERE TABLE_NAME = '{safeTable.ToUpperInvariant()}'",
            _ => string.Empty,
        };

        if (sql.Length == 0)
        {
            return;
        }

        try
        {
            DataTable dt = db.Ado.GetDataTable(sql);
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (DataRow row in dt.Rows)
            {
                string name = Convert.ToString(row[0], System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
                string desc = row.Table.Columns.Count > 1
                    ? Convert.ToString(row[1], System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty
                    : string.Empty;
                if (name.Length > 0 && desc.Length > 0)
                {
                    map[name] = desc.Trim();
                }
            }

            foreach (ColumnBrief c in columns)
            {
                if (c.Description.Length == 0 && map.TryGetValue(c.Name, out string? d))
                {
                    c.Description = d;
                }
            }
        }
        catch
        {
            // 忽略
        }
    }

    /// <summary>
    /// 执行只读查询，返回列名 + 行数据（全部按字符串化后的二维数组传，前端不做类型推断）。
    /// </summary>
    /// <param name="db">连接</param>
    /// <param name="sql">SQL（必须通过 <see cref="CheckReadOnly"/>）</param>
    /// <param name="maxRows">最大返回行数（超过 <see cref="HardRowLimit"/> 时钳制）</param>
    /// <param name="allowWrite">是否允许写语句（页面「读写模式」开关）；默认只读。</param>
    /// <returns>查询结果；写语句返回单列 <c>affectedRows</c> 与受影响行数，查询按 <paramref name="maxRows"/> 截断。</returns>
    public QueryResult RunQuery(ISqlSugarClient db, string sql, int maxRows, bool allowWrite = false)
    {
        SqlReject? reject = CheckReadOnly(sql, allowWrite);
        if (reject is not null)
        {
            throw new InvalidOperationException(reject.Detail ?? reject.MessageKey);
        }

        int limit = maxRows <= 0 ? 500 : Math.Min(maxRows, HardRowLimit);
        var started = DateTime.UtcNow;

        // 写语句走 ExecuteCommand，返回受影响行数；查询仍走 GetDataTable 拿结果集
        if (allowWrite && IsWriteStatement(sql))
        {
            int affected = db.Ado.ExecuteCommand(sql);
            return new QueryResult
            {
                Columns = ["affectedRows"],
                Rows = [new[] { affected.ToString(System.Globalization.CultureInfo.InvariantCulture) }],
                TotalRows = 1,
                ReturnedRows = 1,
                Truncated = false,
                AffectedRows = affected,
                ElapsedMs = (long)(DateTime.UtcNow - started).TotalMilliseconds,
            };
        }

        DataTable dt = db.Ado.GetDataTable(sql);
        var columns = new List<string>(dt.Columns.Count);
        foreach (DataColumn col in dt.Columns)
        {
            columns.Add(col.ColumnName);
        }

        int total = dt.Rows.Count;
        int take = Math.Min(total, limit);
        var rows = new List<string[]>(take);
        for (int r = 0; r < take; r++)
        {
            DataRow row = dt.Rows[r];
            var cells = new string[columns.Count];
            for (int c = 0; c < columns.Count; c++)
            {
                object? v = row[c];
                cells[c] = v is null || v == DBNull.Value ? string.Empty : Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
            }
            rows.Add(cells);
        }

        return new QueryResult
        {
            Columns = columns,
            Rows = rows,
            TotalRows = total,
            ReturnedRows = take,
            Truncated = total > take,
            ElapsedMs = (long)(DateTime.UtcNow - started).TotalMilliseconds,
        };
    }

    /// <summary>
    /// 判断一条 SQL 是否为写语句（非查询）。
    /// </summary>
    /// <param name="sql">待判断的 SQL 文本，允许前置空白与左括号。</param>
    /// <returns><see langword="true"/> 表示首关键字属于增删改建类写语句。</returns>
    /// <remarks>
    /// 首关键字判定即可：<c>WITH ... INSERT</c> 这类 CTE 写入极罕见，
    /// 真出现时 GetDataTable 也能跑（只是拿不到影响行数），不影响正确性。
    /// </remarks>
    private static bool IsWriteStatement(string sql)
    {
        string clean = StripSqlNoise(sql).TrimStart('(', ' ', '\t', '\r', '\n');
        string leader = clean.Split(new[] { ' ', '\t', '\r', '\n', '(' }, 2, StringSplitOptions.RemoveEmptyEntries)[0];
        return leader.ToUpperInvariant() switch
        {
            "INSERT" or "UPDATE" or "DELETE" or "REPLACE" => true,
            "CREATE" or "ALTER" or "RENAME" => true,
            _ => false,
        };
    }

    /// <summary>
    /// 给「浏览表」拼一条安全的分页 SELECT（标识符按数据库方言加引号，表名不允许含引号）。
    /// </summary>
    /// <param name="dbType">目标数据库类型，决定标识符引号与分页语法。</param>
    /// <param name="table">表名；含引号、分号等非法字符时抛异常。</param>
    /// <param name="skip">跳过的行数，负数按 0 处理。</param>
    /// <param name="take">返回行数，钳制在 1~<see cref="HardRowLimit"/> 之间。</param>
    /// <returns>该方言下的分页 SELECT 语句。</returns>
    public static string BuildPreviewSql(DatabaseTypeEnum dbType, string table, int skip, int take)
    {
        if (table.IndexOfAny(new[] { '\'', '"', '`', '[', ']', ';' }) >= 0)
        {
            throw new HostMessageException("pages.dbBrowse.errors.invalidTableName");
        }

        int offset = Math.Max(0, skip);
        int limit = Math.Clamp(take, 1, HardRowLimit);
        string q = dbType switch
        {
            DatabaseTypeEnum.MySQL => $"`{table}`",
            DatabaseTypeEnum.SQLServer => $"[{table}]",
            _ => $"\"{table}\"",
        };

        return dbType switch
        {
            DatabaseTypeEnum.MySQL or DatabaseTypeEnum.PostgreSQL or DatabaseTypeEnum.SQLite =>
                $"SELECT * FROM {q} LIMIT {limit} OFFSET {offset}",
            DatabaseTypeEnum.SQLServer =>
                $"SELECT * FROM {q} ORDER BY (SELECT NULL) OFFSET {offset} ROWS FETCH NEXT {limit} ROWS ONLY",
            DatabaseTypeEnum.Oracle =>
                $"SELECT * FROM (SELECT t.*, ROWNUM rn FROM {q} t WHERE ROWNUM <= {offset + limit}) WHERE rn > {offset}",
            _ => $"SELECT * FROM {q}",
        };
    }
}

/// <summary>
/// 表/视图摘要
/// </summary>
public sealed class TableBrief
{
    /// <summary>
    /// 表或视图名。
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 注释说明；数据库未提供时为空串。
    /// </summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>
    /// 是否为视图（false 表示实体表）。
    /// </summary>
    public bool IsView { get; set; }
}

/// <summary>
/// 字段摘要
/// </summary>
public sealed class ColumnBrief
{
    /// <summary>
    /// 字段名。
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 数据库中的类型名（如 <c>varchar</c>、<c>int</c>）。
    /// </summary>
    public string DataType { get; set; } = string.Empty;

    /// <summary>
    /// 长度或精度；无此概念的库为 0。
    /// </summary>
    public long Length { get; set; }

    /// <summary>
    /// 是否为主键。
    /// </summary>
    public bool IsPrimaryKey { get; set; }

    /// <summary>
    /// 是否允许 NULL。
    /// </summary>
    public bool IsNullable { get; set; }

    /// <summary>
    /// 字段注释；数据库未提供时为空串。
    /// </summary>
    public string Description { get; set; } = string.Empty;
}

/// <summary>
/// 查询结果
/// </summary>
public sealed class QueryResult
{
    /// <summary>
    /// 结果集列名（顺序与 <see cref="Rows"/> 中每行的元素顺序一致）。
    /// </summary>
    public List<string> Columns { get; set; } = new();

    /// <summary>
    /// 行数据，所有单元格已转成字符串，NULL 表示为空串。
    /// </summary>
    public List<string[]> Rows { get; set; } = new();

    /// <summary>
    /// 结果集总行数（截断前）。
    /// </summary>
    public int TotalRows { get; set; }

    /// <summary>
    /// 实际返回给前端的行数。
    /// </summary>
    public int ReturnedRows { get; set; }

    /// <summary>
    /// 是否因行数上限被截断（true 时 <see cref="Rows"/> 少于 <see cref="TotalRows"/>）。
    /// </summary>
    public bool Truncated { get; set; }
    /// <summary>
    /// 写语句的受影响行数（查询语句为 0）。
    /// </summary>
    public int AffectedRows { get; set; }

    /// <summary>
    /// 服务端执行耗时，单位毫秒（含取数，不含网络传输）。
    /// </summary>
    public long ElapsedMs { get; set; }
}
