// 【模块】src/Yuandl.Services/FileSystem/StressTestService.cs
// 【前端入口】经宿主桥接 NativeBridge.Stress 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading.Channels;

namespace Yuandl.Services.FileSystem;

/// <summary>
/// 网站压力测试服务（仅对**自有服务**压测）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么在宿主</b>：浏览器里 <c>fetch</c> 受同源/CORS 与连接池（每域 6 条）双重限制，
/// 并发数根本压不上去；宿主用 <see cref="SocketsHttpHandler"/> 自管连接池才能真正并发。
/// </para>
/// <para>
/// <b>安全边界</b>：本服务只发 HTTP 请求、不跟随跨域重定向、不携带 Cookie、
/// 且默认拒绝非 http/https 协议。压测目标应为用户自有服务 —— 按钮前有显式免责提示，
/// 这里不做目标白名单（用户可能压测内网地址）。
/// </para>
/// <para>
/// <b>并发模型</b>：固定 N 个 worker 循环取任务，比"一次性创建 N×M 个 Task"更稳 ——
/// 后者在百万请求量级会把线程池堆满。<see cref="Channel{T}"/> 作为有界队列背压。
/// </para>
/// </remarks>
public sealed class StressTestService
{
    /// <summary>
    /// 当前运行中的任务（宿主同一时间只允许一个压测，避免误开两轮打满带宽）
    /// </summary>
    private static CancellationTokenSource? _runningCts;

    /// <summary>
    /// 当前任务 ID（空 = 未运行）
    /// </summary>
    private static string _runningId = "";

    /// <summary>
    /// 实时计数器（供快照读取；压测开始时归零）
    /// </summary>
    private static long _liveTotal;
    private static long _liveSuccess;
    private static long _liveFail;
    private static long _liveBytes;
    private static long _liveLatencySumMicros;

    /// <summary>
    /// 读取实时快照（未运行也返回上次归零后的累计值）。
    /// </summary>
    /// <param name="taskId">任务 id，原样回填到快照。</param>
    /// <param name="startedAtTimestamp">起始 <see cref="Stopwatch.GetTimestamp"/> 值；0 表示不计算已用时长。</param>
    /// <returns>当前累计值构成的实时快照，速率按已用时长折算（已用 0 时按 1 毫秒计）。</returns>
    public static StressSnapshot ReadSnapshot(string taskId, long startedAtTimestamp)
    {
        long elapsedMs = startedAtTimestamp == 0
            ? 0
            : (long)((Stopwatch.GetTimestamp() - startedAtTimestamp) * 1000.0 / Stopwatch.Frequency);
        long total = Interlocked.Read(ref _liveTotal);
        long success = Interlocked.Read(ref _liveSuccess);
        long failCount = Interlocked.Read(ref _liveFail);
        long bytes = Interlocked.Read(ref _liveBytes);
        long latencySum = Interlocked.Read(ref _liveLatencySumMicros);
        double seconds = Math.Max(0.001, elapsedMs / 1000.0);
        return new StressSnapshot(
            taskId,
            !string.IsNullOrEmpty(_runningId),
            total,
            success,
            failCount,
            Math.Round(total / seconds, 2),
            total == 0 ? 0 : Math.Round(latencySum / 1000.0 / total, 2),
            0,
            0,
            elapsedMs,
            !string.IsNullOrEmpty(_runningId) ? "running" : "idle",
            bytes);
    }

    /// <summary>
    /// 归零实时计数器。
    /// </summary>
    private static void ResetLive()
    {
        Interlocked.Exchange(ref _liveTotal, 0);
        Interlocked.Exchange(ref _liveSuccess, 0);
        Interlocked.Exchange(ref _liveFail, 0);
        Interlocked.Exchange(ref _liveBytes, 0);
        Interlocked.Exchange(ref _liveLatencySumMicros, 0);
    }

