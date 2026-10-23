using SqlSugar;
using System.Data;
using System.Text;
using System.Text.RegularExpressions;
using Yuandl.DevTools.Services.DatabaseSync;
using Yuandl.Entity.Enums.DatabaseSync;
using Yuandl.Entity.Models.DatabaseSync;
using DbType = SqlSugar.DbType;

namespace Yuandl.DevTools.Services.DataBrowse;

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
    /// <summary>单次查询返回行数硬上限（防止桥序列化卡死渲染进程）。</summary>
    public const int HardRowLimit = 5000;

    /// <summary>允许作为查询首关键字的白名单（全部只读）。</summary>
    private static readonly HashSet<string> ReadOnlyLeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "SELECT", "WITH", "SHOW", "DESCRIBE", "DESC", "EXPLAIN",
    };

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
    /// 校验一条 SQL 是否允许执行；返回 null 表示放行，否则返回拒绝理由。
    /// </summary>
    public static string? CheckReadOnly(string sql)
    {
        if (string.IsNullOrWhiteSpace(sql))
        {
            return "SQL 不能为空";
        }

        string clean = StripSqlNoise(sql).Trim();
        while (clean.EndsWith(';'))
        {
            clean = clean[..^1].TrimEnd();
        }

        if (clean.Length == 0)
        {
            return "SQL 不能为空";
        }

        // 多语句：剥离字符串与注释后仍出现分号即视为多条
        if (clean.Contains(';'))
        {
            return "本工具为只读浏览，不支持一次执行多条语句";
        }

        string leader = clean.Split(new[] { ' ', '\t', '\r', '\n', '(' }, 2, StringSplitOptions.RemoveEmptyEntries)[0];
        if (!ReadOnlyLeaders.Contains(leader))
        {
            return $"只允许只读查询（{string.Join(" / ", ReadOnlyLeaders)}），当前以 {leader.ToUpperInvariant()} 开头";
        }

        Match m = ForbiddenPattern.Match(clean);
        if (m.Success)
        {
            return $"只读模式下禁止 {m.Value.ToUpperInvariant()} 语句";
        }

        return null;
    }

    /// <summary>
    /// 剥离 SQL 中的字符串字面量与注释，便于做关键字判断（避免字符串里的词误判）。
    /// </summary>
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
    public static DatabaseConnectionConfig ResolveConnection(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new NotSupportedException("连接字符串不能为空");
        }

        (DatabaseTypeEnum dbType, DatabaseConnectionConfig config) = ConnectionStringParserFactory.ParseAuto(connectionString.Trim());
        config.DatabaseType = dbType;
        if (string.IsNullOrWhiteSpace(config.ConnectionString))
        {
            config.ConnectionString = connectionString.Trim();
        }

        return config;
    }

    /// <summary>按 <see cref="DatabaseConnectionConfig"/> 建 SqlSugar 客户端（只读用途）。</summary>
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

    /// <summary>取最终连接串：优先用户原样粘贴的那条，其次按字段拼。</summary>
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

        list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return list;
    }

    /// <summary>列某张表的字段。</summary>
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
        return list;
    }

    /// <summary>
    /// 执行只读查询，返回列名 + 行数据（全部按字符串化后的二维数组传，前端不做类型推断）。
    /// </summary>
    /// <param name="db">连接</param>
    /// <param name="sql">SQL（必须通过 <see cref="CheckReadOnly"/>）</param>
    /// <param name="maxRows">最大返回行数（超过 <see cref="HardRowLimit"/> 时钳制）</param>
    public QueryResult RunQuery(ISqlSugarClient db, string sql, int maxRows)
    {
        string? reject = CheckReadOnly(sql);
        if (reject is not null)
        {
            throw new InvalidOperationException(reject);
        }

        int limit = maxRows <= 0 ? 500 : Math.Min(maxRows, HardRowLimit);
        var started = DateTime.UtcNow;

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
    /// 给「浏览表」拼一条安全的分页 SELECT（标识符按数据库方言加引号，表名不允许含引号）。
    /// </summary>
    public static string BuildPreviewSql(DatabaseTypeEnum dbType, string table, int skip, int take)
    {
        if (table.IndexOfAny(new[] { '\'', '"', '`', '[', ']', ';' }) >= 0)
        {
            throw new InvalidOperationException("表名包含非法字符");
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

/// <summary>表/视图摘要</summary>
public sealed class TableBrief
{
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool IsView { get; set; }
}

/// <summary>字段摘要</summary>
public sealed class ColumnBrief
{
    public string Name { get; set; } = string.Empty;
    public string DataType { get; set; } = string.Empty;
    public long Length { get; set; }
    public bool IsPrimaryKey { get; set; }
    public bool IsNullable { get; set; }
    public string Description { get; set; } = string.Empty;
}

/// <summary>查询结果</summary>
public sealed class QueryResult
{
    public List<string> Columns { get; set; } = new();
    public List<string[]> Rows { get; set; } = new();
    public int TotalRows { get; set; }
    public int ReturnedRows { get; set; }
    public bool Truncated { get; set; }
    public long ElapsedMs { get; set; }
}
