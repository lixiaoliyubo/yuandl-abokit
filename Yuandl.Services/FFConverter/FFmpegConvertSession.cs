// 【模块】Yuandl.Services/FFConverter/FFmpegConvertSession.cs
// 【前端入口】经宿主桥接 NativeBridge.FFConverter 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Yuandl.Services.FFConverter;

namespace Yuandl.Services.FFConverter;

/// <summary>
/// 单个待转换文件的运行态（前端表格一行）。
/// </summary>
internal sealed class FFmpegJob
{
    /// <summary>
    /// 任务 Id（前端据此把进度/结束消息对回具体行）。
    /// </summary>
    public string TaskId { get; init; } = string.Empty;

    /// <summary>
    /// 文件名（去扩展名）。
    /// </summary>
    public string FileName { get; init; } = string.Empty;

    /// <summary>
    /// 输入绝对路径。
    /// </summary>
    public string InputPath { get; init; } = string.Empty;

    /// <summary>
    /// 输出绝对路径。
    /// </summary>
    public string OutputPath { get; init; } = string.Empty;

    /// <summary>
    /// 目标扩展名（含点，小写），如 <c>.mp4</c>。
    /// </summary>
    public string FileType { get; init; } = string.Empty;

    /// <summary>
    /// 源文件字节数（前端格式化成 B/KB/MB）。
    /// </summary>
    public long SizeBytes { get; init; }

    /// <summary>
    /// 源媒体总时长（秒）；未解析出时为 0。
    /// </summary>
    public double TotalDurationSeconds { get; set; }

    /// <summary>
    /// FFmpeg 报告的总时长文本（<c>hh:mm:ss</c>）。
    /// </summary>
    public string TotalDuration { get; set; } = string.Empty;

    /// <summary>
    /// 转换进度百分比（0~100）。
    /// </summary>
    public double Progress { get; set; }

    /// <summary>
    /// 当前帧率。
    /// </summary>
    public string Fps { get; set; } = string.Empty;

    /// <summary>
    /// 当前帧号。
    /// </summary>
    public string Frame { get; set; } = string.Empty;

    /// <summary>
    /// 已产出字节数（前端格式化成 B/KB/MB）。
    /// </summary>
    public long OutputSizeBytes { get; set; }

    /// <summary>
    /// 码率（如 <c>1500.0kbits/s</c>）。
    /// </summary>
    public string Bitrate { get; set; } = string.Empty;

    /// <summary>
    /// 状态：<c>Pending</c> / <c>Running</c> / <c>Completed</c> / <c>Canceled</c> / <c>Failed</c>。
    /// </summary>
    public string Status { get; set; } = "Pending";

    /// <summary>
    /// 失败时的错误说明（空串表示无错误）。
    /// </summary>
    public string Error { get; set; } = string.Empty;
}

/// <summary>
/// 媒体格式转换会话（FFConverter 页）—— 基于外部 <c>ffmpeg.exe</c> 的批量转码编排。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么整条链路在宿主</b>：转码是启动外部进程 + 解析其 stderr 进度流 + 写本地文件，
/// 浏览器沙箱一件都做不到；且"多线程并发转码"必须是进程级并行。
/// </para>
/// <para>
/// 🔴 <b>实现要点</b>：
/// <list type="number">
///   <item>**不再截断**，完整转码。转码参数走命令行参数
///         （<c>-c:v libx264 -c:a aac -ar 44100</c> 等）。</item>
///   <item>按<b>目标格式类别</b>（视频/音频/纯音频容器）分流参数，避免音频格式被塞视频轨道。</item>
///   <item>用<b>可配并发度</b>（默认 CPU 核数的一半，最少 1 最多 4）的工作池并行。</item>
///   <item>给每个任务分配 <c>TaskId</c>，进度/结束消息带 Id，前端精确对行
///         （避免"同名文件串行"的隐患）。</item>
/// </list>
/// </para>
/// <para>
/// <b>进度来源</b>：ffmpeg 的 <c>-progress pipe:2</c>（写成 <c>key=value</c> 行）比解析
/// 人类可读的 stderr 稳得多，故用它拿 <c>out_time_us</c> / <c>frame</c> / <c>fps</c> / <c>bitrate</c> /
/// <c>total_size</c>；总时长单独由 <c>ffprobe</c> 式的 <c>-i</c> 首帧探测（见 <see cref="ProbeDuration"/>）。
/// </para>
/// </remarks>
internal sealed class FFmpegConvertSession
{
    /// <summary>
    /// 支持的目标格式（顺序与前端下拉一致，共 25 项）。
    /// </summary>
    public static readonly string[] OutFormats =
    {
        // 视频（13）
        "MP4", "AVI", "MKV", "MOV", "WMV", "FLV", "WEBM", "MPEG", "M4V", "TS", "3GP", "F4V", "RMVB",
        // 音频（12）
        "MP3", "WAV", "M4A", "AAC", "FLAC", "OGG", "WMA", "ALAC", "AIFF", "PCM", "AC3", "DSD",
    };

