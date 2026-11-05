// 【模块】Yuandl.DevTools/WindowShadow.xaml.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System.Windows;
using System.Windows.Interop;
using Yuandl.Platform.Interop;

namespace Yuandl.DevTools;

/// <summary>
/// Windows 10 上的主窗口投影：一个透明的跟随窗口，自绘圆角阴影垫在主窗口正下方。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么需要它。</b>主窗口是 <c>WindowStyle="None" + WindowChrome</c> 的无框架窗口，
/// Windows 11 的 DWM 会为它画投影（配合 <c>DWMWA_WINDOW_CORNER_PREFERENCE</c>），
/// Windows 10 不会 —— 本机实测（2026-11-05 用户反馈）：区域裁剪的圆角有了，投影没有。
/// 而 <c>AllowsTransparency</c> 的分层窗口上 WebView2 无法渲染（空域问题，见
/// <c>MainWindow.xaml</c> 注释），所以主窗口自身不能自绘阴影；
/// 唯一出路是把阴影画在一个**独立的透明窗口**里垫在主窗口下面。
/// Electron / Chromium 无边框窗口用的就是同款思路。
/// </para>
/// <para>
/// <b>z 序约定。</b>影子必须始终紧贴主窗口**正下方**：其余窗口盖住主窗口时必须连影子
/// 一起盖住，否则会出现"窗口被压住了、影子还浮在最上"的鬼影。不用 WPF 的
/// <c>Owner</c>（它会反过来把影子放在主窗口之上，而且句柄创建后再设 Owner 行为不可靠），
/// 改由主窗口在 <c>WM_WINDOWPOSCHANGED</c> 里调 <see cref="FollowBelow"/> 把影子
/// <c>SetWindowPos(InsertAfter=主窗口)</c> 钉住。
/// </para>
/// <para>
/// <b>位置同步。</b>🔴 2026-11-05 用户反馈「阴影还是没有」的根因：启动揭幕是**改
/// <c>Left</c>/<c>Top</c>** 把主窗口从屏幕外挪回屏幕中央，而影子当时只订阅了
/// <c>SizeChanged</c> / <c>StateChanged</c> —— 位置变了没人通知，影子一直停在
/// <c>Show()</c> 那一刻的坐标上（用户看到的是"窗口没有阴影"）。
/// 现在 <c>LocationChanged</c> 也订阅，并且由 <see cref="MainWindow"/> 在
/// 挪窗 / 揭幕后显式调 <see cref="Refresh"/> 兜底。
/// </para>
/// <para>
/// <b>交互隔离。</b>影子带 <c>WS_EX_TOOLWINDOW</c>（不进 Alt-Tab / 任务视图）、
/// <c>WS_EX_NOACTIVATE</c>（点不激活）、<c>WS_EX_TRANSPARENT</c>（鼠标穿透 ——
/// 主窗口圆角外露出的阴影区域，点击要落到下面的桌面/窗口）。
/// </para>
/// </remarks>
public partial class WindowShadow : Window
{
    /// <summary>
    /// 阴影绘制余量（DIP，四周）。须与 XAML 里 <c>Root.Margin</c> 一致：
    /// 要容纳 <c>BlurRadius(24) + ShadowDepth(6)</c> 再留缓冲。
    /// </summary>
    private const double ShadowMargin = 40;

    /// <summary>
    /// 被跟随的主窗口。
    /// </summary>
    private readonly Window _owner;

    /// <summary>
    /// 影子当前是否处于「已显示」状态（避免重复 <c>Show</c> / <c>Hide</c> 引起闪烁）。
    /// </summary>
    private bool _shown;

    /// <summary>
    /// 构造并订阅主窗口的位置 / 尺寸 / 状态 / 可见性事件。
    /// </summary>
    /// <remarks>
    /// 🔴 构造时**不 <c>Show()</c>**：此刻主窗口自己还没显示（<c>Visibility</c> 为
    /// <c>Hidden</c>），先弹影子会在桌面中心闪一下。等主窗口真正可见时由
    /// <see cref="SyncToOwner"/> 拉起。
    /// </remarks>
    /// <param name="owner">要投影的主窗口。</param>
    public WindowShadow(Window owner)
    {
        _owner = owner;
        InitializeComponent();

        // 位置变化必须订阅：启动揭幕就是靠改 Left/Top 完成的（见类注释）
        owner.LocationChanged += (_, _) => SyncToOwner();
        owner.SizeChanged += (_, _) => SyncToOwner();
        owner.StateChanged += (_, _) => SyncToOwner();
        owner.IsVisibleChanged += (_, _) => SyncToOwner();
        owner.Closed += (_, _) => Close();
        SourceInitialized += (_, _) => DisableInteraction();
    }

