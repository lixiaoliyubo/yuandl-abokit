using System.Runtime.InteropServices;
using System.Text;

namespace Yuandl.Extensions.Helpers;

/// <summary>
/// 读取任意进程的命令行（不依赖 WMI <c>Win32_Process.CommandLine</c>）。
/// </summary>
/// <remarks>
/// <para>
/// <b>不引入 <c>System.Management</c> 包</b>，改为直接读目标进程 PEB 中的
/// <c>RTL_USER_PROCESS_PARAMETERS.CommandLine</c>：
/// </para>
/// <list type="number">
/// <item><c>NtQueryInformationProcess(ProcessBasicInformation)</c> 取 PEB 地址；</item>
/// <item>读 <c>PEB-&gt;ProcessParameters</c>；</item>
/// <item>读 <c>RTL_USER_PROCESS_PARAMETERS.CommandLine</c>（一个 <c>UNICODE_STRING</c>）；</item>
/// <item>按 <c>Length</c> 读回 UTF-16 缓冲。</item>
/// </list>
/// <para>
/// 实现与宿主工程 <c>Yuandl.DevTools/Services/Network/ProcessCommandLine.cs</c>（§6.46 端口管理页产物）
/// 同源；因 Extensions 是更底层程序集、不能反向引用宿主，且其依赖的 <c>PortInterop</c>
/// 携带大量端口转发专用成员，故此处做成<b>自包含</b>版本（P/Invoke 直接内联，宿主版本不动）。
/// </para>
/// <para>
/// <b>偏移量</b>（自 Vista 起稳定，两套位宽各一组）：
/// x64：<c>PEB.ProcessParameters = 0x20</c>、<c>CommandLine = 0x70</c>（<c>Buffer</c> 在 +8）；
/// x86：<c>PEB.ProcessParameters = 0x10</c>、<c>CommandLine = 0x40</c>（<c>Buffer</c> 在 +4）。
/// </para>
/// <para>
/// <b>WOW64</b>：64 位宿主读 32 位进程时须改用 <c>NtQueryInformationProcess(ProcessWow64Information)</c>
/// 拿 32 位 PEB 再按 x86 偏移读；本工程宿主固定 64 位，32 位宿主直接放弃（防御性分支）。
/// </para>
/// <para>
/// <b>失败即空串</b>：权限不足（系统进程、其它用户的进程）拿不到 <c>PROCESS_VM_READ</c> 时返回空串。
/// </para>
/// </remarks>
public static class ProcessCommandLine
{
    /// <summary>
    /// x64：<c>PEB.ProcessParameters</c> 偏移。
    /// </summary>
    private const int PebParametersOffset64 = 0x20;

    /// <summary>
    /// x64：<c>RTL_USER_PROCESS_PARAMETERS.CommandLine</c> 偏移。
    /// </summary>
    private const int CommandLineOffset64 = 0x70;

    /// <summary>
    /// x86：<c>PEB.ProcessParameters</c> 偏移。
    /// </summary>
    private const int PebParametersOffset32 = 0x10;

    /// <summary>
    /// x86：<c>RTL_USER_PROCESS_PARAMETERS.CommandLine</c> 偏移。
    /// </summary>
    private const int CommandLineOffset32 = 0x40;

    private const int ProcessBasicInformation = 0;
    private const int ProcessWow64Information = 26;

    private const int ProcessQueryInformation = 0x0400;
    private const int ProcessVmRead = 0x0010;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(int dwDesiredAccess, bool bInheritHandle, int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, byte[] lpBuffer, int nSize, out int lpNumberOfBytesRead);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWow64Process(IntPtr hProcess, out bool wow64Process);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(
        IntPtr processHandle, int processInformationClass,
        ref PROCESS_BASIC_INFORMATION processInformation, int processInformationLength, out int returnLength);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(
        IntPtr processHandle, int processInformationClass,
        out IntPtr processInformation, int processInformationLength, out int returnLength);

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_BASIC_INFORMATION
    {
        public IntPtr Reserved1;
        public IntPtr PebBaseAddress;
        public IntPtr Reserved2_0;
        public IntPtr Reserved2_1;
        public IntPtr UniqueProcessId;
        public IntPtr Reserved3;
    }