    /// <summary>
    /// 压测启动参数
    /// </summary>
    /// <param name="Url">目标地址，必须是 http/https 绝对地址。</param>
    /// <param name="Method">HTTP 方法（如 GET / POST）。</param>
    /// <param name="Concurrency">并发 worker 数，有效范围 1~500。</param>
    /// <param name="DurationSeconds">压测时长，有效范围 1~600 秒。</param>
    /// <param name="TimeoutMs">单请求超时，单位毫秒（内部钳制不小于 500）。</param>
    /// <param name="Headers">自定义请求头原文，每行 <c>Key: Value</c>，以 <c>#</c> 开头的行视为注释。</param>
    /// <param name="Body">请求体；仅 POST/PUT/PATCH/DELETE 且非空时发送。</param>
    public sealed record StressOptions(
        string Url,
        string Method,
        int Concurrency,
        int DurationSeconds,
        int TimeoutMs,
        string Headers,
        string Body);

    /// <summary>
    /// 延迟直方图分桶结果（<c>ToMs</c> 为 -1 表示无上界）
    /// </summary>
    /// <param name="FromMs">桶下界，单位毫秒（含）。</param>
    /// <param name="ToMs">桶上界，单位毫秒（不含）；-1 表示无上界。</param>
    /// <param name="Count">落在该桶内的请求数。</param>
    public sealed record LatencyBucket(int FromMs, int ToMs, int Count);

    /// <summary>
    /// 压测结果摘要
    /// </summary>
    /// <param name="TaskId">任务 id。</param>
    /// <param name="Url">目标地址。</param>
    /// <param name="Method">HTTP 方法。</param>
    /// <param name="Concurrency">本轮并发数。</param>
    /// <param name="DurationSeconds">本轮设定时长，单位秒。</param>
    /// <param name="TotalRequests">已发出的请求总数。</param>
    /// <param name="SuccessCount">2xx/3xx 且无传输错误的请求数。</param>
    /// <param name="FailCount">其余请求数（含超时、socket 错误、4xx/5xx）。</param>
    /// <param name="Qps">平均每秒请求数。</param>
    /// <param name="AvgMs">平均延迟，单位毫秒。</param>
    /// <param name="P50Ms">50 分位延迟，单位毫秒。</param>
    /// <param name="P90Ms">90 分位延迟，单位毫秒。</param>
    /// <param name="P99Ms">99 分位延迟，单位毫秒。</param>
    /// <param name="MinMs">最小延迟，单位毫秒。</param>
    /// <param name="MaxMs">最大延迟，单位毫秒。</param>
    /// <param name="Histogram">延迟直方图分桶。</param>
    /// <param name="StatusCodes">状态码分布，键为状态码字符串。</param>
    /// <param name="ErrorKinds">错误类型分布，键如 <c>timeout</c>、<c>http:500</c>。</param>
    /// <param name="TotalBytes">响应体字节数合计（仅 Content-Length 可得的响应）。</param>
    /// <param name="Canceled">是否因取消而提前结束。</param>
    /// <param name="Error">参数校验失败等整体性错误文案；正常结束为空串。</param>
    public sealed record StressReport(
        string TaskId,
        string Url,
        string Method,
        int Concurrency,
        int DurationSeconds,
        long TotalRequests,
        long SuccessCount,
        long FailCount,
        double Qps,
        double AvgMs,
        double P50Ms,
        double P90Ms,
        double P99Ms,
        double MinMs,
        double MaxMs,
        List<LatencyBucket> Histogram,
        Dictionary<string, int> StatusCodes,
        Dictionary<string, int> ErrorKinds,
        long TotalBytes,
        bool Canceled,
        string Error = "");

    /// <summary>
    /// 实时快照（压测进行中每 500ms 拉一次，供页面画曲线）
    /// </summary>
    /// <param name="TaskId">任务 id。</param>
    /// <param name="Running">当前是否有压测在跑。</param>
    /// <param name="TotalRequests">累计请求数。</param>
    /// <param name="SuccessCount">累计成功数。</param>
    /// <param name="FailCount">累计失败数。</param>
    /// <param name="Qps">按已用时长折算的每秒请求数。</param>
    /// <param name="AvgMs">平均延迟，单位毫秒。</param>
    /// <param name="P90Ms">90 分位延迟；实时快照暂不统计，恒为 0。</param>
    /// <param name="P99Ms">99 分位延迟；实时快照暂不统计，恒为 0。</param>
    /// <param name="ElapsedMs">已运行时长，单位毫秒。</param>
    /// <param name="Phase">阶段标识：<c>running</c> 或 <c>idle</c>。</param>
    /// <param name="TotalBytes">累计响应体字节数。</param>
    public sealed record StressSnapshot(
        string TaskId,
        bool Running,
        long TotalRequests,
        long SuccessCount,
        long FailCount,
        double Qps,
        double AvgMs,
        double P90Ms,
        double P99Ms,
        long ElapsedMs,
        string Phase,
        long TotalBytes);

