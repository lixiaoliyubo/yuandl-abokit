// 【窗口】灵动岛阴影垫底窗的代码侧（XAML 同目录 DynamicIslandShadowWindow.xaml）
// 【性质】由 DynamicIslandWindow 创建与逐帧同步；提供 SyncTo（矩形/圆角/明暗/动画）、
//         KillAnimations（拖动开始时切断动画避免错位）、SyncZOrder（插到岛 HWND 之后）。

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using Rect = System.Windows.Rect;

namespace Yuandl.Services.Desktop.Views;

/// <summary>
/// 灵动岛的阴影垫底窗口：承担卡片投影与岛圆角锯齿的抗锯齿垫底两层职责。
/// </summary>
/// <remarks>
/// <para>
/// 🔴 <b>为什么需要这个窗口</b>：岛窗口因 WebView2 windowed hosting 既不能用分层窗口、
/// 也不能用 DWM 系统圆角（实测组合会让 Chrome 合成器停帧），只能用
/// <c>SetWindowRgn</c> 裁圆角 —— 而 region 是 1bit 掩码、边缘无抗锯齿，放大看是
/// 阶梯锯齿（2026-11-16 用户反馈）。把一个 AA 完美的同色圆角实底垫在岛底下、
/// 外扩约 1px，岛 region 的锯齿像素全部落在同色实底内部，视觉边界变成实底的
/// 平滑 AA 边缘；同一窗口顺带用 <see cref="DropShadowEffect"/> 画投影。
/// </para>
/// <para>
/// 🔴 <b>鼠标穿透</b>：句柄建好后加 <c>WS_EX_TRANSPARENT</c>，整窗（含垫底环带）
/// 点击穿透到桌面；岛自身的点击不受影响（岛在本窗之上）。
/// </para>
/// </remarks>
public partial class DynamicIslandShadowWindow : Window
{
    /// <summary>窗口四周（左/右/上）比岛矩形多出的留白（DIP，容纳投影扩散）。</summary>
    public const double PadSide = 30;

    /// <summary>窗口底部比岛矩形多出的留白（DIP）：投影 ShadowDepth=4 向下偏移，底部多留。</summary>
    public const double PadBottom = 44;

    /// <summary>位置/尺寸动画时长（毫秒）：与前端 CSS 卡片 transition 440ms 对齐（岛窗口的 region 动画共用此值）。</summary>
    public const int AnimMilliseconds = 440;

    /// <summary>动画结束后仍忽略位置直同步的缓冲（毫秒），避免 WPF 属性触发的回调抢跑。</summary>
    private const int AnimTailMilliseconds = 80;

    /// <summary>动画总窗口（毫秒）：时长 + 尾部缓冲，岛侧据此设置忽略窗口期。</summary>
    public const int AnimWindowMilliseconds = AnimMilliseconds + AnimTailMilliseconds;

    /// <summary>当前卡片圆角半径（DIP）。</summary>
    private double _radius;

    /// <summary>当前是否深色主题（决定投影浓度）。</summary>
    private bool _dark;

    /// <summary>位置/尺寸动画缓动曲线：与前端 CSS <c>cubic-bezier(0.32, 0.72, 0, 1)</c> 对齐。</summary>
    private static KeySpline EaseSpline => new(0.32, 0.72, 0, 1);

    /// <summary>
    /// 构造阴影窗口：初始化组件并挂钩句柄创建事件（补充穿透扩展样式）。
    /// </summary>
    public DynamicIslandShadowWindow()
    {
        InitializeComponent();
        SourceInitialized += OnShadowSourceInitialized;
    }

    /// <summary>
    /// 同步岛矩形 → 本窗位置/尺寸/圆角/投影浓淡。
    /// </summary>
    /// <remarks>
    /// 🔴 首次显示（含岛从隐藏恢复）直接落位不播动画，避免从旧位置滑入；
    ///     之后展开/收起走 440ms 动画，与卡片 CSS 生长同步。
    /// 🔴 动画先 <c>SetValue</c> 目标值再 <c>BeginAnimation</c>（From=当前视觉值）：
    ///     动画结束回落 base value 时两者一致，不会闪跳。
    /// </remarks>
    /// <param name="islandRect">岛窗口矩形（DIP，屏幕坐标）。</param>
    /// <param name="radiusDip">岛卡片圆角半径（DIP）。</param>
    /// <param name="cardColor">岛卡片底色（与岛窗口 Background 同值，含 alpha）。</param>
    /// <param name="dark">是否深色主题（深色投影更浓）。</param>
    /// <param name="animate">是否播位置/尺寸动画。</param>
    /// <param name="islandHandle">岛 HWND（同步 z-order 用；传 Zero 则跳过排序）。</param>
    public void SyncTo(Rect islandRect, double radiusDip, Color cardColor, bool dark, bool animate, IntPtr islandHandle)
    {
        bool shapesDirty = Math.Abs(radiusDip - _radius) > 0.01 || dark != _dark;
        _radius = radiusDip;
        _dark = dark;
        if (shapesDirty)
        {
            ApplyShapes(cardColor);
        }

        Rect target = new(
            islandRect.Left - PadSide,
            islandRect.Top - PadSide,
            islandRect.Width + (PadSide * 2),
            islandRect.Height + PadSide + PadBottom);

        if (!IsVisible)
        {
            SetRectDirect(target);
            Show();
            SyncZOrder(islandHandle);
            return;
        }

        if (!animate)
        {
            SetRectDirect(target);
            SyncZOrder(islandHandle);
            return;
        }

        AnimateRect(target);
        SyncZOrder(islandHandle);
    }

