// 【宿主桥接】Yuandl.AboKit/Bridge/common/NativeBridge.AutoStart.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.getAutoStart / setAutoStart
// 【调用链】设置页「通用」卡片开关 → hostApi.native.setAutoStart → 本文件 → HKCU\...\Run
using System.IO;
using Microsoft.Win32;

namespace Yuandl.AboKit.Bridge;

/// <summary>
/// <c>native</c> 域的开机自启动能力（设置页「通用」卡片开关）。
/// </summary>
/// <remarks>
/// <para>
/// 唯一真相源是当前用户的注册表启动项
/// <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c>（值名 <c>AboKit</c>）——
/// 不在 appsettings.json 另存一份，避免"设置里开着、注册表里被别处删了"两边打架。
/// </para>
/// <para>
/// 只写 <c>HKCU</c>：无需管理员权限；对应当前登录用户启动，符合桌面应用惯例。
/// 值为带引号的 exe 完整路径，安装目录含中文/空格也能正确解析。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 当前用户启动项注册表路径。
    /// </summary>
    private const string AutoStartRunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>
    /// 启动项值名（任务管理器「启动」页显示的名字）。
    /// </summary>
    private const string AutoStartValueName = "AboKit";

    /// <summary>
    /// 当前可执行文件完整路径。
    /// </summary>
    private static string CurrentExePath =>
        Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "AboKit.exe");

    /// <summary>
    /// 注册表里应写入的启动命令（路径加引号）。
    /// </summary>
    private static string CurrentAutoStartCommand => $"\"{CurrentExePath}\"";

    /// <summary>
    /// 读取开机自启动状态。
    /// </summary>
    /// <returns>成功返回 <c>{ enabled, path }</c>；<c>enabled</c> 以注册表实际存在为准。</returns>
    /// <remarks>
    /// 若启动项存在但指向旧路径（用户移动过安装目录 / 升级换了位置），顺手改回当前 exe，
    /// 避免"开关显示开着、开机却拉起旧路径"。
    /// </remarks>
    public Task<string> AutoStartGet()
    {
        try
        {
            bool enabled = false;
            string? configured = null;
            using (RegistryKey? key = Registry.CurrentUser.OpenSubKey(AutoStartRunKeyPath, writable: false))
            {
                configured = key?.GetValue(AutoStartValueName) as string;
            }

            enabled = !string.IsNullOrWhiteSpace(configured);
            if (enabled
                && !string.Equals(
                    configured!.Trim().Trim('"'),
                    CurrentExePath,
                    StringComparison.OrdinalIgnoreCase))
            {
                using RegistryKey? key = Registry.CurrentUser.CreateSubKey(AutoStartRunKeyPath, writable: true)
                    ?? throw new InvalidOperationException("无法打开当前用户启动项注册表键");
                key.SetValue(AutoStartValueName, CurrentAutoStartCommand, RegistryValueKind.String);
            }

            return Task.FromResult(BridgeResult.OkJson(new
            {
                enabled,
                path = CurrentExePath,
            }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson(
                "AutoStartReadFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 开启 / 关闭开机自启动。
    /// </summary>
    /// <param name="enabled">字符串形式的布尔值（桥接参数只走字符串）：<c>"true"</c> 开启，其余关闭。</param>
    /// <returns>成功返回 <c>{ enabled, path }</c>（变化后的实际状态）；失败返回错误码。</returns>
    public Task<string> AutoStartSet(string enabled)
    {
        bool on = string.Equals(enabled?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
        try
        {
            using RegistryKey? key = Registry.CurrentUser.CreateSubKey(AutoStartRunKeyPath, writable: true)
                ?? throw new InvalidOperationException("无法打开当前用户启动项注册表键");
            if (on)
            {
                key.SetValue(AutoStartValueName, CurrentAutoStartCommand, RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(AutoStartValueName, throwOnMissingValue: false);
            }

            return Task.FromResult(BridgeResult.OkJson(new
            {
                enabled = on,
                path = CurrentExePath,
            }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson(
                "AutoStartWriteFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message }));
        }
    }
}
