// 【模块】Yuandl.Services.Desktop/Recorder/RecorderSession.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
using System.IO;
using System.Windows;
using ScreenRecorderLib;

// 🔴 本文件所在命名空间是 `Yuandl.DevTools.Services.Recorder`，而引擎类型也叫 `Recorder`
//    —— 命名空间会**遮蔽**同名类型，直接写 `Recorder` 会得到 CS0118（"是命名空间，但此处被当做类型"）。
//    给引擎类型起别名，比到处写全名清楚。
using SRecorder = ScreenRecorderLib.Recorder;
using SRRecorderOptions = ScreenRecorderLib.RecorderOptions;

namespace Yuandl.Services.Desktop.Recorder;

/// <summary>
/// 屏幕录制会话 —— 包住 <see cref="Recorder"/>（ScreenRecorderLib）。
/// </summary>
/// <remarks>
/// <para>
/// <b>形态</b>：**应用级会话**（同 <c>ScreenCutSession</c> §6.61 /
/// <c>GifRecorderService</c> §6.55 的做法），录制引擎与窗口解耦，
/// 关掉窗口不丢录制状态。
/// </para>
/// <para>
/// 🔴 <b>线程</b>：<c>Recorder</c> 的事件回调来自**内部捕获线程**，
/// 而它持有的 <see cref="_options"/> 与状态字段会被 UI 线程读 -> 一律用
/// <see cref="_sync"/> 加锁并只存不可变快照。
/// </para>
/// <para>
/// 🔴 <b>先 SetOptions 再 Record</b>：本类**每次会话都新建 <c>Recorder</c> 实例**，
/// 避免复用实例残留上一场的状态与事件订阅；每次先挂四个事件、再 <c>SetOptions(ops)</c>。
/// </para>
/// <para>
/// 🔴 <b>区域坐标是物理像素、虚拟桌面坐标系</b>：必须由调用方传
/// **已换算好的物理坐标区域**（见 <c>RecorderOverlayWindow</c> 的换算说明），
/// 不能直接用 WPF 逻辑像素、单屏坐标 —— 多屏 + 非 100% 缩放下会偏。
/// </para>
/// </remarks>
internal sealed class RecorderSession : IDisposable
{
    private readonly object _sync = new();
    private readonly Action<RecorderPhase, string>? _onPhaseChanged;

    private SRecorder? _recorder;
    private RecorderOptions? _options;
    private Rect _region;
    private int _displayIndex;
    private RecorderPhase _phase = RecorderPhase.Idle;
    private string? _lastError;
    private bool _disposed;

    /// <summary>
    /// 构造会话。
    /// </summary>
    /// <param name="onPhaseChanged">阶段变化的回调（<c>arg2</c> 为面向操作的描述文本，可空）。由桥接层转成消息回推给前端。</param>
    internal RecorderSession(Action<RecorderPhase, string>? onPhaseChanged = null)
        => _onPhaseChanged = onPhaseChanged;

    /// <summary>
    /// 当前阶段。
    /// </summary>
    public RecorderPhase Phase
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
    /// 最近一次失败原因（成功/取消后清空）。
    /// </summary>
    public string? LastError
    {
        get
        {
            lock (_sync)
            {
                return _lastError;
            }
        }
    }

    /// <summary>
    /// 会话是否还没收尾。
    /// </summary>
    public bool IsActive
    {
        get
        {
            lock (_sync)
            {
                return _phase is RecorderPhase.Recording or RecorderPhase.Paused;
            }
        }
    }

