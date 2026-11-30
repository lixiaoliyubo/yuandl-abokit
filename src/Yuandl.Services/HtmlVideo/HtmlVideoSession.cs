// 【模块】src/Yuandl.Services/HtmlVideo/HtmlVideoSession.cs
// 【前端入口】经宿主桥接 NativeBridge.HtmlVideo 暴露 —— 前端 hostApi.htmlVideo.*（Yuandl.Web/src/api/host.ts）
// 【调用链】页面 .vue → hostApi.htmlVideo.start → 本文件调度 → HeadlessBrowser(CDP 收帧) → ffmpeg 编码
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace Yuandl.Services.HtmlVideo;

/// <summary>
/// HTML 转视频的会话调度器：管理任务队列、并发、取消与两阶段进度。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么整段都在宿主</b>：起浏览器子进程、连 CDP、把上千张 JPEG 写盘、再起 ffmpeg 编码，
/// 浏览器沙箱一件都做不到。
/// </para>
/// <para>
/// 🔴 <b>并发上限刻意压到 3</b>：每个任务独占一个无头浏览器进程，1920×1080 下单实例常驻内存
/// 300~500MB，开太多会直接把机器拖垮。这一点与「音视频转码」页可以开 8 路不同 ——
/// ffmpeg 是轻量进程，浏览器不是。
/// </para>
/// <para>
/// 🔴 <b>进度按 70 / 30 分配</b>：录制是实时的（4 分钟内容必须跑 4 分钟），编码通常只要几十秒，
/// 按时间占比展示会让进度条长时间停在 99%；固定权重更符合用户感知。
/// </para>
/// </remarks>
internal sealed class HtmlVideoSession
{
    /// <summary>
    /// 渲染阶段在总进度中占的百分比。
    /// </summary>
    private const double RenderWeight = 70;

    /// <summary>
    /// 每个任务缓冲的最大帧数（超出即暂停 ack，形成背压）。
    /// </summary>
    private const int FrameBufferCapacity = 64;

    /// <summary>
    /// 录制循环的轮询间隔（毫秒）：同时也是自动收尾判断的频率。
    /// </summary>
    private const int PollIntervalMs = 200;

    /// <summary>
    /// 自动收尾的最短保护时长（秒）。
    /// </summary>
    private const double MinAutoStopSeconds = 1.0;

    /// <summary>
    /// 自动收尾模式下进度条的爬坡时间常数（秒）：进度按指数逼近渲染权重上限，
    /// 永不触顶也不虚假漂移 —— 内容实际时长未知，不能按上限折算百分比。
    /// </summary>
    private const double AutoStopProgressScaleSeconds = 600;

    /// <summary>
    /// 无头浏览器的可执行文件路径。
    /// </summary>
    private readonly string _browserPath;

    /// <summary>
    /// ffmpeg 的可执行文件路径。
    /// </summary>
    private readonly string _ffmpegPath;

    /// <summary>
    /// 本机可用的视频编码器快照。
    /// </summary>
    private readonly FFmpegVideoCapability _capability;

    /// <summary>
    /// 全部任务（含已结束，供前端表格展示）。
    /// </summary>
    private readonly ConcurrentDictionary<string, JobRunner> _jobs = new(StringComparer.Ordinal);

    /// <summary>
    /// 会话级取消源；「停止全部」与页面卸载走它。
    /// </summary>
    private CancellationTokenSource _session = new();

    /// <summary>
    /// 构造会话。
    /// </summary>
    /// <param name="browserPath">无头浏览器可执行文件路径。</param>
    /// <param name="ffmpegPath">ffmpeg 可执行文件路径。</param>
    /// <param name="capability">本机编码能力快照。</param>
    public HtmlVideoSession(string browserPath, string ffmpegPath, FFmpegVideoCapability capability)
    {
        _browserPath = browserPath;
        _ffmpegPath = ffmpegPath;
        _capability = capability;
    }

    /// <summary>
    /// 当前是否有任务未结束。
    /// </summary>
    public bool IsRunning => _jobs.Values.Any(runner => !runner.Finished);

