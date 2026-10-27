using SqlSugar;
using Yuandl.Entity.Enums.DatabaseSync;
using Yuandl.Entity.Models.DatabaseSync;

namespace Yuandl.DevTools.Services.DatabaseSync;

/// <summary>
/// 数据库备份还原接口
/// 每种数据库类型实现该接口，提供统一的备份、还原、建表 SQL 生成、连接字符串解析与连接测试能力
/// </summary>
public interface IDatabaseBackup
{
    /// <summary>
    /// 该提供者对应的数据库类型
    /// </summary>
    DatabaseTypeEnum DatabaseType { get; }

    /// <summary>
    /// 备份数据库到指定目录
    /// </summary>
    /// <param name="database">
    /// 数据库连接配置
    /// </param>
    /// <param name="targetDirectory">
    /// 备份文件保存目录（不存在则自动创建）
    /// </param>
    /// <returns>
    /// 生成的备份文件完整路径
    /// </returns>
    Task<string> BackupAsync(DatabaseConnectionConfig database, string targetDirectory);

    /// <summary>
    /// 从备份文件还原数据库
    /// </summary>
    /// <param name="database">
    /// 数据库连接配置
    /// </param>
    /// <param name="backupFilePath">
    /// 备份文件完整路径
    /// </param>
    /// <returns>
    /// 异步任务
    /// </returns>
    Task RestoreAsync(DatabaseConnectionConfig database, string backupFilePath);

    /// <summary>
    /// 生成创建表 SQL 语句
    /// </summary>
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
    string GetCreateTableSql(string tableName, List<DbColumnInfo> columns, bool isCreatePrimaryKey = true, string? tableDescription = null);

    /// <summary>
    /// 解析连接字符串为数据库连接配置
    /// </summary>
    /// <param name="connectionString">
    /// 连接字符串
    /// </param>
    /// <returns>
    /// 解析后的数据库连接配置
    /// </returns>
    DatabaseConnectionConfig Parse(string connectionString);

    /// <summary>
    /// 根据数据库连接配置构建连接字符串
    /// </summary>
    /// <param name="config">
    /// 数据库连接配置
    /// </param>
    /// <returns>
    /// 构建后的连接字符串
    /// </returns>
    string Build(DatabaseConnectionConfig config);
}
