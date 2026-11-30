// 【模块】src/Yuandl.Services/Network/PortForwardingService.cs
// 【前端入口】经宿主桥接 NativeBridge.PortProxy、NativeBridge.Duplicate 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;

namespace Yuandl.Services.Network;

/// <summary>
/// 一条端口转发日志（🔴 界面文案由前端按词条键渲染，宿主只给键与参数）。
/// </summary>
/// <param name="Id">规则主键。</param>
/// <param name="MessageKey">词条键（完整路径，如 <c>pages.portProxy.log.listening</c>）。</param>
/// <param name="MessageParams">词条占位符参数。</param>
/// <param name="Detail">原始诊断文本（异常原文等数据，不直接上屏）。</param>
internal sealed record PortForwardLogEntry(
    int Id,
    string? MessageKey = null,
    Dictionary<string, string>? MessageParams = null,
    string? Detail = null);

/// <summary>
/// 端口转发服务：把「本地端口」的 TCP 流量双向转发到「远程主机:端口」。
/// </summary>
/// <remarks>
/// <para>
/// 转发链路：<c>TcpListener</c> 接受连接 → 另起 <c>TcpClient</c> 连远程 → 两条
/// <c>ForwardDataAsync</c>（8 KB 缓冲）互相搬运；<c>ConfigureSocket</c> 设置
/// <c>NoDelay / KeepAlive / ReuseAddress / 60 秒收发超时</c>。
/// </para>
/// <para>
/// <b>转发器跨页面导航存活</b>：服务是 DI 单例，页面卸载<b>不停转发</b> ——
/// 否则"配好规则、切走页面"就会静默断流。
/// </para>
/// <para>
/// <b>要点</b>：
/// </para>
/// <list type="number">
/// <item><see cref="StartForwarding"/> 返回是否真的监听起来，页面据此定状态
///       （端口被占时启动失败不能显示"运行中"）。</item>
/// <item>启动失败时<b>移除</b>字典里的登记，避免留下"已启动"的僵尸记录
///       （否则后续 <c>Stop</c> 取消一个从未监听的 listener，且重复启动时
///       <c>TryAdd</c> 静默失败导致第二次真的没监听起来）。</item>
/// <item>新增 <see cref="GetRunningIds"/>，页面挂载时用真实运行集合回填状态。</item>
/// </list>
/// <para>
/// <b>日志归档</b>：经 <see cref="Message"/> 事件交给桥接层，转成 <c>portproxy.log</c>
/// 消息推给页面。时间戳前缀（<c>[HH:mm:ss.fff] [id] </c>）属展示格式，由 Vue 拼
/// （宿主只回 id 与事实文本）。
/// </para>
/// </remarks>
internal sealed class PortForwardingService : IDisposable
{
    /// <summary>
    /// 单个转发器：监听器 + 取消令牌。
    /// </summary>
    /// <param name="Listener">本条转发使用的监听器，接受客户端后桥接两端流量。</param>
    /// <param name="Cancellation">停止该条转发时触发的取消令牌。</param>
    /// <returns>登记进转发表、按端口 Id 索引的单条转发记录。</returns>
    private readonly record struct Forwarder(TcpListener Listener, CancellationTokenSource Cancellation);

    private readonly ConcurrentDictionary<int, Forwarder> _forwarders = new();

    /// <summary>
    /// 转发日志（每行一次）。
    /// </summary>
    /// <remarks>
    /// 可能在<b>任意线程</b>触发（接收/转发循环都在线程池上），订阅方需自行编组。
    /// </remarks>
    public event Action<PortForwardLogEntry>? Message;

    /// <summary>
    /// 端口号是否合法（1-65535）。
    /// </summary>
    /// <param name="port">端口号。</param>
    /// <returns>在 1-65535 之间为 <c>true</c>。</returns>
    public static bool ValidatePort(int port) => port is >= 1 and <= 65535;

