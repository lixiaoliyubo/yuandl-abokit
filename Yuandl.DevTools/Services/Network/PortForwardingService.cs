using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;

namespace Yuandl.DevTools.Services.Network;

/// <summary>
/// 端口转发服务：把「本地端口」的 TCP 流量双向转发到「远程主机:端口」。
/// </summary>
/// <remarks>
/// <para>
/// 逐行搬运自旧工程 <c>Yuandl.Extensions/Services/PortForwardingService.cs</c>：
/// <c>TcpListener</c> 接受连接 → 另起 <c>TcpClient</c> 连远程 → 两条
/// <c>ForwardDataAsync</c>（8 KB 缓冲）互相搬运；<c>ConfigureSocket</c> 的
/// <c>NoDelay / KeepAlive / ReuseAddress / 60 秒收发超时</c>、
/// 以及<b>全部日志文案</b>（"开始监听端口 N"、"接受新的客户端连接"、
/// "客户端 -> 服务器 传输: N 字节"…）都保持原样。
/// </para>
/// <para>
/// <b>转发器跨页面导航存活</b>：旧版 <c>PortProxyPageViewModel.Destroy</c> 只退订事件、清空列表，
/// 服务是 DI 单例，<b>转发本身继续在后台跑</b>。新架构同样把会话留宿主侧、页面卸载不停转发 ——
/// 否则"配好规则、切走页面"就会静默断流，与旧版行为不符。
/// </para>
/// <para>
/// <b>差异（已登记，逐条）</b>：
/// </para>
/// <list type="number">
/// <item><see cref="StartForwarding"/> 返回是否真的监听起来：旧版是
///       <c>_ = StartForwarding(...)</c> 火忘式调用，页面**先**把状态改成"运行中"再启动，
///       端口被占时启动其实失败了，界面却显示运行中。新版回一个布尔，页面据此定状态。</item>
/// <item>启动失败时<b>移除</b>字典里的登记：旧版 <c>TryAdd</c> 在 <c>listener.Start()</c> 之前，
///       Start 抛异常后那条"已启动"记录会永远留在字典里（后续 <c>Stop</c> 取消一个从未监听的
///       listener，且重复启动时 <c>TryAdd</c> 静默失败导致第二次真的没监听起来）。</item>
/// <item>新增 <see cref="GetRunningIds"/>：旧版 <c>OnReload</c> 一律把 <c>Status</c> 置
///       <c>false</c>，于是"切走再切回"页面就显示全部已停止 —— 而转发其实还在跑。
///       新版挂载时用真实运行集合回填状态。</item>
/// </list>
/// <para>
/// <b>日志归档</b>：旧版经 <c>EventService</c> 在应用内分发 <c>PortProxyMessage</c>；
/// 新版经 <see cref="Message"/> 事件交给桥接层，转成 <c>portproxy.log</c> 消息推给页面。
/// 时间戳前缀（<c>[HH:mm:ss.fff] [id] </c>）属展示格式，由 Vue 拼（宿主只回 id 与事实文本）。
/// </para>
/// </remarks>
internal sealed class PortForwardingService : IDisposable
{
    /// <summary>单个转发器：监听器 + 取消令牌。</summary>
    private readonly record struct Forwarder(TcpListener Listener, CancellationTokenSource Cancellation);

    private readonly ConcurrentDictionary<int, Forwarder> _forwarders = new();

    /// <summary>
    /// 转发日志（每行一次）。参数为「规则 ID」与「日志正文」。
    /// </summary>
    /// <remarks>
    /// 可能在<b>任意线程</b>触发（接收/转发循环都在线程池上），订阅方需自行编组。
    /// </remarks>
    public event Action<int, string>? Message;

    /// <summary>端口号是否合法（1-65535）。</summary>
    /// <param name="port">端口号。</param>
    public static bool ValidatePort(int port) => port is >= 1 and <= 65535;

