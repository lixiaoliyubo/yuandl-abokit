using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;
using Yuandl.DevTools.Services.Config;

namespace Yuandl.DevTools.Services.Music;

/// <summary>
/// 一条云音乐搜索结果（归一化后的契约，字段与前端 <c>MusicCloudSongPayload</c> 一一对应）。
/// </summary>
/// <param name="Id">平台歌曲 Id —— 换直链、取歌词都用它。</param>
/// <param name="Name">歌曲名。</param>
/// <param name="Artist">歌手（多位用 <c>/</c> 连接）。</param>
/// <param name="Album">专辑名。</param>
/// <param name="DurationSeconds">时长（秒）。</param>
/// <param name="PicUrl">封面地址（无封面为空串）。</param>
internal sealed record CloudSong(
    long Id,
    string Name,
    string Artist,
    string Album,
    double DurationSeconds,
    string PicUrl);

/// <summary>云音乐 API 连通性探测结果（设置页「测试连接」）。</summary>
/// <param name="Ok">地址是否可用且协议对得上。</param>
/// <param name="Message">给人看的一句话（成功/失败都填）。</param>
/// <param name="LatencyMs">往返耗时（毫秒）。</param>
/// <param name="SongCount">探测搜索命中的条数（0 也代表接口可用）。</param>
internal sealed record CloudProbe(bool Ok, string Message, int LatencyMs, int SongCount);

/// <summary>
/// 云音乐 API 客户端 —— 对接 NeteaseCloudMusicApi（以及任何同协议的自建 / 镜像服务）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么这件活在宿主</b>：① 播放引擎是 NAudio <c>AudioFileReader</c>，**只吃本地文件**，
/// 拿到直链必须由宿主下载；② 页面跑在 WebView2 的虚拟主机上，直接 <c>fetch</c> 用户自建的
/// API 会被 CORS 拦掉；③ 基地址存在 <c>appsettings.json</c>，页面没有文件系统权限。
/// </para>
/// <para>
/// <b>与旧工程的关系</b>：旧 <c>MusicWindowViewModel.GetSongUrl()</c> 干的就是"调
/// <c>http://119.3.177.255:3000/song/url</c> 换直链"，但它**从来没有调用点**（死代码，
/// 见 <see cref="MusicCloudService"/> 的注释）。这里把那条链路真正接上，
/// 并把写死的地址换成设置页可配置项 <c>Music:CloudApiBaseUrl</c>。
/// </para>
/// <para>
/// 🔴 <b>接口形态按"容忍式解析"写</b>：同一份数据在 <c>/search</c>（旧）与
/// <c>/cloudsearch</c>（新）下字段名不同（<c>artists</c>/<c>ar</c>、<c>album</c>/<c>al</c>、
/// <c>duration</c>/<c>dt</c>），不同版本的 NeteaseCloudMusicApi 之间也不一致。
/// 任何一处取不到都换成**可读错误**，不把 <c>JsonException</c> 抛到界面上。
/// </para>
/// </remarks>
internal sealed class MusicCloudApi : IDisposable
{
    /// <summary>配置根段名（<c>appsettings.json</c> 的 <c>Music</c> 段）。</summary>
    public const string Section = "Music";

    /// <summary>基地址键名（<c>Music:CloudApiBaseUrl</c>）。</summary>
    public const string BaseUrlKey = "CloudApiBaseUrl";

    /// <summary>
    /// 音质档 —— <c>standard</c> = 128kbps mp3。
    /// </summary>
    /// <remarks>
    /// 刻意取最低档：整首下完才开始播（引擎只吃本地文件），
    /// 用 <c>exhigh</c>/<c>lossless</c> 会让每首歌先等几十 MB 的下载。
    /// </remarks>
    private const string DefaultLevel = "standard";

    private readonly HttpClient _http = new()
    {
        Timeout = TimeSpan.FromSeconds(20),
    };

    /// <summary>取生效的 API 基地址（已归一化）；未配置或格式非法返回 <see langword="null"/>。</summary>
    public static string? ResolveBaseUrl() => Normalize(AppSettingsFile.ReadString(Section, BaseUrlKey));

    /// <summary>
    /// 归一化用户填写的地址：补 scheme、去尾部斜杠；非 http/https 返回 <see langword="null"/>。
    /// </summary>
    /// <remarks>
    /// 🔴 用户在设置页很可能只写 <c>127.0.0.1:3000</c>（NeteaseCloudMusicApi 的默认端口）——
    /// 直接拼 URL 会被当成 scheme 是 <c>127.0.0.1</c> 而抛 <c>UriFormatException</c>，故补 <c>http://</c>。
    /// </remarks>
    public static string? Normalize(string? raw)
    {
        string text = raw?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            return null;
        }

        if (!text.Contains("://", StringComparison.Ordinal))
        {
            text = "http://" + text;
        }

