// 【模块】src/Yuandl.Services/DatabaseSync/DbSyncException.cs
// 【前端入口】经宿主桥接 NativeBridge.DatabaseSync 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
namespace Yuandl.Services.DatabaseSync;

/// <summary>
/// 数据库同步的业务失败（只携带词条键 + 参数，不含任何界面文案）。
/// </summary>
/// <remarks>
/// 桥接层捕获到本异常时，直接把 <see cref="MessageKey"/> / <see cref="MessageParams"/>
/// 透给前端渲染；<see cref="Detail"/> 仅作诊断数据（如外部工具的原始输出）。
/// </remarks>
public sealed class DbSyncException : Exception
{
    /// <summary>
    /// 初始化业务失败。
    /// </summary>
    /// <param name="messageKey">前端词条键（<c>pages.databaseSync.errors.*</c>）。</param>
    /// <param name="messageParams">词条占位符参数。</param>
    /// <param name="detail">诊断原文（可空），不会直接上屏。</param>
    /// <param name="inner">内部异常。</param>
    public DbSyncException(
        string messageKey,
        Dictionary<string, string>? messageParams = null,
        string? detail = null,
        Exception? inner = null)
        : base(detail ?? messageKey, inner)
    {
        MessageKey = messageKey;
        MessageParams = messageParams;
        Detail = detail;
    }

    /// <summary>
    /// 前端词条键。
    /// </summary>
    public string MessageKey { get; }

    /// <summary>
    /// 词条占位符参数。
    /// </summary>
    public Dictionary<string, string>? MessageParams { get; }

    /// <summary>
    /// 诊断原文（外部工具输出 / 异常信息等）。
    /// </summary>
    public string? Detail { get; }
}
