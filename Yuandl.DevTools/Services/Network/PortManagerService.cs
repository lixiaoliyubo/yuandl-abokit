using System.Diagnostics;
using System.IO;

namespace Yuandl.DevTools.Services.Network;

/// <summary>
/// 一条端口占用信息（对应旧工程 <c>Yuandl.Entity.VMModel.PortInfoItem</c>）。
/// </summary>
/// <remarks>
/// 字段与旧 VM 模型一一对应，仅少了 <c>MemoryUsageFormatted</c>：
/// 那是<b>纯展示格式</b>（旧版 <c>FileHelper.FormatSize</c>），按项目既定判据
/// "纯逻辑 Helper → 前端实现"，改由 Vue 用同一套 <c>0.##</c> 规则算，宿主只回原始字节数。
/// </remarks>
internal sealed class PortInfo
{
    /// <summary>端口号。</summary>
    public int Port { get; set; }

    /// <summary>本地地址（如 <c>0.0.0.0</c>、<c>127.0.0.1</c>、<c>::</c>）。</summary>
    public string Address { get; set; } = string.Empty;

    /// <summary>协议。旧版只枚举 TCP，故恒为 <c>TCP</c>。</summary>
    public string Protocol { get; set; } = "TCP";

    /// <summary>占用进程 ID。</summary>
    public int ProcessId { get; set; }

    /// <summary>进程名。</summary>
    public string ProcessName { get; set; } = string.Empty;

    /// <summary>可执行文件完整路径（权限不足时为空）。</summary>
    public string ProcessPath { get; set; } = string.Empty;

    /// <summary>工作目录（旧版语义：可执行文件所在目录，见服务类备注）。</summary>
    public string WorkingDirectory { get; set; } = string.Empty;

    /// <summary>进程启动命令行（读不到时为空）。</summary>
    public string CommandLine { get; set; } = string.Empty;

    /// <summary>进程启动时间，<c>yyyy-MM-dd HH:mm:ss</c>（取不到时为空）。</summary>
    public string StartTime { get; set; } = string.Empty;

    /// <summary>内存占用（字节）。</summary>
    public long MemoryUsage { get; set; }

    /// <summary>服务类型（见 <see cref="PortManagerService.DetectServiceType"/>）。</summary>
    public string ServiceType { get; set; } = string.Empty;

    /// <summary>是否系统进程。</summary>
    public bool IsSystemProcess { get; set; }

    /// <summary>描述文案（<c>{ServiceType} Service</c> 或 <c>{Name} Process</c>）。</summary>
    public string Description { get; set; } = string.Empty;
}

