// 【模块】Yuandl.Services/Adb/AdbSession.cs
// 【前端入口】经宿主桥接 NativeBridge.Adb 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Yuandl.Common.Helper;
using Yuandl.Entity.Enums;
using Yuandl.Entity.ExtModels;
using Yuandl.Entity.VMModel;
using Yuandl.Services.AdbTool;
using Yuandl.Services.Helpers;

namespace Yuandl.Services.Adb;

/// <summary>
/// ADB 页面状态快照（按钮/进度类字段，随变更推送）。
/// </summary>
/// <param name="IsOperationInProgress">是否正在执行操作（刷新设备中）。</param>
/// <param name="IsOpenLog">是否有设备正在查看日志。</param>
/// <param name="InstallRunning">环境安装是否进行中（按钮显示"取消安装"）。</param>
/// <param name="AdbPath">ADB 工具路径。</param>
/// <param name="ConnectButtonAppearance">连接按钮外观（Primary/Warning）。</param>
public record AdbStateSnapshot(
    bool IsOperationInProgress,
    bool IsOpenLog,
    bool InstallRunning,
    string AdbPath,
    string ConnectButtonAppearance);

/// <summary>
/// 输出日志的一条记录（界面文案由前端按 <paramref name="MessageKey"/> 渲染）。
/// </summary>
/// <param name="Time">时间戳（HH:mm:ss.fff）。</param>
/// <param name="MessageKey">词条键；为 null 表示这是外部工具原文（见 <paramref name="Detail"/>）。</param>
/// <param name="MessageParams">词条占位符参数。</param>
/// <param name="Detail">原始文本（adb / 环境服务的自由输出，属数据）。</param>
public sealed record AdbLogEntry(
    string Time,
    string? MessageKey = null,
    Dictionary<string, string>? MessageParams = null,
    string? Detail = null);

/// <summary>
/// ADB 工具页会话。
/// </summary>
public class AdbSession
{
    /// <summary>
    /// 输出日志最大行数。
    /// </summary>
    private const int MaxLogLines = 300;

    /// <summary>
    /// logcat 只保留最后 100 行。
    /// </summary>
    private const int MaxLogcatLines = 100;

    /// <summary>
    /// 日志被截断时的提示词条键。
    /// </summary>
    private const string EarlyLogsClearedKey = "pages.adb.log.earlyLogsCleared";

    private readonly AvdCommandService _avdCommandService = new();    private readonly DeviceInfoService _deviceInfoService;
    private readonly ApkService _apkService;
    private readonly EnvironmentService _environmentService;

    /// <summary>
    /// 输出日志缓冲（最多 <see cref="MaxLogLines"/> 条）。
    /// </summary>
    private readonly List<AdbLogEntry> _logEntries = [];

    /// <summary>
    /// 日志列表的并发保护（环境服务会从后台线程回调）。
    /// </summary>
    private readonly object _logGate = new();

    /// <summary>
    /// 设备集合。
    /// </summary>
    public List<DeviceInfo> Devices { get; } = new();

    /// <summary>
    /// 已安装应用集合。
    /// </summary>
    public List<ApkInfo> InstalledApps { get; } = new();

    /// <summary>
    /// logcat 进程。
    /// </summary>
    private Process? _logcatProcess;

    /// <summary>
    /// 环境安装取消令牌。
    /// </summary>
    private CancellationTokenSource? _cancellationToken;

    /// <summary>
    /// 当前使用的 adb 可执行文件路径（设置页配置优先，否则按环境自动探测）。
    /// </summary>
    public string AdbPath { get; private set; } = "adb";

    /// <summary>
    /// 最近一次投屏解析出的 scrcpy 可执行文件路径。
    /// </summary>
    /// <remarks>
    /// 只是"上一次实际用到什么"的快照，界面展示用；真正的解析在每次投屏时由
    /// <see cref="ResolveScrcpyPath"/> 重新做，因此改设置不需要重启宿主。
    /// </remarks>
    public string ScrcpyPath { get; private set; } = "scrcpy.exe";
    /// <summary>
    /// 是否有设备正在查看 logcat。
    /// </summary>
    public bool IsOpenLog { get; private set; }

    /// <summary>
    /// 是否正在执行耗时操作（刷新设备等），前端据此禁用按钮。
    /// </summary>
    public bool IsOperationInProgress { get; private set; }

    /// <summary>
    /// 页面级"平板启动"复选框状态；启动模拟器时指定设备形态。
    /// </summary>
    public bool IsTablet { get; set; }

    /// <summary>
    /// 应用列表是否包含系统应用。
    /// </summary>
    public bool ShowSystemApps { get; private set; }

    /// <summary>
    /// 连接按钮外观标识（<c>Primary</c> 未连接 / <c>Warning</c> 已连接）。
    /// </summary>
    public string ConnectButtonAppearance { get; private set; } = "Primary";

    /// <summary>
    /// logcat 输出内容（最多保留最后 <see cref="MaxLogcatLines"/> 行）。
    /// </summary>
    public string LogContent { get; private set; } = string.Empty;

    /// <summary>
    /// 输出日志快照（按时间升序，最多 <see cref="MaxLogLines"/> 条）。
    /// </summary>
    public IReadOnlyList<AdbLogEntry> OutputEntries
    {
        get
        {
            lock (_logGate)
            {
                return _logEntries.ToList();
            }
        }
    }

    /// <summary>
    /// 页面状态变更（按钮/进度）。
    /// </summary>
    public event Action<AdbStateSnapshot>? StateChanged;

    /// <summary>
    /// 输出日志整段变更。
    /// </summary>
    public event Action<IReadOnlyList<AdbLogEntry>>? OutputChanged;

    /// <summary>
    /// logcat 内容变更。
    /// </summary>
    public event Action<string>? LogcatChanged;

