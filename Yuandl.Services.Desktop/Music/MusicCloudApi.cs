// 【模块】Yuandl.Services.Desktop/Music/MusicCloudApi.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;
using Yuandl.Services.Config;

namespace Yuandl.Services.Desktop.Music;

/// <summary>
/// 一条云音乐搜索结果（归一化后的契约，字段与前端 <c>MusicCloudSongPayload</c> 一一对应）。
/// </summary>
/// <remarks>
/// 🔴 这个接口**不给歌曲 Id、不给时长**：播放直链（<see cref="Mp3Url"/>）与歌词
/// （<see cref="Lyric"/>）都在搜索结果里一次给全。因此前端点播时是把
/// <b>直链本身</b>交给宿主下载，而不是像 NeteaseCloudMusicApi 那样回传 Id 让宿主再换一次。
/// </remarks>
/// <param name="Title">歌名。</param>
/// <param name="Artist">歌手。</param>
/// <param name="Album">专辑名（可能为空串）。</param>
/// <param name="CoverUrl">封面地址（可能为空串）。</param>
/// <param name="Mp3Url">音频直链；为空表示该条结果不可播。</param>
/// <param name="Lyric">LRC 歌词全文（可能为空串）。</param>
/// <param name="PageUrl">来源页地址（歌曲详情页，非音频；目前只作记录）。</param>
internal sealed record CloudSong(
    string Title,
    string Artist,
    string Album,
    string CoverUrl,
    string Mp3Url,
    string Lyric,
    string PageUrl)
{
    /// <summary>
    /// 有没有直链 —— 没有的话界面要把「播放」按钮禁用掉，而不是点了才报错。
    /// </summary>
    public bool Playable => !string.IsNullOrWhiteSpace(Mp3Url);
}

/// <summary>
/// 一页搜索结果。
/// </summary>
/// <param name="Songs">本页歌曲。</param>
/// <param name="Page">本页页码（服务端回显，可能与请求值不同）。</param>
/// <param name="TotalPages">总页数（**导航范围以它为准**：越界页服务端会回空列表并把 totalPages 置 1）。</param>
/// <param name="PerPage">每页条数（服务端固定 10，不可配）。</param>
/// <param name="Count">本页实际条数。</param>
internal sealed record CloudSearchPage(
    IReadOnlyList<CloudSong> Songs,
    int Page,
    int TotalPages,
    int PerPage,
    int Count);

/// <summary>
/// 云音乐 API 连通性探测结果（设置页「测试连接」）。
/// </summary>
/// <param name="Ok">地址是否可用且协议对得上。</param>
/// <param name="LatencyMs">往返耗时（毫秒）。</param>
/// <param name="SongCount">探测搜索命中的条数（0 也代表接口可用）。</param>
/// <param name="MessageKey">失败原因的**前端词条键**（成功时为空 —— 界面用 <c>cloud.okResult</c> 自渲染）。</param>
/// <param name="MessageParams">词条占位符参数。</param>
internal sealed record CloudProbe(
    bool Ok,
    int LatencyMs,
    int SongCount,
    string? MessageKey = null,
    Dictionary<string, string>? MessageParams = null);

/// <summary>
/// 云音乐搜索客户端 —— 对接用户自建的搜索服务（基地址如 <c>http://localhost:5050</c>）。
/// </summary>
/// <remarks>
/// <para>
/// <b>接口形态（实测确定，不是猜的）</b>：
/// <code>
/// GET {base}/api/search?keyword={关键字}&amp;page={页码}
/// → { keyword, page, totalPages, perPage, count, songs: [
///       { title, artist, album, coverUrl, mp3Url, quarkUrl, songUrl, lrcText } ] }
/// </code>
/// </para>
/// <para>
/// 🔴 <b>只传 <c>keyword</c> 与 <c>page</c></b>：<c>page</c> 是**必传**的，漏了服务端回
/// <c>400</c> + 空 body。其余参数（<c>perPage</c> / <c>limit</c> / <c>pageSize</c> / <c>type</c>）
/// 实测被服务端**直接忽略**（不影响返回），但既然改不了每页条数（固定 10），也就不传了。
/// </para>
/// <para>
/// 🔴 <b>错误也走 body</b>：关键字为空时是 <c>400</c> + <c>{"error":"keyword 不能为空"}</c>，
/// 所以非 2xx 时不能只看状态码，要把 body 里的 <c>error</c> 提出来当消息（见 <c>GetJsonAsync</c>）。
/// </para>
/// <para>
/// 🔴 <b>越界页会把 <c>totalPages</c> 压成 1</b>并回 <c>songs: []</c>（不是 4xx）。
/// 翻页 UI 因此不能只靠 <c>totalPages</c> 判边界，否则"下一页"点出去就回不来了
/// （页码 99999 / 总页数 1，prev 只会一路减到 99998）。前端做法见 <c>MusicView.onCloudSearch</c>。
/// </para>
/// <para>
/// <b>为什么这件活在宿主</b>：① 播放引擎是 NAudio <c>AudioFileReader</c>，**只吃本地文件**，
/// 拿到直链必须由宿主下载；② 页面跑在 WebView2 的虚拟主机上，直接 <c>fetch</c> 用户自建的
/// API 会被 CORS 拦掉；③ 基地址存在 <c>appsettings.json</c>，页面没有文件系统权限。
/// </para>
/// <para>
/// <b>基地址</b>：设置页可配置项 <c>Music:CloudApiBaseUrl</c>。
/// </para>
/// </remarks>
internal sealed class MusicCloudApi : IDisposable
{
    /// <summary>
    /// 配置根段名（<c>appsettings.json</c> 的 <c>Music</c> 段）。
    /// </summary>
    public const string Section = "Music";

