// 【模块】Yuandl.Services.Desktop/Recorder/RecorderOverlaySession.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Yuandl.Platform.Interop;
using Yuandl.Services.Desktop.Views;

namespace Yuandl.Services.Desktop.Recorder;

/// <summary>
/// 录屏会话编排 —— 把「多屏覆盖层 + 选区 + 录制引擎」串成一次完整交互。
/// </summary>
/// <remarks>
/// <para>
/// 对应旧 <c>RecorderExtension.CutOverlayOnEveryScreen</c> +
/// <c>RecorderWindow.CreateRecording</c> 的**编排部分**（引擎部分在 <see cref="RecorderSession"/>）。
/// </para>
/// <para>
/// <b>为什么拆成两层</b>：<see cref="RecorderSession"/> 只管引擎（可脱离窗口单测），
/// 本类只管窗口与用户交互 —— "录制中"这件事不与某个窗口的存活绑死。
/// </para>
/// <para>
/// <b>多屏协同</b>：给每个显示器建一个 <see cref="RecorderOverlayWindow"/>，全部 Show。
/// 第一个开始拖拽的窗口通过 <see cref="RecorderOverlayWindow.OwnershipTaken"/> 拿到
/// "工具条归属"，其余窗口随即隐藏工具条（"先按下者赢"）。
/// </para>
/// <para>
/// ⚠️ 会话是**应用级**的：同一时刻只允许一个会话（覆盖层独占屏幕）。页面卸载不影响录制。
/// </para>
/// </remarks>
internal sealed class RecorderOverlaySession
{
    private readonly Dispatcher _dispatcher;

    /// <summary>
    /// 把宿主主窗口最小化 / 还原。
    /// </summary>
    /// <remarks>
    /// 🔴 会话是**应用级单例**，但"该最小化哪个窗口"取决于**谁发起**本次会话
    /// （多窗口下每个窗口各有一份 <c>IShellWindowActions</c>）。
    /// 因此这个动作像 GIF / 截图那样**每次 <see cref="BeginAsync"/> 传进来**，
    /// 而不是构造时注入 —— 否则单例只能绑死第一个窗口。
    /// </remarks>
    private Action<bool>? _setHostWindowMinimized;

    private readonly List<RecorderOverlayWindow> _overlays = [];
    private readonly RecorderSession _engine;

    private RecorderOptions? _options;

    /// <summary>
    /// 录制期常驻的那块屏（工具条留着；其余屏窗口关闭）。
    /// </summary>
    /// <remarks>
    /// 🔴 与原版一致：点「开始」后**不关**获胜屏的窗口，只把它切成透明常驻形态，
    /// 工具条因此一直在，用户可随时暂停/继续/完成（2026-11-15 用户反馈：
    /// 之前一开录就把覆盖层全关了，工具条再也点不到）。
    /// </remarks>
    private RecorderOverlayWindow? _recordingOverlay;

    /// <summary>
    /// 「完成」后是否用资源管理器打开成品所在目录（原版 <c>ProcessHelper.RunWithElevation(explorer)</c> 行为）。
    /// </summary>
    private bool _revealOnFinish;

    /// <summary>
    /// 「另存为」选定的目标路径（非空表示收尾时要复制一份过去）。
    /// </summary>
    private string? _saveAsPath;

    /// <summary>
    /// 是否已经走过收尾（避免重复关窗 / 重复回推）。
    /// </summary>
    private bool _finished;

    /// <summary>
    /// 本会话当前是否正处于「抑制灵动岛」状态（本地镜像）。
    /// </summary>
    /// <remarks>
    /// 🔴 管理器的 <c>SetCaptureSuppressed</c> 是**计数**语义，重复调用 <c>true</c> 会累加；
    /// 本会话每次阶段变化都会走 <see cref="SetPhase"/>，必须靠这个镜像保证
    /// 整个会话只 +1 一次、收尾只 -1 一次（2026-11-15 用户反馈"录屏后岛不回来"）。
    /// </remarks>
    private bool _captureSuppressed;

