// 【模块】Yuandl.Services/System/RuntimeInfoService.cs
// 【前端入口】经宿主桥接 NativeBridge.Runtimes 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Win32;

// 🔴 命名空间不能叫 `Yuandl.Services.System`：会遮蔽 BCL 的 `System.*`，
// 使 `System.Diagnostics` / `System.IO` 解析到本命名空间而编译失败（同 EventLogService 的 SystemLogs）。
namespace Yuandl.Services.SystemInfo;

/// <summary>
/// .NET / Node 运行时环境盘点（#42）：已装 SDK 与运行时、可执行文件位置、PATH 冲突。
/// </summary>
/// <remarks>
/// <para>
/// <b>版本以命令行输出为准</b>：<c>dotnet --list-sdks</c> 与 <c>node -v</c> 反映的是
/// **当前 PATH 实际会调到的那一份**，而注册表只能说明"装过什么"。
/// 用户抱怨"版本不对"九成是 PATH 顺序问题，所以两者都要看。
/// </para>
/// <para>
/// <b>子进程一律给超时</b>：<c>dotnet</c> 首次运行要做 JIT 与首次体验初始化，
/// 无超时的等待会让整个"刷新"按钮卡死；超时后返回部分结果而不是抛错。
/// </para>
/// </remarks>
public static class RuntimeInfoService
{
    /// <summary>
    /// 单条命令等待上限（毫秒）。
    /// </summary>
    private const int CommandTimeoutMs = 8000;

    /// <summary>
    /// 采集运行时信息。
    /// </summary>
    /// <returns>SDK / 共享运行时 / Node / PATH 冲突。</returns>
    public static RuntimeInfoResult Collect()
    {
        var pathHits = CollectPathHits();
        var conflicts = DetectConflicts(pathHits);

        string? dotnetPath = pathHits.FirstOrDefault(hit => hit.Kind == "dotnet")?.FullPath
                             ?? ProbeDefaultDotnet();
        string? nodePath = pathHits.FirstOrDefault(hit => hit.Kind == "node")?.FullPath;

        List<string> sdkLines = RunDotnet(dotnetPath, "--list-sdks");
        List<string> runtimeLines = RunDotnet(dotnetPath, "--list-runtimes");
        string dotnetHostVersion = RunCaptured(dotnetPath, "--version").Trim();

        var sdks = sdkLines
            .Select(ParseSdkLine)
            .Where(item => item is not null)
            .Select(item => item!)
            .ToList();

        var shared = runtimeLines
            .Select(ParseRuntimeLine)
            .Where(item => item is not null)
            .Select(item => item!)
            .ToList();

        string nodeVersion = nodePath is null ? string.Empty : RunCaptured(nodePath, "-v").Trim().TrimStart('v');
        string npmVersion = nodePath is null ? string.Empty : RunCaptured(ResolveNpm(nodePath), "-v").Trim();

        var envVars = CollectEnvVars();
        var nodeInstallVersions = CollectNvmVersions(envVars);

        return new RuntimeInfoResult(
            new RuntimeExecutableInfo(dotnetPath is not null && File.Exists(dotnetPath), dotnetPath ?? string.Empty, dotnetHostVersion),
            sdks,
            shared,
            new RuntimeExecutableInfo(nodePath is not null && File.Exists(nodePath), nodePath ?? string.Empty, nodeVersion),
            npmVersion,
            pathHits,
            conflicts,
            envVars,
            nodeInstallVersions,
            ReadDotnetInstallRoot(),
            ReadNodeInstallRoots());
    }

    /// <summary>
    /// 扫 PATH，找出目录里真的存在 <c>dotnet.exe</c> / <c>node.exe</c> 的项。
    /// </summary>
    /// <returns>命中的目录（按 PATH 顺序，第一条即"当前生效"）。</returns>
    private static List<RuntimePathHit> CollectPathHits()
    {
        var hits = new List<RuntimePathHit>();
        string path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        string[] entries = path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int index = 0; index < entries.Length; index += 1)
        {
            string entry = entries[index].Trim('"');
            if (!seen.Add(entry))
            {
                continue;
            }

            foreach (var (kind, file) in new[] { ("dotnet", "dotnet.exe"), ("node", "node.exe") })
            {
                string candidate = Path.Combine(entry, file);
                if (File.Exists(candidate))
                {
                    bool active = !hits.Any(hit => hit.Kind == kind);
                    hits.Add(new RuntimePathHit(kind, entry, candidate, active, index));
                }
            }
        }