    /// <summary>
    /// 立即切断进行中的位置/尺寸动画（拖动开始时调用，避免动画窗口期吞掉逐帧同步）。
    /// </summary>
    public void KillAnimations()
    {
        BeginAnimation(LeftProperty, null);
        BeginAnimation(TopProperty, null);
        BeginAnimation(WidthProperty, null);
        BeginAnimation(HeightProperty, null);
    }

    /// <summary>
    /// 把本窗 z-order 插到岛窗口正后方（岛之下、其他置顶窗之上）。
    /// </summary>
    /// <param name="islandHandle">岛 HWND（Zero 时跳过）。</param>
    public void SyncZOrder(IntPtr islandHandle)
    {
        if (islandHandle == IntPtr.Zero)
        {
            return;
        }

        IntPtr self = new WindowInteropHelper(this).Handle;
        if (self == IntPtr.Zero)
        {
            return;
        }

        _ = SetWindowPos(
            self,
            islandHandle,
            0, 0, 0, 0,
            SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    /// <summary>
    /// 句柄创建完成：补鼠标穿透 / 不抢激活 / 不上 Alt+Tab 的扩展样式。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void OnShadowSourceInitialized(object? sender, EventArgs e)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        IntPtr ex = GetWindowLongPtr(hwnd, GwlExStyle);
        _ = SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(ex.ToInt64() | WsExTransparent | WsExNoActivate | WsExToolWindow));
    }

    /// <summary>
    /// 按当前圆角/明暗刷新两层形状：阴影层圆角、垫底层圆角+底色、投影浓度。
    /// </summary>
    /// <param name="cardColor">岛卡片底色（含 alpha）。</param>
    private void ApplyShapes(Color cardColor)
    {
        ShadowShape.CornerRadius = new CornerRadius(_radius);
        PadShape.CornerRadius = new CornerRadius(_radius + 1);
        PadShape.Background = new SolidColorBrush(cardColor);
        if (ShadowShape.Effect is DropShadowEffect effect)
        {
            effect.Opacity = _dark ? 0.5 : 0.32;
        }
    }

    /// <summary>
    /// 不播动画直接落位（并切断在途动画，防止 HoldEnd 值覆盖新赋值）。
    /// </summary>
    /// <param name="target">目标窗口矩形（DIP，屏幕坐标）。</param>
    private void SetRectDirect(Rect target)
    {
        KillAnimations();
        Left = target.Left;
        Top = target.Top;
        Width = target.Width;
        Height = target.Height;
    }

    /// <summary>
    /// 四属性各自播 440ms 缓动到位；差值极小的属性跳过。
    /// </summary>
    /// <param name="target">目标窗口矩形（DIP，屏幕坐标）。</param>
    private void AnimateRect(Rect target)
    {
        AnimateProperty(LeftProperty, target.Left);
        AnimateProperty(TopProperty, target.Top);
        AnimateProperty(WidthProperty, target.Width);
        AnimateProperty(HeightProperty, target.Height);
    }

    /// <summary>
    /// 单属性缓动：先把 base value 设为目标，再从当前视觉值动画过去。
    /// </summary>
    /// <remarks>
    /// 🔴 用 <see cref="SplineDoubleKeyFrame"/>（KeySpline）而不是 EasingFunction ——
    ///     WPF 没有 SplineEase 类；KeySpline 恰好与 CSS cubic-bezier 四参数一一对应。
    /// </remarks>
    /// <param name="property">目标依赖属性（Left/Top/Width/Height）。</param>
    /// <param name="to">目标值（DIP）。</param>
    private void AnimateProperty(DependencyProperty property, double to)
    {
        double from = (double)GetValue(property);
        if (Math.Abs(from - to) < 0.01)
        {
            return;
        }

        SetValue(property, to);
        SplineDoubleKeyFrame frame = new(to, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(AnimMilliseconds)))
        {
            KeySpline = EaseSpline,
        };
        DoubleAnimationUsingKeyFrames animation = new();
        animation.KeyFrames.Add(frame);
        BeginAnimation(property, animation, HandoffBehavior.SnapshotAndReplace);
    }

    private const int GwlExStyle = -20;
    private const long WsExTransparent = 0x00000020;
    private const long WsExNoActivate = 0x08000000;
    private const long WsExToolWindow = 0x00000080;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoActivate = 0x0010;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);
}
