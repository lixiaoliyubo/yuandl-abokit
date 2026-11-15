// 【宿主桥接】Yuandl.DevTools/Bridge/media/NativeBridge.Recorder.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Yuandl.Services.Desktop.Recorder;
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

    /// <summary>
    /// 会话锁（保护单例的惰性创建，避免并发桥调用各建一个覆盖层）。
    /// </summary>
    private static readonly object RecorderSessionGate = new();

    /// <summary>
    /// 会话是否已挂事件（单例复用，避免重复推送）。
    /// </summary>
    private static bool _recorderSessionWired;

    /// <summary>
    /// 取（必要时创建）当前录屏会话。
    /// </summary>
    /// <param name="dispatcher">创建覆盖层窗口所用的 UI 线程调度器。</param>
    /// <returns>应用级唯一的录屏会话实例。</returns>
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
    /// <param name="minimized"><c>true</c> 最小化，<c>false</c> 还原。</param>
    private void MinimizeRecorderHostWindow(bool minimized) => _window.SetMinimized(minimized);

    // 状态探测

    /// <summary>
    /// 页面初始化：设备清单 + 默认值 + 当前会话状态。
    /// </summary>
    /// <remarks>
    /// 一次往返给齐页面要画的一切（与 <c>HomeCards</c> 同思路）。
    /// 设备枚举按需调用，无声卡/无摄像头的机器也不会让页面打不开。
    /// </remarks>
    /// <returns>含 <c>defaults</c>（25 项默认参数）、四类设备清单与当前会话 <c>active</c> / <c>phase</c> 的 JSON。</returns>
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
    /// <param name="phase">会话阶段枚举。</param>
    /// <returns><c>idle</c> / <c>selecting</c> / <c>starting</c> / <c>recording</c> / <c>paused</c> / <c>stopping</c>，其余一律 <c>stopped</c>。</returns>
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

    // 会话控制

    /// <summary>
    /// 开始一次录屏会话：最小化宿主 → 弹出每屏的选区覆盖层。
    /// </summary>
    /// <param name="optionsJson">JSON（25 项，键 camelCase，与 <c>RecorderState.defaults</c> 同名）。参数走 JSON 是因为桥接参数只支持字符串。</param>
    /// <remarks>
    /// 本方法**不等录制结束**，只负责把覆盖层弹出来。用户点"完成 / 取消"后宿主回推
    /// <see cref="HostMessageNames.RecorderDone"/>。
    /// </remarks>
    /// <returns>成功为 <c>{ started: true }</c>；参数非法（<c>InvalidOptions</c>）、缺保存路径（<c>NoSavePath</c>）、帧率或码率越界、已有会话在跑（<c>Busy</c>）时 <c>ok=false</c>。</returns>
    public Task<string> RecorderStart(string optionsJson)
    {
        RecorderStartRequest? request;
        try
        {
            request = BridgeJson.Deserialize<RecorderStartRequest>(optionsJson);
        }
        catch (JsonException)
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

    /// <summary>
    /// 在 UI 线程上等待会话走到收尾，异常只记诊断不向前端抛。
    /// </summary>
    /// <param name="session">要驱动的录屏会话。</param>
    /// <param name="options">已校验的录制参数。</param>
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
    /// <param name="action">取 <c>pause</c> / <c>resume</c> / <c>stop</c>。</param>
    /// <remarks>
    /// 合并成一个方法是因为三者都是"对当前会话发指令"，语义同类；
    /// 分开三个方法只会让前端多三处错字机会。
    /// </remarks>
    /// <returns>成功为 <c>{ action, ok: true }</c>（未识别的 action 也不报错）；无活动会话时 <c>ok=false</c>（<c>NoSession</c>）。</returns>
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
    /// <returns><c>{ canceled: true }</c>；无活动会话时 <c>ok=false</c>（<c>NoSession</c>）。</returns>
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
    /// <returns>含 active / phase / 已录秒数 / 选区尺寸 / 显示器序号 / 输出路径的 JSON；无会话时各字段为零值与 <c>idle</c>。</returns>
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

    // 回推

    /// <summary>
    /// 会话状态变化时推送 <c>recorder.state</c>。
    /// </summary>
    /// <param name="snapshot">变化后的会话快照。</param>
    private void OnRecorderStateChanged(RecorderStateSnapshot snapshot)
    {
        PublishRecorder(HostMessageNames.RecorderState, new
        {
            active = snapshot.Active,
            phase = RecorderPhaseName(snapshot.Phase),
            elapsedSeconds = snapshot.ElapsedSeconds,
            regionWidth = snapshot.RegionWidth,
            regionHeight = snapshot.RegionHeight,
            displayIndex = snapshot.DisplayIndex,
            outputPath = snapshot.OutputPath,
        });

        // 灵动岛「屏幕录制」场景：状态每秒推一次，转发给岛管理器（失败静默）
        try
        {
            Yuandl.Services.Desktop.DynamicIsland.DynamicIslandManager.Current.UpdateRecord(
                new Yuandl.Services.Desktop.DynamicIsland.IslandRecordInfo(
                    snapshot.Active,
                    FormatRecorderElapsed(snapshot.ElapsedSeconds),
                    $"{snapshot.RegionWidth} × {snapshot.RegionHeight} · MP4"));
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[灵动岛] 录制状态转发失败（已忽略）：{ex.Message}");
        }
    }

    /// <summary>
    /// 秒数转 <c>mm:ss</c>（岛内显示口径）。
    /// </summary>
    /// <param name="seconds">已录秒数。</param>
    /// <returns><c>mm:ss</c> 文本。</returns>
    private static string FormatRecorderElapsed(long seconds) =>
        $"{Math.Max(0, seconds) / 60:D2}:{Math.Max(0, seconds) % 60:D2}";

    /// <summary>
    /// 灵动岛「停止」按钮：停止当前录制（无活动会话时静默忽略）。
    /// </summary>
    /// <remarks>
    /// 🔴 必须在 UI 线程调用（由 <see cref="App"/> 的订阅方保证）；
    /// 会话单例是 static 字段，直接复用 <see cref="RecorderControl"/> 的同一份状态。
    /// </remarks>
    internal static void StopRecordingFromIsland()
    {
        RecorderOverlaySession? session = _recorderSession;
        if (session is not null && session.IsActive)
        {
            session.Stop();
        }
    }

    /// <summary>
    /// 灵动岛「开始录制」按钮：用默认参数直接发起一次录屏会话（弹出选区覆盖层让用户框选）。
    /// </summary>
    /// <remarks>
    /// 🔴 岛是快捷操作工具（2026-11-15 用户定），录制入口不再跳主窗口的录制页，
    /// 而是按 <c>RecorderState.defaults</c> 同款默认参数直接走 <c>RecorderStart</c> 的
    /// 同一条启动链（会话单例 / 事件挂接 / UI 线程约束完全一致）。
    /// 必须在 UI 线程调用（由 <see cref="App"/> 的订阅方保证）。
    /// </remarks>
    internal void StartRecordingFromIsland()
    {
        try
        {
            RecorderOverlaySession? existing = _recorderSession;
            if (existing is { IsActive: true })
            {
                return; // 已有会话在跑：静默忽略（岛此时显示的是「停止」按钮，正常点不到这里）
            }

            RecorderOverlaySession session = GetOrCreateRecorderSession(_dispatcher);
            if (!_recorderSessionWired)
            {
                session.StateChanged += OnRecorderStateChanged;
                session.Finished += OnRecorderFinished;
                _recorderSessionWired = true;
            }

            RecorderOptions options = new RecorderStartRequest().ToOptions();
            _ = _dispatcher.InvokeAsync(() => _ = AwaitRecorderSessionAsync(session, options));
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[灵动岛] 开始录制失败（已忽略）：{ex.Message}");
        }
    }

    /// <summary>
    /// 会话收尾时推送 <c>recorder.done</c>（成品路径或失败原文）。
    /// </summary>
    /// <param name="result">收尾结果。</param>
    private void OnRecorderFinished(RecorderResult result)
    {
        PublishRecorder(HostMessageNames.RecorderDone, new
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
    }

    /// <summary>
    /// 把消息推给前端（可在任意线程调用）。
    /// </summary>
    /// <param name="message">消息名（见 <see cref="HostMessageNames"/>）。</param>
    /// <param name="payload">要序列化的载荷对象。</param>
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
    /// <summary>
    /// 录像保存路径（必填）。
    /// </summary>
    public string? SaveFilePath { get; init; }

    /// <summary>
    /// 录屏日志文件路径；空则用 <c>./data/log/recorder.log</c>。
    /// </summary>
    public string? LogFilePath { get; init; }

    /// <summary>
    /// 麦克风设备名；空表示不采集输入音轨。
    /// </summary>
    public string? AudioInputDevice { get; init; }

    /// <summary>
    /// 扬声器设备名；空表示不采集输出音轨。
    /// </summary>
    public string? AudioOutputDevice { get; init; }

    /// <summary>
    /// 是否启用分片 MP4（每片独立可播）。
    /// </summary>
    public bool IsFragmentedMp4Enabled { get; init; }

    /// <summary>
    /// 目标帧率，取值 1–240，默认 60。
    /// </summary>
    public int Framerate { get; init; } = 60;

    /// <summary>
    /// 是否固定帧率（掉帧时补重复帧而非降帧）。
    /// </summary>
    public bool IsFixedFramerate { get; init; }

    /// <summary>
    /// 是否强制按 1080P 输出（忽略实际选区尺寸）。
    /// </summary>
    public bool IsOutScreen1080P { get; init; }

    /// <summary>
    /// 视频码率（kbps），取值 100–200000，默认 5000。
    /// </summary>
    public int Bitrate { get; init; } = 5000;

    /// <summary>
    /// 是否录制音频总开关。
    /// </summary>
    public bool IsAudioEnabled { get; init; } = true;

    /// <summary>
    /// 是否采集麦克风音轨。
    /// </summary>
    public bool IsInputDeviceEnabled { get; init; }

    /// <summary>
    /// 是否采集扬声器音轨。
    /// </summary>
    public bool IsOutputDeviceEnabled { get; init; } = true;

    /// <summary>
    /// 是否在画面中高亮鼠标点击。
    /// </summary>
    public bool IsMouseClicksDetected { get; init; } = true;

    /// <summary>
    /// 是否写诊断日志。
    /// </summary>
    public bool IsLogEnabled { get; init; }

    /// <summary>
    /// 是否叠加摄像头画面。
    /// </summary>
    public bool IsCaptureCam { get; init; }

    /// <summary>
    /// 摄像头画面锚点（0 为左上，顺时针递增）。
    /// </summary>
    public int AnchorPoint { get; init; }

    /// <summary>
    /// 左键点击高亮色（<c>#AARRGGBB</c>），默认黄色。
    /// </summary>
    public string? MouseLeftClickDetectionColor { get; init; }

    /// <summary>
    /// 右键点击高亮色（<c>#AARRGGBB</c>），默认黄色。
    /// </summary>
    public string? MouseRightClickDetectionColor { get; init; }

    /// <summary>
    /// 输入音量增益（0.0–1.0），默认 1.0。
    /// </summary>
    public float InputVolume { get; init; } = 1.0f;

    /// <summary>
    /// 输出音量增益（0.0–1.0），默认 1.0。
    /// </summary>
    public float OutputVolume { get; init; } = 1.0f;

    /// <summary>
    /// 转成服务层参数：空路径与空设备名在此统一补默认值。
    /// </summary>
    /// <returns>可交给 <c>RecorderOverlaySession.BeginAsync</c> 的不可变参数对象。</returns>
    public RecorderOptions ToOptions()
    {
        string savePath = SaveFilePath ?? RecorderOptions.DefaultSavePath();

        // 🔴 页面挂载时把默认路径填进表单后就不再变：同一页面连续录两场，
        //    第二场会撞上第一场的成品文件（实测报 fileExists）。
        //    默认临时目录里的路径视为"自动生成名"——开录时按当前时刻重新生成；
        //    用户自选的路径保留旧版行为（文件已存在就中止，见 Start 的存在性检查）。
        string defaultDir = System.IO.Path.GetDirectoryName(RecorderOptions.DefaultSavePath()) ?? string.Empty;
        for (int attempt = 0; attempt < 5 && File.Exists(savePath); attempt++)
        {
            if (!string.Equals(System.IO.Path.GetDirectoryName(savePath), defaultDir, StringComparison.OrdinalIgnoreCase))
            {
                break; // 用户自选路径：不静默改名，让存在性检查报给前端
            }

            savePath = RecorderOptions.DefaultSavePath();
        }

        return new(
            SaveFilePath: savePath,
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
    }

    /// <summary>
    /// 空白字符串归一为 <c>null</c>，供可选字段去空判定。
    /// </summary>
    /// <param name="value">原始字符串。</param>
    /// <returns>去掉空白后为空的返回 <c>null</c>，否则原样返回。</returns>
    private static string? NullIfEmpty(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value;
}
