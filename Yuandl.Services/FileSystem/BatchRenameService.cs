// 【模块】Yuandl.Services/FileSystem/BatchRenameService.cs
// 【前端入口】经宿主桥接 NativeBridge.BatchRename 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace Yuandl.Services.FileSystem;

/// <summary>
/// 文件批量重命名服务（§2.1）：规则链 → 干跑预览 → 两阶段执行 → 撤销上一次。
/// </summary>
/// <remarks>
/// <para>
/// 🔴 <b>两阶段改名</b>：先 <c>原 → __yutmp_N</c>，再 <c>__yutmp_N → 目标</c>。
/// 直接 <c>a→b、b→a</c> 会互相覆盖（a 改成 b 时旧 b 还在，改为跳过/失败都别扭），
/// 两个阶段把「清空目标位」与「落位」拆开，环状冲突也能安全落地。
/// </para>
/// <para>
/// 🔴 <b>干跑必须先检出</b>：目标重名、非法字符、Windows 保留名（CON/PRN/…）、
/// 超长路径（&gt;260）—— 这些在执行阶段一个都不允许出现，出错即整批不动。
/// </para>
/// <para>
/// 🔴 <b>撤销</b>：执行成功后把 <c>原名 → 新名</c> 清单写入
/// <c>%LOCALAPPDATA%\Yuandl\rename-undo\*.json</c>，撤销按清单**逆序**恢复。
/// </para>
/// </remarks>
public sealed class BatchRenameService
{
    /// <summary>
    /// 临时名后缀（第二阶段前占位，冲突概率可忽略，仍做存在检查）。
    /// </summary>
    private const string TmpSuffix = ".__yutmp_";

