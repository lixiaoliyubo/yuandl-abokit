// 【模块】Yuandl.Services/FileSystem/GitHealthService.cs
// 【前端入口】经宿主桥接 NativeBridge.GitHealth 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using Yuandl.Common.Bridge;

namespace Yuandl.Services.FileSystem;

/// <summary>
/// Git 仓库体检（#50）：只读解析 <c>.git</c>，量体积、找大对象、看分支与远端。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么不用 git 命令行</b>：这页的用途是「仓库为什么这么大」，
/// 用户很可能在一台没装 Git 的机器上排查一个拷过来的仓库；而且
/// <c>git count-objects -vH</c> 只给汇总，给不出「哪几个对象最大」。
/// 因此这里直接读 <c>.git</c> 结构：<c>objects/pack/*.idx</c> + pack 对象头 +
/// 松散对象 zlib 头。
/// </para>
/// <para>
/// 🔴 <b>全程只读</b>：不写 <c>.git</c>、不执行 <c>gc</c>、不加锁。用户看到结论后
/// 自己决定要不要 <c>git gc</c> —— 体检工具改仓库是本末倒置。
/// </para>
/// <para>
/// <b>已知局限</b>：pack 里 delta 压缩的对象（<c>OFS_DELTA</c> / <c>REF_DELTA</c>）
/// 头部记录的是**增量数据大小**而非最终大小，应用 delta 才能算出真实体积。
/// 这里不计入大对象排行，并在 <see cref="GitHealthResult.Warnings"/> 里说明 ——
/// 报一个偏小的数字比报一个错的数字好。
/// </para>
/// </remarks>
public static class GitHealthService
{
    /// <summary>
    /// 单个 idx 文件的解析上限（字节）；超过认为对象数过多，跳过 pack 明细。
    /// </summary>
    private const long MaxIdxBytes = 128L * 1024 * 1024;

    /// <summary>
    /// .git 内「值得看一眼」的文件下限（1 MB）。
    /// </summary>
    private const long LargeGitFileBytes = 1024 * 1024;

    /// <summary>
    /// 大对象排行上限（防止传入过大的值把结果撑爆）。
    /// </summary>
    private const int MaxTopCount = 200;

