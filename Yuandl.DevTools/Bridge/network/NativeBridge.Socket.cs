// 【宿主桥接】Yuandl.DevTools/Bridge/network/NativeBridge.Socket.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
﻿using Yuandl.Services.Network;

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
/// <b>客户端形态</b>：窗口归原生壳、内容归 Vue，客户端做成**同页内的客户端面板**
/// （服务端/客户端左右分区，可各自独立启停），
/// <c>SocketClient*</c> 这一组方法支持被多次调用（重复调用即重连）。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 保护服务端/客户端实例读写的锁对象。
    /// </summary>
    private readonly object _socketGate = new();

    /// <summary>
    /// 当前 TCP 服务端实例；null 表示从未启动或已释放。
    /// </summary>
    private TcpDebugServer? _socketServer;

    /// <summary>
    /// 当前 TCP 客户端实例；null 表示从未启动或已释放。
    /// </summary>
    private TcpDebugClient? _socketClient;

    // 服务端

    /// <summary>
    /// 开启 TCP 监听。
    /// </summary>
    /// <param name="ip">监听 IP；空则 127.0.0.1。</param>
    /// <param name="port">端口（十进制字符串）；<c>0</c> 或无法解析时回落 <c>902</c>。</param>
    /// <param name="echoAppendTerminator">回显是否补 <c>\r\n</c>。<c>"false"</c> = 不补（兼容既有对端收不到回显的行为）；其余任何值（含空串）= 默认修正为补终止符。</param>
    /// <returns>桥接 JSON：成功为 <c>{ running, address, port }</c>，已在运行回 <c>AlreadyRunning</c>，绑定失败回底层错误码。</returns>
    public Task<string> SocketServerStart(string ip, string port, string echoAppendTerminator)
    {
        bool appendTerminator = !string.Equals(
            echoAppendTerminator, "false", StringComparison.OrdinalIgnoreCase);

        lock (_socketGate)
        {
            if (_socketServer?.IsRunning == true)
            {
                return Task.FromResult(BridgeResult.FailJson("AlreadyRunning", string.Empty, "pages.host.errors.AlreadyRunning"));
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
                PublishSocketServerState(running: false);
                return Task.FromResult(BridgeResult.FailJson(result.Code, string.Empty));
            }

            string address = _socketServer.Address;
            int actualPort = _socketServer.Port;
            PublishSocketServerState(running: true);

            return Task.FromResult(BridgeResult.OkJson(new
            {
                running = true,
                address,
                port = actualPort,
            }));
        }
    }

    /// <summary>
    /// 停止监听并断开全部连接。
    /// </summary>
    /// <returns>桥接 JSON：<c>{ running: false }</c>；停止异常时透出底层错误码。</returns>
    public async Task<string> SocketServerStop()
    {
        TcpDebugServer? server;
        lock (_socketGate)
        {
            server = _socketServer;
        }

        if (server is null)
        {
            PublishSocketServerState(running: false);
            return BridgeResult.OkJson(new { running = false });
        }

        TcpOperationResult result = await server.StopAsync().ConfigureAwait(false);
        PublishSocketServerState(running: false);

        return result.Ok
            ? BridgeResult.OkJson(new { running = false })
            : BridgeResult.FailJson(result.Code, string.Empty);
    }

    /// <summary>
    /// 取当前监听状态（供页面挂载时对齐）。
    /// </summary>
    /// <returns>桥接 JSON：<c>{ running, address, port }</c>；未启动时 <c>port</c> 为 0、<c>address</c> 为空串。</returns>
    public Task<string> SocketServerState()
    {
        lock (_socketGate)
        {
            bool running = _socketServer?.IsRunning == true;
            return Task.FromResult(BridgeResult.OkJson(new
            {
                running,
                address = _socketServer?.Address ?? string.Empty,
                port = _socketServer?.Port ?? 0,
            }));
        }
    }

    /// <summary>
    /// 取当前已连接客户端列表。
    /// </summary>
    /// <returns>桥接 JSON：<c>{ clients: [{ connId, ip, port }] }</c>，未启动时为空数组。</returns>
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

    /// <summary>
    /// 向全部已连接客户端广播一条文本。
    /// </summary>
    /// <param name="message">要广播的文本；空串报错。</param>
    /// <returns>桥接 JSON：成功为 <c>{ sent: true }</c>，未运行回 <c>NotRunning</c>，发送失败透出底层错误码。</returns>
    public Task<string> SocketServerSend(string message)
    {
        TcpDebugServer? server;
        lock (_socketGate)
        {
            server = _socketServer;
        }

        if (server is null || !server.IsRunning)
        {
            return Task.FromResult(BridgeResult.FailJson("NotRunning", string.Empty, "pages.host.errors.NotRunning"));
        }

        TcpOperationResult result = server.Broadcast(message);
        return Task.FromResult(result.Ok
            ? BridgeResult.OkJson(new { sent = true })
            : BridgeResult.FailJson(result.Code, string.Empty));
    }

    // 客户端

    /// <summary>
    /// 开始连接。
    /// </summary>
    /// <param name="ip">服务端 IP。</param>
    /// <param name="port">服务端端口（十进制字符串）；<c>0</c> 或无法解析时回落 <c>902</c>。</param>
    /// <param name="heartbeat">心跳包内容（空 = 不发心跳）。</param>
    /// <param name="legacyQuotedSend">是否沿用「发送内容加 JSON 引号」怪癖；<c>"true"</c> 才启用。</param>
    /// <returns>桥接 JSON：成功为 <c>{ on: true, connected: false }</c>（连接结果靠事件回推），失败透出底层错误码。</returns>
    /// <remarks>
    /// 连接是**异步**的（<c>Async = true</c>），此方法不等待连接完成：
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
                return BridgeResult.OkJson(new { on = true, connected = true });
            }

            _socketClient?.Dispose();
            client = new TcpDebugClient(
                entry => PublishSocketLog("client", entry),
                state => _eventHub.Publish(HostMessageNames.SocketClientState, new
                {
                    on = state.On,
                    connected = state.Connected,
                    connId = state.ConnId,
                }),
                legacyQuoted);

            _socketClient = client;
        }

        client.SetHeartbeat(heartbeat);
        TcpOperationResult result = await client.StartAsync(ip, LegacyInput.ToInt32(port)).ConfigureAwait(false);

        return result.Ok
            ? BridgeResult.OkJson(new { on = true, connected = false })
            : BridgeResult.FailJson(result.Code, string.Empty);
    }

    /// <summary>
    /// 断开连接（主动断开不自动重连）。
    /// </summary>
    /// <returns>桥接 JSON：<c>{ on: false, connected: false }</c>。</returns>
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

        return BridgeResult.OkJson(new { on = false, connected = false });
    }

    /// <summary>
    /// 取客户端当前状态（供页面挂载时对齐）。
    /// </summary>
    /// <returns>桥接 JSON：<c>{ on, connected }</c>，两者当前都取自连接状态。</returns>
    public Task<string> SocketClientState()
    {
        lock (_socketGate)
        {
            bool connected = _socketClient?.IsConnected == true;
            return Task.FromResult(BridgeResult.OkJson(new
            {
                on = connected,
                connected,
            }));
        }
    }

    /// <summary>
    /// 客户端发送一条文本。
    /// </summary>
    /// <param name="message">要发送的文本。</param>
    /// <param name="legacyQuoted">本次发送是否沿用「加 JSON 引号」怪癖。<c>"true"</c> 才加引号。</param>
    /// <returns>桥接 JSON：成功为 <c>{ sent: true }</c>，未开始连接回 <c>NotStarted</c>，发送失败透出底层错误码。</returns>
    public Task<string> SocketClientSend(string message, string legacyQuoted)
    {
        TcpDebugClient? client;
        lock (_socketGate)
        {
            client = _socketClient;
        }

        if (client is null)
        {
            // 未开始连接时按结果模式回报，不抛异常
            return Task.FromResult(BridgeResult.FailJson("NotStarted", string.Empty, "pages.host.errors.NotStarted"));
        }

        bool quoted = bool.TryParse(legacyQuoted, out bool parsed) && parsed;
        TcpOperationResult result = client.Send(message, quoted);
        return Task.FromResult(result.Ok
            ? BridgeResult.OkJson(new { sent = true })
            : BridgeResult.FailJson(result.Code, string.Empty));
    }

    /// <summary>
    /// 更新心跳包内容（对应页面上的心跳输入框）。
    /// </summary>
    /// <param name="heartbeat">心跳包内容；空串表示不发心跳。</param>
    /// <returns>桥接 JSON：<c>{ updated: true }</c>（客户端未启动时仅忽略，不报错）。</returns>
    public Task<string> SocketClientSetHeartbeat(string heartbeat)
    {
        lock (_socketGate)
        {
            _socketClient?.SetHeartbeat(heartbeat);
        }

        return Task.FromResult(BridgeResult.OkJson(new { updated = true }));
    }

    /// <summary>
    /// 释放 Socket 会话（页面卸载时调用：关闭客户端连接 + <c>server.Dispose()</c>）。
    /// </summary>
    /// <returns>桥接 JSON：<c>{ reset: true }</c>。</returns>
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

        PublishSocketServerState(running: false);
        return BridgeResult.OkJson(new { reset = true });
    }

    // 内部辅助

    /// <summary>
    /// 回推服务端开关状态。
    /// </summary>
    /// <param name="running">当前服务端是否处于监听状态。</param>
    private void PublishSocketServerState(bool running) =>
        _eventHub.Publish(HostMessageNames.SocketServerState, new { running });

    /// <summary>
    /// 回推一行 Socket 调试日志（<paramref name="source"/> 为 <c>server</c> 或 <c>client</c>）。
    /// </summary>
    /// <param name="source">来源标识，<c>server</c> 或 <c>client</c>。</param>
    /// <param name="entry">服务层产生的日志条目（含级别、词条键与时间）。</param>
    private void PublishSocketLog(string source, TcpLogEntry entry) =>
        _eventHub.Publish(HostMessageNames.SocketLog, new
        {
            source,
            level = entry.Level == TcpLogLevel.Error ? "error" : "info",
            message = entry.Message,
            // 有限模板只回词条键 + 参数，界面文案由前端渲染
            messageKey = entry.MessageKey,
            messageParams = entry.MessageParams,
            time = entry.Time,
        });
}
