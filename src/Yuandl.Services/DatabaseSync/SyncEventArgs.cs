// 【模块】src/Yuandl.Services/DatabaseSync/SyncEventArgs.cs
// 【前端入口】经宿主桥接 NativeBridge.DatabaseSync 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using Yuandl.Entity.Enums.DatabaseSync;

namespace Yuandl.Services.DatabaseSync;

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
    /// 消息（仅异常原文；模板化文案走 <see cref="MessageKey"/>）
    /// </summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>
    /// 界面文案词条 key（宿主只回标识，文案在前端词条里）
    /// </summary>
    public string? MessageKey { get; set; }

    /// <summary>
    /// 词条占位符参数
    /// </summary>
    public Dictionary<string, string>? MessageParams { get; set; }

    /// <summary>
    /// 是否完成（字段名拼写原样保留，前端按此对接）
    /// </summary>
    public bool IsComple { get; set; } = false;
}
