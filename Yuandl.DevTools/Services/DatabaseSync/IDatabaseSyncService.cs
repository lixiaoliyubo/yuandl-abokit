using System;
using Yuandl.Entity.Models.DatabaseSync;
using System.Threading;
using Yuandl.Entity.ExtModels;

namespace Yuandl.DevTools.Services.DatabaseSync;


/// <summary>
/// 数据库同步服务接口
/// 提供数据库表结构和数据的同步功能，支持多种数据库类型
/// </summary>
public interface IDatabaseSyncService
{

    /// <summary>
    /// 启动定时同步任务
    /// 根据配置的时间间隔和时间段自动执行同步
    /// </summary>
    /// <param name="config">同步配置</param>
    /// <param name="progress">进度报告回调，用于实时更新同步进度</param>
    /// <returns>任务 ID，用于后续停止任务或查询进度</returns>
    Task<int> StartAsync(DatabaseSyncConfig config, IProgress<SyncTaskProgress>? progress = null);

    /// <summary>
    /// 停止定时同步任务
    /// </summary>
    /// <param name="taskId">任务 ID</param>
    Task StopAsync(int taskId);

    /// <summary>
    /// 获取所有运行中的任务
    /// </summary>
    /// <returns>运行中的任务列表</returns>
    List<DatabaseSyncConfig> GetRunningTasks();

    /// <summary>
    /// 获取任务进度
    /// </summary>
    /// <param name="taskId">任务 ID</param>
    /// <returns>任务进度信息</returns>
    SyncTaskProgress? GetTaskProgress(int taskId);

    /// <summary>
    /// 测试数据库连接
    /// </summary>
    /// <param name="config">数据库连接配置</param>
    /// <returns>连接是否成功</returns>
    bool TestConnection(DatabaseConnectionConfig config);

    /// <summary>
    /// 备份数据库（备份到当前工作目录）
    /// </summary>
    /// <param name="database">数据库连接配置</param>
    /// <returns>备份是否成功</returns>
    Task BackupDatabaseAsync(DatabaseConnectionConfig database);

    /// <summary>
    /// 备份数据库到指定目录
    /// </summary>
    /// <param name="database">数据库连接配置</param>
    /// <param name="targetDirectory">备份文件保存目录（不存在则自动创建）</param>
    /// <returns>生成的备份文件完整路径</returns>
    Task<string> BackupDatabaseAsync(DatabaseConnectionConfig database, string targetDirectory);

    /// <summary>
    /// 从备份文件还原数据库
    /// </summary>
    /// <param name="database">数据库连接配置</param>
    /// <param name="backupFilePath">备份文件路径（.sql / .bak / .dump 等）</param>
    /// <returns>还原是否成功</returns>
    Task RestoreDatabaseAsync(DatabaseConnectionConfig database, string backupFilePath);


    /// <summary>
    /// 对比两个数据库的差异
    /// </summary>
    /// <param name="sourceDatabase">源数据库配置</param>
    /// <param name="targetDatabase">目标数据库配置</param>
    /// <returns>差异对比结果</returns>
    ComparisonResult CompareDatabases(DatabaseConnectionConfig sourceDatabase, DatabaseConnectionConfig targetDatabase);

    /// <summary>
    /// 生成创建表SQL语句并标记差异颜色
    /// </summary>
    /// <param name="sourceDatabase">源数据库配置</param>
    /// <param name="targetDatabase">目标数据库配置</param>
    /// <param name="tableName">表名</param>
    /// <returns>包含RichTextBox Run标记的HTML字符串</returns>
    string GenerateCreateTableSqlWithDiffHighlight(DatabaseConnectionConfig sourceDatabase, DatabaseConnectionConfig targetDatabase, string tableName);
}
