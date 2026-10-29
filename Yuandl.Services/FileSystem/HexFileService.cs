using System.Globalization;
using System.IO;
using System.Text;

namespace Yuandl.Services.FileSystem;

/// <summary>
/// 十六进制查看服务（§2.10）：大文件按偏移分块读、字节序列搜索（支持通配）。
/// </summary>
/// <remarks>
/// <para>
/// 🔴 <b>为什么在宿主</b>：WebView2 拿不到文件句柄，整读进内存对 GB 级文件直接 OOM；
/// 这里用 <see cref="FileStream"/> + <c>Seek</c> 只读需要的区间。
/// </para>
/// <para>
/// 🔴 <b>单次读取上限 1 MB</b>（方案要求）：前端虚拟滚动一次只要几百字节，
/// 上限是防滥用；字节以 Base64 过桥（桥接参数只支持字符串）。
/// </para>
/// <para>
/// 🔴 <b>搜索</b>：4 MB 缓冲流式扫描，模式支持 <c>??</c> 通配单字节；
/// 命中上限 500 条即停（返回 <c>truncated=true</c>），超大文件从 <c>fromOffset</c> 续扫。
/// </para>
/// </remarks>
public sealed class HexFileService
{
    /// <summary>单次读取上限（字节）。</summary>
    public const int MaxReadLength = 1024 * 1024;

    /// <summary>搜索缓冲（字节；含跨块重叠的额外余量）。</summary>
    private const int SearchBufferBytes = 4 * 1024 * 1024;

    /// <summary>单次搜索最多报告的命中数。</summary>
    public const int MaxHits = 500;

    /// <summary>
    /// 探测文件：存在性与大小（不读内容）。
    /// </summary>
    public HexFileInfo Probe(string path)
    {
        FileInfo info = new(path);
        if (!info.Exists)
        {
            throw new FileNotFoundException(path);
        }

        return new HexFileInfo(path, info.Length);
    }

    /// <summary>
    /// 按偏移读一段字节（Base64 返回）。
    /// </summary>
    /// <param name="path">文件绝对路径。</param>
    /// <param name="offset">起始偏移（0 起）。</param>
    /// <param name="length">读取长度（≤ 1 MB；越界自动截断）。</param>
    public HexChunk ReadChunk(string path, long offset, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        int readLength = Math.Clamp(length, 1, MaxReadLength);
        using FileStream stream = File.OpenRead(path);
        if (offset >= stream.Length)
        {
            return new HexChunk(offset, string.Empty, 0);
        }

        stream.Seek(offset, SeekOrigin.Begin);
        byte[] buffer = new byte[Math.Min(readLength, (int)Math.Min(int.MaxValue, stream.Length - offset))];
        int read = 0;
        while (read < buffer.Length)
        {
            int chunk = stream.Read(buffer, read, buffer.Length - read);
            if (chunk == 0)
            {
                break;
            }

            read += chunk;
        }

        return new HexChunk(offset, Convert.ToBase64String(buffer, 0, read), read);
    }

    /// <summary>
    /// 搜索字节序列（支持 <c>??</c> 通配），返回命中偏移（升序）。
    /// </summary>
    /// <param name="path">文件绝对路径。</param>
    /// <param name="patternHex">模式串，如 <c>89 50 4E 47</c> 或 <c>50 4B ?? ??</c>；空格可省略。</param>
    /// <param name="fromOffset">起始偏移（续扫用）。</param>
    /// <returns>命中偏移列表；<c>truncated</c> 表示达到上限还有更多。</returns>
    public HexSearchResult Search(string path, string patternHex, long fromOffset)
    {
        byte?[] pattern = ParsePattern(patternHex);
        if (pattern.Length == 0)
        {
            return new HexSearchResult([], false, 0);
        }

        var hits = new List<long>();
        long scanned = 0;
        using FileStream stream = File.OpenRead(path);
        if (fromOffset >= stream.Length)
        {
            return new HexSearchResult([], false, 0);
        }

        stream.Seek(fromOffset, SeekOrigin.Begin);
        byte[] buffer = new byte[SearchBufferBytes + pattern.Length];
        long absoluteBase = fromOffset;
        int carry = 0;

        while (true)
        {
            int want = buffer.Length - carry;
            int read = Fill(stream, buffer, carry, want);
            int available = carry + read;
            if (available == 0)
            {
                break;
            }

            int scanEnd = available - pattern.Length;
            for (int index = 0; index <= scanEnd; index++)
            {
                if (Matches(buffer, index, pattern))
                {
                    hits.Add(absoluteBase + index);
                    if (hits.Count >= MaxHits)
                    {
                        return new HexSearchResult(hits, true, absoluteBase + index - fromOffset);
                    }
                }
            }

            // 保留跨块边界（模式可能横跨两次读取），把尾部 overlap 搬到头部
            int keep = Math.Min(pattern.Length - 1, available);
            if (keep > 0)
            {
                Array.Copy(buffer, available - keep, buffer, 0, keep);
            }

            absoluteBase += available - keep;
            scanned = absoluteBase - fromOffset;
            carry = keep;
            if (read == 0)
            {
                break;
            }
        }

        return new HexSearchResult(hits, false, scanned);
    }

    /// <summary>
    /// 从流里填满缓冲的指定区间（允许多次 Read 拼满；流尾返回不足）。
    /// </summary>
    private static int Fill(FileStream stream, byte[] buffer, int offset, int count)
    {
        int total = 0;
        while (total < count)
        {
            int read = stream.Read(buffer, offset + total, count - total);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }

    /// <summary>
    /// 判断 <c>buffer[index..]</c> 是否匹配模式（null = 通配任意字节）。
    /// </summary>
    private static bool Matches(byte[] buffer, int index, byte?[] pattern)
    {
        for (int position = 0; position < pattern.Length; position++)
        {
            byte? expected = pattern[position];
            if (expected.HasValue && buffer[index + position] != expected.Value)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 解析模式串：<c>50 4B ?? ??</c> / <c>504B????</c>，非法字符直接报错。
    /// </summary>
    private static byte?[] ParsePattern(string patternHex)
    {
        string compact = patternHex.Replace(" ", string.Empty).Replace("\t", string.Empty);
        if (compact.Length % 2 != 0 || compact.Length == 0)
        {
            throw new FormatException("pattern length must be even");
        }

        var pattern = new byte?[compact.Length / 2];
        for (int index = 0; index < pattern.Length; index++)
        {
            string pair = compact.Substring(index * 2, 2);
            if (pair == "??")
            {
                pattern[index] = null;
                continue;
            }

            if (!byte.TryParse(pair, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte value))
            {
                throw new FormatException($"invalid hex pair: {pair}");
            }

            pattern[index] = value;
        }

        return pattern;
    }
}

/// <summary>
/// 文件探测 DTO。
/// </summary>
public sealed record HexFileInfo(string Path, long Size);

/// <summary>
/// 读取分块 DTO（字节以 Base64 表示；空内容表示偏移越界）。
/// </summary>
public sealed record HexChunk(long Offset, string Base64, int Length);

/// <summary>
/// 搜索结果 DTO。
/// </summary>
public sealed record HexSearchResult(List<long> Offsets, bool Truncated, long Scanned);
