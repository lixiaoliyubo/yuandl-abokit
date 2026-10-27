using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Yuandl.DevTools.Services.Recorder;
using Yuandl.DevTools.Web;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— 屏幕录制（Recorder 页，§6.65）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么全在宿主</b>：屏幕捕获、多屏覆盖层窗口、选区拖拽、H264 编码落盘 ——
/// 浏览器一件都做不到；覆盖层还必须盖在所有其它程序之上（<c>Topmost</c> + 分层窗口）。
/// 前端只负责"配置 25 项参数 + 发起 + 收结果"。
/// </para>
/// <para>
/// <b>交互形态：一次发起 + 消息回推</b>。录制全程要用户先在覆盖层上框选区域，
/// 再决定何时暂停/结束；一次调用同步等待会占住 COM 调用线程好几分钟。
/// 因此 <see cref="RecorderStart"/> **立刻返回**，之后：
/// 过程状态走 <see cref="HostMessageNames.RecorderState"/>、
/// 终态走 <see cref="HostMessageNames.RecorderDone"/>。
/// </para>
/// <para>
/// <b>会话形态</b>：应用级会话（页面切走 / 卸载都不影响录制），
/// 录制启动序列为"最小化主窗 → 延时等动画 → 起覆盖层 → 建录制"。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 应用级会话单例（覆盖层独占屏幕，同一时刻只能有一个）。
    /// </summary>
    private static RecorderOverlaySession? _recorderSession;

    private static readonly object RecorderSessionGate = new();

    /// <summary>
    /// 会话是否已挂事件（单例复用，避免重复推送）。
    /// </summary>
    private static bool _recorderSessionWired;

    private static RecorderOverlaySession GetOrCreateRecorderSession(Dispatcher dispatcher)
    {
        lock (RecorderSessionGate)
        {
            if (_recorderSession is null)
            {
                _recorderSession = new RecorderOverlaySession(dispatcher);
            }

            return _recorderSession;
        }
    }

    /// <summary>
    /// 最小化 / 还原**发起本次会话**的宿主窗口（在 UI 线程上执行）。
    /// </summary>
    /// <remarks>
    /// 🔴 会话是静态单例，但窗口是每窗口一份 —— 故"最小化谁"不能构造时定死，
    /// 而要像 GIF / 截图那样在 <see cref="RecorderStart"/> 里**当次传进去**
    /// （见 <c>AwaitRecorderSessionAsync</c>）。
    /// </remarks>
    private void MinimizeRecorderHostWindow(bool minimized) => _window.SetMinimized(minimized);

    // ---------------------------------------------------------------------
    // 状态探测
    // ---------------------------------------------------------------------

    /// <summary>
    /// 页面初始化：设备清单 + 默认值 + 当前会话状态。
    /// </summary>
    /// <remarks>
    /// 一次往返给齐页面要画的一切（与 <c>HomeCards</c> 同思路）。
    /// 设备枚举按需调用，无声卡/无摄像头的机器也不会让页面打不开。
    /// </remarks>
    public Task<string> RecorderState()
    {
        (IReadOnlyList<RecordingAudioDevice> input, IReadOnlyList<RecordingAudioDevice> output) =
            RecorderDevices.AudioDevices();

        IReadOnlyList<RecordingDisplay> displays = RecorderDevices.Displays();
        IReadOnlyList<RecordingCamera> cameras = RecorderDevices.Cameras();

        RecorderOverlaySession? session = _recorderSession;

        return Task.FromResult(BridgeResult.OkJson(new
        {
            // 默认值（旧 RecorderPageViewModel 构造器里的那套）
            defaults = new
            {
                saveFilePath = RecorderOptions.DefaultSavePath(),
                logFilePath = "./data/log/recorder.log",
                framerate = 60,
                bitrate = 5000,
                isFragmentedMp4Enabled = false,
                isFixedFramerate = false,
                isOutScreen1080P = false,
                isAudioEnabled = true,
                isInputDeviceEnabled = false,
                isOutputDeviceEnabled = true,
                isMouseClicksDetected = true,
                isLogEnabled = false,
                isCaptureCam = false,
                anchorPoint = 0,
                mouseLeftClickDetectionColor = "#FFFFFF00",
                mouseRightClickDetectionColor = "#FFFFFF00",
                inputVolume = 1.0,
                outputVolume = 1.0,
            },
            audioInputDevices = input.Select(d => new { deviceName = d.DeviceName, friendlyName = d.FriendlyName }),
            audioOutputDevices = output.Select(d => new { deviceName = d.DeviceName, friendlyName = d.FriendlyName }),
            displays = displays.Select(d => new { index = d.Index, friendlyName = d.FriendlyName }),
            cameras = cameras.Select(c => new { deviceName = c.DeviceName, friendlyName = c.FriendlyName }),
            // 默认选中第一台设备
            defaultAudioInputDevice = input.Count > 0 ? input[0].DeviceName : null,
            defaultAudioOutputDevice = output.Count > 0 ? output[0].DeviceName : null,
            active = session?.IsActive ?? false,
            phase = RecorderPhaseName(session?.Phase ?? RecorderPhase.Idle),
        }));
    }

    /// <summary>
    /// 把阶段枚举转成前端用的 camelCase 字符串（成对契约，勿单改）。
    /// </summary>
    private static string RecorderPhaseName(RecorderPhase phase) => phase switch
    {
        RecorderPhase.Idle => "idle",
        RecorderPhase.Selecting => "selecting",
        RecorderPhase.Starting => "starting",
        RecorderPhase.Recording => "recording",
        RecorderPhase.Paused => "paused",
        RecorderPhase.Stopping => "stopping",
        _ => "stopped",
    };

    // ---------------------------------------------------------------------
    // 会话控制
    // ---------------------------------------------------------------------

    /// <summary>
    /// 开始一次录屏会话：最小化宿主 → 弹出每屏的选区覆盖层。
    /// </summary>
    /// <param name="optionsJson">
    /// JSON（25 项，键 camelCase，与 <c>RecorderState.defaults</c> 同名）。
    /// 参数走 JSON 是因为桥接参数只支持字符串。
    /// </param>
    /// <remarks>
    /// 本方法**不等录制结束**，只负责把覆盖层弹出来。用户点"完成 / 取消"后宿主回推
    /// <see cref="HostMessageNames.RecorderDone"/>。
    /// </remarks>
    public Task<string> RecorderStart(string optionsJson)
    {
        RecorderStartRequest? request;
        try
        {
            request = BridgeJson.Deserialize<RecorderStartRequest>(optionsJson);
        }
        catch (JsonException ex)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidOptions", string.Empty, "pages.host.errors.InvalidOptions"));
        }

        if (request is null)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidOptions", string.Empty, "pages.host.errors.InvalidOptions"));
        }

        // 保存路径校验：路径必填
        if (string.IsNullOrWhiteSpace(request.SaveFilePath))
        {
            return Task.FromResult(BridgeResult.FailJson("NoSavePath", string.Empty, "pages.host.errors.NoSavePath"));
        }

        if (request.Framerate is < 1 or > 240)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidFramerate", string.Empty, "pages.host.errors.InvalidFramerate"));
        }

        if (request.Bitrate is < 100 or > 200000)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidBitrate", string.Empty, "pages.host.errors.InvalidBitrate"));
        }

        RecorderOverlaySession session = GetOrCreateRecorderSession(_dispatcher);

        // 事件只在首次挂上（会话单例复用），避免重复推送
        if (!_recorderSessionWired)
        {
            session.StateChanged += OnRecorderStateChanged;
            session.Finished += OnRecorderFinished;
            _recorderSessionWired = true;
        }

        if (session.IsActive)
        {
            return Task.FromResult(BridgeResult.FailJson("Busy", string.Empty, "pages.host.errors.Busy"));
        }

        RecorderOptions options = request.ToOptions();

        // 🔴 BeginAsync 会**同步地**走到第一个 await 之前那段逻辑（含弹出 WPF 覆盖层窗口），
        //    必须整段切到 UI 线程执行，否则在 WebView2 的线程池线程上建窗口会直接抛。
        _ = _dispatcher.InvokeAsync(() => _ = AwaitRecorderSessionAsync(session, options));

        return Task.FromResult(BridgeResult.OkJson(new { started = true }));
    }

    private async Task AwaitRecorderSessionAsync(RecorderOverlaySession session, RecorderOptions options)
    {
        try
        {
            await session.BeginAsync(options, MinimizeRecorderHostWindow).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write($"[录屏] 会话异常：{ex.Message}");
        }
    }

    /// <summary>
    /// 暂停 / 恢复 / 停止（三合一，按 <paramref name="action"/> 分派）。
    /// </summary>
    /// <param name="action">
    /// 取 <c>pause</c> / <c>resume</c> / <c>stop</c>。
    /// </param>
    /// <remarks>
    /// 合并成一个方法是因为三者都是"对当前会话发指令"，语义同类；
    /// 分开三个方法只会让前端多三处错字机会。
    /// </remarks>
    public Task<string> RecorderControl(string action)
    {
        RecorderOverlaySession? session = _recorderSession;
        if (session is null || !session.IsActive)
        {
            return Task.FromResult(BridgeResult.FailJson("NoSession", string.Empty, "pages.host.errors.NoSession"));
        }

        _dispatcher.Invoke(() =>
        {
            switch ((action ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "pause":
                    session.Pause();
                    break;
                case "resume":
                    session.Resume();
                    break;
                case "stop":
                    session.Stop();
                    break;
                default:
                    break;
            }
        });

        return Task.FromResult(BridgeResult.OkJson(new { action, ok = true }));
    }

    /// <summary>
    /// 取消当前会话（并删除半成品文件）。
    /// </summary>
    public Task<string> RecorderCancel()
    {
        RecorderOverlaySession? session = _recorderSession;
        if (session is null || !session.IsActive)
        {
            return Task.FromResult(BridgeResult.FailJson("NoSession", string.Empty, "pages.host.errors.NoSession"));
        }

        _dispatcher.Invoke(() => session.Cancel());
        return Task.FromResult(BridgeResult.OkJson(new { canceled = true }));
    }

    /// <summary>
    /// 取当前会话状态快照（页面挂载时对齐界面用）。
    /// </summary>
    /// <remarks>
    /// 与 <see cref="RecorderState"/> 的分工：那个是"页面初始化要的全部设备 + 默认值"，
    /// 这个只是"现在录到哪儿了"—— 页面重新挂载时用它对齐，不必重刷设备列表。
    /// 无会话时回 <c>idle</c> 的空快照（而不是报错）：页面挂载是常态操作。
    /// </remarks>
    public Task<string> RecorderStatePull()
    {
        RecorderOverlaySession? session = _recorderSession;
        if (session is null)
        {
            return Task.FromResult(BridgeResult.OkJson(new
            {
                active = false,
                phase = "idle",
                elapsedSeconds = 0L,
                regionWidth = 0,
                regionHeight = 0,
                displayIndex = -1,
                outputPath = (string?)null,
            }));
        }

        return Task.FromResult(BridgeResult.OkJson(new
        {
            active = session.IsActive,
            phase = RecorderPhaseName(session.Phase),
            elapsedSeconds = session.ElapsedSeconds,
            regionWidth = session.RegionWidth,
            regionHeight = session.RegionHeight,
            displayIndex = session.DisplayIndex,
            outputPath = session.OutputPath,
        }));
    }

    // ---------------------------------------------------------------------
    // 回推
    // ---------------------------------------------------------------------

    private void OnRecorderStateChanged(RecorderStateSnapshot snapshot)
        => PublishRecorder(HostMessageNames.RecorderState, new
        {
            active = snapshot.Active,
            phase = RecorderPhaseName(snapshot.Phase),
            elapsedSeconds = snapshot.ElapsedSeconds,
            regionWidth = snapshot.RegionWidth,
            regionHeight = snapshot.RegionHeight,
            displayIndex = snapshot.DisplayIndex,
            outputPath = snapshot.OutputPath,
        });

    private void OnRecorderFinished(RecorderResult result)
        => PublishRecorder(HostMessageNames.RecorderDone, new
        {
            canceled = result.Canceled,
            savedPath = result.SavedPath ?? string.Empty,
            error = result.Error,
            region = new
            {
                x = (int)Math.Round(result.Region.Left),
                y = (int)Math.Round(result.Region.Top),
                width = (int)Math.Round(result.Region.Width),
                height = (int)Math.Round(result.Region.Height),
            },
            displayIndex = result.DisplayIndex,
        });

    /// <summary>
    /// 把消息推给前端（可在任意线程调用）。
    /// </summary>
    private void PublishRecorder(string message, object payload)
        => _eventHub.Publish(message, payload);
}