    /// <summary>
    /// 探测端口是否已被占用。
    /// </summary>
    /// <remarks>实现与旧版一致：试着用 <c>IPAddress.Any</c> 绑一下，能绑上就说明没人占。</remarks>
    /// <param name="port">端口号。</param>
    public static bool IsPortInUse(int port)
    {
        try
        {
            using var probe = new TcpListener(IPAddress.Any, port);
            probe.Start();
            probe.Stop();
            return false;
        }
        catch (SocketException)
        {
            return true;
        }
    }

    /// <summary>当前正在转发的规则 ID 集合（页面挂载时对齐状态用）。</summary>
    public List<int> GetRunningIds() => _forwarders.Keys.OrderBy(id => id).ToList();

    /// <summary>指定规则是否正在转发。</summary>
    /// <param name="id">规则 ID。</param>
    public bool IsRunning(int id) => _forwarders.ContainsKey(id);

    /// <summary>
    /// 启动一条转发规则。
    /// </summary>
    /// <param name="id">规则 ID（用于日志与停止）。</param>
    /// <param name="localPort">本地监听端口。</param>
    /// <param name="remoteHost">远程主机。</param>
    /// <param name="remotePort">远程端口。</param>
    /// <returns>是否已开始监听。</returns>
    public bool StartForwarding(int id, string localPort, string remoteHost, string remotePort)
    {
        if (!int.TryParse(localPort, out int localPortNumber) || !int.TryParse(remotePort, out int remotePortNumber))
        {
            Log(id, "端口格式无效");
            return false;
        }

        var listener = new TcpListener(IPAddress.Any, localPortNumber);
        var cancellation = new CancellationTokenSource();

        if (!_forwarders.TryAdd(id, new Forwarder(listener, cancellation)))
        {
            // 已在跑：不要重复监听（旧版这里会静默失败并留下两个监听器对象）
            cancellation.Dispose();
            Log(id, $"端口转发错误: 规则 {id} 已在运行");
            return false;
        }

        try
        {
            listener.Start();
        }
        catch (Exception ex)
        {
            // 差异 2：启动失败要把登记撤掉，否则状态永远"在跑"
            _forwarders.TryRemove(id, out _);
            cancellation.Dispose();
            Log(id, $"端口转发错误: {ex.Message}");
            return false;
        }

        Log(id, $"开始监听端口 {localPortNumber}");
        _ = AcceptLoopAsync(id, listener, cancellation.Token, remoteHost, remotePortNumber);
        return true;
    }

    /// <summary>停止一条转发规则。</summary>
    /// <param name="id">规则 ID。</param>
    public void StopForwarding(int id)
    {
        if (!_forwarders.TryRemove(id, out Forwarder forwarder))
        {
            return;
        }

        try
        {
            forwarder.Cancellation.Cancel();
            forwarder.Listener.Stop();
            Log(id, $"已停止端口转发 ID:{id}");
        }
        catch (Exception ex)
        {
            Log(id, $"停止转发时出错: {ex.Message}");
        }
        finally
        {
            forwarder.Cancellation.Dispose();
        }
    }

    /// <summary>停止全部转发（宿主退出时调用）。</summary>
    public void StopAll()
    {
        foreach (int id in GetRunningIds())
        {
            StopForwarding(id);
        }
    }

    /// <summary>释放资源。</summary>
    public void Dispose() => StopAll();

    // ---------------------------------------------------------------------
    // 内部：接受连接与双向搬运
    // ---------------------------------------------------------------------

