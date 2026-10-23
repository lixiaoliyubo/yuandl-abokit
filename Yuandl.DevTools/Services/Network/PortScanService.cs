using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace Yuandl.DevTools.Services.Network;

/// <summary>
/// 端口扫描服务 —— TCP Connect 探测目标主机的端口开放情况。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么用 TCP Connect 而不是 SYN 扫描</b>：SYN 半开扫描需要原始套接字
/// （<c>SOCK_RAW</c> + 管理员权限），在 WPF 宿主里既提升权限要求又易被防火墙
/// 判定为攻击行为。TCP Connect 走普通 <c>Socket.ConnectAsync</c>，无需提权，
/// 语义也更直白：连得上 = 有服务在监听。
/// </para>
/// <para>
/// <b>并发模型</b>：默认 200 并发 + 单端口 800ms 超时。整段扫描从线程池跑，
/// 用 <see cref="SemaphoreSlim"/> 限流，避免一次性创建上万个 socket 打爆句柄表。
/// </para>
/// <para>
/// <b>结果只回开着的端口</b>：65535 个端口全量返回没有意义（前端渲染不动），
/// 关的/超时的只在统计里计数。
/// </para>
/// </remarks>
public sealed class PortScanService
{
    /// <summary>单端口探测结果</summary>
    public sealed class PortScanHit
    {
        /// <summary>端口号</summary>
        public int Port { get; init; }

        /// <summary>连接耗时（毫秒）</summary>
        public long ElapsedMs { get; init; }

        /// <summary>常见服务名（按端口号猜，仅作提示）</summary>
        public string Guess { get; init; } = "";

        /// <summary>从 socket 读到的服务 banner（前 120 字节，可能为空）</summary>
        public string Banner { get; init; } = "";
    }

    /// <summary>常见端口 → 服务名。用于结果标注，不是权威映射。</summary>
    private static readonly Dictionary<int, string> CommonPorts = new()
    {
        [21] = "FTP",
        [22] = "SSH",
        [23] = "Telnet",
        [25] = "SMTP",
        [53] = "DNS",
        [80] = "HTTP",
        [110] = "POP3",
        [135] = "RPC",
        [139] = "NetBIOS",
        [143] = "IMAP",
        [443] = "HTTPS",
        [445] = "SMB",
        [993] = "IMAPS",
        [995] = "POP3S",
        [1433] = "SQL Server",
        [1521] = "Oracle",
        [3306] = "MySQL",
        [3389] = "远程桌面",
        [5432] = "PostgreSQL",
        [5672] = "RabbitMQ",
        [6379] = "Redis",
        [8080] = "HTTP 备用",
        [8443] = "HTTPS 备用",
        [8888] = "HTTP 备用",
        [9000] = "PHP-FPM",
        [9200] = "Elasticsearch",
        [11211] = "Memcached",
        [27017] = "MongoDB",
    };

