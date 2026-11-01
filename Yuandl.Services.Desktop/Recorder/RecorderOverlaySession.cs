// 【模块】Yuandl.Services.Desktop/Recorder/RecorderOverlaySession.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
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
    /// 是否已经走过收尾（避免重复关窗 / 重复回推）。
    /// </summary>
    private bool _finished;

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
        overlay.FinishRequested += () => _engine.Stop();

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
    /// 覆盖层请求开始录制：收掉遮罩、按选区启动引擎；选区为空或参数缺失时不动作。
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

        // 收掉所有覆盖层（录制时不该有遮罩挡着画面）
        CloseOverlays();

        // 录制期间主窗保持最小化（还原由 Finished 统一处理）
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
    private void SetPhase(RecorderPhase phase)
    {
        Phase = phase;

        foreach (RecorderOverlayWindow overlay in _overlays)
        {
            overlay.SetPhase(phase);
        }

        RaiseState();
    }

    /// <summary>
    /// 把当前状态快照广播出去。
    /// </summary>
    public void RaiseState()
    {
        StateChanged?.Invoke(new RecorderStateSnapshot(
            Active: IsActive,
            Phase: Phase,
            ElapsedSeconds: ElapsedSeconds,
            RegionWidth: RegionWidth,
            RegionHeight: RegionHeight,
            DisplayIndex: _displayIndex,
            OutputPath: OutputPath));
    }

    private readonly System.Diagnostics.Stopwatch _elapsed = System.Diagnostics.Stopwatch.StartNew();

    private void CloseOverlays()
    {
        // 复制一份再遍历：Close 会触发 Unloaded 等回调，可能在遍历中改集合
        foreach (RecorderOverlayWindow overlay in _overlays.ToList())
        {
            try
            {
                overlay.Close();
            }
            catch (Exception ex)
            {
                AppLog.Info($"[录屏] 关闭覆盖层异常：{ex.Message}");
            }
        }

        _overlays.Clear();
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
        if (_finished)
        {
            return;
        }

        _finished = true;

        CloseOverlays();
        _setHostWindowMinimized?.Invoke(false);
        IsActive = false;

        // 引擎可能还在 Stopping（异步收尾）—— 终态一律记为 Idle，并清空选区，
        // 否则下一次会话的 elapsed/region 会带着上一次的残值。
        Phase = RecorderPhase.Idle;
        _region = Rect.Empty;
        _elapsed.Reset();

        // 先广播"回到空闲"，再广播终态：前端据此关掉录制中面板。
        RaiseState();
        Finished?.Invoke(result);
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
