// 【模块】Yuandl.Services/Http/ApiWebSocketManager.cs
// 【前端入口】经宿主桥接 NativeBridge.Http 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.WebSockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Yuandl.Services.Http;

namespace Yuandl.Services.Http;

/// <summary>
/// WebSocket 会话状态（一处真相，桥接方法只做薄转发）。
/// </summary>
internal sealed class ApiWebSocketState
{
    /// <summary>
    /// 会话 Id。
    /// </summary>
    public string SessionId { get; init; } = string.Empty;

    /// <summary>
    /// 是否已连接。
    /// </summary>
    public bool Connected { get; init; }

    /// <summary>
    /// 状态文案词条键（🔴 文案归前端，宿主只给 key）。
    /// </summary>
    public string MessageKey { get; init; } = string.Empty;

    /// <summary>
    /// 词条命名参数（无参数时为 null，序列化时忽略）。
    /// </summary>
    public object? MessageParams { get; init; }

    /// <summary>
    /// 连接中的目标地址。
    /// </summary>
    public string Url { get; init; } = string.Empty;

    /// <summary>
    /// 已发送消息条数。
    /// </summary>
    public int Sent { get; init; }

    /// <summary>
    /// 已接收消息条数。
    /// </summary>
    public int Received { get; init; }

    /// <summary>
    /// 协商出的子协议。
    /// </summary>
    public string? SubProtocol { get; init; }
}

/// <summary>
/// WebSocket 会话管理器 —— 长连接活在宿主进程里。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么不用浏览器原生 <c>WebSocket</c></b>（前端明明有）：
/// <list type="bullet">
///   <item>浏览器 <c>WebSocket</c> 构造函数<b>不能自定义请求头</b>（第 3 参只支持子协议），
///         而清单 ①.4 要求能带鉴权头/Query 连上去；</item>
///   <item>不能配代理、不能关证书校验 —— 内网 <c>wss</c> 自签名直接连不上；</item>
///   <item>拿不到底层握手响应头与真实错误原因（只有一个 1006）。</item>
/// </list>
/// 这三条与 HTTP 引擎是同一类理由：都是进程级网络栈能力。
/// </para>
/// <para>🔴 会话必须在页面卸载时经 <c>ApiWebSocketReset</c> 释放，否则长连接会漏。</para>
/// </remarks>
internal sealed class ApiWebSocketManager
{
    /// <summary>
    /// 会话表（键为会话 Id，线程安全）。
    /// </summary>
    private readonly ConcurrentDictionary<string, Session> _sessions = new(StringComparer.Ordinal);

    /// <summary>
    /// 事件回推通道（<c>apiclient.ws</c> 消息）。
    /// </summary>
    private readonly IBridgeEventPublisher _eventHub;

    /// <summary>
    /// 构造会话管理器。
    /// </summary>
    /// <remarks>
    /// 不做进程单例（与 <see cref="ApiHttpEngine.Shared"/> 不同）：HTTP 连接池是
    /// 进程级资源，天然该共享；而会话是**某个窗口的页面**开的，多窗口下单例会
    /// 让两个窗口共用一份会话表。故由 <c>NativeBridge</c> 按窗口各持一份。
    /// </remarks>
    /// <param name="eventHub">事件回推通道。</param>
    internal ApiWebSocketManager(IBridgeEventPublisher eventHub) => _eventHub = eventHub;

    /// <summary>
    /// 打开一个会话；立即返回，接通与否看 <c>apiclient.ws</c> 消息。
    /// </summary>
    /// <param name="url">目标地址（<c>ws://</c> / <c>wss://</c>）。</param>
    /// <param name="headers">握手请求头（多行 <c>名:值</c>，空行忽略）。</param>
    /// <param name="ignoreSslErrors">是否关闭证书校验。</param>
    /// <param name="proxyUrl">可选代理。</param>
    /// <returns>刚建好的会话快照（<c>MessageKey</c> 为「连接中」，实际结果走 <c>apiclient.ws</c> 事件）。</returns>
    public ApiWebSocketState Open(string url, IEnumerable<string> headers, bool ignoreSslErrors, string? proxyUrl)
    {
        string sessionId = Guid.NewGuid().ToString("N");
        var session = new Session(sessionId, url, _eventHub);
        _sessions[sessionId] = session;
        _ = session.RunAsync(headers, ignoreSslErrors, proxyUrl);
        return session.Snapshot("pages.apiClient.ws.connecting");
    }

