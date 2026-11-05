// 【宿主桥接】Yuandl.DevTools/Bridge/common/ShellBridge.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.shell.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.Runtime.InteropServices;
using Yuandl.Platform.Interop;
using Yuandl.Platform.Shell;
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

    /// <summary>
    /// 前端每次 ping 都会触发，宿主据此更新界面状态（不暴露给 COM）。
    /// </summary>
    internal event EventHandler<string>? PingReceived;

    /// <summary>
    /// WebView2 运行时版本，由主窗口在初始化完成后回填（不暴露给 COM）。
    /// </summary>
    internal string WebView2Version { get; set; } = "unknown";

    /// <summary>
    /// 连通性自检。前端在应用挂载时会调用一次，用于确认桥接链路。
    /// </summary>
    /// <param name="message">任意文本，原样回显。</param>
    /// <remarks>
    /// 阶段 1 起统一走 <see cref="BridgeResult"/> 信封（此前返回裸字符串，是唯一的例外）。
    /// 统一后前端只需一套解析逻辑，不必为 <c>Ping</c> 保留特例分支。
    /// </remarks>
    /// <returns>含 <c>echo</c>、<c>reply</c> 与 ISO 8601 服务器时间的 JSON。</returns>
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
    /// 前端**首屏页面已渲染完成**（<see cref="SetFrontendReady"/> 到达）。
    /// 启动揭幕以它作主信号：WebView2 的 <c>NavigationCompleted</c> 只表示文档加载完，
    /// Vue 根组件挂载时懒加载的首屏 chunk 也可能还没下载 —— 都会出现
    /// 「主窗已现、页面没画完」的窗口期；只有路由首屏渲染过一帧才算"页面加载完成"。
    /// </summary>
    internal event EventHandler? FrontendReady;

    /// <summary>
    /// 接收前端推送的**原生壳文案**（标题栏按钮 tooltip / 托盘菜单 / 状态栏）。
    /// </summary>
    /// <param name="json">camelCase 键的 JSON 对象，见 <see cref="NativeShellText"/>。</param>
    /// <remarks>
    /// <para>
    /// 🔴 为什么要由前端推：界面语言由前端切换，而 WPF 控件画不出 vue-i18n 词条。
    /// 让宿主自己维护一套中英文案会立刻产生第二份词条，两边迟早漂移 ——
    /// 所以改成「前端出文案、宿主只照用」。
    /// </para>
    /// <para>
    /// 调用时机：前端挂载时一次 + 每次切换语言一次。宿主不可用时前端静默忽略。
    /// </para>
    /// </remarks>
    /// <returns>应用成功返回 <c>applied=true</c>；JSON 非法时返回失败回复。</returns>
    public Task<string> SetNativeText(string json)
    {
        NativeShellText? text = NativeShellText.FromJson(json);
        if (text is null)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.errors.InvalidParams"));
        }

        NativeShellText.Apply(text);
        return Task.FromResult(BridgeResult.OkJson(new { applied = true }));
    }

    /// <summary>
    /// 前端上报「首屏页面已渲染完成」，宿主据此揭幕（显示主窗口、关闭启动加载动画）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 调用时机由前端 <c>main.ts</c> 掌握：路由首屏渲染完成后的下一帧
    ///    （<c>router.isReady()</c> + 双层 rAF）。刻意**不等**业务数据 ——
    ///    「页面画出来了」就该显示主窗口；连接宿主、读取设置等都是揭幕后继续进行的事。
    /// </para>
    /// <para>
    /// 为什么不用首次 <see cref="SetNativeText"/> 当信号：那发生在根组件
    /// <c>onMounted</c>，此时懒加载的首屏页面组件常常还没渲染（侧栏有了、内容区空白）。
    /// </para>
    /// </remarks>
    /// <returns>恒返回 <c>ready=true</c>（本调用没有失败形态，重复上报由订阅方幂等处理）。</returns>
    public Task<string> SetFrontendReady()
    {
        FrontendReady?.Invoke(this, EventArgs.Empty);
        return Task.FromResult(BridgeResult.OkJson(new { ready = true }));
    }

    /// <summary>
    /// 获取宿主与运行环境信息（JSON 字符串）。
    /// </summary>
    /// <returns>含应用名、版本、机器名、系统 / .NET / WebView2 版本、是否提权与启动时间的 JSON。</returns>
    public Task<string> GetHostInfo()
    {
        HostInfoDto info = new()
        {
            // 应用名取前端推送的壳文案（与标题栏/托盘同一来源），不在宿主里写死
            AppName = NativeShellText.Current.AppTitle,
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
}
