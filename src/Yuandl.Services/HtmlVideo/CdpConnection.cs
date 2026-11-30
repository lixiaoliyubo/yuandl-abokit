// 【模块】src/Yuandl.Services/HtmlVideo/CdpConnection.cs
// 【前端入口】无直接前端入口 —— 由 HtmlVideoSession 内部持有
// 【调用链】HtmlVideoSession → HeadlessBrowser（建连）→ 本文件收发 CDP 命令与事件
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace Yuandl.Services.HtmlVideo;

/// <summary>
/// 到单个 Chrome 调试目标的 CDP（Chrome DevTools Protocol）连接。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么自己写</b>：只需 <c>Page</c> 与 <c>Runtime</c> 两个域的四五条命令，
/// 引一个第三方 CDP 客户端库（PuppeteerSharp 会连带下载整个 Chromium）得不偿失。
/// </para>
/// <para>
/// 🔴 <b>并发模型</b>：<see cref="ClientWebSocket"/> 只保证「一个发 + 一个收」可并行，
/// 多个 <c>SendAsync</c> 同时调用会抛 <see cref="InvalidOperationException"/>，
/// 故发送侧串行化（<c>_sendGate</c>）。接收侧由单一循环独占。
/// </para>
/// <para>
/// 🔴 <b>为什么需要「不等响应的发送」</b>：<c>Page.screencastFrameAck</c> 在帧处理器里调用，
/// 而帧处理器运行在接收循环上 —— 若它也等响应，接收循环就再也读不到那个响应，直接死锁。
/// <see cref="SendWithoutResponse"/> 只发不等，响应回来时因查不到 pending 被安全丢弃。
/// </para>
/// </remarks>
internal sealed class CdpConnection : IAsyncDisposable
{
    /// <summary>
    /// 单条命令的默认超时（毫秒）。页面导航等慢命令由调用方另传令牌。
    /// </summary>
    private const int DefaultTimeoutMs = 30_000;

    /// <summary>
    /// 底层 WebSocket。
    /// </summary>
    private readonly ClientWebSocket _socket = new();

    /// <summary>
    /// 等待响应的命令表（键为自增 id）。
    /// </summary>
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonElement>> _pending = new();

    /// <summary>
    /// 串行化发送，避免并发 <c>SendAsync</c>。
    /// </summary>
    private readonly SemaphoreSlim _sendGate = new(1, 1);

    /// <summary>
    /// 自增命令 id。
    /// </summary>
    private long _nextId;

    /// <summary>
    /// 接收循环的取消源。
    /// </summary>
    private readonly CancellationTokenSource _receiveCts = new();

    /// <summary>
    /// 接收循环任务。
    /// </summary>
    private Task? _receiveLoop;

    /// <summary>
    /// 接收循环异常退出时的原因（供上层报错）。
    /// </summary>
    private string _fault = string.Empty;

    /// <summary>
    /// 收到 <c>Page.screencastFrame</c> 时的回调；参数为 (sessionId, jpeg 字节)。
    /// </summary>
    /// <remarks>
    /// 回调在**接收循环**上被 <c>await</c>，因此实现方必须快速返回或自行缓冲，
    /// 用它做背压：回调不返回，浏览器就收不到 ack，自然暂停推流。
    /// <c>sessionId</c> 必须原样回传给 <c>Page.screencastFrameAck</c>（协议要求整数）。
    /// </remarks>
    public Func<long, byte[], Task>? FrameHandler { get; set; }

    /// <summary>
    /// 连接是否仍然可用。
    /// </summary>
    public bool IsOpen => _socket.State == WebSocketState.Open && _fault.Length == 0;

