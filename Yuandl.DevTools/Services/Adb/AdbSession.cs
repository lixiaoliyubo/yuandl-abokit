using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Yuandl.Common.Helper;
using Yuandl.Entity.Enums;
using Yuandl.Entity.ExtModels;
using Yuandl.Entity.VMModel;
using Yuandl.Extensions.AdbTool;
using Yuandl.Extensions.Helpers;

namespace Yuandl.DevTools.Services.Adb;

/// <summary>ADB 页面状态快照（按钮/进度类字段，随变更推送）。</summary>
/// <param name="IsOperationInProgress">是否正在执行操作（刷新设备中）。</param>
/// <param name="IsOpenLog">是否有设备正在查看日志。</param>
/// <param name="InstallRunning">环境安装是否进行中（按钮显示"取消安装"）。</param>
/// <param name="AdbPath">ADB 工具路径。</param>
/// <param name="ConnectButtonText">连接按钮文本（连接设备/断开设备）。</param>
/// <param name="ConnectButtonAppearance">连接按钮外观（Primary/Warning）。</param>
public record AdbStateSnapshot(
    bool IsOperationInProgress,
    bool IsOpenLog,
    bool InstallRunning,
    string AdbPath,
    string ConnectButtonText,
    string ConnectButtonAppearance);

/// <summary>
/// ADB 工具页会话 —— 转录自旧工程 <c>AdbToolPageViewModel</c>（1024 行，全部 27 个命令）。
/// </summary>
/// <remarks>
/// <para>
/// 旧 VM 是 WPF 页面状态中枢；新架构拆分：**表单态（PC/手机路径、Shell 命令、APK 路径、
/// 是否重装、是否显示系统应用、选中的设备）由前端持有并在调用时作为参数回传**，
/// 会话只持有服务层需要的运行态（设备集合、已装应用集合、输出日志缓冲、logcat 进程、
/// 环境安装取消令牌、连接按钮文案）。日志经 <c>OutputChanged</c>/<c>LogcatChanged</c>
/// 事件全量推送（旧 VM 同为整段字符串赋值 OutputLog/LogContent，非增量）。
/// </para>
/// <para>
/// 通知差异登记：旧 VM 用 <c>Notification.Warning("友情提示", msg)</c> 弹 toast、
/// 其余走 <c>AppendLog</c>；新架构把"友情提示"类拦截统一改为桥接返回
/// <c>{ ok:false, code:"AdbWarning", message }</c>（前端弹 warning），
/// AppendLog 内容照旧经 <c>adb.output</c> 推送，两者语义正交。
/// </para>
/// </remarks>
public class AdbSession
{
    /// <summary>输出日志最大行数（旧 VM 同款常量）。</summary>
    private const int MaxLogLines = 300;

    /// <summary>logcat 只保留最后 100 行（旧 VM 同款）。</summary>
    private const int MaxLogcatLines = 100;

    private readonly AvdCommandService _avdCommandService = new();    private readonly DeviceInfoService _deviceInfoService;
    private readonly ApkService _apkService;
    private readonly EnvironmentService _environmentService;

    /// <summary>日志缓冲（旧 VM 的 _logBuilder）。</summary>
    private readonly StringBuilder _logBuilder = new();

    /// <summary>设备集合（旧 VM 的 Devices）。</summary>
    public List<DeviceInfo> Devices { get; } = new();

    /// <summary>已安装应用集合（旧 VM 的 InstalledApps）。</summary>
    public List<ApkInfo> InstalledApps { get; } = new();

    /// <summary>logcat 进程（旧 VM 的 _logcatProcess）。</summary>
    private Process? _logcatProcess;

    /// <summary>环境安装取消令牌（旧 VM 的 _cancellationToken）。</summary>
    private CancellationTokenSource? _cancellationToken;

