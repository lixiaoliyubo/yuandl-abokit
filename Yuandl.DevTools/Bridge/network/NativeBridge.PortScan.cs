// 【宿主桥接】Yuandl.DevTools/Bridge/network/NativeBridge.PortScan.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.Collections.Concurrent;
using Yuandl.Services.Network;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象——端口扫描（PortScan 页）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么全在 C# 侧</b>：浏览器的 <c>fetch</c> / <c>WebSocket</c> 只能打 HTTP 与
/// WS 端口，普通 TCP 端口（MySQL / Redis / SSH）一概探不到；而 <c>WebView2</c>
/// 的跨域策略还会把"连不上"和"被拦"混为一谈。只有原生 socket 能给出真实答案。
/// </para>
/// <para>
/// 🔴 <b>为什么改成「异步启动 + 轮询进度」</b>：早期实现是一次调用同步等整轮扫完，
/// 前端桥有 10s 超时保护 —— 扫 1 万个端口时必炸「宿主调用超时：native.PortScanStart
/// （10000ms）」。现在 <see cref="PortScanStart"/> 只负责**启动**并立即返回 taskId，
/// 扫描在后台跑，进度与命中放进 <see cref="PortScanStatus"/> 轮询取。
/// 这样总时长不再受桥超时约束，用户也能实时看到"扫到第几个端口 / 发现了哪些"。
/// </para>
/// <para>
/// 同一时刻只允许一个扫描任务（页面只有一个扫描面板）：新启动会先取消旧的，
/// 避免旧任务继续占 socket 与 CPU。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 端口扫描服务（无状态）
    /// </summary>
    private static readonly PortScanService PortScanServiceInstance = new();

    /// <summary>
    /// 当前扫描任务的运行时状态
    /// </summary>
    private sealed class PortScanTask
    {
        /// <summary>
        /// 任务 id（前端轮询凭据）
        /// </summary>
        public string TaskId { get; init; } = "";

        /// <summary>
        /// 本任务的取消源（停止按钮 / 新任务启动时取消）
        /// </summary>
        public CancellationTokenSource Cts { get; init; } = new();

        /// <summary>
        /// 扫描目标（用户原始输入的主机名或 IP）
        /// </summary>
        public string Host { get; init; } = "";

        /// <summary>
        /// 起始端口（含）
        /// </summary>
        public int StartPort { get; init; }

        /// <summary>
        /// 结束端口（含）
        /// </summary>
        public int EndPort { get; init; }

        /// <summary>
        /// 已完成端口数
        /// </summary>
        public int Done;

        /// <summary>
        /// 已发现开放端口（🔴 服务层每次进度推送都带快照，这里按端口去重合并；
        /// 取消/失败时这里已有的命中就是「部分结果」，前端据此保留）
        /// </summary>
        public ConcurrentDictionary<int, PortScanService.PortScanHit> Hits { get; } = new();

        /// <summary>
        /// 目标是否本机（true 时命中带进程画像）
        /// </summary>
        public bool IsLocalTarget;

        /// <summary>
        /// running / done / canceled / failed
        /// </summary>
        public string Phase { get; set; } = "running";

        /// <summary>
        /// 失败词条键（宿主不产出界面文案）
        /// </summary>
        public string? ErrorKey { get; set; }

        /// <summary>
        /// 失败词条的占位符参数
        /// </summary>
        public Dictionary<string, string>? ErrorParams { get; set; }

        /// <summary>
        /// 目标解析后的 IP 地址（解析失败时为空串）
        /// </summary>
        public string ResolvedAddress { get; set; } = "";

        /// <summary>
        /// 扫描总耗时（毫秒），任务结束后写入
        /// </summary>
        public long ElapsedMs { get; set; }
    }

    /// <summary>
    /// 当前扫描任务（null = 没有任务或已清理）
    /// </summary>
    private static PortScanTask? _portScanTask;

    /// <summary>
    /// 保护当前任务引用的互斥锁。
    /// </summary>
    private static readonly object PortScanGate = new();

    /// <summary>
    /// 启动一段端口的后台扫描，**立即返回** taskId。
    /// </summary>
    /// <param name="host">域名或 IP</param>
    /// <param name="startPort">起始端口</param>
    /// <param name="endPort">结束端口</param>
    /// <param name="timeoutMs">单端口超时（毫秒），钳制在 100–5000</param>
    /// <param name="concurrency">并发度，钳制在 1–512</param>
    /// <param name="readBanner">是否尝试读取服务 banner</param>
    /// <returns>桥接 JSON：成功含 <c>taskId</c> 与 <c>totalPorts</c>；参数非法时为失败结构。</returns>
    public Task<string> PortScanStart(
        string host,
        string startPort,
        string endPort,
        string timeoutMs,
        string concurrency,
        string readBanner)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidHost", string.Empty, "pages.portScan.errors.hostRequired"));
        }
        if (!int.TryParse(startPort, out int start) || !int.TryParse(endPort, out int end))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.portScan.errors.portInteger"));
        }
        if (start is < 1 or > 65535 || end is < 1 or > 65535 || start > end)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.portScan.errors.portRange"));
        }

        _ = int.TryParse(timeoutMs, out int timeout);
        _ = int.TryParse(concurrency, out int workers);
        bool banner = readBanner == "true";
        timeout = Math.Clamp(timeout <= 0 ? 800 : timeout, 100, 5000);
        workers = Math.Clamp(workers <= 0 ? 200 : workers, 1, 512);

        PortScanTask task;
        lock (PortScanGate)
        {
            // 旧任务先取消，防止两个扫描同时占 CPU
            _portScanTask?.Cts.Cancel();
            task = new PortScanTask
            {
                TaskId = Guid.NewGuid().ToString("N"),
                Host = host.Trim(),
                StartPort = start,
                EndPort = end,
            };
            _portScanTask = task;
        }

        // 后台执行，不 await —— 桥调用立刻返回 taskId
        _ = RunPortScanAsync(task, timeout, workers, banner);

        return Task.FromResult(BridgeResult.OkJson(new
        {
            taskId = task.TaskId,
            totalPorts = end - start + 1,
        }));
    }

    /// <summary>
    /// 查询扫描进度与已发现的开放端口。
    /// </summary>
    /// <param name="taskId">启动时返回的 taskId；为空则取当前任务</param>
    /// <returns>桥接 JSON：任务存在时含进度、耗时与 <c>openPorts</c> 命中列表；无匹配任务时 <c>found</c> 为 <c>false</c>。</returns>
    public Task<string> PortScanStatus(string taskId)
    {
        PortScanTask? task;
        lock (PortScanGate)
        {
            task = _portScanTask;
        }
        if (task is null || (!string.IsNullOrEmpty(taskId) && task.TaskId != taskId))
        {
            return Task.FromResult(BridgeResult.OkJson(new
            {
                found = false,
                phase = "none",
            }));
        }

        int total = task.EndPort - task.StartPort + 1;
        int done = Volatile.Read(ref task.Done);
        // 快照按端口升序（服务层已排序，这里再排一次防止并发合并后乱序）
        List<object> hits = [];
        foreach (PortScanService.PortScanHit hit in task.Hits.Values.OrderBy(static h => h.Port))
        {
            hits.Add(new
            {
                port = hit.Port,
                elapsedMs = hit.ElapsedMs,
                banner = hit.Banner,
                protocol = hit.Protocol,
                state = hit.State,
                processId = hit.ProcessId,
                processName = hit.ProcessName,
                processPath = hit.ProcessPath,
                commandLine = hit.CommandLine,
                workingDirectory = hit.WorkingDirectory,
                startTime = hit.StartTime,
                memoryUsage = hit.MemoryUsage,
                serviceType = hit.ServiceType,
                isSystemProcess = hit.IsSystemProcess,
            });
        }

        return Task.FromResult(BridgeResult.OkJson(new
        {
            found = true,
            taskId = task.TaskId,
            phase = task.Phase,
            host = task.Host,
            resolvedAddress = task.ResolvedAddress,
            startPort = task.StartPort,
            endPort = task.EndPort,
            totalPorts = total,
            donePorts = done,
            currentPort = Math.Min(task.EndPort, task.StartPort + done),
            openCount = hits.Count,
            percent = total <= 0 ? 0 : done * 100 / total,
            elapsedMs = task.ElapsedMs,
            isLocalTarget = task.IsLocalTarget,
            errorKey = task.ErrorKey,
            errorParams = task.ErrorParams,
            openPorts = hits,
        }));
    }

    /// <summary>
    /// 取消当前扫描（没有任务时静默成功）。
    /// </summary>
    /// <returns>桥接 JSON，<c>stopped</c> 恒为 <c>true</c>。</returns>
    public Task<string> PortScanStop()
    {
        lock (PortScanGate)
        {
            _portScanTask?.Cts.Cancel();
        }
        return Task.FromResult(BridgeResult.OkJson(new { stopped = true }));
    }

    /// <summary>
    /// 后台扫描主体：跑完把结果写回任务状态，供轮询读取。
    /// </summary>
    /// <param name="task">任务状态对象，进度与命中会持续写入。</param>
    /// <param name="timeout">单端口超时（毫秒）。</param>
    /// <param name="workers">并发度。</param>
    /// <param name="banner">是否读取服务 banner。</param>
    private static async Task RunPortScanAsync(PortScanTask task, int timeout, int workers, bool banner)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            PortScanOutcome outcome = await PortScanServiceInstance.ScanAsync(
                task.Host,
                task.StartPort,
                task.EndPort,
                timeout,
                workers,
                banner,
                task.Cts.Token,
                (snapshot, done) =>
                {
                    // 进度回调：完成数 + 实时快照合并进任务状态（🔴 服务层已命中即收，
                    // 这里把快照按端口去重合并，取消时已发现的命中自动保留）
                    Volatile.Write(ref task.Done, done);
                    task.ResolvedAddress = snapshot.ResolvedAddress;
                    task.IsLocalTarget = snapshot.IsLocalTarget;
                    foreach (PortScanService.PortScanHit hit in snapshot.OpenPorts)
                    {
                        task.Hits[hit.Port] = hit;
                    }
                }).ConfigureAwait(false);

            if (!string.IsNullOrEmpty(outcome.ErrorKey))
            {
                task.Phase = "failed";
                task.ErrorKey = outcome.ErrorKey;
                task.ErrorParams = outcome.ErrorParams;
            }
            else
            {
                task.Phase = "done";
                // 最终快照（含本机目标的进程画像）覆盖合并
                foreach (PortScanService.PortScanHit hit in outcome.OpenPorts)
                {
                    task.Hits[hit.Port] = hit;
                }
            }
            task.ResolvedAddress = outcome.ResolvedAddress;
            task.IsLocalTarget = outcome.IsLocalTarget;
            Volatile.Write(ref task.Done, outcome.TotalPorts);
        }
        catch (OperationCanceledException)
        {
            task.Phase = "canceled";
        }
        catch (Exception ex)
        {
            task.Phase = "failed";
            // 未预料的异常：走通用失败词条，异常原文只作为参数透出
            task.ErrorKey = "pages.host.detail.failed";
            task.ErrorParams = new Dictionary<string, string> { ["detail"] = ex.Message };
        }
        finally
        {
            task.ElapsedMs = sw.ElapsedMilliseconds;
        }
    }
}