    /// <summary>
    /// 当前是否有活跃会话。
    /// </summary>
    public bool IsActive { get; private set; }

    /// <summary>
    /// 当前阶段（透传引擎；选区阶段是引擎尚未介入的 <c>Selecting</c>）。
    /// </summary>
    public RecorderPhase Phase { get; private set; } = RecorderPhase.Idle;

    /// <summary>
    /// 选区阶段的实际显示器序号（引擎启动前就要能报出来）。
    /// </summary>
    private int _displayIndex = -1;

    private Rect _region = Rect.Empty;

    /// <summary>
    /// 已进行秒数（含暂停）—— 供 <c>RecorderStatePull</c> 读。
    /// </summary>
    public long ElapsedSeconds => _elapsed.ElapsedMilliseconds / 1000;

    /// <summary>
    /// 当前选区宽（物理像素）。
    /// </summary>
    public int RegionWidth => (int)Math.Round(_region.Width);

    /// <summary>
    /// 当前选区高（物理像素）。
    /// </summary>
    public int RegionHeight => (int)Math.Round(_region.Height);

    /// <summary>
    /// 目标显示器序号；未选定为 -1。
    /// </summary>
    public int DisplayIndex => _displayIndex;

    /// <summary>
    /// 输出文件路径（就是用户配的保存路径）。
    /// </summary>
    public string? OutputPath => _options?.SaveFilePath;

    internal RecorderOverlaySession(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _engine = new RecorderSession(OnEnginePhaseChanged);

        // 引擎终态（自然结束 / 失败）→ 会话收尾。与覆盖层上的"取消"是两条路，
        // 但都汇到 Finish（幂等，只会生效一次）。
        _engine.Completed += result => Finish(result);
        _engine.Failed += result => Finish(result);
    }

    /// <summary>
    /// 过程状态变化（供桥接层转成 <c>recorder.state</c> 回推）。
    /// </summary>
    public event Action<RecorderStateSnapshot>? StateChanged;

    /// <summary>
    /// 会话终态（完成 / 取消 / 失败）。
    /// </summary>
    public event Action<RecorderResult>? Finished;

    /// <summary>
    /// 开始一次会话：最小化宿主 → 等 200ms → 每屏弹覆盖层。
    /// </summary>
    /// <param name="options">25 项录制配置。</param>
    /// <param name="setHostWindowMinimized">最小化 / 还原**发起本次会话**的宿主窗口（应用级单例没法自己知道是哪个窗口）。</param>
    /// <remarks>
    /// 必须在 UI 线程调用。
    /// </remarks>
    public async Task BeginAsync(RecorderOptions options, Action<bool> setHostWindowMinimized)
    {
        if (IsActive)
        {
            return;
        }

        IsActive = true;
        _finished = false;
        _options = options;
        _setHostWindowMinimized = setHostWindowMinimized;
        _recordingOverlay = null;
        _revealOnFinish = false;
        _saveAsPath = null;
        _elapsed.Reset();
        SetPhase(RecorderPhase.Selecting);

        // 旧 OnStartRecording：先最小化主窗（避免挡住选区），再延时让最小化动画走完
        _setHostWindowMinimized(true);
        await Task.Delay(200).ConfigureAwait(true);

        ShowOverlays();
    }

    private void ShowOverlays()
    {
        IReadOnlyList<RecordingDisplay> displays = RecorderDevices.Displays();

        if (displays.Count == 0)
        {
            // 拿不到显示器列表（几乎不可能）：退化成"整屏"一个覆盖层；名称是数据，前端只按索引显示
            CreateOverlay(new RecordingDisplay(0, string.Empty, string.Empty), new Rect(
                0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight));
        }
        else
        {
            foreach (RecordingDisplay display in displays)
            {
                CreateOverlay(display, DisplayPhysicalBounds(display.Index));
            }
        }

        // 每个覆盖层的窗口矩形都填一遍（吸附用），必须在 Show 之后（窗口才有 HWND 归属信息）
        foreach (RecorderOverlayWindow overlay in _overlays)
        {
            overlay.RefreshWindowRects();
        }
    }

