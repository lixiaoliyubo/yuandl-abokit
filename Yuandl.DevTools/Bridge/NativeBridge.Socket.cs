using Yuandl.DevTools.Services.Network;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象——TCP Socket 调试（Socket 调试页）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么全在 C# 侧</b>：浏览器安全模型不允许页面开监听端口/建裸 TCP 连接
/// （WebSocket 只能连、且带 HTTP 握手，无法做 TCP 调试）。这属**系统边界**能力，
/// 按搬运判据必须留在宿主（同 ping / 文件搜索）。
/// </para>
/// <para>
/// <b>会话状态留在宿主侧</b>：<see cref="TcpDebugServer"/> / <see cref="TcpDebugClient"/>
/// 持有 socket 与定时器，无法跨 COM 序列化，故前端只持有开关与日志副本，
/// 每次操作都回宿主取真状态（与垃圾清理、优化页同一模式）。
/// </para>
/// <para>
/// <b>旧版「独立客户端窗口」的处置</b>：旧工程点「启动客户端」会弹一个 WPF 子窗口
/// （<c>Controls/SocketClient.xaml</c>），子窗口与页面共享同一个 ViewModel，可开多个。
/// 新架构下窗口归原生壳、内容归 Vue，为不破坏「外壳归原生、内容归 Vue」的红线，
/// 改为**同页内的客户端面板**（服务端/客户端左右分区，可各自独立启停），
/// 因此 <c>SocketClient*</c> 这一组方法支持被多次调用（重复调用即重连，与旧版再开一个窗口等价）。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    private readonly object _socketGate = new();

    private TcpDebugServer? _socketServer;
    private TcpDebugClient? _socketClient;

    // ---------------------------------------------------------------------
    // 服务端
    // ---------------------------------------------------------------------

    /// <summary>
    /// 开启 TCP 监听（转录旧版 <c>SocketPage.StartBtn_Click</c> 的启动分支）。
    /// </summary>
    /// <param name="ip">监听 IP；空则 127.0.0.1。</param>
    /// <param name="port">端口（十进制字符串）；<c>0</c> 或无法解析时回落 <c>902</c>。</param>
    /// <param name="echoAppendTerminator">
    /// 回显是否补 <c>\r\n</c>。<c>"false"</c> = 复现旧版行为（不补，同款对端收不到回显）；
    /// 其余任何值（含空串）= 默认修正为补终止符。
    /// </param>
    public Task<string> SocketServerStart(string ip, string port, string echoAppendTerminator)
    {
        bool appendTerminator = !string.Equals(
            echoAppendTerminator, "false", StringComparison.OrdinalIgnoreCase);

        lock (_socketGate)
        {
            if (_socketServer?.IsRunning == true)
            {
                return Task.FromResult(BridgeResult.FailJson("AlreadyRunning", "服务已在监听中"));
            }

            _socketServer?.Dispose();
            _socketServer = new TcpDebugServer(
                entry => PublishSocketLog("server", entry),
                clients => _eventHub.Publish(HostMessageNames.SocketServerClients, new
                {
                    clients = clients.Select(c => new { connId = c.ConnId, ip = c.Ip, port = c.Port }),
                }),
                appendTerminator);

            TcpOperationResult result = _socketServer.Start(ip, LegacyInput.ToInt32(port));

            if (!result.Ok)
            {
                PublishSocketServerState(running: false, text: "开始监听");
                return Task.FromResult(BridgeResult.FailJson(result.Code, result.Message));
            }

            string address = _socketServer.Address;
            int actualPort = _socketServer.Port;
            PublishSocketServerState(running: true, text: "停止监听");

            return Task.FromResult(BridgeResult.OkJson(new
            {
                running = true,
                text = "停止监听",
                address,
                port = actualPort,
            }));
        }
    }

    /// <summary>停止监听并断开全部连接（转录旧版 <c>StopAsync()</c>）。</summary>
    public async Task<string> SocketServerStop()
    {
        TcpDebugServer? server;
        lock (_socketGate)
        {
            server = _socketServer;
        }

        if (server is null)
        {
            PublishSocketServerState(running: false, text: "开始监听");
            return BridgeResult.OkJson(new { running = false, text = "开始监听" });
        }

        TcpOperationResult result = await server.StopAsync().ConfigureAwait(false);
        PublishSocketServerState(running: false, text: "开始监听");

        return result.Ok
            ? BridgeResult.OkJson(new { running = false, text = "开始监听" })
            : BridgeResult.FailJson(result.Code, result.Message);
    }

    /// <summary>取当前监听状态（供页面挂载时对齐）。</summary>
    public Task<string> SocketServerState()
    {
        lock (_socketGate)
        {
            bool running = _socketServer?.IsRunning == true;
            return Task.FromResult(BridgeResult.OkJson(new
            {
                running,
                text = running ? "停止监听" : "开始监听",
                address = _socketServer?.Address ?? string.Empty,
                port = _socketServer?.Port ?? 0,
            }));
        }
    }

    /// <summary>取当前已连接客户端列表。</summary>
    public Task<string> SocketServerClients()
    {
        lock (_socketGate)
        {
            IReadOnlyList<TcpConnectionInfo> clients =
                _socketServer?.GetClients() ?? Array.Empty<TcpConnectionInfo>();

            return Task.FromResult(BridgeResult.OkJson(new
            {
                clients = clients.Select(c => new { connId = c.ConnId, ip = c.Ip, port = c.Port }),
            }));
        }
    }

    /// <summary>向全部已连接客户端广播一条文本（转录旧版 <c>SendBtn_Click</c>）。</summary>
    /// <param name="message">要广播的文本；空串按旧版报错。</param>
    public Task<string> SocketServerSend(string message)
    {
        TcpDebugServer? server;
        lock (_socketGate)
        {
            server = _socketServer;
        }

        if (server is null || !server.IsRunning)
        {
            return Task.FromResult(BridgeResult.FailJson("NotRunning", "请先开启监听"));
        }

        TcpOperationResult result = server.Broadcast(message);
        return Task.FromResult(result.Ok
            ? BridgeResult.OkJson(new { sent = true })
            : BridgeResult.FailJson(result.Code, result.Message));
    }

    // ---------------------------------------------------------------------
    // 客户端
    // ---------------------------------------------------------------------

    /// <summary>
    /// 开始连接（转录旧版 <c>Controls/SocketClient</c> 的启动分支）。
    /// </summary>
    /// <param name="ip">服务端 IP。</param>
    /// <param name="port">服务端端口（十进制字符串）；<c>0</c> 或无法解析时回落 <c>902</c>。</param>
    /// <param name="heartbeat">心跳包内容（空 = 不发心跳，与旧版一致）。</param>
    /// <param name="legacyQuotedSend">
    /// 是否复现旧版「发送内容加 JSON 引号」怪癖；<c>"true"</c> 才启用。
    /// </param>
    /// <remarks>
    /// 旧版是**异步连接**（<c>Async = true</c>），此方法不等待连接完成：
    /// 立即返回「断开连接」态，连接结果经 <c>socket.client.state</c> 与日志回推。
    /// </remarks>
    public async Task<string> SocketClientStart(
        string ip, string port, string heartbeat, string legacyQuotedSend)
    {
        bool legacyQuoted = bool.TryParse(legacyQuotedSend, out bool quoted) && quoted;

        TcpDebugClient client;

        lock (_socketGate)
        {
            if (_socketClient?.IsConnected == true)
            {
                return BridgeResult.OkJson(new { on = true, text = "断开连接", connected = true });
            }

            _socketClient?.Dispose();
            client = new TcpDebugClient(
                entry => PublishSocketLog("client", entry),
                state => _eventHub.Publish(HostMessageNames.SocketClientState, new
                {
                    on = state.On,
                    text = state.Text,
                    connected = state.Connected,
                    connId = state.ConnId,
                }),
                legacyQuoted);

            _socketClient = client;
        }

        client.SetHeartbeat(heartbeat);
        TcpOperationResult result = await client.StartAsync(ip, LegacyInput.ToInt32(port)).ConfigureAwait(false);

        return result.Ok
            ? BridgeResult.OkJson(new { on = true, text = "断开连接", connected = false })
            : BridgeResult.FailJson(result.Code, result.Message);
    }

    /// <summary>断开连接（转录旧版 <c>StopClient</c>；差异：主动断开不再自动重连）。</summary>
    public async Task<string> SocketClientStop()
    {
        TcpDebugClient? client;
        lock (_socketGate)
        {
            client = _socketClient;
        }

        if (client is not null)
        {
            await client.StopAsync().ConfigureAwait(false);
        }

        return BridgeResult.OkJson(new { on = false, text = "开始连接", connected = false });
    }

    /// <summary>取客户端当前状态（供页面挂载时对齐）。</summary>
    public Task<string> SocketClientState()
    {
        lock (_socketGate)
        {
            bool connected = _socketClient?.IsConnected == true;
            return Task.FromResult(BridgeResult.OkJson(new
            {
                on = connected,
                text = connected ? "断开连接" : "开始连接",
                connected,
            }));
        }
    }

    /// <summary>客户端发送一条文本（转录旧版 <c>SendBtn_Click</c> → <c>WriteMsg</c>）。</summary>
    /// <param name="message">要发送的文本。</param>
    /// <param name="legacyQuoted">
    /// 本次发送是否复现旧版「加 JSON 引号」怪癖。<c>"true"</c> 才加引号。
    /// </param>
    public Task<string> SocketClientSend(string message, string legacyQuoted)
    {
        TcpDebugClient? client;
        lock (_socketGate)
        {
            client = _socketClient;
        }

        if (client is null)
        {
            // 旧版此处会直接抛（server 为 null），新实现按结果模式回报
            return Task.FromResult(BridgeResult.FailJson("NotStarted", "请先开始连接"));
        }

        bool quoted = bool.TryParse(legacyQuoted, out bool parsed) && parsed;
        TcpOperationResult result = client.Send(message, quoted);
        return Task.FromResult(result.Ok
            ? BridgeResult.OkJson(new { sent = true })
            : BridgeResult.FailJson(result.Code, result.Message));
    }

    /// <summary>更新心跳包内容（对应旧版页面上那个绑定到 <c>ViewModel.Heartbeat</c> 的输入框）。</summary>
    public Task<string> SocketClientSetHeartbeat(string heartbeat)
    {
        lock (_socketGate)
        {
            _socketClient?.SetHeartbeat(heartbeat);
        }

        return Task.FromResult(BridgeResult.OkJson(new { updated = true }));
    }

    /// <summary>
    /// 释放 Socket 会话（页面卸载时调用；转录旧版 <c>Page_UnLoaded</c>：
    /// 关闭全部客户端窗口 + <c>server.Dispose()</c>）。
    /// </summary>
    public async Task<string> SocketReset()
    {
        TcpDebugClient? client;
        TcpDebugServer? server;

        lock (_socketGate)
        {
            client = _socketClient;
            server = _socketServer;
            _socketClient = null;
            _socketServer = null;
        }

        if (client is not null)
        {
            await client.StopAsync().ConfigureAwait(false);
            client.Dispose();
        }

        if (server is not null)
        {
            await server.StopAsync().ConfigureAwait(false);
            server.Dispose();
        }

        PublishSocketServerState(running: false, text: "开始监听");
        return BridgeResult.OkJson(new { reset = true });
    }

    // ---------------------------------------------------------------------
    // 内部辅助
    // ---------------------------------------------------------------------

    /// <summary>回推服务端开关状态。</summary>
    private void PublishSocketServerState(bool running, string text) =>
        _eventHub.Publish(HostMessageNames.SocketServerState, new { running, text });

    /// <summary>回推一行 Socket 调试日志（<paramref name="source"/> 为 <c>server</c> 或 <c>client</c>）。</summary>
    private void PublishSocketLog(string source, TcpLogEntry entry) =>
        _eventHub.Publish(HostMessageNames.SocketLog, new
        {
            source,
            level = entry.Level == TcpLogLevel.Error ? "error" : "info",
            message = entry.Message,
            time = entry.Time,
        });
}
