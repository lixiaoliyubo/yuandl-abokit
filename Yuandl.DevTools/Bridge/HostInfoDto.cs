namespace Yuandl.DevTools.Bridge;

/// <summary>
/// 宿主信息传输对象（序列化为 JSON 后返回给前端）。
/// </summary>
/// <remarks>
/// ⚠️ 刻意**不**把本类型直接作为宿主对象方法的返回值：
/// COM 编组会把返回的 .NET 对象变成"代理对象"，前端需要逐个属性 <c>await</c> 才能取值，
/// 且代理对象无法遍历、序列化限制多。改成 JSON 字符串一次返回，前端 <c>JSON.parse</c> 即可。
/// 字段名与前端 <c>src/types/host.d.ts</c> 的 <c>HostInfo</c> 一一对应（camelCase）。
/// </remarks>
internal sealed class HostInfoDto
{
    public required string AppName { get; init; }

    public required string Version { get; init; }

    public required string MachineName { get; init; }

    public required string OsVersion { get; init; }

    public required string DotnetVersion { get; init; }

    public required string UserDataFolder { get; init; }

    public required string WebView2Version { get; init; }

    public required bool IsElevated { get; init; }

    /// <summary>
    /// 宿主启动时间（ISO 8601，往返格式）。
    /// </summary>
    public required string StartedAt { get; init; }
}
