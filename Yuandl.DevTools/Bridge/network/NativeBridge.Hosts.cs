// 【宿主桥接】Yuandl.DevTools/Bridge/network/NativeBridge.Hosts.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.Diagnostics;
using System.IO;
using System.Text;
using Yuandl.Platform.Interop;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象——Hosts 文件编辑器。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么放宿主</b>：<c>C:\Windows\System32\drivers\etc\hosts</c> 在
/// <b>System32 下</b>，普通网页的相对路径与虚拟文件系统都摸不到；
/// 写入通常还要管理员权限（UAC），更是只有原生侧能弹。
/// </para>
/// <para>
/// <b>写入策略</b>：宿主若是管理员（<c>IsElevated</c>）直接写；
/// 否则先把内容落到用户临时目录（普通权限可写），再弹一次 UAC 用
/// <c>cmd /c copy /y</c> 覆盖 hosts——UAC 由用户确认，宿主自身不要求提权。
/// </para>
/// <para>
/// <b>编码</b>：hosts 传统上无 BOM；读写统一 <see cref="Encoding.Default"/>
/// （ANSI/系统 OEM），条目里出现中文注释也不致乱码。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// hosts 文件完整路径（<c>%SystemRoot%\System32\drivers\etc\hosts</c>）。
    /// </summary>
    private static string HostsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers", "etc", "hosts");

    /// <summary>
    /// 读取 hosts 原文 + 当前进程是否管理员（决定前端按钮文案）。
    /// </summary>
    /// <returns>JSON 文本：<c>{ content, path, isElevated, writable }</c>；读取异常时为失败回复。</returns>
    public Task<string> HostsRead()
    {
        try
        {
            string content = File.ReadAllText(HostsPath, Encoding.Default);
            return Task.FromResult(BridgeResult.OkJson(new
            {
                content,
                path = HostsPath,
                isElevated = ElevationHelper.IsElevated(),
                writable = IsHostsWritable(),
            }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("HostsReadFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 探测 hosts 当前是否可读写（以读写方式打开一次即关闭）。
    /// </summary>
    /// <returns>能打开为 <c>true</c>；无权限或被占用时为 <c>false</c>。</returns>
    private static bool IsHostsWritable()
    {
        try
        {
            using FileStream _ = new(HostsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 保存 hosts 内容；无管理员权限时自动走「临时文件 + UAC copy」路径。
    /// </summary>
    /// <param name="content">完整 hosts 文本（前端负责序列化条目）</param>
    /// <param name="flushDns">保存后是否自动执行 ipconfig /flushdns</param>
    /// <returns>JSON 文本：成功为 <c>{ saved, flushed, flushError }</c>；内容为空或写入失败时为失败回复。</returns>
    public async Task<string> HostsWrite(string content, string flushDns = "true")
    {
        bool flush = ParseBool(flushDns, true);
        if (content is null)
        {
            return BridgeResult.FailJson("InvalidParams", string.Empty, "pages.hostsEditor.errors.contentRequired");
        }

        string? writeError = await WriteHostsContentAsync(content);
        if (writeError is not null)
        {
            return writeError;
        }

        string? flushError = null;
        if (flush)
        {
            flushError = RunFlushDns();
        }
        return BridgeResult.OkJson(new { saved = true, flushed = flush, flushError });
    }

    /// <summary>
    /// 把文本真正落到 hosts 文件（管理员直写；否则临时文件 + UAC copy）。
    /// </summary>
    /// <param name="content">完整 hosts 文本</param>
    /// <returns>失败时的 <c>BridgeResult</c> JSON；成功为 <c>null</c></returns>
    /// <remarks>
    /// 🔴 抽成私有方法是因为「切换方案」也要写同一份文件 —— 复制一遍写入分支，
    /// 早晚会出现「保存走 UAC 成功、切方案却报没权限」这种不对称。
    /// </remarks>
    private static async Task<string?> WriteHostsContentAsync(string content)
    {
        try
        {
            if (ElevationHelper.IsElevated() || IsHostsWritable())
            {
                File.WriteAllText(HostsPath, content, Encoding.Default);
            }
            else
            {
                // 先落临时文件（普通权限可写），再弹 UAC 用 cmd 覆盖
                string tmp = Path.Combine(Path.GetTempPath(), $"yuandl_hosts_{DateTime.Now:HHmmss}.tmp");
                File.WriteAllText(tmp, content, Encoding.Default);
                var psi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c copy /y \"{tmp}\" \"{HostsPath}\"",
                    Verb = "runas", // 触发 UAC
                    CreateNoWindow = true,
                    UseShellExecute = true,
                };
                using Process? proc = Process.Start(psi);
                if (proc is null)
                {
                    return BridgeResult.FailJson("ElevationFailed", string.Empty, "pages.host.errors.ElevationFailed");
                }
                await proc.WaitForExitAsync();
                try { File.Delete(tmp); } catch { /* 清理失败不影响 */ }
                if (proc.ExitCode != 0)
                {
                    return BridgeResult.FailJson("ElevationFailed", string.Empty, "pages.host.errors.ElevationFailed");
                }
            }
            return null;
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("HostsWriteFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 执行 <c>ipconfig /flushdns</c>（最多等待 5 秒）。
    /// </summary>
    /// <returns>成功返回 <c>null</c>；失败返回工具输出或异常消息。</returns>
    private static string? RunFlushDns()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "ipconfig",
                Arguments = "/flushdns",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
            };
            using Process proc = Process.Start(psi)!;
            string output = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit(5000);
            return output.Contains("successfully") || output.Contains("成功") ? null : output.Trim();
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }
}