    /// <summary>
    /// 创建会话并初始化内部服务，同时按设置页配置覆盖 adb 路径。
    /// </summary>
    public AdbSession()
    {
        _deviceInfoService = new DeviceInfoService(
            NullLogger<DeviceInfoService>.Instance, _avdCommandService);
        _apkService = new ApkService(
            NullLogger<ApkService>.Instance, _avdCommandService);
        _environmentService = new EnvironmentService(
            NullLogger<EnvironmentService>.Instance,
            _avdCommandService,
            _deviceInfoService,
            new AvdInstallService(
                NullLogger<AvdInstallService>.Instance,
                _avdCommandService,
                _deviceInfoService));

        LogContent = string.Empty;
        // 订阅环境服务的日志事件（结构化条目：词条键/参数或原始文本）
        _environmentService.OnLogMessage += AppendInstallLog;
        // 查找ADB路径
        AdbPath = EnvironmentConfig.Paths.FindAdbPath();

        // 设置页配置的 adb 路径优先（`Adb` 段：`{ "Path": "…" }` 与直接写字符串两种都认），
        // 让设备刷新与用户实际连手机用的 adb server 一致 —— 否则设备连上了这里也查不到。
        string? configuredAdb = Services.Config.AppSettingsFile.ReadPathValue("Adb");
        if (!string.IsNullOrWhiteSpace(configuredAdb))
        {
            _avdCommandService.AdbPathOverride = configuredAdb;
            AdbPath = configuredAdb;
        }
    }

    // 行 JSON 投影：DeviceInfo 的 IpAddress 是 IPAddress?，System.Text.Json
    // 无法直接序列化，且前端只需要字符串 → 统一投影（含便利属性与属性字典，
    // 设备详情窗消费的全量字段）。
    /// <summary>
    /// 把设备模型投影为前端可直接消费的 JSON 对象（IP 转为字符串、枚举转为数字）。
    /// </summary>
    /// <param name="d">要投影的设备。</param>
    /// <returns>字段名为小驼峰的匿名对象。</returns>
    internal object ToDeviceJson(DeviceInfo d) => new
    {
        id = d.Id,
        name = d.Name,
        model = d.Model,
        manufacturer = d.Manufacturer,
        version = d.Version,
        ipAddress = d.IpAddress?.ToString(),
        macAddress = d.MacAddress,
        type = (int)d.Type,
        state = (int)d.State,
        serialNumber = d.SerialNumber,
        resolution = d.Resolution,
        density = d.Density,
        isOpenLog = d.IsOpenLog,
        totalMemory = d.TotalMemory,
        availableMemory = d.AvailableMemory,
        cpuCores = d.CpuCores,
        cpuModel = d.CpuModel,
        totalStorage = d.TotalStorage,
        usedStorage = d.UsedStorage,
        availableStorage = d.AvailableStorage,
        avdPath = d.AvdPath,
        androidVersion = d.AndroidVersion,
        properties = d.Properties,
        isEmulator = d.IsEmulator,
        isConnected = d.IsConnected,
        isConnectDev = d.IsConnectDev,
        displayName = d.DisplayName,
    };

    /// <summary>
    /// 把已安装应用模型投影为前端可直接消费的 JSON 对象。
    /// </summary>
    /// <param name="a">要投影的 APK。</param>
    /// <returns>字段名为小驼峰的匿名对象。</returns>
    internal object ToApkJson(ApkInfo a) => new
    {
        filePath = a.FilePath,
        packageName = a.PackageName,
        versionName = a.VersionName,
        versionCode = a.VersionCode,
        appName = a.AppName,
        minSdkVersion = a.MinSdkVersion,
        targetSdkVersion = a.TargetSdkVersion,
        fileSize = a.FileSize,
        isInstalled = a.IsInstalled,
        isSystem = a.IsSystem,
        installedVersion = a.InstalledVersion,
        icon = a.Icon,
    };

    /// <summary>
    /// 生成页面首屏初始化快照：adb 路径、按钮态、设备与应用、输出日志。
    /// </summary>
    /// <returns>前端 <c>adb.snapshot</c> 接口的返回对象。</returns>
    public object SnapshotJson() => new
    {
        adbPath = AdbPath,
        isOperationInProgress = IsOperationInProgress,
        isOpenLog = IsOpenLog,
        installRunning = _cancellationToken != null,
        connectButtonAppearance = ConnectButtonAppearance,
        devices = Devices.Select(ToDeviceJson).ToList(),
        installedApps = InstalledApps.Select(ToApkJson).ToList(),
        // 输出日志只回词条键/参数与原文，句子由前端按当前语言渲染
        logEntries = OutputEntries,
        logContent = LogContent,
    };

    /// <summary>
    /// <c>adb.state</c> 推送体：按钮/进度态 + **设备集合**。
    /// 设备状态会被宿主侧动作（连接/启停/logcat 开关/模拟器离线轮询）就地改写，
    /// 每次状态推送都带上全量设备，前端无需单独的"设备变更"通道。
    /// </summary>
    /// <returns>以 <see cref="object"/> 承载的匿名对象，字段为 <c>isOperationInProgress</c>、<c>isOpenLog</c>、<c>installRunning</c>、<c>adbPath</c>、<c>connectButtonAppearance</c>、<c>devices</c>。</returns>
    public object StateJson() => new
    {
        isOperationInProgress = IsOperationInProgress,
        isOpenLog = IsOpenLog,
        installRunning = _cancellationToken != null,
        adbPath = AdbPath,
        connectButtonAppearance = ConnectButtonAppearance,
        devices = Devices.Select(ToDeviceJson).ToList(),
    };

    /// <summary>
    /// 按当前字段值构造状态快照并推送给订阅方。
    /// </summary>
    private void PushState()
    {
        StateChanged?.Invoke(new AdbStateSnapshot(
            IsOperationInProgress, IsOpenLog, _cancellationToken != null,
            AdbPath, ConnectButtonAppearance));
    }

    // 日志（清洗规则与 300 行截断）

