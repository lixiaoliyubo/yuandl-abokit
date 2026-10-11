using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Yuandl.DevTools.Interop;

namespace Yuandl.DevTools.Views;

/// <summary>
/// 取色放大镜 —— 迁移自旧工程 <c>Views/ZoomView</c> + <c>Helpers/ZoomViewHelper</c>。
/// </summary>
/// <remarks>
/// <para>
/// <b>交互</b>（与旧实现一致）：滚轮向上从 0 级进入放大状态、每级翻倍，向下退到 0 级即隐藏；
/// 1 级 = 1:1（50×50 原尺寸），2/3/4 级 = 2×/4×/8×。放大镜始终以光标为**中心**。
/// </para>
/// <para>
/// <b>与旧实现的三处必要差异</b>（旧版放大镜实际不可用，详见 README §6.52）：
/// ① 旧版只在"从 0 级进入"的那一次抓图，之后滚轮只改缩放倍数、鼠标移动完全不重抓 →
/// 放大镜是一个**冻结的快照**；这里改为每次鼠标移动换一帧新图 ——
/// 但**图像由取色会话的采样线程产出**（见类注释 ②下方的说明），本窗口只负责画。
/// ② 旧版抓图时会把自己那个 Topmost 浮窗一起拍进去 → 这里用
/// <c>WDA_EXCLUDEFROMCAPTURE</c> 把自己排除在捕获之外；
/// ③ 旧版用 HLSL 像素着色器画网格，这里改用 WPF 绘图笔刷画同一件事
/// （像素边界网格 + 当前像素高亮框）—— 免掉一份编译好的 <c>.cso</c> 着色器字节码。
/// </para>
/// <para>
/// 🔴 <b>本窗口不读屏</b>：一次屏幕读回是一个显示刷新周期（本机 16.7ms），
/// 放在窗口里等于放在 UI 线程上。抓图统归 <c>ColorPickerSession</c> 的采样线程，
/// 本窗口通过 <see cref="SetFrame"/>/<see cref="Follow"/> 接收已冻结的位图。
/// </para>
/// </remarks>
public partial class ColorPickerZoomWindow : Window
{
    /// <summary>抓图边长（旧 <c>BaseZoomImageSize</c>）。</summary>
    private const int SourceSize = 50;

    /// <summary>最低级别 0 = 隐藏。</summary>
    internal const int MinZoomLevel = 0;

    /// <summary>最高级别 4 = 8 倍。</summary>
    internal const int MaxZoomLevel = 4;

    /// <summary>每级翻倍（旧 <c>ZoomFactor = 2</c>）。</summary>
    private const double ZoomBase = 2;

    /// <summary>
    /// 网格出现的门槛（旧 <c>GridEffectBehavior</c>：<c>ZoomFactor &lt; 4</c> 时把网格半径清零）。
    /// </summary>
    private const double GridMinZoomFactor = 4;

    private static readonly TimeSpan ResizeDuration = TimeSpan.FromMilliseconds(200);
    private static readonly IEasingFunction GrowEase = new SineEase { EasingMode = EasingMode.EaseOut };
    private static readonly IEasingFunction ShrinkEase = new QuadraticEase { EasingMode = EasingMode.EaseIn };

    /// <summary>当前缩放级别（0 = 隐藏）。</summary>
    internal int Level { get; private set; }

