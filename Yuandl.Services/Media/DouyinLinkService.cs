// 【模块】Yuandl.Services/Media/DouyinLinkService.cs
// 【前端入口】经宿主桥接 NativeBridge.Video 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Yuandl.Services.Media;

/// <summary>
/// 抖音分享链接解析 —— 读官方分享页的服务端渲染数据，不依赖 yt-dlp 与本机浏览器 cookie。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么单独实现</b>：yt-dlp 的抖音提取器直连 <c>aweme/v1/web/aweme/detail</c>，
/// 缺签名参数（<c>a_bogus</c>）时固定 403，随后抛 "Fresh cookies (not necessarily logged in)
/// are needed"；而浏览器 cookie 在新版 Chrome 上受 App-Bound 加密、Edge 上数据库被占用，
/// 抽取成功率很低。改为请求 <c>iesdouyin.com</c> 的公开分享页，读页面内嵌的
/// <c>_ROUTER_DATA</c>（SSR 数据），只补一个公开的 <c>ttwid</c> 访客标识即可拿到播放地址。
/// </para>
/// <para>
/// <b>合规边界</b>：与 yt-dlp 口径一致 —— 只读元数据与直链，不下载、不上传，
/// 不破解私有加密接口（分享页 HTML 是公开资源，无签名算法、无硬编码密钥）。
/// </para>
/// <para>
/// <b>无水印</b>：页面给的是 <c>playwm</c>（带水印）地址，把路径里的 <c>playwm</c>
/// 换成 <c>play</c> 即得无水印源；两者同一 CDN，实测均 200。
/// </para>
/// </remarks>
public static class DouyinLinkService
{
    /// <summary>
    /// 分享页要求的移动端 UA —— 桌面 UA 会被重定向到 www.douyin.com 的 JS 反爬壳页。
    /// </summary>
    private const string MobileUserAgent =
        "Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) "
        + "Version/17.0 Mobile/15E148 Safari/604.1";

    /// <summary>
    /// 单页请求超时（毫秒）—— 分享页正常 1s 内返回，超时视为网络异常。
    /// </summary>
    private const int RequestTimeoutMs = 20_000;

    /// <summary>
    /// 短链最多跟随跳转层数（v.douyin.com → iesdouyin → www.douyin.com 实测 2 跳）。
    /// </summary>
    private const int MaxRedirectHops = 6;

    /// <summary>
    /// 作品 ID 提取（<c>/video/</c>、<c>/note/</c>、<c>/share/video/</c> 三种路径）。
    /// </summary>
    private static readonly Regex AwemeIdPattern =
        new(@"(?:/video/|/note/|/share/video/)(\d{8,})", RegexOptions.Compiled);

    /// <summary>
    /// 兜底提取：链接里任意 15 位以上纯数字段（部分分享参数把 ID 放在 query 里）。
    /// </summary>
    private static readonly Regex LongDigitPattern = new(@"\d{15,}", RegexOptions.Compiled);

    /// <summary>
    /// 共享 HTTP 客户端（自动解压 + 移动端 UA，超时按请求单独控制）。
    /// </summary>
    private static readonly HttpClient Http = CreateClient();

    /// <summary>
    /// <c>ttwid</c> 访客标识缓存 —— 一年有效期，进程内复用；失效时由 403/空列表触发刷新。
    /// </summary>
    private static string? ttwidCache;

    /// <summary>
    /// <c>ttwid</c> 过期时间（提前一天失效，避免边界失败）。
    /// </summary>
    private static DateTimeOffset ttwidExpire = DateTimeOffset.MinValue;

    /// <summary>
    /// 刷新 <c>ttwid</c> 的串行锁 —— 并发解析时只发一次注册请求。
    /// </summary>
    private static readonly SemaphoreSlim TtwidLock = new(1, 1);

