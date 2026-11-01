// 【模块】Yuandl.Services.Desktop/Views/GifCaptureWindow.xaml.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Yuandl.Platform.Interop;
using Yuandl.Platform.Shell;

namespace Yuandl.Services.Desktop.Views;

/// <summary>
/// GIF 录制的屏幕选区覆盖层。
/// </summary>
/// <remarks>
/// <para>
/// 录制工具条独立为 <see cref="GifToolbarWindow"/> 窗口（不在本窗口内做用户控件），
/// 原因是录制开始后本窗口要打开
/// **鼠标穿透**才能让用户操作桌面上的其他窗口，而穿透是窗口级属性 ——
/// 工具条留在同一个窗口里就会一起失去点击能力。
/// </para>
/// <para>
/// <b>坐标口径</b>：选区在窗口内用 DIP 维护，对外一律经
/// <see cref="Visual.PointToScreen"/> / <see cref="Visual.PointFromScreen"/>
/// 换算成**物理像素**。
/// 若用 <c>(this.Left + r.X) * dpiScale.DpiScaleX</c> 这类手算，在多显示器
/// DPI 不一致时必然算错（一个窗口只有一个 DPI 缩放）；<c>PointToScreen</c>
/// 由 WPF 按每台显示器各自的 DPI 完成换算，直接把这个坑绕开了。
/// </para>
/// <para>
/// 🔴 <b>选区不做 <c>+2 / -4</c> 像素补偿</b>：这类补偿是为了把红框自身的
/// 2 像素边框从选区里抠掉（<c>StrokeThickness=2</c> 沿边线居中，内外各占 1px）。
/// 本窗口整体被排除在屏幕捕获之外，边框根本不会进画面，补偿反而会让选区
/// 向内缩 2px、录出"边缘一圈被裁掉"的结果。
/// </para>
/// </remarks>
public partial class GifCaptureWindow : Window
{
    /// <summary>
    /// 选区最小边长（DIP）。
    /// </summary>
    private const double MinSelectionSize = 4;

    /// <summary>
    /// 缩放手柄边长（DIP）。
    /// </summary>
    private const double HandleSize = 10;

    private const double HandleHalf = HandleSize / 2;

    /// <summary>
    /// 当前选区（窗口内 DIP）。<see cref="Rect.Empty"/> 表示没有选区。
    /// </summary>
    private Rect _selection = Rect.Empty;

    /// <summary>
    /// 可见顶层窗口的矩形（**物理**像素），用于"光标停在窗口上直接框住它"。
    /// </summary>
    private List<Rect> _windowRects = [];

    private DragMode _dragMode = DragMode.None;
    private HandleKind _resizeKind = HandleKind.None;
    private Point _dragStart;
    private Rect _dragOrigin;

    /// <summary>
    /// 是否已经处理过一次框选 —— 决定还要不要做窗口吸附。
    /// </summary>
    private bool _hasSelection;

    /// <summary>
    /// 是否允许"光标停在窗口上即框住它"的吸附。
    /// </summary>
    /// <remarks>
    /// 用户一旦**手工拖拽**出过选区，吸附就自动关闭 —— 否则鼠标一移出选区，
    /// 刚画好的框又会被吸附逻辑改写，用户会觉得"框不住"。
    /// 想重新回去用吸附，把选区拖到不成立（小于最小边长）即可。
    /// </remarks>
    private bool _snapEnabled = true;

    /// <summary>
    /// 是否处于录制态（此时遮罩/提示/手柄全部隐藏）。
    /// </summary>
    private bool _recording;

    /// <summary>
    /// 选区变化（物理像素）。
    /// </summary>
    public event Action<Rect>? RegionChanged;

    /// <summary>
    /// 用户在选区外按下右键 / 按 Esc —— 请求取消整个会话。
    /// </summary>
    public event Action? CancelRequested;

    public GifCaptureWindow()
    {
        InitializeComponent();

        // 原生窗口文案一律取前端推来的快照（宿主不维护 i18n 资源）
        NativeShellText text = NativeShellText.Current;
        CaptureSelectHintText.Text = text.CaptureSelectHint;
        CaptureDetailHintText.Text = text.GifCaptureHint;

        Loaded += OnLoaded;
        PreviewKeyDown += OnPreviewKeyDown;
        PreviewMouseRightButtonDown += (_, _) => CancelRequested?.Invoke();
        PreviewMouseLeftButtonDown += OnPreviewMouseLeftButtonDown;
        PreviewMouseLeftButtonUp += OnPreviewMouseLeftButtonUp;
        PreviewMouseMove += OnPreviewMouseMove;
        MouseLeave += OnMouseLeave;
    }

