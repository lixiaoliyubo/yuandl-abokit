// 【模块】src/Yuandl.Services/Network/ProcessParent.cs
// 【前端入口】经宿主桥接 NativeBridge 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using Yuandl.Platform.Interop;

namespace Yuandl.Services.Network;

/// <summary>
/// 读取任意进程的父进程 ID（<c>NtQueryInformationProcess(ProcessBasicInformation)</c>）。
/// </summary>
/// <remarks>
/// <para>
/// 排查「谁拉起了这个进程」「哪个是僵尸壳」必须知道父进程 —— 例如 DLL 被占用时，
/// 真正的持有者往往是被某个宿主进程 fork 出来的子进程，只看进程名找不到。
/// </para>
/// <para>
/// <b>为什么不用 WMI</b>：与 <see cref="ProcessCommandLine"/> 同一策略，本工程不引入
/// <c>System.Management</c>；<c>PROCESS_BASIC_INFORMATION.InheritedFromUniqueProcessId</c>
/// 由内核填写，一次调用即可拿到。
/// </para>
/// <para>
/// <b>与 PEB 偏移无关</b>：父 PID 直接在结构体里返回，不需要按位宽去读 PEB 内部字段，
/// 因此 32/64 位宿主都成立（<c>IntPtr</c> 宽度随宿主自适应）。
/// </para>
/// <para>
/// <b>失败返回 0</b>：提权进程（系统服务、其它用户会话）打不开句柄时返回 0，
/// 前端显示占位符，不会因为一个进程而中断整个列表。
/// </para>
/// </remarks>
internal static class ProcessParent
{
    /// <summary>
    /// 读取父进程 ID。
    /// </summary>
    /// <param name="processId">目标进程 ID。</param>
    /// <returns>父进程 ID；读取失败或没有父进程时返回 0。</returns>
    public static int Read(int processId)
    {
        if (processId <= 0)
        {
            return 0;
        }

        IntPtr handle = IntPtr.Zero;
        try
        {
            handle = PortInterop.OpenProcess(PortInterop.PROCESS_QUERY_INFORMATION, false, processId);
            if (handle == IntPtr.Zero)
            {
                return 0;
            }

            var info = default(PortInterop.PROCESS_BASIC_INFORMATION);
            int size = System.Runtime.InteropServices.Marshal.SizeOf<PortInterop.PROCESS_BASIC_INFORMATION>();
            int status = PortInterop.NtQueryInformationProcess(handle, PortInterop.ProcessBasicInformation, ref info, size, out _);
            if (status != 0)
            {
                return 0;
            }

            long parent = info.InheritedFromUniqueProcessId.ToInt64();

            // 父 PID 落在 int 区间之外说明结构没读对，按「未知」处理
            return parent is > 0 and <= int.MaxValue ? (int)parent : 0;
        }
        catch
        {
            return 0;
        }
        finally
        {
            if (handle != IntPtr.Zero)
            {
                PortInterop.CloseHandle(handle);
            }
        }
    }
}
