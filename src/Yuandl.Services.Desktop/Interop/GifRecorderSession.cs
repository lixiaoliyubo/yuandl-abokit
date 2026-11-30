// 【模块】src/Yuandl.Services.Desktop/Interop/GifRecorderSession.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Yuandl.Services.Gif;
using Yuandl.Platform.Shell;
using Yuandl.Services.Desktop.Views;
using Yuandl.Services.Desktop.Gif;

namespace Yuandl.Platform.Interop;

/// <summary>
/// 会话快照（推给前端 / 供页面挂载时对齐）。
/// </summary>
/// <param name="Active">会话是否还没收尾（选区内 / 录制中 / 暂停中）。</param>
/// <param name="Phase">阶段名（<see cref="GifRecorderPhase"/> 的字符串形态）。</param>
/// <param name="FrameCount">已写入帧数。</param>
/// <param name="ElapsedSeconds">会话已进行时长（含暂停）。</param>
/// <param name="RegionWidth">录制区域宽度（物理像素）。</param>
/// <param name="RegionHeight">录制区域高度（物理像素）。</param>
internal readonly record struct GifRecorderSnapshot(
    bool Active,
    string Phase,
    int FrameCount,
    long ElapsedSeconds,
    int RegionWidth,
    int RegionHeight);

/// <summary>
/// GIF 录制会话编排 —— 把「选区覆盖层 + 控制条 + 编码循环」串成一次完整交互。
/// </summary>
/// <remarks>
/// <para>
/// 本类是**应用级会话**，与前端页面生命周期解耦：
/// 页面只是"发起者 + 结果接收者"，会话自己活到收尾为止。
/// </para>
/// <para>
/// <b>线程</b>：本类所有成员都必须在 UI 线程上调用（窗口与 <see cref="DispatcherTimer"/>
/// 都要求如此）。桥接层负责从 WebView2 的调用线程切过来。
/// </para>
/// <para>
/// 🔴 <b>覆盖层与控制条是两个窗口</b>：录制开始后覆盖层要打开鼠标穿透（让用户能去操作
/// 别的程序制造"要录的画面"），而穿透是窗口级属性 —— 工具条必须独立出去，
/// 否则按钮一起点不动。
/// </para>
/// </remarks>
internal sealed class GifRecorderSession : IDisposable
{
    private readonly Dispatcher _dispatcher;

    /// <summary>
    /// 把宿主主窗口最小化/还原（录制期间不能让宿主窗口挡住录制区域）。
    /// </summary>
    private Action<bool>? _setHostWindowMinimized;

    private GifCaptureWindow? _overlay;
    private GifToolbarWindow? _toolbar;
    private GifRecorderService? _service;
    private DispatcherTimer? _ticker;

    /// <summary>
    /// 本次会话的参数（框选之后才真正用得上）。
    /// </summary>
    private bool _includeCursor;
    private int _fps;
    private string _outputDirectory = string.Empty;

    /// <summary>
    /// 会话完成信号（正常收尾 / 取消 / 失败）。
    /// </summary>
    private TaskCompletionSource<GifRecorderResult>? _completion;

    /// <summary>
    /// 是否已经走过"收尾"流程（避免重复关窗）。
    /// </summary>
    private bool _finished;

    internal GifRecorderSession(Dispatcher dispatcher) => _dispatcher = dispatcher;

    /// <summary>
    /// 阶段或计时变化（推给前端刷新界面）。
    /// </summary>
    public event Action<GifRecorderSnapshot>? StateChanged;

    /// <summary>
    /// 会话收尾（完成 / 取消 / 失败）。
    /// </summary>
    public event Action<GifRecorderResult>? Completed;

    /// <summary>
    /// 当前是否有会话在跑（选区内也算）。
    /// </summary>
    public bool IsActive => _completion is { Task.IsCompleted: false };