    /// <summary>
    /// 追加一条外部原文日志（adb / 环境服务的自由输出，属数据）。
    /// </summary>
    /// <param name="detail">外部工具原始输出，写入前会清洗控制字符。</param>
    private void AppendLog(string detail) =>
        AppendEntry(new AdbLogEntry(
            DateTime.Now.ToString("HH:mm:ss.fff"),
            Detail: CleanLogText(detail)));

    /// <summary>
    /// 追加一条模板日志（宿主只给词条键 + 参数）。
    /// </summary>
    /// <param name="messageKey">前端词条键，如 <c>pages.adb.log.devicesFound</c>。</param>
    /// <param name="parameters">词条占位符参数；无占位符时传 <c>null</c>。</param>
    /// <param name="detail">可选原始补充文本（外部工具输出），属数据。</param>
    private void AppendLog(string messageKey, Dictionary<string, string>? parameters, string? detail = null) =>
        AppendEntry(new AdbLogEntry(
            DateTime.Now.ToString("HH:mm:ss.fff"),
            messageKey,
            parameters,
            detail));

    /// <summary>
    /// 构造日志词条参数（简写，避免每个调用点写冗长的泛型）。
    /// </summary>
    /// <param name="pairs">键值对数组，值会调用 <c>ToString()</c>，<c>null</c> 转为空串。</param>
    /// <returns>可直接传给日志词条的参数字典。</returns>
    private static Dictionary<string, string> LogParams(params (string Key, object? Value)[] pairs)
    {
        var parameters = new Dictionary<string, string>(pairs.Length);
        foreach ((string key, object? value) in pairs)
        {
            parameters[key] = value?.ToString() ?? string.Empty;
        }
        return parameters;
    }

    /// <summary>
    /// 写入一条日志：超出上限时丢弃最早的行，并推送整段快照。
    /// </summary>
    /// <param name="entry">待写入的日志条目；词条与原文都为空时直接丢弃。</param>
    private void AppendEntry(AdbLogEntry entry)
    {
        // 既没有词条也没有原文的空行直接丢掉
        if (entry.MessageKey is null && string.IsNullOrWhiteSpace(entry.Detail)) return;

        lock (_logGate)
        {
            _logEntries.Add(entry);
            if (_logEntries.Count > MaxLogLines)
            {
                _logEntries.RemoveRange(0, _logEntries.Count - MaxLogLines);
                // 明确告知"早期日志已清除"，避免用户以为日志丢了
                if (_logEntries.Count == 0 || _logEntries[0].MessageKey != EarlyLogsClearedKey)
                {
                    _logEntries.Insert(0, new AdbLogEntry(
                        DateTime.Now.ToString("HH:mm:ss.fff"),
                        EarlyLogsClearedKey));
                }
            }
        }

        OutputChanged?.Invoke(OutputEntries);
    }

    /// <summary>
    /// 把扩展层的安装日志条目追加到输出面板（词条键与原始文本分别处理）。
    /// </summary>
    /// <param name="entry">环境安装服务产生的日志条目。</param>
    private void AppendInstallLog(InstallLogEntry entry)
    {
        if (!string.IsNullOrWhiteSpace(entry.MessageKey))
        {
            AppendLog(entry.MessageKey, entry.MessageParams, entry.Detail);
        }
        else if (!string.IsNullOrWhiteSpace(entry.Detail))
        {
            AppendLog(entry.Detail!);
        }
    }

    /// <summary>
    /// 清洗外部输出的控制字符与 ANSI 转义（只对原文做，词条不处理）。
    /// </summary>
    /// <param name="text">外部工具原始文本。</param>
    /// <returns>去掉 ANSI 转义与不可打印字符后的文本（保留换行）。</returns>
    private static string CleanLogText(string text)
    {
        string message = text.Replace("\r", "")
            .Replace("\u001b", "")  // 移除 ANSI 转义序列
            .Replace("[0m", "")
            .Replace("[1m", "")
            .Replace("[32m", "")
            .Replace("[31m", "");

        // 过滤掉不可打印字符
        return new string(message.Where(c => !char.IsControl(c) || c == '\n').ToArray());
    }

    // 设备与环境

    /// <summary>
    /// 刷新设备列表。
    /// </summary>
    /// <returns>当前所有设备的 JSON 投影；即便查询抛异常也返回最后一次的集合。</returns>
    public async Task<List<object>> RefreshDevicesAsync()
    {
        IsOperationInProgress = true;
        PushState();
        AppendLog("pages.adb.log.refreshDevicesStart", null);
        var result = new List<object>();
        try
        {
            Devices.Clear();

            var availableDevices = await _deviceInfoService.GetAllDevices();
            foreach (var device in availableDevices)
            {
                Devices.Add(device);
            }

            AppendLog("pages.adb.log.devicesFound", LogParams(("count", Devices.Count)));
        }
        catch (Exception ex)
        {
            AppendLog("pages.adb.log.refreshDevicesFailed", LogParams(("reason", ex.Message)));
        }
        AppendLog("pages.adb.log.refreshDevicesDone", null);
        IsOperationInProgress = false;
        PushState();
        result.AddRange(Devices.Select(ToDeviceJson));
        return result;
    }

    /// <summary>
    /// 检查环境。返回检查结果各布尔位。
    /// </summary>
    /// <returns>Java / platform-tools / 模拟器 / 系统镜像 / AVD 主目录 / 模拟器的就绪状态。</returns>
    public async Task<EnvironmentCheckResult> CheckEnvironmentAsync()
    {
        try
        {
            AppendLog("pages.adb.log.envCheckStart", null);
            var result = await _environmentService.CheckEnvironment();
            bool passed = result.HasJava && result.HasPlatformTools && result.HasEmulator
                && result.HasSystemImages && result.HasAvdHome && result.HasSimulator;
            AppendLog(passed ? "pages.adb.log.envCheckPassed" : "pages.adb.log.envCheckRejected", null);
            return result;
        }
        catch (Exception ex)
        {
            AppendLog("pages.adb.log.envCheckFailed", LogParams(("reason", ex.Message)));
            if (ex.InnerException != null)
            {
                AppendLog("pages.adb.log.innerError", LogParams(("reason", ex.InnerException.Message)));
            }
            throw;
        }
    }

