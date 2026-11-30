// 【模块】src/Yuandl.Services/FileSystem/DuplicateFileService.cs
// 【前端入口】经宿主桥接 NativeBridge.Duplicate 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.IO;
using System.Security.Cryptography;

namespace Yuandl.Services.FileSystem;

/// <summary>
/// 重复文件扫描 —— 找出目录树里内容完全相同的文件。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么必须三层过滤</b>（否则要么慢得没法用，要么不准）：
/// <list type="number">
///   <item><b>按大小分组</b>：只有字节数完全相同的文件才可能是重复项。这一步把
///         十万个文件压缩到通常几百个候选，代价只是一次元数据遍历（不读内容）；</item>
///   <item><b>首尾块哈希</b>：读前 64 KB + 后 64 KB 做 MD5。绝大多数"大小相同但
///         开头不同"的假候选在这一步被剔除，只读 128 KB，不读整个文件；</item>
///   <item><b>全文件哈希</b>：只对通过前两关的文件算 SHA-256。这一步才是真读全量，
///         候选越少越省。</item>
/// </list>
/// </para>
/// <para>
/// <b>为什么默认跳过零字节文件</b>：空文件大小全为 0，会在任何目录里刷出成百上千条
/// "重复"，对清理毫无意义（占 0 字节）。需要时由前端 <c>includeEmpty</c> 打开。
/// </para>
/// <para>
/// <b>为什么跳过系统/缓存目录</b>：Windows 目录、<c>$Recycle.Bin</c>、
/// <c>node_modules</c>、<c>.git</c> 里的重复通常是设计如此（包缓存、硬链接副本），
/// 删了会出事。默认跳过，前端可关。
/// </para>
/// <para>
/// <b>不跟随符号链接/联接点</b>：会成环且会把同一份内容算两遍。
/// </para>
/// </remarks>
public sealed class DuplicateFileService
{
    /// <summary>
    /// 首尾块大小：64 KB（覆盖常见文件头尾，代价可控）。
    /// </summary>
    private const int ChunkBytes = 64 * 1024;

    /// <summary>
    /// 遍历条目上限，防止误点 C:\ 卡死几分钟。
    /// </summary>
    private const int MaxWalkEntries = 500_000;

