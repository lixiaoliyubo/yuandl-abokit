// 【模块】Yuandl.Services/System/HandleInspectService.cs
// 【前端入口】经宿主桥接 NativeBridge.Handles 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Yuandl.Common.Bridge;
using Yuandl.Platform.Interop;

namespace Yuandl.Services.SystemInfo;

/// <summary>
/// 进程句柄查看（#51）：谁开了多少句柄、某个进程开着哪些文件、某个文件被谁打开。
/// </summary>
/// <remarks>
/// <para>
/// <b>与 #38「文件占用解锁」的关系</b>：那页走 Restart Manager，只能看到**独占打开**
/// 的文件（RM 的设计目标就是「哪些进程阻止我删除这个文件」）。本页走句柄表，
/// 能看到**所有**打开者 —— 包括以共享方式只读打开、没窗口、没注册任何资源的进程。
/// 两边回答的是不同问题，能力不重复（入口互跳）。
/// </para>
/// <para>
/// 🔴 <b>只读</b>：不关闭别人的句柄、不注入、不结束进程。看到不该开的文件句柄是
/// 用户自己去处理的事，工具一旦能「替用户关掉」就等于给了个能搞崩别人的按钮。
/// </para>
/// <para>
/// <b>为什么要限时限量</b>：全系统句柄动辄三四十万条，每条都要
/// <c>DuplicateHandle</c> + <c>GetFinalPathNameByHandle</c>；机械盘 + 大量网络盘句柄
/// 时单次可能上十秒。因此按「扫描条数上限 + 超时」双闸，超了回部分结果并置
/// <c>timedOut = true</c>，由前端提示「结果不完整」。
/// </para>
/// </remarks>
public static class HandleInspectService
{
    /// <summary>
    /// 单次扫描的句柄条数上限（性能闸门）。
    /// </summary>
    private const int MaxScanHandles = 400_000;

    /// <summary>
    /// 单进程列文件句柄的上限。
    /// </summary>
    private const int MaxProcessHandles = 20_000;

    /// <summary>
    /// 默认超时（毫秒）。
    /// </summary>
    private const int DefaultTimeoutMs = 20_000;

    /// <summary>
    /// 全系统概览：句柄总数、进程分布、可访问性。
    /// </summary>
    /// <param name="topProcesses">按句柄数排行的进程条数（1~100）。</param>
    /// <returns>概览结果。</returns>
    public static HandleOverviewResult Overview(int topProcesses)
    {
        bool elevated = NtHandleInterop.TryEnableDebugPrivilege();
        List<NtHandleInterop.SystemHandleEntryEx> entries = NtHandleInterop.Snapshot();
        var warnings = new List<string>();
        if (!elevated)
        {
            warnings.Add("notElevated");
        }

        var counts = new Dictionary<int, int>();
        foreach (NtHandleInterop.SystemHandleEntryEx entry in entries)
        {
            int pid = entry.ProcessId;
            if (pid <= 0)
            {
                continue;
            }

            counts[pid] = counts.TryGetValue(pid, out int current) ? current + 1 : 1;
        }

        int accessible = 0;
        int denied = 0;
        var stats = new List<HandleProcessStat>(counts.Count);
        foreach ((int pid, int count) in counts)
        {
            nint handle = NtHandleInterop.OpenForQuery(pid);
            if (handle == nint.Zero)
            {
                denied++;
                stats.Add(new HandleProcessStat(pid, GetProcessName(pid), count));
                continue;
            }

            accessible++;
            _ = NtHandleInterop.Close(handle);
            stats.Add(new HandleProcessStat(pid, GetProcessName(pid), count));
        }

        stats.Sort(static (left, right) => right.HandleCount.CompareTo(left.HandleCount));
        int top = Math.Clamp(topProcesses <= 0 ? 20 : topProcesses, 1, 100);
        if (stats.Count > top)
        {
            stats.RemoveRange(top, stats.Count - top);
        }

        return new HandleOverviewResult(
            elevated,
            entries.Count,
            counts.Count,
            accessible,
            denied,
            stats,
            warnings);
    }

