using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Yuandl.Common.Bridge;
using Yuandl.DevTools.Bridge;
using Yuandl.Platform.Interop;
using Yuandl.Platform.Models;
using Yuandl.Platform.Shell;
using Yuandl.DevTools.Web;

namespace Yuandl.DevTools;

/// <summary>
/// 主窗口：自绘标题栏（原生）+ 内容区（WebView2 承载 Vue3 SPA）。
/// </summary>
/// <remarks>
/// <para>
/// <b>阶段 4 起侧边导航已移交前端</b>（<c>App.vue</c> 的 <c>el-aside</c>），
/// 原生侧只剩<b>标题栏</b>与<b>窗口按钮</b>两块常驻 UI。因此本窗口的职责收敛为：
/// 承载 WebView2、提供窗口动作（最小化/最大化/托盘）、桥接消息分发。
/// </para>
/// <para>
/// 启动体验按方案 §4.2 落实：
/// 策略 2 骨架屏 / 策略 3 环境预热（在 <see cref="App"/> 中）
/// / 策略 4 延迟显示 / 策略 5 固定 UserDataFolder（在 <see cref="WebViewEnvironmentProvider"/>）
/// / 策略 6 首屏瘦身（前端侧）。
/// </para>
/// <para>
/// 🔴 原「策略 1 原生壳先行」在本次改造后<b>含义变了</b>：标题栏仍先行渲染，
/// 但菜单已与内容同生共死（都等 WebView2）。代价由骨架屏兜底 ——
/// 骨架屏左列保留了菜单宽度的占位，避免加载完成时布局跳变。
/// </para>
/// </remarks>
public partial class MainWindow : Window, IShellWindowActions
{
    /// <summary>
    /// 宿主对象名与对应实现。JS 侧访问路径：<c>chrome.webview.hostObjects.&lt;name&gt;</c>
    /// </summary>
    private const string ShellHostObjectName = "shell";
    private const string FileHostObjectName = "file";
    private const string NativeHostObjectName = "native";

    /// <summary>
    /// 注入到每个新文档的引导脚本：把各域宿主对象挂到 <c>window.host</c> 便于调试。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 前端侧**优先**走官方路径 <c>chrome.webview.hostObjects.*</c>，本别名只作兜底与调试便利。
    /// 因此这里失败也不影响功能。
    /// </para>
    /// <para>
    /// 🔴 <b>必须只在顶层文档执行</b>（<c>window.top === window</c>）。
    /// <c>AddScriptToExecuteOnDocumentCreatedAsync</c> 注册的脚本对**每个新建文档**都执行，
    /// 包括页面里动态插入的 <c>&lt;iframe&gt;</c>。Vditor 在 <c>initUI</c> 里为了导出 PDF
    /// 会插入一个 <c>&lt;iframe id="vditorExportIframe"&gt;</c>（about:blank），
    /// 该 iframe 里**没有注册任何宿主对象**，于是 <c>ho['shell']</c> 这次属性读取
    /// 会让 WebView2 的代理在 COM 侧失败 —— 失败的是一条 <b>异步 Promise</b>，
    /// 外层的 try/catch 抓不到，只能作为
    /// <c>Uncaught (in promise) #&lt;Object&gt;</c> 落到控制台
    /// （一次打开 Markdown 页可刷出 6 条，长期被误判为应用缺陷）。
    /// 顶层判定把这类噪声从根上掐掉。
    /// </para>
    /// </remarks>
    private const string BootstrapScript = """
        (function () {
          try {
            if (window.top !== window) return;
            var ho = window.chrome && window.chrome.webview && window.chrome.webview.hostObjects;
            if (!ho) return;
            var host = window.host || {};
            ['shell', 'file', 'native'].forEach(function (name) {
              if (ho[name]) host[name] = ho[name];
            });
            window.host = host;
          } catch (e) {
            console.warn('[Yuandl] 注入 window.host 失败：', e);
          }
        })();
        """;

    /// <summary>
    /// WebView2 控件初始化超时（秒）。避免图形环境异常时出现"无限骨架屏"。
    /// </summary>
    private const int CoreWebView2InitTimeoutSeconds = 20;

    private readonly ShellBridge _shellBridge = new();
    private readonly HostEventHub _eventHub;

    private FileBridge? _fileBridge;
    private NativeBridge? _nativeBridge;

    /// <summary>
    /// 用户是否已显式请求退出 —— 用于区分"关闭到托盘"与"真正退出"。
    /// </summary>
    private bool _exitRequested;

    /// <summary>
    /// 宿主对象已注册到的 core 实例（用于幂等，见 <see cref="RegisterBridges"/>）。
    /// </summary>
    private CoreWebView2? _bridgesRegisteredOn;

    /// <summary>
    /// WebView2 首帧底色：按**启动主题**解析（<see cref="ResolveWebViewBackground"/>）。
    /// </summary>
    /// <remarks>
    /// 🔴 不能写死一个值：写死暗色时浅色用户启动会先看一块暗板再跳成浅色，写死浅色则暗色用户反之。
    /// <see cref="App.OnStartup"/> 已在窗口创建前从 appsettings 恢复
    /// <see cref="Yuandl.Services.Desktop.Shell.ShellThemePalette.CurrentTheme"/>，这里直接取它。
    /// </remarks>
    private static readonly System.Drawing.Color ThemeBackgroundColor =
        ResolveWebViewBackground(Yuandl.Services.Desktop.Shell.ShellThemePalette.CurrentTheme);

    private string? _entryUri;

    /// <summary>
    /// 本窗口的初始路由（<see langword="null"/> 表示用前端的默认路由）。
    /// </summary>
    private readonly string? _initialRoute;

    /// <summary>
    /// 构造函数。
    /// </summary>
    /// <param name="route">
    /// 初始路由（如 <c>/bridge</c>）；<see langword="null"/> 表示默认。
    /// </param>
    public MainWindow(string? route = null)
    {
        _initialRoute = route;

        InitializeComponent();

        _eventHub = new HostEventHub(Dispatcher);

        _shellBridge.PingReceived += OnShellPingReceived;
        _eventHub.MessageReceived += OnMessageFromWeb;

        // 原生壳文案由前端推送（切换语言后重发），这里订阅并即时应用到控件
        NativeShellText.Changed += OnNativeShellTextChanged;

        Loaded += OnWindowLoaded;
    }

    /// <summary>
    /// 最近一次前端 ping 的时间 —— 切换语言后据此重算状态栏文本。
    /// </summary>
    private DateTime? _lastPingAt;

