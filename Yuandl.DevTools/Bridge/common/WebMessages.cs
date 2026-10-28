namespace Yuandl.DevTools.Bridge;



/// <summary>
/// <see cref="HostMessageNames.RouteChanged"/> 的负载。
/// </summary>
internal sealed class RouteChangedPayload
{
    /// <summary>
    /// 前端路由 path，如 <c>/bridge</c>。
    /// </summary>
    public string? Path { get; init; }
}

/// <summary>
/// <see cref="HostMessageNames.DropPathsRequest"/> 的负载。
/// </summary>
internal sealed class DropPathsRequestPayload
{
    /// <summary>
    /// 前端生成的请求 ID，宿主原样回填，用于把应答与请求配对。
    /// </summary>
    public string? RequestId { get; init; }
}

/// <summary>
/// <see cref="HostMessageNames.ThemeChanged"/> 的负载。
/// </summary>
internal sealed class ThemeChangedPayload
{
    /// <summary>
    /// 生效主题名：<c>light</c> / <c>dark</c> / <c>custom</c>。
    /// </summary>
    public string? Theme { get; init; }
}