    /// <summary>
    /// 撤销清单目录（相对 %LOCALAPPDATA%）。
    /// </summary>
    private static readonly string UndoDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Yuandl",
        "rename-undo");

    /// <summary>
    /// 撤销清单 JSON 序列化设置（camelCase 与桥接契约一致）。
    /// </summary>
    private static readonly JsonSerializerOptions UndoJson = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>
    /// Windows 保留设备名（不带扩展名部分命中即拒绝）。
    /// </summary>
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>
    /// 规则链选项（前端表单 → JSON 反序列化）。
    /// </summary>
    /// <param name="Folder">要处理的目录绝对路径。</param>
    /// <param name="IncludeSubfolders">是否递归处理子目录。</param>
    /// <param name="SearchPattern">文件通配模式，为空时按 <c>*</c> 处理。</param>
    /// <param name="Find">查找内容（普通子串或正则表达式）。</param>
    /// <param name="UseRegex"><paramref name="Find"/> 是否按正则解释。</param>
    /// <param name="Replace">替换内容。</param>
    /// <param name="NumberEnable">是否启用序号占位 <c>{n}</c>。</param>
    /// <param name="NumberStart">序号起始值。</param>
    /// <param name="NumberStep">序号步长。</param>
    /// <param name="NumberDigits">序号位数，实际按 3～8 位钳制。</param>
    /// <param name="DateEnable">是否启用日期占位 <c>{date:格式}</c>。</param>
    /// <param name="DatePattern">默认日期格式串。</param>
    /// <param name="ExifEnable">日期是否优先取 JPEG 的 EXIF 拍摄时间。</param>
    /// <param name="CaseMode">大小写模式：<c>upper</c> / <c>lower</c> / 其它表示不改。</param>
    /// <param name="SanitizeIllegal">是否把 Windows 非法文件名字符替换为下划线。</param>
    public sealed record RenameOptions(
        string Folder,
        bool IncludeSubfolders,
        string SearchPattern,
        string Find,
        bool UseRegex,
        string Replace,
        bool NumberEnable,
        int NumberStart,
        int NumberStep,
        int NumberDigits,
        bool DateEnable,
        string DatePattern,
        bool ExifEnable,
        string CaseMode,
        bool SanitizeIllegal);

    /// <summary>
    /// 单个文件的改名判定。
    /// </summary>
    /// <param name="Original">原文件名（不含目录）。</param>
    /// <param name="NewName">按规则算出的目标文件名。</param>
    /// <param name="Status">判定状态：<c>ok</c> / <c>unchanged</c> / <c>error</c>。</param>
    /// <param name="Error">错误原因码或异常消息，成功时为空字符串。</param>
    public sealed record RenameEntry(
        string Original,
        string NewName,
        string Status,
        string Error);

    /// <summary>
    /// 预览 / 执行结果。
    /// </summary>
    /// <param name="Folder">本次处理的目录绝对路径。</param>
    /// <param name="Total">枚举到的文件总数。</param>
    /// <param name="Changed">预览时为可改名条数，执行时为实际改名条数。</param>
    /// <param name="Entries">逐文件的判定明细。</param>
    /// <param name="UndoFile">撤销清单 JSON 路径；预览或未改名时为空字符串。</param>
    public sealed record RenameOutcome(
        string Folder,
        int Total,
        int Changed,
        List<RenameEntry> Entries,
        string UndoFile);

    /// <summary>
    /// 撤销清单（落盘结构）。
    /// </summary>
    /// <param name="Folder">执行改名的目录绝对路径。</param>
    /// <param name="CreatedAt">清单生成时间（ISO 8601 字符串）。</param>
    /// <param name="Entries">按执行顺序记录的改名条目。</param>
    private sealed record UndoManifest(
        string Folder,
        string CreatedAt,
        List<UndoEntry> Entries);

    /// <summary>
    /// 单条撤销记录：原名（完整路径）→ 新名（仅文件名，同目录）。
    /// </summary>
    /// <param name="From">改名前的文件名（不含目录）。</param>
    /// <param name="To">改名后的文件名（不含目录）。</param>
    /// <returns>写入撤销清单 JSON 的一条记录；撤销时按清单逆序把 <paramref name="To"/> 还原为 <paramref name="From"/>。</returns>
    private sealed record UndoEntry(string From, string To);

    /// <summary>
    /// 干跑预览：枚举文件 → 应用规则链 → 逐条给出判定（不落盘）。
    /// </summary>
    /// <param name="options">规则链选项。</param>
    /// <returns>逐条判定 + 冲突统计。</returns>
    public RenameOutcome Preview(RenameOptions options)
    {
        List<FileInfo> files = EnumerateFiles(options);
        var entries = new List<RenameEntry>(files.Count);
        var counters = new NumberCounter(options.NumberStart, options.NumberStep, options.NumberDigits);

        foreach (FileInfo file in files)
        {
            entries.Add(BuildEntry(file, options, counters, dryRun: true));
        }

        DetectCollisions(entries);
        return new RenameOutcome(options.Folder, entries.Count, entries.Count(e => e.Status == "ok"), entries, string.Empty);
    }

    /// <summary>
    /// 执行改名：只动 <c>status == ok</c> 的条目，两阶段落位并写撤销清单。
    /// </summary>
    /// <param name="options">规则链选项。</param>
    /// <returns>执行结果；撤销清单路径在 <see cref="RenameOutcome.UndoFile"/>。</returns>
    public RenameOutcome Execute(RenameOptions options)
    {
        List<FileInfo> files = EnumerateFiles(options);
        var entries = new List<RenameEntry>(files.Count);
        var counters = new NumberCounter(options.NumberStart, options.NumberStep, options.NumberDigits);

        foreach (FileInfo file in files)
        {
            entries.Add(BuildEntry(file, options, counters, dryRun: false));
        }

        DetectCollisions(entries);

        List<RenameEntry> okEntries = [.. entries.Where(e => e.Status == "ok")];
        if (okEntries.Count == 0)
        {
            return new RenameOutcome(options.Folder, entries.Count, 0, entries, string.Empty);
        }

        // 阶段一：全部让出原文件名（失败即整批中止，保持一致性）
        var tempNames = new List<(RenameEntry Entry, string TempPath)>(okEntries.Count);
        try
        {
            for (int index = 0; index < okEntries.Count; index++)
            {
                RenameEntry entry = okEntries[index];
                string tempPath = Path.Combine(options.Folder, $"{entry.Original}{TmpSuffix}{index}");
                File.Move(Path.Combine(options.Folder, entry.Original), tempPath);
                tempNames.Add((entry, tempPath));
            }
        }
        catch (Exception)
        {
            // 让位阶段失败：把已改的临时名尽量恢复，然后整批报错（交由调用方展示）
            foreach ((_, string tempPath) in tempNames)
            {
                TryRestoreTemp(tempPath);
            }

            throw;
        }

        // 阶段二：临时名 → 目标名；逐条落位，失败只跳过该条（按原名记入 failures，最后统一改判）
        var undoEntries = new List<UndoEntry>(okEntries.Count);
        var failures = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach ((RenameEntry entry, string tempPath) in tempNames)
        {
            string targetPath = Path.Combine(options.Folder, entry.NewName);
            try
            {
                File.Move(tempPath, targetPath);
                undoEntries.Add(new UndoEntry(entry.Original, entry.NewName));
            }
            catch (Exception ex)
            {
                // 落位失败：把这条留在临时名上（名字含后缀便于人工处理），按原名记失败
                TryRestoreTemp(tempPath);
                failures[entry.Original] = ex.Message;
            }
        }

        List<RenameEntry> finalEntries = [.. entries.Select(e =>
            e.Status == "ok" && failures.TryGetValue(e.Original, out string? message)
                ? e with { Status = "error", Error = message }
                : e)];

        string undoFile = string.Empty;
        if (undoEntries.Count > 0)
        {
            undoFile = WriteUndoManifest(options.Folder, undoEntries);
        }

        return new RenameOutcome(options.Folder, entries.Count, undoEntries.Count, finalEntries, undoFile);
    }

    /// <summary>
    /// 撤销上一次执行：按清单**逆序**把新名恢复成原名。
    /// </summary>
    /// <param name="undoFile">撤销清单 JSON 路径。</param>
    /// <returns>恢复条数与剩余错误。</returns>
    public (int Restored, List<string> Errors) Undo(string undoFile)
    {
        string manifestJson = File.ReadAllText(undoFile);
        UndoManifest? manifest = JsonSerializer.Deserialize<UndoManifest>(manifestJson, UndoJson)
            ?? throw new InvalidDataException("undo manifest is empty");

        var errors = new List<string>();
        int restored = 0;
        for (int index = manifest.Entries.Count - 1; index >= 0; index--)
        {
            UndoEntry entry = manifest.Entries[index];
            string from = Path.Combine(manifest.Folder, entry.To);
            string to = Path.Combine(manifest.Folder, entry.From);
            try
            {
                if (File.Exists(from))
                {
                    File.Move(from, to, overwrite: false);
                    restored++;
                }
            }
            catch (Exception ex)
            {
                errors.Add($"{entry.To}: {ex.Message}");
            }
        }

        return (restored, errors);
    }

    /// <summary>
    /// 枚举待处理文件（仅当前层或含子层，按通配模式过滤）。
    /// </summary>
    /// <param name="options">规则链选项，提供目录、递归开关与通配模式。</param>
    /// <returns>待处理文件列表；无权访问的目录被跳过。</returns>
    private static List<FileInfo> EnumerateFiles(RenameOptions options)
    {
        string pattern = string.IsNullOrWhiteSpace(options.SearchPattern) ? "*" : options.SearchPattern;
        EnumerationOptions enumeration = new()
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = options.IncludeSubfolders,
        };
        return [.. new DirectoryInfo(options.Folder).EnumerateFiles(pattern, enumeration)];
    }

    /// <summary>
    /// 对单个文件应用规则链，产出改名判定。
    /// </summary>
    /// <param name="file">待处理的文件。</param>
    /// <param name="options">规则链选项。</param>
    /// <param name="counters">本次批次的序号生成器。</param>
    /// <param name="dryRun">为 <c>true</c> 时不检查目标位是否已被占用（预览语义）。</param>
    /// <returns>该文件的改名判定，状态为 <c>ok</c> / <c>unchanged</c> / <c>error</c>。</returns>
    private static RenameEntry BuildEntry(FileInfo file, RenameOptions options, NumberCounter counters, bool dryRun)
    {
        string name = Path.GetFileNameWithoutExtension(file.Name);
        string extension = file.Extension;

        // ① 查找替换（普通子串或正则；正则只作用于主名，扩展名不参与）
        if (!string.IsNullOrEmpty(options.Find))
        {
            if (options.UseRegex)
            {
                try
                {
                    name = System.Text.RegularExpressions.Regex.Replace(name, options.Find, options.Replace);
                }
                catch (ArgumentException ex)
                {
                    return new RenameEntry(file.Name, string.Empty, "error", $"regex: {ex.Message}");
                }
            }
            else
            {
                name = name.Replace(options.Find, options.Replace, StringComparison.Ordinal);
            }
        }

        // ② 序号占位 {n}（无占位符时**追加**在尾部，仍是确定性行为）
        if (options.NumberEnable)
        {
            string token = counters.Next();
            if (name.Contains("{n}", StringComparison.Ordinal))
            {
                name = name.Replace("{n}", token, StringComparison.Ordinal);
            }
            else
            {
                name = $"{name}_{token}";
            }
        }

        // ③ 日期占位 {date:格式}（优先 EXIF 拍摄时间，退回文件修改时间）
        if (options.DateEnable && name.Contains("{date", StringComparison.Ordinal))
        {
            DateTime stamp = options.ExifEnable && IsJpeg(extension)
                ? TryGetExifDate(file.FullName) ?? file.LastWriteTime
                : file.LastWriteTime;
            name = System.Text.RegularExpressions.Regex.Replace(
                name,
                @"\{date:([^}]+)\}",
                match => TryFormatDate(stamp, match.Groups[1].Value));
        }

        // ④ 大小写
        name = options.CaseMode switch
        {
            "upper" => name.ToUpperInvariant(),
            "lower" => name.ToLowerInvariant(),
            _ => name,
        };

        // ⑤ 非法字符（Windows 文件名禁用字符 → 下划线）
        if (options.SanitizeIllegal)
        {
            foreach (char invalid in Path.GetInvalidFileNameChars())
            {
                if (name.Contains(invalid))
                {
                    name = name.Replace(invalid, '_');
                }
            }
        }

        string newName = $"{name}{extension}";

        // 校验：未变化 / 非法字符残留 / 保留名 / 超长路径
        if (newName == file.Name)
        {
            return new RenameEntry(file.Name, newName, "unchanged", string.Empty);
        }

        if (newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            return new RenameEntry(file.Name, newName, "error", "invalidChars");
        }

        if (ReservedNames.Contains(Path.GetFileNameWithoutExtension(newName)))
        {
            return new RenameEntry(file.Name, newName, "error", "reservedName");
        }

        string targetPath = Path.Combine(file.DirectoryName ?? string.Empty, newName);
        if (targetPath.Length > 260)
        {
            return new RenameEntry(file.Name, newName, "error", "pathTooLong");
        }

        if (!dryRun && File.Exists(targetPath))
        {
            // 执行时目标位已被占（预览后外部又新建了同名文件）：拒绝这条而不是覆盖
            return new RenameEntry(file.Name, newName, "error", "targetExists");
        }

        return new RenameEntry(file.Name, newName, "ok", string.Empty);
    }

    /// <summary>
    /// 检出目标名互相冲突（同目录内两条改成同一个名字）——执行前最后一道闸。
    /// </summary>
    /// <param name="entries">待检出的判定列表，冲突项会被就地改为 <c>error</c>。</param>
    private static void DetectCollisions(List<RenameEntry> entries)
    {
        // 同一目标名出现 ≥2 次即全部标错：不管动不动手，这批规则就是有歧义的
        HashSet<string> duplicateNames = entries
            .Where(e => e.Status == "ok")
            .GroupBy(e => e.NewName, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        for (int index = 0; index < entries.Count; index++)
        {
            if (entries[index].Status == "ok" && duplicateNames.Contains(entries[index].NewName))
            {
                entries[index] = entries[index] with { Status = "error", Error = "duplicateTarget" };
            }
        }
    }

    /// <summary>
    /// 写撤销清单，返回清单文件路径。
    /// </summary>
    /// <param name="folder">执行改名的目录绝对路径。</param>
    /// <param name="entries">成功改名的条目（原名 → 新名）。</param>
    /// <returns>落盘的撤销清单 JSON 绝对路径。</returns>
    private static string WriteUndoManifest(string folder, List<UndoEntry> entries)
    {
        Directory.CreateDirectory(UndoDir);
        string file = Path.Combine(UndoDir, $"rename-undo-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        var manifest = new UndoManifest(folder, DateTime.Now.ToString("o", CultureInfo.InvariantCulture), entries);
        File.WriteAllText(file, JsonSerializer.Serialize(manifest, UndoJson));
        return file;
    }

    /// <summary>
    /// 把留在临时名上的文件恢复成原位（尽量恢复，恢复不了留给人工）。
    /// </summary>
    /// <param name="tempPath">带 <see cref="TmpSuffix"/> 后缀的临时文件完整路径。</param>
    private static void TryRestoreTemp(string tempPath)
    {
        try
        {
            int cut = tempPath.IndexOf(TmpSuffix, StringComparison.Ordinal);
            if (cut > 0)
            {
                string originalPath = tempPath[..cut];
                if (!File.Exists(originalPath))
                {
                    File.Move(tempPath, originalPath);
                }
            }
        }
        catch (IOException)
        {
            // 尽力而为：恢复失败时文件仍在临时名上，用户可手工处理
        }
    }

    /// <summary>
    /// 是否 JPEG（EXIF 只对 JPEG 解析，其它格式退回文件时间）。
    /// </summary>
    /// <param name="extension">带点的扩展名，如 <c>.jpg</c>。</param>
    /// <returns>是 <c>.jpg</c> 或 <c>.jpeg</c>（忽略大小写）时返回 <c>true</c>。</returns>
    private static bool IsJpeg(string extension) =>
        extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
        || extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 尝试按格式化串输出日期；格式非法时退回 ISO 紧凑形式，绝不抛异常中断改名。
    /// </summary>
    /// <param name="stamp">要格式化的时间点。</param>
    /// <param name="format">.NET 日期格式串（来自 <c>{date:...}</c> 占位符）。</param>
    /// <returns>格式化结果；格式非法时返回 <c>yyyyMMdd</c> 形式。</returns>
    private static string TryFormatDate(DateTime stamp, string format)
    {
        try
        {
            return stamp.ToString(format, CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            return stamp.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// 从 JPEG EXIF 里取 DateTimeOriginal（拍摄时间）；解析不了返回 <c>null</c>。
    /// </summary>
    /// <param name="path">JPEG 文件绝对路径。</param>
    /// <returns>EXIF 拍摄时间；非 JPEG、无 APP1 段或解析失败时返回 <c>null</c>。</returns>
    /// <remarks>
    /// 最小实现：只走 APP1 "Exif\0\0" → TIFF 头 → IFD0 找 ExifIFD 指针（0x8769）
    /// → ExifIFD 找 DateTimeOriginal（0x9003，ASCII）。不引第三方包。
    /// </remarks>
    private static DateTime? TryGetExifDate(string path)
    {
        try
        {
            using FileStream stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream);

            // JPEG SOI + 逐段找 APP1
            if (reader.ReadUInt16() != 0xFFD8)
            {
                return null;
            }

            while (true)
            {
                if (reader.ReadByte() != 0xFF)
                {
                    return null;
                }

                byte marker = reader.ReadByte();
                if (marker == 0xD8 || (marker >= 0xD0 && marker <= 0xD7))
                {
                    continue; // 独立标记，无长度段
                }

                int segmentLength = BinaryPrimitives.ReadUInt16BigEndian(reader.ReadBytes(2));
                if (marker == 0xE1)
                {
                    byte[] payload = reader.ReadBytes(segmentLength - 2);
                    return ParseExifDateTimeOriginal(payload);
                }

                stream.Seek(segmentLength - 2, SeekOrigin.Current);
            }
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// 解析 APP1 载荷里的 Exif DateTimeOriginal。
    /// </summary>
    /// <param name="payload">APP1 段的载荷字节（以 <c>Exif\0\0</c> 开头）。</param>
    /// <returns>解析出的拍摄时间；头部或标签缺失、越界时返回 <c>null</c>。</returns>
    private static DateTime? ParseExifDateTimeOriginal(byte[] payload)
    {
        const int TagExifIfdPointer = 0x8769;
        const int TagDateTimeOriginal = 0x9003;

        // "Exif\0\0" 头 + TIFF 头
        if (payload.Length < 14 || payload[0] != (byte)'E' || payload[1] != (byte)'x')
        {
            return null;
        }

        int tiff = 6;
        bool littleEndian = payload[tiff + 2] == (byte)'I';
        int ifd0Offset = littleEndian
            ? BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(tiff + 4, 4))
            : BinaryPrimitives.ReadInt32BigEndian(payload.AsSpan(tiff + 4, 4));
        ifd0Offset += tiff;

        int exifIfdOffset = FindTagOffset(payload, ifd0Offset, tiff, littleEndian, TagExifIfdPointer);
        if (exifIfdOffset < 0)
        {
            return null;
        }

        int valueOffset = FindTagOffset(payload, exifIfdOffset + tiff, tiff, littleEndian, TagDateTimeOriginal);
        if (valueOffset < 0)
        {
            return null;
        }

        // ASCII 时间串固定 20 字节（19 字符 + \0），格式 yyyy:MM:dd HH:mm:ss
        int count = littleEndian
            ? BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(valueOffset + 4, 4))
            : BinaryPrimitives.ReadInt32BigEndian(payload.AsSpan(valueOffset + 4, 4));
        int dataOffset = count <= 4 ? valueOffset + 8 : tiff + (littleEndian
            ? BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(valueOffset + 8, 4))
            : BinaryPrimitives.ReadInt32BigEndian(payload.AsSpan(valueOffset + 8, 4)));
        if (dataOffset + 19 > payload.Length)
        {
            return null;
        }

        string text = System.Text.Encoding.ASCII.GetString(payload, dataOffset, 19);
        return DateTime.TryParseExact(
            text,
            "yyyy:MM:dd HH:mm:ss",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out DateTime stamp)
            ? stamp
            : null;
    }

    /// <summary>
    /// 在 IFD 里找指定 tag，返回其 12 字节条目的偏移；找不到返回 -1。
    /// </summary>
    /// <param name="payload">APP1 载荷字节。</param>
    /// <param name="ifdOffset">IFD 起始位置（绝对下标）。</param>
    /// <param name="tiffBase">TIFF 头在载荷中的起始下标。</param>
    /// <param name="littleEndian">TIFF 字节序是否为小端。</param>
    /// <param name="tag">要查找的标签号，如 <c>0x9003</c>。</param>
    /// <returns>命中条目在载荷中的绝对偏移；未命中或越界返回 <c>-1</c>。</returns>
    private static int FindTagOffset(byte[] payload, int ifdOffset, int tiffBase, bool littleEndian, ushort tag)
    {
        if (ifdOffset + 2 > payload.Length)
        {
            return -1;
        }

        int count = littleEndian
            ? BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(ifdOffset, 2))
            : BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(ifdOffset, 2));
        for (int index = 0; index < count; index++)
        {
            int entry = ifdOffset + 2 + (index * 12);
            if (entry + 12 > payload.Length)
            {
                return -1;
            }

            ushort current = littleEndian
                ? BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(entry, 2))
                : BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(entry, 2));
            if (current == tag)
            {
                return entry;
            }
        }

        return -1;
    }

    /// <summary>
    /// 序号生成器：按 start/step/digits 输出 <c>001</c> 形式的定宽序号。
    /// </summary>
    /// <param name="start">首个序号值。</param>
    /// <param name="step">每次递增的步长。</param>
    /// <param name="digits">序号位数，实际按 3～8 位钳制。</param>
    /// <returns>持有当前序号状态、逐文件调用 <c>Next()</c> 产出定宽序号的生成器。</returns>
    private sealed class NumberCounter(int start, int step, int digits)
    {
        /// <summary>
        /// 当前序号值。
        /// </summary>
        private int _current = start;

        /// <summary>
        /// 取下一个序号（定宽，至少 3 位防跳动）。
        /// </summary>
        /// <returns>零填充的定宽序号文本，如 <c>007</c>。</returns>
        public string Next()
        {
            string token = _current.ToString(new string('0', Math.Clamp(digits, 3, 8)), CultureInfo.InvariantCulture);
            _current += step;
            return token;
        }
    }
}
