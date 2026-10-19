using Yuandl.Entity.Enums.DatabaseSync;

namespace Yuandl.DevTools.Services.DatabaseSync;

/// <summary>
/// 数据库同步事件参数
/// </summary>
/// <remarks>
/// <para>
/// 经 <see cref="DatabaseSyncService.SyncCompleted"/> 实例事件抛出，
/// 由桥接层订阅后转成 <c>dbsync.completed</c> 消息推给前端。
/// 属性 <c>IsComple</c> 的拼写**原样保留**（前端按此字段名对接）。
/// </para>
/// </remarks>
public class SyncEventArgs : EventArgs
{
    /// <summary>
    /// 任务 ID
    /// </summary>
    public int TaskId { get; set; }

    /// <summary>
    /// 任务名称
    /// </summary>
    public string TaskName { get; set; } = string.Empty;

    /// <summary>
    /// 当前状态
    /// </summary>
    public SyncStatusEnum Status { get; set; } = SyncStatusEnum.Waiting;

    /// <summary>
    /// 消息
    /// </summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>
    /// 是否完成（字段名拼写原样保留，前端按此对接）
    /// </summary>
    public bool IsComple { get; set; } = false;
}
