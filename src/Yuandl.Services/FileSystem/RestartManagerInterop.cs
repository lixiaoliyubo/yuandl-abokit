// 【模块】src/Yuandl.Services/FileSystem/RestartManagerInterop.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System.Runtime.InteropServices;

namespace Yuandl.Services.FileSystem;

/// <summary>
/// Win32 <c>rstrtmgr.dll</c>（Restart Manager）的 P/Invoke 封装。
/// </summary>
/// <remarks>
/// Restart Manager 是「查谁占用了文件」的**系统级正解**：
/// <list type="bullet">
/// <item>不用 NtQuerySystemInformation 枚举句柄（未公开 API + 需复制句柄 + x64 偏移脆弱）；</item>
/// <item>RmGetList 直接返回注册了该文件的进程列表，含 PID / 名称 / 类型 / 启动时间。</item>
/// </list>
/// 会话是一次性的：Start → RegisterResources → GetList → End，失败路径也必须 End（ finally 释放）。
/// </remarks>
public static class RestartManagerInterop
{
    /// <summary>
    /// 会话句柄的初始值（0 表示尚未启动）。
    /// </summary>
    private const int RmSessionZero = 0;

    /// <summary>
    /// <c>RmGetList</c> 的「缓冲区不足、请按所需条数重试」错误码。
    /// </summary>
    private const int ERROR_MORE_DATA = 234;

    /// <summary>
    /// Restart Manager 的进程标识（PID + 启动时间，用于区分同 PID 的不同进程）。
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct RM_UNIQUE_PROCESS
    {
        /// <summary>
        /// 进程 ID。
        /// </summary>
        public int dwProcessId;

        /// <summary>
        /// 进程启动时间（Win32 <c>FILETIME</c>）。
        /// </summary>
        public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime;
    }

    /// <summary>
    /// 应用名的最大字符数（不含结尾 NUL）。
    /// </summary>
    private const int CCH_RM_MAX_APP_NAME = 255;

    /// <summary>
    /// 服务短名的最大字符数（不含结尾 NUL）。
    /// </summary>
    private const int CCH_RM_MAX_SVC_NAME = 63;