    /// <summary>
    /// 判断链接是否属于抖音系（短链 / 主站 / 分享站）。
    /// </summary>
    /// <param name="url">用户输入的链接。</param>
    /// <returns>命中抖音域名时为 <see langword="true"/>。</returns>
    public static bool IsDouyinUrl(string url)
    {
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out Uri? uri))
        {
            return false;
        }

        string host = uri.Host.ToLowerInvariant();
        return IsHostOrSubdomain(host, "douyin.com") || IsHostOrSubdomain(host, "iesdouyin.com");
    }

    /// <summary>
    /// 判断主机名是否等于目标域或它的子域（<c>notdouyin.com</c> 这类近似域名不算）。
    /// </summary>
    /// <param name="host">小写主机名。</param>
    /// <param name="domain">目标域名（如 <c>douyin.com</c>）。</param>
    /// <returns>相等或为其子域时为 <see langword="true"/>。</returns>
    private static bool IsHostOrSubdomain(string host, string domain) =>
        host.Equals(domain, StringComparison.Ordinal)
        || host.EndsWith("." + domain, StringComparison.Ordinal);

    /// <summary>
    /// 解析一条抖音链接的全部可用直链。
    /// </summary>
    /// <param name="url">作品链接（短链、分享链接或主站链接均可）。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>与 yt-dlp 同构的解析结果（<see cref="VideoLinkInfo"/>）。</returns>
    /// <exception cref="InvalidOperationException">链接不含作品 ID、页面结构变化或网络失败。</exception>
    public static async Task<VideoLinkInfo> ParseAsync(string url, CancellationToken token)
    {
        long start = Environment.TickCount64;
        string awemeId = await ResolveAwemeIdAsync(url, token).ConfigureAwait(false);

        // ttwid 失效或首次为 null：正常一次成功；失败时刷新一次再试
        for (int attempt = 0; attempt < 2; attempt++)
        {
            string ttwid = await GetTtwidAsync(forceRefresh: attempt > 0, token).ConfigureAwait(false);
            string html = await FetchSharePageAsync(awemeId, ttwid, token).ConfigureAwait(false);
            string routerJson = ExtractRouterData(html);
            VideoLinkInfo? info = TryBuildResult(routerJson, url, awemeId, start);
            if (info is not null)
            {
                return info;
            }

            // 空 item_list 多为 ttwid 已失效（页面退回无数据的壳），刷新后重试
            if (attempt == 0)
            {
                continue;
            }
        }

        throw new InvalidOperationException(
            "抖音分享页没有返回作品数据：可能是作品已删除/设为私密，或平台调整了页面结构");
    }

    /// <summary>
    /// 把链接解析为作品 ID（短链按 302 逐跳跟随，直到 URL 里出现 ID）。
    /// </summary>
    /// <param name="url">原始链接。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>纯数字作品 ID。</returns>
    /// <exception cref="InvalidOperationException">跳转链里始终没有作品 ID。</exception>
    private static async Task<string> ResolveAwemeIdAsync(string url, CancellationToken token)
    {
        string current = url.Trim();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeoutCts.CancelAfter(RequestTimeoutMs);

        for (int hop = 0; hop < MaxRedirectHops; hop++)
        {
            if (TryExtractAwemeId(current, out string id))
            {
                return id;
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            request.Headers.TryAddWithoutValidation("User-Agent", MobileUserAgent);
            using HttpResponseMessage response = await Http
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                .ConfigureAwait(false);

            Uri? location = response.Headers.Location;
            if (location is null)
            {
                break;
            }

            current = location.IsAbsoluteUri ? location.ToString() : new Uri(new Uri(current), location).ToString();
        }

        throw new InvalidOperationException($"未能从链接中识别抖音作品 ID（链接：{url}）");
    }

    /// <summary>
    /// 从链接文本里提取作品 ID（路径优先，其次任意长数字段）。
    /// </summary>
    /// <param name="url">候选链接。</param>
    /// <param name="awemeId">提取到的作品 ID；失败为空串。</param>
    /// <returns>提取成功时为 <see langword="true"/>。</returns>
    private static bool TryExtractAwemeId(string url, out string awemeId)
    {
        Match pathMatch = AwemeIdPattern.Match(url);
        if (pathMatch.Success)
        {
            awemeId = pathMatch.Groups[1].Value;
            return true;
        }

        Match digitMatch = LongDigitPattern.Match(url);
        if (digitMatch.Success)
        {
            awemeId = digitMatch.Value;
            return true;
        }

        awemeId = string.Empty;
        return false;
    }

    /// <summary>
    /// 取 <c>ttwid</c> 访客标识（公开注册接口，一年有效，进程内缓存）。
    /// </summary>
    /// <param name="forceRefresh">是否强制重新注册（缓存疑似失效时用）。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns><c>ttwid</c> 的值。</returns>
    /// <exception cref="InvalidOperationException">注册接口没有返回 <c>ttwid</c>。</exception>
    private static async Task<string> GetTtwidAsync(bool forceRefresh, CancellationToken token)
    {
        if (!forceRefresh && ttwidCache is { Length: > 0 } cached && DateTimeOffset.UtcNow < ttwidExpire)
        {
            return cached;
        }

        await TtwidLock.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (!forceRefresh && ttwidCache is { Length: > 0 } again && DateTimeOffset.UtcNow < ttwidExpire)
            {
                return again;
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, "https://ttwid.bytedance.com/ttwid/union/register/");
            request.Headers.TryAddWithoutValidation("User-Agent", MobileUserAgent);
            request.Content = new StringContent(
                """{"region":"cn","aid":1768,"needFid":false,"service":"www.ixigua.com","migrate_info":{"ticket":"","source":"node"},"cbUrlProtocol":"https","union":true}""",
                Encoding.UTF8,
                "application/json");

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeoutCts.CancelAfter(RequestTimeoutMs);
            using HttpResponseMessage response = await Http
                .SendAsync(request, timeoutCts.Token)
                .ConfigureAwait(false);

            if (response.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? cookies))
            {
                foreach (string cookie in cookies)
                {
                    int at = cookie.IndexOf("ttwid=", StringComparison.OrdinalIgnoreCase);
                    if (at < 0)
                    {
                        continue;
                    }

                    string value = cookie[(at + "ttwid=".Length)..];
                    int semi = value.IndexOf(';');
                    if (semi >= 0)
                    {
                        value = value[..semi];
                    }

                    if (value.Length > 0)
                    {
                        ttwidCache = value;
                        ttwidExpire = DateTimeOffset.UtcNow.AddDays(364);
                        return value;
                    }
                }
            }

            throw new InvalidOperationException("访客标识注册失败（ttwid 接口未返回 Cookie），抖音解析暂不可用");
        }
        finally
        {
            TtwidLock.Release();
        }
    }

    /// <summary>
    /// 拉取分享页 HTML（带 <c>ttwid</c> 与移动端 UA）。
    /// </summary>
    /// <param name="awemeId">作品 ID。</param>
    /// <param name="ttwid">访客标识。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>页面 HTML 全文。</returns>
    /// <exception cref="InvalidOperationException">HTTP 状态非 2xx。</exception>
    private static async Task<string> FetchSharePageAsync(string awemeId, string ttwid, CancellationToken token)
    {
        string pageUrl = $"https://www.iesdouyin.com/share/video/{awemeId}/?region=CN&from_ssr=1";
        using var request = new HttpRequestMessage(HttpMethod.Get, pageUrl);
        request.Headers.TryAddWithoutValidation("User-Agent", MobileUserAgent);
        request.Headers.TryAddWithoutValidation("Referer", "https://www.douyin.com/");
        request.Headers.TryAddWithoutValidation("Cookie", $"ttwid={ttwid}");

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeoutCts.CancelAfter(RequestTimeoutMs);
        using HttpResponseMessage response = await Http
            .SendAsync(request, timeoutCts.Token)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"抖音分享页请求失败：HTTP {(int)response.StatusCode}");
        }

        return await response.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
    }

    /// <summary>
    /// 从 HTML 里抠出 <c>_ROUTER_DATA</c> 的 JSON 字面量（按花括号配对，字符串内的括号跳过）。
    /// </summary>
    /// <param name="html">分享页 HTML。</param>
    /// <returns>JSON 文本。</returns>
    /// <exception cref="InvalidOperationException">页面里找不到该变量（结构已变或被反爬拦截）。</exception>
    private static string ExtractRouterData(string html)
    {
        int marker = html.IndexOf("_ROUTER_DATA", StringComparison.Ordinal);
        if (marker < 0)
        {
            throw new InvalidOperationException("抖音分享页结构已变化（未找到 _ROUTER_DATA）");
        }

        int start = html.IndexOf('{', marker);
        if (start < 0)
        {
            throw new InvalidOperationException("抖音分享页结构已变化（_ROUTER_DATA 后没有 JSON）");
        }

        int depth = 0;
        bool inString = false;
        bool escaped = false;
        for (int i = start; i < html.Length; i++)
        {
            char c = html[i];
            if (inString)
            {
                if (escaped)
                {
                    escaped = false;
                }
                else if (c == '\\')
                {
                    escaped = true;
                }
                else if (c == '"')
                {
                    inString = false;
                }

                continue;
            }

            switch (c)
            {
                case '"':
                    inString = true;
                    break;
                case '{':
                    depth++;
                    break;
                case '}':
                    depth--;
                    if (depth == 0)
                    {
                        return html[start..(i + 1)];
                    }

                    break;
            }
        }

        throw new InvalidOperationException("抖音分享页结构已变化（JSON 没有闭合）");
    }

    /// <summary>
    /// 把 SSR JSON 投影为解析结果；没有作品数据时返回 <see langword="null"/>。
    /// </summary>
    /// <param name="routerJson"><c>_ROUTER_DATA</c> 的 JSON 文本。</param>
    /// <param name="requestedUrl">用户原始链接（回显用）。</param>
    /// <param name="awemeId">作品 ID。</param>
    /// <param name="startTick">解析起始时刻（<see cref="Environment.TickCount64"/>）。</param>
    /// <returns>解析结果；数据缺失时为 <see langword="null"/>。</returns>
    private static VideoLinkInfo? TryBuildResult(string routerJson, string requestedUrl, string awemeId, long startTick)
    {
        using JsonDocument doc = JsonDocument.Parse(routerJson);
        if (!doc.RootElement.TryGetProperty("loaderData", out JsonElement loader) || loader.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        JsonElement item = default;
        bool found = false;
        foreach (JsonProperty page in loader.EnumerateObject())
        {
            if (page.Value.ValueKind != JsonValueKind.Object
                || !page.Value.TryGetProperty("videoInfoRes", out JsonElement res)
                || !res.TryGetProperty("item_list", out JsonElement list)
                || list.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (JsonElement candidate in list.EnumerateArray())
            {
                item = candidate;
                found = true;
                break;
            }

            if (found)
            {
                break;
            }
        }

        if (!found || !item.TryGetProperty("video", out JsonElement video))
        {
            return null;
        }

        string title = GetString(item, "desc") ?? $"抖音作品 {awemeId}";
        string uploader = item.TryGetProperty("author", out JsonElement author) ? GetString(author, "nickname") ?? string.Empty : string.Empty;
        double? durationSeconds = GetDouble(video, "duration") is double ms ? ms / 1000d : null;
        string cover = FirstUrl(video, "cover", 0);

        List<VideoLinkFormat> formats = BuildFormats(video);
        if (formats.Count == 0)
        {
            return null;
        }

        return new VideoLinkInfo(
            requestedUrl,
            $"https://www.douyin.com/video/{awemeId}",
            title,
            uploader,
            durationSeconds,
            cover,
            "douyin",
            IsLive: false,
            formats,
            Environment.TickCount64 - startTick);
    }

    /// <summary>
    /// 汇总全部可用清晰度：<c>bit_rate[]</c> 优先（多档码率），并补一条默认播放地址。
    /// </summary>
    /// <param name="video">作品 JSON 里的 <c>video</c> 节点。</param>
    /// <returns>按清晰度降序排列的格式列表（可能为空）。</returns>
    private static List<VideoLinkFormat> BuildFormats(JsonElement video)
    {
        var formats = new List<VideoLinkFormat>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        if (video.TryGetProperty("bit_rate", out JsonElement rates) && rates.ValueKind == JsonValueKind.Array)
        {
            int index = 0;
            foreach (JsonElement rate in rates.EnumerateArray())
            {
                string url = FirstUrl(rate, "play_addr", 0);
                if (url.Length == 0 || !seen.Add(url))
                {
                    index++;
                    continue;
                }

                double? bitrate = GetDouble(rate, "bit_rate");
                formats.Add(new VideoLinkFormat(
                    FormatId: $"dy-{index}",
                    Ext: "mp4",
                    Url: ToNoWatermark(url),
                    Width: rate.TryGetProperty("play_addr", out JsonElement addr) ? (int?)GetDouble(addr, "width") : null,
                    Height: rate.TryGetProperty("play_addr", out JsonElement addr2) ? (int?)GetDouble(addr2, "height") : null,
                    Fps: null,
                    Vcodec: GetString(rate, "gear_name")?.Contains("hevc", StringComparison.OrdinalIgnoreCase) == true ? "hevc" : "h264",
                    Acodec: "aac",
                    Filesize: rate.TryGetProperty("play_addr", out JsonElement addr3) ? (long?)GetDouble(addr3, "data_size") : null,
                    FilesizeApprox: null,
                    Tbr: bitrate is double b ? b / 1000d : null,
                    FormatNote: GetString(rate, "gear_name") ?? $"档位 {index + 1}",
                    Protocol: "https"));
                index++;
            }
        }

        string defaultUrl = FirstUrl(video, "play_addr", 0);
        if (defaultUrl.Length > 0 && seen.Add(defaultUrl))
        {
            formats.Add(new VideoLinkFormat(
                FormatId: "default",
                Ext: "mp4",
                Url: ToNoWatermark(defaultUrl),
                Width: (int?)GetDouble(video, "width"),
                Height: (int?)GetDouble(video, "height"),
                Fps: null,
                Vcodec: "h264",
                Acodec: "aac",
                Filesize: null,
                FilesizeApprox: null,
                Tbr: null,
                FormatNote: "默认（无水印）",
                Protocol: "https"));
        }

        formats.Sort((x, y) =>
        {
            int byHeight = (y.Height ?? 0).CompareTo(x.Height ?? 0);
            return byHeight != 0 ? byHeight : (y.Tbr ?? 0).CompareTo(x.Tbr ?? 0);
        });
        return formats;
    }

    /// <summary>
    /// 取嵌套对象里 <c>url_list</c> 的第 N 条；缺失返回空串。
    /// </summary>
    /// <param name="parent">父节点。</param>
    /// <param name="childName">子对象名（如 <c>play_addr</c>）。</param>
    /// <param name="index">下标。</param>
    /// <returns>URL 文本；缺失为空串。</returns>
    private static string FirstUrl(JsonElement parent, string childName, int index)
    {
        if (!parent.TryGetProperty(childName, out JsonElement child)
            || !child.TryGetProperty("url_list", out JsonElement list)
            || list.ValueKind != JsonValueKind.Array
            || list.GetArrayLength() <= index)
        {
            return string.Empty;
        }

        JsonElement entry = list[index];
        return entry.ValueKind == JsonValueKind.String ? entry.GetString() ?? string.Empty : string.Empty;
    }

    /// <summary>
    /// 带水印地址转无水印（<c>playwm</c> → <c>play</c>），其余原样返回。
    /// </summary>
    /// <param name="url">页面给出的播放地址。</param>
    /// <returns>无水印播放地址。</returns>
    private static string ToNoWatermark(string url) =>
        url.Contains("/playwm/", StringComparison.Ordinal) ? url.Replace("/playwm/", "/play/", StringComparison.Ordinal) : url;

    /// <summary>
    /// 安全取字符串属性。
    /// </summary>
    /// <param name="element">源节点。</param>
    /// <param name="name">属性名。</param>
    /// <returns>字符串值；缺失或类型不符为 <see langword="null"/>。</returns>
    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    /// <summary>
    /// 安全取数字属性（数字或数字字符串都接受）。
    /// </summary>
    /// <param name="element">源节点。</param>
    /// <param name="name">属性名。</param>
    /// <returns>数值；缺失或无法解析为 <see langword="null"/>。</returns>
    private static double? GetDouble(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetDouble(out double number) => number,
            JsonValueKind.String when double.TryParse(value.GetString(), out double parsed) => parsed,
            _ => null,
        };
    }

    /// <summary>
    /// 构造共享 HTTP 客户端（移动端 UA、自动解压、连接复用）。
    /// </summary>
    /// <returns>进程级共享的 <see cref="HttpClient"/>。</returns>
    private static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate,
            AllowAutoRedirect = false,
            UseCookies = false,
        };
        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromMilliseconds(RequestTimeoutMs),
        };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", MobileUserAgent);
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "zh-CN,zh;q=0.9");
        return client;
    }
}