    /// <summary>
    /// 基地址键名（<c>Music:CloudApiBaseUrl</c>）。
    /// </summary>
    public const string BaseUrlKey = "CloudApiBaseUrl";

    /// <summary>
    /// 搜索路径（服务端固定）。
    /// </summary>
    private const string SearchPath = "/api/search";

    /// <summary>
    /// 探测连通性时用的关键字 —— 实测有结果，能顺带验出"接口对不对"。
    /// </summary>
    private const string ProbeKeyword = "test";

    private readonly HttpClient _http = new()
    {
        // 🔴 45s 是刻意压在前端的 60s 之下的：服务端要跨网抓第三方站点的结果，实测
        // 一个热关键字（"周杰伦"）要 ~10s，冷关键字更久。若把宿主超时定得比前端还长，
        // 前端会先抛一个笼统的 timeout，而宿主那句更具体的错误（"云音乐接口请求超时"）永远没机会显示。
        Timeout = TimeSpan.FromSeconds(45),
    };

    /// <summary>
    /// 取生效的 API 基地址（已归一化）；未配置或格式非法返回 <see langword="null"/>。
    /// </summary>
    /// <returns>形如 <c>http://localhost:5050</c> 的根地址（无尾部斜杠）；未配置或非 http/https 时为 <see langword="null"/>。</returns>
    public static string? ResolveBaseUrl() => Normalize(AppSettingsFile.ReadString(Section, BaseUrlKey));

    /// <summary>
    /// 归一化用户填写的地址：补 scheme、去尾部斜杠；非 http/https 返回 <see langword="null"/>。
    /// </summary>
    /// <remarks>
    /// 🔴 用户在设置页很可能只写 <c>localhost:5050</c>（省掉 scheme 是最自然的写法）——
    /// 直接拼 URL 会被当成 scheme 是 <c>localhost</c> 而抛 <c>UriFormatException</c>，故补 <c>http://</c>。
    /// <para>
    /// 🔴 也很可能把**整条搜索地址**粘进来（<c>http://localhost:5050/api/search?keyword=x&amp;page=1</c>）——
    /// 那样再拼一次 <c>/api/search</c> 必然 404。这里把结尾的 <c>/api/search…</c> 削掉，
    /// 只当"填法不对"处理成根地址，而不是让用户对着 404 猜。
    /// </para>
    /// </remarks>
    /// <param name="raw">用户填写的原始地址，可省略 scheme、可带尾部斜杠。</param>
    /// <returns>归一后的根地址（<c>scheme://host[:port]</c>）；空串、无法解析或非 http/https 时返回 <see langword="null"/>。</returns>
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

        if (!Uri.TryCreate(text, UriKind.Absolute, out Uri? uri) || uri.Scheme is not ("http" or "https"))
        {
            return null;
        }

        // 只保留 scheme://host[:port]，路径留给 SearchPath 自己拼
        string trimmed = text.TrimEnd('/');
        int cut = trimmed.IndexOf(SearchPath + "?", StringComparison.OrdinalIgnoreCase);
        if (cut < 0)
        {
            cut = trimmed.IndexOf(SearchPath, StringComparison.OrdinalIgnoreCase);
        }