/// <summary>
/// <c>RecorderStart</c> 的入参（25 项，camelCase）。
/// </summary>
/// <remarks>
/// 单独一个 DTO 而不是直接复用 <see cref="RecorderOptions"/>：
/// 桥接收的是**字符串 JSON**，字段名要与前端契约严格对上，
/// 用独立 DTO 可以让"改前端字段名"的破坏点集中在这一处。
/// </remarks>
internal sealed class RecorderStartRequest
{
    public string? SaveFilePath { get; init; }
    public string? LogFilePath { get; init; }
    public string? AudioInputDevice { get; init; }
    public string? AudioOutputDevice { get; init; }
    public bool IsFragmentedMp4Enabled { get; init; }
    public int Framerate { get; init; } = 60;
    public bool IsFixedFramerate { get; init; }
    public bool IsOutScreen1080P { get; init; }
    public int Bitrate { get; init; } = 5000;
    public bool IsAudioEnabled { get; init; } = true;
    public bool IsInputDeviceEnabled { get; init; }
    public bool IsOutputDeviceEnabled { get; init; } = true;
    public bool IsMouseClicksDetected { get; init; } = true;
    public bool IsLogEnabled { get; init; }
    public bool IsCaptureCam { get; init; }
    public int AnchorPoint { get; init; }
    public string? MouseLeftClickDetectionColor { get; init; }
    public string? MouseRightClickDetectionColor { get; init; }
    public float InputVolume { get; init; } = 1.0f;
    public float OutputVolume { get; init; } = 1.0f;

