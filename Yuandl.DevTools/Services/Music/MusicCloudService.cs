using System.IO;
using System.Net.Http;

namespace Yuandl.DevTools.Services.Music;

/// <summary>
/// 音频地址下载器 —— 把用户给的 http/https 音频直链落成本地文件。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么要有它</b>：播放引擎（NAudio <c>AudioFileReader</c>）只吃**本地文件**，
/// 浏览器的 <c>&lt;audio&gt;</c> 又拿不到跨域字节流，所以"贴一个音频地址就能听"这条需求
/// 必须先下载成本地文件（<c>cache/songs</c>，与旧 <c>GetSongUrl()</c> 同目录同思路）。
/// </para>
/// <para>
/// <b>与旧实现的关系</b>：旧工程的云音乐链路是"调 NeteaseCloudMusicApi 拿直链再下载"
/// （`http://119.3.177.255:3000/song/url`，且 <c>GetSongUrl()</c> 从来没有调用点 = 死代码）。
/// 经用户澄清，云音乐的实际期望是**直接添加音频地址**（如 <c>http://host/song.mp3</c>），
/// 故这里只保留"下载"这一件事，不再依赖任何第三方音乐接口。
/// </para>
/// </remarks>
internal sealed class MusicCloudService : IDisposable
{
    private readonly HttpClient _http = new()
    {
        Timeout = TimeSpan.FromMinutes(5), // 直链可能是几十 MB 的完整曲目，30s 不够
    };

    /// <summary>下载缓存目录（与旧 GetSongUrl 的 cache/songs 同名同位）。</summary>
    public static string CacheDirectory => Path.Combine(AppContext.BaseDirectory, "cache", "songs");

    /// <summary>
    /// 下载音频到缓存目录，返回本地路径；响应为空返回 null。
    /// </summary>
    /// <param name="songUrl">http/https 音频直链。</param>
    /// <param name="fileKey">文件名主体（用歌曲 Id，避免重名与路径注入）。</param>
    public async Task<string?> DownloadAsync(string songUrl, int fileKey)
    {
        byte[] bytes = await _http.GetByteArrayAsync(songUrl);
        if (bytes.Length == 0)
        {
            return null;
        }

        Directory.CreateDirectory(CacheDirectory);
        string path = Path.Combine(CacheDirectory, $"{fileKey}{GuessExtension(songUrl)}");
        await File.WriteAllBytesAsync(path, bytes);
        return path;
    }

    public void Dispose() => _http.Dispose();

    /// <summary>从 URL 猜扩展名（取不到就按 mp3；<c>AudioFileReader</c> 按内容嗅探，不挑扩展名）。</summary>
    private static string GuessExtension(string url)
    {
        string clean = url.Split('?')[0].Split('#')[0];
        string ext = Path.GetExtension(clean);
        return ext.Length is > 1 and <= 5 ? ext : ".mp3";
    }
}
