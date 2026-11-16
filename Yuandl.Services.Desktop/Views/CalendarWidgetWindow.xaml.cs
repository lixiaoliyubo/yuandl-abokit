// 【模块】Yuandl.Services.Desktop/Views/CalendarWidgetWindow.xaml.cs
// 【前端入口】无（纯 XAML 渲染；主窗口前端只通过 native.CalendarWidget* 控制显示/隐藏）
// 【性质】桌面日历挂件的窗口本体：无边框、不占任务栏、**置底**、可拖动、DWM 亚克力毛玻璃背景

using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Yuandl.Platform.Interop;
using Yuandl.Services.Desktop.Calendar;

namespace Yuandl.Services.Desktop.Views;

/// <summary>
/// 桌面日历挂件窗口（纯 WPF 原生界面）。
/// </summary>
/// <remarks>
/// <para>
/// 2026-11-14 按用户要求重构：**不再承载 WebView2**，卡片用 XAML 画的，
/// 黄历数据由 <see cref="Calendar.CalendarWidgetData"/> 在宿主侧算（<c>lib/lunar.dll</c>）。
/// 好处是挂件不再拉一个 Chromium 渲染进程 —— 打开是毫秒级、常驻内存只有几百 KB。
/// </para>
/// <para>
/// 🔴 刻意不继承宿主的主窗口类型：主窗口承担托盘、启动动画、快捷键、
/// 边缘缩放代理等一大堆应用级职责，挂件只需要"能显示一张卡片"；
/// 也刻意不实现宿主壳的 <c>IShellWindowActions</c> —— 挂件不在多窗口管理列表里，
/// 那几个动作（最大化 / 最小化到任务栏 / 隐藏到托盘）对一张桌面卡片没有意义。
/// </para>
/// <para>
/// 🔴 置底（用户 2026-11-14 要求）：挂件显示时被压到 z 序最底层，
/// 位置在所有普通窗口之下、桌面之上 —— 它是一张"摊在桌面上的纸"，
/// 不能压住用户正在用的程序。拖动结束后自动重新沉底。
/// </para>
/// <para>
/// 关闭语义：用户点挂件的"隐藏"只是<b>隐藏</b>（<see cref="HideWidget"/>），
/// 真正的 <see cref="System.Windows.Window.Close"/> 由 <see cref="Calendar.CalendarWidgetManager"/> 在退出时调用。
/// </para>
/// </remarks>
public partial class CalendarWidgetWindow : Window
{
    /// <summary>
    /// 挂件与屏幕边缘的默认留白（DIP）。
    /// </summary>
    private const double DefaultMargin = 24;

    /// <summary>
    /// 窗口高度自适应的保底区间（DIP）—— 正常情况下高度由内容实测需求决定，
    /// 这对常量只在测量异常（例如字体尚未就绪时量出 0）时兜底。
    /// </summary>
    private const double MinWindowHeight = 100;

    /// <summary>
    /// 窗口高度自适应的上限（DIP）—— 比完整档最长排版还宽松，防止测量异常撑爆屏幕。
    /// </summary>
    private const double MaxWindowHeight = 800;

    /// <summary>
    /// 数据刷新间隔 —— 跨日 / 时辰变化（子时起算）靠它驱动。
    /// </summary>
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(30);

    /// <summary>
    /// 顶部时钟刷新间隔 —— <c>HH:mm:ss</c> 每个 tick 都有秒位翻转要改文本，
    /// 文本比较只是一次字符串判等，成本可忽略。
    /// </summary>
    private static readonly TimeSpan ClockInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    /// 天气刷新间隔 —— Open-Meteo 实况约 15 分钟更新一次，20 分钟拉一次足够。
    /// </summary>
    private static readonly TimeSpan WeatherRefreshInterval = TimeSpan.FromMinutes(20);

    /// <summary>
    /// 挂件重新可见时，距上次拉取不足这个时长就不重复请求（切来切去不该反复打接口）。
    /// </summary>
    private static readonly TimeSpan WeatherReuseWindow = TimeSpan.FromMinutes(5);

    /// <summary>
    /// 位置写盘节流间隔 —— 拖动过程会连续触发 <see cref="System.Windows.Window.LocationChanged"/>。
    /// </summary>
    private static readonly TimeSpan SavePositionDelay = TimeSpan.FromMilliseconds(700);

    /// <summary>
    /// 模糊背景层的抓屏余量（DIP）—— 必须与 XAML 里模糊层的负 Margin 一致。
    /// </summary>
    private const double BackdropPaddingDip = 40;

    /// <summary>
    /// 卡片圆角半径（DIP）—— 必须与 XAML 里白纱 Border 的 <c>CornerRadius</c> 一致。
    /// </summary>
    private const double CardCornerRadius = 10;

    /// <summary>
    /// 挂件的持久化偏好（由 <see cref="CalendarWidgetManager"/> 持有并传进来）。
    /// </summary>
    private readonly CalendarWidgetOptions _options;

    /// <summary>
    /// 数据刷新计时器（创建窗口时启动、关闭时停止）。
    /// </summary>
    private DispatcherTimer? _refreshTimer;

    /// <summary>
    /// 是否允许真正关闭（仅退出流程置 <see langword="true"/>）。
    /// </summary>
    private bool _allowClose;

    /// <summary>
    /// 是否正在按偏好恢复位置（此期间的 <see cref="System.Windows.Window.LocationChanged"/> 不写盘）。
    /// </summary>
    private bool _restoringPlacement;

    /// <summary>
    /// 无历史位置时是否锚定在工作区右上角：内容高度会随宜忌折行 / 天气条增减变化，
    /// 锚定状态下每次高度实测后都按"右上角 + 边距"重摆，保证四边始终留白。
    /// 用户拖动过挂件后即失效，位置完全交给用户。
    /// </summary>
    private bool _anchorTopRight;

    /// <summary>
    /// 当前是否已处于鼠标穿透状态（<c>WS_EX_TRANSPARENT</c>）。
    /// </summary>
    private bool _clickThroughApplied;

    /// <summary>
    /// Ctrl 键的上次采样状态（只在变化时改窗口样式，避免每 tick 都调 Win32）。
    /// </summary>
    private bool _interactiveKeyHeld;

    /// <summary>
    /// 右键菜单是否正打开（菜单期间不恢复穿透，否则菜单项会点不动）。
    /// </summary>
    private bool _menuOpen;

    /// <summary>
    /// Ctrl 采样计时器（窗口可见时运行）。
    /// </summary>
    private DispatcherTimer? _clickThroughTimer;

    /// <summary>
    /// 顶部时钟计时器（窗口可见时运行）。
    /// </summary>
    private DispatcherTimer? _clockTimer;

    /// <summary>
    /// 位置写盘的节流计时器。
    /// </summary>
    private DispatcherTimer? _saveTimer;

    /// <summary>
    /// 鼠标穿透轮询间隔 —— 只查一个虚拟键状态，成本可忽略。
    /// </summary>
    private static readonly TimeSpan ClickThroughPollInterval = TimeSpan.FromMilliseconds(150);

    /// <summary>
    /// 最近一次拉到的天气（用于节流判断与重复应用）。
    /// </summary>
    private CalendarWidgetWeatherSnapshot? _weatherSnapshot;