    /// <summary>
    /// 开始录制到指定区域。
    /// </summary>
    /// <param name="options">25 项配置。</param>
    /// <param name="region">录制区域（**物理像素**，虚拟桌面坐标系）。</param>
    /// <param name="displayIndex">目标显示器序号（<c>Recorder.GetDisplays()</c> 的下标）。</param>
    /// <param name="cameraDeviceName">摄像头设备名；为 <see langword="null"/> 或空时不叠加摄像头画面。</param>
    /// <exception cref="InvalidOperationException">已有会话在跑。</exception>
    /// <exception cref="IOException">输出文件已存在。</exception>
    public void Start(RecorderOptions options, Rect region, int displayIndex, string? cameraDeviceName)
    {
        lock (_sync)
        {
            if (_phase is RecorderPhase.Recording or RecorderPhase.Paused)
            {
                // 受控标识符：文案由前端词条渲染
                throw new InvalidOperationException("sessionBusy");
            }

            if (File.Exists(options.SaveFilePath))
            {
                // 旧 OnStartRecording：File.Exists → 提示文件已存在并中止
                throw new IOException("fileExists");
            }

            _options = options;
            _region = region;
            _displayIndex = displayIndex;
            _lastError = null;
            SetPhaseLocked(RecorderPhase.Starting, "正在启动录制引擎…");
        }

        // 🔴 引擎调用一律在**锁外**做（见类注释的线程说明）：
        //    Record()/Stop() 内部会同步或异步回调 OnRecordingComplete，而回调要抢 _sync；
        //    若我们在锁内等引擎，就变成「自己等自己」的锁自死（实测：点完成/取消后界面全无响应）。
        SRecorder? recorder = null;
        try
        {
            recorder = SRecorder.CreateRecorder(BuildOptions(options, region, displayIndex, cameraDeviceName));
            recorder.OnRecordingComplete += Rec_OnRecordingComplete;
            recorder.OnRecordingFailed += Rec_OnRecordingFailed;
            recorder.OnStatusChanged += Rec_OnStatusChanged;

            lock (_sync)
            {
                _recorder = recorder;
            }

            // 输出目录可能不存在，先建
            string? dir = Path.GetDirectoryName(options.SaveFilePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            recorder.Record(options.SaveFilePath);

            lock (_sync)
            {
                SetPhaseLocked(RecorderPhase.Recording, $"正在录制 → {options.SaveFilePath}");
            }
        }
        catch (Exception ex)
        {
            AppLog.Info($"[录屏] 启动失败：{ex}");
            lock (_sync)
            {
                _lastError = ex.Message;
                DisposeRecorderLocked();
                SetPhaseLocked(RecorderPhase.Stopped, $"启动失败：{ex.Message}");
            }

            throw;
        }
    }    /// <summary>
    /// 暂停。
    /// </summary>
    /// <returns>确实执行了暂停返回 <see langword="true"/>。</returns>
    public bool Pause()
    {
        SRecorder? recorder;
        lock (_sync)
        {
            if (_phase != RecorderPhase.Recording || _recorder is null)
            {
                return false;
            }

            SetPhaseLocked(RecorderPhase.Paused, "已暂停");
            recorder = _recorder;
        }

        try
        {
            recorder.Pause();
        }
        catch (Exception ex)
        {
            AppLog.Info($"[录屏] 暂停失败：{ex.Message}");
        }

        return true;
    }

    /// <summary>
    /// 恢复。
    /// </summary>
    /// <returns>确实执行了恢复返回 <see langword="true"/>。</returns>
    public bool Resume()
    {
        SRecorder? recorder;
        lock (_sync)
        {
            if (_phase != RecorderPhase.Paused || _recorder is null)
            {
                return false;
            }

            SetPhaseLocked(RecorderPhase.Recording, "继续录制");
            recorder = _recorder;
        }

        try
        {
            recorder.Resume();
        }
        catch (Exception ex)
        {
            AppLog.Info($"[录屏] 恢复失败：{ex.Message}");
        }

        return true;
    }

    /// <summary>
    /// 停止并收尾。
    /// </summary>
    /// <remarks>
    /// 🔴 <c>Recorder.Stop()</c> 是**异步收尾**：真正写完 moov box 要等
    /// <c>OnRecordingComplete</c> 回调。所以这里只发停止指令，
    /// 「成品可用了」由那个回调宣告（<see cref="Completed"/>）。
    /// 🔴 同样在锁外调 <c>Stop()</c> —— 它在内部会等/触发完成回调，锁内调用必自死。
    /// </remarks>
    /// <returns>确实发出了停止指令返回 <see langword="true"/>。</returns>
    public bool Stop()
    {
        SRecorder? recorder;
        lock (_sync)
        {
            if (_phase is not (RecorderPhase.Recording or RecorderPhase.Paused) || _recorder is null)
            {
                return false;
            }

            SetPhaseLocked(RecorderPhase.Stopping, "正在保存…");
            recorder = _recorder;
        }

        try
        {
            recorder.Stop();
        }
        catch (Exception ex)
        {
            AppLog.Info($"[录屏] 停止引擎异常：{ex.Message}");
        }

        return true;
    }

    /// <summary>
    /// 录制正常完成（文件已写好）。
    /// </summary>
    public event Action<RecorderResult>? Completed;

    /// <summary>
    /// 引擎「录制完成」回调：解绑事件、记为停止并广播终态（文件已写好，不删）。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>绝不能在本回调线程上 <see cref="DisposeRecorder"/></b>：
    /// <c>Dispose</c> 内部要等采集线程收尾，而采集线程此刻正卡在本回调里没返回
    /// —— 等自己 = 永久挂起（实测：回调线程卡死、后续广播全部丢失）。
    /// 文件在 <c>OnRecordingComplete</c> 时已写完（mp4 已落盘），延迟释放不影响收尾方立刻读文件。
    /// </remarks>
    /// <param name="sender">事件源（引擎实例，未使用）。</param>
    /// <param name="e">完成事件参数（引擎自带，未使用）。</param>
    private void Rec_OnRecordingComplete(object? sender, RecordingCompleteEventArgs e)
    {
        RecorderResult result;
        SRecorder? recorder;
        lock (_sync)
        {
            string? path = _options?.SaveFilePath;
            result = new RecorderResult(path, Canceled: false, Error: null, _region, _displayIndex);
            recorder = DetachRecorderLocked();
            SetPhaseLocked(RecorderPhase.Stopped, $"录制完成 → {path}");
        }

        // 释放交给后台线程：回调线程直接返回，让引擎的内部等待能走完
        if (recorder is not null)
        {
            _ = Task.Run(() => DisposeRecorder(recorder));
        }

        try
        {
            Completed?.Invoke(result);
        }
        catch (Exception ex)
        {
            AppLog.Info($"[录屏] 完成广播异常：{ex.Message}");
        }
    }

    /// <summary>
    /// 引擎「录制失败」回调：记录错误、解绑引擎并广播失败终态。
    /// </summary>
    /// <remarks>
    /// 释放策略与 <see cref="Rec_OnRecordingComplete"/> 相同：回调线程上只解绑，释放交给后台。
    /// </remarks>
    /// <param name="sender">事件源（引擎实例，未使用）。</param>
    /// <param name="e">失败事件参数，<c>Error</c> 为引擎给出的原因。</param>
    private void Rec_OnRecordingFailed(object? sender, RecordingFailedEventArgs e)
    {
        RecorderResult result;
        SRecorder? recorder;
        lock (_sync)
        {
            _lastError = e.Error;
            result = new RecorderResult(null, Canceled: false, Error: e.Error, _region, _displayIndex);
            recorder = DetachRecorderLocked();
            SetPhaseLocked(RecorderPhase.Stopped, $"录制失败：{e.Error}");
        }

        if (recorder is not null)
        {
            _ = Task.Run(() => DisposeRecorder(recorder));
        }

        AppLog.Info($"[录屏] 失败：{e.Error}");
        Failed?.Invoke(result);
    }

    /// <summary>
    /// 录制失败。
    /// </summary>
    public event Action<RecorderResult>? Failed;

    /// <summary>
    /// 引擎状态变化回调：只写诊断日志，不改变会话阶段。
    /// </summary>
    /// <param name="sender">事件源（引擎实例，未使用）。</param>
    /// <param name="e">状态事件参数，<c>Status</c> 为引擎当前状态文本。</param>
    private void Rec_OnStatusChanged(object? sender, RecordingStatusEventArgs e)
    {
        // 旧 Rec_OnStatusChanged 是空实现；保留订阅只为在诊断日志里留痕
        AppLog.Info($"[录屏] 状态：{e.Status}");
    }

    /// <summary>
    /// 放弃当前会话（用户取消 / 宿主退出）。
    /// </summary>
    /// <remarks>
    /// 会尝试删掉半成品文件 —— 取消的录制不该留下一个打不开的 mp4。
    /// </remarks>
    public void Cancel()
    {
        string? path;
        SRecorder? recorder;
        lock (_sync)
        {
            path = _options?.SaveFilePath;

            // 🔴 先摘事件再停引擎：Stop() 可能同步触发「录制完成」回调，
            //    那会把一次「用户取消」误报成「成功产物」，随后文件又被删掉。
            recorder = DetachRecorderLocked();
            SetPhaseLocked(RecorderPhase.Stopped, "已取消");
        }

        if (recorder is not null)
        {
            try
            {
                recorder.Stop();
            }
            catch (Exception ex)
            {
                AppLog.Info($"[录屏] 取消时停止引擎异常：{ex.Message}");
            }

            // 🔴 释放交给后台线程（见 Rec_OnRecordingComplete 的说明）
            _ = Task.Run(() => DisposeRecorder(recorder));
        }

        TryDeletePartialFile(path);
    }

    /// <summary>
    /// 尽力删除取消后残留的半成品文件：路径为空、文件不存在或被占用时静默跳过。
    /// </summary>
    /// <param name="path">输出文件的绝对路径，可为 <see langword="null"/>。</param>
    private static void TryDeletePartialFile(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
                AppLog.Info($"[录屏] 已删除半成品：{path}");
            }
        }
        catch (Exception ex)
        {
            AppLog.Info($"[录屏] 删除半成品失败（{path}）：{ex.Message}");
        }
    }

    /// <summary>
    /// 按旧 <c>CreateRecording()</c> 逐字段构建引擎选项。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>易被"重构坏"的几处，照旧保留</b>：
    /// <list type="bullet">
    /// <item><c>Bitrate = ViewModel.Bitrate * 1024</c> —— 界面填的是 kbps，引擎要 bps；</item>
    /// <item><c>IsInputDeviceEnabled</c> / <c>IsOutputDeviceEnabled</c> 都**再与设备名非空做与**，
    ///   光勾上"启用输入设备"但没选设备时**不会**启用；</item>
    /// <item><c>EncoderProfile = High</c> + <c>BitrateMode = Quality</c>，
    ///   与 <c>Quality = 100</c> 同时给（三样都写，不回退）；</item>
    /// <item>音频固定 <c>128kbps / Stereo</c>（界面上没有这两个选项）；</item>
    /// <item>鼠标 <c>DetectionRadius=30</c> / <c>Duration=100</c> / <c>Polling</c> 固定；</item>
    /// <item><c>SnapshotOptions</c> 每 10s 存 PNG 但 <c>SnapshotsWithVideo=false</c>
    ///   （等于不开快照）。</item>
    /// </list>
    /// </remarks>
    /// <param name="options">界面传来的 25 项配置（<c>Services.Recorder.RecorderOptions</c>）。</param>
    /// <param name="region">录制区域（物理像素，虚拟桌面坐标系）。</param>
    /// <param name="displayIndex">目标显示器序号。</param>
    /// <param name="cameraDeviceName">摄像头设备名；空 = 不叠加。</param>
    /// <returns>引擎的完整选项树（<c>ScreenRecorderLib.RecorderOptions</c>）。</returns>
    private static SRRecorderOptions BuildOptions(
        RecorderOptions options,
        Rect region,
        int displayIndex,
        string? cameraDeviceName)
    {
        var ops = new SRRecorderOptions
        {
            SourceOptions = new SourceOptions(),
            OutputOptions = new OutputOptions
            {
                IsVideoCaptureEnabled = true,
                SourceRect = new ScreenRect(region.Left, region.Top, region.Width, region.Height),
                RecorderMode = RecorderMode.Video,
                OutputFrameSize = options.IsOutScreen1080P
                    ? new ScreenSize(1920.0, 1080.0)
                    : new ScreenSize(SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight),
                Stretch = StretchMode.Uniform,
            },
            AudioOptions = new AudioOptions
            {
                AudioInputDevice = options.AudioInputDevice,
                AudioOutputDevice = options.AudioOutputDevice,
                IsAudioEnabled = options.IsAudioEnabled,
                Bitrate = AudioBitrate.bitrate_128kbps,
                Channels = AudioChannels.Stereo,
                IsInputDeviceEnabled = !string.IsNullOrEmpty(options.AudioInputDevice) && options.IsInputDeviceEnabled,
                IsOutputDeviceEnabled = !string.IsNullOrEmpty(options.AudioOutputDevice) && options.IsOutputDeviceEnabled,
                InputVolume = options.InputVolume,
                OutputVolume = options.OutputVolume,
            },
            VideoEncoderOptions = new VideoEncoderOptions
            {
                Bitrate = options.Bitrate * 1024,
                Quality = 100,
                Framerate = options.Framerate,
                IsFixedFramerate = options.IsFixedFramerate,
                Encoder = new H264VideoEncoder
                {
                    BitrateMode = H264BitrateControlMode.Quality,
                    EncoderProfile = H264Profile.High,
                },
                IsFragmentedMp4Enabled = options.IsFragmentedMp4Enabled,
                IsThrottlingDisabled = false,
                IsHardwareEncodingEnabled = true,
                IsLowLatencyEnabled = false,
                IsMp4FastStartEnabled = true,
            },
            MouseOptions = new MouseOptions
            {
                IsMouseClicksDetected = options.IsMouseClicksDetected,
                MouseLeftClickDetectionColor = options.MouseLeftClickDetectionColor,
                MouseRightClickDetectionColor = options.MouseRightClickDetectionColor,
                MouseClickDetectionRadius = 30,
                MouseClickDetectionDuration = 100,
                IsMousePointerEnabled = options.IsMouseClicksDetected,
                MouseClickDetectionMode = MouseDetectionMode.Polling,
            },
            LogOptions = new LogOptions
            {
                IsLogEnabled = options.IsLogEnabled,
                LogFilePath = options.LogFilePath,
                LogSeverityLevel = LogLevel.Error,
            },
            SnapshotOptions = new SnapshotOptions
            {
                SnapshotFormat = ImageFormat.PNG,
                SnapshotsDirectory = null,
                SnapshotsIntervalMillis = 10000,
                SnapshotsWithVideo = false,
            },
            OverlayOptions = new OverLayOptions
            {
                Overlays = new List<RecordingOverlayBase>(),
            },
        };

        if (options.IsCaptureCam && !string.IsNullOrEmpty(cameraDeviceName))
        {
            ops.OverlayOptions.Overlays.Add(new VideoCaptureOverlay
            {
                AnchorPoint = (Anchor)options.AnchorPoint,
                Offset = new ScreenSize(0.0, 0.0),
                Size = new ScreenSize(200.0, 160.0),
                DeviceName = cameraDeviceName,
            });
        }

        // 显示器源：先建 DisplayRecordingSource 再改 SourceRect/OutputSize/Position
        DisplayRecordingSource monitor = new(SRecorder.GetDisplays()[displayIndex]);
        monitor.SourceRect = new ScreenRect(region.Left, region.Top, region.Width, region.Height);
        monitor.OutputSize = new ScreenSize(region.Width, region.Height);
        monitor.Position = new ScreenPoint(region.Left, region.Top);
        ops.SourceOptions.RecordingSources = new List<RecordingSourceBase> { monitor };

        return ops;
    }

    /// <summary>
    /// 在锁内切换会话阶段并把（阶段, 说明）投递到 UI 线程回调。
    /// </summary>
    /// <param name="phase">新阶段。</param>
    /// <param name="message">阶段说明（中文诊断文本，只进日志与状态回推，非界面词条）。</param>
    private void SetPhaseLocked(RecorderPhase phase, string message)
    {
        _phase = phase;
        // 注意：回调里不要再抢 _sync（会自锁），所以先复制出消息再调用
        Action<RecorderPhase, string>? cb = _onPhaseChanged;
        if (cb is not null)
        {
            // 回调可能触碰 UI（如关窗），统一投到 UI 线程
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => cb(phase, message));
        }
    }

    private void DisposeRecorderLocked()
    {
        SRecorder? recorder = DetachRecorderLocked();
        if (recorder is null)
        {
            return;
        }

        // 🔴 释放交给后台线程：Dispose 会等引擎内部线程收尾，
        //    在 UI 线程 / 锁内同步调用都可能长时间阻塞甚至死锁。
        _ = Task.Run(() => DisposeRecorder(recorder));
    }

    /// <summary>
    /// 把引擎实例从会话里摘下来并解绑事件（不负责释放，调用方须在锁外 <c>Stop/Dispose</c>）。
    /// </summary>
    /// <returns>摘下来的引擎实例；本来就没有时返回 <see langword="null"/>。</returns>
    private SRecorder? DetachRecorderLocked()
    {
        SRecorder? recorder = _recorder;
        if (recorder is null)
        {
            return null;
        }

        _recorder = null;

        try
        {
            recorder.OnRecordingComplete -= Rec_OnRecordingComplete;
            recorder.OnRecordingFailed -= Rec_OnRecordingFailed;
            recorder.OnStatusChanged -= Rec_OnStatusChanged;
        }
        catch (Exception ex)
        {
            AppLog.Info($"[录屏] 解绑引擎事件异常：{ex.Message}");
        }

        return recorder;
    }

    /// <summary>
    /// 释放引擎实例（🔴 不要在引擎回调线程 / 持锁状态同步调用：<c>Dispose</c> 内部会等采集线程收尾）。
    /// </summary>
    /// <param name="recorder">要释放的引擎实例。</param>
    private static void DisposeRecorder(SRecorder recorder)
    {
        try
        {
            recorder.Dispose();
        }
        catch (Exception ex)
        {
            AppLog.Info($"[录屏] 释放引擎异常：{ex.Message}");
        }
    }

    public void Dispose()
    {
        SRecorder? recorder;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            recorder = DetachRecorderLocked();
            _phase = RecorderPhase.Idle;
        }

        if (recorder is not null)
        {
            _ = Task.Run(() => DisposeRecorder(recorder));
        }
    }
}