    /// <summary>
    /// 解析一批任务并立即返回，实际渲染在后台按并发度推进。
    /// </summary>
    /// <param name="batchJson">入参 JSON，形状见 <see cref="HtmlVideoBatchInput"/>。</param>
    /// <param name="eventHub">消息通道（进度 / 终态 / 日志回推）。</param>
    /// <returns>本批次的任务列表与实际并发度，页面据此建表格行。</returns>
    public HtmlVideoStartResult StartBatch(string batchJson, IBridgeEventPublisher eventHub)
    {
        HtmlVideoBatchInput? input = BridgeJson.Deserialize<HtmlVideoBatchInput>(batchJson);
        if (input is null || input.Jobs is null || input.Jobs.Count == 0)
        {
            throw new HostMessageException("pages.htmlVideo.errors.noJobs");
        }

        if (string.IsNullOrWhiteSpace(input.OutputFolder) || !Directory.Exists(input.OutputFolder))
        {
            throw new HostMessageException("pages.htmlVideo.errors.outputNotFound");
        }

        if (_session.IsCancellationRequested)
        {
            _session.Dispose();
            _session = new CancellationTokenSource();
        }

        int maxParallel = Math.Clamp(input.MaxParallel <= 0 ? 2 : input.MaxParallel, 1, 3);
        string outputFolder = input.OutputFolder;

        var started = new List<HtmlVideoJob>();
        var runners = new List<JobRunner>();

        foreach (HtmlVideoJobInput item in input.Jobs)
        {
            HtmlVideoJob job = BuildJob(item, outputFolder);
            var runner = new JobRunner(job, _browserPath, _ffmpegPath, eventHub, _session.Token);
            _jobs[job.TaskId] = runner;
            started.Add(job);
            runners.Add(runner);
        }

        eventHub.Publish(HostMessageNames.HtmlVideoLog, new
        {
            taskId = (string?)null,
            messageKey = "pages.htmlVideo.log.batchStart",
            messageParams = new { count = started.Count, parallel = maxParallel },
        });

        var semaphore = new SemaphoreSlim(maxParallel);
        foreach (JobRunner runner in runners)
        {
            _ = Task.Run(async () =>
            {
                await semaphore.WaitAsync(_session.Token).ConfigureAwait(false);
                try
                {
                    await runner.RunAsync().ConfigureAwait(false);
                }
                finally
                {
                    semaphore.Release();
                }
            });
        }

        return new HtmlVideoStartResult(started, maxParallel);
    }

    /// <summary>
    /// 取消全部任务（浏览器进程与 ffmpeg 进程一并结束）。
    /// </summary>
    /// <returns>被强制结束的任务数。</returns>
    public int CancelAll()
    {
        int killed = 0;
        foreach (JobRunner runner in _jobs.Values)
        {
            if (runner.Kill())
            {
                killed++;
            }
        }

        try
        {
            _session.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 已释放，忽略
        }

        return killed;
    }

    /// <summary>
    /// 结束全部任务并清空队列（页面卸载时调用，防止孤儿进程）。
    /// </summary>
    /// <returns>被强制结束的任务数。</returns>
    public int Reset()
    {
        int killed = CancelAll();
        _jobs.Clear();

        _session.Dispose();
        _session = new CancellationTokenSource();
        return killed;
    }

    /// <summary>
    /// 从队列中移除已完成 / 失败 / 取消的任务行。
    /// </summary>
    /// <returns>实际移除的条目数。</returns>
    public int RemoveFinished()
    {
        int removed = 0;
        foreach ((string taskId, JobRunner runner) in _jobs)
        {
            if (runner.Finished && _jobs.TryRemove(taskId, out _))
            {
                removed++;
            }
        }

        return removed;
    }

