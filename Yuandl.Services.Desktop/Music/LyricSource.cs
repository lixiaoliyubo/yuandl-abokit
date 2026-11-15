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
    /// 把歌词写回音频同目录同名的 <c>.lrc</c>（<c>song.mp3</c> → <c>song.lrc</c>）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>为什么回写文件</b>：用户 2026-11-15 要求「保存歌词要落到歌曲旁边、名字一致」——
    /// 这样本应用、以及 foobar / PotPlayer 等第三方播放器都能直接读到这份歌词，
    /// 换库、清 JSON 清单也不丢。
    /// </para>
    /// <para>
    /// 🔴 <b>编码口径</b>：目标文件已存在且判定为本地编码（GBK 等）时按 GBK 写回，
    /// 不改坏用户原有生态（老播放器照旧能读）；其余一律 UTF-8 带 BOM（Windows 播放器最通用，
    /// 且 <see cref="DecodeBytes"/> 认 BOM）。
    /// </para>
    /// <para>
    /// 🔴 <b>写入方式</b>：临时文件 → 覆盖替换，避免写到一半失败把原歌词截断。
    /// 空串表示清空歌词：写空文件而不是删文件（不擅自删除用户数据）。
    /// </para>
    /// </remarks>
    /// <param name="audioPath">音频文件绝对路径（歌词落在它的目录里）。</param>
    /// <param name="lyric">LRC 全文；可空（按空串处理）。</param>
    /// <returns>写入的 <c>.lrc</c> 绝对路径；目录不可用或写入失败时返回 <see langword="null"/>（不抛异常）。</returns>
    public static string? SaveSiblingFile(string audioPath, string? lyric)
    {
        string text = lyric ?? string.Empty;
        string? temp = null;
        try
        {
            string? dir = Path.GetDirectoryName(audioPath);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                return null;
            }

            string target = Path.Combine(dir, Path.GetFileNameWithoutExtension(audioPath) + ".lrc");
            temp = Path.Combine(dir, Path.GetFileNameWithoutExtension(audioPath) + ".lrc.writing");

            // 清空歌词时写**真正的空文件**（带 BOM 的 3 字节文件会让"没有歌词"的判断多一层歧义）
            File.WriteAllBytes(temp, text.Length == 0 ? [] : EncodeForWrite(target, text));
            File.Move(temp, target, overwrite: true);
            return target;
        }
        catch
        {
            // 只读盘 / UAC 保护目录 / 文件被独占 —— 歌词已入库，写文件失败不该打断保存
            if (temp is not null)
            {
                try
                {
                    File.Delete(temp);
                }
                catch
                {
                    // 连临时文件都删不掉：留给下一次覆盖，不抛
                }
            }

            return null;
        }
    }

    /// <summary>
    /// 决定写回歌词文件的编码：原文件非 UTF-8（GBK 生态）时沿用本地代码页，否则 UTF-8 带 BOM。
    /// </summary>
    /// <param name="target">目标 <c>.lrc</c> 路径。</param>
    /// <param name="text">歌词全文。</param>
    /// <returns>待写入的字节（含 BOM 判定结果）。</returns>
    private static byte[] EncodeForWrite(string target, string text)
    {
        byte[] utf8 = EncodeUtf8WithBom(text);
        if (!File.Exists(target))
        {
            return utf8;
        }

        byte[] existing;
        try
        {
            existing = File.ReadAllBytes(target);
        }
        catch
        {
            return utf8;
        }

        // 原本就是 UTF-8（含 BOM）→ 继续 UTF-8；判定不了的极端情况也按 UTF-8 走
        if (existing.Length == 0 || LooksLikeUtf8(existing))
        {
            return utf8;
        }

        try
        {
            // 严格编码：歌词里有 GBK 表示不了的字（生僻字/emoji）就抛，退回 UTF-8 免得写成 '?'
            Encoding gbk = Encoding.GetEncoding(936, EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback);
            return gbk.GetBytes(text);
        }
        catch (EncoderFallbackException)
        {
            return utf8;
        }
    }

    /// <summary>
    /// 按 UTF-8 + BOM 编码文本。
    /// </summary>
    /// <remarks>
    /// 🔴 <c>UTF8Encoding.GetBytes</c> **不输出前导 BOM**（BOM 只在 <c>GetPreamble</c> 里），
    /// 想让文件带 BOM 必须自己拼 —— 否则 Windows 侧老播放器/记事本按本地码页猜编码会乱码。
    /// </remarks>
    /// <param name="text">歌词全文。</param>
    /// <returns>带 BOM 的 UTF-8 字节流。</returns>
    private static byte[] EncodeUtf8WithBom(string text)
    {
        byte[] body = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text);
        ReadOnlySpan<byte> preamble = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true).GetPreamble();
        byte[] result = new byte[preamble.Length + body.Length];
        preamble.CopyTo(result);
        body.CopyTo(result, preamble.Length);
        return result;
    }

    /// <summary>
    /// 判断字节流能否按 UTF-8 解出来（用于决定写回编码；UTF-16 BOM 视为「非 UTF-8」）。
    /// </summary>
    /// <param name="bytes">待判定的字节流（非空）。</param>
    /// <returns>是 UTF-8 文本返回 <see langword="true"/>。</returns>
    private static bool LooksLikeUtf8(byte[] bytes)
    {
        if (bytes.Length >= 2 && ((bytes[0] == 0xFF && bytes[1] == 0xFE) || (bytes[0] == 0xFE && bytes[1] == 0xFF)))
        {
            return false;
        }

        try
        {
            _ = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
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