    /// <summary>
    /// 扫描一段端口。
    /// </summary>
    /// <param name="host">目标主机（域名或 IP）</param>
    /// <param name="startPort">起始端口（含）</param>
    /// <param name="endPort">结束端口（含）</param>
    /// <param name="timeoutMs">单端口超时毫秒</param>
    /// <param name="concurrency">并发度</param>
    /// <param name="readBanner">是否尝试读 banner（会多花一点时间）</param>
    /// <param name="cancellationToken">取消令牌</param>
    public async Task<PortScanOutcome> ScanAsync(
        string host,
        int startPort,
        int endPort,
        int timeoutMs,
        int concurrency,
        bool readBanner,
        CancellationToken cancellationToken,
        Action<PortScanOutcome, int>? onProgress = null)
    {
        PortScanOutcome outcome = new() { Host = host, StartPort = startPort, EndPort = endPort };
        Stopwatch total = Stopwatch.StartNew();

        IPAddress[] addresses;
        try
        {
            addresses = await ResolveAsync(host, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            outcome.Error = $"无法解析主机 {host}：{ex.Message}";
            return outcome;
        }

        if (addresses.Length == 0)
        {
            outcome.Error = $"主机 {host} 没有可用地址";
            return outcome;
        }

        IPAddress target = addresses[0];
        outcome.ResolvedAddress = target.ToString();

        int totalPorts = endPort - startPort + 1;
        if (totalPorts <= 0)
        {
            outcome.Error = "端口范围无效";
            return outcome;
        }

        // 并发度不能超过端口总数，否则信号量白占内存
        int workerLimit = Math.Clamp(concurrency, 1, Math.Min(totalPorts, 512));
        using SemaphoreSlim gate = new(workerLimit, workerLimit);

        List<Task<PortScanHit?>> tasks = new(totalPorts);
        List<PortScanHit> hits = new();
        // 已完成的端口数（Interlocked 累加，多个探测并发完成时也是准确的）
        int done = 0;
        // 进度阶段里同步累计的命中数（只用于给用户看"已发现几个开放端口"，
        // 最终结果仍以 Task.WhenAll 的返回值去重收集为准）
        int foundSoFar = 0;

        for (int port = startPort; port <= endPort; port++)
        {
            int capturedPort = port;
            tasks.Add(ProbeAndReportAsync(target, capturedPort, timeoutMs, readBanner, gate, cancellationToken));

            async Task<PortScanHit?> ProbeAndReportAsync(
                IPAddress addr, int p, int tmo, bool banner, SemaphoreSlim g, CancellationToken ct)
            {
                PortScanHit? hit = await ProbeAsync(addr, p, tmo, banner, g, ct).ConfigureAwait(false);
                if (onProgress is null)
                {
                    return hit;
                }

                int finished = Interlocked.Increment(ref done);
                if (hit is not null)
                {
                    Interlocked.Increment(ref foundSoFar);
                }
                // 节流：每 16 个端口或扫完最后一批才推（65535 个端口逐条推会把消息通道打爆）
                if (finished % 16 == 0 || finished == totalPorts)
                {
                    try
                    {
                        outcome.OpenCount = Volatile.Read(ref foundSoFar);
                        onProgress(outcome, finished);
                    }
                    catch
                    {
                        // 进度回调异常不影响扫描本身
                    }
                }
                return hit;
            }
        }

        PortScanHit?[] results = await Task.WhenAll(tasks).ConfigureAwait(false);
        foreach (PortScanHit? hit in results)
        {
            if (hit is not null)
            {
                hits.Add(hit);
            }
        }

        hits.Sort((a, b) => a.Port.CompareTo(b.Port));

        outcome.OpenPorts = hits;
        outcome.TotalPorts = totalPorts;
        outcome.OpenCount = hits.Count;
        outcome.ClosedCount = totalPorts - hits.Count;
        outcome.ElapsedMs = total.ElapsedMilliseconds;
        return outcome;
    }

    private static async Task<IPAddress[]> ResolveAsync(string host, CancellationToken token)
    {
        if (IPAddress.TryParse(host, out IPAddress? direct))
        {
            return [direct];
        }
        IPHostEntry entry = await Dns.GetHostEntryAsync(host, token).ConfigureAwait(false);
        return entry.AddressList;
    }

    /// <summary>探测单个端口：连上即算开放。</summary>
    private static async Task<PortScanHit?> ProbeAsync(
        IPAddress target,
        int port,
        int timeoutMs,
        bool readBanner,
        SemaphoreSlim gate,
        CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using Socket socket = new(target.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            socket.NoDelay = true;

            Stopwatch sw = Stopwatch.StartNew();
            using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(timeoutMs);

            try
            {
                await socket.ConnectAsync(new IPEndPoint(target, port), cts.Token).ConfigureAwait(false);
            }
            catch
            {
                // 拒绝 / 超时 / 取消都算"不可用"，不作为错误上抛
                return null;
            }

            sw.Stop();
            string banner = readBanner ? await TryReadBannerAsync(socket, cts.Token).ConfigureAwait(false) : "";

            return new PortScanHit
            {
                Port = port,
                ElapsedMs = sw.ElapsedMilliseconds,
                Guess = CommonPorts.TryGetValue(port, out string? name) ? name : "",
                Banner = banner,
            };
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// 尝试读一行业务 banner。
    /// 只给 300ms 窗口 —— 大量服务不会主动说话（HTTP 要等请求），猜错就返回空。
    /// </summary>
    private static async Task<string> TryReadBannerAsync(Socket socket, CancellationToken token)
    {
        try
        {
            using CancellationTokenSource bannerCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            bannerCts.CancelAfter(300);
            byte[] buffer = new byte[160];
            int read = await socket.ReceiveAsync(buffer, SocketFlags.None, bannerCts.Token).ConfigureAwait(false);
            if (read <= 0)
            {
                return "";
            }
            // banner 可能含不可打印字节，只保留可打印 ASCII
            return new string(buffer.Take(read).Select(b => b is >= 32 and < 127 ? (char)b : '.').ToArray());
        }
        catch
        {
            return "";
        }
    }
}

/// <summary>端口扫描的完整结果</summary>
public sealed class PortScanOutcome
{
    public string Host { get; set; } = "";
    public string ResolvedAddress { get; set; } = "";
    public int StartPort { get; set; }
    public int EndPort { get; set; }
    public int TotalPorts { get; set; }
    public int OpenCount { get; set; }
    public int ClosedCount { get; set; }
    public long ElapsedMs { get; set; }
    public string Error { get; set; } = "";
    public List<PortScanService.PortScanHit> OpenPorts { get; set; } = [];
}