    /// <summary>
    /// 取某个显示器的物理边界（虚拟桌面坐标系）。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>不能用 <c>SystemParameters.WorkArea</c> / <c>PrimaryScreenWidth</c></b>：
    /// 那些是**主屏**的 DIP 尺寸，多屏下会把所有覆盖层摞在主屏上。
    /// 这里用既有的 <see cref="MonitorLayout.GetAll"/>（<c>EnumDisplayMonitors</c> 包装）拿真实物理矩形。
    /// </remarks>
    /// <param name="displayIndex">显示器序号（<see cref="RecorderDevices.Displays"/> 的 <c>Index</c>）。</param>
    /// <returns>该显示器的物理矩形（虚拟桌面坐标，单位像素）；序号越界时退化为主屏 DIP 尺寸。</returns>
    private static Rect DisplayPhysicalBounds(int displayIndex)
    {
        IReadOnlyList<ScreenRect> bounds = MonitorLayout.GetAll();
        if (displayIndex >= 0 && displayIndex < bounds.Count)
        {
            ScreenRect r = bounds[displayIndex];
            return new Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
        }

        return new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
    }

    /// <summary>
    /// 为一个显示器创建选区覆盖层并挂上交互事件。
    /// </summary>
    /// <param name="display">该覆盖层对应的显示器（用其 <c>Index</c> 作为屏号）。</param>
    /// <param name="physicalBounds">覆盖层要铺满的物理矩形（虚拟桌面坐标，单位像素）。</param>
    private void CreateOverlay(RecordingDisplay display, Rect physicalBounds)
    {
        var overlay = new RecorderOverlayWindow
        {
            TargetPhysicalRect = physicalBounds,
        };

        overlay.SetScreenIndex(display.Index);
        overlay.OwnershipTaken += OnOwnershipTaken;
        overlay.StartRequested += OnStartRequested;
        overlay.Canceled += OnCanceled;
        overlay.PauseRequested += () => _engine.Pause();
        overlay.ResumeRequested += () => _engine.Resume();
        overlay.FinishRequested += OnFinishRequested;
        overlay.SaveAsRequested += OnSaveAsRequested;
        overlay.AudioToggled += OnAudioToggled;
        overlay.CameraToggled += OnCameraToggled;

        if (_options is not null)
        {
            overlay.SetMediaState(_options.IsAudioEnabled, _options.IsCaptureCam);
        }

        overlay.Show();
        _overlays.Add(overlay);
    }

    /// <summary>
    /// 某块屏开始拖拽：工具条只留在该屏，其余屏收起。
    /// </summary>
    /// <param name="screenIndex">发起拖拽的屏号（首个拖拽者赢）。</param>
    private void OnOwnershipTaken(int screenIndex)
    {
        _displayIndex = screenIndex;

        // 只有一个屏显示工具条：首个拖拽的屏赢
        foreach (RecorderOverlayWindow overlay in _overlays)
        {
            overlay.BecomeOwner(screenIndex, overlay.ScreenIndex == screenIndex);
        }
    }

