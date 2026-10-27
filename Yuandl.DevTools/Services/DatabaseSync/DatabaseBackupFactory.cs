using SqlSugar;
using Yuandl.Entity.Enums.DatabaseSync;
using Yuandl.Entity.Models.DatabaseSync;
using Yuandl.DevTools.Services.DatabaseSync.BackupProviders;

namespace Yuandl.DevTools.Services.DatabaseSync;

/// <summary>
/// 数据库备份还原提供者工厂
/// 根据数据库类型创建对应的 IDatabaseBackup 实例
/// 统一管理各 provider 的依赖注入（SqlSugarClient 工厂委托）
/// </summary>
public static class DatabaseBackupFactory
{
    /// <summary>
    /// 根据数据库类型创建对应的备份还原提供者实例
    /// </summary>
    /// <param name="databaseType">
    /// 数据库类型枚举
    /// </param>
    /// <param name="createSqlSugarClient">
    /// SqlSugar 客户端工厂委托（可为 null，用于 TestConnection）
    /// </param>
    /// <returns>
    /// 对应数据库类型的 IDatabaseBackup 实例
    /// </returns>
    /// <exception cref="NotSupportedException">不支持的数据库类型时抛出</exception>
    public static IDatabaseBackup Create(
        DatabaseTypeEnum databaseType,
        Func<DatabaseConnectionConfig, ISqlSugarClient>? createSqlSugarClient = null)
    {
        // 根据数据库类型枚举分发到对应的 provider 实例
        return databaseType switch
        {
            DatabaseTypeEnum.MySQL => new MySqlBackupProvider(createSqlSugarClient),
            DatabaseTypeEnum.SQLServer => new SqlServerBackupProvider(createSqlSugarClient),
            DatabaseTypeEnum.PostgreSQL => new PostgreSqlBackupProvider(createSqlSugarClient),
            DatabaseTypeEnum.SQLite => new SqliteBackupProvider(createSqlSugarClient),
            DatabaseTypeEnum.Oracle => new OracleBackupProvider(createSqlSugarClient),
            DatabaseTypeEnum.Access => new AccessBackupProvider(createSqlSugarClient),
            // 不支持的数据库类型：只回词条键与参数
            _ => throw new DbSyncException(
                "pages.databaseSync.errors.unsupportedDatabaseType",
                new Dictionary<string, string> { ["type"] = databaseType.ToString() },
                $"Unsupported database type: {databaseType}")
        };
    }

    /// <summary>
    /// 根据数据库连接配置创建对应的备份还原提供者实例
    /// 便捷方法，直接从配置中提取数据库类型
    /// </summary>
    /// <param name="database">
    /// 数据库连接配置
    /// </param>
    /// <param name="createSqlSugarClient">
    /// SqlSugar 客户端工厂委托（可为 null）
    /// </param>
    /// <returns>
    /// 对应数据库类型的 IDatabaseBackup 实例
    /// </returns>
    public static IDatabaseBackup Create(
        DatabaseConnectionConfig database,
        Func<DatabaseConnectionConfig, ISqlSugarClient>? createSqlSugarClient = null)
    {
        return Create(database.DatabaseType, createSqlSugarClient);
    }

    /// <summary>
    /// 根据数据库类型创建对应 provider 并生成创建表 SQL
    /// 静态分发入口，供 DatabaseSyncService 等外部调用方直接调用
    /// </summary>
    /// <param name="dbType">
    /// SqlSugar 数据库类型
    /// </param>
    /// <param name="tableName">
    /// 表名
    /// </param>
    /// <param name="columns">
    /// 字段信息列表
    /// </param>
    /// <param name="isCreatePrimaryKey">
    /// 是否创建主键
    /// </param>
    /// <param name="tableDescription">
    /// 表描述（可选）
    /// </param>
    /// <returns>
    /// 创建表 SQL 语句
    /// </returns>
    public static string GetCreateTableSqlByDbType(DbType dbType, string tableName, List<DbColumnInfo> columns, bool isCreatePrimaryKey = true, string? tableDescription = null)
    {
        // 按 SqlSugar 数据库类型创建对应 provider（传入 null 日志/客户端工厂，建表 SQL 不依赖它们）
        IDatabaseBackup provider = dbType switch
        {
            DbType.MySql => new MySqlBackupProvider(),
            DbType.SqlServer => new SqlServerBackupProvider(),
            DbType.PostgreSQL => new PostgreSqlBackupProvider(),
            DbType.Sqlite => new SqliteBackupProvider(),
            DbType.Oracle => new OracleBackupProvider(),
            DbType.Custom => new AccessBackupProvider(),
            _ => new SqlServerBackupProvider()
        };
        return provider.GetCreateTableSql(tableName, columns, isCreatePrimaryKey, tableDescription);
    }
}