    /// <summary>
    /// 列出某个进程打开的文件（按路径归并，同一文件多次打开合并并计数）。
    /// </summary>
    /// <param name="pid">进程 Id。</param>
    /// <returns>该进程的文件句柄列表。</returns>
    /// <exception cref="HostMessageException">
    /// 进程不存在或无权访问时抛出 <c>pages.handles.errors.processDenied</c>。
    /// </exception>
    public static HandleProcessResult ListProcessFiles(int pid)
    {
        if (pid <= 0)
        {
            throw new HostMessageException("pages.handles.errors.invalidPid");
        }

        bool elevated = NtHandleInterop.TryEnableDebugPrivilege();
        nint processHandle = NtHandleInterop.OpenForQuery(pid);
        if (processHandle == nint.Zero)
        {
            throw new HostMessageException(
                "pages.handles.errors.processDenied",
                new Dictionary<string, string> { ["pid"] = pid.ToString(CultureInfo.InvariantCulture) },
                elevated ? "elevated" : "notElevated");
        }

        try
        {
            List<NtHandleInterop.SystemHandleEntryEx> entries = NtHandleInterop.Snapshot();
            var merged = new Dictionary<string, (int Count, string HandleHex, string Access)>(StringComparer.OrdinalIgnoreCase);
            int total = 0;
            int scanned = 0;

            foreach (NtHandleInterop.SystemHandleEntryEx entry in entries)
            {
                if (entry.ProcessId != pid)
                {
                    continue;
                }

                total++;
                if (scanned >= MaxProcessHandles)
                {
                    continue;
                }

                scanned++;
                if (!NtHandleInterop.TryDuplicate(processHandle, entry.HandleValue, out nint duplicated))
                {
                    continue;
                }

                try
                {
                    if (!NtHandleInterop.TryGetPath(duplicated, out string path))
                    {
                        continue;
                    }

                    string handleHex = "0x" + entry.Handle.ToString("X", CultureInfo.InvariantCulture);
                    string access = "0x" + entry.GrantedAccess.ToString("X8", CultureInfo.InvariantCulture);
                    if (merged.TryGetValue(path, out (int Count, string HandleHex, string Access) existing))
                    {
                        merged[path] = (existing.Count + 1, existing.HandleHex, existing.Access);
                    }
                    else
                    {
                        merged[path] = (1, handleHex, access);
                    }
                }
                finally
                {
                    _ = NtHandleInterop.Close(duplicated);
                }
            }

            var items = merged
                .Select(pair => new HandleFileEntry(pair.Key, pair.Value.HandleHex, pair.Value.Access, pair.Value.Count))
                .OrderBy(static item => item.Path, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            return new HandleProcessResult(
                pid,
                GetProcessName(pid),
                total,
                scanned,
                items.Length,
                scanned < total,
                items);
        }
        finally
        {
            _ = NtHandleInterop.Close(processHandle);
        }
    }

    /// <summary>
    /// 全系统搜索「谁打开了这个文件/目录」。
    /// </summary>
    /// <param name="path">文件或目录的绝对路径。</param>
    /// <param name="timeoutMs">超时（毫秒，0 = 默认 20 秒）。</param>
    /// <returns>匹配结果（可能因超时/限量而不完整，用 <c>timedOut</c>/<c>truncated</c> 标识）。</returns>
    /// <exception cref="HostMessageException">路径为空时抛出。</exception>
    public static HandlePathSearchResult FindByPath(string path, int timeoutMs)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new HostMessageException("pages.handles.errors.pathRequired");
        }

        string target;
        try
        {
            target = Path.GetFullPath(path.Trim());
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new HostMessageException("pages.handles.errors.invalidPath", null, path);
        }

        bool elevated = NtHandleInterop.TryEnableDebugPrivilege();
        int budget = timeoutMs <= 0 ? DefaultTimeoutMs : Math.Clamp(timeoutMs, 1_000, 300_000);
        var watch = Stopwatch.StartNew();

        List<NtHandleInterop.SystemHandleEntryEx> entries = NtHandleInterop.Snapshot();
        var processHandles = new Dictionary<int, nint>();
        var matches = new List<HandlePathMatch>();
        int scannedHandles = 0;
        bool timedOut = false;

        try
        {
            foreach (NtHandleInterop.SystemHandleEntryEx entry in entries)
            {
                if (scannedHandles >= MaxScanHandles || watch.ElapsedMilliseconds > budget)
                {
                    timedOut = true;
                    break;
                }

                int pid = entry.ProcessId;
                if (pid <= 0)
                {
                    continue;
                }

                if (!processHandles.TryGetValue(pid, out nint processHandle))
                {
                    processHandle = NtHandleInterop.OpenForQuery(pid);
                    processHandles[pid] = processHandle;
                    if (processHandle == nint.Zero)
                    {
                        continue;
                    }
                }

                if (processHandle == nint.Zero)
                {
                    continue;
                }

                scannedHandles++;
                if (!NtHandleInterop.TryDuplicate(processHandle, entry.HandleValue, out nint duplicated))
                {
                    continue;
                }

                try
                {
                    if (!NtHandleInterop.TryGetPath(duplicated, out string handlePath))
                    {
                        continue;
                    }

                    if (!IsSameOrUnder(handlePath, target))
                    {
                        continue;
                    }

                    matches.Add(new HandlePathMatch(
                        pid,
                        GetProcessName(pid),
                        "0x" + entry.Handle.ToString("X", CultureInfo.InvariantCulture),
                        "0x" + entry.GrantedAccess.ToString("X8", CultureInfo.InvariantCulture),
                        handlePath));
                }
                finally
                {
                    _ = NtHandleInterop.Close(duplicated);
                }
            }
        }
        finally
        {
            foreach (nint handle in processHandles.Values)
            {
                if (handle != nint.Zero)
                {
                    _ = NtHandleInterop.Close(handle);
                }
            }
        }

        matches.Sort(static (left, right) =>
        {
            int byPid = left.ProcessId.CompareTo(right.ProcessId);
            return byPid != 0 ? byPid : string.CompareOrdinal(left.Path, right.Path);
        });