    /// <summary>
    /// 覆盖层请求开始录制：保留获胜屏（切成透明常驻）、关掉其余屏，按选区启动引擎。
    /// </summary>
    /// <param name="screenIndex">选区所在屏号（回推前端用）。</param>
    /// <param name="physicalRegion">选中的物理像素区域；宽或高不足 1 时忽略本次请求。</param>
    private void OnStartRequested(int screenIndex, Rect physicalRegion)
    {
        if (_options is null || physicalRegion.IsEmpty
            || physicalRegion.Width < 1 || physicalRegion.Height < 1)
        {
            return;
        }

        _displayIndex = screenIndex;
        _region = physicalRegion;

        // 🔴 只留获胜屏（它切成透明常驻形态，工具条继续在线），其余屏的遮罩必须立刻收掉，
        //    否则别的屏还压着一层黑 —— 这是原版 CloseAllCutOverlays(ScreenIndex) 的等价物。
        _recordingOverlay = _overlays.FirstOrDefault(o => o.ScreenIndex == screenIndex);
        foreach (RecorderOverlayWindow overlay in _overlays.ToList())
        {
            if (ReferenceEquals(overlay, _recordingOverlay))
            {
                continue;
            }

            CloseOverlay(overlay);
        }

        _recordingOverlay?.SetPhase(RecorderPhase.Starting);

        try
        {
            string? camera = _options.IsCaptureCam ? RecorderDevices.Cameras().FirstOrDefault()?.DeviceName : null;
            _engine.Start(_options, physicalRegion, screenIndex, camera);
        }
        catch (Exception ex)
        {
            AppLog.Info($"[录屏] 启动失败：{ex}");
            Finish(new RecorderResult(null, Canceled: false, Error: ex.Message, physicalRegion, screenIndex));
        }
    }

    /// <summary>
    /// 「完成」：结束录制，并把成品所在目录用资源管理器打开（原版行为）。
    /// </summary>
    private void OnFinishRequested()
    {
        _revealOnFinish = true;
        _engine.Stop();
    }

    /// <summary>
    /// 「另存为」：暂停 → 弹保存对话框 → 选好就结束录制并在收尾时把成品复制过去。
    /// </summary>
    /// <remarks>
    /// 对应原版工具条上的「保存」按钮（<c>RecorderButtonTypeEnum.Save</c>）：
    /// 暂停录制、<see cref="Microsoft.Win32.SaveFileDialog"/> 选路径、<c>Stop()</c>、
    /// 等收尾完成后 <see cref="File.Copy(string,string,bool)"/>。
    /// 原版是 <c>Task.Delay(2000)</c> 硬等，这里改成在 <see cref="Finish"/> 里做复制（稳妥得多）。
    /// </remarks>
    private void OnSaveAsRequested()
    {
        if (_options is null || !_engine.IsActive)
        {
            return;
        }

        string suggested = Path.GetFileName(_options.SaveFilePath);
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "另存为",
            FileName = string.IsNullOrEmpty(suggested) ? "recording.mp4" : suggested,
            DefaultExt = ".mp4",
            Filter = "Video files (*.mp4;*.avi)|*.mp4;*.avi|All files (*.*)|*.*",
            FilterIndex = 1,
            RestoreDirectory = true,
        };

        bool wasRecording = Phase == RecorderPhase.Recording;
        _engine.Pause();

        // 🔴 必须把覆盖层当 owner：覆盖层是 Topmost，无主对话框会被压在下面点不到
        Window? owner = _recordingOverlay;
        bool? confirmed = owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
        if (confirmed != true)
        {
            if (wasRecording)
            {
                _engine.Resume();
            }

            return;
        }

