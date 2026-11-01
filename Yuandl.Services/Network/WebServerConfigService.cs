// 【模块】Yuandl.Services/Network/WebServerConfigService.cs
// 【前端入口】经宿主桥接 NativeBridge.WebServerConfig 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Diagnostics;
using System.Text;

namespace Yuandl.Services.Network;

/// <summary>
/// Nginx / Caddy 配置校验（§2.7）：本机装有对应程序时跑真校验子进程，否则返回 <c>available=false</c> 让前端走结构校验。
/// </summary>
/// <remarks>
/// 🔴 <b>为什么不复用 <c>ProcessHelper.ExecuteCommandAsync</c></b>：它把 <c>Verb="runas"</c> 和
/// <c>UseShellExecute=false</c> 组合在一起 —— 这个组合在运行时会抛 Win32Exception（runas 需要 shell 执行），
/// 且强依赖「文件必须存在」的前置判断让 PATH 查找不可用。校验子进程要求：无窗口、UTF-8 输出、
/// 可配置超时、不提权 —— 这里用最小实现。
/// </remarks>
public static class WebServerConfigService
{
    /// <summary>
    /// 校验子进程超时（毫秒）。
    /// </summary>
    private const int ValidateTimeoutMs = 15_000;

    /// <summary>
    /// 常见安装位置（按序探测）。
    /// </summary>
    private static readonly string[] NginxCandidates =
    [
        "nginx.exe",
        @"C:\nginx\nginx.exe",
        @"C:\tools\nginx\nginx.exe",
    ];

    /// <summary>
    /// caddy 的常见安装位置（按序探测，首项为 PATH 裸名）。
    /// </summary>
    private static readonly string[] CaddyCandidates =
    [
        "caddy.exe",
        @"C:\caddy\caddy.exe",
        @"C:\tools\caddy\caddy.exe",
    ];

    /// <summary>
    /// 探测本机 nginx / caddy 是否可用。
    /// </summary>
    /// <returns>两个引擎的可执行文件路径；未安装的项为 <c>null</c>。</returns>
    public static WebServerDetectResult Detect()
    {
        return new WebServerDetectResult(
            FindExe(NginxCandidates),
            FindExe(CaddyCandidates));
    }