    /// <summary>
    /// 纯音频容器（不写视频轨）。
    /// </summary>
    private static readonly HashSet<string> AudioOnlyFormats = new(StringComparer.OrdinalIgnoreCase)
    {
        "MP3", "WAV", "M4A", "AAC", "FLAC", "OGG", "WMA", "ALAC", "AIFF", "PCM", "AC3", "DSD",
    };

    /// <summary>
    /// 全部任务表（TaskId → 执行器）；历史任务会保留到 <see cref="Reset"/>。
    /// </summary>
    private readonly ConcurrentDictionary<string, JobRunner> _jobs = new(StringComparer.Ordinal);

    /// <summary>
    /// <c>ffmpeg.exe</c> 的绝对路径。
    /// </summary>
    private readonly string _ffmpegPath;

    /// <summary>
    /// 整体取消令牌（"停止转换"按钮触发）。
    /// </summary>
    private CancellationTokenSource _session = new();

    /// <summary>
    /// 创建转换会话。
    /// </summary>
    /// <param name="ffmpegPath"><c>ffmpeg.exe</c> 的绝对路径。</param>
    public FFmpegConvertSession(string ffmpegPath)
    {
        _ffmpegPath = ffmpegPath;
    }

    /// <summary>
    /// 当前会话是否正在转换（有未结束的任务）。
    /// </summary>
    public bool IsRunning => _jobs.Values.Any(r => !r.Finished);

