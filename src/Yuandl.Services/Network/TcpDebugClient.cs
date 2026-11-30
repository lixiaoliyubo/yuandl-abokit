// 【模块】src/Yuandl.Services/Network/TcpDebugClient.cs
// 【前端入口】经宿主桥接 NativeBridge.Socket 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Yuandl.Services.Network;

/// <summary>
/// TCP 调试**客户端**。
/// </summary>
/// <remarks>
/// <para>
/// <b>时序要点</b>：
/// 重连间隔 <c>5000ms</c>、心跳间隔 <c>3000ms</c>、读缓冲 <c>40960</c>、
/// 连接成功 → 重置重连定时器 + 启动心跳定时器、断开 → 启动重连定时器 + 停心跳。
/// </para>
/// <para>
/// <b>行为约定</b>：
/// <list type="number">
/// <item>手动断开**不**自动重连（异常断开仍自动重连）。</item>
/// <item>默认按原样发送文本；构造参数 <c>legacyQuotedSend</c> 传 <see langword="true"/>
/// 可启用「发送内容加 JSON 引号」的兼容模式。</item>
/// </list>
/// </para>
/// </remarks>
public sealed class TcpDebugClient : IDisposable
{
    /// <summary>
    /// 重连间隔。
    /// </summary>
    private const int ReconnectInterval = 5000;

    /// <summary>
    /// 心跳间隔。
    /// </summary>
    private const int HeartbeatInterval = 3000;

    /// <summary>
    /// 读缓冲大小。
    /// </summary>
    private const int ReadBufferSize = 40960;

    /// <summary>
    /// 包终止符 <c>\r\n</c>。
    /// </summary>
    private static readonly byte[] Terminator = { 0x0D, 0x0A };

    /// <summary>
    /// 日志回调（后台线程触发）。
    /// </summary>
    private readonly Action<TcpLogEntry> _log;

    /// <summary>
    /// 连接状态回调（后台线程触发）。
    /// </summary>
    private readonly Action<TcpClientState> _stateChanged;

    /// <summary>
    /// 会话级「发送加 JSON 引号」兼容开关。
    /// </summary>
    private readonly bool _legacyQuotedSend;

    /// <summary>
    /// 保护连接状态与缓冲区的锁。
    /// </summary>
    private readonly object _gate = new();

    /// <summary>
    /// 读循环复用的字节缓冲（<see cref="ReadBufferSize"/> 字节）。
    /// </summary>
    private readonly byte[] _buffer = new byte[ReadBufferSize];

    /// <summary>
    /// 尚未遇到终止符的挂起字节（跨多次读取拼包）。
    /// </summary>
    private readonly List<byte> _pending = new();

    /// <summary>
    /// 当前 TCP 客户端；未连接时为 <c>null</c>。
    /// </summary>
    private TcpClient? _client;

    /// <summary>
    /// 当前网络流；与 <see cref="_client"/> 同生命周期。
    /// </summary>
    private NetworkStream? _stream;

    /// <summary>
    /// 本会话的取消源（断开/释放时取消读循环）。
    /// </summary>
    private CancellationTokenSource? _cts;

    /// <summary>
    /// 重连定时器（一次性，触发后重连）。
    /// </summary>
    private Timer? _reconnectTimer;

    /// <summary>
    /// 心跳定时器（周期 <see cref="HeartbeatInterval"/> 毫秒）。
    /// </summary>
    private Timer? _heartbeatTimer;

    /// <summary>
    /// 连接号自增种子（区分同一会话内的多次连接）。
    /// </summary>
    private long _connIdSeed;

    /// <summary>
    /// 当前连接的编号文本。
    /// </summary>
    private string _connId = string.Empty;

    /// <summary>
    /// 心跳包文本；空串表示不发心跳。
    /// </summary>
    private string _heartbeat = string.Empty;

    /// <summary>
    /// 目标服务端 IP。
    /// </summary>
    private string _ip = string.Empty;

    /// <summary>
    /// 目标服务端端口。
    /// </summary>
    private int _port;

    /// <summary>
    /// 本次会话是否已打开（用于闭合去重）。
    /// </summary>
    private volatile bool _sessionOpen;

    /// <summary>
    /// 是否由用户主动断开（主动断开不自动重连）。
    /// </summary>
    private volatile bool _manualStop;

    /// <summary>
    /// 是否已连接。
    /// </summary>
    private volatile bool _connected;

