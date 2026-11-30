// 【模块】src/Yuandl.Services/Network/TcpDebugServer.cs
// 【前端入口】经宿主桥接 NativeBridge.Socket、NativeBridge.Settings、NativeBridge.DataBrowse、NativeBridge.MockServer 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Yuandl.Services.Network;

/// <summary>
/// TCP 调试**服务端**（BCL <c>TcpListener</c>/<c>TcpClient</c> 实现，按 <c>\r\n</c> 终止符切包）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么不用 HPSocket</b>：经语义预言机（<c>tools/_probe-hp</c>）实测确认，
/// <c>TextDataReceiveAdapter</c>（<c>TerminatorDataReceiveAdapter&lt;string&gt;</c> +
/// UTF-8 <c>\r\n</c> 终止符）的全部关键行为都能用 BCL 精确复刻：
/// ① 只有收全 <c>\r\n</c> 才回调（拆包重组正确）；② 一次写入 <c>a\r\nb\r\n</c> 触发两次回调（粘包拆分正确）。
/// 二者是「按终止符切包」的本质，与实现无关，故**零新包**改用 BCL。
/// </para>
/// <para>
/// <b>回显约定</b>：默认回显时<b>补回 <c>\r\n</c></b>
/// （构造参数 <c>appendTerminatorToEcho</c>，默认 <see langword="true"/>），
/// 否则同款终止符适配器的对端永远等不到终止符、收不到回显；
/// 传 <see langword="false"/> 可关闭补发做对照。
/// </para>
/// <para>
/// <b>线程约定</b>：所有回调（日志 / 连接列表 / 状态）都在后台线程触发，
/// 由调用方（桥接层）负责切 UI 线程与消息回推。
/// </para>
/// </remarks>
public sealed class TcpDebugServer : IDisposable
{
    /// <summary>
    /// 读缓冲大小。
    /// </summary>
    private const int ReadBufferSize = 40960;

    /// <summary>
    /// 单连接未成包的挂起字节上限。
    /// </summary>
    /// <remarks>
    /// 防御上限：对端一直不发 <c>\r\n</c> 时不至于吃光内存；
    /// 触顶即记错误日志并断开。
    /// </remarks>
    private const int MaxPendingBytes = 8 * 1024 * 1024;

    /// <summary>
    /// 包终止符 <c>\r\n</c>（UTF-8）。
    /// </summary>
    private static readonly byte[] Terminator = { 0x0D, 0x0A };

    /// <summary>
    /// 日志回调（后台线程触发）。
    /// </summary>
    private readonly Action<TcpLogEntry> _log;
    /// <summary>
    /// 客户端列表变化回调（后台线程触发）。
    /// </summary>
    private readonly Action<IReadOnlyList<TcpConnectionInfo>> _clientsChanged;
    /// <summary>
    /// 回显时是否补回 <c>\r\n</c> 终止符。
    /// </summary>
    private readonly bool _appendTerminatorToEcho;

    /// <summary>
    /// 当前连接（connId → 连接）。键为字符串以对齐前端契约。
    /// </summary>
    private readonly ConcurrentDictionary<string, Connection> _connections = new(StringComparer.Ordinal);

    /// <summary>
    /// 保护监听器启停状态与地址端口的互斥锁。
    /// </summary>
    private readonly object _gate = new();

    /// <summary>
    /// 当前监听器；为 <c>null</c> 表示未在监听。
    /// </summary>
    private TcpListener? _listener;
    /// <summary>
    /// 停止监听使用的取消令牌源。
    /// </summary>
    private CancellationTokenSource? _cts;
    /// <summary>
    /// 接受连接循环任务，停止时用于等待其退出。
    /// </summary>
    private Task? _acceptTask;

    /// <summary>
    /// 连接 ID 自增种子（线程安全递增）。
    /// </summary>
    private long _connIdSeed;
    /// <summary>
    /// 实际监听的 IP 文本，未启动时为空串。
    /// </summary>
    private string _address = string.Empty;
    /// <summary>
    /// 实际监听的端口，未启动时为 0。
    /// </summary>
    private int _port;

