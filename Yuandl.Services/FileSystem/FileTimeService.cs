// 【模块】Yuandl.Services/FileSystem/FileTimeService.cs
// 【前端入口】经宿主桥接 NativeBridge.FileTime 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Yuandl.Common.Bridge;

namespace Yuandl.Services.FileSystem;

/// <summary>
/// 文件时间戳批量修改（#46）：预览（干跑）+ 落地写入。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么必须干跑</b>：时间戳一旦改写，没有「原来的值」可回退 —— 系统不记这份历史。
/// 因此 <see cref="FileTimeRequest.DryRun"/> 为 <see langword="true"/> 时只**读**不写，
/// 前端用它渲染「原值 → 新值」对照表，用户确认后才发一次 <c>DryRun=false</c>。
/// </para>
/// <para>
/// <b>为什么不改目录时间</b>：目录的修改时间会被系统在自己子项变化时随时刷新，
/// 手工设了也留不住，反而误导。这里只处理文件。
/// </para>
/// <para>
/// <b>上限</b>：单次最多 <see cref="MaxFiles"/> 个文件。批量改时间误指到 <c>C:\</c>
/// 这类目录的代价太大，宁可在服务侧硬截断（超限直接失败，不静默截取）。
/// </para>
/// </remarks>
public static partial class FileTimeService
{
    /// <summary>
    /// 单次批量处理的文件数上限。
    /// </summary>
    public const int MaxFiles = 5000;

    /// <summary>
    /// 结果里最多回传的明细条数（其余只计入统计）。
    /// </summary>
    public const int MaxSamples = 200;