    /// <summary>接受连接的主循环（对应旧版 <c>StartForwarding</c> 里的 <c>while</c> 体）。</summary>
    private async Task AcceptLoopAsync(int id, TcpListener listener, CancellationToken token, string remoteHost, int remotePort)
    {
        while (!token.IsCancellationRequested)
        {
            TcpClient? clientSocket = null;
            TcpClient? forwardSocket = null;

            try
            {
                clientSocket = await listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
                Log(id, "接受新的客户端连接");

                forwardSocket = new TcpClient();
                await forwardSocket.ConnectAsync(remoteHost, remotePort, token).ConfigureAwait(false);
                Log(id, $"连接到远程主机 {remoteHost}:{remotePort}");

                ConfigureSocket(clientSocket);
                ConfigureSocket(forwardSocket);

                _ = HandleClientConnectionAsync(clientSocket, forwardSocket, id, token);
            }
            catch (OperationCanceledException)
            {
                // 停止转发时的正常退出路径
                clientSocket?.Close();
                forwardSocket?.Close();
                break;
            }
            catch (Exception ex)
            {
                Log(id, $"连接错误: {ex.Message}");
                clientSocket?.Close();
                forwardSocket?.Close();
            }
        }
    }

    /// <summary>处理一对已建立的连接（对应旧版 <c>HandleClientConnection</c>）。</summary>
    private async Task HandleClientConnectionAsync(TcpClient clientSocket, TcpClient forwardSocket, int id, CancellationToken token)
    {
        try
        {
            using NetworkStream clientStream = clientSocket.GetStream();
            using NetworkStream forwardStream = forwardSocket.GetStream();

            Task clientToForward = ForwardDataAsync(clientStream, forwardStream, "客户端 -> 服务器", id, token);
            Task forwardToClient = ForwardDataAsync(forwardStream, clientStream, "服务器 -> 客户端", id, token);

            await Task.WhenAny(clientToForward, forwardToClient).ConfigureAwait(false);

            try { clientStream.Close(); } catch { /* 关闭失败无关紧要 */ }
            try { forwardStream.Close(); } catch { /* 同上 */ }
            try { clientSocket.Close(); } catch { /* 同上 */ }
            try { forwardSocket.Close(); } catch { /* 同上 */ }
        }
        catch (Exception ex)
        {
            Log(id, $"连接处理错误: {ex.Message}");
        }
    }

    /// <summary>单向搬运循环（对应旧版 <c>ForwardDataAsync</c> 的 8 KB 缓冲）。</summary>
    private async Task ForwardDataAsync(NetworkStream source, NetworkStream destination, string direction, int id, CancellationToken token)
    {
        byte[] buffer = new byte[8192];
        try
        {
            while (!token.IsCancellationRequested)
            {
                int bytesRead;
                try
                {
                    bytesRead = await source.ReadAsync(buffer, token).ConfigureAwait(false);
                }
                catch (IOException ex) when (ex.InnerException is SocketException)
                {
                    Log(id, $"数据读取中断: {direction}");
                    break;
                }

                if (bytesRead == 0)
                {
                    Log(id, $"连接关闭: {direction}");
                    break;
                }

                try
                {
                    await destination.WriteAsync(buffer.AsMemory(0, bytesRead), token).ConfigureAwait(false);
                    await destination.FlushAsync(token).ConfigureAwait(false);
                    Log(id, $"{direction} 传输: {bytesRead} 字节");
                }
                catch (IOException ex) when (ex.InnerException is SocketException)
                {
                    Log(id, $"数据写入中断: {direction}");
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            Log(id, $"传输已取消: {direction}");
        }
        catch (Exception ex)
        {
            Log(id, $"数据传输错误: {ex.Message}");
        }
    }

    /// <summary>套接字参数（逐字搬运旧版）。</summary>
    private static void ConfigureSocket(TcpClient client)
    {
        client.NoDelay = true;
        client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
        client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        client.SendTimeout = 60000;
        client.ReceiveTimeout = 60000;
    }

    /// <summary>派发一条日志（订阅方负责编组）。</summary>
    private void Log(int id, string message)
    {
        try
        {
            Message?.Invoke(id, message);
        }
        catch
        {
            // 订阅方自己的异常不应影响转发循环
        }
    }
}
