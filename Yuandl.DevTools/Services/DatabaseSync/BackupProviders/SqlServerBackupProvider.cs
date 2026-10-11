using SqlSugar;
using System.IO;
using System.Text;
using Yuandl.Common.Helper;
using Yuandl.Entity.Enums.DatabaseSync;
using Yuandl.Entity.Models.DatabaseSync;

namespace Yuandl.DevTools.Services.DatabaseSync.BackupProviders;

/// <summary>
/// SQL Server 数据库备份还原提供者
/// 使用 sqlcmd.exe 执行 BACKUP DATABASE / RESTORE 命令
/// 注意：备份文件路径是数据库服务器端路径，服务账户需有写权限
/// </summary>
public class SqlServerBackupProvider : IDatabaseBackup
{
    #region 数据库类型映射

    /// <summary>
    /// 当前 Provider 的数据库类型- C# 类型映射字典
    /// </summary>
    private static readonly Dictionary<string, Func<string, Type>> s_dbTypeMap
        = new(StringComparer.OrdinalIgnoreCase)
        {
            ["bit"] = _ => typeof(bool),
            ["tinyint"] = _ => typeof(byte),
            ["smallint"] = _ => typeof(short),
            ["int"] = _ => typeof(int),
            ["bigint"] = _ => typeof(long),
            ["decimal"] = _ => typeof(decimal),
            ["numeric"] = _ => typeof(decimal),
            ["money"] = _ => typeof(decimal),
            ["smallmoney"] = _ => typeof(decimal),
            ["float"] = _ => typeof(double),
            ["real"] = _ => typeof(float),
            ["char"] = _ => typeof(string),
            ["varchar"] = _ => typeof(string),
            ["nchar"] = _ => typeof(string),
            ["nvarchar"] = _ => typeof(string),
            ["text"] = _ => typeof(string),
            ["ntext"] = _ => typeof(string),
            ["date"] = _ => typeof(DateTime),
            ["time"] = _ => typeof(TimeSpan),
            ["datetime"] = _ => typeof(DateTime),
            ["datetime2"] = _ => typeof(DateTime),
            ["smalldatetime"] = _ => typeof(DateTime),
            ["datetimeoffset"] = _ => typeof(DateTimeOffset),
            ["timestamp"] = _ => typeof(byte[]),
            ["rowversion"] = _ => typeof(byte[]),
            ["uniqueidentifier"] = _ => typeof(Guid),
            ["binary"] = _ => typeof(byte[]),
            ["varbinary"] = _ => typeof(byte[]),
            ["image"] = _ => typeof(byte[]),
            ["sql_variant"] = _ => typeof(object),
            ["xml"] = _ => typeof(string)
        };

    /// <summary>
    /// 静态构造：将映射字典注册到全局类型映射注册表
    /// </summary>
    static SqlServerBackupProvider()
    {
        DbTypeMapper.Register(DatabaseTypeEnum.SQLServer, s_dbTypeMap);
    }

    #endregion


    /// <summary>sqlcmd 工具常见安装路径（备份与还原共用）</summary>
    private static readonly string[] SqlServerToolPaths =
    {
        @"C:\Program Files\Microsoft SQL Server\150\Tools\Binn\sqlcmd.exe",
        @"C:\Program Files\Microsoft SQL Server\140\Tools\Binn\sqlcmd.exe",
        @"C:\Program Files\Microsoft SQL Server\130\Tools\Binn\sqlcmd.exe",
        @"C:\Program Files (x86)\Microsoft SQL Server\150\Tools\Binn\sqlcmd.exe",
        @"C:\Program Files (x86)\Microsoft SQL Server\140\Tools\Binn\sqlcmd.exe",
        @"C:\Program Files (x86)\Microsoft SQL Server\130\Tools\Binn\sqlcmd.exe"
    };

    /// <summary>sqlcmd 输出错误关键字（备份与还原共用）</summary>
    private static readonly string[] SqlServerErrorMarkers = { "Msg ", "错误", "Error:" };

