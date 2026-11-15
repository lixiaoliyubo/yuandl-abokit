// 【模块】Yuandl.Services.Desktop/Views/RecorderOverlayWindow.xaml.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Yuandl.Platform.Interop;
using Yuandl.Services.Desktop.Recorder;
using Yuandl.Platform.Shell;

namespace Yuandl.Services.Desktop.Views;

/// <summary>
/// 录屏选区覆盖层 —— 每屏一个，用户在它上面拖框选录制区域并操作悬浮工具条。
/// </summary>
/// <remarks>
/// <para>
/// <b>引擎与窗口的分工</b>：录制引擎在
/// <see cref="RecorderSession"/>（应用级会话）里，窗口只负责**选区域 + 发指令**。
/// </para>
/// <para>
/// <b>多屏怎么协同</b>：会话层给每个显示器建一个窗口，全部 <c>Show()</c>。
/// 用户只能在**其中一个**上完成选区："先按下的那个屏赢了"。
/// 第一个开始拖拽的窗口把
/// <c>OwnerIndex</c> 广播出去，其余窗口随即隐藏自己的工具条 —— 用户看到的
/// 始终只有一份工具条，不会出现"两个屏各一个开始按钮"。
/// </para>
/// <para>
/// 🔴 <b>开录后本窗口常驻（与原版 <c>RecorderWindow</c> 一致）</b>：原版点「开始」时只是把
/// 遮罩刷成透明、把红框的装饰层藏起来，**窗口不关**，所以工具条一直在线，用户随时能
/// 暂停/继续/完成。这里同样保留获胜屏的窗口（只留工具条，其余视觉全藏），
/// 其余屏的窗口关闭 —— 否则"一开录就再也点不到工具条"。
/// </para>
/// <para>
/// <b>坐标口径</b>：选区在窗口内用 DIP 维护；对外一律经 <see cref="Visual.PointToScreen"/>
/// 换算成**物理像素**（<see cref="RegionPhysical"/>）。
/// 若用 <c>screenRectangle.Left / dpiScale.DpiScaleX</c> 手算，多屏 DPI 不一致时必错。
/// </para>
/// <para>
/// 🔴 <b>工具条不能盖在选区外**、也不能被裁掉**</b>：用户可能贴着屏幕边缘框选，
/// 工具条要自动翻到选区内侧（见 <see cref="PlaceToolbar"/>），
/// 否则贴边时会被推出屏幕。
/// </para>
/// </remarks>
public partial class RecorderOverlayWindow : Window
{
    /// <summary>
    /// 选区最小边长（DIP）。
    /// </summary>
    private const double MinSelectionSize = 8;

    /// <summary>
    /// 缩放手柄边长（DIP）。
    /// </summary>
    private const double HandleSize = 10;

    /// <summary>
    /// 手柄半边长（摆位时把中心落到边/角上）。
    /// </summary>
    private const double HandleHalf = HandleSize / 2;

    /// <summary>
    /// 允许缩放的最小选区边长（DIP）。
    /// </summary>
    private const double MinResizeSize = 20;

    /// <summary>
    /// 本窗口覆盖的显示器序号。
    /// </summary>
    private int _screenIndex;

    /// <summary>
    /// 当前选区（窗口内 DIP）。<see cref="Rect.Empty"/> 表示没有选区。
    /// </summary>
    private Rect _selection = Rect.Empty;

    /// <summary>
    /// 是否已经完成过一次画框拖拽。
    /// </summary>
    /// <remarks>
    /// 用途一：**首次框选后工具条保持可见** —— 用户画完框需要把鼠标移到工具条上点「开始」，
    /// 移动过程中若因离开红框而把工具条收掉，按钮就没法点了。
    /// 用途二：决定按下分支 —— 画过之前一律画框（悬停吸附只是预选），画过之后
    /// 点选区内 = 平移、点手柄 = 缩放、点选区外 = 重新画框。
    /// </remarks>
    private bool _hasDrawn;

    /// <summary>
    /// 本次画框拖拽期间鼠标是否真的动过。
    /// </summary>
    private bool _drawHadMotion;

    /// <summary>
    /// 当前拖拽手势（画框 / 平移 / 缩放 / 无）。
    /// </summary>
    private DragMode _dragMode = DragMode.None;

    /// <summary>
    /// 正在拖拽的缩放手柄方位（<see cref="DragMode.Resize"/> 时有效）。
    /// </summary>
    private HandleKind _resizeKind = HandleKind.None;

    /// <summary>
    /// 拖拽起点（窗口内 DIP）。
    /// </summary>
    private Point _dragStart;

    /// <summary>
    /// 拖拽开始时的选区快照（平移/缩放的基准，避免逐帧误差累积）。
    /// </summary>
    private Rect _dragOrigin = Rect.Empty;

    /// <summary>
    /// 工具条是否正在被拖动（拖的是计时文本那一块）。
    /// </summary>
    private bool _toolbarDragging;

    /// <summary>
    /// 工具条拖动起点（窗口内 DIP）。
    /// </summary>
    private Point _toolbarDragStart;

    /// <summary>
    /// 工具条拖动起点时的画布位置。
    /// </summary>
    private Point _toolbarOrigin;

    /// <summary>
    /// 可见顶层窗口的矩形（物理像素），用于"光标停在窗口上直接框住它"。
    /// </summary>
    private List<Rect> _windowRects = [];

    /// <summary>
    /// 悬停吸附开关（第一次按下后关闭）。
    /// </summary>
    private bool _snapEnabled = true;

    /// <summary>
    /// 本窗口是否已"赢下"这次选区（其余窗口据此隐藏工具条）。
    /// </summary>
    private bool _isOwner;

    /// <summary>
    /// 是否处于「录制期常驻」形态（遮罩/红框/手柄/提示全藏，只留工具条）。
    /// </summary>
    private bool _recordingMode;

    /// <summary>
    /// 是否已记录过「工具条已显示」（每帧重定位会刷屏，只记首帧）。
    /// </summary>
    private bool _toolbarShownLogged;

    /// <summary>
    /// 是否已记录过工具条几何（供自动化核验，只记一次）。
    /// </summary>
    private bool _toolbarGeometryLogged;

    /// <summary>
    /// 录制计时（秒）—— 只在 <see cref="RecorderPhase.Recording"/> 时递增。
    /// </summary>
    private int _elapsedSeconds;

    /// <summary>
    /// 计时器：每秒刷一次工具条上的 <c>mm:ss</c>（与原版 <c>RecorderTools</c> 同口径）。
    /// </summary>
    private readonly DispatcherTimer _timer;

    /// <summary>
    /// 会话层注入的**全局**状态：谁赢了、工具条该显示什么。
    /// </summary>
    public event Action<int>? OwnershipTaken;

    /// <summary>
    /// 用户确认区域并要开始录制（参数：显示器序号 + 物理区域）。
    /// </summary>
    public event Action<int, Rect>? StartRequested;

    /// <summary>
    /// 取消整个会话。
    /// </summary>
    public event Action? Canceled;

    /// <summary>
    /// 暂停 / 恢复 / 完成（录制中才会发）。
    /// </summary>
    public event Action? PauseRequested;
    public event Action? ResumeRequested;
    public event Action? FinishRequested;

