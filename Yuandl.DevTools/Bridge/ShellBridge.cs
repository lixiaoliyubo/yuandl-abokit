using System.Runtime.InteropServices;
using Yuandl.DevTools.Interop;
using Yuandl.DevTools.Web;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>shell</c> 域宿主对象：宿主基础能力。
/// </summary>
/// <remarks>
/// <para>
/// <b>注册方式</b>：<c>CoreWebView2.AddHostObjectToScript("shell", bridge)</c>，
/// 前端经 <c>chrome.webview.hostObjects.shell</c> 访问（异步代理，Promise）。
/// </para>
/// <para>
/// <b>职责边界</b>：本类只承载**前端主动调用**的能力（请求-响应）。
/// 宿主主动通知前端走 <see cref="HostEventHub"/>（<c>PostWebMessageAsJson</c>），
/// 不要在这里堆事件 —— 宿主对象通道无法反向推送。
/// </para>
/// <para>
/// <b>为什么按域拆成多个宿主对象、而不是一个根对象挂嵌套属性</b>：
/// 宿主对象的属性访问同样返回"代理 Promise"，嵌套对象要层层 <c>await</c> 才能用，
/// 既啰嗦又易错。每个域单独注册后，前端只需一次属性访问再 <c>await</c> 方法调用。
/// </para>
/// <para>
/// <b>三个必须遵守的约束</b>（否则运行时报错或值丢失）：
/// <list type="number">
///   <item>返回类型必须是**泛型** <c>Task&lt;T&gt;</c>；
///         非泛型 <c>Task</c> 会抛 <c>VoidTaskResult cannot be marshalled to a Variant</c>。</item>
///   <item>参数只支持字符串（复杂参数请自行传 JSON 字符串）。</item>
///   <item><b>方法名大小写敏感</b>：JS 侧必须用与 C# 完全一致的名称（<c>Ping</c>，不是 <c>ping</c>）。
///         实测名称解析走 IDispatch 但不做大小写折叠，写错大小写抛的是
///         <c>E_INVALIDARG (0x80070057)</c> 而不是"方法不存在"，极易误判成参数问题。</item>
/// </list>
/// </para>
/// </remarks>
[ComVisible(true)]
[ClassInterface(ClassInterfaceType.AutoDual)]
public sealed class ShellBridge
{
    private readonly DateTime _startedAt = DateTime.Now;

    /// <summary>前端每次 ping 都会触发，宿主据此更新界面状态（不暴露给 COM）。</summary>
    internal event EventHandler<string>? PingReceived;

    /// <summary>WebView2 运行时版本，由主窗口在初始化完成后回填（不暴露给 COM）。</summary>
    internal string WebView2Version { get; set; } = "unknown";

    /// <summary>
    /// 连通性自检。前端在应用挂载时会调用一次，用于确认桥接链路。
    /// </summary>
    /// <param name="message">任意文本，原样回显。</param>
    /// <remarks>
    /// 阶段 1 起统一走 <see cref="BridgeResult"/> 信封（此前返回裸字符串，是唯一的例外）。
    /// 统一后前端只需一套解析逻辑，不必为 <c>Ping</c> 保留特例分支。
    /// </remarks>
    public Task<string> Ping(string message)
    {
        string echo = message ?? string.Empty;
        PingReceived?.Invoke(this, echo);

        return Task.FromResult(BridgeResult.OkJson(new
        {
            echo,
            reply = $"pong: {echo} @ {DateTime.Now:HH:mm:ss.fff}",
            serverTime = DateTimeOffset.Now.ToString("O"),
        }));
    }

    /// <summary>
    /// 获取宿主与运行环境信息（JSON 字符串）。
    /// </summary>
    public Task<string> GetHostInfo()
    {
        HostInfoDto info = new()
        {
            AppName = "Yuandl 开发者工具箱",
            Version = typeof(ShellBridge).Assembly.GetName().Version?.ToString(3) ?? "0.0.0",
            MachineName = Environment.MachineName,
            OsVersion = Environment.OSVersion.VersionString,
            DotnetVersion = Environment.Version.ToString(),
            UserDataFolder = WebViewEnvironmentProvider.UserDataFolder,
            WebView2Version = WebView2Version,
            IsElevated = ElevationHelper.IsElevated(),
            StartedAt = _startedAt.ToString("O"),
        };

        return Task.FromResult(BridgeResult.OkJson(info));
    }

    /// <summary>
    /// 获取侧边导航树（分组 → 子项），供前端 <c>el-menu</c> 渲染。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>为什么菜单数据由宿主下发、而不是前端自己维护一份</b>：
    /// 菜单的「唯一权威」是宿主侧 <see cref="Models.NavItems"/> —— 它同时被全局热键注册、
    /// <c>LegacyPageRoutes</c> 对账与 e2e 断言消费。前端再抄一份就会回到
    /// "两边手工同步、漏改表现为菜单点不到新页"的老问题。
    /// </para>
    /// <para>
    /// 返回形状：<c>{ groups: [{ title, icon, items: [{ title, route, icon }] }] }</c>。
    /// <c>icon</c> 是 Segoe MDL2 Assets 的**十六进制串**（如 <c>"E714"</c>），
    /// 前端用 <c>String.fromCharCode(parseInt(hex, 16))</c> 还原成字形。
    /// </para>
    /// </remarks>
    public Task<string> GetNavigation()
    {
        // 🔴 groups 必须是**对象图**（NavigationTree.GroupsObject），
        // 不能传"已序列化的 JSON 字符串"——外层会再序列化一次，前端拿到的是
        // 二次编码的字符串，v-for 遍历字符渲染出一堆空行（已实测踩坑）。
        return Task.FromResult(BridgeResult.OkJson(new
        {
            groups = Services.NavigationTree.GroupsObject(),
        }));
    }
}
