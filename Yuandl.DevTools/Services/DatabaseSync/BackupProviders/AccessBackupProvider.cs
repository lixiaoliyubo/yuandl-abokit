using SqlSugar;
using System.IO;
using Yuandl.Common.Helper;
using Yuandl.Entity.Enums.DatabaseSync;
using Yuandl.Entity.Models.DatabaseSync;

namespace Yuandl.DevTools.Services.DatabaseSync.BackupProviders;

/// <summary>
/// Access 数据库备份还原提供者
/// 通过文件复制方式实现备份和还原（copy 命令）
/// </summary>
public class AccessBackupProvider : IDatabaseBackup
{
    #region 数据库类型映射

    /// <summary>
    /// 当前 Provider 的数据库类型- C# 类型映射字典
    /// </summary>
    private static readonly Dictionary<string, Func<string, Type>> s_dbTypeMap
        = new(StringComparer.OrdinalIgnoreCase)
        {
            ["yes/no"] = _ => typeof(bool),
            ["boolean"] = _ => typeof(bool),
            ["byte"] = _ => typeof(byte),
            ["integer"] = _ => typeof(short),
            ["long"] = _ => typeof(int),
            ["single"] = _ => typeof(float),
            ["double"] = _ => typeof(double),
            ["decimal"] = _ => typeof(decimal),
            ["currency"] = _ => typeof(decimal),
            ["text"] = _ => typeof(string),
            ["memo"] = _ => typeof(string),
            ["date/time"] = _ => typeof(DateTime),
            ["date/time extended"] = _ => typeof(DateTime),
            ["autonumber"] = _ => typeof(int),
            ["guid"] = _ => typeof(Guid),
            ["ole object"] = _ => typeof(byte[]),
            ["binary"] = _ => typeof(byte[]),
            ["hyperlink"] = _ => typeof(string),
            ["attachment"] = _ => typeof(byte[])
        };

    /// <summary>
    /// 静态构造：将映射字典注册到全局类型映射注册表
    /// </summary>
    static AccessBackupProvider()
    {
        DbTypeMapper.Register(DatabaseTypeEnum.Access, s_dbTypeMap);
    }

    #endregion


    /// <summary>
    /// copy 命令类备份/还原共用的错误关键字
    /// </summary>
    private static readonly string[] CopyCommandErrorMarkers = { "错误", "Error" };

    /// <summary>
    /// Access 标准连接字符串键（不区分大小写）
    /// </summary>
    private static readonly HashSet<string> AccessStandardKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "provider", "data source", "user id", "uid",
        "password", "pwd", "persist security info"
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
    public AccessBackupProvider(Func<DatabaseConnectionConfig, ISqlSugarClient>? createSqlSugarClient = null)
    {
        _createSqlSugarClient = createSqlSugarClient;
    }

    /// <summary>
    /// 该提供者对应的数据库类型
    /// </summary>
    public DatabaseTypeEnum DatabaseType => DatabaseTypeEnum.Access;

    /// <summary>
    /// 备份 Access 数据库到指定目录
    /// 通过 copy 命令复制数据库文件（.mdb/.accdb）到目标路径
    /// </summary>
    public async Task<string> BackupAsync(DatabaseConnectionConfig database, string targetDirectory)
    {
        // 备份前通用准备：确保目录存在 + 预检写入权限 + 生成备份文件路径（Access 保留原始扩展名）
        var backupFilePath = DatabaseBackupHelper.PrepareBackupFile(targetDirectory, GenerateBackupFileName(database));

        // 构造备份命令：copy /y 源文件 目标文件
        var command = $"copy /y \"{database.Database}\" \"{backupFilePath}\"";
        var result = await DatabaseBackupHelper.ExecuteCommandAsync(command, string.Empty).ConfigureAwait(false);

        // 成功判断：无错误关键字且备份文件存在
        if (DatabaseBackupHelper.ContainsErrorMarkers(result, CopyCommandErrorMarkers) || !DatabaseBackupHelper.BackupFileExists(backupFilePath, string.Empty))
        {
            throw new DbSyncException(
                "pages.databaseSync.errors.backupToolFailed",
                new Dictionary<string, string> { ["detail"] = result },
                result);
        }
        return backupFilePath;
    }

