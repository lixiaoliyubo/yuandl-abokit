// 【模块】src/Yuandl.Services/Network/PortScanService.cs
// 【前端入口】经宿主桥接 NativeBridge.PortScan 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace Yuandl.Services.Network;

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
/// <para>
/// 🔴 <b>命中即入线程安全集合</b>：旧实现把命中攒在 <c>Task.WhenAll</c> 之后一次性填充，
/// 进度事件里 <c>OpenPorts</c> 恒为空数组 —— 前端进度条在动、结果表始终空，
/// 直到扫完才一次性出现。现在每个命中的探测完成即写入
/// <see cref="ConcurrentDictionary{TKey, TValue}"/>，进度回调按
/// 「每 200ms 或每 16 个端口，先到者」节流推送**有序快照**，扫完再强制推最终快照。
/// </para>
/// <para>
/// <b>进程画像只对本机目标反查</b>：<see cref="TcpEndpointTable"/> 是本机内核表，
/// 远程主机的监听端口在本机表里查不到占用进程 —— 反查会得到错误归属。
/// 因此只有解析地址是环回/本机地址时才做进程画像，其余情况进程字段留空。
/// </para>
/// </remarks>
public sealed class PortScanService
{
    /// <summary>
    /// 单端口探测结果
    /// </summary>
    /// <remarks>
    /// 用 record：本机目标的进程画像在扫描收尾用 <c>with</c> 派生补全，
    /// 避免给每个字段开 setter。
    /// </remarks>
    public sealed record PortScanHit
    {
        /// <summary>
        /// 端口号
        /// </summary>
        public int Port { get; init; }

        /// <summary>
        /// 连接耗时（毫秒）
        /// </summary>
        public long ElapsedMs { get; init; }

        /// <summary>
        /// 从 socket 读到的服务 banner（前 120 字节，可能为空）
        /// </summary>
        public string Banner { get; init; } = "";

        /// <summary>
        /// 协议（TCP Connect 探测，恒为 TCP）
        /// </summary>
        public string Protocol { get; init; } = "TCP";

        /// <summary>
        /// 状态：连接成功即 <c>LISTEN</c>
        /// </summary>
        public string State { get; init; } = "LISTEN";

        /// <summary>
        /// 占用进程 ID（仅本机目标；远程目标或查不到时为 0）
        /// </summary>
        public int ProcessId { get; init; }

        /// <summary>
        /// 占用进程名（权限不足或远程目标时为空）
        /// </summary>
        public string ProcessName { get; init; } = "";

        /// <summary>
        /// 可执行文件完整路径（权限不足时为空）
        /// </summary>
        public string ProcessPath { get; init; } = "";

        /// <summary>
        /// 进程启动命令行（读不到时为空）
        /// </summary>
        public string CommandLine { get; init; } = "";

        /// <summary>
        /// 工作目录（语义：可执行文件所在目录）
        /// </summary>
        public string WorkingDirectory { get; init; } = "";

        /// <summary>
        /// 进程启动时间（<c>yyyy-MM-dd HH:mm:ss</c>，取不到为空）
        /// </summary>
        public string StartTime { get; init; } = "";

        /// <summary>
        /// 工作集内存（字节；取不到为 0）
        /// </summary>
        public long MemoryUsage { get; init; }

        /// <summary>
        /// 服务类型（复用 <see cref="PortManagerService.DetectServiceType"/>）
        /// </summary>
        public string ServiceType { get; init; } = "";