        return new HandlePathSearchResult(
            target,
            scannedHandles,
            processHandles.Count,
            timedOut,
            elevated,
            matches);
    }

    /// <summary>
    /// 判断句柄路径是否为目标路径本身或其子项。
    /// </summary>
    /// <param name="candidate">句柄指向的路径。</param>
    /// <param name="target">目标路径（已规范化）。</param>
    /// <returns>路径相同（忽略大小写）或位于其下时返回 <c>true</c>；仅前缀相同（如 <c>C:\ab</c> 对 <c>C:\a</c>）返回 <c>false</c>。</returns>
    private static bool IsSameOrUnder(string candidate, string target)
    {
        if (string.Equals(candidate, target, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return candidate.StartsWith(target, StringComparison.OrdinalIgnoreCase)
            && candidate.Length > target.Length
            && (candidate[target.Length] == '\\' || candidate[target.Length] == '/');
    }

    /// <summary>
    /// 取进程名（失败返回空串）。
    /// </summary>
    /// <param name="pid">进程 Id。</param>
    /// <returns>进程名（不含 .exe）；进程已退出或权限不足时为空串。</returns>
    private static string GetProcessName(int pid)
    {
        try
        {
            using Process process = Process.GetProcessById(pid);
            return process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return string.Empty;
        }
    }
}

/// <summary>
/// 单进程句柄数。
/// </summary>
/// <param name="ProcessId">进程 Id。</param>
/// <param name="ProcessName">进程名（取不到为空）。</param>
/// <param name="HandleCount">句柄数。</param>
public sealed record HandleProcessStat(int ProcessId, string ProcessName, int HandleCount);

/// <summary>
/// 句柄概览。
/// </summary>
/// <param name="Elevated">是否已启用 SeDebugPrivilege（影响能看多少系统进程）。</param>
/// <param name="TotalHandles">全系统句柄总数。</param>
/// <param name="ProcessCount">持有句柄的进程数。</param>
/// <param name="AccessibleProcesses">可打开（可复制句柄）的进程数。</param>
/// <param name="DeniedProcesses">拒绝访问的进程数（未提权时通常是系统进程）。</param>
/// <param name="TopProcesses">按句柄数降序的前 N 个进程。</param>
/// <param name="Warnings">告警（<c>notElevated</c> 等机器可读项）。</param>
public sealed record HandleOverviewResult(
    bool Elevated,
    int TotalHandles,
    int ProcessCount,
    int AccessibleProcesses,
    int DeniedProcesses,
    IReadOnlyList<HandleProcessStat> TopProcesses,
    IReadOnlyList<string> Warnings);

/// <summary>
/// 进程打开的一个文件。
/// </summary>
/// <param name="Path">文件路径。</param>
/// <param name="HandleHex">首个句柄值（十六进制）。</param>
/// <param name="Access">访问权限掩码（十六进制）。</param>
/// <param name="Count">同一路径被该进程打开的句柄数。</param>
public sealed record HandleFileEntry(string Path, string HandleHex, string Access, int Count);

/// <summary>
/// 单进程文件句柄列表。
/// </summary>
/// <param name="ProcessId">进程 Id。</param>
/// <param name="ProcessName">进程名。</param>
/// <param name="TotalHandles">该进程句柄总数。</param>
/// <param name="Scanned">实际检查过的句柄数（受上限约束）。</param>
/// <param name="FileHandles">其中指向文件的句柄数（去重后的路径数）。</param>
/// <param name="Truncated">是否因上限未检查全部句柄。</param>
/// <param name="Items">文件句柄明细。</param>
public sealed record HandleProcessResult(
    int ProcessId,
    string ProcessName,
    int TotalHandles,
    int Scanned,
    int FileHandles,
    bool Truncated,
    IReadOnlyList<HandleFileEntry> Items);

/// <summary>
/// 打开某个文件/目录的进程。
/// </summary>
/// <param name="ProcessId">进程 Id。</param>
/// <param name="ProcessName">进程名。</param>
/// <param name="HandleHex">句柄值（十六进制）。</param>
/// <param name="Access">访问权限掩码（十六进制）。</param>
/// <param name="Path">句柄实际指向的路径。</param>
public sealed record HandlePathMatch(int ProcessId, string ProcessName, string HandleHex, string Access, string Path);

/// <summary>
/// 按路径搜索的结果。
/// </summary>
/// <param name="Path">被搜索的规范化路径。</param>
/// <param name="ScannedHandles">扫描的句柄数。</param>
/// <param name="ScannedProcesses">打开过的进程数。</param>
/// <param name="TimedOut">是否因超时/上限提前结束（结果不完整）。</param>
/// <param name="Elevated">是否已启用 SeDebugPrivilege。</param>
/// <param name="Matches">匹配的句柄。</param>
public sealed record HandlePathSearchResult(
    string Path,
    int ScannedHandles,
    int ScannedProcesses,
    bool TimedOut,
    bool Elevated,
    IReadOnlyList<HandlePathMatch> Matches);
