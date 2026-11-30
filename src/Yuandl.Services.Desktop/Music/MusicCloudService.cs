// 【模块】src/Yuandl.Services.Desktop/Music/MusicCloudService.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
using System.IO;
using System.Net.Http;

namespace Yuandl.Services.Desktop.Music;

/// <summary>
/// 音频地址下载器 —— 把用户给的 http/https 音频直链落成本地文件。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么要有它</b>：播放引擎（NAudio <c>AudioFileReader</c>）只吃**本地文件**，
/// 浏览器的 <c>&lt;audio&gt;</c> 又拿不到跨域字节流，所以"贴一个音频地址就能听"这条需求
/// 必须先下载成本地文件（<c>cache/songs</c>）。
/// </para>
/// <para>
/// <b>职责边界</b>：只做"下载"这一件事，不依赖任何第三方音乐接口；
/// 云音乐的实际用法是**直接添加音频地址**（如 <c>http://host/song.mp3</c>）。
/// </para>
/// </remarks>
internal sealed class MusicCloudService : IDisposable
{
    private readonly HttpClient _http = new()
    {
        Timeout = TimeSpan.FromMinutes(5), // 直链可能是几十 MB 的完整曲目，30s 不够
    };

    /// <summary>
    /// 下载缓存目录（<c>cache/songs</c>）。
    /// </summary>
    public static string CacheDirectory => Path.Combine(AppContext.BaseDirectory, "cache", "songs");

    /// <summary>
    /// 下载音频到缓存目录，返回本地路径；响应为空返回 null。
    /// </summary>
    /// <param name="songUrl">http/https 音频直链。</param>
    /// <param name="fileKey">文件名主体（用歌曲 Id，避免重名与路径注入）。</param>
    /// <returns>落盘后的本地绝对路径；响应体为空时返回 <see langword="null"/>。</returns>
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

    /// <summary>
    /// 下载封面图到 <c>cache/covers</c>。
    /// </summary>
    /// <remarks>
    /// 与音频下载共用同一个 <see cref="HttpClient"/>，但单独限 15 秒 ——
    /// 一张封面几十 KB，卡住十几秒就该放弃，不能让它把整首歌的下载拖死。
    /// </remarks>
    /// <param name="coverUrl">封面 http/https 地址（空串直接返回 <see langword="null"/>）。</param>
    /// <param name="fileKey">缓存稳定键（不含扩展名）。</param>
    /// <returns>落盘后的封面绝对路径；地址非法 / 请求失败 / 响应为空时返回 <see langword="null"/>。</returns>
    public async Task<string?> DownloadCoverAsync(string coverUrl, string fileKey)
    {
        if (string.IsNullOrWhiteSpace(coverUrl))
        {
            return null;
        }

        try
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(15));
            byte[] bytes = await _http.GetByteArrayAsync(coverUrl, timeout.Token);
            return MusicCoverStore.Save(fileKey, bytes);
        }
        catch (Exception)
        {
            // 封面拿不到不影响播放/入库（界面用占位图）
            return null;
        }
    }

    /// <summary>
    /// 从 URL 猜扩展名（取不到就按 mp3；<c>AudioFileReader</c> 按内容嗅探，不挑扩展名）。
    /// </summary>
    /// <param name="url">音频直链，可带查询串或 <c>#</c> 片段。</param>
    /// <returns>含点扩展名（如 <c>.flac</c>）；无扩展名或长度不在 2~5 字符内时返回 <c>.mp3</c>。</returns>
    private static string GuessExtension(string url)
    {
        string clean = url.Split('?')[0].Split('#')[0];
        string ext = Path.GetExtension(clean);
        return ext.Length is > 1 and <= 5 ? ext : ".mp3";
    }
}