    /// <summary>
    /// 正在运行的任务 ID（空 = 空闲）
    /// </summary>
    public static string RunningId => _runningId;

    /// <summary>
    /// 取消当前压测。
    /// </summary>
    public static void CancelRunning()
    {
        try
        {
            _runningCts?.Cancel();
        }
        catch
        {
            // 已释放则忽略
        }
    }

    /// <summary>
    /// 启动一轮压测并等待完成（同步等待，页面用轮询拿进度）。
    /// </summary>
    /// <param name="taskId">任务 id。</param>
    /// <param name="options">压测参数。</param>
    /// <param name="outer">外部取消令牌，取消时本轮压测提前收尾并标记 <c>Canceled</c>。</param>
    /// <returns>本轮压测结果；参数非法时返回全零摘要并在 <c>Error</c> 中给出原因。</returns>
    public async Task<StressReport> RunAsync(string taskId, StressOptions options, CancellationToken outer = default)
    {
        StressReport fail = new(
            taskId, options.Url, options.Method, options.Concurrency, options.DurationSeconds,
            0, 0, 0, 0, 0, 0, 0, 0, 0, 0, new List<LatencyBucket>(),
            new Dictionary<string, int>(), new Dictionary<string, int>(), 0, false);

        if (!Uri.TryCreate(options.Url, UriKind.Absolute, out Uri? target)
            || (target.Scheme != Uri.UriSchemeHttp && target.Scheme != Uri.UriSchemeHttps))
        {
            return fail with { Error = "Invalid URL (only http/https absolute addresses are supported)" };
        }
        if (options.Concurrency < 1 || options.Concurrency > 500)
        {
            return fail with { Error = "Concurrency must be between 1 and 500" };
        }
        if (options.DurationSeconds < 1 || options.DurationSeconds > 600)
        {
            return fail with { Error = "Duration must be between 1 and 600 seconds" };
        }
        if (string.Equals(RunningId, "", StringComparison.Ordinal) == false && !string.Equals(RunningId, taskId, StringComparison.Ordinal))
        {
            return fail with { Error = "A stress test is already running, stop it first" };
        }

        CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(outer);
        _runningCts = cts;
        _runningId = taskId;
        ResetLive();
        CancellationToken token = cts.Token;

        // 统计
        long total = 0, success = 0, failCount = 0, bytes = 0;
        ConcurrentDictionary<string, int> statusCodes = new();
        ConcurrentDictionary<string, int> errorKinds = new();
        // 延迟样本：用定长数组按请求序号写入，避免 List 并发锁；超过上限后按步长抽样
        const int SampleCapacity = 200_000;
        double[] latencies = new double[SampleCapacity];
        long latencyCount = 0;
        object latencyLock = new();

        // 直方图分桶：0-10、10-50、50-100、100-200、200-500、500-1000、1000-2000、2000+
        int[] bucketEdges = { 0, 10, 50, 100, 200, 500, 1000, 2000, int.MaxValue };
        int[] bucketCounts = new int[bucketEdges.Length - 1];

        Stopwatch clock = Stopwatch.StartNew();
        long deadlineMs = options.DurationSeconds * 1000L;

        using SocketsHttpHandler handler = new()
        {
            // 关键：放开每服务器连接数上限，否则 MaxConnectionsPerServer 默认限制会卡住并发
            MaxConnectionsPerServer = Math.Max(16, options.Concurrency * 2),
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
            UseCookies = false,
            ConnectTimeout = TimeSpan.FromMilliseconds(Math.Max(1000, options.TimeoutMs)),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };
        using HttpClient client = new(handler, disposeHandler: false)
        {
            Timeout = TimeSpan.FromMilliseconds(Math.Max(500, options.TimeoutMs)),
        };

        // 解析自定义请求头（每行 "Key: Value"）
        Dictionary<string, string> extraHeaders = ParseHeaders(options.Headers, out string headerError);
        if (!string.IsNullOrEmpty(headerError))
        {
            _runningId = "";
            cts.Dispose();
            return fail with { Error = headerError };
        }

        Channel<int> queue = Channel.CreateBounded<int>(new BoundedChannelOptions(Math.Max(64, options.Concurrency * 4))
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = false,
            SingleWriter = true,
        });