    /// <summary>
    /// 探测端口是否已被占用。
    /// </summary>
    /// <remarks>
    /// 试着用 <c>IPAddress.Any</c> 绑一下，能绑上就说明没人占。
    /// </remarks>
    /// <param name="port">端口号。</param>
    /// <returns><c>true</c> 表示已被占用（绑定抛 <see cref="SocketException"/>）。</returns>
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

    /// <summary>
    /// 当前正在转发的规则 ID 集合（页面挂载时对齐状态用）。
    /// </summary>
    /// <returns>规则 ID 升序列表；无转发时为空列表。</returns>
    public List<int> GetRunningIds() => _forwarders.Keys.OrderBy(id => id).ToList();

    /// <summary>
    /// 指定规则是否正在转发。
    /// </summary>
    /// <param name="id">规则 ID。</param>
    /// <returns><c>true</c> 表示该规则已登记且在监听。</returns>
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
            LogKey(id, "pages.portProxy.log.invalidPort");
            return false;
        }

        var listener = new TcpListener(IPAddress.Any, localPortNumber);
        var cancellation = new CancellationTokenSource();

        if (!_forwarders.TryAdd(id, new Forwarder(listener, cancellation)))
        {
            // 已在跑：不要重复监听
            cancellation.Dispose();
            LogKey(id, "pages.portProxy.log.alreadyRunning", ("id", id));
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
            LogKey(id, "pages.portProxy.log.startFailed", ("detail", ex.Message));
            return false;
        }

        LogKey(id, "pages.portProxy.log.listening", ("port", localPortNumber));
        _ = AcceptLoopAsync(id, listener, cancellation.Token, remoteHost, remotePortNumber);
        return true;
    }

    /// <summary>
    /// 停止一条转发规则。
    /// </summary>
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
            LogKey(id, "pages.portProxy.log.stopped", ("id", id));
        }
        catch (Exception ex)
        {
            LogKey(id, "pages.portProxy.log.stopFailed", ("detail", ex.Message));
        }
        finally
        {
            forwarder.Cancellation.Dispose();
        }
    }

    /// <summary>
    /// 停止全部转发（宿主退出时调用）。
    /// </summary>
    public void StopAll()
    {
        foreach (int id in GetRunningIds())
        {
            StopForwarding(id);
        }
    }

    /// <summary>
    /// 释放资源。
    /// </summary>
    public void Dispose() => StopAll();

    // 内部：接受连接与双向搬运

    /// <summary>
    /// 接受连接的主循环。
    /// </summary>
    /// <param name="id">规则 ID（用于日志）。</param>
    /// <param name="listener">已启动的本地监听器。</param>
    /// <param name="token">停止令牌；取消时正常退出。</param>
    /// <param name="remoteHost">远程主机。</param>
    /// <param name="remotePort">远程端口。</param>
    private async Task AcceptLoopAsync(int id, TcpListener listener, CancellationToken token, string remoteHost, int remotePort)
    {
        while (!token.IsCancellationRequested)
        {
            TcpClient? clientSocket = null;
            TcpClient? forwardSocket = null;

            try
            {
                clientSocket = await listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
                LogKey(id, "pages.portProxy.log.clientAccepted");

                forwardSocket = new TcpClient();
                await forwardSocket.ConnectAsync(remoteHost, remotePort, token).ConfigureAwait(false);
                LogKey(id, "pages.portProxy.log.remoteConnecting",
                    ("host", remoteHost), ("port", remotePort));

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
                LogKey(id, "pages.portProxy.log.connectFailed", ("detail", ex.Message));
                clientSocket?.Close();
                forwardSocket?.Close();
            }
        }
    }

    /// <summary>
    /// 处理一对已建立的连接。
    /// </summary>
    /// <param name="clientSocket">本地接入的连接。</param>
    /// <param name="forwardSocket">到远程主机的连接。</param>
    /// <param name="id">规则 ID（用于日志）。</param>
    /// <param name="token">停止令牌。</param>
    private async Task HandleClientConnectionAsync(TcpClient clientSocket, TcpClient forwardSocket, int id, CancellationToken token)
    {
        try
        {
            using NetworkStream clientStream = clientSocket.GetStream();
            using NetworkStream forwardStream = forwardSocket.GetStream();

            Task clientToForward = ForwardDataAsync(clientStream, forwardStream, "clientToServer", id, token);
            Task forwardToClient = ForwardDataAsync(forwardStream, clientStream, "serverToClient", id, token);

            await Task.WhenAny(clientToForward, forwardToClient).ConfigureAwait(false);

            try { clientStream.Close(); } catch { /* 关闭失败无关紧要 */ }
            try { forwardStream.Close(); } catch { /* 同上 */ }
            try { clientSocket.Close(); } catch { /* 同上 */ }
            try { forwardSocket.Close(); } catch { /* 同上 */ }
        }
        catch (Exception ex)
        {
            LogKey(id, "pages.portProxy.log.handleFailed", ("detail", ex.Message));
        }
    }

    /// <summary>
    /// 单向搬运循环（8 KB 缓冲）。
    /// </summary>
    /// <param name="source">数据来源流。</param>
    /// <param name="destination">数据目标流。</param>
    /// <param name="direction">方向标识（<c>clientToServer</c> / <c>serverToClient</c>，用于日志词条）。</param>
    /// <param name="id">规则 ID（用于日志）。</param>
    /// <param name="token">停止令牌。</param>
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
                    LogKey(id, "pages.portProxy.log.readInterrupted",
                        ("direction", $"pages.portProxy.direction.{direction}"));
                    break;
                }

                if (bytesRead == 0)
                {
                    LogKey(id, "pages.portProxy.log.closed",
                        ("direction", $"pages.portProxy.direction.{direction}"));
                    break;
                }

                try
                {
                    await destination.WriteAsync(buffer.AsMemory(0, bytesRead), token).ConfigureAwait(false);
                    await destination.FlushAsync(token).ConfigureAwait(false);
                    LogKey(id, "pages.portProxy.log.transferred",
                        ("direction", $"pages.portProxy.direction.{direction}"),
                        ("bytes", bytesRead));
                }
                catch (IOException ex) when (ex.InnerException is SocketException)
                {
                    LogKey(id, "pages.portProxy.log.writeInterrupted",
                        ("direction", $"pages.portProxy.direction.{direction}"));
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            LogKey(id, "pages.portProxy.log.canceled",
                ("direction", $"pages.portProxy.direction.{direction}"));
        }
        catch (Exception ex)
        {
            LogKey(id, "pages.portProxy.log.transferFailed", ("detail", ex.Message));
        }
    }

    /// <summary>
    /// 套接字参数配置。
    /// </summary>
    /// <param name="client">要配置的连接（NoDelay/KeepAlive/ReuseAddress 与 60 秒收发超时）。</param>
    private static void ConfigureSocket(TcpClient client)
    {
        client.NoDelay = true;
        client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
        client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        client.SendTimeout = 60000;
        client.ReceiveTimeout = 60000;
    }

    /// <summary>
    /// 派发一条日志（订阅方负责编组）。
    /// </summary>
    /// <param name="id">规则 ID，会写入条目的 <c>Id</c>。</param>
    /// <param name="entry">日志条目（词条键/参数或原始文本）。</param>
    private void Log(int id, PortForwardLogEntry entry)
    {
        try
        {
            Message?.Invoke(entry with { Id = id });
        }
        catch
        {
            // 订阅方自己的异常不应影响转发循环
        }
    }

    /// <summary>
    /// 派发一条**模板**日志（词条键 + 参数）。
    /// </summary>
    /// <param name="id">规则 ID。</param>
    /// <param name="messageKey">前端词条键，如 <c>pages.portProxy.log.listening</c>。</param>
    /// <param name="parameters">词条占位符参数，值会调用 <c>ToString()</c>，<c>null</c> 转为空串。</param>
    private void LogKey(int id, string messageKey, params (string Key, object? Value)[] parameters)
    {
        var messageParams = new Dictionary<string, string>(parameters.Length);
        foreach ((string key, object? value) in parameters)
        {
            messageParams[key] = value?.ToString() ?? string.Empty;
        }

        Log(id, new PortForwardLogEntry(id, messageKey, messageParams));
    }
}