    /// <summary>
    /// 发一条消息。
    /// </summary>
    /// <param name="sessionId">会话 Id。</param>
    /// <param name="payload">文本内容，或 Base64（<paramref name="isBinary"/> 为真时）。</param>
    /// <param name="isBinary">是否二进制帧。</param>
    /// <returns>写入成功返回 <see langword="true"/>；会话不存在、未连接或发送异常返回 <see langword="false"/>。</returns>
    public async Task<bool> SendAsync(string sessionId, string payload, bool isBinary)
    {
        if (!_sessions.TryGetValue(sessionId, out Session? session))
        {
            return false;
        }

        return await session.SendAsync(payload, isBinary).ConfigureAwait(false);
    }

    /// <summary>
    /// 主动关闭会话。
    /// </summary>
    /// <param name="sessionId">会话 Id。</param>
    /// <returns>会话存在并已关闭返回 <see langword="true"/>；Id 不存在返回 <see langword="false"/>。</returns>
    public async Task<bool> CloseAsync(string sessionId)
    {
        if (!_sessions.TryRemove(sessionId, out Session? session))
        {
            return false;
        }

        await session.CloseAsync().ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// 取会话快照；不存在时返回未连接的占位。
    /// </summary>
    /// <param name="sessionId">会话 Id。</param>
    /// <returns>会话快照；Id 不存在时返回 <c>Connected=false</c> 且 <c>MessageKey</c> 为「会话不存在」的占位。</returns>
    public ApiWebSocketState State(string sessionId) =>
        _sessions.TryGetValue(sessionId, out Session? session)
            ? session.Snapshot(session.Connected
                ? "pages.apiClient.ws.connected"
                : "pages.apiClient.ws.disconnected")
            : new ApiWebSocketState
            {
                SessionId = sessionId,
                MessageKey = "pages.apiClient.ws.sessionNotFound",
            };

    /// <summary>
    /// 释放全部会话（页面卸载 / 应用退出）。
    /// </summary>
    public async Task ResetAsync()
    {
        foreach (string key in _sessions.Keys.ToArray())
        {
            if (_sessions.TryRemove(key, out Session? session))
            {
                await session.CloseAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// 单个 WebSocket 会话。
    /// </summary>
    private sealed class Session
    {
        /// <summary>
        /// 会话 Id（GUID，无连字符）。
        /// </summary>
        private readonly string _id;

        /// <summary>
        /// 目标 WebSocket 地址。
        /// </summary>
        private readonly string _url;

        /// <summary>
        /// 事件回推通道。
        /// </summary>
        private readonly IBridgeEventPublisher _hub;

        /// <summary>
        /// 发送串行化信号量（<see cref="ClientWebSocket"/> 不允许并发发送）。
        /// </summary>
        private readonly SemaphoreSlim _sendGate = new(1, 1);

        /// <summary>
        /// 底层 WebSocket；未建立或已关闭时为 <c>null</c>。
        /// </summary>
        private ClientWebSocket? _socket;

        /// <summary>
        /// 已发送消息条数（原子读写）。
        /// </summary>
        private int _sent;

        /// <summary>
        /// 已接收消息条数（原子读写）。
        /// </summary>
        private int _received;

        /// <summary>
        /// 握手协商出的子协议；未协商时为 <c>null</c>。
        /// </summary>
        private string? _subProtocol;

        /// <summary>
        /// 构造一个会话（此时尚未发起连接）。
        /// </summary>
        /// <param name="id">会话 Id。</param>
        /// <param name="url">目标地址。</param>
        /// <param name="hub">事件回推通道。</param>
        internal Session(string id, string url, IBridgeEventPublisher hub)
        {
            _id = id;
            _url = url;
            _hub = hub;
        }

        /// <summary>
        /// 底层连接是否处于打开状态。
        /// </summary>
        internal bool Connected => _socket?.State == WebSocketState.Open;

        /// <summary>
        /// 建立连接并按帧接收消息；失败时回推 <c>error</c> 事件而不上抛。
        /// </summary>
        /// <param name="headers">握手请求头（每行 <c>名:值</c>）。</param>
        /// <param name="ignoreSslErrors">是否跳过证书校验。</param>
        /// <param name="proxyUrl">可选代理地址。</param>
        internal async Task RunAsync(IEnumerable<string> headers, bool ignoreSslErrors, string? proxyUrl)
        {
            try
            {
                var socket = new ClientWebSocket();
                foreach (string line in headers)
                {
                    int colon = line.IndexOf(':');
                    if (colon <= 0)
                    {
                        continue;
                    }

                    string name = line[..colon].Trim();
                    string value = line[(colon + 1)..].Trim();
                    if (name.Length == 0)
                    {
                        continue;
                    }

                    try
                    {
                        socket.Options.SetRequestHeader(name, value);
                    }
                    catch (ArgumentException)
                    {
                        // 受限头（Host / Connection / Upgrade…）由栈自身管理，跳过而非整体失败
                    }
                }

                if (ignoreSslErrors)
                {
                    socket.Options.RemoteCertificateValidationCallback = (_, _, _, _) => true;
                }

                if (!string.IsNullOrWhiteSpace(proxyUrl) &&
                    Uri.TryCreate(proxyUrl.Trim(), UriKind.Absolute, out Uri? proxy))
                {
                    socket.Options.Proxy = new WebProxy(proxy);
                }

                _socket = socket;

                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                await socket.ConnectAsync(new Uri(_url), cts.Token).ConfigureAwait(false);
                _subProtocol = socket.SubProtocol;

                Publish("open", text: null, extra: null, messageKey: "pages.apiClient.ws.connected");
                await ReceiveLoopAsync(socket).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                Publish("error", text: null, extra: null, messageKey: "pages.apiClient.ws.connectTimeout");
            }
            catch (Exception ex)
            {
                Publish("error", text: Describe(ex), extra: null);
            }
        }

        /// <summary>
        /// 接收循环：按帧拼接（一个消息可能跨多帧），逐条回推 <c>message</c> / <c>close</c> 事件。
        /// </summary>
        /// <param name="socket">已连接的 WebSocket。</param>
        private async Task ReceiveLoopAsync(ClientWebSocket socket)
        {
            byte[] buffer = new byte[16 * 1024];
            using var frame = new MemoryStream();

            try
            {
                while (socket.State == WebSocketState.Open)
                {
                    frame.SetLength(0);
                    WebSocketReceiveResult result;
                    do
                    {
                        result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None)
                            .ConfigureAwait(false);
                        if (result.MessageType == WebSocketMessageType.Close)
                        {
                            // 关闭原因的原文属数据，交给前端用词条模板套进去
                            string detail = string.IsNullOrEmpty(result.CloseStatusDescription)
                                ? result.CloseStatus?.ToString() ?? string.Empty
                                : result.CloseStatusDescription;
                            Publish(
                                "close",
                                text: null,
                                extra: null,
                                messageKey: "pages.apiClient.ws.peerClosed",
                                messageParams: new { detail });
                            return;
                        }

                        frame.Write(buffer, 0, result.Count);
                    }
                    while (!result.EndOfMessage);

                    Interlocked.Increment(ref _received);
                    byte[] payload = frame.ToArray();
                    bool binary = result.MessageType == WebSocketMessageType.Binary;

                    // 文本帧尽量按 UTF-8 呈现；二进制帧回 Base64 由前端决定怎么显示
                    string body = binary
                        ? Convert.ToBase64String(payload)
                        : Encoding.UTF8.GetString(payload);

                    Publish("message", text: body, extra: new
                    {
                        binary,
                        length = payload.Length,
                    });
                }
            }
            catch (OperationCanceledException)
            {
                // 主动关闭时 ReceiveAsync 被取消，正常路径
            }
            catch (WebSocketException ex)
            {
                // 异常原文属数据，交给前端用词条模板套进去
                Publish(
                    "close",
                    text: null,
                    extra: null,
                    messageKey: "pages.apiClient.ws.interrupted",
                    messageParams: new { detail = ex.Message });
            }
        }

        /// <summary>
        /// 发送一帧（单帧即整条消息）。
        /// </summary>
        /// <param name="payload">文本内容，或 Base64（<paramref name="isBinary"/> 为真时）。</param>
        /// <param name="isBinary">是否二进制帧。</param>
        /// <returns>发送成功返回 <see langword="true"/>；未连接或写入异常返回 <see langword="false"/>（异常同时回推 <c>error</c> 事件）。</returns>
        internal async Task<bool> SendAsync(string payload, bool isBinary)
        {
            ClientWebSocket? socket = _socket;
            if (socket is null || socket.State != WebSocketState.Open)
            {
                return false;
            }

            await _sendGate.WaitAsync().ConfigureAwait(false);
            try
            {
                byte[] bytes = isBinary ? Convert.FromBase64String(payload) : Encoding.UTF8.GetBytes(payload);
                await socket.SendAsync(
                    new ArraySegment<byte>(bytes),
                    isBinary ? WebSocketMessageType.Binary : WebSocketMessageType.Text,
                    endOfMessage: true,
                    CancellationToken.None).ConfigureAwait(false);
                Interlocked.Increment(ref _sent);
                return true;
            }
            catch (Exception ex)
            {
                Publish("error", text: Describe(ex), extra: null);
                return false;
            }
            finally
            {
                _sendGate.Release();
            }
        }

        /// <summary>
        /// 关闭连接：先发 Close 帧（最多等 5 秒），随后无条件 Abort + Dispose 并回推 <c>close</c> 事件。
        /// </summary>
        internal async Task CloseAsync()
        {
            ClientWebSocket? socket = _socket;
            if (socket is null)
            {
                return;
            }

            try
            {
                if (socket.State == WebSocketState.Open)
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "client close", cts.Token)
                        .ConfigureAwait(false);
                }
            }
            catch (Exception)
            {
                // 关闭失败无须上抛：下面统一 Abort + Dispose
            }
            finally
            {
                socket.Abort();
                socket.Dispose();
                _socket = null;
                Publish("close", text: null, extra: null, messageKey: "pages.apiClient.ws.closed");
            }
        }

        /// <summary>
        /// 取当前会话快照（供桥接方法直接回给前端）。
        /// </summary>
        /// <param name="messageKey">状态文案词条键，由调用方按上下文选择。</param>
        /// <returns>含会话 Id、连接态、地址、收发计数与子协议的快照。</returns>
        internal ApiWebSocketState Snapshot(string messageKey) => new()
        {
            SessionId = _id,
            Connected = Connected,
            MessageKey = messageKey,
            Url = _url,
            Sent = Volatile.Read(ref _sent),
            Received = Volatile.Read(ref _received),
            SubProtocol = _subProtocol,
        };

        /// <summary>
        /// 回推一条会话事件。
        /// </summary>
        /// <param name="kind">事件类型（open / message / close / error）。</param>
        /// <param name="text">数据文本（消息正文 / 异常原文）；界面文案走 messageKey。</param>
        /// <param name="extra">附加数据。</param>
        /// <param name="messageKey">界面文案词条键（文案归前端）。</param>
        /// <param name="messageParams">词条命名参数。</param>
        private void Publish(
            string kind,
            string? text,
            object? extra,
            string? messageKey = null,
            object? messageParams = null) =>
            _hub.Publish(HostMessageNames.ApiClientWs, new
            {
                sessionId = _id,
                kind,
                text,
                messageKey,
                messageParams,
                sent = Volatile.Read(ref _sent),
                received = Volatile.Read(ref _received),
                extra,
            });

        /// <summary>
        /// 取异常链最内层的消息文本（给前端做「原始错误」展示）。
        /// </summary>
        /// <param name="ex">原始异常。</param>
        /// <returns>最内层异常的 <see cref="Exception.Message"/>。</returns>
        private static string Describe(Exception ex)
        {
            Exception cursor = ex;
            while (cursor.InnerException is not null)
            {
                cursor = cursor.InnerException;
            }

            return cursor.Message;
        }
    }
}