    /// <summary>
    /// 当前快照。
    /// </summary>
    /// <returns>当前会话状态快照；空闲时 <c>Active=false</c>、阶段为 <c>Idle</c>、各项计数为 0。</returns>
    public GifRecorderSnapshot Snapshot()
    {
        if (_service is { } service)
        {
            return new GifRecorderSnapshot(
                Active: IsActive,
                Phase: service.Phase.ToString(),
                FrameCount: service.FrameCount,
                ElapsedSeconds: service.ElapsedSeconds,
                RegionWidth: service.RegionWidth,
                RegionHeight: service.RegionHeight);
        }

        if (_overlay is not null)
        {
            Rect region = _overlay.RegionPhysical;
            return new GifRecorderSnapshot(
                Active: IsActive,
                Phase: GifRecorderPhase.Selecting.ToString(),
                FrameCount: 0,
                ElapsedSeconds: 0,
                RegionWidth: region.IsEmpty ? 0 : (int)Math.Round(region.Width),
                RegionHeight: region.IsEmpty ? 0 : (int)Math.Round(region.Height));
        }

        return new GifRecorderSnapshot(false, GifRecorderPhase.Idle.ToString(), 0, 0, 0, 0);
    }

    // 启动

    /// <summary>
    /// 开始一次会话：最小化宿主窗口 → 弹出全屏选区覆盖层，等用户框选。
    /// 返回的 Task 在整个会话收尾后完成。
    /// </summary>
    /// <param name="includeCursor">是否录制鼠标指针。</param>
    /// <param name="fps">目标帧率。</param>
    /// <param name="outputDirectory">输出目录；为空取桌面。</param>
    /// <param name="setHostWindowMinimized">最小化 / 还原发起本次会话的宿主窗口。会话是应用级的（同一时刻只允许一个），而"该最小化哪个窗口"取决于谁发起的，所以这个动作由调用方传进来。</param>
    /// <returns>会话收尾（完成 / 取消 / 失败）后以最终结果完成的任务。</returns>
    public async Task<GifRecorderResult> BeginAsync(
        bool includeCursor,
        int fps,
        string? outputDirectory,
        Action<bool> setHostWindowMinimized)
    {
        if (IsActive)
        {
            return GifRecorderResult.FailureResult("pages.gifRecorder.errors.sessionBusy");
        }

        _setHostWindowMinimized = setHostWindowMinimized;
        _includeCursor = includeCursor;
        _fps = Math.Clamp(fps, GifRecorderService.MinFps, GifRecorderService.MaxFps);
        _outputDirectory = ResolveOutputDirectory(outputDirectory);
        _completion = new TaskCompletionSource<GifRecorderResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        _finished = false;

        // 宿主窗口若挡在录制区域上会被一起录进去 —— 先最小化。
        _setHostWindowMinimized(true);

        // 等最小化动画走完
        await Task.Delay(200).ConfigureAwait(true);

        ShowOverlay();

        StateChanged?.Invoke(Snapshot());

        return await _completion.Task.ConfigureAwait(true);
    }

    /// <summary>
    /// 校验并归一化输出目录（不存在或为空时退回桌面目录）。
    /// </summary>
    /// <param name="directory">调用方指定的输出目录；允许为 <c>null</c>/空白。</param>
    /// <returns>实际可用的绝对目录路径：入参存在时原样返回，否则返回当前用户桌面目录。</returns>
    private static string ResolveOutputDirectory(string? directory)
    {
        if (!string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory))
        {
            return directory;
        }

