namespace Yuandl.DevTools.Services.Music;

/// <summary>一行歌词：<c>[mm:ss.xx]文本</c> 解析结果，<see cref="TimeSeconds"/> 升序使用。</summary>
internal readonly record struct LrcLine(double TimeSeconds, string Text);

/// <summary>
/// LRC 歌词解析。
/// </summary>
/// <remarks>
/// <para>
/// 旧工程的歌词功能止步于 <c>MusicPage_Loaded</c> 里一段**硬编码的义勇军进行曲测试数据**
/// （<c>MusicWord</c> 列表根本没赋给任何属性），<c>LyricButtonCommand</c> 是空方法。
/// 本类是为"桌面歌词"增强补的最小实现：只解析 <c>[分:秒.厘秒]</c> 时间戳行，
/// 解析不出时间戳的整段文本按"静态歌词"处理（永远显示全文）。
/// </para>
/// <para>
/// 歌词来源与旧版一致：<c>Music_Info.Lyric</c>（nvarchar(2000)，云音乐入库时由歌词接口灌入，
/// 本地导入的文件没有歌词就是空 —— 显示"暂无歌词"）。
/// </para>
/// </remarks>
internal static class LrcParser
{
    /// <summary>解析 LRC 文本；<see cref="IsTimestamped"/> 为 false 时 <see cref="Lines"/> 为空。</summary>
    public readonly record struct Result(bool IsTimestamped, List<LrcLine> Lines);

    public static Result Parse(string? lyric)
    {
        if (string.IsNullOrWhiteSpace(lyric))
        {
            return new Result(false, []);
        }

        List<LrcLine> lines = [];
        // 一行可以有多个时间戳（"[00:12.00][01:30.50]同一段词"），全部拆开
        foreach (string raw in lyric.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            int textStart = 0;
            List<double> stamps = [];
            while (textStart < line.Length && line[textStart] == '[')
            {
                int close = line.IndexOf(']', textStart);
                if (close < 0)
                {
                    break;
                }

                if (TryParseStamp(line.Substring(textStart + 1, close - textStart - 1), out double seconds))
                {
                    stamps.Add(seconds);
                }

                textStart = close + 1;
            }

            string text = line[Math.Min(textStart, line.Length)..].Trim();
            foreach (double stamp in stamps)
            {
                lines.Add(new LrcLine(stamp, text));
            }
        }

        lines.Sort((a, b) => a.TimeSeconds.CompareTo(b.TimeSeconds));
        return new Result(true, lines);
    }

    /// <summary>取播放位置应显示的歌词行；无命中（前奏）返回"…"。</summary>
    public static string CurrentLine(List<LrcLine> lines, double positionSeconds)
    {
        string current = "…";
        foreach ((double time, string text) in lines)
        {
            if (time <= positionSeconds + 0.001)
            {
                current = text.Length == 0 ? "♪" : text;
            }
            else
            {
                break;
            }
        }

        return current;
    }

    /// <summary>
    /// 解析 <c>mm:ss.xx</c> / <c>mm:ss</c> / <c>ss</c>。
    /// </summary>
    private static bool TryParseStamp(string stamp, out double seconds)
    {
        seconds = 0;
        stamp = stamp.Trim();
        // 排除元数据标签（ti/ar/al/by/offset 等）
        if (stamp.Length == 0 || char.IsLetter(stamp[0]) && !char.IsDigit(stamp[0]))
        {
            // offset 标签也是字母开头，但形如 "offset:500" 的场景极少，直接当非时间戳处理
            return false;
        }

        string[] parts = stamp.Split(':');
        try
        {
            switch (parts.Length)
            {
                case 1:
                    seconds = double.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture);
                    return true;
                case 2:
                    seconds = double.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture) * 60
                              + double.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
                    return true;
                case 3: // hh:mm:ss.xx（少见，容忍）
                    seconds = double.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture) * 3600
                              + double.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture) * 60
                              + double.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture);
                    return true;
                default:
                    return false;
            }
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