    /// <summary>
    /// 安装环境开关。首次调用启动安装并返回 installing=true；再次调用取消并返回 canceled=true。
    /// </summary>
    /// <returns>含 <c>installing</c> 或 <c>canceled</c> 标志的匿名对象，供前端切换按钮文案。</returns>
    public async Task<object> InstallEnvironmentAsync()
    {
        if (_cancellationToken != null)
        {
            _cancellationToken.Cancel();
            _cancellationToken = null;
            PushState();
            return new { canceled = true };
        }

        _cancellationToken = new CancellationTokenSource();
        PushState();
        AppendLog("pages.adb.log.envInstallStart", null);
        _ = Task.Run(async () =>
        {
            var token = _cancellationToken;
            if (token == null) return;
            var (success, message) = await _environmentService.InstallEnvironment(token.Token);
            // 收尾：成功 → 刷新设备；失败 → 记日志；随后复位安装开关。
            if (success)
            {
                AppendLog("pages.adb.log.envInstallDone", null);
                await RefreshDevicesAsync();
            }
            else
            {
                // 失败标题走词条；安装器给出的诊断原文（异常/工具输出）单独一行，属数据
                AppendLog("pages.adb.log.envInstallFailed", null);
                if (!string.IsNullOrWhiteSpace(message))
                {
                    AppendLog(message);
                }
            }
            if (_cancellationToken != null)
            {
                _cancellationToken = null;
            }
            PushState();
        });
        return new { installing = true };
    }

    // row 管理菜单

    /// <summary>
    /// 按设备 ID 在当前设备集合中查找设备。
    /// </summary>
    /// <param name="deviceId">设备序列号；为空时直接返回 <c>null</c>。</param>
    /// <returns>匹配的设备；未找到返回 <c>null</c>。</returns>
    private DeviceInfo? FindDevice(string? deviceId) =>
        string.IsNullOrEmpty(deviceId) ? null : Devices.FirstOrDefault(d => d.Id == deviceId);

    /// <summary>
    /// 启动设备。isTablet 为页面级"平板启动"复选框。失败返回 null（由桥接层转 AdbWarning）。
    /// </summary>
    /// <param name="deviceId">目标设备序列号。</param>
    /// <param name="isTablet"><c>true</c> 以平板形态启动；<c>false</c> 按手机形态启动。</param>
    /// <returns>启动成功时状态已置为在线的设备；设备不存在或启动失败返回 <c>null</c>。</returns>
    public async Task<DeviceInfo?> StartDeviceAsync(string deviceId, bool isTablet)
    {
        var device = FindDevice(deviceId);
        if (device == null) return null;

        device.State = DeviceState.Loading;

        // 传页面级 IsTablet（而非设备自身类型）
        var result = await _environmentService.StartSimulator(device, isTablet);
        if (!result)
        {
            device.State = DeviceState.Offline;
            return null;
        }
        device.State = DeviceState.Online;
        return device;
    }

    /// <summary>
    /// 停止设备。
    /// </summary>
    /// <param name="deviceId">目标设备序列号。</param>
    /// <returns>错误提示；null 表示成功。</returns>
    public async Task<string?> StopDeviceAsync(string deviceId)
    {
        var device = FindDevice(deviceId);
        if (device == null || device.Id.IsNullOrEmpty())
        {
            return AdbWarnings.DeviceRequired;
        }
        if (device.State != DeviceState.Online)
        {
            return AdbWarnings.DeviceOffline;
        }
        var result = await _environmentService.StopSimulator(device.Id);
        if (result)
        {
            device.State = DeviceState.Offline;
        }
        return null;
    }

    /// <summary>
    /// 启动 Scrcpy 投屏。
    /// </summary>
    /// <param name="deviceId">目标设备序列号。</param>
    /// <returns>失败时返回稳定标识（前端按 <c>pages.adb.warn.&lt;id&gt;</c> 取词条）；成功返回 <c>null</c>。</returns>
    public async Task<string?> ScrcpyStartAsync(string deviceId)
    {
        var device = FindDevice(deviceId);
        if (device == null) return AdbWarnings.DeviceAndFileRequired;
        if (device.Id.IsNullOrEmpty())
        {
            return AdbWarnings.DeviceAndFileRequired;
        }

        var adb = AdbPath;
        if (!File.Exists(adb))
        {
            return AdbWarnings.ScrcpyAdbMissing;
        }

        // 每次投屏都重新解析：用户在设置页改完路径后不需要重启宿主
        string scrcpy = ResolveScrcpyPath();
        ScrcpyPath = scrcpy;

        // 配置的是完整路径但文件不在 → 明确报错，不要落到 PATH 上碰运气
        bool hasDirectory = scrcpy.Contains(Path.DirectorySeparatorChar)
            || scrcpy.Contains(Path.AltDirectorySeparatorChar);
        if (hasDirectory && !File.Exists(scrcpy))
        {
            return AdbWarnings.ScrcpyMissing;
        }

        // 工作目录：配置了完整路径就用它所在目录；否则回落到 adb 目录（PATH 启动时也用得上）
        string? scrcpyDir = Path.GetDirectoryName(scrcpy);
        if (string.IsNullOrEmpty(scrcpyDir))
        {
            scrcpyDir = Path.GetDirectoryName(AdbPath);
        }

        _ = Task.Run(async () =>
        {
            // 优先用解析出的路径启动（配置值 → adb 同目录 → PATH）
            string result = string.Empty;
            try
            {
                result = await ProcessHelper.StartExE(scrcpy, $"-s {device.Id}", scrcpyDir);
            }
            catch (Exception ex)
            {
                // 兜底路径是 fire-and-forget（拿不到退出码），不能据此宣称"成功"，
                // 只记录一次兜底启动与原失败原因
                ProcessHelper.ShellRun("scrcpy.exe", $"-s {device.Id}", Environment.CurrentDirectory);
                AppendLog("pages.adb.log.scrcpyFallback", LogParams(("detail", ex.Message)));
                return;
            }
            AppendLog(result);
        });
        return null;
    }

