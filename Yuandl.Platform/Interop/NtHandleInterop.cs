using System.Runtime.InteropServices;
using System.Text;

namespace Yuandl.Platform.Interop;

/// <summary>
/// 句柄枚举的原生互操作（#51 进程句柄查看 / 与 #38 文件占用共用一套能力）。
/// </summary>
/// <remarks>
/// <para>
/// <b>两条路，各管一段</b>：
/// <list type="number">
/// <item><description>
/// <c>NtQuerySystemInformation(SystemExtendedHandleInformation)</c> —— 一次拿到**全系统**
/// 的句柄表（pid + 句柄值 + 对象类型索引）。这是唯一能回答「某个进程开了多少句柄」
/// 的途径，用户态 API 没有等价物。
/// </description></item>
/// <item><description>
/// <c>DuplicateHandle</c> + <c>GetFinalPathNameByHandle</c> —— 把句柄复制进本进程后问它
/// 「你指向哪个文件」。
/// </description></item>
/// </list>
/// </para>
/// <para>
/// 🔴 <b>刻意不用 <c>NtQueryObject(ObjectNameInformation)</c> 取对象名</b>：它对
/// Event / Mutant / Semaphore 这类同步对象会**永久阻塞**（同步对象的名字查询需要等对象
/// 空闲，而它正被别的线程持有）。Process Explorer 为此专门起了独立进程去查。
/// 而 <c>GetFinalPathNameByHandle</c> 对非文件句柄**立即返回失败**，既不阻塞也够用 ——
/// 我们关心的就是文件类句柄（谁占着这个文件 / 这个进程开着哪些文件）。
/// </para>
/// <para>
/// <b>权限</b>：读系统进程（System / csrss / lsass）的句柄需要 <c>SeDebugPrivilege</c>；
/// 未提权时这些进程会被跳过并计入 <c>deniedProcesses</c>，不当作错误。
/// </para>
/// </remarks>
public static class NtHandleInterop
{
    /// <summary>系统扩展句柄信息（64 = SystemExtendedHandleInformation）。</summary>
    private const int SystemExtendedHandleInformation = 64;

    /// <summary>缓冲区状态码：长度不足（0xC0000004）。</summary>
    private const uint StatusInfoLengthMismatch = 0xC0000004;

    /// <summary>单条扩展句柄表项的大小（x64 = 40 字节，x86 = 28 字节）。</summary>
    private static readonly int EntrySize = Marshal.SizeOf<SystemHandleEntryEx>();

    /// <summary>缓冲区上限（256 MB）；超大机器上句柄表可能上百万条。</summary>
    private const int MaxBufferBytes = 256 * 1024 * 1024;

    /// <summary>进程查询权限（PROCESS_DUP_HANDLE 才能复制它的句柄）。</summary>
    private const uint ProcessDupHandle = 0x0040;

    /// <summary>进程查询受限信息权限（拿进程名用不到，这里只要 DUP_HANDLE）。</summary>
    private const uint ProcessQueryLimitedInformation = 0x1000;

    /// <summary>复制句柄后是否可继承（否）。</summary>
    private const uint DuplicateSameAccess = 0x00000002;

    /// <summary>TOKEN_ADJUST_PRIVILEGES。</summary>
    private const uint TokenAdjustPrivileges = 0x0020;

    /// <summary>TOKEN_QUERY。</summary>
    private const uint TokenQuery = 0x0008;

    /// <summary>SE_PRIVILEGE_ENABLED。</summary>
    private const uint SePrivilegeEnabled = 0x0002;