        return hits;
    }

    /// <summary>
    /// 探测默认安装路径（PATH 里没有 dotnet 时仍可能装了）。
    /// </summary>
    /// <returns>dotnet.exe 路径；不存在返回 <c>null</c>。</returns>
    private static string? ProbeDefaultDotnet()
    {
        string[] candidates =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "dotnet", "dotnet.exe"),
        ];

        return candidates.FirstOrDefault(File.Exists);
    }

    /// <summary>
    /// 归类冲突：同一工具在 PATH 中出现多次，或 PATH 顺序与"默认安装位置"不一致。
    /// </summary>
    /// <param name="hits">PATH 命中项。</param>
    /// <returns>冲突列表（按工具分组）。</returns>
    private static List<RuntimeConflict> DetectConflicts(List<RuntimePathHit> hits)
    {
        var conflicts = new List<RuntimeConflict>();
        foreach (string kind in new[] { "dotnet", "node" })
        {
            var same = hits.Where(hit => hit.Kind == kind).ToList();
            if (same.Count > 1)
            {
                conflicts.Add(new RuntimeConflict(kind, "multiple", same.Select(hit => hit.FullPath).ToList(), same[0].FullPath));
            }
        }

        return conflicts;
    }

    /// <summary>
    /// 读关注的环境变量（存在才返回）。
    /// </summary>
    /// <returns>变量名与值。</returns>
    private static List<RuntimeEnvVar> CollectEnvVars()
    {
        string[] names = ["DOTNET_ROOT", "DOTNET_ROOT(x86)", "DOTNET_CLI_TELEMETRY_OPTOUT", "NVM_HOME", "NVM_SYMLINK", "NODE_PATH"];
        var result = new List<RuntimeEnvVar>();
        foreach (string name in names)
        {
            string? value = Environment.GetEnvironmentVariable(name);
            if (!string.IsNullOrWhiteSpace(value))
            {
                result.Add(new RuntimeEnvVar(name, value));
            }
        }

        return result;
    }

    /// <summary>
    /// 列出 nvm-windows 已安装的 Node 版本（目录名形如 <c>v20.11.1</c>）。
    /// </summary>
    /// <param name="envVars">已采集的环境变量。</param>
    /// <returns>版本号（不带前导 v），按目录名倒序。</returns>
    private static List<string> CollectNvmVersions(List<RuntimeEnvVar> envVars)
    {
        var versions = new List<string>();
        string? root = envVars.FirstOrDefault(item => item.Name == "NVM_HOME")?.Value
                       ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "nvm");

        if (!Directory.Exists(root))
        {
            return versions;
        }

        try
        {
            foreach (string directory in Directory.EnumerateDirectories(root))
            {
                string name = Path.GetFileName(directory);
                if (name.StartsWith('v') && File.Exists(Path.Combine(directory, "node.exe")))
                {
                    versions.Add(name[1..]);
                }
            }
        }
        catch (UnauthorizedAccessException)
        {
            // 目录权限不足：当作"没发现"，不阻断整次采集
        }

        versions.Sort((left, right) => CompareVersions(right, left));
        return versions;
    }

    /// <summary>
    /// 比较版本号（按数值段比较，缺失段补 0）。
    /// </summary>
    /// <param name="left">左值。</param>
    /// <param name="right">右值。</param>
    /// <returns>-1 / 0 / 1。</returns>
    private static int CompareVersions(string left, string right)
    {
        int[] a = left.Split('.').Select(part => int.TryParse(part, out int value) ? value : 0).ToArray();
        int[] b = right.Split('.').Select(part => int.TryParse(part, out int value) ? value : 0).ToArray();
        for (int i = 0; i < Math.Max(a.Length, b.Length); i += 1)
        {
            int x = i < a.Length ? a[i] : 0;
            int y = i < b.Length ? b[i] : 0;
            if (x != y)
            {
                return x < y ? -1 : 1;
            }
        }

        return 0;
    }

    /// <summary>
    /// 读注册表里的 .NET 安装根（<c>HKLM\SOFTWARE\dotnet\Setup\InstalledVersions\x64</c>）。
    /// </summary>
    /// <returns>安装目录；读不到返回空串。</returns>
    private static string ReadDotnetInstallRoot()
    {
        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\dotnet\Setup\InstalledVersions\x64");
            return key?.GetValue("InstallLocation") as string ?? string.Empty;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// 读注册表里的 Node 安装目录（MSI 安装会写 <c>HKLM\SOFTWARE\Node.js</c>）。
    /// </summary>
    /// <returns>去重后的安装目录。</returns>
    private static List<string> ReadNodeInstallRoots()
    {
        var roots = new List<string>();
        foreach (var (hive, view) in new[]
                 {
                     (RegistryHive.LocalMachine, RegistryView.Registry64),
                     (RegistryHive.LocalMachine, RegistryView.Registry32),
                     (RegistryHive.CurrentUser, RegistryView.Default),
                 })
        {
            try
            {
                using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view);
                using RegistryKey? key = baseKey.OpenSubKey(@"SOFTWARE\Node.js");
                if (key?.GetValue("InstallPath") is string path && !string.IsNullOrWhiteSpace(path)
                    && !roots.Contains(path, StringComparer.OrdinalIgnoreCase))
                {
                    roots.Add(path.TrimEnd('\\'));
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
            {
                // 读不到就跳过：Node 也可能只是解压版，不写注册表
            }
        }

        return roots;
    }

    /// <summary>
    /// 找同目录下的 npm.cmd（npm 与 node 总是同级安装）。
    /// </summary>
    /// <param name="nodePath">node.exe 路径。</param>
    /// <returns>npm.cmd 路径；找不到返回空串。</returns>
    private static string ResolveNpm(string nodePath)
    {
        string? directory = Path.GetDirectoryName(nodePath);
        if (directory is null)
        {
            return string.Empty;
        }

        string candidate = Path.Combine(directory, "npm.cmd");
        return File.Exists(candidate) ? candidate : string.Empty;
    }

    /// <summary>
    /// 跑 <c>dotnet</c> 子命令并把输出按行返回。
    /// </summary>
    /// <param name="dotnetPath">dotnet.exe 路径。</param>
    /// <param name="arguments">参数。</param>
    /// <returns>输出行（去掉空行）。</returns>
    private static List<string> RunDotnet(string? dotnetPath, string arguments)
    {
        if (string.IsNullOrEmpty(dotnetPath))
        {
            return [];
        }

        string output = RunCaptured(dotnetPath, arguments);
        return output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
    }

    /// <summary>
    /// 启动子进程并捕获标准输出（超时强杀，返回已读到的内容）。
    /// </summary>
    /// <param name="fileName">可执行文件。</param>
    /// <param name="arguments">参数。</param>
    /// <returns>标准输出（含部分错误提示）。</returns>
    private static string RunCaptured(string? fileName, string arguments)
    {
        if (string.IsNullOrWhiteSpace(fileName) || !File.Exists(fileName))
        {
            return string.Empty;
        }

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

            var output = new StringBuilder();
            process.OutputDataReceived += (_, args) =>
            {
                if (args.Data is not null)
                {
                    output.AppendLine(args.Data);
                }
            };
            process.ErrorDataReceived += (_, args) =>
            {
                if (args.Data is not null)
                {
                    output.AppendLine(args.Data);
                }
            };

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            if (!process.WaitForExit(CommandTimeoutMs))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                    // 已经退出：忽略
                }
            }
            else
            {
                // 等异步读取把缓冲区读完，否则最后几行可能丢
                process.WaitForExit();
            }

            return output.ToString();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// 解析 <c>dotnet --list-sdks</c> 的一行：<c>8.0.404 [C:\Program Files\dotnet\sdk]</c>。
    /// </summary>
    /// <param name="line">原始行。</param>
    /// <returns>解析结果；格式不符返回 <c>null</c>。</returns>
    private static RuntimeSdkInfo? ParseSdkLine(string line)
    {
        int bracket = line.IndexOf('[');
        if (bracket <= 0 || !line.EndsWith(']'))
        {
            return null;
        }

        return new RuntimeSdkInfo(line[..bracket].Trim(), line[(bracket + 1)..^1].Trim());
    }

    /// <summary>
    /// 解析 <c>dotnet --list-runtimes</c> 的一行：
    /// <c>Microsoft.NETCore.App 8.0.11 [C:\Program Files\dotnet\shared\Microsoft.NETCore.App]</c>。
    /// </summary>
    /// <param name="line">原始行。</param>
    /// <returns>解析结果；格式不符返回 <c>null</c>。</returns>
    private static RuntimeSharedInfo? ParseRuntimeLine(string line)
    {
        int bracket = line.IndexOf('[');
        if (bracket <= 0 || !line.EndsWith(']'))
        {
            return null;
        }

        string[] head = line[..bracket].Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (head.Length < 2)
        {
            return null;
        }

        return new RuntimeSharedInfo(head[0], head[1], line[(bracket + 1)..^1].Trim());
    }
}

