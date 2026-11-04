// 【模块】Yuandl.Services/System/DependencyRegistry.cs
// 【前端入口】经宿主桥接 NativeBridge.Dependency 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Diagnostics;
using System.IO;
using System.Text;

// 🔴 命名空间不能叫 `Yuandl.Services.System`：会遮蔽 BCL 的 `System.*`
// （同 RuntimeInfoService / EventLogService 的处理）。
namespace Yuandl.Services.SystemInfo;

/// <summary>
/// 一项外部依赖的规格描述（探测什么、去哪找、怎么装）。
/// </summary>
/// <param name="Id">稳定标识（<c>node</c> / <c>pnpm</c> / <c>git</c> …），桥接与前端按它引用，**不得改名**。</param>
/// <param name="DisplayName">展示名（弹窗标题用，如 <c>Node.js</c>）。</param>
/// <param name="FileNames">候选可执行文件名（按序尝试，如 <c>pnpm.cmd</c> / <c>pnpm.exe</c>）。</param>
/// <param name="ExtraPaths">PATH 之外的兜底目录（支持 <c>%VAR%</c> 展开），如 <c>%APPDATA%\npm</c>。</param>
/// <param name="VersionArgs">取版本号的命令行参数（<c>-v</c> / <c>--version</c>；<c>java</c> 用 <c>-version</c>）。</param>
/// <param name="MinVersion">最低版本要求（<see langword="null"/> = 不检查版本，找到即可）。</param>
/// <param name="DownloadUrl">官网下载页（winget 不可用 / 用户选择「只给官网链接」时的兜底）。</param>
/// <param name="WingetId">winget 包 id（<see langword="null"/> = 无 winget 包，如 npm 随 Node 一起装）。</param>
public sealed record DependencySpec(
    string Id,
    string DisplayName,
    string[] FileNames,
    string[] ExtraPaths,
    string VersionArgs,
    string? MinVersion,
    string DownloadUrl,
    string? WingetId);

/// <summary>
/// 一项依赖的探测结果。
/// </summary>
/// <param name="Id">依赖标识。</param>
/// <param name="DisplayName">展示名。</param>
/// <param name="Found">是否找到了可执行文件。</param>
/// <param name="Path">可执行文件完整路径（未找到为空串）。</param>
/// <param name="Version">报告的版本号（首行，可能为空）。</param>
/// <param name="VersionOk">版本是否满足 <see cref="DependencySpec.MinVersion"/>（未设要求恒 true）。</param>
/// <param name="DownloadUrl">官网下载页。</param>
/// <param name="WingetId">winget 包 id（可空）。</param>
public sealed record DependencyStatus(
    string Id,
    string DisplayName,
    bool Found,
    string Path,
    string Version,
    bool VersionOk,
    string DownloadUrl,
    string? WingetId);

/// <summary>
/// 一次全量探测的结果。
/// </summary>
/// <param name="Items">逐项状态（与请求顺序一致）。</param>
/// <param name="WingetAvailable">winget 是否可用（决定弹窗里有没有「一键安装」按钮）。</param>
public sealed record DependencyProbeResult(IReadOnlyList<DependencyStatus> Items, bool WingetAvailable);

/// <summary>
/// 外部依赖的统一探测与安装引导（#12）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么不能只查 PATH</b>：从桌面快捷方式 / 任务栏拉起时进程 PATH 可能缺
/// <c>%APPDATA%\npm</c> 等（pnpm 误判「未安装」的实际案例，2026-10-29 修复过）。
/// 所以每个 spec 都带兜底目录，且**安装后重新探测**也走同一路径 ——
/// 新装的工具不会出现在当前进程的 PATH 里（PATH 是启动时快照），只能靠已知目录兜底。
/// </para>
/// <para>
/// <b>版本命令一律带超时</b>：与 <see cref="RuntimeInfoService"/> 同理，
/// 无超时的等待会让探测卡死。
/// </para>
/// <para>
/// <b>安装不是静默全自动</b>：winget 装包会写注册表 / 改 PATH，必须由用户在前端
/// 明确点击确认后才发起（桥接层约束）。
/// </para>
/// </remarks>
public static class DependencyRegistry
{
    /// <summary>
    /// 版本命令等待上限（毫秒）。
    /// </summary>
    private const int VersionTimeoutMs = 8000;

    /// <summary>
    /// winget 安装等待上限（毫秒）——安装可能下载几十 MB，放宽到 20 分钟。
    /// </summary>
    private const int InstallTimeoutMs = 20 * 60 * 1000;

