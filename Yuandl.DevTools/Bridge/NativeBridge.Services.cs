using System.Diagnostics;
using System.IO;
using System.ServiceProcess;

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
    /// <summary>列出全部 Windows 服务（名称/显示名/状态/启动类型）。</summary>
    /// <returns>BridgeResult JSON：<c>{ services: [...] }</c>，按显示名排序</returns>
    public Task<string> ServiceList()
    {
        return Task.Run(() =>
        {
            try
            {
                var services = ServiceController.GetServices()
                    .Select(s =>
                    {
                        string status;
                        try { status = s.Status.ToString(); }
                        catch { status = "Unknown"; } // 部分服务状态无法读取（权限/驱动）
                        return new
                        {
                            name = s.ServiceName,
                            displayName = s.DisplayName,
                            status,
                            startType = s.StartType.ToString(),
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

    /// <summary>对指定服务执行控制操作（仅系统允许的，未授权时由系统报错）。</summary>
    /// <param name="name">服务名（ServiceName，非显示名）</param>
    /// <param name="action">start / stop / restart</param>
    /// <returns>BridgeResult JSON：<c>{ ok, status }</c></returns>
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

    /// <summary>列出全部计划任务（schtasks /query /fo csv，过滤系统文件夹行）。</summary>
    /// <returns>BridgeResult JSON：<c>{ tasks: [{ name, nextRun, status }] }</c></returns>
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

    /// <summary>对指定计划任务执行控制操作。</summary>
    /// <param name="name">任务路径名（含文件夹前缀，如 <c>\MyTasks\Backup</c>）</param>
    /// <param name="action">run / end / enable / disable / delete</param>
    /// <returns>BridgeResult JSON：<c>{ ok, output }</c></returns>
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

    /// <summary>跑一条 schtasks 命令，回 (退出码, 标准输出, 标准错误)。</summary>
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

    /// <summary>把 CSV 文本切成行（处理引号内逗号 / 双写引号转义）；第一行为表头时由调用方自行跳过。</summary>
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
}
