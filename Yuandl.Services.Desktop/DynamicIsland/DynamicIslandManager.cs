// 【模块】Yuandl.Services.Desktop/DynamicIsland/DynamicIslandManager.cs
// 【前端入口】经宿主桥接 NativeBridge 暴露 —— 前端 hostApi.dynamicIsland.*（Yuandl.Web/src/api/host.ts）
// 【性质】灵动岛的应用级单例管理器：窗口生命周期 + 场景状态机 + 数据汇聚
// 【数据源】音乐/录制快照由宿主桥接转发；番茄钟/工具索引由前端推送；
//          剪贴板由岛窗口监听；取色由 ColorPickerSession 落点调用

using System.Windows.Threading;

namespace Yuandl.Services.Desktop.DynamicIsland;

/// <summary>
/// 灵动岛管理器（应用级单例）。
/// </summary>
/// <remarks>
/// <para>
/// <b>场景状态机</b>：岛在同一时刻只显示一个场景，按优先级解析 ——
/// 瞬态（任务完成/剪贴板/取色）&gt; 录制中 &gt; 番茄钟 &gt; 用户手动选中 &gt; 音乐（默认）。
/// 瞬态场景显示数秒后自动回落；手动选中在用户点底部导航时记录，
/// 直到有更高优先级场景接管或用户再选。
/// </para>
/// <para>
/// 🔴 所有数据入口都假设在 UI 线程调用（桥接层负责切线程），窗口渲染也只吃 UI 线程事件。
/// </para>
/// </remarks>
internal sealed class DynamicIslandManager : IDisposable
{
    /// <summary>
    /// 瞬态场景（任务完成/剪贴板/取色）自动回落基础场景的时长。
    /// </summary>
    private static readonly TimeSpan TransientDuration = TimeSpan.FromSeconds(6);

    /// <summary>
    /// 启动恢复延迟 —— 与日历挂件同款口径：让主窗口先完成首屏渲染。
    /// </summary>
    private static readonly TimeSpan StartupRestoreDelay = TimeSpan.FromMilliseconds(1200);

    /// <summary>
    /// 惰性单例（首次访问时读偏好文件）。
    /// </summary>
    private static readonly Lazy<DynamicIslandManager> LazyInstance = new(() => new());

    /// <summary>
    /// 持久化偏好（岛窗口与本管理器共享同一实例）。
    /// </summary>
    private readonly DynamicIslandOptions _options = DynamicIslandOptions.Load();

    /// <summary>
    /// 岛窗口；未创建时为 <see langword="null"/>。
    /// </summary>
    private Views.DynamicIslandWindow? _window;

    /// <summary>
    /// 瞬态场景回落计时器。
    /// </summary>
    private DispatcherTimer? _transientTimer;

    /// <summary>
    /// 当前瞬态场景（无瞬态时为 <see langword="null"/>）。
    /// </summary>
    private string? _transientScene;

    /// <summary>
    /// 用户在底部导航手动选中的场景（<see langword="null"/> = 自动跟随）。
    /// </summary>
    private string? _manualScene;

    /// <summary>
    /// 音乐播放快照（音乐模块尚未动过时为未激活状态）。
    /// </summary>
    public IslandMusicInfo Music { get; private set; } = new(false, false, 0, 0, string.Empty, string.Empty, string.Empty, false, string.Empty);

    /// <summary>
    /// 屏幕录制状态。
    /// </summary>
    public IslandRecordInfo Record { get; private set; } = new(false, "00:00", string.Empty);

    /// <summary>
    /// 番茄钟状态（无进行中的番茄时 <see cref="IslandPomodoroInfo.Active"/> 为假）。
    /// </summary>
    public IslandPomodoroInfo? Pomodoro { get; private set; }

    /// <summary>
    /// 最近一条任务完成（瞬态）。
    /// </summary>
    public IslandTaskInfo? Task { get; private set; }