    /// <summary>
    /// 当前选区（物理像素）；没有选区时返回 <see cref="Rect.Empty"/>。
    /// </summary>
    public Rect RegionPhysical => _selection.IsEmpty ? Rect.Empty : ToPhysical(_selection);

    /// <summary>
    /// 当前选区（窗口内 DIP），供工具条定位。
    /// </summary>
    public Rect SelectionDips => _selection;

    /// <summary>
    /// <c>Window.Loaded</c> 事件处理：对齐画布尺寸并把键盘焦点抓到覆盖层（收 Esc）。
    /// </summary>
    /// <param name="sender">事件源（本窗口）。</param>
    /// <param name="e">路由事件参数。</param>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        SyncCanvasSize();
        Focus();
    }

    /// <summary>
    /// 把画布尺寸对齐到窗口，并重建遮罩。
    /// </summary>
    private void SyncCanvasSize()
    {
        Root.Width = Math.Max(1, ActualWidth);
        Root.Height = Math.Max(1, ActualHeight);

        // 首屏提示居中
        Hint.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(Hint, Math.Max(0, (Root.Width - Hint.DesiredSize.Width) / 2));
        Canvas.SetTop(Hint, Math.Max(0, Root.Height * 0.32));

        RebuildMask();
    }

    /// <summary>
    /// 重建遮罩：整屏矩形 **减去** 选区矩形（<see cref="GeometryCombineMode.Exclude"/>）。
    /// </summary>
    /// <remarks>
    /// 遮罩直接用 <see cref="Path"/> 填 <c>CombinedGeometry</c> 挖空，
    /// 不走 <c>VisualBrush</c> 包 Canvas：后者多一层视觉树、且 VisualBrush
    /// 会把内容按一个固定 DPI 栅格化，多屏缩放不一致时边缘会错位。
    /// 直接用 <see cref="Path"/> 填组合几何，少一层、也更准。
    /// </remarks>
    private void RebuildMask()
    {
        Rect full = new(0, 0, Root.Width, Root.Height);

        if (_recording)
        {
            Mask.Data = Geometry.Empty;
            return;
        }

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

    // 选区设置

    /// <summary>
    /// 设置选区：夹回窗口边界，小于最小边长时清空，其余重画红框/手柄/提示。
    /// </summary>
    /// <param name="selection">新选区（窗口内 DIP）。</param>
    /// <param name="notify">是否触发 <see cref="RegionChanged"/>（吸附预览时传 <c>false</c> 避免抖动）。</param>
    private void ApplySelection(Rect selection, bool notify = true)
    {
        // 与整屏求交，防止拖到屏幕外
        Rect bounds = new(0, 0, Root.Width, Root.Height);
        Rect clamped = Rect.Intersect(selection, bounds);

        if (clamped.Width < MinSelectionSize || clamped.Height < MinSelectionSize)
        {
            _selection = Rect.Empty;
            ClearVisual();
            return;
        }

        _selection = clamped;
        _hasSelection = true;
        RenderSelection();

        if (notify)
        {
            RegionChanged?.Invoke(ToPhysical(_selection));
        }
    }

    /// <summary>
    /// 清空选区并复位视觉。
    /// </summary>
    private void ClearSelection()
    {
        _selection = Rect.Empty;
        ClearVisual();
        RegionChanged?.Invoke(Rect.Empty);
    }

    private void ClearVisual()
    {
        SelectionBorder.Visibility = Visibility.Collapsed;
        Handles.Visibility = Visibility.Collapsed;
        SizeTip.Visibility = Visibility.Collapsed;

        if (!_recording)
        {
            Hint.Visibility = Visibility.Visible;
        }

        RebuildMask();
    }

    /// <summary>
    /// 按当前选区摆放红框、手柄与尺寸提示。
    /// </summary>
    private void RenderSelection()
    {
        Rect r = _selection;

        Canvas.SetLeft(SelectionBorder, r.Left);
        Canvas.SetTop(SelectionBorder, r.Top);
        SelectionBorder.Width = Math.Max(0, r.Width);
        SelectionBorder.Height = Math.Max(0, r.Height);
        SelectionBorder.Visibility = Visibility.Visible;

        SizeText.Text = $"{(int)Math.Round(r.Width)} × {(int)Math.Round(r.Height)}";
        SizeTip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(SizeTip, r.Left + (r.Width - SizeTip.DesiredSize.Width) / 2);
        Canvas.SetTop(SizeTip, r.Top + (r.Height - SizeTip.DesiredSize.Height) / 2);
        SizeTip.Visibility = Visibility.Visible;

        if (_recording)
        {
            Handles.Visibility = Visibility.Collapsed;
        }
        else
        {
            LayoutHandles(r);
            Handles.Visibility = _hasSelection ? Visibility.Visible : Visibility.Collapsed;
            Hint.Visibility = Visibility.Collapsed;
        }

        RebuildMask();
    }

    /// <summary>
    /// 按选区四角与四边重建 8 个缩放手柄（窗口内 DIP 坐标）。
    /// </summary>
    /// <param name="r">当前选区（窗口内 DIP），手柄中心落在其角点与边中点上。</param>
    private void LayoutHandles(Rect r)
    {
        Handles.Children.Clear();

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
                Stroke = new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D)),
                StrokeThickness = 1,
                Cursor = CursorFor(kind),
                Tag = kind,
                RadiusX = 2,
                RadiusY = 2,
            };

            Canvas.SetLeft(handle, center.X - HandleHalf);
            Canvas.SetTop(handle, center.Y - HandleHalf);
            Handles.Children.Add(handle);
        }
    }

    /// <summary>
    /// 取某方位手柄的中心点。
    /// </summary>
    /// <param name="kind">手柄方位。</param>
    /// <param name="r">当前选区（窗口内 DIP）。</param>
    /// <returns>手柄中心（窗口内 DIP）：角手柄在选区角点，边手柄在对应边中点。</returns>
    private static Point HandleCenter(HandleKind kind, Rect r) => kind switch
    {
        HandleKind.TopLeft => new Point(r.Left, r.Top),
        HandleKind.Top => new Point(r.Left + r.Width / 2, r.Top),
        HandleKind.TopRight => new Point(r.Right, r.Top),
        HandleKind.Right => new Point(r.Right, r.Top + r.Height / 2),
        HandleKind.BottomRight => new Point(r.Right, r.Bottom),
        HandleKind.Bottom => new Point(r.Left + r.Width / 2, r.Bottom),
        HandleKind.BottomLeft => new Point(r.Left, r.Bottom),
        HandleKind.Left => new Point(r.Left, r.Top + r.Height / 2),
        _ => new Point(r.Left, r.Top),
    };

    /// <summary>
    /// 取某方位手柄对应的光标（四角为斜向缩放、四边为单向缩放）。
    /// </summary>
    /// <param name="kind">手柄方位。</param>
    /// <returns>与该方位拖拽方向一致的系统光标。</returns>
    private static Cursor CursorFor(HandleKind kind) => kind switch
    {
        HandleKind.TopLeft or HandleKind.BottomRight => Cursors.SizeNWSE,
        HandleKind.TopRight or HandleKind.BottomLeft => Cursors.SizeNESW,
        HandleKind.Top or HandleKind.Bottom => Cursors.SizeNS,
        HandleKind.Left or HandleKind.Right => Cursors.SizeWE,
        _ => Cursors.Arrow,
    };

    // 鼠标交互

    /// <summary>
    /// <see cref="UIElement.MouseLeave"/> 事件处理：非拖拽且未录制时把光标恢复为十字（拖拽中被捕获不会触发本事件）。
    /// </summary>
    /// <param name="sender">事件源（本窗口）。</param>
    /// <param name="e">鼠标事件参数。</param>
    private void OnMouseLeave(object sender, MouseEventArgs e)
    {
        if (!_recording && _dragMode == DragMode.None)
        {
            Root.Cursor = Cursors.Cross;
        }
    }

    /// <summary>
    /// <see cref="UIElement.PreviewMouseLeftButtonDown"/> 事件处理：判定拖拽模式（调手柄=缩放 / 选区内=移动 / 其余=新画框）并抓取鼠标捕获。
    /// </summary>
    /// <param name="sender">事件源（本窗口）。</param>
    /// <param name="e">鼠标按钮事件参数（命中手柄时标记已处理）。</param>
    private void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_recording)
        {
            return;
        }

        _dragStart = e.GetPosition(this);

        if (e.OriginalSource is Rectangle { Tag: HandleKind kind } && kind != HandleKind.None)
        {
            _dragMode = DragMode.Resize;
            _resizeKind = kind;
            _dragOrigin = _selection;
            e.Handled = true;
        }
        else if (!_selection.IsEmpty && _selection.Contains(_dragStart))
        {
            _dragMode = DragMode.Move;
            _dragOrigin = _selection;
        }
        else
        {
            // 一旦手工拖拽，就关闭"窗口吸附"，把手动意图放在最高优先级
            _snapEnabled = false;
            _dragMode = DragMode.Draw;
            _dragOrigin = new Rect(_dragStart, _dragStart);
        }

        // 🔴 三种模式都必须抓鼠标捕获。此前只有 Draw/Move 抓了，Resize 分支提前 return ——
        // 控制条钉在选区右下角、每次 RegionChanged 都会跳到新位置，拖角时它正好追在光标
        // 底下：松开的 MouseUp 落在控制条窗口上，覆盖层永远收不到"松开"，_dragMode 卡死
        // 在 Resize → 区域一直跟着鼠标、光标停在调整大小状态（用户反馈：拖角后无法释放）。
        // 抓了捕获之后，后续 MouseMove/MouseUp 一律路由到本窗口，与光标落点无关。
        CaptureMouse();
    }

    /// <summary>
    /// <see cref="UIElement.PreviewMouseLeftButtonUp"/> 事件处理：结束拖拽、释放鼠标捕获，并按需放开窗口吸附。
    /// </summary>
    /// <param name="sender">事件源（本窗口）。</param>
    /// <param name="e">鼠标按钮事件参数。</param>
    private void OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragMode == DragMode.None)
        {
            return;
        }

        // 点一下不拖（选区尺寸不足以成立）时 ApplySelection 已经把选区清空了，
        // 这里不需要额外判断 —— 顺带把吸附能力放开，方便用户改回"框住某个窗口"
        if (_selection.IsEmpty)
        {
            _hasSelection = false;
            _snapEnabled = true;
        }

        _dragMode = DragMode.None;
        _resizeKind = HandleKind.None;
        Root.Cursor = Cursors.Cross;
        ReleaseMouseCapture();
    }

    /// <summary>
    /// 捕获被外力夺走（进入录制态 / 窗口属性变化 / 其它窗口抢捕获）时强制结束拖拽 ——
    /// 兜底防止出现"区域粘在鼠标上"的死态。正常松开的路径先清 <see cref="_dragMode"/>
    /// 再 <c>ReleaseMouseCapture()</c>，走到这里时已经是空操作。
    /// </summary>
    /// <param name="e">鼠标事件参数（未使用，仅透传给基类）。</param>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_dragMode != DragMode.None)
        {
            _dragMode = DragMode.None;
            _resizeKind = HandleKind.None;
            if (!_recording)
            {
                Root.Cursor = Cursors.Cross;
            }
        }
    }

    /// <summary>
    /// <see cref="UIElement.PreviewMouseMove"/> 事件处理：拖拽中按模式更新选区；未拖拽时切手柄光标或做窗口吸附。
    /// </summary>
    /// <param name="sender">事件源（本窗口）。</param>
    /// <param name="e">鼠标事件参数（位置取窗口内 DIP）。</param>
    private void OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        Point p = e.GetPosition(this);

        if (_recording)
        {
            return;
        }

        switch (_dragMode)
        {
            case DragMode.Draw:
                ApplySelection(new Rect(_dragStart, p));
                return;

            case DragMode.Move:
                ApplySelection(Translate(_dragOrigin, p - _dragStart));
                return;

            case DragMode.Resize:
                ApplySelection(Resize(_dragOrigin, _resizeKind, p));
                return;
        }

        // 未拖拽：手柄上换光标；否则尝试"窗口吸附"
        if (e.OriginalSource is Rectangle { Tag: HandleKind hover } && hover != HandleKind.None)
        {
            Root.Cursor = CursorFor(hover);
            return;
        }

        if (!_selection.IsEmpty && _selection.Contains(p))
        {
            Root.Cursor = Cursors.SizeAll;
            return;
        }

        Root.Cursor = Cursors.Cross;

        // 光标停在某个顶层窗口上 → 直接把它的矩形当选区。
        // ⚠️ 只在"还没手工框过"时做吸附：若任何时候都吸附、没命中就把选区清掉，
        // 手工拖出来的框只要鼠标一移开就会消失。
        if (_snapEnabled && !_selection.Contains(p))
        {
            Point physical = PointToScreen(p);
            Rect? hit = TopLevelWindows.FindContaining((int)physical.X, (int)physical.Y, _windowRects);

            if (hit is { } rect)
            {
                ApplySelection(ToDips(rect));
            }
        }
    }

    /// <summary>
    /// <see cref="UIElement.PreviewKeyDown"/> 事件处理：Esc 触发 <see cref="CancelRequested"/>（在 UI 线程上、 tunneling 阶段优先于子元素处理）。
    /// </summary>
    /// <param name="sender">事件源（本窗口）。</param>
    /// <param name="e">按键事件参数（Esc 时标记已处理）。</param>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CancelRequested?.Invoke();
        }
    }

    /// <summary>
    /// 平移选区（移动拖拽用，保持尺寸不变）。
    /// </summary>
    /// <param name="origin">拖拽起始时的选区（窗口内 DIP）。</param>
    /// <param name="delta">相对按下点的位移（窗口内 DIP）。</param>
    /// <returns>平移后的选区（窗口内 DIP，是否越界由 <see cref="ApplySelection"/> 夹取）。</returns>
    private static Rect Translate(Rect origin, Vector delta) =>
        new(origin.Location + delta, origin.Size);

    /// <summary>
    /// 按被拖拽的手柄方位调整选区边缘（支持反向拖拽：拖过头时自动翻转矩形）。
    /// </summary>
    /// <param name="origin">拖拽起始时的选区（窗口内 DIP）。</param>
    /// <param name="kind">正在拖拽的手柄方位。</param>
    /// <param name="current">当前光标位置（窗口内 DIP）。</param>
    /// <returns>调整后的选区（窗口内 DIP，保证宽高非负）。</returns>
    private static Rect Resize(Rect origin, HandleKind kind, Point current)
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

        // 拖过头就翻转 —— 允许"反向拖拽"
        return new Rect(
            Math.Min(left, right),
            Math.Min(top, bottom),
            Math.Abs(right - left),
            Math.Abs(bottom - top));
    }

    // 录制态切换

    /// <summary>
    /// 进入录制态：清掉遮罩与尺寸提示，保留红框（用户需要知道在录哪块），
    /// 并打开鼠标穿透。
    /// </summary>
    public void EnterRecordingVisual()
    {
        _recording = true;

        // 兜底：录制开启瞬间不允许残留拖拽态（否则穿透 + 卡死的 _dragMode 会留出死态）
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }

        _dragMode = DragMode.None;
        _resizeKind = HandleKind.None;

        Hint.Visibility = Visibility.Collapsed;
        SizeTip.Visibility = Visibility.Collapsed;
        Handles.Visibility = Visibility.Collapsed;
        Mask.Data = Geometry.Empty;
        SelectionBorder.Visibility = Visibility.Visible;
        Root.Cursor = Cursors.Arrow;

        // 铺满整屏的窗口若不可穿透，用户就没法操作其他程序去制造"要录的画面"
        WindowHitTest.SetClickThrough(this, true);
    }

    /// <summary>
    /// 退出录制态：恢复遮罩与手柄，并关掉鼠标穿透。
    /// </summary>
    public void ExitRecordingVisual()
    {
        _recording = false;

        WindowHitTest.SetClickThrough(this, false);
        Root.Cursor = Cursors.Cross;

        if (!_selection.IsEmpty)
        {
            RenderSelection();
        }
        else
        {
            ClearVisual();
        }
    }

    /// <summary>
    /// 刷新窗口吸附用的顶层窗口清单（每次开始一次会话时调）。
    /// </summary>
    public void RefreshWindowRects() => _windowRects = TopLevelWindows.VisibleRects();

    // DIP ↔ 物理像素

    /// <summary>
    /// 窗口内 DIP 矩形 → 物理像素矩形（经 <see cref="Visual.PointToScreen"/>，多屏 DPI 不一致时也准确）。
    /// </summary>
    /// <param name="dips">窗口内 DIP 矩形。</param>
    /// <returns>物理像素矩形（虚拟屏幕坐标，即屏幕捕获与录制引擎用的口径）。</returns>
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
    /// 尺寸变化（多屏热插拔）时重新对齐画布与遮罩。
    /// </summary>
    /// <param name="info">尺寸变化明细（新旧尺寸）；本方法只用其触发时机，不读取具体数值。</param>
    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        SyncCanvasSize();

        if (!_selection.IsEmpty)
        {
            RenderSelection();
        }
    }

    /// <summary>
    /// 拖拽模式。
    /// </summary>
    private enum DragMode
    {
        None,
        Draw,
        Move,
        Resize,
    }

    /// <summary>
    /// 缩放手柄方位（同时用作 <c>Tag</c>）。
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
