// 【模块】src/tests/Yuandl.DevTools.Tests/HtmlVideoSmokeTests.cs
// 【性质】端到端冒烟测试：真起无头浏览器 + 真调 ffmpeg，验证 HTML → MP4 全链路
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Yuandl.Common.Bridge;
using Yuandl.Services.FFConverter;
using Yuandl.Services.HtmlVideo;
using Xunit;

namespace Yuandl.DevTools.Tests;

/// <summary>
/// HTML 转视频的端到端冒烟测试。
/// </summary>
/// <remarks>
/// <para>
/// 这条用例**会真的启动 Chrome/Edge 并跑 ffmpeg**（约 5~10 秒），因此不是纯逻辑单测；
/// 它的价值在于验证三件靠读代码看不出来的事：<c>Page.startScreencast</c> 在当前浏览器版本上可用、
/// 逐帧 ack 流控没死锁、ffmpeg 能正确吃下 JPEG 序列。
/// </para>
/// <para>
/// 依赖 <c>E:\yd-hv-smoke\page.html</c>（8 秒位移动画 + 一条待隐藏的红色提示条）；
/// 文件不存在时用例自动跳过，不会让 CI 因缺测试素材而红。
/// </para>
/// </remarks>
public sealed class HtmlVideoSmokeTests
{
    /// <summary>
    /// src 目录（测试程序集位于 src/tests/&lt;项目&gt;/bin/&lt;配置&gt;/&lt;TFM&gt;/，需上溯五层）。
    /// </summary>
    private static string RepoRoot => Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    /// <summary>
    /// 示例页路径（可用环境变量 <c>YD_HTML_VIDEO_SAMPLE</c> 覆盖）。
    /// </summary>
    private static string SamplePath =>
        Environment.GetEnvironmentVariable("YD_HTML_VIDEO_SAMPLE")
        ?? Path.Combine(RepoRoot, "tests", "fixtures", "html-video", "page.html");

    /// <summary>
    /// 输出目录（放临时目录，避免污染仓库）。
    /// </summary>
    private static string OutputFolder =>
        Path.Combine(Path.GetTempPath(), "yd-hv-smoke-out");

    /// <summary>
    /// 真实动画页路径（可用环境变量 <c>YD_HTML_VIDEO_REAL</c> 覆盖）。
    /// </summary>
    /// <remarks>
    /// 指向《八大主流操作系统》那份 1920×1080 60fps 动画页：它自带 <c>isPlaying</c> 状态、
    /// 需要 <c>resizeStage()</c> 铺满舞台、还带一条必须隐藏的红色提示条 —— 正好覆盖真实场景。
    /// 不存在时用例跳过。
    /// </remarks>
    private static string RealPagePath =>
        Environment.GetEnvironmentVariable("YD_HTML_VIDEO_REAL")
        ?? @"G:\20261107-八大主流操作系统核心知识点速通\task\animation.html";

    /// <summary>
    /// 延迟开播回归页（1.5 秒后才自动 startPlay，播 3 秒后 isPlaying 变假）。
    /// </summary>
    private static string DelayedStartPath =>
        Path.Combine(RepoRoot, "tests", "fixtures", "html-video", "delayed-start.html");

    /// <summary>
    /// 真实动画页的初始化脚本：只做场景控制；录屏模式（隐藏控制栏与提示条、铺满舞台）
    /// 由任务的 <c>autoFit</c> 内置脚本负责。
    /// </summary>
    private const string RealPageInitScript = """
        stopPlay();
        currentSceneIdx = 0; currentSubIdx = 0; goToScene(0);
        """;

    /// <summary>
    /// 用真实动画页按固定时长导出一段，验证高分辨率 + 60fps 链路。
    /// </summary>
    /// <returns>测试任务。</returns>
    [Fact]
    public async Task ExportRealPage_FixedDuration()
    {
        if (!File.Exists(RealPagePath))
        {
            return;
        }

        HtmlVideoSession session = await CreateSessionAsync();
        var publisher = new CapturePublisher();

        HtmlVideoStartResult result = Start(
            session,
            publisher,
            RealPagePath,
            1920,
            1080,
            60,
            8,
            initScript: RealPageInitScript,
            startScript: "startPlay();",
            stopMode: "duration",
            stopScript: string.Empty,
            autoFit: true);

        HtmlVideoJob job = result.Jobs[0];
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(240));
        using CancellationTokenRegistration registration =
            timeout.Token.Register(() => publisher.Complete("timeout"));
        await publisher.Done.Task;