    /// <summary>
    /// 解析一批文件并启动转换。返回每个文件对应的任务描述（前端据此建表格行）。
    /// </summary>
    /// <param name="batchJson">入参 JSON：<c>{ inputs:[...], outputFolder, format, maxParallel }</c>。</param>
    /// <param name="eventHub">消息通道（进度/日志/结束回推）。</param>
    /// <returns>本批次的任务列表与实际并发度，供前端建表格行。</returns>
    public StartBatchResult StartBatch(string batchJson, IBridgeEventPublisher eventHub)
    {
        BatchInput? input = BridgeJson.Deserialize<BatchInput>(batchJson);
        if (input is null)
        {
            throw new HostMessageException("pages.fFConverter.errors.invalidParams");
        }

        string format = (input.Format ?? string.Empty).Trim();
        if (format.Length == 0)
        {
            throw new HostMessageException("pages.fFConverter.errFormatRequired");
        }
        if (!OutFormats.Contains(format, StringComparer.OrdinalIgnoreCase))
        {
            throw HostMessageException.With(
                "pages.fFConverter.errors.formatUnsupported", "format", format);
        }
        if (string.IsNullOrWhiteSpace(input.OutputFolder))
        {
            throw new HostMessageException("pages.fFConverter.errOutputRequired");
        }
        if (!Directory.Exists(input.OutputFolder))
        {
            throw HostMessageException.With(
                "pages.fFConverter.errors.outputNotFound",
                "folder",
                input.OutputFolder,
                input.OutputFolder);
        }

        // 过滤：扩展名 ∈ OutFormats 且 ≠ 目标格式（转大写比对）
        var sources = new List<string>();
        foreach (string raw in input.Inputs ?? new List<string>())
        {
            if (string.IsNullOrWhiteSpace(raw) || !File.Exists(raw))
            {
                continue;
            }
            string ext = Path.GetExtension(raw);
            if (ext.Length < 2)
            {
                continue;
            }
            string extName = ext[1..].ToUpperInvariant();
            if (OutFormats.Contains(extName, StringComparer.OrdinalIgnoreCase) &&
                !string.Equals(extName, format, StringComparison.OrdinalIgnoreCase))
            {
                sources.Add(raw);
            }
        }

        if (sources.Count == 0)
        {
            throw new HostMessageException("pages.fFConverter.errors.noMediaFiles");
        }

        // 重置会话令牌（上一次可能已被取消）
        if (_session.IsCancellationRequested)
        {
            _session.Dispose();
            _session = new CancellationTokenSource();
        }

        int maxParallel = Math.Clamp(input.MaxParallel <= 0 ? Environment.ProcessorCount / 2 : input.MaxParallel, 1, 8);
        string outFolder = input.OutputFolder;
        string lowerFormat = format.ToLowerInvariant();

        var started = new List<FFmpegJob>();
        foreach (string source in sources)
        {
            var fi = new FileInfo(source);
            string outPath = Path.Combine(
                outFolder,
                Path.ChangeExtension(Path.GetFileName(source), $".{lowerFormat}"));

            var job = new FFmpegJob
            {
                TaskId = Guid.NewGuid().ToString("N"),
                FileName = Path.GetFileNameWithoutExtension(source),
                InputPath = source,
                OutputPath = outPath,
                FileType = $".{lowerFormat}",
                SizeBytes = fi.Exists ? fi.Length : 0,
                Status = "Pending",
            };
            started.Add(job);
            _jobs[job.TaskId] = new JobRunner(job, _ffmpegPath, lowerFormat, eventHub, _session.Token);
        }

        // 日志只回词条键 + 参数（句子与 emoji 由前端词条渲染）
        eventHub.Publish(HostMessageNames.FFConverterLog,
            new
            {
                taskId = (string?)null,
                messageKey = "pages.fFConverter.log.batchStart",
                messageParams = new { count = started.Count, parallel = maxParallel },
            });

        // 用信号量限制并发（"多线程"要求的落点）
        var semaphore = new SemaphoreSlim(maxParallel);
        foreach (JobRunner runner in _jobs.Values)
        {
            if (!started.Any(j => j.TaskId == runner.Job.TaskId))
            {
                continue; // 不属于本批次（历史任务）
            }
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

        return new StartBatchResult
        {
            Jobs = started,
            MaxParallel = maxParallel,
        };
    }

    /// <summary>
    /// 取消全部在跑的转换（"停止转换"按钮）。
    /// </summary>
    /// <returns>被强制结束的进程数（已结束的任务不计）。</returns>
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
        }
        return killed;
    }

    /// <summary>
    /// 页面卸载时释放：停掉所有进程并回收。
    /// </summary>
    /// <returns>被强制结束的进程数。</returns>
    public int Reset()
    {
        int killed = CancelAll();
        _jobs.Clear();
        return killed;
    }

    /// <summary>
    /// 探测媒体总时长（秒）。解析 ffmpeg 的 <c>Duration: hh:mm:ss.xx</c> 行。
    /// </summary>
    /// <param name="process">已启动的 ffmpeg 进程（当前实现未使用）。</param>
    /// <returns>恒为 0；真实时长由 <c>JobRunner.ProbeDurationAsync</c> 回填。</returns>
    internal static double ProbeDuration(Process process)
    {
        // 由 RunAsync 在解析 -i 输出时回填，见 JobRunner。
        _ = process;
        return 0;
    }

    /// <summary>
    /// <c>StartBatch</c> 的入参。
    /// </summary>
    internal sealed class BatchInput
    {
        /// <summary>
        /// 待转换文件的绝对路径列表。
        /// </summary>
        public List<string>? Inputs { get; set; }

        /// <summary>
        /// 输出目录的绝对路径，须已存在。
        /// </summary>
        public string? OutputFolder { get; set; }

        /// <summary>
        /// 目标格式名（取自 <see cref="OutFormats"/>）。
        /// </summary>
        public string? Format { get; set; }

        /// <summary>
        /// 期望并发度；小于等于 0 时按 CPU 核数一半处理。
        /// </summary>
        public int MaxParallel { get; set; }
    }

    /// <summary>
    /// <c>StartBatch</c> 的结果。
    /// </summary>
    internal sealed class StartBatchResult
    {
        /// <summary>
        /// 本批次建立的任务列表，顺序与入参文件顺序一致。
        /// </summary>
        public List<FFmpegJob> Jobs { get; init; } = new();

        /// <summary>
        /// 实际生效的并发度（1–8）。
        /// </summary>
        public int MaxParallel { get; init; }
    }

    /// <summary>
    /// 单任务的执行器（持有自己的进程，可被独立 kill）。
    /// </summary>
    private sealed class JobRunner
    {
        /// <summary>
        /// 该执行器对应的任务运行态（前端表格一行）。
        /// </summary>
        private readonly FFmpegJob _job;

        /// <summary>
        /// <c>ffmpeg.exe</c> 的绝对路径。
        /// </summary>
        private readonly string _ffmpegPath;

        /// <summary>
        /// 目标格式（小写、不含点），如 <c>mp4</c>。
        /// </summary>
        private readonly string _format;

        /// <summary>
        /// 消息通道（进度/日志/结束回推）。
        /// </summary>
        private readonly IBridgeEventPublisher _eventHub;

        /// <summary>
        /// 会话级取消令牌。
        /// </summary>
        private readonly CancellationToken _token;

        /// <summary>
        /// 当前 ffmpeg 进程；未启动或已回收时为 <c>null</c>。
        /// </summary>
        private Process? _process;

        /// <summary>
        /// 对应的任务运行态。
        /// </summary>
        public FFmpegJob Job => _job;

        /// <summary>
        /// 任务是否已进入终态（完成 / 取消 / 失败）。
        /// </summary>
        public bool Finished { get; private set; }

        /// <summary>
        /// 创建单任务执行器。
        /// </summary>
        /// <param name="job">任务运行态。</param>
        /// <param name="ffmpegPath"><c>ffmpeg.exe</c> 的绝对路径。</param>
        /// <param name="format">目标格式（小写、不含点）。</param>
        /// <param name="eventHub">消息通道。</param>
        /// <param name="token">会话级取消令牌。</param>
        public JobRunner(FFmpegJob job, string ffmpegPath, string format, IBridgeEventPublisher eventHub, CancellationToken token)
        {
            _job = job;
            _ffmpegPath = ffmpegPath;
            _format = format;
            _eventHub = eventHub;
            _token = token;
        }

        /// <summary>
        /// 强制结束本任务对应的 ffmpeg 进程。
        /// </summary>
        /// <returns>确实杀掉了进程返回 true；进程不存在或已退出返回 false。</returns>
        public bool Kill()
        {
            try
            {
                if (_process is { HasExited: false })
                {
                    _process.Kill(entireProcessTree: true);
                    _process.WaitForExit(500);
                    return true;
                }
            }
            catch
            {
                // 进程可能刚好退出
            }
            return false;
        }

        /// <summary>
        /// 执行一次转码：探时长 → 起 ffmpeg → 解析进度 → 回推终态。
        /// </summary>
        /// <returns>转码结束（成功 / 取消 / 失败）后完成的任务。</returns>
        public async Task RunAsync()
        {
            if (_token.IsCancellationRequested)
            {
                Finish("Canceled", string.Empty);
                return;
            }

            _job.Status = "Running";
            PublishJob();
            _eventHub.Publish(HostMessageNames.FFConverterLog,
                new
                {
                    taskId = _job.TaskId,
                    messageKey = "pages.fFConverter.log.fileStart",
                    messageParams = new { file = $"{_job.FileName}{_job.FileType}" },
                });

            try
            {
                // 1) 先探总时长（-i 单跑一次，解析 "Duration:"）
                _job.TotalDurationSeconds = await ProbeDurationAsync().ConfigureAwait(false);
                if (_job.TotalDurationSeconds > 0)
                {
                    _job.TotalDuration = TimeSpan.FromSeconds(_job.TotalDurationSeconds).ToString(@"hh\:mm\:ss");
                }

                var psi = new ProcessStartInfo
                {
                    FileName = _ffmpegPath,
                    Arguments = BuildArguments(),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8,
                };

                _process = new Process { StartInfo = psi };
                _process.Start();

                Task stdout = ReadStdoutAsync(_process.StandardOutput);
                Task stderr = ReadProgressAsync(_process.StandardError);

                await _process.WaitForExitAsync(_token).ConfigureAwait(false);
                await Task.WhenAll(stdout, stderr).ConfigureAwait(false);

                if (_token.IsCancellationRequested || IsKilled(_process))
                {
                    Finish("Canceled", string.Empty);
                }
                else if (_process.ExitCode == 0)
                {
                    _job.Progress = 100;
                    _job.OutputSizeBytes = File.Exists(_job.OutputPath) ? new FileInfo(_job.OutputPath).Length : _job.OutputSizeBytes;
                    Finish("Completed", string.Empty);
                    _eventHub.Publish(HostMessageNames.FFConverterLog,
                        new
                        {
                            taskId = _job.TaskId,
                            messageKey = "pages.fFConverter.log.fileDone",
                            messageParams = new { file = $"{_job.FileName}{_job.FileType}" },
                        });
                }
                else
                {
                    // 诊断字段用中性的键值形态（不含界面文案）
                    Finish("Failed", $"exitCode={_process.ExitCode}");
                    _eventHub.Publish(HostMessageNames.FFConverterLog,
                        new
                        {
                            taskId = _job.TaskId,
                            messageKey = "pages.fFConverter.log.fileFailed",
                            messageParams = new
                            {
                                file = $"{_job.FileName}{_job.FileType}",
                                code = _process.ExitCode,
                            },
                        });
                }
            }
            catch (OperationCanceledException)
            {
                Kill();
                Finish("Canceled", string.Empty);
            }
            catch (Exception ex)
            {
                Finish("Failed", ex.Message);
                _eventHub.Publish(HostMessageNames.FFConverterLog,
                    new
                    {
                        taskId = _job.TaskId,
                        messageKey = "pages.fFConverter.log.fileError",
                        messageParams = new
                        {
                            file = $"{_job.FileName}{_job.FileType}",
                            reason = ex.Message,
                        },
                    });
            }
            finally
            {
                _process?.Dispose();
                _process = null;
            }
        }

        /// <summary>
        /// 判断进程是否被强行终止（退出码 -1）。
        /// </summary>
        /// <param name="process">要检查的进程。</param>
        /// <returns>已退出且退出码为 -1 时返回 true。</returns>
        private static bool IsKilled(Process process)
        {
            try
            {
                return process.HasExited && process.ExitCode == -1;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 组装 ffmpeg 命令行参数。
        /// </summary>
        /// <remarks>
        /// 视频格式：<c>-c:v libx264 -preset medium -crf 23 -c:a aac -ar 44100 -movflags +faststart</c>；
        /// 音频格式：<c>-vn -c:a &lt;对应编码器&gt; -ar 44100</c>。
        /// 这里按目标容器分流，避免"MP3 目标却带视频轨"这类逻辑错误。
        /// </remarks>
        /// <returns>不含可执行文件名的 ffmpeg 参数串。</returns>
        private string BuildArguments()
        {
            var sb = new StringBuilder();
            sb.Append("-y -hide_banner -nostdin ");
            sb.Append($"-i \"{_job.InputPath}\" ");

            bool audioOnly = AudioOnlyFormats.Contains(_format);
            if (audioOnly)
            {
                sb.Append("-vn ");
                sb.Append($"-c:a {AudioCodecFor(_format)} ");
                sb.Append("-ar 44100 ");
            }
            else
            {
                sb.Append("-c:v libx264 -preset medium -crf 23 ");
                sb.Append("-c:a aac -ar 44100 ");
                sb.Append("-pix_fmt yuv420p ");
                if (string.Equals(_format, "MP4", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(_format, "M4V", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(_format, "MOV", StringComparison.OrdinalIgnoreCase))
                {
                    sb.Append("-movflags +faststart ");
                }
            }

            // 进度写到 stderr 的 key=value 流（与人类可读日志混在 stderr 里，解析时用前缀区分）
            sb.Append("-progress pipe:2 ");
            sb.Append($"\"{_job.OutputPath}\"");
            return sb.ToString();
        }

        /// <summary>
        /// 把目标音频格式映射到 ffmpeg 编码器名。
        /// </summary>
        /// <param name="format">目标格式名（大小写不敏感）。</param>
        /// <returns>ffmpeg 编码器名；未知格式回退为 <c>aac</c>。</returns>
        private static string AudioCodecFor(string format) => format.ToUpperInvariant() switch
        {
            "MP3" => "libmp3lame",
            "WAV" or "PCM" => "pcm_s16le",
            "M4A" or "AAC" => "aac",
            "FLAC" => "flac",
            "OGG" => "libvorbis",
            "WMA" => "wmav2",
            "ALAC" => "alac",
            "AIFF" => "pcm_s16be",
            "AC3" => "ac3",
            "DSD" => "dsd_lsbf", // 需 ffmpeg 支持；不支持时由 ffmpeg 报错，页面显示失败原因
            _ => "aac",
        };

        /// <summary>
        /// 用 <c>ffmpeg -i</c> 探测媒体总时长。
        /// </summary>
        /// <returns>总时长（秒）；未解析出或失败时返回 0。</returns>
        private async Task<double> ProbeDurationAsync()
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = _ffmpegPath,
                    Arguments = $"-hide_banner -i \"{_job.InputPath}\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true,
                    StandardErrorEncoding = Encoding.UTF8,
                };
                using var probe = new Process { StartInfo = psi };
                probe.Start();
                string err = await probe.StandardError.ReadToEndAsync().ConfigureAwait(false);
                try
                {
                    probe.WaitForExit(3000);
                }
                catch
                {
                }
                Match m = Regex.Match(err, @"Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)");
                if (m.Success)
                {
                    int h = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                    int mi = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                    double s = double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
                    return h * 3600 + mi * 60 + s;
                }
            }
            catch
            {
                // 探测失败不致命：进度条退化为"不确定"，仍能完成转换
            }
            return 0;
        }

        /// <summary>
        /// 读完 stdout 直到流结束，防止管道写满阻塞子进程。
        /// </summary>
        /// <param name="reader">子进程标准输出读取器。</param>
        private static async Task ReadStdoutAsync(StreamReader reader)
        {
            // -progress 走 stderr；stdout 一般空，但保险起见读干净，避免管道写满阻塞
            while (await reader.ReadLineAsync().ConfigureAwait(false) is not null)
            {
            }
        }

        /// <summary>
        /// 解析 stderr：区分 <c>-progress</c> 的 key=value 行与 ffmpeg 的人类可读日志行。
        /// </summary>
        /// <param name="reader">子进程标准错误读取器。</param>
        private async Task ReadProgressAsync(StreamReader reader)
        {
            string? line;
            while ((line = await reader.ReadLineAsync().ConfigureAwait(false)) is not null)
            {
                if (_token.IsCancellationRequested)
                {
                    return;
                }

                int eq = line.IndexOf('=');
                bool isProgressKey = eq > 0 && !line.Contains(' ');
                if (isProgressKey)
                {
                    ApplyProgressKey(line[..eq], line[(eq + 1)..]);
                }
                else if (!string.IsNullOrWhiteSpace(line))
                {
                    _eventHub.Publish(HostMessageNames.FFConverterLog, new { taskId = _job.TaskId, detail = line });
                }
            }
        }

        /// <summary>
        /// 应用一条 <c>-progress</c> 键值，更新任务进度字段并回推。
        /// </summary>
        /// <param name="key">进度键，如 <c>out_time_us</c> / <c>frame</c> / <c>fps</c>。</param>
        /// <param name="value">该键对应的原始值文本。</param>
        private void ApplyProgressKey(string key, string value)
        {
            switch (key.Trim())
            {
                case "out_time_ms":
                case "out_time_us":
                    if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long us) &&
                        _job.TotalDurationSeconds > 0)
                    {
                        double seconds = us / 1_000_000.0;
                        _job.Progress = Math.Clamp(seconds / _job.TotalDurationSeconds * 100.0, 0, 100);
                        PublishJob();
                    }
                    break;
                case "frame":
                    _job.Frame = value.Trim();
                    break;
                case "fps":
                    _job.Fps = value.Trim();
                    break;
                case "bitrate":
                    _job.Bitrate = value.Trim();
                    break;
                case "total_size":
                    if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long size))
                    {
                        _job.OutputSizeBytes = size;
                    }
                    break;
                case "progress":
                    // "progress=continue" / "progress=end"
                    if (value.Trim() == "end")
                    {
                        _job.Progress = 100;
                    }
                    PublishJob();
                    break;
            }
        }

        /// <summary>
        /// 落终态：写回状态与错误、标记完成并回推末次快照与结束消息。
        /// </summary>
        /// <param name="status">终态，取值 <c>Completed</c> / <c>Canceled</c> / <c>Failed</c>。</param>
        /// <param name="error">错误说明；无错误传空串。</param>
        private void Finish(string status, string error)
        {
            _job.Status = status;
            _job.Error = error;
            if (status == "Canceled" && _job.Progress <= 0)
            {
                _job.Progress = 0;
            }
            Finished = true;
            PublishJob();
            _eventHub.Publish(HostMessageNames.FFConverterDone, new
            {
                taskId = _job.TaskId,
                status,
                error,
                progress = _job.Progress,
                outputSizeBytes = _job.OutputSizeBytes,
                outputPath = _job.OutputPath,
            });
        }

        /// <summary>
        /// 把当前任务快照推到 <see cref="HostMessageNames.FFConverterProgress"/>。
        /// </summary>
        private void PublishJob()
        {
            _eventHub.Publish(HostMessageNames.FFConverterProgress, new
            {
                taskId = _job.TaskId,
                status = _job.Status,
                progress = _job.Progress,
                totalDuration = _job.TotalDuration,
                fps = _job.Fps,
                frame = _job.Frame,
                bitrate = _job.Bitrate,
                outputSizeBytes = _job.OutputSizeBytes,
                error = _job.Error,
            });
        }
    }
}
