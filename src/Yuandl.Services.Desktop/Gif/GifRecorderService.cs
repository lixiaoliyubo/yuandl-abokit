// 【模块】src/Yuandl.Services.Desktop/Gif/GifRecorderService.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows;
using Yuandl.Services.Gif;

namespace Yuandl.Services.Desktop.Gif;

/// <summary>
/// 一次录制会话的参数。
/// </summary>
/// <param name="Region">录制区域（**物理**像素，虚拟桌面坐标系）。</param>
/// <param name="Fps">目标帧率（1–60，超出会被夹紧）。</param>
/// <param name="IncludeCursor">是否把鼠标指针画进每一帧。</param>
/// <param name="OutputPath">成品 GIF 的绝对路径。</param>
internal readonly record struct GifRecorderOptions(Rect Region, int Fps, bool IncludeCursor, string OutputPath);

/// <summary>
/// GIF 录制会话 —— 屏幕捕获 + 逐帧编码的循环。
/// </summary>
/// <remarks>
/// <para>
/// <b>节流算法</b>：以「上一帧开始时刻」为基准算 <c>usedt</c>，
/// 不足一帧间隔就补 <see cref="Sleep"/> 到点，超了就<b>把实际耗时当作该帧延迟</b>
/// （低帧率下一帧的显示时长自动变长，画面不会越录越偏）。最后一点是这个算法最不直观、
/// 也最容易在"重构"时被改坏的地方，务必保留。
/// </para>
/// <para>
/// 🔴 <b>暂停用 <see cref="ManualResetEventSlim"/> 闸门</b>。
/// 恢复时<b>重设节流基准</b>：否则暂停 5 秒会让恢复后的
/// 第一帧带一个"5 秒延迟"（写进 GIF 的 2 字节延迟字段被截断成 2.44 秒，画面会莫名卡一下）。
/// </para>
/// <para>
/// <b>取消</b>：<see cref="RequestCancel"/> 会置位并把闸门放开（否则线程会卡在
/// <c>Gate.Wait()</c> 上永远醒不来 —— 这是暂停闸门与取消标志共用一个线程时最容易踩的死锁）。
/// </para>
/// </remarks>
internal sealed class GifRecorderService
{
    /// <summary>
    /// 目标帧率的合法区间（与前端滑块一致）。
    /// </summary>
    public const int MinFps = 5;
    public const int MaxFps = 30;

    private readonly ManualResetEventSlim _gate = new(initialState: true);
    private readonly CancellationTokenSource _cts = new();
    private readonly object _sync = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    /// <summary>
    /// 暂停恢复后需要重设节流基准（<see cref="Resume"/> 置位，工作线程消费）。
    /// </summary>
    private int _resetBaseline;

    /// <summary>
    /// 取消时是否删除半成品文件。
    /// </summary>
    private int _discardFile;

    private int _frameCount;
    private int _gifDurationMs;
    private int _width;
    private int _height;
    private GifRecorderPhase _phase = GifRecorderPhase.Idle;

    /// <summary>
    /// 当前阶段。
    /// </summary>
    public GifRecorderPhase Phase
    {
        get
        {
            lock (_sync)
            {
                return _phase;
            }
        }
    }

    /// <summary>
    /// 已写入的帧数。
    /// </summary>
    public int FrameCount => Volatile.Read(ref _frameCount);

    /// <summary>
    /// 录制区域宽度（物理像素）。
    /// </summary>
    public int RegionWidth => Volatile.Read(ref _width);

    /// <summary>
    /// 录制区域高度（物理像素）。
    /// </summary>
    public int RegionHeight => Volatile.Read(ref _height);

    /// <summary>
    /// 会话是否还没收尾（录制中或暂停中）。
    /// </summary>
    public bool IsActive
    {
        get
        {
            lock (_sync)
            {
                return _phase is GifRecorderPhase.Recording or GifRecorderPhase.Paused;
            }
        }
    }

    /// <summary>
    /// 会话已进行的时长（含暂停，秒）。
    /// </summary>
    public long ElapsedSeconds => _clock.ElapsedMilliseconds / 1000;