    /// <summary>
    /// 允许写入的时间范围下限（早于它的值多半是算错了）。
    /// </summary>
    private static readonly DateTime MinAllowedUtc = new(1980, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// 允许写入的时间范围上限。
    /// </summary>
    private static readonly DateTime MaxAllowedUtc = new(2100, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// 执行预览或写入。
    /// </summary>
    /// <param name="request">请求（见 <see cref="FileTimeRequest"/>）。</param>
    /// <returns>处理结果。</returns>
    /// <exception cref="HostMessageException">
    /// 入参非法（无路径、三个目标时间全空、时间越界、文件数超限）时抛出，
    /// 文案由前端词条 <c>pages.fileTime.errors.*</c> 渲染。
    /// </exception>
    public static FileTimeResult Execute(FileTimeRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Paths.Count == 0)
        {
            throw new HostMessageException("pages.fileTime.errors.noPath");
        }

        if (request.Targets.Count == 0)
        {
            throw new HostMessageException("pages.fileTime.errors.noTarget");
        }

        // 绝对模式必须有值；偏移模式必须有偏移量
        bool hasOffset = request.OffsetSeconds is not null;
        if (!hasOffset && request.CreatedUtc is null && request.ModifiedUtc is null && request.AccessedUtc is null)
        {
            throw new HostMessageException("pages.fileTime.errors.noTarget");
        }

        ValidateRange(request.CreatedUtc, "created");
        ValidateRange(request.ModifiedUtc, "modified");
        ValidateRange(request.AccessedUtc, "accessed");

        if (hasOffset)
        {
            long offset = request.OffsetSeconds!.Value;
            if (offset is 0 or > 315_360_000 or < -315_360_000)
            {
                // ±10 年以内：再大的偏移只可能是单位选错了
                throw new HostMessageException("pages.fileTime.errors.offsetRange");
            }
        }

        IReadOnlyList<string> files = Expand(request);
        if (files.Count == 0)
        {
            throw new HostMessageException("pages.fileTime.errors.noFile");
        }

        if (files.Count > MaxFiles)
        {
            throw new HostMessageException(
                "pages.fileTime.errors.tooMany",
                new Dictionary<string, string>
                {
                    ["count"] = files.Count.ToString(CultureInfo.InvariantCulture),
                    ["limit"] = MaxFiles.ToString(CultureInfo.InvariantCulture),
                });
        }

        var samples = new List<FileTimeSample>(Math.Min(files.Count, MaxSamples));
        var errors = new List<string>();
        int changed = 0;
        int failed = 0;

        foreach (string path in files)
        {
            FileTimeSample sample;
            try
            {
                sample = ReadSample(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed++;
                errors.Add($"{path}: {ex.Message}");
                continue;
            }

            bool touched = false;
            if (!request.DryRun)
            {
                try
                {
                    touched = ApplyTimes(path, request, sample);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException)
                {
                    failed++;
                    errors.Add($"{path}: {ex.Message}");
                    continue;
                }
            }

            if (touched || request.DryRun)
            {
                changed++;
            }

            if (samples.Count < MaxSamples)
            {
                samples.Add(sample);
            }
        }

        return new FileTimeResult(
            request.DryRun,
            files.Count,
            changed,
            files.Count - changed - failed,
            failed,
            samples,
            errors);
    }

    /// <summary>
    /// 展开请求里的文件清单：目录按 <see cref="FileTimeRequest.Recursive"/> 递归，
    /// 并用 <see cref="FileTimeRequest.Pattern"/> 过滤。
    /// </summary>
    /// <param name="request">请求。</param>
    /// <returns>去重后的文件绝对路径列表（顺序稳定：按路径排序）。</returns>
    private static IReadOnlyList<string> Expand(FileTimeRequest request)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        SearchOption option = request.Recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        string pattern = string.IsNullOrWhiteSpace(request.Pattern) ? "*" : request.Pattern.Trim();

        foreach (string raw in request.Paths)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            string path;
            try
            {
                path = Path.GetFullPath(raw.Trim());
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                continue;
            }

            if (File.Exists(path))
            {
                result.Add(path);
                continue;
            }

            if (!Directory.Exists(path))
            {
                continue;
            }

            try
            {
                foreach (string file in Directory.EnumerateFiles(path, pattern, option))
                {
                    result.Add(file);
                    if (result.Count > MaxFiles)
                    {
                        // 提前收工：后续只用于报「超限」，不必继续枚举
                        return result.ToArray();
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 单个目录不可访问（系统目录、权限不足）就跳过，不中断整批
            }
        }

        return result.OrderBy(static path => path, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>
    /// 读取单个文件的时间快照（UTC）。
    /// </summary>
    /// <param name="path">文件路径。</param>
    /// <returns>快照。</returns>
    private static FileTimeSample ReadSample(string path)
    {
        var info = new FileInfo(path);
        return new FileTimeSample(
            path,
            info.Length,
            ToOffset(info.CreationTimeUtc),
            ToOffset(info.LastWriteTimeUtc),
            ToOffset(info.LastAccessTimeUtc),
            null);
    }

    /// <summary>
    /// 按请求写入时间（只写 <see cref="FileTimeRequest.Targets"/> 里的字段）。
    /// </summary>
    /// <param name="path">文件路径。</param>
    /// <param name="request">请求。</param>
    /// <param name="sample">写入前的快照（偏移模式需要原值）。</param>
    /// <returns>是否至少写入了一项。</returns>
    /// <remarks>
    /// 偏移模式下每个文件的目标值都不同，因此越界只能在**逐文件**时判断：
    /// 越界的那个文件整体跳过（抛 <see cref="ArgumentOutOfRangeException"/>），
    /// 其余文件照常处理 —— 一个坏数据不该中断整批。
    /// </remarks>
    private static bool ApplyTimes(string path, FileTimeRequest request, FileTimeSample sample)
    {
        bool touched = false;
        var targets = new HashSet<string>(request.Targets, StringComparer.OrdinalIgnoreCase);

        // 🔴 只读/隐藏属性会让 SetCreationTimeUtc 抛 UnauthorizedAccessException，先补齐写权限
        FileAttributes attributes = File.GetAttributes(path);
        bool readOnly = attributes.HasFlag(FileAttributes.ReadOnly);
        if (readOnly)
        {
            File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
        }

        try
        {
            if (targets.Contains("created"))
            {
                DateTime? value = Resolve(request.CreatedUtc, sample.CreatedUtc, request.OffsetSeconds);
                if (value is not null)
                {
                    File.SetCreationTimeUtc(path, value.Value);
                    touched = true;
                }
            }

            if (targets.Contains("modified"))
            {
                DateTime? value = Resolve(request.ModifiedUtc, sample.ModifiedUtc, request.OffsetSeconds);
                if (value is not null)
                {
                    File.SetLastWriteTimeUtc(path, value.Value);
                    touched = true;
                }
            }

            if (targets.Contains("accessed"))
            {
                DateTime? value = Resolve(request.AccessedUtc, sample.AccessedUtc, request.OffsetSeconds);
                if (value is not null)
                {
                    File.SetLastAccessTimeUtc(path, value.Value);
                    touched = true;
                }
            }
        }
        finally
        {
            if (readOnly)
            {
                File.SetAttributes(path, attributes);
            }
        }

        return touched;
    }

    /// <summary>
    /// 算出某个字段的目标时间（绝对优先，其次偏移，都没有则不改）。
    /// </summary>
    /// <param name="absolute">请求里的绝对时间。</param>
    /// <param name="original">文件原值。</param>
    /// <param name="offsetSeconds">偏移秒数。</param>
    /// <returns>目标 UTC 时间；不该改时为 <see langword="null"/>。</returns>
    /// <exception cref="ArgumentOutOfRangeException">算出的时间越界时抛出。</exception>
    private static DateTime? Resolve(DateTimeOffset? absolute, DateTimeOffset original, long? offsetSeconds)
    {
        DateTime value;
        if (absolute is { } fixedValue)
        {
            value = fixedValue.UtcDateTime;
        }
        else if (offsetSeconds is { } offset)
        {
            value = original.UtcDateTime.AddSeconds(offset);
        }
        else
        {
            return null;
        }

        if (value < MinAllowedUtc || value > MaxAllowedUtc)
        {
            throw new ArgumentOutOfRangeException(nameof(offsetSeconds), value, "target time out of range");
        }

        return value;
    }

    /// <summary>
    /// 校验目标时间是否在允许范围内。
    /// </summary>
    /// <param name="value">目标时间（可空）。</param>
    /// <param name="field">字段名（<c>created</c> / <c>modified</c> / <c>accessed</c>）。</param>
    private static void ValidateRange(DateTimeOffset? value, string field)
    {
        if (value is not { } time)
        {
            return;
        }

        DateTime utc = time.UtcDateTime;
        if (utc < MinAllowedUtc || utc > MaxAllowedUtc)
        {
            throw new HostMessageException(
                "pages.fileTime.errors.outOfRange",
                new Dictionary<string, string> { ["field"] = field });
        }
    }

    /// <summary>
    /// <see cref="DateTime"/>（UTC）转 <see cref="DateTimeOffset"/>，保留未指定值时区。
    /// </summary>
    /// <param name="value">UTC 时间。</param>
    /// <returns>时区为零偏移的 <see cref="DateTimeOffset"/>，其 UTC 值与入参一致。</returns>
    private static DateTimeOffset ToOffset(DateTime value) =>
        new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}

/// <summary>
/// 文件时间戳批量修改请求。
/// </summary>
/// <param name="Paths">文件或目录（绝对路径）。</param>
/// <param name="Recursive">目录是否递归子目录。</param>
/// <param name="Pattern">目录展开时的文件名通配（如 <c>*.log</c>；空 = <c>*</c>）。</param>
/// <param name="DryRun">是否只预览不写入。</param>
/// <param name="Targets">要改哪些时间：<c>created</c> / <c>modified</c> / <c>accessed</c>。</param>
/// <param name="CreatedUtc">目标创建时间（绝对模式）。</param>
/// <param name="ModifiedUtc">目标修改时间（绝对模式）。</param>
/// <param name="AccessedUtc">目标访问时间（绝对模式）。</param>
/// <param name="OffsetSeconds">偏移秒数（相对模式；与绝对时间互斥，绝对优先）。</param>
public sealed record FileTimeRequest(
    IReadOnlyList<string> Paths,
    bool Recursive,
    string Pattern,
    bool DryRun,
    IReadOnlyList<string> Targets,
    DateTimeOffset? CreatedUtc,
    DateTimeOffset? ModifiedUtc,
    DateTimeOffset? AccessedUtc,
    long? OffsetSeconds);

/// <summary>
/// 单个文件的时间快照（**写入前**的原值）。
/// </summary>
/// <param name="Path">文件路径。</param>
/// <param name="Size">字节数。</param>
/// <param name="CreatedUtc">原创建时间（UTC）。</param>
/// <param name="ModifiedUtc">原修改时间（UTC）。</param>
/// <param name="AccessedUtc">原访问时间（UTC）。</param>
/// <param name="Error">该条的失败原因（成功时为 <see langword="null"/>）。</param>
public sealed record FileTimeSample(
    string Path,
    long Size,
    DateTimeOffset CreatedUtc,
    DateTimeOffset ModifiedUtc,
    DateTimeOffset AccessedUtc,
    string? Error);

/// <summary>
/// 批量处理结果。
/// </summary>
/// <param name="DryRun">本次是否仅为预览。</param>
/// <param name="Total">命中文件数。</param>
/// <param name="Changed">已写入（预览时为「将写入」）的数量。</param>
/// <param name="Skipped">跳过的数量（未勾选任何目标时不会出现；保留给未来的过滤条件）。</param>
/// <param name="Failed">失败数量。</param>
/// <param name="Samples">明细样本（最多 <see cref="FileTimeService.MaxSamples"/> 条，含写入前原值）。</param>
/// <param name="Errors">失败明细（路径 + 原因）。</param>
public sealed record FileTimeResult(
    bool DryRun,
    int Total,
    int Changed,
    int Skipped,
    int Failed,
    IReadOnlyList<FileTimeSample> Samples,
    IReadOnlyList<string> Errors);