    public RecorderOptions ToOptions() => new(
        SaveFilePath: SaveFilePath ?? RecorderOptions.DefaultSavePath(),
        LogFilePath: string.IsNullOrWhiteSpace(LogFilePath) ? "./data/log/recorder.log" : LogFilePath,
        AudioInputDevice: NullIfEmpty(AudioInputDevice),
        AudioOutputDevice: NullIfEmpty(AudioOutputDevice),
        IsFragmentedMp4Enabled: IsFragmentedMp4Enabled,
        Framerate: Framerate,
        IsFixedFramerate: IsFixedFramerate,
        IsOutScreen1080P: IsOutScreen1080P,
        Bitrate: Bitrate,
        IsAudioEnabled: IsAudioEnabled,
        IsInputDeviceEnabled: IsInputDeviceEnabled,
        IsOutputDeviceEnabled: IsOutputDeviceEnabled,
        IsMouseClicksDetected: IsMouseClicksDetected,
        IsLogEnabled: IsLogEnabled,
        IsCaptureCam: IsCaptureCam,
        AnchorPoint: AnchorPoint,
        MouseLeftClickDetectionColor: NullIfEmpty(MouseLeftClickDetectionColor) ?? "#FFFFFF00",
        MouseRightClickDetectionColor: NullIfEmpty(MouseRightClickDetectionColor) ?? "#FFFFFF00",
        InputVolume: InputVolume,
        OutputVolume: OutputVolume);

    private static string? NullIfEmpty(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value;
}
