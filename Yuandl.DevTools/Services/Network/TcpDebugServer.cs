using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Yuandl.DevTools.Services.Network;

/// <summary>
/// TCP 调试**服务端** —— 复刻旧工程 <c>SocketPage.xaml.cs</c> + HPSocket <c>TcpServer&lt;string&gt;</c> 的语义。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么不用 HPSocket</b>：本轮先用真实 HPSocket 6.0.3 搭了语义预言机（<c>tools/_probe-hp</c>），
/// 实测确认 <c>TextDataReceiveAdapter</c>（<c>TerminatorDataReceiveAdapter&lt;string&gt;</c> +
/// UTF-8 <c>\r\n</c> 终止符）的全部关键行为都能用 BCL <c>TcpListener</c>/<c>TcpClient</c> 精确复刻：
/// ① 只有收全 <c>\r\n</c> 才回调（拆包重组正确）；② 一次写入 <c>a\r\nb\r\n</c> 触发两次回调（粘包拆分正确）。
/// 二者是「按终止符切包」的本质，与实现无关，故**零新包**改用 BCL。
/// </para>
/// <para>
/// <b>实测到的旧版缺陷</b>（已登记到 README §7 差异表）：
/// 旧 <c>OnParseRequestBody</c> 原样 echo <c>Encoding.UTF8.GetBytes(obj)</c>，**不带终止符**。
/// 用旧版自带的 SocketClient（同款 <c>\r\n</c> 终止符适配器）去连，客户端永远等不到终止符 →
/// 「接收到的数据」一行都不会打印 —— 即旧版的回显演示链路本身是断的。
/// 本实现默认 <b>补回 <c>\r\n</c></b>（<see cref="TcpDebugServer"/> 构造参数的 <c>appendTerminatorToEcho</c>，
/// 默认 <see langword="true"/>），传 <see langword="false"/> 可精确复现旧行为做对照。
/// </para>
/// <para>
/// <b>线程约定</b>：所有回调（日志 / 连接列表 / 状态）都在后台线程触发，
/// 由调用方（桥接层）负责切 UI 线程与消息回推。
/// </para>
/// </remarks>
public sealed class TcpDebugServer : IDisposable
{
    /// <summary>读缓冲大小（复刻旧版 <c>server.SocketBufferSize = 40960</c>）。</summary>
    private const int ReadBufferSize = 40960;

    /// <summary>
    /// 单连接未成包的挂起字节上限。
    /// </summary>
    /// <remarks>
    /// 旧版由 HPSocket 内部缓冲、无上限。这里加防御上限：对端一直不发 <c>\r\n</c> 时不至于吃光内存；
    /// 触顶即记错误日志并断开（属**新增**行为，已登记 README §7 差异表）。
    /// </remarks>
    private const int MaxPendingBytes = 8 * 1024 * 1024;

    /// <summary>包终止符 <c>\r\n</c>（复刻 <c>TextDataReceiveAdapter</c> 的 <c>Encoding.UTF8.GetBytes("\r\n")</c>）。</summary>
    private static readonly byte[] Terminator = { 0x0D, 0x0A };

    private readonly Action<TcpLogEntry> _log;
    private readonly Action<IReadOnlyList<TcpConnectionInfo>> _clientsChanged;
    private readonly bool _appendTerminatorToEcho;

    /// <summary>当前连接（connId → 连接）。键为字符串以对齐前端契约。</summary>
    private readonly ConcurrentDictionary<string, Connection> _connections = new(StringComparer.Ordinal);

    private readonly object _gate = new();

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptTask;

    private long _connIdSeed;
    private string _address = string.Empty;
    private int _port;

    /// <summary>
    /// 构造服务端。
    /// </summary>
    /// <param name="log">日志回调（后台线程触发）。</param>
    /// <param name="clientsChanged">客户端列表变化回调（后台线程触发）。</param>
    /// <param name="appendTerminatorToEcho">
    /// 回显时是否补 <c>\r\n</c>。<see langword="true"/>（默认）= 修正旧版缺陷；
    /// <see langword="false"/> = 精确复现旧行为（对端同款适配器时收不到回显）。
    /// </param>
    public TcpDebugServer(
        Action<TcpLogEntry> log,
        Action<IReadOnlyList<TcpConnectionInfo>> clientsChanged,
        bool appendTerminatorToEcho = true)
    {
        _log = log;
        _clientsChanged = clientsChanged;
        _appendTerminatorToEcho = appendTerminatorToEcho;
    }

    /// <summary>是否正在监听。</summary>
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

    /// <summary>实际监听的 IP 文本（未启动时为空串）。</summary>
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

