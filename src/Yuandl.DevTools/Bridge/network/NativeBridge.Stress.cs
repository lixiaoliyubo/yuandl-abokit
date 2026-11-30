// 【宿主桥接】Yuandl.DevTools/Bridge/network/NativeBridge.Stress.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.Diagnostics;
using Yuandl.Services.FileSystem;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— 网站压力测试（StressTest 页）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么在宿主</b>：浏览器 fetch 受同源/CORS 与每域 6 条连接的限制，
/// 高并发压不上去；宿主自管 <see cref="System.Net.Http.SocketsHttpHandler"/> 连接池才能真正并发。
/// </para>
/// <para>
/// <b>为什么拆成 Start / Status / Stop 三步</b>：一轮压测可能跑几十秒，
/// 同步等待会让桥调用超时。Start 立刻返回任务 ID，页面每 500ms 轮询 Status 画实时曲线，
/// 结束后 Status 返回完整报告。
/// </para>
/// <para>
/// <b>安全</b>：只支持 http/https，不自动跟随重定向、不带 Cookie。
/// 页面侧有"仅压测自有服务"的显式确认，宿主不做目标白名单（内网压测是合理需求）。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 压测服务（单例，宿主同一时刻只允许一轮）
    /// </summary>
    private static readonly StressTestService StressTestServiceInstance = new();

    /// <summary>
    /// 上次完成的报告（按任务 ID 缓存，供页面轮询取终态）
    /// </summary>
    private static StressTestService.StressReport? _lastStressReport;

    /// <summary>
    /// 压测开始时间戳（算 elapsed）
    /// </summary>
    private static long _stressStartedAt;

    /// <summary>
    /// 当前任务 ID
    /// </summary>
    private static string _stressTaskId = "";

    /// <summary>
    /// 启动一轮压测（立即返回任务 ID，不等待完成）。
    /// </summary>
    /// <param name="url">目标 URL（须为 http/https 绝对地址）</param>
    /// <param name="method">HTTP 方法（GET/POST/PUT/PATCH/DELETE/HEAD）</param>
    /// <param name="concurrency">并发数，钳制 1–500</param>
    /// <param name="durationSeconds">持续秒数，钳制 1–600</param>
    /// <param name="timeoutMs">单请求超时毫秒</param>
    /// <param name="headers">自定义请求头，每行 <c>Key: Value</c></param>
    /// <param name="body">请求体（POST/PUT/PATCH/DELETE 生效）</param>
    /// <returns>成功时为 <c>{ taskId }</c>（12 位任务号）；已有压测在跑时 <c>ok=false</c>（<c>AlreadyRunning</c>）。</returns>
    public string StressStart(
        string url,
        string method,
        string concurrency,
        string durationSeconds,
        string timeoutMs,
        string headers,
        string body)
    {
        try
        {
            if (!string.IsNullOrEmpty(StressTestService.RunningId))
            {
                return BridgeResult.FailJson("AlreadyRunning", string.Empty, "pages.host.errors.AlreadyRunning");
            }

            _ = int.TryParse(concurrency, out int conc);
            _ = int.TryParse(durationSeconds, out int duration);
            _ = int.TryParse(timeoutMs, out int timeout);
            if (timeout <= 0)
            {
                timeout = 10_000;
            }

            string taskId = Guid.NewGuid().ToString("N")[..12];
            _stressTaskId = taskId;
            _stressStartedAt = Stopwatch.GetTimestamp();
            _lastStressReport = null;

            StressTestService.StressOptions options = new(
                url ?? "",
                (method ?? "GET").Trim().ToUpperInvariant(),
                conc,
                duration,
                timeout,
                headers ?? "",
                body ?? "");

            // 后台跑，立即返回；异常写进报告而不是吞掉
            _ = Task.Run(async () =>
            {
                StressTestService.StressReport report = await StressTestServiceInstance
                    .RunAsync(taskId, options)
                    .ConfigureAwait(false);
                _lastStressReport = report;
            });

            return BridgeResult.OkJson(new { taskId });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("StartFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 查询压测状态：运行中返回快照，已结束返回完整报告。
    /// </summary>
    /// <param name="taskId">Start 返回的任务 ID</param>
    /// <returns>运行中为 <c>{ running: true, snapshot }</c>（累计请求数 / QPS / 平均延迟）；结束时 <c>running=false</c> 并带完整 <c>report</c>，未知任务 <c>report</c> 为 <c>null</c>。</returns>
    public string StressStatus(string taskId)
    {
        try
        {
            bool running = !string.IsNullOrEmpty(StressTestService.RunningId)
                && string.Equals(StressTestService.RunningId, taskId, StringComparison.Ordinal);

            if (!running && _lastStressReport is not null
                && string.Equals(_lastStressReport.TaskId, taskId, StringComparison.Ordinal))
            {
                return BridgeResult.OkJson(new { running = false, report = _lastStressReport });
            }

            if (!running && string.Equals(_stressTaskId, taskId, StringComparison.Ordinal) && _lastStressReport is null)
            {
                return BridgeResult.OkJson(new { running = false, report = (object?)null });
            }

            // 运行中：给实时快照（累计请求数 / QPS / 平均延迟），页面据此画曲线
            StressTestService.StressSnapshot snapshot = StressTestService.ReadSnapshot(taskId, _stressStartedAt);
            return BridgeResult.OkJson(new { running, snapshot });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("StatusFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 停止当前压测（已发出的请求会随 token 取消）。
    /// </summary>
    /// <param name="taskId">要停止的任务 ID，原样回传以便前端对齐。</param>
    /// <returns>形如 <c>{ stopped: true, taskId }</c> 的 JSON；无在跑的压测时同样视为已停止。</returns>
    public string StressStop(string taskId)
    {
        try
        {
            StressTestService.CancelRunning();
            return BridgeResult.OkJson(new { stopped = true, taskId });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("StopFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }
}