    /// <summary>
    /// 连接到指定的 CDP WebSocket 地址并启动接收循环。
    /// </summary>
    /// <param name="webSocketDebuggerUrl">目标页的 <c>webSocketDebuggerUrl</c>（ws:// 开头）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>已连接且接收循环已启动的实例。</returns>
    public static async Task<CdpConnection> ConnectAsync(string webSocketDebuggerUrl, CancellationToken cancellationToken)
    {
        var connection = new CdpConnection();
        await connection._socket.ConnectAsync(new Uri(webSocketDebuggerUrl), cancellationToken).ConfigureAwait(false);
        connection._receiveLoop = Task.Run(() => connection.ReceiveLoopAsync(connection._receiveCts.Token), CancellationToken.None);
        return connection;
    }

    /// <summary>
    /// 发送命令并等待匹配 id 的响应。
    /// </summary>
    /// <param name="method">CDP 方法名，如 <c>Page.navigate</c>。</param>
    /// <param name="parameters">参数字典；无参时传 <see langword="null"/>。</param>
    /// <param name="cancellationToken">取消令牌；同时受默认超时约束。</param>
    /// <returns>响应的 <c>result</c> 节点；协议层报错时返回含 <c>error</c> 的原始节点。</returns>
    public async Task<JsonElement> SendAsync(string method, object? parameters, CancellationToken cancellationToken)
    {
        long id = Interlocked.Increment(ref _nextId);
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;

        try
        {
            await SendRawAsync(id, method, parameters, cancellationToken).ConfigureAwait(false);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(DefaultTimeoutMs);
            using (timeout.Token.Register(() => tcs.TrySetCanceled(timeout.Token)))
            {
                return await tcs.Task.ConfigureAwait(false);
            }
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    /// <summary>
    /// 发送命令但不等响应，用于在接收循环内部发 ack。
    /// </summary>
    /// <param name="method">CDP 方法名，如 <c>Page.screencastFrameAck</c>。</param>
    /// <param name="parameters">参数字典。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>发送完成的任务（不保证浏览器已处理）。</returns>
    public Task SendWithoutResponse(string method, object? parameters, CancellationToken cancellationToken)
    {
        long id = Interlocked.Increment(ref _nextId);
        return SendRawAsync(id, method, parameters, cancellationToken);
    }

    /// <summary>
    /// 在页面上下文执行一段 JavaScript 并取回返回值。
    /// </summary>
    /// <remarks>
    /// 🔴 <c>Runtime.evaluate</c> 的响应是双层包裹：
    /// <c>{ id, result: { result: { type, value }, exceptionDetails? } }</c> ——
    /// 外层 <c>result</c> 是命令结果节点，内层 <c>result</c> 才是表达式求值本身。
    /// 少剥一层会永远拿到 <see langword="null"/>（所有依赖返回值的判定都会静默失效）。
    /// </remarks>
    /// <param name="expression">要执行的表达式（可含 IIFE）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>表达式的 JSON 值；执行抛异常时返回 <see langword="null"/>。</returns>
    public async Task<JsonElement?> EvaluateAsync(string expression, CancellationToken cancellationToken)
    {
        (JsonElement? value, _) = await EvaluateWithDetailAsync(expression, cancellationToken).ConfigureAwait(false);
        return value;
    }

    /// <summary>
    /// 在页面上下文执行一段 JavaScript，同时取回返回值与异常详情。
    /// </summary>
    /// <param name="expression">要执行的表达式（可含 IIFE）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>值与错误：表达式抛异常时 <c>Error</c> 为异常详情片段（截断到 200 字符）；
    /// 成功时 <c>Error</c> 为 <see langword="null"/>；无法解析响应时值为空且错误为空。</returns>
    public async Task<(JsonElement? Value, string? Error)> EvaluateWithDetailAsync(
        string expression, CancellationToken cancellationToken)
    {
        JsonElement response = await SendAsync(
            "Runtime.evaluate",
            new { expression, returnByValue = true, awaitPromise = true },
            cancellationToken).ConfigureAwait(false);

        if (!response.TryGetProperty("result", out JsonElement result))
        {
            return (null, null);
        }

        if (result.TryGetProperty("exceptionDetails", out JsonElement exceptionDetails))
        {
            string text = exceptionDetails.ToString();
            return (null, text.Length > 200 ? text[..200] : text);
        }

        if (!result.TryGetProperty("result", out JsonElement inner) ||
            !inner.TryGetProperty("value", out JsonElement value))
        {
            return (null, null);
        }

        return (value, null);
    }

    /// <summary>
    /// 关闭连接并结束接收循环。
    /// </summary>
    /// <returns>释放完成的任务。</returns>
    public async ValueTask DisposeAsync()
    {
        try
        {
            _receiveCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 已释放，忽略
        }

        if (_socket.State == WebSocketState.Open)
        {
            try
            {
                using var closeCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", closeCts.Token).ConfigureAwait(false);
            }
            catch
            {
                // 关闭阶段的异常没有处理价值
            }
        }

        if (_receiveLoop is not null)
        {
            try
            {
                await _receiveLoop.ConfigureAwait(false);
            }
            catch
            {
                // 接收循环被取消属正常收尾
            }
        }

        _socket.Dispose();
        _receiveCts.Dispose();
        _sendGate.Dispose();
    }

    /// <summary>
    /// 按 CDP 信封格式序列化并发送一条命令。
    /// </summary>
    /// <param name="id">命令 id。</param>
    /// <param name="method">CDP 方法名。</param>
    /// <param name="parameters">参数字典，可为空。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>发送完成的任务。</returns>
    private async Task SendRawAsync(long id, string method, object? parameters, CancellationToken cancellationToken)
    {
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            id,
            method,
            @params = parameters ?? new { },
        });

        await _sendGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _socket.SendAsync(payload, WebSocketMessageType.Text, true, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _sendGate.Release();
        }
    }