        return Uri.TryCreate(text, UriKind.Absolute, out Uri? uri) && uri.Scheme is "http" or "https"
            ? text.TrimEnd('/')
            : null;
    }

    /// <summary>
    /// 按关键字搜索歌曲。
    /// </summary>
    /// <param name="baseUrl">已归一化的 API 基地址。</param>
    /// <param name="keywords">关键字（歌名 / 歌手 / 专辑均可）。</param>
    /// <param name="limit">返回条数（1~100，超出被夹取）。</param>
    /// <exception cref="InvalidOperationException">地址不可达 / 非 JSON / 结构不认识。</exception>
    public async Task<List<CloudSong>> SearchAsync(string baseUrl, string keywords, int limit)
    {
        int take = Math.Clamp(limit, 1, 100);
        string query = $"keywords={Uri.EscapeDataString(keywords)}&limit={take}&type=1";

        string? lastError = null;

        // 旧版服务有 /search，新版推荐 /cloudsearch —— 两条都试，谁先给出可解析结果就用谁
        foreach (string path in new[] { "/search", "/cloudsearch" })
        {
            try
            {
                using JsonDocument doc = await GetJsonAsync($"{baseUrl}{path}?{query}");

                if (ParseSongs(doc) is { } songs)
                {
                    return songs;
                }

                lastError = "云音乐 API 的返回结构不认识（期望 result.songs）";
            }
            catch (InvalidOperationException ex)
            {
                lastError = ex.Message;
            }
        }

        throw new InvalidOperationException(lastError ?? "云音乐搜索失败");
    }

    /// <summary>
    /// 换直链：优先新版 <c>/song/url/v1</c>，再回落到旧版 <c>/song/url</c>。
    /// </summary>
    /// <exception cref="InvalidOperationException">没拿到地址（VIP / 版权受限 / 服务未登录）。</exception>
    public async Task<string> ResolveSongUrlAsync(string baseUrl, long songId)
    {
        string[] candidates =
        [
            $"{baseUrl}/song/url/v1?id={songId}&level={DefaultLevel}",
            $"{baseUrl}/song/url?id={songId}",
        ];

        string? lastError = null;

        foreach (string url in candidates)
        {
            try
            {
                using JsonDocument doc = await GetJsonAsync(url);
                string? direct = ParseFirstUrl(doc);
                if (!string.IsNullOrWhiteSpace(direct))
                {
                    return direct;
                }

                lastError = "该歌曲没有可用的播放地址（可能是 VIP / 版权受限，或 API 未登录）";
            }
            catch (InvalidOperationException ex)
            {
                lastError = ex.Message;
            }
        }

        throw new InvalidOperationException(lastError ?? "获取播放地址失败");
    }

    /// <summary>
    /// 取歌词（LRC 文本），取不到返回 <see langword="null"/>。
    /// </summary>
    /// <remarks>
    /// 🔴 歌词是**增强项**：接口不可用时静默返回 null，绝不让"拿不到歌词"把播放搞失败。
    /// </remarks>
    public async Task<string?> TryResolveLyricAsync(string baseUrl, long songId)
    {
        try
        {
            using JsonDocument doc = await GetJsonAsync($"{baseUrl}/lyric?id={songId}");

            if (doc.RootElement.TryGetProperty("lrc", out JsonElement lrc)
                && lrc.ValueKind == JsonValueKind.Object
                && lrc.TryGetProperty("lyric", out JsonElement text)
                && text.ValueKind == JsonValueKind.String)
            {
                string? value = text.GetString();
                return string.IsNullOrWhiteSpace(value) ? null : value;
            }
        }
        catch (InvalidOperationException)
        {
            // 静默：见 remarks
        }

        return null;
    }

    /// <summary>
    /// 连通性探测（设置页「测试连接」）—— 用一次真实搜索验证"地址可达 + 协议对得上"。
    /// </summary>
    /// <param name="baseUrlOverride">设置页里**尚未保存**的地址；为空则用已保存的配置。</param>
    public async Task<CloudProbe> ProbeAsync(string? baseUrlOverride)
    {
        string? baseUrl = Normalize(baseUrlOverride) ?? ResolveBaseUrl();
        if (baseUrl is null)
        {
            return new CloudProbe(false, "请先填写合法地址，如 http://127.0.0.1:3000", 0, 0);
        }

        Stopwatch watch = Stopwatch.StartNew();
        try
        {
            List<CloudSong> songs = await SearchAsync(baseUrl, "test", 1);
            watch.Stop();
            int ms = (int)watch.ElapsedMilliseconds;

            return songs.Count > 0
                ? new CloudProbe(true, $"连接成功（{ms} ms）", ms, songs.Count)
                : new CloudProbe(true, $"连接成功（{ms} ms），但搜索没返回结果 —— 接口可用，可能是服务未登录", ms, 0);
        }
        catch (InvalidOperationException ex)
        {
            watch.Stop();
            return new CloudProbe(false, ex.Message, (int)watch.ElapsedMilliseconds, 0);
        }
    }

    public void Dispose() => _http.Dispose();

    /// <summary>
    /// 解析搜索结果的 <c>result.songs</c>。
    /// </summary>
    /// <returns>
    /// 结构不认识时返回 <see langword="null"/>（交由调用方试下一个端点）；
    /// 结构认识但确实没命中时返回**空表**（这是正常结果，不该再试别的端点）。
    /// </returns>
    private static List<CloudSong>? ParseSongs(JsonDocument doc)
    {
        if (!doc.RootElement.TryGetProperty("result", out JsonElement result)
            || result.ValueKind != JsonValueKind.Object
            || !result.TryGetProperty("songs", out JsonElement songs)
            || songs.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        List<CloudSong> list = [];

        foreach (JsonElement song in songs.EnumerateArray())
        {
            if (song.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            long id = ReadLong(song, "id");
            if (id <= 0)
            {
                continue;
            }

            list.Add(new CloudSong(
                id,
                ReadString(song, "name") ?? "(无标题)",
                ReadArtists(song),
                ReadAlbumName(song),
                ReadDurationSeconds(song),
                ReadAlbumPic(song)));
        }

        return list;
    }

    /// <summary>歌手：新版 <c>artists[].name</c>，旧版 <c>ar[].name</c>，两处都试；取不到给 <c>未知歌手</c>。</summary>
    private static string ReadArtists(JsonElement song)
    {
        foreach (string key in new[] { "artists", "ar" })
        {
            if (!song.TryGetProperty(key, out JsonElement array) || array.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            List<string> names = [];
            foreach (JsonElement artist in array.EnumerateArray())
            {
                if (ReadString(artist, "name") is { Length: > 0 } name)
                {
                    names.Add(name);
                }
            }

            if (names.Count > 0)
            {
                return string.Join(" / ", names);
            }
        }

        return "未知歌手";
    }

    /// <summary>专辑名：<c>album.name</c> / <c>al.name</c>。</summary>
    private static string ReadAlbumName(JsonElement song)
    {
        foreach (string key in new[] { "album", "al" })
        {
            if (song.TryGetProperty(key, out JsonElement album)
                && album.ValueKind == JsonValueKind.Object
                && ReadString(album, "name") is { Length: > 0 } name)
            {
                return name;
            }
        }

        return string.Empty;
    }

    /// <summary>封面：<c>album.picUrl</c> / <c>al.picUrl</c>。</summary>
    private static string ReadAlbumPic(JsonElement song)
    {
        foreach (string key in new[] { "album", "al" })
        {
            if (song.TryGetProperty(key, out JsonElement album)
                && album.ValueKind == JsonValueKind.Object
                && ReadString(album, "picUrl") is { Length: > 0 } pic)
            {
                return pic;
            }
        }

        return string.Empty;
    }

    /// <summary>时长：<c>duration</c> / <c>dt</c>（毫秒）→ 秒。</summary>
    private static double ReadDurationSeconds(JsonElement song)
    {
        foreach (string key in new[] { "duration", "dt" })
        {
            if (song.TryGetProperty(key, out JsonElement value))
            {
                if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double ms))
                {
                    return ms > 0 ? ms / 1000d : 0;
                }

                if (value.ValueKind == JsonValueKind.String && double.TryParse(value.GetString(), out double parsed))
                {
                    return parsed > 0 ? parsed / 1000d : 0;
                }
            }
        }

        return 0;
    }

    /// <summary>取 <c>data[].url</c>（第一个非空项）。</summary>
    private static string? ParseFirstUrl(JsonDocument doc)
    {
        if (!doc.RootElement.TryGetProperty("data", out JsonElement data) || data.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (JsonElement item in data.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object
                && item.TryGetProperty("url", out JsonElement url)
                && url.ValueKind == JsonValueKind.String)
            {
                return url.GetString();
            }
        }

        return null;
    }

    private static string? ReadString(JsonElement element, string property)
        => element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static long ReadLong(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out JsonElement value))
        {
            return 0;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetInt64(out long number) => number,
            JsonValueKind.String when long.TryParse(value.GetString(), out long parsed) => parsed,
            _ => 0,
        };
    }

    /// <summary>GET 一个 JSON 端点，把所有网络/解析故障换成可读错误。</summary>
    private async Task<JsonDocument> GetJsonAsync(string url)
    {
        HttpResponseMessage response;
        try
        {
            response = await _http.GetAsync(url);
        }
        catch (HttpRequestException ex)
        {
            throw new InvalidOperationException($"无法连接云音乐 API（{ex.Message}）");
        }
        catch (TaskCanceledException)
        {
            throw new InvalidOperationException("云音乐 API 请求超时");
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    $"云音乐 API 返回 HTTP {(int)response.StatusCode}（{url}）");
            }

            string text = await response.Content.ReadAsStringAsync();
            try
            {
                return JsonDocument.Parse(text);
            }
            catch (JsonException)
            {
                throw new InvalidOperationException("云音乐 API 返回的不是 JSON —— 接口地址可能填错了（应指向 NeteaseCloudMusicApi 服务）");
            }
        }
    }
}
