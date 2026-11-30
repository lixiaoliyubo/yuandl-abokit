// 【模块】src/Yuandl.Entity/Models/DatabaseSync/SyncProgress.cs
// 【性质】数据实体层（数据库/服务共用模型）
using Yuandl.Entity.Enums.DatabaseSync;

namespace Yuandl.Entity.Models.DatabaseSync;

/// <summary>
/// 同步任务进度信息
/// 用于显示整个同步任务的进度
/// </summary>
public class SyncTaskProgress
{
    /// <summary>
    /// 同步任务 ID
    /// </summary>
    public int TaskId { get; set; }

    /// <summary>
    /// 同步任务名称
    /// </summary>
    public string TaskName { get; set; } = string.Empty;

    /// <summary>
    /// 总表数
    /// </summary>
    public int TotalTables { get; set; }

    /// <summary>
    /// 已完成表数
    /// </summary>
    public int CompletedTables { get; set; }

    /// <summary>
    /// 总体进度百分比（0-100）
    /// </summary>
    public double OverallProgress { get; set; }

    /// <summary>
    /// 当前状态
    /// </summary>
    public SyncStatusEnum Status { get; set; } = SyncStatusEnum.Waiting;

    /// <summary>
    /// 当前正在同步的表名
    /// </summary>
    public string? CurrentTableName { get; set; }

    /// <summary>
    /// 开始时间
    /// </summary>
    public DateTime? StartTime { get; set; }

    /// <summary>
    /// 结束时间
    /// </summary>
    public DateTime? EndTime { get; set; }

    /// <summary>
    /// 已用时间（秒）
    /// </summary>
    public int ElapsedSeconds { get; set; }

    /// <summary>
    /// 预计剩余时间（秒）
    /// </summary>
    public int EstimatedRemainingSeconds { get; set; }

    /// <summary>
    /// 错误信息（仅异常原文；模板化文案走 <see cref="MessageKey"/>）
    /// </summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>
    /// 界面文案词条 key（宿主只回标识，文案在前端词条里）
    /// </summary>
    public string? MessageKey { get; set; }

    /// <summary>
    /// 词条占位符参数（键名与词条里的 <c>{xxx}</c> 一致）
    /// </summary>
    public Dictionary<string, string>? MessageParams { get; set; }

    /// <summary>
    /// 总行数
    /// </summary>
    public long TotalRows { get; set; }

    /// <summary>
    /// 已同步行数
    /// </summary>
    public long SyncedRows { get; set; }
}
