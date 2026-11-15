// 【宿主桥接】Yuandl.DevTools/Bridge/common/HostEventHub.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— （方法名与前端词条未能自动配对，人工核对）
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.Text.Json;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Yuandl.DevTools.Web;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// 宿主 ↔ 前端 的消息通道（方案 §5.1 的"事件回推"）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么需要它</b>：宿主对象（<c>AddHostObjectToScript</c>）只能由前端**主动调用**，
/// 是单向的"请求-响应"。当宿主需要主动通知前端时（全局热键命中、录制进度、
/// 任务状态、窗口变化……），必须有另一条通道 —— 即 <c>PostWebMessageAsJson</c>。
/// </para>
/// <para>
/// <b>线程约定</b>：<c>PostWebMessageAsJson</c> 须在创建 WebView2 的 UI 线程调用，
/// 而业务事件多半在后台线程产生，故 <see cref="Publish(HostMessage)"/> 内部统一做 Dispatcher 切换。
/// </para>
/// <para>
/// 方案 19.11：本类实现 <see cref="IBridgeEventPublisher"/> ——
/// 迁到 <c>Yuandl.Services</c> / <c>Yuandl.Services.Desktop</c> 的会话（FFmpeg / 前端环境 / WebSocket / 录制…）
/// 只依赖那个抽象，不再反向依赖宿主。
/// </para>
/// </remarks>
internal sealed class HostEventHub : IBridgeEventPublisher
{
    /// <summary>
    /// 创建 WebView2 的 UI 线程调度器，用于把后台线程的推送切回 UI 线程。
    /// </summary>
    private readonly Dispatcher _dispatcher;

    /// <summary>
    /// 已绑定的 WebView2 实例；<c>null</c> 表示尚未就绪或已解绑。
    /// </summary>
    private CoreWebView2? _core;

    /// <summary>
    /// 用 UI 线程调度器构造事件总线。
    /// </summary>
    /// <param name="dispatcher">创建 WebView2 的 UI 线程调度器。</param>
    public HostEventHub(Dispatcher dispatcher) => _dispatcher = dispatcher;

    /// <summary>
    /// 收到前端上报的消息。触发线程即 WebView2 的回调线程（通常为 UI 线程）。
    /// </summary>
    public event EventHandler<HostMessage>? MessageReceived;

    /// <summary>
    /// 绑定 WebView2 实例，开始接收前端消息。
    /// </summary>
    /// <param name="core">WebView2 核心对象；绑定前会先解绑旧实例。</param>
    public void Attach(CoreWebView2 core)
    {
        Detach();
        _core = core;
        _core.WebMessageReceived += OnWebMessageReceived;
    }

    /// <summary>
    /// 解绑（重试导航等场景下会重新初始化 WebView2）。
    /// </summary>
    public void Detach()
    {
        if (_core is null)
        {
            return;
        }

        _core.WebMessageReceived -= OnWebMessageReceived;
        _core = null;
    }

    /// <summary>
    /// 向前端广播一条消息（可在任意线程调用）。
    /// </summary>
    /// <param name="name">事件名（前端按名订阅）。</param>
    /// <param name="payload">负载对象，序列化为 JSON；可为 <c>null</c>。</param>
    public void Publish(string name, object? payload = null) =>
        Publish(new HostMessage { Name = name, Payload = payload });

    /// <summary>
    /// 向前端广播一条消息（可在任意线程调用）。
    /// </summary>
    /// <param name="message">消息包，含事件名与负载。</param>
    public void Publish(HostMessage message)
    {
        CoreWebView2? core = _core;
        if (core is null)
        {
            // WebView2 尚未就绪（或已释放）时的推送直接丢弃：
            // 事件是"尽力而为"的通知，不做补发，避免为阶段 0/1 引入不必要的队列复杂度。
            return;
        }


        string json = BridgeJson.Serialize(message);

        if (_dispatcher.CheckAccess())
        {
            core.PostWebMessageAsJson(json);
        }
        else
        {
            _dispatcher.BeginInvoke(() => core.PostWebMessageAsJson(json));
        }
    }

    /// <summary>
    /// 从消息负载中取出强类型对象。
    /// </summary>
    /// <remarks>
    /// 前端发来的 payload 经反序列化后是 <see cref="JsonElement"/>，需二次反序列化才能拿到具体类型。
    /// </remarks>
    /// <param name="message">收到的宿主消息。</param>
    /// <returns>反序列化出的强类型对象；负载类型不匹配或为空时返回 <c>null</c>。</returns>
    public static T? PayloadAs<T>(HostMessage message)
        where T : class =>
        message.Payload is JsonElement element ? element.Deserialize<T>(BridgeJson.Api) : null;

    /// <summary>
    /// WebView2 消息回调：反序列化消息、附加拖拽文件路径后抛给 <see cref="MessageReceived"/>。
    /// </summary>
    /// <param name="sender">事件源。</param>
    /// <param name="e">消息事件参数，含 JSON 原文与附加对象。</param>
    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        HostMessage? message;
        try
        {
            message = BridgeJson.Deserialize<HostMessage>(e.WebMessageAsJson);
        }
        catch (JsonException ex)
        {
            StartupDiagnostics.Write($"[桥接] 收到无法解析的前端消息：{ex.Message}");
            return;
        }

        if (message is null || string.IsNullOrEmpty(message.Name))
        {
            return;
        }

        message.Files = ReadDroppedFilePaths(e);

        StartupDiagnostics.Write(
            message.Files.Count > 0
                ? $"[桥接] 前端 → {message.Name}（附带 {message.Files.Count} 个拖拽文件）"
                : $"[桥接] 前端 → {message.Name}");

        MessageReceived?.Invoke(this, message);
    }

    /// <summary>
    /// 从 <c>AdditionalObjects</c> 中取出拖拽文件的绝对路径。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 前端用 <c>chrome.webview.postMessageWithAdditionalObjects(envelope, files)</c> 传
    /// DOM <c>File</c> 对象；宿主侧对应 <see cref="CoreWebView2File"/>，
    /// <see cref="CoreWebView2File.Path"/> 即绝对路径（官方明示"可用它获取拖入 WebView2 的文件路径"）。
    /// </para>
    /// <para>
    /// 注意集合里可能有 <c>null</c>（前端传了 <c>null</c>/<c>undefined</c>），
    /// 故逐个判型再取；非文件对象一律忽略，不抛异常。
    /// </para>
    /// </remarks>
    /// <param name="e">消息事件参数，从 <c>AdditionalObjects</c> 取拖拽对象。</param>
    /// <returns>拖入的绝对路径列表；无文件或当前运行时读不到该属性时为空数组。</returns>
    private static IReadOnlyList<string> ReadDroppedFilePaths(CoreWebView2WebMessageReceivedEventArgs e)
    {
        IReadOnlyList<object>? additional;
        try
        {
            additional = e.AdditionalObjects;
        }
        catch (Exception ex)
        {
            // 老版本运行时可能不支持该属性；拖拽路径是增强能力，不该因此打断消息分发
            StartupDiagnostics.Write($"[桥接] 读取 AdditionalObjects 失败：{ex.Message}");
            return Array.Empty<string>();
        }

        if (additional is null || additional.Count == 0)
        {
            return Array.Empty<string>();
        }

        List<string> paths = [];
        for (int i = 0; i < additional.Count; i++)
        {
            if (additional[i] is CoreWebView2File file && !string.IsNullOrEmpty(file.Path))
            {
                paths.Add(file.Path);
            }
        }

        return paths;
    }
}