    /// <summary>
    /// 最近一条剪贴板内容。
    /// </summary>
    public IslandClipboardInfo? Clipboard { get; private set; }

    /// <summary>
    /// 最近一次取色结果。
    /// </summary>
    public IslandColorInfo? Color { get; private set; }

    /// <summary>
    /// 系统状态三格（采样器写、渲染层读）。
    /// </summary>
    public IslandStatusInfo Status { get; } = new();

    /// <summary>
    /// 快速搜索的工具索引（前端推送；空列表表示还没收到）。
    /// </summary>
    public IReadOnlyList<IslandToolEntry> Tools { get; private set; } = Array.Empty<IslandToolEntry>();

    /// <summary>
    /// 屏幕亮度（0~100；由壳层在启动接线时从 appsettings <c>ScreenAdjust.Brightness</c> 写入初值）。
    /// </summary>
    public double BrightnessPercent { get; private set; } = 100;

    /// <summary>
    /// 当前主题名（<c>light</c>/<c>dark</c>/<c>custom</c>/<c>jinqiu</c>；主窗口前端上报时经壳层写入）。
    /// </summary>
    /// <remarks>
    /// 岛的配色跟随主窗口亮/暗（2026-11-15 用户定）；unknown 值按浅色处理。
    /// </remarks>
    public string Theme { get; private set; } = "light";

    /// <summary>
    /// 是否为暗色系主题（<see cref="Theme"/> 为 <c>dark</c>/<c>custom</c> 时真）。
    /// </summary>
    public bool IsDarkTheme => Theme is "dark" or "custom";

    /// <summary>
    /// 更新主题（主窗口前端上报主题时由壳层调用），并广播一次重渲染。
    /// </summary>
    /// <param name="theme">主题名；空白/未知按浅色处理。</param>
    public void SetTheme(string? theme)
    {
        string normalized = string.IsNullOrWhiteSpace(theme) ? "light" : theme.Trim().ToLowerInvariant();
        if (normalized == Theme)
        {
            return;
        }

        Theme = normalized;
        SceneInvalidated?.Invoke();
    }

    /// <summary>
    /// 用户拖动岛内亮度滑杆（壳层订阅后按现有 <c>ScreenAdjust</c> 参数链应用并持久化）。
    /// </summary>
    public event Action<double>? BrightnessChanged;

    /// <summary>
    /// 设置屏幕亮度（岛内滑杆调用；壳层订阅 <see cref="BrightnessChanged"/> 落实到 Gamma Ramp）。
    /// </summary>
    /// <param name="percent">亮度 0~100。</param>
    public void SetBrightness(double percent)
    {
        double clamped = Math.Clamp(percent, 0, 100);
        if (Math.Abs(clamped - BrightnessPercent) < 0.5)
        {
            return;
        }

        BrightnessPercent = clamped;
        BrightnessChanged?.Invoke(clamped);
    }

    /// <summary>
    /// 静默对齐亮度初值（启动接线时从 appsettings 读入，不触发应用）。
    /// </summary>
    /// <param name="percent">亮度 0~100。</param>
    public void SetBrightnessSilently(double percent) =>
        BrightnessPercent = Math.Clamp(percent, 0, 100);

    /// <summary>
    /// 是否已释放（退出流程后不再响应任何请求）。
    /// </summary>
    private bool _disposed;

    /// <summary>
    /// 当前是否有全屏覆盖层会话（录屏 / 截图 / 取色）在跑 —— 期间岛要隐藏。
    /// </summary>
    private bool _captureSuppressed;

    /// <summary>
    /// 抑制深度（会话可能嵌套：录制过程中截图、拾色…），归零才还原岛。
    /// </summary>
    private int _captureSuppressDepth;

    /// <summary>
    /// 抑制前的可见性（解除时按它还原，避免把用户手动藏掉的岛又弹出来）。
    /// </summary>
    private bool _visibleBeforeSuppress;

