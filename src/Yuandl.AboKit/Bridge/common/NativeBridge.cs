// 【宿主桥接】Yuandl.AboKit/Bridge/common/NativeBridge.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Yuandl.Platform.Interop;
using Yuandl.Services.Data;
using Yuandl.Services.Icons;
using Yuandl.Services.Network;

namespace Yuandl.AboKit.Bridge;

/// <summary>
/// 宿主窗口级动作的抽象。
/// </summary>
/// <remarks>
/// 阶段 2 引入多窗口后，每个窗口持有各自的实现，桥接层无需改动
/// （面向接口，符合开闭原则）。
/// </remarks>
internal interface IShellWindowActions
{
    /// <summary>
    /// 当前窗口是否处于最大化状态。
    /// </summary>
    bool IsMaximized { get; }

    /// <summary>
    /// 最小化窗口到任务栏。
    /// </summary>
    void Minimize();

    /// <summary>
    /// 在最大化与还原之间切换。
    /// </summary>
    void ToggleMaximize();

    /// <summary>
    /// 关闭窗口。
    /// </summary>
    void Close();

    /// <summary>
    /// 隐藏到托盘（从任务栏移除，仅保留通知区域图标）。
    /// </summary>
    void HideToTray();

    /// <summary>
    /// 以「按住标题栏」的方式拖动窗口。
    /// </summary>
    /// <remarks>
    /// 前端标题栏由 WebView2 绘制，无法用 CSS app-region（那样会吞掉页面鼠标事件，
    /// 且各运行时版本行为不一）—— mousedown 时由宿主走系统原生拖窗路径。
    /// </remarks>
    void StartDrag();

    /// <summary>
    /// 最小化 / 从最小化恢复。
    /// </summary>
    /// <remarks>
    /// <b>为什么不是两个方法</b>：WPF 的 <c>WindowState</c> 是"目标状态"而非命令，
    /// <c>Minimized → Maximized</c> 这类跳转会被静默吞掉（必须先过 <c>Normal</c>），
    /// 所以调用方需要的是"设成某状态"这一个语义。
    /// GIF 录制期间宿主窗口若盖住录制区域会被一起录进去，靠它让开。
    /// </remarks>
    /// <param name="minimized"><c>true</c> 最小化，<c>false</c> 还原（内部会先过 <c>Normal</c> 再跳目标状态）。</param>
    void SetMinimized(bool minimized);
}

/// <summary>
/// <c>native</c> 域宿主对象：Vue 侧**无法自行完成**、必须借助进程级/系统级能力的功能。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么这些必须放在宿主</b>：浏览器安全模型不允许页面直接触达系统 API
/// （拉起外部程序、读写系统剪贴板、控制窗口）。这不是"Vue 能力不足"，
/// 而是**沙箱边界**——只有原生侧能越过。
/// </para>
/// <para>
/// <b>线程约定</b>：系统剪贴板要求 STA 线程，而宿主对象方法由 WebView2 在线程池上调用，
/// 因此所有 UI/剪贴板操作都必须经 <see cref="Dispatcher"/> 切回 UI 线程。
/// </para>
/// <para>
/// <b>安全</b>：仅暴露必要方法，不提供任意反射/命令执行入口。
/// <see cref="OpenExternal"/> 只放行 http/https，避免被诱导拉起本地程序。
/// </para>
/// </remarks>
[ComVisible(true)]
[ClassInterface(ClassInterfaceType.AutoDual)]
public sealed partial class NativeBridge
{
    /// <summary>
    /// 当前窗口的动作实现（最小化 / 最大化 / 关闭 / 拖窗）。
    /// </summary>
    private readonly IShellWindowActions _window;

    /// <summary>
    /// 宿主 UI 线程调度器，剪贴板与窗口操作必须经它切回 UI 线程。
    /// </summary>
    private readonly Dispatcher _dispatcher;

    /// <summary>
    /// 全局热键服务；启动早期未注册时为 <c>null</c>。
    /// </summary>
    private readonly GlobalHotkeyService? _hotkeys;

    /// <summary>
    /// 宿主 → 前端的事件推送通道（长任务的中间结果与结束通知）。
    /// </summary>
    private readonly HostEventHub _eventHub;

    /// <summary>
    /// 统一「可取消长任务」注册表（重复文件 / 密钥扫描 / 包体积 / 目录对比等域共用）。
    /// </summary>
    /// <remarks>
    /// 各域约定：桥接方法开头 <c>Begin(domain)</c> 拿 token，服务层轮询 token，
    /// 结束时 <c>Complete(domain)</c>；页面的「停止」按钮调 <c>Cancel(domain)</c>。
    /// 同一域同时只有一个任务，新任务自动取消旧任务。
    /// </remarks>
    private static readonly Yuandl.Services.Common.CancelableJobRegistry CancelableJobs = new();

    /// <summary>
    /// 由宿主启动流程构造：注入窗口动作、UI 调度器与事件通道。
    /// </summary>
    /// <param name="window">窗口动作实现。</param>
    /// <param name="dispatcher">宿主 UI 线程调度器。</param>
    /// <param name="eventHub">宿主 → 前端的事件推送通道。</param>
    /// <param name="hotkeys">全局热键服务；未启用时传 <c>null</c>。</param>
    /// <param name="navCardHotkeys">导航卡片的切换热键；未启用时传 <c>null</c>。</param>
    internal NativeBridge(
        IShellWindowActions window,
        Dispatcher dispatcher,
        HostEventHub eventHub,
        GlobalHotkeyService? hotkeys = null,
        Yuandl.Services.Desktop.Home.NavigationCardHotkeys? navCardHotkeys = null)
    {
        _window = window;
        _dispatcher = dispatcher;
        _eventHub = eventHub;
        _hotkeys = hotkeys;
        _navCardHotkeys = navCardHotkeys;
    }

    /// <summary>
    /// 数据库未配置时的统一失败结果（错误码 <see cref="AppDatabase.NotConfiguredCode"/>）。
    /// </summary>
    /// <param name="problem">诊断信息，写入 <c>message</c> 供排查；无信息时传 <c>null</c>。</param>
    /// <returns>序列化后的失败 JSON。</returns>
    /// <remarks>
    /// 各数据页面共用：配置缺失**不应让应用启动失败**，只在真正用到数据时回 <c>ok:false</c>。
    /// 文案归前端（<c>pages.host.errors.DbNotConfigured</c>）；<paramref name="problem"/>
    /// 只作为数据放进 <c>message</c> 供排查，不参与界面渲染。
    /// </remarks>
    private static string FailDbNotConfigured(string? problem) =>
        BridgeResult.FailJson(
            AppDatabase.NotConfiguredCode,
            problem ?? string.Empty,
            "pages.host.errors.DbNotConfigured");

    /// <summary>
    /// 用系统默认浏览器打开外部链接（仅限 http/https）。
    /// </summary>
    /// <param name="url">绝对 URL。</param>
    /// <returns>成功返回 <c>{ url }</c>；非绝对地址、非 http/https 或启动失败时返回对应错误码。</returns>
    public Task<string> OpenExternal(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidUrl", string.Empty, "pages.host.detail.urlNotAbsolute", new { url }));
        }