    /// <summary>
    /// 从备份文件还原 Access 数据库
    /// 通过 copy 命令将备份文件复制回数据库文件路径
    /// </summary>
    public async Task RestoreAsync(DatabaseConnectionConfig database, string backupFilePath)
    {
        // 验证备份文件存在
        if (!File.Exists(backupFilePath))
            throw new DbSyncException(
                "pages.databaseSync.errors.backupFileNotFound",
                new Dictionary<string, string> { ["path"] = backupFilePath },
                $"Backup file not found: {backupFilePath}");

        // 构造还原命令：copy /y 备份文件 数据库文件路径
        var command = $"copy /y \"{backupFilePath}\" \"{database.Database}\"";
        var result = await DatabaseBackupHelper.ExecuteCommandAsync(command, string.Empty).ConfigureAwait(false);

        // 成功判断：无错误关键字且目标数据库文件存在
        if (DatabaseBackupHelper.ContainsErrorMarkers(result, CopyCommandErrorMarkers) || !File.Exists(database.Database))
        {
            throw new DbSyncException(
                "pages.databaseSync.errors.restoreToolFailed",
                new Dictionary<string, string> { ["detail"] = result },
                result);
        }
    }

    /// <summary>
    /// 生成备份文件名（保留 Access 原始扩展名 .mdb/.accdb）
    /// </summary>
    private string GenerateBackupFileName(DatabaseConnectionConfig database)
    {
        // 复用 SanitizeFileName 对文件名主体做安全化，扩展名原样保留
        var ext = Path.GetExtension(database.Database);
        var safeDbName = DatabaseBackupHelper.SanitizeFileName(Path.GetFileNameWithoutExtension(database.Database));
        return $"{safeDbName}_{DateTime.Now:yyyyMMdd_HHmmss}{ext}";
    }

    // 连接字符串解析方法（合并自 AccessConnectionStringParser）
    /// <summary>
    /// 解析 Access 连接字符串为连接配置
    /// </summary>
    public DatabaseConnectionConfig Parse(string connectionString)
    {
        var dict = DatabaseBackupHelper.ParseKeyValuePairs(connectionString);

        var config = new DatabaseConnectionConfig
        {
            DatabaseType = DatabaseTypeEnum.Access,
            OriginalConnectionString = connectionString,
            Database = DatabaseBackupHelper.GetValue(dict, "Data Source") ?? string.Empty,
            Username = DatabaseBackupHelper.GetValue(dict, "User Id", "UID") ?? string.Empty,
            Password = DatabaseBackupHelper.GetValue(dict, "Password", "PWD") ?? string.Empty
        };

        // 文件路径中的数据库名规范化为文件名
        DatabaseBackupHelper.NormalizeDatabaseFileName(config);

        // 收集额外参数到 Options
        DatabaseBackupHelper.CollectExtraOptions(dict, config, AccessStandardKeys);
        return config;
    }

    /// <summary>
    /// 根据连接配置构建 Access 连接字符串
    /// </summary>
    public string Build(DatabaseConnectionConfig config)
    {
        var parts = new List<string>
        {
            "Provider=Microsoft.ACE.OLEDB.12.0"
        };

        if (!config.Database.IsNullOrEmpty())
            parts.Add($"Data Source={config.Database}");

        if (!config.Username.IsNullOrEmpty())
            parts.Add($"User Id={config.Username}");

        if (!config.Password.IsNullOrEmpty())
            parts.Add($"Password={config.Password}");

        // 附加额外参数并拼接为连接字符串
        return DatabaseBackupHelper.BuildConnectionStringParts(parts, config);
    }

    /// <summary>
    /// 生成 Access 创建表 SQL 语句
    /// Access 建表语法与 SQL Server 一致（通过 SQL Server provider 委托生成）
    /// </summary>
    public string GetCreateTableSql(string tableName, List<DbColumnInfo> columns, bool isCreatePrimaryKey = true, string? tableDescription = null)
    {
        return new SqlServerBackupProvider().GetCreateTableSql(tableName, columns, isCreatePrimaryKey, tableDescription);
    }
}