    /// <summary>
    /// <c>RmGetList</c> 返回的单个进程信息（字段布局须与 Win32 一致）。
    /// </summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RM_PROCESS_INFO
    {
        /// <summary>
        /// 进程标识。
        /// </summary>
        public RM_UNIQUE_PROCESS Process;

        /// <summary>
        /// 应用名（友好名，可能含描述）。
        /// </summary>
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CCH_RM_MAX_APP_NAME + 1)]
        public string strAppName;

        /// <summary>
        /// 服务短名；非服务类进程为空串。
        /// </summary>
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CCH_RM_MAX_SVC_NAME + 1)]
        public string strServiceShortName;

        /// <summary>
        /// 应用类型（<c>RM_APP_TYPE</c>：1=console，2=windows，3=service，4=explorer）。
        /// </summary>
        public int ApplicationType;   // RM_APP_TYPE

        /// <summary>
        /// 应用状态位（<c>RM_APP_STATUS</c> 位组合）。
        /// </summary>
        public uint AppStatus;

        /// <summary>
        /// 终端会话 id。
        /// </summary>
        public uint TSSessionId;

        /// <summary>
        /// 是否可被重启管理器安全重启。
        /// </summary>
        [MarshalAs(UnmanagedType.Bool)]
        public bool bRestartable;
    }

    /// <summary>
    /// 开启一个 Restart Manager 会话（用完必须 <see cref="RmEndSession"/>）。
    /// </summary>
    /// <param name="pSessionHandle">出参：会话句柄。</param>
    /// <param name="dwSessionFlags">保留，传 0。</param>
    /// <param name="strSessionKey">会话 key（GUID 字符串，最大 32 字符）。</param>
    /// <returns>0 表示成功，其余为 Win32 错误码。</returns>
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmStartSession(out int pSessionHandle, int dwSessionFlags, string strSessionKey);

    /// <summary>
    /// 结束会话并释放其资源。
    /// </summary>
    /// <param name="pSessionHandle">要结束的会话句柄。</param>
    /// <returns>0 表示成功，其余为 Win32 错误码。</returns>
    [DllImport("rstrtmgr.dll")]
    private static extern int RmEndSession(int pSessionHandle);

    /// <summary>
    /// 向会话登记一批资源（文件 / 应用 / 服务），后续查询以它们为范围。
    /// </summary>
    /// <param name="pSessionHandle">会话句柄。</param>
    /// <param name="nFiles"><paramref name="rgsFilenames"/> 的元素个数。</param>
    /// <param name="rgsFilenames">要登记的文件绝对路径数组。</param>
    /// <param name="nApplications"><paramref name="rgApplications"/> 的元素个数。</param>
    /// <param name="rgApplications">要登记的进程（可为 <c>null</c>）。</param>
    /// <param name="nServices"><paramref name="rgsServiceNames"/> 的元素个数。</param>
    /// <param name="rgsServiceNames">要登记的服务短名（可为 <c>null</c>）。</param>
    /// <returns>0 表示成功，其余为 Win32 错误码。</returns>
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(
        int pSessionHandle,
        uint nFiles,
        string[] rgsFilenames,
        uint nApplications,
        [In] RM_UNIQUE_PROCESS[]? rgApplications,
        uint nServices,
        string[]? rgsServiceNames);

    /// <summary>
    /// 取受登记资源影响的进程列表（缓冲区不足时返回 234 并回写所需条数）。
    /// </summary>
    /// <param name="dwSessionHandle">会话句柄。</param>
    /// <param name="pnProcInfoNeeded">出参：实际需要的条目数。</param>
    /// <param name="pnProcInfo">入参为数组容量，出参为实际填写的条目数。</param>
    /// <param name="rgAffectedApps">接收进程信息的数组（首次探测可传空数组）。</param>
    /// <param name="lpdwRebootReasons">出参：需要重启的原因位组合。</param>
    /// <returns>0 表示成功，234（<c>ERROR_MORE_DATA</c>）表示需按 <paramref name="pnProcInfoNeeded"/> 扩容重试。</returns>
    [DllImport("rstrtmgr.dll")]
    private static extern int RmGetList(
        int dwSessionHandle,
        out uint pnProcInfoNeeded,
        ref uint pnProcInfo,
        [In, Out] RM_PROCESS_INFO[] rgAffectedApps,
        ref uint lpdwRebootReasons);

    /// <summary>
    /// 注册会话 key（格式 GUID 字符串即可）。
    /// </summary>
    private static readonly string SessionKey = Guid.NewGuid().ToString();

    /// <summary>
    /// 查询占用指定文件的进程列表。
    /// </summary>
    /// <param name="filePath">文件绝对路径。</param>
    /// <returns>占用进程（PID + 名称 + 状态）。</returns>
    /// <exception cref="FileNotFoundException">文件不存在。</exception>
    public static IReadOnlyList<FileLockProcess> FindLockers(string filePath)
    {
        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException(filePath);
        }

        int session = RmSessionZero;
        int err = RmStartSession(out session, 0, SessionKey);
        if (err != 0)
        {
            throw new InvalidOperationException($"RmStartSession failed: {err}");
        }

        try
        {
            string[] files = [filePath];
            err = RmRegisterResources(session, 1, files, 0, null, 0, null);
            if (err != 0)
            {
                throw new InvalidOperationException($"RmRegisterResources failed: {err}");
            }

            uint needed = 0;
            uint count = 0;
            uint reasons = 0;
            // 第一次空数组探容量（RmGetList 返回 ERROR_MORE_DATA 与 needed）
            err = RmGetList(session, out needed, ref count, [], ref reasons);
            if (err != ERROR_MORE_DATA && err != 0)
            {
                throw new InvalidOperationException($"RmGetList failed: {err}");
            }

            if (needed == 0)
            {
                return [];
            }

            var infos = new RM_PROCESS_INFO[needed];
            count = needed;
            err = RmGetList(session, out needed, ref count, infos, ref reasons);
            if (err != 0)
            {
                throw new InvalidOperationException($"RmGetList failed: {err}");
            }

            var result = new List<FileLockProcess>((int)count);
            for (int index = 0; index < count; index += 1)
            {
                RM_PROCESS_INFO info = infos[index];
                result.Add(new FileLockProcess(
                    (int)info.Process.dwProcessId,
                    info.strAppName,
                    info.ApplicationType switch
                    {
                        1 => "console",
                        2 => "windows",
                        3 => "service",
                        4 => "explorer",
                        _ => "other",
                    },
                    info.bRestartable,
                    info.AppStatus));
            }

            return result;
        }
        finally
        {
            _ = RmEndSession(session);
        }
    }
}

/// <summary>
/// 占用文件的进程信息。
/// </summary>
/// <param name="Pid">进程 ID。</param>
/// <param name="Name">进程名（Restart Manager 给的是友好名，含描述）。</param>
/// <param name="Type">进程类型：console / windows / service / explorer / other。</param>
/// <param name="Restartable">是否可被重启管理器安全重启。</param>
/// <param name="AppStatus">系统应用状态位（<c>RmGetList</c> 原样返回）。</param>
public sealed record FileLockProcess(int Pid, string Name, string Type, bool Restartable, uint AppStatus);
