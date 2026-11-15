// 【模块】Yuandl.Services.Desktop/Views/DynamicIslandWindow.xaml.cs
// 【前端入口】WebView2 加载 island.html（Yuandl.Web/src/island/，独立多页入口）
// 【性质】灵动岛窗口壳：无边框、不进 Alt+Tab、不抢激活、四档吸附、几何跳变（动画在页面 CSS）、圆角
// 【数据】DynamicIslandManager 供给（SceneInvalidated 驱动），全量状态 JSON 推给前端渲染

using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Yuandl.Platform.Interop;
using Yuandl.Services.Desktop.DynamicIsland;

namespace Yuandl.Services.Desktop.Views;

/// <summary>
/// 灵动岛窗口（XAML 壳 + WebView2 前端内容）。
/// </summary>
/// <remarks>
/// <para>
/// <b>形态</b>：屏幕顶部居中的一枚小胶囊（默认），悬停即展开成场景卡片、离开收起；
/// 吸附位置可在 上/下/左/右 四档间切换 —— 锚点边固定，展开只朝屏幕内侧生长。
/// </para>
/// <para>
/// 🔴 <b>动画分工</b>：窗口几何只做「一次跳变」（收起 ↔ 展开矩形），440ms 的生长/收缩
/// 动画全部由页面 CSS transition 承担 —— 逐帧改窗口尺寸会让 WebView2 页面视口异步
/// 滞后（忽大忽小抖动）。窗口背景与页面背景都是透明的，卡片外区域透出桌面，
/// 因此页面卡片生长时看起来就是窗口在生长。
/// </para>
/// <para>
/// 🔴 <b>壳与内容分工</b>：本窗口只管窗口几何（吸附位置、尺寸动画、置顶、圆角裁剪、
/// 不抢焦点），全部场景 UI（音乐/番茄钟/录制/剪贴板/取色/亮度/状态/设置/搜索 +
/// 底部快捷导航）由内嵌 WebView2 里的前端页面渲染。C# 侧每次变化把全量状态
/// JSON（<c>island.state</c>）推给页面；页面上的点击以 <c>island.cmd</c> 消息发回。
/// </para>
/// <para>
/// 🔴 <b>AllowsTransparency 必须为 False</b>：WebView2 是独立 HWND（windowed hosting），
/// 在 WPF 分层窗口里无法渲染。圆角用 <c>SetWindowRgn</c> 圆角矩形区域裁剪
/// （DWM 系统圆角与 WebView2 组合会让合成器冻结，实测弃用；region 边缘无抗锯齿）。
/// </para>
/// <para>
/// 🔴 <b>悬停检测用轮询</b>：WebView2 子窗口吃掉鼠标消息，WPF 的 MouseEnter/MouseLeave
/// 在内容区上不可靠，改为 100ms 轮询光标是否落在窗口矩形内。
/// </para>
/// <para>
/// 🔴 <b>置顶但不抢焦点</b>：显示用 <c>SetWindowPos(HWND_TOPMOST, SWP_NOACTIVATE)</c>，
/// 窗口样式带 <c>WS_EX_NOACTIVATE</c>；只有快速搜索需要键盘输入时才程序化激活
/// （前端点搜索框时发 <c>activate</c> 命令）。
/// </para>
/// </remarks>
public partial class DynamicIslandWindow : Window
{
    /// <summary>
    /// 收起态尺寸（DIP）—— 与原型 SCENES.compactW/compactH 一致。
    /// </summary>
    private const double CompactWidth = 186;

    /// <summary>
    /// 收起态高度（DIP）。
    /// </summary>
    private const double CompactHeight = 38;

    /// <summary>
    /// 常规展开态尺寸（DIP）—— 比原型 openH 多 8px 余量，防 WebView2 视口取整后裁掉底部导航。
    /// </summary>
    private const double ExpandedWidth = 470;

    /// <summary>
    /// 常规展开态高度（DIP）。
    /// </summary>
    private const double ExpandedHeight = 186;

    /// <summary>
    /// 快速搜索场景的展开尺寸（DIP）—— 搜索框 + 结果行需要更高的卡片。
    /// </summary>
    private const double SearchWidth = 524;

    /// <summary>
    /// 快速搜索场景的展开高度（DIP）。
    /// </summary>
    private const double SearchHeight = 252;

    /// <summary>
    /// 左右吸附的收起态宽度（DIP）—— 竖排胶囊（2026-11-15 用户定：左右吸附要竖着靠）。
    /// </summary>
    private const double VerticalCompactWidth = 46;

    /// <summary>
    /// 左右吸附的收起态高度（DIP）。
    /// </summary>
    private const double VerticalCompactHeight = 186;

    /// <summary>
    /// 左右吸附的展开态宽度（DIP）—— 竖排面板，宽度收窄、内容改纵向堆叠。
    /// </summary>
    private const double VerticalExpandedWidth = 264;

    /// <summary>
    /// 左右吸附的展开态高度（DIP）。
    /// </summary>
    private const double VerticalExpandedHeight = 470;

