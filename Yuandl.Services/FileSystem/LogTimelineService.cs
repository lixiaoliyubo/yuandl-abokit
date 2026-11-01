// 【模块】Yuandl.Services/FileSystem/LogTimelineService.cs
// 【前端入口】经宿主桥接 NativeBridge.LogTimeline 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Yuandl.Common.Bridge;

namespace Yuandl.Services.FileSystem;

/// <summary>
/// 日志时间线对齐（#55）：把前端 / 后端 / 网关几份日志按时间归并到一条轴上，
/// 顺带标出每份日志的时间范围与**相对偏移**。
/// </summary>
/// <remarks>
/// <para>
/// <b>这页真正要解决的事</b>：三份日志各有各的时间戳格式与时钟，
/// 「14:03:12 前端报错」和「14:03:11 后端 500」到底是不是同一次请求 ——
/// 人工对时间既慢又容易错。所以这里做三件事：
/// </para>
/// <list type="number">
/// <item><b>多格式解析</b>：ISO / log4j 逗号毫秒 / nginx CLF / syslog / epoch / IIS，
/// 一眼看到 <c>2026-10-29 14:03:12,345</c> 就知道是 log4j 风格。</item>
/// <item><b>统一成 UTC</b> 再排序 —— 这是唯一能跨时区比大小的办法。</item>
/// <item><b>算每份文件相对最早文件的偏移</b>：如果偏移恰好是整小时（±8h / ±1h），
/// 基本上就是时区没统一，而不是机器时钟真的差 8 小时。这一点靠肉眼很难发现，
/// 但报出来用户立刻能确认。</item>
/// </list>
/// <para>
/// 🔴 <b>流式读取</b>：日志动辄几百 MB，绝不 <c>ReadAllLines</c>；
/// 逐行读、边读边解析，命中上限就停（并标记 truncated，不假装扫完了）。
/// </para>
/// </remarks>
public static class LogTimelineService
{
    /// <summary>
    /// 全局条目上限（默认 3000）。
    /// </summary>
    private const int DefaultMaxEntries = 3000;

    /// <summary>
    /// 单文件行数上限（默认 50 万行）。
    /// </summary>
    private const int DefaultMaxLinesPerFile = 500_000;

    /// <summary>
    /// 单条消息最大长度。
    /// </summary>
    private const int MaxMessageLength = 600;

    /// <summary>
    /// 时区偏差判定：偏移至少 20 分钟，且与整小时的差在 4 分钟内。
    /// </summary>
    private static readonly TimeSpan TimezoneMinOffset = TimeSpan.FromMinutes(20);

    /// <summary>
    /// 时区偏差判定的容差。
    /// </summary>
    private static readonly TimeSpan TimezoneTolerance = TimeSpan.FromMinutes(4);

    /// <summary>
    /// 默认 traceId 正则。
    /// </summary>
    private static readonly Regex DefaultTracePattern = new(
        "(?i)\\b(?:trace[_-]?id|traceid|request[_-]?id|req[_-]?id|correlation[_-]?id|x-request-id|span[_-]?id)[\"'=:\\s]+([A-Za-z0-9._\\-]{6,})",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(200));