    /// <summary>
    /// 天气请求是否在途（避免计时器与"刚显示"同时触发时重复打接口）。
    /// </summary>
    private bool _weatherLoading;

    /// <summary>
    /// 天气拉取失败后的快速重试间隔。
    /// </summary>
    /// <remarks>
    /// 🔴 正常节奏是 20 分钟一轮，但失败后若也等 20 分钟，「天气暂不可用」会把一次
    /// 瞬时的网络抖动（启动时网络未就绪 / 接口偶发超时）粘住半个钟头
    /// （2026-11-16 用户实测「天气获取失败」，而接口本身可达）。失败改 90 秒快速重试，
    /// 成功即停。
    /// </remarks>
    private static readonly TimeSpan WeatherRetryInterval = TimeSpan.FromSeconds(90);

    /// <summary>
    /// 天气失败快速重试定时器（一次性；成功后停用）。
    /// </summary>
    private DispatcherTimer? _weatherRetryTimer;

    /// <summary>
    /// 创建挂件窗口。
    /// </summary>
    /// <param name="options">持久化偏好（位置 / 尺寸档位）。</param>
    /// <remarks>
    /// 🔴 构造函数只能 internal：参数类型 <see cref="CalendarWidgetOptions"/> 是程序集内部类型，
    /// public 构造函数会触发 CS0051（可访问性不一致）。窗口本身也不需要被外部程序集构造。
    /// </remarks>
    internal CalendarWidgetWindow(CalendarWidgetOptions options)
    {
        _options = options;

        InitializeComponent();

        ApplySystemTheme();
        ApplyPresetSize(options.Preset);
        RestorePlacement(options);
        RefreshData();

        Loaded += OnWidgetLoaded;
        LocationChanged += OnWidgetLocationChanged;
        Closing += OnWidgetClosing;
        IsVisibleChanged += OnWidgetVisibilityChanged;
        SizeChanged += OnWidgetSizeChanged;
    }

