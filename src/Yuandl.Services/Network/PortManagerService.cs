// 【模块】src/Yuandl.Services/Network/PortManagerService.cs
// 【前端入口】经宿主桥接 NativeBridge.PortManager 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Diagnostics;
using System.IO;

namespace Yuandl.Services.Network;

/// <summary>
/// 一条端口占用信息。
/// </summary>
/// <remarks>
/// <c>MemoryUsageFormatted</c> 之类的<b>纯展示格式</b>由前端实现，
/// 本类只回原始字节数。
/// </remarks>
internal sealed class PortInfo
{
    /// <summary>
    /// 端口号。
    /// </summary>
    public int Port { get; set; }

    /// <summary>
    /// 本地地址（如 <c>0.0.0.0</c>、<c>127.0.0.1</c>、<c>::</c>）。
    /// </summary>
    public string Address { get; set; } = string.Empty;

    /// <summary>
    /// 协议。只枚举 TCP，故恒为 <c>TCP</c>。
    /// </summary>
    public string Protocol { get; set; } = "TCP";

    /// <summary>
    /// 占用进程 ID。
    /// </summary>
    public int ProcessId { get; set; }

    /// <summary>
    /// 进程名。
    /// </summary>
    public string ProcessName { get; set; } = string.Empty;

    /// <summary>
    /// 可执行文件完整路径（权限不足时为空）。
    /// </summary>
    public string ProcessPath { get; set; } = string.Empty;

    /// <summary>
    /// 工作目录（语义：可执行文件所在目录，见服务类备注）。
    /// </summary>
    public string WorkingDirectory { get; set; } = string.Empty;

    /// <summary>
    /// 进程启动命令行（读不到时为空）。
    /// </summary>
    public string CommandLine { get; set; } = string.Empty;

    /// <summary>
    /// 进程启动时间，<c>yyyy-MM-dd HH:mm:ss</c>（取不到时为空）。
    /// </summary>
    public string StartTime { get; set; } = string.Empty;

    /// <summary>
    /// 内存占用（字节）。
    /// </summary>
    public long MemoryUsage { get; set; }

    /// <summary>
    /// 服务类型（见 <see cref="PortManagerService.DetectServiceType"/>）。
    /// </summary>
    public string ServiceType { get; set; } = string.Empty;

    /// <summary>
    /// 是否系统进程。
    /// </summary>
    public bool IsSystemProcess { get; set; }

    /// <summary>
    /// 描述文案（<c>{ServiceType} Service</c> 或 <c>{Name} Process</c>）。
    /// </summary>
    public string Description { get; set; } = string.Empty;
}

/// <summary>
/// 端口管理服务：枚举活动端口、定位占用进程、停止 / 重启进程、强制释放端口。
/// </summary>
/// <remarks>
/// <para>
/// <b>实现要点</b>：
/// </para>
/// <list type="number">
/// <item><b>端口 → PID 走内核表</b>：<c>GetExtendedTcpTable</c> 一次拿全表
///       （见 <see cref="TcpEndpointTable"/>），PID 来自内核，
///       不做文本解析（<c>Contains(":{port} ")</c> 会把**连接行**的端口误命中）。</item>
/// <item><b>命令行读 PEB</b>（见 <see cref="ProcessCommandLine"/>）：
///       系统进程/其它用户进程都读不到，留空。</item>
/// <item><b>停止进程返回 <c>process.HasExited</c></b>（杀了之后等一小会儿再读），
///       保证真杀成功时页面提示"已停止"。</item>
/// <item><b>单条字段失败不丢整条端口</b>：逐字段容错，取不到就留空
///       （<c>StartTime</c> 对系统进程确实可能抛）。</item>
/// </list>
/// <para>
/// <b>枚举范围</b>：<c>Protocol</c> 恒为 <c>TCP</c> —— 只枚举 TCP 监听器与连接
/// （不擅自加 UDP，否则列表内容会变）。
/// </para>
/// </remarks>
internal sealed class PortManagerService
{
    /// <summary>
    /// 枚举全部活动端口（监听器优先，按端口号升序）。
    /// </summary>
    /// <returns>按端口号升序的端口信息列表，同端口只保留一条。</returns>
    public List<PortInfo> GetAllActivePorts()
    {
        var result = new List<PortInfo>();
        var processCache = new Dictionary<int, Process?>();
        var seen = new HashSet<int>();

        foreach (TcpEndpoint endpoint in TcpEndpointTable.QueryAll())
        {
            // 协议恒为 TCP，用端口集合去重即可
            if (!seen.Add(endpoint.Port))
            {
                continue;
            }

            PortInfo? info = Describe(endpoint, processCache);
            if (info is not null)
            {
                result.Add(info);
            }
        }

        // LINQ 的 OrderBy 是稳定排序，同端口的多条记录保持"先到者胜"的相对次序
        return result.OrderBy(p => p.Port).ToList();
    }

