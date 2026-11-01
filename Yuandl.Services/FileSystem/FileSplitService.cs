// 【模块】Yuandl.Services/FileSystem/FileSplitService.cs
// 【前端入口】经宿主桥接 NativeBridge.FileSplit 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace Yuandl.Services.FileSystem;

/// <summary>
/// 大文件切分 / 合并服务。
/// </summary>
/// <remarks>
/// 所有 IO 走 <see cref="FileStream"/> 的异步 API 并显式指定缓冲区，
/// 避免默认 4 KB 缓冲在几十 GB 文件上产生千万次 syscall。
/// 单块超过 512 MB 时给出警告但仍允许 —— 用户可能就是想要整盘镜像。
/// </remarks>
public sealed class FileSplitService
{
    /// <summary>
    /// 分片命名后缀（3 位起，超过 999 自动扩位）
    /// </summary>
    private const string PartSuffix = ".part";

    /// <summary>
    /// 清单文件后缀
    /// </summary>
    private const string ManifestSuffix = ".splitinfo.json";

    /// <summary>
    /// 单次读写缓冲（1 MB，兼顾吞吐与内存）
    /// </summary>
    private const int BufferSize = 1024 * 1024;

    /// <summary>
    /// 分片上限（防止把 1 GB 按 1 MB 切成 1000+ 片后才提示）
    /// </summary>
    private const int MaxParts = 4096;

    /// <summary>
    /// 探测结果
    /// </summary>
    /// <param name="Path">源文件绝对路径；探测失败时可能为空串。</param>
    /// <param name="FileName">文件名（含扩展名）。</param>
    /// <param name="Size">文件字节数。</param>
    /// <param name="SizeText">已格式化的体积文本，如 <c>1.2 GB</c>。</param>
    /// <param name="SuggestedParts">建议切分份数（2–4096）。</param>
    /// <param name="SuggestedPartBytes">按建议份数均分后每块的字节数。</param>
    /// <param name="Exists">源文件是否存在。</param>
    public sealed record ProbeResult(
        string Path,
        string FileName,
        long Size,
        string SizeText,
        int SuggestedParts,
        long SuggestedPartBytes,
        bool Exists);

    /// <summary>
    /// 单个分片信息
    /// </summary>
    /// <param name="Index">分片序号（从 1 开始）。</param>
    /// <param name="Path">分片文件绝对路径。</param>
    /// <param name="FileName">分片文件名，如 <c>a.zip.part001</c>。</param>
    /// <param name="Size">分片字节数。</param>
    /// <param name="SizeText">已格式化的体积文本。</param>
    public sealed record PartInfo(int Index, string Path, string FileName, long Size, string SizeText);

    /// <summary>
    /// 切分结果
    /// </summary>
    /// <param name="SourcePath">源文件绝对路径。</param>
    /// <param name="SourceHash">源文件 SHA-256（小写十六进制）；未要求计算时为空串。</param>
    /// <param name="SourceSize">源文件字节数。</param>
    /// <param name="ManifestPath">清单文件绝对路径。</param>
    /// <param name="PartCount">实际生成的分片数。</param>
    /// <param name="Parts">分片明细，按序号升序。</param>
    /// <param name="ElapsedMs">切分耗时（毫秒）。</param>
    /// <param name="Failure">失败信息；成功时为 <c>null</c>。</param>
    public sealed record SplitResult(
        string SourcePath,
        string SourceHash,
        long SourceSize,
        string ManifestPath,
        int PartCount,
        List<PartInfo> Parts,
        long ElapsedMs,
        OutcomeFailure? Failure = null);

    /// <summary>
    /// 合并结果
    /// </summary>
    /// <param name="OutputPath">合并后文件绝对路径。</param>
    /// <param name="Size">合并后字节数。</param>
    /// <param name="Hash">合并结果的 SHA-256（小写十六进制）；无清单哈希时为空串。</param>
    /// <param name="HashMatched">是否与清单记录的源文件哈希一致；未做校验时为 <c>true</c>。</param>
    /// <param name="OriginalHash">清单记录的源文件哈希。</param>
    /// <param name="PartCount">参与合并的分片数。</param>
    /// <param name="ElapsedMs">合并耗时（毫秒）。</param>
    /// <param name="Failure">失败信息；成功时为 <c>null</c>。</param>
    public sealed record MergeResult(
        string OutputPath,
        long Size,
        string Hash,
        bool HashMatched,
        string OriginalHash,
        int PartCount,
        long ElapsedMs,
        OutcomeFailure? Failure = null);