    /// <summary>
    /// 窗口尺寸变化（换档位）：重裁模糊层的圆角，并重新抓背景。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">尺寸变化参数（未使用）。</param>
    private void OnWidgetSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateBackdropClip();
        CaptureBackdropDeferred();
    }

    /// <summary>
    /// 句柄创建完成：给模糊层裁圆角（尺寸那时已经确定）。
    /// </summary>
    /// <param name="e">事件参数（未使用）。</param>
    /// <remarks>
    /// <c>WindowInteropHelper.Handle</c> 不会替窗口创建句柄，所以只能等这个时刻之后
    /// 再碰任何需要 HWND 的东西（抓屏、显示亲和性）。
    /// </remarks>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        UpdateBackdropClip();

        // 🔴 毛玻璃是壁纸快照，壁纸/主题变了必须跟着重抓：系统换壁纸会广播
        //    WM_SETTINGCHANGE（lParam 指向 "Wallpaper"），换亮暗主题广播
        //    "ImmersiveColorSet"。不监听的话快照永远停在启动那次（2026-11-16 用户
        //    实测「换个电脑主题背景还是上次的壁纸」）。
        if (HwndSource.FromHwnd(new WindowInteropHelper(this).Handle) is HwndSource source)
        {
            source.AddHook(OnWndProc);
        }
    }

    /// <summary>
    /// 系统消息钩子：监听壁纸/主题变更广播，收到后重抓毛玻璃快照。
    /// </summary>
    /// <param name="hwnd">窗口句柄。</param>
    /// <param name="msg">消息标识。</param>
    /// <param name="wParam">附加参数（未使用）。</param>
    /// <param name="lParam">WM_SETTINGCHANGE 时指向变更项名称字符串。</param>
    /// <param name="handled">是否已处理。</param>
    /// <returns>恒为零（未处理的消息交还系统）。</returns>
    private IntPtr OnWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WmSettingChange = 0x001A;
        if (msg != WmSettingChange || lParam == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        string? section = Marshal.PtrToStringUni(lParam);
        if (section is "Wallpaper" or "ImmersiveColorSet")
        {
            // 🔴 主题切换（ImmersiveColorSet）要同时换卡片配色 + 重抓背景：
            //    背景是壁纸快照，壁纸本身变了走 "Wallpaper"；主题亮暗只影响纱与文字颜色
            ApplySystemTheme();
            ScheduleBackdropRecapture();
        }

        return IntPtr.Zero;
    }

    /// <summary>
    /// 当前系统应用主题是否为深色（读注册表，刷新时机见 <see cref="OnWndProc"/>）。
    /// </summary>
    /// <returns>深色返回 <see langword="true"/>；读不到按浅色处理。</returns>
    private static bool IsSystemDarkTheme()
    {
        try
        {
            using Microsoft.Win32.RegistryKey? key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 按系统主题套用卡片配色（纱颜色；文字画笔恒白）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 2026-11-16 用户要求：跟随系统主题的只剩**纱颜色**（浅色 10% 白纱 / 深色暗纱）；
    /// 字体一律恒白（同日用户要求"所有字体颜色换成白色"），不再按亮暗主题分支。
    /// 宜忌/节日标签底色改为半透明深底 —— 浅色底上白字看不见，深底保证任意壁纸可读。
    /// </para>
    /// <para>
    /// 画笔在 XAML 里全部以 DynamicResource 引用，这里直接覆盖 Resources 即可全卡生效。
    /// </para>
    /// </remarks>
    private void ApplySystemTheme()
    {
        bool dark = IsSystemDarkTheme();

        CardVeil.Background = dark
            ? new SolidColorBrush(Color.FromArgb(0x66, 0x10, 0x14, 0x18))
            : new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));

        // 🔴 字体恒白（2026-11-16 用户定）：主字 / 次要字 / 正文 / 分隔线 / 宜忌文字，一律白系
        Resources["InkBrush"] = new SolidColorBrush(Colors.White);
        Resources["SubInkBrush"] = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF));
        Resources["BodyInkBrush"] = new SolidColorBrush(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF));
        Resources["HairLineBrush"] = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
        Resources["YiBrush"] = new SolidColorBrush(Colors.White);
        Resources["JiBrush"] = new SolidColorBrush(Colors.White);

        // 宜忌 / 节日标签底色：半透明深底（白字的对比度保障，与壁纸明暗无关）
        Resources["YiBackgroundBrush"] = new SolidColorBrush(Color.FromArgb(0x59, 0x00, 0x00, 0x00));
        Resources["JiBackgroundBrush"] = new SolidColorBrush(Color.FromArgb(0x59, 0x00, 0x00, 0x00));
    }

    /// <summary>
    /// 抓取挂件背后的像素，作为模糊背景层：优先抓壁纸层，失败回退抓屏幕。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 <b>为什么自己做模糊，而不是用 DWM 系统亚克力</b>：Windows 11 的系统亚克力
    /// 只对**前台窗口**渲染，窗口一旦失去激活就回退成纯色 —— 桌面挂件永远是置底、
    /// 不激活的，所以那条路对挂件天生不通（2026-11-14 实测：启动瞬间能糊，
    /// 点一下别处就变灰卡）。自绘模糊不依赖系统版本与激活状态。
    /// </para>
    /// <para>
    /// 🔴 <b>为什么优先抓壁纸层而不是屏幕</b>：挂件永远置底，屏幕抓取会把"抓屏
    /// 那一刻盖在挂件上的窗口"一起烤进玻璃（2026-11-16 用户实测：挂件挪到右上角后
    /// 毛玻璃变纯白，就是抓到了盖着的窗口）。壁纸层快照（<see cref="WallpaperSampler"/>，
    /// 对桌面宿主 Progman 做 PrintWindow）与覆盖窗口无关，挂件在桌面上的观感恒定。
    /// </para>
    /// <para>
    /// 🔴 <b>抓屏回退路径不会拍到自己的卡片</b>：抓屏前给窗口设
    /// <c>WDA_EXCLUDEFROMCAPTURE</c>（屏幕照常显示、捕获拍不到），抓完立刻还原，
    /// 不影响用户自己录屏。系统太旧（Win10 2004 之前）设不上时，
    /// 降级为"临时把窗口设为全透明再抓"。
    /// </para>
    /// <para>
    /// 四周多抓 <see cref="BackdropPaddingDip"/>，配合 XAML 里模糊层的负 Margin：
    /// 高斯模糊在图片边缘会向内渐隐，不留这圈余量的话卡片边上会出现一圈发白的透明边。
    /// </para>
    /// </remarks>
    private void CaptureBackdrop()
    {
        if (!IsVisible || ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        IntPtr handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero || !NativeMethods.GetWindowRect(handle, out RECT rect))
        {
            return;
        }

        uint dpi = NativeMethods.GetDpiForWindow(handle);
        if (dpi == 0)
        {
            dpi = 96;
        }

        int padding = (int)Math.Ceiling(BackdropPaddingDip * dpi / 96.0);
        int width = (rect.Right - rect.Left) + (padding * 2);
        int height = (rect.Bottom - rect.Top) + (padding * 2);
        if (width <= 0 || height <= 0)
        {
            return;
        }

        // 🔴 优先抓桌面壁纸层（Progman 渲染）：挂件永远置底，屏幕抓取会把"抓屏那一刻
        //    盖在挂件上的窗口"烤进玻璃 —— 表现为背景变成一整块窗口的纯色
        //    （2026-11-16 用户实测：挂件挪到右上角后毛玻璃变纯白，就是抓到了盖着的窗口）。
        //    壁纸层快照与覆盖窗口无关，且不需要 WDA_EXCLUDEFROMCAPTURE / 透明度 hack。
        //    挂件在副屏（Progman 只覆盖主屏）或渲染失败时，走下面的抓屏回退。
        if (WallpaperSampler.TryCaptureRegion(
                rect.Left - padding, rect.Top - padding, width, height, out BitmapSource? wallpaperFrame)
            && wallpaperFrame is not null)
        {
            BackdropImage.Source = wallpaperFrame;
            return;
        }

        bool excluded = NativeMethods.SetWindowDisplayAffinity(
            handle, NativeMethods.WdaExcludeFromCapture);

        double previousOpacity = Opacity;

        try
        {
            if (!excluded)
            {
                // 老系统兜底：把自己变全透明，抓屏里就没有挂件
                Opacity = 0;
            }

            // 显示亲和性 / 透明度都要过一次合成才生效，等一帧再抓
            FlushRender();

            using ScreenSampleSurface? surface = ScreenSampleSurface.TryCreate(width, height);
            if (surface is null || !surface.Capture(rect.Left - padding, rect.Top - padding))
            {
                return;
            }

            BackdropImage.Source = surface.CreateFrame();
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[挂件] 抓取背景失败（已忽略）：{ex.Message}");
        }
        finally
        {
            if (excluded)
            {
                NativeMethods.SetWindowDisplayAffinity(handle, NativeMethods.WdaNone);
            }
            else if (Opacity != previousOpacity)
            {
                Opacity = previousOpacity;
            }
        }
    }

    /// <summary>
    /// 把模糊层裁成圆角矩形（分层窗口不能用 DWM 圆角，Border 也不会裁子元素）。
    /// </summary>
    private void UpdateBackdropClip()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        Card.Clip = new RectangleGeometry(
            new Rect(0, 0, ActualWidth, ActualHeight),
            CardCornerRadius,
            CardCornerRadius);
    }

    /// <summary>
    /// 等一帧，让刚写下的窗口状态（显示亲和性 / 透明度）真正合成到屏幕上。
    /// </summary>
    /// <remarks>
    /// 只泵一次 Render 优先级不够：WPF 的分层窗口要等渲染提交后才会更新
    /// 自己的 alpha，而 DWM 还要再合成一帧。两次 Render 泵之间给一个极短的等待
    /// 才能稳定拿到"没有挂件"的屏幕像素。
    /// </remarks>
    private void FlushRender()
    {
        Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
        Thread.Sleep(20);
        Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
    }

    /// <summary>
    /// 延迟到一个 Loaded 周期后再抓背景 —— 刚 Show 出来时窗口还没完成映射，
    /// 此时 <c>GetWindowRect</c> 拿到的可能是旧位置。
    /// </summary>
    private void CaptureBackdropDeferred()
    {
        Dispatcher.BeginInvoke(
            new Action(() =>
            {
                UpdateBackdropClip();
                CaptureBackdrop();
            }),
            DispatcherPriority.Loaded);
    }

    /// <summary>
    /// 壁纸 / 主题广播后的重抓调度：延迟抓一次，再追抓一次兜底。
    /// </summary>
    /// <remarks>
    /// 🔴 广播到达那一刻桌面还没按新壁纸 / 新主题重绘完（Explorer 的壁纸过渡与
    /// 主题资源刷新要几百毫秒），立刻抓只能抓到上一个主题的背景（2026-11-16 用户
    /// 实测「切了主题背景还是上一次的」）。这里只排两个一次性定时器 —— 每次广播
    /// 总共就抓两帧，保持低频，避免反复过合成造成闪烁。
    /// </remarks>
    private void ScheduleBackdropRecapture()
    {
        CaptureAfterDelay(600);
        CaptureAfterDelay(1800);
    }

    /// <summary>
    /// 排一个一次性定时器，到点后走 <see cref="CaptureBackdropDeferred"/> 抓背景。
    /// </summary>
    /// <param name="delayMs">延迟毫秒数（从调用时刻起算）。</param>
    private void CaptureAfterDelay(int delayMs)
    {
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(delayMs), DispatcherPriority.Background, OnRecaptureTick, Dispatcher);
        timer.Start();
    }

    /// <summary>
    /// 定时器到点：停掉自己（一次性）再抓背景。
    /// </summary>
    /// <param name="sender">触发到点的定时器。</param>
    /// <param name="e">定时器参数（未使用）。</param>
    private void OnRecaptureTick(object? sender, EventArgs e)
    {
        if (sender is DispatcherTimer timer)
        {
            timer.Stop();
        }

        CaptureBackdropDeferred();
    }

    /// <summary>
    /// 当前尺寸档位。
    /// </summary>
    internal string CurrentPreset => CalendarWidgetPresets.Normalize(_options.Preset);

    /// <summary>
    /// 用户在右键菜单点了「回到日历页」。
    /// </summary>
    /// <remarks>
    /// 🔴 窗口只表达意图、不做跳转：唤出主窗口与切路由是宿主壳的职责，
    /// 由 <see cref="Calendar.CalendarWidgetManager"/> 订阅并向上转发给 <c>App</c>。
    /// </remarks>
    internal event EventHandler? CalendarPageRequested;

    /// <summary>
    /// 切换尺寸档位（保持左上角不动，随后把窗口钳回屏幕内）。
    /// </summary>
    /// <param name="preset">档位名（见 <see cref="CalendarWidgetPresets"/>），未知值按标准档处理。</param>
    /// <returns>归一化后实际生效的档位名。</returns>
    internal string ApplyPreset(string preset)
    {
        string normalized = CalendarWidgetPresets.Normalize(preset);

        ApplyPresetSize(normalized);
        ApplyPresetLayout(normalized);
        UpdateHeightToFit();
        ClampToWorkArea();
        UpdateMenuState(normalized);

        _options.Preset = normalized;
        _options.Save();

        return normalized;
    }

    /// <summary>
    /// 隐藏挂件（用户语义上的"关闭"），并记住"下次不再自动显示"。
    /// </summary>
    internal void HideWidget()
    {
        Hide();

        _options.Visible = false;
        _options.Save();
    }

    /// <summary>
    /// 关闭并销毁挂件窗口（仅退出流程与重建时调用）。
    /// </summary>
    internal void ForceClose()
    {
        _allowClose = true;
        _saveTimer?.Stop();
        _refreshTimer?.Stop();
        _clockTimer?.Stop();
        _weatherRetryTimer?.Stop();
        Close();
    }

    /// <summary>
    /// 拖动窗口（按住卡片任意位置）。
    /// </summary>
    /// <remarks>
    /// 无边框窗口没有系统标题栏可借，用 WPF 原生 <see cref="System.Windows.Window.DragMove"/>；
    /// 拖动结束后窗口位置由 <see cref="OnWidgetLocationChanged"/> 落盘。
    /// 🔴 拖完立刻重新沉底：按住 Ctrl 拖动时窗口会被激活并升到最前，
    /// 松手后不压回底层就变成"置顶"了，与用户要求的置底相悖。
    /// </remarks>
    private void StartDrag()
    {
        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // 鼠标已松开时 WPF 会抛：拖动已结束，忽略即可
        }
        finally
        {
            // 用户拖过 = 位置归用户管，右上角锚定就此失效
            _anchorTopRight = false;
            SendToBottom();
        }
    }

    /// <summary>
    /// 重新计算并绑定当天黄历数据。
    /// </summary>
    /// <remarks>
    /// 🔴 绑定完必须重跑一次档位布局：节气标签的可见性取决于"今天有没有节气"，
    /// 跨日之后（例如今天正好是立冬）标签要能自己冒出来。
    /// </remarks>
    private void RefreshData()
    {
        Card.DataContext = CalendarWidgetData.Build(DateTime.Now);
        ApplyPresetLayout(CurrentPreset);
        UpdateClockText();
        UpdateHeightToFit();

        // 天气是独立数据源（异步、可失败），这里只负责"该拉就拉"：节流在 RefreshWeatherAsync 里
        _ = RefreshWeatherAsync(force: false);
    }

    /// <summary>
    /// 把顶部时钟刷成当前时刻（<c>HH:mm:ss</c>，24 小时制）。
    /// </summary>
    /// <remarks>
    /// 🔴 用不变文化强制 <c>:</c> 分隔符：部分区域设置的时分分隔符不是冒号，
    /// 挂件要求固定数字表盘观感。秒位每秒都变，文本比较只是兜底判等
    /// （计时器偶尔提前触发时不做无谓重绘）。
    /// </remarks>
    private void UpdateClockText()
    {
        string now = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        if (ClockText.Text != now)
        {
            ClockText.Text = now;
        }
    }

    /// <summary>
    /// 天气图标用的路径几何（24×24 视框，描边绘制，颜色取 XAML 里的 <c>SubInkBrush</c>）。
    /// </summary>
    /// <remarks>
    /// 🔴 不用字体图标：Segoe MDL2 里没有成体系的天气字形（云/雨/雪要拼多个码位），
    /// 描边几何既可控又不依赖系统字体版本，17px 下也清楚。
    /// </remarks>
    private static readonly Dictionary<WidgetWeatherCondition, string> WeatherGeometries = new()
    {
        [WidgetWeatherCondition.Clear] =
            "M12 7.4A4.6 4.6 0 1 0 12 16.6A4.6 4.6 0 1 0 12 7.4Z " +
            "M12 1.9V4.3 M12 19.7V22.1 M1.9 12H4.3 M19.7 12H22.1 " +
            "M4.9 4.9L6.6 6.6 M17.4 17.4L19.1 19.1 M19.1 4.9L17.4 6.6 M6.6 17.4L4.9 19.1",
        [WidgetWeatherCondition.Partly] =
            "M8.6 5.1A3 3 0 1 0 8.6 11.1A3 3 0 1 0 8.6 5.1Z " +
            "M8.6 1.6V3.1 M3.1 8.1H4.6 M4.4 3.9L5.5 5 M12.8 3.9L11.7 5 " +
            "M7 18.6H17.2A3.4 3.4 0 0 0 17.4 11.9A5 5 0 0 0 8 11A3.9 3.9 0 0 0 7 18.6Z",
        [WidgetWeatherCondition.Cloudy] = "M7 18.4H17.2A3.4 3.4 0 0 0 17.4 11.7A5 5 0 0 0 8 10.8A3.9 3.9 0 0 0 7 18.4Z",
        [WidgetWeatherCondition.Fog] =
            "M7 15.2H17.2A3.4 3.4 0 0 0 17.4 8.5A5 5 0 0 0 8 7.6A3.9 3.9 0 0 0 7 15.2Z " +
            "M5 18H15.4 M8 20.6H18.4",
        [WidgetWeatherCondition.Drizzle] =
            "M7 15.6H17.2A3.4 3.4 0 0 0 17.4 8.9A5 5 0 0 0 8 8A3.9 3.9 0 0 0 7 15.6Z " +
            "M9.6 17.6L9.2 19.4 M14 17.6L13.6 19.4",
        [WidgetWeatherCondition.Rain] =
            "M7 15.6H17.2A3.4 3.4 0 0 0 17.4 8.9A5 5 0 0 0 8 8A3.9 3.9 0 0 0 7 15.6Z " +
            "M9.4 17.4L8.6 20.8 M12.4 17.4L11.6 20.8 M15.4 17.4L14.6 20.8",
        [WidgetWeatherCondition.Snow] =
            "M7 15.6H17.2A3.4 3.4 0 0 0 17.4 8.9A5 5 0 0 0 8 8A3.9 3.9 0 0 0 7 15.6Z " +
            "M8.6 17.6L9.8 19.8 M9.8 17.6L8.6 19.8 M14 17.6L15.2 19.8 M15.2 17.6L14 19.8",
        [WidgetWeatherCondition.Thunder] =
            "M7 15.6H17.2A3.4 3.4 0 0 0 17.4 8.9A5 5 0 0 0 8 8A3.9 3.9 0 0 0 7 15.6Z " +
            "M12.9 16.9L10.5 20.1H12.9L11.3 22.4",
        [WidgetWeatherCondition.Unknown] =
            "M12 4.6A7.4 7.4 0 1 0 12 19.4A7.4 7.4 0 1 0 12 4.6Z M9.4 12H14.6",
    };

    /// <summary>
    /// 拉取并上屏天气（节流 + 单飞，失败只降级文案）。
    /// </summary>
    /// <param name="force">为 <see langword="true"/> 时忽略节流（换城市 / 手动开开关后立即拉）。</param>
    /// <returns>拉取流程完成的任务（调用方一般 <c>_ =</c> 丢弃）。</returns>
    /// <remarks>
    /// 🔴 全链路吞异常：断网、接口异常、DOM 结构变化都只让天气条说"暂不可用"，
    /// 绝不能让挂件抛异常 —— 它只是个桌面小卡片，不该影响主程序。
    /// </remarks>
    internal async Task RefreshWeatherAsync(bool force)
    {
        if (!_options.WeatherEnabled)
        {
            WeatherStrip.Visibility = Visibility.Collapsed;
            return;
        }

        if (!force && _weatherSnapshot is { } cached && DateTime.Now - cached.FetchedAt < WeatherRefreshInterval)
        {
            ApplyWeather(cached);
            return;
        }

        if (_weatherLoading)
        {
            return;
        }

        _weatherLoading = true;
        try
        {
            CalendarWidgetWeatherResult result = await CalendarWidgetWeather
                .FetchAsync(_options.WeatherCity, _options.WeatherLatitude, _options.WeatherLongitude)
                .ConfigureAwait(false);

            // 🔴 必须显式切回 UI 线程，不能靠 `ConfigureAwait(true)`：
            //    窗口**构造函数里**就会发起首次拉取，那时调度器还没开始跑消息循环，
            //    SynchronizationContext 可能为空，续体会落到线程池 ——
            //    直接改控件就是"调用线程无法访问此对象"（2026-11-15 离屏渲染实测踩到）。
            if (Dispatcher.CheckAccess())
            {
                ApplyWeatherResult(result);
            }
            else
            {
                await Dispatcher.InvokeAsync(() => ApplyWeatherResult(result));
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[挂件] 天气拉取异常（已忽略）：{ex.Message}");
            if (Dispatcher.CheckAccess())
            {
                OnWeatherFailed();
            }
            else
            {
                await Dispatcher.InvokeAsync(OnWeatherFailed);
            }
        }
        finally
        {
            _weatherLoading = false;
        }
    }

    /// <summary>
    /// 天气失败后的统一收尾：降级文案 + 排一次快速重试（只能在 UI 线程调用）。
    /// </summary>
    private void OnWeatherFailed()
    {
        ShowWeatherUnavailable();
        ScheduleWeatherRetry();
    }

    /// <summary>
    /// 排一次失败快速重试（到点后自动停表再拉，成功后不再排）。
    /// </summary>
    private void ScheduleWeatherRetry()
    {
        if (_weatherRetryTimer is null)
        {
            _weatherRetryTimer = new DispatcherTimer(
                WeatherRetryInterval, DispatcherPriority.Background, OnWeatherRetryTick, Dispatcher);
        }

        // 一次性语义：先停再启，连续失败也只保留最近一次排队
        _weatherRetryTimer.Stop();
        _weatherRetryTimer.Start();
    }

    /// <summary>
    /// 停掉失败快速重试（成功上屏后调用）。
    /// </summary>
    private void StopWeatherRetry()
    {
        _weatherRetryTimer?.Stop();
    }

    /// <summary>
    /// 天气快速重试到点：停表并再拉一次。
    /// </summary>
    /// <param name="sender">事件源（定时器本体）。</param>
    /// <param name="e">定时器参数（未使用）。</param>
    private void OnWeatherRetryTick(object? sender, EventArgs e)
    {
        if (sender is DispatcherTimer timer)
        {
            timer.Stop();
        }

        _ = RefreshWeatherAsync(force: false);
    }

    /// <summary>
    /// 处理一次拉取结果：写回新定位的经纬度，再上屏或降级。
    /// </summary>
    /// <param name="result">天气拉取结果。</param>
    /// <remarks>
    /// 🔴 只能在 UI 线程调用（内部直接改控件）。
    /// </remarks>
    private void ApplyWeatherResult(CalendarWidgetWeatherResult result)
    {
        // 首次定位成功：把经纬度写回偏好，下次省掉 Geocoding 请求
        if (result.Latitude is { } latitude && result.Longitude is { } longitude)
        {
            _options.WeatherLatitude = latitude;
            _options.WeatherLongitude = longitude;
            _options.Save();
        }

        // 🔴 天气拉取只更新天气条本身，不动背景：毛玻璃快照与天气无关，重抓会让
        //    整张卡片的模糊层重渲染一遍（用户 2026-11-16 明确要求）。壁纸轮换导致的
        //    背景过期可接受 —— 重抓只在启动/显示/拖动/换档这些几何真正变化的时机做。

        if (result.Snapshot is { } snapshot)
        {
            _weatherSnapshot = snapshot;
            StopWeatherRetry();
            ApplyWeather(snapshot);
            return;
        }

        AppLog.Info($"[挂件] 天气暂不可用：{result.Error}");
        OnWeatherFailed();
    }

    /// <summary>
    /// 把一次成功的天气结果画到卡片上。
    /// </summary>
    /// <param name="snapshot">天气快照。</param>
    private void ApplyWeather(CalendarWidgetWeatherSnapshot snapshot)
    {
        string geometry = WeatherGeometries.TryGetValue(snapshot.Condition, out string? data)
            ? data
            : WeatherGeometries[WidgetWeatherCondition.Unknown];

        WeatherIcon.Data = Geometry.Parse(geometry);
        WeatherTemp.Text = $"{Math.Round(snapshot.Temperature)}°";
        WeatherDesc.Text = snapshot.ConditionText;
        WeatherRange.Text = $"{Math.Round(snapshot.TempMax)}° / {Math.Round(snapshot.TempMin)}°";

        WeatherIcon.Visibility = Visibility.Visible;
        WeatherTemp.Visibility = Visibility.Visible;
        WeatherRange.Visibility = Visibility.Visible;
        WeatherStrip.Visibility = Visibility.Visible;

        UpdateHeightToFit();
    }

    /// <summary>
    /// 天气拿不到时的降级显示（只留一行提示，不摆空图标）。
    /// </summary>
    private void ShowWeatherUnavailable()
    {
        WeatherIcon.Visibility = Visibility.Collapsed;
        WeatherTemp.Visibility = Visibility.Collapsed;
        WeatherRange.Visibility = Visibility.Collapsed;
        WeatherDesc.Text = "天气暂不可用";
        WeatherStrip.Visibility = _options.WeatherEnabled ? Visibility.Visible : Visibility.Collapsed;

        UpdateHeightToFit();
    }

    /// <summary>
    /// 窗口加载完成：排除出 Alt+Tab、置底、启动数据刷新。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">事件参数（未使用）。</param>
    /// <remarks>
    /// 毛玻璃与圆角在 <see cref="OnSourceInitialized"/> 里铺（那时句柄才存在），
    /// 这里只处理"显示之后"的窗口状态。
    /// </remarks>
    private void OnWidgetLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnWidgetLoaded;

        ExcludeFromAltTab();

        // 置底：用户 2026-11-14 要求"启动钉日历时置底"，新窗口默认会被系统顶到最前，
        // 必须显式压回底层（延迟一个 Loaded 周期，等窗口真正映射完成）
        SendToBottomDeferred();

        // 抓取挂件背后的桌面像素做模糊背景（同样要等窗口映射完成）
        CaptureBackdropDeferred();

        // 默认穿透：挂件不能挡住其它窗口的操作（用户 2026-11-14 要求）。
        // 想操作挂件本身（拖动 / 右键菜单）时按住 Ctrl，见 OnClickThroughPoll。
        SetClickThrough(true);

        UpdateMenuState(CurrentPreset);
        MenuAutoShow.IsChecked = _options.AutoShow;
        MenuWeather.IsChecked = _options.WeatherEnabled;

        if (_refreshTimer is null)
        {
            _refreshTimer = new DispatcherTimer(RefreshInterval, DispatcherPriority.Background, OnRefreshTick, Dispatcher);
        }

        _refreshTimer.Start();

        if (_clockTimer is null)
        {
            _clockTimer = new DispatcherTimer(ClockInterval, DispatcherPriority.Background, OnClockTick, Dispatcher);
        }

        _clockTimer.Start();

        if (_clickThroughTimer is null)
        {
            _clickThroughTimer = new DispatcherTimer(
                ClickThroughPollInterval, DispatcherPriority.Background, OnClickThroughPoll, Dispatcher);
        }

        _clickThroughTimer.Start();
    }

    /// <summary>
    /// 右键菜单打开：临时关掉穿透（菜单打开期间挂件要能接住后续交互）。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void OnMenuOpened(object sender, RoutedEventArgs e)
    {
        _menuOpen = true;
        SetClickThrough(false);
    }

    /// <summary>
    /// 右键菜单关闭：恢复穿透（Ctrl 仍按着的话保持可交互）。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void OnMenuClosed(object sender, RoutedEventArgs e)
    {
        _menuOpen = false;
        SetClickThrough(!_interactiveKeyHeld);
    }

    /// <summary>
    /// 数据刷新计时器到点：重算黄历（跨日 / 时辰变化）。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void OnRefreshTick(object? sender, EventArgs e) => RefreshData();

    /// <summary>
    /// 顶部时钟计时器到点：刷新 <c>HH:mm:ss</c> 显示。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void OnClockTick(object? sender, EventArgs e) => UpdateClockText();

    /// <summary>
    /// 可见性变化：重新可见时立刻刷新一次数据（挂件常驻后台，可能已跨日）。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void OnWidgetVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible)
        {
            RefreshData();
            SetClickThrough(true);
            _interactiveKeyHeld = false;
            _clickThroughTimer?.Start();
            _clockTimer?.Start();

            // 每次重新显示都重新沉底：窗口隐藏期间用户可能把它拖到别处，
            // 或者系统把它顶到了前面（例如从托盘恢复主窗口时）
            SendToBottomDeferred();

            // 隐藏期间壁纸可能换了，重新抓一次背景
            CaptureBackdropDeferred();
            return;
        }

        _clickThroughTimer?.Stop();
        _clockTimer?.Stop();
    }

    /// <summary>
    /// 设置窗口是否鼠标穿透（点击 / 滚轮落到下层窗口）。
    /// </summary>
    /// <param name="enabled"><see langword="true"/> 穿透（不挡任何操作）；<see langword="false"/> 可交互。</param>
    /// <remarks>
    /// <para>
    /// 用户 2026-11-14 要求：挂件不能挡住其它窗口的操作。实现是给窗口加
    /// <c>WS_EX_TRANSPARENT</c> —— 命中测试直接跳过本窗口，鼠标事件由下面的窗口接管，
    /// 挂件退化成"贴在屏幕上的一张纸"。
    /// </para>
    /// <para>
    /// 🔴 穿透状态下挂件自己的鼠标交互（拖动 / 右键菜单）也收不到，
    /// 因此配套"按住 Ctrl 临时取消穿透"（见 <see cref="OnClickThroughPoll"/>）。
    /// </para>
    /// </remarks>
    private void SetClickThrough(bool enabled)
    {
        if (_clickThroughApplied == enabled)
        {
            return;
        }

        try
        {
            IntPtr handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero)
            {
                return;
            }

            long style = NativeMethods.GetWindowLongPtr(handle, NativeMethods.GwlExStyle).ToInt64();
            long updated = enabled
                ? style | NativeMethods.WsExTransparent
                : style & ~NativeMethods.WsExTransparent;

            if (updated != style)
            {
                NativeMethods.SetWindowLongPtr(handle, NativeMethods.GwlExStyle, new IntPtr(updated));
            }

            _clickThroughApplied = enabled;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[挂件] 设置鼠标穿透失败（已忽略）：{ex.Message}");
        }
    }

    /// <summary>
    /// Ctrl 采样：按住时取消穿透（可拖动 / 右键），松开后恢复穿透。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">事件参数（未使用）。</param>
    /// <remarks>
    /// 用 <c>GetAsyncKeyState</c> 轮询而不是全局键盘钩子：钩子要额外权限、
    /// 还要处理钩子被系统摘除的情况；挂件只需要一个修饰键状态，150ms 采一次足够。
    /// 🔴 菜单打开期间不恢复穿透 —— 否则菜单项点不动。
    /// </remarks>
    private void OnClickThroughPoll(object? sender, EventArgs e)
    {
        if (!IsVisible || _menuOpen)
        {
            return;
        }

        bool held = (NativeMethods.GetAsyncKeyState(NativeMethods.VkControl) & 0x8000) != 0;
        if (held == _interactiveKeyHeld)
        {
            return;
        }

        _interactiveKeyHeld = held;
        SetClickThrough(!held);
    }

    /// <summary>
    /// 按下卡片左键：交给系统原生拖窗。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">鼠标事件参数。</param>
    private void OnCardMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed)
        {
            return;
        }

        StartDrag();
    }

    /// <summary>
    /// 右键菜单：切到紧凑档。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void OnPresetCompactClick(object sender, RoutedEventArgs e) =>
        ApplyPreset(CalendarWidgetPresets.Compact);

    /// <summary>
    /// 右键菜单：切到标准档。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void OnPresetStandardClick(object sender, RoutedEventArgs e) =>
        ApplyPreset(CalendarWidgetPresets.Standard);

    /// <summary>
    /// 右键菜单：切到完整档。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void OnPresetFullClick(object sender, RoutedEventArgs e) =>
        ApplyPreset(CalendarWidgetPresets.Full);

    /// <summary>
    /// 右键菜单：回到主程序的日历页并收起挂件。
    /// </summary>
    /// <remarks>
    /// 🔴 顺序不能换：先抛跳转意图（壳层负责唤出主窗口 + 推路由）→ 再隐藏挂件。
    /// 先隐藏的话，万一壳层唤出失败，用户就"两边都没有"了。
    /// 🔴 这里不能直接用 <c>WindowManager</c>：它在宿主项目里，桌面服务层引它会造成反向依赖。
    /// </remarks>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void OnOpenCalendarClick(object sender, RoutedEventArgs e)
    {
        try
        {
            CalendarPageRequested?.Invoke(this, EventArgs.Empty);
            HideWidget();
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "[挂件] 打开日历页失败");
        }
    }

    /// <summary>
    /// 右键菜单：隐藏挂件。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void OnHideClick(object sender, RoutedEventArgs e) => HideWidget();

    /// <summary>
    /// 右键菜单：切换「启动时自动显示」设置（用户 2026-11-14 要求显式开关，默认关）。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">事件参数（未使用）。</param>
    /// <remarks>
    /// 勾选时顺手把 <c>Visible</c> 置真：此刻挂件必然显示中（菜单是从它身上点开的），
    /// 两者对齐可避免"开了自启但上次状态是隐藏"导致恢复被跳过的困惑。
    /// </remarks>
    private void OnAutoShowClick(object sender, RoutedEventArgs e)
    {
        _options.AutoShow = MenuAutoShow.IsChecked;

        if (_options.AutoShow)
        {
            _options.Visible = true;
        }

        _options.Save();
    }

    /// <summary>
    /// 右键菜单「显示天气」：开关天气条（偏好与设置页共用一份）。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void OnWeatherClick(object sender, RoutedEventArgs e)
    {
        _options.WeatherEnabled = MenuWeather.IsChecked;
        _options.Save();

        if (!_options.WeatherEnabled)
        {
            WeatherStrip.Visibility = Visibility.Collapsed;
            UpdateHeightToFit();
            return;
        }

        // 重新打开时立即拉一次：关掉的这段时间里数据可能已经过期
        _ = RefreshWeatherAsync(force: true);
    }

    /// <summary>
    /// 同步右键菜单里三个档位的勾选状态。
    /// </summary>
    /// <param name="preset">当前档位名。</param>
    private void UpdateMenuState(string preset)
    {
        string normalized = CalendarWidgetPresets.Normalize(preset);
        MenuCompact.IsChecked = normalized == CalendarWidgetPresets.Compact;
        MenuStandard.IsChecked = normalized == CalendarWidgetPresets.Standard;
        MenuFull.IsChecked = normalized == CalendarWidgetPresets.Full;
    }

    /// <summary>
    /// 窗口被关闭时拦截：用户语义的关闭只隐藏，退出流程的关闭才真正放行。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">取消事件参数；非退出流程时置 <c>Cancel=true</c>。</param>
    private void OnWidgetClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_allowClose)
        {
            return;
        }

        e.Cancel = true;
        HideWidget();
    }

    /// <summary>
    /// 窗口位置变化：节流写盘（拖动过程中会高频触发）。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void OnWidgetLocationChanged(object? sender, EventArgs e)
    {
        if (_restoringPlacement)
        {
            return;
        }

        if (_saveTimer is null)
        {
            _saveTimer = new DispatcherTimer(SavePositionDelay, DispatcherPriority.Background, OnSaveTimerTick, Dispatcher);
        }

        // 每次移动都把计时器拨回起点 —— 用户松手静止 700ms 后才真正落盘
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    /// <summary>
    /// 位置写盘计时器到点：把当前坐标写入偏好，并重新抓取新位置下的背景。
    /// </summary>
    /// <remarks>
    /// 🔴 拖完必须重抓背景：模糊层是"看穿到桌面"的静态快照，位置一变，
    /// 旧快照就和背后的壁纸错位了（表现为卡片上的模糊纹路在滑动）。
    /// </remarks>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void OnSaveTimerTick(object? sender, EventArgs e)
    {
        _saveTimer?.Stop();

        if (_restoringPlacement || !IsLoaded)
        {
            return;
        }

        _options.Left = Left;
        _options.Top = Top;
        _options.Save();

        CaptureBackdrop();
    }

    /// <summary>
    /// 按档位设置窗口尺寸。
    /// </summary>
    /// <param name="preset">档位名（未知值按标准档处理）。</param>
    private void ApplyPresetSize(string preset)
    {
        (double width, double height) = CalendarWidgetPresets.SizeOf(preset);
        Width = width;
        MinWidth = width;
        MaxWidth = width;

        // 🔴 高度不再锁死为档位常量：MinHeight/MaxHeight 之前钳住档位值，
        //    内容比档位矮时（例如某天宜忌少折一行）底部必然多出一截空白，
        //    这就是"底部总比上/左/右边距多"的根因。宽度仍是档位定值，
        //    高度交给 UpdateHeightToFit 按内容实测需求设置（2026-11-14 用户要求四边内边距等宽）。
        Height = height;
        MinHeight = MinWindowHeight;
        MaxHeight = MaxWindowHeight;
    }

    /// <summary>
    /// 把窗口高度收拢到内容实测需求（四边 14px 内边距 + 1px 边框）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 必须用「无限可用高」做 Measure 再读 <c>DesiredSize</c>：
    /// 直接读 <see cref="FrameworkElement.ActualHeight"/> 拿到的是被父容器拉伸后的值（恒等于可用高）。
    /// </para>
    /// <para>
    /// 数据刷新 / 档位切换后都要跑一遍：宜忌折行数天天不同（长词条日会多一行 ≈16px），
    /// 高度跟着内容走，底部内边距才永远与上/左/右一致。
    /// </para>
    /// </remarks>
    private void UpdateHeightToFit()
    {
        double availableWidth = ActualWidth > 0 ? ActualWidth : Width;
        CardBody.Measure(new Size(availableWidth - 30, double.PositiveInfinity));

        // 30 = Border 上下内边距 14×2 + 边框 1×2
        double need = Math.Ceiling(CardBody.DesiredSize.Height + 30);
        Height = Math.Clamp(need, MinWindowHeight, MaxWindowHeight);

        // 🔴 高度变了位置必须跟着处理：锚定模式按右上角重摆（向下生长不会被任务栏挡），
        //    拖动过的位置也要钳回工作区
        if (_anchorTopRight)
        {
            // 🔴 程序化锚定不落盘：保持"无历史位置"状态，下次启动（以及这次内容
            //    再长高）都能按实测高度重新锚在右上角；用户一旦拖动即失效
            _restoringPlacement = true;
            try
            {
                AnchorTopRight();
            }
            finally
            {
                _restoringPlacement = false;
            }
        }
        else
        {
            ClampToWorkArea();
        }
    }

    /// <summary>
    /// 按档位切换三块内容区的可见性（紧凑：只留主视觉；标准：加宜忌与三行小字；完整：13 项明细）。
    /// </summary>
    /// <param name="preset">档位名（未知值按标准档处理）。</param>
    private void ApplyPresetLayout(string preset)
    {
        string normalized = CalendarWidgetPresets.Normalize(preset);

        bool compact = normalized == CalendarWidgetPresets.Compact;
        bool full = normalized == CalendarWidgetPresets.Full;

        YijiPanel.Visibility = compact || full ? Visibility.Collapsed : Visibility.Visible;
        MetaPanel.Visibility = compact || full ? Visibility.Collapsed : Visibility.Visible;
        DetailPanel.Visibility = full ? Visibility.Visible : Visibility.Collapsed;

        // 节气标签：有节气才占位（与节日标签同排，避免空行）
        JieQiPanel.Visibility = string.IsNullOrEmpty((Card.DataContext as CalendarWidgetData)?.JieQi)
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    /// <summary>
    /// 按偏好恢复位置；没有历史位置或历史位置已不在任何屏幕内时，落到工作区右上角。
    /// </summary>
    /// <param name="options">持久化偏好。</param>
    /// <remarks>
    /// 🔴 必须校验"位置还在不在屏幕上"：多显示器拔掉、分辨率变小之后，
    /// 之前记下的坐标可能落在屏幕外 —— 直接套用会让挂件"启动了但看不见"。
    /// </remarks>
    private void RestorePlacement(CalendarWidgetOptions options)
    {
        _restoringPlacement = true;
        try
        {
            WindowStartupLocation = WindowStartupLocation.Manual;

            if (options.Left is { } left && options.Top is { } top && IsPlacementVisible(left, top))
            {
                Left = left;
                Top = top;
                // 🔴 历史位置是按旧高度记的，天气条等新内容会把窗口撑高 ——
                //    恢复后立刻按工作区钳一次（UpdateHeightToFit 实测完高度还会再钳）
                ClampToWorkArea();
                return;
            }

            _anchorTopRight = true;
            Rect workArea = SystemParameters.WorkArea;
            Left = Math.Max(workArea.Left, workArea.Right - Width - DefaultMargin);
            // 🔴 此时 Height 还是 XAML 初始值（264），实际内容更高 —— 这里只给个大概，
            //    精确落点交给 UpdateHeightToFit 实测完高度后的 AnchorTopRight
            Top = workArea.Top + DefaultMargin;
        }
        finally
        {
            _restoringPlacement = false;
        }
    }

    /// <summary>
    /// 判断给定左上角坐标是否落在虚拟屏幕内（至少有一部分可见）。
    /// </summary>
    /// <param name="left">候选左坐标（DIP）。</param>
    /// <param name="top">候选上坐标（DIP）。</param>
    /// <returns>与虚拟屏幕有交集返回 <see langword="true"/>。</returns>
    private bool IsPlacementVisible(double left, double top)
    {
        Rect virtualScreen = new(
            SystemParameters.VirtualScreenLeft,
            SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth,
            SystemParameters.VirtualScreenHeight);

        return virtualScreen.IntersectsWith(new Rect(left, top, Math.Max(Width, 160), Math.Max(Height, 120)));
    }

    /// <summary>
    /// 把窗口钳回**工作区**内（换档位导致变大、内容长高之后调用）。
    /// </summary>
    /// <remarks>
    /// 🔴 不能只对虚拟屏幕钳制：任务栏不在虚拟屏幕之外，窗口底部压进任务栏区域
    /// 时依然"合法"，但任务栏是置顶的，会把挂件盖住 —— 表现为挂件最底下几行被截断
    /// （2026-11-16 用户实测：天气条把窗口撑高后"下一条日程"整行看不见）。
    /// 因此窗口横向落在主屏范围内时按 <see cref="SystemParameters.WorkArea"/> 钳制；
    /// 挂在副屏上时 WorkArea 覆盖不到，退回虚拟屏幕钳制。
    /// </remarks>
    private void ClampToWorkArea()
    {
        Rect workArea = SystemParameters.WorkArea;

        // 横向与主屏工作区有交集才按任务栏钳制，避免把挂在副屏的窗口拽回主屏
        bool overlapsPrimary = Left + Width > workArea.Left && Left < workArea.Right;
        if (overlapsPrimary)
        {
            double maxLeft = workArea.Right - Width;
            double maxTop = workArea.Bottom - Height;
            Left = Math.Clamp(Left, workArea.Left, Math.Max(workArea.Left, maxLeft));
            Top = Math.Clamp(Top, workArea.Top, Math.Max(workArea.Top, maxTop));
        }
        else
        {
            ClampToVirtualScreen();
        }
    }

    /// <summary>
    /// 无历史位置时按「工作区右上角 + 边距」重新落位（高度按当前实测值）。
    /// </summary>
    /// <remarks>
    /// <see cref="RestorePlacement"/> 落默认位置时窗口还没完成布局，用的 Height 是 XAML
    /// 初始值；<see cref="UpdateHeightToFit"/> 实测完内容高度后再调这里，挂件才不会
    /// 越出工作区。顶部锚定天然向下生长，内容再长也不会被任务栏挡住。
    /// </remarks>
    private void AnchorTopRight()
    {
        Rect workArea = SystemParameters.WorkArea;
        Left = Math.Max(workArea.Left, workArea.Right - Width - DefaultMargin);
        Top = workArea.Top + DefaultMargin;
    }

    /// <summary>
    /// 把窗口拽回虚拟屏幕内（仅副屏场景由 <see cref="ClampToWorkArea"/> 回退调用）。
    /// </summary>
    private void ClampToVirtualScreen()
    {
        double maxLeft = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - Width;
        double maxTop = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - Height;

        Left = Math.Clamp(Left, SystemParameters.VirtualScreenLeft, Math.Max(SystemParameters.VirtualScreenLeft, maxLeft));
        Top = Math.Clamp(Top, SystemParameters.VirtualScreenTop, Math.Max(SystemParameters.VirtualScreenTop, maxTop));
    }

    /// <summary>
    /// 把窗口压到 z 序最底层（桌面之上、所有普通窗口之下）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 用户 2026-11-14 要求"启动钉日历时置底"：挂件不能压住正在用的程序。
    /// <c>HWND_BOTTOM</c> 会让窗口落到所有普通窗口之下，但仍然画在壁纸之上
    /// （桌面窗口是 z 序的特殊锚点，不会把挂件盖掉）。
    /// </para>
    /// <para>
    /// 🔴 带 <c>SWP_NOACTIVATE</c>：改 z 序时不得抢焦点，否则用户正在输入的
    /// 光标会被挂件打断（显示挂件的动作发生在用户点设置页开关之后，
    /// 焦点应当留在设置页）。
    /// </para>
    /// </remarks>
    private void SendToBottom()
    {
        try
        {
            IntPtr handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero)
            {
                return;
            }

            NativeMethods.SetWindowPos(
                handle,
                NativeMethods.HwndBottom,
                0,
                0,
                0,
                0,
                NativeMethods.SwpNoMove | NativeMethods.SwpNoSize | NativeMethods.SwpNoActivate);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[挂件] 置底失败（已忽略）：{ex.Message}");
        }
    }

    /// <summary>
    /// 延迟一个 Loaded 周期再置底 —— 窗口刚 Show 出来时还没完成映射，
    /// 立刻改 z 序会被随后的显示动作覆盖掉。
    /// </summary>
    private void SendToBottomDeferred()
    {
        Dispatcher.BeginInvoke(new Action(SendToBottom), DispatcherPriority.Loaded);
    }

    /// <summary>
    /// 把窗口排除出 Alt+Tab 列表。
    /// </summary>
    /// <remarks>
    /// 🔴 <c>ShowInTaskbar=false</c> 只影响任务栏，窗口仍会出现在 Alt+Tab 与 Win+Tab 里 ——
    /// 一个常驻桌面角落的小挂件出现在切窗列表里既多余又容易被误关。
    /// 加 <c>WS_EX_TOOLWINDOW</c> 是唯一可靠的做法。
    /// </remarks>
    private void ExcludeFromAltTab()
    {
        try
        {
            IntPtr handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero)
            {
                return;
            }

            long style = NativeMethods.GetWindowLongPtr(handle, NativeMethods.GwlExStyle).ToInt64();
            long updated = style | NativeMethods.WsExToolWindow;
            if (updated != style)
            {
                NativeMethods.SetWindowLongPtr(handle, NativeMethods.GwlExStyle, new IntPtr(updated));
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[挂件] 设置工具窗口样式失败（已忽略）：{ex.Message}");
        }
    }
}