    /// <summary>实际监听的端口（未启动时为 0）。</summary>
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
    /// 开始监听（转录旧版 <c>StartBtn_Click</c> 的启动分支 + <c>OnPrepareListen</c>）。
    /// </summary>
    /// <param name="ip">监听 IP（旧版 <c>ViewModel.ServerIp</c>，默认 127.0.0.1）。</param>
    /// <param name="port">端口；<c>0</c> 会被替换为 <c>902</c>（旧版硬编码兜底）。</param>
    public TcpOperationResult Start(string ip, int port)
    {
        string address = string.IsNullOrWhiteSpace(ip) ? "127.0.0.1" : ip.Trim();
        int actualPort = port == 0 ? 902 : port;

        if (!IPAddress.TryParse(address, out IPAddress? parsed))
        {
            // 旧版此处是「静默失败」（Start() 返回 false 但两条分支都没写日志），
            // 新实现改为明确报错并记日志（差异已登记 README §7 差异表）。
            _log(TcpLogEntry.Error($"无法解析监听 IP 地址：{address}"));
            return TcpOperationResult.Fail("InvalidIp", $"无法解析监听 IP 地址：{address}");
        }

        lock (_gate)
        {
            if (_listener is not null)
            {
                return TcpOperationResult.Fail("AlreadyRunning", "服务已在监听中");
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
                _log(TcpLogEntry.Error($"Socket服务启动失败，错误信息：{ex.Message}"));
                return TcpOperationResult.Fail("StartFailed", ex.Message);
            }
        }

        // 旧版在 OnPrepareListen 里打印；此处等 Start 成功后打印等价内容
        _log(TcpLogEntry.Info($"Socket服务端已开启并监听，IP：{_address} 端口：{_port}"));
        return TcpOperationResult.Success;
    }