        // 生产者：持续投递任务序号直到超时；序号仅用于标记"已派发"
        Task producer = Task.Run(async () =>
        {
            int seq = 0;
            try
            {
                while (!token.IsCancellationRequested && clock.ElapsedMilliseconds < deadlineMs)
                {
                    await queue.Writer.WriteAsync(seq++, token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                // 正常停止
            }
            finally
            {
                queue.Writer.TryComplete();
            }
        }, token);

        async Task WorkerAsync()
        {
            while (await queue.Reader.WaitToReadAsync(token).ConfigureAwait(false))
            {
                while (queue.Reader.TryRead(out _))
                {
                    if (token.IsCancellationRequested || clock.ElapsedMilliseconds >= deadlineMs)
                    {
                        return;
                    }
                    long startedTicks = Stopwatch.GetTimestamp();
                    int status = 0;
                    long bodyBytes = 0;
                    string errorKind = "";
                    try
                    {
                        using HttpRequestMessage request = new(new HttpMethod(options.Method), target);
                        foreach ((string key, string value) in extraHeaders)
                        {
                            if (!request.Headers.TryAddWithoutValidation(key, value))
                            {
                                request.Content?.Headers.TryAddWithoutValidation(key, value);
                            }
                        }
                        if (!string.IsNullOrEmpty(options.Body)
                            && options.Method is "POST" or "PUT" or "PATCH" or "DELETE")
                        {
                            request.Content = new StringContent(options.Body);
                            if (!extraHeaders.ContainsKey("Content-Type"))
                            {
                                request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
                            }
                        }

                        using HttpResponseMessage response = await client
                            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
                            .ConfigureAwait(false);
                        status = (int)response.StatusCode;
                        bodyBytes = response.Content.Headers.ContentLength ?? 0;
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        return;
                    }
                    catch (TaskCanceledException)
                    {
                        errorKind = "timeout";
                    }
                    catch (HttpRequestException ex)
                    {
                        errorKind = ex.InnerException is System.Net.Sockets.SocketException sock
                            ? $"socket:{sock.SocketErrorCode}"
                            : "http";
                    }
                    catch (Exception ex)
                    {
                        errorKind = ex.GetType().Name;
                    }

                    double elapsedMs = (Stopwatch.GetTimestamp() - startedTicks) * 1000.0 / Stopwatch.Frequency;
                    Interlocked.Increment(ref total);
                    Interlocked.Add(ref bytes, bodyBytes);
                    Interlocked.Increment(ref _liveTotal);
                    Interlocked.Add(ref _liveBytes, bodyBytes);
                    Interlocked.Add(ref _liveLatencySumMicros, (long)(elapsedMs * 1000));

                    if (status >= 200 && status < 400 && string.IsNullOrEmpty(errorKind))
                    {
                        Interlocked.Increment(ref success);
                        Interlocked.Increment(ref _liveSuccess);
                        statusCodes.AddOrUpdate(status.ToString(CultureInfo.InvariantCulture), 1, (_, v) => v + 1);
                    }
                    else
                    {
                        Interlocked.Increment(ref failCount);
                        Interlocked.Increment(ref _liveFail);
                        if (status > 0)
                        {
                            statusCodes.AddOrUpdate(status.ToString(CultureInfo.InvariantCulture), 1, (_, v) => v + 1);
                        }
                        string key = string.IsNullOrEmpty(errorKind) ? $"http:{status}" : errorKind;
                        errorKinds.AddOrUpdate(key, 1, (_, v) => v + 1);
                    }

                    // 采样延迟：前 20 万条全收，之后按 1/16 抽样，保证 p99 仍有统计意义
                    lock (latencyLock)
                    {
                        if (latencyCount < SampleCapacity)
                        {
                            latencies[latencyCount++] = elapsedMs;
                        }
                        else if ((total & 0xF) == 0)
                        {
                            latencies[(int)(latencyCount++ % SampleCapacity)] = elapsedMs;
                        }
                    }

                    int bucketIndex = Array.FindIndex(bucketEdges, edge => elapsedMs < edge) - 1;
                    if (bucketIndex < 0)
                    {
                        bucketIndex = 0;
                    }
                    if (bucketIndex >= bucketCounts.Length)
                    {
                        bucketIndex = bucketCounts.Length - 1;
                    }
                    Interlocked.Increment(ref bucketCounts[bucketIndex]);
                }
            }
        }

        Task[] workers = Enumerable.Range(0, options.Concurrency).Select(_ => Task.Run(WorkerAsync, token)).ToArray();
        try
        {
            await Task.WhenAll(workers).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // 取消后等待收尾
        }
        finally
        {
            await producer.ConfigureAwait(false);
            _runningId = "";
            _runningCts = null;
            cts.Dispose();
        }

        clock.Stop();
        double seconds = Math.Max(0.001, clock.Elapsed.TotalSeconds);
        List<double> samples;
        lock (latencyLock)
        {
            samples = new List<double>((int)Math.Min(latencyCount, SampleCapacity));
            for (int i = 0; i < Math.Min(latencyCount, SampleCapacity); i++)
            {
                samples.Add(latencies[i]);
            }
        }
        samples.Sort();

        double Percentile(double p)
        {
            if (samples.Count == 0)
            {
                return 0;
            }
            int index = (int)Math.Clamp(Math.Ceiling(p * samples.Count) - 1, 0, samples.Count - 1);
            return samples[index];
        }

        List<LatencyBucket> histogram = new();
        for (int i = 0; i < bucketCounts.Length; i++)
        {
            histogram.Add(new LatencyBucket(bucketEdges[i], bucketEdges[i + 1] == int.MaxValue ? -1 : bucketEdges[i + 1], bucketCounts[i]));
        }

        return new StressReport(
            taskId,
            options.Url,
            options.Method,
            options.Concurrency,
            options.DurationSeconds,
            total,
            success,
            failCount,
            Math.Round(total / seconds, 2),
            samples.Count == 0 ? 0 : Math.Round(samples.Average(), 2),
            Math.Round(Percentile(0.50), 2),
            Math.Round(Percentile(0.90), 2),
            Math.Round(Percentile(0.99), 2),
            samples.Count == 0 ? 0 : Math.Round(samples[0], 2),
            samples.Count == 0 ? 0 : Math.Round(samples[^1], 2),
            histogram,
            new Dictionary<string, int>(statusCodes),
            new Dictionary<string, int>(errorKinds),
            bytes,
            cts.IsCancellationRequested);
    }

    /// <summary>
    /// 解析 "Key: Value" 多行请求头；格式错误返回错误文案。
    /// </summary>
    /// <param name="raw">请求头原文，每行 <c>Key: Value</c>；空行与 <c>#</c> 开头的行忽略。</param>
    /// <param name="error">格式错误时的提示文案；成功为空串。</param>
    /// <returns>键不区分大小写的请求头字典。</returns>
    private static Dictionary<string, string> ParseHeaders(string raw, out string error)
    {
        Dictionary<string, string> map = new(StringComparer.OrdinalIgnoreCase);
        error = "";
        if (string.IsNullOrWhiteSpace(raw))
        {
            return map;
        }
        foreach (string line in raw.Split('\n'))
        {
            string trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                continue;
            }
            int colon = trimmed.IndexOf(':');
            if (colon <= 0)
            {
                error = $"Invalid header format: {trimmed} (expected: Key: Value)";
                return map;
            }
            map[trimmed[..colon].Trim()] = trimmed[(colon + 1)..].Trim();
        }
        return map;
    }
}