    /// <summary>
    /// nginx 真校验：写临时 conf → <c>nginx -t -c conf -p prefix</c>。
    /// </summary>
    /// <param name="configText">server 块 / 完整 conf 文本。</param>
    /// <returns>校验结果：未安装 nginx 时 <c>Available</c> 为 <c>false</c>，否则 <c>Ok</c> 与退出码由子进程决定。</returns>
    public static async Task<WebServerValidateResult> ValidateNginx(string configText)
    {
        string? exe = FindExe(NginxCandidates);
        if (exe is null)
        {
            return WebServerValidateResult.NotInstalled("nginx");
        }

        string tempDir = Path.Combine(Path.GetTempPath(), "yuandl-nginx-check", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string confPath = Path.Combine(tempDir, "nginx-check.conf");
        await File.WriteAllTextAsync(confPath, configText, new UTF8Encoding(false));
        try
        {
            // -p 指到临时目录（logs/temp 都在里面），-t 只做语法检查不读系统配置
            (int code, string output) = await RunCapture(exe, $"-t -c \"{confPath}\" -p \"{tempDir}\"");
            return new WebServerValidateResult("nginx", true, code == 0, output, exe, code.ToString());
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>
    /// caddy 真校验：写 Caddyfile → <c>caddy validate --config file</c>。
    /// </summary>
    /// <param name="configText">Caddyfile 文本。</param>
    /// <returns>校验结果：未安装 caddy 时 <c>Available</c> 为 <c>false</c>，否则 <c>Ok</c> 与退出码由子进程决定。</returns>
    public static async Task<WebServerValidateResult> ValidateCaddy(string configText)
    {
        string? exe = FindExe(CaddyCandidates);
        if (exe is null)
        {
            return WebServerValidateResult.NotInstalled("caddy");
        }

        string tempDir = Path.Combine(Path.GetTempPath(), "yuandl-caddy-check", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string confPath = Path.Combine(tempDir, "Caddyfile");
        await File.WriteAllTextAsync(confPath, configText, new UTF8Encoding(false));
        try
        {
            (int code, string output) = await RunCapture(exe, $"validate --config \"{confPath}\"");
            return new WebServerValidateResult("caddy", true, code == 0, output, exe, code.ToString());
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>
    /// 按候选顺序找可执行文件（命中 PATH 用 where，其余直接 File.Exists）。
    /// </summary>
    /// <param name="candidates">候选列表：含路径分隔符按绝对路径判断，裸名走 PATH 查找。</param>
    /// <returns>第一个命中的可执行文件路径；全部未命中返回 <c>null</c>。</returns>
    private static string? FindExe(string[] candidates)
    {
        foreach (string candidate in candidates)
        {
            if (candidate.Contains('\\') || candidate.Contains('/'))
            {
                if (File.Exists(candidate))
                {
                    return candidate;
                }

                continue;
            }

            // 裸名字：走 where（PATH 查找）
            try
            {
                using Process where = new()
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = "where.exe",
                        Arguments = candidate,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    },
                };
                where.Start();
                string stdout = where.StandardOutput.ReadToEnd().Trim();
                where.WaitForExit(3_000);
                if (where.ExitCode == 0 && stdout.Length > 0)
                {
                    return stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)[0];
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // where 不可用就跳过这个候选
            }
        }

        return null;
    }

    /// <summary>
    /// 跑校验子进程，收齐 stdout/stderr 与退出码。
    /// </summary>
    /// <param name="exe">可执行文件路径。</param>
    /// <param name="arguments">命令行参数。</param>
    /// <returns>退出码与合并输出；超时被强杀时退出码为 <c>-1</c>、输出为 <c>validate timeout</c>。</returns>
    private static async Task<(int Code, string Output)> RunCapture(string exe, string arguments)
    {
        using Process process = new()
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = arguments,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            },
        };
        process.Start();
        string stdoutTask = await process.StandardOutput.ReadToEndAsync();
        string stderrTask = await process.StandardError.ReadToEndAsync();
        bool exited = process.WaitForExit(ValidateTimeoutMs);
        if (!exited)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // 已退出即忽略
            }

            return (-1, "validate timeout");
        }

        string output = (stdoutTask + "\n" + stderrTask).Trim();
        return (process.ExitCode, output);
    }

    /// <summary>
    /// 尽力删除临时目录（失败不影响结果）。
    /// </summary>
    /// <param name="dir">要递归删除的临时目录绝对路径。</param>
    private static void TryDeleteDir(string dir)
    {
        try
        {
            Directory.Delete(dir, recursive: true);
        }
        catch (IOException)
        {
            // 临时目录残留可接受
        }
        catch (UnauthorizedAccessException)
        {
            // 同上
        }
    }
}

/// <summary>
/// 探测结果。
/// </summary>
/// <param name="NginxPath">nginx.exe 路径；null = 未安装。</param>
/// <param name="CaddyPath">caddy.exe 路径；null = 未安装。</param>
public sealed record WebServerDetectResult(string? NginxPath, string? CaddyPath);

/// <summary>
/// 校验结果。
/// </summary>
/// <param name="Engine">引擎：nginx / caddy。</param>
/// <param name="Available">本机是否装了该引擎（false = 未做真校验）。</param>
/// <param name="Ok">校验是否通过（仅 Available 时有意义）。</param>
/// <param name="Output">校验器输出原文。</param>
/// <param name="ExePath">使用的可执行文件路径。</param>
/// <param name="ExitCode">退出码字符串。</param>
public sealed record WebServerValidateResult(
    string Engine,
    bool Available,
    bool Ok,
    string Output,
    string? ExePath = null,
    string? ExitCode = null)
{
    /// <summary>
    /// 未安装的占位结果。
    /// </summary>
    /// <param name="engine">引擎标识（<c>nginx</c> / <c>caddy</c>）。</param>
    /// <returns><c>Available</c> 与 <c>Ok</c> 均为 <c>false</c> 的空结果。</returns>
    public static WebServerValidateResult NotInstalled(string engine) =>
        new(engine, false, false, string.Empty, null, null);
}