    /// <summary>
    /// 默认跳过的目录名（按名字比较，不区分大小写）。
    /// </summary>
    private static readonly HashSet<string> DefaultSkipDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "Windows", "WinSxS", "$Recycle.Bin", "System Volume Information",
        "node_modules", ".git", ".svn", ".hg", "obj", "bin",
        "AppData", "ProgramData",
    };

    /// <summary>
    /// 一个重复组（内容完全相同的一组文件）。
    /// </summary>
    public sealed class DuplicateGroup
    {
        /// <summary>
        /// 文件字节数（组内一致）
        /// </summary>
        public long Size { get; init; }
        /// <summary>
        /// 全文件 SHA-256（十六进制小写）
        /// </summary>
        public string Hash { get; init; } = "";
        /// <summary>
        /// 组内文件路径（含一个"保留项"）
        /// </summary>
        public List<string> Paths { get; init; } = [];
        /// <summary>
        /// 最后修改时间（取组内最新，ISO 串）
        /// </summary>
        public string Modified { get; init; } = "";
        /// <summary>
        /// 建议保留的那一个（见 <see cref="PickKeeper"/> 的规则）
        /// </summary>
        public string Keep { get; init; } = "";
        /// <summary>
        /// 可回收字节 = Size × (Paths.Count - 1)
        /// </summary>
        public long Reclaimable { get; init; }
    }

    /// <summary>
    /// 扫描结果。
    /// </summary>
    public sealed class DuplicateOutcome
    {
        /// <summary>
        /// 失败信息（词条键 + 参数）；为 null 表示扫描成功
        /// </summary>
        public OutcomeFailure? Failure { get; init; }

        /// <summary>
        /// 本次扫描的根目录绝对路径。
        /// </summary>
        public string Path { get; init; } = "";

        /// <summary>
        /// 扫描总耗时（毫秒）。
        /// </summary>
        public long ElapsedMs { get; init; }
        /// <summary>
        /// 遍历到的文件总数
        /// </summary>
        public int ScannedFiles { get; init; }
        /// <summary>
        /// 按大小分组后进入比对的候选文件数
        /// </summary>
        public int Candidates { get; init; }
        /// <summary>
        /// 通过首尾块比对的数量
        /// </summary>
        public int BlockMatched { get; init; }
        /// <summary>
        /// 是否因条目上限提前收手
        /// </summary>
        public bool Truncated { get; init; }

        /// <summary>
        /// 是否被用户取消。<c>true</c> 时 <see cref="Groups"/> 是**已扫到的部分结果**，
        /// 前端要明确提示"结果不完整"，而不是当成功渲染。
        /// </summary>
        public bool Canceled { get; init; }
        /// <summary>
        /// 重复组（按可回收字节降序）
        /// </summary>
        public List<DuplicateGroup> Groups { get; init; } = [];
        /// <summary>
        /// 重复文件总数（各组 Paths.Count 之和）
        /// </summary>
        public int DuplicateFileCount { get; init; }
        /// <summary>
        /// 可回收总字节
        /// </summary>
        public long ReclaimableBytes { get; init; }

        /// <summary>
        /// 非致命告警（目录读不到、组数被截断等），按词条键 + 参数描述。
        /// </summary>
        public List<OutcomeWarning> Warnings { get; init; } = [];
    }

    /// <summary>
    /// 扫描进度快照（供 UI 实时显示）。
    /// </summary>
    public sealed class DuplicateProgress
    {
        /// <summary>
        /// walk=遍历元数据 / block=首尾块哈希 / full=全量哈希。
        /// </summary>
        public string Phase { get; init; } = "walk";

        /// <summary>
        /// 当前正在处理的目录（walk 阶段）或文件（哈希阶段）。
        /// </summary>
        public string CurrentDir { get; init; } = "";

        /// <summary>
        /// 已扫描文件数。
        /// </summary>
        public int ScannedFiles { get; init; }

        /// <summary>
        /// 已确认内容重复的文件数（累计）。
        /// </summary>
        public int DuplicateFiles { get; init; }

        /// <summary>
        /// 已完成的阶段内进度 0–100（walk 阶段无总数，用文件数估算见前端）。
        /// </summary>
        public int Percent { get; init; }

        /// <summary>
        /// 已耗时（毫秒）。
        /// </summary>
        public long ElapsedMs { get; init; }
    }

    /// <summary>
    /// 扫描一个目录，找出内容重复的文件。
    /// </summary>
    /// <param name="path">根目录</param>
    /// <param name="minSize">最小文件字节数（默认 1 KB，太小的重复不值钱）</param>
    /// <param name="includeEmpty">是否把 0 字节文件也算重复</param>
    /// <param name="skipSystemDirs">是否跳过系统/缓存目录</param>
    /// <param name="maxGroups">最多返回多少组（按可回收字节降序）</param>
    /// <param name="onProgress">进度回调（可空）。扫描在后台线程执行，回调也在该线程上触发；调用方需自行保证线程安全（桥层只往事件总线投递，天然安全）。</param>
    /// <param name="cancellationToken">取消令牌（页面「停止」按钮）。取消时**不抛给前端**：返回<see cref="DuplicateOutcome.Canceled"/> 为 <c>true</c> 的部分结果。</param>
    /// <returns>扫描结果；目录为空或不可访问时 <see cref="DuplicateOutcome.Failure"/> 非空。</returns>
    public Task<DuplicateOutcome> ScanAsync(
        string path,
        long minSize,
        bool includeEmpty,
        bool skipSystemDirs,
        int maxGroups,
        Action<DuplicateProgress>? onProgress = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => Scan(path, minSize, includeEmpty, skipSystemDirs, maxGroups, onProgress, cancellationToken));
    }

    /// <summary>
    /// 三层过滤扫描主流程（大小分组 → 首尾块哈希 → 全文件哈希）。
    /// </summary>
    /// <param name="path">根目录绝对路径。</param>
    /// <param name="minSize">最小文件字节数，小于该值的文件不参与比对。</param>
    /// <param name="includeEmpty">为 <c>true</c> 时 0 字节文件也参与比对。</param>
    /// <param name="skipSystemDirs">是否跳过 <c>Windows</c> / <c>node_modules</c> 等系统与缓存目录。</param>
    /// <param name="maxGroups">最多返回的重复组数，按可回收字节降序，实际钳制在 10～5000。</param>
    /// <param name="onProgress">进度回调，可为 <c>null</c>。</param>
    /// <param name="cancellationToken">取消令牌，取消时返回已扫到的部分结果而不抛异常。</param>
    /// <returns>扫描结果，含重复组、统计计数与告警。</returns>
    private static DuplicateOutcome Scan(
        string path,
        long minSize,
        bool includeEmpty,
        bool skipSystemDirs,
        int maxGroups,
        Action<DuplicateProgress>? onProgress,
        CancellationToken cancellationToken)
    {
        long startedAt = Environment.TickCount64;
        // 节流：每 200 个文件或每 150ms 推一次，避免每个文件都跨线程投递事件
        long lastPush = 0;
        int lastPushCount = 0;
        void Push(string phase, string current, int scanned, int dup, int percent, bool force = false)
        {
            if (onProgress is null)
            {
                return;
            }
            long now = Environment.TickCount64;
            if (!force && scanned - lastPushCount < 200 && now - lastPush < 150)
            {
                return;
            }
            lastPush = now;
            lastPushCount = scanned;
            try
            {
                onProgress(new DuplicateProgress
                {
                    Phase = phase,
                    CurrentDir = current,
                    ScannedFiles = scanned,
                    DuplicateFiles = dup,
                    Percent = percent,
                    ElapsedMs = now - startedAt,
                });
            }
            catch
            {
                // 进度回调失败（如窗口已关）不能影响扫描本身
            }
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            // 未选目录：复用页面上已有的提示词条，避免同一句话维护两份
            return new DuplicateOutcome
            {
                Failure = new OutcomeFailure("pages.duplicateFiles.needFolder", null, "No scan directory"),
            };
        }
        if (!Directory.Exists(path))
        {
            return new DuplicateOutcome
            {
                Failure = new OutcomeFailure(
                    "pages.duplicateFiles.errors.dirNotAccessible",
                    new Dictionary<string, string> { ["path"] = path },
                    $"Directory not accessible: {path}"),
            };
        }

        maxGroups = Math.Clamp(maxGroups <= 0 ? 500 : maxGroups, 10, 5000);
        long threshold = includeEmpty ? 0 : Math.Max(1, minSize);

        var warnings = new List<OutcomeWarning>();
        var bySize = new Dictionary<long, List<string>>();
        int scanned = 0;
        bool truncated = false;
        bool canceled = false;
        int budget = MaxWalkEntries;
        var groups = new List<DuplicateGroup>();
        int candidates = 0;
        int blockMatched = 0;

        // ── 扫描主体：取消时抛 OperationCanceledException，统一在 catch 里收编为部分结果 ──
        try
        {

        // ── 第一层：只走元数据，按大小分组 ──────────────────────────────
        var stack = new Stack<string>();
        stack.Push(path);
        while (stack.Count > 0)
        {
            string current = stack.Pop();
            Push("walk", current, scanned, 0, 0);
            if (budget <= 0)
            {
                truncated = true;
                break;
            }
            try
            {
                foreach (string file in Directory.EnumerateFiles(current))
                {
                    // 每 64 个文件查一次取消（IsCancellationRequested 只是个 bool 读，开销可忽略）
                    if ((scanned & 0x3F) == 0)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                    }
                    if (budget-- <= 0)
                    {
                        truncated = true;
                        break;
                    }
                    scanned++;
                    Push("walk", current, scanned, 0, 0);
                    try
                    {
                        long length = new FileInfo(file).Length;
                        if (length < threshold)
                        {
                            continue;
                        }
                        if (!bySize.TryGetValue(length, out List<string>? bucket))
                        {
                            bucket = [];
                            bySize[length] = bucket;
                        }
                        bucket.Add(file);
                    }
                    catch
                    {
                        // 被占用 / 权限不足：跳过
                    }
                }
                foreach (string sub in Directory.EnumerateDirectories(current))
                {
                    if (IsReparsePoint(sub))
                    {
                        continue;
                    }
                    if (skipSystemDirs && DefaultSkipDirs.Contains(System.IO.Path.GetFileName(sub)))
                    {
                        continue;
                    }
                    stack.Push(sub);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                warnings.Add(new OutcomeWarning(
                    "pages.duplicateFiles.warnings.readFailed",
                    new Dictionary<string, string> { ["path"] = current, ["reason"] = ex.Message }));
            }
        }

        foreach (List<string> bucket in bySize.Values)
        {
            if (bucket.Count > 1)
            {
                candidates += bucket.Count;
            }
        }

        // ── 第二层：首尾块哈希，剔除"大小相同但开头不同" ────────────────
        var byBlock = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var buffer = new byte[ChunkBytes];

        foreach (KeyValuePair<long, List<string>> entry in bySize)
        {
            if (entry.Value.Count < 2)
            {
                continue;
            }
            foreach (string file in entry.Value)
            {
                // 每 16 个候选查一次取消（块哈希单文件 ≤128KB，16 个的延迟远小于 500ms）
                if ((blockMatched & 0x0F) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }
                string? blockKey = TryBlockHash(file, entry.Key, buffer);
                if (blockKey is null)
                {
                    continue;
                }
                blockMatched++;
                // block 阶段的总量是 candidates（大小相同的候选），进度按已处理数 / 候选数
                Push("block", file, blockMatched, 0, candidates == 0 ? 100 : blockMatched * 100 / candidates);
                if (!byBlock.TryGetValue(blockKey, out List<string>? list))
                {
                    list = [];
                    byBlock[blockKey] = list;
                }
                list.Add(file);
            }
        }

        // ── 第三层：只对仍然重名的算全量 SHA-256 ────────────────────────
        foreach (List<string> list in byBlock.Values)
        {
            if (list.Count < 2)
            {
                continue;
            }
            var byFull = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            int hashedInBucket = 0;
            foreach (string file in list)
            {
                // 全量哈希是真正读全文件的阶段（大文件可达数秒），每 8 个查一次取消
                if ((hashedInBucket++ & 0x07) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }
                string? full = TryFileHash(file, cancellationToken);
                if (full is null)
                {
                    continue;
                }
                Push("full", file, blockMatched, groups.Count, 0);
                if (!byFull.TryGetValue(full, out List<string>? same))
                {
                    same = [];
                    byFull[full] = same;
                }
                same.Add(file);
            }

            foreach (KeyValuePair<string, List<string>> group in byFull)
            {
                if (group.Value.Count < 2)
                {
                    continue;
                }
                long size;
                try
                {
                    size = new FileInfo(group.Value[0]).Length;
                }
                catch
                {
                    continue;
                }

                string keep = PickKeeper(group.Value);
                DateTime newest = DateTime.MinValue;
                foreach (string file in group.Value)
                {
                    try
                    {
                        DateTime written = File.GetLastWriteTime(file);
                        if (written > newest)
                        {
                            newest = written;
                        }
                    }
                    catch
                    {
                        // 时间读不到不影响去重结论
                    }
                }

                groups.Add(new DuplicateGroup
                {
                    Size = size,
                    Hash = group.Key,
                    Paths = [.. group.Value.OrderBy(static p => p, StringComparer.OrdinalIgnoreCase)],
                    Modified = newest == DateTime.MinValue ? "" : newest.ToString("yyyy-MM-dd HH:mm:ss"),
                    Keep = keep,
                    Reclaimable = size * (group.Value.Count - 1),
                });
            }
        }

        // ── 取消不是错误：收编为「部分结果」，让用户保留已扫到的分组 ──────
        }
        catch (OperationCanceledException)
        {
            canceled = true;
        }

        groups.Sort(static (a, b) => b.Reclaimable.CompareTo(a.Reclaimable));
        if (groups.Count > maxGroups)
        {
            groups = groups.GetRange(0, maxGroups);
            warnings.Add(new OutcomeWarning(
                "pages.duplicateFiles.warnings.groupsTruncated",
                new Dictionary<string, string> { ["max"] = maxGroups.ToString() }));
        }

        int duplicateCount = 0;
        long reclaimable = 0;
        foreach (DuplicateGroup group in groups)
        {
            duplicateCount += group.Paths.Count;
            reclaimable += group.Reclaimable;
        }

        return new DuplicateOutcome
        {
            Path = path,
            ElapsedMs = Environment.TickCount64 - startedAt,            ScannedFiles = scanned,
            Candidates = candidates,
            BlockMatched = blockMatched,
            Truncated = truncated,
            Canceled = canceled,
            Groups = groups,
            DuplicateFileCount = duplicateCount,
            ReclaimableBytes = reclaimable,
            Warnings = warnings,
        };
    }

    /// <summary>
    /// 挑一个"建议保留"的文件。
    /// </summary>
    /// <remarks>
    /// 规则（按优先级）：
    /// <list type="number">
    ///   <item>路径层级最浅的 —— 通常是"正本"，深层的是备份/副本；</item>
    ///   <item>路径最短的 —— 同上，作为浅层并列时的次级判据；</item>
    ///   <item>字典序靠前的 —— 保证结果可复现（同样的输入永远给同样的结论）。</item>
    /// </list>
    /// 不按"修改时间最新"挑：最新往往是被编辑过的副本，留它反而让正本被删。
    /// </remarks>
    /// <param name="paths">同一重复组内的文件绝对路径。</param>
    /// <returns>建议保留的文件绝对路径。</returns>
    private static string PickKeeper(List<string> paths)
    {
        return paths
            .OrderBy(static p => p.Count(static c => c == '\\' || c == '/'))
            .ThenBy(static p => p.Length)
            .ThenBy(static p => p, StringComparer.OrdinalIgnoreCase)
            .First();
    }

    /// <summary>
    /// 首尾块哈希（大小 + 前 64K + 后 64K），读不到返回 null。
    /// </summary>
    /// <remarks>
    /// 🔴 不能开 <c>FileOptions.Asynchronous</c>：本方法全部用同步 Read，
    ///     但开了异步句柄后 .NET 8 的 IO 完成端口轮询器可能在 Overlapped
    ///     失效后触发回调，直接把整个进程打崩（实测 coreclr.dll c0000005，
    ///     "Handle is not initialized"）。这里只做元数据级小读，同步句柄足够。
    /// </remarks>
    /// <param name="file">文件绝对路径。</param>
    /// <param name="length">文件字节数（调用方已知，避免重复取元数据）。</param>
    /// <param name="buffer">复用的 64 KB 读缓冲。</param>
    /// <returns>MD5 十六进制大写串（含大小与前 64K、后 64K 内容）；读取失败返回 <c>null</c>。</returns>
    private static string? TryBlockHash(string file, long length, byte[] buffer)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, ChunkBytes, FileOptions.SequentialScan);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
            Span<byte> sizeBytes = stackalloc byte[8];
            BitConverter.TryWriteBytes(sizeBytes, length);
            hash.AppendData(sizeBytes);

            int read = stream.Read(buffer, 0, (int)Math.Min(ChunkBytes, length));
            hash.AppendData(buffer, 0, read);

            if (length > ChunkBytes)
            {
                long tailStart = Math.Max(0, length - ChunkBytes);
                stream.Seek(tailStart, SeekOrigin.Begin);
                int tailRead = stream.Read(buffer, 0, (int)Math.Min(ChunkBytes, length - tailStart));
                hash.AppendData(buffer, 0, tailRead);
            }

            return Convert.ToHexString(hash.GetHashAndReset());
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 全文件 SHA-256，读不到返回 null。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 <b>为什么不用 <c>FileOptions.Asynchronous + ReadAsync(token)</c></b>：
    /// 真异步句柄的 IO 完成回调与取消注册存在竞态（.NET 8 IOCompletionPoller
    /// 在 Overlapped 失效后触发回调），直接 <b>coreclr.dll c0000005 崩进程</b>
    /// （实测复现：扫描中约 27 秒宿主消失，.NET Runtime 事件日志
    /// "Handle is not initialized"）。改用同步读循环。
    /// </para>
    /// <para>
    /// 🔴 <b>为什么不用 <c>SHA256.ComputeHash(stream)</c></b>：后者一次性读完
    /// 整个文件（几 GB 的 ISO 要读几秒）才返回，「停止」按钮对正在哈希的
    /// 大文件无效。同步循环每 64 KB 查一次取消令牌，取消延迟是单个 chunk
    /// 的读取时间（本地盘微秒级），响应性几乎无损。
    /// </para>
    /// </remarks>
    /// <param name="file">文件绝对路径。</param>
    /// <param name="cancellationToken">取消令牌，每读 64 KB 检查一次。</param>
    /// <returns>SHA-256 十六进制大写串；读取失败返回 <c>null</c>，取消时抛 <see cref="OperationCanceledException"/>。</returns>
    private static string? TryFileHash(string file, CancellationToken cancellationToken)
    {
        try
        {
            using FileStream stream = new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16, FileOptions.SequentialScan);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] buffer = new byte[1 << 16];
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                sha.AppendData(buffer, 0, read);
            }
            return Convert.ToHexString(sha.GetHashAndReset());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    /// 判断目录是否为符号链接 / 联接点（遍历时跳过，避免成环）。
    /// </summary>
    /// <param name="dir">目录绝对路径。</param>
    /// <returns>带 <see cref="FileAttributes.ReparsePoint"/> 标记返回 <c>true</c>；属性读不到也按 <c>true</c> 处理。</returns>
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
