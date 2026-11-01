// 【模块】Yuandl.Platform/Interop/WindowEffects.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System.Windows;
using System.Windows.Interop;

namespace Yuandl.Platform.Interop;

/// <summary>
/// 宿主窗体外观：Windows 11 圆角 + 系统投影（由 DWM 绘制）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么只能靠 DWM。</b>本窗自绘标题栏，因此是 <c>WindowStyle="None"</c>；
/// 而"自绘阴影"（在窗口外留一圈渐变边）要求窗口支持 <c>AllowsTransparency</c>，
/// 那会把窗口变成<b>分层窗口</b> —— WebView2 是 HWND 子窗口，在分层窗口上无法正常合成
/// （见 <c>MainWindow.xaml</c> 的注释）。于是阴影与圆角都只能请 DWM 画：
/// 它是"非分层 + 无边框"这一组合下唯一还能画出这两样的组件。
/// </para>
/// <para>
/// <b>投影的前提是"有框架"。</b><c>WindowChrome</c> 的 <c>GlassFrameThickness="0"</c>
/// 把 DWM 框架收成 0 面积，系统据此判定本窗没有框架 → 不画投影，窗口看上去"贴"在桌面上。
/// 把框架延伸 1px 进客户区即可恢复投影；代价是最外圈 1px 由 DWM 而非 WPF 绘制
/// （配上 <c>DWMWA_USE_IMMERSIVE_DARK_MODE</c> 后它与窗体底色同调，肉眼即系统边框线）。
/// </para>
/// <para>
/// 🔴 <b>圆角只在 Windows 11（build ≥ 22000）生效。</b>
/// <c>DWMWA_WINDOW_CORNER_PREFERENCE</c> 在 Windows 10 上是未知属性，调用返回
/// <c>E_INVALIDARG</c>，此时<b>保持直角 + 仍有投影</b>。刻意不用 <c>SetWindowRgn</c> 降级：
/// 区域裁剪没有抗锯齿（角上是台阶状锯齿），且它替换掉窗口区域后会把刚拿到的 DWM 投影
/// 一起裁掉，还要在每次尺寸/DPI 变化时重算。那是"未经实测的复杂降级"换"一点点观感"，
/// 不划算 —— 宁可明确地不做。
/// </para>
/// <para>
/// <b>调用时机。</b>DWM 的这几个属性都是"写一次即生效、并被系统记住"，但两个时刻必须重写：
/// ① 最大化 ↔ 还原（最大化必须直角，否则四角会露出桌面）；
/// ② 主题切换（1px 边框线的明暗要跟着变）。
/// </para>
/// </remarks>
internal static class WindowEffects
{
    /// <summary>
    /// 框架延伸宽度（物理像素）。1px 足够让 DWM 认定"本窗有框架"。
    /// </summary>
    private const int FrameExtensionPixels = 1;

    /// <summary>
    /// Windows 11 首个正式版的 build 号。
    /// </summary>
    private const int Windows11Build = 22000;

    /// <summary>
    /// 「不支持圆角」只提醒一次，避免最大化/主题切换时刷屏。
    /// </summary>
    private static bool _reportedNoRoundedCorners;

    /// <summary>
    /// 本机是否支持 DWM 圆角（Windows 11 及以上）。
    /// </summary>
    /// <remarks>
    /// 用 <see cref="Environment.OSVersion"/> 而非 <c>GetVersionEx</c>：
    /// .NET Core 起它走 <c>RtlGetVersion</c>，不受应用清单里 <c>supportedOS</c>
    /// 的兼容性垫片影响（后者会把版本谎报成 6.2）。已实测本机返回 10.0.26100。
    /// </remarks>
    public static bool SupportsRoundedCorners =>
        Environment.OSVersion.Version.Build >= Windows11Build;

    /// <summary>
    /// 应用全部外观设置。
    /// </summary>
    /// <param name="window">目标窗口。</param>
    /// <param name="maximized">是否最大化（最大化要直角）。</param>
    /// <param name="dark">是否暗色主题。</param>
    /// <returns>窗口句柄尚未创建时返回 <see langword="false"/>（此时 DWM 无从下手）。</returns>
    public static bool Apply(Window window, bool maximized, bool dark)
    {
        IntPtr handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            // 🔴 WindowInteropHelper.Handle **不会**替窗口创建句柄；未创建时是 Zero。
            //    调用方应在 SourceInitialized 之后再调（见 MainWindow）。
            return false;
        }