        /// <summary>
        /// 是否系统关键进程（System/svchost 等 —— 前端据此禁用「结束进程」）
        /// </summary>
        public bool IsSystemProcess { get; init; }
    }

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
    /// <param name="onProgress">进度回调（结果快照 + 已完成端口数），可为 <c>null</c>；最频繁每 200ms 触发一次。</param>
    /// <returns>扫描结果；解析失败或端口区间非法时带 <see cref="PortScanOutcome.ErrorKey"/> 返回，不抛异常。</returns>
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
            outcome.ErrorKey = "pages.portScan.errors.resolveFailed";
            outcome.ErrorParams = new Dictionary<string, string> { ["host"] = host, ["reason"] = ex.Message };
            return outcome;
        }

        if (addresses.Length == 0)
        {
            outcome.ErrorKey = "pages.portScan.errors.noAddress";
            outcome.ErrorParams = new Dictionary<string, string> { ["host"] = host };
            return outcome;
        }

        IPAddress target = addresses[0];
        outcome.ResolvedAddress = target.ToString();

        int totalPorts = endPort - startPort + 1;
        if (totalPorts <= 0)
        {
            outcome.ErrorKey = "pages.portScan.errors.portRange";
            return outcome;
        }

        // 并发度不能超过端口总数，否则信号量白占内存
        int workerLimit = Math.Clamp(concurrency, 1, Math.Min(totalPorts, 512));
        using SemaphoreSlim gate = new(workerLimit, workerLimit);

        List<Task<PortScanHit?>> tasks = new(totalPorts);
        // 🔴 命中即入集合（线程安全），进度快照从这里取；结束时的最终结果也以它为准
        ConcurrentDictionary<int, PortScanHit> found = new();
        // 已完成的端口数（Interlocked 累加，多个探测并发完成时也是准确的）
        int done = 0;
        // 上次推送快照的时刻（TickCount64，毫秒）
        long lastPushAt = 0;

        void PushSnapshot(bool force)
        {
            if (onProgress is null)
            {
                return;
            }
            long now = Environment.TickCount64;
            if (!force && now - lastPushAt < 200)
            {
                return;
            }
            lastPushAt = now;
            try
            {
                // 快照按端口升序，前端按 key 复用行不会跳动
                outcome.OpenPorts = [.. found.Values.OrderBy(static h => h.Port)];
                outcome.OpenCount = outcome.OpenPorts.Count;
                onProgress(outcome, Volatile.Read(ref done));
            }
            catch
            {
                // 进度回调异常不影响扫描本身
            }
        }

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
                    found[p] = hit;
                }
                // 节流：每 16 个端口、或刚发现新命中（间隔 ≥200ms）、或扫完 —— 先到者推
                if (finished % 16 == 0 || hit is not null)
                {
                    PushSnapshot(force: finished == totalPorts);
                }
                return hit;
            }
        }

        PortScanHit?[] results = await Task.WhenAll(tasks).ConfigureAwait(false);
        foreach (PortScanHit? hit in results)
        {
            if (hit is not null)
            {
                found[hit.Port] = hit;
            }
        }

        // ── 本机目标：统一做一次进程画像反查（远程目标跳过，内核表查不到远端进程）──
        bool isLocalTarget = IPAddress.IsLoopback(target);
        List<PortScanHit> hits = [.. found.Values.OrderBy(static h => h.Port)];
        if (isLocalTarget && hits.Count > 0)
        {
            hits = await Task.Run(() => EnrichLocalProcesses(hits), cancellationToken).ConfigureAwait(false);
        }

        outcome.IsLocalTarget = isLocalTarget;
        outcome.OpenPorts = hits;
        outcome.TotalPorts = totalPorts;
        outcome.OpenCount = hits.Count;
        outcome.ClosedCount = totalPorts - hits.Count;
        outcome.ElapsedMs = total.ElapsedMilliseconds;
        return outcome;
    }

    /// <summary>
    /// 一次 <see cref="TcpEndpointTable.QueryAll"/> 反查全部命中端口的占用进程画像。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 必须**批量**查而不是每端口查一次：内核表一次调用就全拿到了，
    /// 按端口逐个查会把 O(1) 变成 O(n) 次系统调用。
    /// </para>
    /// <para>
    /// 放在 <see cref="Task.Run(Action)"/> 里：<c>Process.MainModule</c> 等读取会开进程句柄，
    /// 几十个端口时明显耗时，不能占扫描收尾的调用线程。
    /// </para>
    /// </remarks>
    /// <param name="hits">按端口升序排列的命中列表（仅含本机目标）。</param>
    /// <returns>补齐进程画像的新列表；查不到占用者或读取失败时对应字段留空。</returns>
    private static List<PortScanHit> EnrichLocalProcesses(List<PortScanHit> hits)
    {
        // 端口 → PID（监听行优先；同一端口多条记录时先到者胜）
        var portOwners = new Dictionary<int, int>();
        foreach (TcpEndpoint endpoint in TcpEndpointTable.QueryAll())
        {
            if (endpoint.ProcessId <= 0)
            {
                continue;
            }
            if (!portOwners.TryAdd(endpoint.Port, endpoint.ProcessId) &&
                endpoint.IsListener)
            {
                portOwners[endpoint.Port] = endpoint.ProcessId;
            }
        }

        var processCache = new Dictionary<int, Process?>();
        var enriched = new List<PortScanHit>(hits.Count);
        foreach (PortScanHit hit in hits)
        {
            if (!portOwners.TryGetValue(hit.Port, out int pid))
            {
                // 没查到占用者（如已退出）：保留探测结果，进程字段留空
                enriched.Add(hit);
                continue;
            }

            Process? process;
            if (!processCache.TryGetValue(pid, out process))
            {
                try
                {
                    process = Process.GetProcessById(pid);
                }
                catch
                {
                    process = null;
                }
                processCache[pid] = process;
            }

            if (process is null)
            {
                enriched.Add(hit);
                continue;
            }

            string name = SafeName(process);
            string path = SafeMainModulePath(process);
            string serviceType = PortManagerService.DetectServiceType(name, path);
            enriched.Add(hit with
            {
                ProcessId = pid,
                ProcessName = name,
                ProcessPath = path,
                CommandLine = ProcessCommandLine.Read(pid),
                WorkingDirectory = SafeWorkingDirectory(path),
                StartTime = SafeStartTime(process),
                MemoryUsage = SafeMemory(process),
                ServiceType = serviceType,
                IsSystemProcess = PortManagerService.IsSystemProcessName(name),
            });
        }
        return enriched;
    }

    /// <summary>
    /// 读取进程名，读不到（已退出/无权限）时返回空串。
    /// </summary>
    /// <param name="process">目标进程。</param>
    /// <returns>进程名；读取失败返回空串。</returns>
    private static string SafeName(Process process)
    {
        try { return process.ProcessName; }
        catch { return ""; }
    }

    /// <summary>
    /// 读取主模块的可执行文件路径，读不到时返回空串。
    /// </summary>
    /// <param name="process">目标进程。</param>
    /// <returns>可执行文件完整路径；32/64 位不匹配或无权限时返回空串。</returns>
    private static string SafeMainModulePath(Process process)
    {
        try { return process.MainModule?.FileName ?? ""; }
        catch { return ""; }
    }

    /// <summary>
    /// 由可执行文件路径推出工作目录（语义上是它所在目录）。
    /// </summary>
    /// <param name="processPath">可执行文件完整路径，可为空。</param>
    /// <returns>所在目录的绝对路径；路径为空或目录不存在时返回空串。</returns>
    private static string SafeWorkingDirectory(string processPath)
    {
        if (string.IsNullOrEmpty(processPath))
        {
            return "";
        }
        try
        {
            string? dir = Path.GetDirectoryName(processPath);
            return !string.IsNullOrEmpty(dir) && Directory.Exists(dir) ? dir : "";
        }
        catch
        {
            return "";
        }
    }

    /// <summary>
    /// 读取进程启动时间，格式化为 <c>yyyy-MM-dd HH:mm:ss</c>。
    /// </summary>
    /// <param name="process">目标进程。</param>
    /// <returns>启动时间字符串；读取失败（如已退出）返回空串。</returns>
    private static string SafeStartTime(Process process)
    {
        try { return process.StartTime.ToString("yyyy-MM-dd HH:mm:ss"); }
        catch { return ""; }
    }

    /// <summary>
    /// 读取进程工作集内存占用。
    /// </summary>
    /// <param name="process">目标进程。</param>
    /// <returns>工作集大小（字节）；读取失败返回 0。</returns>
    private static long SafeMemory(Process process)
    {
        try { return process.WorkingSet64; }
        catch { return 0; }
    }

    /// <summary>
    /// 把主机名或 IP 解析为地址数组；已是合法 IP 时跳过 DNS。
    /// </summary>
    /// <param name="host">主机名或 IP 字符串。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>解析出的地址列表。</returns>
    /// <exception cref="SocketException">DNS 解析失败。</exception>
    private static async Task<IPAddress[]> ResolveAsync(string host, CancellationToken token)
    {
        if (IPAddress.TryParse(host, out IPAddress? direct))
        {
            return [direct];
        }
        IPHostEntry entry = await Dns.GetHostEntryAsync(host, token).ConfigureAwait(false);
        return entry.AddressList;
    }

    /// <summary>
    /// 探测单个端口：连上即算开放。
    /// </summary>
    /// <param name="target">目标 IP 地址。</param>
    /// <param name="port">要探测的端口号（1-65535）。</param>
    /// <param name="timeoutMs">连接超时毫秒数。</param>
    /// <param name="readBanner">连接成功后是否尝试读 banner。</param>
    /// <param name="gate">并发限流信号量，退出前必定释放。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>命中结果；连接被拒绝、超时或取消时返回 <c>null</c>。</returns>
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
    /// <param name="socket">已建立的连接。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>最多 160 字节的可打印文本（不可打印字符替换为 <c>.</c>）；无数据或超时返回空串。</returns>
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

