// 【模块】Yuandl.DevTools/App.xaml.cs
// 【前端入口】经宿主桥接 NativeBridge、NativeBridge.Home、NativeBridge.Settings、NativeBridge.MouseKey 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Yuandl.DevTools.Bridge;
using Yuandl.Platform.Interop;
using Yuandl.Services.Data;
using Yuandl.Services.DatabaseSync;
using Yuandl.Services.Config;
using Yuandl.Platform.Shell;
using Yuandl.Common.Logging;
using Yuandl.DevTools.Web;
using Yuandl.Services.Desktop.Calendar;
using Yuandl.Services.Desktop.Music;

namespace Yuandl.DevTools;

/// <summary>
/// 应用入口。
/// </summary>
/// <remarks>
/// <para>
/// 启动顺序（对应方案 §4.2 的「原生壳先行 + 环境预热」）：
/// <list type="number">
///   <item><see cref="OnStartup"/> 中**尽早**后台预热 WebView2 环境（此时窗口尚未创建）；</item>
///   <item>创建**应用级**壳能力：message-only 窗口 + 全局热键 + 托盘；</item>
///   <item>最后创建首个窗口 —— 原生壳立即渲染，WebView2 异步加载。</item>
/// </list>
/// </para>
/// <para>
/// <b>为什么热键与托盘挂在 message-only 窗口而不是主窗口</b>：它们是**应用级**能力，
/// 必须活得比任何窗口都久 —— 否则窗口一关热键就失效、托盘也收不到消息（多窗口下尤其明显）。
/// </para>
/// </remarks>
public partial class App : Application
{
    /// <summary>
    /// 默认全局热键：唤出工具箱。
    /// </summary>
    private static readonly GlobalHotkey ActivateHotkey =
        new("activate-window", ModifierKeys.Control | ModifierKeys.Alt, Key.Y);

    /// <summary>
    /// 应用级 message-only 窗口，承载热键与托盘消息。
    /// </summary>
    private MessageWindow? _messageWindow;

    /// <summary>
    /// 全局热键服务。
    /// </summary>
    private GlobalHotkeyService? _hotkeys;

    /// <summary>
    /// 导航卡片热键注册表（数据驱动）。
    /// </summary>
    private Yuandl.Services.Desktop.Home.NavigationCardHotkeys? _navCardHotkeys;

    /// <summary>
    /// 键鼠录制快捷键注册表（数据驱动）。
    /// </summary>
    private Yuandl.Services.Desktop.MouseKey.MouseKeyHotkeys? _mouseKeyHotkeys;

    /// <summary>
    /// 托盘图标。
    /// </summary>
    private TrayIcon? _tray;

    /// <summary>
    /// 应用级窗口管理器。
    /// </summary>
    private WindowManager? _windows;

    /// <summary>
    /// 单实例互斥体守卫。
    /// </summary>
    private readonly SingleInstance _singleInstance = new();

    /// <summary>
    /// 是否已弹过"隐藏到托盘"气泡，保证只提示一次。
    /// </summary>
    private bool _trayHintShown;

    /// <summary>
    /// 是否正在执行退出流程，用于防止重入。
    /// </summary>
    private bool _exiting;

    /// <summary>
    /// 应用级全局热键服务 —— 供 <c>native</c> 域查询已注册热键。
    /// </summary>
    internal GlobalHotkeyService? Hotkeys => _hotkeys;

    /// <summary>
    /// 导航卡片热键注册表 —— 供 <c>native</c> 域在保存快捷键后重建注册。
    /// </summary>
    /// <remarks>
    /// 「概览」页卡片的全局快捷键是**数据驱动**的：库里有哪些
    /// <c>NavigationCard.KeyboardValue</c> 就注册哪些组合键（README §6.60）。
    /// </remarks>
    internal Yuandl.Services.Desktop.Home.NavigationCardHotkeys? NavCardHotkeys => _navCardHotkeys;

    /// <summary>
    /// 键鼠录制快捷键注册表 —— 供 <c>native</c> 域在保存快捷键后重建注册。
    /// </summary>
    /// <remarks>
    /// 与导航卡片热键同理：<c>Keyboard_Info</c> 表里的「开始/停止」快捷键是**数据驱动**的，
    /// 库里有值就注册成系统级全局热键，录制期间窗口隐藏后仍能触发停止。
    /// </remarks>
    internal Yuandl.Services.Desktop.MouseKey.MouseKeyHotkeys? MouseKeyHotkeys => _mouseKeyHotkeys;

    /// <summary>
    /// 应用级窗口管理 —— 供 <c>native</c> 域新建窗口。
    /// </summary>
    /// <remarks>
    /// ⚠️ 刻意**不叫** <c>Windows</c>：那会遮蔽 WPF 自带的 <see cref="Application.Windows"/>，
    /// 后来者写 <c>App.Windows</c> 会拿到意料之外的东西。
    /// </remarks>
    internal WindowManager? ManagedWindows => _windows;

    /// <summary>
    /// 应用启动入口：日志、单实例、配置迁移、数据库、主题与壳能力按序初始化。
    /// </summary>
    /// <param name="e">启动参数，含路径与 <c>--selftest</c> 等开关。</param>
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 🔴 日志必须最先初始化：启动期的异常（配置 / 数据库 / WebView2）只有落盘才能排障
        AppLog.Initialize();