        ApplyDarkMode(handle, dark);
        ApplyShadow(handle);
        ApplyRoundedCorners(handle, round: !maximized);
        return true;
    }

    /// <summary>
    /// 以「按住标题栏」的方式拖动窗口。
    /// </summary>
    /// <param name="window">目标窗口。</param>
    /// <returns>句柄尚未创建时返回 <see langword="false"/>。</returns>
    /// <remarks>
    /// <para>
    /// <b>为什么不用 CSS 的 app-region。</b>WebView2 虽支持 <c>-webkit-app-region: drag</c>，
    /// 但一旦使用，该区域的鼠标事件就不再派发给页面（前端拿不到 mousedown），
    /// 而且不同运行时版本的行为并不一致。改为前端在 mousedown 时调一次桥接，
    /// 由宿主走标准的 <c>ReleaseCapture + WM_NCLBUTTONDOWN(HTCAPTION)</c>：
    /// 这是系统原生的拖窗路径，贴边分屏、高 DPI、多显示器全部由系统处理。
    /// </para>
    /// <para>
    /// 🔴 <c>SendMessage</c> 会进入系统的<b>模态拖窗循环</b>，直到用户松开鼠标才返回 ——
    /// 调用方（桥接方法）在整个拖动过程中是阻塞的，这是预期行为。
    /// </para>
    /// </remarks>
    public static bool BeginDrag(Window window)
    {
        IntPtr handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        // 先释放捕获：不释放的话系统不会把这次点击当成"开始拖动标题栏"
        NativeMethods.ReleaseCapture();
        NativeMethods.SendMessage(
            handle,
            NativeMethods.WmNcLButtonDown,
            (IntPtr)NativeMethods.HtCaption,
            IntPtr.Zero);
        return true;
    }

    /// <summary>
    /// 系统画的边框线 / 圆角随主题明暗 —— 不设的话暗色窗体边缘会有一圈浅色描边。
    /// </summary>
    /// <param name="handle">窗口句柄。</param>
    /// <param name="dark">是否暗色主题。</param>
    private static void ApplyDarkMode(IntPtr handle, bool dark)
    {
        int value = dark ? 1 : 0;
        NativeMethods.DwmSetWindowAttribute(
            handle, NativeMethods.DwmwaUseImmersiveDarkMode, ref value, sizeof(int));
    }

    /// <summary>
    /// 恢复 DWM 投影。
    /// </summary>
    /// <param name="handle">窗口句柄。</param>
    private static void ApplyShadow(IntPtr handle)
    {
        // ① 显式要求 DWM 渲染非客户区。对本组合（无系统标题栏）严格说不是必需，
        //    但它零成本，且在部分 Windows 10 显示驱动组合下是投影出现的必要条件。
        int enabled = NativeMethods.DwmNcrpEnabled;
        NativeMethods.DwmSetWindowAttribute(
            handle, NativeMethods.DwmwaNcRenderingPolicy, ref enabled, sizeof(int));

        // ② 关键一步：给框架 1px 面积。没有框架就没有投影。
        MARGINS margins = new()
        {
            Left = FrameExtensionPixels,
            Right = FrameExtensionPixels,
            Top = FrameExtensionPixels,
            Bottom = FrameExtensionPixels,
        };

        int hr = NativeMethods.DwmExtendFrameIntoClientArea(handle, ref margins);
        if (hr != 0)
        {
            AppLog.Info($"[外观] 扩展 DWM 框架失败，hr=0x{hr:X8}（窗口将没有系统投影）");
        }
    }

    /// <summary>
    /// 圆角 / 直角切换（Windows 10 上为无操作）。
    /// </summary>
    /// <param name="handle">窗口句柄。</param>
    /// <param name="round">为 <c>true</c> 设圆角，为 <c>false</c> 设直角（最大化时必须直角）。</param>
    private static void ApplyRoundedCorners(IntPtr handle, bool round)
    {
        if (!SupportsRoundedCorners)
        {
            if (!_reportedNoRoundedCorners)
            {
                _reportedNoRoundedCorners = true;
                AppLog.Info(
                    $"[外观] 系统 build {Environment.OSVersion.Version.Build} 不支持 DWM 圆角（需 22000+），保持直角");
            }

            return;
        }

        int preference = round
            ? NativeMethods.DwmWindowCornerRound
            : NativeMethods.DwmWindowCornerDoNotRound;

        int hr = NativeMethods.DwmSetWindowAttribute(
            handle, NativeMethods.DwmwaWindowCornerPreference, ref preference, sizeof(int));

        if (hr != 0)
        {
            AppLog.Info(
                $"[外观] 设置{(round ? "圆角" : "直角")}失败，hr=0x{hr:X8}");
        }
    }
}