        if (uri.Scheme is not ("http" or "https"))
        {
            return Task.FromResult(
                BridgeResult.FailJson("UnsupportedScheme", string.Empty, "pages.host.detail.schemeNotSupported", new { scheme = uri.Scheme }));
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("LaunchFailed", ex.Message, "pages.host.detail.launchFailed", new { detail = ex.Message }));
        }

        return Task.FromResult(BridgeResult.OkJson(new { url = uri.AbsoluteUri }));
    }

    /// <summary>
    /// 手动检查更新（设置页「检查更新」按钮）：现查 Gitee 最新 Release，不走过期缓存。
    /// </summary>
    /// <returns>成功返回 <c>{ hasUpdate, currentVersion, latestVersion, releaseUrl, notes, downloadUrl, sha256 }</c>；网络或解析失败时返回错误码。</returns>
    /// <remarks>
    /// 与启动时的自动检查（见 <c>App.ScheduleUpdateCheck</c>）共用 <c>UpdateChecker</c>，
    /// 但**不做 24 小时节流** —— 手动触发时必须给出明确结果（含"已是最新"）。
    /// </remarks>
    public async Task<string> UpdateCheckNow()
    {
        UpdateChecker.CheckOutcome outcome;
        try
        {
            outcome = await UpdateChecker.CheckAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("UpdateCheckFailed", ex.Message);
        }

        if (outcome.Error is not null)
        {
            return BridgeResult.FailJson("UpdateCheckFailed", outcome.Error);
        }

        return BridgeResult.OkJson(new
        {
            hasUpdate = outcome.HasUpdate,
            currentVersion = UpdateChecker.CurrentVersionText,
            latestVersion = outcome.Info?.LatestVersion ?? string.Empty,
            releaseUrl = outcome.Info?.ReleaseUrl ?? string.Empty,
            notes = outcome.Info?.Notes ?? string.Empty,
            downloadUrl = outcome.Info?.DownloadUrl ?? string.Empty,
            sha256 = outcome.Info?.Sha256 ?? string.Empty,
        });
    }

    /// <summary>
    /// 一键升级（设置页「一键升级」按钮）：下载更新包 → 校验版本 → 安排替换脚本，然后退出应用。
    /// </summary>
    /// <param name="downloadUrl">更新包 zip 直链（来自 <see cref="UpdateCheckNow"/> 返回的 downloadUrl）。</param>
    /// <param name="expectedVersion">Release 声明的版本号（latestVersion），用于防旧包回装。</param>
    /// <param name="expectedSha256">Release 公布的包哈希（sha256）；旧前端不传时为空，跳过哈希校验。</param>
    /// <returns>成功返回 <c>{ restarting: true }</c>（宿主即将退出、由脚本接管替换并重启）；失败返回错误码。</returns>
    /// <remarks>
    /// 下载进度经 <see cref="HostMessageNames.UpdateInstallProgress"/> 回推所有窗口。
    /// 返回成功响应后延迟退出 —— 必须让 WebView2 把响应送达前端再关窗口。
    /// </remarks>
    public async Task<string> UpdateInstallNow(
        string downloadUrl, string expectedVersion, string? expectedSha256 = null)
    {
        if (string.IsNullOrWhiteSpace(downloadUrl))
        {
            return BridgeResult.FailJson("InvalidUrl", string.Empty);
        }

        var windows = (Application.Current as App)?.ManagedWindows;
        var ui = Application.Current?.Dispatcher;
        var progress = new Progress<UpdateInstallProgress>(p =>
        {
            ui?.BeginInvoke(() => windows?.PublishToAll(
                HostMessageNames.UpdateInstallProgress,
                new { received = p.Received, total = p.Total, percent = p.Percent, stage = p.Stage }));
        });

        try
        {
            await UpdateInstaller.InstallAsync(
                downloadUrl, expectedVersion, expectedSha256,
                Environment.ProcessId, progress, CancellationToken.None);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("UpdateInstallFailed", ex.Message);
        }

        // 脚本已启动：延迟退出（脚本轮询等本进程退出），给前端留出收到响应的时间
        _ = Task.Delay(1500).ContinueWith(_ =>
            ui?.BeginInvoke(() => Application.Current?.Shutdown()));
        return BridgeResult.OkJson(new { restarting = true });
    }

    /// <summary>
    /// 用系统默认程序打开本地文件或目录（如文本替换结果的"打开文件"）。
    /// </summary>
    /// <param name="path">文件或目录路径；可为相对路径，内部会转成绝对路径。</param>
    /// <returns>成功返回 <c>{ path }</c>（绝对路径）；路径为空 / 非法 / 不存在或启动失败时返回错误码。</returns>
    public Task<string> OpenPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidPath", string.Empty, "pages.host.detail.pathEmpty"));
        }

        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidPath", ex.Message, "pages.host.detail.pathFailed", new { detail = ex.Message }));
        }

        if (!File.Exists(full) && !Directory.Exists(full))
        {
            return Task.FromResult(BridgeResult.FailJson("NotFound", string.Empty, "pages.host.detail.pathNotExist", new { path = full }));
        }

        try
        {
            Process.Start(new ProcessStartInfo(full) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("LaunchFailed", ex.Message, "pages.host.detail.launchFailed", new { detail = ex.Message }));
        }

        return Task.FromResult(BridgeResult.OkJson(new { path = full }));
    }

    /// <summary>
    /// 在资源管理器中**选中并显示**指定文件（<c>explorer /select,"path"</c>）。
    /// </summary>
    /// <param name="path">要在资源管理器中选中的文件路径（不存在时由底层报错）。</param>
    /// <returns>统一响应 JSON。</returns>
    /// <remarks>
    /// 与 <see cref="OpenPath"/> 的区别：本方法打开的是文件**所在目录**并高亮该文件，
    /// 而不是用默认程序打开文件本身。实现体复用端口管理页那套（同一个动作，
    /// 原先只挂在 <c>PortManagerRevealInExplorer</c> 名下 —— 启动项页也要用，
    /// 故提升为 <c>native</c> 域的通用方法，原方法保留并委托到这里，避免两份实现漂移）。
    /// </remarks>
    public Task<string> RevealInExplorer(string path) => Task.FromResult(RevealInExplorerJson(path));

    /// <summary>
    /// 按 taskId 索引的在跑 ping 任务，用于 <see cref="PingCancel"/> 杀掉对应的 ping.exe。
    /// </summary>
    /// <remarks>
    /// 不用 <see cref="CancelableJobs"/>（域内单例）：持续监控页会「一次一 ping」循环调用，
    /// 若按域互斥，新一轮会取消上一轮（虽然上一轮已结束，但单次 Ping 与监控同时跑时会互相误杀）。
    /// 按 taskId 索引才是精确语义 —— 前端手里本来就攥着 taskId。
    /// </remarks>
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _pingTasks = new(StringComparer.Ordinal);

    /// <summary>
    /// 执行 ping 测试（进程调用系统 ping，输出经消息通道 <c>ping.output</c> / <c>ping.done</c> 回推）。
    /// </summary>
    /// <param name="host">目标主机名或 IP 地址。</param>
    /// <param name="packetSize">单包字节数（对应 ping <c>-l</c>，需为整数）。</param>
    /// <param name="timeout">单次等待回复的超时毫秒数（对应 <c>-w</c>，需为整数）。</param>
    /// <param name="tryTimes">发送次数（对应 <c>-n</c>，需为整数）。</param>
    /// <returns>受理成功返回 <c>{ taskId }</c>，结果经事件通道回推；参数非法时返回错误码。</returns>
    public Task<string> Ping(string host, string packetSize, string timeout, string tryTimes)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidHost", string.Empty, "pages.host.errors.InvalidHost"));
        }
        if (!int.TryParse(packetSize, out int size) || !int.TryParse(timeout, out int to) || !int.TryParse(tryTimes, out int times))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.detail.integerRequired"));
        }

        string taskId = Guid.NewGuid().ToString("N");
        var cts = new CancellationTokenSource();
        _pingTasks[taskId] = cts;
        _ = Task.Run(() => RunPing(taskId, host, size, to, times, cts));

        return Task.FromResult(BridgeResult.OkJson(new { taskId }));
    }

    /// <summary>
    /// 立即中断一次正在跑的 ping（杀掉 ping.exe，不必等它自己超时退出）。
    /// </summary>
    /// <param name="taskId"><see cref="Ping"/> 返回的任务标识。</param>
    /// <returns>返回 <c>{ cancelled }</c>：成功取消为 <c>true</c>，任务不存在或已结束时为 <c>false</c>。</returns>
    /// <remarks>
    /// 幂等：任务已结束 / taskId 不存在都返回 <c>cancelled=false</c> 而不是错误 ——
    /// 关闭页面时会静默调用它，报错只会制造无意义的告警。
    /// </remarks>
    public Task<string> PingCancel(string taskId)
    {
        if (!string.IsNullOrWhiteSpace(taskId) &&
            _pingTasks.TryGetValue(taskId, out CancellationTokenSource? cts))
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // 任务刚好收尾释放了 CTS，等同已结束
            }
            return Task.FromResult(BridgeResult.OkJson(new { cancelled = true }));
        }
        return Task.FromResult(BridgeResult.OkJson(new { cancelled = false }));
    }

    /// <summary>
    /// 跑一次 ping.exe 并把输出逐行回推；<paramref name="cts"/> 被取消时杀进程。
    /// </summary>
    /// <param name="taskId">任务标识（回推事件时带上，前端据此过滤）。</param>
    /// <param name="host">目标主机。</param>
    /// <param name="packetSize">包大小（字节）。</param>
    /// <param name="timeout">单次超时（毫秒）。</param>
    /// <param name="tryTimes">次数。</param>
    /// <param name="cts">取消源：取消等价于「立刻杀掉 ping.exe」。</param>
    private void RunPing(string taskId, string host, int packetSize, int timeout, int tryTimes, CancellationTokenSource cts)
    {
        using Process proc = new();
        proc.StartInfo.FileName = "ping.exe";
        proc.StartInfo.Arguments = $"{host} -n {tryTimes} -l {packetSize} -w {timeout}";
        proc.StartInfo.UseShellExecute = false;
        proc.StartInfo.CreateNoWindow = true;
        proc.StartInfo.RedirectStandardOutput = true;
        proc.StartInfo.RedirectStandardError = true;

        proc.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                _eventHub.Publish(HostMessageNames.PingOutput, new { taskId, line = e.Data });
            }
        };
        proc.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrEmpty(e.Data))
            {
                _eventHub.Publish(HostMessageNames.PingOutput, new { taskId, line = $"Error: {e.Data}" });
            }
        };

        try
        {
            proc.Start();
            // 必须在 Start 之后注册：进程还没起来时 Kill 拿不到句柄（会抛 InvalidOperationException）。
            //    回调里 Kill 让上面阻塞的 WaitForExit 立即返回；整棵进程树一并结束，避免残留子进程。
            using (cts.Token.Register(() => KillQuietly(proc)))
            {
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();
                proc.WaitForExit();
                // 第二次（无参）WaitForExit 才是「等异步输出读完」，MSDN 明确要求配对调用
                proc.WaitForExit();
            }
        }
        catch (Exception ex)
        {
            _eventHub.Publish(HostMessageNames.PingOutput, new { taskId, line = $"Error: {ex.Message}" });
        }
        finally
        {
            _pingTasks.TryRemove(taskId, out _);
        }

        // 先读再释放：CTS 释放后读状态是未定义行为，读出来的 cancelled 才是本次真实结果
        bool cancelled = cts.IsCancellationRequested;
        cts.Dispose();

        _eventHub.Publish(HostMessageNames.PingDone, new
        {
            taskId,
            exitCode = SafeExitCode(proc),
            cancelled,
        });
    }

    /// <summary>
    /// 尽力结束一个进程（已退出 / 无权访问时静默忽略）。
    /// </summary>
    /// <param name="proc">目标进程。</param>
    private static void KillQuietly(Process proc)
    {
        try
        {
            if (!proc.HasExited)
            {
                proc.Kill(entireProcessTree: true);
            }
        }
        catch (Exception)
        {
            // 进程已退出或被系统回收：无需上报
        }
    }

    /// <summary>
    /// 读取进程退出码，读取失败时回 <c>-1</c>。
    /// </summary>
    /// <param name="proc">目标进程。</param>
    /// <returns>进程退出码；进程未退出或读取异常时为 <c>-1</c>。</returns>
    private static int SafeExitCode(Process proc)
    {
        try
        {
            return proc.HasExited ? proc.ExitCode : -1;
        }
        catch
        {
            return -1;
        }
    }

    /// <summary>
    /// 以 Shell 方式启动外部程序（UseShellExecute=true 异步运行）。
    /// 供「系统工具」等快捷启动页面使用。
    /// </summary>
    /// <param name="filename">可执行文件或文档的路径 / 命令名。</param>
    /// <param name="arguments">命令行参数；传 <c>null</c> 视作空串。</param>
    /// <param name="workingDirectory">工作目录；<c>@system32</c> 表示系统目录，空串表示不指定。</param>
    /// <returns>成功返回 <c>{ launched: true }</c>；文件名为空或启动异常时返回错误码。</returns>
    public Task<string> ShellRun(string filename, string arguments, string workingDirectory = "")
    {
        if (string.IsNullOrWhiteSpace(filename))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidFile", string.Empty, "pages.host.errors.InvalidFile"));
        }

        try
        {
            ProcessStartInfo startInfo = new()
            {
                CreateNoWindow = false,
                UseShellExecute = true,
                RedirectStandardOutput = false,
                RedirectStandardError = false,
                FileName = filename,
                Arguments = arguments ?? string.Empty,
            };
            if (!string.IsNullOrWhiteSpace(workingDirectory))
            {
                startInfo.WorkingDirectory =
                    workingDirectory == "@system32"
                        ? Environment.GetFolderPath(Environment.SpecialFolder.System)
                        : workingDirectory;
            }

            Process.Start(startInfo)?.Dispose();
            return Task.FromResult(BridgeResult.OkJson(new { launched = true }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("LaunchFailed", ex.Message, "pages.host.detail.launchFailed", new { detail = ex.Message }));
        }
    }

    // 启动项管理（注册表核心）

    private const string StartupRunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupPoliciesRunKey = @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer\Run";
    private const string StartupWow64RunKey = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupApprovedKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string StartupApprovedRun32Key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32";

    /// <summary>
    /// 可执行文件扩展名（转录旧 <c>s_executeablePatterns</c>，用于解析命令行的真实路径）。
    /// </summary>
    private static readonly string[] StartupExecutablePatterns = { ".exe", ".lnk", ".ps1", ".cmd", ".bat" };

    /// <summary>
    /// 列出启动项。
    /// </summary>
    /// <returns>启动项数组，元素字段见 <see cref="StartupItemDto"/>。</returns>
    /// <remarks>
    /// 覆盖范围共 <b>5 组</b>
    /// （64 位视图的 <c>Run</c> 与 <c>Policies\Explorer\Run</c> 各挂 HKCU/HKLM，
    /// 32 位视图 <c>WOW6432Node\...\Run</c> 只有 HKLM），而非只读一条 <c>Run</c>。
    /// 禁用状态分处 <c>StartupApproved\Run</c>（64 位）与 <c>Run32</c>（32 位）。
    /// <para>
    /// 另有**过滤**：命令行的可执行路径解析不出来（或文件已不存在）的条目**不列出**。
    /// </para>
    /// </remarks>
    public Task<string> ListStartupItems() => Task.Run(ListStartupItemsCore);

    /// <summary>
    /// <see cref="ListStartupItems"/> 的实际工作（线程池执行）。
    /// </summary>
    /// <returns>启动项数组的桥接 JSON。</returns>
    private Task<string> ListStartupItemsCore()
    {
        var items = new List<StartupItemDto>();
        items.AddRange(ReadRunKey(Registry.CurrentUser, StartupRunKey, StartupApprovedKey, allUsers: false));
        items.AddRange(ReadRunKey(Registry.LocalMachine, StartupRunKey, StartupApprovedKey, allUsers: true));
        items.AddRange(ReadRunKey(Registry.CurrentUser, StartupPoliciesRunKey, StartupApprovedKey, allUsers: false));
        items.AddRange(ReadRunKey(Registry.LocalMachine, StartupPoliciesRunKey, StartupApprovedKey, allUsers: true));
        items.AddRange(ReadRunKey(Registry.LocalMachine, StartupWow64RunKey, StartupApprovedRun32Key, allUsers: true));
        return Task.FromResult(BridgeResult.OkJson(items));
    }

    /// <summary>
    /// 添加启动项（Run 键写字符串，name → commandLine）。
    /// </summary>
    /// <param name="name">启动项名称（即注册表值名）。</param>
    /// <param name="command">完整命令行。</param>
    /// <param name="allUsers">是否写入 HKLM（<c>"true"</c>）；否则写 HKCU。</param>
    /// <returns>成功返回 <c>{ added: true }</c>；名称或命令为空、写注册表失败时返回错误码。</returns>
    public Task<string> AddStartupItem(string name, string command, string allUsers)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(command))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.detail.nameCommandRequired"));
        }
        try
        {
            RegistryKey hive = ParseAllUsers(allUsers) ? Registry.LocalMachine : Registry.CurrentUser;
            using RegistryKey key = hive.CreateSubKey(StartupRunKey, writable: true)!;
            key.SetValue(name, command, RegistryValueKind.String);
            return Task.FromResult(BridgeResult.OkJson(new { added = true }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("RegistryFailed", ex.Message, "pages.host.detail.registryFailed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 修改启动项（删旧值 + 写新值 + 沿用启用状态）。
    /// </summary>
    /// <param name="oldName">原名称（定位要删的注册表值）。</param>
    /// <param name="oldAllUsers">原范围（决定去哪个配置单元删）。</param>
    /// <param name="oldRegistryPath">原注册表路径（可能来自 Policies\Explorer\Run 或 WOW6432Node）。</param>
    /// <param name="enabled">原有启用状态（转录：修改后沿用原状态）。</param>
    /// <param name="newName">新名称。</param>
    /// <param name="newPath">新程序路径（必须真实存在）。</param>
    /// <param name="newArguments">新启动参数（可为空）。</param>
    /// <param name="newAllUsers">新范围。</param>
    /// <returns>成功返回 <c>{ modified: true }</c>；参数缺失、目标文件不存在或写注册表失败时返回错误码。</returns>
    /// <remarks>
    /// 修改逻辑里的两处要点（避免写坏数据）：
    /// <list type="number">
    /// <item>命令行必须按「路径 + 参数」两段解析回填、保存时重建 ——
    ///       若把 <c>ModelItem.CmdLine</c>（<b>整条原始命令行</b>）当作"参数"再拼一次路径，
    ///       一次编辑会得到 <c>"C:\p\a.exe" "C:\p\a.exe" -x</c>（路径重复）。</item>
    /// <item>"路径不含空格且参数为空"时 <c>fullCommandLine</c> 必须写回路径本身，
    ///       留成<b>空串</b>写进注册表会静默清空启动项。</item>
    /// </list>
    /// 其余语义（校验路径存在、删旧值、改名时清旧禁用记录、新值固定写进 Run 键、沿用启用状态）均照旧。
    /// </remarks>
    public Task<string> ModifyStartupItem(
        string oldName,
        string oldAllUsers,
        string oldRegistryPath,
        string enabled,
        string newName,
        string newPath,
        string newArguments,
        string newAllUsers)
    {
        if (string.IsNullOrWhiteSpace(oldName) || string.IsNullOrWhiteSpace(newName))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.detail.nameRequired"));
        }
        if (string.IsNullOrWhiteSpace(newPath))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.detail.programPathRequired"));
        }
        if (!File.Exists(newPath))
        {
            return Task.FromResult(BridgeResult.FailJson("StartupFileNotFound", string.Empty, "pages.host.detail.startupFileNotExist", new { path = newPath }));
        }

        bool oldAll = ParseAllUsers(oldAllUsers);
        bool all = bool.TryParse(newAllUsers, out bool parsedAll) ? parsedAll : oldAll;
        string arguments = newArguments ?? string.Empty;
        string fullCommandLine = BuildStartupCommandLine(newPath, arguments);

        try
        {
            RegistryKey oldHive = oldAll ? Registry.LocalMachine : Registry.CurrentUser;
            string oldPath = string.IsNullOrWhiteSpace(oldRegistryPath) ? StartupRunKey : oldRegistryPath;

            // 1) 删旧值（目标可能不在 Run 键，必须按原路径删）
            using (RegistryKey? oldKey = oldHive.OpenSubKey(oldPath, writable: true))
            {
                oldKey?.DeleteValue(oldName, throwOnMissingValue: false);
            }

            // 2) 改名时一并清掉旧的禁用记录（否则 StartupApproved 里会留下孤儿项）
            if (!string.Equals(oldName, newName, StringComparison.Ordinal))
            {
                using RegistryKey? oldApprovedKey = oldHive.OpenSubKey(StartupApprovedKey, writable: true);
                oldApprovedKey?.DeleteValue(oldName, throwOnMissingValue: false);
            }

            // 3) 写新值：固定写进 Run 键
            RegistryKey newHive = all ? Registry.LocalMachine : Registry.CurrentUser;
            using (RegistryKey newKey = newHive.CreateSubKey(StartupRunKey, writable: true)!)
            {
                newKey.SetValue(newName, fullCommandLine, RegistryValueKind.String);
            }

            // 4) 沿用原启用状态
            using (RegistryKey approvedKey = newHive.CreateSubKey(StartupApprovedKey, writable: true)!)
            {
                byte[] bytes = new byte[12];
                bytes[0] = ParseEnabled(enabled) ? (byte)2 : (byte)3;
                approvedKey.SetValue(newName, bytes, RegistryValueKind.Binary);
            }

            return Task.FromResult(BridgeResult.OkJson(new { modified = true }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("RegistryFailed", ex.Message, "pages.host.detail.registryFailed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 拼启动项命令行：路径含空格才加引号，有参数则空格分隔。
    /// </summary>
    /// <param name="path">可执行文件路径。</param>
    /// <param name="arguments">启动参数；空串表示无参数。</param>
    /// <returns>可直接写入注册表的命令行字符串。</returns>
    private static string BuildStartupCommandLine(string path, string arguments)
    {
        string quoted = path.Contains(' ') ? $"\"{path}\"" : path;
        return string.IsNullOrEmpty(arguments) ? quoted : $"{quoted} {arguments}";
    }

    /// <summary>
    /// 打开注册表并定位到指定键。
    /// </summary>
    /// <remarks>
    /// 手法是老的 regedit 约定：把 <c>HKCU\...\Applets\Regedit\LastKey</c> 写成目标键的完整名，
    /// 再启动 regedit —— 它启动时会读这个值并自动展开到该位置。
    /// </remarks>
    /// <param name="address">完整注册表地址，如 <c>HKEY_CURRENT_USER\Software\...\Run</c>。也接受 <c>HKCU</c>/<c>HKLM</c>/<c>HKCR</c>/<c>HKU</c> 缩写（扫描结果与启动项页各自习惯不同）。</param>
    /// <returns>成功返回 <c>{ opened: true }</c>；地址为空、根键不认识或写注册表 / 启动 regedit 失败时返回错误码。</returns>
    public Task<string> OpenRegistryLocation(string address)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return Task.FromResult(BridgeResult.FailJson("NoRegistryPath", string.Empty, "pages.host.errors.NoRegistryPath"));
        }

        string normalized = NormalizeRegistryAddress(address);
        if (normalized.Length == 0)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidAddress", string.Empty, "pages.host.detail.registryAddress", new { address }));
        }

        try
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Applets\Regedit", writable: true)!;
            key.SetValue("LastKey", normalized, RegistryValueKind.String);

            Process.Start(new ProcessStartInfo("regedit") { UseShellExecute = true });
            return Task.FromResult(BridgeResult.OkJson(new { opened = true }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("RegistryFailed", ex.Message, "pages.host.detail.registryFailed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 把 <c>HKCU</c> 之类的缩写补成 regedit 认识的 <c>HKEY_*</c> 全名。
    /// </summary>
    /// <param name="address">待规范化的注册表地址（根键可写缩写）。</param>
    /// <returns>规范化后的地址；根键不认识时返回空串。</returns>
    private static string NormalizeRegistryAddress(string address)
    {
        int index = address.IndexOf('\\');
        string root = index >= 0 ? address[..index] : address;
        string rest = index >= 0 ? address[index..] : string.Empty;

        string? fullName = root.ToUpperInvariant() switch
        {
            "HKCU" or "HKEY_CURRENT_USER" => "HKEY_CURRENT_USER",
            "HKLM" or "HKEY_LOCAL_MACHINE" => "HKEY_LOCAL_MACHINE",
            "HKCR" or "HKEY_CLASSES_ROOT" => "HKEY_CLASSES_ROOT",
            "HKU" or "HKEY_USERS" => "HKEY_USERS",
            "HKCC" or "HKEY_CURRENT_CONFIG" => "HKEY_CURRENT_CONFIG",
            _ => null,
        };

        return fullName is null ? string.Empty : fullName + rest;
    }

    /// <summary>
    /// 打开文件的系统「属性」对话框。
    /// </summary>
    /// <param name="path">要打开属性的文件绝对路径；不存在时返回错误。</param>
    /// <returns>成功返回 <c>{ opened, dialogOpen }</c>（<c>fallback</c>/<c>reason</c> 表示走了降级路径）；失败时返回错误码。</returns>
    /// <remarks>
    /// 主路径走 <c>Shell.Application</c> COM 的 <c>ParseName(...).InvokeVerb("Properties")</c>，
    /// COM 失败则降级为 <c>explorer /select</c>。
    /// <para>
    /// 调用放在**独立 STA 线程**执行：
    /// 原因是"属性"对话框是模态 UI，直接在 UI 线程调用会把整个 WebView2 卡住。
    /// 对外表现（弹出的对话框）不变。
    /// </para>
    /// </remarks>
    public Task<string> ShowFileProperties(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return Task.FromResult(BridgeResult.FailJson("FileNotFound", string.Empty, "pages.host.errors.FileNotFound"));
        }

        string? comError = null;
        var worker = new Thread(() =>
        {
            try
            {
                Type? shellType = Type.GetTypeFromProgID("Shell.Application");
                if (shellType is null)
                {
                    throw new InvalidOperationException("Shell.Application ProgID unavailable");
                }

                dynamic shell = Activator.CreateInstance(shellType)!;
                string? folder = Path.GetDirectoryName(path);
                string file = Path.GetFileName(path);
                dynamic? ns = shell.NameSpace(folder);
                dynamic? item = ns?.ParseName(file);
                if (item is null)
                {
                    throw new InvalidOperationException("Shell.Application ParseName returned null");
                }
                item.InvokeVerb("Properties");
            }
            catch (Exception ex)
            {
                comError = ex.Message;
            }
        })
        {
            IsBackground = true,
        };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();

        // 等一会儿：COM 若立刻失败就能拿到原因；若对话框已弹出则该线程会一直阻塞（属正常）
        bool finished = worker.Join(TimeSpan.FromMilliseconds(2000));
        if (comError is not null)
        {
            // 降级路径：explorer /select
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
                return Task.FromResult(BridgeResult.OkJson(new { opened = true, fallback = true, reason = comError }));
            }
            catch (Exception ex)
            {
                return Task.FromResult(BridgeResult.FailJson("ShellFailed", string.Empty, "pages.host.detail.shellFailed", new { com = comError, detail = ex.Message }));
            }
        }
        return Task.FromResult(BridgeResult.OkJson(new { opened = true, dialogOpen = !finished }));
    }

    /// <summary>
    /// 读取文件的详细信息（名称、大小、时间戳等）。
    /// </summary>
    /// <param name="path">要读取的文件路径。</param>
    /// <returns>文件详情对象（字段见 <see cref="FileDetailsDto"/>）；路径为空或读取异常时返回错误码。</returns>
    public Task<string> GetFileDetails(string path) => Task.Run(() => GetFileDetailsCore(path));

    /// <summary>
    /// <see cref="GetFileDetails"/> 的实际工作（线程池执行）。
    /// </summary>
    /// <param name="path">要读取的文件路径。</param>
    /// <returns>文件详情对象的桥接 JSON。</returns>
    private Task<string> GetFileDetailsCore(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.detail.pathEmpty"));
        }
        try
        {
            var fi = new FileInfo(path);
            FileVersionInfo vi = FileVersionInfo.GetVersionInfo(path);
            var details = new FileDetailsDto
            {
                FileType = GetFileTypeCode(path),
                FileVersion = vi.FileVersion ?? string.Empty,
                ProductName = vi.ProductName ?? string.Empty,
                ProductVersion = vi.ProductVersion ?? string.Empty,
                LegalCopyright = vi.LegalCopyright ?? string.Empty,
                Language = vi.Language ?? string.Empty,
                OriginalFilename = vi.OriginalFilename ?? string.Empty,
                Description = vi.FileDescription ?? string.Empty,
                Location = path,
                Size = FormatSize(fi.Length),
                CreationTime = fi.CreationTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                LastWriteTime = fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                LastAccessTime = fi.LastAccessTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                IsReadOnly = fi.IsReadOnly,
            };
            return Task.FromResult(BridgeResult.OkJson(details));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("FileDetailsFailed", ex.Message, "pages.host.detail.fileDetailsFailed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 取文件类型的**受控标识**（exe/dll/lnk/bat/扩展名/unknown）——文案由前端词条渲染。
    /// </summary>
    /// <param name="filePath">文件路径（仅用其扩展名）。</param>
    /// <returns>受控标识：<c>exe</c>/<c>dll</c>/<c>lnk</c>/<c>bat</c>/去点扩展名/<c>unknown</c>。</returns>
    private static string GetFileTypeCode(string filePath)
    {
        string extension = Path.GetExtension(filePath).ToLowerInvariant();
        return extension switch
        {
            ".exe" => "exe",
            ".dll" => "dll",
            ".lnk" => "lnk",
            ".bat" or ".cmd" => "bat",
            _ => extension.Length > 1 ? extension[1..] : "unknown",
        };
    }

    /// <summary>
    /// 删除启动项（Run 键删值）。
    /// </summary>
    /// <param name="name">启动项名称（注册表值名）。</param>
    /// <param name="allUsers">是否操作 HKLM（<c>"true"</c>）；否则 HKCU。</param>
    /// <returns>返回 <c>{ deleted }</c>：删到为 <c>true</c>，键或值不存在为 <c>false</c>；写注册表失败返回错误码。</returns>
    public Task<string> DeleteStartupItem(string name, string allUsers)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.detail.nameRequired"));
        }
        try
        {
            RegistryKey hive = ParseAllUsers(allUsers) ? Registry.LocalMachine : Registry.CurrentUser;
            using RegistryKey? key = hive.OpenSubKey(StartupRunKey, writable: true);
            if (key is null)
            {
                return Task.FromResult(BridgeResult.OkJson(new { deleted = false }));
            }
            key.DeleteValue(name, throwOnMissingValue: false);
            return Task.FromResult(BridgeResult.OkJson(new { deleted = true }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("RegistryFailed", ex.Message, "pages.host.detail.registryFailed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 启用/禁用启动项（StartupApproved 键写 binary，首字节 2=启用 3=禁用）。
    /// </summary>
    /// <param name="name">启动项名称（注册表值名）。</param>
    /// <param name="allUsers">是否操作 HKLM（<c>"true"</c>）；否则 HKCU。</param>
    /// <param name="enabled"><c>"true"</c> 表示启用，其余表示禁用。</param>
    /// <returns>成功返回 <c>{ updated: true }</c>；名称为空或写注册表失败时返回错误码。</returns>
    public Task<string> SetStartupEnabled(string name, string allUsers, string enabled)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.detail.nameRequired"));
        }
        try
        {
            RegistryKey hive = ParseAllUsers(allUsers) ? Registry.LocalMachine : Registry.CurrentUser;
            using RegistryKey key = hive.CreateSubKey(StartupApprovedKey, writable: true)!;
            byte[] bytes = new byte[12];
            bytes[0] = ParseEnabled(enabled) ? (byte)2 : (byte)3;
            key.SetValue(name, bytes, RegistryValueKind.Binary);
            return Task.FromResult(BridgeResult.OkJson(new { updated = true }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("RegistryFailed", ex.Message, "pages.host.detail.registryFailed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 把前端传入的开关字符串解析成布尔值（无法解析按 <c>false</c> 处理）。
    /// </summary>
    /// <param name="enabled">布尔字面量字符串，如 <c>"true"</c> / <c>"false"</c>。</param>
    /// <returns>仅当能解析为 <c>true</c> 时返回 <c>true</c>。</returns>
    private static bool ParseEnabled(string enabled) =>
        bool.TryParse(enabled, out bool value) && value;

    /// <summary>
    /// 读取一条 Run 键下的全部启动项，并合并 StartupApproved 的启用状态。
    /// </summary>
    /// <param name="hive">配置单元（HKCU 或 HKLM）。</param>
    /// <param name="runKeyPath">Run 键相对路径。</param>
    /// <param name="approvedKeyPath">对应的 StartupApproved 键相对路径。</param>
    /// <param name="allUsers">该键是否属于「所有用户」范围。</param>
    /// <returns>解析出可执行文件路径的启动项列表；键不存在时返回空列表。</returns>
    private static List<StartupItemDto> ReadRunKey(RegistryKey hive, string runKeyPath, string approvedKeyPath, bool allUsers)
    {
        var items = new List<StartupItemDto>();
        using RegistryKey? runKey = hive.OpenSubKey(runKeyPath);
        if (runKey is null)
        {
            return items;
        }

        Dictionary<string, bool> disabled = ReadDisabledMap(hive, approvedKeyPath);
        foreach (string name in runKey.GetValueNames())
        {
            string command = runKey.GetValue(name) as string ?? string.Empty;

            // 转录旧 GetStartups 的过滤：解析不出「真实存在的可执行文件」就不列出
            string executablePath = ExtractExecutablePath(command);
            if (string.IsNullOrWhiteSpace(executablePath))
            {
                continue;
            }

            bool isDisabled = disabled.TryGetValue(name, out bool d) && d;
            items.Add(new StartupItemDto
            {
                Name = name,
                Command = command,
                Path = executablePath,
                RegistryPath = runKeyPath,
                AllUsers = allUsers,
                Enabled = !isDisabled,
            });
        }
        return items;
    }

    /// <summary>
    /// 读 StartupApproved 键，返回「名称 → 是否禁用」映射（转录 CheckIfDisabled：首字节 3 = 禁用）。
    /// </summary>
    /// <param name="hive">配置单元（HKCU 或 HKLM）。</param>
    /// <param name="approvedKeyPath">StartupApproved 键的相对路径。</param>
    /// <returns>值名 → 是否禁用的映射（键不存在时为空字典）。</returns>
    private static Dictionary<string, bool> ReadDisabledMap(RegistryKey hive, string approvedKeyPath)
    {
        var result = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        using RegistryKey? approved = hive.OpenSubKey(approvedKeyPath);
        if (approved is null)
        {
            return result;
        }
        foreach (string name in approved.GetValueNames())
        {
            byte[]? bytes = approved.GetValue(name) as byte[];
            bool disabled = bytes is not null && bytes.Length >= 1 && bytes[0] == 3;
            result[name] = disabled;
        }
        return result;
    }

    /// <summary>
    /// 转录旧 <c>StartupRegistryService.ExtractPath</c>：从命令行里挑出可执行文件路径。
    /// </summary>
    /// <param name="commandLine">注册表里的原始命令行。</param>
    /// <returns>可执行文件路径；解析不出或文件不存在时返回空串。</returns>
    /// <remarks>
    /// 规则（逐条照抄，含怪癖）：先 trim 前导空格；以引号开头则**逐段**用双引号切开依次尝试
    /// （因为命令行可能形如 <c>"a b.exe" -x "c.exe"</c>）；否则先试 <c>" -"</c> 前的片段、
    /// 再试整串。任何一段都解析不出就返回空串。
    /// </remarks>
    private static string ExtractExecutablePath(string commandLine)
    {
        try
        {
            if (commandLine.StartsWith(' '))
            {
                commandLine = commandLine.Trim();
            }

            if (commandLine.StartsWith('"'))
            {
                foreach (string part in commandLine.Split('"'))
                {
                    string? path = ResolveExistingFile(part);
                    if (path is not null)
                    {
                        return path;
                    }
                }
            }
            else
            {
                int dashIndex = commandLine.IndexOf(" -", StringComparison.Ordinal);
                if (dashIndex > 0)
                {
                    string? trimmed = ResolveExistingFile(commandLine[..dashIndex]);
                    if (trimmed is not null)
                    {
                        return trimmed;
                    }
                }

                string? direct = ResolveExistingFile(commandLine);
                if (direct is not null)
                {
                    return direct;
                }
            }
        }
        catch
        {
            return string.Empty;
        }
        return string.Empty;
    }

    /// <summary>
    /// 转录旧 <c>GetFilePath</c>：直接存在就用；否则查 PATH；再不然试着补可执行扩展名。
    /// </summary>
    /// <param name="source">待解析的路径片段（可为裸命令名）。</param>
    /// <returns>真实存在的文件绝对路径；都找不到时返回 <c>null</c>。</returns>
    private static string? ResolveExistingFile(string source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return null;
        }
        try
        {
            if (File.Exists(source))
            {
                return source;
            }

            // 不含盘符的裸文件名 → 到 PATH 里找
            if (!source.Contains(':'))
            {
                string? pathEnv = Environment.GetEnvironmentVariable("PATH");
                if (pathEnv is not null)
                {
                    foreach (string dir in pathEnv.Split(';'))
                    {
                        string candidate = (dir + "\\" + source).Replace("\\\\", "\\");
                        if (File.Exists(candidate))
                        {
                            return candidate;
                        }
                    }
                }
                return null;
            }

            // 含盘符但文件不存在 → 试着补扩展名（"尽力而为"）
            foreach (string pattern in StartupExecutablePatterns)
            {
                int index = source.IndexOf(pattern, StringComparison.OrdinalIgnoreCase);
                if (index > 0)
                {
                    string trimmed = source[..index] + pattern;
                    if (File.Exists(trimmed))
                    {
                        return trimmed;
                    }
                }

                string appended = source + pattern;
                if (File.Exists(appended))
                {
                    return appended;
                }
            }
        }
        catch
        {
            return null;
        }
        return null;
    }

    /// <summary>
    /// 把「是否所有用户」的字符串解析成布尔值（无法解析按 <c>false</c> 处理，即当前用户）。
    /// </summary>
    /// <param name="allUsers">布尔字面量字符串，如 <c>"true"</c> / <c>"false"</c>。</param>
    /// <returns>仅当能解析为 <c>true</c> 时返回 <c>true</c>。</returns>
    private static bool ParseAllUsers(string allUsers) =>
        bool.TryParse(allUsers, out bool value) && value;

    // 注册表扫描（纯 Microsoft.Win32.Registry BCL）

    /// <summary>
    /// 当前正在进行的注册表扫描的取消源（「停止」按钮 / 关闭页面时用）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 为什么不用 <see cref="CancelableJobs"/>：它的 <c>Complete(域)</c> 只按域清标志，
    /// 而本域是「立即返回 taskId、后台线程跑」——「开始新一轮」与「上一轮退出」天然跨线程并发，
    /// 上一轮的 finally 会把新一轮的「运行中」误清成 false，导致停止按钮失灵。
    /// 用 CTS 引用本身做身份判定（<see cref="Interlocked.CompareExchange{T}(ref T, T, T)"/>）才能精确到这一轮。
    /// </para>
    /// <para>
    /// <see cref="Interlocked.Exchange{T}(ref T, T)"/>：换入新 CTS 与取走旧 CTS 之间没有窗口，
    /// 用户连点「开始 / 停止」不会漏掉一个扫描线程。
    /// </para>
    /// </remarks>
    private static CancellationTokenSource? _registryScanCts;

    /// <summary>
    /// 异步扫描注册表，按关键字匹配值名/值数据。结果经 <c>registryscan.result</c> / <c>registryscan.done</c> 回推。
    /// rootsJson 形如 <c>["HKCU","HKLM","HKCR","HKU"]</c>。
    /// </summary>
    /// <param name="keyword">匹配关键字（对值名与值数据做「包含」匹配，忽略大小写）。</param>
    /// <param name="rootsJson">要扫描的根键 JSON 数组，支持 <c>HKCU</c>/<c>HKLM</c>/<c>HKCR</c>/<c>HKU</c>。</param>
    /// <returns>受理成功返回 <c>{ taskId }</c>；关键字为空、根键全不认识或 JSON 非法时返回错误码。</returns>
    public Task<string> ScanRegistryStart(string keyword, string rootsJson)
    {
        if (string.IsNullOrWhiteSpace(keyword))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidKeyword", string.Empty, "pages.host.errors.InvalidKeyword"));
        }

        RegistryKey[] roots;
        try
        {
            var names = BridgeJson.Deserialize<string[]>(rootsJson) ?? Array.Empty<string>();
            var list = new List<RegistryKey>();
            foreach (string name in names)
            {
                RegistryKey? key = name.ToUpperInvariant() switch
                {
                    "HKCU" => Registry.CurrentUser,
                    "HKLM" => Registry.LocalMachine,
                    "HKCR" => Registry.ClassesRoot,
                    "HKU" => Registry.Users,
                    _ => null,
                };
                if (key is not null) list.Add(key);
            }
            roots = list.ToArray();
        }
        catch (System.Text.Json.JsonException)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.detail.paramInvalid"));
        }

        if (roots.Length == 0)
        {
            return Task.FromResult(BridgeResult.FailJson("NoRoot", string.Empty, "pages.host.errors.NoRoot"));
        }

        string taskId = Guid.NewGuid().ToString("N");
        var cts = new CancellationTokenSource();
        // 换入新 CTS 并取消上一轮（重复点「开始」不该留下两个线程同时扫全表，那是分钟级 CPU 占用）
        CancellationTokenSource? previous = Interlocked.Exchange(ref _registryScanCts, cts);
        if (previous is not null)
        {
            try
            {
                previous.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // 上一轮刚好收尾释放了，等同已结束
            }
            // 不在这里 Dispose：上一轮线程还要读自己的 token 判断是否被取消，由它的 finally 释放
        }

        _ = Task.Run(() => ScanRegistryCore(taskId, keyword, roots, cts));

        return Task.FromResult(BridgeResult.OkJson(new { taskId }));
    }

    /// <summary>
    /// 取消正在进行的注册表扫描（前端「停止」/ 关闭页面时调用）。
    /// </summary>
    /// <returns>返回 <c>{ cancelled }</c>：取消到进行中的扫描为 <c>true</c>，无任务在跑为 <c>false</c>。</returns>
    /// <remarks>
    /// 幂等：没有任务在跑时返回 <c>cancelled=false</c>，调用方无需报错。
    /// 取消后宿主仍会回推一次 <c>registryscan.done</c>（带 <c>cancelled=true</c>），
    /// 前端据此收尾，页面不会停在「扫描中」。
    /// </remarks>
    public Task<string> ScanRegistryCancel()
    {
        CancellationTokenSource? cts = Interlocked.Exchange(ref _registryScanCts, null);
        if (cts is null)
        {
            return Task.FromResult(BridgeResult.OkJson(new { cancelled = false }));
        }

        bool cancelled = false;
        try
        {
            cts.Cancel();
            cancelled = true;
        }
        catch (ObjectDisposedException)
        {
            // 扫描刚好自然结束并释放了 CTS
        }
        return Task.FromResult(BridgeResult.OkJson(new { cancelled }));
    }

    /// <summary>
    /// 逐个根键遍历注册表，结束（完成 / 取消 / 异常）时统一回推 done 事件。
    /// </summary>
    /// <param name="taskId">任务标识。</param>
    /// <param name="keyword">匹配关键字。</param>
    /// <param name="roots">待扫描的根键。</param>
    /// <param name="cts">本轮的取消源（既是身份标识，也是取消通道）。</param>
    private void ScanRegistryCore(string taskId, string keyword, RegistryKey[] roots, CancellationTokenSource cts)
    {
        int count = 0;
        bool cancelled;
        try
        {
            CancellationToken token = cts.Token;
            foreach (RegistryKey root in roots)
            {
                if (token.IsCancellationRequested)
                {
                    break;
                }
                try
                {
                    using (root)
                    {
                        ScanRegistryKey(root, root.Name, keyword, taskId, token, ref count);
                    }
                }
                catch (Exception)
                {
                }
            }
        }
        finally
        {
            // 只有「自己仍是当前扫描」才清空：否则会把后来那一轮的取消源抹掉，停止按钮从此失灵
            Interlocked.CompareExchange(ref _registryScanCts, null, cts);
            cancelled = cts.IsCancellationRequested;
            cts.Dispose();

            _eventHub.Publish(HostMessageNames.RegistryScanDone, new { taskId, count, cancelled });
        }
    }

    /// <summary>
    /// 递归扫描一个注册表键（值名 / 值数据匹配 <paramref name="keyword"/>）。
    /// </summary>
    /// <param name="key">当前键。</param>
    /// <param name="address">当前键的完整路径（回推结果时展示）。</param>
    /// <param name="keyword">匹配关键字。</param>
    /// <param name="taskId">任务标识。</param>
    /// <param name="token">取消令牌。</param>
    /// <param name="count">命中计数器（引用传递，递归共用）。</param>
    private void ScanRegistryKey(RegistryKey key, string address, string keyword, string taskId, CancellationToken token, ref int count)
    {
        // 每层入口检查：注册表树深、节点极多，只在根键层检查会让「停止」迟钝十几秒
        if (token.IsCancellationRequested)
        {
            return;
        }
        try
        {
            foreach (string valueName in key.GetValueNames())
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }
                string valueData = key.GetValue(valueName, string.Empty)?.ToString() ?? string.Empty;
                if (valueName.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                    valueData.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                {
                    count++;
                    _eventHub.Publish(HostMessageNames.RegistryScanResult, new
                    {
                        taskId,
                        address,
                        valueName,
                        valueData,
                    });
                }
            }

            foreach (string subKeyName in key.GetSubKeyNames())
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }
                using RegistryKey? subKey = key.OpenSubKey(subKeyName);
                if (subKey is not null)
                {
                    ScanRegistryKey(subKey, $"{address}\\{subKeyName}", keyword, taskId, token, ref count);
                }
            }
        }
        catch (Exception)
        {
            // 无权限/键被删除时跳过
        }
    }

    /// <summary>
    /// 删除一个注册表值（address 形如 HKEY_CURRENT_USER\...\Key）。
    /// </summary>
    /// <param name="address">注册表键的完整路径，如 <c>HKEY_CURRENT_USER\Software\...\Run</c>（须为全名，不接受缩写）。</param>
    /// <param name="valueName">要删除的值名。</param>
    /// <returns>返回 <c>{ deleted }</c>：删到为 <c>true</c>，键或值不存在为 <c>false</c>；参数非法或写注册表失败时返回错误码。</returns>
    public Task<string> DeleteRegistryValue(string address, string valueName)
    {
        if (string.IsNullOrWhiteSpace(address) || string.IsNullOrWhiteSpace(valueName))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.detail.registryKeyRequired"));
        }

        try
        {
            int idx = address.IndexOf('\\');
            string rootName = idx >= 0 ? address.Substring(0, idx) : address;
            string keyPath = idx >= 0 ? address.Substring(idx + 1) : string.Empty;

            RegistryKey? root = rootName.ToUpperInvariant() switch
            {
                "HKEY_LOCAL_MACHINE" => Registry.LocalMachine,
                "HKEY_CURRENT_USER" => Registry.CurrentUser,
                "HKEY_CLASSES_ROOT" => Registry.ClassesRoot,
                "HKEY_USERS" => Registry.Users,
                _ => null,
            };

            if (root is null || string.IsNullOrEmpty(keyPath))
            {
                return Task.FromResult(BridgeResult.FailJson("InvalidAddress", string.Empty, "pages.host.detail.registryAddress", new { address }));
            }

            using RegistryKey? key = root.OpenSubKey(keyPath, writable: true);
            if (key is null)
            {
                return Task.FromResult(BridgeResult.OkJson(new { deleted = false }));
            }
            key.DeleteValue(valueName, throwOnMissingValue: false);
            return Task.FromResult(BridgeResult.OkJson(new { deleted = true }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("RegistryFailed", ex.Message, "pages.host.detail.registryFailed", new { detail = ex.Message }));
        }
    }

    // 进程管理（简化：Process.GetProcesses 而非 WMI）

    /// <summary>
    /// 列出系统进程（id / 名称 / 路径 / 内存字节 / 命令行）。
    /// </summary>
    /// <returns>进程数组（按内存降序），元素字段见 <see cref="ProcessInfoDto"/>；枚举整体失败时返回错误码。</returns>
    /// <remarks>
    /// 走 <c>Task.Run</c>：本条要做 370+ 次 <c>MainModule</c> 与 PEB 读取
    /// （命令行见 <see cref="ProcessCommandLine"/>），实测几百毫秒。COM 宿主对象的方法体
    /// 是在 UI 线程上执行的，同步跑完会把主窗口连同 WebView 一起冻住。
    /// </remarks>
    public Task<string> ListProcesses()
    {
        return Task.Run(() =>
        {
            try
            {
                Process[] all = Process.GetProcesses();

                // 先建 id → 名称 字典：父进程已退出时查不到，此时只显示 PID 不显示名称。
                // 必须提前建表 —— 逐项去 GetProcessById 会多几百次句柄打开，实测慢一倍。
                var nameById = new Dictionary<int, string>(all.Length);
                foreach (Process item in all)
                {
                    try { nameById[item.Id] = item.ProcessName; } catch { }
                }

                var items = all
                    .Select(p =>
                    {
                        long memory = 0;
                        try { memory = p.WorkingSet64; } catch { }
                        string path = "";
                        try { path = p.MainModule?.FileName ?? ""; } catch { }

                        // 命令行读不到时返回空串（权限不足的系统/他人进程），不抛异常
                        string commandLine = ProcessCommandLine.Read(p.Id);

                        // 父进程与启动时间同属「权限不足就降级」的信息，失败一律回默认值
                        int parentId = ProcessParent.Read(p.Id);
                        string parentName = parentId > 0 && nameById.TryGetValue(parentId, out string? pn) ? pn ?? "" : "";
                        long startTimeMs = 0;
                        try { startTimeMs = new DateTimeOffset(p.StartTime).ToUnixTimeMilliseconds(); } catch { }

                        return new ProcessInfoDto
                        {
                            Id = p.Id,
                            Name = p.ProcessName,
                            Path = path,
                            Memory = memory,
                            CommandLine = commandLine,
                            ParentId = parentId,
                            ParentName = parentName,
                            StartTimeMs = startTimeMs,
                        };
                    })
                    .OrderByDescending(x => x.Memory)
                    .ToList();

                return BridgeResult.OkJson(items);
            }
            catch (Exception ex)
            {
                return BridgeResult.FailJson("ListFailed", ex.Message, "pages.host.detail.listFailed", new { detail = ex.Message });
            }
        });
    }

    /// <summary>
    /// 结束指定进程。
    /// </summary>
    /// <param name="pid">目标进程 ID（十进制字符串）。</param>
    /// <returns>成功返回 <c>{ killed: true }</c>；PID 非法、进程不存在或结束失败时返回错误码。</returns>
    public Task<string> KillProcess(string pid)
    {
        if (!int.TryParse(pid, out int processId))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidPid", string.Empty, "pages.host.errors.InvalidPid"));
        }
        try
        {
            using Process? process = Process.GetProcessById(processId);
            if (process is null)
            {
                return Task.FromResult(BridgeResult.FailJson("NotFound", string.Empty, "pages.host.detail.processNotFound", new { pid = processId }));
            }
            process.Kill();
            return Task.FromResult(BridgeResult.OkJson(new { killed = true }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("KillFailed", ex.Message, "pages.host.detail.killFailed", new { detail = ex.Message }));
        }
    }

    // 远程桌面连接

    /// <summary>
    /// 保存凭据并启动 mstsc 连接远程桌面（兼容旧三参数签名）。
    /// </summary>
    /// <param name="host">远程主机名或 IP，可含 <c>:端口</c>。</param>
    /// <param name="username">登录用户名。</param>
    /// <param name="password">登录密码，经 Credential Manager 写入，不经过命令行。</param>
    /// <returns>成功返回 <c>{ connected: true }</c>；主机为空、凭据保存失败或启动 mstsc 失败时返回错误码。</returns>
    /// <remarks>
    /// 保留旧签名给既有调用方；内部统一走 <see cref="ConnectRdpEx"/>，
    /// 避免两处各自维护凭据写入逻辑（DRY）。
    /// </remarks>
    public Task<string> ConnectRdp(string host, string username, string password)
    {
        string payload = JsonSerializer.Serialize(new
        {
            host,
            port = 3389,
            domain = string.Empty,
            userName = username,
            password,
            saveCredential = true,
        });
        return ConnectRdpEx(payload);
    }

    // 软件管理（保留「列装 + 卸载」核心：纯 Microsoft.Win32.Registry BCL + Process）；
    // 图标来源（DisplayIcon / MSI ProductIcon）已补回 —— 见 ResolveAppIconSource，
    // 像素提取走 native.GetFileIcons。
    // 仍简化：目录体积递归扫描（EstimatedSize 足够）、残留扫描（IResidualScanner）。

    private const string UninstallSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string UninstallWowSubKey = @"SOFTWARE\Wow6432Node\Microsoft\Windows\CurrentVersion\Uninstall";

    /// <summary>
    /// 列出已安装软件（HKLM/HKCU × Uninstall/Wow6432Node，去重后按名称排序）。
    /// </summary>
    /// <returns>已安装软件数组（按名称排序、按 Id 去重），元素字段见 <see cref="InstalledAppDto"/>。</returns>
    public Task<string> ListInstalledApps() => Task.Run(ListInstalledAppsCore);

    /// <summary>
    /// <see cref="ListInstalledApps"/> 的实际工作（线程池执行）。
    /// </summary>
    /// <returns>已安装软件数组的桥接 JSON。</returns>
    private Task<string> ListInstalledAppsCore()
    {
        var items = new List<InstalledAppDto>();
        ScanUninstallRoot(Registry.LocalMachine, UninstallSubKey, items);
        ScanUninstallRoot(Registry.CurrentUser, UninstallSubKey, items);
        ScanUninstallRoot(Registry.LocalMachine, UninstallWowSubKey, items);
        ScanUninstallRoot(Registry.CurrentUser, UninstallWowSubKey, items);

        // 按 Id（SHA256）去重，同名/同路径的 64 位 + 32 位视图只留一条
        var distinct = items
            .GroupBy(x => x.Id, StringComparer.Ordinal)
            .Select(g => g.First())
            .OrderBy(x => x.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        return Task.FromResult(BridgeResult.OkJson(distinct));
    }

    /// <summary>
    /// 启动卸载程序（cmd /c 运行注册表 UninstallString，异步不等待）。
    /// </summary>
    /// <param name="uninstallString">注册表 <c>UninstallString</c> 原文。</param>
    /// <returns>成功返回 <c>{ launched: true }</c>（不等待卸载完成）；命令为空或启动失败时返回错误码。</returns>
    public Task<string> UninstallApp(string uninstallString)
    {
        if (string.IsNullOrWhiteSpace(uninstallString))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.detail.uninstallCommandRequired"));
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c {uninstallString}",
                UseShellExecute = false,
                CreateNoWindow = true,
            })?.Dispose();
            return Task.FromResult(BridgeResult.OkJson(new { launched = true }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("LaunchFailed", ex.Message, "pages.host.detail.launchFailed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 遍历 Uninstall 键下的每个子键，把有效条目追加到 <paramref name="items"/>。
    /// </summary>
    /// <param name="hive">配置单元（HKCU 或 HKLM）。</param>
    /// <param name="subKeyPath">Uninstall 键相对路径（64 位视图或 Wow6432Node 视图）。</param>
    /// <param name="items">结果收集列表，按引用追加，不做去重。</param>
    private static void ScanUninstallRoot(RegistryKey hive, string subKeyPath, List<InstalledAppDto> items)
    {
        using RegistryKey? root = hive.OpenSubKey(subKeyPath);
        if (root is null)
        {
            return;
        }

        foreach (string subKeyName in root.GetSubKeyNames())
        {
            try
            {
                using RegistryKey? subKey = root.OpenSubKey(subKeyName);
                if (subKey is null)
                {
                    continue;
                }

                string displayName = subKey.GetValue("DisplayName") as string ?? string.Empty;
                string uninstallString = subKey.GetValue("UninstallString") as string ?? string.Empty;
                if (string.IsNullOrEmpty(displayName) || string.IsNullOrEmpty(uninstallString))
                {
                    continue;
                }

                string installLocation = subKey.GetValue("InstallLocation") as string ?? string.Empty;
                if (string.IsNullOrEmpty(installLocation))
                {
                    try
                    {
                        installLocation = Path.GetDirectoryName(uninstallString.Replace("\"", "")) ?? string.Empty;
                    }
                    catch
                    {
                        installLocation = string.Empty;
                    }
                }
                bool isMsi = uninstallString.IndexOf("MsiExec.exe", StringComparison.OrdinalIgnoreCase) >= 0;
                if (string.IsNullOrEmpty(installLocation) && !isMsi)
                {
                    continue; // 安装位置为空且非 MSI → 丢弃
                }

                installLocation = installLocation.Trim().Replace("\"", "");

                string version = subKey.GetValue("DisplayVersion") as string ?? string.Empty;
                string publisher = subKey.GetValue("Publisher") as string ?? string.Empty;
                bool isSystem = subKey.GetValue("SystemComponent") is int sysComponent && sysComponent == 1;

                string installDate = string.Empty;
                string rawDate = subKey.GetValue("InstallDate") as string ?? string.Empty;
                if (!string.IsNullOrEmpty(rawDate) &&
                    DateTime.TryParseExact(rawDate, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dt))
                {
                    installDate = dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                }

                long sizeBytes = 0;
                if (subKey.GetValue("EstimatedSize") is int estimated && estimated > 0)
                {
                    sizeBytes = (long)estimated * 1024;
                }

                items.Add(new InstalledAppDto
                {
                    Id = GenerateAppId(installLocation, displayName),
                    DisplayName = displayName,
                    DisplayVersion = version,
                    Publisher = publisher,
                    InstallLocation = installLocation,
                    InstallDate = installDate,
                    SizeBytes = sizeBytes,
                    Size = FormatSize(sizeBytes),
                    IsSystem = isSystem,
                    UninstallString = uninstallString,
                    IconPath = ResolveAppIconSource(subKey, subKeyName, uninstallString),
                });
            }
            catch
            {
                // 无权限 / 键损坏时跳过
            }
        }
    }

    /// <summary>
    /// 取软件的图标来源路径（转录旧 <c>PeekAppListService.GetIconPath</c>）：
    /// 优先注册表 <c>DisplayIcon</c>，为空且是 MSI 包时回退 MSI 的 <c>ProductIcon</c>。
    /// </summary>
    /// <param name="subKey">该软件的 Uninstall 子键。</param>
    /// <param name="subKeyName">子键名（MSI 场景下即产品码）。</param>
    /// <param name="uninstallString">卸载命令行（用于判断是否为 MSI 安装）。</param>
    /// <returns>图标来源路径（已去引号与索引、已展开环境变量）；解析不到时为空串。</returns>
    /// <remarks>
    /// 这里<b>只解析来源、不提取像素</b> —— 真正取图交给 <c>native.GetFileIcons</c>。
    /// 列表接口不该为上百个软件各做一次 GDI+ 提取（那是"刷新软件列表要等好几秒"的根源）。
    /// </remarks>
    private static string ResolveAppIconSource(RegistryKey subKey, string subKeyName, string uninstallString)
    {
        string raw = subKey.GetValue("DisplayIcon") as string ?? string.Empty;

        if (string.IsNullOrEmpty(raw) &&
            uninstallString.Contains("MsiExec.exe", StringComparison.OrdinalIgnoreCase))
        {
            raw = ReadMsiProductIcon(subKeyName);
        }

        return FileIconExtractor.Resolve(raw);
    }

    /// <summary>
    /// 读取 MSI 安装包的 <c>ProductIcon</c>（<c>DisplayIcon</c> 缺失时的回退）。
    /// </summary>
    /// <param name="productCode">MSI 产品码（Uninstall 子键名）。</param>
    /// <returns><c>ProductIcon</c> 原值；读取失败或 msi.dll 不可用时为空串。</returns>
    private static string ReadMsiProductIcon(string productCode)
    {
        const uint ErrorSuccess = 0;
        const int BufferChars = 1024;

        var buffer = new StringBuilder(BufferChars);
        uint capacity = BufferChars;
        try
        {
            // 容量按**字符数（含结尾 \0）**传入，属 in/out：不够时返回 ERROR_MORE_DATA 并写回所需容量。
            // 故先给一个够大的缓冲；失败就当没有图标——列表页不值得为一张图多跑一次 P/Invoke。
            return NativeMethods.MsiGetProductInfoW(productCode, "ProductIcon", buffer, ref capacity) == ErrorSuccess
                ? buffer.ToString()
                : string.Empty;
        }
        catch
        {
            // msi.dll 不可用（极精简的系统镜像）
            return string.Empty;
        }
    }

    /// <summary>
    /// 转录 PeekAppListService.GenerateId：SHA256(installLocation.ToUpper + displayName.ToUpper)。
    /// </summary>
    /// <param name="installation">安装目录。</param>
    /// <param name="displayName">软件显示名。</param>
    /// <returns>64 位小写十六进制的 SHA256 摘要，作为软件唯一 Id。</returns>
    private static string GenerateAppId(string installation, string displayName)
    {
        installation = installation.ToUpperInvariant();
        displayName = displayName.ToUpperInvariant();
        string text;
        try
        {
            text = Path.Combine(installation, displayName);
            text = text.Replace("/", "\\");
        }
        catch
        {
            text = installation + displayName;
        }

        using System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create();
        byte[] bytes = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(text));
        var sb = new System.Text.StringBuilder();
        foreach (byte b in bytes)
        {
            sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    /// <summary>
    /// 转录 FileHelper.FormatSize：{len:0.##} + B/KB/MB/GB。
    /// </summary>
    /// <param name="bytes">字节数；负数按原值参与换算。</param>
    /// <returns>形如 <c>1.23 MB</c> 的可读字符串（保留两位小数）。</returns>
    private static string FormatSize(long bytes)
    {
        string[] sizes = { "B", "KB", "MB", "GB" };
        int order = 0;
        double len = bytes;
        while (len >= 1024 && order < sizes.Length - 1)
        {
            order++;
            len /= 1024;
        }
        return $"{len:0.##} {sizes[order]}";
    }

    // 时间戳工具
    // 时区数据库是系统数据（Windows 时区 ID + DST 规则）→ 全部留在 C# 侧走桥接，
    // 前端只做表单展示，每次变更把「当前时间戳 + 时区 + 变更字段」发回来重算。

    /// <summary>
    /// 列出系统时区（displayName + Windows ID），含本地/UTC 显示名。
    /// </summary>
    /// <returns>返回 <c>{ timezones, localDisplayName, utcDisplayName }</c>，<c>timezones</c> 元素为 <c>{ displayName, id }</c>。</returns>
    public Task<string> ListTimeZones() => Task.Run(ListTimeZonesCore);

    /// <summary>
    /// <see cref="ListTimeZones"/> 的实际工作（线程池执行）。
    /// </summary>
    /// <returns>时区数组与本地/UTC 显示名的桥接 JSON。</returns>
    private Task<string> ListTimeZonesCore()
    {
        var timezones = new List<object>();
        foreach (TimeZoneInfo tz in TimeZoneInfo.GetSystemTimeZones())
        {
            timezones.Add(new { displayName = tz.DisplayName, id = tz.Id });
        }
        return Task.FromResult(BridgeResult.OkJson(new
        {
            timezones,
            localDisplayName = TimeZoneInfo.Local.DisplayName,
            utcDisplayName = TimeZoneInfo.Utc.DisplayName,
        }));
    }

    /// <summary>
    /// 时间戳 ↔ 日期时间转换（转录旧 VM 的 UpdateZoneOffsetTimestamp / DSTInfo / IsValidDateTime / 字段 setter）。
    /// 入参 JSON：<c>{ timestamp, timezoneId, changeField?, changeValue? }</c>。
    /// changeField 为空 → 纯时间戳转日期；否则按字段差更新（year/month/day/hour/minute/second）。
    /// </summary>
    /// <param name="inputJson">入参 JSON，字段见 <see cref="TimestampConvertInput"/>。</param>
    /// <returns>返回换算后的年月日时分秒、DST 状态与时间戳合法区间；JSON 非法或时区不存在时返回错误码。</returns>
    public Task<string> ConvertTimestamp(string inputJson)
    {
        TimestampConvertInput? input;
        try
        {
            input = BridgeJson.Deserialize<TimestampConvertInput>(inputJson);
        }
        catch (JsonException)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.detail.paramInvalid"));
        }
        if (input is null)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.detail.paramInvalid"));
        }

        TimeZoneInfo tz;
        try
        {
            tz = TimeZoneInfo.FindSystemTimeZoneById(input.TimezoneId);
        }
        catch (Exception)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidTimeZone", string.Empty, "pages.host.detail.timeZoneUnknown", new { zone = input.TimezoneId }));
        }

        long minTs = SafeMinValue(tz).ToUnixTimeSeconds();
        long maxTs = SafeMaxValue(tz).ToUnixTimeSeconds();

        double timestamp = input.Timestamp;
        bool isInputInvalid = false;

        // 1. 字段变更方向：先算当前 utc/zone，再按字段差更新（转录字段 setter）
        if (!string.IsNullOrEmpty(input.ChangeField))
        {
            DateTimeOffset utc0 = DateTimeOffset.FromUnixTimeSeconds((long)timestamp);
            DateTimeOffset zone0 = TimeZoneInfo.ConvertTime(utc0, tz);

            int y = zone0.Year, mo = zone0.Month, d = zone0.Day, h = zone0.Hour, mi = zone0.Minute, s = zone0.Second;
            bool sentinel = input.ChangeField switch
            {
                "year" => input.ChangeValue < 1,
                "month" or "day" => input.ChangeValue < 0,
                "hour" or "minute" or "second" => input.ChangeValue < -1,
                _ => true,
            };
            if (!sentinel)
            {
                switch (input.ChangeField)
                {
                    case "year": y = input.ChangeValue; break;
                    case "month": mo = input.ChangeValue; break;
                    case "day": d = input.ChangeValue; break;
                    case "hour": h = input.ChangeValue; break;
                    case "minute": mi = input.ChangeValue; break;
                    case "second": s = input.ChangeValue; break;
                }

                if (!IsValidDateTime(tz, zone0, y, mo, d, h, mi, s))
                {
                    isInputInvalid = true;
                }
                else
                {
                    timestamp = input.ChangeField switch
                    {
                        "year" => utc0.AddYears(input.ChangeValue - zone0.Year).ToUnixTimeSeconds(),
                        "month" => utc0.AddMonths(input.ChangeValue - zone0.Month).ToUnixTimeSeconds(),
                        "day" => utc0.AddDays(input.ChangeValue - zone0.Day).ToUnixTimeSeconds(),
                        "hour" => utc0.AddHours(input.ChangeValue - zone0.Hour).ToUnixTimeSeconds(),
                        "minute" => utc0.AddMinutes(input.ChangeValue - zone0.Minute).ToUnixTimeSeconds(),
                        "second" => utc0.AddSeconds(input.ChangeValue - zone0.Second).ToUnixTimeSeconds(),
                        _ => timestamp,
                    };
                }
            }
        }

        // 2. UpdateZoneOffsetTimestamp（NaN → 0；范围钳制）
        if (double.IsNaN(timestamp))
        {
            timestamp = 0;
        }
        if (!IsValidTimestamp(timestamp, minTs, maxTs))
        {
            isInputInvalid = true;
            timestamp = timestamp < 0 ? minTs : maxTs;
        }

        DateTimeOffset utc = DateTimeOffset.FromUnixTimeSeconds((long)timestamp);
        DateTimeOffset zone = TimeZoneInfo.ConvertTime(utc, tz);

        // 3. DSTInfo：只回受控状态标识，文案由前端 pages.timestampTool.dst* 词条渲染
        string dstState = tz.IsAmbiguousTime(zone) ? "ambiguous"
            : tz.IsDaylightSavingTime(zone) ? "daylight"
            : tz.SupportsDaylightSavingTime ? "supported"
            : "none";

        var data = new
        {
            timestamp,
            isInputInvalid,
            year = zone.Year,
            month = zone.Month,
            day = zone.Day,
            hour = zone.Hour,
            minute = zone.Minute,
            second = zone.Second,
            dstState,
            dstOffsetValue = zone.ToString("zzz"),
            dstLocalDateTime = zone.LocalDateTime.ToString("yyyy/MM/dd HH:mm:ss"),
            dstUtcDateTime = zone.UtcDateTime.ToString("yyyy/MM/dd HH:mm:ss"),
            dstUtcTicks = zone.UtcTicks.ToString(),
            minTimestamp = minTs,
            maxTimestamp = maxTs,
        };

        return Task.FromResult(BridgeResult.OkJson(data));
    }

    /// <summary>
    /// 转录 TimestampToolHelper.TimeZone.SafeMinValue。
    /// </summary>
    /// <param name="timezone">目标时区；为 <c>null</c> 时按 UTC 处理。</param>
    /// <returns>该时区可安全表示的最小时间点。</returns>
    private static DateTimeOffset SafeMinValue(TimeZoneInfo timezone)
    {
        if (timezone is null)
        {
            timezone = TimeZoneInfo.Utc;
        }
        DateTimeOffset t1 = TimeZoneInfo.ConvertTime(
            new DateTimeOffset(10, 1, 1, 0, 0, 0, TimeZoneInfo.Utc.BaseUtcOffset), timezone);
        DateTimeOffset minValue = DateTimeOffset.MinValue;
        if (t1.Year < 10)
        {
            minValue = minValue.Subtract(t1.Offset);
        }
        return TimeZoneInfo.ConvertTime(minValue, timezone);
    }

    /// <summary>
    /// 转录 TimestampToolHelper.TimeZone.SafeMaxValue。
    /// </summary>
    /// <param name="timezone">目标时区；为 <c>null</c> 时按 UTC 处理。</param>
    /// <returns>该时区可安全表示的最大时间点。</returns>
    private static DateTimeOffset SafeMaxValue(TimeZoneInfo timezone)
    {
        if (timezone is null)
        {
            timezone = TimeZoneInfo.Utc;
        }
        DateTimeOffset t1 = TimeZoneInfo.ConvertTime(
            new DateTimeOffset(9990, 12, 31, 23, 59, 59, TimeZoneInfo.Utc.BaseUtcOffset), timezone);
        DateTimeOffset maxValue = DateTimeOffset.MaxValue;
        if (t1.Year > 9990)
        {
            maxValue = maxValue.Subtract(t1.Offset);
        }
        return TimeZoneInfo.ConvertTime(maxValue, timezone);
    }

    /// <summary>
    /// 转录 VM 的 IsValidTimestamp。
    /// </summary>
    /// <param name="value">待校验的 Unix 秒时间戳。</param>
    /// <param name="minTs">该时区允许的最小秒值（含）。</param>
    /// <param name="maxTs">该时区允许的最大秒值（含）。</param>
    /// <returns>落在 <paramref name="minTs"/>~<paramref name="maxTs"/> 区间内返回 <c>true</c>。</returns>
    private static bool IsValidTimestamp(double value, long minTs, long maxTs) =>
        value >= minTs && value <= maxTs;

    /// <summary>
    /// 转录 VM 的 IsValidDateTime（1970 锚定的偏移校验）。
    /// </summary>
    /// <param name="tz">目标时区。</param>
    /// <param name="zone">当前时区下的时间点。</param>
    /// <param name="Year">待校验的年（1~9999）。</param>
    /// <param name="Month">待校验的月（1~12）。</param>
    /// <param name="Day">待校验的日（1~31）。</param>
    /// <param name="Hour">待校验的时（0~23）。</param>
    /// <param name="Minute">待校验的分（0~59）。</param>
    /// <param name="Second">待校验的秒（0~59）。</param>
    /// <returns>该时刻在该时区真实存在（未溢出、未落在 DST 空洞）返回 <c>true</c>。</returns>
    private static bool IsValidDateTime(TimeZoneInfo tz, DateTimeOffset zone, int Year, int Month, int Day, int Hour, int Minute, int Second)
    {
        if (Year is < 1 or > 9999)
        {
            return false;
        }
        DateTimeOffset calcDateTime = TimeZoneInfo.ConvertTime(zone, TimeZoneInfo.Utc);
        calcDateTime = calcDateTime.AddYears(1970 - calcDateTime.Year);
        try
        {
            calcDateTime = calcDateTime.AddMonths(Month - zone.Month);
            calcDateTime = calcDateTime.AddDays(Day - zone.Day);
            calcDateTime = calcDateTime.AddHours(Hour - zone.Hour);
            calcDateTime = calcDateTime.AddMinutes(Minute - zone.Minute);
            calcDateTime = calcDateTime.AddSeconds(Second - zone.Second);
        }
        catch
        {
            return false;
        }
        calcDateTime = TimeZoneInfo.ConvertTime(calcDateTime, tz);
        TimeSpan offset = calcDateTime.Offset;

        if (Year + calcDateTime.Year - 1970 is > 1 and < 9999)
        {
            return true;
        }
        if (offset.TotalSeconds >= 0)
        {
            if (Year == 1)
            {
                if (calcDateTime.UtcDateTime.Year < 1970) return false;
            }
            else
            {
                if (calcDateTime.Year > 1970) return false;
            }
        }
        else
        {
            if (Year == 1)
            {
                if (calcDateTime.Year < 1970) return false;
            }
            else
            {
                if (calcDateTime.UtcDateTime.Year > 1970) return false;
            }
        }
        return true;
    }

    // 文件搜索（单线程递归 + 消息回推 + 取消）

    /// <summary>
    /// 按 taskId 索引的在跑文件搜索任务，用于精确定位并取消某一次搜索。
    /// </summary>
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _fileSearchTasks = new();

    /// <summary>
    /// 一批命中的最大条数：攒够就立刻推送（不等时间窗）。
    /// </summary>
    private const int SearchFlushSize = 200;

    /// <summary>
    /// 两批命中之间的最小间隔（毫秒）。
    /// </summary>
    private const int SearchFlushIntervalMs = 120;

    /// <summary>
    /// 两条进度之间的最小间隔（毫秒）。
    /// </summary>
    private const int SearchProgressIntervalMs = 200;

    /// <summary>
    /// 一次文件搜索的推送状态：攒批队列 + 命中数 + 节流时间戳。
    /// </summary>
    /// <remarks>
    /// 只在搜索线程内读写（<c>SearchFilesCore</c> 的递归调用链），无需加锁；
    /// 别把它做成共享状态 —— 那样就得为节流引入锁，反而把简单问题复杂化。
    /// </remarks>
    private sealed class FileSearchSession
    {
        /// <summary>
        /// 任务标识（每条推送都带上，前端据此丢弃上一轮的迟到消息）。
        /// </summary>
        public required string TaskId { get; init; }

        /// <summary>
        /// 攒着还没发的命中（攒够 <see cref="SearchFlushSize"/> 条或超过时间窗整批发）。
        /// </summary>
        public List<object> Pending { get; } = new();

        /// <summary>
        /// 命中总数（收尾时随 <c>filesearch.done</c> 回传）。
        /// </summary>
        public int Count { get; set; }

        /// <summary>
        /// 上次推送命中批的时间戳（<see cref="Environment.TickCount64"/> 毫秒）。
        /// </summary>
        public long LastFlushTick { get; set; } = Environment.TickCount64;

        /// <summary>
        /// 上次推送进度的时间戳（<see cref="Environment.TickCount64"/> 毫秒）。
        /// </summary>
        public long LastProgressTick { get; set; } = Environment.TickCount64;

        /// <summary>
        /// 上次推送进度的目录（同目录不重复推送）。
        /// </summary>
        public string LastProgressDir { get; set; } = string.Empty;
    }

    /// <summary>
    /// 列出可用驱动器（DriveInfo.GetDrives 的已就绪盘符）。
    /// </summary>
    /// <returns>已就绪驱动器的盘符数组，如 <c>["C:\\","D:\\"]</c>；枚举失败时返回错误码。</returns>
    public Task<string> ListDrives() => Task.Run(ListDrivesCore);

    /// <summary>
    /// <see cref="ListDrives"/> 的实际工作（线程池执行）。
    /// </summary>
    /// <returns>已就绪盘符数组的桥接 JSON。</returns>
    private Task<string> ListDrivesCore()
    {
        try
        {
            var drives = DriveInfo.GetDrives()
                .Where(d => d.IsReady)
                .Select(d => d.Name)
                .ToList();
            return Task.FromResult(BridgeResult.OkJson(drives));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("ListFailed", ex.Message, "pages.host.detail.listFailed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 异步递归搜索文件/目录名，结果经 <c>filesearch.result</c>/<c>filesearch.done</c> 回推。
    /// </summary>
    /// <param name="pattern">文件名匹配串。</param>
    /// <param name="pathsJson">起始路径 JSON 数组（文件或目录均可）。</param>
    /// <param name="filterDirsJson">目录过滤串 JSON 数组，路径包含任一项即跳过该目录。</param>
    /// <param name="isExact"><c>"true"</c> 表示全名精确匹配，否则为包含匹配。</param>
    /// <returns>受理成功返回 <c>{ taskId }</c>；匹配串为空、路径为空或 JSON 非法时返回错误码。</returns>
    public Task<string> SearchFilesStart(string pattern, string pathsJson, string filterDirsJson, string isExact)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidPattern", string.Empty, "pages.host.errors.InvalidPattern"));
        }

        string[] paths;
        string[] filterDirs;
        try
        {
            paths = BridgeJson.Deserialize<string[]>(pathsJson) ?? Array.Empty<string>();
            filterDirs = BridgeJson.Deserialize<string[]>(filterDirsJson) ?? Array.Empty<string>();
        }
        catch (JsonException)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.detail.paramInvalid"));
        }
        if (paths.Length == 0)
        {
            return Task.FromResult(BridgeResult.FailJson("NoPath", string.Empty, "pages.host.errors.NoPath"));
        }

        bool exact = bool.TryParse(isExact, out bool e) && e;
        string taskId = Guid.NewGuid().ToString("N");
        var cts = new CancellationTokenSource();
        _fileSearchTasks[taskId] = cts;
        _ = Task.Run(() => SearchFilesCore(taskId, pattern, paths, filterDirs, exact, cts.Token));
        return Task.FromResult(BridgeResult.OkJson(new { taskId }));
    }

    /// <summary>
    /// 取消正在进行的文件搜索。
    /// </summary>
    /// <param name="taskId"><see cref="SearchFilesStart"/> 返回的任务标识。</param>
    /// <returns>取消成功返回 <c>{ canceled: true }</c>；任务不存在返回 <c>NotFound</c> 错误码。</returns>
    public Task<string> SearchFilesCancel(string taskId)
    {
        if (_fileSearchTasks.TryRemove(taskId, out CancellationTokenSource? cts))
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
            return Task.FromResult(BridgeResult.OkJson(new { canceled = true }));
        }
        return Task.FromResult(BridgeResult.FailJson("NotFound", string.Empty, "pages.host.detail.taskNotFound"));
    }

    /// <summary>
    /// 逐个起始路径执行搜索，收尾时移除任务并回推 <c>filesearch.done</c>。
    /// </summary>
    /// <param name="taskId">任务标识（回推结果时带上）。</param>
    /// <param name="pattern">文件名匹配串。</param>
    /// <param name="paths">起始路径集合。</param>
    /// <param name="filterDirs">目录过滤串集合。</param>
    /// <param name="exact">是否全名精确匹配。</param>
    /// <param name="token">取消令牌。</param>
    private void SearchFilesCore(string taskId, string pattern, string[] paths, string[] filterDirs, bool exact, CancellationToken token)
    {
        FileSearchSession session = new() { TaskId = taskId };
        foreach (string path in paths)
        {
            if (token.IsCancellationRequested)
            {
                break;
            }
            try
            {
                if (Directory.Exists(path))
                {
                    SearchFilesDir(path, pattern, filterDirs, exact, session, token);
                }
                else if (File.Exists(path) && MatchesFile(Path.GetFileName(path), pattern, exact))
                {
                    FileInfo fi = new(path);
                    EnqueueSearchHit(session, false, Path.GetFileName(path), path,
                        FormatSize(fi.Length), fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss"));
                }
            }
            catch (Exception)
            {
            }
        }
        // 收尾前把攒着的最后一批发出去，保证 done 前前端已收到全部命中
        FlushSearchResults(session, force: true);
        _fileSearchTasks.TryRemove(taskId, out _);
        _eventHub.Publish(HostMessageNames.FileSearchDone, new { taskId, count = session.Count });
    }

    /// <summary>
    /// 递归搜索一个目录：命中自身名称、子目录与文件时进攒批队列，并节流回报进度。
    /// </summary>
    /// <param name="dir">当前目录绝对路径。</param>
    /// <param name="pattern">文件名匹配串。</param>
    /// <param name="filterDirs">目录过滤串集合，命中则整棵子树跳过。</param>
    /// <param name="exact">是否全名精确匹配。</param>
    /// <param name="session">本次搜索的攒批 / 节流状态。</param>
    /// <param name="token">取消令牌。</param>
    private void SearchFilesDir(string dir, string pattern, string[] filterDirs, bool exact, FileSearchSession session, CancellationToken token)
    {
        if (token.IsCancellationRequested)
        {
            return;
        }
        try
        {
            // 过滤目录（路径包含任一过滤串即命中，OrdinalIgnoreCase）
            foreach (string f in filterDirs)
            {
                if (!string.IsNullOrEmpty(f) && dir.Contains(f, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }

            ReportSearchProgress(session, dir);

            string dirName = Path.GetFileName(dir);
            if (!string.IsNullOrEmpty(dirName) && MatchesFile(dirName, pattern, exact))
            {
                // 简化：目录大小不递归计算（递归算体积很贵）
                EnqueueSearchHit(session, true, dirName, dir, string.Empty,
                    Directory.GetCreationTime(dir).ToString("yyyy-MM-dd HH:mm:ss"));
            }

            foreach (string sub in Directory.GetDirectories(dir))
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }
                SearchFilesDir(sub, pattern, filterDirs, exact, session, token);
            }

            foreach (string file in Directory.GetFiles(dir))
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }
                string fileName = Path.GetFileName(file);
                if (string.IsNullOrEmpty(fileName))
                {
                    continue;
                }
                if (MatchesFile(fileName, pattern, exact))
                {
                    FileInfo fi = new(file);
                    EnqueueSearchHit(session, false, fileName, file, FormatSize(fi.Length),
                        fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss"));
                }
            }
        }
        catch (UnauthorizedAccessException)
        {
        }
        catch (Exception)
        {
        }
    }

    /// <summary>
    /// 判断文件名是否命中搜索条件（忽略大小写）。
    /// </summary>
    /// <param name="fileName">文件名（不含目录）。</param>
    /// <param name="pattern">匹配串。</param>
    /// <param name="exact"><c>true</c> 为全名相等，<c>false</c> 为包含。</param>
    /// <returns>命中返回 <c>true</c>。</returns>
    private static bool MatchesFile(string fileName, string pattern, bool exact) =>
        exact
            ? fileName.Equals(pattern, StringComparison.OrdinalIgnoreCase)
            : fileName.Contains(pattern, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 命中一条结果：进攒批队列，够量 / 超时即整批推送。
    /// </summary>
    /// <param name="session">本次搜索的攒批状态。</param>
    /// <param name="isDirectory">该条是否为目录。</param>
    /// <param name="fileName">名称（不含目录）。</param>
    /// <param name="filePath">完整路径。</param>
    /// <param name="fileSize">已格式化的大小；目录为空串。</param>
    /// <param name="lastModified">最后修改时间，格式 <c>yyyy-MM-dd HH:mm:ss</c>。</param>
    private void EnqueueSearchHit(
        FileSearchSession session, bool isDirectory, string fileName, string filePath, string fileSize, string lastModified)
    {
        session.Count++;
        session.Pending.Add(new
        {
            isDirectory,
            fileName,
            filePath,
            fileSize,
            lastModified,
        });
        FlushSearchResults(session, force: false);
    }

    /// <summary>
    /// 把攒着的命中整批发给前端（不到阈值且未超时则什么都不做）。
    /// </summary>
    /// <param name="session">本次搜索的攒批状态。</param>
    /// <param name="force">为 <c>true</c> 时忽略阈值立即发送（收尾用）。</param>
    /// <remarks>
    /// 一次 <c>Publish</c> = 一次 JSON 序列化 + 一次 <c>PostWebMessageAsJson</c> +
    /// 前端一次响应式数组更新（el-table 重排）。逐条推送在整盘搜索时会把主线程占死，
    /// 所以按「200 条 / 120ms」两个条件之一触发。
    /// </remarks>
    private void FlushSearchResults(FileSearchSession session, bool force)
    {
        if (session.Pending.Count == 0)
        {
            return;
        }

        long now = Environment.TickCount64;
        bool due = session.Pending.Count >= SearchFlushSize
            || now - session.LastFlushTick >= SearchFlushIntervalMs;
        if (!force && !due)
        {
            return;
        }

        object[] items = session.Pending.ToArray();
        session.Pending.Clear();
        session.LastFlushTick = now;
        _eventHub.Publish(HostMessageNames.FileSearchResults, new { taskId = session.TaskId, items });
    }

    /// <summary>
    /// 回报当前遍历目录（前端状态行显示「正在搜索：…」）。
    /// </summary>
    /// <param name="session">本次搜索的攒批状态。</param>
    /// <param name="dir">当前目录绝对路径。</param>
    /// <remarks>
    /// 节流到 200ms：整盘遍历每秒有上千个目录，逐目录推送同样会淹掉主线程。
    /// </remarks>
    private void ReportSearchProgress(FileSearchSession session, string dir)
    {
        // 同一个目录连续命中（自身 + 子项）只报一次
        if (string.Equals(dir, session.LastProgressDir, StringComparison.Ordinal))
        {
            return;
        }

        long now = Environment.TickCount64;
        if (now - session.LastProgressTick < SearchProgressIntervalMs)
        {
            return;
        }

        session.LastProgressTick = now;
        session.LastProgressDir = dir;
        _eventHub.Publish(HostMessageNames.FileSearchProgress, new { taskId = session.TaskId, dir });
    }

    /// <summary>
    /// 写入系统剪贴板。
    /// </summary>
    /// <param name="text">要写入的文本；空串表示清空剪贴板。</param>
    /// <returns>成功返回 <c>{ length }</c>（<c>degraded: true</c> 表示走了 Win32 兜底）；两条路径都失败时返回 <c>ClipboardFailed</c>。</returns>
    /// <remarks>
    /// <b>为什么不是"上来就重试 WPF"</b>（<c>tools/oracle-clipboard</c> 的实测结论）：
    /// <list type="bullet">
    /// <item>WPF <c>Clipboard.SetText</c> 被挡时的**失败路径固定要 ~1 秒**
    ///       （5 次独立样本：969 / 980 / 1008 / 1024 / 1024 ms）。所以重试次数必须极少 ——
    ///       在这种场景下按"次数"放大重试就是 10 秒级别的卡顿
    ///       （本工程曾试过 30 次，实测单次复制耗时 <b>27.9 秒</b>）。</item>
    /// <item>裸 <c>OpenClipboard</c> 无论成败都是 **0ms**。所以正确做法是：先用 0ms 探测一次
    ///       "能不能打开"，不能打开就直接跳过 WPF；把重试预算全花在 0ms 级的 Win32 路径上，
    ///       同样几百毫秒内能试几十次，命中"占用间隙"的概率远高于反复调用那 1 秒级的接口。</item>
    /// </list>
    /// </remarks>
    public async Task<string> CopyText(string text)
    {
        string value = text ?? string.Empty;

        // 1) 剪贴板此刻可打开 → 走 WPF（格式最完整：Unicode + 自动转换，
        //    与旧 ClipboardHelper 的主路径一致）。
        if (ClipboardInterop.IsAvailable())
        {
            bool written = value.Length == 0
                ? await TryWriteClipboardOnce(Clipboard.Clear)
                : await TryWriteClipboardOnce(() => Clipboard.SetText(value));

            if (written)
            {
                return BridgeResult.OkJson(new { length = value.Length });
            }
        }

        // 2) 退化：裸 Win32 + 多次短重试（每次失败 0ms，故 ~400ms 内可试几十次）。
        //    对"被外部进程占用"同样无效
        //    （占用时 Win32 一起失败），它的价值在于覆盖"WPF 自身栈异常而剪贴板空闲"，
        //    以及用极低代价反复命中占用间隙。
        bool fallbackOk = value.Length == 0
            ? await TryClearClipboardWin32WithRetry()
            : await TrySetClipboardTextWin32WithRetry(value);

        if (fallbackOk)
        {
            return BridgeResult.OkJson(new { length = value.Length, degraded = true });
        }

        // 3) 两条路都报失败，但内容未必真没写进去：WPF 的 SetText 会先经
        //    OleSetClipboard 注册数据、再 OleFlushClipboard 落盘，抛错点常在后者。
        //    读回校验一次，据实回报而不是盲报失败。
        if (value.Length > 0 && TryReadClipboardTextEquals(value))
        {
            return BridgeResult.OkJson(new { length = value.Length, degraded = true });
        }

        return BridgeResult.FailJson(
            "ClipboardFailed",
            string.Empty,
            "pages.host.detail.clipboardWriteFailed",
            new { holder = ClipboardInterop.DescribeHolder() });
    }

    /// <summary>
    /// WPF 写入剪贴板，**只试一次**（它的失败路径要 ~1 秒，重试代价极高）。
    /// </summary>
    /// <param name="write">实际写入动作（须在 UI 线程执行）。</param>
    /// <returns>是否成功。</returns>
    /// <remarks>
    /// 只吞 <see cref="ExternalException"/>（COM 层"被占用"）：参数非法之类的错误重试无意义，
    /// 应当直接冒泡给调用方。
    /// </remarks>
    private async Task<bool> TryWriteClipboardOnce(Action write)
    {
        try
        {
            await _dispatcher.InvokeAsync(write);
            return true;
        }
        catch (ExternalException)
        {
            return false;
        }
    }

    /// <summary>
    /// 裸 Win32 写文本 + 短重试（每次尝试都是 0ms 级，失败即返回）。
    /// </summary>
    /// <param name="value">要写入的文本，须非空。</param>
    /// <returns>任一次尝试成功返回 <c>true</c>；全部失败返回 <c>false</c>。</returns>
    private async Task<bool> TrySetClipboardTextWin32WithRetry(string value)
    {
        for (int attempt = 1; attempt <= ClipboardWriteAttempts; attempt++)
        {
            if (ClipboardInterop.TrySetText(value, out _))
            {
                return true;
            }

            if (attempt < ClipboardWriteAttempts)
            {
                await Task.Delay(ClipboardRetryDelayMs);
            }
        }

        return false;
    }

    /// <summary>
    /// 裸 Win32 清空剪贴板 + 短重试。
    /// </summary>
    /// <returns>任一次尝试成功返回 <c>true</c>；全部失败返回 <c>false</c>。</returns>
    private async Task<bool> TryClearClipboardWin32WithRetry()
    {
        for (int attempt = 1; attempt <= ClipboardWriteAttempts; attempt++)
        {
            if (ClipboardInterop.TryClear(out _))
            {
                return true;
            }

            if (attempt < ClipboardWriteAttempts)
            {
                await Task.Delay(ClipboardRetryDelayMs);
            }
        }

        return false;
    }

    /// <summary>
    /// 读回校验：剪贴板里的文本是否等于 <paramref name="expected"/>。
    /// </summary>
    /// <param name="expected">期望读到的文本。</param>
    /// <returns>读回的文本与 <paramref name="expected"/> 完全相等返回 <c>true</c>。</returns>
    /// <remarks>
    /// WPF 读与裸 Win32 读各试一次 —— 两者在"被占用"时表现不同。
    /// </remarks>
    private bool TryReadClipboardTextEquals(string expected)
    {
        try
        {
            string actual = _dispatcher.Invoke(() => Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty);
            if (actual == expected)
            {
                return true;
            }
        }
        catch (Exception)
        {
            // 读同样可能被占用，继续走裸 Win32
        }

        return ClipboardInterop.TryGetText(out string raw, out _) && raw == expected;
    }

    /// <summary>
    /// 裸 Win32 路径的最大尝试次数。
    /// </summary>
    private const int ClipboardWriteAttempts = 20;

    /// <summary>
    /// 裸 Win32 路径的重试间隔（毫秒）。
    /// </summary>
    private const int ClipboardRetryDelayMs = 20;

    /// <summary>
    /// 读取系统剪贴板中的文本。
    /// </summary>
    /// <returns>成功返回 <c>{ text }</c>（<c>degraded: true</c> 表示走了 Win32 兜底）；都被占用时返回 <c>ClipboardFailed</c>。</returns>
    public async Task<string> ReadClipboardText()
    {
        try
        {
            string value = await _dispatcher.InvokeAsync(
                () => Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty);

            return BridgeResult.OkJson(new { text = value });
        }
        catch (ExternalException)
        {
            // WPF 读剪贴板同样会被外部占用挡下；退化到裸 Win32
            // （UnauthorizedAccessException 兜底）
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("ClipboardFailed", ex.Message, "pages.host.detail.clipboardFailed", new { detail = ex.Message });
        }

        if (ClipboardInterop.TryGetText(out string text, out string error))
        {
            return BridgeResult.OkJson(new { text, degraded = true });
        }

        return BridgeResult.FailJson("ClipboardFailed", string.Empty, "pages.host.detail.clipboardReadFailed", new { detail = error });
    }

    /// <summary>
    /// 读取系统剪贴板中的图片（Base64 PNG；无图片时返回空串）。
    /// </summary>
    /// <returns>成功返回 <c>{ base64 }</c>（PNG；无图片时为空串）；读取失败返回 <c>ClipboardFailed</c>。</returns>
    public async Task<string> ReadClipboardImage()
    {
        try
        {
            string base64 = await _dispatcher.InvokeAsync(() =>
            {
                if (!Clipboard.ContainsImage())
                {
                    return string.Empty;
                }
                BitmapSource? bitmap = Clipboard.GetImage();
                if (bitmap is null)
                {
                    return string.Empty;
                }
                using var ms = new MemoryStream();
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                encoder.Save(ms);
                return Convert.ToBase64String(ms.ToArray());
            });

            return BridgeResult.OkJson(new { base64 });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("ClipboardFailed", string.Empty, "pages.host.detail.clipboardImageFailed", new { detail = ex.Message, holder = ClipboardInterop.DescribeHolder() });
        }
    }

    /// <summary>
    /// 把 Base64 图片写入系统剪贴板。
    /// </summary>
    /// <param name="base64">PNG/JPEG 等可解码图片的 Base64 文本。</param>
    /// <returns>成功返回 <c>{ written: true }</c>；内容为空、剪贴板被占用或解码失败时返回错误码。</returns>
    public async Task<string> WriteClipboardImage(string base64)
    {
        if (string.IsNullOrWhiteSpace(base64))
        {
            return BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.errors.EmptyImage");
        }
        try
        {
            // 与文本写入同一策略：0ms 探测可用性，不可用就别去碰那 1 秒级的 WPF 失败路径
            bool written = ClipboardInterop.IsAvailable()
                && await TryWriteClipboardOnce(() =>
                {
                    byte[] bytes = Convert.FromBase64String(base64);
                    using var ms = new MemoryStream(bytes);
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.StreamSource = ms;
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    Clipboard.SetImage(bitmap);
                });

            if (!written)
            {
                // 图片写入不做裸 Win32 兜底：旧 ClipboardHelper 只覆盖文本，
                // CF_DIB 组装是另一套活；这里给出占用者让用户能自行判断。
                return BridgeResult.FailJson(
                    "ClipboardFailed",
                    string.Empty,
                    "pages.host.detail.clipboardImageWriteFailed",
                    new { holder = ClipboardInterop.DescribeHolder() });
            }

            return BridgeResult.OkJson(new { written = true });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("ClipboardFailed", ex.Message, "pages.host.detail.clipboardFailed", new { detail = ex.Message });
        }
    }

    // Android Keytool（keytool 进程调用）

    /// <summary>
    /// 查找 keytool.exe 路径（JAVA_HOME → Path → 默认安装目录）。
    /// </summary>
    /// <returns>返回 <c>{ path }</c>；全部途径都没找到时回退为裸命令名 <c>keytool</c>。</returns>
    public Task<string> FindKeytoolPath() =>
        // 要顺着 JAVA_HOME / Path / 常见安装目录挨个 stat，冷机首次可能几十毫秒 → 线程池
        Task.Run(() => BridgeResult.OkJson(new { path = FindKeytoolPathCore() }));

    /// <summary>
    /// 按 JAVA_HOME → Path → 常见安装目录的顺序查找 keytool.exe。
    /// </summary>
    /// <returns>keytool.exe 的绝对路径；都没找到时返回裸命令名 <c>keytool</c>，交由 PATH 解析。</returns>
    private static string FindKeytoolPathCore()
    {
        // 1. JAVA_HOME
        string? javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (!string.IsNullOrEmpty(javaHome))
        {
            string p = Path.Combine(javaHome, "bin", "keytool.exe");
            if (File.Exists(p)) return p;
        }
        // 2. Path 环境变量
        string? pathEnv = Environment.GetEnvironmentVariable("Path");
        if (pathEnv is not null)
        {
            foreach (string dir in pathEnv.Split(';'))
            {
                if (string.IsNullOrEmpty(dir)) continue;
                string p = Path.Combine(dir.Trim(), "keytool.exe");
                if (File.Exists(p)) return p;
            }
        }
        // 3. 默认安装目录
        string[] defaults =
        {
            @"C:\Program Files\Java", @"D:\Android", @"D:\Java", @"D:\Program Files\Java",
            @"C:\Program Files (x86)\Java", @"C:\Program Files\Android\Android Studio\jbr",
            @"C:\Program Files\Android\Android Studio\jre",
        };
        foreach (string basePath in defaults)
        {
            if (!Directory.Exists(basePath)) continue;
            try
            {
                foreach (string dir in Directory.GetDirectories(basePath, "*", SearchOption.AllDirectories))
                {
                    string p = Path.Combine(dir, "bin", "keytool.exe");
                    if (File.Exists(p)) return p;
                }
            }
            catch (Exception)
            {
                continue;
            }
        }
        return "keytool";
    }

    /// <summary>
    /// 用 keytool 生成 Android keystore（转录 OnGenerateCertificate，同步捕获输出）。
    /// </summary>
    /// <param name="inputJson">入参 JSON，字段见 <see cref="KeytoolInput"/>。</param>
    /// <returns>返回 <c>{ exitCode, output, error }</c>（进程原始输出）；JSON 非法、必填项缺失或启动失败时返回错误码。</returns>
    public Task<string> GenerateKeystore(string inputJson)
    {
        KeytoolInput? input;
        try
        {
            input = BridgeJson.Deserialize<KeytoolInput>(inputJson);
        }
        catch (JsonException)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.detail.paramInvalid"));
        }
        if (input is null)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.detail.paramInvalid"));
        }

        if (string.IsNullOrWhiteSpace(input.Alias) ||
            string.IsNullOrWhiteSpace(input.KeyPassword) ||
            string.IsNullOrWhiteSpace(input.StorePassword) ||
            string.IsNullOrWhiteSpace(input.OutputPath))
        {
            return Task.FromResult(BridgeResult.FailJson("MissingFields", string.Empty, "pages.host.errors.MissingFields"));
        }

        string keytool = string.IsNullOrWhiteSpace(input.KeytoolPath) ? "keytool" : input.KeytoolPath;
        string command =
            $"-genkey -v " +
            $"-alias {input.Alias} " +
            $"-keyalg RSA " +
            $"-keysize 2048 " +
            $"-validity {input.ValidityYears} " +
            $"-keystore {input.OutputPath} " +
            $"-storepass {input.StorePassword} " +
            $"-keypass {input.KeyPassword} " +
            $"-dname \"CN={input.CommonName}, OU={input.OrganizationalUnit}, O={input.Organization}, L={input.City}, ST={input.State}, C={input.Country}\"";

        try
        {
            if (File.Exists(input.OutputPath))
            {
                File.Delete(input.OutputPath);
            }
            string? parent = Path.GetDirectoryName(input.OutputPath);
            if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent))
            {
                Directory.CreateDirectory(parent);
            }

            using var process = new Process();
            process.StartInfo = new ProcessStartInfo
            {
                FileName = keytool,
                Arguments = command,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            process.Start();
            string output = process.StandardOutput.ReadToEnd();
            string error = process.StandardError.ReadToEnd();
            process.WaitForExit();
            int exitCode = SafeExitCode(process);

            return Task.FromResult(BridgeResult.OkJson(new { exitCode, output, error }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("GenerateFailed", ex.Message, "pages.host.detail.generateFailed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 控制宿主窗口。
    /// </summary>
    /// <param name="action"><c>minimize</c> / <c>toggleMaximize</c> / <c>close</c>（大小写不敏感）。</param>
    /// <returns>成功返回 <c>{ action, isMaximized }</c>；动作不认识时返回 <c>UnknownAction</c>。</returns>
    public async Task<string> WindowAction(string action)
    {
        string normalized = (action ?? string.Empty).Trim().ToLowerInvariant();

        // 窗口操作必须在 UI 线程执行
        await _dispatcher.InvokeAsync(() =>
        {
            switch (normalized)
            {
                case "minimize":
                    _window.Minimize();
                    break;
                case "togglemaximize":
                    _window.ToggleMaximize();
                    break;
                case "close":
                    _window.Close();
                    break;
                case "hidetotray":
                    _window.HideToTray();
                    break;
            }
        });

        if (normalized is not ("minimize" or "togglemaximize" or "close" or "hidetotray"))
        {
            return BridgeResult.FailJson("UnknownAction", string.Empty, "pages.host.detail.unknownWindowAction", new { action });
        }

        return BridgeResult.OkJson(new { action = normalized, isMaximized = _window.IsMaximized });
    }

    /// <summary>
    /// 以「按住标题栏」的方式拖动窗口（前端标题栏 mousedown 时调用）。
    /// </summary>
    /// <returns>统一响应；<c>data</c> 为 <c>{ dragging }</c>，表示已排入拖窗请求。</returns>
    /// <remarks>
    /// <b>必须异步启动，不能在这里同步 SendMessage。</b>
    ///    JS→宿主是同步 COM 调用：若在调用栈里直接进入系统的模态拖窗循环，
    ///    这条调用会一直挂到用户松开鼠标 —— 页面线程在等宿主返回、宿主在等用户，
    ///    实测表现为「一拖就卡死」。排到消息队列下一轮再启动，桥接立刻返回。
    /// </remarks>
    public Task<string> StartWindowDrag()
    {
        try
        {
            _dispatcher.BeginInvoke(
                new Action(() => _window.StartDrag()),
                DispatcherPriority.Input);
            return Task.FromResult(BridgeResult.OkJson(new { dragging = true }));
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "[窗口] 启动拖动失败");
            return Task.FromResult(
                BridgeResult.FailJson("DragFailed", ex.Message, "pages.host.detail.writeFailed",
                    new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 读取宿主窗口当前状态。
    /// </summary>
    /// <returns>统一响应；<c>data</c> 为 <c>{ isMaximized }</c>。</returns>
    /// <remarks>
    /// 前端标题栏挂载时用它对齐「最大化 / 还原」字形 —— 事件只在变化时推送，
    /// 首次挂载（如热重载、页面刷新）没有事件可等，必须主动读一次。
    /// </remarks>
    public Task<string> GetWindowState()
    {
        try
        {
            bool maximized = false;
            _dispatcher.Invoke(() => maximized = _window.IsMaximized);
            return Task.FromResult(BridgeResult.OkJson(new { isMaximized = maximized }));
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "[窗口] 读取窗口状态失败");
            return Task.FromResult(
                BridgeResult.FailJson("WindowStateFailed", ex.Message, "pages.host.detail.readFailed",
                    new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 取已注册的全局热键（供前端展示与排查）。
    /// </summary>
    /// <returns>返回 <c>{ hotkeys }</c>，元素为 <c>{ name, display, key, modifiers }</c>；热键服务未启用时为空数组。</returns>
    /// <remarks>
    /// 热键由宿主在启动时注册，前端只能读取、不能注册 —— 全局热键是系统级资源，
    /// 允许页面随意注册会与其它程序冲突且难以撤回。
    /// </remarks>
    public Task<string> GetHotkeys()
    {
        if (_hotkeys is null)
        {
            return Task.FromResult(BridgeResult.OkJson(new { hotkeys = Array.Empty<object>() }));
        }

        List<object> items = _hotkeys.Registered
            .Select(hotkey => (object)new
            {
                name = hotkey.Name,
                display = hotkey.DisplayText,
                key = hotkey.Key.ToString(),
                modifiers = hotkey.Modifiers.ToString(),
            })
            .ToList();

        return Task.FromResult(BridgeResult.OkJson(new { hotkeys = items }));
    }

    /// <summary>
    /// 打开一个新窗口（多窗口）。
    /// </summary>
    /// <param name="optionsJson">可选 JSON：<c>{ route }</c> —— 新窗口的初始路由。</param>
    /// <returns>成功返回 <c>{ route, windowCount }</c>；应用级窗口管理器不可用时返回 <c>Unavailable</c>。</returns>
    /// <remarks>
    /// 窗口创建必须回到 UI 线程；且窗口归**应用级**的 <see cref="WindowManager"/> 管，
    /// 不属于某个具体窗口的能力 —— 这是它与 <see cref="IShellWindowActions"/> 的分界。
    /// </remarks>
    public async Task<string> NewWindow(string optionsJson)
    {
        NewWindowOptions? options = ParseOptions<NewWindowOptions>(optionsJson);
        string? route = options?.Route;

        WindowManager? manager = (Application.Current as App)?.ManagedWindows;

        if (manager is null)
        {
            return BridgeResult.FailJson("Unavailable", string.Empty, "pages.host.errors.Unavailable");
        }

        await _dispatcher.InvokeAsync(() => manager.Open(route));

        return BridgeResult.OkJson(new
        {
            route = string.IsNullOrEmpty(route) ? "/" : route,
            windowCount = manager.Windows.Count,
        });
    }

    /// <summary>
    /// 解析可选的 JSON 选项；格式非法时返回 <see langword="null"/>（按"未提供"处理）。
    /// </summary>
    /// <param name="optionsJson">待解析的 JSON；空白串按「未提供」处理。</param>
    /// <returns>反序列化结果；内容为空或格式非法时返回 <c>null</c>。</returns>
    private static T? ParseOptions<T>(string? optionsJson)
        where T : class
    {
        if (string.IsNullOrWhiteSpace(optionsJson))
        {
            return null;
        }

        try
        {
            return BridgeJson.Deserialize<T>(optionsJson);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// <c>native.NewWindow</c> 的选项。
/// </summary>
internal sealed class NewWindowOptions
{
    /// <summary>
    /// 新窗口的初始路由，如 <c>/encoding/base64</c>；留空则用默认页。
    /// </summary>
    public string? Route { get; init; }
}

/// <summary>
/// 启动项信息（<c>native.ListStartupItems</c> 返回的元素）。
/// </summary>
internal sealed class StartupItemDto
{
    /// <summary>
    /// 注册表值名（即启动项名称）。
    /// </summary>
    public string Name { get; init; } = "";

    /// <summary>
    /// 注册表值数据（完整命令行原文）。
    /// </summary>
    public string Command { get; init; } = "";

    /// <summary>
    /// 从命令行解析出的可执行文件路径（解析不出该条目不列出）。
    /// </summary>
    public string Path { get; init; } = "";

    /// <summary>
    /// 该条目所在注册表路径（可能来自 Policies\Explorer\Run 或 WOW6432Node）。
    /// </summary>
    public string RegistryPath { get; init; } = "";

    /// <summary>
    /// 是否属于「所有用户」范围（HKLM 写入的所有用户条目为 <c>true</c>）。
    /// </summary>
    public bool AllUsers { get; init; }

    /// <summary>
    /// 是否启用；依据 StartupApproved 首字节判定（3 为禁用）。
    /// </summary>
    public bool Enabled { get; init; }
}

/// <summary>
/// 文件详细信息（<c>native.GetFileDetails</c> 返回；字段对照旧 <c>FileDetailInfo</c>）。
/// </summary>
internal sealed class FileDetailsDto
{
    /// <summary>
    /// 文件类型受控标识（exe/dll/lnk/bat/扩展名/unknown；文案由前端词条渲染）。
    /// </summary>
    public string FileType { get; init; } = "";

    /// <summary>
    /// 文件版本号；无版本资源时为空串。
    /// </summary>
    public string FileVersion { get; init; } = "";

    /// <summary>
    /// 产品名称；无版本资源时为空串。
    /// </summary>
    public string ProductName { get; init; } = "";

    /// <summary>
    /// 产品版本号；无版本资源时为空串。
    /// </summary>
    public string ProductVersion { get; init; } = "";

    /// <summary>
    /// 版权声明；无版本资源时为空串。
    /// </summary>
    public string LegalCopyright { get; init; } = "";

    /// <summary>
    /// 语言标识（如「中文(简体，中国)」）；无版本资源时为空串。
    /// </summary>
    public string Language { get; init; } = "";

    /// <summary>
    /// 原始文件名（编译时记录的名字，通常与当前文件名不同）。
    /// </summary>
    public string OriginalFilename { get; init; } = "";

    /// <summary>
    /// 文件说明（版本资源里的 FileDescription）。
    /// </summary>
    public string Description { get; init; } = "";

    /// <summary>
    /// 文件完整路径。
    /// </summary>
    public string Location { get; init; } = "";

    /// <summary>
    /// 已格式化的大小（如「1.23 MB」）。
    /// </summary>
    public string Size { get; init; } = "";

    /// <summary>
    /// 创建时间，格式 <c>yyyy-MM-dd HH:mm:ss</c>。
    /// </summary>
    public string CreationTime { get; init; } = "";

    /// <summary>
    /// 最后修改时间，格式 <c>yyyy-MM-dd HH:mm:ss</c>。
    /// </summary>
    public string LastWriteTime { get; init; } = "";

    /// <summary>
    /// 最后访问时间，格式 <c>yyyy-MM-dd HH:mm:ss</c>。
    /// </summary>
    public string LastAccessTime { get; init; } = "";

    /// <summary>
    /// 是否为只读文件。
    /// </summary>
    public bool IsReadOnly { get; init; }
}

/// <summary>
/// 进程信息（<c>native.ListProcesses</c> 返回的元素）。
/// </summary>
internal sealed class ProcessInfoDto
{
    /// <summary>
    /// 进程 ID。
    /// </summary>
    public int Id { get; init; }

    /// <summary>
    /// 进程名（不含 .exe）。
    /// </summary>
    public string Name { get; init; } = "";

    /// <summary>
    /// 可执行文件完整路径；权限不足时为空串。
    /// </summary>
    public string Path { get; init; } = "";

    /// <summary>
    /// 工作集内存占用（字节）。
    /// </summary>
    public long Memory { get; init; }

    /// <summary>
    /// 命令行全文；读不到（权限不足）时为空串。
    /// </summary>
    public string CommandLine { get; init; } = "";

    /// <summary>
    /// 父进程 ID；读不到或没有父进程时为 0。
    /// </summary>
    public int ParentId { get; init; }

    /// <summary>
    /// 父进程名称；父进程已退出或读不到时为空串（前端按 ParentId 显示占位）。
    /// </summary>
    public string ParentName { get; init; } = "";

    /// <summary>
    /// 启动时间（Unix 毫秒）；读不到（权限不足）时为 0。
    /// 传毫秒时间戳而不是格式化字符串：格式化归前端，宿主不产出本地化文本。
    /// </summary>
    public long StartTimeMs { get; init; }
}

/// <summary>
/// <c>native.ConvertTimestamp</c> 的入参。
/// </summary>
internal sealed class TimestampConvertInput
{
    /// <summary>
    /// 当前 Unix 秒时间戳；可为小数，<c>NaN</c> 按 0 处理。
    /// </summary>
    public double Timestamp { get; set; }

    /// <summary>
    /// Windows 时区 ID，如 <c>China Standard Time</c>。
    /// </summary>
    public string TimezoneId { get; set; } = "";

    /// <summary>
    /// 要修改的字段名（<c>year</c>/<c>month</c>/<c>day</c>/<c>hour</c>/<c>minute</c>/<c>second</c>）；为空表示只做时间戳换算。
    /// </summary>
    public string? ChangeField { get; set; }

    /// <summary>
    /// 修改后的字段值；小于字段下界的「哨兵值」表示不修改。
    /// </summary>
    public int ChangeValue { get; set; }
}

/// <summary>
/// <c>native.GenerateKeystore</c> 的入参。
/// </summary>
internal sealed class KeytoolInput
{
    /// <summary>
    /// 密钥别名（必填）。
    /// </summary>
    public string Alias { get; set; } = "";

    /// <summary>
    /// 密钥口令（必填；会以明文出现在 keytool 命令行上）。
    /// </summary>
    public string KeyPassword { get; set; } = "";

    /// <summary>
    /// keystore 口令（必填；会以明文出现在 keytool 命令行上）。
    /// </summary>
    public string StorePassword { get; set; } = "";

    /// <summary>
    /// 有效期天数，默认 365。
    /// </summary>
    public string ValidityYears { get; set; } = "365";

    /// <summary>
    /// 证书 CN（通用名，通常填域名或姓名）。
    /// </summary>
    public string CommonName { get; set; } = "";

    /// <summary>
    /// 证书 OU（组织单位）。
    /// </summary>
    public string OrganizationalUnit { get; set; } = "";

    /// <summary>
    /// 证书 O（组织名称）。
    /// </summary>
    public string Organization { get; set; } = "";

    /// <summary>
    /// 证书 L（城市）。
    /// </summary>
    public string City { get; set; } = "";

    /// <summary>
    /// 证书 ST（省 / 州）。
    /// </summary>
    public string State { get; set; } = "";

    /// <summary>
    /// 证书 C（两位国家码，如 <c>CN</c>）。
    /// </summary>
    public string Country { get; set; } = "";

    /// <summary>
    /// keystore 输出路径（必填；已存在会被覆盖）。
    /// </summary>
    public string OutputPath { get; set; } = "";

    /// <summary>
    /// keytool.exe 路径；留空则按 PATH 解析裸命令名 <c>keytool</c>。
    /// </summary>
    public string KeytoolPath { get; set; } = "";
}

/// <summary>
/// 已安装软件信息（<c>native.ListInstalledApps</c> 返回的元素）。
/// </summary>
internal sealed class InstalledAppDto
{
    /// <summary>
    /// 稳定标识：SHA256(安装目录 + 显示名，均转大写)，用于去重。
    /// </summary>
    public string Id { get; init; } = "";

    /// <summary>
    /// 软件显示名。
    /// </summary>
    public string DisplayName { get; init; } = "";

    /// <summary>
    /// 显示版本号；注册表未记录时为空串。
    /// </summary>
    public string DisplayVersion { get; init; } = "";

    /// <summary>
    /// 发布者；注册表未记录时为空串。
    /// </summary>
    public string Publisher { get; init; } = "";

    /// <summary>
    /// 安装目录；注册表未记录时由卸载命令所在目录推断。
    /// </summary>
    public string InstallLocation { get; init; } = "";

    /// <summary>
    /// 安装日期，格式 <c>yyyy-MM-dd</c>；未记录或格式非法时为空串。
    /// </summary>
    public string InstallDate { get; init; } = "";

    /// <summary>
    /// 占用空间（字节，由 <c>EstimatedSize</c>(KB) 换算）；未记录时为 0。
    /// </summary>
    public long SizeBytes { get; init; }

    /// <summary>
    /// 已格式化的大小（如「128 MB」）。
    /// </summary>
    public string Size { get; init; } = "";

    /// <summary>
    /// 是否为系统组件（<c>SystemComponent = 1</c>）。
    /// </summary>
    public bool IsSystem { get; init; }

    /// <summary>
    /// 注册表 <c>UninstallString</c> 原文。
    /// </summary>
    public string UninstallString { get; init; } = "";

    /// <summary>
    /// 图标来源（已去引号 / 去图标索引 / 展开环境变量）；可能为空 —— 为空时前端走兜底图。
    /// </summary>
    /// <remarks>
    /// 由 <c>native.GetFileIcons</c> 提取像素，不在这里内联成 base64。
    /// </remarks>
    public string IconPath { get; init; } = "";
}