        return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    }

    private void ShowOverlay()
    {
        Rect virtualScreen = new(
            SystemParameters.VirtualScreenLeft,
            SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth,
            SystemParameters.VirtualScreenHeight);

        GifCaptureWindow overlay = new()
        {
            Left = virtualScreen.Left,
            Top = virtualScreen.Top,
            Width = virtualScreen.Width,
            Height = virtualScreen.Height,
        };

        overlay.RefreshWindowRects();
        overlay.RegionChanged += OnRegionChanged;
        overlay.CancelRequested += OnCancelRequested;
        overlay.Closed += OnOverlayClosed;

        // 覆盖层上的一切（红框、手柄、提示）都必须在屏幕捕获里消失，
        // 否则它们会原样出现在录出来的 GIF 里。
        overlay.Loaded += (_, _) =>
        {
            OverlayCaptureExclusion.Apply(overlay);
            BringToFront(overlay);
        };

        _overlay = overlay;
        overlay.Show();

        GifToolbarWindow toolbar = new();
        toolbar.ToggleRequested += OnToggleRequested;
        toolbar.CancelRequested += OnCancelRequested;
        toolbar.FinishRequested += OnFinishRequested;
        toolbar.Closed += OnToolbarClosed;
        toolbar.UpdateState(GifRecorderPhase.Selecting, "00:00", string.Empty);
        toolbar.Loaded += (_, _) => OverlayCaptureExclusion.Apply(toolbar);

        _toolbar = toolbar;

        // 控制条先不显示 —— 有选区了才需要它
        toolbar.Show();
        toolbar.Hide();

        _ticker = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(500),
        };
        _ticker.Tick += OnTick;
    }

    /// <summary>
    /// 把窗口提到最前并抢到键盘焦点。
    /// </summary>
    /// <remarks>
    /// 直接调 <c>SetForegroundWindow</c> 会被前台锁拒绝（调用方不是当前前台线程），
    /// 必须先用 <c>AttachThreadInput</c> 把两个线程的输入队列接起来。
    /// 不这么做覆盖层收不到 Esc，用户只能靠右键取消。
    /// </remarks>
    /// <param name="window">要提前并激活的窗口，必须是当前线程创建的 WPF 窗口。</param>
    private static void BringToFront(Window window)
    {
        IntPtr handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        IntPtr foreground = NativeMethods.GetForegroundWindow();

        uint ourThread = NativeMethods.GetWindowThreadProcessId(handle, out _);
        uint foregroundThread = NativeMethods.GetWindowThreadProcessId(foreground, out _);

        if (ourThread != foregroundThread)
        {
            NativeMethods.AttachThreadInput(ourThread, foregroundThread, true);
            NativeMethods.SetForegroundWindow(handle);
            NativeMethods.AttachThreadInput(ourThread, foregroundThread, false);
        }
        else
        {
            NativeMethods.SetForegroundWindow(handle);
        }

        window.Activate();
        window.Focus();
    }

    // 交互回调

    /// <summary>
    /// 选区变化回调：跟随移动控制条，首次出现选区时显示控制条。
    /// </summary>
    /// <param name="physical">新选区（物理像素，屏幕坐标）；<see cref="Rect.Empty"/> 表示选区被清空、需隐藏控制条。</param>
    private void OnRegionChanged(Rect physical)
    {
        // 建控制条只在首次有选区时发生（其余只是跟随移动）
        if (_toolbar is null || _overlay is null)
        {
            return;
        }

        if (physical.IsEmpty)
        {
            _toolbar.Hide();
            StateChanged?.Invoke(Snapshot());
            return;
        }

        PositionToolbar(physical);

        if (!_toolbar.IsVisible)
        {
            _toolbar.Show();
            // Show 之后 ActualWidth 才有效，位置需要再校一次
            PositionToolbar(physical);
            OverlayCaptureExclusion.Apply(_toolbar);
        }

        if (_service is null)
        {
            _toolbar.UpdateState(GifRecorderPhase.Selecting, "00:00", $"{physical.Width:0} × {physical.Height:0}");
        }

        StateChanged?.Invoke(Snapshot());
    }

    /// <summary>
    /// 把控制条摆到选区右下方（放不下就贴着选区内侧底部）。
    /// </summary>
    /// <param name="physical">当前选区（物理像素，屏幕坐标），用于换算控制条位置。</param>
    private void PositionToolbar(Rect physical)
    {
        if (_toolbar is null || _overlay is null)
        {
            return;
        }

        // 用覆盖层的 DIP↔物理换算，保证与选区画在同一位置（多屏不同 DPI 下也成立）
        Point bottomRight = _overlay.PointFromScreen(new Point(physical.Right, physical.Bottom));
        Point bottomLeft = _overlay.PointFromScreen(new Point(physical.Left, physical.Bottom));

        double toolbarWidth = _toolbar.ActualWidth > 0 ? _toolbar.ActualWidth : _toolbar.Width;
        double toolbarHeight = _toolbar.ActualHeight > 0 ? _toolbar.ActualHeight : _toolbar.Height;

        double x = Math.Max(bottomLeft.X, bottomRight.X - toolbarWidth);
        double y = bottomRight.Y;

        double screenBottom = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight;
        if (_overlay.Top + y + toolbarHeight > screenBottom)
        {
            y = Math.Max(bottomLeft.Y, y - toolbarHeight);
        }

        double screenLeft = SystemParameters.VirtualScreenLeft;
        double screenRight = screenLeft + SystemParameters.VirtualScreenWidth;

        _toolbar.Left = Math.Clamp(_overlay.Left + x, screenLeft, Math.Max(screenLeft, screenRight - toolbarWidth));
        _toolbar.Top = _overlay.Top + y;
    }

    private void OnToggleRequested()
    {
        if (_overlay is null || _toolbar is null)
        {
            return;
        }

        // 还没开始录 → 这一次点击是"开始"
        if (_service is null)
        {
            Rect region = _overlay.RegionPhysical;
            if (region.IsEmpty || region.Width < 4 || region.Height < 4)
            {
                _toolbar.UpdateState(GifRecorderPhase.Selecting, "00:00", NativeShellText.Current.GifSelectRegion);
                return;
            }

            string file = Path.Combine(
                _outputDirectory,
                $"{DateTime.Now:yyyy-MM-dd-HH-mm-ss}.gif");

            GifRecorderService service = new();
            _service = service;

            _overlay.EnterRecordingVisual();
            StartTicker();

            try
            {
                Task<GifRecorderResult> completion =
                    service.StartAsync(new GifRecorderOptions(region, _fps, _includeCursor, file));

                // 收尾在后台线程触发，必须切回 UI 线程关窗口
                _ = ObserveCompletion(completion);
            }
            catch (Exception ex)
            {
                FinishSession(GifRecorderResult.CanceledResult(ex.Message));
                return;
            }

            RefreshToolbar();
            StateChanged?.Invoke(Snapshot());
            return;
        }

        _service.TogglePause();

        if (_service.Phase == GifRecorderPhase.Paused)
        {
            _ticker?.Stop();
        }
        else
        {
            StartTicker();
        }

        RefreshToolbar();
        StateChanged?.Invoke(Snapshot());
    }

    /// <summary>
    /// 等待服务收尾，然后切回 UI 线程走统一的收尾流程。
    /// </summary>
    /// <param name="completion">服务返回的收尾任务，其结果可能在线程池线程上完成。</param>
    /// <returns>收尾流程在 UI 线程上执行完毕的任务。</returns>
    private async Task ObserveCompletion(Task<GifRecorderResult> completion)
    {
        GifRecorderResult result = await completion.ConfigureAwait(false);

        await _dispatcher.InvokeAsync(() => FinishSession(result));
    }

    private void OnFinishRequested()
    {
        if (_service is { } service && service.IsActive)
        {
            service.RequestFinish();
            return;
        }

        // 还没开始录就点"完成" —— 等价于取消（没有帧可写）
        OnCancelRequested();
    }

    /// <summary>
    /// 结束录制并保存（桥接入口 <c>GifStop</c>）。
    /// </summary>
    public void Finish() => OnFinishRequested();

    /// <summary>
    /// 取消并丢弃（桥接入口 <c>GifCancel</c>）。
    /// </summary>
    public void Cancel() => OnCancelRequested();

    private void OnCancelRequested()
    {
        if (_service is { } service && service.IsActive)
        {
            service.RequestCancel();
            return;
        }

        FinishSession(GifRecorderResult.CanceledResult());
    }

    /// <summary>
    /// 覆盖层窗口被关闭（含 Alt+F4 / 外力关闭）时兜底收尾。
    /// </summary>
    /// <param name="sender">事件源（覆盖层窗口）。</param>
    /// <param name="e">空事件参数。</param>
    private void OnOverlayClosed(object? sender, EventArgs e)
    {
        // 用户 Alt+F4 / 或窗口被外力关掉 —— 不能把会话留在半途
        if (!_finished)
        {
            OnCancelRequested();
        }
    }

    /// <summary>
    /// 控制条窗口被关闭时兜底收尾。
    /// </summary>
    /// <param name="sender">事件源（控制条窗口）。</param>
    /// <param name="e">空事件参数。</param>
    private void OnToolbarClosed(object? sender, EventArgs e)
    {
        if (!_finished)
        {
            OnCancelRequested();
        }
    }

    // 计时与刷新

    private void StartTicker() => _ticker?.Start();

    /// <summary>
    /// 计时器回调（每 500 毫秒一次）：刷新控制条文案并推送快照。
    /// </summary>
    /// <param name="sender">事件源（<see cref="DispatcherTimer"/>）。</param>
    /// <param name="e">空事件参数。</param>
    private void OnTick(object? sender, EventArgs e)
    {
        RefreshToolbar();
        StateChanged?.Invoke(Snapshot());
    }

    private void RefreshToolbar()
    {
        if (_toolbar is null || _service is null)
        {
            return;
        }

        long seconds = _service.ElapsedSeconds;
        string timer = $"{seconds / 60:D2}:{seconds % 60:D2}";

        string info = _service.IsActive
            ? NativeShellText.Current.GifInfo
                .Replace("{width}", _service.RegionWidth.ToString())
                .Replace("{height}", _service.RegionHeight.ToString())
                .Replace("{frames}", _service.FrameCount.ToString())
            : string.Empty;

        _toolbar.UpdateState(_service.Phase, timer, info);
    }

    // 收尾

    /// <summary>
    /// 统一收尾：关窗、停计时、释放服务、还原宿主窗口，并把结果回填给 <c>BeginAsync</c>。
    /// </summary>
    /// <param name="result">本次会话的最终结果（完成 / 取消 / 失败），原样回传给调用方。</param>
    private void FinishSession(GifRecorderResult result)
    {
        if (_finished)
        {
            return;
        }

        _finished = true;

        _ticker?.Stop();
        _ticker = null;

        if (_overlay is { } overlay)
        {
            overlay.RegionChanged -= OnRegionChanged;
            overlay.CancelRequested -= OnCancelRequested;
            overlay.Closed -= OnOverlayClosed;
            overlay.Close();
            _overlay = null;
        }

        if (_toolbar is { } toolbar)
        {
            toolbar.ToggleRequested -= OnToggleRequested;
            toolbar.CancelRequested -= OnCancelRequested;
            toolbar.FinishRequested -= OnFinishRequested;
            toolbar.Closed -= OnToolbarClosed;
            toolbar.Close();
            _toolbar = null;
        }

        if (_service is { } service)
        {
            service.Dispose();
            _service = null;
        }

        // 宿主窗口还原（否则最小化后就一直躺着）
        _setHostWindowMinimized?.Invoke(false);

        _completion?.TrySetResult(result);
        _completion = null;

        AppLog.Info(result.Canceled
            ? "[GIF] 会话取消"
            : $"[GIF] 会话完成：{result.FileName}（{result.FrameCount} 帧 / {result.SizeBytes} 字节）");

        Completed?.Invoke(result);
        StateChanged?.Invoke(Snapshot());
    }

    /// <summary>
    /// 外部（页面卸载 / 主窗口关闭）要求立刻收尾。
    /// </summary>
    public void Abort()
    {
        if (!_finished)
        {
            OnCancelRequested();
        }
    }

    public void Dispose()
    {
        Abort();
        _ticker?.Stop();
        _ticker = null;
    }
}
