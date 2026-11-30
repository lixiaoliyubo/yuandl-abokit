// 【模块】src/Yuandl.Services/DatabaseSync/BackupProviders/MySqlBackupProvider.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using SqlSugar;
using System.IO;
using System.Text;
using Yuandl.Common.Helper;
using Yuandl.Entity.Enums.DatabaseSync;
using Yuandl.Entity.Models.DatabaseSync;

namespace Yuandl.Services.DatabaseSync.BackupProviders;

/// <summary>
/// MySQL 数据库备份还原提供者
/// 使用 mysqldump/mysql.exe + 临时 .cnf 凭据文件（--defaults-extra-file）方式
/// 避免命令行明文密码的 "[Warning] Using a password on the command line interface can be insecure" 警告
/// </summary>
public class MySqlBackupProvider : IDatabaseBackup
{
    #region 数据库类型映射

    /// <summary>
    /// 当前 Provider 的数据库类型- C# 类型映射字典
    /// </summary>
    private static readonly Dictionary<string, Func<string, Type>> s_dbTypeMap
        = new(StringComparer.OrdinalIgnoreCase)
        {
            ["tinyint"] = _ => typeof(sbyte),
            ["tinyint unsigned"] = _ => typeof(byte),
            ["smallint"] = _ => typeof(short),
            ["smallint unsigned"] = _ => typeof(ushort),
            ["mediumint"] = _ => typeof(int),
            ["int"] = _ => typeof(int),
            ["integer"] = _ => typeof(int),
            ["bigint"] = _ => typeof(long),
            ["float"] = _ => typeof(float),
            ["double"] = _ => typeof(double),
            ["decimal"] = _ => typeof(decimal),
            ["numeric"] = _ => typeof(decimal),
            ["bit"] = _ => typeof(bool),
            ["tinyint(1)"] = _ => typeof(bool),
            ["char"] = _ => typeof(string),
            ["varchar"] = _ => typeof(string),
            ["text"] = _ => typeof(string),
            ["mediumtext"] = _ => typeof(string),
            ["longtext"] = _ => typeof(string),
            ["date"] = _ => typeof(DateOnly),
            ["time"] = _ => typeof(TimeSpan),
            ["datetime"] = _ => typeof(DateTime),
            ["timestamp"] = _ => typeof(DateTime),
            ["year"] = _ => typeof(int),
            ["binary"] = _ => typeof(byte[]),
            ["varbinary"] = _ => typeof(byte[]),
            ["blob"] = _ => typeof(byte[]),
            ["json"] = _ => typeof(string)
        };

    /// <summary>
    /// 静态构造：将映射字典注册到全局类型映射注册表
    /// </summary>
    static MySqlBackupProvider()
    {
        DbTypeMapper.Register(DatabaseTypeEnum.MySQL, s_dbTypeMap);
    }

    #endregion


    /// <summary>
    /// mysqldump 错误关键字（Warning 不计入失败）
    /// </summary>
    private static readonly string[] MySqlErrorMarkers =
    {
        "Got error", "mysqldump: Error", "mysqldump: Couldn't", "mysqldump: unknown",
        "mysqldump: Got", "Access denied", "Unknown database", "Can't connect",
        "doesn't exist", "ERROR 10", "ERROR 1045", "ERROR 1049",
        "mysqldump: [ERROR]", ": error"
    };

    /// <summary>
    /// mysql 客户端（还原）错误关键字
    /// </summary>
    private static readonly string[] MySqlClientErrorMarkers =
    {
        "mysql: Error", "mysql: Couldn't", "mysql: unknown", "mysql: [ERROR]",
        "Access denied", "Unknown database", "Can't connect", "doesn't exist",
        "ERROR 10", "ERROR 1045", "ERROR 1049", "ERROR 1146", "ERROR 1064",
        "You have an error in your SQL syntax"
    };

    /// <summary>
    /// mysqldump 工具常见安装路径（备份与还原共用）
    /// </summary>
    private static readonly string[] MySqlToolPaths =
    {
        @"C:\Program Files\MySQL\MySQL Server 8.0\bin\mysqldump.exe",
        @"C:\Program Files\MySQL\MySQL Server 5.7\bin\mysqldump.exe",
        @"C:\Program Files (x86)\MySQL\MySQL Server 8.0\bin\mysqldump.exe",
        @"C:\xampp\mysql\bin\mysqldump.exe"
    };

