// 【模块】Yuandl.Services/FileSystem/FileLockService.cs
// 【前端入口】经宿主桥接 NativeBridge.FileLock 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Diagnostics;

namespace Yuandl.Services.FileSystem;

/// <summary>
/// 文件占用解锁（#38）：定位占用进程 + 结束进程。
/// </summary>
public static class FileLockService
{
    /// <summary>
    /// 查占用进程。
    /// </summary>
    /// <param name="filePath">文件绝对路径。</param>
    /// <returns>查询结果，含占用进程数与进程明细；无占用时列表为空。</returns>
    public static FileLockQueryResult FindLockers(string filePath)
    {
        IReadOnlyList<FileLockProcess> lockers = RestartManagerInterop.FindLockers(filePath);
        return new FileLockQueryResult(filePath, lockers.Count, lockers);
    }

    /// <summary>
    /// 结束占用进程（批量，逐个校验 PID 存在性）。
    /// </summary>
    /// <param name="request">文件路径 + 要结束的 PID 列表。</param>
    /// <returns>结束结果（成功/失败明细）。</returns>
    public static FileLockKillResult KillLockers(FileLockKillRequest request)
    {
        var killed = new List<int>();
        var errors = new List<string>();
        foreach (int pid in request.Pids.Distinct())
        {
            try
            {
                using Process process = Process.GetProcessById(pid);
                string name = process.ProcessName;
                process.Kill(entireProcessTree: true);
                if (!process.WaitForExit(5_000))
                {
                    errors.Add($"{name}({pid}): timeout");
                    continue;
                }

                killed.Add(pid);
            }
            catch (ArgumentException)
            {
                errors.Add($"{pid}: exited");
            }
            catch (Exception ex)
            {
                errors.Add($"{pid}: {ex.Message}");
            }
        }

        // 结束后重查占用，确认是否已解锁
        int remaining = 0;
        try
        {
            remaining = File.Exists(request.FilePath)
                ? RestartManagerInterop.FindLockers(request.FilePath).Count
                : 0;
        }
        catch (FileNotFoundException)
        {
            remaining = 0;
        }

        return new FileLockKillResult(killed.ToArray(), errors, remaining);
    }
}

/// <summary>
/// 查询结果。
/// </summary>
/// <param name="FilePath">文件路径。</param>
/// <param name="LockerCount">占用进程数。</param>
/// <param name="Lockers">占用进程列表。</param>
/// <returns><see cref="FileLockService.FindLockers"/> 的查询结果；无进程占用时 <c>LockerCount</c> 为 0。</returns>
public sealed record FileLockQueryResult(string FilePath, int LockerCount, IReadOnlyList<FileLockProcess> Lockers);

/// <summary>
/// 结束请求。
/// </summary>
/// <param name="FilePath">文件路径。</param>
/// <param name="Pids">要结束的 PID。</param>
/// <returns>描述要结束哪些进程的请求对象；<c>Pids</c> 为空数组时无可结束进程。</returns>
public sealed record FileLockKillRequest(string FilePath, int[] Pids);

/// <summary>
/// 结束结果。
/// </summary>
/// <param name="Killed">成功结束的 PID。</param>
/// <param name="Errors">失败明细（pid: 原因）。</param>
/// <param name="RemainingLockers">结束后仍占用该文件的进程数。</param>
/// <returns><see cref="FileLockService.KillLockers"/> 的执行结果；<c>RemainingLockers</c> 大于 0 表示仍有残留占用。</returns>
public sealed record FileLockKillResult(int[] Killed, IReadOnlyList<string> Errors, int RemainingLockers);
