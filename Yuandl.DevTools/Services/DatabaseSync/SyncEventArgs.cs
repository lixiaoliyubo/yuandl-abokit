using Yuandl.Entity.Enums.DatabaseSync;

namespace Yuandl.DevTools.Services.DatabaseSync;

/// <summary>
/// 数据库同步事件参数
/// </summary>
/// <remarks>
/// <para>
/// 搬运自旧工程 <c>E:\开发工具集\Yuandl.Extensions\Events\SyncEventArgs.cs</c>。
/// </para>
/// <para>
/// <b>差异（已登记）</b>：旧版由全局 <c>EventService</c> + <c>EventName.DatabaseSyncCompleted</c>
/// 做主题路由；新架构下宿主已有统一的事件回推通道（HostEventHub → WebView），
/// 故改为 <see cref="DatabaseSyncService.SyncCompleted"/> 实例事件，
/// 由桥接层订阅后转成 <c>dbsync.completed</c> 消息推给前端。
/// 属性 <c>IsComple</c> 的<b>旧版拼写原样保留</b>（前端按此字段名对接）。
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
    /// 是否完成（旧版字段名如此，原样保留）
    /// </summary>
    public bool IsComple { get; set; } = false;
}