    /// <summary>
    /// 顶部/左右吸附的屏幕边缘留白（DIP）。
    /// </summary>
    private const double ScreenMargin = 14;

    /// <summary>
    /// 底部吸附时距工作区底边（任务栏上方）的留白（DIP）。
    /// </summary>
    private const double BottomMargin = 60;

    /// <summary>
    /// 收起态圆角半径（DIP）。
    /// </summary>
    private const double CompactRadius = 9;

    /// <summary>
    /// 展开态圆角半径（DIP）—— 与前端 CSS border-radius 对齐（可见圆角由窗口决定）。
    /// </summary>
    private const double ExpandedRadius = 9;

    /// <summary>
    /// 悬停轮询间隔。
    /// </summary>
    private static readonly TimeSpan HoverPollInterval = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// 鼠标离开后的收起缓冲 —— 快速滑过不闪卡。
    /// </summary>
    private static readonly TimeSpan CollapseDelay = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// 系统状态采样间隔（CPU/内存/网络）。
    /// </summary>
    private static readonly TimeSpan StatusSampleInterval = TimeSpan.FromSeconds(2);

    /// <summary>
    /// CPU 占用计算的内核时间差（<c>GetSystemTimes</c> 方案，免 PerformanceCounter 包）。
    /// </summary>
    private (long Idle, long Total) _lastCpuTimes;

    /// <summary>
    /// 网络速率计算的接口字节差（所有非回环 IPv4 接口求和）。
    /// </summary>
    private (long Bytes, DateTime At) _lastNet;

    /// <summary>
    /// 归属的管理器（数据源与动作出口）。
    /// </summary>
    private readonly DynamicIslandManager _manager;

    /// <summary>
    /// 当前吸附位置。
    /// </summary>
    private string _anchor = IslandAnchor.Top;

    /// <summary>
    /// 当前是否展开。
    /// </summary>
    private bool _expanded;

    /// <summary>
    /// 当前渲染的场景名（用于"场景没变就不重摆尺寸"的短路）。
    /// </summary>
    private string _renderedScene = string.Empty;

    /// <summary>
    /// 当前窗口圆角半径（DIP，region 回退裁剪用；Win11 走 DWM 圆角时仅作记录）。
    /// </summary>
    private double _currentRadius = CompactRadius;

    /// <summary>
    /// 前端搜索框正持有键盘焦点（true 时鼠标离开也不收起，避免打字中断）。
    /// </summary>
    private bool _keyboardHold;

    /// <summary>
    /// WebView2 是否已完成首屏导航（完成后才接受状态推送）。
    /// </summary>
    private bool _webReady;

    /// <summary>
    /// 收起缓冲计时器（鼠标离开后延迟收起）。
    /// </summary>
    private DispatcherTimer? _collapseTimer;

    /// <summary>
    /// 悬停轮询计时器。
    /// </summary>
    private DispatcherTimer? _hoverTimer;

    /// <summary>
    /// 系统状态采样计时器（状态场景可见时运行）。
    /// </summary>
    private DispatcherTimer? _statusTimer;

    /// <summary>
    /// 是否允许真正关闭（仅退出流程置真）。
    /// </summary>
    private bool _allowClose;

    /// <summary>
    /// 创建岛窗口。
    /// </summary>
    /// <param name="manager">归属的管理器。</param>
    internal DynamicIslandWindow(DynamicIslandManager manager)
    {
        _manager = manager;
        _anchor = IslandAnchor.Normalize(manager.Anchor);

        InitializeComponent();

        // 初始收起态：一次摆放到位
        _expanded = false;
        _currentRadius = CompactRadius;
        ApplyWindowGeometry(ComputeRect(false));
        ApplyRegion(CompactRadius);

        Loaded += OnIslandLoaded;
        Closing += OnIslandClosing;
        SizeChanged += OnIslandSizeChanged;
        IsVisibleChanged += OnIslandVisibilityChanged;

        _manager.SceneInvalidated += OnSceneInvalidated;
        _manager.BrightnessChanged += OnManagerBrightnessChanged;
    }

    /// <summary>
    /// 句柄创建完成：排除 Alt+Tab、注册剪贴板观察、应用 NOACTIVATE。
    /// </summary>
    /// <param name="e">事件参数（未使用）。</param>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        IntPtr handle = new WindowInteropHelper(this).Handle;
        long style = NativeMethods.GetWindowLongPtr(handle, NativeMethods.GwlExStyle).ToInt64();
        long updated = style | NativeMethods.WsExToolWindow | NativeMethods.WsExNoActivate;
        if (updated != style)
        {
            NativeMethods.SetWindowLongPtr(handle, NativeMethods.GwlExStyle, new IntPtr(updated));
        }

