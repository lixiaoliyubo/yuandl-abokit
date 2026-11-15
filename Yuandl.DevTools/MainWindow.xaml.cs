// 【模块】Yuandl.DevTools/MainWindow.xaml.cs
// 【前端入口】经宿主桥接 FileBridge、NativeBridge.MouseKey、NativeBridge.Services 暴露 —— 前端 hostApi.file.*、hostApi.native.*（Yuandl.Web/src/api/host.ts）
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

    /// <summary>
    /// 文件域宿主对象名（<c>hostApi.file.*</c> 的承载者）。
    /// </summary>
    private const string FileHostObjectName = "file";

    /// <summary>
    /// 原生能力域宿主对象名（<c>hostApi.native.*</c> 的承载者）。
    /// </summary>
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

    /// <summary>
    /// 壳域桥接对象（ping、窗口动作、WebView2 版本）。
    /// </summary>
    private readonly ShellBridge _shellBridge = new();

    /// <summary>
    /// 本窗口的事件出口（把宿主事件推给前端，并接收前端消息）。
    /// </summary>
    private readonly HostEventHub _eventHub;

    /// <summary>
    /// 文件域桥接对象（首次注册宿主对象时创建）。
    /// </summary>
    private FileBridge? _fileBridge;

    /// <summary>
    /// 原生能力域桥接对象（首次注册宿主对象时创建）。
    /// </summary>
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

    /// <summary>
    /// 本窗口最终导航到的入口地址（刷新与兜底重导航时复用）。
    /// </summary>
    private string? _entryUri;

    /// <summary>
    /// 本窗口的初始路由（<see langword="null"/> 表示用前端的默认路由）。
    /// </summary>
    private readonly string? _initialRoute;

    /// <summary>
    /// Windows 10 投影影子窗口（<see langword="null"/> 表示本系统走 DWM 投影，无需影子）。
    /// </summary>
    private WindowShadow? _shadowWindow;

    /// <summary>
    /// 构造函数。
    /// </summary>
    /// <param name="route">初始路由（如 <c>/bridge</c>）；<see langword="null"/> 表示默认。</param>
    public MainWindow(string? route = null)
    {
        _initialRoute = route;

        InitializeComponent();

        _eventHub = new HostEventHub(Dispatcher);

        _shellBridge.PingReceived += OnShellPingReceived;
        // 前端上报「首屏页面已渲染完成」（main.ts：router.isReady + 双 rAF）→ 揭幕主信号。
        // 🔴 不用根组件 onMounted 的 setNativeText 当信号：那时懒加载的首屏页面组件
        //    常常还没渲染，揭幕就是「侧栏有了、内容区空白」。
        _shellBridge.FrontendReady += (_, _) =>
        {
            StartupDiagnostics.Write("[桥接] 前端首屏就绪信号到达");
            RaiseContentReady();
        };
        _eventHub.MessageReceived += OnMessageFromWeb;

        // 🔴 Windows 10 走 SetWindowRgn 圆角降级：region 是按当时窗口物理尺寸算的，
        //    尺寸 / DPI 变了不重算，圆角就会错位（Win11 的 DWM 属性写一次即生效，无需此步）。
        SizeChanged += (_, _) => RefreshRoundedRegion();
        DpiChanged += (_, _) => RefreshRoundedRegion();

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
    /// <param name="text">前端推送的文案快照。</param>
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
    /// <param name="text">要应用的文案快照。</param>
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

    // 自绘标题栏：窗口按钮

    /// <summary>
    /// 最小化按钮：直接置窗口为最小化态。
    /// </summary>
    /// <param name="sender">事件源（按钮）。</param>
    /// <param name="e">路由事件参数。</param>
    private void OnMinimizeClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState.Minimized;

    /// <summary>
    /// 最大化 / 还原按钮：按当前状态在两种窗口状态间切换。
    /// </summary>
    /// <param name="sender">事件源（按钮）。</param>
    /// <param name="e">路由事件参数。</param>
    private void OnMaximizeRestoreClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    /// <summary>
    /// 标题栏关闭按钮：走统一关闭流程（<see cref="OnClosing"/>），由配置决定
    /// 是「最小化到托盘」还是「真正关闭」。
    /// </summary>
    /// <param name="sender">事件源（关闭按钮）。</param>
    /// <param name="e">路由事件参数。</param>
    /// <remarks>
    /// 🔴 不要在这里直接 <c>HideToTray()</c>：绕开 <see cref="OnClosing"/> 会让
    ///    「关闭即退出」这一开关在标题栏按钮上失效（Alt+F4 生效、点 X 不生效），
    ///    两条路径行为不一致最难排查。
    /// </remarks>
    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// 关闭窗口是否转为最小化到托盘（读 <c>appsettings.json</c> 的 <c>App.minimizeToTrayOnClose</c>）。
    /// </summary>
    /// <returns>配置为「关闭即最小化到托盘」时回 <c>true</c>；显式配置为 <c>false</c> 或读不到时按 <c>true</c> 处理。</returns>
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
        // 显式 false = 关闭即退出；缺省 / 读不到 / 值非法回 true（保持成品常驻行为）。
        // 🔴 每次关闭都现读：设置页改完立刻生效，不必重启应用（关闭是低频动作）。
        return Yuandl.Services.Config.AppSettingsStore.ReadBoolSwitch("App", "minimizeToTrayOnClose", true);
    }

    /// <summary>
    /// 拦住关闭请求（含 Alt+F4）：按配置决定是最小化到托盘还是真关。
    /// </summary>
    /// <param name="e">关闭事件参数；选择托盘时置 <c>Cancel=true</c>。</param>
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

    /// <summary>
    /// 内容就绪是否已触发过（保证 <see cref="ContentReady"/> 只触发一次）。
    /// </summary>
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
        // 影子跟着一起挪（LocationChanged 已覆盖，这里显式再来一次以保证首帧就在位）
        _shadowWindow?.Refresh();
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

            // 影子对齐必须在摆位之后：揭幕前主窗口在屏幕外，影子的坐标也是屏幕外的，
            // 晚一帧再对齐用户就能看到「窗口出来了、阴影还留在原处」。
            _shadowWindow?.Refresh();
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
    /// Windows 10 上按当前窗口尺寸 / DPI 重算 <c>SetWindowRgn</c> 圆角区域。
    /// </summary>
    /// <remarks>
    /// 仅在区域圆角轨道（Windows 10）上有实际动作：region 按当时物理尺寸算死，
    /// 尺寸 / DPI 变了不重算圆角就会错位（Win11 的 DWM 属性写一次即生效，无需此步）。
    /// 最大化 / 还原已由 <see cref="OnWindowStateChanged"/> → <see cref="ApplyWindowEffects"/> 覆盖。
    /// </remarks>
    private void RefreshRoundedRegion()
    {
        if (!WindowEffects.UsesRoundedRegion)
        {
            return;
        }

        WindowEffects.Apply(this, maximized: WindowState == WindowState.Maximized, dark: _shellThemeIsDark);
    }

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
    /// <param name="theme">主题名（前端下发的标识，如 <c>light</c> / <c>dark</c> / <c>jinqiu</c>）。</param>
    /// <returns>属于暗色系时为 <see langword="true"/>。</returns>
    private static bool IsDarkShellTheme(string theme) =>
        theme.Trim().ToLowerInvariant() is "dark" or "custom";

    /// <summary>
    /// 句柄创建完成、自绘框架已就绪后套用窗体外观（圆角 + 投影）。
    /// </summary>
    /// <remarks>
    /// 🔴 必须在 <see cref="Window.SourceInitialized"/> 之后：<c>WindowInteropHelper.Handle</c>
    /// 不会替窗口创建句柄，过早调用只会拿到 <c>IntPtr.Zero</c> 而静默什么都不做。
    /// </remarks>
    /// <param name="e">事件参数。</param>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyWindowEffects();

        // 🔴 Windows 10：DWM 不给无框架窗口画投影（区域圆角路径）→ 自绘影子窗口。
        //    影子自己订阅主窗口的位置/尺寸/状态/可见性变化，并等主窗口真正可见后才显示
        //    （见 WindowShadow 类注释）；z 序由 OnWindowMessage 的 WM_WINDOWPOSCHANGED 钉住。
        if (WindowEffects.UsesRoundedRegion)
        {
            _shadowWindow = new WindowShadow(this);
        }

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
    /// <param name="hwnd">窗口句柄。</param>
    /// <param name="msg">窗口消息号。</param>
    /// <param name="wParam">消息附加参数（本钩子未使用）。</param>
    /// <param name="lParam">消息附加参数；<c>WM_GETMINMAXINFO</c> 时指向 <see cref="MinMaxInfo"/>。</param>
    /// <param name="handled">置 <c>true</c> 表示消息已处理。</param>
    /// <returns>恒返回 <see cref="IntPtr.Zero"/>（不拦截消息）。</returns>
    private IntPtr OnWindowMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WmThemeChanged = 0x031A;
        const int WmDwmCompositionChanged = 0x031E;
        const int WmGetMinMaxInfo = 0x0024;
        const int WmWindowPosChanged = 0x0047;

        // 影子窗口 z 序跟随：本窗口在 z 序中移动（移动 / 缩放 / 激活 / 遮挡变化）时，
        // 把影子钉到自己正下方（见 WindowShadow 的 z 序约定）
        if (msg == WmWindowPosChanged && _shadowWindow is not null)
        {
            _shadowWindow.FollowBelow(hwnd);
        }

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
    /// <param name="lParam"><c>WM_GETMINMAXINFO</c> 的 <c>lParam</c>（指向 <see cref="MinMaxInfo"/>）。</param>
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
    /// <param name="lParam"><c>WM_GETMINMAXINFO</c> 的 <c>lParam</c>（指向 <see cref="MinMaxInfo"/>）。</param>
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
        /// <summary>
        /// 保留字段（未使用）。
        /// </summary>
        public NativePoint ptReserved;

        /// <summary>
        /// 最大化时的窗口尺寸（物理像素）。
        /// </summary>
        public NativePoint ptMaxSize;

        /// <summary>
        /// 最大化时的位置，相对显示器左上角（物理像素）。
        /// </summary>
        public NativePoint ptMaxPosition;

        /// <summary>
        /// 拖拽缩放允许的最小尺寸（物理像素）。
        /// </summary>
        public NativePoint ptMinTrackSize;

        /// <summary>
        /// 拖拽缩放允许的最大尺寸（物理像素）。
        /// </summary>
        public NativePoint ptMaxTrackSize;
    }

    /// <summary>
    /// Win32 <c>POINT</c>。
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        /// <summary>
        /// 横坐标（物理像素）。
        /// </summary>
        public int x;

        /// <summary>
        /// 纵坐标（物理像素）。
        /// </summary>
        public int y;
    }

    /// <summary>
    /// 窗口消息钩子的归属（关闭时解绑）。
    /// </summary>
    private HwndSource? _hwndSource;

    /// <summary>
    /// 无边框窗口的「边缘缩放」控制器（关闭时停止）。
    /// </summary>
    /// <remarks>
    /// 🔴 客户区被 WebView2 子窗口链占满后，顶层 <c>WindowChrome.ResizeBorderThickness</c>
    ///    收不到边缘命中测试（Evergreen 156 起命中测试由浏览器进程的
    ///    <c>Chrome_RenderWidgetHostHWND</c> 应答，跨进程无法子类化），
    ///    改由控制器轮询边缘 + <c>WM_NCLBUTTONDOWN(HT*)</c> 进入系统缩放循环。
    /// </remarks>
    private WindowEdgeResizeController? _edgeResize;

    /// <summary>
    /// 启用边缘缩放控制器（幂等；内容就绪后调用）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 客户区已整块交给 WebView2，边缘缩放原本会被 Chrome 子窗口链的
    ///    <c>WM_NCHITTEST</c> 吃掉；控制器在光标进入边缘带时以
    ///    <c>ReleaseCapture + WM_NCLBUTTONDOWN(HT*)</c> 进入系统缩放模态循环。
    /// </para>
    /// <para>
    /// 启用失败只影响「拖边改大小」，不影响其余功能，因此失败仅记日志。
    /// </para>
    /// </remarks>
    private void EnsureResizeBorder()
    {
        try
        {
            if (_edgeResize is not null)
            {
                return;
            }

            var controller = new WindowEdgeResizeController(this, 6);
            controller.Start();
            _edgeResize = controller;
            AppLog.Info("[窗口] 边缘缩放控制器已启用（轮询边缘 + 系统缩放循环）");
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[窗口] 启用边缘缩放控制器失败（已忽略）：{ex.Message}");
        }
    }

    /// <summary>
    /// 向本窗口的前端推送事件。
    /// </summary>
    /// <param name="name">事件名（见 <see cref="HostMessageNames"/>）。</param>
    /// <param name="payload">要序列化的载荷。</param>
    internal void PublishEvent(string name, object? payload) => _eventHub.Publish(name, payload);

    /// <summary>
    /// 最大化 / 还原按钮的字形随窗口状态切换（Segoe MDL2：E922 最大化 / E923 还原）。
    /// </summary>
    /// <param name="sender">事件源。</param>
    /// <param name="e">事件参数。</param>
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
    /// <param name="visible"><see langword="true"/> 显示（WebView2 不可用 / 崩溃时），否则隐藏。</param>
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

    // 窗口级动作（IShellWindowActions，供 native 域调用）

    /// <summary>
    /// 窗口当前是否最大化。
    /// </summary>
    bool IShellWindowActions.IsMaximized => WindowState == WindowState.Maximized;

    /// <summary>
    /// 最小化窗口（前端标题栏按钮调用）。
    /// </summary>
    void IShellWindowActions.Minimize() => WindowState = WindowState.Minimized;

    /// <summary>
    /// 在最大化与还原之间切换。
    /// </summary>
    void IShellWindowActions.ToggleMaximize() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    /// <summary>
    /// 走标准关闭流程（受「关闭到托盘」配置约束）。
    /// </summary>
    void IShellWindowActions.Close() => this.Close();

    /// <summary>
    /// 隐藏到托盘（不退出进程）。
    /// </summary>
    void IShellWindowActions.HideToTray() => HideToTray();

    /// <summary>
    /// 进入系统拖窗模态循环（按住标题栏拖动）。
    /// </summary>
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

    /// <summary>
    /// 最小化或还原窗口（不改变「关闭到托盘」语义）。
    /// </summary>
    /// <param name="minimized"><c>true</c> 最小化；<c>false</c> 还原并置前（必要时从托盘唤回）。</param>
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

    // 初始化

    /// <summary>
    /// 窗口首次加载：铺上最新文案、起骨架屏脉动，然后初始化 WebView2。
    /// </summary>
    /// <param name="sender">事件源（本窗口）。</param>
    /// <param name="e">路由事件参数。</param>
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

    /// <summary>
    /// 创建 WebView2 环境与控件、注册宿主对象、加载 SPA 入口；失败时切到兜底错误面板。
    /// </summary>
    /// <returns>初始化流程完成的任务（异常已在内部转成错误页，不外抛）。</returns>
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

            // 屏幕调节「开机恢复」：配置里 RestoreOnStart 为 true 时还原上次档位。
            // 放在导航之后（不挡首帧），失败静默 —— 曲线被驱动拒绝不能打断启动。
            NativeBridge.RestoreOnStartup();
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

    /// <summary>
    /// 按桌面应用定位裁剪 WebView2 设置（关缩放、关手势导航、放行文件权限）。
    /// </summary>
    /// <param name="core">刚初始化完成的 CoreWebView2 实例。</param>
    private void ConfigureCoreWebView2(CoreWebView2 core)
    {
        CoreWebView2Settings settings = core.Settings;
        settings.IsStatusBarEnabled = false;
        settings.AreBrowserAcceleratorKeysEnabled = false; // F5 / Ctrl+P 等交还宿主

        // 🔴 关掉 WebView2 自带的「网页能力」——本应用是桌面程序，不是浏览器：
        //    · IsZoomControlEnabled：Ctrl+滚轮 / 双指捏合不再缩放整页。缩放会让
        //      卡片、表格、代码块按比例放大，布局直接错位；桌面应用没有任何一处
        //      指望这个能力（前端 `composables/desktopShell.ts` 里还拦了一道，双保险）。
        //    · AreDefaultContextMenusEnabled：**保持开启**，用 WebView2 原生右键菜单。
        //      2026-11-01 用户决定：原生菜单里的「检查」是浏览器自己的完整链路
        //      （右键命令 → 浏览器进程 → DevTools 前端自己 reveal），开箱即用、
        //      维护成本为零。早期为了桌面观感自绘过一套（剪切/复制/粘贴/全选/
        //      刷新/检查），其中「检查」需要宿主附着 DevTools 前端目标、在前端
        //      上下文里调 `nodeForLocation` + `Revealer.reveal` 才能实现 —— 依赖
        //      DevTools 内部模块路径，Edge 大版本升级就可能失效，故整套删除。
        //    · IsSwipeNavigationEnabled：触控板横向轻扫会「后退」到上一页 ——
        //      在单页应用里等于把当前页状态全丢掉，必须禁。
        settings.IsZoomControlEnabled = false;
        settings.AreDefaultContextMenusEnabled = true;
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
    /// <param name="sender">事件源。</param>
    /// <param name="e">权限请求参数；放行时置 <c>Handled=true</c> 并设 <c>Allow</c>。</param>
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
    /// <param name="sender">事件源（本窗口）。</param>
    /// <param name="e">键盘事件参数；命中时置 <c>Handled=true</c>。</param>
    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (TryHandleDevToolsKey(key, Keyboard.Modifiers))
        {
            e.Handled = true;
        }
    }

    /// <summary>
    /// WebView2 控件级按键入口（焦点在网页内容里时的兜底）。
    /// </summary>
    /// <param name="sender">事件源（WebView2 控件）。</param>
    /// <param name="e">键盘事件参数；命中时置 <c>Handled=true</c>。</param>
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
    /// <param name="key">已消解 Alt 组合后的实际按键。</param>
    /// <param name="modifiers">当前修饰键状态。</param>
    /// <returns>命中（并已打开开发者工具）时为 <see langword="true"/>。</returns>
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

    /// <summary>
    /// 开发者工具当前是否可用（WebView2 已就绪且设置允许）。
    /// </summary>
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
    /// 处理前端发来的「打开开发者工具」请求（F11 / F12 / Ctrl+Shift+I 入口）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 只负责开窗口，**不改选中态**：快捷键的语义是「打开面板」，顺手改掉用户
    /// 正在看的节点会让断点/改动失去参照。
    /// </para>
    /// <para>
    /// 「定位到某个元素」不在这里做 —— 由 WebView2 原生右键菜单的「检查」完成，
    /// 那是浏览器自带的完整链路，宿主不需要、也无法插手。
    /// </para>
    /// <para>
    /// 早期版本这里还接过右键菜单的坐标，并为此实现了「附着 DevTools 前端目标 +
    /// 在其上下文里调 <c>nodeForLocation</c> + <c>Revealer.reveal</c>」一整套
    /// （约 250 行，依赖 DevTools 内部模块路径，Edge 升级即可能失效）。
    /// 2026-11-01 决定交回原生菜单后全部删除。
    /// </para>
    /// </remarks>
    /// <param name="message">前端消息（当前实现不使用其载荷）。</param>
    private void HandleDevToolsRequest(HostMessage message)
    {
        OpenDevTools();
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
    /// <param name="core">要注册宿主对象的 CoreWebView2 实例。</param>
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

    // 导航

    /// <summary>
    /// 首次导航结束：成功则揭开内容并收尾骨架屏，失败则切到兜底错误面板。
    /// </summary>
    /// <param name="sender">事件源。</param>
    /// <param name="e">导航结果参数（含 <c>IsSuccess</c> 与 <c>WebErrorStatus</c>）。</param>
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

            // 内容已可交互：通知启动加载动画收尾（见 StartupSplash）。
            // 🔴 揭幕的**主信号**是前端首屏渲染完成（main.ts 的 setFrontendReady，
            //    ShellBridge.FrontendReady）；这里只作延迟兜底：NavigationCompleted 时
            //    首屏页面组件往往还在懒加载，立即揭幕就是「侧栏有了、内容区空白」。
            //    正常情况下先到的前端信号早已揭幕，此定时器仅在前端信号缺失时兜底
            //    （如前端报错未走到 main.ts 的上报逻辑）。
            var readyFallback = new DispatcherTimer(
                TimeSpan.FromMilliseconds(800),
                DispatcherPriority.Background,
                (sender, _) =>
                {
                    ((DispatcherTimer)sender!).Stop();
                    // 正常路径前端信号先到（实测 <导航完成 + 400ms），这里只在前端
                    // 信号缺失时才实际兜底；已揭幕则静默（别在日志里留误导性超时记录）
                    if (_contentReadyRaised)
                    {
                        return;
                    }

                    StartupDiagnostics.Write("[启动] 揭幕走导航完成兜底（前端首屏信号未先到）");
                    RaiseContentReady();
                },
                Dispatcher);
            readyFallback.Start();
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

    // 消息通道（前端 → 宿主）

    /// <summary>
    /// 前端消息分发：按消息名路由到主题 / 路由 / 拖拽路径 / 开发者工具 / 刷新。
    /// </summary>
    /// <param name="sender">事件源。</param>
    /// <param name="message">前端消息（含 <c>Name</c>、载荷与拖入的文件路径）。</param>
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
    /// <param name="message">前端消息，载荷含主题名 <c>theme</c>。</param>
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

            // 灵动岛配色跟随主窗口主题（岛窗口订阅 SceneInvalidated 自行重渲染）
            Yuandl.Services.Desktop.DynamicIsland.DynamicIslandManager.Current.SetTheme(theme);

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
    /// <param name="theme">主题名（前端下发的标识）。</param>
    /// <returns>该主题下的内容区底色；未知主题回退暗色 <c>#141517</c>。</returns>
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
    /// <param name="message">前端消息，载荷含路径 <c>path</c>。</param>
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
    /// <param name="message">前端消息，含 <c>requestId</c> 与拖入的文件路径集合。</param>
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

    /// <summary>
    /// WebView2 进程异常退出：切到兜底错误面板，浏览器进程崩溃时额外露出「安装/修复运行时」按钮。
    /// </summary>
    /// <param name="sender">事件源。</param>
    /// <param name="e">进程失败参数（失败类型与原因）。</param>
    private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        ShowError(
            NativeShellText.Current.ErrorBrowserTitle,
            NativeShellText.Current.ErrorBrowserDetail
                .Replace("{kind}", e.ProcessFailedKind.ToString())
                .Replace("{reason}", e.Reason.ToString()),
            showRuntimeButton: e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited);
    }

    // 桥接状态

    /// <summary>
    /// 收到前端 ping：把状态栏切到「已连接」并显示当前时间。
    /// </summary>
    /// <param name="sender">事件源。</param>
    /// <param name="message">前端附带的文本（当前未使用）。</param>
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

    // 兜底 UI

    /// <summary>
    /// 兜底页「重试」按钮：收起错误面板、复位到骨架屏，再跑一次初始化。
    /// </summary>
    /// <param name="sender">事件源（重试按钮）。</param>
    /// <param name="e">路由事件参数。</param>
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

    /// <summary>
    /// 兜底页「打开运行时下载页」按钮：用系统默认浏览器打开 WebView2 运行时页面。
    /// </summary>
    /// <param name="sender">事件源（按钮）。</param>
    /// <param name="e">路由事件参数。</param>
    private void OnOpenRuntimePageClick(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = "https://developer.microsoft.com/microsoft-edge/webview2/",
            UseShellExecute = true,
        });
    }

    /// <summary>
    /// 显示兜底错误面板：停骨架屏、放回原生标题栏，并把启动动画一并收尾。
    /// </summary>
    /// <param name="title">错误标题（前端词条文案）。</param>
    /// <param name="detail">错误详情（技术细节或诊断文本）。</param>
    /// <param name="showRuntimeButton">是否露出「安装/修复 WebView2 运行时」按钮。</param>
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

    /// <summary>
    /// 生成用户可读的错误文案：文件缺失只给 Message，其余附上异常类型名。
    /// </summary>
    /// <param name="ex">初始化过程中抛出的异常。</param>
    /// <returns>可直接显示的两行文本。</returns>
    private static string BuildFriendlyMessage(Exception ex)
        => ex is FileNotFoundException ? ex.Message : $"{ex.Message}\n\n{ex.GetType().Name}";

    /// <summary>
    /// 判断异常是否由「未安装 WebView2 运行时」引起（含内层异常）。
    /// </summary>
    /// <param name="ex">待判定的异常。</param>
    /// <returns>属于运行时缺失时为 <see langword="true"/>。</returns>
    private static bool IsWebView2RuntimeMissing(Exception ex)
        => ex is WebView2RuntimeNotFoundException
           || ex.InnerException is WebView2RuntimeNotFoundException;

    // 骨架屏动画

    /// <summary>
    /// 启动骨架屏左右两列的脉动动画。
    /// </summary>
    private void StartSkeletonPulse()
    {
        // 左右两列同时脉动（各自一份实例：Timeline 被 BeginAnimation 应用后即冻结，不能复用同一对象）
        SkeletonPulse.BeginAnimation(OpacityProperty, CreateSkeletonPulse());
        SkeletonSidebarPulse.BeginAnimation(OpacityProperty, CreateSkeletonPulse());
    }

    /// <summary>
    /// 停止骨架屏脉动（保留当前不透明度）。
    /// </summary>
    private void StopSkeletonPulse()
    {
        SkeletonPulse.BeginAnimation(OpacityProperty, null);
        SkeletonSidebarPulse.BeginAnimation(OpacityProperty, null);
    }

    /// <summary>
    /// 构造一份骨架屏脉动动画（0.45→0.9，900ms 往复，无限循环）。
    /// </summary>
    /// <returns>新的动画实例；每次调用都要新建，应用后即冻结不可复用。</returns>
    private static DoubleAnimation CreateSkeletonPulse() => new()
    {
        From = 0.45,
        To = 0.9,
        Duration = TimeSpan.FromMilliseconds(900),
        AutoReverse = true,
        RepeatBehavior = RepeatBehavior.Forever,
    };

    /// <summary>
    /// 窗口关闭：停边缘缩放、解绑消息通道与窗口钩子，并显式释放 WebView2。
    /// </summary>
    /// <param name="e">事件参数。</param>
    protected override void OnClosed(EventArgs e)
    {
        // 停止边缘缩放控制器（轮询计时器）
        _edgeResize?.Dispose();
        _edgeResize = null;

        // 解绑消息通道，避免窗口关闭后 WebView2 仍在回调
        _eventHub.Detach();

        // 静态事件不解绑会让已关闭的窗口被事件源长期持有
        NativeShellText.Changed -= OnNativeShellTextChanged;

        _hwndSource?.RemoveHook(OnWindowMessage);
        _hwndSource = null;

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
    /// <param name="baseUri">SPA 入口地址（形如 <c>https://app.yuandl/index.html#/</c>）。</param>
    /// <param name="route">初始路由；<c>null</c>、空串或 <c>/</c> 时用入口地址本身。</param>
    /// <returns>拼接后的完整入口 URI。</returns>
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