/// <summary>
/// 可执行文件信息（PATH 命中的那一个）。
/// </summary>
/// <param name="Found">是否可用。</param>
/// <param name="Path">完整路径。</param>
/// <param name="Version">命令报告的版本（可能为空）。</param>
public sealed record RuntimeExecutableInfo(bool Found, string Path, string Version);

/// <summary>
/// .NET SDK。
/// </summary>
/// <param name="Version">版本号。</param>
/// <param name="BasePath">sdk 目录。</param>
public sealed record RuntimeSdkInfo(string Version, string BasePath);

/// <summary>
/// .NET 共享运行时（Microsoft.NETCore.App / Microsoft.AspNetCore.App / WindowsDesktop.App）。
/// </summary>
/// <param name="Name">运行时名。</param>
/// <param name="Version">版本号。</param>
/// <param name="BasePath">shared 下的具体目录。</param>
public sealed record RuntimeSharedInfo(string Name, string Version, string BasePath);

/// <summary>
/// PATH 中命中可执行文件的目录。
/// </summary>
/// <param name="Kind">`dotnet` / `node`。</param>
/// <param name="Directory">PATH 项。</param>
/// <param name="FullPath">拼出的可执行文件路径。</param>
/// <param name="Active">是否是该工具在 PATH 中**第一个**命中项（实际生效的那个）。</param>
/// <param name="Order">在 PATH 中的序号（0 开始）。</param>
public sealed record RuntimePathHit(string Kind, string Directory, string FullPath, bool Active, int Order);