/// <summary>
/// 端口管理服务：枚举活动端口、定位占用进程、停止 / 重启进程、强制释放端口。
/// </summary>
/// <remarks>
/// <para>
/// 迁移自旧工程 <c>Yuandl.Extensions/Services/PortManagerService.cs</c>（560 行）与
/// <c>PortManagerPageViewModel</c>：<b>服务类型映射表、系统进程名单、描述文案、
/// "工作目录 = 可执行文件所在目录"的语义全部逐条保留</b>。
/// </para>
/// <para>
/// <b>差异（已登记，逐条）</b>：
/// </para>
/// <list type="number">
/// <item><b>端口 → PID 改走内核表</b>：旧版对每个端口 spawn 一次 <c>netstat -ano</c> 并解析文本，
///       匹配方式是 <c>line.Contains(":{port} ")</c> —— 这会把**连接行**的端口误命中，
///       返回的 PID 可能是错的。现用 <c>GetExtendedTcpTable</c> 一次拿全表
///       （见 <see cref="TcpEndpointTable"/>），PID 来自内核，且去掉了几十次进程创建。</item>
/// <item><b>命令行改读 PEB</b>：旧版用 WMI <c>Win32_Process.CommandLine</c>；新工程不引
///       <c>System.Management</c>，改读目标进程 PEB（见 <see cref="ProcessCommandLine"/>）。
///       两者的可读范围一致（系统进程/其它用户进程都读不到，留空），差异仅在实现路径。</item>
/// <item><b>停止进程的返回值修正</b>：旧版 <c>StopProcessAsync</c> 在 <c>Kill()</c> 之后
///       <c>await Task.Delay(100)</c> 再返回 <c>!process.HasExited</c> ——
///       真杀成功时 <c>HasExited</c> 为真，于是返回 <c>false</c>，页面提示"停止进程失败"；
///       而杀不掉时反而回 <c>true</c> 提示"已停止"。**提示是反的**。
///       新版改为返回 <c>process.HasExited</c>（杀了之后等一小会儿再读）。</item>
/// <item><b>单条字段失败不再丢整条端口</b>：旧版把 <c>process.StartTime</c> 等一系列取值
///       放在构造 <c>PortInfoItem</c> 的同一个 <c>try</c> 里，任一抛异常整条记录即被丢弃
///       （<c>StartTime</c> 对系统进程确实可能抛，等于把 PID 4 持有的端口整片抹掉）。
///       新版逐字段容错：取不到就留空。</item>
/// <item><b>去掉旧版的 2 秒空转</b>：旧 <c>RefreshPortsAsync</c> 在设置好状态文案后
///       还有一句 <c>await Task.Delay(2000)</c>，它只让 <c>IsRefreshing</c> 多挂 2 秒
///       （期间手动刷新会被 <c>if (IsRefreshing) return</c> 吞掉），不产出任何可观察结果，
///       故不搬运（与 §6.45 处理同类占位延迟一致）。</item>
/// <item>旧接口里的 <c>GetPortsByProcessNameAsync</c> / <c>GetPortsByRangeAsync</c> /
///       <c>GetPortInfoAsync</c> 页面从未调用（筛选是前端做的），不搬运。</item>
/// </list>
/// <para>
/// <b>刻意保留的旧语义</b>：<c>Protocol</c> 恒为 <c>TCP</c> —— 旧版只枚举 TCP 监听器与连接，
/// <c>PortInfoItem.Protocol</c> 虽写成"TCP/UDP"，实现里 UDP 从未被采集过。
/// 新版保持同样范围（不擅自加 UDP，否则列表内容会变）。
/// </para>
/// </remarks>
internal sealed class PortManagerService
{
    /// <summary>
    /// 枚举全部活动端口（监听器优先，按端口号升序）。
    /// </summary>
    public List<PortInfo> GetAllActivePorts()
    {
        var result = new List<PortInfo>();
        var processCache = new Dictionary<int, Process?>();
        var seen = new HashSet<int>();

        foreach (TcpEndpoint endpoint in TcpEndpointTable.QueryAll())
        {
            // 旧版按 (端口, 协议) 去重，先到者胜 —— 协议恒为 TCP，故用端口集合即可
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

            // 旧版这里是 Task.Delay(100) + 「!HasExited」（返回值是反的，见类备注差异 3）
            return process.WaitForExit(3000) && process.HasExited;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>通过 <c>cmd /c</c> 启动一个命令行（与旧版一致：可见窗口、不重定向）。</summary>
    /// <param name="commandLine">命令行。</param>
    /// <param name="workingDirectory">工作目录。</param>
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

    /// <summary>强制释放端口：找到占用者并结束它。</summary>
    /// <param name="port">端口号。</param>
    public bool KillPort(int port)
    {
        int processId = TcpEndpointTable.QueryAll()
            .Where(e => e.Port == port)
            .Select(e => e.ProcessId)
            .FirstOrDefault();

        return processId > 0 && StopProcess(processId);
    }

    /// <summary>拼装一条端口信息；进程已消失时返回 <c>null</c>（该端口不展示，与旧版同）。</summary>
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
    /// 按进程名与路径识别服务类型（逐行搬运旧版的判断顺序与关键字）。
    /// </summary>
    /// <param name="processName">进程名。</param>
    /// <param name="processPath">可执行文件路径。</param>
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

    /// <summary>系统进程名单（逐字搬运旧版）。</summary>
    /// <param name="processName">进程名。</param>
    public static bool IsSystemProcessName(string processName)
    {
        string lower = processName.ToLowerInvariant();
        string[] systemProcesses = { "system", "services", "svchost", "lsass", "wininit", "csrss", "smss", "winlogon" };
        return systemProcesses.Any(lower.Contains);
    }

    /// <summary>取进程主模块路径（权限不足返回空串，与旧版一致）。</summary>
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
    /// <b>保留旧版语义</b>：旧服务注释明确写了"<c>Process.StartInfo.WorkingDirectory</c> 只能访问
    /// 由当前代码启动的进程，因此使用进程可执行文件路径的目录作为工作目录"。
    /// 因此这里**刻意不**去读 PEB 里的真实 CWD（那会与旧版显示不一致）。
    /// </remarks>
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

    /// <summary>启动时间；取不到时留空（旧版此处抛异常会丢掉整条端口，见类备注差异 4）。</summary>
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

    /// <summary>工作集内存；取不到时按 0 计。</summary>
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

    /// <summary>进程名；取不到时留空。</summary>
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