    /// <summary>
    /// 单一接收循环：拼装分片消息、分发响应与事件。
    /// </summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>循环结束的任务。</returns>
    private async Task ReceiveLoopAsync(CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[64 * 1024];
        using var accumulator = new MemoryStream();

        try
        {
            while (!cancellationToken.IsCancellationRequested && _socket.State == WebSocketState.Open)
            {
                accumulator.SetLength(0);

                WebSocketReceiveResult result;
                do
                {
                    result = await _socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        return;
                    }

                    accumulator.Write(buffer, 0, result.Count);
                }
                while (!result.EndOfMessage);

                await DispatchAsync(accumulator.ToArray(), cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // 正常收尾
        }
        catch (Exception ex)
        {
            _fault = ex.Message;
            AppLog.Warn($"[HtmlVideo] CDP 接收循环异常退出：{ex.Message}");
        }
    }

    /// <summary>
    /// 分发一条完整消息：带 <c>id</c> 的完成等待项，带 <c>method</c> 的走事件处理。
    /// </summary>
    /// <param name="utf8">完整消息的 UTF-8 字节。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>处理完成的任务。</returns>
    private async Task DispatchAsync(byte[] utf8, CancellationToken cancellationToken)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(utf8);
        }
        catch (JsonException)
        {
            return;
        }

        using (document)
        {
            JsonElement root = document.RootElement;

            if (root.TryGetProperty("id", out JsonElement idElement) &&
                idElement.TryGetInt64(out long id) &&
                _pending.TryGetValue(id, out TaskCompletionSource<JsonElement>? tcs))
            {
                tcs.TrySetResult(root.Clone());
                return;
            }

            if (!root.TryGetProperty("method", out JsonElement methodElement))
            {
                return;
            }

            string? method = methodElement.GetString();
            if (method != "Page.screencastFrame" || FrameHandler is null)
            {
                return;
            }

            JsonElement parameters = root.GetProperty("params");
            long sessionId = parameters.TryGetProperty("sessionId", out JsonElement sessionElement)
                ? sessionElement.GetInt64()
                : 0L;
            byte[] jpeg = Convert.FromBase64String(parameters.GetProperty("data").GetString() ?? string.Empty);

            await FrameHandler(sessionId, jpeg).ConfigureAwait(false);
        }
    }
}
