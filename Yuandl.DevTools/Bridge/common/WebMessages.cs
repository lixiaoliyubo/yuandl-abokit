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

/// <summary>
/// <see cref="HostMessageNames.DevToolsRequest"/> 的负载。
/// </summary>
/// <remarks>
/// 两个坐标都是**视口坐标**（CSS 像素，等于前端的 <c>clientX</c> / <c>clientY</c>）——
/// 与 <c>document.elementFromPoint(x, y)</c> 和 CDP <c>DOM.getNodeForLocation</c>
/// 的口径一致，不需要加滚动偏移。缺省（F12 等快捷键入口）表示只开窗口、不定位元素。
/// </remarks>
internal sealed class DevToolsRequestPayload
{
    /// <summary>
    /// 右键处的视口 X 坐标；为 null 表示「只打开开发者工具」。
    /// </summary>
    public double? X { get; init; }

    /// <summary>
    /// 右键处的视口 Y 坐标。
    /// </summary>
    public double? Y { get; init; }
}
