// 【模块】src/Yuandl.Services/FileSystem/DiskUsageService.cs
// 【前端入口】经宿主桥接 NativeBridge.DiskUsage 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.IO;

namespace Yuandl.Services.FileSystem;

/// <summary>
/// 磁盘空间分析服务 —— 递归统计目录占用，产出可下钻的树。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么在宿主</b>：要枚举真实目录树并累加每个文件的大小。
/// WebView2 拿不到绝对路径下的全量遍历能力，也无法访问系统盘/用户目录。
/// </para>
/// <para>
/// <b>为什么只回"一层 + 该层最重的若干项"</b>：整棵树可能有几十万节点，
/// 序列化进 WebView 会让界面直接卡死。因此约定：
/// <list type="bullet">
///   <item>每次请求给一个 <c>path</c>，只列**它的直接子项**（目录 + 文件分别聚合）；</item>
///   <item>目录的 <c>size</c> 需要递归累加，故单独走一次 <c>DiskUsageScan</c>；</item>
///   <item>子项超过上限时按大小降序保留前 N 项，其余合并成一条 <c>（其它 N 项）</c>。</item>
/// </list>
/// </para>
/// <para>
/// <b>符号链接 / 联接点不跟随</b>：跟随会绕成环（<c>node_modules</c> 里的
/// <c>.bin</c> 链接、Windows 的 <c>Documents and Settings</c>），既算重复又把耗时翻倍。
/// </para>
/// </remarks>
public sealed class DiskUsageService
{
    /// <summary>
    /// 单层最多返回的子项数（超出的合并为"其它"）。
    /// </summary>
    public const int MaxChildrenPerLevel = 200;

    /// <summary>
    /// 递归时最多访问的条目数（防止误点 C:\ 卡住几分钟）。
    /// </summary>
    private const int MaxWalkEntries = 400_000;

    /// <summary>
    /// 单个子项（对前端可见）。
    /// </summary>
    public sealed class UsageNode
    {
        /// <summary>
        /// 条目名（不含路径）。
        /// </summary>
        public required string Name { get; init; }

        /// <summary>
        /// 条目完整路径。
        /// </summary>
        public required string Path { get; init; }
        /// <summary>
        /// 是否目录
        /// </summary>
        public required bool IsDirectory { get; init; }
        /// <summary>
        /// 占用字节数（目录为递归累加值）
        /// </summary>
        public required long Size { get; init; }
        /// <summary>
        /// 目录内的文件数（文件恒为 1）
        /// </summary>
        public required int FileCount { get; init; }
        /// <summary>
        /// 最后修改时间（ISO 8601 本地串）
        /// </summary>
        public string Modified { get; init; } = "";
    }

    /// <summary>
    /// 扫描结果（对前端可见）。
    /// </summary>
    public sealed class UsageOutcome
    {
        /// <summary>
        /// 失败信息（词条键 + 参数）；为 null 表示扫描成功
        /// </summary>
        public OutcomeFailure? Failure { get; init; }
        /// <summary>
        /// 被扫描的目录绝对路径；空串表示"列出驱动器"模式
        /// </summary>
        public string Path { get; init; } = "";
        /// <summary>
        /// 目录名（不含路径）；根节点为空串，由前端词条渲染
        /// </summary>
        public string Name { get; init; } = "";
        /// <summary>
        /// 该目录的递归总字节数
        /// </summary>
        public long TotalSize { get; init; }
        /// <summary>
        /// 递归统计到的文件总数
        /// </summary>
        public int TotalFiles { get; init; }
        /// <summary>
        /// 递归统计到的目录总数（不含起始目录自身）
        /// </summary>
        public int TotalDirectories { get; init; }
        /// <summary>
        /// 扫描耗时（毫秒）
        /// </summary>
        public long ElapsedMs { get; init; }
        /// <summary>
        /// 是否因条目上限而提前收手（此时 TotalSize 是"至少这么大"）
        /// </summary>
        public bool Truncated { get; init; }
        /// <summary>
        /// 本层子项列表，按占用大小降序
        /// </summary>
        public List<UsageNode> Children { get; init; } = [];
        /// <summary>
        /// 被合并进"其它"的项数与它们的总字节
        /// </summary>
        public int OthersCount { get; init; }
        /// <summary>
        /// 被合并进"其它"的项的总字节数
        /// </summary>
        public long OthersSize { get; init; }
        /// <summary>
        /// 读取失败的文件/目录说明（含异常原文），不影响整体统计
        /// </summary>
        public List<string> Warnings { get; init; } = [];
        /// <summary>
        /// 各级驱动器容量（点根节点时给出，供顶部条形图）
        /// </summary>
        public List<DriveUsage> Drives { get; init; } = [];
    }

