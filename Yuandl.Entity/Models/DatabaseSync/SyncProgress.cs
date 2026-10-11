using Yuandl.Entity.Enums.DatabaseSync;

namespace Yuandl.Entity.Models.DatabaseSync;

/// <summary>
/// 同步任务进度信息
/// 用于显示整个同步任务的进度
/// </summary>
/// <remarks>
/// 逐行搬运自旧工程 <c>E:\开发工具集\Yuandl.Entity\VMModel\DatabaseSync\SyncProgress.cs</c>。
/// </remarks>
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
    /// 错误信息
    /// </summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>
    /// 总行数
    /// </summary>
    public long TotalRows { get; set; }

    /// <summary>
    /// 已同步行数
    /// </summary>
    public long SyncedRows { get; set; }
}