    /// <summary>
    /// 一个可合并的分片组
    /// </summary>
    /// <param name="Directory">分片所在目录。</param>
    /// <param name="ManifestPath">清单文件绝对路径。</param>
    /// <param name="FileName">原始文件名。</param>
    /// <param name="Size">原始文件字节数（取自清单）。</param>
    /// <param name="SizeText">已格式化的体积文本。</param>
    /// <param name="PartCount">清单记录的应有多少片。</param>
    /// <param name="PresentCount">目录里实际存在多少片。</param>
    /// <param name="SourceHash">清单记录的源文件哈希。</param>
    /// <param name="CreatedTime">切分时间（<c>yyyy-MM-dd HH:mm:ss</c>）。</param>
    /// <param name="Complete">分片是否齐全（<paramref name="PresentCount"/> 等于 <paramref name="PartCount"/>）。</param>
    public sealed record PartGroup(
        string Directory,
        string ManifestPath,
        string FileName,
        long Size,
        string SizeText,
        int PartCount,
        int PresentCount,
        string SourceHash,
        string CreatedTime,
        bool Complete);

    /// <summary>
    /// 清单 JSON 序列化设置：缩进便于人工查看，camelCase 与桥接契约保持一致。
    /// </summary>
    private static readonly JsonSerializerOptions ManifestJson = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>
    /// 清单 JSON 结构（与前端共享字段名）
    /// </summary>
    private sealed class Manifest
    {
        /// <summary>
        /// 原始文件名（不含目录）。
        /// </summary>
        public string fileName { get; set; } = "";

        /// <summary>
        /// 原始文件字节数。
        /// </summary>
        public long size { get; set; }

        /// <summary>
        /// 原始文件 SHA-256（小写十六进制）；不确定时为空串。
        /// </summary>
        public string hash { get; set; } = "";

        /// <summary>
        /// 切分时间（<c>yyyy-MM-dd HH:mm:ss</c>）。
        /// </summary>
        public string createdTime { get; set; } = "";

        /// <summary>
        /// 分片文件名清单，顺序即合并顺序。
        /// </summary>
        public List<string> parts { get; set; } = new();
    }

    /// <summary>
    /// 探测文件大小并给出建议切分方案（默认切成 1 GB 左右一份）。
    /// </summary>
    /// <param name="path">源文件绝对路径。</param>
    /// <returns>探测结果；路径为空或文件不存在时 <c>Exists=false</c>、尺寸字段为 0。</returns>
    public ProbeResult Probe(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return new ProbeResult("", "", 0, "0 B", 0, 0, false);
        }
        FileInfo info = new(path);
        if (!info.Exists)
        {
            return new ProbeResult(path, info.Name, 0, "0 B", 0, 0, false);
        }