    /// <summary>
    /// 安装互斥：同一时间只允许一个安装任务（winget 本身也有全局锁）。
    /// </summary>
    private static readonly SemaphoreSlim InstallGate = new(1, 1);

    /// <summary>
    /// 内置依赖清单（顺序即弹窗里的展示顺序）。
    /// </summary>
    public static IReadOnlyList<DependencySpec> Specs { get; } =
    [
        new("node", "Node.js",
            ["node.exe"], [], "-v", null,
            "https://nodejs.org/zh-cn/download", "OpenJS.NodeJS.LTS"),
        new("npm", "npm",
            ["npm.cmd"], ["%APPDATA%\\npm"], "--version", null,
            "https://nodejs.org/zh-cn/download", null),
        new("pnpm", "pnpm",
            ["pnpm.cmd", "pnpm.exe"], ["%APPDATA%\\npm", "%LOCALAPPDATA%\\pnpm"], "-v", null,
            "https://pnpm.io/zh/installation", "pnpm.pnpm"),
        new("yarn", "Yarn",
            ["yarn.cmd"], ["%APPDATA%\\npm"], "--version", null,
            "https://yarnpkg.com/getting-started/install", "Yarn.Yarn"),
        new("git", "Git",
            ["git.exe"], ["%ProgramFiles%\\Git\\cmd", "%ProgramFiles(x86)%\\Git\\cmd"], "--version", null,
            "https://git-scm.com/downloads", "Git.Git"),
        new("jdk", "JDK (Java)",
            ["java.exe"], ["%JAVA_HOME%\\bin"], "-version", null,
            "https://adoptium.net/zh-CN/", "EclipseAdoptium.Temurin.21.JDK"),
        new("python", "Python",
            ["python.exe"], ["%LOCALAPPDATA%\\Programs\\Python"], "--version", null,
            "https://www.python.org/downloads/", "Python.Python.3.12"),
        new("dotnet", ".NET SDK",
            ["dotnet.exe"], ["%ProgramFiles%\\dotnet"], "--version", null,
            "https://dotnet.microsoft.com/zh-cn/download", "Microsoft.DotNet.SDK.8"),
        new("adb", "ADB (Android 平台工具)",
            ["adb.exe"],
            ["%ANDROID_HOME%\\platform-tools", "%LOCALAPPDATA%\\Android\\Sdk\\platform-tools", "%USERPROFILE%\\AppData\\Local\\Android\\Sdk\\platform-tools"],
            "version", null,
            "https://developer.android.com/tools/releases/platform-tools", "Google.PlatformTools"),
        new("ffmpeg", "FFmpeg",
            ["ffmpeg.exe"], ["%LOCALAPPDATA%\\Microsoft\\WinGet\\Links"], "-version", null,
            "https://ffmpeg.org/download.html", "Gyan.FFmpeg"),
        new("yt-dlp", "yt-dlp",
            ["yt-dlp.exe"], ["%LOCALAPPDATA%\\Microsoft\\WinGet\\Links", "%LOCALAPPDATA%\\Yuandl.DevTools\\bin"], "--version", null,
            "https://github.com/yt-dlp/yt-dlp#installation", "yt-dlp.yt-dlp"),
        new("libreoffice", "LibreOffice",
            ["soffice.exe", "soffice.com"],
            ["%ProgramFiles%\\LibreOffice\\program", "%ProgramFiles(x86)%\\LibreOffice\\program"], "--version", null,
            "https://zh-cn.libreoffice.org/download/libreoffice/", "TheDocumentFoundation.LibreOffice"),
    ];

    /// <summary>
    /// 全量探测内置清单。
    /// </summary>
    /// <returns>逐项状态 + winget 可用性。</returns>
    public static DependencyProbeResult ProbeAll()
    {
        List<DependencyStatus> items = Specs.Select(ProbeOne).ToList();
        return new DependencyProbeResult(items, IsWingetAvailable());
    }

    /// <summary>
    /// winget 是否可用（决定引导弹窗里有没有「一键安装」按钮）。
    /// </summary>
    /// <returns>可用为 <see langword="true"/>。</returns>
    public static bool IsWingetAvailable() => ResolveWinget() is not null;

    /// <summary>
    /// 只解析依赖的可执行文件完整路径（不跑版本命令，供工具服务直接调用外部程序）。
    /// </summary>
    /// <param name="id">依赖标识（如 <c>yt-dlp</c>）。</param>
    /// <returns>完整路径；依赖不存在或未找到为 <see langword="null"/>。</returns>
    public static string? ResolveExecutablePath(string id)
    {
        DependencySpec? spec = Specs.FirstOrDefault(item => item.Id == id);
        return spec is null ? null : ResolveExecutable(spec);
    }