    /// <summary>
    /// 录音开关被切换（参数：切换后是否录制声音）。
    /// </summary>
    public event Action<bool>? AudioToggled;

    /// <summary>
    /// 摄像头开关被切换（参数：切换后是否叠加摄像头画面）。
    /// </summary>
    public event Action<bool>? CameraToggled;

    /// <summary>
    /// 「另存为」被点击（录制中才会发；由会话层弹保存对话框并另存成品）。
    /// </summary>
    public event Action? SaveAsRequested;

    /// <summary>
    /// 录制阶段的镜像，由会话层同步进来（决定工具条上哪些按钮可用）。
    /// </summary>
    private RecorderPhase _phase = RecorderPhase.Selecting;

    public RecorderOverlayWindow()
    {
        InitializeComponent();

        BuildToolbar();
        UpdateTimerText();

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += OnTimerTick;

        // 原生窗口文案一律取前端推来的快照（宿主不维护 i18n 资源）
        NativeShellText text = NativeShellText.Current;
        CaptureSelectHintText.Text = text.CaptureSelectHint;
        CaptureDetailHintText.Text = text.RecorderCaptureHint;

        Loaded += OnLoaded;
        PreviewKeyDown += OnPreviewKeyDown;
        PreviewMouseRightButtonDown += OnPreviewMouseRightButtonDown;
        PreviewMouseLeftButtonDown += OnPreviewMouseLeftButtonDown;
        PreviewMouseLeftButtonUp += OnPreviewMouseLeftButtonUp;
        PreviewMouseMove += OnPreviewMouseMove;
    }

    /// <summary>
    /// 本窗口对应的显示器序号。
    /// </summary>
    public int ScreenIndex => _screenIndex;

    /// <summary>
    /// 当前选区（物理像素）；没有选区时返回 <see cref="Rect.Empty"/>。
    /// </summary>
    public Rect RegionPhysical => _selection.IsEmpty ? Rect.Empty : ToPhysical(_selection);

    /// <summary>
    /// 本窗口应覆盖的物理屏幕矩形（虚拟桌面坐标）。
    /// </summary>
    /// <remarks>
    /// 会话层先按"物理矩形当 DIP"粗摆窗口（让它落在目标显示器上），
    /// <see cref="OnSourceInitialized"/> 再用窗口自己的 DPI 换成准确 DIP。
    /// </remarks>
    public Rect TargetPhysicalRect { get; set; }

    /// <summary>
    /// 初始化显示器序号（须在 <c>Show()</c> 之前调用）。
    /// </summary>
    /// <param name="index">本窗口覆盖的显示器序号（与 <see cref="ScreenIndex"/> 一致）。</param>
    public void SetScreenIndex(int index) => _screenIndex = index;