        // 建议：目标 1 GB 一份，份数过少时退化为"对半分"
        const long target = 1024L * 1024 * 1024;
        int parts = (int)Math.Ceiling(info.Length / (double)target);
        parts = Math.Clamp(parts, 2, MaxParts);
        long partBytes = (long)Math.Ceiling(info.Length / (double)parts);
        return new ProbeResult(
            info.FullName,
            info.Name,
            info.Length,
            FormatSize(info.Length),
            parts,
            partBytes,
            true);
    }

    /// <summary>
    /// 执行切分。
    /// </summary>
    /// <param name="path">源文件绝对路径。</param>
    /// <param name="mode"><c>size</c> 按块大小切、<c>count</c> 按份数均分（不区分大小写）。</param>
    /// <param name="value">size 模式下为每块 MB 数；count 模式下为份数（2–4096）。</param>
    /// <param name="outDir">输出目录；空白则与源文件同目录。</param>
    /// <param name="computeHash">是否额外计算并记录源文件 SHA-256（大文件需多读一遍）。</param>
    /// <param name="cancellation">取消令牌，分片循环内逐片检查。</param>
    /// <returns>切分结果；失败时 <c>Failure</c> 非空且分片可能已部分写入。</returns>
    public async Task<SplitResult> SplitAsync(
        string path,
        string mode,
        double value,
        string outDir,
        bool computeHash,
        CancellationToken cancellation = default)
    {
        SplitResult fail = new(path, "", 0, "", 0, new List<PartInfo>(), 0);
        // 空路径直接给出提示：FileInfo("") 会抛异常，落到桥接侧就是一句晦涩的系统错误
        if (string.IsNullOrWhiteSpace(path))
        {
            return fail with { Failure = new OutcomeFailure("pages.fileSplit.errors.sourceRequired", null, "No source file") };
        }
        FileInfo source = new(path);
        if (!source.Exists)
        {
            return fail with { Failure = new OutcomeFailure("pages.fileSplit.errors.sourceNotExist", null, $"Source not found: {path}") };
        }
        if (source.Length == 0)
        {
            return fail with { Failure = new OutcomeFailure("pages.fileSplit.errors.sourceEmpty", null, "Source file is empty") };
        }

        // 计算每个分片的字节数
        long partBytes;
        if (string.Equals(mode, "count", StringComparison.OrdinalIgnoreCase))
        {
            int count = (int)Math.Round(value);
            if (count < 2 || count > MaxParts)
            {
                return fail with
                {
                    Failure = new OutcomeFailure(
                        "pages.fileSplit.errors.countOutOfRange",
                        new Dictionary<string, string> { ["min"] = "2", ["max"] = MaxParts.ToString() },
                        $"Part count out of range: {count}"),
                };
            }
            partBytes = (long)Math.Ceiling(source.Length / (double)count);
        }
        else
        {
            // 按 MB 指定块大小
            double mb = value <= 0 ? 1024 : value;
            partBytes = (long)(mb * 1024 * 1024);
        }
        if (partBytes < 4096)
        {
            partBytes = 4096;
        }
        if (partBytes >= source.Length)
        {
            partBytes = (long)Math.Ceiling(source.Length / 2.0);
        }

        int total = (int)Math.Ceiling(source.Length / (double)partBytes);
        if (total > MaxParts)
        {
            return fail with
            {
                Failure = new OutcomeFailure(
                    "pages.fileSplit.errors.countOutOfRange",
                    new Dictionary<string, string> { ["min"] = "2", ["max"] = MaxParts.ToString() },
                    $"Computed part count out of range: {total}"),
            };
        }

        string targetDir = string.IsNullOrWhiteSpace(outDir)
            ? source.DirectoryName ?? Path.GetDirectoryName(source.FullName) ?? "."
            : outDir;
        Directory.CreateDirectory(targetDir);

        long started = Environment.TickCount64;
        string? hash = null;

        // 需要哈希时单独一轮读：切分同时算哈希会让"先写后算"耦合变复杂，
        // 且大文件上多读一遍的代价远小于逻辑出错的风险。
        if (computeHash)
        {
            hash = await ComputeSha256Async(source.FullName, cancellation).ConfigureAwait(false);
        }

        List<PartInfo> parts = new(total);
        byte[] buffer = new byte[BufferSize];
        await using FileStream input = new(
            source.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);

        for (int index = 0; index < total; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            string partName = BuildPartName(source.Name, index + 1);
            string partPath = Path.Combine(targetDir, partName);
            long remaining = partBytes;

            await using (FileStream output = new(
                partPath, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, FileOptions.Asynchronous))
            {
                while (remaining > 0)
                {
                    int want = (int)Math.Min(buffer.Length, remaining);
                    int read = await input.ReadAsync(buffer.AsMemory(0, want), cancellation).ConfigureAwait(false);
                    if (read <= 0)
                    {
                        break;
                    }
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellation).ConfigureAwait(false);
                    remaining -= read;
                }
            }

            long written = new FileInfo(partPath).Length;
            parts.Add(new PartInfo(index + 1, partPath, partName, written, FormatSize(written)));
        }

        string manifestPath = Path.Combine(targetDir, source.Name + ManifestSuffix);
        Manifest manifest = new()
        {
            fileName = source.Name,
            size = source.Length,
            hash = hash ?? "",
            createdTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            parts = parts.Select(p => p.FileName).ToList(),
        };
        await File.WriteAllTextAsync(
            manifestPath,
            JsonSerializer.Serialize(manifest, ManifestJson),
            cancellation).ConfigureAwait(false);

        return new SplitResult(
            source.FullName,
            hash ?? "",
            source.Length,
            manifestPath,
            parts.Count,
            parts,
            Environment.TickCount64 - started);
    }

    /// <summary>
    /// 合并分片。
    /// </summary>
    /// <param name="firstPartPath">任一已存在的分片路径，用于定位同目录的清单与全部分片。</param>
    /// <param name="outputPath">合并输出路径；空白则以清单记录的原始文件名落到同目录。</param>
    /// <param name="cancellation">取消令牌，逐片检查。</param>
    /// <returns>合并结果；失败时 <c>Failure</c> 非空（分片缺失、输出与分片同名等）。</returns>
    public async Task<MergeResult> MergeAsync(string firstPartPath, string outputPath, CancellationToken cancellation = default)
    {
        MergeResult fail = new("", 0, "", false, "", 0, 0);
        if (string.IsNullOrWhiteSpace(firstPartPath))
        {
            return fail with { Failure = new OutcomeFailure("pages.fileSplit.errors.partRequired", null, "No part file") };
        }

        string fullPart = Path.GetFullPath(firstPartPath);
        string dir = Path.GetDirectoryName(fullPart) ?? ".";
        if (!Directory.Exists(dir))
        {
            return fail with { Failure = new OutcomeFailure("pages.fileSplit.errors.partDirMissing", null, $"Directory not found: {dir}") };
        }

        // 优先用清单里记录的分片顺序；找不到清单时退化到按目录内 *.partN 排序
        Manifest? manifest = null;
        string manifestPath = "";
        foreach (string candidate in Directory.EnumerateFiles(dir, "*" + ManifestSuffix, SearchOption.TopDirectoryOnly))
        {
            string candidateName = Path.GetFileName(candidate);
            string sourceName = candidateName[..^ManifestSuffix.Length];
            if (fullPart.EndsWith(sourceName + PartSuffix + "1", StringComparison.OrdinalIgnoreCase)
                || Path.GetFileName(fullPart).StartsWith(sourceName + PartSuffix, StringComparison.OrdinalIgnoreCase))
            {
                manifestPath = candidate;
                try
                {
                    manifest = JsonSerializer.Deserialize<Manifest>(await File.ReadAllTextAsync(candidate, cancellation).ConfigureAwait(false), ManifestJson);
                }
                catch
                {
                    manifest = null;
                }
                break;
            }
        }

        List<string> partFiles;
        string sourceFileName = Path.GetFileName(fullPart);
        if (manifest is not null && manifest.parts.Count > 0)
        {
            partFiles = manifest.parts.Select(p => Path.Combine(dir, p)).ToList();
            sourceFileName = manifest.fileName;
        }
        else
        {
            // 退化：同目录下所有同前缀的 .partN，按序号升序
            string prefix = StripPartNumber(fullPart);
            partFiles = Directory
                .EnumerateFiles(dir, prefix + PartSuffix + "*", SearchOption.TopDirectoryOnly)
                .OrderBy(f => PartNumber(f))
                .ToList();
            if (partFiles.Count == 0)
            {
                return fail with { Failure = new OutcomeFailure("pages.fileSplit.errors.notPartGroup", null, $"No .partN files for: {fullPart}") };
            }
            sourceFileName = Path.GetFileName(prefix);
        }

        foreach (string part in partFiles)
        {
            if (!File.Exists(part))
            {
                string missing = Path.GetFileName(part);
                return fail with
                {
                    Failure = new OutcomeFailure(
                        "pages.fileSplit.errors.partMissing",
                        new Dictionary<string, string> { ["name"] = missing },
                        $"Missing part: {part}"),
                };
            }
        }

        string target = string.IsNullOrWhiteSpace(outputPath)
            ? Path.Combine(dir, sourceFileName)
            : outputPath;
        // 输出与某个分片同名会边读边写把自己覆盖，必须拦
        if (partFiles.Any(p => string.Equals(Path.GetFullPath(p), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase)))
        {
            return fail with { Failure = new OutcomeFailure("pages.fileSplit.errors.outputConflict", null, $"Output conflicts with a part: {target}") };
        }

        long started = Environment.TickCount64;
        byte[] buffer = new byte[BufferSize];
        using IncrementalHash hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        bool needHash = manifest is not null && !string.IsNullOrEmpty(manifest.hash);

        long totalBytes = 0;
        await using (FileStream output = new(
            target, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, FileOptions.Asynchronous))
        {
            foreach (string part in partFiles)
            {
                cancellation.ThrowIfCancellationRequested();
                await using FileStream input = new(
                    part, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.Asynchronous);
                int read;
                while ((read = await input.ReadAsync(buffer, cancellation).ConfigureAwait(false)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellation).ConfigureAwait(false);
                    if (needHash)
                    {
                        hasher.AppendData(buffer, 0, read);
                    }
                    totalBytes += read;
                }
            }
        }

        string mergedHash = "";
        if (needHash)
        {
            mergedHash = Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
        }

        bool matched = !needHash || string.Equals(mergedHash, manifest!.hash, StringComparison.OrdinalIgnoreCase);
        return new MergeResult(
            target,
            totalBytes,
            mergedHash,
            matched,
            manifest?.hash ?? "",
            partFiles.Count,
            Environment.TickCount64 - started);
    }

    /// <summary>
    /// 扫描目录，列出所有带清单的分片组。
    /// </summary>
    /// <param name="directory">要扫描的目录（只查顶层，不递归）。</param>
    /// <returns>分片组列表，按切分时间降序；目录不存在或清单损坏时返回空或跳过该项。</returns>
    public List<PartGroup> ListGroups(string directory)
    {
        List<PartGroup> groups = new();
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return groups;
        }
        foreach (string manifestPath in Directory.EnumerateFiles(directory, "*" + ManifestSuffix, SearchOption.TopDirectoryOnly))
        {
            try
            {
                Manifest? manifest = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(manifestPath), ManifestJson);
                if (manifest is null)
                {
                    continue;
                }
                int present = manifest.parts.Count(p => File.Exists(Path.Combine(directory, p)));
                groups.Add(new PartGroup(
                    directory,
                    manifestPath,
                    manifest.fileName,
                    manifest.size,
                    FormatSize(manifest.size),
                    manifest.parts.Count,
                    present,
                    manifest.hash,
                    manifest.createdTime,
                    present == manifest.parts.Count));
            }
            catch
            {
                // 单个清单损坏不影响其它组
            }
        }
        return groups.OrderByDescending(g => g.CreatedTime, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// 分片名：<c>file.zip.part001</c>（3 位补零，便于字典序排序）。
    /// </summary>
    /// <param name="sourceName">源文件名（含扩展名）。</param>
    /// <param name="index">分片序号（从 1 开始）。</param>
    /// <returns>分片文件名（不含目录）。</returns>
    private static string BuildPartName(string sourceName, int index) =>
        sourceName + PartSuffix + index.ToString("D3", CultureInfo.InvariantCulture);

    /// <summary>
    /// 去掉路径末尾的 <c>.partN</c>。
    /// </summary>
    /// <param name="path">含 <c>.partN</c> 的路径。</param>
    /// <returns>去掉序号后的前缀路径；不含该后缀时原样返回。</returns>
    private static string StripPartNumber(string path)
    {
        int at = path.LastIndexOf(PartSuffix, StringComparison.OrdinalIgnoreCase);
        return at > 0 ? path[..at] : path;
    }

    /// <summary>
    /// 取分片序号；解析失败返回 int.MaxValue（排到最后）。
    /// </summary>
    /// <param name="path">分片文件路径。</param>
    /// <returns>序号；无 <c>.part</c> 后缀或尾部不是数字时返回 <see cref="int.MaxValue"/>。</returns>
    private static int PartNumber(string path)
    {
        int at = path.LastIndexOf(PartSuffix, StringComparison.OrdinalIgnoreCase);
        if (at < 0)
        {
            return int.MaxValue;
        }
        string tail = path[(at + PartSuffix.Length)..];
        return int.TryParse(tail, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : int.MaxValue;
    }

    /// <summary>
    /// 流式计算 SHA-256。
    /// </summary>
    /// <param name="path">要计算的文件绝对路径。</param>
    /// <param name="cancellation">取消令牌。</param>
    /// <returns>小写十六进制的 SHA-256 摘要。</returns>
    private static async Task<string> ComputeSha256Async(string path, CancellationToken cancellation)
    {
        await using FileStream stream = new(
            path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using IncrementalHash hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[BufferSize];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellation).ConfigureAwait(false)) > 0)
        {
            hasher.AppendData(buffer, 0, read);
        }
        return Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
    }

    /// <summary>
    /// 字节 → 人类可读。
    /// </summary>
    /// <param name="bytes">字节数（非负）。</param>
    /// <returns>形如 <c>512 B</c> / <c>1.25 GB</c> 的文本，按 1024 进制换算，B 级不带小数。</returns>
    private static string FormatSize(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double value = bytes;
        int index = 0;
        while (value >= 1024 && index < units.Length - 1)
        {
            value /= 1024;
            index++;
        }
        return index == 0
            ? string.Create(CultureInfo.InvariantCulture, $"{value:0} {units[index]}")
            : string.Create(CultureInfo.InvariantCulture, $"{value:0.##} {units[index]}");
    }
}
