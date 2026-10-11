using SqlSugar;
using System.IO;
using System.Text;
using Yuandl.Common.Helper;
using Yuandl.Entity.Enums.DatabaseSync;
using Yuandl.Entity.Models.DatabaseSync;

namespace Yuandl.DevTools.Services.DatabaseSync.BackupProviders;

/// <summary>
/// PostgreSQL 数据库备份还原提供者
/// 使用 pg_dump/psql.exe + PGPASSWORD 环境变量方式避免明文密码
/// </summary>
public class PostgreSqlBackupProvider : IDatabaseBackup
{
    #region 数据库类型映射

    /// <summary>
    /// 当前 Provider 的数据库类型- C# 类型映射字典
    /// </summary>
    private static readonly Dictionary<string, Func<string, Type>> s_dbTypeMap
        = new(StringComparer.OrdinalIgnoreCase)
        {
            ["boolean"] = _ => typeof(bool),
            ["bool"] = _ => typeof(bool),
            ["smallint"] = _ => typeof(short),
            ["int2"] = _ => typeof(short),
            ["integer"] = _ => typeof(int),
            ["int4"] = _ => typeof(int),
            ["bigint"] = _ => typeof(long),
            ["int8"] = _ => typeof(long),
            ["real"] = _ => typeof(float),
            ["float4"] = _ => typeof(float),
            ["double precision"] = _ => typeof(double),
            ["float8"] = _ => typeof(double),
            ["numeric"] = _ => typeof(decimal),
            ["decimal"] = _ => typeof(decimal),
            ["money"] = _ => typeof(decimal),
            ["char"] = _ => typeof(string),
            ["varchar"] = _ => typeof(string),
            ["text"] = _ => typeof(string),
            ["bytea"] = _ => typeof(byte[]),
            ["date"] = _ => typeof(DateOnly),
            ["time"] = _ => typeof(TimeSpan),
            ["timetz"] = _ => typeof(DateTimeOffset),
            ["timestamp"] = _ => typeof(DateTime),
            ["timestamptz"] = _ => typeof(DateTimeOffset),
            ["interval"] = _ => typeof(TimeSpan),
            ["uuid"] = _ => typeof(Guid),
            ["json"] = _ => typeof(string),
            ["jsonb"] = _ => typeof(string),
            ["xml"] = _ => typeof(string)
        };

    /// <summary>
    /// 静态构造：将映射字典注册到全局类型映射注册表
    /// </summary>
    static PostgreSqlBackupProvider()
    {
        DbTypeMapper.Register(DatabaseTypeEnum.PostgreSQL, s_dbTypeMap);
    }

    #endregion


    /// <summary>pg_dump 工具常见安装路径（备份与还原共用）</summary>
    private static readonly string[] PostgreSqlToolPaths =
    {
        @"C:\Program Files\PostgreSQL\16\bin\pg_dump.exe",
        @"C:\Program Files\PostgreSQL\15\bin\pg_dump.exe",
        @"C:\Program Files\PostgreSQL\14\bin\pg_dump.exe",
        @"C:\Program Files\PostgreSQL\13\bin\pg_dump.exe"
    };

    /// <summary>pg_dump 备份输出错误关键字</summary>
    private static readonly string[] PgDumpErrorMarkers = { "pg_dump: error:", "错误" };

    /// <summary>psql 还原输出错误关键字</summary>
    private static readonly string[] PsqlErrorMarkers = { "ERROR:", "psql: error:", "错误" };

