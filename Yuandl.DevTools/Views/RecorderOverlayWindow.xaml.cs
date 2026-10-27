using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Yuandl.DevTools.Interop;
using Yuandl.Extensions.Interop;
using Yuandl.DevTools.Services.Recorder;
using Yuandl.Extensions.Services.Shell;

namespace Yuandl.DevTools.Views;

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
/// <see cref="OwnerIndex"/> 广播出去，其余窗口随即隐藏自己的工具条 —— 用户看到的
/// 始终只有一份工具条，不会出现"两个屏各一个开始按钮"。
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
    /// 用途：**首次框选后工具条保持可见** —— 用户画完框需要把鼠标移到工具条上点「开始」，
    /// 移动过程中若因离开红框而把工具条收掉，按钮就没法点了，
    /// 所以配"画过就留住"这个判据。
    /// </remarks>
    private bool _hasDrawn;

    /// <summary>
    /// 本次画框拖拽期间鼠标是否真的动过。
    /// </summary>
    private bool _drawHadMotion;

    private bool _dragging;
    private Point _dragStart;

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
    /// 录制阶段的镜像，由会话层同步进来（决定工具条上哪些按钮可用）。
    /// </summary>
    private RecorderPhase _phase = RecorderPhase.Selecting;

    public RecorderOverlayWindow()
    {
        InitializeComponent();

        BuildToolbar();

        // 原生窗口文案一律取前端推来的快照（宿主不维护 i18n 资源）
        NativeShellText text = NativeShellText.Current;
        CaptureSelectHintText.Text = text.CaptureSelectHint;
        CaptureDetailHintText.Text = text.RecorderCaptureHint;

        Loaded += OnLoaded;
        PreviewKeyDown += OnPreviewKeyDown;
        PreviewMouseRightButtonDown += (_, _) => Canceled?.Invoke();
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
    public void SetScreenIndex(int index) => _screenIndex = index;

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
    /// 会话层同步录制阶段（决定工具条按钮的可用态与文案）。
    /// </summary>
    /// <remarks>
    /// 🔴 <c>internal</c> 而非 <c>public</c>：参数 <see cref="RecorderPhase"/> 是 internal 类型，
    /// 公开方法不能收 internal 形参（CS0051，"可访问性不一致"）。本窗口只被宿主内部使用，
    /// 收窄可见性无副作用。
    /// </remarks>
    internal void SetPhase(RecorderPhase phase)
    {
        _phase = phase;
        UpdateToolbar();
    }

    /// <summary>
    /// 让本窗口让出 / 取得工具条归属。
    /// </summary>
    /// <remarks>
    /// 会话层在某个窗口开始拖拽时调 <c>BecomeOwner(index, true)</c>，
    /// 对其它窗口调 <c>(index, false)</c> —— 保证全屏只有一个工具条。
    /// </remarks>
    public void BecomeOwner(int ownerIndex, bool isOwner)
    {
        _isOwner = isOwner && ownerIndex == _screenIndex;
        UpdateToolbar();
    }

    // ------------------------------------------------------------------
    // 生命周期
    // ------------------------------------------------------------------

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
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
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

    // ------------------------------------------------------------------
    // 画框拖拽
    // ------------------------------------------------------------------

    private void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // 点在自己工具条上的不该被当成"开始画框"
        if (IsWithinToolbar(e.GetPosition(Root)))
        {
            return;
        }

        if (e.ClickCount >= 2 && !_selection.IsEmpty && !_hasStarted)
        {
            // 双击红框 = 开始（与截图覆盖层"双击红框完成"同一手势）
            StartRequested?.Invoke(_screenIndex, RegionPhysical);
            return;
        }

        _dragging = true;
        _drawHadMotion = false;
        _dragStart = e.GetPosition(Root);

        // 第一次按下即宣告"本屏赢下这次选区"
        if (!_isOwner)
        {
            OwnershipTaken?.Invoke(_screenIndex);
        }

        _snapEnabled = false;
        CaptureMouse();
        e.Handled = true;
    }

    private void OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        Point current = e.GetPosition(Root);

        if (!_dragging)
        {
            // 未开始拖拽前：悬停吸附到光标下的窗口。
            // 🔴 已经手动画过一次选区后不再吸附 —— 否则用户把鼠标移向工具条时，
            //    途经别的窗口会把刚画好的选区**静默换掉**。
            if (_snapEnabled && !_hasDrawn && e.LeftButton == MouseButtonState.Released)
            {
                TrySnapToWindow();
            }

            return;
        }

        if (e.LeftButton == MouseButtonState.Released)
        {
            // 鼠标在别处抬起（拖出窗口 / 另一个屏抢了焦点）→ 主动收尾，避免粘住
            EndDrag(current);
            return;
        }

        if (Math.Abs(current.X - _dragStart.X) > 0.5 || Math.Abs(current.Y - _dragStart.Y) > 0.5)
        {
            _drawHadMotion = true;
        }

        ApplySelection(new Rect(_dragStart, current));
    }

    private void OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        EndDrag(e.GetPosition(Root));
        e.Handled = true;
    }

    private void EndDrag(Point end)
    {
        _dragging = false;
        ReleaseMouseCapture();

        if (_drawHadMotion)
        {
            ApplySelection(new Rect(_dragStart, end));
            _hasDrawn = true;
        }
        else if (_selection.IsEmpty)
        {
            // 空点击（没动过）且尚无选区：什么都不做，保留提示
            ClearVisual();
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);

        // 🔴 兜底：鼠标捕获可能被系统抢走（切窗口 / UAC 弹窗），
        //    不在这里复位的话 _dragging 会一直是 true，之后鼠标移动都在改选区。
        if (_dragging)
        {
            _dragging = false;
            if (_drawHadMotion)
            {
                _hasDrawn = true;
            }
        }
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
            ApplySelection(new Rect(localTl, localBr), notify: false);
            RenderSelection();
            return;
        }
    }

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

    // ------------------------------------------------------------------
    // 渲染
    // ------------------------------------------------------------------

    private void RebuildMask()
    {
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

    private void ApplySelection(Rect selection, bool notify = true)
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
        _ = notify;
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
        PlaceToolbar();
    }

    private void ClearVisual()
    {
        _selection = Rect.Empty;
        SelectionBorder.Visibility = Visibility.Collapsed;
        SizeTip.Visibility = Visibility.Collapsed;
        ToolBar.Visibility = Visibility.Collapsed;
        Hint.Visibility = Visibility.Visible;
        RebuildMask();
    }

    private void ShowSizeTip()
    {
        Rect physical = ToPhysical(_selection);
        SizeText.Text = $"{(int)Math.Round(physical.Width)} × {(int)Math.Round(physical.Height)}";
        SizeTip.Visibility = Visibility.Visible;

        SizeTip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        // 提示放选区左上内侧；选区太靠上就翻到内侧顶部下方
        double x = _selection.Left + 8;
        double y = _selection.Top + 8;
        x = Math.Min(x, Math.Max(0, Root.Width - SizeTip.DesiredSize.Width - 4));
        y = Math.Min(y, Math.Max(0, Root.Height - SizeTip.DesiredSize.Height - 4));
        Canvas.SetLeft(SizeTip, x);
        Canvas.SetTop(SizeTip, y);
    }

    /// <summary>
    /// 把工具条摆到选区下方；贴底时翻到选区内侧上方。
    /// </summary>
    /// <remarks>
    /// 🔴 用户贴着屏幕下边缘框选时，固定在"选区下方"的工具条会被推出可视区
    /// （点不到开始按钮），所以贴底时翻到选区内侧上方。
    /// </remarks>
    private void PlaceToolbar()
    {
        if (!_isOwner)
        {
            ToolBar.Visibility = Visibility.Collapsed;
            return;
        }

        ToolBar.Visibility = Visibility.Visible;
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
    }

    // ------------------------------------------------------------------
    // 工具条（代码构建）
    // ------------------------------------------------------------------

    private Button? _startButton;
    private Button? _pauseButton;
    private Button? _resumeButton;
    private Button? _finishButton;

    /// <summary>
    /// 是否已经开录（开录后工具条只剩暂停/恢复/完成/取消）。
    /// </summary>
    private bool _hasStarted;

    private void BuildToolbar()
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        NativeShellText text = NativeShellText.Current;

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
        _finishButton = MakeButton("\uE71A", text.RecordFinish, () => FinishRequested?.Invoke());
        Button cancelButton = MakeButton("\uE711", text.RecordCancel, () => Canceled?.Invoke());

        panel.Children.Add(_startButton);
        panel.Children.Add(MakeSeparator());
        panel.Children.Add(_pauseButton);
        panel.Children.Add(_resumeButton);
        panel.Children.Add(_finishButton);
        panel.Children.Add(MakeSeparator());
        panel.Children.Add(cancelButton);

        ToolBar.Child = panel;
        UpdateToolbar();
    }

    private static Button MakeButton(string glyph, string tip, Action onClick)
    {
        var button = new Button
        {
            Width = 34,
            Height = 30,
            Margin = new Thickness(2, 0, 2, 0),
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

    private static Border MakeSeparator() => new()
    {
        Width = 1,
        Height = 20,
        Margin = new Thickness(4, 0, 4, 0),
        Background = new SolidColorBrush(Color.FromRgb(0xD0, 0xD0, 0xD0)),
    };

    /// <summary>
    /// 按当前阶段刷新工具条按钮的可见性与可用性。
    /// </summary>
    private void UpdateToolbar()
    {
        bool selecting = _phase is RecorderPhase.Selecting;
        bool recording = _phase == RecorderPhase.Recording;
        bool paused = _phase == RecorderPhase.Paused;

        _hasStarted = recording || paused;

        if (_startButton is null || _pauseButton is null || _resumeButton is null || _finishButton is null)
        {
            return;
        }

        _startButton.Visibility = selecting ? Visibility.Visible : Visibility.Collapsed;
        _startButton.IsEnabled = selecting && !_selection.IsEmpty;

        _pauseButton.Visibility = recording ? Visibility.Visible : Visibility.Collapsed;
        _pauseButton.IsEnabled = recording;

        _resumeButton.Visibility = paused ? Visibility.Visible : Visibility.Collapsed;
        _resumeButton.IsEnabled = paused;

        _finishButton.Visibility = _hasStarted ? Visibility.Visible : Visibility.Collapsed;
        _finishButton.IsEnabled = _hasStarted;
    }

    private bool IsWithinToolbar(Point pointInRoot)
    {
        if (ToolBar.Visibility != Visibility.Visible || ToolBar.ActualWidth <= 0)
        {
            return false;
        }

        double left = Canvas.GetLeft(ToolBar);
        double top = Canvas.GetTop(ToolBar);
        return new Rect(left, top, ToolBar.ActualWidth, ToolBar.ActualHeight).Contains(pointInRoot);
    }

    // ------------------------------------------------------------------
    // DIP ↔ 物理像素（同截图覆盖层，用 PointToScreen/PointFromScreen 而非手算）
    // ------------------------------------------------------------------

    private Rect ToPhysical(Rect dips)
    {
        Point tl = PointToScreen(new Point(dips.Left, dips.Top));
        Point br = PointToScreen(new Point(dips.Right, dips.Bottom));
        return new Rect(tl.X, tl.Y, Math.Max(0, br.X - tl.X), Math.Max(0, br.Y - tl.Y));
    }

    private Rect ToDips(Rect physical)
    {
        Point tl = PointFromScreen(new Point(physical.Left, physical.Top));
        Point br = PointFromScreen(new Point(physical.Right, physical.Bottom));
        return new Rect(tl.X, tl.Y, Math.Max(0, br.X - tl.X), Math.Max(0, br.Y - tl.Y));
    }
}