    /// <summary>
    /// 取一次全系统句柄快照。
    /// </summary>
    /// <returns>句柄表项列表（pid / 句柄值 / 对象类型索引）。</returns>
    /// <exception cref="InvalidOperationException">查询失败（非长度不足）时抛出。</exception>
    public static List<SystemHandleEntryEx> Snapshot()
    {
        int size = 1 << 20;
        while (size <= MaxBufferBytes)
        {
            nint buffer = Marshal.AllocHGlobal(size);
            try
            {
                uint status = NtQuerySystemInformation(
                    SystemExtendedHandleInformation,
                    buffer,
                    size,
                    out int needed);

                if (status == StatusInfoLengthMismatch)
                {
                    size = Math.Max(size * 2, needed > 0 ? needed + (1 << 16) : size * 2);
                    continue;
                }

                if (status != 0)
                {
                    throw new InvalidOperationException($"NtQuerySystemInformation failed: 0x{status:X8}");
                }

                long count = Marshal.ReadIntPtr(buffer).ToInt64();
                if (count <= 0)
                {
                    return [];
                }

                var result = new List<SystemHandleEntryEx>((int)Math.Min(count, 1_000_000));
                nint cursor = buffer + (IntPtr.Size * 2);
                for (long i = 0; i < count; i++)
                {
                    result.Add(Marshal.PtrToStructure<SystemHandleEntryEx>(cursor));
                    cursor += EntrySize;
                }

                return result;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        throw new InvalidOperationException("handle table too large");
    }

    /// <summary>
    /// 打开进程用于复制其句柄（失败返回 <see cref="nint.Zero"/>）。
    /// </summary>
    /// <param name="pid">进程 Id。</param>
    /// <returns>进程句柄。</returns>
    public static nint OpenForQuery(int pid) =>
        OpenProcess(ProcessDupHandle | ProcessQueryLimitedInformation, false, pid);

    /// <summary>
    /// 把目标进程的句柄复制进本进程。
    /// </summary>
    /// <param name="processHandle">目标进程句柄（<see cref="OpenForQuery"/> 得到）。</param>
    /// <param name="sourceHandle">目标进程内的句柄值。</param>
    /// <param name="duplicated">复制结果（调用方负责 <see cref="CloseHandle"/>）。</param>
    /// <returns>是否成功。</returns>
    public static bool TryDuplicate(nint processHandle, nint sourceHandle, out nint duplicated)
    {
        duplicated = nint.Zero;
        if (processHandle == nint.Zero || sourceHandle == nint.Zero)
        {
            return false;
        }

        return DuplicateHandle(
            processHandle,
            sourceHandle,
            GetCurrentProcess(),
            out duplicated,
            0,
            false,
            DuplicateSameAccess);
    }

    /// <summary>
    /// 取句柄指向的文件路径（非文件句柄返回 <see langword="false"/>）。
    /// </summary>
    /// <param name="handle">本进程内的句柄。</param>
    /// <param name="path">规范化后的路径（去掉 <c>\\?\</c> 前缀）。</param>
    /// <returns>是否为文件句柄。</returns>
    /// <remarks>
    /// 🔴 对管道 / 控制台 / 事件等句柄，本函数**立即失败**而不阻塞 ——
    /// 这正是它替代 <c>NtQueryObject</c> 的理由。
    /// </remarks>
    public static bool TryGetPath(nint handle, out string path)
    {
        path = string.Empty;
        var buffer = new StringBuilder(1024);
        uint length = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Capacity, 0);
        if (length == 0 || length >= buffer.Capacity)
        {
            return false;
        }

        string raw = buffer.ToString();
        if (raw.Length == 0)
        {
            return false;
        }

        // \\?\C:\a\b → C:\a\b；\\?\UNC\server\share → \\server\share
        if (raw.StartsWith(@"\\?\UNC\", StringComparison.Ordinal))
        {
            raw = @"\\" + raw[8..];
        }
        else if (raw.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            raw = raw[4..];
        }

        // 设备路径（\Device\...）不是我们关心的文件句柄
        if (raw.StartsWith(@"\device\", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        path = raw;
        return true;
    }

    /// <summary>
    /// 尝试为当前进程启用 <c>SeDebugPrivilege</c>（失败不算错：只影响能看多少系统进程）。
    /// </summary>
    /// <returns>是否启用成功。</returns>
    public static bool TryEnableDebugPrivilege()
    {
        nint token = nint.Zero;
        try
        {
            if (!OpenProcessToken(GetCurrentProcess(), TokenAdjustPrivileges | TokenQuery, out token))
            {
                return false;
            }

            if (!LookupPrivilegeValue(null, "SeDebugPrivilege", out Luid luid))
            {
                return false;
            }

            var state = new TokenPrivileges
            {
                PrivilegeCount = 1,
                Luid = luid,
                Attributes = SePrivilegeEnabled,
            };

            return AdjustTokenPrivileges(token, false, ref state, 0, nint.Zero, nint.Zero)
                && Marshal.GetLastWin32Error() == 0;
        }
        finally
        {
            if (token != nint.Zero)
            {
                _ = CloseHandle(token);
            }
        }
    }

    /// <summary>关闭内核句柄。</summary>
    /// <param name="handle">句柄。</param>
    public static bool Close(nint handle) => CloseHandle(handle);

    [StructLayout(LayoutKind.Sequential)]
    public struct SystemHandleEntryEx
    {
        /// <summary>对象地址（内核指针，仅用于显示/去重）。</summary>
        public nint Object;

        /// <summary>持有该句柄的进程 Id。</summary>
        public nint UniqueProcessId;

        /// <summary>句柄值。</summary>
        public nint HandleValue;

        /// <summary>授予的访问权限。</summary>
        public uint GrantedAccess;

        /// <summary>创建者回溯索引。</summary>
        public ushort CreatorBackTraceIndex;

        /// <summary>对象类型索引（**动态分配**，不能硬编码成类型名）。</summary>
        public ushort ObjectTypeIndex;

        /// <summary>句柄属性。</summary>
        public uint HandleAttributes;

        /// <summary>保留。</summary>
        public uint Reserved;

        /// <summary>进程 Id（便捷属性）。</summary>
        public readonly int ProcessId => (int)UniqueProcessId.ToInt64();

        /// <summary>句柄值（便捷属性）。</summary>
        public readonly long Handle => HandleValue.ToInt64();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TokenPrivileges
    {
        public uint PrivilegeCount;
        public Luid Luid;
        public uint Attributes;
    }

    [DllImport("ntdll.dll")]
    private static extern uint NtQuerySystemInformation(
        int infoClass,
        nint info,
        int infoLength,
        out int returnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DuplicateHandle(
        nint sourceProcessHandle,
        nint sourceHandle,
        nint targetProcessHandle,
        out nint targetHandle,
        uint desiredAccess,
        bool inheritHandle,
        uint options);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(nint handle);

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentProcess();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandle(
        nint file,
        StringBuilder path,
        uint pathLength,
        uint flags);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(nint processHandle, uint desiredAccess, out nint tokenHandle);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool LookupPrivilegeValue(string? systemName, string name, out Luid luid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool AdjustTokenPrivileges(
        nint tokenHandle,
        bool disableAllPrivileges,
        ref TokenPrivileges newState,
        uint bufferLength,
        nint previousState,
        nint returnLength);
}