/// <summary>
/// 端口扫描的完整结果
/// </summary>
public sealed class PortScanOutcome
{
    /// <summary>
    /// 用户输入的目标主机（域名或 IP，原样回显）。
    /// </summary>
    public string Host { get; set; } = "";

    /// <summary>
    /// 实际探测使用的 IP 地址（解析后的第一项）。
    /// </summary>
    public string ResolvedAddress { get; set; } = "";

    /// <summary>
    /// 起始端口（含）。
    /// </summary>
    public int StartPort { get; set; }

    /// <summary>
    /// 结束端口（含）。
    /// </summary>
    public int EndPort { get; set; }

    /// <summary>
    /// 本次扫描的端口总数。
    /// </summary>
    public int TotalPorts { get; set; }

    /// <summary>
    /// 开放端口数量。
    /// </summary>
    public int OpenCount { get; set; }

    /// <summary>
    /// 关闭/超时的端口数量（= 总数 − 开放数）。
    /// </summary>
    public int ClosedCount { get; set; }

    /// <summary>
    /// 扫描总耗时（毫秒）。
    /// </summary>
    public long ElapsedMs { get; set; }

    /// <summary>
    /// 失败时的词条键（宿主只回 key，文案由前端渲染）
    /// </summary>
    public string? ErrorKey { get; set; }

    /// <summary>
    /// 失败词条的占位符参数
    /// </summary>
    public Dictionary<string, string>? ErrorParams { get; set; }

    /// <summary>
    /// 目标是否本机（环回地址）。true 时 <see cref="OpenPorts"/> 里带进程画像。
    /// </summary>
    public bool IsLocalTarget { get; set; }

    /// <summary>
    /// 开放端口列表（按端口升序；本机目标时含进程画像）。
    /// </summary>
    public List<PortScanService.PortScanHit> OpenPorts { get; set; } = [];
}