    /// <summary>
    /// 读取进程命令行。
    /// </summary>
    /// <param name="processId">
    /// 目标进程 ID。
    /// </param>
    /// <returns>
    /// 命令行全文；读不到时返回空串。
    /// </returns>
    public static string Read(int processId)
    {
        if (processId <= 0 || IntPtr.Size != 8)
        {
            return string.Empty;
        }

        IntPtr handle = IntPtr.Zero;
        try
        {
            handle = OpenProcess(ProcessQueryInformation | ProcessVmRead, false, processId);
            if (handle == IntPtr.Zero)
            {
                return string.Empty;
            }

            bool wow64 = false;
            try
            {
                IsWow64Process(handle, out wow64);
            }
            catch
            {
                // 极老的系统没有该入口；按 64 位处理即可
            }

            string result = wow64 ? ReadWow64(handle) : ReadNative(handle);

            // WOW64 分支偶尔会因为位宽判断偏差读空，再兜一次原生路径
            if (result.Length == 0 && wow64)
            {
                result = ReadNative(handle);
            }

            return result;
        }
        catch
        {
            return string.Empty;
        }
        finally
        {
            if (handle != IntPtr.Zero)
            {
                CloseHandle(handle);
            }
        }
    }

    /// <summary>
    /// 按宿主位宽读取（64 位宿主读 64 位进程）。
    /// </summary>
    private static string ReadNative(IntPtr handle)
    {
        var info = default(PROCESS_BASIC_INFORMATION);
        int size = Marshal.SizeOf<PROCESS_BASIC_INFORMATION>();
        int status = NtQueryInformationProcess(handle, ProcessBasicInformation, ref info, size, out _);
        if (status != 0 || info.PebBaseAddress == IntPtr.Zero)
        {
            return string.Empty;
        }

        IntPtr parameters = ReadPointer(handle, IntPtr.Add(info.PebBaseAddress, PebParametersOffset64), 8);
        if (parameters == IntPtr.Zero)
        {
            return string.Empty;
        }

        return ReadUnicodeString(handle, IntPtr.Add(parameters, CommandLineOffset64), 8, 16);
    }

    /// <summary>
    /// 读 32 位（WOW64）进程：先取 32 位 PEB，再按 x86 偏移。
    /// </summary>
    private static string ReadWow64(IntPtr handle)
    {
        int status = NtQueryInformationProcess(handle, ProcessWow64Information, out IntPtr peb32, IntPtr.Size, out _);
        if (status != 0 || peb32 == IntPtr.Zero)
        {
            return string.Empty;
        }

        IntPtr parameters = ReadPointer(handle, IntPtr.Add(peb32, PebParametersOffset32), 4);
        if (parameters == IntPtr.Zero)
        {
            return string.Empty;
        }

        return ReadUnicodeString(handle, IntPtr.Add(parameters, CommandLineOffset32), 4, 8);
    }

    /// <summary>
    /// 读一个指针（<paramref name="width"/> 为 4 或 8 字节）。
    /// </summary>
    private static IntPtr ReadPointer(IntPtr handle, IntPtr address, int width)
    {
        byte[] buffer = new byte[width];
        if (!ReadProcessMemory(handle, address, buffer, width, out int read) || read != width)
        {
            return IntPtr.Zero;
        }

        return width == 8
            ? (IntPtr)BitConverter.ToInt64(buffer, 0)
            : (IntPtr)BitConverter.ToInt32(buffer, 0);
    }

    /// <summary>
    /// 读一个 <c>UNICODE_STRING</c> 指向的字符串。
    /// </summary>
    /// <param name="handle">
    /// 进程句柄。
    /// </param>
    /// <param name="address">
    /// 结构体地址。
    /// </param>
    /// <param name="bufferOffset">
    /// 结构体内 <c>Buffer</c> 字段偏移。
    /// </param>
    /// <param name="structSize">
    /// 结构体大小。
    /// </param>
    private static string ReadUnicodeString(IntPtr handle, IntPtr address, int bufferOffset, int structSize)
    {
        byte[] header = new byte[structSize];
        if (!ReadProcessMemory(handle, address, header, structSize, out int read) || read != structSize)
        {
            return string.Empty;
        }

        ushort length = BitConverter.ToUInt16(header, 0);
        if (length == 0 || length > 0x8000)
        {
            return string.Empty;
        }

        IntPtr buffer = bufferOffset == 8
            ? (IntPtr)BitConverter.ToInt64(header, bufferOffset)
            : (IntPtr)BitConverter.ToInt32(header, bufferOffset);
        if (buffer == IntPtr.Zero)
        {
            return string.Empty;
        }

        byte[] text = new byte[length];
        if (!ReadProcessMemory(handle, buffer, text, length, out int textRead) || textRead != length)
        {
            return string.Empty;
        }

        return Encoding.Unicode.GetString(text);
    }
}
