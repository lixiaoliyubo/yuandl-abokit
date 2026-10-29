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
    private const int RmSessionZero = 0;
    private const int ERROR_MORE_DATA = 234;

    [StructLayout(LayoutKind.Sequential)]
    private struct RM_UNIQUE_PROCESS
    {
        public int dwProcessId;
        public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime;
    }

    private const int CCH_RM_MAX_APP_NAME = 255;
    private const int CCH_RM_MAX_SVC_NAME = 63;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RM_PROCESS_INFO
    {
        public RM_UNIQUE_PROCESS Process;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CCH_RM_MAX_APP_NAME + 1)]
        public string strAppName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CCH_RM_MAX_SVC_NAME + 1)]
        public string strServiceShortName;

        public int ApplicationType;   // RM_APP_TYPE
        public uint AppStatus;
        public uint TSSessionId;
        [MarshalAs(UnmanagedType.Bool)]
        public bool bRestartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmStartSession(out int pSessionHandle, int dwSessionFlags, string strSessionKey);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmEndSession(int pSessionHandle);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(
        int pSessionHandle,
        uint nFiles,
        string[] rgsFilenames,
        uint nApplications,
        [In] RM_UNIQUE_PROCESS[]? rgApplications,
        uint nServices,
        string[]? rgsServiceNames);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmGetList(
        int dwSessionHandle,
        out uint pnProcInfoNeeded,
        ref uint pnProcInfo,
        [In, Out] RM_PROCESS_INFO[] rgAffectedApps,
        ref uint lpdwRebootReasons);

    /// <summary>注册会话 key（格式 GUID 字符串即可）。</summary>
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

/// <summary>占用文件的进程信息。</summary>
/// <param name="Pid">进程 ID。</param>
/// <param name="Name">进程名（Restart Manager 给的是友好名，含描述）。</param>
/// <param name="Type">进程类型：console / windows / service / explorer / other。</param>
/// <param name="Restartable">是否可被重启管理器安全重启。</param>
/// <param name="AppStatus">系统应用状态位（<c>RmGetList</c> 原样返回）。</param>
public sealed record FileLockProcess(int Pid, string Name, string Type, bool Restartable, uint AppStatus);