    /// <summary>
    /// 全屏覆盖层会话（录屏 / 截图 / 取色）开始 / 结束时由各会话层调用。
    /// </summary>
    /// <param name="suppressed"><see langword="true"/> = 会话开始（藏岛）；<see langword="false"/> = 会话结束（还原）。</param>
    /// <remarks>
    /// <para>
    /// 🔴 为什么会话要藏岛（2026-11-15 用户反馈「录屏的工具栏没有了」）：
    /// 岛悬浮在屏幕顶部中央且置顶，录屏/截图选区下方的悬浮工具条、
    /// 以及用户想拾色/框选的屏幕区域都可能被它挡住 —— 全屏会话期间一律隐藏，
    /// 会话结束按抑制前的可见性还原。
    /// </para>
    /// <para>
    /// 🔴 用计数而不是布尔：录制中再截图时，截图先结束不该让岛提前冒出来。
    /// </para>
    /// <para>
    /// 🔴 每个会话层都在自己的收尾路径里调它，**这里绝不能向外抛异常** ——
    /// 一抛就会打断录屏的阶段同步（工具条因此不显示），所以整个显隐动作自带 try/catch 并切回 UI 线程。
    /// </para>
    /// </remarks>
    public void SetCaptureSuppressed(bool suppressed)
    {
        if (_disposed)
        {
            return;
        }

        if (suppressed)
        {
            Interlocked.Increment(ref _captureSuppressDepth);
        }
        else
        {
            // 只在大于 0 时递减，重复解除不会把计数打负
            int current = Volatile.Read(ref _captureSuppressDepth);
            while (current > 0 &&
                   Interlocked.CompareExchange(ref _captureSuppressDepth, current - 1, current) != current)
            {
                current = Volatile.Read(ref _captureSuppressDepth);
            }
        }

        RefreshCaptureSuppression();
    }

    /// <summary>
    /// 按当前抑制深度应用/解除隐藏（切到 UI 线程执行，异常只记日志）。
    /// </summary>
    /// <remarks>
    /// 会话层不一定在 UI 线程（录制引擎的阶段回调可能来自后台），
    /// 而 <c>Hide()</c>/<c>Show()</c> 是 WPF 线程亲和的 —— 必须 marshal 回窗口线程。
    /// </remarks>
    private void RefreshCaptureSuppression()
    {
        bool shouldSuppress = Volatile.Read(ref _captureSuppressDepth) > 0;
        Views.DynamicIslandWindow? window = _window;

        if (window is not null && !window.Dispatcher.CheckAccess())
        {
            window.Dispatcher.BeginInvoke(new Action(RefreshCaptureSuppression), DispatcherPriority.Normal);
            return;
        }

        if (shouldSuppress == _captureSuppressed)
        {
            return;
        }

        _captureSuppressed = shouldSuppress;

        try
        {
            if (shouldSuppress)
            {
                _visibleBeforeSuppress = IsVisible;
                if (_visibleBeforeSuppress)
                {
                    window?.HideIsland();
                }

                return;
            }

            if (_visibleBeforeSuppress && _options.Enabled)
            {
                Show();
            }

            _visibleBeforeSuppress = false;
        }
        catch (Exception ex)
        {
            // 🔴 联动失败绝不能冒泡到会话层（会连带打断录制阶段同步）
            AppLog.Warn($"[灵动岛] 覆盖层会话联动隐藏/还原失败（已忽略）：{ex.Message}");
        }
    }

    /// <summary>
    /// 获取全局唯一的管理器。
    /// </summary>
    public static DynamicIslandManager Current => LazyInstance.Value;

    /// <summary>
    /// WebView2 环境工厂（宿主启动时注入，岛窗口用它初始化内嵌浏览器）。
    /// </summary>
    /// <remarks>
    /// 🔴 桌面服务层不能反向引用宿主（分层门禁 <c>check-extension-boundary</c>），
    /// 宿主的 <c>WebViewEnvironmentProvider</c>（共享环境、固定 UserDataFolder）经此委托注入 ——
    /// 与音乐会话「壳层所有、意图上抛」同款分层。
    /// </remarks>
    public Func<Task<Microsoft.Web.WebView2.Core.CoreWebView2Environment>>? WebViewEnvironmentFactory { get; set; }

