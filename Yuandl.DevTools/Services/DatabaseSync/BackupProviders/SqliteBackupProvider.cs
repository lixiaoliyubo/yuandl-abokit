using SqlSugar;
using System.IO;
using System.Text;
using Yuandl.Common.Helper;
using Yuandl.Entity.Enums.DatabaseSync;
using Yuandl.Entity.Models.DatabaseSync;

namespace Yuandl.DevTools.Services.DatabaseSync.BackupProviders;

/// <summary>
/// SQLite 数据库备份还原提供者
/// 通过文件复制方式实现备份和还原（copy 命令）
/// </summary>
public class SqliteBackupProvider : IDatabaseBackup
{
    #region 数据库类型映射

    /// <summary>
    /// 当前 Provider 的数据库类型- C# 类型映射字典
    /// </summary>
    private static readonly Dictionary<string, Func<string, Type>> s_dbTypeMap
        = new(StringComparer.OrdinalIgnoreCase)
        {
            ["integer"] = _ => typeof(int),
            ["real"] = _ => typeof(double),
            ["text"] = _ => typeof(string),
            ["blob"] = _ => typeof(byte[]),
            ["numeric"] = _ => typeof(decimal)
        };

    /// <summary>
    /// 静态构造：将映射字典注册到全局类型映射注册表
    /// </summary>
    static SqliteBackupProvider()
    {
        DbTypeMapper.Register(DatabaseTypeEnum.SQLite, s_dbTypeMap);
    }

    #endregion


    /// <summary>copy 命令类备份/还原共用的错误关键字</summary>
    private static readonly string[] CopyCommandErrorMarkers = { "错误", "Error" };

    /// <summary>SQLite 标准连接字符串键（不区分大小写）</summary>
    private static readonly HashSet<string> SqliteStandardKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "data source", "password", "timeout", "version"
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
    public SqliteBackupProvider(Func<DatabaseConnectionConfig, ISqlSugarClient>? createSqlSugarClient = null)
    {
        _createSqlSugarClient = createSqlSugarClient;
    }

    /// <summary>
    /// 该提供者对应的数据库类型
    /// </summary>
    public DatabaseTypeEnum DatabaseType => DatabaseTypeEnum.SQLite;

    /// <summary>
    /// 备份 SQLite 数据库到指定目录
    /// 通过 copy 命令复制数据库文件到目标路径
    /// </summary>
    public async Task<string> BackupAsync(DatabaseConnectionConfig database, string targetDirectory)
    {
        // 备份前通用准备：确保目录存在 + 预检写入权限 + 生成备份文件路径
        var backupFilePath = DatabaseBackupHelper.PrepareBackupFile(targetDirectory, DatabaseBackupHelper.GenerateBackupFileName(database));

        // 优先尝试 SqlSugar 内置备份方法（SQLite 直接复制文件）
        if (DatabaseBackupHelper.TryBackupWithSqlSugar(database, backupFilePath, _createSqlSugarClient))
        {
            DbSyncLog.Info($"SQLite 通过 SqlSugar 备份成功：{backupFilePath}");
            return backupFilePath;
        }

        // 构造备份命令：copy /y 源文件 目标文件
        var command = $"copy /y \"{database.Database}\" \"{backupFilePath}\"";
        var result = await DatabaseBackupHelper.ExecuteCommandAsync(command, string.Empty).ConfigureAwait(false);

        // 成功判断：无错误关键字且备份文件存在
        if (DatabaseBackupHelper.ContainsErrorMarkers(result, CopyCommandErrorMarkers) || !DatabaseBackupHelper.BackupFileExists(backupFilePath, string.Empty))
        {
            throw new Exception($"SQLite 备份失败：{result}");
        }
        return backupFilePath;
    }

    /// <summary>
    /// 从备份文件还原 SQLite 数据库
    /// 通过 copy 命令将备份文件复制回数据库文件路径
    /// </summary>
    public async Task RestoreAsync(DatabaseConnectionConfig database, string backupFilePath)
    {
        // 验证备份文件存在
        if (!File.Exists(backupFilePath))
            throw new FileNotFoundException($"找不到备份文件：{backupFilePath}");

        // 构造还原命令：copy /y 备份文件 数据库文件路径
        var command = $"copy /y \"{backupFilePath}\" \"{database.Database}\"";
        var result = await DatabaseBackupHelper.ExecuteCommandAsync(command, string.Empty).ConfigureAwait(false);

        // 成功判断：无错误关键字且目标数据库文件存在
        if (DatabaseBackupHelper.ContainsErrorMarkers(result, CopyCommandErrorMarkers) || !File.Exists(database.Database))
        {
            throw new Exception($"SQLite 还原失败：{result}");
        }
    }

