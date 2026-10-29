using System.IO;
using System.Security.Cryptography;

namespace Yuandl.Services.FileSystem;

/// <summary>
/// 文件 / 目录对比服务 —— 比对两棵目录树（或两个单文件）的差异。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么在宿主</b>：要遍历真实文件系统、读文件字节算哈希。浏览器里选目录只能靠
/// <c>webkitdirectory</c>（用户得再选一次、且拿不到绝对路径），本工具的价值恰恰是
/// "把上次发布的目录和这次逐个文件对一遍"，天然属于进程级能力。
/// </para>
/// <para>
/// <b>为什么"大小相同就跳过内容比对"是默认</b>：绝大多数文件没变，逐个读全量字节
/// 在 GB 级目录上是几十秒到几分钟的 IO。先比大小、再（可选）比 SHA-256，
/// 默认只比大小 —— 想要严格结果就把 <c>compareContent</c> 打开。
/// </para>
/// <para>
/// <b>结果是一次性返回而非消息回推</b>：扫描上界由"文件数 × 单文件哈希"决定，
/// 但常见项目只有几百个文件，同步等待一两秒可接受；文件数超过上限会**明确截断**
/// 并在 <c>truncated</c> 里如实告知，不静默丢数据。
/// </para>
/// </remarks>
public sealed class DirectoryCompareService
{
    /// <summary>
    /// 默认最多比对的条目数（超出截断，防误选 <c>C:\</c> 把界面撑死）。
    /// </summary>
    public const int DefaultMaxEntries = 60_000;

    /// <summary>
    /// 单个文件超过该大小且开启了内容比对时，退化为只比大小（读 2GB 不现实）。
    /// </summary>
    private const long ContentCompareSizeLimit = 512L * 1024 * 1024;

    /// <summary>
    /// 目录树条目（仅内部用，输出前会被铺平）。
    /// </summary>
    private sealed class TreeEntry
    {
        public required string RelativePath { get; init; }
        public required string AbsolutePath { get; init; }
        public required long Size { get; init; }
        public required DateTime ModifiedUtc { get; init; }
        public string? Hash { get; set; }
    }

    /// <summary>
    /// 单个差异项（对前端可见）。
    /// </summary>
    public sealed class DiffItem
    {
        /// <summary>
        /// 相对路径（用 <c>/</c> 归一，便于跨平台对照）。
        /// </summary>
        public required string Path { get; init; }

        /// <summary>
        /// 差异类型：<c>added</c>（只在右侧）/ <c>removed</c>（只在左侧）/
        /// <c>modified</c>（大小或内容不同）/ <c>same</c>（仅当 <c>includeSame</c>）。
        /// </summary>
        public required string Kind { get; init; }

        /// <summary>
        /// 左侧大小（不存在时为 0）
        /// </summary>
        public long LeftSize { get; init; }

        /// <summary>
        /// 右侧大小（不存在时为 0）
        /// </summary>
        public long RightSize { get; init; }

        /// <summary>
        /// 左侧修改时间（ISO 8601 本地时间串；不存在时为空）
        /// </summary>
        public string LeftModified { get; init; } = "";

        /// <summary>
        /// 右侧修改时间（ISO 8601 本地时间串；不存在时为空）
        /// </summary>
        public string RightModified { get; init; } = "";

        /// <summary>
        /// 判定为 modified 的**原因**（`size` / `content` / `time-only`）
        /// </summary>
        public string Reason { get; init; } = "";
    }

    /// <summary>
    /// 对比统计（对前端可见）。
    /// </summary>
    public sealed class DiffSummary
    {
        public int Added { get; init; }
        public int Removed { get; init; }
        public int Modified { get; init; }
        public int Same { get; init; }
        public long TotalLeftBytes { get; init; }
        public long TotalRightBytes { get; init; }
        public bool Truncated { get; init; }
        public long ElapsedMs { get; init; }

        /// <summary>
        /// 读不了 / 被占用的路径（不算失败，只如实列出）
        /// </summary>
        public List<OutcomeWarning> Warnings { get; init; } = [];
    }

    /// <summary>
    /// 对比结果（对前端可见）。
    /// </summary>
    public sealed class DiffOutcome
    {
        /// <summary>
        /// 失败信息（词条键 + 参数）；为 null 表示对比成功
        /// </summary>
        public OutcomeFailure? Failure { get; init; }

        /// <summary>
        /// 是否被用户取消。<c>true</c> 时 <see cref="Items"/> 是**已比对出的部分结果**。
        /// </summary>
        public bool Canceled { get; init; }

        public DiffSummary Summary { get; init; } = new();
        public List<DiffItem> Items { get; init; } = [];
    }

