// 【模块】src/Yuandl.Services.Desktop/Music/LrcParser.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
namespace Yuandl.Services.Desktop.Music;

/// <summary>
/// 一行歌词：<c>[mm:ss.xx]文本</c> 解析结果，<see cref="TimeSeconds"/> 升序使用。
/// </summary>
internal readonly record struct LrcLine(double TimeSeconds, string Text);

/// <summary>
/// LRC 歌词解析。
/// </summary>
/// <remarks>
/// <para>
/// 最小实现：只解析 <c>[分:秒.厘秒]</c> 时间戳行，
/// 解析不出时间戳的整段文本按"静态歌词"处理（永远显示全文）。
/// </para>
/// <para>
/// 歌词来源：<c>Music_Info.Lyric</c>（nvarchar(2000)，云音乐入库时由歌词接口灌入，
/// 本地导入的文件没有歌词就是空 —— 显示"暂无歌词"）。
/// </para>
/// </remarks>
internal static class LrcParser
{
    /// <summary>
    /// 解析 LRC 文本；<see cref="IsTimestamped"/> 为 false 时 <see cref="Lines"/> 为空。
    /// </summary>
    /// <param name="IsTimestamped">原文是否含可识别的时间戳（含则为 true）。</param>
    /// <param name="Lines">按时间升序排列的歌词行；无时间戳时为空列表。</param>
    public readonly record struct Result(bool IsTimestamped, List<LrcLine> Lines);

    /// <summary>
    /// 解析 LRC 文本为歌词行集合。
    /// </summary>
    /// <param name="lyric">LRC 原文；为 <c>null</c>/空白时视为无歌词。</param>
    /// <returns>解析结果：<c>IsTimestamped</c> 为 <c>false</c> 表示没有可用时间戳、界面应把原文整段当作静态歌词。</returns>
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

    /// <summary>
    /// 取播放位置应显示的歌词行；无命中（前奏）返回"…"。
    /// </summary>
    /// <param name="lines">已按时间升序排好的歌词行（<see cref="Parse"/> 的输出）。</param>
    /// <param name="positionSeconds">当前播放位置（秒），允许小数。</param>
    /// <returns>当前行文本：空行显示 <c>♪</c>；尚未到第一句时返回 <c>…</c>。</returns>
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
    /// <param name="stamp">方括号内的文本（不含 <c>[</c> <c>]</c>），如 <c>01:23.45</c>。</param>
    /// <param name="seconds">输出：换算后的秒数（含毫秒精度）；失败时为 <c>0</c>。</param>
    /// <returns>是合法时间戳时返回 <c>true</c>；元数据标签（ti/ar/al/by 等）或数字无法解析时返回 <c>false</c>。</returns>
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