    /// <summary>
    /// 前端灵动岛页面入口地址解析器（宿主注入：dev server 可达优先热更新，产物走虚拟主机兜底）。
    /// </summary>
    public Func<Microsoft.Web.WebView2.Core.CoreWebView2, Task<string>>? IslandEntryResolver { get; set; }

    /// <summary>
    /// 岛当前是否可见。
    /// </summary>
    public bool IsVisible => !_disposed && _window?.IsVisible == true;

    /// <summary>
    /// 是否已启用（用户显式开启；未启用时 Show 无效）。
    /// </summary>
    public bool Enabled => _options.Enabled;

    /// <summary>
    /// 当前吸附位置（<see cref="IslandAnchor"/> 四档 + 自由停靠之一）。
    /// </summary>
    public string Anchor => _options.Anchor;

    /// <summary>
    /// 自由停靠点（<see cref="IslandAnchor.Free"/> 时的窗口左上角，屏幕 DIP 坐标）。
    /// </summary>
    /// <remarks>
    /// <c>null</c> = 尚未自由放置过（此时自由档按屏幕顶部居中兜底）。
    /// </remarks>
    public System.Windows.Point? FreePoint
    {
        get => _options.FreeX is { } x && _options.FreeY is { } y
            ? new System.Windows.Point(x, y)
            : null;
        set
        {
            _options.FreeX = value?.X;
            _options.FreeY = value?.Y;
            _options.Save();
        }
    }

    /// <summary>
    /// 场景数据或优先级发生变化 —— 岛窗口订阅它重渲染。
    /// </summary>
    /// <remarks>
    /// 🔴 高频事件（音乐每秒推进度）：渲染层内部自己做"值没变就不动 UI"的短路，
    /// 管理器只负责广播"可能变了"。
    /// </remarks>
    public event Action? SceneInvalidated;

    /// <summary>
    /// 用户在岛内点了音乐控制（<c>toggle</c>/<c>prev</c>/<c>next</c>）。
    /// </summary>
    /// <remarks>
    /// 🔴 音乐会话归宿主桥接层（<c>NativeBridge.Music</c>）所有，桌面服务层不能反向引用，
    /// 只抛意图、由壳层（App）订阅执行 —— 与日历挂件「回到日历页」同款分层。
    /// </remarks>
    public event Action<string>? MusicCommandRequested;

    /// <summary>
    /// 用户在岛内点了录制场景的「停止」按钮。
    /// </summary>
    public event Action? StopRecordRequested;

    /// <summary>
    /// 用户在快速搜索里回车打开某工具（携带前端路由）。
    /// </summary>
    /// <remarks>
    /// 🔴 路由跳转是前端的能力，壳层把它转成 <c>island.openTool</c> 消息推给所有窗口。
    /// </remarks>
    public event Action<string>? OpenToolRequested;

    /// <summary>
    /// 用户在岛内点了番茄钟的暂停/跳过（<c>pause</c>/<c>skip</c>）。
    /// </summary>
    public event Action<string>? PomodoroCommandRequested;

    /// <summary>
    /// 用户在岛内点了「开始取色」（快捷操作：直接拉起屏幕取色会话）。
    /// </summary>
    public event Action? PickColorRequested;

    /// <summary>
    /// 用户在岛内点了「开始截图」（快捷操作：直接拉起屏幕截图选区覆盖层）。
    /// </summary>
    public event Action? CutScreenRequested;

    /// <summary>
    /// 用户在岛内点了「开始录制」（快捷操作：用默认参数直接发起屏幕录制）。
    /// </summary>
    public event Action? StartRecordRequested;

