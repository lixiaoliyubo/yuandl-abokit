// 【模块】Yuandl.Services.Desktop/Views/ScreenCutOverlayWindow.xaml.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Yuandl.Platform.Interop;
using Yuandl.Services.Desktop.ScreenCut;
using Yuandl.Platform.Shell;

namespace Yuandl.Services.Desktop.Views;

/// <summary>
/// 截图标注覆盖层。
/// </summary>
/// <remarks>
/// <para>
/// <b>结构</b>："选区 + 标注 + 工具条"都在同一个分层窗口里
/// （截图期间覆盖层**不需要**鼠标穿透，用户就是在覆盖层上完成全部操作）。
/// 工具条是代码构建的 <see cref="Border"/> + <see cref="Popup"/>，元素少且不需要 XAML 数据模板。
/// </para>
/// <para>
/// <b>坐标口径</b>：选区在窗口内用 DIP 维护；对外（抓屏）一律经
/// <see cref="Visual.PointToScreen"/> 换算成物理像素。
/// 若用 <c>(Left + r.X) * dpiScale.DpiScaleX</c> 手算，多显示器 DPI 不一致时必然算错。
/// </para>
/// <para>
/// <b>标注元素</b>：
/// 矩形 = <see cref="Border"/>（<see cref="Border.BorderThickness"/> = 粗细）；
/// 椭圆 = <see cref="Ellipse"/>（透明填充 + 描边）；箭头 = <see cref="Control"/> +
/// <c>ArrowTemplate</c>（杆 + 三角头，宽度 = 起止点距离、下限 15）；
/// 直线 = <see cref="Polyline"/>（自由手绘、圆头圆角）；文本 = <see cref="Border"/> 包
/// <see cref="TextBox"/>（宋体、无边框、透明背景、失焦空白即移除）。
/// </para>
/// <para>
/// 🔴 <b>"0 尺寸"钳制怪癖</b>：当拖拽超出的部分
/// 达到选区边界时（<c>drawRect.Width + |drawRect.Left - selLeft| &gt;= selWidth</c>），
/// **既不设宽也不设高**，元素保持 0 尺寸。
/// </para>
/// </remarks>
public partial class ScreenCutOverlayWindow : Window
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
    /// 手柄允许的最小选区边长。
    /// </summary>
    private const double MinResizeSize = 20;

    /// <summary>
    /// 当前选区（窗口内 DIP）。<see cref="Rect.Empty"/> 表示没有选区。
    /// </summary>
    private Rect _selection = Rect.Empty;

    /// <summary>
    /// 可见顶层窗口的矩形（物理像素），用于"光标停在窗口上直接框住它"。
    /// </summary>
    private List<Rect> _windowRects = [];

    private DragMode _dragMode = DragMode.None;
    private HandleKind _resizeKind = HandleKind.None;
    private Point _dragStart;
    private Rect _dragOrigin;

    /// <summary>
    /// 是否已经**完成过一次画框拖拽** —— 决定后续按下的分支：
    /// 未完成前按下一律画框（悬停吸附的窗口矩形只是预选，会被拖拽覆盖）；
    /// 完成后点选区内 = 移动 / 画标注，点选区外 = 忽略。
    /// </summary>
    /// <remarks>⚠️ 不能用「<see cref="_selection"/> 非空」代替：悬停吸附也会填选区，
    /// 若据此判"已有选区"，首次按下会被误判成移动窗口矩形而不是画框。</remarks>
    private bool _hasDrawn;

    /// <summary>
    /// 本次画框拖拽期间鼠标是否真的动过。
    /// </summary>
    private bool _drawHadMotion;

    /// <summary>
    /// 悬停吸附开关：只在第一次按下之前为 true；
    /// 按下后不复位，吸附就此关闭。
    /// </summary>
    private bool _snapEnabled = true;

    /// <summary>
    /// 当前标注工具（<see cref="CutTool"/>）。
    /// </summary>
    private CutTool _tool = CutTool.Default;

    /// <summary>
    /// 选中的标注元素（Delete 键删除的就是它）。
    /// </summary>
    private FrameworkElement? _selectedElement;

    // 当前正在绘制的元素（松开鼠标后置空；
    // 🔴 文本编辑器 _textEditor 例外 —— 它跨点击存活到显式提交，见 CommitTextEditor）
    private Polyline? _polyline;
    private Border? _borderRectangle;
    private Ellipse? _drawEllipse;
    private Control? _controlArrow;
    private Image? _mosaicImage;

    /// <summary>
    /// 文本标注的锚点 Y（SizeChanged 时把文本框拉回选区内）。
    /// </summary>
    private double _textAnchorY;

    // 工具条状态
    private Color _color = Color.FromRgb(225, 0, 0);
    private int _penWidth = 1;
    private int _fontSize = 14;

    private static readonly Color[] PaletteColors =
    {
        Color.FromRgb(255, 0, 255),   // Magenta
        Color.FromRgb(0, 255, 0),     // Lime
        Color.FromRgb(255, 255, 0),   // Yellow
        Color.FromRgb(0, 0, 255),     // Blue
        Color.FromRgb(128, 128, 0),   // Olive
        Color.FromRgb(128, 0, 0),     // Maroon
        Color.FromRgb(0, 0, 139),     // DarkBlue
        Color.FromRgb(255, 255, 255), // White
        Color.FromRgb(34, 139, 34),   // ForestGreen
        Color.FromRgb(211, 211, 211), // LightGray
        Color.FromRgb(128, 0, 128),   // Purple
        Color.FromRgb(255, 0, 0),     // Red
        Color.FromRgb(128, 128, 128), // Gray
        Color.FromRgb(0, 0, 0),       // Black
    };

    private static readonly int[] FontSizes = { 8, 9, 10, 11, 12, 14, 16, 18, 20, 24, 28 };

    /// <summary>
    /// 截图完成（把成品位图交给会话层）。
    /// </summary>
    public event Action<System.Drawing.Bitmap>? Completed;

    /// <summary>
    /// 用户取消（Esc / 右键 / 工具条「退出」）。
    /// </summary>
    public event Action? Canceled;

    /// <summary>
    /// 标注图已保存到文件（存完即收尾，不走完成回调）。
    /// </summary>
    public event Action<string>? Saved;

    public ScreenCutOverlayWindow()
    {
        InitializeComponent();

        // 原生窗口文案一律取前端推来的快照（宿主不维护 i18n 资源）
        NativeShellText text = NativeShellText.Current;
        CaptureSelectHintText.Text = text.ScreenCutSelectHint;
        CaptureDetailHintText.Text = text.ScreenCutCaptureHint;

        BuildToolbar();
        BuildPopupContent();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        PreviewKeyDown += OnPreviewKeyDown;
        PreviewMouseRightButtonDown += (_, _) => Canceled?.Invoke();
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
    /// 把整屏冻结快照铺到窗口上（会话层在 Show 之前抓好）。
    /// </summary>
    /// <param name="snapshot">已冻结的整屏快照（物理像素铺满 <see cref="TargetPhysicalRect"/>）；覆盖层直接当背景图用它，不持有所有权。</param>
    public void SetSnapshot(ImageSource snapshot) => BackgroundImage.Source = snapshot;

    /// <summary>
    /// 本窗口应覆盖的物理屏幕矩形（虚拟桌面并集）。
    /// </summary>
    /// <remarks>
    /// 会话层先按"物理矩形当 DIP"粗摆窗口（让它落在目标显示器上），
    /// <see cref="OnSourceInitialized"/> 再用窗口自己的 DPI 把它换算成准确的 DIP 矩形
    /// —— 这样 BackgroundImage（按物理矩形抓的快照）与窗口 DIP 尺寸严格 1:1，
    /// 选区 → 物理像素的换算（<see cref="ToPhysical"/>）才不会错位。
    /// </remarks>
    public Rect TargetPhysicalRect { get; set; }

    /// <summary>
    /// 重写 <c>OnSourceInitialized</c>：拿到 HWND 后按本窗口的 DPI
    /// 把 <see cref="TargetPhysicalRect"/>（物理像素）换算成 DIP 重新摆位。
    /// </summary>
    /// <remarks>
    /// UI 线程回调。换算失败（如 <c>PresentationSource</c> 尚不可用）时**保留**会话层
    /// 「物理当 DIP」的粗摆值，不抛异常。
    /// </remarks>
    /// <param name="e">源初始化事件参数（传给基类）。</param>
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
            // PresentationSource 尚不可用等极端情况：保留"物理当 DIP"的粗摆值
            // （100% 缩放下两者一致；缩放环境下选区可能偏移，但不会崩）
        }
    }

    /// <summary>
    /// 刷新窗口吸附用的顶层窗口清单。
    /// </summary>
    public void RefreshWindowRects() => _windowRects = TopLevelWindows.VisibleRects();

    // 生命周期

    /// <summary>
    /// <see cref="FrameworkElement.Loaded"/> 处理器：把快照、画布、提示块对齐到实际尺寸，
    /// 重建遮罩并抢键盘焦点（否则 Esc / 快捷键不生效）。
    /// </summary>
    /// <param name="sender">事件源（本窗口）。</param>
    /// <param name="e">路由事件参数。</param>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        BackgroundImage.Width = Math.Max(1, ActualWidth);
        BackgroundImage.Height = Math.Max(1, ActualHeight);
        Root.Width = Math.Max(1, ActualWidth);
        Root.Height = Math.Max(1, ActualHeight);

        Hint.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(Hint, Math.Max(0, (Root.Width - Hint.DesiredSize.Width) / 2));
        Canvas.SetTop(Hint, Math.Max(0, Root.Height * 0.32));

        RebuildMask();
        Focus();
    }

    /// <summary>
    /// <see cref="FrameworkElement.Unloaded"/> 处理器：断开对快照的引用，让位图能被回收。
    /// </summary>
    /// <param name="sender">事件源（本窗口）。</param>
    /// <param name="e">路由事件参数。</param>
    private void OnUnloaded(object sender, RoutedEventArgs e) => BackgroundImage.Source = null;

    /// <summary>
    /// 尺寸变化（多屏热插拔）时重新对齐画布、快照与遮罩。
    /// </summary>
    /// <param name="info">尺寸变化信息（DIP，窗口坐标）；未加载时直接返回，避免初始化阶段空引用。</param>
    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        if (!IsLoaded)
        {
            return;
        }

        BackgroundImage.Width = Math.Max(1, ActualWidth);
        BackgroundImage.Height = Math.Max(1, ActualHeight);
        Root.Width = Math.Max(1, ActualWidth);
        Root.Height = Math.Max(1, ActualHeight);
        RebuildMask();

        if (!_selection.IsEmpty)
        {
            RenderSelection();
        }
    }

    // 选区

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

    /// <summary>
    /// 提交新选区：钳到窗口范围内，过小则**保留原选区**（不清空），并重绘边框、手柄与遮罩。
    /// </summary>
    /// <param name="selection">候选选区（DIP，窗口坐标系，左上原点）。</param>
    /// <param name="notify">是否同步重排工具条并写诊断日志；拖拽每帧传 <c>false</c>，定稿时传 <c>true</c>。</param>
    private void ApplySelection(Rect selection, bool notify = true)
    {
        Rect bounds = new(0, 0, Root.Width, Root.Height);
        Rect clamped = Rect.Intersect(selection, bounds);

        if (clamped.Width < MinSelectionSize || clamped.Height < MinSelectionSize)
        {
            // 🔴 不足最小尺寸时**不得清掉既有选区**：吸附进来的窗口矩形 + 一次 1~3px 的
            //    误点击（走 Draw 分支）会把选区清空，再叠加"点框外 return"整个会话就卡死
            //    （用户实测：自动获取区域后点中间 → 边框消失、无法截图）。
            //    空点击（pointStart==pointEnd）等价于提前 return，选区原地保留。
            if (_selection.IsEmpty)
            {
                ClearVisual();
            }

            return;
        }

        _selection = clamped;
        _mosaicSource = null; // 选区变了，马赛克缓存失效
        RenderSelection();

        if (notify)
        {
            // 同步裁剪几何与工具条位置
            RebuildMask();
            EditBarPosition();
            LogToolbarGeometry(); // e2e 定位用（只在选区定稿时记一次；见方法注释）
        }
    }

    private void ClearVisual()
    {
        SelectionBorder.Visibility = Visibility.Collapsed;
        Handles.Visibility = Visibility.Collapsed;
        SizeTip.Visibility = Visibility.Collapsed;
        ToolBar.Visibility = Visibility.Collapsed;
        ColorPopup.IsOpen = false;
        Hint.Visibility = Visibility.Visible;
        RebuildMask();
    }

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
        // 提示块挂在选区中心
        Canvas.SetLeft(SizeTip, r.Left + (r.Width - SizeTip.DesiredSize.Width) / 2);
        Canvas.SetTop(SizeTip, r.Top + (r.Height - SizeTip.DesiredSize.Height) / 2);
        SizeTip.Visibility = Visibility.Visible;

        LayoutHandles(r);
        Handles.Visibility = Visibility.Visible;
        Hint.Visibility = Visibility.Collapsed;

        RebuildMask();
    }

    /// <summary>
    /// 按选区重排八个缩放手柄（10×10 白底红边小方块，中心落在选区边/角上）。
    /// </summary>
    /// <param name="r">选区矩形（DIP，窗口坐标），决定各手柄中心位置。</param>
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
                Stroke = Brushes.Red,
                StrokeThickness = 1,
                Cursor = CursorFor(kind),
                Tag = kind,
            };

            Canvas.SetLeft(handle, center.X - HandleHalf);
            Canvas.SetTop(handle, center.Y - HandleHalf);
            Handles.Children.Add(handle);
        }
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
    /// 把工具条摆到选区下方（放不下就贴着选区上方）。
    /// </summary>
    private void EditBarPosition()
    {
        if (_selection.IsEmpty)
        {
            return;
        }

        ToolBar.Visibility = Visibility.Visible;
        ToolBar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        double toolWidth = ToolBar.DesiredSize.Width;
        double toolHeight = ToolBar.DesiredSize.Height;

        Canvas.SetLeft(ToolBar, _selection.X + _selection.Width - toolWidth);

        double y = Canvas.GetTop(SelectionBorder) + SelectionBorder.ActualHeight + toolHeight + 24;
        if (y > Root.ActualHeight && Canvas.GetTop(SelectionBorder) > toolHeight)
        {
            y = Canvas.GetTop(SelectionBorder) - toolHeight - 8;
        }
        else if (y > Root.ActualHeight && Canvas.GetTop(SelectionBorder) < toolHeight)
        {
            y = SelectionBorder.ActualHeight - toolHeight - 8;
        }
        else
        {
            y = Canvas.GetTop(SelectionBorder) + SelectionBorder.ActualHeight + 8;
        }

        Canvas.SetTop(ToolBar, y);
    }

    /// <summary>
    /// 把工具条与各按钮的**物理屏幕中心**写入诊断日志（e2e 用）。
    /// </summary>
    /// <remarks>
    /// 覆盖层是 WPF 窗口，CDP 够不着 → "点某个工具按钮"只能靠 <c>SendInput</c> 真注入，
    /// 而按钮位置取决于选区尺寸/位置（工具条右对齐选区右缘、贴选区下方），
    /// 静态算不出来。这里把实际落点记一次（只在选区定稿后调用，不是拖拽中的
    /// 每一帧），供 <c>tools/verify-screencut-drive.mjs</c> 读取。
    /// </remarks>
    private void LogToolbarGeometry()
    {
        try
        {
            ToolBar.UpdateLayout();
            Point origin = ToolBar.PointToScreen(new Point(0, 0));
            StringBuilder sb = new();
            sb.Append("[截图] ToolBar=")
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
                        sb.Append(" | ").Append((fe as ContentControl)?.ToolTip).Append('=')
                          .Append((p.X + (fe.ActualWidth / 2)).ToString("F0")).Append(',')
                          .Append((p.Y + (fe.ActualHeight / 2)).ToString("F0"));
                    }
                }
            }

            AppLog.Info(sb.ToString());
        }
        catch (Exception ex)
        {
            AppLog.Info($"[截图] ToolBar 诊断失败：{ex.Message}");
        }
    }

    // 鼠标交互

    /// <summary>
    /// <see cref="UIElement.MouseLeave"/> 处理器：非拖拽状态下把光标恢复成十字准星（UI 线程回调）。
    /// </summary>
    /// <param name="sender">事件源（根画布）。</param>
    /// <param name="e">鼠标事件参数。</param>
    private void OnMouseLeave(object sender, MouseEventArgs e)
    {
        if (_dragMode == DragMode.None)
        {
            Root.Cursor = Cursors.Cross;
        }
    }

    /// <summary>
    /// <see cref="UIElement.PreviewMouseLeftButtonDown"/> 处理器（UI 线程）：按命中的对象分派手势 ——
    /// 双击红框=完成、点工具条/Popup=放行、点标注元素=选中、点手柄=缩放、首次按下=画框、选区内=按当前工具标注或移动。
    /// </summary>
    /// <remarks>
    /// 命中顺序有强约束：chrome → 文本提交 → 标注元素 → 手柄 → 首次画框 → 区内工具/移动，
    /// 调整顺序会引入"点框外锁死"「点哪都在输入」等已知缺陷。
    /// </remarks>
    /// <param name="sender">事件源（本窗口）。</param>
    /// <param name="e">鼠标按键事件参数（含 <c>ClickCount</c> 与原始命中元素）。</param>
    private void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        Point p = e.GetPosition(this);

        // 按下首行即关吸附：
        // 按过一次之后悬停吸附永久关闭（抬起不复位）
        _snapEnabled = false;

        // 双击红框 = 完成
        if (e.OriginalSource == SelectionBorder && e.ClickCount == 2)
        {
            Complete();
            return;
        }

        // 点在工具条 / Popup 上 → 交给控件自己
        if (IsOverChrome(e.OriginalSource as DependencyObject))
        {
            return;
        }

        // 🔴 微信语义：正在编辑文本时，点击任何非 chrome 位置 = 只提交当前文字，
        //    这次点击被吞掉 —— 绝不新开输入框、也不顺手触发别的动作（用户实测缺陷）。
        //    （点 chrome 的路径已经先 return 了，工具条/完成按钮不受影响。）
        if (_textEditing)
        {
            CommitTextEditor();
            return;
        }

        // 点在已有标注元素上 → 交给元素自己的 MouseLeftButtonDown（选中它）
        if (IsOverDrawnElement(e.OriginalSource as DependencyObject))
        {
            return;
        }

        _dragStart = p;

        if (e.OriginalSource is Rectangle { Tag: HandleKind kind } && kind != HandleKind.None)
        {
            // 点在手柄上：任何进行中的工具先归位
            _tool = CutTool.Default;
            _dragMode = DragMode.Resize;
            _resizeKind = kind;
            _dragOrigin = _selection;
            e.Handled = true;
            CaptureMouse();
            return;
        }

        if (!_hasDrawn)
        {
            // 🔴 首次按下**无条件画框**——
            //    悬停吸附进来的窗口矩形只是预选，这次拖拽会直接覆盖它。
            //    （若按"选区非空 → 移动"处理，首次拖拽会变成挪动整个窗口矩形）
            _dragMode = DragMode.Draw;
            _dragOrigin = new Rect(_dragStart, _dragStart);
            CaptureMouse();
            return;
        }

        if (!_selection.Contains(p))
        {
            // 已画过框、点在选区外 → 直接 return（不重新框选；重框请先 Esc 退出）
            return;
        }

        // 点在选区内
        if (_tool is CutTool.Rectangle or CutTool.Ellipse or CutTool.Arrow or CutTool.Line or CutTool.Mosaic)
        {
            // 形状类工具：拖拽绘制（元素在 MouseMove 里首次创建）
            _dragMode = DragMode.Annotate;
            _dragOrigin = new Rect(_dragStart, _dragStart);
            CaptureMouse();
            return;
        }

        if (_tool == CutTool.Text)
        {
            OpenTextEditor(p);
            return;
        }

        // 无工具 → 移动选区
        _dragMode = DragMode.Move;
        _dragOrigin = _selection;
        CaptureMouse();
    }

    /// <summary>
    /// 点是否落在工具条 / 取色 Popup 这些"chrome"上。
    /// </summary>
    /// <param name="source">命中测试得到的原始元素（可为 <see langword="null"/>）。</param>
    /// <returns>命中链上出现工具条、取色 Popup 或 Popup 边框时返回 <c>true</c>，表示该点击应由控件自己处理。</returns>
    private bool IsOverChrome(DependencyObject? source)
    {
        for (DependencyObject? node = source; node is not null; node = GetVisualOrLogicalParent(node))
        {
            if (node == ToolBar || node == ColorPopup || node == PopupBorder)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 点是否落在某个标注元素（Tag = "Draw"）或其子树上。
    /// </summary>
    /// <param name="source">命中测试得到的原始元素（可为 <see langword="null"/>）。</param>
    /// <returns>命中链上出现 <c>Tag="Draw"</c> 的元素时返回 <c>true</c>，此时按下交给该元素自己处理（选中它）。</returns>
    private bool IsOverDrawnElement(DependencyObject? source)
    {
        for (DependencyObject? node = source; node is not null; node = GetVisualOrLogicalParent(node))
        {
            if (node is FrameworkElement { Tag: "Draw" })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 取父节点：可视化元素走 <see cref="VisualTreeHelper"/>，纯逻辑对象（如 <c>Run</c>）退回
    /// <see cref="LogicalTreeHelper"/>，使向上遍历在混合树上不中断。
    /// </summary>
    /// <param name="node">当前节点；为 <see langword="null"/> 时返回 <see langword="null"/>。</param>
    /// <returns>父节点；到达树顶时返回 <see langword="null"/>（遍历的终止条件）。</returns>
    private static DependencyObject? GetVisualOrLogicalParent(DependencyObject? node) =>
        node switch
        {
            Visual or System.Windows.Media.Media3D.Visual3D => VisualTreeHelper.GetParent(node),
            _ => LogicalTreeHelper.GetParent(node!),
        };

    /// <summary>
    /// <see cref="UIElement.PreviewMouseLeftButtonUp"/> 处理器（UI 线程）：结束本次拖拽 ——
    /// 画框分支落定 <c>_hasDrawn</c>，并把绘制中的元素引用置空（下次拖拽新建），最后释放鼠标捕获。
    /// </summary>
    /// <param name="sender">事件源（本窗口）。</param>
    /// <param name="e">鼠标按键事件参数。</param>
    private void OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragMode == DragMode.None)
        {
            return;
        }

        if (_dragMode == DragMode.Draw)
        {
            // pointStart != pointEnd 才算完成画框；空点击不算，下次按下仍是画框。
            // 🔴 且必须**画出了有效选区**才算：误点击把选区留在原地时不能让
            //    _hasDrawn 翻真 —— 否则"点框外 return"会把用户锁死在空选区外。
            _hasDrawn = _drawHadMotion && !_selection.IsEmpty;
            _drawHadMotion = false;
        }

        // 松开鼠标：正在绘制的元素"定稿"（引用置空，下次拖拽新建）
        _polyline = null;
        _borderRectangle = null;
        _drawEllipse = null;
        _controlArrow = null;
        _mosaicImage = null;

        _dragMode = DragMode.None;
        _resizeKind = HandleKind.None;
        Root.Cursor = Cursors.Cross;
        ReleaseMouseCapture();
    }

    /// <summary>
    /// 捕获被外力夺走时强制结束拖拽（与 GIF 覆盖层同一兜底）。
    /// </summary>
    /// <param name="e">鼠标事件参数（传给基类）。</param>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_dragMode != DragMode.None)
        {
            _dragMode = DragMode.None;
            _resizeKind = HandleKind.None;
            Root.Cursor = Cursors.Cross;
        }
    }

    /// <summary>
    /// <see cref="UIElement.PreviewMouseMove"/> 处理器（UI 线程）：拖拽期间按模式更新选区/标注，
    /// 非拖拽时只换光标，并在首次按下前做"悬停吸附到光标下窗口"。
    /// </summary>
    /// <param name="sender">事件源（本窗口）。</param>
    /// <param name="e">鼠标事件参数；<c>GetPosition(this)</c> 取的是 DIP 窗口坐标。</param>
    private void OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        Point p = e.GetPosition(this);

        switch (_dragMode)
        {
            case DragMode.Draw:
                _drawHadMotion = true;
                ApplySelection(new Rect(_dragStart, p));
                return;

            case DragMode.Move:
            {
                Vector delta = p - _dragStart;
                ApplySelection(Translate(_dragOrigin, delta), notify: false);
                RebuildMask();
                EditBarPosition();
                return;
            }

            case DragMode.Resize:
                ApplySelection(Resize(_dragOrigin, _resizeKind, p), notify: false);
                RebuildMask();
                EditBarPosition();
                return;

            case DragMode.Annotate:
                Annotate(p);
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
            Root.Cursor = _tool == CutTool.Default ? Cursors.SizeAll : Cursors.Cross;
            return;
        }

        Root.Cursor = Cursors.Cross;

        // 悬停吸附：无条件吸到光标下窗口。
        // 只在第一次按下之前生效（_snapEnabled 按下即关），不会覆盖已画好的选区。
        if (_snapEnabled)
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
    /// <see cref="UIElement.PreviewKeyDown"/> 处理器（UI 线程）：Esc=取消（编辑文本时改为提交）、
    /// Delete=删选中标注、Backspace / Ctrl+Z=撤销最后一个标注。
    /// </summary>
    /// <param name="sender">事件源（本窗口）。</param>
    /// <param name="e">键盘事件参数；处理过的键置 <c>Handled=true</c> 以免重复响应。</param>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;

            // 🔴 编辑文本时 Esc = 提交当前文字（微信语义），不是取消整个截图
            if (_textEditing)
            {
                CommitTextEditor();
                return;
            }

            Canceled?.Invoke();
            return;
        }

        if (e.Key == Key.Delete)
        {
            if (_selectedElement is not null)
            {
                AnnotCanvas.Children.Remove(_selectedElement);
                _selectedElement = null;
                e.Handled = true;
            }

            return;
        }

        // Backspace 或 Ctrl+Z → 撤销最后一个标注
        if (e.Key == Key.Back
            || (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control))
        {
            if (AnnotCanvas.Children.Count > 0)
            {
                AnnotCanvas.Children.RemoveAt(AnnotCanvas.Children.Count - 1);
                _selectedElement = null;
                e.Handled = true;
            }
        }
    }

    /// <summary>
    /// 平移选区矩形（尺寸不变）。
    /// </summary>
    /// <param name="origin">拖拽起点的选区（DIP，窗口坐标）。</param>
    /// <param name="delta">相对按下点的位移（DIP，非像素）。</param>
    /// <returns>平移后的矩形（DIP，窗口坐标）；调用方再经 <see cref="ApplySelection"/> 做越界钳制。</returns>
    private static Rect Translate(Rect origin, Vector delta) =>
        new(origin.Location + delta, origin.Size);

    /// <summary>
    /// 按手柄方位缩放选区：只改动被拖的那条边/那个角，拖过头就翻转（允许反向拖拽）。
    /// </summary>
    /// <param name="origin">拖拽起点的选区（DIP，窗口坐标）。</param>
    /// <param name="kind">被拖拽的手柄方位。</param>
    /// <param name="current">鼠标当前坐标（DIP，窗口坐标）。</param>
    /// <returns>缩放后的矩形（DIP）；任一边小于 <c>MinResizeSize</c> 时原样返回 <paramref name="origin"/>。</returns>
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
        Rect result = new(
            Math.Min(left, right),
            Math.Min(top, bottom),
            Math.Abs(right - left),
            Math.Abs(bottom - top));

        // 手柄缩放的最小边长门槛
        if (result.Width < MinResizeSize || result.Height < MinResizeSize)
        {
            return origin;
        }

        return result;
    }

    // 标注绘制（五个 Draw* 方法）

    /// <summary>
    /// 标注绘制总入口：按 <c>_tool</c> 分派到矩形/椭圆、箭头、画笔、马赛克四条绘制分支。
    /// </summary>
    /// <param name="current">鼠标当前坐标（DIP，窗口坐标），与 <c>_dragStart</c> 一起决定图元范围。</param>
    private void Annotate(Point current)
    {
        switch (_tool)
        {
            case CutTool.Rectangle:
            case CutTool.Ellipse:
                DrawMultipleControl(current);
                break;
            case CutTool.Arrow:
                DrawArrowControl(current);
                break;
            case CutTool.Line:
                DrawInkControl(current);
                break;
            case CutTool.Mosaic:
                DrawMosaic(current);
                break;
        }
    }

    /// <summary>
    /// 矩形 / 椭圆（含 0 尺寸怪癖）。
    /// </summary>
    /// <param name="current">鼠标当前坐标（DIP，窗口坐标）；与 <c>_dragStart</c> 构成绘制矩形，超出选区时按边钳制。</param>
    private void DrawMultipleControl(Point current)
    {
        Rect drawRect = new(_dragStart, current);

        switch (_tool)
        {
            case CutTool.Rectangle:
                if (_borderRectangle is null)
                {
                    _borderRectangle = new Border
                    {
                        BorderBrush = new SolidColorBrush(_color),
                        BorderThickness = new Thickness(_penWidth),
                        CornerRadius = new CornerRadius(3),
                        Tag = "Draw",
                        Cursor = Cursors.Hand,
                    };
                    AttachSelectionHandler(_borderRectangle, CutTool.Rectangle);
                    AnnotCanvas.Children.Add(_borderRectangle);
                }

                break;

            case CutTool.Ellipse:
                if (_drawEllipse is null)
                {
                    _drawEllipse = new Ellipse
                    {
                        Fill = Brushes.Transparent,
                        Stroke = new SolidColorBrush(_color),
                        StrokeThickness = _penWidth,
                        Tag = "Draw",
                        Cursor = Cursors.Hand,
                    };
                    AttachSelectionHandler(_drawEllipse, CutTool.Ellipse);
                    AnnotCanvas.Children.Add(_drawEllipse);
                }

                break;
        }

        // ↓↓ 钳制逻辑（含"超出就不设尺寸"的怪癖）
        double borderLeft = drawRect.Left - Canvas.GetLeft(SelectionBorder);
        if (borderLeft < 0)
        {
            borderLeft = Math.Abs(borderLeft);
        }

        if (drawRect.Width + borderLeft < SelectionBorder.ActualWidth)
        {
            double widthRight = Canvas.GetLeft(SelectionBorder) + SelectionBorder.ActualWidth;
            double left = drawRect.Left < Canvas.GetLeft(SelectionBorder) ? Canvas.GetLeft(SelectionBorder)
                : drawRect.Left > widthRight ? widthRight : drawRect.Left;

            if (_borderRectangle is not null)
            {
                _borderRectangle.Width = drawRect.Width;
                Canvas.SetLeft(_borderRectangle, left);
            }

            if (_drawEllipse is not null)
            {
                _drawEllipse.Width = drawRect.Width;
                Canvas.SetLeft(_drawEllipse, left);
            }
        }

        double borderTop = drawRect.Top - Canvas.GetTop(SelectionBorder);
        if (borderTop < 0)
        {
            borderTop = Math.Abs(borderTop);
        }

        if (drawRect.Height + borderTop < SelectionBorder.ActualHeight)
        {
            double heightBottom = Canvas.GetTop(SelectionBorder) + SelectionBorder.Height;
            double top = drawRect.Top < Canvas.GetTop(SelectionBorder) ? Canvas.GetTop(SelectionBorder)
                : drawRect.Top > heightBottom ? heightBottom : drawRect.Top;

            if (_borderRectangle is not null)
            {
                _borderRectangle.Height = drawRect.Height;
                Canvas.SetTop(_borderRectangle, top);
            }

            if (_drawEllipse is not null)
            {
                _drawEllipse.Height = drawRect.Height;
                Canvas.SetTop(_drawEllipse, top);
            }
        }
    }

    /// <summary>
    /// 箭头（含把终点裁剪回选区的四分支几何）。
    /// </summary>
    /// <param name="current">鼠标当前坐标（DIP，窗口坐标）；决定旋转角与箭头长度（长度不足 15 DIP 时按 15 画）。</param>
    private void DrawArrowControl(Point current)
    {
        if (_tool != CutTool.Arrow)
        {
            return;
        }

        Point vPoint = _dragStart;

        Rect drawArrow = new(vPoint, current);
        if (_controlArrow is null)
        {
            _controlArrow = new Control
            {
                Background = new SolidColorBrush(_color),
                Template = (ControlTemplate)Resources["ArrowTemplate"],
                Cursor = Cursors.Hand,
                Tag = "Draw",
            };
            AttachSelectionHandler(_controlArrow, CutTool.Arrow);
            AnnotCanvas.Children.Add(_controlArrow);
            Canvas.SetLeft(_controlArrow, drawArrow.Left);
            Canvas.SetTop(_controlArrow, drawArrow.Top - 7.5);
        }

        RotateTransform rotate = new();
        _controlArrow.RenderTransformOrigin = new Point(0, 0.5);
        _controlArrow.RenderTransform = rotate;

        // 角度 = (Atan2(dy,dx)*180/π + 360) % 360
        rotate.Angle = (Math.Atan2(current.Y - vPoint.Y, current.X - vPoint.X) * (180.0 / Math.PI) + 360.0) % 360.0;

        if (current.X < _selection.Left
            || current.X > _selection.Right
            || current.Y < _selection.Top
            || current.Y > _selection.Bottom)
        {
            current = ClipArrowToSelection(vPoint, current);
        }

        double x = current.X - vPoint.X;
        double y = current.Y - vPoint.Y;
        double width = Math.Sqrt(Math.Pow(x, 2) + Math.Pow(y, 2));
        width = width < 15 ? 15 : width;
        _controlArrow.Width = width;
    }

    /// <summary>
    /// 四分支"终点裁剪回选区"几何（直线与选区边求交）。
    /// </summary>
    /// <param name="vPoint">箭头起点（DIP，窗口坐标），必须落在选区内。</param>
    /// <param name="current">箭头终点（DIP，窗口坐标），通常已在选区外。</param>
    /// <returns>裁剪到选区边界上的终点坐标（DIP，窗口坐标）；起点终点重合等退化情况原样返回 <paramref name="current"/>。</returns>
    private Point ClipArrowToSelection(Point vPoint, Point current)
    {
        double a1 = (current.Y - vPoint.Y) / (current.X - vPoint.X);
        double b1 = vPoint.Y - (a1 * vPoint.X);

        if (current.X >= vPoint.X && current.Y < vPoint.Y)
        {
            double xTop = (_selection.Top - b1) / a1;
            double yRight = (a1 * _selection.Right) + b1;

            if (xTop <= _selection.Right)
            {
                current.X = xTop;
                current.Y = _selection.Top;
            }
            else
            {
                current.X = _selection.Right;
                current.Y = yRight;
            }
        }
        else if (current.X > vPoint.X && current.Y > vPoint.Y)
        {
            double xBottom = (_selection.Bottom - b1) / a1;
            double yRight = (a1 * _selection.Right) + b1;

            if (xBottom <= _selection.Right)
            {
                current.X = xBottom;
                current.Y = _selection.Bottom;
            }
            else
            {
                current.X = _selection.Right;
                current.Y = yRight;
            }
        }
        else if (current.X < vPoint.X && current.Y < vPoint.Y)
        {
            double xTop = (_selection.Top - b1) / a1;
            double yLeft = (a1 * _selection.Left) + b1;

            if (xTop >= _selection.Left)
            {
                current.X = xTop;
                current.Y = _selection.Top;
            }
            else
            {
                current.X = _selection.Left;
                current.Y = yLeft;
            }
        }
        else if (current.X < vPoint.X && current.Y > vPoint.Y)
        {
            double xBottom = (_selection.Bottom - b1) / a1;
            double yLeft = (a1 * _selection.Left) + b1;

            if (xBottom <= _selection.Left)
            {
                current.X = _selection.Left;
                current.Y = yLeft;
            }
            else
            {
                current.X = xBottom;
                current.Y = _selection.Bottom;
            }
        }

        return current;
    }

    /// <summary>
    /// 自由手绘直线。
    /// </summary>
    /// <param name="current">鼠标当前坐标（DIP，窗口坐标）；落在选区外时直接丢弃该点（画笔不出框）。</param>
    private void DrawInkControl(Point current)
    {
        if (current.X < _selection.Left
            || current.X > _selection.Right
            || current.Y < _selection.Top
            || current.Y > _selection.Bottom)
        {
            return;
        }

        if (_polyline is null)
        {
            _polyline = new Polyline
            {
                Stroke = new SolidColorBrush(_color),
                Cursor = Cursors.Hand,
                StrokeThickness = _penWidth,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Tag = "Draw",
            };
            AttachSelectionHandler(_polyline, CutTool.Line);
            AnnotCanvas.Children.Add(_polyline);
        }

        _polyline.Points.Add(current);
    }

    // 马赛克（微信截图语义：把冻结快照里的对应区域降采样后 NN 放大成像素块）

    /// <summary>
    /// 马赛克块大小（物理像素）。
    /// </summary>
    private const double MosaicBlockSize = 12;

    /// <summary>
    /// 选区对应的像素化位图缓存（选区变化时失效，见 <see cref="ApplySelection"/>）。
    /// </summary>
    private BitmapSource? _mosaicSource;

    /// <summary>
    /// 把当前选区的冻结快照降采样成"小图"缓存 —— 元素用 NN 拉伸回原尺寸即成马赛克。
    /// </summary>
    /// <returns>选区范围的小图（已 <c>Freeze()</c>，可按 <c>MosaicBlockSize</c> 倍放大使用）；无快照或选区为空时返回 <see langword="null"/>。</returns>
    private BitmapSource? BuildMosaicSource()
    {
        if (BackgroundImage.Source is not BitmapSource snapshot)
        {
            return null;
        }

        // 快照覆盖的是整块虚拟桌面（TargetPhysicalRect），先把选区换算成快照内的像素矩形
        Rect phys = ToPhysical(_selection);
        int x = (int)Math.Clamp(Math.Round(phys.Left - TargetPhysicalRect.Left), 0, snapshot.PixelWidth - 1);
        int y = (int)Math.Clamp(Math.Round(phys.Top - TargetPhysicalRect.Top), 0, snapshot.PixelHeight - 1);
        int w = (int)Math.Clamp(Math.Round(phys.Width), 1, snapshot.PixelWidth - x);
        int h = (int)Math.Clamp(Math.Round(phys.Height), 1, snapshot.PixelHeight - y);

        var crop = new CroppedBitmap(snapshot, new Int32Rect(x, y, w, h));
        crop.Freeze();

        int block = Math.Max(2, (int)MosaicBlockSize);
        var small = new TransformedBitmap();
        small.BeginInit();
        small.Source = crop;
        small.Transform = new ScaleTransform(1.0 / block, 1.0 / block);
        small.EndInit();
        small.Freeze();
        return small;
    }

    /// <summary>
    /// 拖拽期间持续用当前矩形从像素化缓存里裁一块铺上去（NN 拉伸 = 马赛克块）。
    /// </summary>
    /// <param name="current">鼠标当前坐标（DIP，窗口坐标）；与 <c>_dragStart</c> 构成的矩形会先与选区求交，宽高不足 2 DIP 时不画。</param>
    private void DrawMosaic(Point current)
    {
        Rect r = Rect.Intersect(new Rect(_dragStart, current), _selection);
        if (r.Width < 2 || r.Height < 2)
        {
            return;
        }

        _mosaicSource ??= BuildMosaicSource();
        if (_mosaicSource is null)
        {
            return;
        }

        if (_mosaicImage is null)
        {
            _mosaicImage = new Image
            {
                Tag = "Draw",
                Cursor = Cursors.Hand,
                Stretch = Stretch.Fill,
            };
            RenderOptions.SetBitmapScalingMode(_mosaicImage, BitmapScalingMode.NearestNeighbor);
            AttachSelectionHandler(_mosaicImage, CutTool.Mosaic);
            AnnotCanvas.Children.Add(_mosaicImage);
        }

        double scaleX = _mosaicSource.PixelWidth / _selection.Width;
        double scaleY = _mosaicSource.PixelHeight / _selection.Height;
        int x = (int)Math.Clamp((r.Left - _selection.Left) * scaleX, 0, _mosaicSource.PixelWidth - 1);
        int y = (int)Math.Clamp((r.Top - _selection.Top) * scaleY, 0, _mosaicSource.PixelHeight - 1);
        int w = (int)Math.Clamp(r.Width * scaleX, 1, _mosaicSource.PixelWidth - x);
        int h = (int)Math.Clamp(r.Height * scaleY, 1, _mosaicSource.PixelHeight - y);

        var crop = new CroppedBitmap(_mosaicSource, new Int32Rect(x, y, w, h));
        crop.Freeze();

        _mosaicImage.Source = crop;
        _mosaicImage.Width = r.Width;
        _mosaicImage.Height = r.Height;
        Canvas.SetLeft(_mosaicImage, r.Left);
        Canvas.SetTop(_mosaicImage, r.Top);
    }

    /// <summary>
    /// 文本标注编辑器（微信语义，见 <see cref="OpenTextEditor"/> 与 <see cref="CommitTextEditor"/>）。
    /// </summary>
    private Border? _textEditor;

    /// <summary>
    /// 是否正在编辑一段文本 —— 编辑期间点击任何非 chrome 位置都只提交、绝不新开输入框。
    /// </summary>
    private bool _textEditing;

    /// <summary>
    /// 打开文本编辑器（微信截图语义）：
    /// 在点击位置就地出现一个无边框编辑框，输入什么就在什么位置；
    /// 🔴 提交后文字变成**固定元素** —— 不可移动、不可再编辑，也不允许"点哪都在输入"。
    /// </summary>
    /// <param name="pointStart">按下位置的 DIP 窗口坐标（即文本块左上角锚点；越出选区右/下边界时整体平移回来）。</param>
    private void OpenTextEditor(Point pointStart)
    {
        if (pointStart.X <= _selection.Left
            || pointStart.X >= _selection.Right
            || pointStart.Y >= _selection.Bottom)
        {
            return;
        }

        double currentWAndX = pointStart.X + 40;

        _textEditor = new Border
        {
            BorderBrush = new SolidColorBrush(_color),
            BorderThickness = new Thickness(1),
            Tag = "Draw",
        };

        TextBox textBox = new()
        {
            Style = null,
            Background = null,
            BorderThickness = new Thickness(0),
            Foreground = _textEditor.BorderBrush,
            FontSize = _fontSize,
            TextWrapping = TextWrapping.Wrap,
            FontWeight = FontWeights.Normal,
            MinWidth = 40,
            MaxWidth = Math.Max(40, _selection.Right - pointStart.X),
            MaxHeight = Math.Max(20, _selection.Height - 4),
            Cursor = Cursors.Hand,
            Padding = new Thickness(4),
        };

        // Enter = 提交（微信同款）；编辑期间 Esc 也只提交、不取消整个截图
        textBox.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter)
            {
                return;
            }

            e.Handled = true;
            CommitTextEditor();
        };

        // 失焦（点了工具条 / 换工具）= 提交；空白即移除
        textBox.LostKeyboardFocus += (s, _) =>
        {
            if (s is not TextBox tb)
            {
                return;
            }

            if (VisualTreeHelper.GetParent(tb) is Border border)
            {
                border.BorderThickness = new Thickness(0);
                if (string.IsNullOrWhiteSpace(tb.Text))
                {
                    AnnotCanvas.Children.Remove(border);
                }
            }
        };

        _textEditor.SizeChanged += (s, _) =>
        {
            if (s is not Border border)
            {
                return;
            }

            double y = _textAnchorY;
            if (y + border.ActualHeight > _selection.Bottom)
            {
                double overhang = Math.Abs(_selection.Bottom - (y + border.ActualHeight));
                _textAnchorY = y - overhang;
                Canvas.SetTop(border, _textAnchorY + 2);
            }
        };

        AttachSelectionHandler(_textEditor, CutTool.Text);
        _textEditor.Child = textBox;
        AnnotCanvas.Children.Add(_textEditor);
        _textEditing = true;
        textBox.Focus();

        _textAnchorY = pointStart.Y;
        double x = pointStart.X;
        if (currentWAndX > _selection.Right)
        {
            x -= currentWAndX - _selection.Right;
        }

        Canvas.SetLeft(_textEditor, x - 2);
        Canvas.SetTop(_textEditor, pointStart.Y - 2);
    }

    /// <summary>
    /// 提交正在编辑的文本：文字固定在原位（去边框 + 只读），空文本直接移除；
    /// 🔴 提交后 T 工具自动归位（按钮弹起、回到框选/移动工具）——
    /// 从机制上杜绝"点哪都在输入"（用户实测反馈的缺陷）。
    /// </summary>
    private void CommitTextEditor()
    {
        if (_textEditor is null)
        {
            return;
        }

        if (_textEditor.Child is TextBox textBox)
        {
            if (string.IsNullOrWhiteSpace(textBox.Text))
            {
                AnnotCanvas.Children.Remove(_textEditor);
            }
            else
            {
                // 固定成普通标注元素：无边框、只读、不可移动
                _textEditor.BorderThickness = new Thickness(0);
                textBox.IsReadOnly = true;
            }
        }

        _textEditor = null;
        _textEditing = false;

        if (_toolButtons.TryGetValue(CutTool.Text, out RadioButton? textButton))
        {
            textButton.IsChecked = false;
        }

        _tool = CutTool.Default;
        Root.Cursor = Cursors.Cross;
    }

    /// <summary>
    /// 点中标注元素 → 选中它（其余恢复不透明，自己降到 0.7）。
    /// </summary>
    /// <param name="element">刚创建的标注元素（矩形/椭圆/箭头/画笔/马赛克/文本块）。</param>
    /// <param name="tool">创建它时使用的工具（保留参数以便追溯来源，当前选中逻辑不区分工具）。</param>
    private void AttachSelectionHandler(FrameworkElement element, CutTool tool)
    {
        element.MouseLeftButtonDown += (s, _) =>
        {
            SelectElement();
            _selectedElement = element;
            element.Opacity = 0.7;
        };
    }

    private void SelectElement()
    {
        foreach (object child in AnnotCanvas.Children)
        {
            if (child is FrameworkElement { Tag: "Draw" } element)
            {
                element.Opacity = 1;
            }
        }
    }

    // 完成 / 保存 / 钉图 / 取消

    /// <summary>
    /// 钉图（微信语义）：把当前选区成品做成一张**置顶悬浮图**钉在屏幕上。
    /// </summary>
    public event Action<System.Drawing.Bitmap>? Pinned;

    /// <summary>
    /// 动作入口共用的"收 chrome"步骤（抓屏前必须藏干净，且先把文本提交掉）。
    /// </summary>
    private void HideChrome()
    {
        CommitTextEditor();
        ColorPopup.IsOpen = false;
        ToolBar.Visibility = Visibility.Collapsed;
        SizeTip.Visibility = Visibility.Collapsed;
        SelectionBorder.Visibility = Visibility.Collapsed;
        Handles.Visibility = Visibility.Collapsed;
    }

    /// <summary>
    /// 完成：藏掉 chrome → 50ms → 抓屏 → 回调。
    /// </summary>
    private async void Complete()
    {
        HideChrome();
        await Task.Delay(50);

        using System.Drawing.Bitmap bitmap = GrabRegion();
        Completed?.Invoke(bitmap);
    }

    /// <summary>
    /// 钉图：同完成的抓取路径，成品交给会话生成置顶悬浮窗（不复制剪贴板）。
    /// </summary>
    private async void Pin()
    {
        HideChrome();
        await Task.Delay(50);

        using System.Drawing.Bitmap bitmap = GrabRegion();
        Pinned?.Invoke(bitmap);
    }

    /// <summary>
    /// 保存：另存为对话框（默认名 yyyyMMddHHmmss.jpg）。
    /// </summary>
    /// <remarks>
    /// 存完即关覆盖层、**不走**完成回调（不复制剪贴板、不回填页面图片）。
    /// </remarks>
    private void Save()
    {
        Microsoft.Win32.SaveFileDialog dialog = new()
        {
            FileName = $"{DateTime.Now:yyyyMMddHHmmss}.jpg",
            DefaultExt = ".jpg",
            Filter = "image file|*.jpg",
        };

        if (dialog.ShowDialog(this) == true)
        {
            HideChrome();
            using System.Drawing.Bitmap bitmap = GrabRegion();
            bitmap.Save(dialog.FileName);
            Saved?.Invoke(dialog.FileName);
        }
    }

    /// <summary>
    /// 按当前选区抓屏（坐标走 PointToScreen）。
    /// </summary>
    /// <returns>新分配的 32 位 ARGB 位图（物理像素，尺寸即选区像素大小，至少 1×1）；调用方负责释放。</returns>
    private System.Drawing.Bitmap GrabRegion()
    {
        Rect region = ToPhysical(_selection);
        int width = Math.Max(1, (int)Math.Round(region.Width));
        int height = Math.Max(1, (int)Math.Round(region.Height));

        System.Drawing.Bitmap bmp = new(width, height);
        using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(bmp))
        {
            g.CopyFromScreen(
                (int)Math.Round(region.Left),
                (int)Math.Round(region.Top),
                0,
                0,
                new System.Drawing.Size(width, height),
                System.Drawing.CopyPixelOperation.SourceCopy);
            g.Flush();
        }

        return bmp;
    }

    // 工具条（代码态构建）

    private RadioButton? _currentColorSwatch;

    /// <summary>
    /// 工具条按钮的定义（微信截图式工具集：矩形/椭圆/箭头/画笔/马赛克/文本 + 撤销/保存/钉图/退出/完成）。
    /// </summary>
    /// <remarks>
    /// 🔴 第一列是**稳定 id**（点击分派按它判断），显示文案取 <see cref="ToolLabel"/>；
    /// 不要把中文当分派键 —— 那样切换语言后逻辑会跟着文案一起变。
    /// </remarks>
    private static readonly (string Id, string Glyph, CutTool Tool, bool ShowColorPopup)[] ToolButtons =
    {
        ("rect", "\uE739", CutTool.Rectangle, true),
        ("ellipse", "\uEA3A", CutTool.Ellipse, true),
        ("arrow", "\uE8AD", CutTool.Arrow, true),
        ("pen", "\uE70F", CutTool.Line, true),
        ("mosaic", "\uF0E2", CutTool.Mosaic, false),
        ("text", "\uE8D2", CutTool.Text, true),
        ("separator", "\uE9D9", CutTool.Default, false),
        ("undo", "\uE7A7", CutTool.Default, false),
        ("save", "\uE74E", CutTool.Default, false),
        ("pin", "\uE718", CutTool.Default, false),
        ("exit", "\uE711", CutTool.Default, false),
        ("done", "\uE70D", CutTool.Default, false),
    };

    /// <summary>
    /// 取工具按钮的显示文案（前端推来的快照；宿主只存标识不存句子）。
    /// </summary>
    /// <param name="id">稳定按钮标识，如 <c>rect</c> / <c>save</c> / <c>done</c>（见 <c>ToolButtons</c>）。</param>
    /// <returns>当前语言下的按钮文案；未知标识返回空串。</returns>
    private static string ToolLabel(string id)
    {
        NativeShellText text = NativeShellText.Current;
        return id switch
        {
            "rect" => text.ScreenCutToolRect,
            "ellipse" => text.ScreenCutToolEllipse,
            "arrow" => text.ScreenCutToolArrow,
            "pen" => text.ScreenCutToolPen,
            "mosaic" => text.ScreenCutToolMosaic,
            "text" => text.ScreenCutToolText,
            "undo" => text.ScreenCutToolUndo,
            "save" => text.ScreenCutToolSave,
            "pin" => text.ScreenCutToolPin,
            "exit" => text.ScreenCutToolExit,
            "done" => text.ScreenCutToolDone,
            _ => string.Empty,
        };
    }

    /// <summary>
    /// 工具按钮实例表 —— 文本提交后要把 T 按钮弹起（工具自动归位）。
    /// </summary>
    private readonly Dictionary<CutTool, RadioButton> _toolButtons = new();

    /// <summary>
    /// 工具条按钮的**无钩选圆圈**模板。🔴 <see cref="RadioButton"/> 不给 <see cref="ControlTemplate"/>
    /// 时走 WPF 默认模板 —— 每个按钮前面画一个钩选圆圈（用户实测截图即此症状，
    /// 所以必须给自绘模板，只保留图标本身）。
    /// 形态：透明底 → 悬停浅灰 → 选中浅蓝。
    /// </summary>
    /// <returns>可直接赋给 <c>RadioButton.Template</c> 的模板（全工具条共用一个实例）。</returns>
    private static ControlTemplate CreateToolButtonTemplate()
    {
        ControlTemplate template = new(typeof(RadioButton));

        FrameworkElementFactory border = new(typeof(Border), "Bd");
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        border.SetValue(Border.SnapsToDevicePixelsProperty, true);

        FrameworkElementFactory content = new(typeof(ContentPresenter));
        content.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(content);

        template.VisualTree = border;

        Trigger hover = new() { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(
            Border.BackgroundProperty,
            new SolidColorBrush(Color.FromRgb(0xE2, 0xE2, 0xE2)), "Bd"));
        template.Triggers.Add(hover);

        Trigger pressed = new() { Property = UIElement.IsMouseCapturedProperty, Value = true };
        pressed.Setters.Add(new Setter(
            Border.BackgroundProperty,
            new SolidColorBrush(Color.FromRgb(0xD0, 0xD0, 0xD0)), "Bd"));
        template.Triggers.Add(pressed);

        Trigger checkedTrigger = new() { Property = ToggleButton.IsCheckedProperty, Value = true };
        checkedTrigger.Setters.Add(new Setter(
            Border.BackgroundProperty,
            new SolidColorBrush(Color.FromRgb(0xCC, 0xE4, 0xF7)), "Bd"));
        template.Triggers.Add(checkedTrigger);

        return template;
    }

    /// <summary>
    /// 色板 / 粗细点的**纯色块**模板（同样规避 RadioButton 默认模板的钩选圆圈）。
    /// Background / BorderBrush / BorderThickness 走 TemplateBinding；
    /// 选中 = 描一圈深色边。<paramref name="circular"/> 为色点给大圆角。
    /// </summary>
    /// <param name="circular"><c>true</c> 用大圆角（色点）；<c>false</c> 用 2px 小圆角（线宽/字号块）。</param>
    /// <returns>纯色块形态的 <see cref="ControlTemplate"/>，同样不含钩选圆圈。</returns>
    private static ControlTemplate CreateSwatchTemplate(bool circular)
    {
        ControlTemplate template = new(typeof(RadioButton));

        FrameworkElementFactory border = new(typeof(Border), "Bd");
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Border.BackgroundProperty));
        border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Border.BorderBrushProperty));
        border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Border.BorderThicknessProperty));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(circular ? 999 : 2));
        template.VisualTree = border;

        Trigger check = new() { Property = ToggleButton.IsCheckedProperty, Value = true };
        check.Setters.Add(new Setter(
            Border.BorderBrushProperty,
            new SolidColorBrush(Color.FromRgb(0x1D, 0x1E, 0x1F)), "Bd"));
        check.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(2), "Bd"));
        template.Triggers.Add(check);

        Trigger hover = new() { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.OpacityProperty, 0.82, "Bd"));
        template.Triggers.Add(hover);

        return template;
    }

    private void BuildToolbar()
    {
        StackPanel panel = new() { Orientation = Orientation.Horizontal };
        ControlTemplate buttonTemplate = CreateToolButtonTemplate();

        foreach ((string id, string glyph, CutTool tool, bool showPopup) in ToolButtons)
        {
            if (id == "separator")
            {
                panel.Children.Add(new Border
                {
                    Width = 1,
                    Margin = new Thickness(6, 6, 6, 6),
                    Background = new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC)),
                });
                continue;
            }

            CutTool captured = tool;
            string capturedId = id;
            bool capturedPopup = showPopup;

            RadioButton button = new()
            {
                GroupName = "CutToolGroup",
                Margin = new Thickness(2),
                Cursor = Cursors.Hand,
                ToolTip = ToolLabel(id),
                Template = buttonTemplate,
                Content = new TextBlock
                {
                    Text = glyph,
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                    FontSize = 16,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x1D, 0x1E, 0x1F)),
                },
            };

            button.Checked += (_, _) => OnToolButtonChecked(captured, capturedId, capturedPopup, button);
            panel.Children.Add(button);

            if (captured != CutTool.Default)
            {
                _toolButtons[captured] = button;
            }
        }

        ToolBar.Child = panel;
    }

    /// <summary>
    /// 工具按钮被选中：切到该工具（必要时弹出取色板），或直接执行撤销/保存/钉图/退出/完成。
    /// </summary>
    /// <param name="tool">该按钮对应的工具；<see cref="CutTool.Default"/> 表示动作类按钮。</param>
    /// <param name="id">按钮稳定 id（如 <c>undo</c> / <c>done</c>），用于分派动作。</param>
    /// <param name="showPopup">选中该工具时是否弹出取色/字号面板。</param>
    /// <param name="button">被选中的按钮，用于按它水平居中对齐弹窗。</param>
    private void OnToolButtonChecked(CutTool tool, string id, bool showPopup, RadioButton button)
    {
        // 切工具 / 点动作前先把手上的文本提交掉（微信语义：文本一交就是固定元素）
        CommitTextEditor();

        if (tool != CutTool.Default)
        {
            _tool = tool;
            if (showPopup)
            {
                // 取色板挂在被点按钮下方（按被点项的水平位置对中）。
                // 🔴 HorizontalOffset 是相对 **PlacementTarget（ToolBar）左缘** 的偏移，
                //    必须用 TranslatePoint 拿按钮相对 ToolBar 的 X —— 之前用
                //    TransformToAncestor(this) 拿到的是窗口坐标，坐标系混用把弹窗
                //    推到工具条以外（用户实测：颜色字体窗口没出现在工具栏下方）。
                double buttonX = button.TranslatePoint(new Point(0, 0), ToolBar).X;
                ColorPopup.HorizontalOffset = Math.Max(0, buttonX + (button.ActualWidth / 2) - 90);
                ColorPopup.IsOpen = true;
            }
        }
        else
        {
            ColorPopup.IsOpen = false;
            // 动作类按钮（撤销/保存/钉图/退出/完成）执行完就弹起，不改当前工具
            button.IsChecked = false;

            switch (id)
            {
                case "undo":
                    UndoLast();
                    break;
                case "save":
                    Save();
                    break;
                case "pin":
                    Pin();
                    break;
                case "exit":
                    Canceled?.Invoke();
                    break;
                case "done":
                    Complete();
                    break;
            }
        }
    }

    private void UndoLast()
    {
        if (AnnotCanvas.Children.Count > 0)
        {
            AnnotCanvas.Children.RemoveAt(AnnotCanvas.Children.Count - 1);
            _selectedElement = null;
        }
    }

    private void BuildPopupContent()
    {
        StackPanel panel = new() { Orientation = Orientation.Horizontal };

        // 字号（8..28）
        panel.Children.Add(new TextBlock
        {
            Text = "\uE8D2",
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 20,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 4, 0),
        });

        ComboBox fontSize = new()
        {
            Width = 64,
            Margin = new Thickness(2, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        foreach (int size in FontSizes)
        {
            fontSize.Items.Add(size);
        }

        fontSize.SelectedItem = _fontSize;
        fontSize.SelectionChanged += (_, _) =>
        {
            if (fontSize.SelectedItem is int size)
            {
                _fontSize = size;
            }
        };
        panel.Children.Add(fontSize);

        // 当前色指示块
        _currentColorSwatch = new RadioButton
        {
            Width = 20,
            Height = 20,
            GroupName = "CurrentColorGroup",
            IsHitTestVisible = false,
            Margin = new Thickness(0, 0, 4, 0),
            Background = new SolidColorBrush(_color),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC)),
            BorderThickness = new Thickness(1),
            Template = CreateSwatchTemplate(circular: true),
        };
        panel.Children.Add(_currentColorSwatch);

        // 14 色板（2 行 × 7 列）
        UniformGrid palette = new() { Rows = 2, Columns = 7, Margin = new Thickness(2, 0, 8, 0) };
        foreach (Color color in PaletteColors)
        {
            Color captured = color;
            RadioButton swatch = new()
            {
                Width = 18,
                Height = 18,
                GroupName = "ColorGroup",
                Margin = new Thickness(2, 2, 0, 2),
                Cursor = Cursors.Hand,
                Background = new SolidColorBrush(color),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC)),
                BorderThickness = new Thickness(1),
                Template = CreateSwatchTemplate(circular: false),
            };
            swatch.Click += (_, _) =>
            {
                _color = captured;
                _currentColorSwatch!.Background = new SolidColorBrush(captured);
            };
            palette.Children.Add(swatch);
        }

        panel.Children.Add(palette);

        // 三档粗细（2 / 5 / 7）
        foreach (int width in (int[])[2, 5, 7])
        {
            int captured = width;
            RadioButton pen = new()
            {
                Width = width + 10,
                Height = width + 10,
                GroupName = "PenGroup",
                Margin = new Thickness(5, 0, 5, 0),
                Cursor = Cursors.Hand,
                Background = new SolidColorBrush(_color),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC)),
                BorderThickness = new Thickness(1),
                Tag = width,
                Template = CreateSwatchTemplate(circular: true),
            };
            pen.Click += (_, _) => _penWidth = captured;
            panel.Children.Add(pen);
        }

        PopupBorder.Child = panel;
    }

    // DIP ↔ 物理像素

    /// <summary>
    /// 把窗口内 DIP 矩形换算成物理屏幕像素矩形（多屏 / 高 DPI 下两者不成 1:1）。
    /// </summary>
    /// <param name="dips">窗口坐标系下的矩形（DIP，左上原点在本窗口）。</param>
    /// <returns>屏幕坐标系下的矩形（物理像素，可为负，虚拟桌面坐标）；宽高按屏幕坐标两点差计算，不会为负。</returns>
    private Rect ToPhysical(Rect dips)
    {
        Point tl = PointToScreen(new Point(dips.Left, dips.Top));
        Point br = PointToScreen(new Point(dips.Right, dips.Bottom));
        return new Rect(tl.X, tl.Y, Math.Max(0, br.X - tl.X), Math.Max(0, br.Y - tl.Y));
    }

    /// <summary>
    /// 把物理屏幕像素矩形换算回窗口 DIP 矩形（<see cref="ToPhysical"/> 的逆运算）。
    /// </summary>
    /// <param name="physical">屏幕坐标系下的矩形（物理像素，虚拟桌面坐标，可为负）。</param>
    /// <returns>窗口坐标系下的矩形（DIP，左上原点在本窗口）；宽高按两点差计算，不会为负。</returns>
    private Rect ToDips(Rect physical)
    {
        Point tl = PointFromScreen(new Point(physical.Left, physical.Top));
        Point br = PointFromScreen(new Point(physical.Right, physical.Bottom));
        return new Rect(tl.X, tl.Y, Math.Max(0, br.X - tl.X), Math.Max(0, br.Y - tl.Y));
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
        Annotate,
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
