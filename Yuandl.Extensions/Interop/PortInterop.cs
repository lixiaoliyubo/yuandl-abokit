using System.Runtime.InteropServices;

namespace Yuandl.Extensions.Interop;

/// <summary>
/// 端口管理页用到的 Win32 / NT 入口（TCP 连接表 + 远程进程命令行读取）。
/// </summary>
/// <remarks>
/// <para>
/// 与 <see cref="NativeMethods"/> 同属"P/Invoke 集中放置、便于审计"的约定，
/// 单独成文件只是因为本组调用带一套自定义结构体（<c>MIB_TCPROW_OWNER_PID</c>、
/// <c>PROCESS_BASIC_INFORMATION</c> 等），与窗口/托盘那组互不相干。
/// </para>
/// <para>
/// <b>这组调用的两处关键设计</b>：
/// </para>
/// <list type="number">
/// <item><b>端口 → 进程 ID</b>：一次 <c>GetExtendedTcpTable</c> 拿到全表
///       （本地地址 / 端口 / 状态 / 拥有者 PID），避免逐端口 spawn
///       <c>netstat -ano</c> 解析文本（端口多时是几十次进程创建）。</item>
/// <item><b>进程命令行</b>：**刻意不引 <c>System.Management</c> 包**（与"系统优化"页同一决策），
///       按项目既定策略"WMI → BCL + Win32 API"，改读目标进程 PEB 里的
///       <c>RTL_USER_PROCESS_PARAMETERS.CommandLine</c>。</item>
/// </list>
/// <para>
/// ⚠️ <c>NtQueryInformationProcess</c> 属 NT 原生接口（签名长期稳定但非公开文档）。
/// 所有读取路径都做了容错：拿不到就返回空串/空值，绝不让页面因此崩掉。
/// </para>
/// </remarks>
internal static class PortInterop
{
    // ------------------------------------------------------------------
    // TCP 连接表（iphlpapi）
    // ------------------------------------------------------------------

    /// <summary>
    /// 地址族：IPv4。
    /// </summary>
    public const int AF_INET = 2;

    /// <summary>
    /// 地址族：IPv6。
    /// </summary>
    public const int AF_INET6 = 23;

    /// <summary>
    /// <c>TCP_TABLE_CLASS</c>：列出所有 TCP 端点并带拥有者 PID。
    /// </summary>
    public const int TCP_TABLE_OWNER_PID_ALL = 5;

    /// <summary>
    /// MIB_TCP_STATE：监听。
    /// </summary>
    public const int MIB_TCP_STATE_LISTEN = 2;

    /// <summary>
    /// 查询成功。
    /// </summary>
    public const int NO_ERROR = 0;

    /// <summary>
    /// 缓冲区不足（表示还需要 <paramref name="size"/> 字节）。
    /// </summary>
    public const int ERROR_INSUFFICIENT_BUFFER = 122;

    [DllImport("iphlpapi.dll", SetLastError = true)]
    public static extern int GetExtendedTcpTable(
        IntPtr pTcpTable,
        ref int pdwSize,
        [MarshalAs(UnmanagedType.Bool)] bool bOrder,
        int ulAf,
        int tableClass,
        int reserved);

    // ------------------------------------------------------------------
    // 远程进程读取（kernel32 + ntdll）
    // ------------------------------------------------------------------

    public const int PROCESS_QUERY_INFORMATION = 0x0400;
    public const int PROCESS_VM_READ = 0x0010;

    /// <summary>
    /// <c>PROCESSINFOCLASS</c>：进程基本信息（含 PEB 地址）。
    /// </summary>
    public const int ProcessBasicInformation = 0;

    /// <summary>
    /// <c>PROCESSINFOCLASS</c>：32 位（WOW64）进程的 PEB 地址。
    /// </summary>
    public const int ProcessWow64Information = 26;

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern IntPtr OpenProcess(int dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ReadProcessMemory(
        IntPtr hProcess,
        IntPtr lpBaseAddress,
        byte[] lpBuffer,
        int dwSize,
        out int lpNumberOfBytesRead);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool CloseHandle(IntPtr hObject);

    /// <summary>
    /// 目标进程是否运行在 WOW64（32 位子系统）下。
    /// </summary>
    /// <remarks>
    /// 调用方为 32 位进程时该函数恒返回 <c>true</c>（MSDN 明示），
    /// 因此本工程只在 64 位宿主下使用它，并由调用方先判 <see cref="Is64BitHost"/>。
    /// </remarks>
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWow64Process(IntPtr hProcess, [MarshalAs(UnmanagedType.Bool)] out bool wow64Process);

    [DllImport("ntdll.dll")]
    public static extern int NtQueryInformationProcess(
        IntPtr processHandle,
        int processInformationClass,
        ref PROCESS_BASIC_INFORMATION processInformation,
        int processInformationLength,
        out int returnLength);

    /// <summary>
    /// 查询 <c>ProcessWow64Information</c>：只回一个指针宽度值。
    /// </summary>
    [DllImport("ntdll.dll")]
    public static extern int NtQueryInformationProcessPtr(
        IntPtr processHandle,
        int processInformationClass,
        out IntPtr processInformation,
        int processInformationLength,
        out int returnLength);

    /// <summary>
    /// 当前宿主是否为 64 位进程（决定读 PEB 时用哪套偏移）。
    /// </summary>
    public static bool Is64BitHost => IntPtr.Size == 8;

    /// <summary>
    /// <c>PROCESS_BASIC_INFORMATION</c>。
    /// </summary>
    /// <remarks>
    /// 原结构中 <c>ExitStatus</c> 是 4 字节 <c>NTSTATUS</c>，后面紧跟 <c>PPEB</c> 指针；
    /// 64 位下中间有 4 字节填充。这里把 <c>ExitStatus</c> 也声明成 <see cref="IntPtr"/>，
    /// 让 32/64 位都能对齐到正确的 <c>PebBaseAddress</c> —— 这是常见做法，
    /// 代价是 32 位下缓冲区多出 4 字节（无害，内核只写实际长度）。
    /// </remarks>
    [StructLayout(LayoutKind.Sequential)]
    public struct PROCESS_BASIC_INFORMATION
    {
        /// <summary>
        /// 占位：NTSTATUS + 对齐填充。
        /// </summary>
        public IntPtr ExitStatus;

        /// <summary>
        /// 目标进程的 PEB 地址（原生位宽）。
        /// </summary>
        public IntPtr PebBaseAddress;

        /// <summary>
        /// 亲和性掩码。
        /// </summary>
        public IntPtr AffinityMask;

        /// <summary>
        /// 基础优先级。
        /// </summary>
        public IntPtr BasePriority;

        /// <summary>
        /// 唯一进程 ID。
        /// </summary>
        public IntPtr UniqueProcessId;

        /// <summary>
        /// 父进程 ID。
        /// </summary>
        public IntPtr InheritedFromUniqueProcessId;
    }
}