    public ColorPickerZoomWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => OverlayCaptureExclusion.Apply(this);
    }

    /// <summary>档位对应的显示倍率。</summary>
    private double ZoomFactor => Math.Pow(ZoomBase, Level - 1);

    /// <summary>向上滚一格；已在最高级则不动作。</summary>
    /// <param name="frame">最近一帧采样图像（可能为 <see langword="null"/>，此时只是短暂空窗）。</param>
    internal void ZoomIn(int cursorX, int cursorY, BitmapSource? frame)
    {
        if (Level >= MaxZoomLevel)
        {
            return;
        }

        bool firstEntry = Level == MinZoomLevel;
        Level++;
        Apply(cursorX, cursorY, animate: !firstEntry, firstEntry: firstEntry, frame);
    }

    /// <summary>向下滚一格；退到 <see cref="MinZoomLevel"/> 时隐藏。</summary>
    /// <param name="frame">最近一帧采样图像（可能为 <see langword="null"/>）。</param>
    internal void ZoomOut(int cursorX, int cursorY, BitmapSource? frame)
    {
        if (Level <= MinZoomLevel)
        {
            return;
        }

        Level--;
        if (Level == MinZoomLevel)
        {
            Reset();
            return;
        }

        Apply(cursorX, cursorY, animate: true, firstEntry: false, frame);
    }

    /// <summary>跟随光标：换上以光标为中心的新采样图像并重新居中。</summary>
    /// <param name="frame">由 <c>ColorPickerSession</c> 的采样线程产出的图像（已冻结，可跨线程）。</param>
    /// <remarks>
    /// <para>
    /// 这一条是旧实现**完全没有**的（旧版放大镜只在滚轮时抓一次图）—— 见类注释 ①。
    /// 未进入放大状态时是空操作。
    /// </para>
    /// <para>
    /// 🔴 本方法**不自己抓图**：一次屏幕读回要一个显示刷新周期（本机 16.7ms），
    /// 放在这里就等于放在 UI 线程上。图像由采样线程产好再交过来 —— 见
    /// <c>ColorPickerSession</c> 的线程分工说明。
    /// </para>
    /// </remarks>
    internal void Follow(int cursorX, int cursorY, BitmapSource? frame)
    {
        if (Level <= MinZoomLevel)
        {
            return;
        }

        SetFrame(frame);
        CenterOnCursor(cursorX, cursorY);
    }

    /// <summary>只换图像不动窗口（位置没变、但采样线程又采了一帧时用）。</summary>
    internal void SetFrame(BitmapSource? frame)
    {
        // 抓不到时保留上一帧，不清空 —— 清空会闪一下黑
        if (frame is not null)
        {
            ZoomImage.Source = frame;
        }
    }

    /// <summary>回到 0 级并隐藏。</summary>
    internal void Reset()
    {
        Level = MinZoomLevel;

        // 尺寸动画归零（旧 ResizeBehavior：动画到 0 会取消动画，故这里直接清掉）
        ZoomHost.BeginAnimation(WidthProperty, null);
        ZoomHost.BeginAnimation(HeightProperty, null);
        ZoomHost.Width = 0;
        ZoomHost.Height = 0;
        ZoomImage.Source = null;

        GridOverlay.Visibility = Visibility.Collapsed;
        PixelBoxHost.Visibility = Visibility.Collapsed;

        if (IsVisible)
        {
            Hide();
        }
    }

    private void Apply(int cursorX, int cursorY, bool animate, bool firstEntry, BitmapSource? frame)
    {
        SetFrame(frame);
        UpdateDecorations();

        double target = SourceSize * ZoomFactor;

        if (firstEntry || ZoomHost.Width <= 0)
        {
            ZoomHost.BeginAnimation(WidthProperty, null);
            ZoomHost.BeginAnimation(HeightProperty, null);
            ZoomHost.Width = target;
            ZoomHost.Height = target;
        }
        else if (animate)
        {
            AnimateSize(target);
        }

        CenterOnCursor(cursorX, cursorY);
    }

    /// <summary>按当前倍率刷新网格与"当前像素"高亮框。</summary>
    private void UpdateDecorations()
    {
        double factor = ZoomFactor;
        bool showGrid = factor >= GridMinZoomFactor;

        GridOverlay.Visibility = showGrid ? Visibility.Visible : Visibility.Collapsed;
        PixelBoxHost.Visibility = showGrid ? Visibility.Visible : Visibility.Collapsed;

        if (!showGrid)
        {
            return;
        }

        GridOverlay.Fill = BuildGridBrush(factor);

        // 光标恒落在图像中心像素：该像素格从"图像中心"向右下各铺 factor 个 DIP，
        // 因此居中摆放后再平移半格即可（这也让它在尺寸动画过程中自动跟着走）。
        PixelBoxHost.Width = factor;
        PixelBoxHost.Height = factor;
        PixelBoxShift.X = factor / 2;
        PixelBoxShift.Y = factor / 2;
    }

    private void AnimateSize(double target)
    {
        double from = ZoomHost.Width;
        Duration duration = new(ResizeDuration);
        IEasingFunction ease = target > from ? GrowEase : ShrinkEase;

        // 先落值再动画：避免动画结束瞬间跳变（旧 ResizeBehavior 同样的处理）
        ZoomHost.Width = target;
        ZoomHost.Height = target;

        ZoomHost.BeginAnimation(
            WidthProperty,
            new DoubleAnimation(from, target, duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop },
            HandoffBehavior.SnapshotAndReplace);

        ZoomHost.BeginAnimation(
            HeightProperty,
            new DoubleAnimation(from, target, duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop },
            HandoffBehavior.SnapshotAndReplace);
    }

    /// <summary>把窗口移到"光标正好落在窗口中心"的位置（旧 ZoomViewHelper.ShowZoomView 的迭代法）。</summary>
    private void CenterOnCursor(int cursorX, int cursorY)
    {
        bool firstShow = !IsVisible;
        if (firstShow)
        {
            // 旧实现先透明显示、定位好再显形，避免从上一个位置"飞"过去
            Opacity = 0;
            Show();
        }

        // 旧实现：一般 1~3 次迭代收敛，5 次是防死循环的兜底
        for (int i = 0; i < 5; i++)
        {
            Point inWindow = PointFromScreen(new Point(cursorX, cursorY));

            double diffX = inWindow.X - (Width / 2);
            double diffY = inWindow.Y - (Height / 2);

            const double MinDiff = 0.05;
            if (Math.Abs(diffX) < MinDiff && Math.Abs(diffY) < MinDiff)
            {
                break;
            }

            Left += diffX;
            Top += diffY;
        }

        if (firstShow)
        {
            Opacity = 1;
        }
    }

    /// <summary>
    /// 生成像素网格笔刷：格距 = 当前倍率。
    /// </summary>
    /// <remarks>
    /// 每条格线画成"深色 + 浅色"两笔 1px 的平行线：底色亮时深色线可见、底色暗时浅色线可见，
    /// 因此不需要旧版着色器里那套"按底色决定线色"的分支。
    /// </remarks>
    private static Brush BuildGridBrush(double cell)
    {
        DrawingGroup group = new();

        GeometryGroup geometry = new();

        // 单元左上两条边（局部坐标 0.5 处落笔 → 1px 线恰好压在格边界上）
        geometry.Children.Add(new LineGeometry(new Point(0.5, 0), new Point(0.5, cell)));
        geometry.Children.Add(new LineGeometry(new Point(0, 0.5), new Point(cell, 0.5)));

        group.Children.Add(new GeometryDrawing(
            null,
            new Pen(new SolidColorBrush(Color.FromArgb(0x73, 0x00, 0x00, 0x00)), 1),
            geometry));

        GeometryGroup geometryLight = new();
        geometryLight.Children.Add(new LineGeometry(new Point(1.5, 0), new Point(1.5, cell)));
        geometryLight.Children.Add(new LineGeometry(new Point(0, 1.5), new Point(cell, 1.5)));

        group.Children.Add(new GeometryDrawing(
            null,
            new Pen(new SolidColorBrush(Color.FromArgb(0x73, 0xFF, 0xFF, 0xFF)), 1),
            geometryLight));

        DrawingBrush brush = new(group)
        {
            TileMode = TileMode.Tile,
            ViewboxUnits = BrushMappingMode.Absolute,
            ViewportUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, cell, cell),
            Viewport = new Rect(0, 0, cell, cell),
            Stretch = Stretch.Fill,
        };

        brush.Freeze();
        return brush;
    }
}