    /// <summary>
    /// 把入参校验并转换成任务模型。
    /// </summary>
    /// <param name="item">前端提交的单个任务。</param>
    /// <param name="outputFolder">成品输出目录（已确认存在）。</param>
    /// <returns>可直接执行的任务。</returns>
    private HtmlVideoJob BuildJob(HtmlVideoJobInput item, string outputFolder)
    {
        string kind = (item.SourceKind ?? "file").Trim().ToLowerInvariant();
        string source = (item.SourcePath ?? string.Empty).Trim();

        if (source.Length == 0)
        {
            throw new HostMessageException("pages.htmlVideo.errors.sourceRequired");
        }

        if (kind == "file" && !File.Exists(source))
        {
            throw HostMessageException.With("pages.htmlVideo.errors.sourceNotFound", "path", source);
        }

        if (item.Width < 64 || item.Height < 64)
        {
            throw new HostMessageException("pages.htmlVideo.errors.sizeInvalid");
        }

        if (item.Fps is < 1 or > 120)
        {
            throw new HostMessageException("pages.htmlVideo.errors.fpsInvalid");
        }

        if (item.DurationSeconds is < 0.5 or > 3600)
        {
            throw new HostMessageException("pages.htmlVideo.errors.durationInvalid");
        }

        string format = string.IsNullOrWhiteSpace(item.Format) ? "mp4" : item.Format.Trim().ToLowerInvariant();
        if (format is not ("mp4" or "webm"))
        {
            throw new HostMessageException("pages.htmlVideo.errors.formatInvalid");
        }

        if (format == "webm" && !_capability.HasVp9)
        {
            throw new HostMessageException("pages.htmlVideo.errors.vp9Unavailable");
        }

        string encoder = string.IsNullOrWhiteSpace(item.Encoder) ? _capability.PreferredH264 : item.Encoder.Trim();
        if (format == "webm")
        {
            encoder = "libvpx-vp9";
        }
        else if (!_capability.H264.Contains(encoder, StringComparer.Ordinal))
        {
            throw HostMessageException.With("pages.htmlVideo.errors.encoderUnavailable", "encoder", encoder);
        }

        string name = string.IsNullOrWhiteSpace(item.Name)
            ? (kind == "file"
                ? Path.GetFileNameWithoutExtension(source)
                : $"HTML 视频 {DateTime.Now:HHmmss}")
            : item.Name.Trim();

        // 收尾方式：固定时长最直观；自动收尾要依赖页面自己的状态变量，只能由用户填表达式
        string stopMode = string.IsNullOrWhiteSpace(item.StopMode)
            ? "duration"
            : item.StopMode.Trim().ToLowerInvariant();
        if (stopMode is not ("duration" or "script"))
        {
            throw new HostMessageException("pages.htmlVideo.errors.stopModeInvalid");
        }

        string stopScript = (item.StopScript ?? string.Empty).Trim();
        if (stopMode == "script" && stopScript.Length == 0)
        {
            throw new HostMessageException("pages.htmlVideo.errors.stopScriptRequired");
        }

        string audioPath = (item.AudioPath ?? string.Empty).Trim();
        if (audioPath.Length > 0 && !File.Exists(audioPath))
        {
            throw new HostMessageException("pages.htmlVideo.errors.audioNotFound");
        }

        string safeName = MakeSafeFileName(name);
        string extension = format == "webm" ? "webm" : "mp4";

        return new HtmlVideoJob
        {
            TaskId = Guid.NewGuid().ToString("N"),
            Name = name,
            SourceKind = kind,
            SourcePath = source,
            OutputPath = Path.Combine(outputFolder, $"{safeName}.{extension}"),
            Width = item.Width,
            Height = item.Height,
            Fps = item.Fps,
            DurationSeconds = item.DurationSeconds,
            StopMode = stopMode,
            StopScript = stopScript,
            TailMs = Math.Clamp(item.TailMs <= 0 ? 600 : item.TailMs, 0, 5000),
            WaitBeforeMs = Math.Clamp(item.WaitBeforeMs, 0, 30_000),
            AutoFit = item.AutoFit,
            Background = NormalizeColor(item.Background),
            Format = extension,
            Encoder = encoder,
            Crf = Math.Clamp(item.Crf <= 0 ? 20 : item.Crf, 0, 51),
            Preset = string.IsNullOrWhiteSpace(item.Preset) ? "medium" : item.Preset.Trim(),
            InitScript = item.InitScript ?? string.Empty,
            StartScript = item.StartScript ?? string.Empty,
            HideCss = item.HideCss ?? string.Empty,
            AudioPath = audioPath,
            TotalFrames = (int)Math.Round(item.DurationSeconds * item.Fps),
        };
    }

    /// <summary>
    /// 把任意显示名清洗成合法文件名（去掉 Windows 禁用字符）。
    /// </summary>
    /// <param name="name">原始显示名。</param>
    /// <returns>可安全写盘的文件名（不含扩展名）。</returns>
    private static string MakeSafeFileName(string name)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(name.Length);
        foreach (char ch in name)
        {
            builder.Append(Array.IndexOf(invalid, ch) >= 0 ? '_' : ch);
        }