    /// <summary>
    /// 前端推送了新的原生壳文案：切回 UI 线程后应用。
    /// </summary>
    private void OnNativeShellTextChanged(NativeShellText text)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(() => ApplyNativeShellText(text));
            return;
        }

        ApplyNativeShellText(text);
    }

    /// <summary>
    /// 把文案应用到标题栏按钮、状态栏、骨架屏与兜底错误面板。
    /// </summary>
    private void ApplyNativeShellText(NativeShellText text)
    {
        bool maximized = WindowState == WindowState.Maximized;
        Title = text.AppTitle;
        AppBrandText.Text = text.AppBrand;
        MaximizeRestoreButton.ToolTip = maximized ? text.Restore : text.Maximize;
        MinimizeButton.ToolTip = text.Minimize;
        CloseButton.ToolTip = text.Close;

        SkeletonLoadingText.Text = text.Loading;

        ErrorHintText.Text = text.ErrorUiHint;
        RetryButton.Content = text.ErrorRetry;
        OpenRuntimePageButton.Content = text.ErrorRuntimeButton;

        // 状态栏：已连接时显示时间，否则显示等待文案
        if (_lastPingAt is { } at)
        {
            BridgeStatusText.Text = text.Connected.Replace("{time}", at.ToString("HH:mm:ss"));
        }
        else
        {
            BridgeStatusText.Text = text.WaitingHost;
            BridgeStatusText.Foreground = (Brush)FindResource("TextSecondaryBrush");
        }
    }

    // ---------------------------------------------------------------------
    // 自绘标题栏：窗口按钮
    // ---------------------------------------------------------------------

    private void OnMinimizeClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState.Minimized;

    private void OnMaximizeRestoreClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    /// <summary>
    /// 标题栏关闭按钮：**最小化到托盘**而非退出。
    /// </summary>
    /// <remarks>
    /// 工具集是常驻型应用（全局热键唤出），真正的退出入口放在托盘菜单 ——
    /// 首次隐藏时弹一次气泡提示，避免用户以为"点了关闭程序却还在跑"而困惑。
    /// </remarks>
    /// <summary>
    /// 标题栏关闭按钮：走统一关闭流程（<see cref="OnClosing"/>），由配置决定
    /// 是「最小化到托盘」还是「真正关闭」。
    /// </summary>
    /// <remarks>
    /// 🔴 不要在这里直接 <c>HideToTray()</c>：绕开 <see cref="OnClosing"/> 会让
    ///    「关闭即退出」这一开关在标题栏按钮上失效（Alt+F4 生效、点 X 不生效），
    ///    两条路径行为不一致最难排查。
    /// </remarks>
    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// 关闭窗口是否转为最小化到托盘（读 <c>appsettings.json</c> 的 <c>App.minimizeToTrayOnClose</c>）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 **每次关闭都现读**：设置页改完立刻生效，不必重启应用。关闭是低频动作，
    ///    一次文件读取的开销可以忽略。
    /// </para>
    /// <para>
    /// 该开关此前**只有前端在保存，宿主从未读取** —— 于是无论怎么切都是「点关闭
    /// 进程常驻」。开发期最难受的正是这一点：以为关掉了，发布时 DLL 却被自己锁住。
    /// </para>
    /// <para>
    /// 读不到 / 值非法时回 <c>true</c>（保持成品的常驻行为，不因为配置损坏就改变退出语义）。
    /// </para>
    /// </remarks>
    internal static bool MinimizeToTrayOnClose()
    {
        try
        {
            System.Text.Json.Nodes.JsonNode? node =
                Yuandl.Services.Config.AppSettingsStore.ReadSection("App")?["minimizeToTrayOnClose"];
            bool? value = node?.GetValue<bool>();
            return value ?? true;
        }
        catch
        {
            return true;
        }
    }

    /// <summary>
    /// 拦住关闭请求（含 Alt+F4）：按配置决定是最小化到托盘还是真关。
    /// </summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_exitRequested && MinimizeToTrayOnClose())
        {
            e.Cancel = true;
            HideToTray();
            return;
        }

        base.OnClosing(e);
    }

    /// <summary>
    /// 首次隐藏到托盘时触发（由 App 弹气泡提示 —— 托盘在应用级，不归本窗口）。
    /// </summary>
    internal event EventHandler? HiddenToTray;

    /// <summary>
    /// 隐藏到托盘：从任务栏移除，仅保留通知区域图标。
    /// </summary>
    internal void HideToTray()
    {
        // 取色会话是"盖在别的窗口之上"的覆盖层，窗口都收起来了它必须一起收 ——
        // 否则托盘状态下屏幕上还会飘着放大镜，而且全局鼠标钩子会继续吞掉左键。
        _nativeBridge?.CancelColorPickerIfActive();

        // 键鼠录制同属"用户看不见的持续行为"：托盘期间钩子还挂着，
        // 既看不到正在录制的迹象，窗口又停在最小化态（用户找不回界面）。
        _nativeBridge?.StopMouseKeyIfActive();

        ShowInTaskbar = false;
        Hide();

        HiddenToTray?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 收尾本窗口的取色会话（应用退出路径调用）。
    /// </summary>
    /// <remarks>
    /// 🔴 取色期间会**改注册表里的系统光标**，退出前必须显式还原 ——
    /// 依赖终结器/GC 是来不及的（进程都退了，光标会一直停在吸管形态）。
    /// </remarks>
    internal void ShutdownColorPicker() => _nativeBridge?.ShutdownColorPicker();

    /// <summary>
    /// 收尾本窗口的键鼠录制会话（应用退出路径调用）。
    /// </summary>
    /// <remarks>
    /// 🔴 低层键鼠钩子若随进程一起消失，用户键盘可能仍停在"Ctrl 已按下"（回放中断），
    /// 且窗口可能留在最小化态 —— 退出前必须显式收干净。
    /// </remarks>
    internal void ShutdownMouseKey() => _nativeBridge?.ShutdownMouseKey();

    /// <summary>
    /// 从托盘恢复窗口并置前。
    /// </summary>
    internal void RestoreFromTray()
    {
        Dispatcher.Invoke(() =>
        {
            ShowInTaskbar = true;
            Show();

            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }

            Activate();
        });
    }

    /// <summary>
    /// 真正关闭本窗口（仅用于应用退出流程；常规关闭会转为最小化到托盘）。
    /// </summary>
    internal void CloseForExit()
    {
        _exitRequested = true;
        Close();
    }

    /// <summary>
    /// 内容首帧就绪（导航完成，或已降级到错误兜底页）。
    /// </summary>
    /// <remarks>
    /// 🔴 只触发一次：启动加载动画（<see cref="StartupSplash"/>）靠它收尾，
    ///    而导航可能因为页面内跳转、失败重试再次触发 <c>NavigationCompleted</c> ——
    ///    重复触发会让"关动画"这件事在几百毫秒后又跑一遍。
    /// </remarks>
    public event EventHandler? ContentReady;

    private bool _contentReadyRaised;

    /// <summary>
    /// 内容是否已经就绪（导航完成或降级到错误页）。
    /// </summary>
    /// <remarks>
    /// 🔴 供启动流程做「先注册后触发」的时序兜底：本地产物加载极快时，
    ///    <see cref="ContentReady"/> 可能在订阅之前就已经触发过。
    /// </remarks>
    internal bool IsContentReady => _contentReadyRaised;

    /// <summary>
    /// 把窗口显示在**屏幕外**（启动加载动画期间）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 为什么不用 <c>Opacity=0</c> 或 <c>Visibility.Hidden</c>：WebView2 是 HWND 子窗口，
    /// 不受 WPF 透明度影响（空域问题），而隐藏的宿主会让首帧渲染停摆 ——
    /// 加载动画结束后用户面对的仍是一块没画完的界面。
    /// </para>
    /// <para>
    /// 挪到屏幕外则两全：窗口处于"可见"状态（WebView2 正常初始化、合成、渲染），
    /// 只是用户看不到。内容就绪后再由 <see cref="RevealFromStartup"/> 摆回屏幕中央。
    /// </para>
    /// </remarks>
    internal void MoveOffscreenForStartup()
    {
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = SystemParameters.VirtualScreenLeft - Width - 200;
        Top = SystemParameters.VirtualScreenTop;
    }

    /// <summary>
    /// 启动加载动画结束：把窗口摆回屏幕中央并置前。
    /// </summary>
    /// <remarks>
    /// 位置按<see cref="SystemParameters.WorkArea"/>手算（等价于 XAML 里的 CenterScreen）——
    /// <c>WindowStartupLocation</c> 只在首次 Show 时生效，之后改了也不重排。
    /// </remarks>
    internal void RevealFromStartup()
    {
        Dispatcher.Invoke(() =>
        {
            Rect area = SystemParameters.WorkArea;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = area.Left + ((area.Width - Width) / 2);
            Top = area.Top + ((area.Height - Height) / 2);

            // 被挪到屏幕外的窗口可能处于最小化态（用户在此期间按了热键等）
            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }

            ShowInTaskbar = true;
            Activate();
        });
    }

    /// <summary>
    /// 标记内容已就绪并通知订阅方（幂等）。
    /// </summary>
    private void RaiseContentReady()
    {
        if (_contentReadyRaised)
        {
            return;
        }

        _contentReadyRaised = true;
        ContentReady?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 主题切换后重新套用窗体外观（DWM 画的 1px 边框线要跟着明暗）。
    /// </summary>
    private void ApplyWindowEffects() =>
        WindowEffects.Apply(this, maximized: WindowState == WindowState.Maximized, dark: _shellThemeIsDark);

    /// <summary>
    /// 当前壳主题是否暗色系（决定 DWM 边框线明暗）。启动时取恢复出的主题，此后随前端上报对齐。
    /// </summary>
    private bool _shellThemeIsDark = IsDarkShellTheme(Yuandl.Services.Desktop.Shell.ShellThemePalette.CurrentTheme);

    /// <summary>
    /// 主题名 → 是否暗色系。
    /// </summary>
    /// <remarks>
    /// 🔴 必须是一张**显式白名单**，不能用"主题名是不是 light"反推 ——
    /// 「金秋龙狮」（<c>jinqiu</c>）是浅色系，反推法会把它判成暗色，
    /// 于是原生标题栏与 DWM 边框线走暗色分支，与浅蓝底之间出现一条可见的缝。
    /// 名单与前端 <c>stores/theme.ts</c> 的 <c>DARK_FAMILY</c> 逐字对应（前端是唯一权威）。
    /// </remarks>
    private static bool IsDarkShellTheme(string theme) =>
        theme.Trim().ToLowerInvariant() is "dark" or "custom";

    /// <summary>
    /// 句柄创建完成、自绘框架已就绪后套用窗体外观（圆角 + 投影）。
    /// </summary>
    /// <remarks>
    /// 🔴 必须在 <see cref="Window.SourceInitialized"/> 之后：<c>WindowInteropHelper.Handle</c>
    /// 不会替窗口创建句柄，过早调用只会拿到 <c>IntPtr.Zero</c> 而静默什么都不做。
    /// </remarks>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyWindowEffects();

        // 启动时把最小尺寸钳到工作区以内，避免小屏/高 DPI 下窗口超出屏幕
        ClampMinSizeToWorkArea();

        if (PresentationSource.FromVisual(this) is HwndSource source)
        {
            _hwndSource = source;
            source.AddHook(OnWindowMessage);
        }
    }

    /// <summary>
    /// 补回被 WPF 抹掉的 DWM 框架边距。
    /// </summary>
    /// <remarks>
    /// 🔴 WPF 的 <c>WindowChromeWorker</c> 在收到系统主题变化 / DWM 合成状态变化时，
    /// 会按 <c>GlassFrameThickness=0</c> 重新把 DWM 框架边距写回全 0 —— 也就是把
    /// <see cref="WindowEffects"/> 刚拿到的投影又抹掉。这两个消息很罕见（用户改系统
    /// 明暗主题、远程桌面接管合成），但一旦发生就是"投影莫名消失且无法自愈"。
    /// 这里在 WPF 处理完之后补一次。
    /// </remarks>
    private IntPtr OnWindowMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WmThemeChanged = 0x031A;
        const int WmDwmCompositionChanged = 0x031E;
        const int WmGetMinMaxInfo = 0x0024;

        // 最小尺寸兜底：窗口客户区已全部交给 WebView2，边缘缩放走
        // WindowChrome 的自定义命中路径 —— 显式把 MinWidth/MinHeight 写进
        // WM_GETMINMAXINFO，确保拖小到该值即止（不再依赖 WPF 的隐式处理）。
        if (msg == WmGetMinMaxInfo)
        {
            EnforceMinTrackingSize(lParam);
            // 🔴 同时把「最大化矩形」钳到工作区：本窗 WindowStyle=None +
            //    WindowChrome(GlassFrameThickness=0)，系统按无框架算最大化矩形，
            //    会铺满**整屏**把任务栏盖住。
            ClampMaximizedToWorkArea(lParam);
        }

        if (msg is WmThemeChanged or WmDwmCompositionChanged)
        {
            // 排到下一轮：本钩子可能先于 WPF 自己的处理跑，同步补会被它再覆盖一次
            _ = Dispatcher.BeginInvoke(ApplyWindowEffects, DispatcherPriority.Background);
        }

        return IntPtr.Zero;
    }

    /// <summary>
    /// 把 <see cref="FrameworkElement.MinWidth"/> / <see cref="FrameworkElement.MinHeight"/>
    /// 写进 <c>MINMAXINFO.ptMinTrackSize</c>。
    /// </summary>
    /// <param name="lParam">
    /// <c>WM_GETMINMAXINFO</c> 的 <c>lParam</c>（指向 <see cref="MinMaxInfo"/>）。
    /// </param>
    /// <remarks>
    /// 🔴 <c>ptMinTrackSize</c> 用**物理像素**，而 WPF 的 MinWidth/MinHeight 是 DIP ——
    /// 高 DPI 下必须按 DPI 缩放换算，否则 150% 缩放下最小尺寸会小一圈。
    /// </remarks>
    private void EnforceMinTrackingSize(IntPtr lParam)
    {
        try
        {
            MinMaxInfo info = Marshal.PtrToStructure<MinMaxInfo>(lParam);
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            info.ptMinTrackSize.x = (int)Math.Ceiling(MinWidth * scale);
            info.ptMinTrackSize.y = (int)Math.Ceiling(MinHeight * scale);
            Marshal.StructureToPtr(info, lParam, true);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[窗口] 设置最小尺寸失败（已忽略）：{ex.Message}");
        }
    }

    /// <summary>
    /// 把「最大化矩形」钳制到显示器工作区（排除任务栏）。
    /// </summary>
    /// <param name="lParam">
    /// <c>WM_GETMINMAXINFO</c> 的 <c>lParam</c>（指向 <see cref="MinMaxInfo"/>）。
    /// </param>
    /// <remarks>
    /// <para>
    /// 🔴 本窗是 <c>WindowStyle=None + WindowChrome(GlassFrameThickness=0)</c>：
    /// 系统按「无框架」计算最大化矩形，直接铺满**整屏**，底部就压住了任务栏。
    /// 这里显式写回 <c>rcWork</c>（工作区）。
    /// </para>
    /// <para>
    /// 🔴 <c>ptMaxPosition</c> 是**相对显示器左上角**的偏移，<c>ptMaxSize</c> 是
    /// 最大化的窗口尺寸；两者都是物理像素，与 <see cref="MonitorLayout"/> 的返回值同单位。
    /// </para>
    /// </remarks>
    private void ClampMaximizedToWorkArea(IntPtr lParam)
    {
        try
        {
            // 用窗口中心的屏幕坐标定位所在显示器（PointToScreen 返回物理像素，
            // 最小化时 ActualWidth/Height 为 0，退化成窗口左上角，仍在同一块屏上）
            Point center = PointToScreen(new Point(ActualWidth / 2, ActualHeight / 2));
            int x = (int)center.X;
            int y = (int)center.Y;

            ScreenRect monitor = MonitorLayout.FindContaining(x, y);
            ScreenRect work = MonitorLayout.GetWorkArea(x, y);

            MinMaxInfo info = Marshal.PtrToStructure<MinMaxInfo>(lParam);
            info.ptMaxPosition.x = work.Left - monitor.Left;
            info.ptMaxPosition.y = work.Top - monitor.Top;
            info.ptMaxSize.x = work.Right - work.Left;
            info.ptMaxSize.y = work.Bottom - work.Top;
            Marshal.StructureToPtr(info, lParam, true);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[窗口] 计算最大化区域失败（已忽略）：{ex.Message}");
        }
    }

    /// <summary>
    /// 把窗口最小尺寸钳到「当前显示器工作区 - 边距」以内，避免小屏（1366×768 笔记本、
    /// 1080p@150% 缩放）下窗口比屏幕还大、拖不回来。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 XAML 里的 <c>MinWidth=1200 / MinHeight=800</c> 是设计期的「理想下限」；
    /// 运行期若所在显示器工作区比这个还小（高 DPI 缩放下常见），就把 Min 降到
    /// <c>min(理想值, 工作区 DIP - 边距)</c>，保证窗口至少能完整落在一块屏幕内。
    /// </para>
    /// <para>
    /// 边距取 40 DIP（两侧各留约 20px 的余量），这样窗口不会贴满工作区，
    /// 用户仍能拖动标题栏把它挪开。
    /// </para>
    /// </remarks>
    private void ClampMinSizeToWorkArea()
    {
        try
        {
            const double idealMinWidth = 1200;
            const double idealMinHeight = 800;
            const double marginDip = 40; // 两侧共留 40 DIP，保证窗口能被拖动

            // 用窗口中心定位所在显示器；未测量（ActualWidth=0）时退化为 (0,0)（主屏）
            Point center = ActualWidth > 0 && ActualHeight > 0
                ? PointToScreen(new Point(ActualWidth / 2, ActualHeight / 2))
                : new Point(0, 0);

            ScreenRect work = MonitorLayout.GetWorkArea((int)center.X, (int)center.Y);
            double dpi = MonitorLayout.GetDpiScale(this);

            // 工作区是物理像素，换算成 DIP 后再减边距
            double workWidthDip = work.Width / dpi;
            double workHeightDip = work.Height / dpi;

            // 下限再兜底：即便屏幕极小也不至于把窗口压到不可用
            MinWidth = Math.Max(800, Math.Min(idealMinWidth, workWidthDip - marginDip));
            MinHeight = Math.Max(600, Math.Min(idealMinHeight, workHeightDip - marginDip));

            AppLog.Info(
                $"[窗口] 最小尺寸钳制：MinWidth={MinWidth:F0}, MinHeight={MinHeight:F0}" +
                $"（工作区 {work.Width}×{work.Height}px @ {dpi:P0}）");
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[窗口] 最小尺寸钳制失败（已忽略，沿用 XAML 默认值）：{ex.Message}");
        }
    }

    /// <summary>
    /// <c>MINMAXINFO</c>（只用到最小跟踪尺寸，其余字段原样保留）。
    /// </summary>
    /// <remarks>
    /// 🔴 内部的点必须用 Win32 的 <c>POINT</c>（小写 <c>x</c>/<c>y</c>）自建结构，
    /// 不能复用 <see cref="System.Windows.Point"/> —— 后者字段是大写 X/Y，
    /// 与非托管布局对不上。
    /// </remarks>
    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public NativePoint ptReserved;
        public NativePoint ptMaxSize;
        public NativePoint ptMaxPosition;
        public NativePoint ptMinTrackSize;
        public NativePoint ptMaxTrackSize;
    }

    /// <summary>
    /// Win32 <c>POINT</c>。
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int x;
        public int y;
    }

    /// <summary>
    /// 窗口消息钩子的归属（关闭时解绑）。
    /// </summary>
    private HwndSource? _hwndSource;

    /// <summary>
    /// WebView2 子窗口的「边缘缩放」代理（关闭时还原）。
    /// </summary>
    private ChildResizeBorder? _resizeBorder;

    /// <summary>
    /// 代理所附着的子窗口句柄（用于检测子窗口是否被 WebView2 重建）。
    /// </summary>
    private IntPtr _resizeBorderChild;

    /// <summary>
    /// 定时校验代理是否仍挂在当前 WebView2 子窗口上的计时器。
    /// </summary>
    /// <remarks>
    /// WebView2 在浏览器进程崩溃恢复或控制器重建时可能换掉子 HWND，
    /// 旧代理就失效了（拖不动边）。每 5 秒核对一次子窗口句柄，变了就重装。
    /// </remarks>
    private DispatcherTimer? _resizeBorderWatchdog;

    /// <summary>
    /// 给 WebView2 的子窗口安装边缘缩放代理（幂等，且能检测子窗口句柄变化后重装）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 客户区已整块交给 WebView2，边缘缩放原本会被子窗口的 <c>WM_NCHITTEST</c> 吃掉；
    /// 代理在边缘像素返回 <c>HTTRANSPARENT</c>，让顶层 WindowChrome 接管缩放。
    /// </para>
    /// <para>
    /// 🔴 <b>重装兜底</b>：若发现当前顶层子窗口句柄与代理附着的句柄不一致
    /// （WebView2 重建了子 HWND），先 Dispose 旧代理再重新 Attach。
    /// </para>
    /// <para>
    /// 安装失败只影响「拖边改大小」，不影响其余功能，因此失败仅记日志。
    /// </para>
    /// </remarks>
    private void EnsureResizeBorder()
    {
        try
        {
            IntPtr top = new WindowInteropHelper(this).Handle;
            if (top == IntPtr.Zero)
            {
                return;
            }

            IntPtr child = NativeMethods.FindWindowEx(top, IntPtr.Zero, null, null);

            if (child == IntPtr.Zero)
            {
                AppLog.Warn("[窗口] 未找到 WebView2 子窗口，边缘缩放代理未安装");
                return;
            }

            // 句柄未变且代理仍有效 → 幂等跳过
            if (_resizeBorder is { IsValid: true } && _resizeBorderChild == child)
            {
                return;
            }

            // 句柄变了或代理已失效 → 先卸掉旧的
            if (_resizeBorder is not null)
            {
                _resizeBorder.Dispose();
                _resizeBorder = null;
                AppLog.Info("[窗口] 检测到 WebView2 子窗口句柄变化，已卸载旧边缘缩放代理");
            }

            // 6 = WindowChrome.ResizeBorderThickness，单位 DIP，两边必须一致
            ChildResizeBorder? border = ChildResizeBorder.Attach(this, child, 6);
            if (border is null)
            {
                return;
            }

            _resizeBorder = border;
            _resizeBorderChild = child;
            AppLog.Info($"[窗口] 边缘缩放代理已安装（子窗口句柄 0x{child.ToInt64():X}）");

            // 首次安装成功后启动看门狗：定时核对子窗口句柄是否仍一致
            StartResizeBorderWatchdog();
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[窗口] 安装边缘缩放代理失败（已忽略）：{ex.Message}");
        }
    }

    /// <summary>
    /// 启动边缘缩放代理的看门狗定时器（每 5 秒核对一次子窗口句柄）。
    /// </summary>
    private void StartResizeBorderWatchdog()
    {
        try
        {
            if (_resizeBorderWatchdog is not null)
            {
                return;
            }

            _resizeBorderWatchdog = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(5),
            };
            _resizeBorderWatchdog.Tick += (_, _) => EnsureResizeBorder();
            _resizeBorderWatchdog.Start();
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[窗口] 启动边缘缩放看门狗失败（已忽略）：{ex.Message}");
        }
    }

    /// <summary>
    /// 向本窗口的前端推送事件。
    /// </summary>
    internal void PublishEvent(string name, object? payload) => _eventHub.Publish(name, payload);

    /// <summary>
    /// 最大化 / 还原按钮的字形随窗口状态切换（Segoe MDL2：E922 最大化 / E923 还原）。
    /// </summary>
    private void OnWindowStateChanged(object sender, EventArgs e)
    {
        bool maximized = WindowState == WindowState.Maximized;

        MaximizeRestoreButton.Content = maximized ? "\uE923" : "\uE922";
        // 🔴 tooltip 走前端推来的文案，不能写死中文 —— 英文界面下必须是 Restore / Maximize
        MaximizeRestoreButton.ToolTip = maximized
            ? NativeShellText.Current.Restore
            : NativeShellText.Current.Maximize;

        // 通知前端标题栏切换「最大化 / 还原」字形（用户也可能用 Win+↑ 或双击标题栏）
        PublishWindowState();

        // 🔴 最大化必须是直角：Windows 只在"贴屏幕边"时才自动去掉圆角，而本窗
        //    最大化时四周仍留 1px 框架（投影用），系统会照旧画圆角 → 四角露出桌面。
        //    显式下发一次，还原时再切回圆角。
        ApplyWindowEffects();
    }

    /// <summary>
    /// 向前端推送窗口状态。
    /// </summary>
    private void PublishWindowState() =>
        _eventHub.Publish(HostMessageNames.WindowState, new
        {
            isMaximized = WindowState == WindowState.Maximized,
            state = WindowState.ToString(),
        });

    /// <summary>
    /// 展开 / 收起**原生兜底标题栏**。
    /// </summary>
    /// <param name="visible">
    /// <see langword="true"/> 显示（WebView2 不可用 / 崩溃时），否则隐藏。
    /// </param>
    /// <remarks>
    /// 🔴 前端接管标题栏后正常行高为 0；一旦 WebView2 起不来，窗口就没有任何
    ///    可点的关闭按钮与拖拽区，用户只能杀进程 —— 所以错误兜底必须把原生条放回来。
    /// 🔴 同时把 <c>CaptionHeight</c> 在 0 / 44 之间切换：兜底条也要能拖拽、双击最大化。
    /// </remarks>
    private void SetNativeTitleBarVisible(bool visible)
    {
        NativeTitleBar.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        NativeTitleRow.Height = new GridLength(visible ? 44 : 0);

        if (WindowChrome.GetWindowChrome(this) is { } chrome)
        {
            chrome.CaptionHeight = visible ? 44 : 0;
        }
    }

    // ---------------------------------------------------------------------
    // 窗口级动作（IShellWindowActions，供 native 域调用）
    // ---------------------------------------------------------------------

    bool IShellWindowActions.IsMaximized => WindowState == WindowState.Maximized;

    void IShellWindowActions.Minimize() => WindowState = WindowState.Minimized;

    void IShellWindowActions.ToggleMaximize() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    void IShellWindowActions.Close() => this.Close();

    void IShellWindowActions.HideToTray() => HideToTray();

    void IShellWindowActions.StartDrag()
    {
        // 🔴 重入保护：拖窗是模态循环，循环期间若又收到一次拖窗请求
        //    （连续 mousedown），会把系统拖拽状态打乱。禁用期间直接忽略。
        if (_dragging)
        {
            return;
        }

        _dragging = true;
        try
        {
            WindowEffects.BeginDrag(this);
        }
        finally
        {
            // SendMessage 在用户松开鼠标后才返回 —— 到这里拖拽已结束
            _dragging = false;
        }
    }

    /// <summary>
    /// 是否正在执行「按住标题栏拖动窗口」。
    /// </summary>
    private bool _dragging;

    void IShellWindowActions.SetMinimized(bool minimized)
    {
        if (minimized)
        {
            WindowState = WindowState.Minimized;
            return;
        }

        // 还原：Minimized → Normal。这里是**显式**过一遍 Normal，
        // 因为 Minimized → Maximized 的直跳在 WPF 里会被忽略掉。
        WindowState = WindowState.Normal;

        // 若此前被隐藏到托盘，顺手唤回来（否则"还原"看起来毫无反应）
        if (!IsVisible)
        {
            Show();
        }

        Activate();
    }

    // ---------------------------------------------------------------------
    // 初始化
    // ---------------------------------------------------------------------

    private async void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        // async void 仅用于事件处理器；异常统一在 InitializeWebViewAsync 内捕获，不外抛。
        Loaded -= OnWindowLoaded;

        // 若前端在本窗口创建前就已推送过文案（多窗口 / 重连），先把当前快照铺上，
        // 避免 XAML 里的中文默认值一直显示到下一次语言切换。
        ApplyNativeShellText(NativeShellText.Current);

        StartSkeletonPulse();
        await InitializeWebViewAsync();
    }

    private async Task InitializeWebViewAsync()
    {
        try
        {
            // 环境多半已在 App.OnStartup 预热完毕，此处通常立即返回
            StartupDiagnostics.Write("正在获取 WebView2 环境…");
            CoreWebView2Environment environment = await WebViewEnvironmentProvider.GetAsync();
            StartupDiagnostics.Write($"环境就绪，浏览器版本 = {environment.BrowserVersionString}");

            await WebView.EnsureCoreWebView2Async(environment)
                .WaitAsync(TimeSpan.FromSeconds(CoreWebView2InitTimeoutSeconds));
            StartupDiagnostics.Write("EnsureCoreWebView2Async 完成");

            CoreWebView2 core = WebView.CoreWebView2;

            ConfigureCoreWebView2(core);

            // 策略 6：背景色用主题实色而非 Transparent，避免首帧透出白底。
            // 注意该属性在 CoreWebView2Controller 上，控件做了前向暴露。
            WebView.DefaultBackgroundColor = ThemeBackgroundColor;

            RegisterBridges(core);

            core.NavigationCompleted += OnNavigationCompleted;
            core.ProcessFailed += OnProcessFailed;

            await core.AddScriptToExecuteOnDocumentCreatedAsync(BootstrapScript);

            _shellBridge.WebView2Version = core.Environment.BrowserVersionString;
            string baseEntryUri = await SpaAssets.ResolveEntryUriAsync(core);
            _entryUri = ComposeEntryUri(baseEntryUri, _initialRoute);

            StartupDiagnostics.Write($"入口地址 = {_entryUri}");
            StartupDiagnostics.Write("开始导航…");

            core.Navigate(_entryUri);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write($"【失败】{ex.GetType().Name}: {ex.Message}");
            StartupDiagnostics.Write(ex.ToString());

            string detail = ex is TimeoutException
                ? NativeShellText.Current.ErrorUiTimeout.Replace(
                    "{seconds}", CoreWebView2InitTimeoutSeconds.ToString())
                : BuildFriendlyMessage(ex);

            ShowError(NativeShellText.Current.ErrorUiTitle, detail, IsWebView2RuntimeMissing(ex));
        }
    }

    private void ConfigureCoreWebView2(CoreWebView2 core)
    {
        CoreWebView2Settings settings = core.Settings;
        settings.IsStatusBarEnabled = false;
        settings.AreBrowserAcceleratorKeysEnabled = false; // F5 / Ctrl+P 等交还宿主

        // 🔴 关掉 WebView2 自带的「网页能力」——本应用是桌面程序，不是浏览器：
        //    · IsZoomControlEnabled：Ctrl+滚轮 / 双指捏合不再缩放整页。缩放会让
        //      卡片、表格、代码块按比例放大，布局直接错位；桌面应用没有任何一处
        //      指望这个能力（前端 `composables/desktopShell.ts` 里还拦了一道，双保险）。
        //    · AreDefaultContextMenusEnabled：默认弹的是**浏览器菜单**（返回 /
        //      重新加载 / 另存为 / 打印 / 检查）。关掉之后由前端渲染桌面式菜单
        //      （剪切 / 复制 / 粘贴 / 全选，见 `components/AppContextMenu.vue`）。
        //    · IsSwipeNavigationEnabled：触控板横向轻扫会「后退」到上一页 ——
        //      在单页应用里等于把当前页状态全丢掉，必须禁。
        settings.IsZoomControlEnabled = false;
        settings.AreDefaultContextMenusEnabled = false;
        settings.IsSwipeNavigationEnabled = false;
        settings.IsWebMessageEnabled = true;               // 事件回推 / 前端上报通道（必须为 true）

        // 🔴 DevTools 快捷键必须由宿主自己接管。
        //    上一行 AreBrowserAcceleratorKeysEnabled = false 把 WebView2 的内置快捷键
        //    （F5 / Ctrl+P / **F12** / Ctrl+Shift+I）全部交还宿主后，WebView2 就不再响应
        //    F12 了 —— 也就是说「关掉浏览器行为」顺手把开发者工具也关掉了。
        //    这里用 AcceleratorKeyPressed 单独把它接回来（F11 / F12 / Ctrl+Shift+I 三个入口），
        //    既保住桌面程序的快捷键约定，又能随时开控制台排查前端问题。
        //    ⚠️ 开发期：Release 包同样注册（右键菜单里的「开发者工具」要能用）。
        //       对外正式发布前，把本段与 `DevToolsRequest` 分支一起包回 `#if DEBUG`。
        core.Settings.AreDevToolsEnabled = true;
        WebView.KeyDown += OnWebViewKeyDown;
        // 预览事件：WebView2 把子窗口的按键吞在自己的 HwndHost 里，
        // 命中窗口级的 PreviewKeyDown 才能拿到（KeyDown 常常收不到）。
        PreviewKeyDown += OnWindowPreviewKeyDown;

        // Web-First 方案 §6：放行 File System Access（showSaveFilePicker /
        // showDirectoryPicker 的底层权限）。默认会被 WebView2 静默拒绝，
        // 前端能力层探测失败就回退宿主，浏览器路径永远走不通。
        core.PermissionRequested += OnPermissionRequested;
    }

    /// <summary>
    /// 放行前端页面对本地文件的读写权限（File System Access API）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 前端 `api/web/fs.ts` 在宿主不可用时用 <c>showOpenFilePicker</c> /
    /// <c>showSaveFilePicker</c> 完成与宿主对话框等价的文件 IO；这两个入口在
    /// WebView2 里受权限系统管控，默认拒绝且**不弹提示** —— 不放行的话
    /// 纯前端文件链路永远走不通（Web-First 方案 §1 的「硬前提」）。
    /// </para>
    /// <para>
    /// 只放行读写文件一类（<see cref="CoreWebView2PermissionKind.FileReadWrite"/>），
    /// 其余（地理位置 / 媒体 / 通知等）维持默认拒绝；来源限定 <c>https://app.yuandl</c>
    /// 虚拟主机与本地开发服务器，防其它页面蹭权限。
    /// </para>
    /// </remarks>
    private void OnPermissionRequested(object? sender, CoreWebView2PermissionRequestedEventArgs e)
    {
        string host = e.Uri.StartsWith("https://app.yuandl", StringComparison.OrdinalIgnoreCase)
            ? "app.yuandl"
            : new Uri(e.Uri).IsLoopback ? "localhost" : string.Empty;

        if (host.Length > 0 && e.PermissionKind == CoreWebView2PermissionKind.FileReadWrite)
        {
            e.Handled = true;
            e.State = CoreWebView2PermissionState.Allow;
        }
    }

    /// <summary>
    /// 开发期快捷键：F11 / F12 / Ctrl+Shift+I 打开 WebView2 开发者工具。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>为什么挂两处</b>：焦点在网页内容里时按键被 WebView2 子窗口吞掉，
    /// <see cref="UIElement.KeyDown"/> 常常收不到；而窗口级
    /// <see cref="UIElement.PreviewKeyDown"/> 在隧道阶段先于子窗口拿到按键。
    /// 两处都挂，保证「无论焦点在哪都能开」。
    /// </para>
    /// <para>
    /// <b>为什么</b><c>OpenDevToolsWindow</c><b>是唯一可靠路径</b>：
    /// <c>AreBrowserAcceleratorKeysEnabled=false</c> 已把 WebView2 的内置 F12 行为关掉，
    /// 显式调 API 才不会依赖内置行为。
    /// </para>
    /// <para>
    /// ⚠️ 开发期 Release 构建同样生效；对外正式发布前请包回 <c>#if DEBUG</c>。
    /// </para>
    /// </remarks>
    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (TryHandleDevToolsKey(key, Keyboard.Modifiers))
        {
            e.Handled = true;
        }
    }

    private void OnWebViewKeyDown(object sender, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (TryHandleDevToolsKey(key, Keyboard.Modifiers))
        {
            e.Handled = true;
        }
    }

    /// <summary>
    /// 判断按键是否命中开发者工具的某一入口，命中则打开并返回 true。
    /// </summary>
    private bool TryHandleDevToolsKey(Key key, ModifierKeys modifiers)
    {
        bool hit = key is Key.F11 or Key.F12
            || (key == Key.I && modifiers.HasFlag(ModifierKeys.Control) && modifiers.HasFlag(ModifierKeys.Shift));
        if (!hit || !DevToolsAvailable)
        {
            return false;
        }

        OpenDevTools();
        return true;
    }

    private bool DevToolsAvailable => WebView.CoreWebView2 is { } core && core.Settings.AreDevToolsEnabled;

    /// <summary>
    /// 打开开发者工具窗口。
    /// </summary>
    /// <remarks>
    /// 重复调用 <c>OpenDevToolsWindow</c> 不会开第二个窗口 —— WebView2 内部是单例，
    /// 已开时等于「切回前台」，这里无需自己维护窗口句柄。
    /// </remarks>
    private void OpenDevTools()
    {
        try
        {
            WebView.CoreWebView2?.OpenDevToolsWindow();
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write($"打开开发者工具失败：{ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// 处理前端的开发者工具请求：开窗口，带坐标时再定位到该处的元素。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 <b>为什么要定位</b>（用户 2026-11-01）：在 Edge 里右键「检查」会直接跳到
    /// Elements 面板并选中那个元素；本应用原先只是把 DevTools 窗口打开、停在
    /// 上次的位置，排查时还得自己在 Elements 树里翻 —— 右键菜单语义等于废掉一半。
    /// </para>
    /// <para>
    /// 坐标缺省（F12 / Ctrl+Shift+I 入口）时**不抢选中态**：快捷键的语义是"打开面板"，
    /// 顺手改掉用户正在看的节点会让断点/改动失去参照。
    /// </para>
    /// </remarks>
    private async void HandleDevToolsRequest(HostMessage message)
    {
        OpenDevTools();

        DevToolsRequestPayload? payload = HostEventHub.PayloadAs<DevToolsRequestPayload>(message);
        if (payload?.X is not double x || payload.Y is not double y)
        {
            return;
        }

        try
        {
            await InspectElementAtAsync(x, y);
        }
        catch (Exception ex)
        {
            // 定位失败不影响 DevTools 已经打开这件事，静默降级为"只开窗口"
            StartupDiagnostics.Write($"[DevTools] 定位元素失败：{ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// 让开发者工具定位到视口坐标 (x, y) 处的元素（Elements 面板选中并滚动到该节点）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 <b>关键结论（2026-11-01 实测）</b>：WebView2 的 DevTools 前端**没有**实现
    /// <c>InspectorFrontendHost.inspectElement</c>（Edge 浏览器右键「检查」的底层通路），
    /// 而且各 CDP 会话相互隔离 —— 从页面会话调 <c>inspect()</c> /
    /// <c>DOM.setInspectedNode</c>，事件只会回到本会话，DevTools 前端收不到，面板不动。
    /// </para>
    /// <para>
    /// 唯一可靠路径：DevTools 窗口本身就是一个可附着的 CDP 目标（
    /// <c>Target.getTargets</c> 里 <c>devtools://</c> 开头的 page），附着后在其前端
    /// 上下文里驱动它自己的 SDK —— <c>DOMModel.nodeForLocation(x,y)</c> 命中节点 +
    /// <c>Revealer.reveal(node)</c> 切面板并选中，与用户在 DevTools 里点选行为一致。
    /// </para>
    /// <para>
    /// 降级链（前端 SDK 模块路径随 Edge 版本可能变动）：
    /// 前端驱动 → 页面会话 <c>inspect()</c> → CDP DOM 三连。
    /// </para>
    /// </remarks>
    private async Task InspectElementAtAsync(double x, double y)
    {
        if (WebView.CoreWebView2 is not { } core)
        {
            return;
        }

        string cx = x.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        string cy = y.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

        try
        {
            // 🔴 DevTools 目标注册的瞬间会话可能绑到未完成引导的上下文（实测 import 出的
            //    TargetManager 永远是空的），所以「附着 → 探活 → 失败就重新附着」循环最多 6 次。
            for (int attempt = 0; attempt < 6; attempt++)
            {
                string? sessionId = await AttachDevToolsFrontendAsync(core);
                if (sessionId is null)
                {
                    break;
                }

                // 探活：确认这个会话里的模块与页面目标都活着
                string probe = await core.CallDevToolsProtocolMethodForSessionAsync(
                    sessionId,
                    "Runtime.evaluate",
                    BuildProbeArgs());

                if (!probe.Contains("TMOKtrue", StringComparison.Ordinal))
                {
                    await Task.Delay(700);
                    continue;
                }

                string reveal = await core.CallDevToolsProtocolMethodForSessionAsync(
                    sessionId,
                    "Runtime.evaluate",
                    BuildRevealExpressionArgs(cx, cy));

                if (!reveal.Contains("exceptionDetails", StringComparison.Ordinal)
                    && reveal.Contains("OK:", StringComparison.Ordinal))
                {
                    StartupDiagnostics.Write($"[DevTools] 已在前端定位元素 ({cx}, {cy})（第 {attempt + 1} 次附着）");
                    return;
                }

                StartupDiagnostics.Write($"[DevTools] 前端驱动未生效，降级 inspect()：{reveal}");
                break;
            }
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write($"[DevTools] 前端驱动异常，降级 inspect()：{ex.GetType().Name}: {ex.Message}");
        }

        // 降级 1：页面会话 CommandLineAPI 的 inspect()。会话隔离下通常不生效，
        // 但语义正确且开销极小，留着给未来 WebView2 放开事件广播时的路径。
        string args = System.Text.Json.JsonSerializer.Serialize(
            new Dictionary<string, object?>
            {
                ["expression"] = $"inspect(document.elementFromPoint({cx}, {cy}))",
                // 🔴 inspect() 属于 CommandLineAPI，不开这个开关就是 "inspect is not defined"
                ["includeCommandLineAPI"] = true,
                ["returnByValue"] = false,
                ["silent"] = true,
            },
            BridgeJson.Api);

        string result = await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", args);
        if (!result.Contains("exceptionDetails", StringComparison.Ordinal))
        {
            StartupDiagnostics.Write($"[DevTools] 已定位元素 ({cx}, {cy})");
            return;
        }

        StartupDiagnostics.Write($"[DevTools] inspect() 不可用，改用 DOM 定位：{result}");
        await InspectElementByDomAsync(core, cx, cy);
    }

    /// <summary>
    /// 附着到 DevTools 前端目标并返回会话 ID；目标尚未出现时轮询等待。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>OpenDevToolsWindow</c> 是异步的：返回时 <c>devtools://</c> 目标往往还没注册，
    /// 固定延时不可靠 —— 这里按 150ms 间隔轮询 <c>Target.getTargets</c>，最长约 6s。
    /// </para>
    /// </remarks>
    /// <param name="core">已初始化的 WebView2 内核。</param>
    /// <returns>DevTools 前端的 CDP 会话 ID；超时未出现返回 <see langword="null"/>。</returns>
    private static async Task<string?> AttachDevToolsFrontendAsync(CoreWebView2 core)
    {
        const int maxAttempts = 40;
        for (int attempt = 0; attempt < maxAttempts; attempt++)
        {
            string targets = await core.CallDevToolsProtocolMethodAsync("Target.getTargets", "{}");
            using System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(targets);
            if (doc.RootElement.TryGetProperty("targetInfos", out System.Text.Json.JsonElement infos))
            {
                foreach (System.Text.Json.JsonElement info in infos.EnumerateArray())
                {
                    if (info.TryGetProperty("url", out System.Text.Json.JsonElement url)
                        && url.GetString()?.StartsWith("devtools://", StringComparison.Ordinal) == true
                        && info.TryGetProperty("targetId", out System.Text.Json.JsonElement tid))
                    {
                        string targetId = tid.GetString()!;
                        string attach = await core.CallDevToolsProtocolMethodAsync(
                            "Target.attachToTarget",
                            $"{{\"targetId\":\"{targetId}\",\"flatten\":true}}");

                        using System.Text.Json.JsonDocument attachDoc = System.Text.Json.JsonDocument.Parse(attach);
                        if (attachDoc.RootElement.TryGetProperty("sessionId", out System.Text.Json.JsonElement sid))
                        {
                            return sid.GetString();
                        }

                        // 找到了目标但附着被拒：不重试（结果不会变），直接返回
                        StartupDiagnostics.Write($"[DevTools] attachToTarget 被拒：{attach}");
                        return null;
                    }
                }
            }

            await Task.Delay(150);
        }

        return null;
    }

    /// <summary>
    /// 构造「会话探活」脚本参数：检查附着的会话里 DevTools SDK 是否已就绪。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 会话可能绑到 DevTools 引导未完成的陈旧上下文（<c>import()</c> 出的模块副本里
    /// TargetManager 恒为空），探活失败就重新附着，别在这种会话上浪费时间。
    /// </para>
    /// </remarks>
    /// <returns>可直接作为 <c>Runtime.evaluate</c> 参数的 JSON。</returns>
    private static string BuildProbeArgs()
    {
        const string expression = """
            (async () => {
              const sdk = await import('./core/sdk/sdk.js');
              const count = sdk.TargetManager.TargetManager.instance().targets().length;
              return 'TMOK' + (count > 0);
            })()
            """;

        return System.Text.Json.JsonSerializer.Serialize(
            new Dictionary<string, object?>
            {
                ["expression"] = expression,
                ["awaitPromise"] = true,
                ["returnByValue"] = true,
            },
            BridgeJson.Api);
    }

    /// <summary>
    /// 构造在 DevTools 前端上下文里执行的「定位并选中元素」脚本参数。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 用前端自己的 SDK（<c>core/sdk/sdk.js</c> 聚合模块）而非裸 CDP：
    /// <c>nodeForLocation</c> 命中节点后由 <c>Revealer.reveal</c> 走 Elements 面板
    /// 的标准显示流程（切面板、滚动展开、高亮、更新面包屑与样式面板）。
    /// </para>
    /// </remarks>
    /// <param name="x">视口 X 坐标（不变文化字符串）。</param>
    /// <param name="y">视口 Y 坐标（不变文化字符串）。</param>
    /// <returns>可直接作为 <c>Runtime.evaluate</c> 参数的 JSON。</returns>
    private static string BuildRevealExpressionArgs(string x, string y)
    {
        const string expression = """
            (async () => {
              const sdk = await import('./core/sdk/sdk.js');
              const common = await import('./core/common/common.js');
              const tm = sdk.TargetManager.TargetManager.instance();
              // 🔴 Edge 的 DevTools 前端里目标 type 是 'tab' 而非 'page'，别按 type 过滤；
              //    页面目标就绪时间不稳定，这里再做一小段轮询兜底
              let target = null;
              for (let i = 0; i < 12 && !target; i++) {
                target = tm.primaryPageTarget();
                if (!target) await new Promise(r => setTimeout(r, 250));
              }
              if (!target) return 'ERR:no page target;tm=' + tm.targets().length;
              const domModel = target.model(sdk.DOMModel.DOMModel);
              if (!domModel) return 'ERR:no domModel';
              const node = await domModel.nodeForLocation(X, Y);
              if (!node) return 'ERR:no node at point';
              await common.Revealer.reveal(node);
              return 'OK:' + (node.getAttribute('class') || node.nodeName());
            })()
            """;
        string script = expression.Replace("X, Y", $"{x}, {y}", StringComparison.Ordinal);

        return System.Text.Json.JsonSerializer.Serialize(
            new Dictionary<string, object?>
            {
                ["expression"] = script,
                // 前端脚本里有动态 import，必须等 Promise 落地才能拿到结果
                ["awaitPromise"] = true,
                ["returnByValue"] = true,
            },
            BridgeJson.Api);
    }

    /// <summary>
    /// 兜底定位：直接走 CDP DOM 域把节点标记为「已检查」。
    /// </summary>
    /// <param name="core">已初始化的 WebView2 内核。</param>
    /// <param name="x">视口 X 坐标（已格式化为不变文化的字符串）。</param>
    /// <param name="y">视口 Y 坐标（已格式化为不变文化的字符串）。</param>
    private static async Task InspectElementByDomAsync(CoreWebView2 core, string x, string y)
    {
        string located = await core.CallDevToolsProtocolMethodAsync(
            "DOM.getNodeForLocation",
            $"{{\"x\":{x},\"y\":{y},\"includeUserAgentShadowDOM\":false}}");

        using System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(located);
        if (!doc.RootElement.TryGetProperty("backendNodeId", out System.Text.Json.JsonElement backend)
            || backend.ValueKind != System.Text.Json.JsonValueKind.Number)
        {
            StartupDiagnostics.Write($"[DevTools] 该坐标没有命中元素：{located}");
            return;
        }

        string pushed = await core.CallDevToolsProtocolMethodAsync(
            "DOM.pushNodesByBackendIdsToFrontend",
            $"{{\"backendNodeIds\":[{backend.GetInt32()}]}}");

        using System.Text.Json.JsonDocument pushedDoc = System.Text.Json.JsonDocument.Parse(pushed);
        if (!pushedDoc.RootElement.TryGetProperty("nodeIds", out System.Text.Json.JsonElement ids)
            || ids.ValueKind != System.Text.Json.JsonValueKind.Array
            || ids.GetArrayLength() == 0)
        {
            return;
        }

        await core.CallDevToolsProtocolMethodAsync(
            "DOM.setInspectedNode",
            $"{{\"nodeId\":{ids[0].GetInt32()}}}");

        StartupDiagnostics.Write("[DevTools] 已通过 DOM 域标记检查节点（$0）");
    }

    /// <summary>
    /// 按域注册宿主对象，并接入消息通道。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>为什么按 core 实例记录、而不是"先移除再添加"</b>：起初尝试用
    /// <c>RemoveHostObjectFromScript</c> + <c>AddHostObjectToScript</c> 的幂等写法，
    /// 并假设"名字不存在"会抛 <see cref="ArgumentException"/> —— <b>实测是错的</b>：
    /// 抛的是 <c>COMException (0x80070490, 找不到元素)</c>，异常未被捕获、直接中断了初始化
    /// （表现为宿主启动后停在 <c>about:blank</c>，骨架屏永久停留）。
    /// </para>
    /// <para>
    /// 改用"记录已注册的 core 实例"来保证幂等：同一 core 上只注册一次；
    /// 若 WebView2 未来被重建（core 变化），则自动重新注册。
    /// 这既避免了异常控制流，也避免了重复 <c>AddHostObjectToScript</c> 抛错。
    /// </para>
    /// </remarks>
    private void RegisterBridges(CoreWebView2 core)
    {
        _fileBridge ??= new FileBridge(Dispatcher, _eventHub);
        // 热键是应用级资源（由 App 持有），这里只做查询转发
        _nativeBridge ??= new NativeBridge(
            this,
            Dispatcher,
            _eventHub,
            (Application.Current as App)?.Hotkeys,
            (Application.Current as App)?.NavCardHotkeys);

        if (!ReferenceEquals(_bridgesRegisteredOn, core))
        {
            core.AddHostObjectToScript(ShellHostObjectName, _shellBridge);
            core.AddHostObjectToScript(FileHostObjectName, _fileBridge);
            core.AddHostObjectToScript(NativeHostObjectName, _nativeBridge);
            _bridgesRegisteredOn = core;

            StartupDiagnostics.Write(
                $"已注册宿主对象：{ShellHostObjectName} / {FileHostObjectName} / {NativeHostObjectName}");
        }

        _eventHub.Attach(core);
        StartupDiagnostics.Write("消息通道已接入");
    }

    // ---------------------------------------------------------------------
    // 导航
    // ---------------------------------------------------------------------

    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (!e.IsSuccess)
        {
            StartupDiagnostics.Write($"【导航失败】WebErrorStatus = {e.WebErrorStatus}");
            ShowError(
                NativeShellText.Current.ErrorNavigationTitle,
                NativeShellText.Current.ErrorNavigationDetail
                    .Replace("{status}", e.WebErrorStatus.ToString()));
            return;
        }

        StartupDiagnostics.Write("导航完成，切换到内容视图");

        Dispatcher.Invoke(() =>
        {
            StopSkeletonPulse();

            // 策略 4：延迟显示 —— 一次性对调"骨架屏可见 / WebView 隐藏"。
            // HWND 版 WebView2 受空域限制、Opacity 只读，无法交叉淡入；
            // 但两者背景色一致（WebView 的 DefaultBackgroundColor 已设为主题实色），
            // 因此切换不会有可见跳色。
            WebView.Visibility = Visibility.Visible;
            SkeletonPanel.Visibility = Visibility.Collapsed;

            // 内容已可见：给 WebView2 子窗口装边缘缩放代理（此时 HWND 必然已创建）
            EnsureResizeBorder();

            // 前端已接管标题栏 → 收起原生兜底条
            SetNativeTitleBarVisible(false);

            // 推送一次当前窗口状态：前端标题栏挂载时也会主动读一次，
            // 这里补发保证「先导航完成、后挂载」的时序下状态也是对的。
            PublishWindowState();

            // 内容已可交互：通知启动加载动画收尾（见 StartupSplash）
            RaiseContentReady();
        });
    }

    /// <summary>
    /// 整页刷新（F5 / 右键「刷新页面」）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>为什么先清缓存再 Reload</b>：WebView2 有独立的 HTTP 缓存，与 WPF 无关。
    /// 开发期一旦出现「模块图失效」（控制台报 <c>Failed to fetch dynamically imported
    /// module … 404</c>、或改了样式怎么刷都不生效），普通 <c>Reload()</c> 会把同一批
    /// 过期模块从缓存里再拉一遍，问题原样复现。这里先 <c>ClearBrowserCacheAsync</c>
    /// 再刷新，等价于 DevTools 里的硬刷新（Ctrl+F5）。
    /// </para>
    /// <para>
    /// <b>为什么不用 <c>ExecuteScriptAsync("location.reload()")</c></b>：脚本刷新在
    /// 页面处于某些状态（正在导航、JS 主线程忙）时会被静默丢弃，且不提供失败信号；
    /// 原生 API 有明确返回值，异常还能落进 <c>StartupDiagnostics</c> 便于排查。
    /// </para>
    /// </remarks>
    private void ReloadPage()
    {
        try
        {
            CoreWebView2? core = WebView.CoreWebView2;
            if (core == null)
            {
                // 初始化还没完成（首屏骨架阶段）：退回 WPF 侧重新导航入口地址，
                // 否则用户按 F5 会完全没反应。
                StartupDiagnostics.Write("[刷新] CoreWebView2 未就绪，改为重新导航入口地址。");
                if (!string.IsNullOrEmpty(_entryUri))
                {
                    WebView.Source = new Uri(_entryUri);
                }
                return;
            }

            // 清缓存是异步的：刷新必须排在它之后，否则又读到旧缓存。
            // 这里刻意「发射后不管」——刷新是用户等待中的交互，卡住 UI 更糟。
            // ⚠️ 本 SDK 版本（1.0.4258.31）没有 ClearBrowserCacheAsync，
            //    统一走 ClearBrowsingDataAsync(CacheStorage | DiskCache)：
            //    前者管 CacheStorage（Service Worker / 某些 fetch 缓存），
            //    后者才是 HTTP 磁盘缓存 —— 模块图 404 的元凶在后者。
            StartupDiagnostics.Write("[刷新] 清缓存并重新加载页面…");
            _ = core.Profile
                .ClearBrowsingDataAsync(
                    CoreWebView2BrowsingDataKinds.DiskCache
                    | CoreWebView2BrowsingDataKinds.CacheStorage)
                .ContinueWith(
                    _ => Dispatcher.Invoke(() =>
                    {
                        try
                        {
                            core.Reload();
                        }
                        catch (Exception ex)
                        {
                            StartupDiagnostics.Write($"[刷新] Reload 失败：{ex.GetType().Name}: {ex.Message}");
                        }
                    }),
                    TaskScheduler.Default);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write($"[刷新] 失败：{ex.GetType().Name}: {ex.Message}");
        }
    }

    // ---------------------------------------------------------------------
    // 消息通道（前端 → 宿主）
    // ---------------------------------------------------------------------

    private void OnMessageFromWeb(object? sender, HostMessage message)
    {
        switch (message.Name)
        {
            case HostMessageNames.RouteChanged:
                HandleRouteChanged(message);
                break;

            case HostMessageNames.ThemeChanged:
                HandleThemeChanged(message);
                break;

            case HostMessageNames.DropPathsRequest:
                HandleDropPathsRequest(message);
                break;

            case HostMessageNames.DevToolsRequest:
                // 开发期：不限构建配置（见 ConfigureCoreWebView2 的说明）
                HandleDevToolsRequest(message);
                break;

            case HostMessageNames.ReloadRequest:
                ReloadPage();
                break;

            default:
                StartupDiagnostics.Write($"[桥接] 未处理的前端消息：{message.Name}");
                break;
        }
    }

    /// <summary>
    /// 前端上报主题切换 —— 换掉原生区域的画笔，使标题栏 / 骨架屏 / 兜底页与内容区同色。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 只改资源字典里的画笔实例（键名不变）。XAML 侧必须用 <c>{DynamicResource}</c>
    /// 引用这些画笔（含样式内部）—— <c>StaticResource</c> 会在解析时固化实例引用，
    /// 替换字典项不会传播。此坑已实测。
    /// </para>
    /// <para>
    /// 🔴 <b>WebView2 的窗口底色要单独调</b>：<c>DefaultBackgroundColor</c> 不是 XAML 画笔，
    /// 它是宿主给浏览器合成层设的实色，用于消除首帧/滚动回弹时透出的底色。
    /// 不跟着改的话，浅色主题下窗口边缘会留一圈旧暗色。
    /// </para>
    /// </remarks>
    private void HandleThemeChanged(HostMessage message)
    {
        ThemeChangedPayload? payload = HostEventHub.PayloadAs<ThemeChangedPayload>(message);
        string? theme = payload?.Theme;
        if (string.IsNullOrWhiteSpace(theme))
        {
            return;
        }

        Dispatcher.Invoke(() =>
        {
            bool recognized = Yuandl.Services.Desktop.Shell.ShellThemePalette.Apply(theme);

            // WebView2 底色：与前端 --el-bg-color 对齐（浅色系用浅底，暗色系用深底）
            WebView.DefaultBackgroundColor = ResolveWebViewBackground(theme);

            // DWM 画的边框线（1px 框架）要跟着主题明暗，否则暗色窗体边缘会挂一圈浅色描边
            _shellThemeIsDark = IsDarkShellTheme(theme);

            // 持久化到 appsettings：下一次启动的骨架屏 / WebView 首帧底色 / DWM 边框
            // 在窗口出现前就能画对（Save 内部有"未变化不落盘"的闸，前端启动连发两次
            // theme.changed 也只写一次盘）
            Yuandl.Services.Desktop.Shell.ShellThemePreference.Save(theme);

            ApplyWindowEffects();

            StartupDiagnostics.Write(
                recognized
                    ? $"[主题] 原生壳已跟随 → {theme}"
                    : $"[主题] 收到未知主题名「{theme}」，已回退暗色");
        });
    }

    /// <summary>
    /// 把主题名映射为 WebView2 的窗口底色（与前端 <c>--el-bg-color</c> 同值）。
    /// </summary>
    /// <remarks>
    /// 刻意不读资源字典：那里面存的是 <c>ShellBackgroundBrush</c>（页面底），
    /// 而 WebView2 首帧要匹配的是**内容区**底色（<c>--el-bg-color</c>），两者在暗色下不同值
    /// （#0A0B0C vs #141517）。写死在这里是为了让这份映射一眼可核。
    /// 🔴 新增主题时这里必须补一行 —— 漏了会表现为"启动瞬间闪一下旧主题的底色"。
    /// </remarks>
    private static System.Drawing.Color ResolveWebViewBackground(string theme) =>
        theme.Trim().ToLowerInvariant() switch
        {
            "light" => System.Drawing.Color.FromArgb(0xFF, 0xFF, 0xFF),
            "custom" => System.Drawing.Color.FromArgb(0x1A, 0x20, 0x25),
            "jinqiu" => System.Drawing.Color.FromArgb(0xFF, 0xFF, 0xFF),
            _ => System.Drawing.Color.FromArgb(0x14, 0x15, 0x17),
        };

    /// <summary>
    /// 前端上报路由变化。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>阶段 4 起职责收窄</b>：此前这里要把路由反向同步到原生 <c>TreeView</c> 的选中态；
    /// 侧边菜单移交前端后，选中态由 <c>App.vue</c> 的 <c>:default-active</c> 自己维护，
    /// 宿主不再有可同步的目标。
    /// </para>
    /// <para>
    /// 但**消息本身仍然必要**，有两个不可替代的用途：
    /// <list type="number">
    /// <item>回推 <see cref="HostMessageNames.RouteSynced"/> —— e2e 用例依赖这个信号判断
    /// "前端已就绪且路由已生效"（比起等固定时长，这是确定性判据）；</item>
    /// <item>宿主侧日志留痕 —— 排障时能看到前端走过哪些路由。</item>
    /// </list>
    /// </para>
    /// </remarks>
    private void HandleRouteChanged(HostMessage message)
    {
        RouteChangedPayload? payload = HostEventHub.PayloadAs<RouteChangedPayload>(message);
        string? route = payload?.Path;

        if (string.IsNullOrEmpty(route))
        {
            return;
        }

        // 🔴 菜单结构已归前端（`src/navigation/menu.ts` + `router/index.ts`），
        //    宿主不再保留一份路由清单，因此**无法也不应**再判定"是否为已知菜单项"。
        //    这里只做「路由留痕 + 回推信号」，`matched` 已在协议中移除。
        _eventHub.Publish(HostMessageNames.RouteSynced, new { path = route });
        StartupDiagnostics.Write($"[路由] 前端 → {route}");
    }

    /// <summary>
    /// 前端请求把拖拽进来的文件解析为绝对路径，宿主原样回推结果。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 只有宿主能拿到路径：DOM 侧的 <c>DataTransferItem.getAsFileSystemHandle()</c> /
    /// <c>webkitGetAsEntry()</c> 在 WebView2 中不可用，能用的官方通道是
    /// <c>postMessageWithAdditionalObjects</c> → 本类收消息时读
    /// <c>AdditionalObjects</c>（见 <see cref="HostEventHub"/>）。
    /// </para>
    /// <para>
    /// 做成「请求-应答」而不是「单向通知」，是为了让调用方可以
    /// <c>await</c> 到结果、并按 <c>requestId</c> 与请求配对（页面可能连续拖两次）。
    /// 拿不到路径时 <c>paths</c> 为空数组 —— 前端据此降级提示，而不是抛异常。
    /// </para>
    /// </remarks>
    private void HandleDropPathsRequest(HostMessage message)
    {
        DropPathsRequestPayload? payload = HostEventHub.PayloadAs<DropPathsRequestPayload>(message);
        string requestId = payload?.RequestId ?? string.Empty;

        _eventHub.Publish(HostMessageNames.DropPathsResolved, new
        {
            requestId,
            paths = message.Files,
        });
    }

    private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        ShowError(
            NativeShellText.Current.ErrorBrowserTitle,
            NativeShellText.Current.ErrorBrowserDetail
                .Replace("{kind}", e.ProcessFailedKind.ToString())
                .Replace("{reason}", e.Reason.ToString()),
            showRuntimeButton: e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited);
    }

    // ---------------------------------------------------------------------
    // 桥接状态
    // ---------------------------------------------------------------------

    private void OnShellPingReceived(object? sender, string message)
    {
        Dispatcher.Invoke(() =>
        {
            _lastPingAt = DateTime.Now;
            BridgeStatusDot.Fill = (Brush)FindResource("AccentBrush");
            // 文案由前端提供（`shell.native.connected`），{time} 由宿主替换
            BridgeStatusText.Text = NativeShellText.Current.Connected
                .Replace("{time}", _lastPingAt.Value.ToString("HH:mm:ss"));
            BridgeStatusText.Foreground = (Brush)FindResource("TextSecondaryBrush");
        });
    }

    // ---------------------------------------------------------------------
    // 兜底 UI
    // ---------------------------------------------------------------------

    private async void OnRetryClick(object sender, RoutedEventArgs e)
    {
        ErrorPanel.Visibility = Visibility.Collapsed;

        // 复位：先回到"骨架屏可见、内容隐藏"的初始状态
        WebView.Visibility = Visibility.Hidden;
        SkeletonPanel.BeginAnimation(OpacityProperty, null);
        SkeletonPanel.Opacity = 1;
        SkeletonPanel.Visibility = Visibility.Visible;
        StartSkeletonPulse();

        await InitializeWebViewAsync();
    }

    private void OnOpenRuntimePageClick(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = "https://developer.microsoft.com/microsoft-edge/webview2/",
            UseShellExecute = true,
        });
    }

    private void ShowError(string title, string detail, bool showRuntimeButton = false)
    {
        Dispatcher.Invoke(() =>
        {
            StopSkeletonPulse();
            ErrorTitle.Text = title;
            ErrorDetail.Text = detail;
            OpenRuntimePageButton.Visibility = showRuntimeButton ? Visibility.Visible : Visibility.Collapsed;
            ErrorPanel.Visibility = Visibility.Visible;

            // 🔴 WebView2 不可用时前端标题栏也不存在 —— 必须把原生兜底条放回来，
            //    否则用户没有关闭按钮、也没法拖动窗口。
            SetNativeTitleBarVisible(true);

            // 失败也要收尾启动动画：错误页本身就是要给用户看的，不能躲在屏幕外
            RaiseContentReady();
        });
    }

    private static string BuildFriendlyMessage(Exception ex)
        => ex is FileNotFoundException ? ex.Message : $"{ex.Message}\n\n{ex.GetType().Name}";

    private static bool IsWebView2RuntimeMissing(Exception ex)
        => ex is WebView2RuntimeNotFoundException
           || ex.InnerException is WebView2RuntimeNotFoundException;

    // ---------------------------------------------------------------------
    // 骨架屏动画
    // ---------------------------------------------------------------------

    private void StartSkeletonPulse()
    {
        // 左右两列同时脉动（各自一份实例：Timeline 被 BeginAnimation 应用后即冻结，不能复用同一对象）
        SkeletonPulse.BeginAnimation(OpacityProperty, CreateSkeletonPulse());
        SkeletonSidebarPulse.BeginAnimation(OpacityProperty, CreateSkeletonPulse());
    }

    private void StopSkeletonPulse()
    {
        SkeletonPulse.BeginAnimation(OpacityProperty, null);
        SkeletonSidebarPulse.BeginAnimation(OpacityProperty, null);
    }

    private static DoubleAnimation CreateSkeletonPulse() => new()
    {
        From = 0.45,
        To = 0.9,
        Duration = TimeSpan.FromMilliseconds(900),
        AutoReverse = true,
        RepeatBehavior = RepeatBehavior.Forever,
    };

    protected override void OnClosed(EventArgs e)
    {
        // 停止看门狗，避免窗口销毁后还在轮询子窗口句柄
        _resizeBorderWatchdog?.Stop();
        _resizeBorderWatchdog = null;

        // 解绑消息通道，避免窗口关闭后 WebView2 仍在回调
        _eventHub.Detach();

        // 静态事件不解绑会让已关闭的窗口被事件源长期持有
        NativeShellText.Changed -= OnNativeShellTextChanged;

        _hwndSource?.RemoveHook(OnWindowMessage);
        _hwndSource = null;

        // 还原 WebView2 子窗口的窗口过程（必须在窗口销毁前解绑）
        _resizeBorder?.Dispose();
        _resizeBorder = null;

        // 🔴 显式释放 WebView2 控件：CoreWebView2Controller 持有浏览器进程句柄与
        //    用户数据目录锁，WPF 窗口关闭**不会**自动 Dispose 它 —— 全靠 GC 终结的话
        //    顺序不可控，正是「窗口关了进程还在 / UDF 被锁」的来源之一。
        try
        {
            WebView.Dispose();
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[窗口] 释放 WebView2 失败（已忽略）：{ex.Message}");
        }

        base.OnClosed(e);
    }

    /// <summary>
    /// 把初始路由拼到入口 URI 上。
    /// </summary>
    /// <remarks>
    /// 直接拼比"先导航默认页、再由前端跳路由"少一次闪烁 —— 多窗口下每个窗口
    /// 可以停在各自的路由上，而不是都先落到首页。
    /// </remarks>
    private static string ComposeEntryUri(string baseUri, string? route)
    {
        if (string.IsNullOrEmpty(route) || route == "/")
        {
            return baseUri;
        }

        // baseUri 形如 https://app.yuandl/index.html#/ 或 http://localhost:8868/#/
        return baseUri.TrimEnd('/') + route;
    }
}
