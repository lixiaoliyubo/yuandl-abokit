using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Yuandl.DevTools.Interop;
using Yuandl.Extensions.Interop;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象——Windows 服务 / 计划任务管理（服务与任务页）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么不用 ServiceController 直接拿描述</b>：描述在注册表 / WMI 里，取全量描述需要
/// <c>System.Management</c> 额外依赖；列表页只给 名称 / 显示名 / 状态 / 启动类型，
/// 够用且快（GetServices 一次全量枚举）。
/// </para>
/// <para>
/// <b>计划任务为什么走 schtasks</b>：计划任务 COM 接口（TaskScheduler）互斥杂、
/// Win32 API 冗长；<c>schtasks /query /fo csv</c> 输出稳定可解析（带引号字段需按 CSV 规则切）。
/// 控制类操作（运行/结束/启用/禁用/删除）同样走 schtasks 子进程。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 列出全部 Windows 服务（名称/显示名/状态/启动类型）。
    /// </summary>
    /// <returns>
    /// BridgeResult JSON：<c>{ services: [...] }</c>，按显示名排序
    /// </returns>
    public Task<string> ServiceList()
    {
        return Task.Run(() =>
        {
            try
            {
                // 启动类型从注册表读，而不是 ServiceController.StartType ——
                // 后者把「延迟自动」也报成 Automatic，界面上就分不出这两种自启动方式。
                Dictionary<string, string> startModes = ReadServiceStartModes();

                var services = ServiceController.GetServices()
                    .Select(s =>
                    {
                        string status;
                        try { status = s.Status.ToString(); }
                        catch { status = "Unknown"; } // 部分服务状态无法读取（权限/驱动）
                        startModes.TryGetValue(s.ServiceName, out string? mode);
                        return new
                        {
                            name = s.ServiceName,
                            displayName = s.DisplayName,
                            status,
                            startType = s.StartType.ToString(),
                            startMode = mode ?? "auto",
                            canStop = s.CanStop,
                        };
                    })
                    .OrderBy(s => s.displayName, StringComparer.CurrentCulture)
                    .ToList();

                return BridgeResult.OkJson(new { services });
            }
            catch (Exception ex)
            {
                return BridgeResult.FailJson("ServiceListFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
            }
        });
    }

    /// <summary>
    /// 对指定服务执行控制操作（仅系统允许的，未授权时由系统报错）。
    /// </summary>
    /// <param name="name">
    /// 服务名（ServiceName，非显示名）
    /// </param>
    /// <param name="action">
    /// start / stop / restart
    /// </param>
    /// <returns>
    /// BridgeResult JSON：<c>{ ok, status }</c>
    /// </returns>
    public async Task<string> ServiceAction(string name, string action)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return BridgeResult.FailJson("InvalidParams", string.Empty, "pages.winServices.errors.serviceNameRequired");
        }

        try
        {
            using var sc = new ServiceController(name);
            switch ((action ?? "").ToLowerInvariant())
            {
                case "start":
                    if (sc.Status != ServiceControllerStatus.Running) sc.Start();
                    break;
                case "stop":
                    if (sc.CanStop) sc.Stop();
                    else return BridgeResult.FailJson("NotStoppable", string.Empty, "pages.host.errors.NotStoppable");
                    break;
                case "restart":
                    if (sc.CanStop)
                    {
                        sc.Stop();
                        sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
                    }
                    sc.Start();
                    break;
                default:
                    return BridgeResult.FailJson("UnknownAction", string.Empty, "pages.host.errors.UnknownAction");
            }

            // 等状态落地再回（上限 30s，避免前端拿到中间态）
            try { sc.WaitForStatus(
                action == "stop" ? ServiceControllerStatus.Stopped : ServiceControllerStatus.Running,
                TimeSpan.FromSeconds(30)); }
            catch { /* 超时就回当前状态 */ }
            sc.Refresh();

            return BridgeResult.OkJson(new { ok = true, status = sc.Status.ToString() });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("ServiceActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 修改服务的启动类型（自动 / 延迟自动 / 手动 / 禁用）。
    /// </summary>
    /// <param name="name">
    /// 服务名（ServiceName，非显示名）。
    /// </param>
    /// <param name="mode">
    /// 启动类型：<c>auto</c>（自动）/ <c>delayed-auto</c>（延迟自动）/ <c>manual</c>（手动）/ <c>disabled</c>（禁用）。
    /// </param>
    /// <returns>
    /// BridgeResult JSON：<c>{ ok, startType }</c>。
    /// </returns>
    public Task<string> ServiceSetStartMode(string name, string mode)
    {
        if (!IsValidServiceName(name))
        {
            return Task.FromResult(BridgeResult.FailJson(
                "InvalidParams", string.Empty, "pages.winServices.errors.invalidServiceName"));
        }

        if (!TryMapStartMode(mode, out uint startType, out bool delayed))
        {
            return Task.FromResult(BridgeResult.FailJson(
                "InvalidParams", string.Empty, "pages.winServices.errors.invalidStartMode"));
        }

        if (!ElevationHelper.IsElevated())
        {
            return Task.FromResult(BridgeResult.FailJson(
                "ElevationRequired", string.Empty, "pages.winServices.errors.elevationRequired"));
        }

        try
        {
            IntPtr scm = ServiceInterop.OpenSCManager(null, null, ServiceInterop.ScManagerAllAccess);
            if (scm == IntPtr.Zero)
            {
                return Task.FromResult(LastErrorFailJson("ServiceSetStartModeFailed", "OpenSCManager"));
            }

            IntPtr svc = ServiceInterop.OpenService(scm, name, ServiceInterop.ServiceChangeConfig);
            if (svc == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                ServiceInterop.CloseServiceHandle(scm);
                return Task.FromResult(MapWin32Error(err, "ServiceSetStartModeFailed", "OpenService"));
            }

            // 先改启动类型，再单独设「延迟自动」标志 —— 二者是两个独立的注册表值。
            bool ok = ServiceInterop.ChangeServiceConfig(
                svc,
                ServiceInterop.ServiceNoChange,
                startType,
                ServiceInterop.ServiceNoChange,
                null, null, IntPtr.Zero, null, null, null);

            if (ok && delayed)
            {
                ok = SetDelayedAutoStart(svc, true);
            }
            else if (ok && startType != ServiceInterop.ServiceAutoStart)
            {
                // 切回手动/禁用时清掉延迟标志，避免残留导致下次开机行为不符预期
                ok = SetDelayedAutoStart(svc, false);
            }

            int lastErr = ok ? 0 : Marshal.GetLastWin32Error();
            ServiceInterop.CloseServiceHandle(svc);
            ServiceInterop.CloseServiceHandle(scm);

            return Task.FromResult(ok
                ? BridgeResult.OkJson(new { ok = true, startType = mode.Trim().ToLowerInvariant() })
                : MapWin32Error(lastErr, "ServiceSetStartModeFailed", "ChangeServiceConfig"));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson(
                "ServiceSetStartModeFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 修改服务的显示名、描述与启动类型（编辑弹窗用）。
    /// </summary>
    /// <param name="optionsJson">
    /// JSON：<c>{ name, displayName, description, startMode }</c>。
    /// 只有显式给出的字段才会被改动 —— <c>description</c> 传空串表示清空描述，
    /// 字段缺失（<c>null</c>）表示保持原值。
    /// </param>
    /// <returns>
    /// BridgeResult JSON：<c>{ ok, startType }</c>。
    /// </returns>
    public Task<string> ServiceUpdate(string optionsJson)
    {
        ServiceUpdateOptions? options;
        try
        {
            options = BridgeJson.Deserialize<ServiceUpdateOptions>(optionsJson ?? string.Empty);
        }
        catch (JsonException)
        {
            return Task.FromResult(BridgeResult.FailJson(
                "InvalidParams", string.Empty, "pages.winServices.errors.invalidOptions"));
        }

        if (options is null || !IsValidServiceName(options.Name))
        {
            return Task.FromResult(BridgeResult.FailJson(
                "InvalidParams", string.Empty, "pages.winServices.errors.invalidServiceName"));
        }

        bool hasStartMode = options.StartMode is not null;
        if (hasStartMode && !TryMapStartMode(options.StartMode, out _, out _))
        {
            return Task.FromResult(BridgeResult.FailJson(
                "InvalidParams", string.Empty, "pages.winServices.errors.invalidStartMode"));
        }

        if (!ElevationHelper.IsElevated())
        {
            return Task.FromResult(BridgeResult.FailJson(
                "ElevationRequired", string.Empty, "pages.winServices.errors.elevationRequired"));
        }

        string serviceName = options.Name!.Trim();

        try
        {
            IntPtr scm = ServiceInterop.OpenSCManager(null, null, ServiceInterop.ScManagerAllAccess);
            if (scm == IntPtr.Zero)
            {
                return Task.FromResult(LastErrorFailJson("ServiceUpdateFailed", "OpenSCManager"));
            }

            IntPtr svc = ServiceInterop.OpenService(scm, serviceName, ServiceInterop.ServiceChangeConfig);
            if (svc == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                ServiceInterop.CloseServiceHandle(scm);
                return Task.FromResult(MapWin32Error(err, "ServiceUpdateFailed", "OpenService"));
            }

            // 显示名与描述走 ChangeServiceConfig2（与启动类型是两类不同的配置项）
            if (options.DisplayName is not null)
            {
                TrySetServiceDisplayName(svc, options.DisplayName.Trim());
            }

            if (options.Description is not null)
            {
                TrySetServiceDescription(svc, options.Description.Trim());
            }

            string startType = options.StartMode?.Trim().ToLowerInvariant() ?? string.Empty;
            if (hasStartMode && TryMapStartMode(options.StartMode, out uint startTypeValue, out bool delayed))
            {
                bool ok = ServiceInterop.ChangeServiceConfig(
                    svc,
                    ServiceInterop.ServiceNoChange,
                    startTypeValue,
                    ServiceInterop.ServiceNoChange,
                    null, null, IntPtr.Zero, null, null, null);

                if (ok)
                {
                    SetDelayedAutoStart(svc, delayed);
                }
                else
                {
                    int err = Marshal.GetLastWin32Error();
                    ServiceInterop.CloseServiceHandle(svc);
                    ServiceInterop.CloseServiceHandle(scm);
                    return Task.FromResult(MapWin32Error(err, "ServiceUpdateFailed", "ChangeServiceConfig"));
                }
            }

            ServiceInterop.CloseServiceHandle(svc);
            ServiceInterop.CloseServiceHandle(scm);

            return Task.FromResult(BridgeResult.OkJson(new { ok = true, startType }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson(
                "ServiceUpdateFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 创建一个新的 Windows 服务。
    /// </summary>
    /// <param name="optionsJson">
    /// JSON：<c>{ name, displayName, binPath, startMode, description }</c>。
    /// <c>name</c> 必填；<c>binPath</c> 必须是已存在的 <c>.exe</c> 绝对路径；
    /// <c>startMode</c> 缺省为 <c>manual</c>；<c>description</c> 可空。
    /// </param>
    /// <returns>
    /// BridgeResult JSON：<c>{ ok, name }</c>。
    /// </returns>
    public Task<string> ServiceCreate(string optionsJson)
    {
        ServiceCreateOptions? options;
        try
        {
            options = BridgeJson.Deserialize<ServiceCreateOptions>(optionsJson ?? string.Empty);
        }
        catch (JsonException)
        {
            return Task.FromResult(BridgeResult.FailJson(
                "InvalidParams", string.Empty, "pages.winServices.errors.invalidOptions"));
        }

        if (options is null || !IsValidServiceName(options.Name))
        {
            return Task.FromResult(BridgeResult.FailJson(
                "InvalidParams", string.Empty, "pages.winServices.errors.invalidServiceName"));
        }

        if (!TryMapStartMode(options.StartMode, out uint startType, out bool delayed))
        {
            return Task.FromResult(BridgeResult.FailJson(
                "InvalidParams", string.Empty, "pages.winServices.errors.invalidStartMode"));
        }

        string binPath = (options.BinPath ?? string.Empty).Trim();
        if (binPath.Length == 0)
        {
            return Task.FromResult(BridgeResult.FailJson(
                "InvalidParams", string.Empty, "pages.winServices.errors.binPathRequired"));
        }

        if (!File.Exists(binPath))
        {
            return Task.FromResult(BridgeResult.FailJson(
                "NotFound", string.Empty, "pages.winServices.errors.binPathNotFound"));
        }

        if (!ElevationHelper.IsElevated())
        {
            return Task.FromResult(BridgeResult.FailJson(
                "ElevationRequired", string.Empty, "pages.winServices.errors.elevationRequired"));
        }

        string serviceName = options.Name!.Trim();
        string displayName = string.IsNullOrWhiteSpace(options.DisplayName)
            ? serviceName
            : options.DisplayName.Trim();

        try
        {
            IntPtr scm = ServiceInterop.OpenSCManager(null, null, ServiceInterop.ScManagerAllAccess);
            if (scm == IntPtr.Zero)
            {
                return Task.FromResult(LastErrorFailJson("ServiceCreateFailed", "OpenSCManager"));
            }

            // 🔴 binPath 含空格时必须整体加引号，否则 SCM 会把路径从空格处截断，
            //    服务能建出来但一启动就失败（Windows 服务的 ImagePath 约定）。
            string imagePath = binPath.Contains(' ') ? $"\"{binPath}\"" : binPath;

            IntPtr svc = ServiceInterop.CreateService(
                scm,
                serviceName,
                displayName,
                ServiceInterop.ServiceAllAccess,
                ServiceInterop.ServiceWin32OwnProcess,
                startType,
                ServiceInterop.ServiceErrorNormal,
                imagePath,
                null, IntPtr.Zero, null, null, null);

            if (svc == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                ServiceInterop.CloseServiceHandle(scm);
                return Task.FromResult(MapWin32Error(err, "ServiceCreateFailed", "CreateService"));
            }

            // 描述与「延迟自动」是额外配置项，建服务时一并补上（失败不影响主流程）。
            if (!string.IsNullOrWhiteSpace(options.Description))
            {
                TrySetServiceDescription(svc, options.Description.Trim());
            }

            if (delayed)
            {
                SetDelayedAutoStart(svc, true);
            }

            ServiceInterop.CloseServiceHandle(svc);
            ServiceInterop.CloseServiceHandle(scm);

            return Task.FromResult(BridgeResult.OkJson(new { ok = true, name = serviceName }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson(
                "ServiceCreateFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 删除一个 Windows 服务（服务正在运行时会被标记为待删除，重启后彻底移除）。
    /// </summary>
    /// <param name="name">
    /// 服务名（ServiceName，非显示名）。
    /// </param>
    /// <returns>
    /// BridgeResult JSON：<c>{ ok }</c>。
    /// </returns>
    public Task<string> ServiceDelete(string name)
    {
        if (!IsValidServiceName(name))
        {
            return Task.FromResult(BridgeResult.FailJson(
                "InvalidParams", string.Empty, "pages.winServices.errors.invalidServiceName"));
        }

        if (!ElevationHelper.IsElevated())
        {
            return Task.FromResult(BridgeResult.FailJson(
                "ElevationRequired", string.Empty, "pages.winServices.errors.elevationRequired"));
        }

        try
        {
            IntPtr scm = ServiceInterop.OpenSCManager(null, null, ServiceInterop.ScManagerAllAccess);
            if (scm == IntPtr.Zero)
            {
                return Task.FromResult(LastErrorFailJson("ServiceDeleteFailed", "OpenSCManager"));
            }

            IntPtr svc = ServiceInterop.OpenService(scm, name, ServiceInterop.ServiceDelete);
            if (svc == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                ServiceInterop.CloseServiceHandle(scm);
                return Task.FromResult(MapWin32Error(err, "ServiceDeleteFailed", "OpenService"));
            }

            bool ok = ServiceInterop.DeleteService(svc);
            int lastErr = ok ? 0 : Marshal.GetLastWin32Error();
            ServiceInterop.CloseServiceHandle(svc);
            ServiceInterop.CloseServiceHandle(scm);

            return Task.FromResult(ok
                ? BridgeResult.OkJson(new { ok = true })
                : MapWin32Error(lastErr, "ServiceDeleteFailed", "DeleteService"));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson(
                "ServiceDeleteFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 列出全部计划任务（schtasks /query /fo csv，过滤系统文件夹行）。
    /// </summary>
    /// <returns>
    /// BridgeResult JSON：<c>{ tasks: [{ name, nextRun, status }] }</c>
    /// </returns>
    public async Task<string> TaskList()
    {
        try
        {
            (int code, string stdout, string err) = await RunSchtasks("/query /fo csv");
            if (code != 0)
            {
                return BridgeResult.FailJson("TaskListFailed", err!, "pages.host.detail.failed", new { detail = err });
            }

            var tasks = ParseCsvLines(stdout)
                .Where(row => row.Count >= 3 && !string.IsNullOrWhiteSpace(row[2]))
                .Select(row => new
                {
                    name = row[0].TrimStart('\\'),
                    nextRun = row[1],
                    status = row[2],
                })
                .ToList();

            return BridgeResult.OkJson(new { tasks });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("TaskListFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 对指定计划任务执行控制操作。
    /// </summary>
    /// <param name="name">
    /// 任务路径名（含文件夹前缀，如 <c>\MyTasks\Backup</c>）
    /// </param>
    /// <param name="action">
    /// run / end / enable / disable / delete
    /// </param>
    /// <returns>
    /// BridgeResult JSON：<c>{ ok, output }</c>
    /// </returns>
    public async Task<string> TaskAction(string name, string action)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return BridgeResult.FailJson("InvalidParams", string.Empty, "pages.winServices.errors.taskNameRequired");
        }

        string args = (action ?? "").ToLowerInvariant() switch
        {
            "run" => $"/run /tn \"{name}\"",
            "end" => $"/end /tn \"{name}\"",
            "enable" => $"/change /tn \"{name}\" /enable",
            "disable" => $"/change /tn \"{name}\" /disable",
            "delete" => $"/delete /tn \"{name}\" /f",
            _ => "",
        };

        if (args.Length == 0)
        {
            return BridgeResult.FailJson("UnknownAction", string.Empty, "pages.host.errors.UnknownAction");
        }

        try
        {
            (int code, string stdout, string err) = await RunSchtasks(args);
            return code == 0
                ? BridgeResult.OkJson(new { ok = true, output = stdout.Trim() })
                : BridgeResult.FailJson(
                    "TaskActionFailed",
                    string.IsNullOrWhiteSpace(err) ? stdout.Trim() : err.Trim(),
                    "pages.host.detail.failed",
                    new { detail = string.IsNullOrWhiteSpace(err) ? stdout.Trim() : err.Trim() });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("TaskActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 跑一条 schtasks 命令，回 (退出码, 标准输出, 标准错误)。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>为什么不能直接写 "schtasks.exe"</b>：本应用以 x86（Prefer32Bit）运行在
    /// 64 位 Windows 上时，`CreateProcess` 的 PATH 搜索会被 WOW64 文件系统重定向
    /// 带去 <c>SysWOW64</c>，而 <c>SysWOW64</c> 里**没有** schtasks.exe —— 表现为
    /// 启动进程直接抛「拒绝访问」（0x80070005），页面报「读取计划任务失败」。
    /// 正解是按进程位数解析出真正的 System32：
    /// <list type="bullet">
    ///   <item>64 位进程 → <c>C:\Windows\System32\schtasks.exe</c></item>
    ///   <item>32 位进程 → <c>C:\Windows\Sysnative\schtasks.exe</c>（WOW64 提供的别名，
    ///         指向真实的 System32；写 System32 会被重定向回 SysWOW64）</item>
    /// </list>
    /// </remarks>
    private static string ResolveSchtasksPath()
    {
        string windir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        bool is64 = Environment.Is64BitProcess;
        string candidate = is64
            ? Path.Combine(windir, "System32", "schtasks.exe")
            : Path.Combine(windir, "Sysnative", "schtasks.exe");

        if (File.Exists(candidate))
        {
            return candidate;
        }

        // Sysnative 只在 WOW64 下存在；进程意外是 32 位但系统也是 32 位时，
        // System32 就是真身（无重定向），直接用它。
        string fallback = Path.Combine(windir, "System32", "schtasks.exe");
        return File.Exists(fallback) ? fallback : "schtasks.exe";
    }

    private static async Task<(int Code, string Stdout, string Stderr)> RunSchtasks(string arguments)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ResolveSchtasksPath(),
            Arguments = arguments,
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            // schtasks 在中文 Windows 下按控制台 OEM 码页（936/GBK）输出多字节任务名。
            // 936 依赖 CodePagesEncodingProvider —— 已在 App.OnStartup 全局注册（幂等）。
            StandardOutputEncoding = System.Text.Encoding.GetEncoding(936),
            StandardErrorEncoding = System.Text.Encoding.GetEncoding(936),
        };
        using Process proc = Process.Start(psi)!;
        string stdout = await proc.StandardOutput.ReadToEndAsync();
        string err = await proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync();
        return (proc.ExitCode, stdout, err);
    }

    /// <summary>
    /// 把 CSV 文本切成行（处理引号内逗号 / 双写引号转义）；第一行为表头时由调用方自行跳过。
    /// </summary>
    private static List<List<string>> ParseCsvLines(string text)
    {
        var result = new List<List<string>>();
        foreach (string rawLine in text.Replace("\r\n", "\n").Split('\n'))
        {
            if (rawLine.Length == 0) continue;
            var row = new List<string>();
            var sb = new System.Text.StringBuilder();
            bool inQuote = false;
            for (int i = 0; i < rawLine.Length; i++)
            {
                char c = rawLine[i];
                if (inQuote)
                {
                    if (c == '"')
                    {
                        if (i + 1 < rawLine.Length && rawLine[i + 1] == '"') { sb.Append('"'); i++; }
                        else inQuote = false;
                    }
                    else sb.Append(c);
                }
                else if (c == '"') inQuote = true;
                else if (c == ',') { row.Add(sb.ToString()); sb.Clear(); }
                else sb.Append(c);
            }
            row.Add(sb.ToString());
            result.Add(row);
        }
        return result;
    }

    // ------------------------------------------------------------------
    // 服务创建 / 修改 / 删除 —— 私有辅助
    // ------------------------------------------------------------------

    /// <summary>
    /// 服务名的合法字符集（与服务控制管理器一致：仅允许字母数字与 <c>_ . -</c>）。
    /// </summary>
    /// <remarks>
    /// 🔴 这不只是"防手滑"：服务名会进注册表键名（<c>HKLM\SYSTEM\CurrentControlSet\Services\</c>），
    ///    放开 <c>\ / : * ? " &lt; &gt; |</c> 等字符会建出打不开、删不掉的僵尸键。
    /// </remarks>
    private static readonly Regex ServiceNameRegex = new(@"^[A-Za-z0-9_.\-]{1,256}$", RegexOptions.Compiled);

    /// <summary>
    /// 校验服务名是否合法。
    /// </summary>
    /// <param name="name">
    /// 待校验的服务名。
    /// </param>
    /// <returns>
    /// 是否合法。
    /// </returns>
    private static bool IsValidServiceName(string? name)
    {
        return !string.IsNullOrWhiteSpace(name) && ServiceNameRegex.IsMatch(name.Trim());
    }

    /// <summary>
    /// 把界面上的启动类型映射成 SCM 的启动类型常量。
    /// </summary>
    /// <param name="mode">
    /// <c>auto</c> / <c>delayed-auto</c> / <c>manual</c> / <c>disabled</c>；空值按 <c>manual</c> 处理。
    /// </param>
    /// <param name="startType">
    /// 输出：SCM 启动类型常量。
    /// </param>
    /// <param name="delayed">
    /// 输出：是否需要额外设置「延迟自动」标志。
    /// </param>
    /// <returns>
    /// 模式是否可识别。
    /// </returns>
    private static bool TryMapStartMode(string? mode, out uint startType, out bool delayed)
    {
        string normalized = (mode ?? string.Empty).Trim().ToLowerInvariant();
        switch (normalized)
        {
            case "":
            case "manual":
                startType = ServiceInterop.ServiceDemandStart;
                delayed = false;
                return true;
            case "auto":
                startType = ServiceInterop.ServiceAutoStart;
                delayed = false;
                return true;
            case "delayed-auto":
                startType = ServiceInterop.ServiceAutoStart;
                delayed = true;
                return true;
            case "disabled":
                startType = ServiceInterop.ServiceDisabled;
                delayed = false;
                return true;
            default:
                startType = ServiceInterop.ServiceNoChange;
                delayed = false;
                return false;
        }
    }

    /// <summary>
    /// 设置服务的「延迟自动启动」标志。
    /// </summary>
    /// <param name="service">
    /// 服务句柄。
    /// </param>
    /// <param name="enabled">
    /// 是否延迟。
    /// </param>
    /// <returns>
    /// 是否成功。
    /// </returns>
    private static bool SetDelayedAutoStart(IntPtr service, bool enabled)
    {
        var info = new ServiceInterop.ServiceDelayedAutoStartInfo { DelayedAutostart = enabled };
        int size = Marshal.SizeOf<ServiceInterop.ServiceDelayedAutoStartInfo>();
        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(info, buffer, false);
            return ServiceInterop.ChangeServiceConfig2(
                service, ServiceInterop.ServiceConfigDelayedAutoStartInfo, buffer);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>
    /// 设置服务显示名（失败不抛 —— 显示名是次要信息，不该让整次修改失败）。
    /// </summary>
    /// <param name="service">
    /// 服务句柄。
    /// </param>
    /// <param name="displayName">
    /// 显示名。
    /// </param>
    private static void TrySetServiceDisplayName(IntPtr service, string displayName)
    {
        IntPtr text = IntPtr.Zero;
        IntPtr buffer = IntPtr.Zero;
        try
        {
            text = Marshal.StringToHGlobalUni(displayName);
            var info = new ServiceInterop.ServiceDisplayName { DisplayName = text };
            int size = Marshal.SizeOf<ServiceInterop.ServiceDisplayName>();
            buffer = Marshal.AllocHGlobal(size);
            Marshal.StructureToPtr(info, buffer, false);
            ServiceInterop.ChangeServiceConfig2(service, ServiceInterop.ServiceConfigDisplayName, buffer);
        }
        catch
        {
            // 显示名写不进去不影响其余字段生效
        }
        finally
        {
            if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            if (text != IntPtr.Zero) Marshal.FreeHGlobal(text);
        }
    }

    /// <summary>
    /// 设置服务描述（失败不抛 —— 描述是次要信息，不该让整次创建失败）。
    /// </summary>
    /// <param name="service">
    /// 服务句柄。
    /// </param>
    /// <param name="description">
    /// 描述文本。
    /// </param>
    private static void TrySetServiceDescription(IntPtr service, string description)
    {
        IntPtr text = IntPtr.Zero;
        IntPtr buffer = IntPtr.Zero;
        try
        {
            text = Marshal.StringToHGlobalUni(description);
            var info = new ServiceInterop.ServiceDescription { Description = text };
            int size = Marshal.SizeOf<ServiceInterop.ServiceDescription>();
            buffer = Marshal.AllocHGlobal(size);
            Marshal.StructureToPtr(info, buffer, false);
            ServiceInterop.ChangeServiceConfig2(service, ServiceInterop.ServiceConfigDescription, buffer);
        }
        catch
        {
            // 描述写不进去（如权限不足）不影响服务主体已创建的事实
        }
        finally
        {
            if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            if (text != IntPtr.Zero) Marshal.FreeHGlobal(text);
        }
    }

    /// <summary>
    /// 读全部服务的启动模式（含「延迟自动」）。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>为什么不直接用 <c>ServiceController.StartType</c></b>：它只区分
    /// <c>Automatic / Manual / Disabled</c>，**把「延迟自动」也报成 Automatic** ——
    /// 界面上就分不出这两种自启动方式，用户改回去时会把延迟特性丢掉。
    /// 注册表 <c>Start</c>（DWORD）+ <c>DelayedAutostart</c>（DWORD）才是完整信息。
    /// </remarks>
    /// <returns>
    /// 服务名 → 启动模式（<c>auto</c> / <c>delayed-auto</c> / <c>manual</c> / <c>disabled</c>）。
    /// </returns>
    private static Dictionary<string, string> ReadServiceStartModes()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using RegistryKey? root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
            if (root is null) return result;

            foreach (string name in root.GetSubKeyNames())
            {
                using RegistryKey? key = root.OpenSubKey(name);
                if (key is null) continue;

                object? startValue = key.GetValue("Start");
                if (startValue is not int start) continue;

                bool delayed = key.GetValue("DelayedAutostart") is int flag && flag != 0;
                uint startCode = (uint)start;
                result[name] = startCode switch
                {
                    ServiceInterop.ServiceBootStart => "boot",
                    ServiceInterop.ServiceSystemStart => "system",
                    ServiceInterop.ServiceAutoStart => delayed ? "delayed-auto" : "auto",
                    ServiceInterop.ServiceDemandStart => "manual",
                    ServiceInterop.ServiceDisabled => "disabled",
                    _ => "manual",
                };
            }
        }
        catch
        {
            // 读不到就退化成"空字典"，列表照常出，只是启动类型列显示默认值
        }

        return result;
    }

    /// <summary>
    /// 把 Win32 错误码映射成稳定的失败码 + 词条键。
    /// </summary>
    /// <param name="errorCode">
    /// Win32 错误码。
    /// </param>
    /// <param name="fallbackCode">
    /// 无法识别时的兜底错误码。
    /// </param>
    /// <param name="operation">
    /// 出错的 Win32 调用名（用于诊断）。
    /// </param>
    /// <returns>
    /// BridgeResult 失败 JSON。
    /// </returns>
    private static string MapWin32Error(int errorCode, string fallbackCode, string operation)
    {
        string detail = $"{operation} failed (Win32 {errorCode})";
        return errorCode switch
        {
            ServiceInterop.ErrorAccessDenied => BridgeResult.FailJson(
                "AccessDenied", detail, "pages.winServices.errors.accessDenied"),
            ServiceInterop.ErrorServiceDoesNotExist => BridgeResult.FailJson(
                "NotFound", detail, "pages.winServices.errors.serviceNotFound"),
            ServiceInterop.ErrorServiceExists => BridgeResult.FailJson(
                "ServiceExists", detail, "pages.winServices.errors.serviceExists"),
            ServiceInterop.ErrorServiceMarkedForDelete => BridgeResult.FailJson(
                "ServiceMarkedForDelete", detail, "pages.winServices.errors.serviceMarkedForDelete"),
            ServiceInterop.ErrorServiceAlreadyRunning => BridgeResult.FailJson(
                "ServiceAlreadyRunning", detail, "pages.winServices.errors.serviceAlreadyRunning"),
            _ => BridgeResult.FailJson(fallbackCode, detail, "pages.host.detail.failed", new { detail }),
        };
    }

    /// <summary>
    /// 生成"某个 Win32 调用刚失败"的失败 JSON。
    /// </summary>
    /// <param name="fallbackCode">
    /// 兜底错误码。
    /// </param>
    /// <param name="operation">
    /// 出错的 Win32 调用名。
    /// </param>
    /// <returns>
    /// BridgeResult 失败 JSON。
    /// </returns>
    private static string LastErrorFailJson(string fallbackCode, string operation)
    {
        return MapWin32Error(Marshal.GetLastWin32Error(), fallbackCode, operation);
    }
}

/// <summary>
/// 创建服务的入参（前端 <c>ServiceCreate</c> 传的 JSON）。
/// </summary>
internal sealed class ServiceCreateOptions
{
    /// <summary>
    /// 服务名（ServiceName，非显示名）。
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// 显示名；为空时用服务名。
    /// </summary>
    public string? DisplayName { get; set; }

    /// <summary>
    /// 可执行文件绝对路径。
    /// </summary>
    public string? BinPath { get; set; }

    /// <summary>
    /// 启动类型：<c>auto</c> / <c>delayed-auto</c> / <c>manual</c> / <c>disabled</c>。
    /// </summary>
    public string? StartMode { get; set; }

    /// <summary>
    /// 服务描述。
    /// </summary>
    public string? Description { get; set; }
}

/// <summary>
/// 修改服务的入参（前端 <c>ServiceUpdate</c> 传的 JSON）。
/// </summary>
internal sealed class ServiceUpdateOptions
{
    /// <summary>
    /// 服务名（ServiceName，非显示名）。
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// 显示名；<see langword="null"/> 表示保持原值。
    /// </summary>
    public string? DisplayName { get; set; }

    /// <summary>
    /// 服务描述；空串表示清空，<see langword="null"/> 表示保持原值。
    /// </summary>
    public string? Description { get; set; }

    /// <summary>
    /// 启动类型；<see langword="null"/> 表示保持原值。
    /// </summary>
    public string? StartMode { get; set; }
}