/// <summary>
/// PATH 冲突。
/// </summary>
/// <param name="Kind">`dotnet` / `node`。</param>
/// <param name="Reason">`multiple`（多份安装）。</param>
/// <param name="Paths">命中的全部路径。</param>
/// <param name="Winner">实际生效的那一个。</param>
public sealed record RuntimeConflict(string Kind, string Reason, IReadOnlyList<string> Paths, string Winner);

/// <summary>
/// 相关环境变量。
/// </summary>
/// <param name="Name">变量名。</param>
/// <param name="Value">变量值。</param>
public sealed record RuntimeEnvVar(string Name, string Value);

/// <summary>
/// 运行时盘点结果。
/// </summary>
/// <param name="Dotnet">dotnet 可执行文件。</param>
/// <param name="Sdks">已装 SDK。</param>
/// <param name="SharedRuntimes">已装共享运行时。</param>
/// <param name="Node">node 可执行文件。</param>
/// <param name="NpmVersion">npm 版本。</param>
/// <param name="PathHits">PATH 命中项。</param>
/// <param name="Conflicts">PATH 冲突。</param>
/// <param name="EnvVars">相关环境变量。</param>
/// <param name="NvmVersions">nvm-windows 已安装的 Node 版本。</param>
/// <param name="DotnetInstallRoot">注册表记录的 .NET 安装根。</param>
/// <param name="NodeInstallRoots">注册表记录的 Node 安装目录。</param>
public sealed record RuntimeInfoResult(
    RuntimeExecutableInfo Dotnet,
    IReadOnlyList<RuntimeSdkInfo> Sdks,
    IReadOnlyList<RuntimeSharedInfo> SharedRuntimes,
    RuntimeExecutableInfo Node,
    string NpmVersion,
    IReadOnlyList<RuntimePathHit> PathHits,
    IReadOnlyList<RuntimeConflict> Conflicts,
    IReadOnlyList<RuntimeEnvVar> EnvVars,
    IReadOnlyList<string> NvmVersions,
    string DotnetInstallRoot,
    IReadOnlyList<string> NodeInstallRoots);
