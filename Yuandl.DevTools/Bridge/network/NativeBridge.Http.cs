// 【宿主桥接】Yuandl.DevTools/Bridge/network/NativeBridge.Http.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.Collections.Concurrent;
using Yuandl.Services.Http;
using Yuandl.DevTools.Web;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— API 客户端（Postman / Bruno 式工具）的网络执行面。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么整块网络能力都在宿主</b>：页面源是 <c>https://app.yuandl/</c>，前端
/// <c>fetch</c> 任意第三方接口会被同源策略（CORS）拦死；而代理、关闭证书校验、
/// 客户端证书、读原始响应字节、精确 TTFB 全是进程级网络栈能力，浏览器一概不暴露。
/// 详见 <see cref="ApiHttpEngine"/> 的类注释。
/// </para>
/// <para>
/// <b>为什么 HTTP 发送走「先回 taskId、结果经消息通道回推」</b>：与清理 / Ping /
/// 文件搜索 / 数据库同步等页同一约定。两条硬理由：
/// <list type="number">
///   <item>清单要求超时可配到分钟级，同步等待会长时间占住一次跨 COM 调用；</item>
///   <item>需要「停止」按钮 —— 同步调用没有取消入口。</item>
/// </list>
/// </para>
/// <para>
/// <b>WebSocket 为什么不走 taskId</b>：它是长连接，本来就没有"一次调用返回一个结果"
/// 的语义，连接/断开/收消息全程经 <see cref="HostMessageNames.ApiClientWs"/> 回推。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 在飞的 HTTP 请求（任务 Id → 取消源）。
    /// </summary>
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _apiRequests = new(StringComparer.Ordinal);

    private ApiWebSocketManager? _apiWebSockets;

    /// <summary>
    /// 每窗口一份的 WebSocket 会话表（理由见 <see cref="ApiWebSocketManager"/> 的构造注释）。
    /// </summary>
    private ApiWebSocketManager ApiWebSockets => _apiWebSockets ??= new ApiWebSocketManager(_eventHub);

    /// <summary>
    /// 发起一次 REST / GraphQL / SOAP 请求。
    /// </summary>
    /// <remarks>
    /// 立即返回 <c>{ taskId }</c>；结果（含网络层失败）经
    /// <see cref="HostMessageNames.ApiClientResponse"/> 回推。
    /// </remarks>
    /// <param name="json">请求包 JSON（见 <see cref="ApiSendRequest"/>）。</param>
    /// <returns>JSON 文本：成功为 <c>{ taskId }</c>；请求包无法解析时为失败回复。</returns>
    public Task<string> ApiHttpSend(string json)
    {
        ApiSendRequest? request = BridgeJson.Deserialize<ApiSendRequest>(json);
        if (request is null)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidPayload", string.Empty, "pages.host.errors.InvalidPayload"));
        }

        string taskId = Guid.NewGuid().ToString("N");
        var cts = new CancellationTokenSource();
        _apiRequests[taskId] = cts;
        _ = RunApiHttpAsync(taskId, request, cts);
        return Task.FromResult(BridgeResult.OkJson(new { taskId }));
    }

    /// <summary>
    /// 取消一次在飞请求（「停止」按钮）。
    /// </summary>
    /// <remarks>
    /// 取消后**仍会**回推一条 <c>apiclient.response</c>（<c>errorCode = Canceled</c>），
    /// 前端无须自己造"已取消"状态 —— 否则"取消"和"网络断了"两条路会在界面上分叉。
    /// </remarks>
    /// <param name="taskId">请求任务 Id。</param>
    /// <returns>JSON 文本 <c>{ canceled }</c>：<c>false</c> 表示请求已结束或 Id 不存在。</returns>
    public Task<string> ApiHttpCancel(string taskId)
    {
        if (string.IsNullOrWhiteSpace(taskId) || !_apiRequests.TryGetValue(taskId, out CancellationTokenSource? cts))
        {
            return Task.FromResult(BridgeResult.OkJson(new { canceled = false }));
        }

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 请求恰好在同一瞬间自然结束，取消本身已无意义
        }

        return Task.FromResult(BridgeResult.OkJson(new { canceled = true }));
    }

    /// <summary>
    /// 打开一个 WebSocket 会话。
    /// </summary>
    /// <param name="url">目标地址（<c>ws://</c> / <c>wss://</c>）。</param>
    /// <param name="headersJson">握手请求头 JSON 字符串数组，每项形如 <c>名:值</c>。</param>
    /// <param name="ignoreSslErrors">是否关闭证书校验（传 <c>"true"</c> / <c>"false"</c>）。</param>
    /// <param name="proxyUrl">可选代理地址。</param>
    /// <returns>JSON 文本：成功为会话对象（含会话 Id）；地址为空或连接异常时为失败回复。</returns>
    public Task<string> ApiWsOpen(string url, string headersJson, string ignoreSslErrors, string proxyUrl)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidUrl", string.Empty, "pages.host.errors.InvalidUrl"));
        }

        List<string> headers = BridgeJson.Deserialize<List<string>>(headersJson) ?? [];
        return Guard(() => BridgeResult.OkJson(
            ApiWebSockets.Open(url, headers, ParseBool(ignoreSslErrors), proxyUrl)));
    }

    /// <summary>
    /// 发送一条 WebSocket 消息。
    /// </summary>
    /// <param name="sessionId">会话 Id。</param>
    /// <param name="payload">文本内容；<paramref name="isBinary"/> 为 <c>"true"</c> 时是 Base64。</param>
    /// <param name="isBinary">是否二进制帧（传 <c>"true"</c> / <c>"false"</c>）。</param>
    /// <returns>JSON 文本 <c>{ sent }</c>；<c>false</c> 表示会话已关闭或发送失败。</returns>
    public async Task<string> ApiWsSend(string sessionId, string payload, string isBinary)
    {
        bool sent = await ApiWebSockets.SendAsync(sessionId, payload, ParseBool(isBinary)).ConfigureAwait(false);
        return BridgeResult.OkJson(new { sent });
    }

    /// <summary>
    /// 主动关闭一个 WebSocket 会话。
    /// </summary>
    /// <param name="sessionId">会话 Id。</param>
    /// <returns>JSON 文本 <c>{ closed }</c>；<c>false</c> 表示会话不存在或已关闭。</returns>
    public async Task<string> ApiWsClose(string sessionId)
    {
        bool closed = await ApiWebSockets.CloseAsync(sessionId).ConfigureAwait(false);
        return BridgeResult.OkJson(new { closed });
    }

    /// <summary>
    /// 取一个 WebSocket 会话的状态快照（重挂页面时对齐界面）。
    /// </summary>
    /// <param name="sessionId">会话 Id。</param>
    /// <returns>JSON 文本：会话状态对象（连接状态、消息计数等）；异常时转为失败回复。</returns>
    public Task<string> ApiWsState(string sessionId) =>
        Guard(() => BridgeResult.OkJson(ApiWebSockets.State(sessionId)));

    /// <summary>
    /// 释放本窗口全部 API 客户端资源（页面卸载 / 窗口关闭）。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>必须调</b>：在飞请求不取消会一直占着连接，WebSocket 不关会长连接漏到进程退出。
    /// </remarks>
    /// <returns>JSON 文本 <c>{ canceled }</c>，值为被取消的在飞请求数。</returns>
    public async Task<string> ApiClientReset()
    {
        int canceled = 0;
        foreach (string key in _apiRequests.Keys.ToArray())
        {
            if (_apiRequests.TryRemove(key, out CancellationTokenSource? cts))
            {
                try
                {
                    cts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // 已自然结束
                }

                canceled++;
            }
        }

        if (_apiWebSockets is not null)
        {
            await _apiWebSockets.ResetAsync().ConfigureAwait(false);
        }

        return BridgeResult.OkJson(new { canceled });
    }

    /// <summary>
    /// 执行请求并在结束时经消息通道回推结果（含网络层失败与取消）。
    /// </summary>
    /// <param name="taskId">任务 Id。</param>
    /// <param name="request">请求包。</param>
    /// <param name="cts">取消源（本方法负责释放）。</param>
    private async Task RunApiHttpAsync(string taskId, ApiSendRequest request, CancellationTokenSource cts)
    {
        ApiHttpResult result;
        try
        {
            result = await ApiHttpEngine.Shared.SendAsync(request, cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // 引擎已把所有预期失败转成结果对象；走到这里说明是引擎自身的 bug，
            // 也不能让异常逃出后台任务（会变成未观察的任务异常）
            result = new ApiHttpResult
            {
                Ok = false,
                ErrorCode = "EngineError",
                ErrorMessage = string.Empty,
                ErrorMessageKey = "pages.apiClientResponse.err.engine",
                ErrorMessageParams = new { detail = ex.Message },
            };
            StartupDiagnostics.Write($"[HTTP] {taskId} 引擎异常：{ex}");
        }
        finally
        {
            _apiRequests.TryRemove(taskId, out _);
            cts.Dispose();
        }

        _eventHub.Publish(HostMessageNames.ApiClientResponse, new
        {
            taskId,
            response = result,
        });
    }

    /// <summary>
    /// 解析前端传来的布尔字符串（桥接参数只支持字符串）。
    /// </summary>
    /// <param name="value"><c>"true"</c> / <c>"false"</c>。</param>
    /// <returns>忽略大小写与首尾空白后等于 <c>"true"</c> 时为 <c>true</c>；<c>null</c> 为 <c>false</c>。</returns>
    private static bool ParseBool(string? value) =>
        string.Equals(value?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
}