    /// <summary>
    /// 构造服务端。
    /// </summary>
    /// <param name="log">日志回调（后台线程触发）。</param>
    /// <param name="clientsChanged">客户端列表变化回调（后台线程触发）。</param>
    /// <param name="appendTerminatorToEcho">回显时是否补 <c>\r\n</c>。<see langword="true"/>（默认）= 补发终止符，保证同款终止符适配器的对端能收到；<see langword="false"/> = 原样回显（不带终止符）。</param>
    public TcpDebugServer(
        Action<TcpLogEntry> log,
        Action<IReadOnlyList<TcpConnectionInfo>> clientsChanged,
        bool appendTerminatorToEcho = true)
    {
        _log = log;
        _clientsChanged = clientsChanged;
        _appendTerminatorToEcho = appendTerminatorToEcho;
    }

    /// <summary>
    /// 是否正在监听。
    /// </summary>
    public bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return _listener is not null;
            }
        }
    }

    /// <summary>
    /// 实际监听的 IP 文本（未启动时为空串）。
    /// </summary>
    public string Address
    {
        get
        {
            lock (_gate)
            {
                return _address;
            }
        }
    }

    /// <summary>
    /// 实际监听的端口（未启动时为 0）。
    /// </summary>
    public int Port
    {
        get
        {
            lock (_gate)
            {
                return _port;
            }
        }
    }

    /// <summary>
    /// 开始监听。
    /// </summary>
    /// <param name="ip">监听 IP（默认 127.0.0.1）。</param>
    /// <param name="port">端口；<c>0</c> 会被替换为 <c>902</c>（硬编码兜底）。</param>
    /// <returns>启动结果；IP 非法返回 <c>InvalidIp</c>，已启动返回 <c>AlreadyRunning</c>，绑定失败返回 <c>StartFailed</c>。</returns>
    public TcpOperationResult Start(string ip, int port)
    {
        string address = string.IsNullOrWhiteSpace(ip) ? "127.0.0.1" : ip.Trim();
        int actualPort = port == 0 ? 902 : port;

        if (!IPAddress.TryParse(address, out IPAddress? parsed))
        {
            // IP 解析失败时明确报错并记日志（不静默失败）
            _log(TcpLogEntry.ErrorKey("pages.socketDebug.log.invalidListenIp", ("address", address)));
            return TcpOperationResult.Fail("InvalidIp", string.Empty);
        }

        lock (_gate)
        {
            if (_listener is not null)
            {
                return TcpOperationResult.Fail("AlreadyRunning", string.Empty);
            }

            try
            {
                var listener = new TcpListener(parsed, actualPort);
                listener.Start();

                _listener = listener;
                _cts = new CancellationTokenSource();
                _address = address;
                _port = actualPort;
                _acceptTask = Task.Run(() => AcceptLoopAsync(listener, _cts.Token));
            }
            catch (Exception ex)
            {
                _log(TcpLogEntry.ErrorKey("pages.socketDebug.log.serverStartFailed", ("detail", ex.Message)));
                return TcpOperationResult.Fail("StartFailed", ex.Message);
            }
        }

        // Start 成功后再打印监听内容
        _log(TcpLogEntry.InfoKey("pages.socketDebug.log.serverListening",
            ("ip", _address), ("port", _port)));
        return TcpOperationResult.Success;
    }

    /// <summary>
    /// 停止监听并断开全部连接。
    /// </summary>
    /// <returns>成功时返回 <see cref="TcpOperationResult.Success"/>；未在监听返回 <c>NotRunning</c>。</returns>
    /// <remarks>
    /// 停止顺序为「先逐条断开、后打印服务关闭」。
    /// </remarks>
    public async Task<TcpOperationResult> StopAsync()
    {
        TcpListener? listener;
        CancellationTokenSource? cts;
        Task? acceptTask;

        lock (_gate)
        {
            listener = _listener;
            cts = _cts;
            acceptTask = _acceptTask;

            _listener = null;
            _cts = null;
            _acceptTask = null;
        }

        if (listener is null)
        {
            return TcpOperationResult.Fail("NotRunning", string.Empty);
        }

        try
        {
            cts!.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        try
        {
            listener.Stop();
        }
        catch (Exception)
        {
        }

        // 逐条断开（errorCode 0 = 对端主动断开路径的等价语义）
        foreach (Connection conn in _connections.Values.ToArray())
        {
            CloseConnection(conn, errorCode: 0);
        }

        if (acceptTask is not null)
        {
            try
            {
                await acceptTask.ConfigureAwait(false);
            }
            catch (Exception)
            {
                // 停止过程中的异常一律忽略
            }
        }

        cts?.Dispose();
        _log(TcpLogEntry.InfoKey("pages.socketDebug.log.serverClosed"));
        RaiseClientsChanged();
        return TcpOperationResult.Success;
    }

    /// <summary>
    /// 取当前全部连接。
    /// </summary>
    /// <returns>按接入顺序排列的连接信息列表，不含已断开项。</returns>
    public IReadOnlyList<TcpConnectionInfo> GetClients() =>
        _connections.Values
            .OrderBy(c => c.Sequence)
            .Select(c => new TcpConnectionInfo(c.Id, c.Ip, c.Port))
            .ToList();

    /// <summary>
    /// 向全部连接广播一条文本（日志正文内嵌换行、只带一个时间戳前缀）。
    /// </summary>
    /// <param name="message">要广播的文本；空串报错。</param>
    /// <returns>成功返回 <see cref="TcpOperationResult.Success"/>；空消息返回 <c>EmptyMessage</c>。单条发送失败只记日志。</returns>
    public TcpOperationResult Broadcast(string message)
    {
        if (string.IsNullOrEmpty(message))
        {
            _log(TcpLogEntry.ErrorKey("pages.socketDebug.log.sendEmpty"));
            return TcpOperationResult.Fail("EmptyMessage", string.Empty);
        }

        // 广播内容带终止符
        byte[] bytes = Encoding.UTF8.GetBytes(message + "\r\n");

        _log(TcpLogEntry.InfoKey("pages.socketDebug.log.broadcastStart", ("message", message)));

        Connection[] snapshot = _connections.Values.OrderBy(c => c.Sequence).ToArray();
        _log(TcpLogEntry.InfoKey("pages.socketDebug.log.broadcastClients", ("count", snapshot.Length)));

        foreach (Connection conn in snapshot)
        {
            if (!conn.IsAlive || !_connections.ContainsKey(conn.Id))
            {
                // 连接已断开
                _log(TcpLogEntry.InfoKey("pages.socketDebug.log.broadcastClientClosed", ("connId", conn.Id)));
                continue;
            }

            try
            {
                Send(conn, bytes);
            }
            catch (Exception ex)
            {
                _log(TcpLogEntry.ErrorKey("pages.socketDebug.log.broadcastClientFailed",
                    ("connId", conn.Id), ("detail", ex.Message)));
            }
        }

        return TcpOperationResult.Success;
    }

    /// <summary>
    /// 释放（停止监听并断开全部连接）。
    /// </summary>
    public void Dispose()
    {
        try
        {
            StopAsync().GetAwaiter().GetResult();
        }
        catch (Exception)
        {
            // 释放路径不抛
        }
    }

    // 接入 / 收包

    /// <summary>
    /// 接受连接循环。
    /// </summary>
    /// <param name="listener">已启动的监听器。</param>
    /// <param name="token">取消令牌，用于结束循环。</param>
    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException) when (token.IsCancellationRequested)
            {
                break;
            }
            catch (SocketException ex)
            {
                _log(TcpLogEntry.ErrorKey("pages.socketDebug.log.acceptFailed", ("detail", ex.Message)));
                continue;
            }

            // 直发不缓冲，等价于关闭 Nagle
            client.NoDelay = true;

            string connId = Interlocked.Increment(ref _connIdSeed).ToString();
            string ip = "0.0.0.0";
            int port = 0;
            if (client.Client.RemoteEndPoint is IPEndPoint remote)
            {
                ip = remote.Address.ToString();
                port = remote.Port;
            }

            var conn = new Connection(connId, ip, port, client);
            _connections[connId] = conn;

            // 加入列表并打印
            RaiseClientsChanged();
            _log(TcpLogEntry.InfoKey("pages.socketDebug.log.clientConnected",
                ("ip", ip), ("port", port), ("connId", connId)));

            _ = Task.Run(() => ReadLoopAsync(conn, token), CancellationToken.None);
        }
    }

    /// <summary>
    /// 单连接读取循环：按 <c>\r\n</c> 切包 → 记日志 → 回显。
    /// </summary>
    /// <param name="conn">要读取的连接。</param>
    /// <param name="token">取消令牌，服务停止时触发。</param>
    private async Task ReadLoopAsync(Connection conn, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                int read = await conn.Stream.ReadAsync(conn.Buffer.AsMemory(0, ReadBufferSize), token).ConfigureAwait(false);
                if (read <= 0)
                {
                    // 对端正常关闭（FIN）
                    CloseConnection(conn, errorCode: 0);
                    return;
                }

                DispatchMessages(conn, conn.Buffer, read);
            }

            CloseConnection(conn, errorCode: 0);
        }
        catch (OperationCanceledException)
        {
            CloseConnection(conn, errorCode: 0);
        }
        catch (SocketException ex)
        {
            // 复刻：errorCode 直接用 Winsock 错误码（10054 = 对端异常断开）
            CloseConnection(conn, ex.ErrorCode);
        }
        catch (ObjectDisposedException)
        {
            CloseConnection(conn, errorCode: 0);
        }
        catch (IOException ex)
        {
            int code = ex.InnerException is SocketException socket ? socket.ErrorCode : 10054;
            CloseConnection(conn, code);
        }
        catch (Exception ex)
        {
            _log(TcpLogEntry.ErrorKey("pages.socketDebug.log.serverError", ("detail", ex.Message)));
            CloseConnection(conn, errorCode: 10054);
        }
    }

    /// <summary>
    /// 把新到的字节并入挂起缓冲，并按终止符切出完整包逐一处理。
    /// </summary>
    /// <param name="conn">来源连接，其挂起缓冲会被追加与裁剪。</param>
    /// <param name="data">本次读到的缓冲区（可大于有效长度）。</param>
    /// <param name="count">缓冲区中有效字节数。</param>
    /// <remarks>
    /// 与 <c>TerminatorDataReceiveAdapter&lt;string&gt;</c> 语义一致：只有凑齐 <c>\r\n</c> 才回调，
    /// 且一段数据里的多个包要**逐个**回调（实测 HPSocket 一次写 <c>a\r\nb\r\n</c> 触发两次回调）。
    /// </remarks>
    private void DispatchMessages(Connection conn, byte[] data, int count)
    {
        conn.Pending.AddRange(data.AsSpan(0, count).ToArray());

        if (conn.Pending.Count > MaxPendingBytes)
        {
            _log(TcpLogEntry.ErrorKey("pages.socketDebug.log.payloadTooLarge", ("limit", MaxPendingBytes)));
            CloseConnection(conn, errorCode: 10054);
            return;
        }

        while (true)
        {
            int index = IndexOfTerminator(conn.Pending);
            if (index < 0)
            {
                return;
            }

            string payload = Encoding.UTF8.GetString(conn.Pending.ToArray(), 0, index);
            conn.Pending.RemoveRange(0, index + Terminator.Length);

            // 收到一条完整消息
            _log(TcpLogEntry.InfoKey("pages.socketDebug.log.received", ("payload", payload)));

            try
            {
                byte[] echo = Encoding.UTF8.GetBytes(payload);
                if (_appendTerminatorToEcho)
                {
                    echo = echo.Concat(Terminator).ToArray();
                }

                Send(conn, echo, loggedText: payload);
            }
            catch (Exception ex)
            {
                _log(TcpLogEntry.ErrorKey("pages.socketDebug.log.serverError", ("detail", ex.Message)));
                return;
            }
        }
    }

    /// <summary>
    /// 在挂起缓冲中查找终止符位置（未找到返回 -1）。
    /// </summary>
    /// <param name="pending">尚未成包的挂起字节。</param>
    /// <returns>终止符首字节的下标；未找到返回 <c>-1</c>。</returns>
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

    /// <summary>
    /// 发送字节并记录发送日志。
    /// </summary>
    /// <param name="conn">目标连接。</param>
    /// <param name="data">实际发送的字节（含可能的终止符）。</param>
    /// <param name="loggedText">日志中「数据内容」显示文本；缺省为按发送字节解码。</param>
    /// <remarks>
    /// 日志中写的 <c>_address</c>/<c>_port</c> 是**服务端自身**的监听地址（不是对端），照原样保留。
    /// 回显补了终止符时，日志只显示正文（不含补的 <c>\r\n</c>），避免日志出现莫名空行。
    /// </remarks>
    private void Send(Connection conn, byte[] data, string? loggedText = null)
    {
        conn.Stream.Write(data, 0, data.Length);
        conn.Stream.Flush();

        _log(TcpLogEntry.InfoKey("pages.socketDebug.log.sent",
            ("connId", conn.Id),
            ("ip", _address),
            ("port", _port),
            ("length", data.Length),
            ("payload", loggedText ?? Encoding.UTF8.GetString(data))));
    }

    /// <summary>
    /// 断开一条连接并记录断开日志。
    /// </summary>
    /// <param name="conn">连接。</param>
    /// <param name="errorCode">Winsock 错误码（0=主动断开，10054=异常断开）。</param>
    private void CloseConnection(Connection conn, int errorCode)
    {
        if (!conn.MarkClosed())
        {
            return;
        }

        bool existed = _connections.ContainsKey(conn.Id);
        bool removed = _connections.TryRemove(conn.Id, out _);

        if (existed)
        {
            _log(removed
                ? TcpLogEntry.InfoKey("pages.socketDebug.log.clientRemoved", ("connId", conn.Id))
                : TcpLogEntry.InfoKey("pages.socketDebug.log.clientRemoveMissing", ("connId", conn.Id)));
        }
        else
        {
            _log(TcpLogEntry.InfoKey("pages.socketDebug.log.clientNotFound", ("connId", conn.Id)));
        }

        string reasonKey = errorCode switch
        {
            0 => "pages.socketDebug.reason.clientClosed",
            10054 => "pages.socketDebug.reason.abnormal",
            _ => string.Empty,
        };

        _log(TcpLogEntry.InfoKey("pages.socketDebug.log.closed",
            ("connId", conn.Id), ("code", errorCode), ("reason", reasonKey)));

        conn.Dispose();
        RaiseClientsChanged();
    }

    /// <summary>
    /// 回推客户端列表（失败吞掉，回调方不得反向抛异常打断收发循环）。
    /// </summary>
    private void RaiseClientsChanged()
    {
        try
        {
            _clientsChanged(GetClients());
        }
        catch (Exception)
        {
        }
    }

    /// <summary>
    /// 单条连接的收发状态。
    /// </summary>
    private sealed class Connection
    {
        /// <summary>
        /// 关闭标记（0=未关闭，1=已关闭），用 Interlocked 保证只生效一次。
        /// </summary>
        private int _closed;

        /// <summary>
        /// 创建一条连接记录并缓存其网络流。
        /// </summary>
        /// <param name="id">连接 ID（字符串形式，对齐前端契约）。</param>
        /// <param name="ip">对端 IP 文本。</param>
        /// <param name="port">对端端口。</param>
        /// <param name="client">已接入的 TCP 客户端。</param>
        public Connection(string id, string ip, int port, TcpClient client)
        {
            Id = id;
            Ip = ip;
            Port = port;
            Client = client;
            Stream = client.GetStream();
            Sequence = Interlocked.Increment(ref s_sequence);
        }

        /// <summary>
        /// 连接序号种子，用于生成稳定的展示顺序。
        /// </summary>
        private static long s_sequence;

        /// <summary>
        /// 连接 ID（字符串形式，对齐前端契约）。
        /// </summary>
        public string Id { get; }

        /// <summary>
        /// 对端 IP 文本。
        /// </summary>
        public string Ip { get; }

        /// <summary>
        /// 对端端口。
        /// </summary>
        public int Port { get; }

        /// <summary>
        /// 稳定排序序号（列表展示顺序用）。
        /// </summary>
        public long Sequence { get; }

        /// <summary>
        /// 底层 TCP 客户端（释放时一并关闭）。
        /// </summary>
        public TcpClient Client { get; }

        /// <summary>
        /// 与对端通信的网络流（构造时缓存，避免重复获取）。
        /// </summary>
        public NetworkStream Stream { get; }

        /// <summary>
        /// 读缓冲（复用，40960 字节）。
        /// </summary>
        public byte[] Buffer { get; } = new byte[ReadBufferSize];

        /// <summary>
        /// 尚未成包的挂起字节。
        /// </summary>
        public List<byte> Pending { get; } = new();

        /// <summary>
        /// 连接是否仍然可用（未断开）。
        /// </summary>
        public bool IsAlive => Volatile.Read(ref _closed) == 0;

        /// <summary>
        /// 标记为已关闭；首次调用返回 <see langword="true"/>，重复调用返回 <see langword="false"/>。
        /// </summary>
        /// <returns>首次调用（真正把连接从可用切到已关闭）返回 <see langword="true"/>；重复调用返回 <see langword="false"/>，保证清理动作只执行一次。</returns>
        public bool MarkClosed() => Interlocked.Exchange(ref _closed, 1) == 0;

        /// <summary>
        /// 释放底层 socket。
        /// </summary>
        public void Dispose()
        {
            try
            {
                Stream.Dispose();
            }
            catch (Exception)
            {
            }

            try
            {
                Client.Dispose();
            }
            catch (Exception)
            {
            }
        }
    }
}