    /// <summary>
    /// 用户在岛内点了瞬态任务的按钮（如「打开文件夹」）。
    /// </summary>
    public event Action<string>? TaskActionRequested;

    /// <summary>
    /// 吸附位置变化（岛窗口与设置页都要知道）。
    /// </summary>
    public event Action? AnchorChanged;

    /// <summary>
    /// 显示岛（启用前提下）。
    /// </summary>
    public void Show()
    {
        if (_disposed || !_options.Enabled)
        {
            return;
        }

        Views.DynamicIslandWindow window = EnsureWindow();
        if (!window.IsVisible)
        {
            window.Show();
        }

        _options.Visible = true;
        _options.Save();
        AppLog.Info("[灵动岛] 已显示");
    }

    /// <summary>
    /// 隐藏岛（窗口保留，下次秒开）。
    /// </summary>
    public void Hide()
    {
        _window?.HideIsland();
        AppLog.Info("[灵动岛] 已隐藏");
    }

    /// <summary>
    /// 切换显示状态。
    /// </summary>
    /// <returns>切换后是否可见。</returns>
    public bool Toggle()
    {
        if (IsVisible)
        {
            Hide();
            return false;
        }

        Show();
        return IsVisible;
    }

    /// <summary>
    /// 设置是否启用灵动岛（设置页开关）。
    /// </summary>
    /// <param name="enabled"><see langword="true"/> 启用并立即显示。</param>
    /// <returns>设置后的值。</returns>
    public bool SetEnabled(bool enabled)
    {
        _options.Enabled = enabled;
        _options.Save();

        if (enabled)
        {
            Show();
        }
        else
        {
            Hide();
            _options.Visible = false;
            _options.Save();
        }

        return enabled;
    }

    /// <summary>
    /// 设置吸附位置（设置页 / 岛内设置场景共用）。
    /// </summary>
    /// <param name="anchor">锚点名，未知值按顶部处理。</param>
    /// <returns>归一化后实际生效的锚点。</returns>
    public string SetAnchor(string? anchor)
    {
        string normalized = IslandAnchor.Normalize(anchor);
        _options.Anchor = normalized;
        _options.Save();

        _window?.ApplyAnchor(normalized);
        AnchorChanged?.Invoke();
        return normalized;
    }

    /// <summary>
    /// 按用户设置在启动时恢复岛显示（只要启用即恢复）。
    /// </summary>
    /// <remarks>
    /// 🔴 只看 <see cref="DynamicIslandOptions.Enabled"/>，不看 <c>Visible</c>
    /// （2026-11-15 用户反馈「设置里开着但启动不显示」）：用户心智模型是
    /// 「开关开着 = 启动就显示」，而 <c>Visible</c> 会被"退出时岛恰好处在
    /// 覆盖层会话抑制隐藏中"这类瞬时状态污染落盘（<see cref="Dispose"/> 按
    /// 窗口可见性写回），拿它当门槛会出现"开着却不恢复"的死状态。
    /// 会话中想临时藏岛，会话结束本来就会还原；跨启动的显隐一律由开关决定。
    /// </remarks>
    public void RestoreOnStartup()
    {
        if (_disposed || !_options.Enabled)
        {
            return;
        }

        Dispatcher? dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            return;
        }

        DispatcherTimer timer = new(
            StartupRestoreDelay,
            DispatcherPriority.ApplicationIdle,
            (sender, _) =>
            {
                ((DispatcherTimer)sender!).Stop();
                if (!_disposed)
                {
                    Show();
                }
            },
            dispatcher);