        string trimmed = builder.ToString().Trim().TrimEnd('.');
        return trimmed.Length == 0 ? "video" : trimmed;
    }

    /// <summary>
    /// 校验并规范化背景色，非法值回退为白色。
    /// </summary>
    /// <param name="color">用户输入的十六进制颜色。</param>
    /// <returns>形如 <c>#ffffff</c> 的合法颜色。</returns>
    private static string NormalizeColor(string? color)
    {
        string value = (color ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            return "#ffffff";
        }

        if (!value.StartsWith('#'))
        {
            value = "#" + value;
        }

        bool valid = value.Length is 4 or 7 or 9 &&
                     value[1..].All(ch => Uri.IsHexDigit(ch));
        return valid ? value.ToLowerInvariant() : "#ffffff";
    }

    /// <summary>
    /// 单个任务的执行器：一次渲染 + 一次编码。
    /// </summary>
    private sealed class JobRunner
    {
        /// <summary>
        /// 任务模型（同时是回推数据源）。
        /// </summary>
        private readonly HtmlVideoJob _job;

        /// <summary>
        /// 无头浏览器路径。
        /// </summary>
        private readonly string _browserPath;

        /// <summary>
        /// ffmpeg 路径。
        /// </summary>
        private readonly string _ffmpegPath;

        /// <summary>
        /// 消息通道。
        /// </summary>
        private readonly IBridgeEventPublisher _eventHub;

        /// <summary>
        /// 会话取消令牌。
        /// </summary>
        private readonly CancellationToken _token;

        /// <summary>
        /// 当前 ffmpeg 进程（取消时强杀）。
        /// </summary>
        private Process? _process;

        /// <summary>
        /// 构造执行器。
        /// </summary>
        /// <param name="job">任务模型。</param>
        /// <param name="browserPath">无头浏览器路径。</param>
        /// <param name="ffmpegPath">ffmpeg 路径。</param>
        /// <param name="eventHub">消息通道。</param>
        /// <param name="token">会话取消令牌。</param>
        public JobRunner(
            HtmlVideoJob job,
            string browserPath,
            string ffmpegPath,
            IBridgeEventPublisher eventHub,
            CancellationToken token)
        {
            _job = job;
            _browserPath = browserPath;
            _ffmpegPath = ffmpegPath;
            _eventHub = eventHub;
            _token = token;
        }

        /// <summary>
        /// 任务是否已到终态。
        /// </summary>
        public bool Finished { get; private set; }

        /// <summary>
        /// 强制结束本任务（浏览器与 ffmpeg 一并杀掉）。
        /// </summary>
        /// <returns>确实杀掉了一个进程时返回 <c>true</c>。</returns>
        public bool Kill()
        {
            bool killed = false;
            Process? process = _process;
            try
            {
                if (process is { HasExited: false })
                {
                    process.Kill(entireProcessTree: true);
                    killed = true;
                }
            }
            catch
            {
                // 进程已退出或无权结束
            }

            return killed;
        }

        /// <summary>
        /// 执行一次完整的渲染 + 编码流程。
        /// </summary>
        /// <returns>流程结束的任务（结果通过消息回推，不通过返回值）。</returns>
        public async Task RunAsync()
        {
            if (_token.IsCancellationRequested)
            {
                Finish("Canceled", string.Empty);
                return;
            }

            _job.Status = "Running";
            _job.Phase = "render";
            PublishProgress();

            _eventHub.Publish(HostMessageNames.HtmlVideoLog, new
            {
                taskId = _job.TaskId,
                messageKey = "pages.htmlVideo.log.renderStart",
                messageParams = new { name = _job.Name },
            });

            string framesDir = Path.Combine(Path.GetTempPath(), "yd-hv-frames", _job.TaskId);
            Directory.CreateDirectory(framesDir);

            try
            {
                int frameCount = await RenderAsync(framesDir).ConfigureAwait(false);
                if (frameCount == 0)
                {
                    throw new InvalidOperationException("浏览器未推送任何画面帧");
                }

                _job.Phase = "encode";
                _job.Progress = RenderWeight;
                PublishProgress();

                _eventHub.Publish(HostMessageNames.HtmlVideoLog, new
                {
                    taskId = _job.TaskId,
                    messageKey = "pages.htmlVideo.log.encodeStart",
                    messageParams = new { frames = frameCount, fps = Math.Round(_job.RealFps, 2) },
                });

                await EncodeAsync(framesDir, frameCount).ConfigureAwait(false);

                _job.Progress = 100;
                _job.Phase = "done";
                _job.OutputSizeBytes = File.Exists(_job.OutputPath) ? new FileInfo(_job.OutputPath).Length : 0;
                Finish("Completed", string.Empty);

                _eventHub.Publish(HostMessageNames.HtmlVideoLog, new
                {
                    taskId = _job.TaskId,
                    messageKey = "pages.htmlVideo.log.completed",
                    messageParams = new { name = _job.Name, frames = frameCount },
                });
            }
            catch (OperationCanceledException)
            {
                Kill();
                Finish("Canceled", string.Empty);
            }
            catch (Exception ex)
            {
                Kill();
                Finish("Failed", ex.Message);
                _eventHub.Publish(HostMessageNames.HtmlVideoLog, new
                {
                    taskId = _job.TaskId,
                    messageKey = "pages.htmlVideo.log.failed",
                    messageParams = new { name = _job.Name, reason = ex.Message },
                });
            }
            finally
            {
                _process?.Dispose();
                _process = null;
                TryDeleteDirectory(framesDir);
            }
        }

        /// <summary>
        /// 启动浏览器、加载页面并实时录制到指定目录。
        /// </summary>
        /// <param name="framesDir">帧序列输出目录。</param>
        /// <returns>实际抓到的帧数。</returns>
        private async Task<int> RenderAsync(string framesDir)
        {
            await using HeadlessBrowser browser = await HeadlessBrowser
                .LaunchAsync(_browserPath, _job.Width, _job.Height, _token)
                .ConfigureAwait(false);

            CdpConnection cdp = browser.Cdp;

            await cdp.SendAsync("Page.enable", null, _token).ConfigureAwait(false);
            await cdp.SendAsync(
                "Emulation.setDeviceMetricsOverride",
                new
                {
                    width = _job.Width,
                    height = _job.Height,
                    deviceScaleFactor = 1,
                    mobile = false,
                },
                _token).ConfigureAwait(false);

            string url = ResolveSourceUrl(framesDir);
            await cdp.SendAsync("Page.navigate", new { url }, _token).ConfigureAwait(false);
            await WaitForReadyAsync(cdp).ConfigureAwait(false);
            await ApplyPageSetupAsync(cdp).ConfigureAwait(false);

            bool autoStop = string.Equals(_job.StopMode, "script", StringComparison.Ordinal);

            // 🔴 快速失败：表达式引用的变量在页面上根本不存在时（ReferenceError），
            // 轮询永远不会命中，任务会默默录满上限（最长 1 小时）。
            // 开录前先验一次表达式；页面脚本稍后定义变量的场景给 3 次重试。
            if (autoStop)
            {
                await ValidateStopExpressionAsync(cdp).ConfigureAwait(false);
            }

            if (_job.WaitBeforeMs > 0)
            {
                await Task.Delay(_job.WaitBeforeMs, _token).ConfigureAwait(false);
            }

            var channel = Channel.CreateBounded<(long SessionId, byte[] Data)>(
                new BoundedChannelOptions(FrameBufferCapacity)
                {
                    SingleReader = true,
                    FullMode = BoundedChannelFullMode.Wait,
                });

            cdp.FrameHandler = async (sessionId, data) =>
            {
                // 通道满时在此等待 —— 不返回就不 ack，浏览器随之暂停推流（背压）
                await channel.Writer.WriteAsync((sessionId, data), _token).ConfigureAwait(false);
            };

            int frameCount = 0;
            Task consumer = Task.Run(async () =>
            {
                int index = 0;
                await foreach ((long sessionId, byte[] data) in channel.Reader.ReadAllAsync(_token).ConfigureAwait(false))
                {
                    index++;
                    string path = Path.Combine(framesDir, $"f{index:D5}.jpg");
                    await File.WriteAllBytesAsync(path, data, _token).ConfigureAwait(false);
                    _job.RenderedFrames = index;
                    await cdp.SendWithoutResponse(
                        "Page.screencastFrameAck",
                        new { sessionId },
                        _token).ConfigureAwait(false);
                }

                frameCount = index;
            }, _token);

            await cdp.SendAsync(
                "Page.startScreencast",
                new
                {
                    format = "jpeg",
                    quality = 92,
                    maxWidth = _job.Width,
                    maxHeight = _job.Height,

                    // 浏览器按合成器节奏（约 60Hz）推帧，与用户要的帧率无关。
                    // 这里按 60/target 降采样，避免「选 30fps 却存了双倍帧」：
                    // 帧数减半、临时目录与编码耗时同步减半；最终输出帧率由 ffmpeg 的 fps 滤镜归一。
                    everyNthFrame = Math.Max(1, (int)Math.Round(60d / _job.Fps)),
                },
                _token).ConfigureAwait(false);

            // 抓帧已就绪，再让页面开播 —— 顺序反过来会丢掉开场的第一帧（这类页面首帧就是封面）
            if (!string.IsNullOrWhiteSpace(_job.StartScript))
            {
                await cdp.EvaluateAsync(_job.StartScript, _token).ConfigureAwait(false);
            }

            var stopwatch = Stopwatch.StartNew();
            bool contentEnded = false;

            // 🔴 「已开播」门槛：表达式为假说明「内容进行中」。很多动画页（如八大操作系统）要等
            // 1.5 秒才自动开播，若不要求先见到过「进行中」证据，轮询在开播前就会命中
            // 「已播完」表达式，成片只剩一秒多。评估失败（上下文抖动）不能算证据。
            bool playbackObserved = false;

            while (stopwatch.Elapsed.TotalSeconds < _job.DurationSeconds)
            {
                await Task.Delay(PollIntervalMs, _token).ConfigureAwait(false);
                double elapsed = stopwatch.Elapsed.TotalSeconds;

                // 至少录满 MinAutoStopSeconds 再判一次，避免「初始化脚本还没来得及 startPlay，
                // isPlaying 仍是 false」时第一轮就误停（这类页面全是这种时序）
                if (autoStop && elapsed >= MinAutoStopSeconds)
                {
                    bool? met = await EvaluateStopConditionAsync(cdp).ConfigureAwait(false);
                    if (met == true && playbackObserved)
                    {
                        contentEnded = true;
                        break;
                    }

                    if (met == false)
                    {
                        playbackObserved = true;
                    }
                }

                _job.ElapsedSeconds = elapsed;
                _job.Progress = autoStop
                    ? Math.Min(
                        RenderWeight - 1,
                        (RenderWeight - 1) * (1 - Math.Exp(-elapsed / AutoStopProgressScaleSeconds)))
                    : Math.Min(RenderWeight - 1, elapsed / _job.DurationSeconds * RenderWeight);
                PublishProgress();
            }

            // 收尾留一点余量：判断为「播完」时最后一句往往还在淡出，直接掐会切掉
            if (contentEnded && _job.TailMs > 0)
            {
                await Task.Delay(_job.TailMs, _token).ConfigureAwait(false);
            }

            if (autoStop)
            {
                _eventHub.Publish(HostMessageNames.HtmlVideoLog, new
                {
                    taskId = _job.TaskId,
                    messageKey = contentEnded
                        ? "pages.htmlVideo.log.autoStopped"
                        : "pages.htmlVideo.log.autoStopTimeout",
                    messageParams = new { seconds = Math.Round(stopwatch.Elapsed.TotalSeconds, 1) },
                });
            }

            await cdp.SendAsync("Page.stopScreencast", null, _token).ConfigureAwait(false);
            channel.Writer.TryComplete();
            await consumer.ConfigureAwait(false);

            double wall = Math.Max(stopwatch.Elapsed.TotalSeconds, 0.001);
            _job.ElapsedSeconds = wall;

            // 🔴 编码帧率必须用实测值：帧数 ÷ 实际秒数，视频时长才严格等于真实时长
            _job.RealFps = frameCount > 0 ? frameCount / wall : _job.Fps;
            _job.RenderedFrames = frameCount;
            return frameCount;
        }

        /// <summary>
        /// 把源描述转换成浏览器可加载的 URL（必要时先把代码片段落盘）。
        /// </summary>
        /// <param name="framesDir">临时目录（用于存放粘贴的 HTML）。</param>
        /// <returns>可直接导航的 URL。</returns>
        private string ResolveSourceUrl(string framesDir)
        {
            if (string.Equals(_job.SourceKind, "url", StringComparison.OrdinalIgnoreCase))
            {
                return _job.SourcePath;
            }

            if (string.Equals(_job.SourceKind, "html", StringComparison.OrdinalIgnoreCase))
            {
                string pagePath = Path.Combine(framesDir, "source.html");
                File.WriteAllText(pagePath, _job.SourcePath, new UTF8Encoding(false));
                return new Uri(pagePath).AbsoluteUri;
            }

            return new Uri(Path.GetFullPath(_job.SourcePath)).AbsoluteUri;
        }

        /// <summary>
        /// 轮询等待页面加载完成（<c>document.readyState === 'complete'</c>）。
        /// </summary>
        /// <param name="cdp">CDP 连接。</param>
        /// <returns>就绪（或超时）后完成的任务。</returns>
        private async Task WaitForReadyAsync(CdpConnection cdp)
        {
            for (int attempt = 0; attempt < 80; attempt++)
            {
                try
                {
                    JsonElement? state = await cdp.EvaluateAsync("document.readyState", _token).ConfigureAwait(false);
                    if (state?.ValueKind == JsonValueKind.String && state.Value.GetString() == "complete")
                    {
                        return;
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    // 导航刚发起时执行上下文尚未创建，属正常，继续等
                }

                await Task.Delay(250, _token).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// 内置「自动铺满」脚本：进入页面自己的录屏模式（<c>recording</c> class，很多动画页
        /// 用它收起控制栏），再把固定尺寸舞台缩放到铺满视口。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 缩放优先委托给页面自带的 <c>resizeStage()</c>（它最清楚自己的布局，比如底部预留车道）；
        /// 页面没有该函数时按「fixed/absolute 定位的 <c>#stage</c> / <c>.stage</c>」通用兜底。
        /// </para>
        /// <para>
        /// 🔴 录屏模式的提示条（如本参考页的 <c>#recording-tip</c>）由加 class 的 CSS 动画触发，
        /// 会入镜 2.5 秒，必须在注入的 CSS 里一并隐藏。
        /// </para>
        /// </remarks>
        private const string AutoFitScript = """
            (() => {
              document.body.classList.add('recording');
              let fitted = false;
              try {
                if (typeof resizeStage === 'function') { resizeStage(); fitted = true; }
              } catch (e) { }
              const stage = document.getElementById('stage') || document.querySelector('.stage');
              if (stage && !fitted) {
                const cs = getComputedStyle(stage);
                const w = parseFloat(cs.width);
                const h = parseFloat(cs.height);
                if ((cs.position === 'fixed' || cs.position === 'absolute') && w > 0 && h > 0) {
                  const s = Math.min(window.innerWidth / w, window.innerHeight / h);
                  stage.style.position = 'fixed';
                  stage.style.top = '50%';
                  stage.style.left = '50%';
                  stage.style.transformOrigin = 'center center';
                  stage.style.transform = 'translate(-50%, -50%) scale(' + s + ')';
                }
              }
            })();
            """;

        /// <summary>
        /// 注入背景色、隐藏元素的 CSS、自动铺满脚本与用户初始化脚本。
        /// </summary>
        /// <param name="cdp">CDP 连接。</param>
        /// <returns>注入完成的任务。</returns>
        private async Task ApplyPageSetupAsync(CdpConnection cdp)
        {
            var css = new StringBuilder();
            css.Append("html,body{margin:0;padding:0;background:").Append(_job.Background).Append(";}");
            if (_job.AutoFit)
            {
                // 录屏模式提示条靠 body class 的 CSS 动画出现，加了 recording 就得藏掉它
                css.Append("#recording-tip{display:none!important}");
            }

            if (!string.IsNullOrWhiteSpace(_job.HideCss))
            {
                css.Append(_job.HideCss);
            }

            string cssLiteral = JsonSerializer.Serialize(css.ToString());
            await cdp.EvaluateAsync(
                $"(()=>{{const s=document.createElement('style');s.textContent={cssLiteral};document.head.appendChild(s);}})()",
                _token).ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(_job.InitScript))
            {
                await cdp.EvaluateAsync(_job.InitScript, _token).ConfigureAwait(false);
            }

            // 放在用户脚本之后：用户脚本若自己处理铺满，内置脚本重复执行也无副作用（幂等）
            if (_job.AutoFit)
            {
                await cdp.EvaluateAsync(AutoFitScript, _token).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// 开录前验证自动收尾表达式在页面上可用（不抛异常即通过，无论返回真假）。
        /// </summary>
        /// <remarks>
        /// 最多尝试 3 次（间隔 400 毫秒）：容忍页面脚本比就绪检测晚一点才定义变量。
        /// 全部失败说明表达式引用的东西在页面上不存在，继续录只会录满上限，
        /// 直接判任务失败并给出原始异常片段。
        /// </remarks>
        /// <param name="cdp">CDP 连接。</param>
        /// <returns>验证通过时完成的任务；不可用则抛异常结束任务。</returns>
        private async Task ValidateStopExpressionAsync(CdpConnection cdp)
        {
            string expression = $"!!({_job.StopScript})";
            string? lastError = null;

            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (attempt > 0)
                {
                    await Task.Delay(400, _token).ConfigureAwait(false);
                }

                try
                {
                    (_, string? error) = await cdp
                        .EvaluateWithDetailAsync(expression, _token)
                        .ConfigureAwait(false);
                    if (error is null)
                    {
                        return;
                    }

                    lastError = error;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    // 导航/上下文切换抖动，重试
                }
            }

            throw new InvalidOperationException(
                $"自动收尾表达式无法在页面执行（请检查变量名是否存在于该页面）：{lastError}");
        }

        /// <summary>
        /// 求值自动收尾表达式，判断页面是否已播完。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 页面在播放过程中可能整页重排、重载，执行上下文短暂失效会让求值抛异常；
        /// 返回 <see langword="null"/> 表示「这一轮不可信」，调用方当「还没播完」继续录，
        /// 也不能把它当「已开播」证据。
        /// </para>
        /// </remarks>
        /// <param name="cdp">CDP 连接。</param>
        /// <returns>表达式返回真值为 <see langword="true"/>（已播完）、假值为
        /// <see langword="false"/>（进行中）、求值失败为 <see langword="null"/>。</returns>
        private async Task<bool?> EvaluateStopConditionAsync(CdpConnection cdp)
        {
            string expression = $"!!({_job.StopScript})";
            try
            {
                JsonElement? value = await cdp.EvaluateAsync(expression, _token).ConfigureAwait(false);
                return value?.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    _ => null,
                };
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // 页面正在切换执行上下文（重载/跳转）时求值会抖一次，作废本轮
                return null;
            }
        }

        /// <summary>
        /// 调用 ffmpeg 把 JPEG 序列编码成目标容器。
        /// </summary>
        /// <param name="framesDir">帧序列目录。</param>
        /// <param name="frameCount">帧总数（用于换算编码进度）。</param>
        /// <returns>编码完成的任务。</returns>
        private async Task EncodeAsync(string framesDir, int frameCount)
        {
            var psi = new ProcessStartInfo
            {
                FileName = _ffmpegPath,
                Arguments = BuildEncodeArguments(framesDir),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                StandardErrorEncoding = Encoding.UTF8,
            };

            _process = new Process { StartInfo = psi };
            _process.Start();
            _process.BeginOutputReadLine();

            double totalSeconds = _job.RealFps > 0 ? frameCount / _job.RealFps : _job.DurationSeconds;
            string? errorTail = null;

            while (await _process.StandardError.ReadLineAsync(_token).ConfigureAwait(false) is { } line)
            {
                if (line.StartsWith("out_time_us=", StringComparison.Ordinal) &&
                    long.TryParse(line["out_time_us=".Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out long microseconds) &&
                    microseconds > 0 &&
                    totalSeconds > 0)
                {
                    double encoded = microseconds / 1_000_000d;
                    _job.Progress = RenderWeight + Math.Min(29, encoded / totalSeconds * (100 - RenderWeight));
                    PublishProgress();
                }
                else if (line.Length > 0 && !line.Contains('='))
                {
                    // ffmpeg 的人类可读错误行：留最后一行做诊断
                    errorTail = line.Trim();
                }
            }

            await _process.WaitForExitAsync(_token).ConfigureAwait(false);

            if (_process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    errorTail is null
                        ? $"ffmpeg 退出码 {_process.ExitCode}"
                        : $"ffmpeg 退出码 {_process.ExitCode}：{errorTail}");
            }
        }

        /// <summary>
        /// 组装 ffmpeg 编码参数。
        /// </summary>
        /// <remarks>
        /// 编码器能力差异极大：<c>libx264</c> / <c>libvpx-vp9</c> 走 CRF，硬件与 MediaFoundation 编码器
        /// 只认码率，传 CRF 会直接报参数错误，故按编码器分流。
        /// </remarks>
        /// <param name="framesDir">帧序列目录。</param>
        /// <returns>不含可执行文件名的参数串。</returns>
        private string BuildEncodeArguments(string framesDir)
        {
            var sb = new StringBuilder();
            sb.Append("-y -hide_banner -nostdin -loglevel error ");
            sb.Append(CultureInfo.InvariantCulture, $"-framerate {_job.RealFps:F6} ");
            sb.Append($"-i \"{Path.Combine(framesDir, "f%05d.jpg")}\" ");

            // 配音音频（可选）：字幕转语音等来源的成品，视频流不受影响
            bool hasAudio = _job.AudioPath.Length > 0;
            if (hasAudio)
            {
                sb.Append($"-i \"{_job.AudioPath}\" ");
            }

            // 输入帧率用实测值（保证时长＝真实时长），再用 fps 滤镜归一到用户要的帧率。
            // 两步缺一不可：只写实测值会让「选 30fps」的输出变成 59.6fps；
            // 只写目标值会让视频比内容短（16849 帧 ÷ 60 = 280.8s，内容实际 282.4s）。
            sb.Append($"-vf fps={_job.Fps} ");
            sb.Append($"-c:v {_job.Encoder} ");

            if (_job.Encoder.StartsWith("libx264", StringComparison.Ordinal))
            {
                sb.Append($"-preset {_job.Preset} -crf {_job.Crf} ");
            }
            else if (string.Equals(_job.Encoder, "libvpx-vp9", StringComparison.Ordinal))
            {
                sb.Append($"-crf {_job.Crf} -b:v 0 ");
            }
            else
            {
                // h264_mf / h264_nvenc / h264_qsv：只支持码率模式
                sb.Append("-b:v 10M ");
            }

            sb.Append("-pix_fmt yuv420p ");
            if (hasAudio)
            {
                // 音频统一转 AAC；-shortest 保证成片时长仍由视频决定
                sb.Append("-c:a aac -b:a 192k -shortest ");
            }
            if (string.Equals(_job.Format, "mp4", StringComparison.OrdinalIgnoreCase))
            {
                sb.Append("-movflags +faststart ");
            }

            sb.Append("-progress pipe:2 ");
            sb.Append($"\"{_job.OutputPath}\"");
            return sb.ToString();
        }

        /// <summary>
        /// 结束任务并回推终态（只发一次）。
        /// </summary>
        /// <param name="status">终态：<c>Completed</c> / <c>Failed</c> / <c>Canceled</c>。</param>
        /// <param name="error">失败原因；非失败时传空串。</param>
        private void Finish(string status, string error)
        {
            if (Finished)
            {
                return;
            }

            Finished = true;
            _job.Status = status;
            _job.Error = error;
            _job.Phase = "done";
            if (status == "Completed")
            {
                _job.Progress = 100;
            }

            _eventHub.Publish(HostMessageNames.HtmlVideoDone, new
            {
                taskId = _job.TaskId,
                status,
                error,
                progress = _job.Progress,
                realFps = Math.Round(_job.RealFps, 3),
                frames = _job.RenderedFrames,
                elapsedSeconds = Math.Round(_job.ElapsedSeconds, 2),
                outputPath = _job.OutputPath,
                outputSizeBytes = _job.OutputSizeBytes,
            });
        }

        /// <summary>
        /// 回推一次进度快照。
        /// </summary>
        private void PublishProgress()
        {
            _eventHub.Publish(HostMessageNames.HtmlVideoProgress, new
            {
                taskId = _job.TaskId,
                status = _job.Status,
                phase = _job.Phase,
                progress = Math.Round(_job.Progress, 2),
                renderedFrames = _job.RenderedFrames,
                totalFrames = _job.TotalFrames,
                realFps = Math.Round(_job.RealFps, 3),
                elapsedSeconds = Math.Round(_job.ElapsedSeconds, 2),
                outputSizeBytes = _job.OutputSizeBytes,
            });
        }

        /// <summary>
        /// 尽力删除临时目录（失败不影响任务结果）。
        /// </summary>
        /// <param name="directory">要删除的目录。</param>
        private static void TryDeleteDirectory(string directory)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    if (Directory.Exists(directory))
                    {
                        Directory.Delete(directory, recursive: true);
                    }

                    return;
                }
                catch
                {
                    Thread.Sleep(150);
                }
            }
        }
    }
}

/// <summary>
/// 启动一批任务后的返回内容。
/// </summary>
/// <param name="Jobs">本批次的任务列表（按提交顺序）。</param>
/// <param name="MaxParallel">实际生效的并发度。</param>
internal sealed record HtmlVideoStartResult(IReadOnlyList<HtmlVideoJob> Jobs, int MaxParallel);
