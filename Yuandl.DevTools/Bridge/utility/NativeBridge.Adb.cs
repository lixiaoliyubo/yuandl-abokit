using Yuandl.DevTools.Services.Adb;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// ADB 工具（AdbToolPage → 工具组）桥接 —— <c>adb</c> 域。
/// </summary>
/// <remarks>
/// <para>
/// 业务编排全部在 <see cref="AdbSession"/>（转录旧 AdbToolPageViewModel）；
/// 桥接层只做参数反序列化、"友情提示"类拦截 → <c>AdbWarning</c> 失败码（前端弹 warning）
/// 与结果包装。日志经 <c>adb.output</c>（整段日志条目）、logcat 经 <c>adb.logcat</c>、
/// 按钮态经 <c>adb.state</c> 推送。
/// </para>
/// <para>
/// 注意 ADB 命令本身可能很慢（安装 APK / 拉取文件 / 安装环境），对应桥接方法给足超时；
/// 文件选择对话框在前端完成，宿主只接收路径。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    private static AdbSession? _adbSession;
    private static readonly object AdbSessionGate = new();

    private AdbSession GetOrCreateAdbSession()
    {
        lock (AdbSessionGate)
        {
            if (_adbSession is null)
            {
                var session = new AdbSession();
                session.StateChanged += OnAdbStateChanged;
                session.OutputChanged += OnAdbOutputChanged;
                session.LogcatChanged += OnAdbLogcatChanged;
                _adbSession = session;
            }

            return _adbSession;
        }
    }

    private void OnAdbStateChanged(AdbStateSnapshot snapshot)
    {
        // 快照字段 + 全量设备（设备状态可能被宿主侧动作就地改写）
        var session = _adbSession;
        _eventHub.Publish(HostMessageNames.AdbState, session?.StateJson() ?? (object)snapshot);
    }

    private void OnAdbOutputChanged(IReadOnlyList<AdbLogEntry> entries) =>
        _eventHub.Publish(HostMessageNames.AdbOutput, new { entries });

    private void OnAdbLogcatChanged(string content) =>
        _eventHub.Publish(HostMessageNames.AdbLogcat, new { content });

    /// <summary>
    /// 「友情提示」类拦截 → 统一失败码（前端按 <c>AdbWarning</c> 弹 warning）。
    /// </summary>
    /// <param name="warningId">
    /// 稳定标识（见 <see cref="AdbWarnings"/>），**不是文案**。
    /// </param>
    /// <remarks>
    /// 🔴 拼出 <c>pages.adb.warn.&lt;id&gt;</c> 交给前端渲染：
    /// 宿主只说"发生了什么"，用哪种语言说由前端决定。
    /// <c>message</c> 只带标识本身，作为「前端缺词条」时的兜底与日志线索。
    /// </remarks>
    private static string Warn(string warningId) =>
        BridgeResult.FailJson("AdbWarning", warningId, "pages.adb.warn." + warningId);

    /// <summary>
    /// 页面初始快照（状态 + 设备 + 已装应用 + 输出日志 + logcat）。构造时即定位 ADB 路径并开始预热。
    /// </summary>
    public Task<string> AdbGetSnapshot() => Task.FromResult(BridgeResult.OkJson(GetOrCreateAdbSession().SnapshotJson()));

    /// <summary>
    /// 刷新设备列表（慢，adb devices + 逐设备详情）。
    /// </summary>
    public async Task<string> AdbRefreshDevices()
    {
        try
        {
            var devices = await GetOrCreateAdbSession().RefreshDevicesAsync();
            return BridgeResult.OkJson(new { devices });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("AdbActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 检查环境（Java/PlatformTools/Emulator/镜像/AVD 目录/模拟器）。
    /// </summary>
    public async Task<string> AdbCheckEnvironment()
    {
        try
        {
            var result = await GetOrCreateAdbSession().CheckEnvironmentAsync();
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("AdbActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 安装环境开关：首次启动安装（installing），再次点击取消（canceled）。进度经 adb.output 推送。
    /// </summary>
    public async Task<string> AdbInstallEnvironment()
    {
        try
        {
            var result = await GetOrCreateAdbSession().InstallEnvironmentAsync();
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("AdbActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 启动设备（模拟器）。参数：<c>{ deviceId, isTablet }</c>（平板启动 = 页面级复选框）。
    /// </summary>
    public async Task<string> AdbStartDevice(string optionsJson)
    {
        AdbDeviceOptions? options = BridgeJson.Deserialize<AdbDeviceOptions>(optionsJson);
        var session = GetOrCreateAdbSession();
        try
        {
            var device = await session.StartDeviceAsync(options?.DeviceId ?? string.Empty, options?.IsTablet ?? false);
            if (device is null)
            {
                // 旧提示逐字："没有启动成功" —— 文案在前端 `${pages.adb.warn.startFailed}`
                return Warn(AdbWarnings.StartFailed);
            }
            return BridgeResult.OkJson(new { device = session.ToDeviceJson(device) });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("AdbActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 停止设备。参数：<c>{ deviceId }</c>。
    /// </summary>
    public async Task<string> AdbStopDevice(string optionsJson)
    {
        string? deviceId = BridgeJson.Deserialize<AdbDeviceOptions>(optionsJson)?.DeviceId;
        try
        {
            string? warning = await GetOrCreateAdbSession().StopDeviceAsync(deviceId ?? string.Empty);
            return warning is null ? BridgeResult.OkJson() : Warn(warning);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("AdbActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 启动 Scrcpy 投屏。参数：<c>{ deviceId }</c>。
    /// </summary>
    public async Task<string> AdbScrcpy(string optionsJson)
    {
        string? deviceId = BridgeJson.Deserialize<AdbDeviceOptions>(optionsJson)?.DeviceId;
        try
        {
            string? warning = await GetOrCreateAdbSession().ScrcpyStartAsync(deviceId ?? string.Empty);
            return warning is null ? BridgeResult.OkJson() : Warn(warning);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("AdbActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 重启设备。参数：<c>{ deviceId }</c>。
    /// </summary>
    public async Task<string> AdbReboot(string optionsJson)
    {
        string? deviceId = BridgeJson.Deserialize<AdbDeviceOptions>(optionsJson)?.DeviceId;
        try
        {
            string? warning = await GetOrCreateAdbSession().RebootAsync(deviceId ?? string.Empty);
            return warning is null ? BridgeResult.OkJson() : Warn(warning);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("AdbActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 重启到 Recovery 模式（不检查在线状态）。参数：<c>{ deviceId }</c>。
    /// </summary>
    public async Task<string> AdbRebootRecovery(string optionsJson)
    {
        string? deviceId = BridgeJson.Deserialize<AdbDeviceOptions>(optionsJson)?.DeviceId;
        try
        {
            string? warning = await GetOrCreateAdbSession().RebootToRecoveryAsync(deviceId ?? string.Empty);
            return warning is null ? BridgeResult.OkJson() : Warn(warning);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("AdbActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 点亮/熄灭屏幕。参数：<c>{ deviceId, on }</c>（on=true KEYCODE_POWER / on=false keyevent 26）。
    /// </summary>
    public async Task<string> AdbInputKeyguard(string optionsJson)
    {
        AdbDeviceOptions? options = BridgeJson.Deserialize<AdbDeviceOptions>(optionsJson);
        try
        {
            string? warning = await GetOrCreateAdbSession().InputKeyguardAsync(options?.DeviceId ?? string.Empty, options?.On ?? true);
            return warning is null ? BridgeResult.OkJson() : Warn(warning);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("AdbActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 连接或断开设备（按当前状态翻转；完成后自动刷新设备列表）。参数：<c>{ deviceId }</c>。
    /// </summary>
    public async Task<string> AdbConnect(string optionsJson)
    {
        string? deviceId = BridgeJson.Deserialize<AdbDeviceOptions>(optionsJson)?.DeviceId;
        try
        {
            string? warning = await GetOrCreateAdbSession().ConnectAsync(deviceId ?? string.Empty);
            return warning is null ? BridgeResult.OkJson() : Warn(warning);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("AdbActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 查看/停止查看日志（开关式；内容经 adb.logcat 推送）。参数：<c>{ deviceId }</c>。
    /// </summary>
    public async Task<string> AdbToggleLog(string optionsJson)
    {
        string? deviceId = BridgeJson.Deserialize<AdbDeviceOptions>(optionsJson)?.DeviceId;
        try
        {
            string? warning = GetOrCreateAdbSession().ToggleLog(deviceId ?? string.Empty);
            return await Task.FromResult(warning is null ? BridgeResult.OkJson() : Warn(warning));
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("AdbActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 截取设备屏幕。参数：<c>{ deviceId }</c>；成功返回 <c>{ base64 }</c>。
    /// </summary>
    public async Task<string> AdbCaptureScreen(string optionsJson)
    {
        string? deviceId = BridgeJson.Deserialize<AdbDeviceOptions>(optionsJson)?.DeviceId;
        try
        {
            AdbSession.CaptureResult result = await GetOrCreateAdbSession().CaptureScreenAsync(deviceId ?? string.Empty);
            if (result.Warning is not null) return Warn(result.Warning);
            if (result.Failed) return BridgeResult.FailJson("CaptureFailed", string.Empty, "pages.host.errors.CaptureFailed");
            return BridgeResult.OkJson(new { base64 = result.Base64 });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("AdbActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 执行 Shell 命令。参数：<c>{ deviceId, command }</c>。
    /// </summary>
    public async Task<string> AdbExecuteShell(string optionsJson)
    {
        AdbShellOptions? options = BridgeJson.Deserialize<AdbShellOptions>(optionsJson);
        try
        {
            string? warning = await GetOrCreateAdbSession().ExecuteShellAsync(options?.DeviceId ?? string.Empty, options?.Command ?? string.Empty);
            return warning is null ? BridgeResult.OkJson() : Warn(warning);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("AdbActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 推送文件到设备。参数：<c>{ deviceId, pcPath, phonePath }</c>。
    /// </summary>
    public async Task<string> AdbPush(string optionsJson)
    {
        AdbTransferOptions? options = BridgeJson.Deserialize<AdbTransferOptions>(optionsJson);
        try
        {
            string? warning = await GetOrCreateAdbSession().PushFileAsync(options?.DeviceId ?? string.Empty, options?.PcPath ?? string.Empty, options?.PhonePath ?? string.Empty);
            return warning is null ? BridgeResult.OkJson() : Warn(warning);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("AdbActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 从设备拉取文件。参数：<c>{ deviceId, pcPath, phonePath }</c>。
    /// </summary>
    public async Task<string> AdbPull(string optionsJson)
    {
        AdbTransferOptions? options = BridgeJson.Deserialize<AdbTransferOptions>(optionsJson);
        try
        {
            string? warning = await GetOrCreateAdbSession().PullFileAsync(options?.DeviceId ?? string.Empty, options?.PcPath ?? string.Empty, options?.PhonePath ?? string.Empty);
            return warning is null ? BridgeResult.OkJson() : Warn(warning);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("AdbActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 刷新应用列表（逐包 aapt 解析，很慢）。参数：<c>{ deviceId, showSystemApps }</c>。
    /// </summary>
    public async Task<string> AdbRefreshApps(string optionsJson)
    {
        AdbAppsOptions? options = BridgeJson.Deserialize<AdbAppsOptions>(optionsJson);
        try
        {
            AdbSession.RefreshAppsResult result = await GetOrCreateAdbSession().RefreshAppsAsync(options?.DeviceId ?? string.Empty, options?.ShowSystemApps ?? false);
            if (result.Warning is not null) return Warn(result.Warning);
            return BridgeResult.OkJson(new { apps = result.Apps });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("AdbActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 安装 APK（先 kill-server）。参数：<c>{ deviceId, apkPath, reinstall }</c>。
    /// </summary>
    public async Task<string> AdbInstallApk(string optionsJson)
    {
        AdbInstallApkOptions? options = BridgeJson.Deserialize<AdbInstallApkOptions>(optionsJson);
        try
        {
            string? warning = await GetOrCreateAdbSession().InstallApkAsync(options?.DeviceId ?? string.Empty, options?.ApkPath ?? string.Empty, options?.Reinstall ?? false);
            return warning is null ? BridgeResult.OkJson() : Warn(warning);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("AdbActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 卸载应用。参数：<c>{ deviceId, packageName, apkFileNameForLog }</c>。
    /// </summary>
    public async Task<string> AdbUninstallApk(string optionsJson)
    {
        AdbUninstallOptions? options = BridgeJson.Deserialize<AdbUninstallOptions>(optionsJson);
        try
        {
            string? warning = await GetOrCreateAdbSession().UninstallApkAsync(options?.DeviceId ?? string.Empty, options?.ApkFileNameForLog ?? string.Empty, options?.PackageName ?? string.Empty);
            return warning is null ? BridgeResult.OkJson() : Warn(warning);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("AdbActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 应用操作：start / stop / clear。参数：<c>{ deviceId, packageName, action }</c>。
    /// </summary>
    public async Task<string> AdbAppAction(string optionsJson)
    {
        AdbAppActionOptions? options = BridgeJson.Deserialize<AdbAppActionOptions>(optionsJson);
        var session = GetOrCreateAdbSession();
        try
        {
            switch (options?.Action)
            {
                case "start":
                    await session.StartAppAsync(options.DeviceId, options.PackageName);
                    break;
                case "stop":
                    await session.StopAppAsync(options.DeviceId, options.PackageName);
                    break;
                case "clear":
                    await session.ClearAppDataAsync(options.DeviceId, options.PackageName);
                    break;
                default:
                    return BridgeResult.FailJson("InvalidOptions", string.Empty, "pages.adb.errors.unknownAction");
            }
            return BridgeResult.OkJson();
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("AdbActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 获取 ADB 版本信息（结果进输出日志）。
    /// </summary>
    public async Task<string> AdbGetVersion()
    {
        try
        {
            await GetOrCreateAdbSession().GetAdbVersionAsync();
            return BridgeResult.OkJson();
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("AdbActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 启动 ADB 服务（完成后自动刷新设备列表）。
    /// </summary>
    public async Task<string> AdbStartServer()
    {
        try
        {
            await GetOrCreateAdbSession().StartServerAsync();
            return BridgeResult.OkJson();
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("AdbActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 关闭 ADB 服务。
    /// </summary>
    public async Task<string> AdbKillServer()
    {
        try
        {
            await GetOrCreateAdbSession().KillServerAsync();
            return BridgeResult.OkJson();
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("AdbActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }
}

/// <summary>
/// 设备类操作的公共参数。
/// </summary>
internal sealed class AdbDeviceOptions
{
    public string DeviceId { get; set; } = string.Empty;
    public bool On { get; set; } = true;
    /// <summary>
    /// 平板启动（仅 AdbStartDevice 使用；旧 VM 的页面级 IsTablet 复选框）。
    /// </summary>
    public bool IsTablet { get; set; }
}

/// <summary>
/// <see cref="NativeBridge.AdbExecuteShell"/> 的参数。
/// </summary>
internal sealed class AdbShellOptions
{
    public string DeviceId { get; set; } = string.Empty;
    public string Command { get; set; } = string.Empty;
}

/// <summary>
/// <see cref="NativeBridge.AdbPush"/> / <see cref="NativeBridge.AdbPull"/> 的参数。
/// </summary>
internal sealed class AdbTransferOptions
{
    public string DeviceId { get; set; } = string.Empty;
    public string PcPath { get; set; } = string.Empty;
    public string PhonePath { get; set; } = string.Empty;
}

/// <summary>
/// <see cref="NativeBridge.AdbRefreshApps"/> 的参数。
/// </summary>
internal sealed class AdbAppsOptions
{
    public string DeviceId { get; set; } = string.Empty;
    public bool ShowSystemApps { get; set; }
}

/// <summary>
/// <see cref="NativeBridge.AdbInstallApk"/> 的参数。
/// </summary>
internal sealed class AdbInstallApkOptions
{
    public string DeviceId { get; set; } = string.Empty;
    public string ApkPath { get; set; } = string.Empty;
    public bool Reinstall { get; set; }
}

/// <summary>
/// <see cref="NativeBridge.AdbUninstallApk"/> 的参数。
/// </summary>
internal sealed class AdbUninstallOptions
{
    public string DeviceId { get; set; } = string.Empty;
    public string PackageName { get; set; } = string.Empty;
    /// <summary>
    /// 前端回传所选 APK 路径文件名，用作卸载日志。
    /// </summary>
    public string ApkFileNameForLog { get; set; } = string.Empty;
}

/// <summary>
/// <see cref="NativeBridge.AdbAppAction"/> 的参数。
/// </summary>
internal sealed class AdbAppActionOptions
{
    public string DeviceId { get; set; } = string.Empty;
    public string PackageName { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
}