    /// <summary>
    /// 解析本次投屏要用的 scrcpy 路径。
    /// </summary>
    /// <remarks>
    /// 优先级：设置页配置（<c>Scrcpy</c> 段）→ adb 同目录 → PATH 的 <c>scrcpy.exe</c>。
    /// 每次调用都读配置，避免"改完设置必须重启宿主"。
    /// </remarks>
    /// <returns>scrcpy 可执行文件路径（可能只是文件名，表示走 PATH）。</returns>
    private string ResolveScrcpyPath()
    {
        string? configured = Services.Config.AppSettingsFile.ReadPathValue("Scrcpy");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.Trim();
        }

        // 与 adb 同目录是官方 scrcpy 压缩包的常见布局
        string? adbDir = Path.GetDirectoryName(AdbPath);
        if (!string.IsNullOrWhiteSpace(adbDir))
        {
            string sibling = Path.Combine(adbDir, "scrcpy.exe");
            if (File.Exists(sibling))
            {
                return sibling;
            }
        }

        // 最后交给 PATH
        return "scrcpy.exe";
    }

    /// <summary>
    /// 重启设备。
    /// </summary>
    /// <param name="deviceId">目标设备序列号。</param>
    /// <returns>错误提示；<c>null</c> 表示已下发重启命令（重启结果通过日志反馈）。</returns>
    public async Task<string?> RebootAsync(string deviceId)
    {
        var device = FindDevice(deviceId);
        if (device == null || device.Id.IsNullOrEmpty())
        {
            return AdbWarnings.DeviceRequired;
        }
        if (device.State != DeviceState.Online)
        {
            return AdbWarnings.DeviceOffline;
        }

        var (success, result) = await _avdCommandService.ExecuteAdbCommandAsync($"-s {device.Id} reboot");
        AppendLog(
            success ? "pages.adb.log.deviceRebooting" : "pages.adb.log.deviceRebootFailed",
            success ? null : LogParams(("detail", result)));
        return null;
    }

    /// <summary>
    /// 重启到 Recovery 模式（不检查在线状态）。
    /// </summary>
    /// <param name="deviceId">目标设备序列号。</param>
    /// <returns>错误提示；<c>null</c> 表示已下发重启命令。</returns>
    public async Task<string?> RebootToRecoveryAsync(string deviceId)
    {
        var device = FindDevice(deviceId);
        if (device == null || device.Id.IsNullOrEmpty())
        {
            return AdbWarnings.DeviceRequired;
        }
        var (success, result) = await _avdCommandService.ExecuteAdbCommandAsync($"-s {device.Id} reboot recovery");
        AppendLog(
            success ? "pages.adb.log.deviceRebootingRecovery" : "pages.adb.log.deviceRebootRecoveryFailed",
            success ? null : LogParams(("detail", result)));
        return null;
    }

    /// <summary>
    /// 点亮/熄灭屏幕。
    /// </summary>
    /// <param name="deviceId">目标设备序列号。</param>
    /// <param name="on"><c>true</c> 点亮屏幕；<c>false</c> 熄灭屏幕。</param>
    /// <returns>错误提示；<c>null</c> 表示命令已下发（执行结果通过日志反馈）。</returns>
    public async Task<string?> InputKeyguardAsync(string deviceId, bool on)
    {
        var device = FindDevice(deviceId);
        if (device == null || device.Id.IsNullOrEmpty())
        {
            return AdbWarnings.DeviceRequired;
        }
        if (on)
        {
            var (success, result) = await _avdCommandService.ExecuteAdbCommandAsync($"-s {device.Id} shell input keyevent KEYCODE_POWER");
            AppendLog(
                success ? "pages.adb.log.screenOn" : "pages.adb.log.screenOnFailed",
                success
                    ? LogParams(("device", device.Id))
                    : LogParams(("device", device.Id), ("detail", result)));
        }
        else
        {
            var (success, result) = await _avdCommandService.ExecuteAdbCommandAsync($"-s {device.Id} shell input keyevent 26");
            AppendLog(
                success ? "pages.adb.log.screenOff" : "pages.adb.log.screenOffFailed",
                success
                    ? LogParams(("device", device.Id))
                    : LogParams(("device", device.Id), ("detail", result)));
        }
        return null;
    }

    /// <summary>
    /// 连接或断开设备（含连接按钮文案切换）。
    /// </summary>
    /// <param name="deviceId">目标设备序列号；网络设备需已配置 IP 地址。</param>
    /// <returns>错误提示；<c>null</c> 表示命令已下发（连接结果通过日志反馈）。</returns>
    public async Task<string?> ConnectAsync(string deviceId)
    {
        var device = FindDevice(deviceId);
        if (device == null || device.Id.IsNullOrEmpty())
        {
            return AdbWarnings.DeviceRequired;
        }
        if (device.State == DeviceState.Online)
        {
            // 断开设备
            var (success, result) = await _avdCommandService.ExecuteAdbCommandAsync($"disconnect {device.IpAddress}");
            if (success && result.Contains("disconnected"))
            {
                device.State = DeviceState.Offline;
                ConnectButtonAppearance = "Primary";
                AppendLog("pages.adb.log.deviceDisconnected", null);
            }
            else
            {
                AppendLog("pages.adb.log.disconnectFailed", LogParams(("detail", result)));
            }
        }
        else
        {
            // 连接设备
            if (device.IpAddress == null || device.IpAddress.ToString().IsNullOrEmpty())
            {
                AppendLog("pages.adb.log.deviceAddressRequired", null);
                return null;
            }

            var (success, result) = await _avdCommandService.ExecuteAdbCommandAsync($"connect {device.IpAddress}");
            if (success && result.Contains("connected"))
            {
                device.State = DeviceState.Online;
                ConnectButtonAppearance = "Warning";
                AppendLog("pages.adb.log.deviceConnected", null);
            }
            else
            {
                AppendLog("pages.adb.log.connectFailed", LogParams(("detail", result)));
            }
        }
        await RefreshDevicesAsync();
        return null;
    }

    /// <summary>
    /// 查看或停止查看日志。
    /// </summary>
    /// <param name="deviceId">目标设备序列号。</param>
    /// <returns>错误提示；<c>null</c> 表示已开始/停止查看（logcat 内容经事件推送）。</returns>
    public string? ToggleLog(string deviceId)
    {
        var device = FindDevice(deviceId);
        if (device == null)
        {
            return AdbWarnings.DeviceOffline;
        }
        if (device.State != DeviceState.Online)
        {
            return AdbWarnings.DeviceOffline;
        }
        if (device.IsOpenLog)
        {
            // 停止查看日志
            try
            {
                if (_logcatProcess != null && !_logcatProcess.HasExited)
                {
                    _logcatProcess.Kill();
                    _logcatProcess = null;
                }
                LogContent = string.Empty;
                LogcatChanged?.Invoke(LogContent);
                device.IsOpenLog = false;
                if (!Devices.Any(a => a.IsOpenLog))
                {
                    IsOpenLog = false;
                }
                AppendLog("pages.adb.log.logcatStopped", LogParams(("device", device.Id)));
            }
            catch (Exception ex)
            {
                AppendLog("pages.adb.log.logcatStopFailed", LogParams(("device", device.Id), ("reason", ex.Message)));
            }
        }
        else
        {
            // 开始查看日志
            if (device.Id.IsNullOrEmpty())
            {
                AppendLog("pages.adb.log.deviceRequired", null);
                return null;
            }

            try
            {
                _ = Task.Run(() =>
                {
                    StringBuilder builder = new StringBuilder();
                    IsOpenLog = device.IsOpenLog = true;
                    PushState();
                    AppendLog("pages.adb.log.logcatStarted", LogParams(("device", device.Id)));
                    var startInfo = new ProcessStartInfo
                    {
                        FileName = AdbPath,
                        Arguments = $"-s {device.Id} logcat",
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };

                    _logcatProcess = new Process { StartInfo = startInfo };
                    _logcatProcess.OutputDataReceived += (sender, e) =>
                    {
                        if (!e.Data.IsNullOrEmpty())
                        {
                            builder.Append($"{e.Data}\r\n");
                            // 按 \r\n 分割字符串
                            string[] lines = builder.ToString().Split(new[] { "\r\n" }, StringSplitOptions.None);

                            // 计算要跳过的行数
                            int skipCount = Math.Max(0, lines.Length - MaxLogcatLines);
                            // 只保留最后 100 行
                            string[] last100Lines = lines.Skip(skipCount).Take(MaxLogcatLines).ToArray();
                            LogContent = string.Join("\r\n", last100Lines);
                            LogcatChanged?.Invoke(LogContent);
                        }
                    };

                    _logcatProcess.Start();
                    _logcatProcess.BeginOutputReadLine();
                });
            }
            catch (Exception ex)
            {
                AppendLog("pages.adb.log.logcatStartFailed", LogParams(("device", device.Id), ("reason", ex.Message)));
            }
        }
        return null;
    }

    /// <summary>
    /// 获取设备截图。Warning 非空 = "友情提示"拦截；Failed = 已记日志的失败。
    /// </summary>
    /// <param name="Warning">拦截提示的稳定标识（前端按其取词条）；无拦截为 <c>null</c>。</param>
    /// <param name="Base64">截图的 base64 内容（PNG）；失败时为 <c>null</c>。</param>
    /// <param name="Failed">是否已失败并写入日志（前端据此提示，不再弹警告）。</param>
    public sealed record CaptureResult(string? Warning, string? Base64, bool Failed);

    /// <summary>
    /// 抓取设备当前屏幕（内部经 <c>/sdcard/screen.png</c> 中转，结束后清理临时文件）。
    /// </summary>
    /// <param name="deviceId">目标设备序列号。</param>
    /// <returns>截图结果：含 base64 图片，或含警告标识 / 失败标志。</returns>
    public async Task<CaptureResult> CaptureScreenAsync(string deviceId)
    {
        var device = FindDevice(deviceId);
        if (device == null || device.Id.IsNullOrEmpty())
        {
            return new CaptureResult(AdbWarnings.DeviceRequired, null, false);
        }
        if (device.State != DeviceState.Online)
        {
            return new CaptureResult(AdbWarnings.DeviceOffline, null, false);
        }

        var tempFile = Path.GetTempFileName();
        var (success, result) = await _avdCommandService.ExecuteAdbCommandAsync($"-s {device.Id} shell screencap -p /sdcard/screen.png");
        if (!success)
        {
            AppendLog("pages.adb.log.screenshotFailed", LogParams(("detail", result)));
            return new CaptureResult(null, null, true);
        }

        await _avdCommandService.ExecuteAdbCommandAsync($"-s {device.Id} pull /sdcard/screen.png {tempFile}");
        await _avdCommandService.ExecuteAdbCommandAsync($"-s {device.Id} shell rm /sdcard/screen.png");

        try
        {
            var bytes = await File.ReadAllBytesAsync(tempFile);
            return new CaptureResult(null, Convert.ToBase64String(bytes), false);
        }
        catch (Exception ex)
        {
            AppendLog("pages.adb.log.screenshotLoadFailed", LogParams(("reason", ex.Message)));
            return new CaptureResult(null, null, true);
        }
        finally
        {
            try { File.Delete(tempFile); } catch { }
        }
    }

    // 命令处理

    /// <summary>
    /// 在设备上执行一条 adb shell 命令，并把输出写入日志。
    /// </summary>
    /// <param name="deviceId">目标设备序列号。</param>
    /// <param name="shellCommand">要执行的 shell 命令（不含 <c>adb shell</c> 前缀）。</param>
    /// <returns>错误提示；<c>null</c> 表示命令已执行（输出见日志）。</returns>
    public async Task<string?> ExecuteShellAsync(string deviceId, string shellCommand)
    {
        var device = FindDevice(deviceId);
        if (device == null || device.Id.IsNullOrEmpty())
        {
            return AdbWarnings.DeviceRequired;
        }

        if (shellCommand.IsNullOrEmpty())
        {
            return AdbWarnings.DeviceAndCommandRequired;
        }
        if (device.State != DeviceState.Online)
        {
            return AdbWarnings.DeviceOffline;
        }

        var (success, result) = await _avdCommandService.ExecuteAdbCommandAsync($"-s {device.Id} shell {shellCommand}");
        AppendLog(result);
        return null;
    }

    /// <summary>
    /// 把电脑上的文件推送到设备。
    /// </summary>
    /// <param name="deviceId">目标设备序列号。</param>
    /// <param name="pcFilePath">电脑侧源文件绝对路径。</param>
    /// <param name="phoneFilePath">设备侧目标路径。</param>
    /// <returns>错误提示；<c>null</c> 表示已执行 push（成败见日志）。</returns>
    public async Task<string?> PushFileAsync(string deviceId, string pcFilePath, string phoneFilePath)
    {
        var device = FindDevice(deviceId);
        if (device == null || device.Id.IsNullOrEmpty())
        {
            return AdbWarnings.DeviceRequired;
        }

        if (pcFilePath.IsNullOrEmpty() || phoneFilePath.IsNullOrEmpty())
        {
            return AdbWarnings.DeviceAndFileRequired;
        }
        if (device.State != DeviceState.Online)
        {
            return AdbWarnings.DeviceOffline;
        }

        var (success, result) = await _avdCommandService.ExecuteAdbCommandAsync($"-s {device.Id} push \"{pcFilePath}\" \"{phoneFilePath}\"");
        AppendLog(
            success ? "pages.adb.log.filePushOk" : "pages.adb.log.filePushFailed",
            success ? null : LogParams(("detail", result)));
        return null;
    }

    /// <summary>
    /// 把设备上的文件拉取到电脑。
    /// </summary>
    /// <param name="deviceId">目标设备序列号。</param>
    /// <param name="pcFilePath">电脑侧保存路径（目标）。</param>
    /// <param name="phoneFilePath">设备侧源文件路径。</param>
    /// <returns>错误提示；<c>null</c> 表示已执行 pull（成败见日志）。</returns>
    public async Task<string?> PullFileAsync(string deviceId, string pcFilePath, string phoneFilePath)
    {
        var device = FindDevice(deviceId);
        if (device == null || device.Id.IsNullOrEmpty())
        {
            return AdbWarnings.DeviceRequired;
        }

        if (pcFilePath.IsNullOrEmpty() || phoneFilePath.IsNullOrEmpty())
        {
            return AdbWarnings.DeviceAndFileRequired;
        }
        if (device.State != DeviceState.Online)
        {
            return AdbWarnings.DeviceOffline;
        }

        var (success, result) = await _avdCommandService.ExecuteAdbCommandAsync($"-s {device.Id} pull \"{phoneFilePath}\" \"{pcFilePath}\"");
        AppendLog(
            success ? "pages.adb.log.filePullOk" : "pages.adb.log.filePullFailed",
            success ? null : LogParams(("detail", result)));
        return null;
    }

    // Apk 操作

    /// <summary>
    /// 刷新应用列表。Warning 非空 = "友情提示"拦截。
    /// </summary>
    /// <param name="Warning">拦截提示的稳定标识；无拦截为 <c>null</c>。</param>
    /// <param name="Apps">应用列表的 JSON 投影；被拦截时为 <c>null</c>。</param>
    public sealed record RefreshAppsResult(string? Warning, List<object>? Apps);

    /// <summary>
    /// 重新枚举设备上已安装的应用。
    /// </summary>
    /// <param name="deviceId">目标设备序列号。</param>
    /// <param name="showSystemApps">是否把系统应用一并列出。</param>
    /// <returns>应用列表结果；设备不可用时返回带警告标识的空结果。</returns>
    public async Task<RefreshAppsResult> RefreshAppsAsync(string deviceId, bool showSystemApps)
    {
        var device = FindDevice(deviceId);
        if (device == null || device.Id.IsNullOrEmpty())
        {
            return new RefreshAppsResult(AdbWarnings.DeviceRequired, null);
        }
        if (device.State != DeviceState.Online)
        {
            return new RefreshAppsResult(AdbWarnings.DeviceOffline, null);
        }
        AppendLog("pages.adb.log.refreshAppsStart", null);
        InstalledApps.Clear();
        ShowSystemApps = showSystemApps;
        var buffer = new ObservableCollection<ApkInfo>();
        await _apkService.GetInstalledApps(buffer, device?.Id ?? "", showSystemApps, CancellationToken.None);
        InstalledApps.AddRange(buffer);
        AppendLog("pages.adb.log.refreshAppsDone", null);
        return new RefreshAppsResult(null, InstalledApps.Select(ToApkJson).ToList());
    }

    /// <summary>
    /// 安装 APK（先执行 kill-server）。
    /// </summary>
    /// <summary>
    /// 安装 APK（先执行 kill-server）。
    /// </summary>
    /// <param name="deviceId">目标设备序列号。</param>
    /// <param name="apkFile">APK 文件绝对路径。</param>
    /// <param name="isReinstall"><c>true</c> 覆盖安装（<c>-r</c>）；<c>false</c> 全新安装。</param>
    /// <returns>错误提示；<c>null</c> 表示已尝试安装（成败见日志，成功后自动刷新应用列表）。</returns>
    public async Task<string?> InstallApkAsync(string deviceId, string apkFile, bool isReinstall)
    {
        var device = FindDevice(deviceId);
        if (device == null || apkFile.IsNullOrEmpty())
        {
            return AdbWarnings.DeviceAndApkRequired;
        }
        if (device.State != DeviceState.Online)
        {
            return AdbWarnings.DeviceOffline;
        }
        AppendLog("pages.adb.log.apkInstalling", LogParams(("file", Path.GetFileName(apkFile))));
        try
        {
            await _avdCommandService.ExecuteAdbCommandAsync("kill-server");
            var (output, error) = await _apkService.InstallApk(device.Id, apkFile, isReinstall);
            AppendLog(
                output ? "pages.adb.log.apkInstalled" : "pages.adb.log.apkInstallFailed",
                output ? null : LogParams(("detail", error)));
            if (output)
            {
                // 成功后用当前 ShowSystemApps 重列应用
                await RefreshAppsAsync(deviceId, ShowSystemApps);
            }
        }
        catch
        {
        }
        return null;
    }

    /// <summary>
    /// 卸载应用（卸载日志打 APK 文件名而非包名）。
    /// </summary>
    /// <summary>
    /// 卸载应用（卸载日志打 APK 文件名而非包名）。
    /// </summary>
    /// <param name="deviceId">目标设备序列号。</param>
    /// <param name="apkFileNameForLog">用于日志展示的 APK 文件名。</param>
    /// <param name="packageName">要卸载的应用包名。</param>
    /// <returns>错误提示；<c>null</c> 表示已执行卸载（成败见日志）。</returns>
    public async Task<string?> UninstallApkAsync(string deviceId, string apkFileNameForLog, string packageName)
    {
        var device = FindDevice(deviceId);
        if (device == null) return null;
        AppendLog("pages.adb.log.apkUninstalling", LogParams(("file", Path.GetFileName(apkFileNameForLog))));
        var (output, error) = await _apkService.UninstallApp(device.Id, packageName);
        AppendLog(
            output ? "pages.adb.log.apkUninstalled" : "pages.adb.log.apkUninstallFailed",
            output ? null : LogParams(("detail", error)));
        if (output)
        {
            var app = InstalledApps.FirstOrDefault(a => a.PackageName == packageName);
            if (app != null)
            {
                InstalledApps.Remove(app);
            }
        }
        return null;
    }

    /// <summary>
    /// 启动指定应用。
    /// </summary>
    /// <param name="deviceId">目标设备序列号。</param>
    /// <param name="packageName">要启动的应用包名。</param>
    /// <returns>异步任务；设备不在线或启动失败时静默返回，失败详情写入日志。</returns>
    public async Task StartAppAsync(string deviceId, string packageName)
    {
        var device = FindDevice(deviceId);
        if (device == null) return;
        await _apkService.StartApp(device.Id, packageName);
    }

    /// <summary>
    /// 强制停止指定应用。
    /// </summary>
    /// <param name="deviceId">目标设备序列号。</param>
    /// <param name="packageName">要停止的应用包名。</param>
    /// <returns>异步任务；设备不在线或停止失败时静默返回，失败详情写入日志。</returns>
    public async Task StopAppAsync(string deviceId, string packageName)
    {
        var device = FindDevice(deviceId);
        if (device == null) return;
        await _apkService.StopApp(device.Id, packageName);
    }

    /// <summary>
    /// 清除指定应用的私有数据（等同卸载重装后的初始状态）。
    /// </summary>
    /// <param name="deviceId">目标设备序列号。</param>
    /// <param name="packageName">要清理数据的应用包名。</param>
    /// <returns>异步任务；设备不在线或清理失败时静默返回，失败详情写入日志。</returns>
    public async Task ClearAppDataAsync(string deviceId, string packageName)
    {
        var device = FindDevice(deviceId);
        if (device == null) return;
        await _apkService.ClearAppData(device.Id, packageName);
    }

    // ADB 服务

    /// <summary>
    /// 查询 adb 版本，并把 <c>adb version</c> 原文写入日志。
    /// </summary>
    /// <returns>异步任务；查询结果只写日志，失败时记录 <c>adbVersionFailed</c> 文案，不抛异常。</returns>
    public async Task GetAdbVersionAsync()
    {
        var (success, result) = await _avdCommandService.ExecuteAdbCommandAsync("version");
        if (success)
        {
            // adb version 原文属数据，原样展示
            AppendLog(result.Trim());
        }
        else
        {
            AppendLog("pages.adb.log.adbVersionFailed", LogParams(("detail", result)));
        }
    }

    /// <summary>
    /// 启动 adb server，随后刷新设备列表。
    /// </summary>
    /// <returns>异步任务；server 启动结果写日志后继续刷新设备列表，异常不向外抛。</returns>
    public async Task StartServerAsync()
    {
        var (success, result) = await _avdCommandService.ExecuteAdbCommandAsync("start-server");
        AppendLog(
            success ? "pages.adb.log.adbServiceStarted" : "pages.adb.log.adbServiceStartFailed",
            success ? null : LogParams(("detail", result)));
        await RefreshDevicesAsync();
    }

    /// <summary>
    /// 停止 adb server。
    /// </summary>
    /// <returns>异步任务；成功或失败均只写日志（失败记 <c>adbServiceStopFailed</c>），不抛异常。</returns>
    public async Task KillServerAsync()
    {
        var (success, result) = await _avdCommandService.ExecuteAdbCommandAsync("kill-server");
        AppendLog(
            success ? "pages.adb.log.adbServiceStopped" : "pages.adb.log.adbServiceStopFailed",
            success ? null : LogParams(("detail", result)));
    }
}
