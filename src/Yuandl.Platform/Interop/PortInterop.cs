// 【模块】src/Yuandl.Platform/Interop/PortInterop.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System.Runtime.InteropServices;

namespace Yuandl.Platform.Interop;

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
/// <c>NtQueryInformationProcess</c> 属 NT 原生接口（签名长期稳定但非公开文档）。
/// 所有读取路径都做了容错：拿不到就返回空串/空值，绝不让页面因此崩掉。
/// </para>
/// </remarks>
internal static class PortInterop
{
    // TCP 连接表（iphlpapi）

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
    /// 缓冲区不足（表示还需要 <c>size</c> 字节）。
    /// </summary>
    public const int ERROR_INSUFFICIENT_BUFFER = 122;

    /// <summary>
    /// 取 TCP 连接表（一次调用拿到全表，避免逐端口起 <c>netstat</c> 进程）。
    /// </summary>
    /// <param name="pTcpTable">接收表数据的缓冲区；传 <see cref="IntPtr.Zero"/> 时用于探测所需大小。</param>
    /// <param name="pdwSize">缓冲区字节数；缓冲不足时写回所需大小并返回 <see cref="ERROR_INSUFFICIENT_BUFFER"/>。</param>
    /// <param name="bOrder">是否按地址与端口排序。</param>
    /// <param name="ulAf">地址族（<see cref="AF_INET"/> 或 <see cref="AF_INET6"/>）。</param>
    /// <param name="tableClass">表类型，本工程用 <see cref="TCP_TABLE_OWNER_PID_ALL"/>。</param>
    /// <param name="reserved">保留，传 0。</param>
    /// <returns><see cref="NO_ERROR"/> 表示成功，否则为 Win32 错误码。</returns>
    [DllImport("iphlpapi.dll", SetLastError = true)]
    public static extern int GetExtendedTcpTable(
        IntPtr pTcpTable,
        ref int pdwSize,
        [MarshalAs(UnmanagedType.Bool)] bool bOrder,
        int ulAf,
        int tableClass,
        int reserved);

    // 远程进程读取（kernel32 + ntdll）

    /// <summary>
    /// <c>PROCESS_QUERY_INFORMATION</c> —— 读进程基本信息的访问权限。
    /// </summary>
    public const int PROCESS_QUERY_INFORMATION = 0x0400;

    /// <summary>
    /// <c>PROCESS_VM_READ</c> —— 读目标进程内存（取命令行字符串）的访问权限。
    /// </summary>
    public const int PROCESS_VM_READ = 0x0010;

    /// <summary>
    /// <c>PROCESSINFOCLASS</c>：进程基本信息（含 PEB 地址）。
    /// </summary>
    public const int ProcessBasicInformation = 0;

    /// <summary>
    /// <c>PROCESSINFOCLASS</c>：32 位（WOW64）进程的 PEB 地址。
    /// </summary>
    public const int ProcessWow64Information = 26;

    /// <summary>
    /// 打开目标进程并取得句柄（调用方负责 <see cref="CloseHandle"/>）。
    /// </summary>
    /// <param name="dwDesiredAccess">访问权限位组合（本工程用 <see cref="PROCESS_QUERY_INFORMATION"/> | <see cref="PROCESS_VM_READ"/>）。</param>
    /// <param name="bInheritHandle">句柄是否可被子进程继承。</param>
    /// <param name="dwProcessId">目标进程 ID。</param>
    /// <returns>进程句柄；失败（权限不足/进程已退出）返回 <see cref="IntPtr.Zero"/>。</returns>
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern IntPtr OpenProcess(int dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, int dwProcessId);

    /// <summary>
    /// 读目标进程的指定内存区间。
    /// </summary>
    /// <param name="hProcess">目标进程句柄（需 <see cref="PROCESS_VM_READ"/>）。</param>
    /// <param name="lpBaseAddress">起始地址（目标进程地址空间）。</param>
    /// <param name="lpBuffer">接收数据的缓冲区。</param>
    /// <param name="dwSize">要读取的字节数。</param>
    /// <param name="lpNumberOfBytesRead">实际读到的字节数，可能小于 <paramref name="dwSize"/>。</param>
    /// <returns>读取成功返回 <see langword="true"/>。</returns>
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ReadProcessMemory(
        IntPtr hProcess,
        IntPtr lpBaseAddress,
        byte[] lpBuffer,
        int dwSize,
        out int lpNumberOfBytesRead);

    /// <summary>
    /// 关闭内核对象句柄。
    /// </summary>
    /// <param name="hObject">要关闭的句柄。</param>
    /// <returns>关闭成功返回 <see langword="true"/>。</returns>
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool CloseHandle(IntPtr hObject);

    /// <summary>
    /// 目标进程是否运行在 WOW64（32 位子系统）下。
    /// </summary>
    /// <param name="hProcess">目标进程句柄（需 <see cref="PROCESS_QUERY_INFORMATION"/>）。</param>
    /// <param name="wow64Process">目标进程为 32 位时置为 <see langword="true"/>。</param>
    /// <returns>查询本身是否成功；结果在 <paramref name="wow64Process"/> 中。</returns>
    /// <remarks>
    /// 调用方为 32 位进程时该函数恒返回 <c>true</c>（MSDN 明示），
    /// 因此本工程只在 64 位宿主下使用它，并由调用方先判 <see cref="Is64BitHost"/>。
    /// </remarks>
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWow64Process(IntPtr hProcess, [MarshalAs(UnmanagedType.Bool)] out bool wow64Process);

    /// <summary>
    /// NT 原生查询：取进程基本信息（含 PEB 地址）。
    /// </summary>
    /// <param name="processHandle">目标进程句柄（需 <see cref="PROCESS_QUERY_INFORMATION"/>）。</param>
    /// <param name="processInformationClass">信息类别，本工程用 <see cref="ProcessBasicInformation"/>。</param>
    /// <param name="processInformation">接收结果的结构体。</param>
    /// <param name="processInformationLength">结构体字节数，传 <c>Marshal.SizeOf</c> 的结果。</param>
    /// <param name="returnLength">实际写入的字节数。</param>
    /// <returns><c>NTSTATUS</c>；0 表示成功，负值为错误码。</returns>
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
    /// <param name="processHandle">目标进程句柄（需 <see cref="PROCESS_QUERY_INFORMATION"/>）。</param>
    /// <param name="processInformationClass">信息类别，固定传 <see cref="ProcessWow64Information"/>。</param>
    /// <param name="processInformation">32 位目标进程的 PEB 地址；0 表示目标为 64 位进程。</param>
    /// <param name="processInformationLength">缓冲区字节数，传 <see cref="IntPtr"/> 的宽度。</param>
    /// <param name="returnLength">实际写入的字节数。</param>
    /// <returns><c>NTSTATUS</c>；0 表示成功，负值为错误码。</returns>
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
