// 【模块】Yuandl.Platform/Interop/WindowEffects.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Yuandl.Platform.Interop;

/// <summary>
/// 宿主窗体外观：Windows 11 圆角 + 系统投影（由 DWM 绘制）；Windows 10 区域圆角 + 影子窗口投影。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么只能靠 DWM（Win11）。</b>本窗自绘标题栏，因此是 <c>WindowStyle="None"</c>；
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
/// 🔴 <b>圆角与投影双轨</b>：Windows 11（build ≥ 22000）用
/// <c>DWMWA_WINDOW_CORNER_PREFERENCE</c>（DWM 画的抗锯齿圆角，与投影共存）；
/// Windows 10 没有该属性 → 圆角降级为 <c>SetWindowRgn</c> 区域裁剪。已实测（本机 Win11
/// 强制区域路径对照）：区域裁剪不杀 DWM 投影，但 Win10 的 DWM 本来就不给无框架窗口画
/// 投影 —— 所以 Win10 的投影由主窗口垫在下面的透明影子窗口自绘
/// （<c>WindowShadow</c>，Electron 同款思路），本类在 Win10 上不再做框架扩展，
/// <see cref="ApplyShadow"/> 只在 DWM 轨道（Win11）调用。
/// 区域按**当时的物理尺寸**算死，尺寸 / DPI 变化后由 MainWindow 的
/// <c>SizeChanged</c> / <c>DpiChanged</c> 重算，最大化 / 还原走 <see cref="Apply"/>。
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
    /// 外观模式是否已写入日志（<see cref="Apply"/> 会被尺寸/主题变化反复调用，只记首次）。
    /// </summary>
    private static bool _modeLogged;

    /// <summary>
    /// Windows 11 22H2 首个正式版的 build 号（系统 backdrop 亚克力起点）。
    /// </summary>
    private const int Windows1122H2Build = 22621;

    /// <summary>
    /// Windows 11 首个正式版的 build 号。
    /// </summary>
    private const int Windows11Build = 22000;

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
    /// 是否改用 <c>SetWindowRgn</c> 区域裁剪实现圆角（Windows 10 默认走这条路）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// Windows 11 上正常走 DWM 圆角属性。设环境变量
    /// <c>YUANDL_FORCE_REGION_CORNERS=1</c> 可强制在 Windows 11 上也走区域裁剪 ——
    /// 这是为了在没有 Windows 10 实机的环境下复现/验证 Windows 10 的表现
    /// （区域裁剪与 DWM 投影的关系无法凭文档判断，必须看图）。
    /// </para>
    /// <para>
    /// 诊断开关每次读环境变量即可：<see cref="Apply"/> 的调用频率是「窗口尺寸变化」级别，
    /// 不是热路径，无需缓存。
    /// </para>
    /// </remarks>
    public static bool UsesRoundedRegion =>
        !SupportsRoundedCorners
        || Environment.GetEnvironmentVariable("YUANDL_FORCE_REGION_CORNERS") == "1";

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

        // 投影双轨：Win11 走 DWM 框架扩展；Win10 的 DWM 不给无框架窗口画投影
        // （本机实测强制区域路径时投影仍在 = region 不杀投影，是 Win10 DWM 不画），
        // 改由 MainWindow 的影子窗口（WindowShadow）自绘 —— 这里必须跳过框架扩展，
        // 否则 Win10 上万一 DWM 也画了一笔，两层影子叠加。
        if (!UsesRoundedRegion)
        {
            ApplyShadow(handle);
        }

        ApplyRoundedCorners(handle, round: !maximized);

        // 外观模式只在首次记录（此后重复 Apply 只是重写属性，模式不会变）
        if (!_modeLogged)
        {
            _modeLogged = true;
            bool region = UsesRoundedRegion;
            AppLog.Info(
                $"[外观] 圆角模式={(region ? "SetWindowRgn 区域裁剪" : "DWM 圆角属性")}，" +
                $"build={Environment.OSVersion.Version.Build}，" +
                $"强制区域={Environment.GetEnvironmentVariable("YUANDL_FORCE_REGION_CORNERS") ?? "<未设>"}");
        }

        return true;
    }

    /// <summary>
    /// 只设置圆角（不做投影 / 暗色模式 / 框架扩展）—— 挂件等玻璃背景窗口用。
    /// </summary>
    /// <param name="window">目标窗口。</param>
    /// <param name="round">为 <see langword="true"/> 设圆角，为 <see langword="false"/> 设直角。</param>
    /// <remarks>
    /// 🔴 刻意不走 <see cref="Apply"/>：它的投影路径会把 DWM 框架扩展压成 1px，
    /// 会覆盖玻璃背景窗口的整窗玻璃（亚克力只画在玻璃面积里）。
    /// </remarks>
    public static void ApplyCornersOnly(Window window, bool round)
    {
        IntPtr handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        ApplyRoundedCorners(handle, round);
    }

    /// <summary>
    /// 给窗口启用系统级亚克力模糊背景（挂件专用）。
    /// </summary>
    /// <param name="window">目标窗口（背景必须透明，且不得开 <c>AllowsTransparency</c>）。</param>
    /// <returns>句柄尚未创建或系统不支持时返回 <see langword="false"/>（调用方按不透明窗口降级）。</returns>
    /// <remarks>
    /// <para>
    /// <b>双轨实现。</b>Windows 11 22H2（build 22621）起走官方
    /// <c>DWMWA_SYSTEMBACKDROP_TYPE = DWMSBT_TRANSIENTWINDOW</c>（系统亚克力）；
    /// 更早的系统回退到 <c>SetWindowCompositionAttribute</c> 的
    /// ACRYLICBLURBEHIND。🔴 24H2（build 26100，本机）上 blur behind 这条老路
    /// **已经失效** —— 表现为无论 tint/玻璃框架怎么调窗口都不透
    /// （2026-11-14 用户实测两轮抓出），必须走 backdrop 轨道。
    /// </para>
    /// <para>
    /// 🔴 <b>backdrop 需要玻璃框架面积</b>：与老路一样只画在 DWM 玻璃覆盖的
    /// 区域里，本方法开头做整窗玻璃扩展（margins 全 -1，sheet of glass）。
    /// 配套要求：WPF 窗口 <c>Background="Transparent"</c>、
    /// WindowChrome <c>GlassFrameThickness</c> 不得为 0（见挂件 XAML）。
    /// </para>
    /// <para>
    /// 🔴 backdrop 的明暗跟随 <c>DWMWA_USE_IMMERSIVE_DARK_MODE</c>：
    /// 挂件"不跟主题"（用户 2026-11-14 要求），固定按浅色系统外观呈现。
    /// </para>
    /// <para>
    /// 🔴 <b>只对前台窗口有效，别用在常驻非激活窗口上</b>：系统亚克力在窗口失去激活后
    /// 会回退成纯色（Windows 11 的设计）。桌面挂件这类"永远置底、从不激活"的窗口
    /// 用它只会得到一张灰卡（2026-11-14 实测：启动瞬间能糊，点一下别处就变灰）。
    /// 那种场景请改用"抓桌面像素 + WPF BlurEffect 自绘"（见 CalendarWidgetWindow）。
    /// </para>
    /// <para>
    /// 🔴 <b>三层前提，少一层都不出效果</b>（2026-11-14 定位到"调了没反应"的真正原因）：
    /// ① WPF 窗口不得是分层窗口（<c>AllowsTransparency=True</c> 的窗口走软件合成，
    /// DWM 的模糊层被整体绕过）；
    /// ② 调用方必须把 <c>HwndSource.CompositionTarget.BackgroundColor</c> 设成全透明，
    /// 否则 WPF 会用不透明底色把玻璃层盖死；
    /// ③ 窗口 <c>Background</c> 也要 <c>Transparent</c>，且不得挂
    /// <c>WindowChrome</c> 的 <c>GlassFrameThickness=0</c>。
    /// </para>
    /// </remarks>
    public static bool ApplyAcrylic(Window window)
    {
        IntPtr handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        // 整窗玻璃：margins 全 -1 是系统约定的"扩展到整个客户区"写法。
        // 没有这一步，模糊只在框架面积（可能只有 1px）里生效。
        MARGINS glass = new() { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        int glassHr = NativeMethods.DwmExtendFrameIntoClientArea(handle, ref glass);
        if (glassHr != 0)
        {
            AppLog.Info($"[外观] 扩展整窗玻璃失败，hr=0x{glassHr:X8}（亚克力将只有框架面积）");
        }

        // 固定浅色外观：亚克力层的明暗跟暗色模式属性走，挂件不跟主题
        int lightMode = 0;
        NativeMethods.DwmSetWindowAttribute(
            handle, NativeMethods.DwmwaUseImmersiveDarkMode, ref lightMode, sizeof(int));

        // 主路：Win11 22H2+ 官方系统亚克力
        if (Environment.OSVersion.Version.Build >= Windows1122H2Build)
        {
            // 无边框玻璃窗上必须去掉 DWM 画的 1px 边框线，否则整块玻璃被切成"带框方块"
            int noBorder = NativeMethods.DwmColorNone;
            NativeMethods.DwmSetWindowAttribute(
                handle, NativeMethods.DwmwaBorderColor, ref noBorder, sizeof(int));

            int backdrop = NativeMethods.DwmBackdropTransientWindow;
            int backdropHr = NativeMethods.DwmSetWindowAttribute(
                handle, NativeMethods.DwmwaSystemBackdropType, ref backdrop, sizeof(int));
            if (backdropHr == 0)
            {
                return true;
            }

            AppLog.Info(
                $"[外观] 系统亚克力 backdrop 设置失败，hr=0x{backdropHr:X8}，回退 blur behind");
        }

        // 回退：老系统的 blur behind（着色用 AABBGGRR，白色、alpha 0x08 ——
        // 🔴 alpha 不能为 0，部分版本 alpha=0 会整个丢掉模糊层）
        const uint tint = 0x08FFFFFF;

        ACCENT_POLICY policy = new()
        {
            AccentState = NativeMethods.AccentEnableAcrylicBlurBehind,
            AccentFlags = 2,
            GradientColor = tint,
            AnimationId = 0,
        };

        IntPtr policyPtr = Marshal.AllocHGlobal(Marshal.SizeOf(policy));
        try
        {
            Marshal.StructureToPtr(policy, policyPtr, false);
            WINDOWCOMPOSITIONATTRIBDATA data = new()
            {
                Attribute = NativeMethods.WcaAccentPolicy,
                Data = policyPtr,
                SizeOfData = Marshal.SizeOf(policy),
            };

            bool ok = NativeMethods.SetWindowCompositionAttribute(handle, ref data);
            if (!ok)
            {
                AppLog.Info("[外观] 亚克力模糊设置失败（系统不支持），挂件按不透明底色降级");
            }

            return ok;
        }
        finally
        {
            Marshal.FreeHGlobal(policyPtr);
        }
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
    /// Windows 10 圆角降级的视觉半径（DIP，与 Windows 11 的 DWM 圆角观感接近）。
    /// </summary>
    private const float RegionRadiusDip = 9f;

    /// <summary>
    /// 圆角 / 直角切换：Windows 11 走 DWM 属性，Windows 10 降级为 <c>SetWindowRgn</c>。
    /// </summary>
    /// <param name="handle">窗口句柄。</param>
    /// <param name="round">为 <c>true</c> 设圆角，为 <c>false</c> 设直角（最大化时必须直角）。</param>
    private static void ApplyRoundedCorners(IntPtr handle, bool round)
    {
        if (UsesRoundedRegion)
        {
            ApplyRoundedRegion(handle, round);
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

    /// <summary>
    /// Windows 10 圆角降级：把窗口裁成圆角矩形（或恢复直角）。
    /// </summary>
    /// <param name="handle">窗口句柄。</param>
    /// <param name="round">为 <c>true</c> 裁圆角；为 <c>false</c>（最大化）恢复矩形。</param>
    /// <remarks>
    /// <para>
    /// 🔴 尺寸用 <see cref="NativeMethods.GetWindowRect"/> 的**物理像素**（DWM/区域坐标系），
    /// 半径按 <see cref="NativeMethods.GetDpiForWindow"/> 从 DIP 换算，高 DPI 不走样。
    /// </para>
    /// <para>
    /// 🔴 右下边界 +1：区域坐标「右 / 下不含」，不减 1 的话会露出 1px 直角边。
    /// <c>SetWindowRgn</c> 成功后区域归系统所有，句柄不得 <c>DeleteObject</c>；
    /// 失败时系统不接管，必须自行删除，否则泄漏 GDI 对象。
    /// </para>
    /// </remarks>
    private static void ApplyRoundedRegion(IntPtr handle, bool round)
    {
        if (!round)
        {
            // 最大化 / 明确要求直角：清区域 = 恢复矩形（也顺带恢复被裁掉的窗口形态）
            NativeMethods.SetWindowRgn(handle, IntPtr.Zero, redraw: true);
            return;
        }

        if (!NativeMethods.GetWindowRect(handle, out RECT rect))
        {
            return;
        }

        int width = rect.Right - rect.Left;
        int height = rect.Bottom - rect.Top;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        uint dpi = NativeMethods.GetDpiForWindow(handle);
        if (dpi == 0)
        {
            dpi = 96;
        }

        int radius = Math.Max(6, (int)Math.Round(RegionRadiusDip * dpi / 96f));
        IntPtr hrgn = NativeMethods.CreateRoundRectRgn(
            0, 0, width + 1, height + 1, radius, radius);
        if (hrgn == IntPtr.Zero)
        {
            return;
        }

        if (!NativeMethods.SetWindowRgn(handle, hrgn, redraw: true))
        {
            // 系统没有接管区域 → 归还，避免 GDI 句柄泄漏
            NativeMethods.DeleteObject(hrgn);
        }
    }
}