    /// <summary>
    /// 驱动器容量（对前端可见）。
    /// </summary>
    public sealed class DriveUsage
    {
        /// <summary>
        /// 驱动器名（如 <c>D:</c>，末尾反斜杠已去掉）
        /// </summary>
        public required string Name { get; init; }
        /// <summary>
        /// 卷总容量（字节）
        /// </summary>
        public long TotalBytes { get; init; }
        /// <summary>
        /// 当前可用空间（字节）
        /// </summary>
        public long FreeBytes { get; init; }
        /// <summary>
        /// 卷标（可能为空）
        /// </summary>
        public string Label { get; init; } = "";
    }

    /// <summary>
    /// 扫描进度快照（推送频率受节流控制，前端拿到的不是逐文件而是「每 150ms 一次」）。
    /// </summary>
    public sealed class ScanProgress
    {
        /// <summary>
        /// 当前正在统计的目录
        /// </summary>
        public string CurrentDir { get; init; } = "";
        /// <summary>
        /// 已累计字节
        /// </summary>
        public long ScannedBytes { get; init; }
        /// <summary>
        /// 已统计文件数
        /// </summary>
        public int ScannedFiles { get; init; }
        /// <summary>
        /// 已统计目录数
        /// </summary>
        public int ScannedDirs { get; init; }
        /// <summary>
        /// 已扫过的条目数（相对 MaxWalkEntries 的百分比基数）
        /// </summary>
        public int ScannedEntries { get; init; }
        /// <summary>
        /// 条目预算上限（用于算百分比）
        /// </summary>
        public int TotalBudget { get; init; }
        /// <summary>
        /// 进度百分比 0–100（按条目预算推算，永不到 100 直到完成）
        /// </summary>
        public int Percent { get; init; }
        /// <summary>
        /// 本次扫描已耗时（毫秒）
        /// </summary>
        public long ElapsedMs { get; init; }
    }