    /// <summary>
    /// 停止指定进程。
    /// </summary>
    /// <param name="processId">进程 ID。</param>
    /// <returns>进程是否已退出。</returns>
    public bool StopProcess(int processId)
    {
        try
        {
            using Process? process = Process.GetProcessById(processId);
            if (process is null)
            {
                return false;
            }

            process.Kill();

            // 返回 HasExited 而非其反，保证提示方向正确
            return process.WaitForExit(3000) && process.HasExited;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 通过 <c>cmd /c</c> 启动一个命令行（可见窗口、不重定向）。
    /// </summary>
    /// <param name="commandLine">命令行。</param>
    /// <param name="workingDirectory">工作目录。</param>
    /// <returns>进程成功启动返回 true；启动失败或异常返回 false。</returns>
    public bool StartProcess(string commandLine, string workingDirectory)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c {commandLine}",
                WorkingDirectory = workingDirectory,
                UseShellExecute = true,
                CreateNoWindow = false,
                WindowStyle = ProcessWindowStyle.Normal,
            };

            using Process? process = Process.Start(startInfo);
            return process is not null;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 重启指定进程：杀掉后用原可执行文件路径重新拉起；拿不到路径时退回命令行方式。
    /// </summary>
    /// <param name="processId">进程 ID。</param>
    /// <param name="commandLine">命令行（备用）。</param>
    /// <param name="workingDirectory">工作目录（备用）。</param>
    /// <returns>停止并重新拉起成功返回 true；任一步失败返回 false。</returns>
    public bool RestartProcess(int processId, string commandLine, string workingDirectory)
    {
        try
        {
            string originalPath;
            string originalWorkingDirectory;
            using (Process process = Process.GetProcessById(processId))
            {
                originalPath = GetMainModulePath(process);
                originalWorkingDirectory = GetWorkingDirectory(originalPath);
            }

            if (!StopProcess(processId))
            {
                return false;
            }

            if (!string.IsNullOrEmpty(originalPath))
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = originalPath,
                    WorkingDirectory = string.IsNullOrEmpty(originalWorkingDirectory)
                        ? workingDirectory
                        : originalWorkingDirectory,
                    UseShellExecute = true,
                    CreateNoWindow = false,
                    WindowStyle = ProcessWindowStyle.Normal,
                };

                using Process? restarted = Process.Start(startInfo);
                return restarted is not null;
            }

            return !string.IsNullOrEmpty(commandLine) && StartProcess(commandLine, workingDirectory);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 强制释放端口：找到占用者并结束它。
    /// </summary>
    /// <param name="port">端口号。</param>
    /// <returns>找到占用进程且成功结束它返回 true；无占用或失败返回 false。</returns>
    public bool KillPort(int port)
    {
        int processId = TcpEndpointTable.QueryAll()
            .Where(e => e.Port == port)
            .Select(e => e.ProcessId)
            .FirstOrDefault();

        return processId > 0 && StopProcess(processId);
    }

    /// <summary>
    /// 拼装一条端口信息；进程已消失时返回 <c>null</c>（该端口不展示）。
    /// </summary>
    /// <param name="endpoint">内核表中的一条 TCP 端点。</param>
    /// <param name="cache">PID → 进程对象的缓存，跨条目复用。</param>
    /// <returns>拼装好的端口信息；进程已退出时返回 <c>null</c>。</returns>
    private static PortInfo? Describe(TcpEndpoint endpoint, Dictionary<int, Process?> cache)
    {
        Process? process;
        if (!cache.TryGetValue(endpoint.ProcessId, out process))
        {
            try
            {
                process = Process.GetProcessById(endpoint.ProcessId);
            }
            catch
            {
                process = null;
            }

            cache[endpoint.ProcessId] = process;
        }

        if (process is null)
        {
            return null;
        }

        string name = SafeProcessName(process);
        string path = GetMainModulePath(process);
        string serviceType = DetectServiceType(name, path);

        return new PortInfo
        {
            Port = endpoint.Port,
            Address = endpoint.Address,
            Protocol = "TCP",
            ProcessId = endpoint.ProcessId,
            ProcessName = name,
            ProcessPath = path,
            WorkingDirectory = GetWorkingDirectory(path),
            CommandLine = ProcessCommandLine.Read(endpoint.ProcessId),
            StartTime = SafeStartTime(process),
            MemoryUsage = SafeMemory(process),
            ServiceType = serviceType,
            IsSystemProcess = IsSystemProcessName(name),
            Description = serviceType == "Application" ? $"{name} Process" : $"{serviceType} Service",
        };
    }

    /// <summary>
    /// 按进程名与路径识别服务类型。
    /// </summary>
    /// <param name="processName">进程名。</param>
    /// <param name="processPath">可执行文件路径。</param>
    /// <returns>服务类型标识；路径为空时为 <c>Unknown</c>，未命中规则时为 <c>Application</c>。</returns>
    public static string DetectServiceType(string processName, string? processPath)
    {
        if (string.IsNullOrEmpty(processPath))
        {
            return "Unknown";
        }

        string lowerPath = processPath.ToLowerInvariant();
        string lowerName = processName.ToLowerInvariant();

        if (lowerName.Contains("node")) return "Node.js";
        if (lowerName.Contains("python") || lowerName.Contains("pythonw")) return "Python";
        if (lowerName.Contains("dotnet") || lowerName.Contains(".net")) return ".NET";
        if (lowerName.Contains("java")) return "Java";
        if (lowerName.Contains("docker")) return "Docker";
        if (lowerName.Contains("nginx")) return "Nginx";
        if (lowerName.Contains("apache") || lowerName.Contains("httpd")) return "Apache";
        if (lowerName.Contains("iis") || lowerName.Contains("w3wp")) return "IIS";
        if (lowerName.Contains("mysql")) return "MySQL";
        if (lowerName.Contains("postgres") || lowerName.Contains("psql")) return "PostgreSQL";
        if (lowerName.Contains("redis")) return "Redis";
        if (lowerName.Contains("mongodb") || lowerName.Contains("mongod")) return "MongoDB";
        if (lowerName.Contains("sqlservr") || lowerName.Contains("sqlserver")) return "SQL Server";
        if (lowerName.Contains("chrome") || lowerName.Contains("msedge")) return "Browser";
        if (lowerName.Contains("code") || lowerName.Contains("idea") || lowerName.Contains("vscode")) return "IDE";
        if (lowerPath.Contains("node_modules")) return "Node.js";
        if (lowerPath.Contains("venv") || lowerPath.Contains("env")) return "Python";

        return "Application";
    }

    /// <summary>
    /// 系统进程名单。
    /// </summary>
    /// <param name="processName">进程名。</param>
    /// <returns>命中系统进程名单（大小写不敏感）返回 true。</returns>
    public static bool IsSystemProcessName(string processName)
    {
        string lower = processName.ToLowerInvariant();
        string[] systemProcesses = { "system", "services", "svchost", "lsass", "wininit", "csrss", "smss", "winlogon" };
        return systemProcesses.Any(lower.Contains);
    }

    /// <summary>
    /// 取进程主模块路径（权限不足返回空串）。
    /// </summary>
    /// <param name="process">目标进程。</param>
    /// <returns>可执行文件完整路径；无权限或已退出时为空串。</returns>
    private static string GetMainModulePath(Process process)
    {
        try
        {
            return process.MainModule?.FileName ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// 工作目录。
    /// </summary>
    /// <remarks>
    /// <b>刻意语义</b>：工作目录取「可执行文件所在目录」——
    /// <c>Process.StartInfo.WorkingDirectory</c> 只能访问由当前代码启动的进程，
    /// 因此这里<b>不</b>去读 PEB 里的真实 CWD。
    /// </remarks>
    /// <param name="processPath">可执行文件完整路径。</param>
    /// <returns>可执行文件所在目录；路径为空或目录不存在时为空串。</returns>
    private static string GetWorkingDirectory(string processPath)
    {
        try
        {
            if (string.IsNullOrEmpty(processPath))
            {
                return string.Empty;
            }

            string? directory = Path.GetDirectoryName(processPath);
            return !string.IsNullOrEmpty(directory) && Directory.Exists(directory) ? directory : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// 启动时间；取不到时留空（逐字段容错，不丢整条端口记录）。
    /// </summary>
    /// <param name="process">目标进程。</param>
    /// <returns><c>yyyy-MM-dd HH:mm:ss</c> 格式的启动时间；取不到时为空串。</returns>
    private static string SafeStartTime(Process process)
    {
        try
        {
            return process.StartTime.ToString("yyyy-MM-dd HH:mm:ss");
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// 工作集内存；取不到时按 0 计。
    /// </summary>
    /// <param name="process">目标进程。</param>
    /// <returns>工作集字节数；读取失败返回 0。</returns>
    private static long SafeMemory(Process process)
    {
        try
        {
            return process.WorkingSet64;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    /// 进程名；取不到时留空。
    /// </summary>
    /// <param name="process">目标进程。</param>
    /// <returns>不带扩展名的进程名；读取失败返回空串。</returns>
    private static string SafeProcessName(Process process)
    {
        try
        {
            return process.ProcessName;
        }
        catch
        {
            return string.Empty;
        }
    }
}