        return cut > 0 ? trimmed[..cut] : trimmed;
    }

    /// <summary>
    /// 按关键字搜索（分页）。
    /// </summary>
    /// <param name="baseUrl">已归一化的 API 基地址。</param>
    /// <param name="keywords">关键字（歌名 / 歌手 / 专辑均可）。</param>
    /// <param name="page">页码，从 1 起（服务端要求必传）。</param>
    /// <returns>该页解析结果：歌曲列表、当前页、总页数、每页条数与总数（<c>totalPages</c> 至少为 1）。</returns>
    /// <exception cref="InvalidOperationException">地址不可达 / 非 JSON / 结构不认识。</exception>
    public async Task<CloudSearchPage> SearchAsync(string baseUrl, string keywords, int page)
    {
        int requested = Math.Max(1, page);
        string query = $"{SearchPath}?keyword={Uri.EscapeDataString(keywords)}&page={requested}";

        using JsonDocument doc = await GetJsonAsync(baseUrl + query);
        return ParsePage(doc, requested, baseUrl + query);
    }

    /// <summary>
    /// 连通性探测（设置页「测试连接」）—— 用一次真实搜索验证"地址可达 + 协议对得上"。
    /// </summary>
    /// <param name="baseUrlOverride">设置页里**尚未保存**的地址；为空则用已保存的配置。</param>
    /// <remarks>
    /// 🔴 传了 override 但格式不合法（如 <c>ftp://…</c>）时**不能回落到已保存的配置**：
    /// 那样「测试连接」会对一个非法地址报"连通"（实际测的是旧地址），是彻头彻尾的误导。
    /// 只有"压根没传 override"才该读配置。
    /// </remarks>
    /// <returns>探测结果：是否连通、耗时（毫秒，未连通为 0）、命中条数；失败时带词条键与参数。</returns>
    public async Task<CloudProbe> ProbeAsync(string? baseUrlOverride)
    {
        bool hasOverride = !string.IsNullOrWhiteSpace(baseUrlOverride);
        string? baseUrl = hasOverride ? Normalize(baseUrlOverride) : ResolveBaseUrl();

        if (baseUrl is null)
        {
            return new CloudProbe(
                false,
                0,
                0,
                hasOverride
                    ? "pages.settings.cloud.err.badUrl"
                    : "pages.settings.cloud.err.emptyUrl");
        }

        Stopwatch watch = Stopwatch.StartNew();
        try
        {
            CloudSearchPage page = await SearchAsync(baseUrl, ProbeKeyword, 1);
            watch.Stop();
            int ms = (int)watch.ElapsedMilliseconds;

            // 成功时界面用 cloud.okResult 自渲染（含耗时 / 命中数），宿主不再拼句子
            return new CloudProbe(true, ms, page.Songs.Count);
        }
        catch (HostMessageException ex)
        {
            watch.Stop();
            return new CloudProbe(false, (int)watch.ElapsedMilliseconds, 0, ex.MessageKey, ex.MessageParams);
        }
    }

    public void Dispose() => _http.Dispose();

    /// <summary>
    /// 解析一页搜索结果。
    /// </summary>
    /// <param name="doc">服务端返回的 JSON 文档（调用方负责释放）。</param>
    /// <param name="requestedPage">请求的页码，用于字段缺失时兜底。</param>
    /// <param name="url">本次请求的完整 URL，仅用于错误信息定位。</param>
    /// <returns>解析结果：歌曲列表与分页字段；无歌名的行被丢弃，<c>totalPages</c>、<c>perPage</c>、<c>count</c> 缺省时分别取请求页码与列表条数。</returns>
    /// <exception cref="InvalidOperationException">结构不认识（顶层没有 <c>songs</c> 数组）或服务端回了空响应。</exception>
    private static CloudSearchPage ParsePage(JsonDocument doc, int requestedPage, string url)
    {
        JsonElement root = doc.RootElement;

        if (!root.TryGetProperty("songs", out JsonElement songs))
        {
            throw HostMessageException.With(
                "pages.music.cloudErr.shape", "url", url,
                $"Response has no top-level songs array: {url}");
        }

        // 正常契约下 songs 恒为数组；真回成 null / 别的类型说明结构变了，
        // 报"解析不了"比静默当成空列表好（否则界面会显示"没有结果"，把接口故障伪装成搜索无果）
        if (songs.ValueKind != JsonValueKind.Array)
        {
            throw new HostMessageException(
                "pages.music.cloudErr.songs",
                new Dictionary<string, string>
                {
                    ["kind"] = songs.ValueKind.ToString(),
                    ["url"] = url,
                },
                $"songs is {songs.ValueKind}, expected array: {url}");
        }

        List<CloudSong> list = [];

        foreach (JsonElement song in songs.EnumerateArray())
        {
            if (song.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            // 没歌名的行没有展示与去重价值，直接丢（不是错误）
            if (ReadString(song, "title") is not { Length: > 0 } title)
            {
                continue;
            }

            list.Add(new CloudSong(
                title,
                // 歌手缺省为空串 —— 界面按词条渲染「未知歌手」，宿主不写界面文案
                ReadString(song, "artist") ?? string.Empty,
                ReadString(song, "album") ?? string.Empty,
                ReadString(song, "coverUrl") ?? string.Empty,
                ReadString(song, "mp3Url") ?? string.Empty,
                ReadString(song, "lrcText") ?? string.Empty,
                ReadString(song, "songUrl") ?? string.Empty));
        }

        // totalPages 可能是 0（服务端对越界页会把总数压成 1，但别赌），至少给 1 页免得界面显示"第 1 / 0 页"
        int totalPages = Math.Max(1, ReadInt(root, "totalPages", requestedPage));
        int page = ReadInt(root, "page", requestedPage);

        return new CloudSearchPage(
            list,
            page,
            totalPages,
            ReadInt(root, "perPage", list.Count),
            ReadInt(root, "count", list.Count));
    }

    /// <summary>
    /// 读一个字符串字段。
    /// </summary>
    /// <param name="element">待读取的 JSON 对象。</param>
    /// <param name="property">字段名（区分大小写，与服务端一致）。</param>
    /// <returns>字段的字符串值；字段缺失或值不是字符串时返回 <see langword="null"/>。</returns>
    private static string? ReadString(JsonElement element, string property)
        => element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    /// <summary>
    /// 读一个整数字段（同时接受数字与数字字符串两种写法）。
    /// </summary>
    /// <param name="element">待读取的 JSON 对象。</param>
    /// <param name="property">字段名（区分大小写，与服务端一致）。</param>
    /// <param name="fallback">字段缺失或无法转成 32 位整数时使用的默认值。</param>
    /// <returns>解析出的整数；缺失/格式不符时返回 <paramref name="fallback"/>。</returns>
    private static int ReadInt(JsonElement element, string property, int fallback)
    {
        if (!element.TryGetProperty(property, out JsonElement value))
        {
            return fallback;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetInt32(out int number) => number,
            JsonValueKind.String when int.TryParse(value.GetString(), out int parsed) => parsed,
            _ => fallback,
        };
    }

    /// <summary>
    /// GET 一个 JSON 端点，把所有网络/解析故障换成可读错误。
    /// </summary>
    /// <param name="url">完整请求地址（含查询串）。</param>
    /// <returns>解析好的 JSON 文档，调用方负责释放。</returns>
    private async Task<JsonDocument> GetJsonAsync(string url)
    {
        HttpResponseMessage response;
        try
        {
            response = await _http.GetAsync(url);
        }
        catch (HttpRequestException ex)
        {
            throw HostMessageException.With(
                "pages.music.cloudErr.connect", "detail", ex.Message, ex.ToString());
        }
        catch (TaskCanceledException)
        {
            throw new HostMessageException("pages.music.cloudErr.timeout");
        }

        using (response)
        {
            string text = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                // 🔴 服务端的报错**在 body 里**（如 400 + `{"error":"keyword 不能为空"}`），
                // 只看状态码会把最有用的一句话丢掉。
                string? reason = TryReadError(text);
                if (reason is not null)
                {
                    // 服务端原文属外部数据，按 {detail} 透出
                    throw HostMessageException.With(
                        "pages.music.cloudErr.server", "detail", reason,
                        $"HTTP {(int)response.StatusCode} {url}: {reason}");
                }

                throw new HostMessageException(
                    "pages.music.cloudErr.httpStatus",
                    new Dictionary<string, string>
                    {
                        ["status"] = ((int)response.StatusCode).ToString(),
                        ["url"] = url,
                    },
                    text);
            }

            // 漏传 page 时服务端回 400 + 空 body；真出现空 200 时也给同一句提示
            if (string.IsNullOrWhiteSpace(text))
            {
                throw HostMessageException.With(
                    "pages.music.cloudErr.empty", "url", url, url);
            }

            try
            {
                return JsonDocument.Parse(text);
            }
            catch (JsonException)
            {
                throw HostMessageException.With(
                    "pages.music.cloudErr.notJson", "url", url, url);
            }
        }
    }

    /// <summary>
    /// 从错误 body 里挖出 <c>error</c> / <c>message</c> / <c>msg</c> 字段（找不到返回 <see langword="null"/>）。
    /// </summary>
    /// <param name="text">响应 body 原文（可能不是 JSON）。</param>
    /// <returns>首个非空的错误文案；body 为空、非 JSON 或三个字段都没有时返回 <see langword="null"/>。</returns>
    private static string? TryReadError(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            foreach (string key in (string[])["error", "message", "msg"])
            {
                if (ReadString(doc.RootElement, key) is { Length: > 0 } value)
                {
                    return value;
                }
            }
        }
        catch (JsonException)
        {
            // 非 JSON 的错误 body（HTML 错误页等）—— 截一段当提示，总比只有状态码强
            string flat = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
            return flat.Length switch
            {
                0 => null,
                > 120 => flat[..120] + "…",
                _ => flat,
            };
        }

        return null;
    }
}
