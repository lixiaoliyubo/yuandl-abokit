// 【模块】Yuandl.Services/VideoTranscript/WhisperTranscribeSession.cs
// 【性质】业务服务层（宿主 VideoTranscript 页的转写会话：ffmpeg 抽音 + Whisper.net 进程内转写 + 进度回推）
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Yuandl.Common.Bridge;
using Yuandl.Services.FFConverter;
using Whisper.net;

namespace Yuandl.Services.VideoTranscript;

/// <summary>
/// 视频文案提取的转写会话：抽音（ffmpeg 子进程）→ 转写（Whisper.net 进程内）→ 分段回推。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么不用 Whisper 子进程</b>：Whisper.net 是 whisper.cpp 的 .NET 绑定，进程内调用即可，
/// 省掉一次模型加载（466MB 模型 mmap 加载本身要几秒）；取消用 <see cref="CancellationToken"/>
/// 直达转写循环，比掐进程干净。
/// </para>
/// <para>
/// <b>链路</b>：<see cref="Start"/> 立即返回 <c>{ taskId, durationSeconds }</c>；
/// 抽音与转写进度走 <see cref="HostMessageNames.VideoTranscriptProgress"/>（<c>phase</c>
/// 为 <c>extract</c> / <c>transcribe</c>），终态走 <see cref="HostMessageNames.VideoTranscriptDone"/>
/// （<c>status</c> 为 <c>Completed</c> / <c>Canceled</c> / <c>Failed</c>）。
/// </para>
/// <para>
/// ⚠️ <b>会话是窗口级的</b>：同一时刻只允许一个转写任务（模型加载占内存，Whisper 也不可重入）；
/// 页面卸载调 <see cref="Reset"/> 取消并丢弃。
/// </para>
/// </remarks>
public sealed class WhisperTranscribeSession
{
    /// <summary>
    /// 直链下载进度回推的最小间隔（毫秒）—— 高频回调会淹没桥接消息通道。
    /// </summary>
    private const int ProgressThrottleMs = 200;

    /// <summary>
    /// 整体取消令牌（「取消」按钮 / 页面卸载触发）。
    /// </summary>
    private CancellationTokenSource _cts = new();

    /// <summary>
    /// 当前任务 Id（进度/终态消息对行用）。
    /// </summary>
    private string _currentTaskId = string.Empty;

    /// <summary>
    /// 保护会话状态的锁。
    /// </summary>
    private readonly object _gate = new();

    /// <summary>
    /// <c>ffmpeg.exe</c> 的绝对路径。
    /// </summary>
    private readonly string _ffmpegPath;

    /// <summary>
    /// 创建转写会话。
    /// </summary>
    /// <param name="ffmpegPath"><c>ffmpeg.exe</c> 的绝对路径（<see cref="FFmpegLocator.Resolve"/> 解析）。</param>
    public WhisperTranscribeSession(string ffmpegPath)
    {
        _ffmpegPath = ffmpegPath;
    }

    /// <summary>
    /// 是否有在跑的任务（转写或下载都算）。
    /// </summary>
    public bool IsRunning { get; private set; }

    /// <summary>
    /// 启动一次转写：校验入参 → 立即返回 taskId → 后台线程执行抽音 + 转写。
    /// </summary>
    /// <param name="inputJson">入参 JSON：<c>{ input, modelId, language }</c>（language 空串 = zh）。</param>
    /// <param name="eventHub">消息通道（进度/终态回推）。</param>
    /// <returns>桥接回包对象：<c>{ taskId, durationSeconds }</c>。</returns>
    /// <exception cref="HostMessageException">参数缺失 / 文件不存在 / ffmpeg 缺失 / 模型缺失 / 已有任务在跑。</exception>
    public StartInfo Start(string inputJson, IBridgeEventPublisher eventHub)
    {
        StartInput? input;
        try
        {
            input = BridgeJson.Deserialize<StartInput>(inputJson);
        }
        catch (JsonException)
        {
            throw new HostMessageException("pages.videoTranscript.errors.invalidParams");
        }

        if (input is null || (string.IsNullOrWhiteSpace(input.Input) && string.IsNullOrWhiteSpace(input.DownloadUrl)))
        {
            throw new HostMessageException("pages.videoTranscript.errors.invalidParams");
        }

        // 链接入口：校验直链形态（临时文件路径在 RunAsync 里按 taskId 落临时目录）
        if (!string.IsNullOrWhiteSpace(input.DownloadUrl)
            && (!Uri.TryCreate(input.DownloadUrl.Trim(), UriKind.Absolute, out Uri? link)
                || (link.Scheme != "http" && link.Scheme != "https")))
        {
            throw new HostMessageException("pages.videoTranscript.errors.invalidParams");
        }

        if (string.IsNullOrWhiteSpace(input.DownloadUrl) && !File.Exists(input.Input))
        {
            throw HostMessageException.With("pages.videoTranscript.errors.inputNotFound", "file", input.Input);
        }

        lock (_gate)
        {
            if (IsRunning)
            {
                throw new HostMessageException("pages.videoTranscript.errors.busy");
            }

            WhisperModelDef def = WhisperModelCatalog.Require(input.ModelId);
            _cts = new CancellationTokenSource();
            IsRunning = true;
            _currentTaskId = Guid.NewGuid().ToString("N");

            string taskId = _currentTaskId;
            CancellationToken token = _cts.Token;
            _ = Task.Run(() => RunAsync(taskId, input, def, input.Language ?? string.Empty, eventHub, token));

            return new StartInfo(taskId, 0);
        }
    }