    /// <summary>
    /// GIF 自身的总时长（各帧延迟之和，毫秒）——**不含暂停**。
    /// </summary>
    public int GifDurationMs => Volatile.Read(ref _gifDurationMs);

    /// <summary>
    /// 开始录制。返回的 <see cref="Task{TResult}"/> 在会话收尾（完成 / 取消 / 异常）后完成。
    /// </summary>
    /// <param name="options">本次录制的参数（选区、帧率、输出路径等）。</param>
    /// <returns>会话收尾后完成的 <see cref="GifRecorderResult"/>，含成帧数、输出文件与失败原因。</returns>
    /// <exception cref="InvalidOperationException">已有会话在跑。</exception>
    public Task<GifRecorderResult> StartAsync(GifRecorderOptions options)
    {
        lock (_sync)
        {
            if (_phase is GifRecorderPhase.Recording or GifRecorderPhase.Paused or GifRecorderPhase.Selecting)
            {
                throw new HostMessageException("pages.gifRecorder.errors.sessionBusy");
            }

            _phase = GifRecorderPhase.Recording;
        }

        Volatile.Write(ref _width, Math.Max(1, (int)Math.Round(options.Region.Width)));
        Volatile.Write(ref _height, Math.Max(1, (int)Math.Round(options.Region.Height)));
        Volatile.Write(ref _frameCount, 0);
        Volatile.Write(ref _gifDurationMs, 0);

        _clock.Restart();

        // 用专用线程而不是 Task.Run：这是长跑的紧循环，不需要线程池的调度语义，
        // 且后台线程不参与线程池的饥饿判定。
        Thread thread = new(() => RunCore(options))
        {
            IsBackground = true,
            Name = "GifRecorder",
        };
        thread.Start();

        return _completion.Task;
    }

    private readonly TaskCompletionSource<GifRecorderResult> _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// 暂停（幂等）。
    /// </summary>
    public void Pause()
    {
        lock (_sync)
        {
            if (_phase != GifRecorderPhase.Recording)
            {
                return;
            }

            _phase = GifRecorderPhase.Paused;
            _gate.Reset();
        }
    }

    /// <summary>
    /// 继续（幂等）。
    /// </summary>
    public void Resume()
    {
        lock (_sync)
        {
            if (_phase != GifRecorderPhase.Paused)
            {
                return;
            }

            // 先置基准标志再放闸门：工作线程被唤醒后一定看得见它
            Interlocked.Exchange(ref _resetBaseline, 1);
            _phase = GifRecorderPhase.Recording;
            _gate.Set();
        }
    }

    /// <summary>
    /// 切换暂停/继续，返回切换后的新阶段。
    /// </summary>
    /// <returns>切换后的阶段：本轮为暂停则返回 <see cref="GifRecorderPhase.Paused"/>，否则为 <see cref="GifRecorderPhase.Recording"/>。</returns>
    public GifRecorderPhase TogglePause()
    {
        if (Phase == GifRecorderPhase.Paused)
        {
            Resume();
        }
        else
        {
            Pause();
        }

        return Phase;
    }

    /// <summary>
    /// 正常收尾：循环退出后保留 GIF 文件。
    /// </summary>
    public void RequestFinish()
    {
        Interlocked.Exchange(ref _discardFile, 0);
        ReleaseAndCancel();
    }

    /// <summary>
    /// 取消：循环退出后删除半成品文件。
    /// </summary>
    public void RequestCancel()
    {
        Interlocked.Exchange(ref _discardFile, 1);
        ReleaseAndCancel();
    }