    // 连接字符串解析方法（合并自 SQLiteConnectionStringParser）
    /// <summary>
    /// 解析 SQLite 连接字符串为连接配置
    /// </summary>
    public DatabaseConnectionConfig Parse(string connectionString)
    {
        var dict = DatabaseBackupHelper.ParseKeyValuePairs(connectionString);

        var config = new DatabaseConnectionConfig
        {
            Port = 0,
            DatabaseType = DatabaseTypeEnum.SQLite,
            OriginalConnectionString = connectionString,
            Database = DatabaseBackupHelper.GetValue(dict, "Data Source") ?? string.Empty,
            Password = DatabaseBackupHelper.GetValue(dict, "Password") ?? string.Empty,
            ConnectionTimeout = DatabaseBackupHelper.GetIntValue(dict, "Timeout")
        };

        // 文件路径中的数据库名规范化为文件名
        DatabaseBackupHelper.NormalizeDatabaseFileName(config);

        // 收集额外参数到 Options
        DatabaseBackupHelper.CollectExtraOptions(dict, config, SqliteStandardKeys);
        return config;
    }

    /// <summary>
    /// 根据连接配置构建 SQLite 连接字符串
    /// </summary>
    public string Build(DatabaseConnectionConfig config)
    {
        var parts = new List<string>();

        if (!config.Database.IsNullOrEmpty())
            parts.Add($"Data Source={config.Database}");

        if (!config.Password.IsNullOrEmpty())
            parts.Add($"Password={config.Password}");

        if (config.ConnectionTimeout.HasValue)
            parts.Add($"Timeout={config.ConnectionTimeout}");

        // 附加额外参数并拼接为连接字符串
        return DatabaseBackupHelper.BuildConnectionStringParts(parts, config);
    }

    /// <summary>
    /// 验证 SQLite 连接字符串是否有效
    /// </summary>
    public bool Validate(string connectionString, out string? errorMessage)
    {
        var dict = DatabaseBackupHelper.TryParseKeyValuePairs(connectionString, out errorMessage);
        if (dict == null) return false;

        if (!dict.Keys.Any(k => k.Equals("Data Source", StringComparison.OrdinalIgnoreCase)))
        {
            errorMessage = "SQLite连接字符串必须包含Data Source";
            return false;
        }

        return true;
    }

    // 创建表 SQL 生成方法（合并自 SqlSugarCreateTableSqlExtractor）
    /// <summary>
    /// 生成 SQLite 创建表 SQL 语句
    /// </summary>
    public string GetCreateTableSql(string tableName, List<DbColumnInfo> columns, bool isCreatePrimaryKey = true, string? tableDescription = null)
    {
        string sql = GetSqliteCreateTableSqlInternal(tableName, columns);
        string? primaryKeyInfo = DatabaseBackupHelper.GeneratePrimaryKeyInfo(columns, isCreatePrimaryKey);
        sql = sql.Replace("$PrimaryKey", primaryKeyInfo ?? "");

        // SQLite 不支持原生表描述和字段描述，以注释形式添加
        var result = new StringBuilder();
        result.AppendLine(sql);
        AddTableDescription(result, tableName, tableDescription);
        if (!string.IsNullOrEmpty(tableDescription))
        {
            result.AppendLine();
        }
        return result.ToString();
    }

    /// <summary>
    /// 生成 SQLite 创建表 SQL 语句（内部方法）
    /// </summary>
    private static string GetSqliteCreateTableSqlInternal(string tableName, List<DbColumnInfo> columns)
    {
        var columnDefinitions = new List<string>(columns.Count);
        foreach (var item in columns)
        {
            var definition = $"\t[{item.DbColumnName}] {GetSqliteDataType(item.DataType)}{GetSqliteColumnSize(item)} {(item.IsNullable ? "NULL" : "NOT NULL")}";
            if (item.IsPrimarykey)
                definition += " PRIMARY KEY";
            if (item.IsIdentity)
                definition += " AUTOINCREMENT";
            if (!string.IsNullOrEmpty(item.ColumnDescription))
                definition += $" -- {item.ColumnDescription}";
            columnDefinitions.Add(definition);
        }

        return $"CREATE TABLE IF NOT EXISTS [{tableName}](\r\n{string.Join(",\r\n", columnDefinitions)} $PrimaryKey \r\n)";
    }

    /// <summary>
    /// 添加表描述到 SQL 构建器（SQLite 不支持原生描述，以注释形式添加）
    /// </summary>
    private static void AddTableDescription(StringBuilder result, string tableName, string? tableDescription)
    {
        if (string.IsNullOrEmpty(tableDescription))
            return;
        result.AppendLine($"-- 表描述: {tableDescription}");
    }

    /// <summary>
    /// 获取 SQLite 字段大小
    /// </summary>
    private static string GetSqliteColumnSize(DbColumnInfo item)
    {
        if (item.Length > 0)
        {
            return $"({item.Length})";
        }
        return "";
    }

    /// <summary>
    /// 获取 SQLite 数据类型
    /// </summary>
    private static string GetSqliteDataType(string dataType)
    {
        switch (dataType.ToLower())
        {
            case "int":
            case "integer":
            case "bigint":
                return "INTEGER";
            case "float":
            case "double":
            case "decimal":
            case "numeric":
                return "REAL";
            case "varchar":
            case "nvarchar":
            case "text":
            case "char":
            case "nchar":
                return "TEXT";
            case "blob":
                return "BLOB";
            default:
                return dataType;
        }
    }
}