        _saveAsPath = dialog.FileName;
        _revealOnFinish = true;
        _engine.Stop();
    }

    /// <summary>
    /// 录音开关：只改**尚未开始**的会话选项（引擎一旦跑起来这些字段就固化了）。
    /// </summary>
    /// <param name="enabled">切换后是否录制声音。</param>
    private void OnAudioToggled(bool enabled)
    {
        if (_options is null || Phase != RecorderPhase.Selecting)
        {
            return;
        }

        _options = _options with { IsAudioEnabled = enabled };
        SyncMediaState();
    }

    /// <summary>
    /// 摄像头开关：同上，只在选区阶段生效。
    /// </summary>
    /// <param name="enabled">切换后是否叠加摄像头画面。</param>
    private void OnCameraToggled(bool enabled)
    {
        if (_options is null || Phase != RecorderPhase.Selecting)
        {
            return;
        }

        _options = _options with { IsCaptureCam = enabled };
        SyncMediaState();
    }

    /// <summary>
    /// 把「录音 / 摄像头」两个开关的当前状态同步给所有覆盖层（多屏时保持一致）。
    /// </summary>
    private void SyncMediaState()
    {
        if (_options is null)
        {
            return;
        }

        foreach (RecorderOverlayWindow overlay in _overlays)
        {
            overlay.SetMediaState(_options.IsAudioEnabled, _options.IsCaptureCam);
        }
    }

    private void OnCanceled()
    {
        _engine.Cancel();
        Finish(RecorderResult.CanceledResult(_region, _displayIndex));
    }

    /// <summary>
    /// 引擎阶段变化：同步到会话与各覆盖层并广播状态（已在 UI 线程）。
    /// </summary>
    /// <param name="phase">引擎上报的新阶段。</param>
    /// <param name="message">引擎附带的说明文本，只记日志（界面文案归前端词条）。</param>
    private void OnEnginePhaseChanged(RecorderPhase phase, string message)
    {
        // 引擎阶段回推在 UI 线程（RecorderSession 已投递），这里只做映射与广播
        SetPhase(phase);
        AppLog.Info($"[录屏] {phase}：{message}");
    }

    /// <summary>
    /// 设置会话阶段：写回属性、下发给各覆盖层并广播状态。
    /// </summary>
    /// <param name="phase">要切换到的新阶段。</param>
    /// <remarks>
    /// 🔴 选区/录制期间要抑制灵动岛（2026-11-15 用户反馈）：岛悬浮在屏幕顶部中央，
    /// 会盖住选区下方弹出的悬浮工具条，也会被录进画面 —— 全程隐藏，会话结束（Idle）还原。
    /// 🔴 **只在"是否抑制"发生跃迁时调用一次**（<see cref="_captureSuppressed"/> 本地镜像）：
    /// 管理器那边是**计数**语义（为嵌套会话设计），而本会话每次阶段变化都会走这里
    /// （Selecting→Starting→Recording→Paused→Stopping…），原来每调一次就 +1、收尾只 -1，
    /// 计数永远归不了零 —— 表现就是"录屏结束后岛再也不回来"（2026-11-15 用户反馈）。
    /// </remarks>
    private void SetPhase(RecorderPhase phase)
    {
        Phase = phase;

        bool suppressCapture = phase != RecorderPhase.Idle;
        if (suppressCapture != _captureSuppressed)
        {
            _captureSuppressed = suppressCapture;
            TrySetIslandSuppressed(suppressCapture);
        }

        // 秒表只在真正录制时走（暂停/收尾期间不计时，与原版计时器同一口径）
        if (phase == RecorderPhase.Recording)
        {
            if (!_elapsed.IsRunning)
            {
                _elapsed.Start();
            }
        }
        else
        {
            _elapsed.Stop();
        }

        foreach (RecorderOverlayWindow overlay in _overlays)
        {
            overlay.SetPhase(phase);
        }

        RaiseState();
    }

    /// <summary>
    /// 抑制 / 还原灵动岛（异常只记日志）。
    /// </summary>
    /// <param name="suppressed"><see langword="true"/> 抑制（藏岛）；<see langword="false"/> 还原。</param>
    /// <remarks>
    /// 🔴 管理器内部是"计数 + 切 UI 线程"的实现，本身不向外抛异常；
    /// 这里再兜一层，保证即使岛联动出问题也不会打断录制阶段同步（工具条依赖它）。
    /// </remarks>
    private static void TrySetIslandSuppressed(bool suppressed)
    {
        try
        {
            DynamicIsland.DynamicIslandManager.Current.SetCaptureSuppressed(suppressed);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[录屏] 灵动岛联动失败（已忽略）：{ex.Message}");
        }
    }

    /// <summary>
    /// 把当前状态快照广播出去。
    /// </summary>
    public void RaiseState()    {
        StateChanged?.Invoke(new RecorderStateSnapshot(
            Active: IsActive,
            Phase: Phase,
            ElapsedSeconds: ElapsedSeconds,
            RegionWidth: RegionWidth,
            RegionHeight: RegionHeight,
            DisplayIndex: _displayIndex,
            OutputPath: OutputPath));
    }

    private readonly System.Diagnostics.Stopwatch _elapsed = new();

    /// <summary>
    /// 关掉一个覆盖层并从集合里摘掉。
    /// </summary>
    /// <param name="overlay">要关闭的覆盖层窗口。</param>
    private void CloseOverlay(RecorderOverlayWindow overlay)
    {
        try
        {
            overlay.Close();
        }
        catch (Exception ex)
        {
            AppLog.Info($"[录屏] 关闭覆盖层异常：{ex.Message}");
        }

        _overlays.Remove(overlay);
        if (ReferenceEquals(_recordingOverlay, overlay))
        {
            _recordingOverlay = null;
        }
    }

    /// <summary>
    /// 关掉全部覆盖层。
    /// </summary>
    private void CloseOverlays()
    {
        // 复制一份再遍历：Close 会触发 Unloaded 等回调，可能在遍历中改集合
        foreach (RecorderOverlayWindow overlay in _overlays.ToList())
        {
            CloseOverlay(overlay);
        }

        _overlays.Clear();
        _recordingOverlay = null;
    }

    // 会话控制（桥接层按 action 分派到这里；全部须在 UI 线程调用）

    /// <summary>
    /// 暂停录制（选区阶段调用无效果）。
    /// </summary>
    public void Pause() => _engine.Pause();

    /// <summary>
    /// 恢复录制。
    /// </summary>
    public void Resume() => _engine.Resume();

    /// <summary>
    /// 结束录制并落盘（引擎收尾完成后经 <c>Completed</c> → <see cref="Finish"/>）。
    /// </summary>
    public void Stop() => _engine.Stop();

    /// <summary>
    /// 取消会话：掐掉引擎（删半成品文件）+ 收掉覆盖层 + 广播终态。
    /// </summary>
    /// <remarks>
    /// 与 <see cref="Stop"/> 的区别：Stop 是"正常结束、保留产物"，
    /// Cancel 是"用户反悔、不留文件"。两者都走 <see cref="Finish"/>，
    /// 后者幂等，故 Cancel 后引擎若再回 <c>Completed</c> 也不会重复广播。
    /// </remarks>
    public void Cancel()
    {
        try
        {
            _engine.Cancel();
        }
        catch (Exception ex)
        {
            AppLog.Info($"[录屏] 取消失败：{ex.Message}");
        }

        Finish(RecorderResult.CanceledResult(_region, _displayIndex));
    }

    /// <summary>
    /// 会话收尾回调（由桥接层挂上引擎事件后转到这里）。
    /// </summary>
    /// <param name="result">引擎收尾结果：输出文件路径、是否取消、失败原因、选区与屏号。</param>
    internal void NotifyEngineFinished(RecorderResult result) => Finish(result);

    /// <summary>
    /// 会话收尾（幂等）：收覆盖层、还原主窗、回到空闲阶段并广播终态。
    /// </summary>
    /// <param name="result">要回推前端的终态结果。</param>
    private void Finish(RecorderResult result)
    {
        // 🔴 收尾要动 WPF 窗口（关覆盖层 / 还原主窗 / 弹资源管理器），
        //    而引擎的「录制完成」回调来自采集线程 —— 必须先切回 UI 线程，
        //    否则跨线程 Close() 会抛 InvalidOperationException，界面表现为「点完成没反应」。
        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(() => Finish(result));
            return;
        }

        if (_finished)
        {
            return;
        }

        _finished = true;

        // 🔴 收尾的每一步都可能抛（关窗、还原主窗、岛抑制、广播）；
        //    终态广播必须无条件执行 —— 否则前端永远等不到 recorder.done，
        //    界面停在「正在保存」，用户看到的就是「点完成没反应」。
        try
        {
            CloseOverlays();
        }
        catch (Exception ex)
        {
            AppLog.Info($"[录屏] 关闭覆盖层异常：{ex.Message}");
        }

        try
        {
            _setHostWindowMinimized?.Invoke(false);
        }
        catch (Exception ex)
        {
            AppLog.Info($"[录屏] 还原主窗口异常：{ex.Message}");
        }

        IsActive = false;
        Phase = RecorderPhase.Idle;

        // 🔴 只在本会话真的抑制过时才减计数（镜像开关），避免重复调用把计数打负或漏减
        if (_captureSuppressed)
        {
            _captureSuppressed = false;
            TrySetIslandSuppressed(false);
        }

        _region = Rect.Empty;
        _elapsed.Reset();

        // 只有真正录成（有成品、没取消、没报错）才谈"另存为 / 打开目录"
        bool hasOutput = !result.Canceled && string.IsNullOrEmpty(result.Error)
            && !string.IsNullOrEmpty(result.SavedPath) && File.Exists(result.SavedPath);

        if (hasOutput && !string.IsNullOrEmpty(_saveAsPath))
        {
            string? copied = TryCopyTo(result.SavedPath!, _saveAsPath!);
            if (copied is not null)
            {
                result = result with { SavedPath = copied };
            }
        }

        if (hasOutput && _revealOnFinish)
        {
            RevealInExplorer(result.SavedPath!);
        }

        _saveAsPath = null;
        _revealOnFinish = false;

        // 先广播"回到空闲"，再广播终态：前端据此关掉录制中面板。
        try
        {
            RaiseState();
        }
        catch (Exception ex)
        {
            AppLog.Info($"[录屏] 广播空闲状态异常：{ex.Message}");
        }

        try
        {
            Finished?.Invoke(result);
        }
        catch (Exception ex)
        {
            AppLog.Info($"[录屏] 广播终态异常：{ex.Message}");
        }
    }

    /// <summary>
    /// 把成品复制到「另存为」选定的路径。
    /// </summary>
    /// <param name="source">引擎写出的临时成品路径。</param>
    /// <param name="target">用户选定的目标路径（已存在则覆盖）。</param>
    /// <returns>复制成功时返回目标路径；失败返回 <see langword="null"/>（此时仍保留临时成品，不丢数据）。</returns>
    private static string? TryCopyTo(string source, string target)
    {
        try
        {
            string? dir = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            // 源与目标相同时不该复制（用户就把路径选成原文件）
            if (string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
            {
                return target;
            }

            File.Copy(source, target, overwrite: true);
            AppLog.Info($"[录屏] 另存为 → {target}");
            return target;
        }
        catch (Exception ex)
        {
            AppLog.Info($"[录屏] 另存为失败（{target}）：{ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 在资源管理器中选中成品文件（原版「完成」后打开目录的行为）。
    /// </summary>
    /// <param name="path">成品文件绝对路径。</param>
    private static void RevealInExplorer(string path)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                "explorer.exe",
                $"/select,\"{path}\"")
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            AppLog.Info($"[录屏] 打开所在目录失败：{ex.Message}");
        }
    }
}

/// <summary>
/// 回推给前端的录屏状态快照。
/// </summary>
/// <param name="Active">是否有活跃会话。</param>
/// <param name="Phase">阶段。</param>
/// <param name="ElapsedSeconds">已进行秒数。</param>
/// <param name="RegionWidth">录制区域宽（物理像素）。</param>
/// <param name="RegionHeight">录制区域高（物理像素）。</param>
/// <param name="DisplayIndex">目标显示器序号；未选定为 -1。</param>
/// <param name="OutputPath">输出文件路径。</param>
internal sealed record RecorderStateSnapshot(
    bool Active,
    RecorderPhase Phase,
    long ElapsedSeconds,
    int RegionWidth,
    int RegionHeight,
    int DisplayIndex,
    string? OutputPath);