    /// <summary>
    /// 构造客户端。
    /// </summary>
    /// <param name="log">日志回调（后台线程触发）。</param>
    /// <param name="stateChanged">状态回调（后台线程触发）。</param>
    /// <param name="legacyQuotedSend">是否启用「发送内容加 JSON 引号」的兼容模式。</param>
    public TcpDebugClient(
        Action<TcpLogEntry> log,
        Action<TcpClientState> stateChanged,
        bool legacyQuotedSend = false)
    {
        _log = log;
        _stateChanged = stateChanged;
        _legacyQuotedSend = legacyQuotedSend;

        _reconnectTimer = new Timer(OnReconnectTimer, null, Timeout.Infinite, Timeout.Infinite);
        _heartbeatTimer = new Timer(OnHeartbeatTimer, null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>
    /// 是否已连接。
    /// </summary>
    public bool IsConnected => _connected;

    /// <summary>
    /// 设置心跳包内容（默认空表示不发心跳）。
    /// </summary>
    /// <param name="heartbeat">心跳文本。</param>
    public void SetHeartbeat(string heartbeat) => _heartbeat = heartbeat ?? string.Empty;

    /// <summary>
    /// 开始连接。
    /// </summary>
    /// <param name="ip">服务端 IP。</param>
    /// <param name="port">服务端端口；<c>0</c> 替换为 <c>902</c>。</param>
    /// <returns>已受理为 <see cref="TcpOperationResult.Success"/>；上一会话尚未结束时返回 <c>Busy</c>。</returns>
    /// <remarks>
    /// **不等待**连接完成：按钮先翻到「断开连接」，
    /// 连接结果稍后经状态回调与日志体现。
    /// </remarks>
    public Task<TcpOperationResult> StartAsync(string ip, int port)
    {
        lock (_gate)
        {
            if (_connected && _client is not null)
            {
                return Task.FromResult(TcpOperationResult.Success);
            }

            if (_sessionOpen)
            {
                return Task.FromResult(TcpOperationResult.Fail("Busy", string.Empty));
            }

            _manualStop = false;
            _sessionOpen = true;
            _ip = string.IsNullOrWhiteSpace(ip) ? "127.0.0.1" : ip.Trim();
            _port = port == 0 ? 902 : port;
            _pending.Clear();
            _cts?.Dispose();
            _cts = new CancellationTokenSource();
        }

        RaiseState(on: true);
        _ = Task.Run(() => ConnectCoreAsync(isReconnect: false), CancellationToken.None);

        return Task.FromResult(TcpOperationResult.Success);
    }

    /// <summary>
    /// 手动断开。
    /// </summary>
    /// <returns>恒为 <see cref="TcpOperationResult.Success"/>（断开本身不会失败）。</returns>
    /// <remarks>
    /// 手动断开不自动重连（见类注释）。
    /// </remarks>
    public Task<TcpOperationResult> StopAsync()
    {
        lock (_gate)
        {
            _manualStop = true;
            try
            {
                _cts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        if (_sessionOpen)
        {
            CloseSession(errorCode: 0);
        }
        else
        {
            RaiseState(on: false);
        }

        return Task.FromResult(TcpOperationResult.Success);
    }

    /// <summary>
    /// 发送一条文本：按需加引号 + 追加 <c>\r\n</c> + 未连接即视为失败。
    /// </summary>
    /// <param name="message">要发送的文本。</param>
    /// <param name="legacyQuotedSend">本次发送是否加 JSON 引号；<see langword="null"/> = 用会话级设置（会话级设置同时决定心跳包的发送格式）。</param>
    /// <returns>发送成功为 <see cref="TcpOperationResult.Success"/>；空消息或未连接/写失败时为失败结果。</returns>
    public TcpOperationResult Send(string message, bool? legacyQuotedSend = null)
    {
        if (string.IsNullOrEmpty(message))
        {
            _log(TcpLogEntry.ErrorKey("pages.socketDebug.log.sendEmpty"));
            return TcpOperationResult.Fail("EmptyMessage", string.Empty);
        }

        return WriteMessage(message, legacyQuotedSend)
            ? TcpOperationResult.Success
            : TcpOperationResult.FromOk();
    }

    /// <summary>
    /// 释放（停心跳/重连定时器并断开连接）。
    /// </summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _manualStop = true;
            try
            {
                _cts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            _reconnectTimer?.Dispose();
            _reconnectTimer = null;
            _heartbeatTimer?.Dispose();
            _heartbeatTimer = null;
        }

        if (_sessionOpen)
        {
            CloseSession(errorCode: 0);
        }
    }

    // 连接

    /// <summary>
    /// 执行一次连接尝试（首次连接与自动重连共用）。
    /// </summary>
    /// <param name="isReconnect"><see langword="true"/> 表示本次是自动重连（失败时安排下一次重试）。</param>
    private async Task ConnectCoreAsync(bool isReconnect)
    {
        // 连接前先记录实现版本（socket handle 之类的 HPSocket 专有项不存在，
        // 用 .NET 运行时描述替代）。
        _log(TcpLogEntry.InfoKey("pages.socketDebug.log.prepareConnect",
            ("ip", _ip), ("port", _port), ("runtime", RuntimeInformation.FrameworkDescription)));

        try
        {
            var client = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
            await client.ConnectAsync(_ip, _port).ConfigureAwait(false);

            NetworkStream stream = client.GetStream();
            string connId = Interlocked.Increment(ref _connIdSeed).ToString();

            lock (_gate)
            {
                _client = client;
                _stream = stream;
                _connId = connId;
                _pending.Clear();
                _connected = true;
            }

            // 连接成功
            RaiseState(on: true);
            _log(TcpLogEntry.InfoKey("pages.socketDebug.log.reconnectTimerReset"));
            _reconnectTimer?.Change(Timeout.Infinite, Timeout.Infinite);
            _heartbeatTimer?.Change(HeartbeatInterval, HeartbeatInterval);

            int localPort = (client.Client.LocalEndPoint as IPEndPoint)?.Port ?? 0;
            _log(TcpLogEntry.InfoKey("pages.socketDebug.log.clientConnected",
                ("ip", _ip), ("port", localPort), ("connId", connId)));

            CancellationToken token = _cts?.Token ?? CancellationToken.None;
            await ReadLoopAsync(connId, stream, token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            int errorCode = ResolveErrorCode(ex);

            // 连接失败分支
            _log(TcpLogEntry.ErrorKey("pages.socketDebug.log.connectFailed",
                ("code", errorCode), ("detail", ex.Message)));

            if (isReconnect)
            {
                RaiseState(on: false);
                _log(TcpLogEntry.ErrorKey("pages.socketDebug.log.reconnectFailed"));
                _reconnectTimer?.Change(ReconnectInterval, Timeout.Infinite);
            }

            CloseSession(errorCode);
        }
    }

    /// <summary>
    /// 读取循环：按 <c>\r\n</c> 切包并逐条记录。
    /// </summary>
    /// <param name="connId">本次连接编号（用于日志关联）。</param>
    /// <param name="stream">已建立的网络流。</param>
    /// <param name="token">取消令牌，取消或对端关闭时退出循环并关闭会话。</param>
    private async Task ReadLoopAsync(string connId, NetworkStream stream, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                int read = await stream.ReadAsync(_buffer.AsMemory(0, ReadBufferSize), token).ConfigureAwait(false);
                if (read <= 0)
                {
                    CloseSession(errorCode: 0);
                    return;
                }

                DeliverMessages(connId, _buffer, read);
            }

            CloseSession(errorCode: 0);
        }
        catch (OperationCanceledException)
        {
            CloseSession(errorCode: 0);
        }
        catch (SocketException ex)
        {
            CloseSession(ex.ErrorCode);
        }
        catch (ObjectDisposedException)
        {
            CloseSession(errorCode: 0);
        }
        catch (IOException ex)
        {
            CloseSession(ex.InnerException is SocketException socket ? socket.ErrorCode : 10054);
        }
        catch (Exception ex)
        {
            _log(TcpLogEntry.ErrorKey("pages.socketDebug.log.clientError", ("detail", ex.Message)));
            CloseSession(errorCode: 10054);
        }
    }

    /// <summary>
    /// 把新到的字节并入挂起缓冲并按终止符切包。
    /// </summary>
    /// <param name="connId">本次连接编号（用于日志关联）。</param>
    /// <param name="data">读缓冲（复用，不可长期持有）。</param>
    /// <param name="count">本次实际读到的字节数，只处理前 <paramref name="count"/> 字节。</param>
    private void DeliverMessages(string connId, byte[] data, int count)
    {
        List<byte> pending;
        lock (_gate)
        {
            _pending.AddRange(data.AsSpan(0, count).ToArray());
            pending = _pending;
        }

        while (true)
        {
            int index = IndexOfTerminator(pending);
            if (index < 0)
            {
                return;
            }

            string payload = Encoding.UTF8.GetString(pending.ToArray(), 0, index);
            pending.RemoveRange(0, index + Terminator.Length);

            // 收到一条完整消息
            _log(TcpLogEntry.InfoKey("pages.socketDebug.log.received", ("payload", payload)));
        }
    }

    /// <summary>
    /// 在挂起缓冲中查找终止符位置（未找到返回 -1）。
    /// </summary>
    /// <param name="pending">挂起字节序列。</param>
    /// <returns>终止符首字节的下标；未出现完整 <c>\r\n</c> 时返回 <c>-1</c>。</returns>
    private static int IndexOfTerminator(List<byte> pending)
    {
        for (int i = 0; i + 1 < pending.Count; i++)
        {
            if (pending[i] == Terminator[0] && pending[i + 1] == Terminator[1])
            {
                return i;
            }
        }

        return -1;
    }

    // 发送 / 心跳 / 重连

    /// <summary>
    /// 序列化（可选加引号）→ 追加 <c>\r\n</c> → 未连接/发送失败返回 <see langword="false"/>。
    /// </summary>
    /// <param name="message">要发送的文本。</param>
    /// <param name="legacyQuotedSend">本次是否加 JSON 引号；<see langword="null"/> = 用会话级设置。</param>
    /// <returns>写入成功返回 <see langword="true"/>；未连接或写失败（并已断开会话）返回 <see langword="false"/>。</returns>
    private bool WriteMessage(string message, bool? legacyQuotedSend = null)
    {
        bool quoted = legacyQuotedSend ?? _legacyQuotedSend;
        string payload = quoted ? JsonSerializer.Serialize(message) : message;
        payload += "\r\n";

        NetworkStream? stream;
        lock (_gate)
        {
            stream = _stream;
            if (!_connected || stream is null)
            {
                return false;
            }
        }

        try
        {
            byte[] bytes = Encoding.UTF8.GetBytes(payload);
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush();
            return true;
        }
        catch (Exception)
        {
            // 发送失败 → 断开会话（异常断开会自动重连）
            CloseSession(errorCode: 10054);
            return false;
        }
    }

    /// <summary>
    /// 心跳定时器回调。
    /// </summary>
    /// <param name="state">定时器状态对象（未使用）。</param>
    private void OnHeartbeatTimer(object? state)
    {
        string heartbeat = _heartbeat;
        if (LegacyInput.IsNullOrEmpty(heartbeat))
        {
            return;
        }

        _log(TcpLogEntry.InfoKey("pages.socketDebug.log.heartbeatSent"));
        WriteMessage(heartbeat);
    }

    /// <summary>
    /// 重连定时器回调。
    /// </summary>
    /// <param name="state">定时器状态对象（未使用）。</param>
    private void OnReconnectTimer(object? state)
    {
        if (_manualStop)
        {
            return;
        }

        lock (_gate)
        {
            if (_sessionOpen || _connected)
            {
                return;
            }

            _sessionOpen = true;
            _pending.Clear();
            _cts?.Dispose();
            _cts = new CancellationTokenSource();
        }

        _ = Task.Run(() => ConnectCoreAsync(isReconnect: true), CancellationToken.None);
    }

    /// <summary>
    /// 结束一次会话（含错误码 → 文案映射与重连定时器启动）。
    /// </summary>
    /// <param name="errorCode">Winsock 错误码；<c>0</c> 表示正常关闭。</param>
    private void CloseSession(int errorCode)
    {
        if (!_sessionOpen)
        {
            return;
        }

        lock (_gate)
        {
            _sessionOpen = false;
            _connected = false;
            _client?.Dispose();
            _client = null;
            _stream = null;
            _pending.Clear();
        }

        // 断开即启动重连定时器、停心跳定时器；
        // 用户主动断开（_manualStop）时不自动重连。
        if (!_manualStop)
        {
            _reconnectTimer?.Change(ReconnectInterval, Timeout.Infinite);
        }

        _heartbeatTimer?.Change(Timeout.Infinite, Timeout.Infinite);

        string reasonKey = errorCode switch
        {
            0 => "pages.socketDebug.reason.clientClosed",
            10054 => "pages.socketDebug.reason.abnormal",
            10061 => "pages.socketDebug.reason.refused",
            10053 => "pages.socketDebug.reason.serverClosed",
            _ => string.Empty,
        };

        RaiseState(on: false);
        _log(TcpLogEntry.InfoKey("pages.socketDebug.log.closed",
            ("connId", _connId), ("code", errorCode), ("reason", reasonKey)));
    }

    /// <summary>
    /// 取异常对应的 Winsock 错误码（无则按异常断开 10054）。
    /// </summary>
    /// <param name="ex">连接或读写过程中抛出的异常。</param>
    /// <returns>Winsock 错误码；异常链里没有 <see cref="SocketException"/> 时返回 <c>10054</c>（连接被重置）。</returns>
    private static int ResolveErrorCode(Exception ex) => ex switch
    {
        SocketException socket => socket.ErrorCode,
        _ when ex.InnerException is SocketException inner => inner.ErrorCode,
        _ => 10054,
    };

    /// <summary>
    /// 回推状态（回调方异常不得打断收发循环）。
    /// </summary>
    /// <param name="on">会话是否处于打开态。</param>
    private void RaiseState(bool on)
    {
        try
        {
            _stateChanged(new TcpClientState(on, _connected, _connId));
        }
        catch (Exception)
        {
        }
    }
}