    /// <summary>
    /// 立即按主窗口当前状态重新对齐（位置 / 尺寸 / 显隐）。
    /// </summary>
    /// <remarks>
    /// 主窗口挪窗、揭幕、切主题之后显式调用一次 —— 事件订阅已经覆盖了绝大多数场景，
    /// 这里是「宁可多对齐一次」的兜底（幂等，代价只有一次 <c>SetWindowPos</c>）。
    /// </remarks>
    public void Refresh() => SyncToOwner();

    /// <summary>
    /// 把影子钉到主窗口正下方（z 序紧跟其后）。
    /// </summary>
    /// <param name="ownerHandle">主窗口句柄（作为 InsertAfter 目标）。</param>
    /// <remarks>
    /// 由主窗口的 <c>WM_WINDOWPOSCHANGED</c> 驱动 —— 移动 / 缩放 / 激活都会触发，
    /// 幂等调用无额外代价（矩形不变时 <c>SetWindowPos</c> 不重绘）。
    /// </remarks>
    public void FollowBelow(IntPtr ownerHandle)
    {
        IntPtr handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero || ownerHandle == IntPtr.Zero || !_shown)
        {
            return;
        }

        const uint flags = NativeMethods.SwpNoSize | NativeMethods.SwpNoMove
            | NativeMethods.SwpNoActivate;
        NativeMethods.SetWindowPos(handle, ownerHandle, 0, 0, 0, 0, flags);
    }

    /// <summary>
    /// 给影子窗口叠加交互隔离样式（工具窗 / 不激活 / 鼠标穿透）。
    /// </summary>
    private void DisableInteraction()
    {
        IntPtr handle = new WindowInteropHelper(this).Handle;
        long exStyle = NativeMethods.GetWindowLongPtr(handle, NativeMethods.GwlExStyle).ToInt64();
        exStyle |= NativeMethods.WsExToolWindow
            | NativeMethods.WsExNoActivate
            | NativeMethods.WsExTransparent;
        NativeMethods.SetWindowLongPtr(handle, NativeMethods.GwlExStyle, (IntPtr)exStyle);
    }

    /// <summary>
    /// 与主窗口对齐：位置尺寸同步 + 按窗口状态显隐（最大化 / 最小化 / 隐藏时收起）。
    /// </summary>
    /// <remarks>
    /// 🔴 主窗口 <c>Left</c> 在从未定位过时是 <c>NaN</c>，直接算会抛异常 —— 跳过本次，
    ///    等 <c>LocationChanged</c>（第一次定位必然触发）再来。
    /// 🔴 用 <c>Show</c>/<c>Hide</c> 而不是改 <c>Visibility</c>：<c>Show()</c> 之后
    ///    再赋 <c>Visibility=Hidden</c> 会走 WPF 的隐藏路径，而 <c>Visibility=Visible</c>
    ///    在分层窗口上恢复显示时偶发不重绘（表现为影子彻底消失）。
    /// </remarks>
    private void SyncToOwner()
    {
        if (double.IsNaN(_owner.Left) || double.IsNaN(_owner.Top))
        {
            return;
        }

        // 最大化（直角铺满工作区，无投影）/ 最小化 / 整体不可见（启动加载动画期间）时收起
        bool collapsed = _owner.WindowState != WindowState.Normal || !_owner.IsVisible;
        if (collapsed)
        {
            if (_shown)
            {
                Hide();
                _shown = false;
            }

            return;
        }

        double width = _owner.ActualWidth >= 1 ? _owner.ActualWidth : _owner.Width;
        double height = _owner.ActualHeight >= 1 ? _owner.ActualHeight : _owner.Height;
        if (width < 1 || height < 1)
        {
            return;
        }

        // 先定位再显示：避免影子在旧坐标上闪一帧
        Left = _owner.Left - ShadowMargin;
        Top = _owner.Top - ShadowMargin;
        Width = width + ShadowMargin * 2;
        Height = height + ShadowMargin * 2;

        if (!_shown)
        {
            Show();
            _shown = true;
            AppLog.Info($"[外观] 影子窗口已显示：{Width:F0}x{Height:F0} @ ({Left:F0},{Top:F0})");
        }
    }
}