    /// <summary>
    /// 比对两个路径。
    /// </summary>
    /// <param name="leftPath">
    /// 左侧文件或目录
    /// </param>
    /// <param name="rightPath">
    /// 右侧文件或目录
    /// </param>
    /// <param name="compareContent">
    /// 是否按 SHA-256 比内容（否则大小相同即视为相同）
    /// </param>
    /// <param name="ignoreCase">
    /// 路径名是否忽略大小写（Windows 默认 true）
    /// </param>
    /// <param name="includeSame">
    /// 结果里是否带上"相同"的条目
    /// </param>
    /// <param name="excludeGlobs">
    /// 排除的目录/文件名（逗号分隔，通配 <c>*</c> <c>?</c>）
    /// </param>
    /// <param name="maxEntries">
    /// 最多比对条目数
    /// </param>
    /// <param name="cancellationToken">
    /// 取消令牌（页面「停止」按钮）。取消时返回 <see cref="DiffOutcome.Canceled"/>
    /// 为 <c>true</c> 的部分结果，不抛给前端。
    /// </param>
    public Task<DiffOutcome> CompareAsync(
        string leftPath,
        string rightPath,
        bool compareContent,
        bool ignoreCase,
        bool includeSame,
        string excludeGlobs,
        int maxEntries,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => Compare(leftPath, rightPath, compareContent, ignoreCase, includeSame, excludeGlobs, maxEntries, cancellationToken));
    }

    private static DiffOutcome Compare(
        string leftPath,
        string rightPath,
        bool compareContent,
        bool ignoreCase,
        bool includeSame,
        string excludeGlobs,
        int maxEntries,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(leftPath) || string.IsNullOrWhiteSpace(rightPath))
        {
            return new DiffOutcome
            {
                Failure = new OutcomeFailure("pages.directoryDiff.errors.pathsRequired", null, "Both paths are required"),
            };
        }
        if (!Exists(leftPath))
        {
            return new DiffOutcome
            {
                Failure = new OutcomeFailure(
                    "pages.directoryDiff.errors.leftNotExist",
                    new Dictionary<string, string> { ["path"] = leftPath },
                    $"Left path does not exist: {leftPath}"),
            };
        }
        if (!Exists(rightPath))
        {
            return new DiffOutcome
            {
                Failure = new OutcomeFailure(
                    "pages.directoryDiff.errors.rightNotExist",
                    new Dictionary<string, string> { ["path"] = rightPath },
                    $"Right path does not exist: {rightPath}"),
            };
        }
        bool leftIsDir = Directory.Exists(leftPath);
        bool rightIsDir = Directory.Exists(rightPath);
        if (leftIsDir != rightIsDir)
        {
            return new DiffOutcome
            {
                Failure = new OutcomeFailure("pages.directoryDiff.errors.typeMismatch", null, "Left and right types differ"),
            };
        }

        long startedAt = Environment.TickCount64;
        List<OutcomeWarning> warnings = [];
        maxEntries = Math.Clamp(maxEntries <= 0 ? DefaultMaxEntries : maxEntries, 100, 500_000);
        bool canceled = false;

        // 累积变量在 try 外声明：取消后 catch 里还要用它们拼「部分结果」
        bool leftTruncated = false;
        bool rightTruncated = false;
        bool hitItemCap = false;
        List<DiffItem> items = [];
        int added = 0, removed = 0, modified = 0, same = 0;
        long totalLeft = 0;
        long totalRight = 0;

        try
        {

        var comparer = ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        string[] patterns = excludeGlobs
            .Split([',', ';', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        Dictionary<string, TreeEntry> left = leftIsDir
            ? Walk(leftPath, patterns, maxEntries, warnings, cancellationToken, out leftTruncated)
            : SingleFile(leftPath, "左", warnings);
        Dictionary<string, TreeEntry> right = rightIsDir
            ? Walk(rightPath, patterns, maxEntries, warnings, cancellationToken, out rightTruncated)
            : SingleFile(rightPath, "右", warnings);

        // 单文件模式的两侧若文件名不同，也要能对上（否则永远是一 added 一 removed）
        if (!leftIsDir)
        {
            RenameKey(left, "左", "文件");
            left.Values.First().Hash = SafeHash(leftPath, warnings);
        }
        if (!rightIsDir)
        {
            RenameKey(right, "右", "文件");
            right.Values.First().Hash = SafeHash(rightPath, warnings);
        }

        totalLeft = left.Values.Sum(e => e.Size);
        totalRight = right.Values.Sum(e => e.Size);

        // 结果条数上限：几万条差异塞给 WebView 会卡死渲染，超出后只统计不列举
        int itemCap = Math.Clamp(maxEntries, 100, 50_000);

        var leftIndex = new Dictionary<string, TreeEntry>(left, comparer);
        var rightIndex = new Dictionary<string, TreeEntry>(right, comparer);

        foreach ((string key, TreeEntry entry) in leftIndex)
        {
            // 内容比对（SHA-256）可能逐文件读几 GB，每个条目都查一次取消
            cancellationToken.ThrowIfCancellationRequested();

            if (!rightIndex.TryGetValue(key, out TreeEntry? other))
            {
                removed++;
                if (items.Count < itemCap)
                {
                    items.Add(new DiffItem
                    {
                        Path = entry.RelativePath,
                        Kind = "removed",
                        LeftSize = entry.Size,
                        LeftModified = FormatTime(entry.ModifiedUtc),
                    });
                }
                else
                {
                    hitItemCap = true;
                }
                continue;
            }

            string reason = ClassifyReason(entry, other, compareContent, warnings);
            if (reason.Length == 0)
            {
                same++;
                if (includeSame)
                {
                    if (items.Count < itemCap)
                    {
                        items.Add(new DiffItem
                        {
                            Path = entry.RelativePath,
                            Kind = "same",
                            LeftSize = entry.Size,
                            RightSize = other.Size,
                            LeftModified = FormatTime(entry.ModifiedUtc),
                            RightModified = FormatTime(other.ModifiedUtc),
                        });
                    }
                    else
                    {
                        hitItemCap = true;
                    }
                }
            }
            else
            {
                modified++;
                if (items.Count < itemCap)
                {
                    items.Add(new DiffItem
                    {
                        Path = entry.RelativePath,
                        Kind = "modified",
                        LeftSize = entry.Size,
                        RightSize = other.Size,
                        LeftModified = FormatTime(entry.ModifiedUtc),
                        RightModified = FormatTime(other.ModifiedUtc),
                        Reason = reason,
                    });
                }
                else
                {
                    hitItemCap = true;
                }
            }
        }

        foreach ((string key, TreeEntry entry) in rightIndex)
        {
            if (leftIndex.ContainsKey(key))
            {
                continue;
            }
            added++;
            if (items.Count < itemCap)
            {
                items.Add(new DiffItem
                {
                    Path = entry.RelativePath,
                    Kind = "added",
                    RightSize = entry.Size,
                    RightModified = FormatTime(entry.ModifiedUtc),
                });
            }
            else
            {
                hitItemCap = true;
            }
        }

        // 差异项按路径排序：同目录的文件聚在一起，比按类型分组更好读
        items.Sort(static (a, b) => string.CompareOrdinal(a.Path, b.Path));

        // ── 取消不是错误：收编为部分结果 ──
        }
        catch (OperationCanceledException)
        {
            canceled = true;
        }

        return new DiffOutcome
        {
            Canceled = canceled,
            Summary = new DiffSummary
            {
                Added = added,
                Removed = removed,
                Modified = modified,
                Same = same,
                TotalLeftBytes = totalLeft,
                TotalRightBytes = totalRight,
                Truncated = leftTruncated || rightTruncated || hitItemCap,
                ElapsedMs = Environment.TickCount64 - startedAt,
                Warnings = warnings,
            },
            Items = items,
        };
    }

    /// <summary>
    /// 判断一个同名条目算不算"已改"，返回原因（空串 = 相同）。
    /// </summary>
    private static string ClassifyReason(TreeEntry left, TreeEntry right, bool compareContent, List<OutcomeWarning> warnings)
    {
        if (left.Size != right.Size)
        {
            return "size";
        }
        if (!compareContent)
        {
            return "";
        }
        if (left.Size > ContentCompareSizeLimit)
        {
            warnings.Add(new OutcomeWarning(
                "pages.directoryDiff.warnings.contentSkippedTooLarge",
                new Dictionary<string, string> { ["path"] = left.AbsolutePath }));
            return "";
        }
        left.Hash ??= SafeHash(left.AbsolutePath, warnings);
        right.Hash ??= SafeHash(right.AbsolutePath, warnings);
        if (left.Hash.Length == 0 || right.Hash.Length == 0)
        {
            return "";
        }
        return string.Equals(left.Hash, right.Hash, StringComparison.OrdinalIgnoreCase) ? "" : "content";
    }

    /// <summary>
    /// 算 SHA-256；读不了就记 warning 并回空串（后面的判定会退化为"按大小相同"）。
    /// </summary>
    private static string SafeHash(string absolutePath, List<OutcomeWarning> warnings)
    {
        try
        {
            using FileStream stream = File.OpenRead(absolutePath);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
        catch (Exception ex)
        {
            warnings.Add(new OutcomeWarning(
                "pages.directoryDiff.warnings.contentCompareFailed",
                new Dictionary<string, string> { ["path"] = absolutePath, ["reason"] = ex.Message }));
            return "";
        }
    }

    /// <summary>
    /// 递归扫描目录，返回"相对路径 → 条目"（相对路径用 <c>/</c> 归一）。
    /// </summary>
    private static Dictionary<string, TreeEntry> Walk(
        string root,
        string[] excludePatterns,
        int maxEntries,
        List<OutcomeWarning> warnings,
        CancellationToken cancellationToken,
        out bool truncated)
    {
        var map = new Dictionary<string, TreeEntry>(StringComparer.Ordinal);
        truncated = false;
        var stack = new Stack<(string Dir, string Prefix)>();
        stack.Push((root, ""));

        while (stack.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            (string dir, string prefix) = stack.Pop();
            IEnumerable<string> files;
            IEnumerable<string> subDirs;
            try
            {
                files = Directory.EnumerateFiles(dir);
                subDirs = Directory.EnumerateDirectories(dir);
            }
            catch (Exception ex)
            {
                warnings.Add(new OutcomeWarning(
                    "pages.directoryDiff.warnings.readFailed",
                    new Dictionary<string, string> { ["path"] = dir, ["reason"] = ex.Message }));
                continue;
            }

            foreach (string file in files)
            {
                string name = Path.GetFileName(file);
                if (IsExcluded(name, prefix, excludePatterns))
                {
                    continue;
                }
                if (map.Count >= maxEntries)
                {
                    truncated = true;
                    return map;
                }
                try
                {
                    var info = new FileInfo(file);
                    map[prefix + name] = new TreeEntry
                    {
                        RelativePath = prefix + name,
                        AbsolutePath = file,
                        Size = info.Length,
                        ModifiedUtc = info.LastWriteTimeUtc,
                    };
                }
                catch (Exception ex)
                {
                    warnings.Add(new OutcomeWarning(
                        "pages.directoryDiff.warnings.readFailed",
                        new Dictionary<string, string> { ["path"] = file, ["reason"] = ex.Message }));
                }
            }

            foreach (string sub in subDirs)
            {
                string name = Path.GetFileName(sub);
                string subPrefix = prefix + name + "/";
                if (IsExcluded(name, prefix, excludePatterns))
                {
                    continue;
                }
                stack.Push((sub, subPrefix));
            }
        }

        return map;
    }

    /// <summary>
    /// 单文件模式：把文件本身当成一个固定 key 的条目。
    /// </summary>
    private static Dictionary<string, TreeEntry> SingleFile(string path, string side, List<OutcomeWarning> warnings)
    {
        var map = new Dictionary<string, TreeEntry>(StringComparer.Ordinal);
        try
        {
            var info = new FileInfo(path);
            map[$"{side}"] = new TreeEntry
            {
                RelativePath = Path.GetFileName(path),
                AbsolutePath = path,
                Size = info.Length,
                ModifiedUtc = info.LastWriteTimeUtc,
            };
        }
        catch (Exception ex)
        {
            warnings.Add(new OutcomeWarning(
                "pages.directoryDiff.warnings.readFailed",
                new Dictionary<string, string> { ["path"] = path, ["reason"] = ex.Message }));
        }
        return map;
    }

    private static void RenameKey(Dictionary<string, TreeEntry> map, string oldKey, string newKey)
    {
        if (map.TryGetValue(oldKey, out TreeEntry? entry))
        {
            map.Remove(oldKey);
            map[newKey] = entry;
        }
    }

    /// <summary>
    /// 通配匹配（<c>*</c> / <c>?</c>），大小写不敏感 —— 按 Windows 习惯。
    /// </summary>
    private static bool IsExcluded(string name, string prefix, string[] patterns)
    {
        if (patterns.Length == 0)
        {
            return false;
        }
        foreach (string pattern in patterns)
        {
            if (WildcardMatch(name, pattern) || WildcardMatch(prefix + name, pattern))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// 轻量通配（只支持 <c>*</c> 与 <c>?</c>，够用且无正则编译开销）。
    /// </summary>
    private static bool WildcardMatch(string text, string pattern)
    {
        int t = 0, p = 0, star = -1, mark = 0;
        while (t < text.Length)
        {
            if (p < pattern.Length && (pattern[p] == '?' || char.ToLowerInvariant(pattern[p]) == char.ToLowerInvariant(text[t])))
            {
                t++;
                p++;
            }
            else if (p < pattern.Length && pattern[p] == '*')
            {
                star = p++;
                mark = t;
            }
            else if (star >= 0)
            {
                p = star + 1;
                t = ++mark;
            }
            else
            {
                return false;
            }
        }
        while (p < pattern.Length && pattern[p] == '*')
        {
            p++;
        }
        return p == pattern.Length;
    }

    private static bool Exists(string path) => Directory.Exists(path) || File.Exists(path);

    private static string FormatTime(DateTime utc) =>
        utc == default ? "" : utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
}