        // 🔴 CodePages 编码（GBK/936 等）在 .NET Core 后被移出核心，必须注册提供程序才能用。
        // 以前只在个别服务类里惰性注册（FrontEnvDev / ApiHttpEngine / LyricSource），
        // 结果计划任务页（schtasks 输出按 936 解码）先于它们执行就直接抛
        // 「No data is available for encoding 936」—— 注册必须发生在**任何**编码使用之前，
        // 幂等无害，所以统一提前到启动最先执行。
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);

        StartupDiagnostics.Start(
            $"=== Yuandl.DevTools 启动 {DateTime.Now:yyyy-MM-dd HH:mm:ss} ===");

        // 单实例守卫：已有实例在跑 → 通知它唤出窗口，本进程立即退出。
        // 🔴 必须放在一切重活（配置迁移 / 数据库 / WebView2 预热）之前：
        //    第二实例只应写一行日志就退出，绝不能和第一实例抢 SQLite / 端口 / 热键。
        if (!SingleInstance.IsBypassRequested(e.Args) && !_singleInstance.TryAcquire(ActivateExistingWindow))
        {
            StartupDiagnostics.Write("[单实例] 已有实例在运行，通知其唤出窗口后本进程退出");
            Shutdown(0);
            return;
        }

        // 桥接自检：`Yuandl.DevTools.exe --selftest` 不开窗口，跑一遍计划任务枚举与服务配置改动，
        // 结果写 logs/selftest.log 后退出。用于排查「一改服务就崩、无日志」这类原生崩溃。
        if (e.Args.Contains("--selftest", StringComparer.OrdinalIgnoreCase))
        {
            string report = Yuandl.DevTools.Bridge.NativeBridge.RunSelfTest();
            try
            {
                string dir = System.IO.Path.Combine(AppContext.BaseDirectory, "logs");
                System.IO.Directory.CreateDirectory(dir);
                System.IO.File.WriteAllText(
                    System.IO.Path.Combine(dir, "selftest.log"), report, System.Text.Encoding.UTF8);
            }
            catch
            {
                // 报告写不出来不影响退出
            }

            Shutdown(0);
            return;
        }

        // 配置落点：可写配置 = `Yuandl.DevTools` 项目根目录下的 appsettings.json
        // （从 exe 目录向上找带 Yuandl.DevTools.csproj 的目录；两个输出目录因此统一认一份）。
        // 项目根那份还不存在时（全新克隆），把 exe 目录里随包分发的那份当种子补过去。
        // 🔴 必须在任何"读配置"之前：数据库连接串、AI 密钥、启动主题都从同一份配置取。
        if (AppSettingsStore.MigrateSeedIfNeeded())
        {
            StartupDiagnostics.Write($"[配置] 已从种子补齐 → {AppSettingsFile.LiveFilePath}");
        }

        StartupDiagnostics.Write(
            $"[配置] 生效文件 = {AppSettingsStore.ResolveWritableFilePath()}"
            + $"（项目根 = {AppSettingsFile.ProjectDirectory ?? "未识别（已发布态）"}）");

        // 数据库：把 AOP 处理链挂到共享客户端（须在首次取客户端之前设置）。
        // 对当前实体**没有功能影响**（见 AppDatabase.AopConfigurator 注释），保留只为便于看 SQL。
        AppDatabase.AopConfigurator = AopConfig.SetDbAop;
        StartupDiagnostics.Write($"Database = {AppDatabase.Shared.Description}（来自 {AppDatabase.Shared.Source}）");
        if (AppDatabase.Shared.Problem is { } dbProblem)
        {
            StartupDiagnostics.Write($"Database 未就绪：{dbProblem}");
        }

        // 能跑但配置可疑（如 Provider 与连接串形状矛盾已被纠正）—— 必须显式写一行，
        // 否则用户不会知道盘上那份配置是错的，下次换个入口又踩一遍
        if (AppDatabase.Shared.Warning is { } dbWarning)
        {
            StartupDiagnostics.Write($"【Database 配置警告】{dbWarning}");
        }

        // 解析可选调试配置（须在预热之前）
        WebViewEnvironmentProvider.ConfigureFrom(e.Args);
        StartupDiagnostics.Write($"args = [{string.Join(' ', e.Args)}]");
        StartupDiagnostics.Write($"UserDataFolder = {WebViewEnvironmentProvider.UserDataFolder}");

        // 主题：必须在**窗口创建之前**恢复 —— 原生骨架屏、WebView2 首帧底色、DWM 边框明暗
        // 都取自这里。放在窗口之后就只能等前端上报（那时骨架屏已经按默认暗色画了约 400ms，
        // 浅色用户每次启动都先看一块暗板再跳成浅色，实测 tools/probe-startup-flash.py）。
        string startupTheme = Yuandl.Services.Desktop.Shell.ShellThemePreference.Load();
        Yuandl.Services.Desktop.Shell.ShellThemePalette.Apply(startupTheme);
        StartupDiagnostics.Write($"[主题] 启动主题 = {Yuandl.Services.Desktop.Shell.ShellThemePalette.CurrentTheme}（来自 appsettings App.Theme）");

        // 策略 3：环境预热 —— 提前到窗口创建之前，且**刻意不 await**（不能拖慢首帧渲染）
        WebViewEnvironmentProvider.Preheat();

        // 常驻型应用：窗口全关也不退出（托盘与热键继续工作），只能显式退出
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        DispatcherUnhandledException += OnDispatcherUnhandledException;

        // 🔴 后台线程 / 未观察任务的异常默认会直接终止进程（没有任何界面提示，任务栏图标瞬间消失）。
        // 灵动岛的录制、取色会话里有大量非 UI 线程回调，出问题就表现为「点了就崩、什么都没有」——
        // 必须先把栈落盘，否则只能靠猜。
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        _windows = new WindowManager(ShowTrayHintOnce);
        _windows.AllClosed += OnAllWindowsClosed;
        SetupShellCapabilities();

        // 首个窗口（原生壳先行）
        OpenFirstWindowWithSplash();

        // 桌面日历挂件：上次退出时若处于"钉住"状态则自动恢复。
        // 🔴 必须排在首个窗口之后、且内部是延迟执行（见 CalendarWidgetManager.RestoreOnStartup）：
        //    启动期再起一个 WebView2 控件会与首屏争 GPU 合成，表现为主窗口慢半拍。
        CalendarWidgetManager.Current.RestoreOnStartup();

        // 挂件右键菜单「回到日历页」：桌面服务层只抛意图，唤出窗口 + 推路由由壳层做
        CalendarWidgetManager.Current.OpenCalendarPageRequested += OnWidgetOpenCalendarPage;

        // 灵动岛：按偏好恢复显示 + 接线全部事件源（音乐/录制/亮度/搜索/番茄钟）
        WireDynamicIsland();

        // 数据驱动的热键刷新挪到窗口出现之后（B3 #11 启动优化）：
        // 缓存立即恢复注册 + 后台查库校正，绝不在首帧前同步连远程库。
        RefreshDataHotkeysInBackground();

        // 自动检查更新（24h 节流，后台线程，绝不阻塞首帧）—— 见 UpdateChecker
        ScheduleUpdateCheck();
    }

    /// <summary>
    /// 显示启动加载动画并创建首个窗口（用户 2026-11-01 的启动体验方案）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>解决什么</b>：WebView2 要初始化内核 + 加载前端产物，这段约 1 秒的时间里
    /// 窗口虽然已经出现、内容区却还是一片空白（浅色主题下骨架屏几乎与白屏无异）。
    /// </para>
    /// <para>
    /// <b>怎么做</b>：先显示一张浮在最上层的动画卡片，把主窗口**建在屏幕外**显示 ——
    /// WebView2 需要窗口真实可见才会初始化并合成渲染，挪出屏幕是唯一两者兼顾的做法。
    /// 内容就绪（<see cref="MainWindow.ContentReady"/>）后把窗口摆回屏幕中央、卡片淡出。
    /// </para>
    /// <para>
    /// 🔴 动画只是观感，任何一步失败都必须退回"正常居中显示 + 骨架屏"的老路径，
    ///    绝不能因为动画出不来就让窗口停在屏幕外。
    /// </para>
    /// </remarks>
    private void OpenFirstWindowWithSplash()
    {
        if (_windows is null)
        {
            return;
        }

        StartupSplash? splash = ShowStartupSplash();
        MainWindow first = _windows.Open(offscreen: splash is not null);

        if (splash is null)
        {
            return;
        }

        AttachStartupReveal(first, splash);
    }

    /// <summary>
    /// 显示启动加载动画窗口；失败返回 <see langword="null"/>（调用方退回普通启动）。
    /// </summary>
    /// <returns>已显示的加载动画窗口；窗口构造或 <c>Show</c> 抛异常时返回 <see langword="null"/>。</returns>
    private static StartupSplash? ShowStartupSplash()
    {
        try
        {
            StartupSplash splash = new();
            splash.Show();
            StartupDiagnostics.Write("[启动] 加载动画已显示");
            return splash;
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write($"【启动动画失败】{ex.GetType().Name}: {ex.Message}（不影响启动）");
            return null;
        }
    }

    /// <summary>
    /// 等首个窗口的内容就绪，然后收尾：窗口摆回屏幕中央 + 关掉加载动画。
    /// </summary>
    /// <param name="window">首个主窗口。</param>
    /// <param name="splash">正在显示的加载动画窗口。</param>
    /// <remarks>
    /// 🔴 <b>12 秒兜底</b>：若 WebView2 初始化挂起（无 GPU 的远程桌面等极端环境），
    ///    这里必须把用户带到一个能看到报错/重试的界面 —— 否则动画会一直转，
    ///    比白屏更难排查。
    /// </remarks>
    private void AttachStartupReveal(MainWindow window, StartupSplash splash)
    {
        bool revealed = false;
        DispatcherTimer? watchdog = null;

        void Reveal()
        {
            if (revealed)
            {
                return;
            }

            revealed = true;
            // 正常路径收尾时把看门狗一并停掉（否则它会在 12 秒后再"强制显示"一次，
            // revealed 守卫虽兜得住，日志里却多出一条误导性的超时记录）
            watchdog?.Stop();

            try
            {
                window.RevealFromStartup();
                splash.FadeOutAndClose();
                StartupDiagnostics.Write("[启动] 内容就绪，主窗口已显示");
            }
            catch (Exception ex)
            {
                StartupDiagnostics.Write($"【启动收尾失败】{ex.GetType().Name}: {ex.Message}");
                splash.Close();
            }
        }

        // 本地产物加载极快时，事件可能在订阅之前就已触发
        if (window.IsContentReady)
        {
            Reveal();
            return;
        }

        window.ContentReady += (_, _) => Reveal();

        watchdog = new DispatcherTimer(
            TimeSpan.FromSeconds(12),
            DispatcherPriority.Background,
            (_, _) =>
            {
                StartupDiagnostics.Write("[启动] 等待内容就绪超时，强制显示主窗口");
                Reveal();
            },
            Dispatcher);
        watchdog.Start();
    }

    /// <summary>
    /// 后台自动检查更新：发现新版本就向所有窗口回推 <see cref="HostMessageNames.UpdateAvailable"/>。
    /// </summary>
    /// <remarks>
    /// 🔴 延迟 8 秒再查：启动期是数据库 / 热键 / WebView2 的争用窗口，
    ///    更新检查是纯附加功能，不掺和；离线失败静默（outcome.Error 只进诊断日志）。
    /// </remarks>
    private void ScheduleUpdateCheck()
    {
        // 节流判断在 UI 线程做（读一个小 JSON，微秒级），命中节流就完全不碰网络
        if (!UpdateChecker.ShouldAutoCheck())
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(8));

                UpdateChecker.CheckOutcome outcome =
                    await UpdateChecker.CheckAsync(CancellationToken.None);
                UpdateChecker.MarkChecked();

                if (outcome.Error is not null)
                {
                    StartupDiagnostics.Write($"[更新检查] 失败（不影响使用）：{outcome.Error}");
                    return;
                }

                if (outcome.Info is { } info)
                {
                    StartupDiagnostics.Write($"[更新检查] 发现新版本 {info.LatestVersion}");
                    _ = Dispatcher.BeginInvoke(() => _windows?.PublishToAll(
                        HostMessageNames.UpdateAvailable,
                        new
                        {
                            version = info.LatestVersion,
                            url = info.ReleaseUrl,
                            notes = info.Notes,
                            downloadUrl = info.DownloadUrl ?? string.Empty,
                        }));
                }
            }
            catch (Exception ex)
            {
                // 附加功能，任何异常都不允许影响主流程
                StartupDiagnostics.Write($"[更新检查] 异常（不影响使用）：{ex.Message}");
            }
        });
    }

    /// <summary>
    /// 创建应用级壳能力：message-only 窗口、全局热键、托盘。
    /// </summary>
    /// <remarks>
    /// 任何一项失败都**不阻塞启动** —— 它们都是便利功能，
    /// 最坏情况退化成"只能从任务栏启动的普通窗口应用"。
    /// </remarks>
    private void SetupShellCapabilities()
    {
        try
        {
            _messageWindow = new MessageWindow("Yuandl.DevTools.Shell");

            // 全局热键
            _hotkeys = new GlobalHotkeyService(_messageWindow.Source);
            _hotkeys.Pressed += OnGlobalHotkeyPressed;

            if (_hotkeys.TryRegister(ActivateHotkey, out string? hotkeyError))
            {
                StartupDiagnostics.Write(
                    $"已注册全局热键：{ActivateHotkey.DisplayText}（{ActivateHotkey.Name}）");
            }
            else
            {
                StartupDiagnostics.Write($"【热键未注册】{hotkeyError}");
            }

            // 导航卡片热键 / 键鼠录制快捷键（数据驱动，读远程库）
            // 🔴 **这里只做对象创建，不查库**：查库刷新已挪到 RefreshDataHotkeysInBackground
            //    （窗口出现后缓存先行 + 后台校正）。历史上这两处 RefreshOnUi 在启动路径上
            //    同步直连 TiDB，实测把首帧拖慢 1.9s（断网时最坏卡 90s+，Connect Timeout=90）。
            // 🔴 **各自 try/catch，不能共用一个**：整段共用一个 try 时，一处抛就会把
            //    后面的托盘图标全部跳过 —— "任何一项失败都不阻塞启动"
            //    这句话只有各自兜住才成立（2026-10-12 的 provider 配错正是这样连带跳过托盘的）。
            _navCardHotkeys = new Yuandl.Services.Desktop.Home.NavigationCardHotkeys(_hotkeys);
            _mouseKeyHotkeys = new Yuandl.Services.Desktop.MouseKey.MouseKeyHotkeys(_hotkeys);

            // 托盘
            _tray = new TrayIcon(_messageWindow.Source, Yuandl.Platform.Shell.NativeShellText.Current.AppTitle);
            _tray.Activated += (_, _) => _windows?.EnsureVisible();
            _tray.ShowRequested += (_, _) => _windows?.EnsureVisible();
            _tray.HideRequested += (_, _) => _windows?.HideAll();
            _tray.ExitRequested += (_, _) => ExitApplication();

            // 托盘菜单文案跟随界面语言（文案由前端推送，见 NativeShellText）
            ApplyTrayText(NativeShellText.Current);
            NativeShellText.Changed += OnNativeShellTextChanged;

            if (_tray.SetVisible(true, out string? trayError))
            {
                StartupDiagnostics.Write("托盘图标已创建");
            }
            else
            {
                StartupDiagnostics.Write($"【托盘未创建】{trayError}");
            }
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write($"【壳能力初始化失败】{ex}");
        }
    }

    /// <summary>
    /// 数据驱动热键的后台刷新（B3 #11 启动优化）：窗口出现后调用。
    /// </summary>
    /// <remarks>
    /// 两组热键各自「缓存先行注册 → 后台查库（5s 超时静默）→ BeginInvoke(Background) 校正」，
    /// 全程不在首帧前碰网络；缓存文件 <c>%LOCALAPPDATA%\Yuandl.DevTools\hotkeys-cache.json</c>。
    /// 首次启动（无缓存）时热键要等查库回来才可用，属预期行为。
    /// </remarks>
    private void RefreshDataHotkeysInBackground()
    {
        try
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                try
                {
                    _navCardHotkeys?.RefreshWithCacheInBackground(Dispatcher);
                    _mouseKeyHotkeys?.RefreshWithCacheInBackground(Dispatcher);
                    StartupDiagnostics.Write(
                        $"[热键] 缓存恢复：{_navCardHotkeys?.LastRefreshSummary} / {_mouseKeyHotkeys?.LastRefreshSummary}");
                }
                catch (Exception ex)
                {
                    StartupDiagnostics.Write($"【热键缓存恢复失败】{ex}（不影响启动与其他功能）");
                }
            });
        }
        catch (Exception ex)
        {
            // BeginInvoke 本身失败（罕见）：退化为完整同步刷新，保住功能可用性
            StartupDiagnostics.Write($"【热键后台刷新调度失败，退化同步刷新】{ex}");
            try
            {
                _navCardHotkeys?.RefreshOnUi();
                _mouseKeyHotkeys?.RefreshOnUi();
            }
            catch
            {
                // 与旧行为一致：热键失败不阻塞启动
            }
        }
    }

    /// <summary>
    /// 另一实例请求激活：回 UI 线程把已有窗口唤到前台。
    /// </summary>
    private void ActivateExistingWindow()
    {
        _ = Dispatcher.BeginInvoke(() => _windows?.EnsureVisible());
    }

    /// <summary>
    /// 热键命中：把工具箱带到用户面前，并把事件回推给**所有**窗口的前端。
    /// </summary>
    /// <remarks>
    /// 🔴 两类热键走**两条消息**：
    /// <list type="bullet">
    /// <item><c>navcard:N</c>（导航卡片）→ <see cref="HostMessageNames.HomeHotkey"/>，
    /// 负载里带**解析好的路由**，前端收到即 <c>router.push</c>；</item>
    /// <item>其余（固定「激活窗口」）→ <see cref="HostMessageNames.HotkeyPressed"/>，仅供自检展示。</item>
    /// </list>
    /// 两条不能合并：前者是**跳页**（页面要自己处理路由），后者只是**唤起窗口**。
    /// </remarks>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="hotkey">被触发的热键（名称与展示文本）。</param>
    private void OnGlobalHotkeyPressed(object? sender, GlobalHotkey hotkey)
    {
        _windows?.EnsureVisible();

        Yuandl.Services.Desktop.Home.NavCardHotkey? card = _navCardHotkeys?.Find(hotkey.Name);
        if (card is not null)
        {
            _windows?.PublishToAll(
                HostMessageNames.HomeHotkey,
                new
                {
                    id = card.Id,
                    name = card.LegacyPageName,
                    // 🔴 只回词条 key，界面文案由前端按当前语言渲染
                    titleKey = card.TitleKey,
                    route = card.Route,
                    display = hotkey.DisplayText,
                });
            StartupDiagnostics.Write($"[导航卡片热键] {hotkey.DisplayText} → {card.TitleKey}（{card.Route ?? "未迁移"}）");
            return;
        }

        // 键鼠录制「开始/停止」：命中后把动作回推给前端，由页面做与点击按钮等价的 toggle。
        // 🔴 录制时窗口已最小化，这条消息是"录到一半停下来"的唯一通道。
        string? mouseKeyAction = _mouseKeyHotkeys?.FindAction(hotkey.Name);
        if (mouseKeyAction is not null)
        {
            _windows?.PublishToAll(
                HostMessageNames.MouseKeyHotkey,
                new { action = mouseKeyAction, display = hotkey.DisplayText });
            StartupDiagnostics.Write($"[键鼠录制热键] {hotkey.DisplayText} → {mouseKeyAction}");
            return;
        }

        _windows?.PublishToAll(
            HostMessageNames.HotkeyPressed,
            new { name = hotkey.Name, display = hotkey.DisplayText });

        StartupDiagnostics.Write($"[热键] {hotkey.DisplayText} 命中，已回推事件");
    }

    /// <summary>
    /// 首次隐藏到托盘时弹一次气泡 —— 避免用户以为"点了关闭程序却还在跑"。
    /// </summary>
    private void ShowTrayHintOnce()
    {
        if (_trayHintShown)
        {
            return;
        }

        _trayHintShown = true;

        // 文案来自前端词条快照（见 NativeShellText），不在宿主里写死
        NativeShellText text = NativeShellText.Current;
        _tray?.ShowBalloon(text.TrayBalloonTitle, text.TrayBalloonBody);
    }

    /// <summary>
    /// 前端推送了新文案：切回 UI 线程后刷新托盘菜单。
    /// </summary>
    /// <param name="text">新的壳层文案快照。</param>
    private void OnNativeShellTextChanged(NativeShellText text)
    {
        if (Dispatcher.CheckAccess())
        {
            ApplyTrayText(text);
            return;
        }

        _ = Dispatcher.BeginInvoke(() => ApplyTrayText(text));
    }

    /// <summary>
    /// 把文案应用到托盘右键菜单（菜单每次右键现建，改字段即生效）。
    /// </summary>
    /// <param name="text">壳层文案快照（标题、显示、隐藏、退出）。</param>
    private void ApplyTrayText(NativeShellText text)
    {
        if (_tray is null)
        {
            return;
        }

        _tray.Tooltip = text.AppTitle;
        _tray.MenuShowText = text.TrayShow;
        _tray.MenuHideText = text.TrayHide;
        _tray.MenuExitText = text.TrayExit;
    }

    /// <summary>
    /// 退出应用（由托盘菜单触发）—— 常驻应用唯一的正常退出路径。
    /// </summary>
    private void ExitApplication()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        StartupDiagnostics.Write("用户请求退出");

        // 取色会改注册表里的系统光标，且装了全局鼠标钩子 —— 必须在窗口/进程消失之前收干净，
        // 否则光标会一直停在吸管形态（重启前用户自己都改不回来）
        if (_windows is not null)
        {
            foreach (MainWindow window in _windows.Windows)
            {
                window.ShutdownColorPicker();
                window.ShutdownMouseKey();
            }
        }

        // 顺序：先撤系统级资源，再关窗口，最后 Shutdown
        _navCardHotkeys?.Dispose();
        _mouseKeyHotkeys?.Dispose();
        _hotkeys?.Dispose();
        _tray?.Dispose();

        // 挂件窗口不归 WindowManager 管（它不是 MainWindow），必须单独收：
        // 漏掉它的话，OnExplicitShutdown 之下进程会因为没有窗口可关而留下一个挂件残影。
        CalendarWidgetManager.Current.Dispose();

        _windows?.Dispose();
        _messageWindow?.Dispose();

        // 释放单实例互斥体：让下一个实例能立即启动（而不是等进程句柄回收）
        _singleInstance.Dispose();

        // 🔴 日志必须在「窗口与 WebView2 全部释放之后、Shutdown 之前」关闭：
        //    flush 掉异步队列里未落盘的日志（退出期的记录是排障关键），并释放文件句柄。
        AppLog.Shutdown();

        StartupDiagnostics.Write("[退出] 资源已释放，调用 Shutdown");
        Shutdown();

        // 🔴 兜底：Shutdown 只是"请求"——只要还有一个前台线程（或某个非托管组件
        //    在自己的清理里卡住），进程就会永远挂在任务管理器里，表现为"应用关了但
        //    进程结束不掉"，下一次发布直接被自己锁住 DLL。这里给一个 5 秒的硬闸：
        //    正常退出时进程已经没了，这条永远不会执行；真卡住时才兜底强杀。
        //    用线程池延时（不是 UI 计时器），避免它自己成为"卡住的原因"。
        //    5 秒（而非 3 秒）：给 WebView2 子进程退出与慢磁盘上的句柄释放留足余量，
        //    避免把「正常但偏慢的退出」误杀。
        _ = Task.Delay(TimeSpan.FromSeconds(5))
            .ContinueWith(
                _ =>
                {
                    StartupDiagnostics.Write("[退出] 兜底强制结束进程（Shutdown 后 5 秒仍未退出）");

                    // 🔴 用 Kill（= TerminateProcess）而不是 Environment.Exit：
                    //    Exit 还会再跑一遍 finalizer 与**本机 DLL 的 DllMain 卸载**，
                    //    卡住的往往正是这一步 —— 结果是任务管理器里永远躺着一个
                    //    56KB、0 线程、谁都结束不掉的"僵尸"（本次现场 PID 24480 就是）。
                    //    Kill 在内核层立即终止，不跑任何卸载逻辑，不会留下空壳。
                    System.Diagnostics.Process.GetCurrentProcess().Kill();
                },
                TaskScheduler.Default);
    }

    /// <summary>
    /// 最后一个窗口被关闭（不是藏到托盘）后调用 —— 「关闭即退出」的落地处。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 <b>为什么必须有这一层</b>：<see cref="ShutdownMode"/> 是
    /// <c>OnExplicitShutdown</c>，窗口关到 0 个进程**照样活着**（托盘与热键还要工作）。
    ///    所以「点关闭就退出」= 窗口真关 + 这里补一次 <see cref="ExitApplication"/>。
    /// </para>
    /// <para>
    /// 两个守卫缺一不可：
    /// <list type="bullet">
    /// <item><c>_exiting</c>：退出流程自己会关窗口（<c>WindowManager.Dispose</c>），
    ///    不守卫就会重入 <see cref="ExitApplication"/>；</item>
    /// <item><c>MinimizeToTrayOnClose()</c>：开关是「最小化到托盘」时不退出 ——
    ///    关掉最后一个窗口只是收起来，热键还要能唤出。</item>
    /// </list>
    /// </para>
    /// </remarks>
    private void OnAllWindowsClosed()
    {
        // 🔴 必须写全名：`Application.MainWindow` 是 WPF 自带的 Window 属性，
        //    在 App 内部裸写 `MainWindow` 会解析成它（编译报"Window 未包含该方法"）。
        if (_exiting || Yuandl.DevTools.MainWindow.MinimizeToTrayOnClose())
        {
            return;
        }

        StartupDiagnostics.Write("[退出] 最后一个窗口已关闭，配置=关闭即退出");
        ExitApplication();
    }

    /// <summary>
    /// 挂件右键菜单「回到日历页」：唤出主窗口 → 推路由消息。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 桌面服务层（<see cref="CalendarWidgetManager"/>）只负责抛
    /// <see cref="CalendarWidgetManager.OpenCalendarPageRequested"/> 事件 ——
    /// 它不能反向引用宿主的 <c>WindowManager</c>，跳转细节必须留在壳里。
    /// </para>
    /// <para>
    /// 🔴 必须先 <c>EnsureVisible</c> 再推消息：主窗口可能还收在托盘里，
    /// 没唤出来就推路由，前端拿到消息时页面宿主还不存在，跳转会落空。
    /// </para>
    /// </remarks>
    private void OnWidgetOpenCalendarPage()
    {
        try
        {
            _windows?.EnsureVisible();
            _windows?.PublishToAll(HostMessageNames.WidgetOpenRoute, new { path = "/utility/calendar" });
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "[挂件] 打开日历页失败");
        }
    }

    /// <summary>
    /// 灵动岛接线：启动恢复显示 + 全部动作/数据源转接（应用级一次性）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>分层</b>：岛本体在桌面服务层，不能反向引用桥接与窗口管理器 ——
    /// 所以岛只抛意图事件，这里负责"意图 → 落地"：
    /// 音乐控制转 <see cref="NativeBridge.GetSharedMusicSession"/>、
    /// 打开工具转 <see cref="HostMessageNames.IslandOpenTool"/> 消息、
    /// 停止录制转 <see cref="NativeBridge.StopRecordingFromIsland"/>、
    /// 亮度转 Gamma Ramp（保留其它调节参数）、番茄钟按钮转前端消息。
    /// </para>
    /// </remarks>
    private void WireDynamicIsland()
    {
        Yuandl.Services.Desktop.DynamicIsland.DynamicIslandManager island =
            Yuandl.Services.Desktop.DynamicIsland.DynamicIslandManager.Current;

        island.RestoreOnStartup();

        // 岛窗口内嵌 WebView2 的环境与入口页（桌面服务层不能反向引用宿主，经委托注入）：
        // 环境共享主窗口的 WebViewEnvironmentProvider（同一浏览器进程，启动快）；
        // 入口走 SpaAssets.IslandUriAsync（dev server 热更新优先，产物虚拟主机兜底）。
        island.WebViewEnvironmentFactory = () => Web.WebViewEnvironmentProvider.GetAsync();
        island.IslandEntryResolver = core => Web.SpaAssets.ResolveIslandUriAsync(core);

        // 音乐控制：切换 / 上一首 / 下一首（会话由桥接层持有，拿不到就静默忽略）
        island.MusicCommandRequested += command =>
        {
            try
            {
                MusicPlayerSession? session = NativeBridge.GetSharedMusicSession(Dispatcher);
                if (session is null)
                {
                    return;
                }

                _ = Dispatcher.InvokeAsync(async () =>
                {
                    switch (command)
                    {
                        case "toggle":
                            await session.TogglePlayAsync();
                            break;
                        case "prev":
                            await session.PreviousAsync();
                            break;
                        case "next":
                            await session.NextAsync();
                            break;
                    }
                });
            }
            catch (Exception ex)
            {
                AppLog.Warn($"[灵动岛] 音乐控制失败（已忽略）：{ex.Message}");
            }
        };

        // 屏幕录制卡片「停止」
        island.StopRecordRequested += () =>
        {
            try
            {
                NativeBridge.StopRecordingFromIsland();
            }
            catch (Exception ex)
            {
                AppLog.Warn($"[灵动岛] 停止录制失败（已忽略）：{ex.Message}");
            }
        };

        // 屏幕录制卡片「开始」（快捷操作：默认参数直接弹出选区覆盖层，不跳主窗口）
        island.StartRecordRequested += () =>
        {
            try
            {
                NativeBridge.Latest?.StartRecordingFromIsland();
            }
            catch (Exception ex)
            {
                AppLog.Warn($"[灵动岛] 开始录制失败（已忽略）：{ex.Message}");
            }
        };

        // 取色卡片「开始取色」（快捷操作：直接拉起屏幕取色会话，不跳主窗口）
        island.PickColorRequested += () =>
        {
            try
            {
                _ = NativeBridge.Latest?.StartColorPicker();
            }
            catch (Exception ex)
            {
                AppLog.Warn($"[灵动岛] 拉起取色失败（已忽略）：{ex.Message}");
            }
        };

        // 截图卡片「开始截图」（快捷操作：直接弹出全屏选区覆盖层，与截图工具页同一条启动链）
        island.CutScreenRequested += () =>
        {
            try
            {
                _ = NativeBridge.Latest?.ScreenCutBegin();
            }
            catch (Exception ex)
            {
                AppLog.Warn($"[灵动岛] 拉起截图失败（已忽略）：{ex.Message}");
            }
        };

        // 岛配色跟随主窗口主题：启动时先对齐 appsettings 里持久化的主题，
        // 之后主窗口前端每次上报 theme.changed（见 MainWindow.HandleThemeChanged）都会转发过来
        try
        {
            island.SetTheme(Yuandl.Services.Desktop.Shell.ShellThemePreference.Load());
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[灵动岛] 初始主题对齐失败（已忽略）：{ex.Message}");
        }

        // 快速搜索回车：唤出主窗口并请前端跳到该工具
        island.OpenToolRequested += route =>
        {
            try
            {
                _windows?.EnsureVisible();
                _windows?.PublishToAll(HostMessageNames.IslandOpenTool, new { path = route });
            }
            catch (Exception ex)
            {
                AppLog.Warn($"[灵动岛] 打开工具失败（已忽略）：{ex.Message}");
            }
        };

        // 番茄钟卡片按钮：请前端番茄页执行（计时状态在前端全局 store）
        island.PomodoroCommandRequested += action =>
        {
            try
            {
                // 诊断日志：2026-11-15 用户反馈「岛上点开始没反应」，链路长（岛→管理器→广播→
                // 前端 store），日志能立即区分"命令没到宿主"还是"前端没执行"
                AppLog.Info($"[灵动岛] 番茄钟指令 {action} → 广播 {HostMessageNames.IslandPomodoroCommand}");
                _windows?.PublishToAll(HostMessageNames.IslandPomodoroCommand, new { action });
            }
            catch (Exception ex)
            {
                AppLog.Warn($"[灵动岛] 番茄钟指令推送失败（已忽略）：{ex.Message}");
            }
        };

        // 任务卡「打开文件夹」：ActionKind 形如 <c>folder|&lt;path&gt;</c>
        island.TaskActionRequested += kind =>
        {
            try
            {
                if (kind.StartsWith("folder|", StringComparison.Ordinal))
                {
                    string folder = Path.GetDirectoryName(kind["folder|".Length..]) ?? kind["folder|".Length..];
                    if (Directory.Exists(folder))
                    {
                        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn($"[灵动岛] 打开文件夹失败（已忽略）：{ex.Message}");
            }
        };

        // 亮度滑杆：保留其余 ScreenAdjust 参数只改亮度，应用并持久化
        island.BrightnessChanged += brightness =>
        {
            try
            {
                NativeBridge.ApplyBrightnessFromIsland(brightness);
            }
            catch (Exception ex)
            {
                AppLog.Warn($"[灵动岛] 亮度调节失败（已忽略）：{ex.Message}");
            }
        };

        // 初始亮度：读 appsettings，岛内滑杆与现实对齐
        try
        {
            System.Text.Json.Nodes.JsonObject tree = AppSettingsStore.ReadTree();
            if (tree["ScreenAdjust"]?["Brightness"] is { } node)
            {
                island.SetBrightnessSilently(node.GetValue<double>());
            }
        }
        catch
        {
            // 配置缺失按默认 100 处理
        }

        // 退出时销毁岛窗口
        Exit += (_, _) => island.Dispose();
    }

    /// <summary>
    /// UI 线程未处理异常：先把栈同步落盘，再弹出崩溃提示并把异常标记为已处理。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">异常事件参数，处理后置 <c>Handled</c> 为 true。</param>
    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        WriteCrashDump("UI 线程未处理异常", e.Exception);

        // 崩溃兜底对话框：文案同样走前端推送的快照（前端未起来时用内置默认值）
        NativeShellText text = Yuandl.Platform.Shell.NativeShellText.Current;
        MessageBox.Show(
            text.ErrorUnhandled.Replace("{detail}", $"{e.Exception.Message}\n\n{e.Exception}"),
            text.AppTitle,
            MessageBoxButton.OK,
            MessageBoxImage.Error);

        e.Handled = true;
    }

    /// <summary>
    /// 后台线程未处理异常：进程即将终止，只来得及把栈写盘。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">异常事件参数，<see cref="UnhandledExceptionEventArgs.ExceptionObject"/> 为原始异常。</param>
    private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        WriteCrashDump(
            $"后台线程未处理异常（进程即将终止，IsTerminating={e.IsTerminating}）",
            e.ExceptionObject as Exception);
    }

    /// <summary>
    /// 未观察的任务异常：不终止进程，但会污染后续逻辑，记录后标记为已观察。
    /// </summary>
    /// <param name="sender">事件源（未使用）。</param>
    /// <param name="e">任务异常事件参数。</param>
    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        WriteCrashDump("未观察的任务异常", e.Exception);
        e.SetObserved();
    }

    /// <summary>
    /// 把异常栈同步写到崩溃日志文件（绕开 NLog，确保一定能落盘）。
    /// </summary>
    /// <param name="kind">异常来源分类（写进文件名与正文，便于区分线程类型）。</param>
    /// <param name="exception">异常对象；为空时只记录分类。</param>
    /// <remarks>
    /// 🔴 位置固定在 <c>%LOCALAPPDATA%\Yuandl\logs\crash-yyyy-MM-dd.log</c>：
    /// 安装目录可能只读，而崩溃恰恰可能由写盘失败引起，不能再依赖那条链路。
    /// </remarks>
    private static void WriteCrashDump(string kind, Exception? exception)
    {
        try
        {
            string dir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Yuandl",
                "logs");
            System.IO.Directory.CreateDirectory(dir);

            string path = System.IO.Path.Combine(dir, $"crash-{DateTime.Now:yyyy-MM-dd}.log");
            string body =
                $"{Environment.NewLine}===== {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {kind} =====" +
                $"{Environment.NewLine}{exception}{Environment.NewLine}";

            System.IO.File.AppendAllText(path, body, System.Text.Encoding.UTF8);
            AppLog.Error($"崩溃已记录（{kind}）：{exception?.Message}");
        }
        catch
        {
            // 崩溃记录本身失败就只能放弃，绝不能在这里再抛
        }
    }
}