    /// <summary>
    /// 扫描一个目录（递归）。返回它的直接子项与总体积。
    /// </summary>
    /// <param name="path">根目录；空串则取全部驱动器</param>
    /// <param name="maxChildren">本层最多返回多少个子项</param>
    /// <param name="onProgress">实时进度回调（可选）。内部按「每 400 次文件操作或 120ms」节流，避免大目录扫描时把事件总线刷爆 —— 一条消息要序列化 + 过一次 WebView 桥，逐文件推等于自杀。回调异常一律吞掉，不能让用户的目录因为 UI 挂了而扫不完。</param>
    /// <param name="cancellationToken">取消令牌（可选）。用户点「停止」时置位，扫描在下一个检查点抛出<see cref="OperationCanceledException"/>，由调用方转成「已取消」的结果。</param>
    /// <returns>该目录的直接子项、总体积与驱动器列表；路径不可访问或读取失败时 <c>Failure</c> 非空。</returns>
    public Task<UsageOutcome> ScanAsync(
        string path,
        int maxChildren,
        Action<ScanProgress>? onProgress = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => Scan(path, maxChildren, onProgress, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// 列出全部驱动器容量（顶部条形图）。
    /// </summary>
    /// <returns>就绪驱动器的容量列表；未就绪（光驱 / 断开的网络盘）的盘会被跳过。</returns>
    public static List<DriveUsage> ListDrives()
    {
        var list = new List<DriveUsage>();
        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady)
                {
                    continue;
                }
                list.Add(new DriveUsage
                {
                    Name = drive.Name.TrimEnd('\\'),
                    TotalBytes = drive.TotalSize,
                    FreeBytes = drive.AvailableFreeSpace,
                    Label = drive.VolumeLabel ?? "",
                });
            }
            catch
            {
                // 一个盘读不了不影响其它盘（光驱 / 断开的网络盘）
            }
        }
        return list;
    }

    /// <summary>
    /// 同步执行扫描（在 <see cref="ScanAsync"/> 的后台线程内调用）。
    /// </summary>
    /// <param name="path">根目录；空串则只列驱动器。</param>
    /// <param name="maxChildren">本层最多返回的子项数，会被夹到 10–2000。</param>
    /// <param name="onProgress">进度回调，按每 120ms 或 400 次文件操作节流；为 <c>null</c> 时不回报。</param>
    /// <param name="cancellationToken">取消令牌，触发时抛出 <see cref="OperationCanceledException"/>。</param>
    /// <returns>扫描结果，含子项、总计与告警。</returns>
    private static UsageOutcome Scan(
        string path,
        int maxChildren,
        Action<ScanProgress>? onProgress,
        CancellationToken cancellationToken)
    {
        long startedAt = Environment.TickCount64;
        maxChildren = Math.Clamp(maxChildren <= 0 ? MaxChildrenPerLevel : maxChildren, 10, 2000);
        var warnings = new List<string>();

        // 进度节流
        // 「每 120ms 最多推一次」：一条事件要序列化 + 过 WebView 桥，逐文件推等于自杀。
        // 状态放局部变量、通过闭包共享，Scan 与 Measure 都能读到最新值。
        long lastReportTicks = 0;
        int filesSinceReport = 0;
        int liveBudget = MaxWalkEntries;
        long liveBytes = 0;
        int liveFiles = 0;
        int liveDirs = 0;

        void Report(string currentDir)
        {
            if (onProgress is null)
            {
                return;
            }
            long now = Environment.TickCount64;
            if (now - lastReportTicks < 120 && filesSinceReport < 400)
            {
                return;
            }
            lastReportTicks = now;
            filesSinceReport = 0;
            int used = Math.Max(0, MaxWalkEntries - liveBudget);
            int percent = (int)Math.Clamp(used * 100L / MaxWalkEntries, 0, 99);
            try
            {
                onProgress(new ScanProgress
                {
                    CurrentDir = currentDir,
                    ScannedBytes = liveBytes,
                    ScannedFiles = liveFiles,
                    ScannedDirs = liveDirs,
                    ScannedEntries = used,
                    TotalBudget = MaxWalkEntries,
                    Percent = percent,
                    ElapsedMs = now - startedAt,
                });
            }
            catch
            {
                // UI 侧挂了也绝不能影响扫描
            }
        }

        // 根节点为空 → 列驱动器
        if (string.IsNullOrWhiteSpace(path))
        {
            var driveOutcome = new UsageOutcome
            {
                Path = "",
                // 根节点名称由前端词条渲染（"此电脑"），宿主只给空串
                Name = "",
                Drives = ListDrives(),
                ElapsedMs = Environment.TickCount64 - startedAt,
            };
            return driveOutcome;
        }

        if (!Directory.Exists(path))
        {
            // 路径不存在 / 不可访问：只回词条键与参数，界面文案由前端渲染
            return new UsageOutcome
            {
                Failure = new OutcomeFailure(
                    "pages.diskUsage.errors.pathNotAccessible",
                    new Dictionary<string, string> { ["path"] = path },
                    $"Directory not accessible: {path}"),
            };
        }

        int budget = MaxWalkEntries;
        bool truncated = false;
        var children = new List<UsageNode>();
        long totalSize = 0;
        int totalFiles = 0;
        int totalDirs = 0;

        IEnumerable<string> subDirs;
        IEnumerable<string> files;
        try
        {
            subDirs = Directory.EnumerateDirectories(path).ToList();
            files = Directory.EnumerateFiles(path).ToList();
        }
        catch (Exception ex)
        {
            // 读取失败：异常原文只作为 {reason} 参数与诊断 detail 透出
            return new UsageOutcome
            {
                Failure = new OutcomeFailure(
                    "pages.diskUsage.errors.readFailed",
                    new Dictionary<string, string> { ["path"] = path, ["reason"] = ex.Message },
                    $"Failed to read directory: {path} ({ex.Message})"),
            };
        }

        // 本层直接文件各自成项
        foreach (string file in files)
        {
            // 🔴 取消检查点：每处理一个文件查一次令牌。
            //    大目录（几十万文件）扫描要几十秒，没有检查点用户点「停止」会毫无反应。
            //    令牌检查是纳秒级，放在热循环里完全可接受。
            if (cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }
            if (budget-- <= 0)
            {
                truncated = true;
                break;
            }
            try
            {
                var info = new FileInfo(file);
                children.Add(new UsageNode
                {
                    Name = info.Name,
                    Path = info.FullName,
                    IsDirectory = false,
                    Size = info.Length,
                    FileCount = 1,
                    Modified = info.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss"),
                });
                totalSize += info.Length;
                totalFiles++;
                liveBytes = totalSize;
                liveFiles = totalFiles;
                liveDirs = totalDirs;
                liveBudget = budget;
                filesSinceReport++;
                Report(System.IO.Path.GetDirectoryName(file) ?? path);
            }
            catch (Exception ex)
            {
                warnings.Add($"{file}：{ex.Message}");
            }
        }

        foreach (string dir in subDirs)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }
            if (budget <= 0)
            {
                truncated = true;
                break;
            }
            Report(dir);
            (long size, int fileCount, int dirCount) = Measure(dir, ref budget, warnings, cancellationToken, (bytes, f, d, cur) =>
            {
                liveBytes = totalSize + bytes;
                liveFiles = totalFiles + f;
                liveDirs = totalDirs + d;
                liveBudget = budget;
                filesSinceReport++;
                Report(cur);
            });
            totalSize += size;
            totalFiles += fileCount;
            totalDirs += dirCount + 1;
            liveBytes = totalSize;
            liveFiles = totalFiles;
            liveDirs = totalDirs;
            liveBudget = budget;
            if (budget <= 0)
            {
                truncated = true;
            }
            string modified = "";
            try
            {
                modified = Directory.GetLastWriteTime(dir).ToString("yyyy-MM-dd HH:mm:ss");
            }
            catch
            {
                // 时间读不到不影响体积统计
            }
            children.Add(new UsageNode
            {
                Name = System.IO.Path.GetFileName(dir),
                Path = dir,
                IsDirectory = true,
                Size = size,
                FileCount = fileCount,
                Modified = modified,
            });
        }

        children.Sort(static (a, b) => b.Size.CompareTo(a.Size));

        int othersCount = 0;
        long othersSize = 0;
        if (children.Count > maxChildren)
        {
            for (int i = maxChildren; i < children.Count; i++)
            {
                othersCount++;
                othersSize += children[i].Size;
            }
            children.RemoveRange(maxChildren, children.Count - maxChildren);
        }

        return new UsageOutcome
        {
            Path = path,
            Name = System.IO.Path.GetFileName(path.TrimEnd('\\', '/')),
            TotalSize = totalSize,
            TotalFiles = totalFiles,
            TotalDirectories = totalDirs,
            ElapsedMs = Environment.TickCount64 - startedAt,
            Truncated = truncated,
            Children = children,
            OthersCount = othersCount,
            OthersSize = othersSize,
            Warnings = warnings,
        };
    }

    /// <summary>
    /// 递归统计一个目录的体积与文件数（不跟随符号链接/联接点）。
    /// </summary>
    /// <param name="dir">待统计目录</param>
    /// <param name="budget">剩余条目预算（引用传递，跨调用共享）</param>
    /// <param name="warnings">告警收集</param>
    /// <param name="cancellationToken">取消令牌：在每个目录与每个文件处检查</param>
    /// <param name="onTick">每处理一个文件回调一次（已累计字节 / 文件数 / 目录数 / 当前目录）。由调用方决定要不要节流上报 —— Measure 自己不做任何频率控制。</param>
    /// <returns>该子树的累计字节、文件数与目录数；预算耗尽时返回已统计到的部分。</returns>
    private static (long Size, int FileCount, int DirCount) Measure(
        string dir,
        ref int budget,
        List<string> warnings,
        CancellationToken cancellationToken,
        Action<long, int, int, string>? onTick = null)
    {
        long size = 0;
        int files = 0;
        int dirs = 0;
        var stack = new Stack<string>();
        stack.Push(dir);

        while (stack.Count > 0)
        {
            // 🔴 取消检查点：每个目录一次（目录级粒度足够，
            //    因为单个目录内的文件枚举通常在毫秒级完成）。
            if (cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }
            string current = stack.Pop();
            if (budget <= 0)
            {
                break;
            }
            try
            {
                foreach (string file in Directory.EnumerateFiles(current))
                {
                    // 🔴 取消检查点：文件级。目录里可能有几十万文件，
                    //    只在目录级检查会让「停止」延迟数秒才生效。
                    if (cancellationToken.IsCancellationRequested)
                    {
                        throw new OperationCanceledException(cancellationToken);
                    }
                    if (budget-- <= 0)
                    {
                        break;
                    }
                    try
                    {
                        size += new FileInfo(file).Length;
                        files++;
                        onTick?.Invoke(size, files, dirs, current);
                    }
                    catch
                    {
                        // 被占用 / 权限不足：跳过，不计数
                    }
                }
                foreach (string sub in Directory.EnumerateDirectories(current))
                {
                    if (IsReparsePoint(sub))
                    {
                        // 符号链接 / 联接点：体积归它指向的目标，这里跳过以免重复计数与成环
                        continue;
                    }
                    dirs++;
                    stack.Push(sub);
                }
            }
            catch (Exception ex)
            {
                warnings.Add($"{current}：{ex.Message}");
            }
        }

        return (size, files, dirs);
    }

    /// <summary>
    /// 判断目录是否为符号链接 / 联接点。
    /// </summary>
    /// <param name="dir">待检查的目录路径。</param>
    /// <returns>是重解析点（或属性读取失败）返回 <c>true</c>。</returns>
    private static bool IsReparsePoint(string dir)
    {
        try
        {
            return (new DirectoryInfo(dir).Attributes & FileAttributes.ReparsePoint) != 0;
        }
        catch
        {
            return true;
        }
    }
}
