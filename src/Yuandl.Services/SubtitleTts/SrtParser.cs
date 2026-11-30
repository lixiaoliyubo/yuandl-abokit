// 【模块】src/Yuandl.Services/SubtitleTts/SrtParser.cs
// 【性质】纯解析器（无 IO、无进程依赖，可单测）
namespace Yuandl.Services.SubtitleTts;

/// <summary>
/// SRT 字幕的一句（一个 cue）。
/// </summary>
/// <param name="Index">序号（从 1 开始，对应 SRT 块编号）。</param>
/// <param name="Start">起始时间。</param>
/// <param name="End">结束时间。</param>
/// <param name="Text">字幕文本（多行按空格合并成一行）。</param>
public sealed record SrtCue(int Index, TimeSpan Start, TimeSpan End, string Text)
{
    /// <summary>
    /// 该句的时间槽位（<see cref="End"/> - <see cref="Start"/>），是变速判定的依据。
    /// </summary>
    public TimeSpan Slot => End - Start;
}

/// <summary>
/// SRT 字幕解析器。
/// </summary>
/// <remarks>
/// 兼容常见脏格式：UTF-8/UTF-8-BOM、CRLF/LF、毫秒分隔符逗号或点、块序号行缺失、多行文本。
/// 时间轴按 <c>HH:MM:SS,mmm --> HH:MM:SS,mmm</c> 解析。
/// </remarks>
public static class SrtParser
{
    /// <summary>
    /// 从文件解析字幕（自动去 BOM）。
    /// </summary>
    /// <param name="path">SRT 文件绝对路径。</param>
    /// <returns>按起始时间排序的 cue 列表。</returns>
    /// <exception cref="InvalidOperationException">文件不存在或解析不到任何有效字幕。</exception>
    public static List<SrtCue> ParseFile(string path)
    {
        if (!File.Exists(path))
        {
            throw new InvalidOperationException($"字幕文件不存在：{path}");
        }

        return Parse(File.ReadAllLines(path));
    }

    /// <summary>
    /// 解析 SRT 文本行。
    /// </summary>
    /// <param name="lines">SRT 的全部文本行。</param>
    /// <returns>按起始时间排序的 cue 列表（文本为空或时间倒序非法的块跳过）。</returns>
    public static List<SrtCue> Parse(IReadOnlyList<string> lines)
    {
        var cues = new List<SrtCue>();
        int index = 0;
        while (index < lines.Count)
        {
            // 跳过空行
            if (string.IsNullOrWhiteSpace(lines[index]))
            {
                index++;
                continue;
            }

            // 块序号行可缺省（脏格式），下一行可能是时间轴
            int timingIndex = FindTimingLine(lines, index);
            if (timingIndex < 0)
            {
                index++;
                continue;
            }

            if (!TryParseTiming(lines[timingIndex], out TimeSpan start, out TimeSpan end))
            {
                index = timingIndex + 1;
                continue;
            }

            var text = new List<string>();
            int cursor = timingIndex + 1;
            while (cursor < lines.Count && !string.IsNullOrWhiteSpace(lines[cursor]))
            {
                text.Add(lines[cursor].Trim());
                cursor++;
            }

            string joined = string.Join(" ", text).Trim();
            if (joined.Length > 0)
            {
                cues.Add(new SrtCue(cues.Count + 1, start, end, joined));
            }

            index = cursor;
        }

        return cues.OrderBy(c => c.Start).ToList();
    }

    /// <summary>
    /// 在 <paramref name="startIndex"/> 起 2 行内找时间轴行（块序号可有可无）。
    /// </summary>
    /// <param name="lines">全部行。</param>
    /// <param name="startIndex">块的起始行。</param>
    /// <returns>时间轴行下标；找不到返回 -1。</returns>
    private static int FindTimingLine(IReadOnlyList<string> lines, int startIndex)
    {
        for (int i = startIndex; i < Math.Min(startIndex + 2, lines.Count); i++)
        {
            if (lines[i].Contains("-->"))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// 解析时间轴行（两个时间戳之间分隔符允许任意空白与多个 <c>-</c>）。
    /// </summary>
    /// <param name="line">形如 <c>00:00:01,600 --> 00:00:04,200</c> 的行。</param>
    /// <param name="start">解析出的起始时间。</param>
    /// <param name="end">解析出的结束时间。</param>
    /// <returns>解析成功返回 <see langword="true"/>。</returns>
    private static bool TryParseTiming(string line, out TimeSpan start, out TimeSpan end)
    {
        start = TimeSpan.Zero;
        end = TimeSpan.Zero;

        string[] parts = line.Split("-->", 2, StringSplitOptions.TrimEntries);
        if (parts.Length != 2)
        {
            return false;
        }

        return TryParseTimestamp(parts[0], out start) && TryParseTimestamp(parts[1], out end) && end >= start;
    }

    /// <summary>
    /// 解析单个时间戳（毫秒分隔符兼容逗号与点；兼容省略小时段的 <c>MM:SS.mmm</c>）。
    /// </summary>
    /// <param name="value">时间戳文本。</param>
    /// <param name="time">解析结果。</param>
    /// <returns>解析成功返回 <see langword="true"/>。</returns>
    private static bool TryParseTimestamp(string value, out TimeSpan time)
    {
        time = TimeSpan.Zero;
        string normalized = value.Trim().Replace(',', '.');
        string[] segments = normalized.Split(':');
        if (segments.Length is not (2 or 3))
        {
            return false;
        }

        try
        {
            double seconds = double.Parse(
                segments[^1],
                System.Globalization.CultureInfo.InvariantCulture);
            double total = seconds;
            if (segments.Length == 2)
            {
                total += int.Parse(segments[0], System.Globalization.CultureInfo.InvariantCulture) * 60d;
            }
            else
            {
                total += int.Parse(segments[0], System.Globalization.CultureInfo.InvariantCulture) * 3600d
                    + int.Parse(segments[1], System.Globalization.CultureInfo.InvariantCulture) * 60d;
            }

            time = TimeSpan.FromSeconds(total);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
        catch (OverflowException)
        {
            return false;
        }
    }
}
