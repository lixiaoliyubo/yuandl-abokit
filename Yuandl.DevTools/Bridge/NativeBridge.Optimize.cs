using System.IO;
using Yuandl.DevTools.Services.Optimize;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象——系统优化（WinsOptimizer）部分。
/// </summary>
/// <remarks>
/// <para>
/// 迁移自旧工程 <c>WinsOptimizerPageViewModel</c>（1075 行）+ <c>WinToolHelper</c>
/// + <c>ComputerInfoManager</c> + <c>NetworkHelper</c>。
/// </para>
/// <para>
/// <b>为什么全在 C# 侧</b>：注册表读写、进程/服务启停、<c>netsh</c> 改网络、
/// <c>shutdown</c> 重启、文件共享（<c>net share</c>）、系统信息（Win32 API）——
/// 全部是**系统边界**操作，前端沙箱无法触达（搬运判据：触碰系统边界保留 C# 走桥接）。
/// </para>
/// <para>
/// <b>为什么没有会话状态</b>：设置项一律即时读注册表、即时写注册表，没有需要跨调用保留的
/// 对象（与垃圾清理不同）；前端只持有 <c>{ tag, content, kind, value }</c> 的渲染副本。
/// </para>
/// <para>
/// <b>参数限制</b>：宿主对象方法**只支持字符串参数**，故布尔/整型值以字符串传递
/// （<c>"true"</c>/<c>"0"</c>），由本层解析。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    // ---------------------------------------------------------------------
    // 设置项读写
    // ---------------------------------------------------------------------

    /// <summary>
    /// 读取全部优化设置项（含分组与当前值）以及页面所需的环境信息。
    /// </summary>
    /// <remarks>
    /// 等价旧版 <c>LoadRegistryAsync</c>（逐项读注册表）+ <c>OnReloadInfo</c> 的
    /// 计算机名与 Win11 判定。单次调用返回全部，避免逐项桥接往返。
    /// </remarks>
    public Task<string> OptimizeReadSettings()
    {
        try
        {
            List<object> settings = WinsOptimizerService.ReadSettings();

            return Task.FromResult(BridgeResult.OkJson(new
            {
                settings,
                isWin11 = WinsOptimizerService.IsWindows11OrNewer,
                computerName = WinsOptimizerService.GetComputerName(),
                // 撤销能力：是否有快照 + 快照时间（前端据此决定"撤销"按钮是否可用）
                hasSnapshot = WinsOptimizerService.HasOptimizeSnapshot(),
                snapshotAt = WinsOptimizerService.GetOptimizeSnapshotTime()?.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
            }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("ReadFailed", $"读取优化设置失败：{ex.Message}"));
        }
    }

    /// <summary>
    /// 撤销上一次优化：用写入前的注册表快照还原。
    /// </summary>
    /// <remarks>
    /// 🔴 这是用户 2026-10-12 事故（勾选"隐藏快捷方式小箭头"后桌面图标全空）的直接对策 ——
    /// 当时没有任何事前留底，只能人工排查。现在每一步写入前都会把原值记入
    /// <c>%LOCALAPPDATA%\Yuandl.DevTools\optimize-snapshot.json</c>，可一键还原。
    /// </remarks>
    public Task<string> OptimizeUndoLast()
    {
        try
        {
            (bool success, string message) = WinsOptimizerService.UndoLastOptimize();
            return Task.FromResult(success
                ? BridgeResult.OkJson(new { success = true, message })
                : BridgeResult.FailJson("UndoFailed", message));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("UndoFailed", $"撤销失败：{ex.Message}"));
        }
    }

    /// <summary>
    /// 写入一个设置项（等价旧版 <c>OnCheckBoxChange</c>）。
    /// </summary>
    /// <param name="tag">设置标识（与旧 XAML 的 <c>Tag</c> 一致）。</param>
    /// <param name="boolValue">开关类型的新值（<c>"true"</c>/<c>"false"</c>）。</param>
    /// <param name="intValue">下拉/数值类型的新值（字符串形式的整数）。</param>
    public Task<string> OptimizeApplySetting(string tag, string boolValue, string intValue)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", "设置标识不能为空"));
        }

        bool flag = string.Equals(boolValue, "true", StringComparison.OrdinalIgnoreCase);
        int number = int.TryParse(intValue, out int parsed) ? parsed : 0;

        bool success = WinsOptimizerService.ApplySetting(tag, flag, number, out string failureReason);
        string content = WinsOptimizerService.GetSettingContent(tag);

        // 🔴 校验类失败（如「隐藏快捷方式小箭头」的图标源已损坏）必须把**具体原因**透给前端：
        //    那句"请先运行 sfc /scannow"才是用户唯一的出路，退化成"XX 设置修改失败"等于没说。
        return Task.FromResult(success
            ? BridgeResult.OkJson(new { success = true, content })
            : BridgeResult.FailJson("ApplyFailed", failureReason.Length > 0 ? failureReason : $"{content} 设置修改失败"));
    }

    // ---------------------------------------------------------------------
    // 系统管理动作
    // ---------------------------------------------------------------------

    /// <summary>重启 Windows 资源管理器（等价旧版 <c>OnRestartExplorer</c>）。</summary>
    /// <remarks>杀 explorer 进程 + 重启需要几百毫秒到数秒，丢线程池避免宿主线程卡顿。</remarks>
    public Task<string> OptimizeRestartExplorer()
        => Task.Run(() => WinsOptimizerService.RestartExplorer()
            ? BridgeResult.OkJson(new { success = true })
            : BridgeResult.FailJson("RestartFailed", "重启资源管理器失败"));

    /// <summary>立即重启计算机（等价旧版 <c>OnRestartComputer</c>）。</summary>
    /// <remarks><c>shutdown /r</c> 是外部进程调用，同样丢线程池。</remarks>
    public Task<string> OptimizeRestartComputer()
        => Task.Run(() => WinsOptimizerService.RestartComputer()
            ? BridgeResult.OkJson(new { success = true })
            : BridgeResult.FailJson("RestartFailed", "重启计算机失败"));

    /// <summary>打开设备管理器 / 服务 / 控制面板。</summary>
    /// <param name="target">目标：<c>devmgmt</c> / <c>services</c> / <c>control</c>。</param>
    public Task<string> OptimizeOpenSystemTool(string target)
        => Task.FromResult(WinsOptimizerService.OpenSystemTool(target ?? string.Empty)
            ? BridgeResult.OkJson(new { success = true })
            : BridgeResult.FailJson("InvalidParams", $"未知的系统工具：{target}"));

    /// <summary>清理系统垃圾（收窄到临时/日志目录，返回逐项结果）。</summary>
    /// <remarks>
    /// 🔴 <b>必须真正异步</b>：本项内部使用 <c>del /f /s /q</c> 递归删除临时目录，
    /// 条目多时可能耗时数十秒到数分钟。桥接方法若用 <c>Task.FromResult</c> 包同步代码，
    /// 实际会在 **WebView2 宿主线程（≈ UI 线程）上同步执行**，
    /// 期间整个界面冻结、连"正在清理"的 loading 动画都不转 —— 用户会以为程序卡死。
    /// 这里改用 <see cref="Task.Run{TResult}(Func{TResult})"/> 把工作丢到线程池，
    /// 宿主线程立即返回，前端 loading 正常流转。
    /// </remarks>
    public Task<string> OptimizeCleanSystemJunk()
    {
        return Task.Run(() =>
        {
            WinsOptimizerService.CleanJunkResult result = WinsOptimizerService.CleanSystemJunk();
            return BridgeResult.OkJson(new
            {
                success = result.Success,
                message = result.Message,
            });
        });
    }

    // ---------------------------------------------------------------------
    // 计算机名
    // ---------------------------------------------------------------------

    /// <summary>读取当前计算机名。</summary>
    public Task<string> OptimizeGetComputerName()
        => Task.FromResult(BridgeResult.OkJson(new { name = WinsOptimizerService.GetComputerName() }));

    /// <summary>修改计算机名（写注册表，需重启生效）。</summary>
    /// <param name="name">新计算机名。</param>
    public Task<string> OptimizeSetComputerName(string name)
        => Task.FromResult(WinsOptimizerService.SetComputerName(name)
            ? BridgeResult.OkJson(new { success = true })
            : BridgeResult.FailJson("InvalidParams", "计算机名不能为空"));

    // ---------------------------------------------------------------------
    // 系统信息
    // ---------------------------------------------------------------------

    /// <summary>读取系统信息（处理器/内存/显卡/系统/硬盘/网卡）。</summary>
    /// <remarks>
    /// 内部要枚举显卡（<c>EnumDisplayDevices</c>）、磁盘（<c>DriveInfo</c>）、网卡
    /// （<c>NetworkInterface</c>），属系统边界调用；丢线程池避免"查看系统信息"时界面卡住。
    /// </remarks>
    public Task<string> OptimizeGetSystemInfo()
    {
        return Task.Run(() =>
        {
            try
            {
                WinsOptimizerService.SystemInfoDto info = WinsOptimizerService.GetSystemInfo();
                return BridgeResult.OkJson(new { info });
            }
            catch (Exception ex)
            {
                return BridgeResult.FailJson("ReadFailed", $"读取系统信息失败：{ex.Message}");
            }
        });
    }

    // ---------------------------------------------------------------------
    // 文件夹共享
    // ---------------------------------------------------------------------

    /// <summary>设置文件夹共享（<c>net share</c>）。</summary>
    /// <param name="folderPath">要共享的文件夹绝对路径。</param>
    public Task<string> OptimizeSetFolderSharing(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", "请先选择要共享的文件夹！"));
        }

        if (!Directory.Exists(folderPath))
        {
            return Task.FromResult(BridgeResult.FailJson("NotFound", "选择的文件夹不存在！"));
        }

        string shareName = Path.GetFileName(folderPath.TrimEnd('\\', '/')) + "_Share";

        // 丢线程池：net.exe 调用是阻塞的，别占着宿主线程
        return Task.Run(() =>
        {
            string output = WinsOptimizerService.SetFolderSharing(folderPath);

            // 旧实现按输出中是否含"错误"判定（net.exe 的本地化输出）
            return output.Contains("错误", StringComparison.Ordinal)
                ? BridgeResult.FailJson("ShareFailed", $"设置共享失败: {output.Trim()}")
                : BridgeResult.OkJson(new { success = true, message = $"文件夹 {folderPath} 已成功共享为 {shareName}", shareName });
        });
    }

    /// <summary>取消文件夹共享（<c>net share /delete</c>）。</summary>
    /// <param name="folderPath">已共享的文件夹绝对路径。</param>
    public Task<string> OptimizeCancelFolderSharing(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", "请先选择共享文件夹！"));
        }

        string shareName = Path.GetFileName(folderPath.TrimEnd('\\', '/')) + "_Share";

        return Task.Run(() =>
        {
            string output = WinsOptimizerService.CancelFolderSharing(folderPath);

            return output.Contains("错误", StringComparison.Ordinal)
                ? BridgeResult.FailJson("ShareFailed", $"取消共享失败: {output.Trim()}")
                : BridgeResult.OkJson(new { success = true, message = $"共享 {shareName} 已成功取消", shareName });
        });
    }

    // ---------------------------------------------------------------------
    // 网络
    // ---------------------------------------------------------------------

    /// <summary>枚举全部网络适配器（等价旧版 <c>OnComputerNetwork</c> 开头的加载）。</summary>
    /// <remarks>
    /// WMI 已避免，但 <c>NetworkInterface.GetAllNetworkInterfaces()</c> 在装了 VPN/虚拟机
    /// （几十块虚拟网卡）的机器上仍可能要数百毫秒到数秒；丢线程池避免首屏卡顿。
    /// </remarks>
    public Task<string> OptimizeListNetworkAdapters()
    {
        return Task.Run(() =>
        {
            try
            {
                List<WinsOptimizerService.AdapterDto> adapters = WinsOptimizerService.GetNetworkAdapters();
                return BridgeResult.OkJson(new { adapters });
            }
            catch (Exception ex)
            {
                return BridgeResult.FailJson("ReadFailed", $"枚举网卡失败：{ex.Message}");
            }
        });
    }

    /// <summary>
    /// 应用网络配置。等价旧版 <c>OnComputerNetwork</c> 的「保存」与「自动获取IP地址」两个分支。
    /// </summary>
    /// <param name="adapterName">适配器名（<c>netsh</c> 用）。</param>
    /// <param name="mode">模式：<c>static</c> 自定义 IP / <c>dhcp</c> 自动获取。</param>
    /// <param name="ip">IPv4 地址（<c>static</c> 必填）。</param>
    /// <param name="mask">子网掩码（<c>static</c> 必填）。</param>
    /// <param name="gateway">默认网关（<c>static</c>，可为空 —— 旧实现不校验网关）。</param>
    /// <param name="dns">DNS 服务器（<c>static</c> 必填）。</param>
    /// <remarks>
    /// 🔴 <b>参数校验留在宿主线程（快），实际 netsh 调用丢线程池（慢）</b>：
    /// <c>netsh</c> 改地址/改 DNS 通常要 1-10 秒，最坏会吃到 60 秒超时。
    /// 若在宿主线程同步跑，界面在这段时间里完全无响应。
    /// </remarks>
    public Task<string> OptimizeApplyNetwork(string adapterName, string mode, string ip, string mask, string gateway, string dns)
    {
        if (string.IsNullOrWhiteSpace(adapterName))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", "请先选择网卡！"));
        }

        if (string.Equals(mode, "dhcp", StringComparison.OrdinalIgnoreCase))
        {
            return Task.Run(() =>
            {
                WinsOptimizerService.ProcessResult dhcp = WinsOptimizerService.SetAdapterDhcp(adapterName);

                // 🔴 旧实现无条件返回 success = true，`output` 里就算写着失败也没人看。
                //    现在按 netsh 的**退出码**判定，失败时把原始输出作为错误详情透出。
                return dhcp.ExitCode == 0
                    ? BridgeResult.OkJson(new { success = true, message = "自动获得IP地址 设置完成。" })
                    : BridgeResult.FailJson("NetworkFailed", $"自动获取 IP 失败：{dhcp.Output}");
            });
        }

        // 校验顺序与文案与旧实现一致（IP → 掩码 → DNS）—— 纯计算，留在宿主线程
        if (!WinsOptimizerService.IsValidIpv4(ip))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", "IP地址输入错误，请重新输入！"));
        }

        if (!WinsOptimizerService.IsValidSubnetMask(mask))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", "子网掩码输入错误，请重新输入！"));
        }

        if (!WinsOptimizerService.IsValidIpv4(dns))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", "DNS服务器地址输入错误，请重新输入！"));
        }

        return Task.Run(() =>
        {
            // 🔴 网关为空是合法输入（只配 IP+掩码），服务层会用 netsh 的 `none` 语义处理，
            //    不再拼出非法命令导致"IP 根本没改、界面却说成功"。
            WinsOptimizerService.ProcessResult address = WinsOptimizerService.SetStaticIp(adapterName, ip, mask, gateway ?? string.Empty);
            if (address.ExitCode != 0)
            {
                return BridgeResult.FailJson("NetworkFailed", $"设置 IP 地址失败：{address.Output}");
            }

            WinsOptimizerService.ProcessResult dnsResult = WinsOptimizerService.SetStaticDns(adapterName, dns);
            if (dnsResult.ExitCode != 0)
            {
                // IP 已改成功、DNS 失败：如实告知（不回滚 IP，否则用户更难判断当前状态）
                return BridgeResult.FailJson("NetworkFailed", $"IP 地址已设置，但 DNS 设置失败：{dnsResult.Output}");
            }

            return BridgeResult.OkJson(new
            {
                success = true,
                message = "自定义IP地址设置完成。",
            });
        });
    }
}
