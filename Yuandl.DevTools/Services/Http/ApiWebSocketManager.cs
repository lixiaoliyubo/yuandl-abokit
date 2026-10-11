using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.WebSockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Yuandl.DevTools.Bridge;

namespace Yuandl.DevTools.Services.Http;

/// <summary>
/// WebSocket 会话状态（一处真相，桥接方法只做薄转发）。
/// </summary>
internal sealed class ApiWebSocketState
{
    /// <summary>会话 Id。</summary>
    public string SessionId { get; init; } = string.Empty;

    /// <summary>是否已连接。</summary>
    public bool Connected { get; init; }

    /// <summary>状态文案（给界面直接显示）。</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>连接中的目标地址。</summary>
    public string Url { get; init; } = string.Empty;

    /// <summary>已发送消息条数。</summary>
    public int Sent { get; init; }

    /// <summary>已接收消息条数。</summary>
    public int Received { get; init; }

    /// <summary>协商出的子协议。</summary>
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
/// <para>
/// <b>与旧实现的关系</b>：旧版 <c>SocketPage</c> 是裸 TCP（<c>TcpListener</c> + 自定义心跳）。
/// 本会话是其「WebSocket 语义」的对应物，但换成了标准协议栈，
/// 因为清单要的是浏览器调试器那种"消息流"体验，而不是裸字节。
/// </para>
/// <para>🔴 会话必须在页面卸载时经 <c>ApiWebSocketReset</c> 释放，否则长连接会漏。</para>
/// </remarks>
internal sealed class ApiWebSocketManager
{
    private readonly ConcurrentDictionary<string, Session> _sessions = new(StringComparer.Ordinal);
    private readonly HostEventHub _eventHub;

    /// <summary>
    /// 构造会话管理器。
    /// </summary>
    /// <remarks>
    /// 不做进程单例（与 <see cref="ApiHttpEngine.Shared"/> 不同）：HTTP 连接池是
    /// 进程级资源，天然该共享；而会话是**某个窗口的页面**开的，多窗口下单例会
    /// 让两个窗口共用一份会话表。故由 <c>NativeBridge</c> 按窗口各持一份。
    /// </remarks>
    /// <param name="eventHub">事件回推通道。</param>
    internal ApiWebSocketManager(HostEventHub eventHub) => _eventHub = eventHub;

    /// <summary>打开一个会话；立即返回，接通与否看 <c>apiclient.ws</c> 消息。</summary>
    /// <param name="url">目标地址（<c>ws://</c> / <c>wss://</c>）。</param>
    /// <param name="headers">握手请求头（多行 <c>名:值</c>，空行忽略）。</param>
    /// <param name="ignoreSslErrors">是否关闭证书校验。</param>
    /// <param name="proxyUrl">可选代理。</param>
    public ApiWebSocketState Open(string url, IEnumerable<string> headers, bool ignoreSslErrors, string? proxyUrl)
    {
        string sessionId = Guid.NewGuid().ToString("N");
        var session = new Session(sessionId, url, _eventHub);
        _sessions[sessionId] = session;
        _ = session.RunAsync(headers, ignoreSslErrors, proxyUrl);
        return session.Snapshot("连接中…");
    }

    /// <summary>发一条消息。</summary>
    /// <param name="sessionId">会话 Id。</param>
    /// <param name="payload">文本内容，或 Base64（<paramref name="isBinary"/> 为真时）。</param>
    /// <param name="isBinary">是否二进制帧。</param>
    public async Task<bool> SendAsync(string sessionId, string payload, bool isBinary)
    {
        if (!_sessions.TryGetValue(sessionId, out Session? session))
        {
            return false;
        }

        return await session.SendAsync(payload, isBinary).ConfigureAwait(false);
    }

    /// <summary>主动关闭会话。</summary>
    /// <param name="sessionId">会话 Id。</param>
    public async Task<bool> CloseAsync(string sessionId)
    {
        if (!_sessions.TryRemove(sessionId, out Session? session))
        {
            return false;
        }

        await session.CloseAsync().ConfigureAwait(false);
        return true;
    }

    /// <summary>取会话快照；不存在时返回未连接的占位。</summary>
    /// <param name="sessionId">会话 Id。</param>
    public ApiWebSocketState State(string sessionId) =>
        _sessions.TryGetValue(sessionId, out Session? session)
            ? session.Snapshot(session.Connected ? "已连接" : "未连接")
            : new ApiWebSocketState { SessionId = sessionId, Text = "会话不存在" };

    /// <summary>释放全部会话（页面卸载 / 应用退出）。</summary>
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

    /// <summary>单个 WebSocket 会话。</summary>
    private sealed class Session
    {
        private readonly string _id;
        private readonly string _url;
        private readonly HostEventHub _hub;
        private readonly SemaphoreSlim _sendGate = new(1, 1);
        private ClientWebSocket? _socket;
        private int _sent;
        private int _received;
        private string? _subProtocol;

        internal Session(string id, string url, HostEventHub hub)
        {
            _id = id;
            _url = url;
            _hub = hub;
        }

        internal bool Connected => _socket?.State == WebSocketState.Open;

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

                Publish("open", text: "已连接", extra: null);
                await ReceiveLoopAsync(socket).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                Publish("error", text: "连接超时（30 秒）", extra: null);
            }
            catch (Exception ex)
            {
                Publish("error", text: Describe(ex), extra: null);
            }
        }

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
                            Publish("close",
                                text: $"对端关闭：{(string.IsNullOrEmpty(result.CloseStatusDescription) ? result.CloseStatus?.ToString() : result.CloseStatusDescription)}",
                                extra: null);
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
                Publish("close", text: $"连接中断：{ex.Message}", extra: null);
            }
        }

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
                Publish("close", text: "已断开", extra: null);
            }
        }

        internal ApiWebSocketState Snapshot(string text) => new()
        {
            SessionId = _id,
            Connected = Connected,
            Text = text,
            Url = _url,
            Sent = Volatile.Read(ref _sent),
            Received = Volatile.Read(ref _received),
            SubProtocol = _subProtocol,
        };

        private void Publish(string kind, string text, object? extra) =>
            _hub.Publish(HostMessageNames.ApiClientWs, new
            {
                sessionId = _id,
                kind,
                text,
                sent = Volatile.Read(ref _sent),
                received = Volatile.Read(ref _received),
                extra,
            });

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