    /// <summary>SQL Server 标准连接字符串键（不区分大小写）</summary>
    private static readonly HashSet<string> SqlServerStandardKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "server", "data source", "database", "initial catalog",
        "user id", "uid", "password", "pwd", "integrated security",
        "trusted_connection", "connection timeout", "connect timeout"
    };

    /// <summary>
    /// 日志记录器实例
    /// </summary>

    /// <summary>
    /// SqlSugar 客户端工厂委托（由外部注入，用于 TestConnection 和 SqlSugar 优先备份）
    /// </summary>
    private readonly Func<DatabaseConnectionConfig, ISqlSugarClient>? _createSqlSugarClient;

    /// <summary>
    /// 构造函数 - 注入日志记录器和 SqlSugarClient 工厂委托
    /// </summary>
    public SqlServerBackupProvider(Func<DatabaseConnectionConfig, ISqlSugarClient>? createSqlSugarClient = null)
    {
        _createSqlSugarClient = createSqlSugarClient;
    }

    /// <summary>
    /// 该提供者对应的数据库类型
    /// </summary>
    public DatabaseTypeEnum DatabaseType => DatabaseTypeEnum.SQLServer;

    /// <summary>
    /// 备份 SQL Server 数据库到指定目录
    /// 使用 sqlcmd -Q "BACKUP DATABASE ... TO DISK='路径'"
    /// </summary>
    public async Task<string> BackupAsync(DatabaseConnectionConfig database, string targetDirectory)
    {
        // 备份前通用准备：确保目录存在 + 预检写入权限 + 生成备份文件路径
        var backupFilePath = DatabaseBackupHelper.PrepareBackupFile(targetDirectory, DatabaseBackupHelper.GenerateBackupFileName(database));

        // 优先尝试 SqlSugar 内置备份方法（BACKUP DATABASE 由服务账户执行）
        if (DatabaseBackupHelper.TryBackupWithSqlSugar(database, backupFilePath, _createSqlSugarClient))
        {
            DbSyncLog.Info($"SQL Server 通过 SqlSugar 备份成功：{backupFilePath}");
            return backupFilePath;
        }

        // 查找 sqlcmd 工具路径
        var toolPath = DatabaseBackupHelper.GetToolPath("sqlcmd", SqlServerToolPaths);
        var toolDir = Path.GetDirectoryName(toolPath) ?? string.Empty;

        // 构造备份命令：BACKUP DATABASE TO DISK
        var command = $"sqlcmd -S {database.Server},{database.Port} -U {database.Username} -P {database.Password} -d {database.Database} -Q \"BACKUP DATABASE [{database.Database}] TO DISK='{backupFilePath}'\"";
        var result = await DatabaseBackupHelper.ExecuteCommandAsync(command, toolDir).ConfigureAwait(false);

        // 成功判断：无错误关键字
        if (DatabaseBackupHelper.ContainsErrorMarkers(result, SqlServerErrorMarkers))
        {
            throw new Exception($"SQL Server 备份失败：{result}");
        }
        return backupFilePath;
    }

    /// <summary>
    /// 从备份文件还原 SQL Server 数据库
    /// 使用 sqlcmd -i 执行备份文件中的 SQL 脚本
    /// </summary>
    public async Task RestoreAsync(DatabaseConnectionConfig database, string backupFilePath)
    {
        // 验证备份文件存在
        if (!File.Exists(backupFilePath))
            throw new FileNotFoundException($"找不到备份文件：{backupFilePath}");

        // 查找 sqlcmd 工具路径
        var toolPath = DatabaseBackupHelper.GetToolPath("sqlcmd", SqlServerToolPaths);
        var toolDir = Path.GetDirectoryName(toolPath) ?? string.Empty;

        // 构造还原命令：sqlcmd -i 执行备份 SQL 文件
        var command = $"sqlcmd -S {database.Server},{database.Port} -U {database.Username} -P {database.Password} -d \"{database.Database}\" -i \"{backupFilePath}\"";
        var result = await DatabaseBackupHelper.ExecuteCommandAsync(command, toolDir).ConfigureAwait(false);

        // 成功判断：无错误关键字
        if (DatabaseBackupHelper.ContainsErrorMarkers(result, SqlServerErrorMarkers))
        {
            throw new Exception($"SQL Server 还原失败：{result}");
        }
    }

    // 连接字符串解析方法（合并自 SqlServerConnectionStringParser）
    /// <summary>
    /// 解析 SQL Server 连接字符串为连接配置
    /// </summary>
    public DatabaseConnectionConfig Parse(string connectionString)
    {
        var dict = DatabaseBackupHelper.ParseKeyValuePairs(connectionString);

        var config = new DatabaseConnectionConfig
        {
            DatabaseType = DatabaseTypeEnum.SQLServer,
            OriginalConnectionString = connectionString,
            Server = DatabaseBackupHelper.GetValue(dict, "Server", "Data Source") ?? string.Empty,
            Database = DatabaseBackupHelper.GetValue(dict, "Database", "Initial Catalog") ?? string.Empty,
            Username = DatabaseBackupHelper.GetValue(dict, "User Id", "UID") ?? string.Empty,
            Password = DatabaseBackupHelper.GetValue(dict, "Password", "PWD") ?? string.Empty,
            IntegratedSecurity = DatabaseBackupHelper.GetBoolValue(dict, "Integrated Security", "Trusted_Connection"),
            ConnectionTimeout = DatabaseBackupHelper.GetIntValue(dict, "Connection Timeout", "Connect Timeout")
        };

        // 解析端口（SQL Server 通常在 Server 中以逗号分隔）
        if (!config.Server.IsNullOrEmpty() && config.Server.Contains(','))
        {
            var parts = config.Server.Split(',');
            config.Server = parts[0].Trim();
            if (parts.Length > 1 && int.TryParse(parts[1].Trim(), out var port))
                config.Port = port;
        }

        // 收集额外参数到 Options
        DatabaseBackupHelper.CollectExtraOptions(dict, config, SqlServerStandardKeys);
        return config;
    }

    /// <summary>
    /// 根据连接配置构建 SQL Server 连接字符串
    /// </summary>
    public string Build(DatabaseConnectionConfig config)
    {
        var parts = new List<string>();

        // 端口拼入 Server
        var server = config.Server;
        if (config.Port > 0)
            server = $"{server},{config.Port}";

        if (!server.IsNullOrEmpty())
            parts.Add($"Server={server}");

        if (!config.Database.IsNullOrEmpty())
            parts.Add($"Database={config.Database}");

        if (config.IntegratedSecurity != null)
        {
            parts.Add("Integrated Security=true");
        }
        else
        {
            if (!config.Username.IsNullOrEmpty())
                parts.Add($"User Id={config.Username}");
            if (!config.Password.IsNullOrEmpty())
                parts.Add($"Password={config.Password}");
        }

        if (config.ConnectionTimeout.HasValue)
            parts.Add($"Connection Timeout={config.ConnectionTimeout}");

        // 附加额外参数并拼接为连接字符串
        return DatabaseBackupHelper.BuildConnectionStringParts(parts, config);
    }

    /// <summary>
    /// 验证 SQL Server 连接字符串是否有效
    /// </summary>
    public bool Validate(string connectionString, out string? errorMessage)
    {
        var dict = DatabaseBackupHelper.TryParseKeyValuePairs(connectionString, out errorMessage);
        if (dict == null) return false;

        // 必须包含服务器
        if (!dict.Keys.Any(k => k.Equals("Server", StringComparison.OrdinalIgnoreCase) || k.Equals("Data Source", StringComparison.OrdinalIgnoreCase)))
        {
            errorMessage = "SQL Server连接字符串必须包含Server/Data Source";
            return false;
        }

        return true;
    }

    // 创建表 SQL 生成方法（合并自 SqlSugarCreateTableSqlExtractor）
    /// <summary>
    /// 生成 SQL Server 创建表 SQL 语句
    /// </summary>
    public string GetCreateTableSql(string tableName, List<DbColumnInfo> columns, bool isCreatePrimaryKey = true, string? tableDescription = null)
    {
        string sql = GetSqlServerCreateTableSqlInternal(tableName, columns);
        string? primaryKeyInfo = DatabaseBackupHelper.GeneratePrimaryKeyInfo(columns, isCreatePrimaryKey);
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
    /// 生成 SQL Server 创建表 SQL 语句（内部方法）
    /// </summary>
    private static string GetSqlServerCreateTableSqlInternal(string tableName, List<DbColumnInfo> columns)
    {
        var columnDefinitions = new List<string>(columns.Count);
        foreach (var item in columns)
        {
            var definition = $"\t[{item.DbColumnName}] {item.DataType}{DatabaseBackupHelper.GetColumnSize(item)} {(item.IsNullable ? "NULL" : "NOT NULL")}";
            if (item.IsIdentity)
                definition += " IDENTITY(1,1)";
            if (!string.IsNullOrEmpty(item.ColumnDescription))
                definition += $" -- {item.ColumnDescription}";
            columnDefinitions.Add(definition);
        }

        return $"CREATE TABLE [{tableName}](\r\n{string.Join(",\r\n", columnDefinitions)} $PrimaryKey\r\n)";
    }

    /// <summary>
    /// 添加表描述到 SQL 构建器（SQL Server 语法：sp_addextendedproperty）
    /// </summary>
    private static void AddTableDescription(StringBuilder result, string tableName, string? tableDescription)
    {
        if (string.IsNullOrEmpty(tableDescription))
            return;
        result.AppendLine($"EXEC sp_addextendedproperty 'MS_Description', N'{tableDescription}', 'SCHEMA', N'dbo', 'TABLE', N'{tableName}';");
    }

    /// <summary>
    /// 添加字段描述到 SQL 构建器（SQL Server 语法：sp_addextendedproperty）
    /// </summary>
    private static void AddColumnDescriptions(StringBuilder result, string tableName, List<DbColumnInfo> columns)
    {
        var columnsWithDescription = columns.Where(c => !string.IsNullOrEmpty(c.ColumnDescription)).ToList();
        if (!columnsWithDescription.Any())
            return;

        foreach (var column in columnsWithDescription)
        {
            result.AppendLine($"EXEC sp_addextendedproperty 'MS_Description', N'{column.ColumnDescription}', 'SCHEMA', N'dbo', 'TABLE', N'{tableName}', 'COLUMN', N'{column.DbColumnName}';");
        }
    }
}