    /// <summary>
    /// 日志级别正则。
    /// </summary>
    private static readonly Regex LevelPattern = new(
        "\\b(TRACE|DEBUG|INFO|INFORMATION|WARN|WARNING|ERROR|FATAL|CRITICAL|CRIT)\\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(200));

    /// <summary>
    /// epoch 时间戳（秒 / 毫秒，允许带小数）。
    /// </summary>
    private static readonly Regex EpochPattern = new(
        "^\\s*\\[?(?<t>\\d{10}|\\d{13})(?:[.,]\\d{1,6})?\\]?(?=\\s|\\||,|$)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(200));

    /// <summary>
    /// ISO / 常见「年-月-日 时:分:秒」前缀。
    /// </summary>
    private static readonly Regex IsoPattern = new(
        "^\\s*\\[?(?<date>\\d{4}-\\d{2}-\\d{2})[T ](?<time>\\d{2}:\\d{2}:\\d{2})(?:[.,](?<frac>\\d{1,7}))?\\s*(?<tz>Z|[+-]\\d{2}:?\\d{2})?",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(200));

    /// <summary>
    /// nginx / Apache CLF 时间。
    /// </summary>
    private static readonly Regex ClfPattern = new(
        "^\\s*\\[?(?<date>\\d{2}/[A-Za-z]{3}/\\d{4}:\\d{2}:\\d{2}:\\d{2})\\s*(?<tz>[+-]\\d{4})?",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(200));

    /// <summary>
    /// syslog（无年份）。
    /// </summary>
    private static readonly Regex SyslogPattern = new(
        "^\\s*(?<mon>[A-Z][a-z]{2})\\s+(?<day>\\d{1,2})\\s+(?<time>\\d{2}:\\d{2}:\\d{2})",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(200));

    /// <summary>
    /// IIS / 美式日期。
    /// </summary>
    private static readonly Regex UsPattern = new(
        "^\\s*\\[?(?<date>\\d{1,2}/\\d{1,2}/\\d{4})\\s+(?<time>\\d{2}:\\d{2}:\\d{2})",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(200));

    /// <summary>
    /// 归并多份日志。
    /// </summary>
    /// <param name="request">请求参数。</param>
    /// <returns>对齐结果。</returns>
    /// <exception cref="HostMessageException">没给文件 / 路径都不存在时抛出。</exception>
    public static LogTimelineResult Analyze(LogTimelineRequest request)
    {
        Stopwatch watch = Stopwatch.StartNew();

        List<SourceInfo> sources = (request.Files ?? Array.Empty<LogSource>())
            .Where(item => item is not null && !string.IsNullOrWhiteSpace(item.Path))
            .Take(16)
            .Select((item, index) => new SourceInfo(
                item.Path.Trim(),
                string.IsNullOrWhiteSpace(item.Label) ? Path.GetFileName(item.Path.Trim()) : item.Label.Trim(),
                index))
            .ToList();

        if (sources.Count == 0)
        {
            throw new HostMessageException("pages.logTimeline.errors.noFiles");
        }

        int maxEntries = request.MaxEntries > 0 ? request.MaxEntries : DefaultMaxEntries;
        int maxLines = request.MaxLinesPerFile > 0 ? request.MaxLinesPerFile : DefaultMaxLinesPerFile;

        Regex? customTime = CompileOrNull(request.TimePattern, "timePattern");
        string timeFormat = (request.TimeFormat ?? string.Empty).Trim();
        Regex tracePattern = CompileOrNull(request.TracePattern, "tracePattern") ?? DefaultTracePattern;

        List<string> warnings = new();
        List<LogFileStat> stats = new();
        List<LogEntry> entries = new();
        bool truncated = false;

        // 1) 先按文件顺序收集（保持「同一毫秒内的相对顺序」稳定）
        foreach (SourceInfo source in sources)
        {
            FileStatBuilder builder = new(source);

            if (!File.Exists(source.Path))
            {
                builder.MarkMissing();
                stats.Add(builder.Build());
                continue;
            }

            try
            {
                ScanFile(source, maxLines, customTime, timeFormat, tracePattern, builder, entries, warnings);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                builder.MarkUnreadable(ex.Message);
            }

            if (builder.Truncated)
            {
                truncated = true;
            }

            stats.Add(builder.Build());
        }

        // 2) 统一排序（同一时间按文件序号再按行号，保证可复现）
        entries.Sort((left, right) =>
        {
            int byTime = left.EpochMs.CompareTo(right.EpochMs);
            if (byTime != 0)
            {
                return byTime;
            }

            int byFile = left.FileIndex.CompareTo(right.FileIndex);
            return byFile != 0 ? byFile : left.Line.CompareTo(right.Line);
        });

        if (entries.Count > maxEntries)
        {
            entries.RemoveRange(maxEntries, entries.Count - maxEntries);
            truncated = true;
            warnings.Add("merged:" + maxEntries.ToString(CultureInfo.InvariantCulture));
        }

        // 3) 算每份文件相对「最早第一行」的偏移，并判断是否疑似时区差
        long? baseline = stats
            .Where(stat => stat.FirstEpochMs.HasValue)
            .Select(stat => stat.FirstEpochMs!.Value)
            .DefaultIfEmpty(long.MaxValue)
            .Min();

        if (baseline == long.MaxValue)
        {
            baseline = null;
        }

        List<LogFileStat> aligned = stats
            .Select(stat =>
            {
                if (!stat.FirstEpochMs.HasValue || baseline is null)
                {
                    return stat;
                }

                long offset = stat.FirstEpochMs.Value - baseline.Value;
                double hours = (double)offset / 3_600_000;
                double rounded = Math.Round(hours);
                bool shift = Math.Abs(offset) >= (long)TimezoneMinOffset.TotalMilliseconds &&
                             Math.Abs(hours - rounded) * 60 <= TimezoneTolerance.TotalMinutes;

                return stat with
                {
                    OffsetMs = offset,
                    TimezoneShiftHours = shift ? (int)rounded : null,
                };
            })
            .ToList();

        DateTimeOffset? globalFirst = aligned
            .Where(stat => stat.FirstTimeUtc.HasValue)
            .Select(stat => stat.FirstTimeUtc!.Value)
            .DefaultIfEmpty(DateTimeOffset.MaxValue)
            .Min();

        if (globalFirst == DateTimeOffset.MaxValue)
        {
            globalFirst = null;
        }

        DateTimeOffset? globalLast = aligned
            .Where(stat => stat.LastTimeUtc.HasValue)
            .Select(stat => stat.LastTimeUtc!.Value)
            .DefaultIfEmpty(DateTimeOffset.MinValue)
            .Max();

        if (globalLast == DateTimeOffset.MinValue)
        {
            globalLast = null;
        }

        int parsedTotal = aligned.Sum(stat => stat.Parsed);

        return new LogTimelineResult(
            sources.Count,
            aligned.Sum(stat => stat.Lines),
            parsedTotal,
            aligned.Sum(stat => stat.Skipped),
            truncated,
            globalFirst,
            globalLast,
            aligned,
            entries,
            CollectTraceIds(entries),
            warnings,
            watch.ElapsedMilliseconds);
    }

    /* 扫描                                                                    */

    /// <summary>
    /// 扫一个文件（流式，命中上限即停）。
    /// </summary>
    /// <param name="source">文件来源。</param>
    /// <param name="maxLines">行数上限。</param>
    /// <param name="customTime">自定义时间正则。</param>
    /// <param name="timeFormat">自定义时间格式。</param>
    /// <param name="tracePattern">traceId 正则。</param>
    /// <param name="builder">统计累加器。</param>
    /// <param name="entries">全局条目集合。</param>
    /// <param name="warnings">警告集合。</param>
    private static void ScanFile(
        SourceInfo source,
        int maxLines,
        Regex? customTime,
        string timeFormat,
        Regex tracePattern,
        FileStatBuilder builder,
        List<LogEntry> entries,
        List<string> warnings)
    {
        using FileStream stream = new(source.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

        int lineNo = 0;
        int sampleSkipped = 0;

        while (reader.ReadLine() is { } line)
        {
            lineNo++;
            if (lineNo > maxLines)
            {
                builder.Truncated = true;
                break;
            }

            builder.Lines++;

            if (line.Trim().Length == 0)
            {
                continue;
            }

            if (!TryParseTimestamp(line, customTime, timeFormat, out DateTimeOffset time, out int consumed))
            {
                builder.Skipped++;
                if (sampleSkipped < 3 && line.Trim().Length > 0)
                {
                    sampleSkipped++;
                    string sample = line.Trim();
                    warnings.Add("noTimestamp:" + source.Label + ":" + (sample.Length <= 60 ? sample : sample[..60]));
                }

                continue;
            }

            string rest = consumed > 0 && consumed < line.Length ? line[consumed..] : line;
            string level = ExtractLevel(rest);
            string traceId = ExtractTraceId(line, tracePattern);
            string message = BuildMessage(rest);

            builder.Accept(time);

            entries.Add(new LogEntry(
                source.Index,
                source.Label,
                lineNo,
                time,
                time.ToUnixTimeMilliseconds(),
                level,
                traceId,
                message));

            // 单文件最多贡献 MaxEntriesPerFile 条，防一份超大日志把全局名额吃光
            if (builder.Parsed >= 5000)
            {
                builder.Truncated = true;
                break;
            }
        }
    }

    /// <summary>
    /// 解析行首时间戳（按格式依次尝试）。
    /// </summary>
    /// <param name="line">整行。</param>
    /// <param name="customTime">自定义正则（优先）。</param>
    /// <param name="timeFormat">自定义格式。</param>
    /// <param name="time">解析结果。</param>
    /// <param name="consumed">消耗掉的字符数（用于切出消息正文）。</param>
    /// <returns>是否解析成功。</returns>
    private static bool TryParseTimestamp(
        string line,
        Regex? customTime,
        string timeFormat,
        out DateTimeOffset time,
        out int consumed)
    {
        time = default;
        consumed = 0;

        if (customTime is not null)
        {
            Match custom = customTime.Match(line);
            Group group = custom.Groups["time"].Success ? custom.Groups["time"] : custom;
            if (custom.Success && group.Success)
            {
                string text = group.Value;
                if (timeFormat.Length > 0)
                {
                    if (DateTimeOffset.TryParseExact(text, timeFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out time))
                    {
                        consumed = group.Index + group.Length;
                        return true;
                    }
                }
                else if (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out time))
                {
                    consumed = group.Index + group.Length;
                    return true;
                }
            }

            // 自定义规则没命中就继续走自动识别（用户写错规则时不至于一条都出不来）
        }

        Match epoch = EpochPattern.Match(line);
        if (epoch.Success)
        {
            string digits = epoch.Groups["t"].Value;
            long value = long.Parse(digits, CultureInfo.InvariantCulture);
            time = digits.Length >= 13
                ? DateTimeOffset.FromUnixTimeMilliseconds(value)
                : DateTimeOffset.FromUnixTimeSeconds(value);
            consumed = epoch.Index + epoch.Length;
            return true;
        }

        Match iso = IsoPattern.Match(line);
        if (iso.Success)
        {
            string text = iso.Groups["date"].Value + " " + iso.Groups["time"].Value;

            // 🔴 必须按「墙上时间 + 自己的偏移」构造，不能先 AssumeLocal 再 ToOffset：
            // `2026-10-29T05:00:00-08:00` 先被当成本机时间（+08:00）解析 = 21:00Z，
            // 再转到 -08:00 就变成 `10-28T13:00-08:00`——整整差 16 小时。
            if (!DateTime.TryParseExact(
                    text,
                    "yyyy-MM-dd HH:mm:ss",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out DateTime wall))
            {
                return false;
            }

            if (iso.Groups["frac"].Success)
            {
                string fraction = iso.Groups["frac"].Value.PadRight(3, '0')[..3];
                wall = wall.AddMilliseconds(int.Parse(fraction, CultureInfo.InvariantCulture));
            }

            TimeSpan offset = TimeZoneInfo.Local.GetUtcOffset(wall);
            if (iso.Groups["tz"].Success)
            {
                string tz = iso.Groups["tz"].Value;
                if (tz != "Z")
                {
                    bool negative = tz[0] == '-';
                    string body = tz[1..].Replace(":", string.Empty);
                    if (body.Length == 4 &&
                        int.TryParse(body[..2], NumberStyles.None, CultureInfo.InvariantCulture, out int hours) &&
                        int.TryParse(body[2..], NumberStyles.None, CultureInfo.InvariantCulture, out int minutes))
                    {
                        TimeSpan declared = new(hours, minutes, 0);
                        offset = negative ? -declared : declared;
                    }
                }
                else
                {
                    offset = TimeSpan.Zero;
                }
            }

            // 时时区标记缺失时 offset 仍是本机偏移（日志大多由本机 / 同机房产生）
            time = new DateTimeOffset(wall, offset);

            consumed = iso.Index + iso.Length;
            return true;
        }

        Match clf = ClfPattern.Match(line);
        if (clf.Success)
        {
            string text = clf.Groups["date"].Value + " " + (clf.Groups["tz"].Success ? clf.Groups["tz"].Value : "+0000");
            if (DateTimeOffset.TryParseExact(
                    text,
                    "dd/MMM/yyyy:HH:mm:ss zzz",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal,
                    out time))
            {
                consumed = clf.Index + clf.Length;
                return true;
            }
        }

        Match us = UsPattern.Match(line);
        if (us.Success)
        {
            string text = us.Groups["date"].Value + " " + us.Groups["time"].Value;
            if (DateTimeOffset.TryParseExact(
                    text,
                    new[] { "M/d/yyyy HH:mm:ss", "MM/dd/yyyy HH:mm:ss" },
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeLocal,
                    out time))
            {
                consumed = us.Index + us.Length;
                return true;
            }
        }

        Match syslog = SyslogPattern.Match(line);
        if (syslog.Success)
        {
            string text = $"{syslog.Groups["mon"].Value} {syslog.Groups["day"].Value} {syslog.Groups["time"].Value} {DateTime.Now.Year}";
            if (DateTimeOffset.TryParseExact(
                    text,
                    "MMM d HH:mm:ss yyyy",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeLocal,
                    out time))
            {
                consumed = syslog.Index + syslog.Length;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 提取日志级别（找不到返回空串）。
    /// </summary>
    /// <param name="text">去掉时间戳后的正文。</param>
    /// <returns>归一后的级别。</returns>
    private static string ExtractLevel(string text)
    {
        string head = text.Length <= 160 ? text : text[..160];
        Match match = LevelPattern.Match(head);
        if (!match.Success)
        {
            return string.Empty;
        }

        string level = match.Value.ToUpperInvariant();
        return level switch
        {
            "WARNING" => "WARN",
            "CRITICAL" => "CRIT",
            "INFORMATION" => "INFO",
            _ => level,
        };
    }

    /// <summary>
    /// 提取 traceId。
    /// </summary>
    /// <param name="line">整行。</param>
    /// <param name="pattern">正则。</param>
    /// <returns>traceId；没有为空串。</returns>
    private static string ExtractTraceId(string line, Regex pattern)
    {
        try
        {
            Match match = pattern.Match(line);
            if (!match.Success)
            {
                return string.Empty;
            }

            Group group = match.Groups.Count > 1 ? match.Groups[1] : match;
            return group.Success ? group.Value : string.Empty;
        }
        catch (RegexMatchTimeoutException)
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// 拼消息正文（去掉时间戳与常见前缀分隔符，截断到上限）。
    /// </summary>
    /// <param name="rest">去掉时间戳后的剩余文本。</param>
    /// <returns>消息。</returns>
    private static string BuildMessage(string rest)
    {
        string text = rest.Trim();
        text = text.TrimStart(']', '|', '-', ':', ' ', '\t').Trim();
        return text.Length <= MaxMessageLength ? text : text[..MaxMessageLength] + "…";
    }

    /// <summary>
    /// 收集出现过的 traceId（按出现次数取前 50）。
    /// </summary>
    /// <param name="entries">条目。</param>
    /// <returns>traceId 列表。</returns>
    private static IReadOnlyList<LogTraceStat> CollectTraceIds(List<LogEntry> entries)
    {
        return entries
            .Where(entry => entry.TraceId.Length > 0)
            .GroupBy(entry => entry.TraceId, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => new LogTraceStat(group.Key, group.Count(), group.Min(entry => entry.EpochMs)))
            .OrderByDescending(stat => stat.Count)
            .Take(50)
            .ToList();
    }

    /// <summary>
    /// 编译可选正则（空 / 非法都返回 <see langword="null"/>）。
    /// </summary>
    /// <param name="pattern">正则文本。</param>
    /// <param name="field">字段名（用于异常信息）。</param>
    /// <returns>编译后的正则。</returns>
    /// <exception cref="HostMessageException">正则非法时抛出。</exception>
    private static Regex? CompileOrNull(string? pattern, string field)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            return null;
        }

        try
        {
            return new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(300));
        }
        catch (ArgumentException ex)
        {
            throw new HostMessageException(
                "pages.logTimeline.errors.badRegex",
                new Dictionary<string, string> { ["field"] = field, ["detail"] = ex.Message });
        }
    }

    /* 内部类型                                                                */

    /// <summary>
    /// 一份日志来源（内部用，带序号）。
    /// </summary>
    /// <param name="Path">文件路径。</param>
    /// <param name="Label">显示名。</param>
    /// <param name="Index">序号（前端用来上色）。</param>
    private sealed record SourceInfo(string Path, string Label, int Index);

    /// <summary>
    /// 单文件统计累加器（可变类，便于逐行更新）。
    /// </summary>
    private sealed class FileStatBuilder
    {
        private readonly SourceInfo _source;

        /// <summary>
        /// 构造。
        /// </summary>
        /// <param name="source">来源。</param>
        public FileStatBuilder(SourceInfo source) => _source = source;

        /// <summary>
        /// 总行数。
        /// </summary>
        public int Lines { get; set; }

        /// <summary>
        /// 解析成功条数。
        /// </summary>
        public int Parsed { get; private set; }

        /// <summary>
        /// 无时间戳行数。
        /// </summary>
        public int Skipped { get; set; }

        /// <summary>
        /// 是否被截断。
        /// </summary>
        public bool Truncated { get; set; }

        /// <summary>
        /// 首条时间。
        /// </summary>
        public DateTimeOffset? FirstTime { get; private set; }

        /// <summary>
        /// 末条时间。
        /// </summary>
        public DateTimeOffset? LastTime { get; private set; }

        /// <summary>
        /// 错误说明。
        /// </summary>
        public string? Error { get; private set; }

        /// <summary>
        /// 是否文件不存在。
        /// </summary>
        public bool Missing { get; private set; }

        /// <summary>
        /// 接收一条解析成功的记录。
        /// </summary>
        /// <param name="time">时间。</param>
        public void Accept(DateTimeOffset time)
        {
            Parsed++;
            FirstTime ??= time;
            if (LastTime is null || time > LastTime)
            {
                LastTime = time;
            }
            else if (time < FirstTime)
            {
                FirstTime = time;
            }
        }

        /// <summary>
        /// 标记文件不存在。
        /// </summary>
        public void MarkMissing() => Missing = true;

        /// <summary>
        /// 标记读取失败。
        /// </summary>
        /// <param name="message">异常说明。</param>
        public void MarkUnreadable(string message) => Error = message;

        /// <summary>
        /// 产出统计快照。
        /// </summary>
        /// <returns>统计。</returns>
        public LogFileStat Build() => new(
            _source.Path,
            _source.Label,
            _source.Index,
            !Missing && Error is null,
            Missing,
            Error,
            Lines,
            Parsed,
            Skipped,
            Truncated,
            FirstTime,
            LastTime,
            FirstTime.HasValue && LastTime.HasValue ? (long)(LastTime.Value - FirstTime.Value).TotalMilliseconds : 0,
            FirstTime?.ToUnixTimeMilliseconds(),
            0,
            null);
    }
}

/* DTO                                                                        */

/// <summary>
/// 一份日志来源。
/// </summary>
/// <param name="Path">文件路径。</param>
/// <param name="Label">显示名（空 = 文件名）。</param>
public sealed record LogSource(string Path, string Label);

/// <summary>
/// 日志对齐请求。
/// </summary>
/// <param name="Files">来源列表（最多 16 个）。</param>
/// <param name="TimePattern">自定义时间正则（可选，含 <c>time</c> 命名组）。</param>
/// <param name="TimeFormat">自定义时间格式（配合正则使用）。</param>
/// <param name="TracePattern">自定义 traceId 正则（可选，取第 1 组）。</param>
/// <param name="MaxEntries">全局条目上限（0 = 3000）。</param>
/// <param name="MaxLinesPerFile">单文件行数上限（0 = 50 万）。</param>
public sealed record LogTimelineRequest(
    IReadOnlyList<LogSource>? Files,
    string? TimePattern,
    string? TimeFormat,
    string? TracePattern,
    int MaxEntries,
    int MaxLinesPerFile);

/// <summary>
/// 对齐结果。
/// </summary>
/// <param name="FileCount">来源数。</param>
/// <param name="TotalLines">读取总行数。</param>
/// <param name="ParsedLines">解析成功条数。</param>
/// <param name="SkippedLines">无时间戳行数。</param>
/// <param name="Truncated">是否有文件 / 整体被截断。</param>
/// <param name="FirstTimeUtc">全局最早时间。</param>
/// <param name="LastTimeUtc">全局最晚时间。</param>
/// <param name="Files">每份文件的统计（含偏移）。</param>
/// <param name="Entries">归并后的条目（按时间升序）。</param>
/// <param name="Traces">出现多次的 traceId。</param>
/// <param name="Warnings">警告（<c>label:value</c> 形式）。</param>
/// <param name="ElapsedMs">耗时（毫秒）。</param>
public sealed record LogTimelineResult(
    int FileCount,
    int TotalLines,
    int ParsedLines,
    int SkippedLines,
    bool Truncated,
    DateTimeOffset? FirstTimeUtc,
    DateTimeOffset? LastTimeUtc,
    IReadOnlyList<LogFileStat> Files,
    IReadOnlyList<LogEntry> Entries,
    IReadOnlyList<LogTraceStat> Traces,
    IReadOnlyList<string> Warnings,
    long ElapsedMs);

/// <summary>
/// 单份日志的统计。
/// </summary>
/// <param name="Path">路径。</param>
/// <param name="Label">显示名。</param>
/// <param name="Index">序号（前端配色）。</param>
/// <param name="Ok">是否读取成功。</param>
/// <param name="Missing">文件是否存在。</param>
/// <param name="Error">错误说明。</param>
/// <param name="Lines">总行数。</param>
/// <param name="Parsed">解析成功条数。</param>
/// <param name="Skipped">无时间戳行数。</param>
/// <param name="Truncated">是否被截断。</param>
/// <param name="FirstTimeUtc">首条时间。</param>
/// <param name="LastTimeUtc">末条时间。</param>
/// <param name="SpanMs">首末跨度（毫秒）。</param>
/// <param name="FirstEpochMs">首条时间的 epoch 毫秒（算偏移用）。</param>
/// <param name="OffsetMs">相对最早文件的偏移（毫秒）。</param>
/// <param name="TimezoneShiftHours">疑似时区差（小时）；非整小时偏移为 <see langword="null"/>。</param>
public sealed record LogFileStat(
    string Path,
    string Label,
    int Index,
    bool Ok,
    bool Missing,
    string? Error,
    int Lines,
    int Parsed,
    int Skipped,
    bool Truncated,
    DateTimeOffset? FirstTimeUtc,
    DateTimeOffset? LastTimeUtc,
    long SpanMs,
    long? FirstEpochMs,
    long OffsetMs,
    int? TimezoneShiftHours);

/// <summary>
/// 归并后的一条日志。
/// </summary>
/// <param name="FileIndex">来源序号。</param>
/// <param name="File">来源显示名。</param>
/// <param name="Line">行号。</param>
/// <param name="TimeUtc">时间（含原时区偏移）。</param>
/// <param name="EpochMs">epoch 毫秒（排序 / 定位用）。</param>
/// <param name="Level">日志级别（空 = 未识别）。</param>
/// <param name="TraceId">traceId（空 = 无）。</param>
/// <param name="Message">消息正文。</param>
public sealed record LogEntry(
    int FileIndex,
    string File,
    int Line,
    DateTimeOffset TimeUtc,
    long EpochMs,
    string Level,
    string TraceId,
    string Message);

/// <summary>
/// traceId 统计。
/// </summary>
/// <param name="TraceId">traceId。</param>
/// <param name="Count">出现条数（跨文件累计）。</param>
/// <param name="FirstEpochMs">首次出现时间。</param>
public sealed record LogTraceStat(string TraceId, int Count, long FirstEpochMs);