    /// <summary>
    /// MySQL 标准连接字符串键（不区分大小写）
    /// </summary>
    private static readonly HashSet<string> MySqlStandardKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "server", "host", "port", "database", "uid", "user id",
        "pwd", "password", "integrated security", "ssl mode",
        "connection timeout", "charset", "data source"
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
    /// <param name="createSqlSugarClient">SqlSugar 客户端工厂；为 <c>null</c> 时跳过 SqlSugar 备份路径，只用命令行工具。</param>
    public MySqlBackupProvider(Func<DatabaseConnectionConfig, ISqlSugarClient>? createSqlSugarClient = null)
    {
        _createSqlSugarClient = createSqlSugarClient;
    }

    /// <summary>
    /// 该提供者对应的数据库类型
    /// </summary>
    public DatabaseTypeEnum DatabaseType => DatabaseTypeEnum.MySQL;

    /// <summary>
    /// 备份 MySQL 数据库到指定目录
    /// 使用 mysqldump + --defaults-extra-file 临时凭据文件，避免明文密码警告
    /// </summary>
    /// <param name="database">源库连接配置（含库名与凭据）。</param>
    /// <param name="targetDirectory">备份文件输出目录，调用前会被创建并检查写权限。</param>
    /// <returns>生成的备份文件绝对路径。</returns>
    public async Task<string> BackupAsync(DatabaseConnectionConfig database, string targetDirectory)
    {
        // 备份前通用准备：确保目录存在 + 预检写入权限 + 生成备份文件路径
        var backupFilePath = DatabaseBackupHelper.PrepareBackupFile(targetDirectory, DatabaseBackupHelper.GenerateBackupFileName(database));

        // 优先尝试 SqlSugar 内置备份方法（依赖 MySqlBackup.NET.MySqlConnector 包，未安装会抛异常回落命令行）
        if (DatabaseBackupHelper.TryBackupWithSqlSugar(database, backupFilePath, _createSqlSugarClient))
        {
            DbSyncLog.Info($"MySQL 通过 SqlSugar 备份成功：{backupFilePath}");
            return backupFilePath;
        }

        // 查找 mysqldump 工具路径
        var toolPath = DatabaseBackupHelper.GetToolPath("mysqldump", MySqlToolPaths);
        var toolDir = Path.GetDirectoryName(toolPath) ?? string.Empty;

        // 生成临时 .cnf 凭据文件
        var tempCnf = CreateMySqlTempConfig(database, "backup");
        try
        {
            // 构造备份命令：cd 到工具目录后执行 mysqldump，重定向到备份文件
            var command = @$"cd /d ""{toolDir}"" && mysqldump --defaults-extra-file=""{tempCnf}"" ""{database.Database}"" > ""{backupFilePath}""";
            var result = await DatabaseBackupHelper.ExecuteCommandAsync(command, toolDir).ConfigureAwait(false);

            // 成功判断：无错误关键字且备份文件存在
            if (DatabaseBackupHelper.ContainsErrorMarkers(result, MySqlErrorMarkers) || !DatabaseBackupHelper.BackupFileExists(backupFilePath, toolDir))
            {
                throw new DbSyncException(
                    "pages.databaseSync.errors.backupToolFailed",
                    new Dictionary<string, string> { ["detail"] = result },
                    result);
            }
            return backupFilePath;
        }
        finally
        {
            // 清理临时凭据文件，防止密码留存
            SafeDeleteFile(tempCnf);
        }
    }

    /// <summary>
    /// 从备份文件还原 MySQL 数据库
    /// 使用 mysql.exe + --defaults-extra-file 临时凭据文件
    /// </summary>
    /// <param name="database">目标库连接配置（库需已存在）。</param>
    /// <param name="backupFilePath">要导入的 .sql 备份文件绝对路径。</param>
    public async Task RestoreAsync(DatabaseConnectionConfig database, string backupFilePath)
    {
        // 验证备份文件存在
        if (!File.Exists(backupFilePath))
            throw new DbSyncException(
                "pages.databaseSync.errors.backupFileNotFound",
                new Dictionary<string, string> { ["path"] = backupFilePath },
                $"Backup file not found: {backupFilePath}");

        // 查找 mysql 工具路径（与 mysqldump 同目录）
        var toolPath = DatabaseBackupHelper.GetToolPath("mysqldump", MySqlToolPaths);
        var toolDir = Path.GetDirectoryName(toolPath) ?? string.Empty;

        // 生成临时 .cnf 凭据文件
        var tempCnf = CreateMySqlTempConfig(database, "restore");
        try
        {
            // 构造还原命令：mysql 从备份文件读取 SQL 执行
            var command = @$"cd /d ""{toolDir}"" && mysql --defaults-extra-file=""{tempCnf}"" ""{database.Database}"" < ""{backupFilePath}""";
            var result = await DatabaseBackupHelper.ExecuteCommandAsync(command, toolDir).ConfigureAwait(false);

            // 成功判断：无错误关键字（Warning 不计入失败）
            if (DatabaseBackupHelper.ContainsErrorMarkers(result, MySqlErrorMarkers) || DatabaseBackupHelper.ContainsErrorMarkers(result, MySqlClientErrorMarkers))
            {
                throw new DbSyncException(
                    "pages.databaseSync.errors.restoreToolFailed",
                    new Dictionary<string, string> { ["detail"] = result },
                    result);
            }
        }
        finally
        {
            // 清理临时凭据文件
            SafeDeleteFile(tempCnf);
        }
    }