    /// <summary>PostgreSQL 中无需显式长度的数据类型集合（不区分大小写）</summary>
    private static readonly HashSet<string> NoLengthDataTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "uuid", "int4", "text", "int2", "int8", "date", "bit", "timestamp"
    };

    /// <summary>PostgreSQL 标准连接字符串键（不区分大小写）</summary>
    private static readonly HashSet<string> PostgreSqlStandardKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "host", "server", "port", "database", "db", "username",
        "user id", "uid", "password", "pwd", "timeout",
        "connection timeout", "ssl mode", "sslmode"
    };

    /// <summary>
    /// 日志记录器实例
    /// </summary>

    /// <summary>
    /// SqlSugar 客户端工厂委托（由外部注入，用于 TestConnection）
    /// </summary>
    private readonly Func<DatabaseConnectionConfig, ISqlSugarClient>? _createSqlSugarClient;

    /// <summary>
    /// 构造函数 - 注入日志记录器和 SqlSugarClient 工厂委托
    /// </summary>
    public PostgreSqlBackupProvider(Func<DatabaseConnectionConfig, ISqlSugarClient>? createSqlSugarClient = null)
    {
        _createSqlSugarClient = createSqlSugarClient;
    }

    /// <summary>
    /// 该提供者对应的数据库类型
    /// </summary>
    public DatabaseTypeEnum DatabaseType => DatabaseTypeEnum.PostgreSQL;

    /// <summary>
    /// 备份 PostgreSQL 数据库到指定目录
    /// 使用 pg_dump + PGPASSWORD 环境变量，重定向输出到备份文件
    /// </summary>
    public async Task<string> BackupAsync(DatabaseConnectionConfig database, string targetDirectory)
    {
        // 备份前通用准备：确保目录存在 + 预检写入权限 + 生成备份文件路径
        var backupFilePath = DatabaseBackupHelper.PrepareBackupFile(targetDirectory, DatabaseBackupHelper.GenerateBackupFileName(database));

        // 查找 pg_dump 工具路径
        var toolPath = DatabaseBackupHelper.GetToolPath("pg_dump", PostgreSqlToolPaths);
        var toolDir = Path.GetDirectoryName(toolPath) ?? string.Empty;

        // 构造备份命令：SET PGPASSWORD 后执行 pg_dump，重定向到备份文件
        var command = @$"cd /d ""{toolDir}"" && SET PGPASSWORD={database.Password}&& pg_dump -h {database.Server} -p {database.Port} -U {database.Username} ""{database.Database}"" > ""{backupFilePath}""";
        var result = await DatabaseBackupHelper.ExecuteCommandAsync(command, toolDir).ConfigureAwait(false);

        // 成功判断：无 pg_dump: error 关键字且备份文件存在
        if (DatabaseBackupHelper.ContainsErrorMarkers(result, PgDumpErrorMarkers) || !DatabaseBackupHelper.BackupFileExists(backupFilePath, toolDir))
        {
            throw new Exception($"PostgreSQL 备份失败：{result}");
        }
        return backupFilePath;
    }

    /// <summary>
    /// 从备份文件还原 PostgreSQL 数据库
    /// 使用 psql + PGPASSWORD 环境变量，-f 参数执行备份 SQL 文件
    /// </summary>
    public async Task RestoreAsync(DatabaseConnectionConfig database, string backupFilePath)
    {
        // 验证备份文件存在
        if (!File.Exists(backupFilePath))
            throw new FileNotFoundException($"找不到备份文件：{backupFilePath}");

        // 查找 pg_dump 工具路径（psql 同目录）
        var toolPath = DatabaseBackupHelper.GetToolPath("pg_dump", PostgreSqlToolPaths);
        var toolDir = Path.GetDirectoryName(toolPath) ?? string.Empty;

        // 构造还原命令：SET PGPASSWORD 后执行 psql -f 读取备份文件
        var command = @$"cd /d ""{toolDir}"" && SET PGPASSWORD={database.Password}&& psql -h {database.Server} -p {database.Port} -U {database.Username} -d ""{database.Database}"" -f ""{backupFilePath}""";
        var result = await DatabaseBackupHelper.ExecuteCommandAsync(command, toolDir).ConfigureAwait(false);

        // 成功判断：无错误关键字
        if (DatabaseBackupHelper.ContainsErrorMarkers(result, PsqlErrorMarkers))
        {
            throw new Exception($"PostgreSQL 还原失败：{result}");
        }
    }

    // 连接字符串解析方法（合并自 PostgreSQLConnectionStringParser）
    /// <summary>
    /// 解析 PostgreSQL 连接字符串为连接配置
    /// 自动识别键值对格式或 URL 格式
    /// </summary>
    public DatabaseConnectionConfig Parse(string connectionString)
    {
        // PostgreSQL 支持两种格式：键值对和 URL
        if (connectionString.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase) ||
            connectionString.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase))
        {
            return ParseUrlFormatConfig(connectionString);
        }
        return ParseKeyValueFormat(connectionString);
    }

    /// <summary>
    /// 根据连接配置构建 PostgreSQL 连接字符串
    /// </summary>
    public string Build(DatabaseConnectionConfig config)
    {
        var parts = new List<string>();

        if (!config.Server.IsNullOrEmpty())
            parts.Add($"Host={config.Server}");

        if (config.Port > 0)
            parts.Add($"Port={config.Port}");

        if (!config.Database.IsNullOrEmpty())
            parts.Add($"Database={config.Database}");

        if (!config.Username.IsNullOrEmpty())
            parts.Add($"Username={config.Username}");

        if (!config.Password.IsNullOrEmpty())
            parts.Add($"Password={config.Password}");

        if (config.ConnectionTimeout.HasValue)
            parts.Add($"Timeout={config.ConnectionTimeout}");

        if (config.UseSSL.HasValue)
            parts.Add($"SSL Mode={(config.UseSSL.Value ? "Require" : "Disable")}");

        // 附加额外参数并拼接为连接字符串
        return DatabaseBackupHelper.BuildConnectionStringParts(parts, config);
    }

    /// <summary>
    /// 验证 PostgreSQL 连接字符串是否有效
    /// </summary>
    public bool Validate(string connectionString, out string? errorMessage)
    {
        errorMessage = null;

        // URL 格式：校验主机名
        if (connectionString.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase) ||
            connectionString.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var uri = new Uri(connectionString);
                if (uri.Host.IsNullOrEmpty())
                {
                    errorMessage = "PostgreSQL URL格式必须包含主机名";
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = $"解析失败: {ex.Message}";
                return false;
            }
        }

        // 键值对格式：校验 Host/Server
        var dict = DatabaseBackupHelper.TryParseKeyValuePairs(connectionString, out errorMessage);
        if (dict == null) return false;

        if (!dict.Keys.Any(k => k.Equals("Host", StringComparison.OrdinalIgnoreCase) ||
                                k.Equals("Server", StringComparison.OrdinalIgnoreCase)))
        {
            errorMessage = "PostgreSQL连接字符串必须包含Host/Server";
            return false;
        }

        return true;
    }

    // 创建表 SQL 生成方法（合并自 SqlSugarCreateTableSqlExtractor）
    /// <summary>
    /// 生成 PostgreSQL 创建表 SQL 语句
    /// </summary>
    public string GetCreateTableSql(string tableName, List<DbColumnInfo> columns, bool isCreatePrimaryKey = true, string? tableDescription = null)
    {
        // 预处理字段信息（uuid/int/date 等类型无需长度，GUID 特殊处理）
        if (columns is { Count: > 0 })
        {
            foreach (var item in columns)
            {
                ConvertPostgreSqlColumnInfo(item);
                if (item.DbColumnName.Equals("GUID", StringComparison.CurrentCultureIgnoreCase) && item.Length == 0)
                {
                    if (item.DataType?.ToLower() != "uuid")
                    {
                        item.Length = 10;
                    }
                }
            }
        }

        string sql = GetPostgreSqlCreateTableSqlInternal(tableName, columns);
        string? primaryKeyInfo = GeneratePostgreSqlPrimaryKeyInfo(columns, isCreatePrimaryKey);
        sql = sql.Replace("$PrimaryKey", primaryKeyInfo ?? "");

        // 添加表描述和字段描述
        var result = new StringBuilder();
        result.AppendLine(sql);
        result.AppendLine();
        AddTableDescription(result, tableName, tableDescription);
        if (!string.IsNullOrEmpty(tableDescription))
        {
            result.AppendLine();
        }
        AddColumnDescriptions(result, tableName, columns);
        return result.ToString();
    }

    /// <summary>
    /// 生成 PostgreSQL 创建表 SQL 语句（内部方法）
    /// </summary>
    private static string GetPostgreSqlCreateTableSqlInternal(string tableName, List<DbColumnInfo> columns)
    {
        List<string> columnArray = new List<string>();
        foreach (var item in columns)
        {
            string columnName = item.DbColumnName;
            string dataType = item.DataType;
            if (dataType == "varchar" && item.Length == 0)
            {
                item.Length = 1;
            }

            string? dataSize = item.Length > 0 ? string.Format("({0})", item.Length) : null;
            if (item.DecimalDigits > 0 && item.Length > 0 && dataType == "numeric")
            {
                dataSize = $"({item.Length},{item.DecimalDigits})";
            }
            string nullType = item.IsNullable ? "DEFAULT NULL" : "NOT NULL";
            string? primaryKey = null;
            string addItem = string.Format("\t{0} {1}{2} {3} {4} {5}", $"[{columnName.ToLower()}]", dataType, dataSize, nullType, primaryKey, "");

            if (item.IsIdentity)
            {
                if (dataType?.ToLower() == "int")
                {
                    dataSize = "int4";
                }
                else if (dataType?.ToLower() == "long")
                {
                    dataSize = "int8";
                }
                string length = dataType!.Substring(dataType.Length - 1);
                string identityDataType = "serial" + length;
                addItem = addItem.Replace(dataType, identityDataType);
            }

            if (!string.IsNullOrEmpty(item.ColumnDescription))
            {
                addItem += " -- " + item.ColumnDescription;
            }

            columnArray.Add(addItem);
        }
        string tableString = string.Format("CREATE TABLE {0}(\r\n{1} $PrimaryKey\r\n)", $"[{tableName.ToLower()}]", string.Join(",\r\n", columnArray));
        return tableString;
    }

    /// <summary>
    /// 解析键值对格式连接字符串
    /// </summary>
    private DatabaseConnectionConfig ParseKeyValueFormat(string connectionString)
    {
        var dict = DatabaseBackupHelper.ParseKeyValuePairs(connectionString);

        var config = new DatabaseConnectionConfig
        {
            DatabaseType = DatabaseTypeEnum.PostgreSQL,
            OriginalConnectionString = connectionString,
            Server = DatabaseBackupHelper.GetValue(dict, "Host", "Server") ?? string.Empty,
            Port = DatabaseBackupHelper.GetIntValue(dict, "Port") ?? 5432,
            Database = DatabaseBackupHelper.GetValue(dict, "Database", "DB") ?? string.Empty,
            Username = DatabaseBackupHelper.GetValue(dict, "Username", "User Id", "UID") ?? string.Empty,
            Password = DatabaseBackupHelper.GetValue(dict, "Password", "PWD") ?? string.Empty,
            ConnectionTimeout = DatabaseBackupHelper.GetIntValue(dict, "Timeout", "Connection Timeout"),
            UseSSL = DatabaseBackupHelper.GetBoolValue(dict, "SSL Mode", "SslMode")
        };

        // 收集额外参数到 Options
        DatabaseBackupHelper.CollectExtraOptions(dict, config, PostgreSqlStandardKeys);
        return config;
    }

    /// <summary>
    /// 解析 URL 格式连接字符串
    /// </summary>
    private DatabaseConnectionConfig ParseUrlFormatConfig(string connectionString)
    {
        var (server, port, database, username, password) = ParseUrlFormat(connectionString);

        return new DatabaseConnectionConfig
        {
            DatabaseType = DatabaseTypeEnum.PostgreSQL,
            OriginalConnectionString = connectionString,
            Server = server,
            Port = port ?? 5432,
            Database = database,
            Username = username,
            Password = password
        };
    }

    /// <summary>
    /// 转换 PostgreSQL 字段信息（无需长度的类型归零 Length/DecimalDigits）
    /// </summary>
    private static void ConvertPostgreSqlColumnInfo(DbColumnInfo x)
    {
        if (x.DataType != null && NoLengthDataTypes.Contains(x.DataType))
        {
            x.Length = 0;
            x.DecimalDigits = 0;
        }
    }

    /// <summary>
    /// 解析 URL 格式的连接字符串（如 postgresql://user:pass@host:port/db）
    /// </summary>
    private static (string Server, int? Port, string Database, string Username, string Password) ParseUrlFormat(string connectionString)
    {
        try
        {
            var uri = new Uri(connectionString);
            var userInfo = uri.UserInfo.Split(':');

            return (
                Server: uri.Host,
                Port: uri.Port > 0 ? uri.Port : null,
                Database: uri.AbsolutePath.TrimStart('/'),
                Username: userInfo.Length > 0 ? userInfo[0] : string.Empty,
                Password: userInfo.Length > 1 ? userInfo[1] : string.Empty
            );
        }
        catch
        {
            throw new FormatException($"无效的URL格式连接字符串: {connectionString}");
        }
    }

    /// <summary>
    /// 生成 PostgreSQL 主键信息 SQL 片段（字段名统一小写）
    /// </summary>
    private static string? GeneratePostgreSqlPrimaryKeyInfo(List<DbColumnInfo> columns, bool isCreatePrimaryKey)
    {
        if (columns.Any(it => it.IsPrimarykey) && isCreatePrimaryKey)
        {
            var primaryKeyColumns = columns.Where(it => it.IsPrimarykey).Select(it => $"[{it.DbColumnName.ToLower()}]");
            return string.Format(", Primary key({0})", string.Join(",", primaryKeyColumns));
        }
        return null;
    }

    /// <summary>
    /// 添加表描述到 SQL 构建器（PostgreSQL 语法：COMMENT ON TABLE）
    /// </summary>
    private static void AddTableDescription(StringBuilder result, string tableName, string? tableDescription)
    {
        if (string.IsNullOrEmpty(tableDescription))
            return;
        result.AppendLine($"COMMENT ON TABLE {tableName.ToLower()} IS '{tableDescription}';");
    }

    /// <summary>
    /// 添加字段描述到 SQL 构建器（PostgreSQL 语法：COMMENT ON COLUMN）
    /// </summary>
    private static void AddColumnDescriptions(StringBuilder result, string tableName, List<DbColumnInfo> columns)
    {
        var columnsWithDescription = columns.Where(c => !string.IsNullOrEmpty(c.ColumnDescription)).ToList();
        if (!columnsWithDescription.Any())
            return;

        foreach (var column in columnsWithDescription)
        {
            result.AppendLine($"COMMENT ON COLUMN {tableName.ToLower()}.{column.DbColumnName.ToLower()} IS '{column.ColumnDescription}';");
        }
    }
}