    /// <summary>
    /// 停止监听并断开全部连接（转录旧版 <c>StopAsync()</c> + <c>OnShutdown</c>）。
    /// </summary>
    /// <remarks>
    /// 旧版停止时逐条触发 <c>OnClose</c> 与 <c>OnShutdown</c> 的**先后顺序未实测**，
    /// 这里取「先逐条断开、后打印服务关闭」，顺序为推断。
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
            return TcpOperationResult.Fail("NotRunning", "服务未在监听中");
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
                // 停止过程中的异常一律忽略（旧版同样不处理）
            }
        }

        cts?.Dispose();
        _log(TcpLogEntry.Info("Socket服务关闭"));
        RaiseClientsChanged();
        return TcpOperationResult.Success;
    }

    /// <summary>取当前全部连接（对应旧版 <c>server.GetAllConnectionIds()</c> 的可读版本）。</summary>
    public IReadOnlyList<TcpConnectionInfo> GetClients() =>
        _connections.Values
            .OrderBy(c => c.Sequence)
            .Select(c => new TcpConnectionInfo(c.Id, c.Ip, c.Port))
            .ToList();

    /// <summary>
    /// 向全部连接广播一条文本（转录旧版 <c>SendBtn_Click</c>，含逐字日志文案与换行结构）。
    /// </summary>
    /// <param name="message">要广播的文本；空串按旧版报错。</param>
    public TcpOperationResult Broadcast(string message)
    {
        if (string.IsNullOrEmpty(message))
        {
            _log(TcpLogEntry.Error("发送信息不可为空！"));
            return TcpOperationResult.Fail("EmptyMessage", "发送信息不可为空！");
        }

        // 旧版：Encoding.UTF8.GetBytes(sendMsg + "\r\n")
        byte[] bytes = Encoding.UTF8.GetBytes(message + "\r\n");

        var builder = new StringBuilder();
        builder.AppendLine(string.Concat("TCPServer服务器广播了内容：“", message, "”"));

        Connection[] snapshot = _connections.Values.OrderBy(c => c.Sequence).ToArray();
        builder.AppendLine($"  客户端个数为{snapshot.Length}；客户端接收结果如下：");

        foreach (Connection conn in snapshot)
        {
            if (!conn.IsAlive || !_connections.ContainsKey(conn.Id))
            {
                // 旧版：GetLocalAddress 失败 → 视为连接已断开
                builder.AppendLine(string.Concat($"    客户端[{conn.Id}]", ",接收结果：失败！连接已断开！"));
                continue;
            }

            try
            {
                Send(conn, bytes);
            }
            catch (Exception ex)
            {
                builder.AppendLine(string.Concat($"    客户端[{conn.Id}]", ",接收结果：失败！ 错误信息：", ex.Message));
            }
        }

        // 旧版把整块交给 ConsoleWriteLog，故日志正文内嵌换行、只带一个时间戳前缀
        _log(TcpLogEntry.Info(builder.ToString()));
        return TcpOperationResult.Success;
    }

    /// <summary>释放（停止监听并断开全部连接）。</summary>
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

    // ---------------------------------------------------------------------
    // 接入 / 收包
    // ---------------------------------------------------------------------

    /// <summary>接受连接循环（对应旧版 <c>OnAccept</c> + <c>OnHandShake</c>）。</summary>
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
                _log(TcpLogEntry.Error($"接受连接失败，错误信息：{ex.Message}"));
                continue;
            }

            // 旧版 SendPolicy.Direct：直发不缓冲，等价于关闭 Nagle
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

            // 旧版在 OnHandShake 里加入列表并打印（非 SSL 的 TCP 在 OnAccept 后立即触发）
            RaiseClientsChanged();
            _log(TcpLogEntry.Info($"新的Socket Client IP：{ip} 端口：{port} connId：{connId}"));

            _ = Task.Run(() => ReadLoopAsync(conn, token), CancellationToken.None);
        }
    }

    /// <summary>单连接读取循环：按 <c>\r\n</c> 切包 → 记日志 → 回显。</summary>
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
            _log(TcpLogEntry.Error(ex.Message));
            CloseConnection(conn, errorCode: 10054);
        }
    }

    /// <summary>
    /// 把新到的字节并入挂起缓冲，并按终止符切出完整包逐一处理。
    /// </summary>
    /// <remarks>
    /// 与 <c>TerminatorDataReceiveAdapter&lt;string&gt;</c> 语义一致：只有凑齐 <c>\r\n</c> 才回调，
    /// 且一段数据里的多个包要**逐个**回调（实测 HPSocket 一次写 <c>a\r\nb\r\n</c> 触发两次回调）。
    /// </remarks>
    private void DispatchMessages(Connection conn, byte[] data, int count)
    {
        conn.Pending.AddRange(data.AsSpan(0, count).ToArray());

        if (conn.Pending.Count > MaxPendingBytes)
        {
            _log(TcpLogEntry.Error($"接收缓冲超过 {MaxPendingBytes} 字节仍未收到包终止符，连接被关闭。"));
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

            // 转录旧版 OnParseRequestBody
            _log(TcpLogEntry.Info($"接收的数据：{payload}"));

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
                _log(TcpLogEntry.Error(ex.Message));
                return;
            }
        }
    }

    /// <summary>在挂起缓冲中查找终止符位置（未找到返回 -1）。</summary>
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
    /// 发送字节并记录 <c>OnSend</c> 日志（转录旧版 <c>OnSend</c> 的格式串）。
    /// </summary>
    /// <param name="conn">目标连接。</param>
    /// <param name="data">实际发送的字节（含可能的终止符）。</param>
    /// <param name="loggedText">日志中「数据内容」显示文本；缺省为按发送字节解码。</param>
    /// <remarks>
    /// 旧版 <c>OnSend</c> 把 <c>sender.Address</c>/<c>sender.Port</c> 写进日志 —— 那是**服务端自身**的
    /// 监听地址（不是对端），属旧版措辞，照原样保留。
    /// 差异：回显补了终止符时，日志只显示正文（不含我们补的 <c>\r\n</c>），避免日志出现莫名空行。
    /// </remarks>
    private void Send(Connection conn, byte[] data, string? loggedText = null)
    {
        conn.Stream.Write(data, 0, data.Length);
        conn.Stream.Flush();

        _log(TcpLogEntry.Info(string.Format(
            "TCP服务器发送数据到客户端[{0}]{1}:{2};数据内容[长度{3}]：{4}",
            conn.Id,
            _address,
            _port,
            data.Length,
            loggedText ?? Encoding.UTF8.GetString(data))));
    }

    /// <summary>
    /// 断开一条连接并记录旧版 <c>OnClose</c> 的全部日志。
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
                ? TcpLogEntry.Info($"SocketClientList成功移除connId：{conn.Id}")
                : TcpLogEntry.Info($"SocketClientList移除失败connId：{conn.Id}"));
        }
        else
        {
            // 旧版原文即为 SocketClientListr（多一个 r 的笔误），照原样保留
            _log(TcpLogEntry.Info($"SocketClientListr找不到connId：{conn.Id}"));
        }

        string errorMsg = errorCode switch
        {
            0 => "客户端主动断开",
            10054 => "客户端异常断开",
            _ => string.Empty,
        };

        _log(TcpLogEntry.Info($"Socket Client连接断开 connId：{conn.Id} errorCode：{errorCode} {errorMsg}"));

        conn.Dispose();
        RaiseClientsChanged();
    }

    /// <summary>回推客户端列表（失败吞掉，回调方不得反向抛异常打断收发循环）。</summary>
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

    /// <summary>单条连接的收发状态。</summary>
    private sealed class Connection
    {
        private int _closed;

        public Connection(string id, string ip, int port, TcpClient client)
        {
            Id = id;
            Ip = ip;
            Port = port;
            Client = client;
            Stream = client.GetStream();
            Sequence = Interlocked.Increment(ref s_sequence);
        }

        private static long s_sequence;

        public string Id { get; }

        public string Ip { get; }

        public int Port { get; }

        /// <summary>稳定排序序号（列表展示顺序用）。</summary>
        public long Sequence { get; }

        public TcpClient Client { get; }

        public NetworkStream Stream { get; }

        /// <summary>读缓冲（复用，40960 字节）。</summary>
        public byte[] Buffer { get; } = new byte[ReadBufferSize];

        /// <summary>尚未成包的挂起字节。</summary>
        public List<byte> Pending { get; } = new();

        /// <summary>连接是否仍然可用（未断开）。</summary>
        public bool IsAlive => Volatile.Read(ref _closed) == 0;

        /// <summary>标记为已关闭；首次调用返回 <see langword="true"/>，重复调用返回 <see langword="false"/>。</summary>
        public bool MarkClosed() => Interlocked.Exchange(ref _closed, 1) == 0;

        /// <summary>释放底层 socket。</summary>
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