    /// <summary>
    /// 体检一个仓库（或仓库内任意路径）。
    /// </summary>
    /// <param name="path">仓库目录 / 仓库内文件 / 仓库内子目录。</param>
    /// <param name="topCount">大对象排行条数（1~200）。</param>
    /// <returns>体检结果。</returns>
    /// <exception cref="HostMessageException">
    /// 找不到 <c>.git</c> 时抛出 <c>pages.gitHealth.errors.notRepo</c>。
    /// </exception>
    public static GitHealthResult Inspect(string path, int topCount)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new HostMessageException("pages.gitHealth.errors.pathRequired");
        }

        string start = Path.GetFullPath(path.Trim());
        if (File.Exists(start))
        {
            start = Path.GetDirectoryName(start) ?? start;
        }

        (string repoRoot, string gitDir) = ResolveGitDir(start);
        var warnings = new List<string>();

        // HEAD / 分支 / tag
        string headText = ReadTextOrEmpty(Path.Combine(gitDir, "HEAD")).Trim();
        string branch = string.Empty;
        bool detached = false;
        string headSha = string.Empty;
        if (headText.StartsWith("ref:", StringComparison.Ordinal))
        {
            branch = headText[4..].Trim();
            if (branch.StartsWith("refs/heads/", StringComparison.Ordinal))
            {
                branch = branch["refs/heads/".Length..];
            }

            headSha = ReadTextOrEmpty(Path.Combine(gitDir, headText[4..].Trim().Replace('/', Path.DirectorySeparatorChar))).Trim();
        }
        else
        {
            detached = true;
            headSha = headText;
        }

        (List<string> branches, List<string> tags) = ReadRefs(gitDir);
        if (!string.IsNullOrEmpty(branch) && !branches.Contains(branch, StringComparer.Ordinal))
        {
            branches.Insert(0, branch);
        }

        // 远端
        string remoteUrl = ReadRemoteUrl(Path.Combine(gitDir, "config"));

        // 最近提交时间：logs/HEAD 最后一行的 unix 时间戳（比文件 mtime 靠谱）
        DateTimeOffset? lastCommit = ReadLastCommitTime(Path.Combine(gitDir, "logs", "HEAD"));

        // 对象统计
        var objectsDir = Path.Combine(gitDir, "objects");
        var packStats = new PackStatistics();
        var topBlobs = new List<GitObjectEntry>();
        int top = Math.Clamp(topCount <= 0 ? 20 : topCount, 1, MaxTopCount);

        string packDir = Path.Combine(objectsDir, "pack");
        if (Directory.Exists(packDir))
        {
            foreach (string idx in Directory.EnumerateFiles(packDir, "*.idx"))
            {
                try
                {
                    ScanPack(idx, packStats, topBlobs, top, warnings);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    warnings.Add($"{Path.GetFileName(idx)}: {ex.Message}");
                }
            }
        }

        ScanLooseObjects(objectsDir, packStats, topBlobs, top);

        // .git 下的体积构成
        long totalBytes = 0;
        var largeFiles = new List<GitLooseFile>();
        try
        {
            foreach (FileInfo file in new DirectoryInfo(gitDir).EnumerateFiles("*", SearchOption.AllDirectories))
            {
                totalBytes += file.Length;
                if (file.Length >= LargeGitFileBytes)
                {
                    largeFiles.Add(new GitLooseFile(
                        Path.GetRelativePath(gitDir, file.FullName).Replace('\\', '/'),
                        file.Length));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warnings.Add(ex.Message);
        }

        largeFiles.Sort(static (left, right) => right.Size.CompareTo(left.Size));
        if (largeFiles.Count > 50)
        {
            largeFiles.RemoveRange(50, largeFiles.Count - 50);
        }

        topBlobs.Sort(static (left, right) => right.Size.CompareTo(left.Size));
        if (topBlobs.Count > top)
        {
            topBlobs.RemoveRange(top, topBlobs.Count - top);
        }

        if (packStats.DeltaBlobs > 0)
        {
            warnings.Add($"deltaBlobs:{packStats.DeltaBlobs}");
        }

        bool isWorktree = File.Exists(Path.Combine(repoRoot, ".git"));

        return new GitHealthResult(
            repoRoot,
            gitDir,
            isWorktree,
            branch,
            detached,
            headSha,
            branches.Take(200).ToArray(),
            tags.Take(200).ToArray(),
            branches.Count,
            tags.Count,
            lastCommit,
            remoteUrl,
            totalBytes,
            packStats.PackBytes,
            packStats.LooseBytes,
            packStats.PackedObjectCount,
            packStats.LooseCount,
            packStats.TotalObjects,
            packStats.Commits,
            packStats.Trees,
            packStats.Blobs,
            packStats.Tags,
            packStats.UncompressedBytes,
            largeFiles,
            topBlobs,
            warnings);
    }

    /// <summary>
    /// 从任意目录向上找 <c>.git</c>。
    /// </summary>
    /// <param name="start">起始目录。</param>
    /// <returns>仓库工作区根与 git 目录。</returns>
    /// <exception cref="HostMessageException">找不到时抛出。</exception>
    private static (string RepoRoot, string GitDir) ResolveGitDir(string start)
    {
        string? current = start;
        for (int depth = 0; depth < 24 && !string.IsNullOrEmpty(current); depth++)
        {
            string candidate = Path.Combine(current, ".git");
            if (Directory.Exists(candidate))
            {
                return (current, candidate);
            }

            if (File.Exists(candidate))
            {
                // worktree / submodule：.git 是文本文件，内容形如 "gitdir: D:/x/.git/worktrees/a"
                string content = ReadTextOrEmpty(candidate).Trim();
                if (content.StartsWith("gitdir:", StringComparison.OrdinalIgnoreCase))
                {
                    string target = content["gitdir:".Length..].Trim();
                    string resolved = Path.GetFullPath(Path.IsPathRooted(target)
                        ? target
                        : Path.Combine(current, target));
                    if (Directory.Exists(resolved))
                    {
                        return (current, resolved);
                    }
                }
            }

            current = Path.GetDirectoryName(current);
        }

        throw new HostMessageException("pages.gitHealth.errors.notRepo", null, start);
    }

    /// <summary>
    /// 读分支与 tag（松散 refs + <c>packed-refs</c>）。
    /// </summary>
    /// <param name="gitDir">git 目录。</param>
    /// <returns>按序排列的分支名与 tag 名（已去掉 <c>refs/heads/</c> 等前缀）。</returns>
    private static (List<string> Branches, List<string> Tags) ReadRefs(string gitDir)
    {
        var branches = new List<string>();
        var tags = new List<string>();

        CollectRefs(Path.Combine(gitDir, "refs", "heads"), string.Empty, branches);
        CollectRefs(Path.Combine(gitDir, "refs", "tags"), string.Empty, tags);

        string packed = Path.Combine(gitDir, "packed-refs");
        if (File.Exists(packed))
        {
            foreach (string line in File.ReadLines(packed))
            {
                if (line.Length == 0 || line[0] is '#' or '^')
                {
                    continue;
                }

                int space = line.IndexOf(' ');
                if (space <= 0 || space == line.Length - 1)
                {
                    continue;
                }

                string name = line[(space + 1)..].Trim();
                if (name.StartsWith("refs/heads/", StringComparison.Ordinal))
                {
                    branches.Add(name["refs/heads/".Length..]);
                }
                else if (name.StartsWith("refs/tags/", StringComparison.Ordinal))
                {
                    tags.Add(name["refs/tags/".Length..]);
                }
            }
        }

        branches.Sort(StringComparer.Ordinal);
        tags.Sort(StringComparer.Ordinal);
        return (branches, tags);
    }

    /// <summary>
    /// 递归收集 refs 目录下的引用名（相对 <paramref name="prefix"/> 拼接）。
    /// </summary>
    /// <param name="directory">当前目录。</param>
    /// <param name="prefix">相对前缀。</param>
    /// <param name="sink">收集器。</param>
    private static void CollectRefs(string directory, string prefix, List<string> sink)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        try
        {
            foreach (string file in Directory.EnumerateFiles(directory))
            {
                sink.Add(prefix.Length == 0 ? Path.GetFileName(file) : prefix + "/" + Path.GetFileName(file));
            }

            foreach (string child in Directory.EnumerateDirectories(directory))
            {
                string name = Path.GetFileName(child);
                CollectRefs(child, prefix.Length == 0 ? name : prefix + "/" + name, sink);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 单个目录读不动就跳过
        }
    }

    /// <summary>
    /// 解析 <c>.git/config</c> 取 origin 的 url（只认最常见的 <c>[remote "origin"]</c> 段）。
    /// </summary>
    /// <param name="configPath">config 路径。</param>
    /// <returns>origin 的 url；无该段、无 url 行或读失败时为空串。</returns>
    private static string ReadRemoteUrl(string configPath)
    {
        if (!File.Exists(configPath))
        {
            return string.Empty;
        }

        bool inOrigin = false;
        try
        {
            foreach (string raw in File.ReadLines(configPath))
            {
                string line = raw.Trim();
                if (line.StartsWith('['))
                {
                    inOrigin = line.Replace(" ", string.Empty, StringComparison.Ordinal)
                        .Equals("[remote\"origin\"]", StringComparison.OrdinalIgnoreCase);
                    continue;
                }

                if (!inOrigin || !line.StartsWith("url", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                int eq = line.IndexOf('=');
                if (eq > 0)
                {
                    return line[(eq + 1)..].Trim();
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return string.Empty;
        }

        return string.Empty;
    }

    /// <summary>
    /// 从 <c>logs/HEAD</c> 最后一行取最近提交时间。
    /// </summary>
    /// <param name="logPath">logs/HEAD 路径。</param>
    /// <returns>最近一次提交的时间；文件缺失、末行格式不符或时间戳非法时为 <c>null</c>。</returns>
    private static DateTimeOffset? ReadLastCommitTime(string logPath)
    {
        if (!File.Exists(logPath))
        {
            return null;
        }

        try
        {
            // 大仓库的 reflog 可能有几 MB；只读尾部 8KB 足够拿到最后一行
            using var stream = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            long length = stream.Length;
            int take = (int)Math.Min(8192, length);
            stream.Seek(-take, SeekOrigin.End);
            byte[] buffer = new byte[take];
            int read = stream.Read(buffer, 0, take);
            string text = Encoding.UTF8.GetString(buffer, 0, read);
            string[] lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length == 0)
            {
                return null;
            }

            // 行格式：<old> <new> <name> <email> <unix> <tz>\t<message>
            string last = lines[^1].Trim();
            string[] parts = last.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 5)
            {
                return null;
            }

            return long.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out long seconds)
                ? DateTimeOffset.FromUnixTimeSeconds(seconds)
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>
    /// 解析一个 pack（<c>.idx</c> + <c>.pack</c>），累计体积统计并收集大 blob。
    /// </summary>
    /// <param name="idxPath">idx 文件路径。</param>
    /// <param name="stats">统计累加器。</param>
    /// <param name="topBlobs">大对象排行（持续维护）。</param>
    /// <param name="top">排行容量。</param>
    /// <param name="warnings">告警收集器。</param>
    private static void ScanPack(
        string idxPath,
        PackStatistics stats,
        List<GitObjectEntry> topBlobs,
        int top,
        List<string> warnings)
    {
        var packPath = Path.ChangeExtension(idxPath, ".pack");
        if (!File.Exists(packPath))
        {
            warnings.Add($"{Path.GetFileName(packPath)}: missing");
            return;
        }

        long idxLength = new FileInfo(idxPath).Length;
        if (idxLength > MaxIdxBytes)
        {
            warnings.Add($"{Path.GetFileName(idxPath)}: tooLarge");
            return;
        }

        List<(string Sha, long Offset)> entries = ReadIdx(idxPath);
        stats.PackBytes += new FileInfo(packPath).Length;
        stats.PackedObjectCount += entries.Count;

        using var pack = new FileStream(
            packPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite,
            bufferSize: 1 << 16);

        foreach ((string sha, long offset) in entries)
        {
            if (offset <= 0 || offset >= pack.Length)
            {
                continue;
            }

            pack.Seek(offset, SeekOrigin.Begin);
            if (!TryReadPackHeader(pack, out int type, out long size))
            {
                continue;
            }

            stats.TotalObjects++;
            stats.UncompressedBytes += size;

            switch (type)
            {
                case 1:
                    stats.Commits++;
                    break;
                case 2:
                    stats.Trees++;
                    break;
                case 3:
                    stats.Blobs++;
                    AddTopBlob(topBlobs, new GitObjectEntry(sha, size, "pack"), top);
                    break;
                case 4:
                    stats.Tags++;
                    break;
                case 6:
                case 7:
                    stats.DeltaBlobs++;
                    break;
                default:
                    break;
            }
        }
    }

    /// <summary>
    /// 读 pack 中某个对象的头（type + 未压缩大小）。
    /// </summary>
    /// <param name="stream">pack 流（位置在对象头）。</param>
    /// <param name="type">对象类型（1 commit / 2 tree / 3 blob / 4 tag / 6 ofs-delta / 7 ref-delta）。</param>
    /// <param name="size">未压缩大小。</param>
    /// <returns>头部完整且类型合法时为 <see langword="true"/>；流已结束或变长编码越界时为 <see langword="false"/>。</returns>
    private static bool TryReadPackHeader(Stream stream, out int type, out long size)
    {
        type = 0;
        size = 0;
        int first = stream.ReadByte();
        if (first < 0)
        {
            return false;
        }

        type = (first >> 4) & 0x07;
        size = first & 0x0F;
        int shift = 4;
        int current = first;
        while ((current & 0x80) != 0)
        {
            current = stream.ReadByte();
            if (current < 0 || shift > 60)
            {
                return false;
            }

            size |= (long)(current & 0x7F) << shift;
            shift += 7;
        }

        return type != 0;
    }

    /// <summary>
    /// 解析 idx（支持 v1 与 v2 两种格式）。
    /// </summary>
    /// <param name="idxPath">idx 路径。</param>
    /// <returns>`(sha, pack 内偏移)` 列表。</returns>
    private static List<(string Sha, long Offset)> ReadIdx(string idxPath)
    {
        using var stream = new FileStream(idxPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new BinaryReader(stream, Encoding.ASCII, leaveOpen: true);

        uint magic = reader.ReadUInt32();
        bool v2 = magic == 0xFF744F63;
        uint version = v2 ? reader.ReadUInt32() : 1;
        if (v2 && version != 2)
        {
            throw new InvalidDataException($"unsupported idx version {version}");
        }

        var fanout = new uint[256];
        for (int i = 0; i < 256; i++)
        {
            fanout[i] = reader.ReadUInt32();
        }

        int count = checked((int)fanout[255]);
        var result = new List<(string, long)>(count);

        if (!v2)
        {
            // v1：[fanout][N × (4 字节偏移 + 20 字节 sha)]
            for (int i = 0; i < count; i++)
            {
                uint offset = ReadBigEndianUInt32(reader);
                string sha = Convert.ToHexString(reader.ReadBytes(20)).ToLowerInvariant();
                result.Add((sha, offset));
            }

            return result;
        }

        var shas = new string[count];
        for (int i = 0; i < count; i++)
        {
            shas[i] = Convert.ToHexString(reader.ReadBytes(20)).ToLowerInvariant();
        }

        // CRC 表（用不到，但要跳过）
        _ = reader.ReadBytes(checked(count * 4));

        var offsets = new uint[count];
        for (int i = 0; i < count; i++)
        {
            offsets[i] = ReadBigEndianUInt32(reader);
        }

        long largeTableStart = stream.Position;
        for (int i = 0; i < count; i++)
        {
            uint raw = offsets[i];
            long offset;
            if ((raw & 0x80000000) != 0)
            {
                // 🔴 large offset 表的位置在进循环前就固定了，循环里**不能**跟 position 更新 ——
                // 否则读第二条 large offset 时会以第一条的落点为基准，偏移全错。
                long index = raw & 0x7FFFFFFF;
                stream.Seek(largeTableStart + (index * 8), SeekOrigin.Begin);
                offset = ReadBigEndianInt64(reader);
            }
            else
            {
                offset = raw;
            }

            result.Add((shas[i], offset));
        }

        return result;
    }

    /// <summary>
    /// 扫描松散对象：累计体积，并从 zlib 头里读出对象类型与大小。
    /// </summary>
    /// <param name="objectsDir">objects 目录。</param>
    /// <param name="stats">统计累加器。</param>
    /// <param name="topBlobs">大对象排行。</param>
    /// <param name="top">排行容量。</param>
    private static void ScanLooseObjects(
        string objectsDir,
        PackStatistics stats,
        List<GitObjectEntry> topBlobs,
        int top)
    {
        if (!Directory.Exists(objectsDir))
        {
            return;
        }

        foreach (string dir in Directory.EnumerateDirectories(objectsDir))
        {
            string name = Path.GetFileName(dir);
            if (name.Length != 2 || !IsHex(name))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(dir))
            {
                string objectName = Path.GetFileName(file);
                if (objectName.Length != 38 || !IsHex(objectName))
                {
                    continue;
                }

                long length;
                try
                {
                    length = new FileInfo(file).Length;
                }
                catch (IOException)
                {
                    continue;
                }

                stats.LooseBytes += length;
                stats.LooseCount++;
                stats.TotalObjects++;

                if (!TryReadLooseHeader(file, out string type, out long size))
                {
                    continue;
                }

                stats.UncompressedBytes += size;
                switch (type)
                {
                    case "commit":
                        stats.Commits++;
                        break;
                    case "tree":
                        stats.Trees++;
                        break;
                    case "blob":
                        stats.Blobs++;
                        AddTopBlob(topBlobs, new GitObjectEntry(name + objectName, size, "loose"), top);
                        break;
                    case "tag":
                        stats.Tags++;
                        break;
                    default:
                        break;
                }
            }
        }
    }

    /// <summary>
    /// 读松散对象 zlib 流开头的 <c>&lt;type&gt; &lt;size&gt;\0</c> 头。
    /// </summary>
    /// <param name="path">对象文件路径。</param>
    /// <param name="type">对象类型（commit / tree / blob / tag）。</param>
    /// <param name="size">未压缩大小。</param>
    /// <returns>成功解出头时为 <see langword="true"/>；文件读不动、无 <c>\0</c> 分隔或大小非法时为 <see langword="false"/>。</returns>
    private static bool TryReadLooseHeader(string path, out string type, out long size)
    {
        type = string.Empty;
        size = 0;

        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var zlib = new ZLibStream(file, CompressionMode.Decompress);
            Span<byte> buffer = stackalloc byte[64];
            int read = zlib.Read(buffer);
            if (read <= 0)
            {
                return false;
            }

            int nul = buffer[..read].IndexOf((byte)0);
            if (nul <= 0)
            {
                return false;
            }

            string header = Encoding.ASCII.GetString(buffer[..nul]);
            int space = header.IndexOf(' ');
            if (space <= 0)
            {
                return false;
            }

            type = header[..space];
            return long.TryParse(header[(space + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out size);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// 把候选对象塞进排行（保持「最多 top 条」）。
    /// </summary>
    /// <param name="sink">排行列表。</param>
    /// <param name="entry">候选对象。</param>
    /// <param name="top">容量。</param>
    private static void AddTopBlob(List<GitObjectEntry> sink, GitObjectEntry entry, int top)
    {
        if (entry.Size <= 0)
        {
            return;
        }

        if (sink.Count >= top)
        {
            // 找当前最小的一条，比它大才替换
            int minIndex = 0;
            for (int i = 1; i < sink.Count; i++)
            {
                if (sink[i].Size < sink[minIndex].Size)
                {
                    minIndex = i;
                }
            }

            if (sink[minIndex].Size >= entry.Size)
            {
                return;
            }

            sink[minIndex] = entry;
            return;
        }

        sink.Add(entry);
    }

    /// <summary>
    /// 判断字符串是否全部为十六进制字符。
    /// </summary>
    /// <param name="text">待判定文本。</param>
    /// <returns>全部字符都是十六进制时为 <see langword="true"/>；空串也返回 <see langword="true"/>。</returns>
    private static bool IsHex(string text)
    {
        foreach (char c in text)
        {
            if (!char.IsAsciiHexDigit(c))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 读大端 32 位无符号整数。
    /// </summary>
    /// <param name="reader">读取器。</param>
    /// <returns>读到的 32 位无符号整数。</returns>
    private static uint ReadBigEndianUInt32(BinaryReader reader)
    {
        Span<byte> buffer = stackalloc byte[4];
        int read = reader.Read(buffer);
        if (read != 4)
        {
            throw new InvalidDataException("unexpected end of idx");
        }

        return (uint)((buffer[0] << 24) | (buffer[1] << 16) | (buffer[2] << 8) | buffer[3]);
    }

    /// <summary>
    /// 读大端 64 位整数（idx v2 的 large offset 表）。
    /// </summary>
    /// <param name="reader">读取器。</param>
    /// <returns>读到的 64 位有符号整数（pack 内偏移）。</returns>
    private static long ReadBigEndianInt64(BinaryReader reader)
    {
        Span<byte> buffer = stackalloc byte[8];
        int read = reader.Read(buffer);
        if (read != 8)
        {
            throw new InvalidDataException("unexpected end of idx large offset table");
        }

        long value = 0;
        foreach (byte b in buffer)
        {
            value = (value << 8) | b;
        }

        return value;
    }

    /// <summary>
    /// 读文本文件；不存在或读不动时返回空串。
    /// </summary>
    /// <param name="path">文件路径。</param>
    /// <returns>文件全文；不存在或读取抛 IO/权限异常时为空串。</returns>
    private static string ReadTextOrEmpty(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : string.Empty;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// 统计累加器（pack 与松散对象共用一个口径）。
    /// </summary>
    private sealed class PackStatistics
    {
        /// <summary>
        /// pack 文件总字节。
        /// </summary>
        public long PackBytes { get; set; }

        /// <summary>
        /// 松散对象文件总字节。
        /// </summary>
        public long LooseBytes { get; set; }

        /// <summary>
        /// pack 内对象数。
        /// </summary>
        public int PackedObjectCount { get; set; }

        /// <summary>
        /// 松散对象数。
        /// </summary>
        public int LooseCount { get; set; }

        /// <summary>
        /// 对象总数。
        /// </summary>
        public long TotalObjects { get; set; }

        /// <summary>
        /// commit 数。
        /// </summary>
        public long Commits { get; set; }

        /// <summary>
        /// tree 数。
        /// </summary>
        public long Trees { get; set; }

        /// <summary>
        /// blob 数。
        /// </summary>
        public long Blobs { get; set; }

        /// <summary>
        /// annotated tag 数。
        /// </summary>
        public long Tags { get; set; }

        /// <summary>
        /// delta 压缩对象数（不计入大对象排行）。
        /// </summary>
        public long DeltaBlobs { get; set; }

        /// <summary>
        /// 未压缩总字节（估算）。
        /// </summary>
        public long UncompressedBytes { get; set; }
    }
}

/// <summary>
/// 体检结果。
/// </summary>
/// <param name="RepoRoot">工作区根目录。</param>
/// <param name="GitDir">实际 .git 目录（worktree 时不是 <c>RepoRoot/.git</c>）。</param>
/// <param name="IsWorktree">是否为 worktree / submodule（<c>.git</c> 是文件）。</param>
/// <param name="Branch">当前分支名（detached 时为空）。</param>
/// <param name="Detached">是否处于 detached HEAD。</param>
/// <param name="HeadSha">HEAD 指向的提交。</param>
/// <param name="Branches">本地分支（最多 200 条）。</param>
/// <param name="Tags">tag（最多 200 条）。</param>
/// <param name="BranchCount">本地分支总数。</param>
/// <param name="TagCount">tag 总数。</param>
/// <param name="LastCommitUtc">最近一次提交时间（reflog 末行）。</param>
/// <param name="RemoteUrl">origin 的 url。</param>
/// <param name="TotalBytes">.git 目录总字节。</param>
/// <param name="PackBytes">pack 文件总字节。</param>
/// <param name="LooseBytes">松散对象总字节。</param>
/// <param name="PackedObjectCount">pack 内对象数。</param>
/// <param name="LooseCount">松散对象数。</param>
/// <param name="ObjectCount">对象总数。</param>
/// <param name="CommitCount">commit 数。</param>
/// <param name="TreeCount">tree 数。</param>
/// <param name="BlobCount">blob 数。</param>
/// <param name="TagObjectCount">annotated tag 数。</param>
/// <param name="UncompressedBytes">未压缩总字节（估算）。</param>
/// <param name="LargeGitFiles">.git 内 ≥1MB 的文件（最多 50 条，按体积降序）。</param>
/// <param name="TopBlobs">最大的 blob（pack 与松散合并，含 delta 对象除外）。</param>
/// <param name="Warnings">告警（含 <c>deltaBlobs:N</c> 这类机器可读项）。</param>
public sealed record GitHealthResult(
    string RepoRoot,
    string GitDir,
    bool IsWorktree,
    string Branch,
    bool Detached,
    string HeadSha,
    IReadOnlyList<string> Branches,
    IReadOnlyList<string> Tags,
    int BranchCount,
    int TagCount,
    DateTimeOffset? LastCommitUtc,
    string RemoteUrl,
    long TotalBytes,
    long PackBytes,
    long LooseBytes,
    int PackedObjectCount,
    int LooseCount,
    long ObjectCount,
    long CommitCount,
    long TreeCount,
    long BlobCount,
    long TagObjectCount,
    long UncompressedBytes,
    IReadOnlyList<GitLooseFile> LargeGitFiles,
    IReadOnlyList<GitObjectEntry> TopBlobs,
    IReadOnlyList<string> Warnings);

/// <summary>
/// .git 内的大文件。
/// </summary>
/// <param name="Path">相对 .git 的路径（<c>/</c> 分隔）。</param>
/// <param name="Size">字节数。</param>
public sealed record GitLooseFile(string Path, long Size);

/// <summary>
/// 一个 git 对象。
/// </summary>
/// <param name="Sha">对象 SHA-1。</param>
/// <param name="Size">未压缩大小（字节）。</param>
/// <param name="Source"><c>pack</c> 或 <c>loose</c>。</param>
public sealed record GitObjectEntry(string Sha, long Size, string Source);