        _ = NativeMethods.AddClipboardFormatListener(handle);
        HwndSource.FromHwnd(handle)?.AddHook(WndProc);
    }

    /// <summary>
    /// 窗口消息：剪贴板内容变化 → 推给管理器（瞬态展示）。
    /// </summary>
    /// <param name="hwnd">窗口句柄。</param>
    /// <param name="msg">消息码。</param>
    /// <param name="wParam">wParam。</param>
    /// <param name="lParam">lParam。</param>
    /// <param name="handled">是否已处理。</param>
    /// <returns>处理结果。</returns>
    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != NativeMethods.WmClipboardUpdate)
        {
            return IntPtr.Zero;
        }

        handled = true;

        // 剪贴板可能正被其它进程锁着：延迟一拍再读，读取失败下次变化还有机会
        Dispatcher.BeginInvoke(DispatcherPriority.Background, ReadClipboardAndPush);
        return IntPtr.Zero;
    }

    /// <summary>
    /// 读取剪贴板文本并推送给管理器。
    /// </summary>
    private void ReadClipboardAndPush()
    {
        try
        {
            if (!Clipboard.ContainsText())
            {
                return;
            }

            string text = Clipboard.GetText().Trim();
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            bool isUrl = text.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || text.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                || text.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase);
            string type = isUrl ? "链接" : "文本";
            string meta = $"{text.Length} 字符 · 刚刚";

            _manager.ShowClipboard(new IslandClipboardInfo(type, text, meta));
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[灵动岛] 读取剪贴板失败（已忽略）：{ex.Message}");
        }
    }

    /// <summary>
    /// 窗口加载完成：置顶（不激活）、初始化内嵌 WebView2、启动悬停轮询与 CPU 基准采样。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private async void OnIslandLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnIslandLoaded;

        BringToTopNoActivate();
        PrimeCpuSample();
        StartHoverPolling();
        _ = InitBrowserAsync();
    }

    /// <summary>
    /// 初始化内嵌 WebView2：环境来自宿主注入（共享浏览器进程），导航到前端灵动岛页面。
    /// </summary>
    private async Task InitBrowserAsync()
    {
        try
        {
            if (_manager.WebViewEnvironmentFactory is null)
            {
                AppLog.Warn("[灵动岛] 未注入 WebView2 环境工厂，内容区保持空白");
                return;
            }

            Microsoft.Web.WebView2.Core.CoreWebView2Environment env =
                await _manager.WebViewEnvironmentFactory().ConfigureAwait(true);
            await IslandBrowser.EnsureCoreWebView2Async(env).ConfigureAwait(true);

            Microsoft.Web.WebView2.Core.CoreWebView2 core = IslandBrowser.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.IsStatusBarEnabled = false;

            // 🔴 浏览器底色必须透明：展开/收起动画期间卡片外区域是页面透明区，白底会把
            //    「卡片生长」变成「白色矩形闪烁」（暗色主题下尤其刺眼）。透明后透出的是
            //    窗口 Background 画刷（随主题切换成卡面同色，见 ApplyThemeBackground）。
            IslandBrowser.DefaultBackgroundColor = System.Drawing.Color.Transparent;

            core.WebMessageReceived += OnWebMessageReceived;
            core.NavigationCompleted += OnBrowserNavigationCompleted;

            if (_manager.IslandEntryResolver is null)
            {
                AppLog.Warn("[灵动岛] 未注入入口地址解析器，WebView2 停留在空白页");
                return;
            }

            string entryUri = await _manager.IslandEntryResolver(core).ConfigureAwait(true);
            IslandBrowser.Source = new Uri(entryUri);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[灵动岛] WebView2 初始化失败（内容区空白，壳层仍可用）：{ex.Message}");
        }
    }

    /// <summary>
    /// 前端页面首屏导航完成：标记就绪并立刻推一次全量状态。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void OnBrowserNavigationCompleted(object? sender, Microsoft.Web.WebView2.Core.CoreWebView2NavigationCompletedEventArgs e)
    {
        _webReady = true;
        SyncLayout();
    }

    /// <summary>
    /// 前端命令入口（<c>island.cmd</c>）：导航切场景 / 媒体控制 / 亮度 / 锚点 / 搜索打开等。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">消息参数（payload 为前端 <c>postMessage</c> 的 JSON）。</param>
    private void OnWebMessageReceived(object? sender, Microsoft.Web.WebView2.Core.CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(e.WebMessageAsJson);
            JsonElement root = doc.RootElement;
            if (root.TryGetProperty("name", out JsonElement nameEl) && nameEl.GetString() != "island.cmd")
            {
                return;
            }

            string action = root.TryGetProperty("action", out JsonElement actionEl) ? actionEl.GetString() ?? string.Empty : string.Empty;
            JsonElement value = root.TryGetProperty("value", out JsonElement valueEl) ? valueEl : default;

            switch (action)
            {
                case "nav":
                    SelectScene(value.GetString() ?? IslandScene.Music);
                    break;
                case "music":
                    _manager.RequestAction($"music:{value.GetString()}");
                    break;
                case "pomodoro":
                    _manager.RequestAction($"pomodoro:{value.GetString()}");
                    break;
                case "recordStop":
                    _manager.RequestAction("record:stop");
                    break;
                case "recordStart":
                    _manager.RequestAction("record:start");
                    break;
                case "pickColor":
                    _manager.RequestAction("pickColor");
                    break;
                case "startCut":
                    _manager.RequestAction("cut:start");
                    break;
                case "taskAction":
                    _manager.RequestAction($"task:{value.GetString()}");
                    break;
                case "openTool":
                    _manager.RequestAction("openTool", value.GetString() ?? string.Empty);
                    break;
                case "brightness":
                    _manager.SetBrightness(value.GetDouble());
                    break;
                case "anchor":
                    _manager.SetAnchor(value.GetString());
                    break;
                case "copyColor":
                    CopyColorToClipboard(value.GetString() ?? string.Empty);
                    break;
                case "collapse":
                    _collapseTimer?.Stop();
                    _collapseTimer = null;
                    Collapse();
                    break;
                case "activate":
                    Activate(); // 快速搜索需要键盘输入：程序化抢焦点（NOACTIVATE 的唯一例外）
                    break;
                case "hold":
                    _keyboardHold = value.ValueKind == JsonValueKind.True;
                    break;
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[灵动岛] 处理前端命令失败（已忽略）：{ex.Message}");
        }
    }

    /// <summary>
    /// 把取色场景的 HEX 复制进系统剪贴板。
    /// </summary>
    /// <param name="hexText">形如 <c>#2E6BE6</c> 的色值；空串忽略。</param>
    private void CopyColorToClipboard(string hexText)
    {
        if (string.IsNullOrEmpty(hexText))
        {
            return;
        }

        try
        {
            Clipboard.SetText(hexText);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[灵动岛] 复制颜色失败（已忽略）：{ex.Message}");
        }
    }

    /// <summary>
    /// 启动悬停轮询（WebView2 子 HWND 吃掉鼠标消息，WPF MouseEnter/MouseLeave 不可靠）。
    /// </summary>
    private void StartHoverPolling()
    {
        // 🔴 已存在但被 Stop 停掉的计时器不会自己复活（DispatcherTimer 只有 Start/Stop）：
        //    隐藏后重新显示时若只判空就会永远不再轮询 —— 岛再也展不开（2026-11-15 用户实测：
        //    点完录制/截图后鼠标移入无反应）。所以判的是"是否在跑"，不是在不在。
        if (_hoverTimer is { IsEnabled: true })
        {
            return;
        }

        if (_hoverTimer is null)
        {
            _hoverTimer = new DispatcherTimer(HoverPollInterval, DispatcherPriority.Background, OnHoverPollTick, Dispatcher);
        }

        _hoverTimer.Start();
    }

    /// <summary>
    /// 悬停轮询到点：光标进入窗口 → 请求展开；离开 → 走收起缓冲。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void OnHoverPollTick(object? sender, EventArgs e)
    {
        if (!IsVisible)
        {
            return;
        }

        if (IsCursorInsideWindow())
        {
            RequestExpand();
        }
        else
        {
            OnPointerLeft();
        }
    }

    /// <summary>
    /// 光标是否在窗口矩形内（物理像素比较）。
    /// </summary>
    /// <returns>在窗口内返回 <see langword="true"/>。</returns>
    private bool IsCursorInsideWindow()
    {
        IntPtr handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        if (!NativeMethods.GetCursorPos(out POINT pt))
        {
            return false;
        }

        if (!NativeMethods.GetWindowRect(handle, out RECT rect))
        {
            return false;
        }

        return pt.X >= rect.Left && pt.X < rect.Right && pt.Y >= rect.Top && pt.Y < rect.Bottom;
    }

    /// <summary>
    /// 收起缓冲到点：鼠标确实离开了，收起。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void OnCollapseTimerTick(object? sender, EventArgs e)
    {
        _collapseTimer?.Stop();
        _collapseTimer = null;

        // 搜索框正持有键盘焦点时不能收 —— 否则用户没法打字
        if (_keyboardHold)
        {
            return;
        }

        Collapse();
    }

    /// <summary>
    /// 鼠标离开窗口：启动一次 200ms 收起缓冲（重新进入会在 <see cref="RequestExpand"/> 里取消）。
    /// </summary>
    /// <remarks>
    /// 🔴 倒计时只启动一次、不随轮询重启：轮询每 100ms 都会进这里，若每次都
    /// <c>Stop()+Start()</c> 重置，200ms 永远走不完，收起会随机延迟触发。
    /// </remarks>
    private void OnPointerLeft()
    {
        if (!_expanded || _keyboardHold)
        {
            return;
        }

        if (_collapseTimer is null)
        {
            _collapseTimer = new DispatcherTimer(CollapseDelay, DispatcherPriority.Background, OnCollapseTimerTick, Dispatcher);
            _collapseTimer.Start();
        }
    }

    /// <summary>
    /// 请求展开（轮询发现光标进入）。
    /// </summary>
    private void RequestExpand()
    {
        _collapseTimer?.Stop();
        _collapseTimer = null;

        if (!_expanded)
        {
            Expand();
        }
    }

    /// <summary>
    /// 用户点快捷导航：切场景并保持展开。
    /// </summary>
    /// <param name="scene">目标场景名。</param>
    private void SelectScene(string scene)
    {
        _manager.SelectScene(scene);
        _collapseTimer?.Stop();
        _collapseTimer = null;

        if (!_expanded)
        {
            Expand();
        }
    }

    /// <summary>
    /// 展开：先把目标布局推给前端（按锚点边就位），再动画生长。
    /// </summary>
    private void Expand()
    {
        _expanded = true;
        _renderedScene = string.Empty; // 展开目标尺寸可能随场景变化（如搜索）
        SyncLayout();
    }

    /// <summary>
    /// 收起：回到胶囊。
    /// </summary>
    private void Collapse()
    {
        _expanded = false;
        _keyboardHold = false;
        _renderedScene = string.Empty;
        SyncLayout();
    }

    /// <summary>
    /// 同步布局与前端状态：窗口矩形一次跳变到目标（生长动画由页面 CSS 过渡承担），并推送全量状态。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>窗口几何只跳变、不做逐帧动画</b>：逐帧改窗口尺寸时 WebView2 的页面视口
    /// 异步跟随（滞后 1~2 帧），内容会忽大忽小 —— 这是「鼠标移入窗口抖动」的根因。
    /// 窗口一次到位后，页面里的卡片用 CSS transition 从旧尺寸平滑长到新尺寸，
    /// 卡片外区域透明，视觉上等效于窗口在生长。
    /// </remarks>
    private void SyncLayout()
    {
        string scene = _manager.ResolveScene();
        _renderedScene = scene;

        _currentRadius = _expanded ? ExpandedRadius : CompactRadius;
        ApplyWindowGeometry(ComputeRect(_expanded));
        ApplyRegion(_currentRadius);
        ApplyThemeBackground();
        AppLog.Debug(
            $"[灵动岛] SyncLayout expanded={_expanded} scene={scene} geom={ActualWidth:0.#}x{ActualHeight:0.#} web={IslandBrowser.ActualWidth:0.#}x{IslandBrowser.ActualHeight:0.#}");

        EnsureStatusTimer(scene);
        PushState();
    }

    /// <summary>
    /// 窗口底色跟随主题卡面（暗色主题下不再挂白底；与前端 CSS 卡面同值）。
    /// </summary>
    /// <remarks>
    /// 🔴 窗口 Background 只在**页面透明区**（卡片生长动画期间卡外区域）可见 ——
    /// WebView2 底色已设透明（见 <c>InitBrowserAsync</c>），透出的就是这把画刷。
    /// 卡面色改版时这里必须同步。
    /// </remarks>
    private void ApplyThemeBackground()
    {
        // 与 island.scss 的 --island-bg 保持一致（alpha F9 ≈ 97.6% 不透明）
        System.Windows.Media.Color color = _manager.IsDarkTheme
            ? System.Windows.Media.Color.FromArgb(0xF9, 0x1E, 0x20, 0x26)
            : System.Windows.Media.Color.FromArgb(0xF9, 0xFF, 0xFF, 0xFF);

        if (Background is System.Windows.Media.SolidColorBrush brush
            && brush.Color == color)
        {
            return;
        }

        Background = new System.Windows.Media.SolidColorBrush(color);
    }

    /// <summary>
    /// 按吸附位置与开合状态计算目标矩形（锚点边固定）。
    /// </summary>
    /// <remarks>
    /// 🔴 左/右吸附用**竖排尺寸**（宽&lt;高）：收起是竖胶囊、展开是竖面板 —— 与上/下的
    /// 横排（宽&gt;高）镜像对称，前端按 <c>anchor</c> 自行切换布局方向。
    /// </remarks>
    /// <param name="expanded">是否展开态。</param>
    /// <returns>屏幕坐标（DIP）矩形。</returns>
    private Rect ComputeRect(bool expanded)
    {
        bool vertical = _anchor is IslandAnchor.Left or IslandAnchor.Right;
        double width;
        double height;
        if (vertical)
        {
            width = expanded ? VerticalExpandedWidth : VerticalCompactWidth;
            height = expanded ? VerticalExpandedHeight : VerticalCompactHeight;
        }
        else
        {
            width = expanded ? ExpandedWidth : CompactWidth;
            height = expanded ? ExpandedHeight : CompactHeight;
            if (expanded && _renderedScene == IslandScene.Search)
            {
                width = SearchWidth;
                height = SearchHeight;
            }
        }

        Rect wa = SystemParameters.WorkArea;

        return _anchor switch
        {
            IslandAnchor.Bottom => new Rect(
                wa.Left + (wa.Width - width) / 2,
                wa.Bottom - BottomMargin - height,
                width,
                height),
            IslandAnchor.Left => new Rect(
                wa.Left + ScreenMargin,
                wa.Top + (wa.Height - height) / 2,
                width,
                height),
            IslandAnchor.Right => new Rect(
                wa.Right - ScreenMargin - width,
                wa.Top + (wa.Height - height) / 2,
                width,
                height),
            // 顶部：垂直方向锚在上边、向下生长
            _ => new Rect(
                wa.Left + (wa.Width - width) / 2,
                wa.Top + ScreenMargin,
                width,
                height),
        };
    }

    /// <summary>
    /// 窗口矩形一次跳变到位（赋 WPF 四属性：位置/尺寸/布局/WebView2 视口同步更新）。
    /// </summary>
    /// <remarks>
    /// 🔴 必须走 WPF 属性赋值而不能裸调 <c>SetWindowPos</c>：后者不会触发 WPF 布局与
    /// WebView2 的 bounds 通知，页面视口会滞留在旧尺寸（内容被裁成左上角一块）。
    /// 🔴 DWM 圆角偏好在 resize 期间必须先移除再恢复 —— 偏好保持下 resize 会让
    /// Chrome 合成器停止提交新帧（页面上屏冻结）。
    /// </remarks>
    /// <param name="rect">目标矩形（DIP，屏幕坐标）。</param>
    private void ApplyWindowGeometry(Rect rect)
    {
        if (Math.Abs(Left - rect.Left) < 0.01
            && Math.Abs(Top - rect.Top) < 0.01
            && Math.Abs(Width - rect.Width) < 0.01
            && Math.Abs(Height - rect.Height) < 0.01)
        {
            return;
        }

        Left = rect.Left;
        Top = rect.Top;
        Width = rect.Width;
        Height = rect.Height;
    }

    /// <summary>
    /// 用圆角矩形区域裁剪窗口形状。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>不能用 DWM 系统圆角（DWMWA_WINDOW_CORNER_PREFERENCE）替代</b>：它与 WebView2
    /// 组合会让 Chrome 合成器停止提交新帧（页面 DOM 正确、屏幕停在旧帧，立即/移除后恢复/
    /// 延迟恢复均复现），是实测结论。region 边缘无抗锯齿是 HWND 托管形态的既定取舍，
    /// 半径取 9px（与前端 CSS 对齐）以弱化锯齿感。
    /// 🔴 region 是**物理像素**坐标，必须按窗口 DPI 换算；SetWindowRgn 成功后 region
    /// 所有权归系统，不需要（也不应该）DeleteObject。
    /// </remarks>
    /// <param name="radiusDip">圆角半径（DIP）。</param>
    private void ApplyRegion(double radiusDip)
    {
        IntPtr handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        double scale = GetDeviceScale();

        int width = Math.Max(1, (int)Math.Ceiling(ActualWidth * scale));
        int height = Math.Max(1, (int)Math.Ceiling(ActualHeight * scale));
        int diameter = Math.Max(1, (int)Math.Round(radiusDip * 2 * scale));

        IntPtr region = CreateRoundRectRgn(0, 0, width + 1, height + 1, diameter, diameter);
        _ = SetWindowRgn(handle, region, true);
    }

    /// <summary>
    /// 当前窗口的 DPI 缩放比（DIP → 物理像素）。
    /// </summary>
    /// <returns>缩放比（96 DPI 下为 1.0）。</returns>
    private double GetDeviceScale() => PresentationSource.FromVisual(this) is HwndSource source
        ? source.CompositionTarget?.TransformToDevice.M11 ?? 1.0
        : 1.0;

    /// <summary>
    /// 窗口尺寸变化（如 DPI 变化）：region 回退时重新裁一次。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void OnIslandSizeChanged(object sender, SizeChangedEventArgs e) => ApplyRegion(_currentRadius);

    /// <summary>
    /// 把窗口提到最顶层且不抢激活。
    /// </summary>
    private void BringToTopNoActivate()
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
                NativeMethods.HwndTopmost,
                0, 0, 0, 0,
                NativeMethods.SwpNoMove | NativeMethods.SwpNoSize | NativeMethods.SwpNoActivate);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[灵动岛] 置顶失败（已忽略）：{ex.Message}");
        }
    }

    /// <summary>
    /// 场景数据变化（管理器广播）：重摆布局并推送状态。
    /// </summary>
    private void OnSceneInvalidated()
    {
        if (!IsLoaded)
        {
            return;
        }

        SyncLayout();
    }

    /// <summary>
    /// 亮度被外部（设置页）改变：刷新前端滑块。
    /// </summary>
    /// <param name="percent">最新亮度（0~100）。</param>
    private void OnManagerBrightnessChanged(double percent) => PushState();

    /// <summary>
    /// 切换吸附位置（设置页或岛内设置场景触发）。
    /// </summary>
    /// <param name="anchor">新锚点。</param>
    internal void ApplyAnchor(string anchor)
    {
        _anchor = IslandAnchor.Normalize(anchor);
        _renderedScene = string.Empty; // 强制重摆
        SyncLayout();
    }

    /// <summary>
    /// 隐藏岛（用户语义的"关闭"）。
    /// </summary>
    internal void HideIsland()
    {
        Collapse();
        Hide();
    }

    /// <summary>
    /// 真正关闭（退出流程）。
    /// </summary>
    internal void ForceClose()
    {
        _allowClose = true;
        Close();
    }

    /// <summary>
    /// 拦截关闭：用户语义只隐藏。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">取消参数。</param>
    private void OnIslandClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_allowClose)
        {
            return;
        }

        e.Cancel = true;
        HideIsland();
    }

    /// <summary>
    /// 可见性变化：重新可见时立刻对齐一次数据并置顶（不激活）；隐藏时停掉轮询与采样。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">可见性参数。</param>
    private void OnIslandVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible)
        {
            BringToTopNoActivate();
            _renderedScene = string.Empty;
            StartHoverPolling();
            SyncLayout();
            return;
        }

        // 🔴 隐藏时必须把这些都清干净：残留的收起倒计时会在下次显示时立刻把岛收掉，
        //    键盘焦点保持位不 reset 会让岛永远不收（隐藏期间搜索框早就不存在了）。
        _hoverTimer?.Stop();
        _collapseTimer?.Stop();
        _collapseTimer = null;
        _keyboardHold = false;
        _statusTimer?.Stop();
        _statusTimer = null;
    }

    /// <summary>
    /// 把当前全量状态（场景/开合/锚点/亮度/各场景数据/工具索引）推给前端页面。
    /// </summary>
    /// <remarks>
    /// 页面未就绪时跳过 —— 首屏导航完成后会主动拉一次全量，不会丢状态。
    /// </remarks>
    private void PushState()
    {
        if (!_webReady || IslandBrowser.CoreWebView2 is null)
        {
            return;
        }

        try
        {
            IslandStatusInfo s = _manager.Status;
            var state = new
            {
                scene = _renderedScene,
                expanded = _expanded,
                anchor = _anchor,
                theme = _manager.Theme,
                brightness = Math.Round(_manager.BrightnessPercent),
                tools = _manager.Tools.Select(t => new { name = t.Name, group = t.Group, route = t.Route }),
                music = _manager.Music,
                pomodoro = _manager.Pomodoro,
                record = _manager.Record,
                task = _manager.Task,
                clipboard = _manager.Clipboard,
                color = _manager.Color is null
                    ? null
                    : new { hex = _manager.Color.HexText, rgb = _manager.Color.RgbText },
                status = new
                {
                    cpu = Math.Round(s.CpuPercent, 1),
                    memPercent = Math.Round(s.MemPercent, 1),
                    memUsed = Math.Round(s.MemUsedGb, 1),
                    net = s.NetText,
                    netPercent = Math.Round(s.NetPercent, 1),
                },
            };

            IslandBrowser.CoreWebView2.PostWebMessageAsJson(
                JsonSerializer.Serialize(state, JsonOptions.CamelCase));
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[灵动岛] 推送状态失败（已忽略）：{ex.Message}");
        }
    }

    /// <summary>
    /// 确保状态采样计时器在跑（状态场景可见时）。
    /// </summary>
    /// <param name="scene">当前场景名。</param>
    private void EnsureStatusTimer(string scene)
    {
        if (scene != IslandScene.Status)
        {
            _statusTimer?.Stop();
            _statusTimer = null;
            return;
        }

        if (_statusTimer is not null)
        {
            return;
        }

        _statusTimer = new DispatcherTimer(StatusSampleInterval, DispatcherPriority.Background, OnStatusSampleTick, Dispatcher);
        _statusTimer.Start();
        SampleSystemStatus();
    }

    /// <summary>
    /// 状态采样到点：刷新管理器数据并推送。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void OnStatusSampleTick(object? sender, EventArgs e)
    {
        if (_renderedScene != IslandScene.Status || !IsVisible)
        {
            _statusTimer?.Stop();
            _statusTimer = null;
            return;
        }

        SampleSystemStatus();
        PushState();
    }

    /// <summary>
    /// 采样一次 CPU / 内存 / 网络。
    /// </summary>
    /// <remarks>
    /// 🔴 CPU 用 <c>GetSystemTimes</c> 差分（免 NuGet 包）；网络用
    /// <c>NetworkInterface</c> 字节计数差分 ÷ 间隔；内存用 <c>GlobalMemoryStatusEx</c>。
    /// </remarks>
    private void SampleSystemStatus()
    {
        // CPU：系统空闲时间 / 总时间差分
        GetSystemTimes(out long idle, out long kernel, out long user);
        long total = kernel + user;
        (long lastIdle, long lastTotal) = _lastCpuTimes;
        if (lastTotal > 0 && total > lastTotal)
        {
            double busy = 1.0 - (idle - lastIdle) / (double)(total - lastTotal);
            _manager.Status.CpuPercent = Math.Clamp(busy * 100, 0, 100);
        }

        _lastCpuTimes = (idle, total);

        // 内存
        MEMORYSTATUSEX mem = new() { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (GlobalMemoryStatusEx(ref mem))
        {
            double usedBytes = mem.ullTotalPhys - mem.ullAvailPhys;
            _manager.Status.MemUsedGb = usedBytes / (1024.0 * 1024 * 1024);
            _manager.Status.MemPercent = usedBytes / (double)mem.ullTotalPhys * 100;
        }

        // 网络：全部非回环接口字节数差分
        long bytes = 0;
        foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback || !nic.OperationalStatus.HasFlag(OperationalStatus.Up))
            {
                continue;
            }

            IPv4InterfaceStatistics stats = nic.GetIPv4Statistics();
            bytes += stats.BytesSent + stats.BytesReceived;
        }

        (long lastBytes, DateTime lastAt) = _lastNet;
        if (lastBytes > 0 && DateTime.Now > lastAt)
        {
            double seconds = (DateTime.Now - lastAt).TotalSeconds;
            double speed = Math.Max(0, bytes - lastBytes) / seconds;
            _manager.Status.NetText = speed >= 1024 * 1024
                ? $"{speed / (1024 * 1024):0.0} MB/s"
                : $"{speed / 1024:0} KB/s";

            // 负载条：1 Gbps 网卡满速 ≈ 125 MB/s 作归一化基准（尽力而为的观感刻度）
            _manager.Status.NetPercent = Math.Clamp(speed / (125 * 1024 * 1024) * 100, 0, 100);
        }

        _lastNet = (bytes, DateTime.Now);
    }

    /// <summary>
    /// 首帧 CPU 采样（差分基准）。
    /// </summary>
    private void PrimeCpuSample()
    {
        GetSystemTimes(out long idle, out long kernel, out long user);
        _lastCpuTimes = (idle, kernel + user);
    }

    /// <summary>
    /// <c>gdi32.CreateRoundRectRgn</c>：圆角矩形区域（物理像素，第四/五参数是圆角椭圆的宽高即直径）。
    /// </summary>
    /// <param name="left">左上角 X。</param>
    /// <param name="top">左上角 Y。</param>
    /// <param name="right">右下角 X（不含）。</param>
    /// <param name="bottom">右下角 Y（不含）。</param>
    /// <param name="ellipseWidth">圆角椭圆宽（直径）。</param>
    /// <param name="ellipseHeight">圆角椭圆高（直径）。</param>
    /// <returns>区域句柄（SetWindowRgn 后归系统所有）。</returns>
    [DllImport("gdi32.dll", SetLastError = false)]
    private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int ellipseWidth, int ellipseHeight);

    /// <summary>
    /// <c>user32.SetWindowRgn</c>：把窗口裁剪成给定区域（region 外不可见、点击穿透）。
    /// </summary>
    /// <param name="hWnd">窗口句柄。</param>
    /// <param name="region">区域句柄（成功后归系统所有）。</param>
    /// <param name="redraw">是否立即重绘。</param>
    /// <returns>成功返回非零。</returns>
    [DllImport("user32.dll", SetLastError = false)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowRgn(IntPtr hWnd, IntPtr region, bool redraw);

    /// <summary>
    /// <c>kernel32.GetSystemTimes</c>：系统空闲 / 内核 / 用户态时间（CPU 差分用）。
    /// </summary>
    /// <param name="idle">空闲时间（FILETIME，100ns 单位）。</param>
    /// <param name="kernel">内核时间（含空闲）。</param>
    /// <param name="user">用户态时间（FILETIME，100ns 单位）。</param>
    /// <returns>成功返回 <see langword="true"/>。</returns>
    [DllImport("kernel32.dll", SetLastError = false)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    /// <summary>
    /// <c>kernel32.GlobalMemoryStatusEx</c>：物理内存总量 / 可用量。
    /// </summary>
    /// <param name="buffer">结构体（调用方填 <c>dwLength</c>）。</param>
    /// <returns>成功返回 <see langword="true"/>。</returns>
    [DllImport("kernel32.dll", SetLastError = false)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);

    /// <summary>
    /// <c>MEMORYSTATUSEX</c> 结构（本窗口只用物理内存字段）。
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        /// <summary>结构体长度（字节）。</summary>
        public uint dwLength;

        /// <summary>内存负载 0~100。</summary>
        public uint dwMemoryLoad;

        /// <summary>物理内存总量（字节）。</summary>
        public ulong ullTotalPhys;

        /// <summary>可用物理内存（字节）。</summary>
        public ulong ullAvailPhys;

        /// <summary>页面文件总量（字节，未使用）。</summary>
        public ulong ullTotalPageFile;

        /// <summary>可用页面文件（字节，未使用）。</summary>
        public ulong ullAvailPageFile;

        /// <summary>虚拟内存总量（字节，未使用）。</summary>
        public ulong ullTotalVirtual;

        /// <summary>可用虚拟内存（字节，未使用）。</summary>
        public ulong ullAvailVirtual;

        /// <summary>可用扩展虚拟内存（字节，未使用）。</summary>
        public ulong ullAvailExtendedVirtual;
    }
}

/// <summary>
/// 灵动岛窗口的 JSON 序列化选项（前端契约统一 camelCase）。
/// </summary>
internal static class JsonOptions
{
    /// <summary>
    /// camelCase 序列化选项（单例复用，避免每次推送重建）。
    /// </summary>
    public static readonly JsonSerializerOptions CamelCase = new(JsonSerializerDefaults.Web);
}