    public string AdbPath { get; private set; } = "adb";
    public bool IsOpenLog { get; private set; }
    public bool IsOperationInProgress { get; private set; }
    public bool IsTablet { get; set; }
    public bool ShowSystemApps { get; private set; }
    public string ConnectButtonText { get; private set; } = "连接设备";
    public string ConnectButtonAppearance { get; private set; } = "Primary";
    public string LogContent { get; private set; } = string.Empty;
    public string OutputLog => _logBuilder.ToString();

    /// <summary>页面状态变更（按钮/进度）。</summary>
    public event Action<AdbStateSnapshot>? StateChanged;

    /// <summary>输出日志整段变更（旧 VM 每次赋值 OutputLog）。</summary>
    public event Action<string>? OutputChanged;

    /// <summary>logcat 内容变更（旧 VM 每次赋值 LogContent）。</summary>
    public event Action<string>? LogcatChanged;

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
        // 订阅环境服务的日志事件（旧 VM 构造函数同款）
        _environmentService.OnLogMessage += message => AppendLog(message);
        // 查找ADB路径（旧 VM 构造函数同款）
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

    // ------------------------------------------------------------------
    // 行 JSON 投影：DeviceInfo 的 IpAddress 是 IPAddress?，System.Text.Json
    // 无法直接序列化，且前端只需要字符串 → 统一投影（含便利属性与属性字典，
    // 旧版设备详情窗消费的全量字段）。
    // ------------------------------------------------------------------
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
        memoryInfo = d.MemoryInfo,
        storageInfo = d.StorageInfo,
        cpuInfo = d.CpuInfo,
    };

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

    public object SnapshotJson() => new
    {
        adbPath = AdbPath,
        isOperationInProgress = IsOperationInProgress,
        isOpenLog = IsOpenLog,
        installRunning = _cancellationToken != null,
        connectButtonText = ConnectButtonText,
        connectButtonAppearance = ConnectButtonAppearance,
        devices = Devices.Select(ToDeviceJson).ToList(),
        installedApps = InstalledApps.Select(ToApkJson).ToList(),
        outputLog = OutputLog,
        logContent = LogContent,
    };

    /// <summary>
    /// <c>adb.state</c> 推送体：按钮/进度态 + **设备集合**。
    /// 设备状态会被宿主侧动作（连接/启停/logcat 开关/模拟器离线轮询）就地改写，
    /// 每次状态推送都带上全量设备，前端无需单独的"设备变更"通道。
    /// </summary>
    public object StateJson() => new
    {
        isOperationInProgress = IsOperationInProgress,
        isOpenLog = IsOpenLog,
        installRunning = _cancellationToken != null,
        adbPath = AdbPath,
        connectButtonText = ConnectButtonText,
        connectButtonAppearance = ConnectButtonAppearance,
        devices = Devices.Select(ToDeviceJson).ToList(),
    };

    private void PushState()
    {
        StateChanged?.Invoke(new AdbStateSnapshot(
            IsOperationInProgress, IsOpenLog, _cancellationToken != null,
            AdbPath, ConnectButtonText, ConnectButtonAppearance));
    }

    // ------------------------------------------------------------------
    // 日志（转录 AppendLog，逐字保留清洗规则与 300 行截断）
    // ------------------------------------------------------------------
    private void AppendLog(string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;

        // 处理特殊字符和控制字符
        message = message.Replace("\r", "")
                        .Replace("\u001b", "")  // 移除 ANSI 转义序列
                        .Replace("[0m", "")
                        .Replace("[1m", "")
                        .Replace("[32m", "")
                        .Replace("[31m", "");

        // 过滤掉不可打印字符
        message = new string(message.Where(c => !char.IsControl(c) || c == '\n').ToArray());

        // 添加时间戳和格式化
        var timestamp = DateTime.Now.ToString("HH:mm:ss.fff");
        var formattedMessage = $"[{timestamp}] {message}";

        _logBuilder.AppendLine(formattedMessage);

        // 限制日志行数
        var lines = _logBuilder.ToString().Split('\n');
        if (lines.Length > MaxLogLines)
        {
            _logBuilder.Clear();
            _logBuilder.AppendLine("... 早期日志已清除 ...");
            _logBuilder.AppendJoin('\n', lines.Skip(lines.Length - MaxLogLines));
        }

        OutputChanged?.Invoke(_logBuilder.ToString());
    }

    // ------------------------------------------------------------------
    // 设备与环境
    // ------------------------------------------------------------------

    /// <summary>刷新设备列表（转录 OnRefreshDevices）。</summary>
    public async Task<List<object>> RefreshDevicesAsync()
    {
        IsOperationInProgress = true;
        PushState();
        AppendLog("正在刷新设备列表...");
        var result = new List<object>();
        try
        {
            Devices.Clear();

            var availableDevices = await _deviceInfoService.GetAllDevices();
            foreach (var device in availableDevices)
            {
                Devices.Add(device);
            }

            AppendLog($"已找到 {Devices.Count} 个设备");
        }
        catch (Exception ex)
        {
            AppendLog($"刷新失败: {ex.Message}");
        }
        AppendLog("设备列表刷新完成...");
        IsOperationInProgress = false;
        PushState();
        result.AddRange(Devices.Select(ToDeviceJson));
        return result;
    }

    /// <summary>检查环境（转录 OnCheckEnvironment）。返回检查结果各布尔位。</summary>
    public async Task<EnvironmentCheckResult> CheckEnvironmentAsync()
    {
        try
        {
            AppendLog("开始检查环境...");
            var result = await _environmentService.CheckEnvironment();
            AppendLog($"环境检查{(result.HasJava && result.HasPlatformTools && result.HasEmulator && result.HasSystemImages && result.HasAvdHome && result.HasSimulator ? "通过" : "未通过")}");
            return result;
        }
        catch (Exception ex)
        {
            AppendLog($"环境检查失败: {ex.Message}");
            if (ex.InnerException != null)
            {
                AppendLog($"内部错误: {ex.InnerException.Message}");
            }
            throw;
        }
    }

    /// <summary>
    /// 安装环境开关（转录 OnInstallEnvironment）。
    /// 首次调用启动安装并返回 installing=true；再次调用取消并返回 canceled=true。
    /// </summary>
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
        AppendLog("开始安装环境...");
        _ = Task.Run(async () =>
        {
            var token = _cancellationToken;
            if (token == null) return;
            var (success, message) = await _environmentService.InstallEnvironment(token.Token);
            // 收尾（旧 VM 在 Dispatcher 回调里做，此处直接串行）：
            // 成功 → 刷新设备；失败 → 记日志；随后复位安装开关。
            if (success)
            {
                AppendLog("环境安装完成，正在刷新...");
                await RefreshDevicesAsync();
            }
            else
            {
                AppendLog($"环境安装失败: {message}");
            }
            // 旧 VM 收尾时若令牌仍存在则回调自身复位按钮；等价于复位令牌
            if (_cancellationToken != null)
            {
                _cancellationToken = null;
            }
            PushState();
        });
        return new { installing = true };
    }

    // ------------------------------------------------------------------
    // row 管理菜单（转录各 RelayCommand）
    // ------------------------------------------------------------------

    private DeviceInfo? FindDevice(string? deviceId) =>
        string.IsNullOrEmpty(deviceId) ? null : Devices.FirstOrDefault(d => d.Id == deviceId);

    /// <summary>启动设备（转录 OnStartDevice）。isTablet 为页面级"平板启动"复选框（旧 VM 传 VM 字段）。失败返回 null（由桥接层转 AdbWarning）。</summary>
    public async Task<DeviceInfo?> StartDeviceAsync(string deviceId, bool isTablet)
    {
        var device = FindDevice(deviceId);
        if (device == null) return null;

        device.State = DeviceState.Loading;

        // 旧 VM 传的是页面级 IsTablet（而非设备自身类型），忠实保留
        var result = await _environmentService.StartSimulator(device, isTablet);
        if (!result)
        {
            device.State = DeviceState.Offline;
            return null;
        }
        device.State = DeviceState.Online;
        return device;
    }

    /// <summary>停止设备（转录 OnStopDevice）。</summary>
    /// <returns>错误提示；null 表示成功。</returns>
    public async Task<string?> StopDeviceAsync(string deviceId)
    {
        var device = FindDevice(deviceId);
        if (device == null || device.Id.IsNullOrEmpty())
        {
            return "请选择设备";
        }
        if (device.State != DeviceState.Online)
        {
            return "您选择设备不在线...";
        }
        var result = await _environmentService.StopSimulator(device.Id);
        if (result)
        {
            device.State = DeviceState.Offline;
        }
        return null;
    }

    /// <summary>启动 Scrcpy 投屏（转录 OnScrcpyStartRun）。</summary>
    public async Task<string?> ScrcpyStartAsync(string deviceId)
    {
        var device = FindDevice(deviceId);
        if (device == null) return "请选择设备和文件路径";
        if (device.Id.IsNullOrEmpty())
        {
            return "请选择设备和文件路径";
        }
        // 用户指出adb和scrcpy在同一目录下且环境变量Path已设置
        var adb = AdbPath;
        if (!File.Exists(adb))
        {
            return "scrcpy 依赖adb，请确保adb.exe在scrcpy目录下或已正确配置ADB环境变量";
        }
        _ = Task.Run(async () =>
        {
            // 尝试从cmd启动scrcpy（利用环境变量Path）
            string result = string.Empty;
            try
            {
                result = await ProcessHelper.StartExE("scrcpy.exe", $"-s {device.Id}", Path.GetDirectoryName(AdbPath));
            }
            catch (Exception)
            {
                ProcessHelper.ShellRun("scrcpy.exe", $"-s {device.Id}", Environment.CurrentDirectory);
                result = "执行成功";
            }
            AppendLog(result);
        });
        return null;
    }

    /// <summary>重启设备（转录 OnRebootDevice）。</summary>
    public async Task<string?> RebootAsync(string deviceId)
    {
        var device = FindDevice(deviceId);
        if (device == null || device.Id.IsNullOrEmpty())
        {
            return "请选择设备";
        }
        if (device.State != DeviceState.Online)
        {
            return "您选择设备不在线...";
        }

        var (success, result) = await _avdCommandService.ExecuteAdbCommandAsync($"-s {device.Id} reboot");
        AppendLog(success ? "设备正在重启" : $"重启设备失败：{result}");
        return null;
    }

    /// <summary>重启到 Recovery 模式（转录 OnRebootToRecovery；旧版不检查在线状态）。</summary>
    public async Task<string?> RebootToRecoveryAsync(string deviceId)
    {
        var device = FindDevice(deviceId);
        if (device == null || device.Id.IsNullOrEmpty())
        {
            return "请选择设备";
        }
        var (success, result) = await _avdCommandService.ExecuteAdbCommandAsync($"-s {device.Id} reboot recovery");
        AppendLog(success ? "设备正在重启到Recovery模式" : $"重启失败：{result}");
        return null;
    }

    /// <summary>点亮/熄灭屏幕（转录 OnInputKeyguard / OnInputKeyguardOff）。</summary>
    public async Task<string?> InputKeyguardAsync(string deviceId, bool on)
    {
        var device = FindDevice(deviceId);
        if (device == null || device.Id.IsNullOrEmpty())
        {
            return "请选择设备";
        }
        if (on)
        {
            var (success, result) = await _avdCommandService.ExecuteAdbCommandAsync($"-s {device.Id} shell input keyevent KEYCODE_POWER");
            AppendLog(success ? $"设备{device.Id}点亮屏幕成功" : $"设备{device.Id}点亮屏幕失败：{result}");
        }
        else
        {
            var (success, result) = await _avdCommandService.ExecuteAdbCommandAsync($"-s {device.Id} shell input keyevent 26");
            AppendLog(success ? $"设备{device.Id}熄屏成功" : $"设备{device.Id}熄屏失败：{result}");
        }
        return null;
    }

    /// <summary>连接或断开设备（转录 OnConnectDevice，含连接按钮文案切换）。</summary>
    public async Task<string?> ConnectAsync(string deviceId)
    {
        var device = FindDevice(deviceId);
        if (device == null || device.Id.IsNullOrEmpty())
        {
            return "请选择设备";
        }
        if (device.State == DeviceState.Online)
        {
            // 断开设备
            var (success, result) = await _avdCommandService.ExecuteAdbCommandAsync($"disconnect {device.IpAddress}");
            if (success && result.Contains("disconnected"))
            {
                device.State = DeviceState.Offline;
                ConnectButtonText = "连接设备";
                ConnectButtonAppearance = "Primary";
                AppendLog("设备已断开连接");
            }
            else
            {
                AppendLog($"断开设备失败：{result}");
            }
        }
        else
        {
            // 连接设备
            if (device.IpAddress == null || device.IpAddress.ToString().IsNullOrEmpty())
            {
                AppendLog("请输入设备地址");
                return null;
            }

            var (success, result) = await _avdCommandService.ExecuteAdbCommandAsync($"connect {device.IpAddress}");
            if (success && result.Contains("connected"))
            {
                device.State = DeviceState.Online;
                ConnectButtonText = "断开设备";
                ConnectButtonAppearance = "Warning";
                AppendLog("设备连接成功");
            }
            else
            {
                AppendLog($"设备连接失败：{result}");
            }
        }
        await RefreshDevicesAsync();
        return null;
    }

    /// <summary>查看或停止查看日志（转录 ViewLog）。</summary>
    public string? ToggleLog(string deviceId)
    {
        var device = FindDevice(deviceId);
        if (device == null)
        {
            return "您选择设备不在线...";
        }
        if (device.State != DeviceState.Online)
        {
            return "您选择设备不在线...";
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
                AppendLog($"已停止查看{device.Id}日志");
            }
            catch (Exception ex)
            {
                AppendLog($"停止{device.Id}日志失败：{ex.Message}");
            }
        }
        else
        {
            // 开始查看日志
            if (device.Id.IsNullOrEmpty())
            {
                AppendLog("请选择设备");
                return null;
            }

            try
            {
                _ = Task.Run(() =>
                {
                    StringBuilder builder = new StringBuilder();
                    IsOpenLog = device.IsOpenLog = true;
                    PushState();
                    AppendLog($"正在查看{device.Id}日志...");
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
                AppendLog($"启动{device.Id}日志查看失败：{ex.Message}");
            }
        }
        return null;
    }

    /// <summary>获取设备截图（转录 OnCaptureScreen）。Warning 非空 = "友情提示"拦截；Failed = 已记日志的失败。</summary>
    public sealed record CaptureResult(string? Warning, string? Base64, bool Failed);

    public async Task<CaptureResult> CaptureScreenAsync(string deviceId)
    {
        var device = FindDevice(deviceId);
        if (device == null || device.Id.IsNullOrEmpty())
        {
            return new CaptureResult("请选择设备", null, false);
        }
        if (device.State != DeviceState.Online)
        {
            return new CaptureResult("您选择设备不在线...", null, false);
        }

        var tempFile = Path.GetTempFileName();
        var (success, result) = await _avdCommandService.ExecuteAdbCommandAsync($"-s {device.Id} shell screencap -p /sdcard/screen.png");
        if (!success)
        {
            AppendLog($"截图失败：{result}");
            return new CaptureResult(null, null, true);
        }

        await _avdCommandService.ExecuteAdbCommandAsync($"-s {device.Id} pull /sdcard/screen.png {tempFile}");
        await _avdCommandService.ExecuteAdbCommandAsync($"-s {device.Id} shell rm /sdcard/screen.png");

        try
        {
            // 旧 VM 用 BitmapImage 加载显示；新架构回传 base64 由前端 <img> 显示
            var bytes = await File.ReadAllBytesAsync(tempFile);
            return new CaptureResult(null, Convert.ToBase64String(bytes), false);
        }
        catch (Exception ex)
        {
            AppendLog($"加载截图失败：{ex.Message}");
            return new CaptureResult(null, null, true);
        }
        finally
        {
            try { File.Delete(tempFile); } catch { }
        }
    }

    // ------------------------------------------------------------------
    // 命令处理（转录 OnExecuteShell / OnPushFile / OnPullFile）
    // ------------------------------------------------------------------

    public async Task<string?> ExecuteShellAsync(string deviceId, string shellCommand)
    {
        var device = FindDevice(deviceId);
        if (device == null || device.Id.IsNullOrEmpty())
        {
            return "请选择设备";
        }

        if (shellCommand.IsNullOrEmpty())
        {
            return "请选择设备并输入Shell命令";
        }
        if (device.State != DeviceState.Online)
        {
            return "您选择设备不在线...";
        }

        var (success, result) = await _avdCommandService.ExecuteAdbCommandAsync($"-s {device.Id} shell {shellCommand}");
        AppendLog(result);
        return null;
    }

    public async Task<string?> PushFileAsync(string deviceId, string pcFilePath, string phoneFilePath)
    {
        var device = FindDevice(deviceId);
        if (device == null || device.Id.IsNullOrEmpty())
        {
            return "请选择设备";
        }

        if (pcFilePath.IsNullOrEmpty() || phoneFilePath.IsNullOrEmpty())
        {
            return "请选择设备和文件路径";
        }
        if (device.State != DeviceState.Online)
        {
            return "您选择设备不在线...";
        }

        var (success, result) = await _avdCommandService.ExecuteAdbCommandAsync($"-s {device.Id} push \"{pcFilePath}\" \"{phoneFilePath}\"");
        AppendLog(success ? "文件推送成功" : $"文件推送失败：{result}");
        return null;
    }

    public async Task<string?> PullFileAsync(string deviceId, string pcFilePath, string phoneFilePath)
    {
        var device = FindDevice(deviceId);
        if (device == null || device.Id.IsNullOrEmpty())
        {
            return "请选择设备";
        }

        if (pcFilePath.IsNullOrEmpty() || phoneFilePath.IsNullOrEmpty())
        {
            return "请选择设备和文件路径";
        }
        if (device.State != DeviceState.Online)
        {
            return "您选择设备不在线...";
        }

        var (success, result) = await _avdCommandService.ExecuteAdbCommandAsync($"-s {device.Id} pull \"{phoneFilePath}\" \"{pcFilePath}\"");
        AppendLog(success ? "文件拉取成功" : $"文件拉取失败：{result}");
        return null;
    }

    // ------------------------------------------------------------------
    // Apk 操作（转录 OnRefreshApps / OnInstallApk / OnUninstallApk / OnStartApk / OnStopApk / OnClearApkData）
    // ------------------------------------------------------------------

    /// <summary>刷新应用列表（转录 OnRefreshApps）。Warning 非空 = "友情提示"拦截。</summary>
    public sealed record RefreshAppsResult(string? Warning, List<object>? Apps);

    public async Task<RefreshAppsResult> RefreshAppsAsync(string deviceId, bool showSystemApps)
    {
        var device = FindDevice(deviceId);
        if (device == null || device.Id.IsNullOrEmpty())
        {
            return new RefreshAppsResult("请选择设备", null);
        }
        if (device.State != DeviceState.Online)
        {
            return new RefreshAppsResult("您选择设备不在线...", null);
        }
        AppendLog("正在刷新应用列表...");
        InstalledApps.Clear();
        ShowSystemApps = showSystemApps;
        var buffer = new ObservableCollection<ApkInfo>();
        await _apkService.GetInstalledApps(buffer, device?.Id ?? "", showSystemApps, CancellationToken.None);
        InstalledApps.AddRange(buffer);
        AppendLog("刷新应用列表完成...");
        return new RefreshAppsResult(null, InstalledApps.Select(ToApkJson).ToList());
    }

    /// <summary>安装 APK（转录 OnInstallApk；旧版先 kill-server）。</summary>
    public async Task<string?> InstallApkAsync(string deviceId, string apkFile, bool isReinstall)
    {
        var device = FindDevice(deviceId);
        // 旧 VM 用对象扩展 IsNullOrEmpty 判 SelectedDevice，等效于判空
        if (device == null || apkFile.IsNullOrEmpty())
        {
            return "请选择设备和APK文件...";
        }
        if (device.State != DeviceState.Online)
        {
            return "您选择设备不在线...";
        }
        AppendLog($"开始安装{Path.GetFileName(apkFile)}...");
        try
        {
            await _avdCommandService.ExecuteAdbCommandAsync("kill-server");
            var (output, error) = await _apkService.InstallApk(device.Id, apkFile, isReinstall);
            AppendLog(output ? "APK安装成功" : $"APK安装失败：{error}");
            if (output)
            {
                // 旧 VM 成功后回调 OnRefreshApps()（用 VM 的 ShowSystemApps 重列）
                await RefreshAppsAsync(deviceId, ShowSystemApps);
            }
        }
        catch
        {
            // 旧 VM 吞掉异常，忠实保留
        }
        return null;
    }

    /// <summary>卸载应用（转录 OnUninstallApk，含旧版"卸载日志打 APK 文件名"的怪癖）。</summary>
    public async Task<string?> UninstallApkAsync(string deviceId, string apkFileNameForLog, string packageName)
    {
        var device = FindDevice(deviceId);
        if (device == null) return null;
        AppendLog($"开始卸载{Path.GetFileName(apkFileNameForLog)}...");
        var (output, error) = await _apkService.UninstallApp(device.Id, packageName);
        AppendLog(output ? "APK卸载成功" : $"APK卸载失败：{error}");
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

    public async Task StartAppAsync(string deviceId, string packageName)
    {
        var device = FindDevice(deviceId);
        if (device == null) return;
        await _apkService.StartApp(device.Id, packageName);
    }

    public async Task StopAppAsync(string deviceId, string packageName)
    {
        var device = FindDevice(deviceId);
        if (device == null) return;
        await _apkService.StopApp(device.Id, packageName);
    }

    public async Task ClearAppDataAsync(string deviceId, string packageName)
    {
        var device = FindDevice(deviceId);
        if (device == null) return;
        await _apkService.ClearAppData(device.Id, packageName);
    }

    // ------------------------------------------------------------------
    // ADB 服务（转录 OnGetAdbVersion / StartServer / KillServer）
    // ------------------------------------------------------------------

    public async Task GetAdbVersionAsync()
    {
        var (success, result) = await _avdCommandService.ExecuteAdbCommandAsync("version");
        AppendLog(success ? result.Trim() : $"获取版本信息失败：{result}");
    }

    public async Task StartServerAsync()
    {
        var (success, result) = await _avdCommandService.ExecuteAdbCommandAsync("start-server");
        AppendLog(success ? "ADB服务已启动" : $"启动ADB服务失败：{result}");
        await RefreshDevicesAsync();
    }

    public async Task KillServerAsync()
    {
        var (success, result) = await _avdCommandService.ExecuteAdbCommandAsync("kill-server");
        AppendLog(success ? "ADB服务已关闭" : $"关闭ADB服务失败：{result}");
    }
}
