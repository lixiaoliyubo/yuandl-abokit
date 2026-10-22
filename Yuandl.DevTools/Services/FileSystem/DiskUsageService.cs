using System.IO;

namespace Yuandl.DevTools.Services.FileSystem;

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
    /// <summary>单层最多返回的子项数（超出的合并为"其它"）。</summary>
    public const int MaxChildrenPerLevel = 200;

    /// <summary>递归时最多访问的条目数（防止误点 C:\ 卡住几分钟）。</summary>
    private const int MaxWalkEntries = 400_000;

    /// <summary>单个子项（对前端可见）。</summary>
    public sealed class UsageNode
    {
        public required string Name { get; init; }
        public required string Path { get; init; }
        /// <summary>是否目录</summary>
        public required bool IsDirectory { get; init; }
        /// <summary>占用字节数（目录为递归累加值）</summary>
        public required long Size { get; init; }
        /// <summary>目录内的文件数（文件恒为 1）</summary>
        public required int FileCount { get; init; }
        /// <summary>最后修改时间（ISO 8601 本地串）</summary>
        public string Modified { get; init; } = "";
    }

    /// <summary>扫描结果（对前端可见）。</summary>
    public sealed class UsageOutcome
    {
        public string? Error { get; init; }
        public string Path { get; init; } = "";
        public string Name { get; init; } = "";
        public long TotalSize { get; init; }
        public int TotalFiles { get; init; }
        public int TotalDirectories { get; init; }
        public long ElapsedMs { get; init; }
        /// <summary>是否因条目上限而提前收手（此时 TotalSize 是"至少这么大"）</summary>
        public bool Truncated { get; init; }
        public List<UsageNode> Children { get; init; } = [];
        /// <summary>被合并进"其它"的项数与它们的总字节</summary>
        public int OthersCount { get; init; }
        public long OthersSize { get; init; }
        public List<string> Warnings { get; init; } = [];
        /// <summary>各级驱动器容量（点根节点时给出，供顶部条形图）</summary>
        public List<DriveUsage> Drives { get; init; } = [];
    }

    /// <summary>驱动器容量（对前端可见）。</summary>
    public sealed class DriveUsage
    {
        public required string Name { get; init; }
        public long TotalBytes { get; init; }
        public long FreeBytes { get; init; }
        /// <summary>卷标（可能为空）</summary>
        public string Label { get; init; } = "";
    }

    /// <summary>
    /// 扫描一个目录（递归）。返回它的直接子项与总体积。
    /// </summary>
    /// <param name="path">根目录；空串则取全部驱动器</param>
    /// <param name="maxChildren">本层最多返回多少个子项</param>
    public Task<UsageOutcome> ScanAsync(string path, int maxChildren)
    {
        return Task.Run(() => Scan(path, maxChildren));
    }

    /// <summary>列出全部驱动器容量（顶部条形图）。</summary>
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

    private static UsageOutcome Scan(string path, int maxChildren)
    {
        long startedAt = Environment.TickCount64;
        maxChildren = Math.Clamp(maxChildren <= 0 ? MaxChildrenPerLevel : maxChildren, 10, 2000);
        var warnings = new List<string>();

        // 根节点为空 → 列驱动器
        if (string.IsNullOrWhiteSpace(path))
        {
            var driveOutcome = new UsageOutcome
            {
                Path = "",
                Name = "此电脑",
                Drives = ListDrives(),
                ElapsedMs = Environment.TickCount64 - startedAt,
            };
            return driveOutcome;
        }

        if (!Directory.Exists(path))
        {
            return new UsageOutcome { Error = $"目录不存在或不可访问：{path}" };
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
            return new UsageOutcome { Error = $"无法读取目录（{ex.Message}）：{path}" };
        }

        // 本层直接文件各自成项
        foreach (string file in files)
        {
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
            }
            catch (Exception ex)
            {
                warnings.Add($"{file}：{ex.Message}");
            }
        }

        foreach (string dir in subDirs)
        {
            if (budget <= 0)
            {
                truncated = true;
                break;
            }
            (long size, int fileCount, int dirCount) = Measure(dir, ref budget, warnings);
            totalSize += size;
            totalFiles += fileCount;
            totalDirs += dirCount + 1;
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

    /// <summary>递归统计一个目录的体积与文件数（不跟随符号链接/联接点）。</summary>
    private static (long Size, int FileCount, int DirCount) Measure(string dir, ref int budget, List<string> warnings)
    {
        long size = 0;
        int files = 0;
        int dirs = 0;
        var stack = new Stack<string>();
        stack.Push(dir);

        while (stack.Count > 0)
        {
            string current = stack.Pop();
            if (budget <= 0)
            {
                break;
            }
            try
            {
                foreach (string file in Directory.EnumerateFiles(current))
                {
                    if (budget-- <= 0)
                    {
                        break;
                    }
                    try
                    {
                        size += new FileInfo(file).Length;
                        files++;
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