        Assert.Equal("Completed", job.Status);
        Assert.True(File.Exists(job.OutputPath), $"成品不存在：{job.OutputPath}");

        // 60fps 抓 8 秒：约 480 帧（允许启动与收尾抖动）
        Assert.InRange(job.RenderedFrames, 380, 600);
        Assert.InRange(job.RealFps, 45, 70);
        Assert.InRange(job.RenderedFrames / job.RealFps, 7.4, 8.8);

        Console.WriteLine(
            $"固定时长：帧数={job.RenderedFrames} 实测={job.RealFps:F2}fps "
            + $"时长={job.RenderedFrames / job.RealFps:F2}s 体积={job.OutputSizeBytes / 1024}KB");
    }

    /// <summary>
    /// 用真实动画页验证「页面自报播完即停」：跳到最后一场，播完 <c>isPlaying</c> 变假的瞬间收尾。
    /// </summary>
    /// <remarks>
    /// 这条用例的价值是把 auto-stop 的三处时序磕死：抓帧先于开播、判定至少录满 1 秒、
    /// 判定后还要留 <c>TailMs</c>；少任何一处，成片要么少开头要么少结尾。
    /// </remarks>
    /// <returns>测试任务。</returns>
    [Fact]
    public async Task ExportRealPage_AutoStopOnPlaybackEnd()
    {
        if (!File.Exists(RealPagePath))
        {
            return;
        }

        HtmlVideoSession session = await CreateSessionAsync();
        var publisher = new CapturePublisher();

        // 直接跳到最后一场的最后一句，播完约 3 秒，避免整片 4 分 42 秒
        const string initScript = """
            stopPlay();
            currentSceneIdx = totalScenes - 1;
            currentSubIdx = script[currentSceneIdx].subtitles.length - 1;
            goToScene(currentSceneIdx);
            for (let i = 0; i <= currentSubIdx; i++) {
              triggerAction(currentSceneIdx, script[currentSceneIdx].subtitles[i].action);
            }
            """;

        HtmlVideoStartResult result = Start(
            session,
            publisher,
            RealPagePath,
            1280,
            720,
            30,
            60,
            initScript: initScript,
            startScript: "startPlay();",
            stopMode: "script",
            stopScript: "isPlaying === false",
            tailMs: 800,
            autoFit: true);

        HtmlVideoJob job = result.Jobs[0];
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
        using CancellationTokenRegistration registration =
            timeout.Token.Register(() => publisher.Complete("timeout"));
        await publisher.Done.Task;

        Assert.Equal("Completed", job.Status);
        Assert.True(File.Exists(job.OutputPath), $"成品不存在：{job.OutputPath}");

        // 页面只播约 3 秒，必须远早于 60 秒上限收尾
        Assert.InRange(job.ElapsedSeconds, 1.5, 30);
        Assert.Contains("autoStopped", string.Join('\n', publisher.LogsSnapshot));

        Console.WriteLine(
            $"自动收尾：耗时={job.ElapsedSeconds:F2}s 帧数={job.RenderedFrames} "
            + $"实测={job.RealFps:F2}fps 时长={job.RenderedFrames / job.RealFps:F2}s");
    }

    /// <summary>
    /// 准备一次会话：定死内置 ffmpeg，解析浏览器并探测编码能力。
    /// </summary>
    /// <returns>可直接提交任务的会话。</returns>
    private static async Task<HtmlVideoSession> CreateSessionAsync()
    {
        string bundledFfmpeg = Path.Combine(RepoRoot, "tools", "ffmpeg", "ffmpeg.exe");
        if (File.Exists(bundledFfmpeg))
        {
            Environment.SetEnvironmentVariable("YUANDL_FFMPEG", bundledFfmpeg);
        }

        string? browserPath = BrowserLocator.Resolve();
        string? ffmpegPath = FFmpegLocator.Resolve();
        Assert.NotNull(browserPath);
        Assert.NotNull(ffmpegPath);

        FFmpegVideoCapability capability = await FFmpegEncoderProbe
            .ProbeAsync(ffmpegPath!, CancellationToken.None);
        Assert.True(capability.HasH264);

        Directory.CreateDirectory(OutputFolder);
        return new HtmlVideoSession(browserPath!, ffmpegPath!, capability);
    }

    /// <summary>
    /// 复现「页面延迟自动开播」的误停回归：页面 1.5 秒后才 <c>startPlay</c>、播 3 秒，
    /// 自动收尾必须等到真正播完（约 4.5 秒）才停，而不是开播前的 1 秒。
    /// </summary>
    /// <remarks>
    /// 对应缺陷：自动收尾缺少「已开播」门槛时，延迟开播页在 <c>MinAutoStopSeconds</c>
    /// 就命中「已播完」表达式，成片只剩一秒多。
    /// </remarks>
    /// <returns>测试任务。</returns>
    [Fact]
    public async Task ExportDelayedStartPage_AutoStopWaitsForRealEnd()
    {
        if (!File.Exists(DelayedStartPath))
        {
            return;
        }

        HtmlVideoSession session = await CreateSessionAsync();
        var publisher = new CapturePublisher();

        // 不给 startScript —— 依赖页面自己的 1.5 秒自动开播，这正是误停场景
        HtmlVideoStartResult result = Start(
            session,
            publisher,
            DelayedStartPath,
            1280,
            720,
            30,
            30,
            initScript: string.Empty,
            startScript: string.Empty,
            stopMode: "script",
            stopScript: "isPlaying === false",
            tailMs: 500,
            autoFit: true);

        HtmlVideoJob job = result.Jobs[0];
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        using CancellationTokenRegistration registration =
            timeout.Token.Register(() => publisher.Complete("timeout"));
        await publisher.Done.Task;

        Assert.Equal("Completed", job.Status);
        Assert.True(File.Exists(job.OutputPath), $"成品不存在：{job.OutputPath}");

        // 内容时间线：1.5s 开播 + 3s 播放 + 0.5s 尾巴 ≈ 5s；误停的话只有 ~1.6s
        Assert.InRange(job.ElapsedSeconds, 4.0, 15);
        Assert.Contains("autoStopped", string.Join('\n', publisher.LogsSnapshot));

        Console.WriteLine($"延迟开播回归：耗时={job.ElapsedSeconds:F2}s 帧数={job.RenderedFrames}");
    }

    /// <summary>
    /// 组装并提交一个任务。
    /// </summary>
    /// <param name="session">会话。</param>
    /// <param name="publisher">消息收集器。</param>
    /// <param name="source">HTML 绝对路径。</param>
    /// <param name="width">宽。</param>
    /// <param name="height">高。</param>
    /// <param name="fps">帧率。</param>
    /// <param name="duration">时长/上限（秒）。</param>
    /// <param name="initScript">初始化脚本。</param>
    /// <param name="startScript">开始脚本。</param>
    /// <param name="stopMode">收尾方式。</param>
    /// <param name="stopScript">收尾表达式。</param>
    /// <param name="tailMs">尾部保留毫秒。</param>
    /// <param name="autoFit">是否启用自动铺满。</param>
    /// <returns>提交结果。</returns>
    private static HtmlVideoStartResult Start(
        HtmlVideoSession session,
        CapturePublisher publisher,
        string source,
        int width,
        int height,
        int fps,
        double duration,
        string initScript,
        string startScript,
        string stopMode,
        string stopScript,
        int tailMs = 600,
        bool autoFit = false)
    {
        string batchJson = JsonSerializer.Serialize(new
        {
            outputFolder = OutputFolder,
            maxParallel = 1,
            jobs = new[]
            {
                new
                {
                    name = "real",
                    sourceKind = "file",
                    sourcePath = source,
                    width,
                    height,
                    fps,
                    durationSeconds = duration,
                    stopMode,
                    stopScript,
                    tailMs,
                    waitBeforeMs = 300,
                    autoFit,
                    background = "#ffffff",
                    format = "mp4",
                    encoder = "libx264",
                    crf = 20,
                    preset = "veryfast",
                    initScript,
                    startScript,
                    hideCss = string.Empty,
                },
            },
        });

        return session.StartBatch(batchJson, publisher);
    }

    /// <summary>
    /// 完整跑一次导出，断言成品落盘且帧数合理。
    /// </summary>
    /// <returns>测试任务。</returns>
    [Fact]
    public async Task ExportHtmlToMp4()
    {
        if (!File.Exists(SamplePath))
        {
            return;
        }

        string repoRoot = RepoRoot;
        string bundledFfmpeg = Path.Combine(repoRoot, "tools", "ffmpeg", "ffmpeg.exe");
        if (File.Exists(bundledFfmpeg))
        {
            Environment.SetEnvironmentVariable("YUANDL_FFMPEG", bundledFfmpeg);
        }

        string? browserPath = BrowserLocator.Resolve();
        string? ffmpegPath = FFmpegLocator.Resolve();
        Assert.NotNull(browserPath);
        Assert.NotNull(ffmpegPath);

        FFmpegVideoCapability capability = await FFmpegEncoderProbe
            .ProbeAsync(ffmpegPath!, CancellationToken.None);
        Assert.True(capability.HasH264);

        Directory.CreateDirectory(OutputFolder);

        var session = new HtmlVideoSession(browserPath!, ffmpegPath!, capability);
        var publisher = new CapturePublisher();

        string batchJson = JsonSerializer.Serialize(new
        {
            outputFolder = OutputFolder,
            maxParallel = 1,
            jobs = new[]
            {
                new
                {
                    name = "smoke",
                    sourceKind = "file",
                    sourcePath = SamplePath,
                    width = 640,
                    height = 360,
                    fps = 30,
                    durationSeconds = 3,
                    waitBeforeMs = 300,
                    background = "#101828",
                    format = "mp4",
                    encoder = capability.PreferredH264,
                    crf = 23,
                    preset = "ultrafast",
                    initScript = string.Empty,
                    hideCss = "#tip{display:none!important}",
                },
            },
        });

        HtmlVideoStartResult result = session.StartBatch(batchJson, publisher);
        Assert.Single(result.Jobs);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(150));
        using CancellationTokenRegistration registration =
            timeout.Token.Register(() => publisher.Complete("timeout"));

        string done = await publisher.Done.Task;

        HtmlVideoJob job = result.Jobs[0];
        Assert.Equal("Completed", job.Status);
        Assert.True(File.Exists(job.OutputPath), $"成品不存在：{job.OutputPath}");
        Assert.True(new FileInfo(job.OutputPath).Length > 1024);

        // 30fps 目标 + 3 秒：降采样后应落在 90 帧上下（留出启动抖动余量）
        Assert.InRange(job.RenderedFrames, 60, 140);
        Assert.InRange(job.RealFps, 20, 40);

        // 🔴 核心断言：成片时长必须等于真实录制时长（帧数 ÷ 实测帧率），不能漂移
        double videoSeconds = job.RenderedFrames / job.RealFps;
        Assert.InRange(videoSeconds, 2.6, 3.6);

        Console.WriteLine($"done = {done}");
        Console.WriteLine(
            $"帧数={job.RenderedFrames} 实测帧率={job.RealFps:F2} 成片时长={videoSeconds:F2}s 输出={job.OutputPath}");
    }

    /// <summary>
    /// 带配音音频导出：混入一段比视频更长的正弦音频，断言成片有 AAC 音轨且时长仍由视频决定。
    /// </summary>
    /// <returns>测试任务。</returns>
    [Fact]
    public async Task ExportHtmlToMp4_WithVoiceOver()
    {
        if (!File.Exists(SamplePath))
        {
            return;
        }

        string repoRoot = RepoRoot;
        string bundledFfmpeg = Path.Combine(repoRoot, "tools", "ffmpeg", "ffmpeg.exe");
        if (File.Exists(bundledFfmpeg))
        {
            Environment.SetEnvironmentVariable("YUANDL_FFMPEG", bundledFfmpeg);
        }

        string? browserPath = BrowserLocator.Resolve();
        string? ffmpegPath = FFmpegLocator.Resolve();
        Assert.NotNull(browserPath);
        Assert.NotNull(ffmpegPath);

        FFmpegVideoCapability capability = await FFmpegEncoderProbe
            .ProbeAsync(ffmpegPath!, CancellationToken.None);
        Assert.True(capability.HasH264);

        Directory.CreateDirectory(OutputFolder);

        // 生成 6 秒 440Hz 正弦音频（比 3 秒视频长，-shortest 应把它截到视频长度）
        string audioPath = Path.Combine(OutputFolder, "voiceover.mp3");
        RunProcess(
            bundledFfmpeg,
            "-y -hide_banner -loglevel error -f lavfi -i sine=frequency=440:duration=6 -codec:a libmp3lame -q:a 4 \"" + audioPath + "\"");
        Assert.True(File.Exists(audioPath));

        var session = new HtmlVideoSession(browserPath!, ffmpegPath!, capability);
        var publisher = new CapturePublisher();

        string batchJson = JsonSerializer.Serialize(new
        {
            outputFolder = OutputFolder,
            maxParallel = 1,
            jobs = new[]
            {
                new
                {
                    name = "smoke-audio",
                    sourceKind = "file",
                    sourcePath = SamplePath,
                    width = 640,
                    height = 360,
                    fps = 30,
                    durationSeconds = 3,
                    waitBeforeMs = 300,
                    background = "#101828",
                    format = "mp4",
                    encoder = capability.PreferredH264,
                    crf = 23,
                    preset = "ultrafast",
                    initScript = string.Empty,
                    hideCss = "#tip{display:none!important}",
                    audioPath,
                },
            },
        });

        HtmlVideoStartResult result = session.StartBatch(batchJson, publisher);
        Assert.Single(result.Jobs);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(150));
        using CancellationTokenRegistration registration =
            timeout.Token.Register(() => publisher.Complete("timeout"));

        await publisher.Done.Task;

        HtmlVideoJob job = result.Jobs[0];
        Assert.Equal("Completed", job.Status);
        Assert.True(File.Exists(job.OutputPath));

        // 成片必须带 AAC 音轨
        string ffprobe = Path.Combine(Path.GetDirectoryName(bundledFfmpeg)!, "ffprobe.exe");
        string audioInfo = CaptureProcessOutput(
            ffprobe,
            "-v error -select_streams a -show_entries stream=codec_name -of csv=p=0 \"" + job.OutputPath + "\"");
        Assert.Contains("aac", audioInfo);

        // 时长仍由视频决定（约 3 秒），音频被 -shortest 截断
        string durationText = CaptureProcessOutput(
            ffprobe,
            "-v error -show_entries format=duration -of csv=p=0 \"" + job.OutputPath + "\"");
        Assert.True(
            double.TryParse(durationText, System.Globalization.CultureInfo.InvariantCulture, out double seconds) &&
            seconds is >= 2.4 and <= 4.0,
            $"成片时长异常：{durationText}");
    }

    /// <summary>
    /// 同步运行一个进程，退出码非 0 抛错。
    /// </summary>
    /// <param name="fileName">可执行文件。</param>
    /// <param name="arguments">参数串。</param>
    private static void RunProcess(string fileName, string arguments)
    {
        using var process = System.Diagnostics.Process.Start(
            new System.Diagnostics.ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
        process?.WaitForExit(60_000);
        if (process is { ExitCode: not 0 })
        {
            throw new InvalidOperationException($"{fileName} 退出码 {process.ExitCode}");
        }
    }

    /// <summary>
    /// 同步运行一个进程并取回标准输出。
    /// </summary>
    /// <param name="fileName">可执行文件。</param>
    /// <param name="arguments">参数串。</param>
    /// <returns>标准输出全文（两端去空白）。</returns>
    private static string CaptureProcessOutput(string fileName, string arguments)
    {
        using var process = new System.Diagnostics.Process
        {
            StartInfo = new System.Diagnostics.ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            },
        };
        process.Start();
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit(60_000);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"{fileName} 退出码 {process.ExitCode}：{process.StandardError.ReadToEnd()}");
        }

        return output.Trim();
    }

    /// <summary>
    /// 收集宿主下发的消息，并在终态到达时放行等待。
    /// </summary>
    private sealed class CapturePublisher : IBridgeEventPublisher
    {
        /// <summary>
        /// 终态消息的完成源。
        /// </summary>
        public TaskCompletionSource<string> Done { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        /// 收到的全部日志（便于失败时排查）。
        /// </summary>
        public List<string> Logs { get; } = new();

        /// <summary>
        /// 日志快照（拷一份，避免与接收并发冲突）。
        /// </summary>
        public IReadOnlyList<string> LogsSnapshot
        {
            get
            {
                lock (Logs)
                {
                    return Logs.ToArray();
                }
            }
        }

        /// <summary>
        /// 接收一条宿主消息。
        /// </summary>
        /// <param name="name">消息名。</param>
        /// <param name="payload">负载。</param>
        public void Publish(string name, object? payload = null)
        {
            string text = JsonSerializer.Serialize(payload);
            if (name == HostMessageNames.HtmlVideoDone)
            {
                Done.TrySetResult(text);
            }
            else if (name == HostMessageNames.HtmlVideoLog)
            {
                lock (Logs)
                {
                    Logs.Add(text);
                }
            }
        }

        /// <summary>
        /// 以指定原因结束等待（超时用）。
        /// </summary>
        /// <param name="reason">结束原因。</param>
        public void Complete(string reason) => Done.TrySetResult(reason);
    }
}