    /// <summary>
    /// 探测单个依赖（PATH → 兜底目录，命中即跑版本命令）。
    /// </summary>
    /// <param name="spec">依赖规格。</param>
    /// <returns>状态。</returns>
    public static DependencyStatus ProbeOne(DependencySpec spec)
    {
        string? path = ResolveExecutable(spec);
        if (path is null)
        {
            return new DependencyStatus(spec.Id, spec.DisplayName, false, string.Empty, string.Empty, false, spec.DownloadUrl, spec.WingetId);
        }

        string raw = RunVersionCommand(path, spec.VersionArgs);
        string version = FirstMeaningfulLine(raw);
        bool versionOk = string.IsNullOrEmpty(spec.MinVersion)
            || (!string.IsNullOrEmpty(version) && CompareVersions(version, spec.MinVersion) >= 0);

        return new DependencyStatus(spec.Id, spec.DisplayName, true, path, version, versionOk, spec.DownloadUrl, spec.WingetId);
    }

    /// <summary>
    /// 用 winget 安装一项依赖（**必须由用户在前端明确确认后才调用**）。
    /// </summary>
    /// <param name="id">依赖标识。</param>
    /// <param name="onLog">日志回调（行文本、级别 <c>info</c>/<c>error</c>/<c>done</c>）；后台线程触发，调用方自行封送。</param>
    /// <param name="token">取消令牌（取消会杀进程树）。</param>
    /// <returns>最终是否安装成功（退出码 0 且重新探测通过）。</returns>
    /// <remarks>
    /// winget 不可用时直接返回失败（前端此时根本不该展示「一键安装」按钮，
    /// 这里再兜一层）。安装结束**必须重新探测**：winget 装完不刷新当前进程 PATH，
    /// 探测走「PATH + 兜底目录」才知道装到哪了。
    /// </remarks>
    public static async Task<bool> InstallAsync(string id, Action<string, string>? onLog, CancellationToken token)
    {
        DependencySpec? spec = Specs.FirstOrDefault(item => item.Id == id);
        if (spec is null)
        {
            onLog?.Invoke($"未知的依赖标识：{id}", "error");
            return false;
        }

        string? winget = ResolveWinget();
        if (winget is null)
        {
            onLog?.Invoke("winget 不可用（未安装或不在 PATH），请使用官网下载", "error");
            return false;
        }

        if (spec.WingetId is null)
        {
            onLog?.Invoke($"{spec.DisplayName} 没有 winget 包，请使用官网下载", "error");
            return false;
        }

        await InstallGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            onLog?.Invoke($"> winget install --id {spec.WingetId} --silent --accept-package-agreements --accept-source-agreements", "info");
            string args = $"install --id {spec.WingetId} --exact --silent --accept-package-agreements --accept-source-agreements --disable-interactivity";
            int exitCode = await RunStreamingAsync(winget, args, onLog, InstallTimeoutMs, token).ConfigureAwait(false);

            if (exitCode != 0)
            {
                onLog?.Invoke($"winget 退出码 {exitCode}，安装可能失败；也可从官网手动下载", "error");
                return false;
            }

            DependencyStatus after = ProbeOne(spec);
            if (after.Found && after.VersionOk)
            {
                onLog?.Invoke($"安装成功：{after.Path}（{after.Version}）", "done");
                return true;
            }

            // winget 报成功但探测不到：多半装到了当前进程 PATH 之外的新目录
            onLog?.Invoke("winget 已退出，但未在 PATH 与已知目录中找到新安装的可执行文件；可能需要重启应用后再试", "error");
            return false;
        }
        finally
        {
            InstallGate.Release();
        }
    }

    /// <summary>
    /// 解析 winget.exe（PATH + 常见安装位置）。
    /// </summary>
    /// <returns>winget 完整路径；不可用返回 <see langword="null"/>。</returns>
    private static string? ResolveWinget()
    {
        string? onPath = FindOnPath("winget.exe");
        if (onPath is not null)
        {
            return onPath;
        }

        // winget 是商店应用，实体在 WindowsApps 下，PATH 一般已含 Links 目录；再兜一层
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string links = Path.Combine(local, "Microsoft", "WindowsApps", "winget.exe");
        return File.Exists(links) ? links : null;
    }

    /// <summary>
    /// 按规格解析可执行文件：逐个文件名 ×（PATH + 兜底目录）。
    /// </summary>
    /// <param name="spec">依赖规格。</param>
    /// <returns>完整路径；都没有返回 <see langword="null"/>。</returns>
    private static string? ResolveExecutable(DependencySpec spec)
    {
        foreach (string fileName in spec.FileNames)
        {
            string? onPath = FindOnPath(fileName);
            if (onPath is not null)
            {
                return onPath;
            }

            foreach (string rawDirectory in spec.ExtraPaths)
            {
                string directory = Environment.ExpandEnvironmentVariables(rawDirectory);
                if (directory.Length == 0)
                {
                    continue;
                }

                string candidate = Path.Combine(directory, fileName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// 在 PATH 里找可执行文件（含 <c>.exe</c> / <c>.cmd</c> 等显式后缀）。
    /// </summary>
    /// <param name="fileName">文件名。</param>
    /// <returns>完整路径；找不到返回 <see langword="null"/>。</returns>
    private static string? FindOnPath(string fileName)
    {
        string path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (string entry in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string candidate = Path.Combine(entry.Trim('"'), fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// 启动子进程并把输出按行回调（带超时与取消，超时/取消杀整棵进程树）。
    /// </summary>
    /// <param name="file">可执行文件（winget.exe，无 .cmd 包装问题）。</param>
    /// <param name="arguments">参数。</param>
    /// <param name="onLog">日志回调（行、级别）。</param>
    /// <param name="timeoutMs">超时（毫秒）。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>退出码；超时或取消返回 -1。</returns>
    private static async Task<int> RunStreamingAsync(
        string file,
        string arguments,
        Action<string, string>? onLog,
        int timeoutMs,
        CancellationToken token)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = file,
            Arguments = arguments,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        using var process = new Process { StartInfo = startInfo };
        process.OutputDataReceived += (_, args) =>
        {
            if (args.Data is not null)
            {
                onLog?.Invoke(args.Data, "info");
            }
        };
        process.ErrorDataReceived += (_, args) =>
        {
            if (args.Data is not null)
            {
                onLog?.Invoke(args.Data, "info");
            }
        };

        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            onLog?.Invoke($"启动 winget 失败：{ex.Message}", "error");
            return -1;
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var timeout = new CancellationTokenSource(timeoutMs);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, timeout.Token);
        try
        {
            using var registration = linked.Token.Register(() => TryKill(process));
            await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
            process.WaitForExit();
            return process.ExitCode;
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            onLog?.Invoke(token.IsCancellationRequested ? "已取消" : "安装超时，已终止", "error");
            return -1;
        }
    }

    /// <summary>
    /// 结束子进程树。
    /// </summary>
    /// <param name="process">目标进程。</param>
    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // 进程可能刚好自己退出：忽略
        }
    }

    /// <summary>
    /// 跑一条短版本命令并取输出（超时强杀，返回已读到的内容；失败返回空串）。
    /// </summary>
    /// <param name="fileName">可执行文件。</param>
    /// <param name="arguments">参数。</param>
    /// <returns>标准输出 + 标准错误（java 的版本打在错误流里，必须合流）。</returns>
    private static string RunVersionCommand(string fileName, string arguments)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return string.Empty;
            }

            string stdout = process.StandardOutput.ReadToEnd();
            string stderr = process.StandardError.ReadToEnd();

            if (!process.WaitForExit(VersionTimeoutMs))
            {
                TryKill(process);
            }

            return stdout + stderr;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// 取输出里第一行含数字的文本（版本号一定带数字；跳过 banner 空行）。
    /// </summary>
    /// <param name="raw">命令输出。</param>
    /// <returns>版本行；没有则空串。</returns>
    private static string FirstMeaningfulLine(string raw)
    {
        foreach (string line in raw.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.Any(char.IsDigit))
            {
                return line;
            }
        }

        return string.Empty;
    }

    /// <summary>
    /// 比较版本号（按数值段比较，缺失段补 0；容忍前导 v 与尾部噪声）。
    /// </summary>
    /// <param name="actual">实际版本（如 <c>v20.11.1</c>）。</param>
    /// <param name="minimum">最低要求。</param>
    /// <returns>-1 / 0 / 1。</returns>
    private static int CompareVersions(string actual, string minimum)
    {
        static int[] Segments(string text)
        {
            var digits = new string(text.Where(char.IsDigit).ToArray());
            return digits
                .Split('.', StringSplitOptions.RemoveEmptyEntries)
                .Select(part => int.TryParse(part, out int value) ? value : 0)
                .ToArray();
        }

        int[] left = Segments(actual);
        int[] right = Segments(minimum);
        for (int index = 0; index < Math.Max(left.Length, right.Length); index += 1)
        {
            int x = index < left.Length ? left[index] : 0;
            int y = index < right.Length ? right[index] : 0;
            if (x != y)
            {
                return x < y ? -1 : 1;
            }
        }

        return 0;
    }
}
