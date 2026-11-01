// 【模块】Yuandl.Services.Desktop/Music/LyricSource.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
using System.IO;
using System.Net.Http;
using System.Text;

namespace Yuandl.Services.Desktop.Music;

/// <summary>
/// 歌词来源聚合 —— 同名歌词文件（A）+ 音频内嵌标签（C）。
/// </summary>
/// <remarks>
/// <para>
/// 🔴 优先级口径：<b>同名 .lrc 文件 &gt; 内嵌标签</b>。理由：.lrc 几乎总是带时间戳的
/// 同步歌词（桌面歌词可用），而内嵌 USLT/LYRICS 常是不带时间戳的纯文本。
/// </para>
/// <para>
/// 🔴 <b>失败约定</b>：所有方法**安静失败**（返回 <see langword="null"/>）——
/// 歌词是增强，任何来源读不到都不能打断导入/播放主流程。
/// </para>
/// </remarks>
internal static class LyricSource
{
    static LyricSource()
    {
        // 歌词文件在野外的编码一半是 GBK 一半是 UTF-8；.NET 8 默认不带 936，需注册 CodePages
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    /// <summary>
    /// 找同名歌词文件（旧 foobar/PotPlayer 惯例）：<c>song.mp3</c> → <c>song.lrc</c>，退而 <c>song.txt</c>。
    /// </summary>
    /// <param name="audioPath">音频文件绝对路径。</param>
    /// <returns>同名 <c>.lrc</c> 或 <c>.txt</c> 的绝对路径；都不存在或取目录失败时返回 <see langword="null"/>。</returns>
    public static string? FindSiblingFile(string audioPath)
    {
        try
        {
            string? dir = Path.GetDirectoryName(audioPath);
            if (string.IsNullOrEmpty(dir))
            {
                return null;
            }

            string stem = Path.GetFileNameWithoutExtension(audioPath);
            foreach (string ext in new[] { ".lrc", ".txt" })
            {
                string candidate = Path.Combine(dir, stem + ext);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 读歌词文本：BOM 优先 → UTF-8 严格校验 → GBK 兜底。
    /// </summary>
    /// <param name="path">歌词文件绝对路径。</param>
    /// <returns>解码后的歌词文本；文件为空、不存在或读取失败时返回 <see langword="null"/>（不抛异常）。</returns>
    public static string? ReadFileSafely(string path)
    {
        try
        {
            byte[] bytes = File.ReadAllBytes(path);
            return bytes.Length == 0 ? null : DecodeBytes(bytes);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 歌词字节流解码：BOM 显式声明优先 → UTF-8 严格校验 → GBK 兜底。
    /// </summary>
    /// <param name="bytes">歌词文件原始字节（可能含 BOM）。</param>
    /// <returns>解码后的文本；字节数组为空时返回 <see langword="null"/>。</returns>
    public static string? DecodeBytes(byte[] bytes)
    {
        if (bytes.Length == 0)
        {
            return null;
        }

        // BOM 显式声明优先
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return new UTF8Encoding(false).GetString(bytes, 3, bytes.Length - 3);
        }

        if (bytes.Length >= 2 && ((bytes[0] == 0xFF && bytes[1] == 0xFE) || (bytes[0] == 0xFE && bytes[1] == 0xFF)))
        {
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }

        // 无 BOM：先按 UTF-8 严格解码（GBK 字节序列几乎必然非法），失败再退 GBK
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(936).GetString(bytes);
        }
    }

    /// <summary>
    /// 从用户提供的歌词地址拉取文本（用户 2026-10-11 需求：「添加歌曲地址」对话框的歌词地址输入框）。
    /// </summary>
    /// <remarks>
    /// 与自动来源（同名文件/内嵌/在线接口）不同，这是<b>用户显式指定</b>的 —— 失败要如实报错
    /// （调用方转为 <c>lyricWarning</c> 回显），不能安静吞掉。
    /// </remarks>
    /// <param name="url">歌词地址，必须是绝对的 http/https URL。</param>
    /// <param name="timeoutSeconds">HTTP 超时（秒），默认 10。</param>
    /// <returns>解码后的歌词文本（非空）。</returns>
    /// <exception cref="HostMessageException">URL 非法 / 响应非 2xx / 内容为空时抛出，消息为词条 key。</exception>
    public static async Task<string> FetchFromUrlAsync(string url, int timeoutSeconds = 10)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || uri.Scheme is not ("http" or "https"))
        {
            throw new HostMessageException("pages.music.lyricErr.badUrl");
        }

        using HttpClient http = new() { Timeout = TimeSpan.FromSeconds(timeoutSeconds) };
        using HttpResponseMessage response = await http.GetAsync(uri);
        if (!response.IsSuccessStatusCode)
        {
            throw HostMessageException.With(
                "pages.music.lyricErr.httpStatus", "status", (int)response.StatusCode,
                $"HTTP {(int)response.StatusCode} {url}");
        }

        byte[] bytes = await response.Content.ReadAsByteArrayAsync();
        return DecodeBytes(bytes) ?? throw new HostMessageException("pages.music.lyricErr.empty");
    }

    /// <summary>
    /// 读音频内嵌歌词：ID3v2 USLT（mp3）/ Vorbis Comment LYRICS（flac/ogg）/ ©lyr（m4a）
    /// —— TagLibSharp 把三者统一映射到 <see cref="TagLib.Tag.Lyrics"/>。
    /// </summary>
    /// <param name="audioPath">音频文件绝对路径。</param>
    /// <returns>内嵌歌词原文；无该标签、格式不支持或文件损坏时返回 <see langword="null"/>。</returns>
    public static string? ReadEmbedded(string audioPath)
    {
        try
        {
            using TagLib.File file = TagLib.File.Create(audioPath);
            string? lyrics = file.Tag?.Lyrics;
            return string.IsNullOrWhiteSpace(lyrics) ? null : lyrics;
        }
        catch
        {
            // 不支持的格式 / 损坏文件 —— 歌词增强不背这个锅
            return null;
        }
    }

    /// <summary>
    /// 导入/添加时的聚合入口：同名文件优先，内嵌兜底。
    /// </summary>
    /// <param name="audioPath">音频文件绝对路径。</param>
    /// <returns>歌词原文；两个来源都没有（或同名文件为空）时返回 <see langword="null"/>。</returns>
    public static string? CollectFor(string audioPath)
    {
        string? sibling = FindSiblingFile(audioPath);
        if (sibling is not null)
        {
            string? text = ReadFileSafely(sibling);
            if (!string.IsNullOrWhiteSpace(text))
            {
                return text;
            }
        }

        return ReadEmbedded(audioPath);
    }
}