    /// <summary>
    /// 取消当前任务（下载 + 转写一起掐）。
    /// </summary>
    /// <returns>是否有任务被取消。</returns>
    public bool Cancel()
    {
        lock (_gate)
        {
            if (!IsRunning)
            {
                return false;
            }

            try
            {
                _cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // 会话刚被 Reset —— 无需处理
            }

            return true;
        }
    }

    /// <summary>
    /// 页面卸载：取消并丢弃会话状态。
    /// </summary>
    public void Reset()
    {
        lock (_gate)
        {
            try
            {
                _cts.Cancel();
                _cts.Dispose();
            }
            catch (ObjectDisposedException)
            {
                // 已释放 —— 无需处理
            }

            _cts = new CancellationTokenSource();
            IsRunning = false;
        }
    }

    /// <summary>
    /// 转写主流程（后台线程）：（可选）下载直链 → 探测时长 → 抽音 → 转写 → 终态回推。
    /// </summary>
    /// <param name="taskId">任务 Id。</param>
    /// <param name="input">原始入参（本地文件或直链下载）。</param>
    /// <param name="model">Whisper 模型定义。</param>
    /// <param name="language">语言（空串 = zh；<c>auto</c> = 交给 whisper.cpp 自动检测）。</param>
    /// <param name="eventHub">消息通道。</param>
    /// <param name="token">取消令牌。</param>
    private async Task RunAsync(string taskId, StartInput input, WhisperModelDef model, string language, IBridgeEventPublisher eventHub, CancellationToken token)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "Yuandl.DevTools", "videoTranscript");
        string inputPath = input.Input;
        string wavPath = Path.Combine(tempDir, taskId + ".wav");
        try
        {
            Directory.CreateDirectory(tempDir);

            // 链接入口：先把直链落成临时文件（与转写同一个 taskId，前端弹窗按 taskId 对行）
            if (!string.IsNullOrWhiteSpace(input.DownloadUrl))
            {
                string ext = Regex.IsMatch(input.DownloadExt ?? string.Empty, "^[a-zA-Z0-9]{1,5}$")
                    ? input.DownloadExt!
                    : "mp4";
                inputPath = Path.Combine(tempDir, taskId + "." + ext);
                await DownloadToTempAsync(input.DownloadUrl!.Trim(), inputPath, taskId, eventHub, token);
            }

            eventHub.Publish(HostMessageNames.VideoTranscriptProgress, new
            {
                taskId,
                phase = "extract",
                percent = 0,
            });

            double duration = await ExtractWavAsync(inputPath, wavPath, taskId, eventHub, token);

            eventHub.Publish(HostMessageNames.VideoTranscriptProgress, new
            {
                taskId,
                phase = "transcribe",
                percent = 0,
                segmentIndex = 0,
            });

            List<SegmentDto> segments = await TranscribeAsync(wavPath, model, language, duration, taskId, eventHub, token);

            string plainText = JoinPlainText(segments);
            eventHub.Publish(HostMessageNames.VideoTranscriptDone, new
            {
                taskId,
                status = "Completed",
                segments = segments.Select(s => new { start = s.Start, end = s.End, text = s.Text }).ToList(),
                plainText,
                durationSeconds = duration,
            });
        }
        catch (HostMessageException ex)
        {
            PublishFailed(taskId, ex.MessageKey, ex.Message, eventHub);
        }
        catch (OperationCanceledException)
        {
            eventHub.Publish(HostMessageNames.VideoTranscriptDone, new
            {
                taskId,
                status = "Canceled",
            });
        }
        catch (Exception ex)
        {
            PublishFailed(taskId, "pages.videoTranscript.errors.transcribeFailed", ex.Message, eventHub);
        }
        finally
        {
            TryDelete(wavPath);
            if (inputPath != input.Input)
            {
                TryDelete(inputPath);
            }

            lock (_gate)
            {
                IsRunning = false;
            }
        }
    }

    /// <summary>
    /// 把媒体直链下载到临时目录（转写前置步骤），进度按 <c>download</c> 阶段回推。
    /// </summary>
    /// <param name="url">媒体直链。</param>
    /// <param name="destPath">临时文件路径。</param>
    /// <param name="taskId">任务 Id。</param>
    /// <param name="eventHub">消息通道。</param>
    /// <param name="token">取消令牌。</param>
    private static async Task DownloadToTempAsync(string url, string destPath, string taskId, IBridgeEventPublisher eventHub, CancellationToken token)
    {
        eventHub.Publish(HostMessageNames.VideoTranscriptProgress, new
        {
            taskId,
            phase = "download",
            percent = 0,
            bytesDone = 0,
            bytesTotal = -1,
        });

        long lastPublishTick = 0;
        long lastReceived = 0;
        await Media.HttpFileDownloader.DownloadAsync(
            url,
            destPath,
            (received, total) =>
            {
                long now = Environment.TickCount64;
                bool reachedEnd = total > 0 && received >= total;
                if (now - lastPublishTick < ProgressThrottleMs && !reachedEnd)
                {
                    return;
                }

                long tickSpan = Math.Max(now - lastPublishTick, 1);
                double speed = (received - lastReceived) * 1000.0 / tickSpan;
                lastPublishTick = now;
                lastReceived = received;
                eventHub.Publish(HostMessageNames.VideoTranscriptProgress, new
                {
                    taskId,
                    phase = "download",
                    percent = total > 0 ? Math.Clamp((int)(received * 100 / total), 0, 99) : 0,
                    bytesDone = received,
                    bytesTotal = total,
                    speedBytesPerSec = speed,
                });
            },
            token).ConfigureAwait(false);
    }

    /// <summary>
    /// 用 ffmpeg 抽 16kHz 单声道 wav（Whisper 的输入要求），并按 stderr 的 time 解析进度。
    /// </summary>
    /// <param name="inputPath">输入媒体文件。</param>
    /// <param name="wavPath">输出 wav 路径。</param>
    /// <param name="taskId">任务 Id（进度对行）。</param>
    /// <param name="eventHub">消息通道。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>媒体总时长（秒，解析不到时为 0 —— 转写进度回退为按段计数）。</returns>
    private async Task<double> ExtractWavAsync(string inputPath, string wavPath, string taskId, IBridgeEventPublisher eventHub, CancellationToken token)
    {
        var psi = new ProcessStartInfo
        {
            FileName = _ffmpegPath,
            ArgumentList =
            {
                "-hide_banner", "-loglevel", "info", "-stats",
                "-y", "-i", inputPath, "-vn", "-ac", "1", "-ar", "16000", wavPath,
            },
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            StandardErrorEncoding = Encoding.UTF8,
        };

        using var process = new Process { StartInfo = psi };
        var durationTcs = new TaskCompletionSource<double>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sw = Stopwatch.StartNew();
        var stderrTail = new StringBuilder();
        var stderrGate = new object();

        process.ErrorDataReceived += (_, e) =>
        {
            if (string.IsNullOrEmpty(e.Data))
            {
                return;
            }

            // 只留末尾 4KB —— 失败原因（Invalid data / Permission denied 等）恒在末尾几行
            lock (stderrGate)
            {
                stderrTail.AppendLine(e.Data);
                if (stderrTail.Length > 4096)
                {
                    stderrTail.Remove(0, stderrTail.Length - 4096);
                }
            }

            Match duration = Regex.Match(e.Data, @"Duration:\s*(\d+):(\d+):(\d+)\.(\d+)");
            if (duration.Success)
            {
                double seconds = (int.Parse(duration.Groups[1].Value, CultureInfo.InvariantCulture) * 3600)
                    + (int.Parse(duration.Groups[2].Value, CultureInfo.InvariantCulture) * 60)
                    + int.Parse(duration.Groups[3].Value, CultureInfo.InvariantCulture)
                    + (int.Parse(duration.Groups[4].Value, CultureInfo.InvariantCulture) / 100.0);
                durationTcs.TrySetResult(seconds);
                return;
            }

            // time=00:00:03.20 进度行（-stats 每 0.5s 一条）
            Match time = Regex.Match(e.Data, @"time=(\d+):(\d+):(\d+)\.(\d+)");
            if (time.Success)
            {
                double seconds = (int.Parse(time.Groups[1].Value, CultureInfo.InvariantCulture) * 3600)
                    + (int.Parse(time.Groups[2].Value, CultureInfo.InvariantCulture) * 60)
                    + int.Parse(time.Groups[3].Value, CultureInfo.InvariantCulture)
                    + (int.Parse(time.Groups[4].Value, CultureInfo.InvariantCulture) / 100.0);
                double total = durationTcs.Task.IsCompleted ? durationTcs.Task.Result : 0;
                if (total > 0)
                {
                    int percent = (int)Math.Clamp(seconds * 100 / total, 0, 99);
                    // 抽音很快（10 分钟视频几秒），只在 >60ms 间隔时推，避免刷屏
                    if (sw.ElapsedMilliseconds > 60)
                    {
                        sw.Restart();
                        eventHub.Publish(HostMessageNames.VideoTranscriptProgress, new
                        {
                            taskId,
                            phase = "extract",
                            percent,
                        });
                    }
                }
            }
        };

        process.Start();
        process.BeginErrorReadLine();
        process.BeginOutputReadLine();

        try
        {
            await process.WaitForExitAsync(token);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            throw;
        }

        if (process.ExitCode != 0 || !File.Exists(wavPath))
        {
            string tail;
            lock (stderrGate)
            {
                tail = stderrTail.ToString().Trim();
            }

            string detail = tail.Length > 600 ? tail[^600..] : tail.Length > 0 ? tail : $"ffmpeg 退出码 {process.ExitCode}";
            throw new HostMessageException(
                "pages.videoTranscript.errors.extractFailed",
                new Dictionary<string, string> { ["detail"] = detail },
                detail);
        }

        // 总时长在 Duration 行之后才解析得到 —— 等一小拍兜底
        var done = await Task.WhenAny(durationTcs.Task, Task.Delay(300, CancellationToken.None));
        return done == durationTcs.Task ? durationTcs.Task.Result : 0;
    }

    /// <summary>
    /// Whisper 转写：逐段回推进度与文本，返回全部分段。
    /// </summary>
    /// <param name="wavPath">16kHz 单声道 wav。</param>
    /// <param name="model">模型定义。</param>
    /// <param name="language">语言（空串 = zh）。</param>
    /// <param name="duration">总时长（秒；0 表示未知 → 进度按段计数兜底）。</param>
    /// <param name="taskId">任务 Id。</param>
    /// <param name="eventHub">消息通道。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>全部分段（时间戳秒 + 文本）。</returns>
    private async Task<List<SegmentDto>> TranscribeAsync(string wavPath, WhisperModelDef model, string language, double duration, string taskId, IBridgeEventPublisher eventHub, CancellationToken token)
    {
        var segments = new List<SegmentDto>();
        var sw = Stopwatch.StartNew();

        await using var wave = File.OpenRead(wavPath);

        // 🔴 Whisper.net 1.9 公开 API 是 Builder 模式（WhisperProcessorOptions 不可访问）；
        //    factory/processor 是同步 using（未实现 IAsyncDisposable）
        string lang = string.IsNullOrWhiteSpace(language) ? "zh" : language.Trim();
        using WhisperFactory factory = WhisperFactory.FromPath(WhisperModelCatalog.PathFor(model));
        var builder = factory
            .CreateBuilder()
            .WithLanguage(lang)
            .WithThreads(Math.Max(2, Environment.ProcessorCount / 2));

        if (lang == "zh")
        {
            // 🔴 whisper 小模型中文输出常为繁体：注入 initial prompt 引导简体
            //    （whisper.cpp 社区标准做法，与 OpenAI WebUI 的「以下是普通话的句子。」同源）
            builder.WithPrompt("以下是普通话的句子。");
        }

        using WhisperProcessor processor = builder.Build();

        await foreach (SegmentData seg in processor.ProcessAsync(wave, token))
        {
            token.ThrowIfCancellationRequested();
            string text = seg.Text?.Trim() ?? string.Empty;
            if (text.Length == 0)
            {
                continue;
            }

            segments.Add(new SegmentDto(seg.Start.TotalSeconds, seg.End.TotalSeconds, text));

            // 进度节流：每 ~300ms 推一条（转写一跑几分钟，逐段推会刷出上千条）
            if (sw.ElapsedMilliseconds < 300)
            {
                continue;
            }

            sw.Restart();
            double percent = duration > 0 ? Math.Clamp(seg.End.TotalSeconds * 100 / duration, 0, 99) : 0;
            eventHub.Publish(HostMessageNames.VideoTranscriptProgress, new
            {
                taskId,
                phase = "transcribe",
                percent = (int)percent,
                segmentIndex = segments.Count,
                text,
            });
        }

        return segments;
    }

    /// <summary>
    /// 分段合并为纯文案（去时间戳；相邻段之间不空格 —— 中文按字符连排）。
    /// </summary>
    /// <param name="segments">全部分段。</param>
    /// <returns>整段文本。</returns>
    private static string JoinPlainText(List<SegmentDto> segments)
    {
        var sb = new StringBuilder();
        foreach (SegmentDto s in segments)
        {
            sb.Append(s.Text);
        }

        return sb.ToString();
    }

    /// <summary>
    /// 回推失败终态（带词条键，前端按当前语言渲染）。
    /// </summary>
    /// <param name="taskId">任务 Id。</param>
    /// <param name="messageKey">词条键。</param>
    /// <param name="detail">原始异常信息（仅展示用）。</param>
    /// <param name="eventHub">消息通道。</param>
    private static void PublishFailed(string taskId, string messageKey, string detail, IBridgeEventPublisher eventHub)
    {
        eventHub.Publish(HostMessageNames.VideoTranscriptDone, new
        {
            taskId,
            status = "Failed",
            messageKey,
            error = detail,
        });
    }

    /// <summary>
    /// 尽力删除临时文件（失败静默 —— 临时目录系统会清）。
    /// </summary>
    /// <param name="path">文件路径。</param>
    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // 文件被占用（进程尾帧未放）—— 留给系统清理
        }
        catch (UnauthorizedAccessException)
        {
            // 同上
        }
    }

    /// <summary>
    /// 尽力掐掉子进程。
    /// </summary>
    /// <param name="process">ffmpeg 进程。</param>
    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // 进程刚好退出 —— 无需处理
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // 无权限 / 已退出 —— 无需处理
        }
    }

    /// <summary>
    /// <see cref="Start"/> 的入参。
    /// </summary>
    /// <param name="Input">输入媒体文件绝对路径（<paramref name="DownloadUrl"/> 非空时忽略）。</param>
    /// <param name="ModelId">Whisper 模型 Id（base/small/medium）。</param>
    /// <param name="Language">识别语言（空串 = zh；auto = 自动检测）。</param>
    /// <param name="DownloadUrl">媒体直链（视频直链解析页的「提取文案」入口）；非空时先下载到临时目录再转写。</param>
    /// <param name="DownloadExt">直链容器扩展名（决定临时文件后缀，异常输入回退 mp4）。</param>
    private sealed record StartInput(string Input, string? ModelId, string? Language, string? DownloadUrl, string? DownloadExt);

    /// <summary>
    /// <see cref="Start"/> 的同步回包。
    /// </summary>
    /// <param name="TaskId">任务 Id（进度/终态对行）。</param>
    /// <param name="DurationSeconds">媒体总时长（转写中探测，此回包恒为 0 占位）。</param>
    public sealed record StartInfo(string TaskId, double DurationSeconds);

    /// <summary>
    /// 单个转写分段（回传前端的形态）。
    /// </summary>
    /// <param name="Start">起始时间（秒）。</param>
    /// <param name="End">结束时间（秒）。</param>
    /// <param name="Text">文本（已 Trim）。</param>
    private sealed record SegmentDto(double Start, double End, string Text);
}