    // 连接字符串解析方法（合并自 MySqlConnectionStringParser）
    /// <summary>
    /// 解析 MySQL 连接字符串为连接配置
    /// </summary>
    /// <param name="connectionString">MySQL 连接字符串（键名不区分大小写）。</param>
    /// <returns>解析后的配置；缺失项回落默认值（端口 3306），未识别键收进 <c>Options</c>。</returns>
    public DatabaseConnectionConfig Parse(string connectionString)
    {
        var dict = DatabaseBackupHelper.ParseKeyValuePairs(connectionString);

        var config = new DatabaseConnectionConfig
        {
            DatabaseType = DatabaseTypeEnum.MySQL,
            OriginalConnectionString = connectionString,
            Server = DatabaseBackupHelper.GetValue(dict, "Server", "Host", "Data Source") ?? string.Empty,
            Port = DatabaseBackupHelper.GetIntValue(dict, "Port") ?? 3306,
            Database = DatabaseBackupHelper.GetValue(dict, "Database", "Initial Catalog") ?? string.Empty,
            Username = DatabaseBackupHelper.GetValue(dict, "Uid", "User Id", "Username") ?? string.Empty,
            Password = DatabaseBackupHelper.GetValue(dict, "Pwd", "Password") ?? string.Empty,
            IntegratedSecurity = DatabaseBackupHelper.GetBoolValue(dict, "Integrated Security"),
            UseSSL = DatabaseBackupHelper.GetBoolValue(dict, "Ssl Mode", "SSL Mode"),
            ConnectionTimeout = DatabaseBackupHelper.GetIntValue(dict, "Connection Timeout", "Connect Timeout"),
            Charset = DatabaseBackupHelper.GetValue(dict, "Character Set", "Charset")
        };

        // 收集额外参数到 Options
        DatabaseBackupHelper.CollectExtraOptions(dict, config, MySqlStandardKeys);
        return config;
    }

    /// <summary>
    /// 根据连接配置构建 MySQL 连接字符串
    /// </summary>
    /// <param name="config">连接配置；空字段会被跳过，集成验证与账号密码二选一。</param>
    /// <returns>以分号连接的 MySQL 连接字符串，含 <c>Options</c> 中的额外参数。</returns>
    public string Build(DatabaseConnectionConfig config)
    {
        var parts = new List<string>();

        if (!config.Server.IsNullOrEmpty())
            parts.Add($"Server={config.Server}");

        if (config.Port > 0)
            parts.Add($"Port={config.Port}");

        if (!config.Database.IsNullOrEmpty())
            parts.Add($"Database={config.Database}");

        if (config.IntegratedSecurity != null)
        {
            parts.Add("Integrated Security=true");
        }
        else
        {
            if (!config.Username.IsNullOrEmpty())
                parts.Add($"Uid={config.Username}");
            if (!config.Password.IsNullOrEmpty())
                parts.Add($"Pwd={config.Password}");
        }

        if (config.UseSSL.HasValue)
            parts.Add($"Ssl Mode={(config.UseSSL.Value ? "Required" : "None")}");

        if (config.ConnectionTimeout.HasValue)
            parts.Add($"Connection Timeout={config.ConnectionTimeout}");

        if (!config.Charset.IsNullOrEmpty())
            parts.Add($"Charset={config.Charset}");

        // 附加额外参数并拼接为连接字符串
        return DatabaseBackupHelper.BuildConnectionStringParts(parts, config);
    }

