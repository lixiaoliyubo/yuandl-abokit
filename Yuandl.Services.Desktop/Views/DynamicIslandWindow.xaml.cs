// 【模块】Yuandl.Services.Desktop/Views/DynamicIslandWindow.xaml.cs
// 【前端入口】WebView2 加载 island.html（Yuandl.Web/src/island/，独立多页入口）
// 【性质】灵动岛窗口壳：无边框、不进 Alt+Tab、不抢激活、四档吸附、几何跳变（动画在页面 CSS）、圆角
// 【数据】DynamicIslandManager 供给（SceneInvalidated 驱动），全量状态 JSON 推给前端渲染

using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Runtime;
using System.Text.Json;
using System.Threading;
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

    /// <summary>OpenProcess 权限位：PROCESS_SET_QUOTA（EmptyWorkingSet 需要）。</summary>
    private const uint ProcessSetQuota = 0x0100;

    /// <summary>OpenProcess 权限位：PROCESS_QUERY_INFORMATION。</summary>
    private const uint ProcessQueryInformation = 0x0400;

    /// <summary>NtSetSystemInformation 信息类别：SystemMemoryListInformation。</summary>
    private const int SystemMemoryListInformation = 80;

    /// <summary>系统内存列表命令：清空待机列表（需要 SeProfileSingleProcessPrivilege）。</summary>
    private const int MemoryPurgeStandbyList = 4;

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
    /// 自由拖动进行中（true 时悬停轮询/收起缓冲全部短路，避免拖动中途展开收起抢窗口矩形）。
    /// </summary>
    private bool _dragging;

    /// <summary>
    /// 拖动循环计时器（16ms 一步：读光标 → 挪窗口；松手即停并做靠边吸附判定）。
    /// </summary>
    private DispatcherTimer? _dragTimer;

    /// <summary>
    /// 上一帧光标物理坐标（拖动增量计算的基准）。
    /// </summary>
    private POINT _dragLastCursor;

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
    /// 一键优化进行中闸（Interlocked：<c>1</c> = 在跑，重入请求直接忽略）。
    /// </summary>
    private int _optimizeRunning;

    /// <summary>
    /// 优化完成态的"保留展示"计时器：展示释放量几秒后清空，圆盘回到待机按钮。
    /// </summary>
    private DispatcherTimer? _optimizeResetTimer;

    /// <summary>
    /// 是否允许真正关闭（仅退出流程置真）。
    /// </summary>
    private bool _allowClose;

    /// <summary>
    /// 阴影垫底窗（投影 + 盖住 region 锯齿的同色 AA 圆角实底；随本窗口逐帧同步）。
    /// </summary>
    private DynamicIslandShadowWindow? _shadow;

    /// <summary>
    /// 阴影窗布局动画的失效时刻（Environment.TickCount64 毫秒）：窗口期内忽略
    /// <c>LocationChanged</c> 的直同步，否则动画会被 WPF 属性赋值触发的回调截断。
    /// </summary>
    private long _shadowAnimUntil;

    /// <summary>
    /// region 生长/收缩动画时长（毫秒）：与前端 CSS 卡片 transition、阴影窗动画对齐。
    /// </summary>
    private const int RegionAnimMilliseconds = DynamicIslandShadowWindow.AnimMilliseconds;

    /// <summary>
    /// 可见卡片的当前矩形（屏幕坐标 DIP）：region 补间的起点追踪与锚点边判定依据。
    /// </summary>
    private Rect _visibleRect;

    /// <summary>region 动画计时器（16ms 一步，逐帧 <c>SetWindowRgn</c>）。</summary>
    private DispatcherTimer? _regionTimer;

    /// <summary>region 动画起点矩形（屏幕坐标 DIP）。</summary>
    private Rect _regionFrom;

    /// <summary>region 动画终点矩形（屏幕坐标 DIP）。</summary>
    private Rect _regionTo;

    /// <summary>region 动画起始时刻（TickCount64 毫秒）。</summary>
    private long _regionAnimStart;

    /// <summary>region 动画进行中（<c>SizeChanged</c> 回调据此跳过全尺寸重裁）。</summary>
    private bool _regionAnimating;

    /// <summary>
    /// 收起动画结束后才允许缩窗口（true 时 <see cref="OnRegionAnimTick"/> 收尾
    /// 会执行 <c>ApplyWindowGeometry</c> + region 重裁）。
    /// </summary>
    private bool _deferCollapseFinish;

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
        _visibleRect = ComputeRect(false);

        Loaded += OnIslandLoaded;
        Closing += OnIslandClosing;
        SizeChanged += OnIslandSizeChanged;
        IsVisibleChanged += OnIslandVisibilityChanged;
        LocationChanged += OnIslandLocationChanged;

        // 阴影垫底窗：投影 + 盖住 region 锯齿（生命周期跟随本窗口，隐藏时同步隐藏）
        _shadow = new DynamicIslandShadowWindow();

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
                case "optimizeStart":
                    StartOptimize();
                    break;
                case "brightness":
                    _manager.SetBrightness(value.GetDouble());
                    break;
                case "anchor":
                    _manager.SetAnchor(value.GetString());
                    break;
                case "dragStart":
                    BeginFreeDrag();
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
        // 拖动中不判定悬停：光标快速甩动会闪进闪出，触发"离开→收起"在拖动中途改窗口矩形
        if (_dragging || !IsVisible)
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
        if (_dragging)
        {
            return;
        }

        _expanded = true;
        _renderedScene = string.Empty; // 展开目标尺寸可能随场景变化（如搜索）
        SyncLayout();
    }

    /// <summary>
    /// 收起：回到胶囊。
    /// </summary>
    private void Collapse()
    {
        if (_dragging)
        {
            return;
        }

        _expanded = false;
        _keyboardHold = false;
        _renderedScene = string.Empty;
        SyncLayout();
    }

    /// <summary>
    /// 开始自由拖动（前端按下并移动超过阈值后触发一次）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 <b>不用 <see cref="System.Windows.Window.DragMove"/></b>：WebView2 的鼠标输入
    /// 在 Chrome 子进程里，<c>DragMove</c> 的系统移动模态循环与它抢捕获不可靠；
    /// 改用 16ms 手动循环 —— 每帧读光标增量挪窗口（只动 Left/Top，不触发布局），
    /// 按 Win32 <c>GetAsyncKeyState(VK_LBUTTON)</c> 检测松手。
    /// </para>
    /// <para>
    /// 拖动期间悬停轮询与收起缓冲全部短路（<see cref="_dragging"/>），
    /// 否则拖到屏幕外沿会触发"鼠标离开→收起"，窗口矩形在拖动中途被改写。
    /// </para>
    /// </remarks>
    private void BeginFreeDrag()
    {
        if (_dragging)
        {
            return;
        }

        // 🔴 判按键只用 Win32 GetAsyncKeyState，不能用 WPF Mouse.LeftButton：
        //    按下动作发生在 WebView2 的 Chromium 子窗口里，WPF 的 Mouse 设备收不到
        //    那条 WM_LBUTTONDOWN，Mouse.LeftButton 会一直是 Released ——
        //    用它做闸拖动永远开始不了（2026-11-16 用户实测「拖不动」根因）。
        // 前端 mousedown 到消息抵达之间可能有几毫秒延迟，此时键已松开就没必要拖了
        if ((NativeMethods.GetAsyncKeyState(NativeMethods.VkLButton) & 0x8000) == 0)
        {
            return;
        }

        _collapseTimer?.Stop();
        _collapseTimer = null;
        _dragging = true;

        // 🔴 拖动是逐帧直同步：切断阴影窗在途动画并清动画窗口期，
        //    否则 440ms 内 LocationChanged 的同步会被忽略、阴影脱节错位
        _shadowAnimUntil = 0;
        _shadow?.KillAnimations();

        // region 在途动画同理切断并回退为整窗裁剪：逐帧挪窗时补间区域会与窗口错位
        StopRegionAnimation();
        _deferCollapseFinish = false;
        ApplyRegion(_currentRadius);

        if (!NativeMethods.GetCursorPos(out POINT pt))
        {
            _dragging = false;
            return;
        }

        _dragLastCursor = pt;
        _dragTimer ??= new DispatcherTimer(DispatcherPriority.Input, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(16),
        };
        _dragTimer.Tick -= OnDragTick;
        _dragTimer.Tick += OnDragTick;
        _dragTimer.Start();
    }

    /// <summary>
    /// 拖动帧：左键已松开 → 结束并做吸附判定；否则按光标增量挪窗口。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void OnDragTick(object? sender, EventArgs e)
    {
        if ((NativeMethods.GetAsyncKeyState(NativeMethods.VkLButton) & 0x8000) == 0)
        {
            StopDrag();
            EndDragSnap();
            return;
        }

        if (!NativeMethods.GetCursorPos(out POINT pt))
        {
            return;
        }

        double scale = GetDeviceScale();
        if (scale <= 0)
        {
            return;
        }

        // 光标物理像素增量 → DIP 增量；只改位置，尺寸不动（不触发 WebView2 重布局）
        Left += (pt.X - _dragLastCursor.X) / scale;
        Top += (pt.Y - _dragLastCursor.Y) / scale;
        _dragLastCursor = pt;
    }

    /// <summary>
    /// 结束拖动（不吸附）。
    /// </summary>
    private void StopDrag()
    {
        _dragTimer?.Stop();
        _dragging = false;
    }

    /// <summary>
    /// 拖动松手后的落位判定：靠近哪条工作区边就吸附成对应锚点档；不靠边则自由停靠。
    /// </summary>
    /// <param name="snapThreshold">吸附阈值（DIP，窗口边缘距工作区边小于该值即吸附）。</param>
    /// <remarks>
    /// 🔴 吸附与自由停靠都经 <see cref="DynamicIslandManager.SetAnchor"/> /
    /// <see cref="DynamicIslandManager.FreePoint"/> 落盘 —— 下次启动按同一位置恢复。
    /// </remarks>
    private void EndDragSnap(double snapThreshold = 40)
    {
        Rect wa = SystemParameters.WorkArea;
        (string Anchor, double Gap)[] candidates =
        {
            (IslandAnchor.Top, Top - wa.Top),
            (IslandAnchor.Bottom, wa.Bottom - (Top + ActualHeight)),
            (IslandAnchor.Left, Left - wa.Left),
            (IslandAnchor.Right, wa.Right - (Left + ActualWidth)),
        };

        (string Anchor, double Gap) nearest = candidates.OrderBy(c => c.Gap).First();
        if (nearest.Gap <= snapThreshold)
        {
            _manager.SetAnchor(nearest.Anchor); // 内部会 ApplyAnchor → SyncLayout（吸附到标准位）
            return;
        }

        // 自由停靠：记录松手点（钳进工作区），锚点切 free
        _manager.FreePoint = new System.Windows.Point(
            Math.Clamp(Left, wa.Left + ScreenMargin, Math.Max(wa.Left + ScreenMargin, wa.Right - ActualWidth - ScreenMargin)),
            Math.Clamp(Top, wa.Top + ScreenMargin, Math.Max(wa.Top + ScreenMargin, wa.Bottom - ActualHeight - ScreenMargin)));
        _manager.SetAnchor(IslandAnchor.Free);
    }

    /// <summary>
    /// 同步布局与前端状态：窗口矩形跳变到目标，region/阴影/页面 CSS 三者同曲线同时长地生长或合拢。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>动画分工（2026-11-16 重构：解决「展开收起不丝滑」）</b>：逐帧改窗口尺寸会让
    /// WebView2 页面视口异步滞后（忽大忽小抖动），窗口尺寸仍是一次跳变；但直接把 region
    /// 裁到全尺寸会让「卡片生长」变成瞬移 —— 窗口底色与卡面同色，页面 CSS 过渡完全被
    /// 窗口实底盖住，肉眼只剩「啪一下变大一圈」。现在改由 C# 逐帧动画 <c>SetWindowRgn</c>
    /// 裁剪区域（不触发布局、不触发 WebView2 视口变化，成本极低），与前端 CSS 卡片过渡
    /// 和阴影窗动画用同一条 cubic-bezier 同步推进；region 与 CSS 卡片的毫秒级错位区域
    /// 露出的窗口底色恰好就是卡面同色，肉眼无缝。
    /// 🔴 <b>收起特殊处理</b>：窗口必须保持展开矩形直到收起动画结束 —— 若立刻缩小窗口，
    /// 页面瞬间重排、region 却大着，会裁出「半截卡片」的怪相。窗口缩小
    /// (<c>ApplyWindowGeometry</c>) 延迟到动画结束（<see cref="_deferCollapseFinish"/>）；
    /// 内容推送照常在开场立即执行，页面卡片与 region 同步合拢。
    /// </remarks>
    private void SyncLayout()
    {
        string scene = _manager.ResolveScene();
        _renderedScene = scene;

        _currentRadius = _expanded ? ExpandedRadius : CompactRadius;
        Rect target = ComputeRect(_expanded);
        // 🔴 先推阴影动画（设 _shadowAnimUntil 窗口期）再赋 WPF 几何属性 —— 否则
        //    Left/Top 赋值同步触发的 LocationChanged 会直接落位阴影、截断展开动画。
        UpdateShadow(target, animate: true);

        // 收起补间的判定：贴同一条锚点边 + 尺寸要变 —— 此时窗口缩小延迟到动画结束，
        // 否则页面瞬间重排而 region 还大着，会裁出「半截卡片」的怪相。
        // 🔴 无条件赋值（不是只置 true）：中断的收起若被重新展开，悬挂标记必须清掉
        bool shrinkLater = !_expanded
            && SharesAnchorEdge(_visibleRect, target)
            && (Math.Abs(_visibleRect.Width - target.Width) > 0.5
                || Math.Abs(_visibleRect.Height - target.Height) > 0.5);
        _deferCollapseFinish = shrinkLater;

        if (!shrinkLater)
        {
            // 展开（或无需补间）：窗口直接跳到目标矩形（WebView2 视口按目标尺寸重排）
            ApplyWindowGeometry(target);
        }

        AnimateRegionTo(target);
        ApplyThemeBackground();
        AppLog.Debug(
            $"[灵动岛] SyncLayout expanded={_expanded} scene={scene} geom={ActualWidth:0.#}x{ActualHeight:0.#} web={IslandBrowser.ActualWidth:0.#}x{IslandBrowser.ActualHeight:0.#}");

        EnsureStatusTimer(scene);
        // 🔴 内容推送展开/收起都在开场立即执行：页面卡片（CSS transition）与 region
        //    同曲线同时长收缩/生长，两者毫秒级错位区域露出的窗口底色就是卡面同色。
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
    /// <summary>
    /// 卡片底色（与 island.scss 的 <c>--island-bg</c> 保持一致，alpha F9 ≈ 97.6% 不透明）。
    /// </summary>
    /// <remarks>
    /// 窗口 Background 与阴影垫底窗的实底共用这一把颜色 —— 两处必须同源，改版只动这里。
    /// </remarks>
    private System.Windows.Media.Color CardColor => _manager.IsDarkTheme
        ? System.Windows.Media.Color.FromArgb(0xF9, 0x1E, 0x20, 0x26)
        : System.Windows.Media.Color.FromArgb(0xF9, 0xFF, 0xFF, 0xFF);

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
        System.Windows.Media.Color color = CardColor;

        if (Background is System.Windows.Media.SolidColorBrush brush
            && brush.Color == color)
        {
            return;
        }

        Background = new System.Windows.Media.SolidColorBrush(color);
    }

    /// <summary>
    /// 同步阴影垫底窗到给定矩形（位置/尺寸/圆角/明暗）。
    /// </summary>
    /// <remarks>
    /// 🔴 动画时设置 <see cref="_shadowAnimUntil"/> 窗口期 —— 期间 <see cref="OnIslandLocationChanged"/>
    /// 的直同步被忽略，动画才能完整跑完（WPF Left/Top 赋值会同步触发 LocationChanged）。
    /// </remarks>
    /// <param name="islandRect">岛目标矩形（DIP，屏幕坐标）。</param>
    /// <param name="animate">是否播 440ms 布局动画（展开/收起）；拖动逐帧同步用 false。</param>
    private void UpdateShadow(Rect islandRect, bool animate)
    {
        if (_shadow is null)
        {
            return;
        }

        if (animate)
        {
            _shadowAnimUntil = Environment.TickCount64 + DynamicIslandShadowWindow.AnimWindowMilliseconds;
        }

        _shadow.SyncTo(islandRect, _currentRadius, CardColor, _manager.IsDarkTheme, animate, handle);
    }

    /// <summary>
    /// 本窗口的 Win32 句柄（未创建时为 Zero）。
    /// </summary>
    private IntPtr handle => new WindowInteropHelper(this).Handle;

    /// <summary>
    /// 岛窗口位置变化（拖动逐帧 / 几何跳变）：阴影窗直接跟随落位。
    /// </summary>
    /// <remarks>
    /// 🔴 布局动画窗口期内跳过（动画自己推进到位）；拖动开始时会清窗口期并切断动画，
    ///     保证拖动逐帧同步不被吞。
    /// </remarks>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void OnIslandLocationChanged(object? sender, EventArgs e)
    {
        if (_shadow is null || !IsVisible)
        {
            return;
        }

        if (Environment.TickCount64 < _shadowAnimUntil)
        {
            return;
        }

        _shadow.SyncTo(new Rect(Left, Top, ActualWidth, ActualHeight), _currentRadius, CardColor, _manager.IsDarkTheme, animate: false, handle);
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
            // 自由停靠：窗口左上角钉在用户松手点（无记录时按顶部居中兜底），钳进工作区
            IslandAnchor.Free => ComputeFreeRect(width, height),
            // 顶部：垂直方向锚在上边、向下生长
            _ => new Rect(
                wa.Left + (wa.Width - width) / 2,
                wa.Top + ScreenMargin,
                width,
                height),
        };
    }

    /// <summary>
    /// 自由停靠档的目标矩形：左上角钉在 <see cref="DynamicIslandManager.FreePoint"/>，
    /// 尺寸随开合变化，位置钳进工作区（显示器拔掉 / 分辨率变小后不至于悬在屏幕外）。
    /// </summary>
    /// <param name="width">目标宽（DIP）。</param>
    /// <param name="height">目标高（DIP）。</param>
    /// <returns>屏幕坐标（DIP）矩形。</returns>
    private Rect ComputeFreeRect(double width, double height)
    {
        Rect wa = SystemParameters.WorkArea;
        System.Windows.Point? free = _manager.FreePoint;
        double x = free?.X ?? wa.Left + (wa.Width - width) / 2;
        double y = free?.Y ?? wa.Top + ScreenMargin;

        x = Math.Clamp(x, wa.Left + ScreenMargin, Math.Max(wa.Left + ScreenMargin, wa.Right - width - ScreenMargin));
        y = Math.Clamp(y, wa.Top + ScreenMargin, Math.Max(wa.Top + ScreenMargin, wa.Bottom - height - ScreenMargin));
        return new Rect(x, y, width, height);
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
        _visibleRect = new Rect(Left, Top, ActualWidth, ActualHeight);
    }

    /// <summary>
    /// 把可见卡片矩形动画到目标矩形（逐帧 <c>SetWindowRgn</c>，展开/收起丝滑生长的核心）。
    /// </summary>
    /// <remarks>
    /// 🔴 与前端 CSS 卡片过渡、阴影窗动画共用同一条 cubic-bezier(0.32, 0.72, 0, 1)、
    ///     同一个 440ms 时长；region 与 CSS 卡片的毫秒级错位区域露出的窗口底色就是
    ///     卡面同色（见 <see cref="ApplyThemeBackground"/>），肉眼无缝。
    /// 🔴 锚点边未对齐（换吸附位 / 自由点变动 / 首次显示）时直接落位不补间，
    ///     否则会从旧位置斜着飘过来。
    /// </remarks>
    /// <param name="target">目标可见矩形（DIP，屏幕坐标）。</param>
    private void AnimateRegionTo(Rect target)
    {
        StopRegionAnimation();

        Rect from = _visibleRect;
        bool sameSize = Math.Abs(from.Width - target.Width) < 0.5
            && Math.Abs(from.Height - target.Height) < 0.5;
        if (sameSize || !SharesAnchorEdge(from, target) || handle == IntPtr.Zero)
        {
            // 直接落位（换锚点 / 尺寸没变 / 句柄未建）：收起收尾标记作废，窗口几何
            // 已由 SyncLayout 同步到位，不会出现「标记挂着却没有动画收尾」的悬挂态
            _deferCollapseFinish = false;
            _visibleRect = target;
            ApplyRegionRect(target, _currentRadius);
            return;
        }

        _regionFrom = from;
        _regionTo = target;
        _regionAnimStart = Environment.TickCount64;
        _regionAnimating = true;
        _regionTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16),
        };
        _regionTimer.Tick += OnRegionAnimTick;
        _regionTimer.Start();
    }

    /// <summary>
    /// region 动画的每一帧：按缓动进度插值可见矩形并重新裁剪窗口区域。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void OnRegionAnimTick(object? sender, EventArgs e)
    {
        double elapsed = Environment.TickCount64 - _regionAnimStart;
        double progress = Math.Clamp(elapsed / (double)RegionAnimMilliseconds, 0, 1);
        ApplyRegionRect(LerpRect(_regionFrom, _regionTo, CubicBezierEase(progress)), _currentRadius);

        if (progress < 1)
        {
            return;
        }

        StopRegionAnimation();

        if (_deferCollapseFinish)
        {
            // 收起动画结束：窗口缩到目标矩形，region 按新原点重裁。
            // 🔴 region 必须按新窗口原点重算 —— 合拢最后一帧的本地坐标是相对旧展开原点的；
            //    内容（PushState）早在收起开始时就推过了，页面卡片与 region 同步合拢，
            //    此刻窗口缩小时页面正好已是胶囊尺寸，无残留形变。
            _deferCollapseFinish = false;
            ApplyWindowGeometry(_regionTo);
            ApplyRegionRect(_regionTo, _currentRadius);
        }
    }

    /// <summary>
    /// 停止 region 动画（不清 <see cref="_deferCollapseFinish"/>，收起收尾要用）。
    /// </summary>
    private void StopRegionAnimation()
    {
        _regionAnimating = false;
        if (_regionTimer is null)
        {
            return;
        }

        _regionTimer.Stop();
        _regionTimer.Tick -= OnRegionAnimTick;
        _regionTimer = null;
    }

    /// <summary>
    /// 按屏幕坐标矩形裁剪窗口区域（本地坐标 = 矩形 - 窗口左上角）。
    /// </summary>
    /// <remarks>
    /// 🔴 region 是物理像素坐标，必须按窗口 DPI 换算；SetWindowRgn 成功后 region
    /// 所有权归系统，不需要（也不应该）DeleteObject。
    /// </remarks>
    /// <param name="rect">可见矩形（DIP，屏幕坐标）。</param>
    /// <param name="radiusDip">圆角半径（DIP）。</param>
    private void ApplyRegionRect(Rect rect, double radiusDip)
    {
        IntPtr handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        double scale = GetDeviceScale();
        int x = (int)Math.Round((rect.Left - Left) * scale);
        int y = (int)Math.Round((rect.Top - Top) * scale);
        int width = Math.Max(1, (int)Math.Ceiling(rect.Width * scale));
        int height = Math.Max(1, (int)Math.Ceiling(rect.Height * scale));
        int diameter = Math.Max(1, (int)Math.Round(radiusDip * 2 * scale));

        IntPtr region = CreateRoundRectRgn(x, y, x + width + 1, y + height + 1, diameter, diameter);
        _ = SetWindowRgn(handle, region, true);
        _visibleRect = rect;
    }

    /// <summary>
    /// 两个矩形是否贴着同一条锚点边（同锚点才有资格做生长/合拢补间）。
    /// </summary>
    /// <param name="from">起始矩形。</param>
    /// <param name="to">目标矩形。</param>
    /// <returns>true = 同锚点边；false = 锚点变了，应直接落位。</returns>
    private bool SharesAnchorEdge(Rect from, Rect to)
    {
        return _anchor switch
        {
            IslandAnchor.Bottom => Math.Abs(from.Bottom - to.Bottom) < 0.5,
            IslandAnchor.Left => Math.Abs(from.Left - to.Left) < 0.5,
            IslandAnchor.Right => Math.Abs(from.Right - to.Right) < 0.5,
            IslandAnchor.Free => Math.Abs(from.Left - to.Left) < 0.5 && Math.Abs(from.Top - to.Top) < 0.5,
            _ => Math.Abs(from.Top - to.Top) < 0.5,
        };
    }

    /// <summary>
    /// 矩形逐分量线性插值。
    /// </summary>
    /// <param name="from">起始矩形。</param>
    /// <param name="to">目标矩形。</param>
    /// <param name="t">进度（0~1）。</param>
    /// <returns>插值结果。</returns>
    private static Rect LerpRect(Rect from, Rect to, double t) => new(
        from.Left + ((to.Left - from.Left) * t),
        from.Top + ((to.Top - from.Top) * t),
        from.Width + ((to.Width - from.Width) * t),
        from.Height + ((to.Height - from.Height) * t));

    /// <summary>
    /// cubic-bezier(0.32, 0.72, 0, 1) 缓动求值（与前端 CSS、阴影窗 KeySpline 完全同曲线）。
    /// </summary>
    /// <remarks>
    /// 贝塞尔 x(t) 单调（该组控制点实测恒增），二分 24 次求 x(u)=t 的参数 u 后取 y(u)。
    /// </remarks>
    /// <param name="t">时间进度（0~1）。</param>
    /// <returns>缓动后的进度（0~1）。</returns>
    private static double CubicBezierEase(double t)
    {
        const double X1 = 0.32;
        const double Y1 = 0.72;
        const double X2 = 0.0;
        const double Y2 = 1.0;

        double lo = 0;
        double hi = 1;
        for (int i = 0; i < 24; i++)
        {
            double mid = (lo + hi) / 2;
            if (BezierComponent(mid, X1, X2) < t)
            {
                lo = mid;
            }
            else
            {
                hi = mid;
            }
        }

        return BezierComponent((lo + hi) / 2, Y1, Y2);
    }

    /// <summary>
    /// 三次贝塞尔单分量求值。
    /// </summary>
    /// <param name="u">贝塞尔参数（0~1）。</param>
    /// <param name="p1">第一控制点分量。</param>
    /// <param name="p2">第二控制点分量。</param>
    /// <returns>分量值。</returns>
    private static double BezierComponent(double u, double p1, double p2)
    {
        double v = 1 - u;
        return (3 * v * v * u * p1) + (3 * v * u * u * p2) + (u * u * u);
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
    /// <remarks>
    /// 🔴 region 动画进行中必须跳过 —— 几何跳变触发的 SizeChanged 会把在途补间
    ///     一把裁成全尺寸，丝滑生长就没了；动画收尾帧会自己落到正确的最终区域。
    /// </remarks>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void OnIslandSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_regionAnimating)
        {
            return;
        }

        ApplyRegion(_currentRadius);
    }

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
        if (_dragging)
        {
            StopDrag();
        }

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
            // 真退出：阴影垫底窗一并关闭
            _shadow?.Close();
            _shadow = null;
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
        StopRegionAnimation();
        _deferCollapseFinish = false;
        _hoverTimer?.Stop();
        _collapseTimer?.Stop();
        _collapseTimer = null;
        _keyboardHold = false;
        _statusTimer?.Stop();
        _statusTimer = null;
        _shadow?.Hide();
        _shadowAnimUntil = 0;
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
                    optimize = s.Optimize is null
                        ? null
                        : new
                        {
                            running = s.Optimize.Running,
                            progress = s.Optimize.Progress,
                            phase = s.Optimize.Phase,
                            freedMb = s.Optimize.FreedMb,
                        },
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
    /// 启动一键优化（内存清理）：圆盘进度由各阶段实时推送。
    /// </summary>
    /// <remarks>
    /// 🔴 重入保护用 Interlocked 闸：圆盘点击后到"优化中"状态推达前端有延迟，
    /// 只靠前端 <c>running</c> 判断会漏掉连击。
    /// </remarks>
    private void StartOptimize()
    {
        if (Interlocked.CompareExchange(ref _optimizeRunning, 1, 0) != 0)
        {
            return;
        }

        // 优化会持续数秒，先抢住状态场景（若用户已切走，圆盘的进度推达后仍可见，属可接受）
        _manager.Status.Optimize = new IslandOptimizeInfo { Running = true, Progress = 0, Phase = "正在准备…" };
        PushState();

        _ = Task.Run(RunOptimizeAsync);
    }

    /// <summary>
    /// 优化主体（后台线程执行，进度经 UI 线程推送）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 清理动作按"安全 → 有效"排列：
    /// ① 宿主自身 GC（含 LOH 压缩，顺手把 WebView2 宿主的托管开销压下来）；
    /// ② 全进程 <c>EmptyWorkingSet</c>（把各进程工作集换出物理内存，免管理员也可作用于
    ///    本进程 + 有权限的进程；没权限的进程静默跳过）；
    /// ③ 尝试清空系统待机列表（需要 SeProfileSingleProcessPrivilege，非管理员会失败 ——
    ///    静默忽略，不影响前两步的收益）。
    /// </para>
    /// <para>
    /// 🔴 全程不碰任何进程数据，只动工作集（系统按需换回），无数据风险；
    /// 🔴 释放量按"可用物理内存前后差"计，可能为负（工作集换回波动），负值按 0 展示。
    /// </para>
    /// </remarks>
    private async Task RunOptimizeAsync()
    {
        try
        {
            MEMORYSTATUSEX before = ReadPhysicalMemory();

            void Report(int progress, string phase)
            {
                IslandOptimizeInfo? o = _manager.Status.Optimize;
                if (o is null)
                {
                    return;
                }

                o.Progress = Math.Min(progress, 100);
                o.Phase = phase;
                PushState();
            }

            // 🔴 PushState/改状态必须回 UI 线程：WebView2 与 IslandStatusInfo 都不是线程安全的
            void ReportOnUiThread(int progress, string phase)
            {
                Dispatcher.InvokeAsync(() => Report(progress, phase));
            }

            ReportOnUiThread(6, "正在准备…");
            await Task.Delay(350).ConfigureAwait(false);

            // ① 宿主自身 GC + LOH 压缩
            ReportOnUiThread(14, "正在清理应用缓存…");
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            await Task.Delay(300).ConfigureAwait(false);

            // ② 全进程工作集整理（分批推进度）
            ReportOnUiThread(24, "正在整理进程内存…");
            Process[] processes;
            try
            {
                processes = Process.GetProcesses();
            }
            catch (Exception ex)
            {
                AppLog.Warn($"[灵动岛] 枚举进程失败（跳过该阶段）：{ex.Message}");
                processes = [];
            }

            int total = processes.Length;
            int done = 0;
            int trimmed = 0;
            foreach (Process process in processes)
            {
                try
                {
                    IntPtr handle = OpenProcess(ProcessSetQuota | ProcessQueryInformation, false, (uint)process.Id);
                    if (handle != IntPtr.Zero)
                    {
                        if (EmptyWorkingSet(handle))
                        {
                            trimmed++;
                        }

                        CloseHandle(handle);
                    }
                }
                catch
                {
                    // 系统进程 / 无权限进程：跳过即可
                }
                finally
                {
                    process.Dispose();
                }

                done++;
                if (done % 8 == 0 || done == total)
                {
                    ReportOnUiThread(24 + (int)(38.0 * done / Math.Max(total, 1)), "正在整理进程内存…");
                }
            }

            await Task.Delay(250).ConfigureAwait(false);

            // ③ 系统待机列表（需要特权，失败静默）
            ReportOnUiThread(70, "正在清理系统缓存…");
            try
            {
                int command = MemoryPurgeStandbyList;
                NtSetSystemInformation(SystemMemoryListInformation, ref command, sizeof(int));
            }
            catch
            {
                // 非管理员：该操作不可用，忽略
            }

            await Task.Delay(400).ConfigureAwait(false);

            MEMORYSTATUSEX after = ReadPhysicalMemory();
            double freedMb = Math.Max(0, (after.ullAvailPhys - before.ullAvailPhys) / (1024.0 * 1024));

            await Dispatcher.InvokeAsync(() =>
            {
                if (_manager.Status.Optimize is not { } o)
                {
                    return;
                }

                o.Running = false;
                o.Progress = 100;
                o.Phase = trimmed > 0 ? $"已整理 {trimmed} 个进程" : "优化完成";
                o.FreedMb = freedMb;
                PushState();
                StartOptimizeResetTimer();
            });
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[灵动岛] 一键优化失败：{ex.Message}");
            await Dispatcher.InvokeAsync(() =>
            {
                if (_manager.Status.Optimize is not { } o)
                {
                    return;
                }

                o.Running = false;
                o.Progress = 100;
                o.Phase = "优化中断";
                o.FreedMb = null;
                PushState();
                StartOptimizeResetTimer();
            });
        }
        finally
        {
            Interlocked.Exchange(ref _optimizeRunning, 0);
        }
    }

    /// <summary>
    /// 完成态展示几秒后清空优化状态（圆盘回到「一键优化」按钮）。
    /// </summary>
    private void StartOptimizeResetTimer()
    {
        _optimizeResetTimer?.Stop();
        _optimizeResetTimer = new DispatcherTimer(TimeSpan.FromSeconds(5), DispatcherPriority.Background, OnOptimizeResetTick, Dispatcher);
        _optimizeResetTimer.Start();
    }

    /// <summary>
    /// 完成态展示计时器到点：清空优化状态并推送。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void OnOptimizeResetTick(object? sender, EventArgs e)
    {
        _optimizeResetTimer?.Stop();
        _optimizeResetTimer = null;

        if (_manager.Status.Optimize is not null)
        {
            _manager.Status.Optimize = null;
            PushState();
        }
    }

    /// <summary>
    /// 读一次可用物理内存（优化前后各读一次求差）。
    /// </summary>
    /// <returns>填好 <c>dwLength</c> 的内存状态结构。</returns>
    private static MEMORYSTATUSEX ReadPhysicalMemory()
    {
        MEMORYSTATUSEX mem = new() { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        GlobalMemoryStatusEx(ref mem);
        return mem;
    }

    /// <summary>
    /// <c>kernel32.OpenProcess</c>：打开进程句柄（工作集整理用）。
    /// </summary>
    /// <param name="access">访问权限（<see cref="ProcessSetQuota"/> | <see cref="ProcessQueryInformation"/>）。</param>
    /// <param name="inherit">句柄可继承性（恒 false）。</param>
    /// <param name="pid">进程 ID。</param>
    /// <returns>进程句柄；失败为零。</returns>
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

    /// <summary>
    /// <c>kernel32.CloseHandle</c>：关闭进程句柄。
    /// </summary>
    /// <param name="handle">待关闭句柄。</param>
    /// <returns>成功返回非零。</returns>
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    /// <summary>
    /// <c>psapi.EmptyWorkingSet</c>：把进程工作集换出物理内存（系统按需换回，无数据风险）。
    /// </summary>
    /// <param name="handle">进程句柄（需 SET_QUOTA + QUERY_INFORMATION 权限）。</param>
    /// <returns>成功返回非零。</returns>
    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyWorkingSet(IntPtr handle);

    /// <summary>
    /// <c>ntdll.NtSetSystemInformation</c>：系统信息设置（待机列表清理用；非管理员会失败）。
    /// </summary>
    /// <param name="infoClass">信息类别（恒 <see cref="SystemMemoryListInformation"/>）。</param>
    /// <param name="info">命令值（<see cref="MemoryPurgeStandbyList"/>）。</param>
    /// <param name="length">命令值长度。</param>
    /// <returns>NTSTATUS（0 = 成功；失败静默忽略）。</returns>
    [DllImport("ntdll.dll")]
    private static extern uint NtSetSystemInformation(int infoClass, ref int info, int length);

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
