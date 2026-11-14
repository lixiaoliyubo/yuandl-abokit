// 【宿主桥接】Yuandl.DevTools/Bridge/system/NativeBridge.Services.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Yuandl.Platform.Interop;
using Yuandl.Services.FileSystem;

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
    /// <returns>BridgeResult JSON：<c>{ services: [...] }</c>，按显示名排序</returns>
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

    /// <summary>
    /// 修改服务的启动类型（自动 / 延迟自动 / 手动 / 禁用）。
    /// </summary>
    /// <param name="name">服务名（ServiceName，非显示名）。</param>
    /// <param name="mode">启动类型：<c>auto</c>（自动）/ <c>delayed-auto</c>（延迟自动）/ <c>manual</c>（手动）/ <c>disabled</c>（禁用）。</param>
    /// <returns>BridgeResult JSON：<c>{ ok, startType }</c>。</returns>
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

            DiagLog($"ServiceSetStartMode 开始：name={name} mode={mode} → startType={startType} delayed={delayed}");

            // 先改启动类型，再单独设「延迟自动」标志 —— 二者是两个独立的注册表值。
            bool ok = ServiceInterop.ChangeServiceConfig(
                svc,
                ServiceInterop.ServiceNoChange,
                startType,
                ServiceInterop.ServiceNoChange,
                null, null, IntPtr.Zero, null, null, null,
                null); // lpDisplayName —— 不改；🔴 此参数不能漏（见 ServiceInterop 注释）
            DiagLog($"ServiceSetStartMode ← ChangeServiceConfig(ok={ok})");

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
    /// <param name="optionsJson">JSON：<c>{ name, displayName, description, startMode }</c>。只有显式给出的字段才会被改动 —— <c>description</c> 传空串表示清空描述，字段缺失（<c>null</c>）表示保持原值。</param>
    /// <returns>BridgeResult JSON：<c>{ ok, startType }</c>。</returns>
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

            DiagLog($"ServiceUpdate 开始：name={serviceName} displayName={Truncate(options.DisplayName, 80)} " +
                    $"descLen={options.Description?.Length} startMode={options.StartMode}");

            // 显示名走 ChangeServiceConfig 的 lpDisplayName；描述走 ChangeServiceConfig2(DESCRIPTION)
            if (options.DisplayName is not null)
            {
                DiagLog("ServiceUpdate → ChangeServiceConfig(lpDisplayName)");
                bool nameOk = TrySetServiceDisplayName(svc, options.DisplayName.Trim());
                DiagLog($"ServiceUpdate ← ChangeServiceConfig(lpDisplayName) = {nameOk} (err={Marshal.GetLastWin32Error()})");
            }

            if (options.Description is not null)
            {
                DiagLog("ServiceUpdate → ChangeServiceConfig2(DESCRIPTION)");
                TrySetServiceDescription(svc, options.Description.Trim());
                DiagLog("ServiceUpdate ← ChangeServiceConfig2(DESCRIPTION)");
            }

            string startType = options.StartMode?.Trim().ToLowerInvariant() ?? string.Empty;
            if (hasStartMode && TryMapStartMode(options.StartMode, out uint startTypeValue, out bool delayed))
            {
                DiagLog($"ServiceUpdate → ChangeServiceConfig(startType={startTypeValue})");
                bool ok = ServiceInterop.ChangeServiceConfig(
                    svc,
                    ServiceInterop.ServiceNoChange,
                    startTypeValue,
                    ServiceInterop.ServiceNoChange,
                    null, null, IntPtr.Zero, null, null, null,
                    null); // lpDisplayName —— 不改；🔴 此参数不能漏（见 ServiceInterop 注释）
                DiagLog($"ServiceUpdate ← ChangeServiceConfig(ok={ok})");

                if (ok)
                {
                    DiagLog($"ServiceUpdate → ChangeServiceConfig2(DELAYED_AUTO_START={delayed})");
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
            DiagLog("ServiceUpdate 完成");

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
    /// <param name="optionsJson">JSON：<c>{ name, displayName, binPath, startMode, description }</c>。<c>name</c> 必填；<c>binPath</c> 必须是已存在的 <c>.exe</c> 绝对路径；<c>startMode</c> 缺省为 <c>manual</c>；<c>description</c> 可空。</param>
    /// <returns>BridgeResult JSON：<c>{ ok, name }</c>。</returns>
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

            DiagLog($"ServiceCreate → CreateService(name={serviceName} startType={startType} binPath={Truncate(imagePath, 120)})");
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
    /// <param name="name">服务名（ServiceName，非显示名）。</param>
    /// <returns>BridgeResult JSON：<c>{ ok }</c>。</returns>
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
    /// 列出全部计划任务。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>首选 Task Scheduler COM（<c>Schedule.Service</c>），不再解析 schtasks 文本</b>。
    ///    <c>schtasks /query /fo csv</c> 的输出**没有稳定契约**：列数、列序、表头语言、
    ///    编码都随 Windows 版本与系统区域变化。按固定列号取字段已经踩过两次：
    ///    <list type="bullet">
    ///      <item>取到主机名当任务名 → 每行同名，界面看起来「大量重复项」；</item>
    ///      <item>按「第 N 列必须以 \ 开头」过滤 → 结构一变就一行都匹配不上 → 列表空。</item>
    ///    </list>
    ///    COM 接口给的是结构化数据（<c>Path</c> / <c>State</c> 枚举 / <c>NextRunTime</c>），
    ///    与语言、编码、列序完全无关，也不会有重复行。
    ///    只有在 COM 枚举失败或返回空时才回退到 schtasks 文本解析（兜底，不再是主路径）。
    /// </remarks>
    /// <returns>BridgeResult JSON：<c>{ tasks: [{ name, location, nextRun, triggers, status }] }</c></returns>
    public async Task<string> TaskList()
    {
        try
        {
            List<TaskEntry> tasks;
            try
            {
                // COM 调用放到线程池：Schedule.Service 的枚举可能几百毫秒，
                // 不能压住 UI 线程（否则切 tab 会明显卡顿）。
                tasks = await Task.Run(EnumerateTasksViaCom);
                DiagLog($"TaskList: COM 枚举 {tasks.Count} 条");
            }
            catch (Exception comEx)
            {
                DiagLog($"TaskList: COM 枚举失败（{comEx.GetType().Name}: {comEx.Message}），回退 schtasks");
                tasks = await EnumerateTasksViaSchtasks();
            }

            if (tasks.Count == 0)
            {
                DiagLog("TaskList: COM 结果为空，尝试 schtasks 兜底");
                tasks = await EnumerateTasksViaSchtasks();
            }

            return BridgeResult.OkJson(new
            {
                tasks = tasks
                    .OrderBy(t => t.Location, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(t => new
                    {
                        name = t.Name,
                        location = t.Location,
                        nextRun = t.NextRun,
                        triggers = t.Triggers,
                        status = t.Status,
                        description = t.Description,
                    })
                    .ToList(),
            });
        }
        catch (Exception ex)
        {
            DiagLog($"TaskList: 异常 {ex}");
            return BridgeResult.FailJson("TaskListFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 计划任务条目（宿主内部 DTO）。
    /// </summary>
    /// <param name="Name">任务名（叶子名，不含文件夹）。</param>
    /// <param name="Location">任务所在文件夹，根为 <c>\</c>。</param>
    /// <param name="NextRun">下次触发时间；从不运行时为空串。</param>
    /// <param name="Triggers">触发器类型稳定标识（逗号分隔），如 <c>Daily,Logon</c>；未知时为空串。</param>
    /// <param name="Status">状态稳定标识（Ready/Running/Disabled/Queued/Unknown）。</param>
    /// <param name="Description">任务描述（任务属性里「描述」栏的原文，可能为空）；界面悬停提示用。</param>
    private sealed record TaskEntry(
        string Name,
        string Location,
        string NextRun,
        string Triggers,
        string Status,
        string Description);

    /// <summary>
    /// 通过 Task Scheduler COM 递归枚举所有文件夹下的计划任务。
    /// </summary>
    /// <returns><see cref="TaskEntry"/> 列表。</returns>
    /// <remarks>
    /// 用 <see langword="dynamic"/> 直连 COM，避免为 ITaskService 一整套双接口
    /// （ITaskService / ITaskFolder / IRegisteredTask / 两个集合）写上百行
    /// <c>ComImport</c> 声明 —— 这里只读几个字段，动态绑定足够且不易写错 vtable 顺序。
    /// </remarks>
    private static List<TaskEntry> EnumerateTasksViaCom()
    {
        var result = new List<TaskEntry>();

        Type? comType = Type.GetTypeFromProgID("Schedule.Service");
        if (comType is null)
        {
            throw new InvalidOperationException("Schedule.Service 未注册");
        }

        dynamic service = Activator.CreateInstance(comType)!;
        service.Connect();
        CollectTasksFromFolder(service.GetFolder("\\"), result);
        return result;
    }

    /// <summary>
    /// 递归收集一个任务文件夹（及其子文件夹）下的全部任务。
    /// </summary>
    /// <param name="folder">COM 的 <c>ITaskFolder</c>。</param>
    /// <param name="sink">结果收集器。</param>
    private static void CollectTasksFromFolder(dynamic folder, List<TaskEntry> sink)
    {
        // GetTasks(1) —— 1 = TASK_ENUM_HIDDEN，隐藏任务也要（用户点了「显示隐藏」才过滤）
        dynamic tasks = folder.GetTasks(1);
        int count = (int)tasks.Count;
        for (int i = 1; i <= count; i++) // COM 集合是 1-based
        {
            dynamic task = tasks.Item(i);
            // 任务全路径形如 Microsoft\Windows\Foo\Bar（已去首反斜杠）
            string fullPath = ((string)task.Path).TrimStart('\\');
            (string location, string name) = SplitTaskPath(fullPath);
            var next = (DateTime)task.NextRunTime;
            // 从不运行的任务 NextRunTime 是 1899-12-30，显示成空而不是这个鬼日期
            string nextText = next.Year < 1980 ? string.Empty : next.ToString("yyyy-MM-dd HH:mm");
            sink.Add(new TaskEntry(
                name,
                location,
                nextText,
                DescribeTriggers(task),
                TaskStateText((int)task.State),
                DescribeTask(task)));
        }

        dynamic subFolders = folder.GetFolders(0);
        int folderCount = (int)subFolders.Count;
        for (int i = 1; i <= folderCount; i++)
        {
            CollectTasksFromFolder(subFolders.Item(i), sink);
        }
    }

    /// <summary>
    /// 把任务全路径拆成「位置（所在文件夹）」与「任务名」。
    /// </summary>
    /// <param name="fullPath">去掉首反斜杠的任务全路径，如 <c>Microsoft\Windows\Foo\Bar</c>。</param>
    /// <returns>（位置、任务名）；根目录任务的位置为 <c>\</c>。</returns>
    /// <remarks>
    /// 界面要分两列显示「任务名」和「位置」，所以这里先拆开，
    /// 免得前端再按反斜杠切一次（同一份逻辑放两端必然漂移）。
    /// </remarks>
    private static (string Location, string Name) SplitTaskPath(string fullPath)
    {
        int cut = fullPath.LastIndexOf('\\');
        if (cut < 0)
        {
            return ("\\", fullPath);
        }

        return ("\\" + fullPath[..cut], fullPath[(cut + 1)..]);
    }

    /// <summary>
    /// 读取任务自带的描述（任务属性里的「描述」栏）。
    /// </summary>
    /// <param name="task">COM 的 <c>IRegisteredTask</c>。</param>
    /// <returns>单行化后的描述文本，最长 300 字；没有描述或读取失败时为空串。</returns>
    /// <remarks>
    /// 界面上「任务名」只显示叶子名（如 <c>DouyinGuard</c>），用户看不出这条任务是干什么的；
    /// 悬停提示需要任务作者自己写的描述。描述里可能带换行，统一压成空格，
    /// 免得提示气泡被撑成一大块。读取失败按「没有描述」处理，不影响其它字段。
    /// </remarks>
    private static string DescribeTask(dynamic task)
    {
        try
        {
            string raw = (string)task.Definition.RegistrationInfo.Description ?? string.Empty;
            string flat = raw.Replace("\r", " ").Replace("\n", " ").Trim();
            while (flat.Contains("  ", StringComparison.Ordinal))
            {
                flat = flat.Replace("  ", " ", StringComparison.Ordinal);
            }

            return Truncate(flat, 300);
        }
        catch (Exception ex)
        {
            DiagLog($"TaskList: 读取任务描述失败（{(string)task.Path}）：{ex.GetType().Name}");
            return string.Empty;
        }
    }

    /// <summary>
    /// 汇总一个任务的触发器类型，供界面「触发器」列显示。
    /// </summary>
    /// <param name="task">COM 的 <c>IRegisteredTask</c>。</param>
    /// <returns>逗号分隔的稳定标识（如 <c>Daily,Logon</c>）；读不到定义时返回空串。</returns>
    /// <remarks>
    /// 🔴 <b>只回稳定英文标识，不回本地化文案</b>（与状态列、错误码同一治理方向）：
    /// 界面用 <c>pages.winServices.taskTrigger.*</c> 词条渲染，宿主不产生中文。
    /// 读 <c>Definition</c> 对个别受保护/损坏的任务会抛错，异常就地吞掉 ——
    /// 一个任务读不到触发器不该让整张列表失败。
    /// </remarks>
    private static string DescribeTriggers(dynamic task)
    {
        try
        {
            dynamic triggers = task.Definition.Triggers;
            int count = (int)triggers.Count;
            var parts = new List<string>(count);
            for (int i = 1; i <= count; i++)
            {
                string text = TriggerTypeText((int)triggers.Item(i).Type);
                if (!parts.Contains(text)) parts.Add(text);
            }

            return string.Join(",", parts);
        }
        catch (Exception ex)
        {
            DiagLog($"TaskList: 读取触发器失败（{(string)task.Path}）：{ex.GetType().Name}");
            return string.Empty;
        }
    }

    /// <summary>
    /// 把 COM 的触发器类型枚举值翻成稳定英文标识。
    /// </summary>
    /// <param name="type"><c>TASK_TRIGGER_TYPE2</c> 值。</param>
    /// <returns><c>Event</c> / <c>Once</c> / <c>Daily</c> / <c>Weekly</c> / <c>Monthly</c> / <c>MonthlyDow</c> / <c>Idle</c> / <c>Registration</c> / <c>Boot</c> / <c>Logon</c> / <c>SessionStateChange</c> / <c>Custom</c>。</returns>
    private static string TriggerTypeText(int type) => type switch
    {
        0 => "Event",
        1 => "Once",
        2 => "Daily",
        3 => "Weekly",
        4 => "Monthly",
        5 => "MonthlyDow",
        6 => "Idle",
        7 => "Registration",
        8 => "Boot",
        9 => "Logon",
        10 => "SessionStateChange",
        _ => "Custom",
    };

    /// <summary>
    /// 把 COM 的任务状态枚举值翻成稳定英文标识。
    /// </summary>
    /// <param name="state"><c>TASK_STATE</c> 值：0 未知 / 1 禁用 / 2 排队 / 3 就绪 / 4 运行中。</param>
    /// <returns><c>Disabled</c> / <c>Queued</c> / <c>Ready</c> / <c>Running</c> / <c>Unknown</c>。</returns>
    /// <remarks>
    /// 🔴 <b>回稳定英文标识而不是本地化文案</b>：界面文案归 i18n 词条渲染，
    /// 宿主只提供可判定的枚举名（与快捷键、错误码同一治理方向）。
    /// </remarks>
    private static string TaskStateText(int state) => state switch
    {
        1 => "Disabled",
        2 => "Queued",
        3 => "Ready",
        4 => "Running",
        _ => "Unknown",
    };

    /// <summary>
    /// 回退路径：解析 <c>schtasks /query /fo csv</c> 的文本输出。
    /// </summary>
    /// <returns>（任务全路径名、下次运行时间、状态）列表。</returns>
    /// <remarks>
    /// 只在 COM 不可用时使用。按内容定位列（任务名一定以 <c>\</c> 开头），
    /// 不假设列数；一行都识别不出来时退化为「首列=任务名」，宁可字段错位也不给空列表。
    /// schtasks 的文本里没有触发器信息，该字段留空（界面显示「—」）。
    /// </remarks>
    private static async Task<List<TaskEntry>> EnumerateTasksViaSchtasks()
    {
        var tasks = new List<TaskEntry>();
        (int code, string stdout, string err) = await RunSchtasks("/query /fo csv");
        if (code != 0)
        {
            DiagLog($"TaskList(schtasks): 退出码 {code}，stderr={Truncate(err, 300)}");
            return tasks;
        }

        List<List<string>> rows = ParseCsvLines(stdout);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (List<string> row in rows)
        {
            (string Name, string NextRun, string Status)? parsed = TryParseTaskRow(row);
            if (parsed is null) continue;
            (string location, string name) = SplitTaskPath(parsed.Value.Name);
            if (seen.Add(parsed.Value.Name))
            {
                tasks.Add(new TaskEntry(name, location, parsed.Value.NextRun, string.Empty, parsed.Value.Status, string.Empty));
            }
        }

        if (tasks.Count == 0)
        {
            foreach (List<string> row in rows.Skip(1))
            {
                if (row.Count < 2 || string.IsNullOrWhiteSpace(row[0])) continue;
                string fullPath = row[0].TrimStart('\\');
                if (!seen.Add(fullPath)) continue;
                (string location, string name) = SplitTaskPath(fullPath);
                tasks.Add(new TaskEntry(name, location, row[1].Trim(), string.Empty, row[row.Count - 1].Trim(), string.Empty));
            }
        }

        // 最后一道兜底：结构完全认不出来时，也把「有内容的首列」当任务名交出去 ——
        // 宁可字段不全，也不给用户一个空白列表（空白列表无法判断是"没有任务"还是"解析失败"）。
        if (tasks.Count == 0)
        {
            foreach (List<string> row in rows.Skip(1))
            {
                string first = row.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c))?.Trim() ?? string.Empty;
                if (first.Length == 0) continue;
                string fullPath = first.TrimStart('\\');
                if (!seen.Add(fullPath)) continue;
                (string location, string name) = SplitTaskPath(fullPath);
                tasks.Add(new TaskEntry(name, location, string.Empty, string.Empty, "Unknown", string.Empty));
            }
        }

        DiagLog(
            $"TaskList(schtasks): stdout {stdout.Length} 字符 / {rows.Count} 行 → {tasks.Count} 条；" +
            $"首行=[{Truncate(rows.FirstOrDefault() is { } r0 ? string.Join(" | ", r0) : string.Empty, 240)}]");

        return tasks;
    }

    /// <summary>
    /// 从一行 CSV 里解析出（任务名、下次运行时间、状态）；不是任务行时返回 <see langword="null"/>。
    /// </summary>
    /// <param name="row">一行 CSV 的字段集合。</param>
    /// <returns>解析结果；表头 / 提示行 / 结构不符时返回 <see langword="null"/>。</returns>
    private static (string Name, string NextRun, string Status)? TryParseTaskRow(List<string> row)
    {
        for (int i = 0; i + 2 < row.Count; i++)
        {
            string cell = row[i].Trim();
            // 任务名以单个反斜杠开头且不止一个字符（排除空路径、目录行）
            if (cell.Length > 1 && cell[0] == '\\')
            {
                return (cell.TrimStart('\\'), row[i + 1].Trim(), row[i + 2].Trim());
            }
        }

        return null;
    }

    /// <summary>
    /// 截断过长的诊断文本，避免日志被单行撑爆。
    /// </summary>
    /// <param name="text">原始文本。</param>
    /// <param name="max">最大保留字符数。</param>
    /// <returns>截断后的文本。</returns>
    private static string Truncate(string? text, int max)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        return text.Length <= max ? text : text[..max] + "…";
    }

    /// <summary>
    /// 同步追加写诊断日志（<c>logs/bridge-diag.log</c>）。
    /// </summary>
    /// <param name="message">日志正文。</param>
    /// <remarks>
    /// 🔴 <b>为什么不用 NLog 写这种日志</b>：<c>nlog.config</c> 的 target 是
    /// <c>async="true"</c>（异步批量刷盘），进程被原生访问违例直接杀掉时
    /// <b>缓冲区里的最后几条日志会全部丢失</b> —— 正是「崩溃了却一条日志都没有」的原因。
    /// 这里用 <see cref="File.AppendAllText(string, string)"/> 同步落盘：
    /// 崩溃前写下的每一步都留在磁盘上，据此可以定位崩在哪一步 P/Invoke。
    /// 写日志本身失败不影响业务（安装目录不可写时静默跳过）。
    /// </remarks>
    private static void DiagLog(string message)
    {
        // 设置页「记录诊断日志」关掉时不再写盘（每次现读，改完立刻生效）
        if (!Web.StartupDiagnostics.IsEnabled())
        {
            return;
        }

        try
        {
            string dir = Path.Combine(AppContext.BaseDirectory, "logs");
            Directory.CreateDirectory(dir);
            File.AppendAllText(
                Path.Combine(dir, "bridge-diag.log"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}|{message}{Environment.NewLine}",
                System.Text.Encoding.UTF8);
        }
        catch
        {
            // 日志不可写不是业务错误
        }
    }

    /// <summary>
    /// 宿主桥接自检（命令行 <c>--selftest</c> 触发）：不开窗口，直接跑一遍
    /// 「计划任务枚举」与「服务配置改动」这两条最危险的路径，把结果写进
    /// <c>logs/selftest.log</c>。
    /// </summary>
    /// <returns>自检报告文本。</returns>
    /// <remarks>
    /// 🔴 <b>为什么需要它</b>：这两条路径的故障形态是「进程被原生访问违例直接杀掉」——
    ///    没有托管异常、没有 NLog（异步 target 丢缓冲）、Windows 事件日志也常常没有记录。
    ///    有了这个入口就能在**不开界面**的情况下复现与定位（也能在 CI/命令行里跑）。
    /// </remarks>
    internal static string RunSelfTest()
    {
        // 逐行同步落盘：任何一步崩溃（原生访问违例直接杀进程）都能留下崩之前走到哪
        var sb = new System.Text.StringBuilder();

        void Emit(string line)
        {
            sb.AppendLine(line);
            try
            {
                string dir = Path.Combine(AppContext.BaseDirectory, "logs");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "selftest.log"), line + Environment.NewLine, System.Text.Encoding.UTF8);
            }
            catch
            {
                // 写不出来也要把内存里的报告带回去
            }
        }

        Emit($"=== Yuandl.DevTools selftest {DateTime.Now:yyyy-MM-dd HH:mm:ss} ===");
        Emit($"[env] x64={Environment.Is64BitProcess} elevated={ElevationHelper.IsElevated()}");

        // 0) 开发证书链路：创建 CA → 签发 → 回读私钥 → 导出 → 清理
        // 这几步的错误形态都是静默失败（私钥不落盘 / 导出缺私钥），只有自检能提前发现。
        Emit(SelfTestDevCertificate().TrimEnd());

        // 0.5) 程序集解析：托管身份 / 引用 / 类型 / 目标框架 + 非托管降级
        Emit(SelfTestAssemblyInspect().TrimEnd());

        // 0.6) 防火墙（B-14）：读总览 + 建临时规则 → 启停 → 删除（无管理员时只做读验证）
        Emit(SelfTestFirewall().TrimEnd());

        // 0.7) IIS（B-10）：安装检测 + 站点/应用池总览（本机未装是合法降级）
        Emit(SelfTestIis().TrimEnd());

        // 关闭行为：点关闭是「最小化到托盘」还是「真正退出」——宿主读到的真实值。
        // 之前这个开关只有前端在保存、宿主从不读取，于是怎么切都是常驻（进程关不掉）。
        Emit($"[exit] minimizeToTrayOnClose={Yuandl.DevTools.MainWindow.MinimizeToTrayOnClose()}"
            + $"（false=点关闭即退出进程，true=最小化到托盘常驻）");

        // 1) 计划任务：COM 枚举
        try
        {
            List<TaskEntry> tasks = EnumerateTasksViaCom();
            Emit($"[tasks/COM] 枚举 {tasks.Count} 条");
            foreach (TaskEntry t in tasks.Take(5))
            {
                string desc = t.Description.Length == 0 ? "（空）" : Truncate(t.Description, 40);
                Emit($"    - {t.Location} | {t.Name} | {t.NextRun} | {t.Triggers} | {t.Status} | 描述={desc}");
            }
        }
        catch (Exception ex)
        {
            Emit($"[tasks/COM] 失败：{ex.GetType().Name}: {ex.Message}");
        }

        // 2) 服务配置：真打 SCM（全部 NoChange / 写回原显示名，不改任何配置）
        IntPtr scm = IntPtr.Zero;
        IntPtr svc = IntPtr.Zero;
        try
        {
            const string probe = "Spooler";
            Emit("[svc] → OpenSCManager");
            scm = ServiceInterop.OpenSCManager(null, null, ServiceInterop.ScManagerAllAccess);
            Emit($"[svc] ← OpenSCManager = 0x{scm.ToInt64():X} (err={Marshal.GetLastWin32Error()})");

            if (scm != IntPtr.Zero)
            {
                Emit($"[svc] → OpenService({probe})");
                svc = ServiceInterop.OpenService(scm, probe, ServiceInterop.ServiceChangeConfig);
                Emit($"[svc] ← OpenService = 0x{svc.ToInt64():X} (err={Marshal.GetLastWin32Error()})");
            }

            if (svc != IntPtr.Zero)
            {
                Emit("[svc] → ChangeServiceConfig(全部 NoChange)");
                bool ok = ServiceInterop.ChangeServiceConfig(
                    svc,
                    ServiceInterop.ServiceNoChange,
                    ServiceInterop.ServiceNoChange,
                    ServiceInterop.ServiceNoChange,
                    null, null, IntPtr.Zero, null, null, null, null);
                Emit($"[svc] ← ChangeServiceConfig = {ok} (err={Marshal.GetLastWin32Error()})");

                // 显示名写回原值：验证 lpDisplayName 参数封送，且不产生实际变更
                string currentDisplayName = new ServiceController(probe).DisplayName;
                Emit("[svc] → ChangeServiceConfig(lpDisplayName 写回原值)");
                bool nameOk = TrySetServiceDisplayName(svc, currentDisplayName);
                Emit($"[svc] ← ChangeServiceConfig(lpDisplayName) = {nameOk} (err={Marshal.GetLastWin32Error()})；displayName={currentDisplayName}");

                // 描述写回原值（原值从注册表 Description 读，写回等于不变）：
                // 验证 ChangeServiceConfig2 + SERVICE_DESCRIPTIONW 结构体封送
                string currentDescription =
                    Registry.GetValue($@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\{probe}", "Description", null) as string
                    ?? string.Empty;
                Emit($"[svc] → ChangeServiceConfig2(DESCRIPTION 写回原值, len={currentDescription.Length})");
                TrySetServiceDescription(svc, currentDescription);
                Emit("[svc] ← ChangeServiceConfig2(DESCRIPTION) 未崩溃");

                // 刻意**不**在自检里改「延迟自动」标志：那是真实配置变更，
                // 自检只验证封送不验证语义，不做任何有副作用的写入。
            }
        }
        catch (Exception ex)
        {
            Emit($"[svc] 失败：{ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            if (svc != IntPtr.Zero) ServiceInterop.CloseServiceHandle(svc);
            if (scm != IntPtr.Zero) ServiceInterop.CloseServiceHandle(scm);
        }

        // 3) 服务列表
        try
        {
            int count = ServiceController.GetServices().Length;
            Emit($"[svc/list] 枚举 {count} 个服务");
        }
        catch (Exception ex)
        {
            Emit($"[svc/list] 失败：{ex.GetType().Name}: {ex.Message}");
        }

        // 4) hosts 方案表：只读探测（表在不在 / 能取几行）
        // 方案存的是 data 域的 HostsProfile_Info（清单 ⑧.69）：这里**不做写入**，
        // 自检只确认「表能解析、能取回」——建表语句见 docs/sql/2026-10-29-hosts-profile.sql。
        try
        {
            string listJson = ListProfilesCore().GetAwaiter().GetResult();
            Emit($"[hosts/profile] list → {Truncate(listJson, 260)}");
            Emit(
                $"[hosts/profile] 表可用 = {listJson.Contains("\"ok\":true")}"
                + $"；未建表回 UnknownTable = {listJson.Contains("UnknownTable")}"
                + "（表不可用时先执行 docs/sql/2026-10-29-hosts-profile.sql）");

            string invalidJson = ReadProfileCore("0").GetAwaiter().GetResult();
            Emit($"[hosts/profile] 非法主键被拒 = {invalidJson.Contains("profileIdInvalid")}");
        }
        catch (Exception ex)
        {
            Emit($"[hosts/profile] 失败：{ex.GetType().Name}: {ex.Message}");
        }

        // 5) 证书巡检：只读扫「当前用户\个人」存储
        // 清单 ⑧.71 的两条腿里，远程握手要联网（自检不联网），本机扫描纯本地可验。
        try
        {
            // 故意带一个不在白名单里的范围：跳过计数应为 1（白名单是安全边界，不能透传前端字符串）
            string scanJson = ScanStoresCore("[\"CurrentUser/My\",\"LocalMachine/My\",\"Evil/Store\"]").GetAwaiter().GetResult();
            int certificateCount = CountCertificates(scanJson);
            Emit($"[cert/inspect] 本机证书 = {certificateCount} 条；可用 = {scanJson.Contains("\"ok\":true")}");
            Emit($"[cert/inspect] 非白名单范围被拒 = {CountSkippedScopes(scanJson) == 1}");
        }
        catch (Exception ex)
        {
            Emit($"[cert/inspect] 失败：{ex.GetType().Name}: {ex.Message}");
        }

        // 6) 翻译引擎（2026-11-05 移植）：Bing 免密钥链路真打（其余引擎要密钥，跳过）
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            Yuandl.Services.Translate.TranslateOutcome outcome = Yuandl.Services.Translate.TranslateService
                .TranslateAsync(
                    new Yuandl.Services.Translate.TranslateRequest("bing", "selftest hello", "auto", "zh-CN"),
                    timeout.Token)
                .GetAwaiter().GetResult();
            Emit($"[translate/bing] ok={outcome.Ok} detected={outcome.Detected} text={Truncate(outcome.Text, 40)}"
                + (outcome.Ok ? string.Empty : $" error={Truncate(outcome.Error ?? string.Empty, 120)}"));
        }
        catch (Exception ex)
        {
            Emit($"[translate/bing] 失败：{ex.GetType().Name}: {ex.Message}");
        }

        // 7) 屏幕伽马（2026-11-05 新增）：先轻微压亮度（95%）再复位——两步都成功才算通。
        //    压 5% 肉眼几乎不可察觉，且立刻复位；Reset 幂等，崩溃残留也能一键还原。
        try
        {
            Yuandl.Services.ScreenAdjust.ScreenApplyResult dim = Yuandl.Services.ScreenAdjust.ScreenGammaService
                .Apply(new Yuandl.Services.ScreenAdjust.ScreenAdjustParams(95, 0, 1, 6500, 0, 0, 0, 0));
            Emit($"[screen/gamma] apply(95%) ok={dim.Ok} floor={dim.AppliedFloor}");
            Yuandl.Services.ScreenAdjust.ScreenApplyResult reset = Yuandl.Services.ScreenAdjust.ScreenGammaService.Reset();
            Emit($"[screen/gamma] reset ok={reset.Ok} error={reset.Error ?? "-"}");
        }
        catch (Exception ex)
        {
            Emit($"[screen/gamma] 失败：{ex.GetType().Name}: {ex.Message}");
        }

        // 8) 文件监控（2026-11-05 新增）：临时目录建 watcher → 写一个文件 → 收到 created → 停止
        try
        {
            string tmpDir = Path.Combine(Path.GetTempPath(), "yd-selftest-watcher");
            Directory.CreateDirectory(tmpDir);
            FileWatcherEvent? received = null;
            var done = new ManualResetEventSlim(false);
            var testPublisher = new SelfTestEventPublisher(evt =>
            {
                if (evt is FileWatcherEventsPayload p)
                {
                    foreach (FileWatcherEvent e in p.Events)
                    {
                        if (e.Type == "created" && e.Name == "probe.txt") { received = e; done.Set(); }
                    }
                }
            });

            (string sessionId, string? startErr) = FileWatcherService.Start(
                new FileWatcherStartRequest(tmpDir, false, true, false, false, false, string.Empty, 100),
                testPublisher);
            Emit($"[watcher] start ok={sessionId.Length > 0} error={startErr ?? "-"}");

            if (sessionId.Length > 0)
            {
                File.WriteAllText(Path.Combine(tmpDir, "probe.txt"), "probe");
                bool signaled = done.Wait(TimeSpan.FromSeconds(5));
                Emit($"[watcher] created 事件收到 = {signaled}（5s 超时未收到也算失败）");
                FileWatcherService.Stop();
                Directory.Delete(tmpDir, true);
            }
        }
        catch (Exception ex)
        {
            FileWatcherService.Stop();
            Emit($"[watcher] 失败：{ex.GetType().Name}: {ex.Message}");
        }

        Emit("=== selftest 结束（能读到这一行说明全程未崩溃）===");
        return sb.ToString();
    }

    /// <summary>
    /// 自检用的事件发布器：把 <see cref="FileWatcherEventsPayload"/> 形状的推送回调给测试断言。
    /// </summary>
    private sealed class SelfTestEventPublisher(Action<object?> sink) : Yuandl.Common.Bridge.IBridgeEventPublisher
    {
        /// <summary>
        /// 推送一条消息（自检里只关心 file-watcher.events）。
        /// </summary>
        /// <param name="name">消息名。</param>
        /// <param name="payload">负载。</param>
        public void Publish(string name, object? payload = null)
        {
            if (name == "file-watcher.events")
            {
                sink(payload);
            }
        }
    }

    /// <summary>
    /// 从证书扫描结果里数出条目数（自检只做形状校验，不解析业务字段）。
    /// </summary>
    /// <param name="scanJson"><c>CertificateScanStores</c> 返回的 JSON。</param>
    /// <returns>条目数；结构不符或解析失败返回 <c>-1</c>。</returns>
    private static int CountCertificates(string scanJson)
    {
        try
        {
            using var document = JsonDocument.Parse(scanJson);
            if (document.RootElement.TryGetProperty("data", out JsonElement data) &&
                data.TryGetProperty("items", out JsonElement items) &&
                items.ValueKind == JsonValueKind.Array)
            {
                return items.GetArrayLength();
            }
        }
        catch (JsonException)
        {
            return -1;
        }

        return -1;
    }

    /// <summary>
    /// 从证书扫描结果里数出「范围字符串不合法、被跳过」的条数。
    /// </summary>
    /// <param name="scanJson"><c>CertificateScanStores</c> 返回的 JSON。</param>
    /// <returns>被跳过范围的条数；结构不符或解析失败返回 <c>-1</c>。</returns>
    private static int CountSkippedScopes(string scanJson)
    {
        try
        {
            using var document = JsonDocument.Parse(scanJson);
            if (document.RootElement.TryGetProperty("data", out JsonElement data) &&
                data.TryGetProperty("skippedScopes", out JsonElement skipped) &&
                skipped.ValueKind == JsonValueKind.Array)
            {
                return skipped.GetArrayLength();
            }
        }
        catch (JsonException)
        {
            return -1;
        }

        return -1;
    }

    /// <summary>
    /// 对指定计划任务执行控制操作。
    /// </summary>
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

    /// <summary>
    /// 解析 schtasks.exe 的真实路径，避开 WOW64 文件系统重定向。
    /// </summary>
    /// <returns>可执行文件完整路径；两个候选都不存在时回退为 <c>schtasks.exe</c> 交给 PATH 搜索。</returns>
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

    /// <summary>
    /// 异步执行 schtasks 子进程并收集输出（按 GBK 936 解码）。
    /// </summary>
    /// <param name="arguments">传给 schtasks 的参数串。</param>
    /// <returns>（退出码、标准输出、标准错误）。</returns>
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
    /// <param name="text">schtasks 的标准输出全文。</param>
    /// <returns>逐行的字段集合，空行已丢弃。</returns>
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

    // 服务创建 / 修改 / 删除 —— 私有辅助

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
    /// <param name="name">待校验的服务名。</param>
    /// <returns>是否合法。</returns>
    private static bool IsValidServiceName(string? name)
    {
        return !string.IsNullOrWhiteSpace(name) && ServiceNameRegex.IsMatch(name.Trim());
    }

    /// <summary>
    /// 把界面上的启动类型映射成 SCM 的启动类型常量。
    /// </summary>
    /// <param name="mode"><c>auto</c> / <c>delayed-auto</c> / <c>manual</c> / <c>disabled</c>；空值按 <c>manual</c> 处理。</param>
    /// <param name="startType">输出：SCM 启动类型常量。</param>
    /// <param name="delayed">输出：是否需要额外设置「延迟自动」标志。</param>
    /// <returns>模式是否可识别。</returns>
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
    /// <param name="service">服务句柄。</param>
    /// <param name="enabled">是否延迟。</param>
    /// <returns>是否成功。</returns>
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
    /// <param name="service">服务句柄。</param>
    /// <param name="displayName">显示名。</param>
    /// <returns>是否成功。</returns>
    /// <remarks>
    /// 🔴 <b>显示名只能走 <c>ChangeServiceConfig</c> 的 <c>lpDisplayName</c>（最后一个参数）</b>。
    ///    这里曾错误地用 <c>ChangeServiceConfig2(2, …)</c> —— 2 号其实是
    ///    <c>SERVICE_CONFIG_FAILURE_ACTIONS</c>，它按 <c>SERVICE_FAILURE_ACTIONSW</c> 解析传入指针，
    ///    于是把「只有一个字符串指针的结构」当大结构体读 → 原生访问违例 →
    ///    <b>进程当场崩溃且没有任何托管异常可捕获</b>（这就是「一改服务就闪退、无日志」的真凶）。
    /// </remarks>
    private static bool TrySetServiceDisplayName(IntPtr service, string displayName)
    {
        try
        {
            return ServiceInterop.ChangeServiceConfig(
                service,
                ServiceInterop.ServiceNoChange,
                ServiceInterop.ServiceNoChange,
                ServiceInterop.ServiceNoChange,
                null, null, IntPtr.Zero, null, null, null,
                displayName);
        }
        catch
        {
            // 显示名写不进去不影响其余字段生效
            return false;
        }
    }

    /// <summary>
    /// 设置服务描述（失败不抛 —— 描述是次要信息，不该让整次创建失败）。
    /// </summary>
    /// <param name="service">服务句柄。</param>
    /// <param name="description">描述文本。</param>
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
    /// <returns>服务名 → 启动模式（<c>auto</c> / <c>delayed-auto</c> / <c>manual</c> / <c>disabled</c>）。</returns>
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
    /// <param name="errorCode">Win32 错误码。</param>
    /// <param name="fallbackCode">无法识别时的兜底错误码。</param>
    /// <param name="operation">出错的 Win32 调用名（用于诊断）。</param>
    /// <returns>BridgeResult 失败 JSON。</returns>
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
    /// <param name="fallbackCode">兜底错误码。</param>
    /// <param name="operation">出错的 Win32 调用名。</param>
    /// <returns>BridgeResult 失败 JSON。</returns>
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
