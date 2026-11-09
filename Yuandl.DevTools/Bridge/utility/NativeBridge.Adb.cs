// 【宿主桥接】Yuandl.DevTools/Bridge/utility/NativeBridge.Adb.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using Yuandl.Services.Adb;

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
    /// <summary>
    /// 进程内共享的 ADB 会话，首次使用时惰性创建。
    /// </summary>
    private static AdbSession? _adbSession;

    /// <summary>
    /// 保护 <see cref="_adbSession"/> 创建过程的互斥锁。
    /// </summary>
    private static readonly object AdbSessionGate = new();

    /// <summary>
    /// 获取共享的 <see cref="AdbSession"/>，不存在时创建并挂接状态、输出、logcat 三类事件。
    /// </summary>
    /// <returns>已挂接事件推送的会话实例。</returns>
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
                session.AppsChanged += OnAdbAppsChanged;
                _adbSession = session;
            }

            return _adbSession;
        }
    }

    /// <summary>
    /// 会话状态变化回调，向 <c>adb.state</c> 推送最新快照。
    /// </summary>
    /// <param name="snapshot">变化后的状态快照（会话未就绪时直接下发）。</param>
    private void OnAdbStateChanged(AdbStateSnapshot snapshot)
    {
        // 快照字段 + 全量设备（设备状态可能被宿主侧动作就地改写）
        var session = _adbSession;
        _eventHub.Publish(HostMessageNames.AdbState, session?.StateJson() ?? (object)snapshot);
    }

    /// <summary>
    /// 输出日志变化回调，向 <c>adb.output</c> 推送新增条目。
    /// </summary>
    /// <param name="entries">本轮产生的日志条目集合。</param>
    private void OnAdbOutputChanged(IReadOnlyList<AdbLogEntry> entries) =>
        _eventHub.Publish(HostMessageNames.AdbOutput, new { entries });

    /// <summary>
    /// logcat 内容变化回调，向 <c>adb.logcat</c> 推送最新全文。
    /// </summary>
    /// <param name="content">最新的 logcat 全量文本。</param>
    private void OnAdbLogcatChanged(string content) =>
        _eventHub.Publish(HostMessageNames.AdbLogcat, new { content });

    /// <summary>
    /// 应用信息补全回调，向 <c>adb.apps</c> 推送最新应用列表。
    /// </summary>
    /// <param name="apps">最新的全量应用列表（已序列化为桥接 JSON 对象）。</param>
    private void OnAdbAppsChanged(IReadOnlyList<object> apps) =>
        _eventHub.Publish(HostMessageNames.AdbApps, new { apps });

    /// <summary>
    /// 「友情提示」类拦截 → 统一失败码（前端按 <c>AdbWarning</c> 弹 warning）。
    /// </summary>
    /// <param name="warningId">稳定标识（见 <see cref="AdbWarnings"/>），**不是文案**。</param>
    /// <returns>失败码为 <c>AdbWarning</c> 的结果 JSON，供前端弹出 warning。</returns>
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
    /// <returns>含状态、设备、已装应用、输出日志与 logcat 的 JSON 快照。</returns>
    public Task<string> AdbGetSnapshot() => Task.FromResult(BridgeResult.OkJson(GetOrCreateAdbSession().SnapshotJson()));

    /// <summary>
    /// 刷新设备列表（慢，adb devices + 逐设备详情）。
    /// </summary>
    /// <returns>桥接结果 JSON，成功时含最新设备列表 <c>devices</c>。</returns>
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
    /// <returns>桥接结果 JSON，成功时含各项环境检查结论。</returns>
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
    /// <returns>桥接结果 JSON，成功时含本次安装或取消的状态。</returns>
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
    /// <param name="optionsJson">前端传入的选项 JSON：<c>{ deviceId, isTablet }</c>。</param>
    /// <returns>成功时返回 <c>{ device }</c>；启动失败返回 <c>AdbWarning</c> 失败码。</returns>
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
    /// <param name="optionsJson">前端传入的选项 JSON：<c>{ deviceId }</c>。</param>
    /// <returns>桥接结果 JSON；需要提示时返回 <c>AdbWarning</c> 失败码。</returns>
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
    /// <param name="optionsJson">前端传入的选项 JSON：<c>{ deviceId }</c>。</param>
    /// <returns>桥接结果 JSON；需要提示时返回 <c>AdbWarning</c> 失败码。</returns>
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
    /// <param name="optionsJson">前端传入的选项 JSON：<c>{ deviceId }</c>。</param>
    /// <returns>桥接结果 JSON；需要提示时返回 <c>AdbWarning</c> 失败码。</returns>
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
    /// <param name="optionsJson">前端传入的选项 JSON：<c>{ deviceId }</c>。</param>
    /// <returns>桥接结果 JSON；需要提示时返回 <c>AdbWarning</c> 失败码。</returns>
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
    /// <param name="optionsJson">前端传入的选项 JSON：<c>{ deviceId, on }</c>。</param>
    /// <returns>桥接结果 JSON；需要提示时返回 <c>AdbWarning</c> 失败码。</returns>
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
    /// <param name="optionsJson">前端传入的选项 JSON：<c>{ deviceId }</c>。</param>
    /// <returns>桥接结果 JSON；需要提示时返回 <c>AdbWarning</c> 失败码。</returns>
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
    /// <param name="optionsJson">前端传入的选项 JSON：<c>{ deviceId }</c>。</param>
    /// <returns>桥接结果 JSON；需要提示时返回 <c>AdbWarning</c> 失败码。</returns>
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
    /// <param name="optionsJson">前端传入的选项 JSON：<c>{ deviceId }</c>。</param>
    /// <returns>成功时返回 <c>{ base64 }</c>（PNG 的 Base64 文本）；失败返回错误码。</returns>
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
    /// <param name="optionsJson">前端传入的选项 JSON：<c>{ deviceId, command }</c>。</param>
    /// <returns>桥接结果 JSON；需要提示时返回 <c>AdbWarning</c> 失败码。</returns>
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
    /// <param name="optionsJson">前端传入的选项 JSON：<c>{ deviceId, pcPath, phonePath }</c>。</param>
    /// <returns>桥接结果 JSON；需要提示时返回 <c>AdbWarning</c> 失败码。</returns>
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
    /// <param name="optionsJson">前端传入的选项 JSON：<c>{ deviceId, pcPath, phonePath }</c>。</param>
    /// <returns>桥接结果 JSON；需要提示时返回 <c>AdbWarning</c> 失败码。</returns>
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
    /// <param name="optionsJson">前端传入的选项 JSON：<c>{ deviceId, showSystemApps }</c>。</param>
    /// <returns>成功时返回 <c>{ apps }</c>；需要提示时返回 <c>AdbWarning</c> 失败码。</returns>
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
    /// <param name="optionsJson">前端传入的选项 JSON：<c>{ deviceId, apkPath, reinstall }</c>。</param>
    /// <returns>桥接结果 JSON；需要提示时返回 <c>AdbWarning</c> 失败码。</returns>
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
    /// <param name="optionsJson">前端传入的选项 JSON：<c>{ deviceId, packageName, apkFileNameForLog }</c>。</param>
    /// <returns>桥接结果 JSON；需要提示时返回 <c>AdbWarning</c> 失败码。</returns>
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
    /// <param name="optionsJson">前端传入的选项 JSON：<c>{ deviceId, packageName, action }</c>。</param>
    /// <returns>成功为 <c>ok</c>；未知动作返回 <c>InvalidOptions</c> 错误码。</returns>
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
    /// <returns>桥接结果 JSON；版本信息本身通过 <c>adb.output</c> 推送。</returns>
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
    /// <returns>桥接结果 JSON；设备列表刷新结果通过 <c>adb.state</c> 推送。</returns>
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
    /// <returns>桥接结果 JSON；失败时携带错误码与提示词条键。</returns>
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

    /// <summary>
    /// 发送单个系统按键。参数：<c>{ deviceId, keyCode }</c>。
    /// </summary>
    /// <param name="optionsJson">前端传入的选项 JSON：<c>{ deviceId, keyCode }</c>。</param>
    /// <returns>桥接结果 JSON；需要提示时返回 <c>AdbWarning</c> 失败码。</returns>
    public async Task<string> AdbInputKey(string optionsJson)
    {
        AdbInputKeyOptions? options = BridgeJson.Deserialize<AdbInputKeyOptions>(optionsJson);
        try
        {
            string? warning = await GetOrCreateAdbSession().InputKeyAsync(options?.DeviceId ?? string.Empty, options?.KeyCode ?? string.Empty);
            return warning is null ? BridgeResult.OkJson() : Warn(warning);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("AdbActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 开始录屏。参数：<c>{ deviceId, timeLimitSeconds }</c>。
    /// </summary>
    /// <param name="optionsJson">前端传入的选项 JSON：<c>{ deviceId, timeLimitSeconds }</c>。</param>
    /// <returns>桥接结果 JSON；需要提示时返回 <c>AdbWarning</c> 失败码。</returns>
    public async Task<string> AdbStartScreenRecord(string optionsJson)
    {
        AdbScreenRecordStartOptions? options = BridgeJson.Deserialize<AdbScreenRecordStartOptions>(optionsJson);
        try
        {
            string? warning = await GetOrCreateAdbSession().StartScreenRecordAsync(options?.DeviceId ?? string.Empty, options?.TimeLimitSeconds ?? 180);
            return warning is null ? BridgeResult.OkJson() : Warn(warning);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("AdbActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 停止录屏并拉取到电脑。参数：<c>{ deviceId, savePath }</c>。
    /// </summary>
    /// <param name="optionsJson">前端传入的选项 JSON：<c>{ deviceId, savePath }</c>。</param>
    /// <returns>成功时返回 <c>{ savedPath }</c>；需要提示时返回 <c>AdbWarning</c> 失败码。</returns>
    public async Task<string> AdbStopScreenRecord(string optionsJson)
    {
        AdbScreenRecordStopOptions? options = BridgeJson.Deserialize<AdbScreenRecordStopOptions>(optionsJson);
        try
        {
            AdbSession.ScreenRecordResult result = await GetOrCreateAdbSession().StopScreenRecordAsync(options?.DeviceId ?? string.Empty, options?.SavePath ?? string.Empty);
            if (result.Warning is not null)
            {
                return Warn(result.Warning);
            }
            return BridgeResult.OkJson(new { savedPath = result.SavedPath });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("AdbActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 列出设备目录。参数：<c>{ deviceId, path }</c>。
    /// </summary>
    /// <param name="optionsJson">前端传入的选项 JSON：<c>{ deviceId, path }</c>。</param>
    /// <returns>成功时返回 <c>{ path, entries }</c>；失败时为错误码。</returns>
    public async Task<string> AdbListFiles(string optionsJson)
    {
        AdbPathOptions? options = BridgeJson.Deserialize<AdbPathOptions>(optionsJson);
        try
        {
            var path = string.IsNullOrWhiteSpace(options?.Path) ? "/sdcard" : options!.Path;
            var entries = await GetOrCreateAdbSession().ListDeviceDirectoryAsync(options?.DeviceId ?? string.Empty, path);
            return BridgeResult.OkJson(new { path, entries });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("AdbActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 在设备上新建目录。参数：<c>{ deviceId, path }</c>。
    /// </summary>
    /// <param name="optionsJson">前端传入的选项 JSON：<c>{ deviceId, path }</c>。</param>
    /// <returns>桥接结果 JSON；需要提示时返回 <c>AdbWarning</c> 失败码。</returns>
    public async Task<string> AdbCreateFolder(string optionsJson)
    {
        AdbPathOptions? options = BridgeJson.Deserialize<AdbPathOptions>(optionsJson);
        try
        {
            string? warning = await GetOrCreateAdbSession().CreateDeviceDirectoryAsync(options?.DeviceId ?? string.Empty, options?.Path ?? string.Empty);
            return warning is null ? BridgeResult.OkJson() : Warn(warning);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("AdbActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 删除设备上的文件或目录。参数：<c>{ deviceId, path }</c>。
    /// </summary>
    /// <param name="optionsJson">前端传入的选项 JSON：<c>{ deviceId, path }</c>。</param>
    /// <returns>桥接结果 JSON；需要提示时返回 <c>AdbWarning</c> 失败码。</returns>
    public async Task<string> AdbDeletePath(string optionsJson)
    {
        AdbPathOptions? options = BridgeJson.Deserialize<AdbPathOptions>(optionsJson);
        try
        {
            string? warning = await GetOrCreateAdbSession().DeleteDevicePathAsync(options?.DeviceId ?? string.Empty, options?.Path ?? string.Empty);
            return warning is null ? BridgeResult.OkJson() : Warn(warning);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("AdbActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 重命名设备上的文件或目录。参数：<c>{ deviceId, path, newPath }</c>。
    /// </summary>
    /// <param name="optionsJson">前端传入的选项 JSON：<c>{ deviceId, path, newPath }</c>。</param>
    /// <returns>桥接结果 JSON；需要提示时返回 <c>AdbWarning</c> 失败码。</returns>
    public async Task<string> AdbRenamePath(string optionsJson)
    {
        AdbRenamePathOptions? options = BridgeJson.Deserialize<AdbRenamePathOptions>(optionsJson);
        try
        {
            string? warning = await GetOrCreateAdbSession().RenameDevicePathAsync(options?.DeviceId ?? string.Empty, options?.Path ?? string.Empty, options?.NewPath ?? string.Empty);
            return warning is null ? BridgeResult.OkJson() : Warn(warning);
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
    /// <summary>
    /// 设备序列号（<c>adb devices</c> 输出的首列）。
    /// </summary>
    public string DeviceId { get; set; } = string.Empty;
    /// <summary>
    /// 亮屏开关：<c>true</c> 点亮，<c>false</c> 熄灭。
    /// </summary>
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
    /// <summary>
    /// 设备序列号。
    /// </summary>
    public string DeviceId { get; set; } = string.Empty;
    /// <summary>
    /// 要执行的 adb shell 命令文本（不含 <c>adb shell</c> 前缀）。
    /// </summary>
    public string Command { get; set; } = string.Empty;
}

/// <summary>
/// <see cref="NativeBridge.AdbPush"/> / <see cref="NativeBridge.AdbPull"/> 的参数。
/// </summary>
internal sealed class AdbTransferOptions
{
    /// <summary>
    /// 设备序列号。
    /// </summary>
    public string DeviceId { get; set; } = string.Empty;
    /// <summary>
    /// 电脑侧文件的绝对路径（推送时的源、拉取时的目标）。
    /// </summary>
    public string PcPath { get; set; } = string.Empty;
    /// <summary>
    /// 手机侧文件的绝对路径（推送时的目标、拉取时的源）。
    /// </summary>
    public string PhonePath { get; set; } = string.Empty;
}

/// <summary>
/// <see cref="NativeBridge.AdbRefreshApps"/> 的参数。
/// </summary>
internal sealed class AdbAppsOptions
{
    /// <summary>
    /// 设备序列号。
    /// </summary>
    public string DeviceId { get; set; } = string.Empty;
    /// <summary>
    /// 是否包含系统内置应用（<c>true</c> 时不过滤系统包）。
    /// </summary>
    public bool ShowSystemApps { get; set; }
}

/// <summary>
/// <see cref="NativeBridge.AdbInstallApk"/> 的参数。
/// </summary>
internal sealed class AdbInstallApkOptions
{
    /// <summary>
    /// 设备序列号。
    /// </summary>
    public string DeviceId { get; set; } = string.Empty;
    /// <summary>
    /// 待安装 APK 的电脑侧绝对路径。
    /// </summary>
    public string ApkPath { get; set; } = string.Empty;
    /// <summary>
    /// 是否以 <c>-r</c> 覆盖安装（保留数据）。
    /// </summary>
    public bool Reinstall { get; set; }
}

/// <summary>
/// <see cref="NativeBridge.AdbUninstallApk"/> 的参数。
/// </summary>
internal sealed class AdbUninstallOptions
{
    /// <summary>
    /// 设备序列号。
    /// </summary>
    public string DeviceId { get; set; } = string.Empty;
    /// <summary>
    /// 要卸载的应用包名（如 <c>com.example.app</c>）。
    /// </summary>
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
    /// <summary>
    /// 设备序列号。
    /// </summary>
    public string DeviceId { get; set; } = string.Empty;
    /// <summary>
    /// 目标应用包名。
    /// </summary>
    public string PackageName { get; set; } = string.Empty;
    /// <summary>
    /// 操作类型：<c>start</c> 启动、<c>stop</c> 停止、<c>clear</c> 清除数据。
    /// </summary>
    public string Action { get; set; } = string.Empty;
}

/// <summary>
/// <see cref="NativeBridge.AdbInputKey"/> 的参数。
/// </summary>
internal sealed class AdbInputKeyOptions
{
    /// <summary>
    /// 设备序列号。
    /// </summary>
    public string DeviceId { get; set; } = string.Empty;
    /// <summary>
    /// Android keyevent 名称或数字（如 <c>KEYCODE_BACK</c> / <c>4</c>）。
    /// </summary>
    public string KeyCode { get; set; } = string.Empty;
}

/// <summary>
/// <see cref="NativeBridge.AdbStartScreenRecord"/> 的参数。
/// </summary>
internal sealed class AdbScreenRecordStartOptions
{
    /// <summary>
    /// 设备序列号。
    /// </summary>
    public string DeviceId { get; set; } = string.Empty;
    /// <summary>
    /// 单次录屏时长上限（秒），宿主内部钳制在 5-180。
    /// </summary>
    public int TimeLimitSeconds { get; set; } = 180;
}

/// <summary>
/// <see cref="NativeBridge.AdbStopScreenRecord"/> 的参数。
/// </summary>
internal sealed class AdbScreenRecordStopOptions
{
    /// <summary>
    /// 设备序列号。
    /// </summary>
    public string DeviceId { get; set; } = string.Empty;
    /// <summary>
    /// 电脑侧保存路径；为空时落到系统临时目录。
    /// </summary>
    public string SavePath { get; set; } = string.Empty;
}

/// <summary>
/// <see cref="NativeBridge.AdbListFiles"/> / <see cref="NativeBridge.AdbCreateFolder"/> / <see cref="NativeBridge.AdbDeletePath"/> 的参数。
/// </summary>
internal sealed class AdbPathOptions
{
    /// <summary>
    /// 设备序列号。
    /// </summary>
    public string DeviceId { get; set; } = string.Empty;
    /// <summary>
    /// 设备侧文件/目录绝对路径。
    /// </summary>
    public string Path { get; set; } = string.Empty;
}

/// <summary>
/// <see cref="NativeBridge.AdbRenamePath"/> 的参数。
/// </summary>
internal sealed class AdbRenamePathOptions
{
    /// <summary>
    /// 设备序列号。
    /// </summary>
    public string DeviceId { get; set; } = string.Empty;
    /// <summary>
    /// 设备侧原路径。
    /// </summary>
    public string Path { get; set; } = string.Empty;
    /// <summary>
    /// 设备侧新路径。
    /// </summary>
    public string NewPath { get; set; } = string.Empty;
}