    // 创建表 SQL 生成方法（合并自 SqlSugarCreateTableSqlExtractor）
    /// <summary>
    /// 生成 MySQL 创建表 SQL 语句
    /// </summary>
    /// <param name="tableName">表名。</param>
    /// <param name="columns">列定义集合；GUID 列长度为 0 时会被就地改为 10。</param>
    /// <param name="isCreatePrimaryKey">是否追加主键约束片段。</param>
    /// <param name="tableDescription">表注释；为空则不追加 <c>ALTER TABLE ... COMMENT</c>。</param>
    /// <returns>建表 SQL 文本（含可选的主键与表注释语句）。</returns>
    public string GetCreateTableSql(string tableName, List<DbColumnInfo> columns, bool isCreatePrimaryKey = true, string? tableDescription = null)
    {
        // 处理 GUID 字段长度为 0 时默认设为 10
        if (columns is { Count: > 0 })
        {
            foreach (var item in columns)
            {
                if (item.DbColumnName.Equals("GUID", StringComparison.CurrentCultureIgnoreCase) && item.Length == 0)
                {
                    item.Length = 10;
                }
            }
        }

        string sql = GetMySqlCreateTableSqlInternal(tableName, columns);
        string? primaryKeyInfo = DatabaseBackupHelper.GeneratePrimaryKeyInfo(columns, isCreatePrimaryKey);
        sql = sql.Replace("$PrimaryKey", primaryKeyInfo ?? "");

        // 添加表描述
        var result = new StringBuilder();
        result.AppendLine(sql);
        AddTableDescription(result, tableName, tableDescription);
        return result.ToString();
    }

    /// <summary>
    /// 生成 MySQL 创建表 SQL 语句（内部方法）
    /// </summary>
    /// <param name="tableName">表名。</param>
    /// <param name="columns">列定义集合。</param>
    /// <returns>仅含 <c>CREATE TABLE</c> 主体的 SQL，主键位置留 <c>$PrimaryKey</c> 占位符。</returns>
    private static string GetMySqlCreateTableSqlInternal(string tableName, List<DbColumnInfo> columns)
    {
        // 逐列构建字段定义片段，再以逗号 + 换行连接
        var columnDefinitions = new List<string>(columns.Count);
        foreach (var item in columns)
        {
            var definition = $"\t[{item.DbColumnName}] {item.DataType}{DatabaseBackupHelper.GetColumnSize(item)} {(item.IsNullable ? "DEFAULT NULL" : "NOT NULL")}";
            if (item.IsIdentity)
                definition += " AUTO_INCREMENT";
            if (!string.IsNullOrEmpty(item.ColumnDescription))
                definition += $" COMMENT '{item.ColumnDescription}'";
            columnDefinitions.Add(definition);
        }

        return $"CREATE TABLE [{tableName}](\r\n{string.Join(",\r\n", columnDefinitions)} $PrimaryKey\r\n)";
    }

    /// <summary>
    /// 添加表描述到 SQL 构建器（MySQL 语法：ALTER TABLE ... COMMENT）
    /// </summary>
    /// <param name="result">承接输出的 SQL 构建器。</param>
    /// <param name="tableName">表名。</param>
    /// <param name="tableDescription">表注释；为空时不做任何追加。</param>
    private static void AddTableDescription(StringBuilder result, string tableName, string? tableDescription)
    {
        if (string.IsNullOrEmpty(tableDescription))
            return;
        result.AppendLine($"ALTER TABLE [{tableName}] COMMENT = '{tableDescription}';");
    }

    #region MySQL 特有工具方法

    /// <summary>
    /// 生成 MySQL 临时凭据配置文件（.cnf）
    /// 使用 [client] 段 + --defaults-extra-file 方式，避免命令行明文密码警告
    /// </summary>
    /// <param name="database">连接配置（只取 host / port / user / password）。</param>
    /// <param name="prefix">文件名前缀（<c>backup</c> 或 <c>restore</c>），便于排查残留文件。</param>
    /// <returns>临时 .cnf 文件的绝对路径；调用方用完必须删除。</returns>
    private static string CreateMySqlTempConfig(DatabaseConnectionConfig database, string prefix)
    {
        var tempCnf = Path.Combine(Path.GetTempPath(), $"mysql_{prefix}_{Guid.NewGuid():N}.cnf");
        var cnfContent = new StringBuilder();
        cnfContent.AppendLine("# MySQL client options file (Generated by ToolsApp, no BOM)");
        cnfContent.AppendLine("[client]");
        cnfContent.AppendLine($"host={database.Server}");
        cnfContent.AppendLine($"port={database.Port}");
        cnfContent.AppendLine($"user={database.Username}");
        cnfContent.AppendLine($"password=\"{database.Password}\"");
        // 无 BOM UTF-8 写入，避免 MySQL 解析 BOM 报错
        File.WriteAllText(tempCnf, cnfContent.ToString(), Encoding.UTF8);
        return tempCnf;
    }

    /// <summary>
    /// 安全删除临时文件（失败静默忽略）
    /// </summary>
    /// <param name="filePath">要删除的文件路径；为空或不存在时直接返回。</param>
    private static void SafeDeleteFile(string? filePath)
    {
        if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
        {
            try { File.Delete(filePath); } catch { /* 忽略删除失败 */ }
        }
    }

    #endregion
}