    private void ReleaseAndCancel()
    {
        // 🔴 顺序不能反：先放闸门再取消。
        // 若线程正阻塞在 Gate.Wait() 上，只 Cancel 的话它永远醒不来（CancellationToken
        // 不会中断 ManualResetEventSlim.Wait）。
        _gate.Set();

        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 会话已收尾，忽略
        }
    }

    /// <summary>
    /// 录制主循环（专用线程）。
    /// </summary>
    /// <param name="options">本次录制的参数：输出路径、帧率、选区与是否含光标。</param>
    private void RunCore(GifRecorderOptions options)
    {
        string file = options.OutputPath;
        int fps = Math.Clamp(options.Fps, MinFps, MaxFps);
        int frameDelay = Math.Max(1, 1000 / fps);

        int frames = 0;
        int gifDuration = 0;
        string? error = null;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);

            using (AnimatedGifCreator creator = new(file, frameDelay))
            using (RectangleProvider provider = new(options.Region, options.IncludeCursor))
            {
                Stopwatch frameClock = Stopwatch.StartNew();
                TimeSpan prev = frameClock.Elapsed;

                while (!_cts.IsCancellationRequested)
                {
                    _gate.Wait();

                    // 暂停刚结束：把基准拉到"现在"，否则整段暂停时长会变成一帧的延迟
                    if (Interlocked.Exchange(ref _resetBaseline, 0) == 1)
                    {
                        prev = frameClock.Elapsed;
                    }

                    int delay = frameDelay;
                    TimeSpan curr = frameClock.Elapsed;
                    int used = (int)(curr - prev).TotalMilliseconds;

                    if (used < delay)
                    {
                        Sleep(delay - used);
                    }
                    else
                    {
                        // 上一帧的实际耗时超过一帧间隔 —— 就把实际耗时当作本帧延迟
                        delay = used;
                    }

                    prev = curr;

                    Bitmap img = provider.Capture();
                    creator.AddFrame(img, delay, GifQuality.Bit8);
                    img.Dispose();

                    frames++;
                    gifDuration += delay;

                    Volatile.Write(ref _frameCount, frames);
                    Volatile.Write(ref _gifDurationMs, gifDuration);
                }
            }
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }

        bool discard = Volatile.Read(ref _discardFile) == 1;
        long size = 0;

        if (discard)
        {
            TryDelete(file);

            if (error is null)
            {
                lock (_sync)
                {
                    _phase = GifRecorderPhase.Canceled;
                }

                Volatile.Write(ref _width, 0);
                Volatile.Write(ref _height, 0);
                _completion.TrySetResult(GifRecorderResult.CanceledResult());
                return;
            }
        }
        else if (error is null)
        {
            try
            {
                size = new FileInfo(file).Length;
            }
            catch (Exception)
            {
                // 文件统计失败不影响成品可用性
            }
        }

        lock (_sync)
        {
            _phase = error is null ? GifRecorderPhase.Finished : GifRecorderPhase.Canceled;
        }

        int width = Volatile.Read(ref _width);
        int height = Volatile.Read(ref _height);

        Volatile.Write(ref _width, 0);
        Volatile.Write(ref _height, 0);

        _completion.TrySetResult(new GifRecorderResult(
            Canceled: error is not null,
            FilePath: error is null ? file : null,
            FileName: error is null ? Path.GetFileName(file) : null,
            FrameCount: frames,
            SizeBytes: size,
            Width: width,
            Height: height,
            DurationMs: gifDuration,
            Error: error));
    }

    /// <summary>
    /// 尽力删除文件：文件不存在、被占用或无权限时静默跳过。
    /// </summary>
    /// <param name="path">要删除的文件绝对路径。</param>
    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception)
        {
            // 占用/权限问题 —— 留个半成品文件不会更糟，静默跳过
        }
    }

    /// <summary>
    /// 精确节流：先让出 CPU 到临近时刻，再用自旋补齐最后十几毫秒的抖动。
    /// </summary>
    /// <remarks>
    /// <c>Thread.Sleep</c> 的实际唤醒误差在 Windows 上可达 15.6ms，直接睡满
    /// 会把 20 fps（50ms 间隔）的节奏拖散 —— 所以留 16ms 给自旋。
    /// </remarks>
    /// <param name="ms">目标间隔时长（毫秒）；小于 16 时只自旋不睡眠。</param>
    private static void Sleep(int ms)
    {
        Stopwatch sw = Stopwatch.StartNew();
        int sleepMs = ms - 16;
        if (sleepMs > 0)
        {
            Thread.Sleep(sleepMs);
        }

        while (sw.ElapsedMilliseconds < ms)
        {
            Thread.SpinWait(1);
        }
    }

    public void Dispose()
    {
        RequestCancel();
        _gate.Dispose();
        _cts.Dispose();
    }
}