        timer.Start();
    }

    /// <summary>
    /// 退出流程销毁岛窗口。
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        Views.DynamicIslandWindow? window = _window;
        _window = null;

        _transientTimer?.Stop();

        _options.Visible = window?.IsVisible == true;
        _options.Save();

        window?.ForceClose();
    }

    /// <summary>
    /// 音乐快照更新（宿主桥接每秒转发一次）。
    /// </summary>
    public void UpdateMusic(IslandMusicInfo music)
    {
        Music = music;
        SceneInvalidated?.Invoke();
    }

    /// <summary>
    /// 屏幕录制状态更新。
    /// </summary>
    /// <param name="record">新状态。</param>
    /// <remarks>
    /// 开始录制时把手动场景切到录制；结束时若正停在录制场景则回落基础场景。
    /// </remarks>
    public void UpdateRecord(IslandRecordInfo record)
    {
        bool wasActive = Record.Active;
        Record = record;

        if (record.Active && !wasActive)
        {
            _manualScene = IslandScene.Record;
            EndTransient();
        }
        else if (!record.Active && wasActive && _manualScene == IslandScene.Record)
        {
            _manualScene = null;
        }

        SceneInvalidated?.Invoke();
    }

    /// <summary>
    /// 番茄钟状态推送（前端番茄页每秒推一次；页面卸载时推 active=false）。
    /// </summary>
    public void UpdatePomodoro(IslandPomodoroInfo? pomodoro)
    {
        bool wasActive = Pomodoro?.Active == true;
        Pomodoro = pomodoro;

        if (pomodoro is { Active: true } && !wasActive)
        {
            // 新番茄开始：自动接管场景（手动场景同时作废，让优先级决定）
            _manualScene = null;
            EndTransient();
        }
        else if (pomodoro is { Active: false } && _manualScene == IslandScene.Pomodoro)
        {
            _manualScene = null;
        }

        SceneInvalidated?.Invoke();
    }

    /// <summary>
    /// 推送一条瞬态任务（截图完成等），数秒后回落。
    /// </summary>
    /// <param name="task">任务内容。</param>
    public void NotifyTask(IslandTaskInfo task)
    {
        if (!_options.Enabled)
        {
            return;
        }

        Task = task;
        BeginTransient(IslandScene.Task);
    }

    /// <summary>
    /// 推送剪贴板内容（岛窗口监听到变化时调用），并瞬态展示。
    /// </summary>
    public void ShowClipboard(IslandClipboardInfo clip)
    {
        if (!_options.Enabled)
        {
            return;
        }

        Clipboard = clip;
        BeginTransient(IslandScene.Clipboard);
    }

    /// <summary>
    /// 推送取色结果（取色会话落点调用），并瞬态展示。
    /// </summary>
    public void ShowPickedColor(IslandColorInfo color)
    {
        if (!_options.Enabled)
        {
            return;
        }

        Color = color;
        BeginTransient(IslandScene.Picker);
    }

    /// <summary>
    /// 前端推送工具索引（快速搜索数据源）。
    /// </summary>
    public void SetTools(IReadOnlyList<IslandToolEntry> tools)
    {
        Tools = tools;
        SceneInvalidated?.Invoke();
    }

    /// <summary>
    /// 用户点底部导航切场景（记录手动选择并保持展开）。
    /// </summary>
    /// <param name="scene">目标场景名。</param>
    public void SelectScene(string scene)
    {
        _manualScene = scene;
        EndTransient();
        SceneInvalidated?.Invoke();
    }

    /// <summary>
    /// 用户请求执行动作（由岛窗口转发）。
    /// </summary>
    /// <param name="kind">动作标识：<c>music:toggle</c>/<c>music:prev</c>/<c>music:next</c>/
    /// <c>record:stop</c>/<c>record:start</c>/<c>pickColor</c>/<c>cut:start</c>/<c>openTool</c>/
    /// <c>pomodoro:start</c>/<c>pomodoro:pause</c>/<c>pomodoro:skip</c>/<c>task:&lt;kind&gt;</c>。</param>
    /// <param name="argument">动作参数（如工具路由）；无参时为空串。</param>
    public void RequestAction(string kind, string argument = "")
    {
        switch (kind)
        {
            case "music:toggle":
            case "music:prev":
            case "music:next":
                MusicCommandRequested?.Invoke(kind["music:".Length..]);
                break;
            case "record:stop":
                StopRecordRequested?.Invoke();
                break;
            case "record:start":
                StartRecordRequested?.Invoke();
                break;
            case "pickColor":
                PickColorRequested?.Invoke();
                break;
            case "cut:start":
                CutScreenRequested?.Invoke();
                break;
            case "openTool":
                OpenToolRequested?.Invoke(argument);
                break;
            case "pomodoro:start":
            case "pomodoro:pause":
            case "pomodoro:skip":
                PomodoroCommandRequested?.Invoke(kind["pomodoro:".Length..]);
                break;
            default:
                if (kind.StartsWith("task:", StringComparison.Ordinal))
                {
                    TaskActionRequested?.Invoke(kind["task:".Length..]);
                }

                break;
        }
    }

    /// <summary>
    /// 解析当前应显示的场景。
    /// </summary>
    /// <returns>场景名（<see cref="IslandScene"/> 常量之一）。</returns>
    /// <remarks>
    /// 优先级：瞬态 &gt; 录制中 &gt; 番茄钟 &gt; 手动选中 &gt; 音乐。
    /// 🔴 自动基础场景恒为音乐（2026-11-15 用户定）：没在播放就显示音乐面板的「未在播放」空态，
    /// 不再回落系统状态 —— 系统状态只经底部导航手动查看。
    /// </remarks>
    public string ResolveScene()
    {
        if (_transientScene is not null)
        {
            return _transientScene;
        }

        if (_manualScene is { } manual)
        {
            // 🔴 手动选中的 tab 优先于录制/番茄（2026-11-15 用户反馈「点了其它工具后回不到音乐」）：
            //    底部是 tab 而不是"一次性跳转"，用户点哪个就得显示哪个，否则录制/番茄一活跃
            //    就永远抢走画面，切不回去。瞬态提示仍然最高优先（几秒就回落）。
            //    手动场景一律放行（没数据就显示空态 + 操作按钮，绝不悄悄回落音乐）。
            return manual;
        }

        if (Record.Active)
        {
            return IslandScene.Record;
        }

        if (Pomodoro is { Active: true })
        {
            return IslandScene.Pomodoro;
        }

        return IslandScene.Music;
    }

    /// <summary>
    /// 开始瞬态展示（计时结束自动回落基础场景）。
    /// </summary>
    /// <param name="scene">瞬态场景名。</param>
    /// <remarks>
    /// 🔴 瞬态期间打断上一次计时重新计数：连续复制多个链接时，每条都有完整的 6 秒展示。
    /// </remarks>
    private void BeginTransient(string scene)
    {
        _transientScene = scene;

        Dispatcher? dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            return;
        }

        _transientTimer?.Stop();
        _transientTimer = new DispatcherTimer(
            TransientDuration,
            DispatcherPriority.Background,
            OnTransientTick,
            dispatcher);
        _transientTimer.Start();

        SceneInvalidated?.Invoke();
    }

    /// <summary>
    /// 立即结束瞬态展示（新录制/新番茄接管，或用户点了导航）。
    /// </summary>
    private void EndTransient()
    {
        if (_transientScene is null)
        {
            return;
        }

        _transientScene = null;
        _transientTimer?.Stop();
        _transientTimer = null;
    }

    /// <summary>
    /// 瞬态计时到点：回落基础场景。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void OnTransientTick(object? sender, EventArgs e)
    {
        _transientTimer?.Stop();
        _transientTimer = null;
        _transientScene = null;
        SceneInvalidated?.Invoke();
    }

    /// <summary>
    /// 取（必要时创建）岛窗口。
    /// </summary>
    /// <returns>可用的岛窗口实例。</returns>
    private Views.DynamicIslandWindow EnsureWindow()
    {
        if (_window is { } existing)
        {
            return existing;
        }

        Views.DynamicIslandWindow window = new(this);
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_window, window))
            {
                _window = null;
            }
        };

        _window = window;
        return window;
    }
}