    /// <summary>
    /// <c>Window.OnSourceInitialized</c> 重写：HWND 就绪后按本窗口实际 DPI 把
    /// <see cref="TargetPhysicalRect"/> 换成准确 DIP 重新摆放（PresentationSource 不可用时保留粗摆）。
    /// </summary>
    /// <param name="e">空事件参数。</param>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        try
        {
            Rect dips = ToDips(TargetPhysicalRect);
            Left = dips.Left;
            Top = dips.Top;
            Width = dips.Width;
            Height = dips.Height;
        }
        catch (Exception)
        {
            // PresentationSource 尚不可用：保留"物理当 DIP"的粗摆（100% 缩放下等价）
        }
    }

    /// <summary>
    /// 刷新吸附用的顶层窗口清单。
    /// </summary>
    public void RefreshWindowRects() => _windowRects = TopLevelWindows.VisibleRects();

    /// <summary>
    /// 会话层同步录制阶段（决定工具条按钮的可用态、录制期常驻形态与计时器）。
    /// </summary>
    /// <remarks>
    /// 🔴 <c>internal</c> 而非 <c>public</c>：参数 <see cref="RecorderPhase"/> 是 internal 类型，
    /// 公开方法不能收 internal 形参（CS0051，"可访问性不一致"）。本窗口只被宿主内部使用，
    /// 收窄可见性无副作用。
    /// </remarks>
    /// <param name="phase">会话层同步来的录制阶段。</param>
    internal void SetPhase(RecorderPhase phase)
    {
        _phase = phase;

        // 选区一旦确认（Starting 起）就必须立刻"透出画面"，否则遮罩会挡住用户要录的内容
        bool recordingLike = phase is RecorderPhase.Starting
            or RecorderPhase.Recording
            or RecorderPhase.Paused
            or RecorderPhase.Stopping;

        if (recordingLike)
        {
            EnterRecordingMode();
        }

        if (phase == RecorderPhase.Recording)
        {
            _timer.Start();
        }
        else
        {
            _timer.Stop();
        }

        UpdateToolbar();
        PlaceToolbar();
    }

    /// <summary>
    /// 同步「录音 / 摄像头」两个开关的当前状态（会话层持有真正的选项，这里只负责画）。
    /// </summary>
    /// <param name="audioEnabled">是否录制声音。</param>
    /// <param name="cameraEnabled">是否叠加摄像头画面。</param>
    internal void SetMediaState(bool audioEnabled, bool cameraEnabled)
    {
        _audioEnabled = audioEnabled;
        _cameraEnabled = cameraEnabled;
        UpdateToolbar();
    }

    /// <summary>
    /// 让本窗口让出 / 取得工具条归属。
    /// </summary>
    /// <remarks>
    /// 会话层在某个窗口开始拖拽时调 <c>BecomeOwner(index, true)</c>，
    /// 对其它窗口调 <c>(index, false)</c> —— 保证全屏只有一个工具条。
    /// </remarks>
    /// <param name="ownerIndex">赢下选区的显示器序号。</param>
    /// <param name="isOwner">true = 该屏持有工具条；false = 收起本屏工具条。</param>
    public void BecomeOwner(int ownerIndex, bool isOwner)
    {
        bool next = isOwner && ownerIndex == _screenIndex;
        bool changed = next != _isOwner;
        _isOwner = next;
        UpdateToolbar();

        if (changed)
        {
            AppLog.Info($"[录屏] 屏 {_screenIndex} 工具条归属 = {_isOwner}（选区 {_selection.Width:0}×{_selection.Height:0}）");
        }

        // 🔴 拿归属的时刻可能早于/晚于选区绘制：只要已经有选区就立刻定位工具条，
        //    不能等下一次 MouseMove（鼠标一松就没有后续移动，工具条会一直藏着）。
        if (_isOwner && !_selection.IsEmpty)
        {
            PlaceToolbar();
        }
    }

    // 生命周期

    /// <summary>
    /// <c>Window.Loaded</c> 事件处理：对齐画布尺寸、摆正提示文案并重建遮罩（均在 UI 线程）。
    /// </summary>
    /// <param name="sender">事件源（本窗口）。</param>
    /// <param name="e">路由事件参数。</param>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Root.Width = Math.Max(1, ActualWidth);
        Root.Height = Math.Max(1, ActualHeight);

        Hint.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(Hint, Math.Max(0, (Root.Width - Hint.DesiredSize.Width) / 2));
        Canvas.SetTop(Hint, Math.Max(0, Root.Height * 0.32));

        RebuildMask();
        Focus();
    }

    /// <summary>
    /// <c>Window.OnRenderSizeChanged</c> 重写：窗口尺寸变化（DPI 换算/多屏热插拔）后重建遮罩并重画选区。
    /// </summary>
    /// <param name="info">新旧尺寸信息（DIP）。</param>
    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        if (!IsLoaded)
        {
            return;
        }

        Root.Width = Math.Max(1, ActualWidth);
        Root.Height = Math.Max(1, ActualHeight);
        RebuildMask();
        RenderSelection();

        // 录制期窗口尺寸被系统改动（DPI 换算/多屏热插拔）时选区不会重算，区域框要跟着重摆
        if (_recordingMode && !_selection.IsEmpty)
        {
            ShowRecordingBorder();
        }

        Hint.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(Hint, Math.Max(0, (Root.Width - Hint.DesiredSize.Width) / 2));
        Canvas.SetTop(Hint, Math.Max(0, Root.Height * 0.32));
    }

    /// <summary>
    /// <c>Window.Closed</c> 重写：停掉计时器，避免关窗后定时器继续引用已卸载的控件。
    /// </summary>
    /// <param name="e">空事件参数。</param>
    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        _timer.Tick -= OnTimerTick;
        base.OnClosed(e);
    }

    /// <summary>
    /// <see cref="UIElement.PreviewKeyDown"/> 事件处理：选区阶段 Esc 取消、Enter 开始录制。
    /// </summary>
    /// <remarks>
    /// 🔴 录制期**忽略**键盘：此时窗口已透明常驻，按键要留给用户正在操作的程序；
    /// 结束录制请用工具条（Esc 误触会把一段录制直接丢掉）。
    /// </remarks>
    /// <param name="sender">事件源（本窗口）。</param>
    /// <param name="e">按键事件参数（命中手势时标记已处理）。</param>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_recordingMode)
        {
            return;
        }

        if (e.Key == Key.Escape)
        {
            Canceled?.Invoke();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && !_selection.IsEmpty && !_hasStarted)
        {
            // Enter = 开始（键盘可达性）
            StartRequested?.Invoke(_screenIndex, RegionPhysical);
            e.Handled = true;
        }
    }

    /// <summary>
    /// <see cref="UIElement.PreviewMouseRightButtonDown"/> 事件处理：选区阶段右键取消（录制期忽略，右键要留给被录的程序）。
    /// </summary>
    /// <param name="sender">事件源（本窗口）。</param>
    /// <param name="e">鼠标按钮事件参数。</param>
    private void OnPreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_recordingMode)
        {
            return;
        }

        Canceled?.Invoke();
        e.Handled = true;
    }

    // 画框 / 平移 / 缩放

    /// <summary>
    /// <see cref="UIElement.PreviewMouseLeftButtonDown"/> 事件处理：工具条上的按下忽略；双击红框=开始；
    /// 点手柄=缩放；画过框后点选区内=平移、点选区外=重画；其余进入画框拖拽并广播 <see cref="OwnershipTaken"/>。
    /// </summary>
    /// <param name="sender">事件源（本窗口）。</param>
    /// <param name="e">鼠标按钮事件参数（已开始处理拖拽时标记已处理）。</param>
    private void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_recordingMode)
        {
            // 录制期：只有工具条吃点击，其余位置一律穿透给被录的程序
            return;
        }

        // 点在自己工具条上的不该被当成"开始画框"
        if (IsWithinToolbar(e.GetPosition(Root)))
        {
            return;
        }

        Point current = e.GetPosition(Root);

        if (e.ClickCount >= 2 && !_selection.IsEmpty && !_hasStarted)
        {
            // 双击红框 = 开始（与截图覆盖层"双击红框完成"同一手势）
            StartRequested?.Invoke(_screenIndex, RegionPhysical);
            return;
        }

        // 第一次按下即宣告"本屏赢下这次选区"
        if (!_isOwner)
        {
            OwnershipTaken?.Invoke(_screenIndex);
        }

        _snapEnabled = false;
        _dragStart = current;

        // 手柄优先：点在手柄上只缩放，不改选区以外的任何状态
        if (e.OriginalSource is Rectangle { Tag: HandleKind kind } && kind != HandleKind.None)
        {
            _dragMode = DragMode.Resize;
            _resizeKind = kind;
            _dragOrigin = _selection;
            CaptureMouse();
            e.Handled = true;
            return;
        }

        if (_hasDrawn && _selection.Contains(current))
        {
            // 画过框后点选区内 = 整体平移（原版 selectBorder 的 MoveMouse 语义）
            _dragMode = DragMode.Move;
            _dragOrigin = _selection;
            CaptureMouse();
            e.Handled = true;
            return;
        }

        _dragMode = DragMode.Draw;
        _drawHadMotion = false;
        CaptureMouse();
        e.Handled = true;
    }

    /// <summary>
    /// <see cref="UIElement.PreviewMouseMove"/> 事件处理：拖拽中实时更新选区/工具条；未拖拽时换光标并做悬停吸附。
    /// </summary>
    /// <param name="sender">事件源（本窗口）。</param>
    /// <param name="e">鼠标事件参数（位置取窗口内 DIP）。</param>
    private void OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        Point current = e.GetPosition(Root);

        // 工具条拖动优先：拖的是计时那块，不能顺带改选区
        if (_toolbarDragging)
        {
            if (e.LeftButton == MouseButtonState.Released)
            {
                _toolbarDragging = false;
                ReleaseMouseCapture();
                return;
            }

            double left = _toolbarOrigin.X + (current.X - _toolbarDragStart.X);
            double top = _toolbarOrigin.Y + (current.Y - _toolbarDragStart.Y);

            // 真拖动了才"钉住"工具条：只是点一下计时块不该让后续选区变化不再自动摆位
            if (!_toolbarPinned
                && (Math.Abs(current.X - _toolbarDragStart.X) > 2 || Math.Abs(current.Y - _toolbarDragStart.Y) > 2))
            {
                _toolbarPinned = true;
            }

            Canvas.SetLeft(ToolBar, Math.Max(0, Math.Min(left, Math.Max(0, Root.Width - ToolBar.ActualWidth))));
            Canvas.SetTop(ToolBar, Math.Max(0, Math.Min(top, Math.Max(0, Root.Height - ToolBar.ActualHeight))));
            return;
        }

        switch (_dragMode)
        {
            case DragMode.Draw:
                if (e.LeftButton == MouseButtonState.Released)
                {
                    EndDrag(current);
                    return;
                }

                if (Math.Abs(current.X - _dragStart.X) > 0.5 || Math.Abs(current.Y - _dragStart.Y) > 0.5)
                {
                    _drawHadMotion = true;
                }

                ApplySelection(new Rect(_dragStart, current));
                return;

            case DragMode.Move:
                if (e.LeftButton == MouseButtonState.Released)
                {
                    EndDrag(current);
                    return;
                }

                ApplySelection(Translate(_dragOrigin, current - _dragStart));
                return;

            case DragMode.Resize:
                if (e.LeftButton == MouseButtonState.Released)
                {
                    EndDrag(current);
                    return;
                }

                ApplySelection(ResizeRect(_dragOrigin, _resizeKind, current));
                return;
        }

        if (_recordingMode)
        {
            return;
        }

        // 未拖拽：手柄/选区内换光标；否则做"窗口吸附"
        if (e.OriginalSource is Rectangle { Tag: HandleKind hover } && hover != HandleKind.None)
        {
            Root.Cursor = CursorFor(hover);
            return;
        }

        if (_hasDrawn && !_selection.IsEmpty && _selection.Contains(current))
        {
            Root.Cursor = Cursors.SizeAll;
            return;
        }

        Root.Cursor = Cursors.Cross;

        // 🔴 已经手动画过一次选区后不再吸附 —— 否则用户把鼠标移向工具条时，
        //    途经别的窗口会把刚画好的选区**静默换掉**。
        if (_snapEnabled && !_hasDrawn && e.LeftButton == MouseButtonState.Released)
        {
            TrySnapToWindow();
        }
    }

    /// <summary>
    /// <see cref="UIElement.PreviewMouseLeftButtonUp"/> 事件处理：结束画框/平移/缩放并释放鼠标捕获。
    /// </summary>
    /// <param name="sender">事件源（本窗口）。</param>
    /// <param name="e">鼠标按钮事件参数（结束拖拽时标记已处理）。</param>
    private void OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_toolbarDragging)
        {
            _toolbarDragging = false;
            ReleaseMouseCapture();
            return;
        }

        if (_dragMode == DragMode.None)
        {
            return;
        }

        EndDrag(e.GetPosition(Root));
        e.Handled = true;
    }

    /// <summary>
    /// 结束一次拖拽手势：画框真动过就定下选区并标记已画过；空点击且无选区时只清视觉。
    /// </summary>
    /// <param name="end">抬起点（窗口内 DIP）。</param>
    private void EndDrag(Point end)
    {
        DragMode mode = _dragMode;
        _dragMode = DragMode.None;
        _resizeKind = HandleKind.None;
        ReleaseMouseCapture();

        if (mode == DragMode.Draw)
        {
            if (_drawHadMotion)
            {
                ApplySelection(new Rect(_dragStart, end));

                // 🔴 必须真画出了有效选区才算"画过"：误点击把选区留在原地时不能让
                //    _hasDrawn 翻真 —— 否则之后点选区外会被当成"平移空选区"卡住。
                _hasDrawn = !_selection.IsEmpty;
            }
            else if (_selection.IsEmpty)
            {
                // 空点击（没动过）且尚无选区：什么都不做，保留提示
                ClearVisual();
            }

            _drawHadMotion = false;
        }

        PlaceToolbar();
    }

    /// <summary>
    /// <see cref="UIElement.OnLostMouseCapture"/> 重写：捕获被系统抢走（切窗口/UAC 弹窗）时复位拖拽态，
    /// 兜底防止之后鼠标移动一直在改选区。
    /// </summary>
    /// <param name="e">鼠标事件参数。</param>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);

        // 🔴 兜底：鼠标捕获可能被系统抢走（切窗口 / UAC 弹窗），
        //    不在这里复位的话 _dragMode 会一直是 Draw，之后鼠标移动都在改选区。
        if (_dragMode != DragMode.None)
        {
            if (_dragMode == DragMode.Draw && _drawHadMotion)
            {
                _hasDrawn = !_selection.IsEmpty;
            }

            _dragMode = DragMode.None;
            _resizeKind = HandleKind.None;
        }

        _toolbarDragging = false;
    }

    /// <summary>
    /// 光标停在某个顶层窗口上时，直接把选区吸附成那个窗口。
    /// </summary>
    /// <remarks>
    /// 判定一律在**物理像素**里做（<c>_windowRects</c> 就是物理矩形），
    /// 命中后再把物理矩形转回窗口内 DIP —— 与截图覆盖层同一口径。
    /// </remarks>
    private void TrySnapToWindow()
    {
        if (_windowRects.Count == 0)
        {
            return;
        }

        Point tl = PointToScreen(new Point(0, 0));
        Point mouseInRoot = Mouse.GetPosition(Root);
        Point cursorPhysical = new(tl.X + mouseInRoot.X * DpiScale(), tl.Y + mouseInRoot.Y * DpiScale());

        foreach (Rect r in _windowRects)
        {
            if (!r.Contains(cursorPhysical) || r.Width < MinSelectionSize || r.Height < MinSelectionSize)
            {
                continue;
            }

            // 物理矩形 → 窗口内 DIP（两次 PointFromScreen 比手除 DPI 稳）
            Point localTl = PointFromScreen(new Point(r.Left, r.Top));
            Point localBr = PointFromScreen(new Point(r.Right, r.Bottom));
            ApplySelection(new Rect(localTl, localBr));
            return;
        }
    }

    /// <summary>
    /// 本窗口的 DPI 缩放系数（X 方向；DIP ↔ 物理像素粗算与吸附判定用）。
    /// </summary>
    /// <returns>DPI 缩放系数；可视化树不可用时回落 1.0（100% 缩放等价）。</returns>
    private double DpiScale()
    {
        try
        {
            return VisualTreeHelper.GetDpi(this).DpiScaleX;
        }
        catch (Exception)
        {
            return 1.0;
        }
    }

    // 渲染

    /// <summary>
    /// 按选区重建遮罩：录制期或选区为空时整屏不遮，否则"整屏 Exclude 选区"。
    /// </summary>
    private void RebuildMask()
    {
        if (_recordingMode)
        {
            Mask.Visibility = Visibility.Collapsed;
            return;
        }

        Mask.Visibility = Visibility.Visible;
        Rect full = new(0, 0, Root.Width, Root.Height);

        if (_selection.IsEmpty || _selection.Width <= 0 || _selection.Height <= 0)
        {
            Mask.Data = new RectangleGeometry(full);
            return;
        }

        Mask.Data = new CombinedGeometry(
            GeometryCombineMode.Exclude,
            new RectangleGeometry(full),
            new RectangleGeometry(_selection));
    }

    /// <summary>
    /// 设置选区：夹回窗口边界；小于最小边长时保留既有选区（防误点击清空），仅无选区时清视觉。
    /// </summary>
    /// <param name="selection">新选区（窗口内 DIP）。</param>
    private void ApplySelection(Rect selection)
    {
        Rect bounds = new(0, 0, Root.Width, Root.Height);
        Rect clamped = Rect.Intersect(selection, bounds);

        if (clamped.Width < MinSelectionSize || clamped.Height < MinSelectionSize)
        {
            // 不足最小尺寸时**不清掉既有选区**（同截图覆盖层的教训：误点击会清空选区）
            if (_selection.IsEmpty)
            {
                ClearVisual();
            }

            return;
        }

        _selection = clamped;
        RenderSelection();
    }

    private void RenderSelection()
    {
        if (_selection.IsEmpty || _selection.Width <= 0 || _selection.Height <= 0)
        {
            RebuildMask();
            return;
        }

        Canvas.SetLeft(SelectionBorder, _selection.Left);
        Canvas.SetTop(SelectionBorder, _selection.Top);
        SelectionBorder.Width = _selection.Width;
        SelectionBorder.Height = _selection.Height;
        SelectionBorder.Visibility = Visibility.Visible;
        Hint.Visibility = Visibility.Collapsed;

        RebuildMask();
        ShowSizeTip();
        LayoutHandles(_selection);
        PlaceToolbar();
    }

    /// <summary>
    /// 按选区重排八个缩放手柄（白底红边 10×10，中心落在选区边/角上）。
    /// </summary>
    /// <param name="r">选区矩形（DIP，窗口坐标），决定各手柄中心位置。</param>
    private void LayoutHandles(Rect r)
    {
        Handles.Children.Clear();

        if (_recordingMode)
        {
            Handles.Visibility = Visibility.Collapsed;
            return;
        }

        foreach (HandleKind kind in Enum.GetValues<HandleKind>())
        {
            if (kind == HandleKind.None)
            {
                continue;
            }

            Point center = HandleCenter(kind, r);

            Rectangle handle = new()
            {
                Width = HandleSize,
                Height = HandleSize,
                Fill = Brushes.White,
                Stroke = Brushes.Red,
                StrokeThickness = 1,
                Cursor = CursorFor(kind),
                Tag = kind,
            };

            Canvas.SetLeft(handle, center.X - HandleHalf);
            Canvas.SetTop(handle, center.Y - HandleHalf);
            Handles.Children.Add(handle);
        }

        Handles.Visibility = Visibility.Visible;
    }

    /// <summary>
    /// 求某个手柄的中心点（边中点或角点）。
    /// </summary>
    /// <param name="kind">手柄方位。</param>
    /// <param name="r">选区矩形（DIP，窗口坐标）。</param>
    /// <returns>手柄中心坐标（DIP，窗口坐标）；<see cref="HandleKind.None"/> 退化为左上角。</returns>
    private static Point HandleCenter(HandleKind kind, Rect r) => kind switch
    {
        HandleKind.TopLeft => new Point(r.Left, r.Top),
        HandleKind.Top => new Point(r.Left + (r.Width / 2), r.Top),
        HandleKind.TopRight => new Point(r.Right, r.Top),
        HandleKind.Right => new Point(r.Right, r.Top + (r.Height / 2)),
        HandleKind.BottomRight => new Point(r.Right, r.Bottom),
        HandleKind.Bottom => new Point(r.Left + (r.Width / 2), r.Bottom),
        HandleKind.BottomLeft => new Point(r.Left, r.Bottom),
        HandleKind.Left => new Point(r.Left, r.Top + (r.Height / 2)),
        _ => new Point(r.Left, r.Top),
    };

    /// <summary>
    /// 取手柄的鼠标指针（角用斜向双箭头，边用单向双箭头）。
    /// </summary>
    /// <param name="kind">手柄方位。</param>
    /// <returns>对应的 <see cref="Cursor"/>；<see cref="HandleKind.None"/> 返回普通箭头。</returns>
    private static Cursor CursorFor(HandleKind kind) => kind switch
    {
        HandleKind.TopLeft or HandleKind.BottomRight => Cursors.SizeNWSE,
        HandleKind.TopRight or HandleKind.BottomLeft => Cursors.SizeNESW,
        HandleKind.Top or HandleKind.Bottom => Cursors.SizeNS,
        HandleKind.Left or HandleKind.Right => Cursors.SizeWE,
        _ => Cursors.Arrow,
    };

    /// <summary>
    /// 平移选区矩形（尺寸不变）。
    /// </summary>
    /// <param name="origin">拖拽起点的选区（DIP，窗口坐标）。</param>
    /// <param name="delta">相对按下点的位移（DIP，非像素）。</param>
    /// <returns>平移后的矩形（DIP）；调用方再经 <see cref="ApplySelection"/> 做越界钳制。</returns>
    private static Rect Translate(Rect origin, Vector delta) =>
        new(origin.Location + delta, origin.Size);

    /// <summary>
    /// 按手柄方位缩放选区：只改动被拖的那条边/那个角，拖过头就翻转（允许反向拖拽）。
    /// </summary>
    /// <param name="origin">拖拽起点的选区（DIP，窗口坐标）。</param>
    /// <param name="kind">被拖拽的手柄方位。</param>
    /// <param name="current">鼠标当前坐标（DIP，窗口坐标）。</param>
    /// <returns>缩放后的矩形（DIP）；任一边小于 <c>MinResizeSize</c> 时原样返回 <paramref name="origin"/>。</returns>
    private static Rect ResizeRect(Rect origin, HandleKind kind, Point current)
    {
        double left = origin.Left;
        double top = origin.Top;
        double right = origin.Right;
        double bottom = origin.Bottom;

        if (kind is HandleKind.TopLeft or HandleKind.Left or HandleKind.BottomLeft)
        {
            left = current.X;
        }

        if (kind is HandleKind.TopRight or HandleKind.Right or HandleKind.BottomRight)
        {
            right = current.X;
        }

        if (kind is HandleKind.TopLeft or HandleKind.Top or HandleKind.TopRight)
        {
            top = current.Y;
        }

        if (kind is HandleKind.BottomLeft or HandleKind.Bottom or HandleKind.BottomRight)
        {
            bottom = current.Y;
        }

        Rect result = new(
            Math.Min(left, right),
            Math.Min(top, bottom),
            Math.Abs(right - left),
            Math.Abs(bottom - top));

        return result.Width < MinResizeSize || result.Height < MinResizeSize ? origin : result;
    }

    private void ClearVisual()
    {
        _selection = Rect.Empty;
        SelectionBorder.Visibility = Visibility.Collapsed;
        RecordingBorder.Visibility = Visibility.Collapsed;
        Handles.Visibility = Visibility.Collapsed;
        SizeTip.Visibility = Visibility.Collapsed;
        ToolBar.Visibility = Visibility.Collapsed;
        Hint.Visibility = Visibility.Visible;
        RebuildMask();
    }

    private void ShowSizeTip()
    {
        Rect physical = ToPhysical(_selection);
        SizeText.Text = $"{(int)Math.Round(physical.Width)} × {(int)Math.Round(physical.Height)}";

        SizeTip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        // 提示放选区左上内侧；选区太靠上就翻到内侧顶部下方
        double x = _selection.Left + 8;
        double y = _selection.Top + 8;
        x = Math.Min(x, Math.Max(0, Root.Width - SizeTip.DesiredSize.Width - 4));
        y = Math.Min(y, Math.Max(0, Root.Height - SizeTip.DesiredSize.Height - 4));
        Canvas.SetLeft(SizeTip, x);
        Canvas.SetTop(SizeTip, y);
        SizeTip.Visibility = _recordingMode ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>
    /// 把工具条摆到选区下方；贴底时翻到选区内侧上方。
    /// </summary>
    /// <remarks>
    /// 🔴 用户贴着屏幕下边缘框选时，固定在"选区下方"的工具条会被推出可视区
    /// （点不到开始按钮），所以贴底时翻到选区内侧上方。
    /// 🔴 用户手动拖过工具条后不再自动摆位（否则一改选区位置就被拽回去）。
    /// </remarks>
    private void PlaceToolbar()
    {
        if (!_isOwner)
        {
            ToolBar.Visibility = Visibility.Collapsed;
            return;
        }

        ToolBar.Visibility = Visibility.Visible;
        if (!_toolbarShownLogged)
        {
            _toolbarShownLogged = true;
            AppLog.Info($"[录屏] 工具条已显示（屏 {_screenIndex}，物理区域 {RegionPhysical}）");
        }

        if (_toolbarPinned)
        {
            return;
        }

        if (_selection.IsEmpty)
        {
            return;
        }

        ToolBar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Size tb = ToolBar.DesiredSize;

        // 优先：选区下沿外侧 8px，水平居中
        double x = _selection.Left + ((_selection.Width - tb.Width) / 2);
        double y = _selection.Bottom + 8;

        if (y + tb.Height > Root.Height - 4)
        {
            // 下边放不下 → 翻到选区内侧上沿
            y = _selection.Top + 8;
            if (y + tb.Height > _selection.Bottom - 4)
            {
                // 选区内也太扁 → 贴屏幕底部内侧
                y = Math.Max(4, Root.Height - tb.Height - 8);
            }
        }

        // 水平越界则夹回屏内
        x = Math.Max(4, Math.Min(x, Root.Width - tb.Width - 4));
        y = Math.Max(4, Math.Min(y, Root.Height - tb.Height - 4));

        Canvas.SetLeft(ToolBar, x);
        Canvas.SetTop(ToolBar, y);

        if (!_toolbarGeometryLogged)
        {
            _toolbarGeometryLogged = true;
            LogToolbarGeometry();
        }
    }

    /// <summary>
    /// 把工具条与各按钮的**物理屏幕中心**写入诊断日志（自动化核验用）。
    /// </summary>
    /// <remarks>
    /// 覆盖层是 WPF 窗口，CDP 够不着 → "点某个工具按钮"只能靠 <c>SendInput</c> 真注入，
    /// 而按钮位置取决于选区尺寸/位置（工具条在选区下方居中），静态算不出来。
    /// 这里把实际落点记一次（仅在首次摆位后调用，不是拖拽的每一帧），供验证脚本读取。
    /// </remarks>
    private void LogToolbarGeometry()
    {
        try
        {
            ToolBar.UpdateLayout();
            Point origin = ToolBar.PointToScreen(new Point(0, 0));
            StringBuilder sb = new();
            sb.Append("[录屏] ToolBar=")
              .Append(origin.X.ToString("F0")).Append(',').Append(origin.Y.ToString("F0"))
              .Append(' ').Append(ToolBar.ActualWidth.ToString("F0")).Append('x')
              .Append(ToolBar.ActualHeight.ToString("F0"));

            if (ToolBar.Child is Panel panel)
            {
                foreach (UIElement child in panel.Children)
                {
                    if (child is FrameworkElement fe and not Border)
                    {
                        Point p = fe.PointToScreen(new Point(0, 0));
                        sb.Append(" | ").Append(fe.ToolTip).Append('=')
                          .Append((p.X + (fe.ActualWidth / 2)).ToString("F0")).Append(',')
                          .Append((p.Y + (fe.ActualHeight / 2)).ToString("F0"));
                    }
                }
            }

            AppLog.Info(sb.ToString());
        }
        catch (Exception ex)
        {
            AppLog.Info($"[录屏] ToolBar 诊断失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 进入「录制期常驻」形态：藏掉遮罩/选区框/手柄/尺寸提示/首屏提示，
    /// 换成贴在选区外侧的录制期区域框，只留工具条。
    /// </summary>
    /// <remarks>
    /// 🔴 这就是原版"点开始后 <c>VisualCanvas.Background = Transparent</c> +
    /// <c>adornerLayer.Visibility = Collapsed</c>"的等价物：窗口留着，画面透出去，
    /// 工具条还在 —— 用户随时能暂停/继续/完成。幂等，可被每个阶段重复调用。
    /// 🔴 区域框画在选区**外侧**（外扩 3 DIP）：框体整体落在录制范围之外，
    /// 既让用户全程看得见"正在录哪块"，又不会把红框录进视频（2026-11-15 用户反馈）。
    /// </remarks>
    private void EnterRecordingMode()
    {
        if (_recordingMode)
        {
            return;
        }

        _recordingMode = true;
        _dragMode = DragMode.None;
        _resizeKind = HandleKind.None;
        _toolbarDragging = false;
        ReleaseMouseCapture();

        Mask.Visibility = Visibility.Collapsed;
        SelectionBorder.Visibility = Visibility.Collapsed;
        ShowRecordingBorder();
        Handles.Visibility = Visibility.Collapsed;
        SizeTip.Visibility = Visibility.Collapsed;
        Hint.Visibility = Visibility.Collapsed;

        // 录制期光标要恢复成普通箭头：十字准星盖在别人的程序上非常刺眼
        Cursor = Cursors.Arrow;
        Root.Cursor = Cursors.Arrow;

        PlaceToolbar();
        UpdateToolbar();
    }

    /// <summary>
    /// 摆放录制期区域框：默认按选区外扩 3 DIP 后描 2px 红边，
    /// 框体内缘与录制边界之间留出间隙，确保框体不落进录制范围。
    /// </summary>
    /// <remarks>
    /// 🔴 <see cref="RecordingBorder"/> 已设 <c>IsHitTestVisible=False</c>：
    /// 录制期用户要操作被录的程序，框线不能吃掉边上的点击。
    /// 🔴 贴着屏幕边缘框选时，外扩的那条边会落到窗口外被 <c>ClipToBounds</c> 裁掉
    /// （2026-11-15 用户反馈"录制中边框底部没有显示"）：哪条边出界就把那条边
    /// 收进选区**内侧**描 —— 该边会以 1–2px 出现在视频边缘，属可接受的兜底。
    /// </remarks>
    private void ShowRecordingBorder()
    {
        // 外扩量（DIP）：描边居中占 1px，再留 2px 间隙，内缘距录制边界 3px
        const double outset = 3;

        double left = _selection.Left - outset;
        double top = _selection.Top - outset;
        double right = _selection.Right + outset;
        double bottom = _selection.Bottom + outset;

        if (left < 1)
        {
            left = _selection.Left + outset;
        }

        if (top < 1)
        {
            top = _selection.Top + outset;
        }

        if (right > Root.Width - 1)
        {
            right = _selection.Right - outset;
        }

        if (bottom > Root.Height - 1)
        {
            bottom = _selection.Bottom - outset;
        }

        RecordingBorder.Width = Math.Max(4, right - left);
        RecordingBorder.Height = Math.Max(4, bottom - top);
        Canvas.SetLeft(RecordingBorder, left);
        Canvas.SetTop(RecordingBorder, top);
        RecordingBorder.Visibility = Visibility.Visible;
    }

    // 工具条（代码构建）

    private Button? _startButton;
    private Button? _pauseButton;
    private Button? _resumeButton;
    private Button? _finishButton;
    private Button? _saveAsButton;
    private Button? _audioButton;
    private Button? _cameraButton;
    private TextBlock? _timerText;

    /// <summary>
    /// 用户是否手动拖动过工具条（拖过就不再自动摆位）。
    /// </summary>
    private bool _toolbarPinned;

    /// <summary>
    /// 录音开关当前状态（真正的选项在会话层，这里只镜像给按钮上色）。
    /// </summary>
    private bool _audioEnabled = true;

    /// <summary>
    /// 摄像头开关当前状态。
    /// </summary>
    private bool _cameraEnabled;

    /// <summary>
    /// 是否已经开录（开录后工具条只剩暂停/恢复/另存为/完成/取消）。
    /// </summary>
    private bool _hasStarted;

    private void BuildToolbar()
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        NativeShellText text = NativeShellText.Current;

        // 计时块兼作拖动把手（原版 RecordingTimer 的 Cursor=SizeAll 语义）
        _timerText = new TextBlock
        {
            Text = "00:00",
            Padding = new Thickness(8, 5, 8, 5),
            FontSize = 13,
            FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
            Foreground = new SolidColorBrush(Color.FromRgb(0x2B, 0x2C, 0x2F)),
            Cursor = Cursors.SizeAll,
            ToolTip = text.RecordDragTip,
        };
        _timerText.MouseLeftButtonDown += OnTimerLabelMouseDown;

        _startButton = MakeButton("\uE768", text.RecordStart, () =>
        {
            if (_selection.IsEmpty)
            {
                return;
            }

            StartRequested?.Invoke(_screenIndex, RegionPhysical);
        });
        _pauseButton = MakeButton("\uE769", text.RecordPause, () => PauseRequested?.Invoke());
        _resumeButton = MakeButton("\uE768", text.RecordResume, () => ResumeRequested?.Invoke());
        _audioButton = MakeButton("\uE767", text.RecordAudio, OnAudioClicked);
        _cameraButton = MakeButton("\uE714", text.RecordCamera, OnCameraClicked);
        _saveAsButton = MakeButton("\uE74E", text.RecordSaveAs, () => SaveAsRequested?.Invoke());
        _finishButton = MakePrimaryButton("\uE73E", text.RecordFinish, () => FinishRequested?.Invoke());
        Button cancelButton = MakeButton("\uE711", text.RecordCancel, () => Canceled?.Invoke());

        panel.Children.Add(_timerText);
        panel.Children.Add(MakeSeparator());
        panel.Children.Add(_startButton);
        panel.Children.Add(_pauseButton);
        panel.Children.Add(_resumeButton);
        panel.Children.Add(MakeSeparator());
        panel.Children.Add(_audioButton);
        panel.Children.Add(_cameraButton);
        panel.Children.Add(MakeSeparator());
        panel.Children.Add(_saveAsButton);
        panel.Children.Add(cancelButton);
        panel.Children.Add(_finishButton);

        ToolBar.Child = panel;
        UpdateToolbar();
    }

    /// <summary>
    /// 点计时块开始拖动工具条（原版把 <c>CutToolStrip</c> 当拖动把手的等价物）。
    /// </summary>
    /// <param name="sender">事件源（计时文本块）。</param>
    /// <param name="e">鼠标按钮事件参数。</param>
    private void OnTimerLabelMouseDown(object sender, MouseButtonEventArgs e)
    {
        _toolbarDragging = true;
        _toolbarDragStart = e.GetPosition(Root);
        _toolbarOrigin = new Point(
            double.IsNaN(Canvas.GetLeft(ToolBar)) ? 0 : Canvas.GetLeft(ToolBar),
            double.IsNaN(Canvas.GetTop(ToolBar)) ? 0 : Canvas.GetTop(ToolBar));
        CaptureMouse();
        e.Handled = true;
    }

    /// <summary>
    /// 点「录音」开关：翻转是否录制声音并上报会话层（只允许在开录前改）。
    /// </summary>
    private void OnAudioClicked()
    {
        if (_hasStarted)
        {
            return;
        }

        _audioEnabled = !_audioEnabled;
        UpdateToolbar();
        AudioToggled?.Invoke(_audioEnabled);
    }

    /// <summary>
    /// 点「摄像头」开关：翻转是否叠加摄像头画面并上报会话层（只允许在开录前改）。
    /// </summary>
    private void OnCameraClicked()
    {
        if (_hasStarted)
        {
            return;
        }

        _cameraEnabled = !_cameraEnabled;
        UpdateToolbar();
        CameraToggled?.Invoke(_cameraEnabled);
    }

    /// <summary>
    /// 造一个工具条按钮（Segoe MDL2 图标 + 悬停提示，点击回调由调用方给）。
    /// </summary>
    /// <param name="glyph">Segoe MDL2 Assets 图标字符（如 <c>\uE768</c>）。</param>
    /// <param name="tip">悬停提示文案（取前端推送的词条）。</param>
    /// <param name="onClick">点击回调（在 UI 线程上执行）。</param>
    /// <returns>配置好样式与点击事件的按钮。</returns>
    private static Button MakeButton(string glyph, string tip, Action onClick)
    {
        var button = new Button
        {
            Width = 32,
            Height = 28,
            Margin = new Thickness(1, 0, 1, 0),
            Padding = new Thickness(0),
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 15,
            Content = glyph,
            ToolTip = tip,
            Cursor = Cursors.Hand,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = new SolidColorBrush(Color.FromRgb(0x2B, 0x2C, 0x2F)),
        };

        button.Click += (_, _) => onClick();
        return button;
    }

    /// <summary>
    /// 造一个"图标 + 文案"的主按钮（用于工具条上的「完成」）。
    /// </summary>
    /// <remarks>
    /// 🔴 录制工具条原本只有图标，而 MDL2 里"完成"常用的 <c>E70D</c> 实际渲染成**下箭头**，
    /// 用户直接反馈"开始后没有完成按钮"（2026-11-15）。主按钮改用**勾 + 文字 + 绿底**，
    /// 一眼能认出来，也避免依赖码位记忆。
    /// </remarks>
    /// <param name="glyph">Segoe MDL2 Assets 图标字符（如 <c>\uE73E</c> 勾）。</param>
    /// <param name="label">按钮文案（取前端推送的词条）。</param>
    /// <param name="onClick">点击回调（在 UI 线程上执行）。</param>
    /// <returns>绿底白字的"图标 + 文案"按钮。</returns>
    private static Button MakePrimaryButton(string glyph, string label, Action onClick)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };

        panel.Children.Add(new TextBlock
        {
            Text = glyph,
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 13,
            Margin = new Thickness(0, 0, 6, 0),
            Foreground = Brushes.White,
        });

        panel.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 12,
            Foreground = Brushes.White,
        });

        var button = new Button
        {
            Height = 28,
            Margin = new Thickness(5, 0, 1, 0),
            Padding = new Thickness(10, 0, 10, 0),
            Content = panel,
            ToolTip = label,
            Cursor = Cursors.Hand,
            Background = FinishBrush,
            BorderThickness = new Thickness(0),
            Foreground = Brushes.White,
        };

        button.Click += (_, _) => onClick();
        return button;
    }

    /// <summary>
    /// 「完成」主按钮的常态底色（绿）。
    /// </summary>
    private static readonly Brush FinishBrush = new SolidColorBrush(Color.FromRgb(0x10, 0x7C, 0x10));

    /// <summary>
    /// 「完成」主按钮的不可用底色（灰）。
    /// </summary>
    private static readonly Brush FinishDisabledBrush = new SolidColorBrush(Color.FromRgb(0xA8, 0xAA, 0xAD));

    /// <summary>
    /// 造一条工具条内的竖向分隔线。
    /// </summary>
    /// <returns>1px 宽的浅灰分隔条（Border）。</returns>
    private static Border MakeSeparator() => new()
    {
        Width = 1,
        Height = 18,
        Margin = new Thickness(3, 0, 3, 0),
        Background = new SolidColorBrush(Color.FromRgb(0xD0, 0xD0, 0xD0)),
    };

    /// <summary>
    /// 按当前阶段刷新工具条按钮的可见性与可用性。
    /// </summary>
    /// <remarks>
    /// 🔴 录音/摄像头开关**只在开录前可用**（与原版 <c>RecorderEnabledBtnStyle</c> 一致：
    /// 只有 <c>Node</c> 状态才 <c>IsEnabled=true</c>）—— 引擎已在跑的选项改不了，
    /// 硬给可点外观只会让用户以为生效了。
    /// </remarks>
    private void UpdateToolbar()
    {
        bool selecting = _phase is RecorderPhase.Selecting;
        bool recording = _phase == RecorderPhase.Recording;
        bool paused = _phase == RecorderPhase.Paused;

        _hasStarted = _phase is RecorderPhase.Starting or RecorderPhase.Recording
            or RecorderPhase.Paused or RecorderPhase.Stopping;

        if (_startButton is null || _pauseButton is null || _resumeButton is null
            || _finishButton is null || _saveAsButton is null
            || _audioButton is null || _cameraButton is null)
        {
            return;
        }

        _startButton.Visibility = selecting ? Visibility.Visible : Visibility.Collapsed;
        _startButton.IsEnabled = selecting && !_selection.IsEmpty;

        _pauseButton.Visibility = recording ? Visibility.Visible : Visibility.Collapsed;
        _pauseButton.IsEnabled = recording;

        _resumeButton.Visibility = paused ? Visibility.Visible : Visibility.Collapsed;
        _resumeButton.IsEnabled = paused;

        // 开关类：开录前可点，开录后置灰（引擎选项已固化）
        _audioButton.IsEnabled = selecting;
        _cameraButton.IsEnabled = selecting;
        _audioButton.Foreground = BrushForState(_audioEnabled, selecting);
        _cameraButton.Foreground = BrushForState(_cameraEnabled, selecting);

        _saveAsButton.Visibility = _hasStarted ? Visibility.Visible : Visibility.Collapsed;
        _saveAsButton.IsEnabled = recording || paused;

        _finishButton.Visibility = _hasStarted ? Visibility.Visible : Visibility.Collapsed;
        _finishButton.IsEnabled = recording || paused;
        _finishButton.Background = _finishButton.IsEnabled ? FinishBrush : FinishDisabledBrush;
    }

    /// <summary>
    /// 开关按钮的图标颜色：开启=常规深色，关闭=浅灰；不可用时统一更浅。
    /// </summary>
    /// <param name="on">开关是否处于开启状态。</param>
    /// <param name="enabled">按钮当前是否可点。</param>
    /// <returns>对应的画刷。</returns>
    private static Brush BrushForState(bool on, bool enabled)
    {
        if (!enabled)
        {
            return new SolidColorBrush(Color.FromRgb(0xA8, 0xAA, 0xAD));
        }

        return on
            ? new SolidColorBrush(Color.FromRgb(0x2B, 0x2C, 0x2F))
            : new SolidColorBrush(Color.FromRgb(0x8A, 0x8D, 0x91));
    }

    /// <summary>
    /// 计时器 tick：录制中才累加秒数并刷新文本。
    /// </summary>
    /// <param name="sender">事件源（计时器）。</param>
    /// <param name="e">空事件参数。</param>
    private void OnTimerTick(object? sender, EventArgs e)
    {
        if (_phase != RecorderPhase.Recording)
        {
            return;
        }

        _elapsedSeconds++;
        UpdateTimerText();
    }

    /// <summary>
    /// 把已录秒数渲染成 <c>mm:ss</c>（与原版 <c>RecorderTools</c> 同口径）。
    /// </summary>
    private void UpdateTimerText()
    {
        if (_timerText is null)
        {
            return;
        }

        TimeSpan elapsed = TimeSpan.FromSeconds(_elapsedSeconds);
        _timerText.Text = $"{(int)elapsed.TotalMinutes:D2}:{elapsed.Seconds:D2}";
    }

    /// <summary>
    /// 判定点是否落在可见工具条内（避免"点工具条开始画框"）。
    /// </summary>
    /// <param name="pointInRoot">待判定点（相对 <c>Root</c> 画布的 DIP 坐标）。</param>
    /// <returns>工具条可见且点在其矩形内时为 <c>true</c>。</returns>
    private bool IsWithinToolbar(Point pointInRoot)
    {
        if (ToolBar.Visibility != Visibility.Visible || ToolBar.ActualWidth <= 0)
        {
            return false;
        }

        double left = Canvas.GetLeft(ToolBar);
        double top = Canvas.GetTop(ToolBar);
        if (double.IsNaN(left) || double.IsNaN(top))
        {
            return false;
        }

        return new Rect(left, top, ToolBar.ActualWidth, ToolBar.ActualHeight).Contains(pointInRoot);
    }

    // DIP ↔ 物理像素（同截图覆盖层，用 PointToScreen/PointFromScreen 而非手算 DPI）

    /// <summary>
    /// 窗口内 DIP 矩形 → 物理像素矩形（经 <see cref="Visual.PointToScreen"/>，多屏 DPI 不一致时也准确）。
    /// </summary>
    /// <param name="dips">窗口内 DIP 矩形。</param>
    /// <returns>物理像素矩形（虚拟屏幕坐标，即录制引擎用的口径）。</returns>
    private Rect ToPhysical(Rect dips)
    {
        Point tl = PointToScreen(new Point(dips.Left, dips.Top));
        Point br = PointToScreen(new Point(dips.Right, dips.Bottom));
        return new Rect(tl.X, tl.Y, Math.Max(0, br.X - tl.X), Math.Max(0, br.Y - tl.Y));
    }

    /// <summary>
    /// 物理像素矩形 → 窗口内 DIP 矩形（经 <see cref="Visual.PointFromScreen"/>，窗口吸附换算用）。
    /// </summary>
    /// <param name="physical">物理像素矩形（虚拟屏幕坐标）。</param>
    /// <returns>窗口内 DIP 矩形。</returns>
    private Rect ToDips(Rect physical)
    {
        Point tl = PointFromScreen(new Point(physical.Left, physical.Top));
        Point br = PointFromScreen(new Point(physical.Right, physical.Bottom));
        return new Rect(tl.X, tl.Y, Math.Max(0, br.X - tl.X), Math.Max(0, br.Y - tl.Y));
    }

    /// <summary>
    /// 当前拖拽手势。
    /// </summary>
    private enum DragMode
    {
        /// <summary>
        /// 没有拖拽。
        /// </summary>
        None,

        /// <summary>
        /// 拖拽画新选区。
        /// </summary>
        Draw,

        /// <summary>
        /// 拖动既有选区整体平移。
        /// </summary>
        Move,

        /// <summary>
        /// 拖动手柄缩放选区。
        /// </summary>
        Resize,
    }

    /// <summary>
    /// 缩放手柄方位（同时用作手柄矩形的 <c>Tag</c>）。
    /// </summary>
    private enum HandleKind
    {
        None,
        TopLeft,
        Top,
        TopRight,
        Right,
        BottomRight,
        Bottom,
        BottomLeft,
        Left,
    }
}
