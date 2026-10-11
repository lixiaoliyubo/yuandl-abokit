using System.IO;
using System.Windows;
using ScreenRecorderLib;
using Yuandl.DevTools.Web;

// 🔴 本文件所在命名空间是 `Yuandl.DevTools.Services.Recorder`，而引擎类型也叫 `Recorder`
//    —— 命名空间会**遮蔽**同名类型，直接写 `Recorder` 会得到 CS0118（"是命名空间，但此处被当做类型"）。
//    给引擎类型起别名，比到处写全名清楚。
using SRecorder = ScreenRecorderLib.Recorder;
using SRRecorderOptions = ScreenRecorderLib.RecorderOptions;

namespace Yuandl.DevTools.Services.Recorder;

/// <summary>
/// 屏幕录制会话 —— 包住 <see cref="Recorder"/>（ScreenRecorderLib），
/// 逐字段搬旧 <c>RecorderWindow.CreateRecording()</c>（<c>Views/RecorderWindow.xaml.cs:436-544</c>）。
/// </summary>
/// <remarks>
/// <para>
/// <b>与旧实现的形态差异</b>：旧版把 <c>Recorder</c> 实例**挂在覆盖层窗口上**
/// （<c>RecorderWindow.recorder</c>），于是"录制中"这件事的生命周期被窗口绑死 ——
/// 关掉窗口等于录制状态丢失。这里做成**应用级会话**（同 <c>ScreenCutSession</c> §6.61 /
/// <c>GifRecorderService</c> §6.55 的做法），录制引擎与窗口解耦。
/// </para>
/// <para>
/// 🔴 <b>线程</b>：<c>Recorder</c> 的事件回调来自**内部捕获线程**，
/// 而它持有的 <see cref="_options"/> 与状态字段会被 UI 线程读 -> 一律用
/// <see cref="_sync"/> 加锁并只存不可变快照。
/// </para>
/// <para>
/// 🔴 <b>先 SetOptions 再 Record，与旧版一致</b>：旧版首次 <c>recorder == null</c> 走
/// <c>Recorder.CreateRecorder(ops)</c> 并挂四个事件；复用同一个实例时走 <c>SetOptions(ops)</c>。
/// 本类**每次会话都新建实例**（旧版复用是为了省构造开销，但会残留上一场的状态与事件订阅），
/// 属有意收紧，已登记。
/// </para>
/// <para>
/// 🔴 <b>区域坐标是物理像素、虚拟桌面坐标系</b>：旧版从覆盖层窗口的
/// <c>clippingGeometry.Rect</c>（WPF 逻辑像素、**单屏**坐标）算出来后直接塞进
/// <c>ScreenRect</c>，在多屏 + 非 100% 缩放下会偏。这里要求调用方传
/// **已换算好的物理坐标区域**（见 <c>RecorderOverlayWindow</c> 的换算说明）。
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
    /// <param name="onPhaseChanged">
    /// 阶段变化的回调（<paramref name="arg2"/> 为面向操作的描述文本，可空）。
    /// 由桥接层转成消息回推给前端。
    /// </param>
    internal RecorderSession(Action<RecorderPhase, string>? onPhaseChanged = null)
        => _onPhaseChanged = onPhaseChanged;

    /// <summary>当前阶段。</summary>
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

    /// <summary>最近一次失败原因（成功/取消后清空）。</summary>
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

    /// <summary>会话是否还没收尾。</summary>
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
    /// <param name="displayIndex">目标显示器序号（<see cref="Recorder.GetDisplays"/> 的下标）。</param>
    /// <param name="hasCameras">摄像头设备名（<c>null</c> = 不叠加）。</param>
    /// <exception cref="InvalidOperationException">已有会话在跑。</exception>
    /// <exception cref="IOException">输出文件已存在（旧版在开录前用 Notification 拦了这一步）。</exception>
    public void Start(RecorderOptions options, Rect region, int displayIndex, string? cameraDeviceName)
    {
        lock (_sync)
        {
            if (_phase is RecorderPhase.Recording or RecorderPhase.Paused)
            {
                throw new InvalidOperationException("已有录制会话在进行中。");
            }

            if (File.Exists(options.SaveFilePath))
            {
                // 旧 OnStartRecording：File.Exists → Notification.Warning("友情提示","文件已经存在") 并中止
                throw new IOException("文件已经存在");
            }

            _options = options;
            _region = region;
            _displayIndex = displayIndex;
            _lastError = null;
            SetPhaseLocked(RecorderPhase.Starting, "正在启动录制引擎…");

            try
            {
                SRecorder recorder = SRecorder.CreateRecorder(BuildOptions(options, region, displayIndex, cameraDeviceName));
                recorder.OnRecordingComplete += Rec_OnRecordingComplete;
                recorder.OnRecordingFailed += Rec_OnRecordingFailed;
                recorder.OnStatusChanged += Rec_OnStatusChanged;
                _recorder = recorder;

                // 输出目录可能不存在（旧版没建，依赖用户在对话框里选已存在的目录）
                string? dir = Path.GetDirectoryName(options.SaveFilePath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                recorder.Record(options.SaveFilePath);
                SetPhaseLocked(RecorderPhase.Recording, $"正在录制 → {options.SaveFilePath}");
            }
            catch (Exception ex)
            {
                _lastError = ex.Message;
                StartupDiagnostics.Write($"[录屏] 启动失败：{ex}");
                DisposeRecorderLocked();
                SetPhaseLocked(RecorderPhase.Stopped, $"启动失败：{ex.Message}");
                throw;
            }
        }
    }

    /// <summary>暂停。</summary>
    /// <returns>确实执行了暂停返回 <see langword="true"/>。</returns>
    public bool Pause()
    {
        lock (_sync)
        {
            if (_phase != RecorderPhase.Recording || _recorder is null)
            {
                return false;
            }

            _recorder.Pause();
            SetPhaseLocked(RecorderPhase.Paused, "已暂停");
            return true;
        }
    }

    /// <summary>恢复。</summary>
    /// <returns>确实执行了恢复返回 <see langword="true"/>。</returns>
    public bool Resume()
    {
        lock (_sync)
        {
            if (_phase != RecorderPhase.Paused || _recorder is null)
            {
                return false;
            }

            _recorder.Resume();
            SetPhaseLocked(RecorderPhase.Recording, "继续录制");
            return true;
        }
    }

    /// <summary>
    /// 停止并收尾。
    /// </summary>
    /// <remarks>
    /// 🔴 <c>Recorder.Stop()</c> 是**异步收尾**：真正写完 moov box 要等
    /// <c>OnRecordingComplete</c> 回调。所以这里只发停止指令，
    /// 「成品可用了」由那个回调宣告（<see cref="Completed"/>）。
    /// </remarks>
    /// <returns>确实发出了停止指令返回 <see langword="true"/>。</returns>
    public bool Stop()
    {
        lock (_sync)
        {
            if (_phase is not (RecorderPhase.Recording or RecorderPhase.Paused) || _recorder is null)
            {
                return false;
            }

            SetPhaseLocked(RecorderPhase.Stopping, "正在保存…");
            _recorder.Stop();
            return true;
        }
    }

    /// <summary>录制正常完成（文件已写好）。</summary>
    public event Action<RecorderResult>? Completed;

    private void Rec_OnRecordingComplete(object? sender, RecordingCompleteEventArgs e)
    {
        RecorderResult result;
        lock (_sync)
        {
            string? path = _options?.SaveFilePath;
            result = new RecorderResult(path, Canceled: false, Error: null, _region, _displayIndex);
            DisposeRecorderLocked();
            SetPhaseLocked(RecorderPhase.Stopped, $"录制完成 → {path}");
        }

        Completed?.Invoke(result);
    }

    private void Rec_OnRecordingFailed(object? sender, RecordingFailedEventArgs e)
    {
        RecorderResult result;
        lock (_sync)
        {
            _lastError = e.Error;
            result = new RecorderResult(null, Canceled: false, Error: e.Error, _region, _displayIndex);
            DisposeRecorderLocked();
            SetPhaseLocked(RecorderPhase.Stopped, $"录制失败：{e.Error}");
        }

        StartupDiagnostics.Write($"[录屏] 失败：{e.Error}");
        Failed?.Invoke(result);
    }

    /// <summary>录制失败。</summary>
    public event Action<RecorderResult>? Failed;

    private void Rec_OnStatusChanged(object? sender, RecordingStatusEventArgs e)
    {
        // 旧 Rec_OnStatusChanged 是空实现；保留订阅只为在诊断日志里留痕
        StartupDiagnostics.Write($"[录屏] 状态：{e.Status}");
    }

    /// <summary>放弃当前会话（用户取消 / 宿主退出）。</summary>
    /// <remarks>会尝试删掉半成品文件 —— 取消的录制不该留下一个打不开的 mp4。</remarks>
    public void Cancel()
    {
        string? path;
        lock (_sync)
        {
            path = _options?.SaveFilePath;
            if (_recorder is not null)
            {
                try
                {
                    _recorder.Stop();
                }
                catch (Exception ex)
                {
                    StartupDiagnostics.Write($"[录屏] 取消时停止引擎异常：{ex.Message}");
                }

                DisposeRecorderLocked();
            }

            SetPhaseLocked(RecorderPhase.Stopped, "已取消");
        }

        TryDeletePartialFile(path);
    }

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
                StartupDiagnostics.Write($"[录屏] 已删除半成品：{path}");
            }
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write($"[录屏] 删除半成品失败（{path}）：{ex.Message}");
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
    ///   与 <c>Quality = 100</c> 同时给（旧版就是三样都写，不回退）；</item>
    /// <item>音频固定 <c>128kbps / Stereo</c>（界面上没有这两个选项）；</item>
    /// <item>鼠标 <c>DetectionRadius=30</c> / <c>Duration=100</c> / <c>Polling</c> 固定；</item>
    /// <item><c>SnapshotOptions</c> 每 10s 存 PNG 但 <c>SnapshotsWithVideo=false</c>
    ///   （等于不开快照，照旧）。</item>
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

        // 显示器源：旧版先建 DisplayRecordingSource 再改 SourceRect/OutputSize/Position
        DisplayRecordingSource monitor = new(SRecorder.GetDisplays()[displayIndex]);
        monitor.SourceRect = new ScreenRect(region.Left, region.Top, region.Width, region.Height);
        monitor.OutputSize = new ScreenSize(region.Width, region.Height);
        monitor.Position = new ScreenPoint(region.Left, region.Top);
        ops.SourceOptions.RecordingSources = new List<RecordingSourceBase> { monitor };

        return ops;
    }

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
        if (_recorder is null)
        {
            return;
        }

        try
        {
            _recorder.OnRecordingComplete -= Rec_OnRecordingComplete;
            _recorder.OnRecordingFailed -= Rec_OnRecordingFailed;
            _recorder.OnStatusChanged -= Rec_OnStatusChanged;
            _recorder.Dispose();
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write($"[录屏] 释放引擎异常：{ex.Message}");
        }

        _recorder = null;
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            DisposeRecorderLocked();
            _phase = RecorderPhase.Idle;
        }
    }
}
