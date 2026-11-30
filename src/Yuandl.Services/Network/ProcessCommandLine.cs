// 【模块】src/Yuandl.Services/Network/ProcessCommandLine.cs
// 【前端入口】经宿主桥接 NativeBridge 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Runtime.InteropServices;
using System.Text;
using Yuandl.Platform.Interop;

namespace Yuandl.Services.Network;

/// <summary>
/// 读取任意进程的命令行（直接读 PEB，不依赖 WMI）。
/// </summary>
/// <remarks>
/// <para>
/// 新工程按既定策略<b>不引入 <c>System.Management</c> 包</b>（见"系统优化"页的同类替换），
/// 故改为直接读目标进程 PEB 中的 <c>RTL_USER_PROCESS_PARAMETERS.CommandLine</c>：
/// </para>
/// <list type="number">
/// <item><c>NtQueryInformationProcess(ProcessBasicInformation)</c> 取 PEB 地址；</item>
/// <item>读 <c>PEB-&gt;ProcessParameters</c>；</item>
/// <item>读 <c>RTL_USER_PROCESS_PARAMETERS.CommandLine</c>（一个 <c>UNICODE_STRING</c>）；</item>
/// <item>按 <c>Length</c> 读回 UTF-16 缓冲。</item>
/// </list>
/// <para>
/// <b>偏移量</b>（自 Vista 起稳定，两套位宽各一组）：
/// </para>
/// <list type="bullet">
/// <item>x64：<c>PEB.ProcessParameters = 0x20</c>、<c>CommandLine = 0x70</c>（<c>Buffer</c> 在 +8）；</item>
/// <item>x86：<c>PEB.ProcessParameters = 0x10</c>、<c>CommandLine = 0x40</c>（<c>Buffer</c> 在 +4）。</item>
/// </list>
/// <para>
/// <b>WOW64</b>：64 位宿主去读 32 位进程时，<c>ProcessBasicInformation</c> 给出的是 64 位 PEB，
/// 其中 <c>ProcessParameters</c> 未必有值，须改用
/// <c>NtQueryInformationProcess(ProcessWow64Information)</c> 拿 32 位 PEB 再按 x86 偏移读。
/// 反过来（32 位宿主读 64 位进程）无法可靠区分，故 32 位宿主直接放弃 ——
/// 本工程宿主固定为 64 位，属防御性分支。
/// </para>
/// <para>
/// <b>失败即空串</b>：权限不足（系统进程、其它用户的进程）拿不到
/// <c>PROCESS_VM_READ</c>，此时返回空串，页面不会因此少一行数据。
/// </para>
/// </remarks>
internal static class ProcessCommandLine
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

    /// <summary>
    /// 读取进程命令行。
    /// </summary>
    /// <param name="processId">目标进程 ID。</param>
    /// <returns>命令行全文；读不到时返回空串。</returns>
    public static string Read(int processId)
    {
        if (processId <= 0 || !PortInterop.Is64BitHost)
        {
            return string.Empty;
        }

        IntPtr handle = IntPtr.Zero;
        try
        {
            handle = PortInterop.OpenProcess(
                PortInterop.PROCESS_QUERY_INFORMATION | PortInterop.PROCESS_VM_READ,
                false,
                processId);
            if (handle == IntPtr.Zero)
            {
                return string.Empty;
            }

            bool wow64 = false;
            try
            {
                PortInterop.IsWow64Process(handle, out wow64);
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
                PortInterop.CloseHandle(handle);
            }
        }
    }

    /// <summary>
    /// 按宿主位宽读取（64 位宿主读 64 位进程）。
    /// </summary>
    /// <param name="handle">已取得 <c>PROCESS_VM_READ</c> 权限的进程句柄。</param>
    /// <returns>命令行全文；任一步读取失败返回空串。</returns>
    private static string ReadNative(IntPtr handle)
    {
        var info = default(PortInterop.PROCESS_BASIC_INFORMATION);
        int size = Marshal.SizeOf<PortInterop.PROCESS_BASIC_INFORMATION>();
        int status = PortInterop.NtQueryInformationProcess(handle, PortInterop.ProcessBasicInformation, ref info, size, out _);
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
    /// <param name="handle">目标进程句柄（64 位宿主打开 32 位进程）。</param>
    /// <returns>命令行全文；取不到 32 位 PEB 或读失败时返回空串。</returns>
    private static string ReadWow64(IntPtr handle)
    {
        int status = PortInterop.NtQueryInformationProcessPtr(
            handle, PortInterop.ProcessWow64Information, out IntPtr peb32, IntPtr.Size, out _);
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
    /// <param name="handle">目标进程句柄。</param>
    /// <param name="address">指针所在地址。</param>
    /// <param name="width">指针宽度：4（x86）或 8（x64）字节。</param>
    /// <returns>读到的指针值；读取失败返回 <see cref="IntPtr.Zero"/>。</returns>
    private static IntPtr ReadPointer(IntPtr handle, IntPtr address, int width)
    {
        byte[] buffer = new byte[width];
        if (!PortInterop.ReadProcessMemory(handle, address, buffer, width, out int read) || read != width)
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
    /// <param name="handle">进程句柄。</param>
    /// <param name="address">结构体地址。</param>
    /// <param name="bufferOffset">结构体内 <c>Buffer</c> 字段偏移。</param>
    /// <param name="structSize">结构体大小。</param>
    /// <returns>解出的 UTF-16 字符串；长度为 0、超过 32KB 或读内存失败时返回空串。</returns>
    private static string ReadUnicodeString(IntPtr handle, IntPtr address, int bufferOffset, int structSize)
    {
        byte[] header = new byte[structSize];
        if (!PortInterop.ReadProcessMemory(handle, address, header, structSize, out int read) || read != structSize)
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
        if (!PortInterop.ReadProcessMemory(handle, buffer, text, length, out int textRead) || textRead != length)
        {
            return string.Empty;
        }

        return Encoding.Unicode.GetString(text);
    }
}
