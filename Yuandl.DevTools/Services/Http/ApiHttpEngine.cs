using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Yuandl.DevTools.Bridge;
using Yuandl.DevTools.Web;

namespace Yuandl.DevTools.Services.Http;

/// <summary>
/// API 客户端的 HTTP/1.1·HTTP/2 传输引擎 —— REST / GraphQL / SOAP 共用。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么请求必须在宿主发起</b>（两条硬理由，缺一不可）：
/// <list type="number">
///   <item><b>CORS</b>：页面源是 <c>https://app.yuandl/</c>（WebView2 虚拟主机映射），
///         前端 <c>fetch</c> 任意第三方接口会被同源策略拦死，而绝大多数被测接口
///         不会为本地工具回 CORS 头；</item>
///   <item><b>进程级能力</b>：代理（含 SOCKS）、关闭证书校验、挂客户端证书、
///         读原始响应字节、拿精确 TTFB —— 这些浏览器网络栈一概不暴露。</item>
/// </list>
/// </para>
/// <para>
/// <b>三个关键行为</b>：
/// <list type="number">
///   <item>按「会影响连接栈的选项」对 <see cref="HttpClient"/> 做指纹缓存；
///         超时**不**进指纹 —— 用 <see cref="CancellationTokenSource"/> 逐请求控制，
///         否则每改一次超时就废掉一个连接池。</item>
///   <item>Raw 模式请求体以 <see cref="ApiRequestBodyDto.Text"/> 为准。</item>
///   <item><c>AllowAutoRedirect = false</c>，自己跟跳，于是能回出完整链与逐跳方法改写
///         —— 这也是「Timeline」面板能画出过程的前提。</item>
/// </list>
/// </para>
/// <para>
/// <b>线程</b>：宿主对象方法由 WebView2 在线程池上调用，本引擎全程异步、不碰 UI。
/// </para>
/// </remarks>
internal sealed class ApiHttpEngine
{
    /// <summary>
    /// 进程内共享实例（连接池必须跨请求复用才有意义）。
    /// </summary>
    public static ApiHttpEngine Shared { get; } = new();

    /// <summary>
    /// 二进制正文超过此长度就不再尝试按文本解码，直接回 Base64。
    /// </summary>
    private const int MaxTextBytes = 8 * 1024 * 1024;

    /// <summary>
    /// 二进制请求体力保不炸内存的上限。
    /// </summary>
    private const long MaxUploadBytes = 256L * 1024 * 1024;

    /// <summary>
    /// 连接栈指纹 → 已建客户端。
    /// </summary>
    /// <remarks>
    /// <b>为什么按指纹缓存而非「一个全局客户端 + 逐请求改 handler」</b>：代理 / SSL 策略
    /// 是挂在 <see cref="SocketsHttpHandler"/> 上的，改不了；而每次新建 handler 又会
    /// 丢掉连接池。指纹把两者的交集取住：只有在用户真的改了
    /// 网络配置时才换池子。条目数上限 <see cref="MaxClients"/>，超出只告警不淘汰
    /// —— 淘汰意味着 Dispose 一个可能正在被在飞请求使用的池子。
    /// </remarks>
    private readonly Dictionary<string, HttpClient> _clients = new(StringComparer.Ordinal);
    private const int MaxClients = 32;

    private readonly object _gate = new();

    private static readonly bool CodePagesReady = RegisterCodePages();

    private ApiHttpEngine()
    {
    }

    /// <summary>
    /// 注册代码页编码提供程序（GBK / GB2312 / Big5 …）。
    /// </summary>
    /// <remarks>
    /// 🔴 .NET Core 起非 Unicode 编码被移出核心，不注册就 <c>GetEncoding("gbk")</c> 直接抛。
    /// 这在测国内接口时是高频路径（大量服务端仍回 <c>charset=GBK</c>），故启动即注册。
    /// 副作用：全局可用编码表变大 —— 批量替换页的「更改编码」下拉会因此多出条目，
    /// 属**严格增强**，已登记。
    /// </remarks>
    private static bool RegisterCodePages()
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return true;
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write($"[HTTP] 注册代码页编码提供程序失败：{ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// 发一次请求。**不抛异常**：网络层失败也走 <see cref="ApiHttpResult.Ok"/> = false 的正常返回。
    /// </summary>
    /// <param name="request">
    /// 请求包。
    /// </param>
    /// <param name="token">
    /// 取消令牌（前端「停止」按钮）。
    /// </param>
    public async Task<ApiHttpResult> SendAsync(ApiSendRequest request, CancellationToken token)
    {
        Stopwatch total = Stopwatch.StartNew();

        if (string.IsNullOrWhiteSpace(request.Url) || !Uri.TryCreate(request.Url.Trim(), UriKind.Absolute, out Uri? uri))
        {
            return FailureWithKey("InvalidUrl", "pages.apiClientResponse.err.invalidUrl",
                new { url = request.Url }, total);
        }

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            return FailureWithKey("InvalidUrl", "pages.apiClientResponse.err.schemeUnsupported",
                new { scheme = uri.Scheme }, total);
        }

        ApiEngineOptionsDto options = request.Options ?? new ApiEngineOptionsDto();

        Func<HttpContent?>? bodyFactory;
        try
        {
            bodyFactory = BuildBodyFactory(request);
        }
        catch (HostMessageException ex)
        {
            return FailureWithKey("FileMissing", ex.MessageKey, ex.MessageParams, total);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return FailureWithKey("FileMissing", "pages.apiClientResponse.err.fileMissing",
                new { detail = ex.Message }, total);
        }

        HttpClient client;
        try
        {
            client = ResolveClient(options);
        }
        catch (Exception ex)
        {
            return FailureWithKey("BadOptions", "pages.apiClientResponse.err.badOptions",
                new { detail = ex.Message }, total);
        }

        using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        cts.CancelAfter(options.TimeoutMs > 0 ? options.TimeoutMs : Timeout.Infinite);

        var redirects = new List<string>();
        List<ApiCookieDto> responseCookies = [];
        List<string> setCookieRaw = [];
        List<ApiHeaderPairDto> responseHeaders = [];
        List<ApiHeaderPairDto> requestHeaders = [];
        string method = NormalizeMethod(request);
        Uri current = uri;
        bool carryBody = true;

        try
        {
            for (int hop = 0; ; hop++)
            {
                using HttpRequestMessage message = BuildMessage(current, method, request, bodyFactory, carryBody);

                long beforeHeaders = total.ElapsedMilliseconds;
                using HttpResponseMessage response = await client
                    .SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cts.Token)
                    .ConfigureAwait(false);
                int ttfb = (int)(total.ElapsedMilliseconds - beforeHeaders);

                // 发送后再取一次头：HttpClient 会在发送前补 Host / Accept-Encoding / Content-Length 等
                requestHeaders = SnapshotHeaders(message, request.Headers);

                int status = (int)response.StatusCode;
                responseHeaders = SnapshotResponseHeaders(response);
                setCookieRaw = response.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? raw)
                    ? [.. raw]
                    : [];
                foreach (string value in setCookieRaw)
                {
                    ApiCookieDto? parsed = TryParseSetCookie(value, current);
                    if (parsed is not null) responseCookies.Add(parsed);
                }

                if (!options.FollowRedirects || !IsRedirect(status) ||
                    response.Headers.Location is null || hop >= options.MaxRedirects)
                {
                    byte[] body = options.HeadOnly
                        ? []
                        : await ReadBodyAsync(response, cts.Token).ConfigureAwait(false);
                    total.Stop();

                    (string? text, string? base64, bool isBinary) = DecodeBody(body, response);
                    (string? contentType, string? charset) = SplitContentType(response);

                    return new ApiHttpResult
                    {
                        Ok = true,
                        StatusCode = status,
                        StatusText = response.ReasonPhrase,
                        HttpVersion = response.Version.ToString(),
                        Method = method,
                        FinalUrl = current.ToString(),
                        TtfbMs = ttfb,
                        TotalMs = (int)total.ElapsedMilliseconds,
                        SizeBytes = body.LongLength,
                        ContentLengthHeader = response.Content.Headers.ContentLength?.ToString(CultureInfo.InvariantCulture),
                        ContentType = contentType,
                        Charset = charset,
                        Headers = responseHeaders,
                        RequestHeaders = requestHeaders,
                        Cookies = responseCookies,
                        SetCookieRaw = setCookieRaw,
                        Redirects = redirects,
                        BodyText = text,
                        BodyBase64 = base64,
                        BodyIsBinary = isBinary,
                    };
                }

                Uri? next = ResolveRedirect(current, response.Headers.Location);
                if (next is null)
                {
                    return FailureWithKey("BadRedirect", "pages.apiClientResponse.err.badRedirect",
                        new { target = response.Headers.Location?.ToString() ?? string.Empty },
                        total, redirects, ttfb);
                }

                redirects.Add(next.ToString());

                // RFC 7231 + 浏览器/Postman 惯例：303 一律降级为 GET；
                // 301/302 对 POST 降级为 GET（现实世界最普遍的做法）；307/308 保方法保体。
                if (status == 303 || (status is 301 or 302 && !IsGetOrHead(method)))
                {
                    method = "GET";
                    carryBody = false;
                }

                current = next;
            }
        }
        catch (OperationCanceledException)
        {
            total.Stop();
            if (token.IsCancellationRequested)
            {
                return FailureWithKey("Canceled", "pages.apiClientResponse.err.canceled", null,
                    total, redirects, 0);
            }

            return FailureWithKey("Timeout", "pages.apiClientResponse.err.timeout",
                new { ms = options.TimeoutMs }, total, redirects, 0);
        }
        catch (Exception ex)
        {
            total.Stop();
            return MapTransportError(ex, total, redirects);
        }
    }

    // ---------------------------------------------------------------------
    // 客户端与选项
    // ---------------------------------------------------------------------

    private HttpClient ResolveClient(ApiEngineOptionsDto options)
    {
        string fingerprint = string.Join(
            '\u0001',
            options.ProxyUrl ?? string.Empty,
            options.ProxyUserName ?? string.Empty,
            options.ProxyPassword ?? string.Empty,
            options.IgnoreSslErrors ? "1" : "0",
            options.CaCertificatePath ?? string.Empty,
            options.ClientCertificatePath ?? string.Empty,
            options.ClientCertificatePassword ?? string.Empty,
            options.Decompress ? "1" : "0");

        lock (_gate)
        {
            if (_clients.TryGetValue(fingerprint, out HttpClient? cached))
            {
                return cached;
            }

            if (_clients.Count >= MaxClients)
            {
                StartupDiagnostics.Write(
                    $"[HTTP] 连接栈缓存已达 {MaxClients} 项（用户频繁改网络配置？）；不淘汰在飞连接池。");
            }

            HttpClient client = CreateClient(options);
            _clients[fingerprint] = client;
            return client;
        }
    }

    private static HttpClient CreateClient(ApiEngineOptionsDto options)
    {
        var handler = new SocketsHttpHandler
        {
            // 重定向自己跟：要拿到链、要能逐跳改方法、要支持"不跟随"
            AllowAutoRedirect = false,
            // Cookie 自己管：handler 级 CookieContainer 是**全进程共享**的，
            // 会让 A 请求收到的 cookie 漏进 B 请求
            UseCookies = false,
            AutomaticDecompression = options.Decompress
                ? DecompressionMethods.All
                : DecompressionMethods.None,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(30),
            EnableMultipleHttp2Connections = true,
        };

        if (!string.IsNullOrWhiteSpace(options.ProxyUrl))
        {
            var proxyUri = new Uri(options.ProxyUrl.Trim(), UriKind.Absolute);
            var proxy = new WebProxy(proxyUri);
            if (!string.IsNullOrEmpty(options.ProxyUserName))
            {
                proxy.Credentials = new NetworkCredential(options.ProxyUserName, options.ProxyPassword ?? string.Empty);
            }

            handler.Proxy = proxy;
            handler.UseProxy = true;
        }

        SslClientAuthenticationOptions ssl = new();
        if (options.IgnoreSslErrors || !string.IsNullOrWhiteSpace(options.CaCertificatePath))
        {
            X509Certificate2? customRoot = LoadCertificate(options.CaCertificatePath, null);
            bool ignore = options.IgnoreSslErrors;
            ssl.RemoteCertificateValidationCallback = (_, certificate, _, errors) =>
                ignore || ValidateAgainstCustomRoot(certificate, customRoot, errors);
        }

        if (!string.IsNullOrWhiteSpace(options.ClientCertificatePath))
        {
            X509Certificate2? clientCert = LoadCertificate(
                options.ClientCertificatePath, options.ClientCertificatePassword);
            if (clientCert is not null)
            {
                ssl.ClientCertificates = new X509CertificateCollection { clientCert };
            }
        }

        handler.SslOptions = ssl;

        return new HttpClient(handler, disposeHandler: true)
        {
            // 超时交给逐请求的 CTS —— 设在 HttpClient 上就只能靠换池子改
            Timeout = Timeout.InfiniteTimeSpan,
        };
    }

    /// <summary>
    /// 从文件加载证书（PEM 或 PFX）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 这里**不能**用 <c>X509CertificateLoader</c>：那是 .NET 9 才有的 API，
    /// 本工程目标框架是 <c>net8.0-windows</c>，用了直接编译不过。
    /// .NET 8 下加载 PFX 只能走 <see cref="X509Certificate2(string, string?)"/> 构造函数。
    /// </para>
    /// <para>
    /// PEM 需要单独一条路：Windows 的证书加载器不认 PEM 包装，
    /// 得先看文件头是不是 <c>-----BEGIN</c> 再改用 <c>CreateFromPemFile</c>。
    /// </para>
    /// </remarks>
    private static X509Certificate2? LoadCertificate(string? path, string? password)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        if (IsPemFile(path))
        {
            return X509Certificate2.CreateFromPemFile(path);
        }

        return string.IsNullOrEmpty(password)
            ? new X509Certificate2(path)
            : new X509Certificate2(path, password);
    }

    /// <summary>
    /// 判断文件是否为 PEM 文本（看前 32 字节里有没有 <c>-----BEGIN</c>）。
    /// </summary>
    /// <param name="path">
    /// 文件路径。
    /// </param>
    private static bool IsPemFile(string path)
    {
        try
        {
            using FileStream stream = File.OpenRead(path);
            Span<byte> head = stackalloc byte[32];
            int read = stream.Read(head);
            return Encoding.ASCII.GetString(head[..read]).Contains("-----BEGIN", StringComparison.Ordinal);
        }
        catch (IOException)
        {
            return false;
        }
    }

    private static bool ValidateAgainstCustomRoot(
        X509Certificate? certificate,
        X509Certificate2? customRoot,
        SslPolicyErrors errors)
    {
        if (errors == SslPolicyErrors.None)
        {
            return true;
        }

        if (customRoot is null || certificate is null)
        {
            return false;
        }

        // 只放行"链不受信"这一类；名称不匹配仍要拒
        if ((errors & SslPolicyErrors.RemoteCertificateNameMismatch) != 0)
        {
            return false;
        }

        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(customRoot);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.VerificationFlags = X509VerificationFlags.NoFlag;

        if (certificate is not X509Certificate2 leaf)
        {
            leaf = new X509Certificate2(certificate);
        }

        return chain.Build(leaf);
    }

    // ---------------------------------------------------------------------
    // 请求组装
    // ---------------------------------------------------------------------

    private static string NormalizeMethod(ApiSendRequest request)
    {
        string protocol = (request.Protocol ?? "rest").Trim().ToLowerInvariant();
        if (protocol is "graphql" or "soap")
        {
            return "POST";
        }

        string method = (request.Method ?? "GET").Trim().ToUpperInvariant();
        return method.Length == 0 ? "GET" : method;
    }

    /// <summary>
    /// 造请求体工厂 —— **每次重定向都要重建**（<see cref="HttpContent"/> 不能复用），
    /// 故这里返回的是「怎么造」而不是「造好的东西」。
    /// </summary>
    private static Func<HttpContent?>? BuildBodyFactory(ApiSendRequest request)
    {
        ApiRequestBodyDto? body = request.Body;
        if (body is null)
        {
            return null;
        }

        string kind = (body.Kind ?? "none").Trim().ToLowerInvariant();
        return kind switch
        {
            "raw" => () =>
            {
                var content = new ByteArrayContent(Encoding.UTF8.GetBytes(body.Text ?? string.Empty));
                ApplyContentType(content, body.ContentType ?? "text/plain; charset=utf-8");
                return content;
            },

            "urlencoded" => () =>
            {
                List<KeyValuePair<string, string>> pairs = (body.Rows ?? [])
                    .Where(row => row.Enabled && !string.IsNullOrEmpty(row.Key))
                    .Select(row => new KeyValuePair<string, string>(row.Key!, row.Value ?? string.Empty))
                    .ToList();
                var content = new FormUrlEncodedContent(pairs);
                ApplyContentType(content, body.ContentType ?? "application/x-www-form-urlencoded");
                return content;
            },

            "formdata" => () =>
            {
                var content = new MultipartFormDataContent();
                foreach (ApiFormRowDto row in (body.Rows ?? []).Where(r => r.Enabled && !string.IsNullOrEmpty(r.Key)))
                {
                    if (row.IsFile)
                    {
                        string path = row.Value ?? string.Empty;
                        if (!File.Exists(path))
                        {
                            // 词条键由上层渲染；这里只带路径数据
                            throw HostMessageException.With(
                                "pages.apiClientResponse.err.uploadFileMissing", "path", path, path);
                        }

                        var fileContent = new ByteArrayContent(File.ReadAllBytes(path));
                        content.Add(fileContent, row.Key!, Path.GetFileName(path));
                    }
                    else
                    {
                        content.Add(new StringContent(row.Value ?? string.Empty, Encoding.UTF8), row.Key!);
                    }
                }

                return content;
            },

            "binary" => () =>
            {
                string path = body.FilePath ?? string.Empty;
                if (!File.Exists(path))
                {
                    throw new HostMessageException("pages.apiClientResponse.err.uploadFileRequired");
                }

                var info = new FileInfo(path);
                if (info.Length > MaxUploadBytes)
                {
                    throw new HostMessageException(
                        "pages.apiClientResponse.err.uploadTooLarge",
                        new Dictionary<string, string>
                        {
                            ["limit"] = (MaxUploadBytes / 1024 / 1024).ToString(CultureInfo.InvariantCulture),
                            ["actual"] = (info.Length / 1024 / 1024).ToString(CultureInfo.InvariantCulture),
                        },
                        $"{info.Length} bytes > {MaxUploadBytes} bytes: {path}");
                }

                var content = new ByteArrayContent(File.ReadAllBytes(path));
                ApplyContentType(content, body.FileContentType ?? "application/octet-stream");
                content.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment")
                {
                    FileName = Path.GetFileName(path),
                };
                return content;
            },

            _ => null,
        };
    }

    private static void ApplyContentType(HttpContent content, string contentType)
    {
        if (MediaTypeHeaderValue.TryParse(contentType, out MediaTypeHeaderValue? parsed))
        {
            content.Headers.ContentType = parsed;
        }
    }

    private static HttpRequestMessage BuildMessage(
        Uri uri,
        string method,
        ApiSendRequest request,
        Func<HttpContent?>? bodyFactory,
        bool withBody)
    {
        var message = new HttpRequestMessage(new HttpMethod(method), uri);

        if (withBody && bodyFactory is not null)
        {
            message.Content = bodyFactory();
        }

        var userHeaders = new List<ApiRequestHeaderDto>();
        foreach (ApiRequestHeaderDto header in request.Headers ?? [])
        {
            if (!header.Enabled || string.IsNullOrWhiteSpace(header.Key))
            {
                continue;
            }

            userHeaders.Add(header);
            // 内容头（Content-Type / Content-Length）必须挂到 Content 上，
            // 否则 HttpClient 会在发送时因"头放错容器"抛 InvalidOperationException
            if (message.Content is not null && IsContentHeader(header.Key!))
            {
                message.Content.Headers.TryAddWithoutValidation(header.Key!, header.Value ?? string.Empty);
            }
            else
            {
                message.Headers.TryAddWithoutValidation(header.Key!, header.Value ?? string.Empty);
            }
        }

        if (request.Cookies is { Count: > 0 } && !message.Headers.Contains("Cookie"))
        {
            string cookie = string.Join("; ", request.Cookies
                .Where(c => !string.IsNullOrEmpty(c.Name))
                .Select(c => $"{c.Name}={c.Value}"));
            if (cookie.Length > 0)
            {
                message.Headers.TryAddWithoutValidation("Cookie", cookie);
            }
        }

        return message;
    }

    private static bool IsContentHeader(string key) =>
        key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase) ||
        key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) ||
        key.Equals("Content-Encoding", StringComparison.OrdinalIgnoreCase) ||
        key.Equals("Content-Language", StringComparison.OrdinalIgnoreCase) ||
        key.Equals("Content-Disposition", StringComparison.OrdinalIgnoreCase) ||
        key.Equals("Content-Range", StringComparison.OrdinalIgnoreCase) ||
        key.Equals("Content-MD5", StringComparison.OrdinalIgnoreCase) ||
        key.Equals("Expires", StringComparison.OrdinalIgnoreCase) ||
        key.Equals("Last-Modified", StringComparison.OrdinalIgnoreCase);

    // ---------------------------------------------------------------------
    // 响应处理
    // ---------------------------------------------------------------------

    private static async Task<byte[]> ReadBodyAsync(HttpResponseMessage response, CancellationToken token)
    {
        await using Stream stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, 81920, token).ConfigureAwait(false);
        return buffer.ToArray();
    }

    /// <summary>
    /// 把字节判为文本或二进制，并给出对应载荷。
    /// </summary>
    /// <remarks>
    /// 判据三层：① 明显文本的 Content-Type 直接按文本；
    /// ② 其余在前 512 字节里找 <c>NUL</c>（二进制文件几乎必含，UTF-8 文本必不含）；
    /// ③ 超过 <see cref="MaxTextBytes"/> 一律 Base64，避免把几百 MB 塞进 JSON 消息。
    /// 不用 <c>Content-Type</c> 一票否决的原因：大量接口把 JSON 回成
    /// <c>application/octet-stream</c> 或干脆不带 Content-Type。
    /// </remarks>
    private static (string? Text, string? Base64, bool IsBinary) DecodeBody(byte[] body, HttpResponseMessage response)
    {
        if (body.Length == 0)
        {
            return (string.Empty, null, false);
        }

        (string? mediaType, string? charset) = SplitContentType(response);
        bool declaredText = LooksTextualMediaType(mediaType);
        bool binary = body.Length > MaxTextBytes || (!declaredText && ContainsNul(body));

        if (binary)
        {
            return (null, Convert.ToBase64String(body), true);
        }

        Encoding encoding = ResolveEncoding(charset, declaredText ? mediaType : null);
        try
        {
            return (encoding.GetString(body), null, false);
        }
        catch (DecoderFallbackException)
        {
            // 声明了字符集但字节不合法 → 退回 Base64，别把乱码当正文
            return (null, Convert.ToBase64String(body), true);
        }
    }

    private static bool LooksTextualMediaType(string? mediaType)
    {
        if (string.IsNullOrEmpty(mediaType))
        {
            return false;
        }

        return mediaType.StartsWith("text/", StringComparison.OrdinalIgnoreCase) ||
               mediaType.Contains("json", StringComparison.OrdinalIgnoreCase) ||
               mediaType.Contains("xml", StringComparison.OrdinalIgnoreCase) ||
               mediaType.Contains("javascript", StringComparison.OrdinalIgnoreCase) ||
               mediaType.Contains("x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase) ||
               mediaType.Contains("graphql", StringComparison.OrdinalIgnoreCase) ||
               mediaType.Contains("yaml", StringComparison.OrdinalIgnoreCase) ||
               mediaType.Contains("+json", StringComparison.OrdinalIgnoreCase) ||
               mediaType.Contains("+xml", StringComparison.OrdinalIgnoreCase) ||
               mediaType.Contains("csv", StringComparison.OrdinalIgnoreCase);
    }

    private static bool ContainsNul(byte[] body)
    {
        int scan = Math.Min(body.Length, 512);
        for (int i = 0; i < scan; i++)
        {
            if (body[i] == 0)
            {
                return true;
            }
        }

        return false;
    }

    private static Encoding ResolveEncoding(string? charset, string? mediaType)
    {
        string? name = charset;
        if (string.IsNullOrWhiteSpace(name))
        {
            // 没有 charset：JSON 规范要求 UTF-8；XML 默认声明在文档内，先按 UTF-8 试
            return new UTF8Encoding(false, throwOnInvalidBytes: false);
        }

        try
        {
            if (CodePagesReady)
            {
                return Encoding.GetEncoding(name.Trim().Trim('"'), EncoderFallback.ReplacementFallback,
                    DecoderFallback.ExceptionFallback);
            }
        }
        catch (ArgumentException)
        {
            // 未知 charset → 落到 UTF-8
        }

        return new UTF8Encoding(false, throwOnInvalidBytes: true);
    }

    private static (string? ContentType, string? Charset) SplitContentType(HttpResponseMessage response)
    {
        MediaTypeHeaderValue? header = response.Content.Headers.ContentType;
        if (header is null)
        {
            return (null, null);
        }

        return (header.MediaType, header.CharSet);
    }

    private static List<ApiHeaderPairDto> SnapshotResponseHeaders(HttpResponseMessage response)
    {
        var list = new List<ApiHeaderPairDto>();
        foreach (KeyValuePair<string, IEnumerable<string>> header in response.Headers)
        {
            list.Add(new ApiHeaderPairDto { Key = header.Key, Value = string.Join(", ", header.Value) });
        }

        foreach (KeyValuePair<string, IEnumerable<string>> header in response.Content.Headers)
        {
            list.Add(new ApiHeaderPairDto { Key = header.Key, Value = string.Join(", ", header.Value) });
        }

        return list;
    }

    private static List<ApiHeaderPairDto> SnapshotHeaders(
        HttpRequestMessage message,
        IReadOnlyList<ApiRequestHeaderDto>? userHeaders)
    {
        HashSet<string> declared = new(StringComparer.OrdinalIgnoreCase);
        foreach (ApiRequestHeaderDto header in userHeaders ?? [])
        {
            if (header.Enabled && !string.IsNullOrWhiteSpace(header.Key))
            {
                declared.Add(header.Key!);
            }
        }

        if (userHeaders is { Count: > 0 })
        {
            declared.Add("Cookie");
        }

        var list = new List<ApiHeaderPairDto>();
        foreach (KeyValuePair<string, IEnumerable<string>> header in message.Headers)
        {
            list.Add(new ApiHeaderPairDto
            {
                Key = header.Key,
                Value = string.Join(", ", header.Value),
                Auto = !declared.Contains(header.Key),
            });
        }

        // 不能写 `message.Content?.Headers ?? []`：?? 的右侧要能转成左边的静态类型
        // （HttpContentHeaders 是非泛型集合，集合表达式无法构造它）
        IEnumerable<KeyValuePair<string, IEnumerable<string>>> contentHeaders =
            message.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>();
        foreach (KeyValuePair<string, IEnumerable<string>> header in contentHeaders)
        {
            list.Add(new ApiHeaderPairDto
            {
                Key = header.Key,
                Value = string.Join(", ", header.Value),
                Auto = !declared.Contains(header.Key),
            });
        }

        return list;
    }

    // ---------------------------------------------------------------------
    // 重定向
    // ---------------------------------------------------------------------

    private static bool IsRedirect(int status) => status is 301 or 302 or 303 or 307 or 308;

    /// <summary>
    /// 判断方法是不是 GET / HEAD（重定向降级判定用）。
    /// </summary>
    /// <remarks>
    /// 不用 <c>System.Net.Http.HttpMethods</c>：该类在 WPF 目标框架下编译期不可见
    /// （实测 CS0103），而这里只需要两个字面量比较，不值得为它引额外的引用。
    /// </remarks>
    private static bool IsGetOrHead(string method) =>
        method.Equals("GET", StringComparison.OrdinalIgnoreCase) ||
        method.Equals("HEAD", StringComparison.OrdinalIgnoreCase);

    private static Uri? ResolveRedirect(Uri current, Uri location) =>
        location.IsAbsoluteUri ? location : Uri.TryCreate(current, location, out Uri? next) ? next : null;

    // ---------------------------------------------------------------------
    // Cookie
    // ---------------------------------------------------------------------

    /// <summary>
    /// 解析一行 <c>Set-Cookie</c>。
    /// </summary>
    /// <remarks>
    /// 不借 <see cref="CookieContainer"/> 的原因：它**丢掉 <c>HttpOnly</c> / <c>SameSite</c>**，
    /// 而 Cookie 管理器（清单⑧）恰恰要把这些属性显示出来。原始行同时原样回给前端，
    /// 遇到本解析器没覆盖的属性时有原文兜底。
    /// </remarks>
    private static ApiCookieDto? TryParseSetCookie(string raw, Uri origin)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string[] segments = raw.Split(';');
        string first = segments[0].Trim();
        int eq = first.IndexOf('=');
        if (eq <= 0)
        {
            return null;
        }

        string name = first[..eq].Trim();
        string value = first[(eq + 1)..].Trim();

        string? domain = null;
        string? path = null;
        string? expires = null;
        bool secure = false;
        bool httpOnly = false;
        string? sameSite = null;

        for (int i = 1; i < segments.Length; i++)
        {
            string segment = segments[i].Trim();
            if (segment.Length == 0)
            {
                continue;
            }

            int split = segment.IndexOf('=');
            string attribute = split < 0 ? segment : segment[..split].Trim();
            string attributeValue = split < 0 ? string.Empty : segment[(split + 1)..].Trim();

            switch (attribute.ToLowerInvariant())
            {
                case "domain":
                    // 前导点是"含子域"的旧式写法，展示时去掉更符合直觉
                    domain = attributeValue.TrimStart('.');
                    break;
                case "path":
                    path = attributeValue;
                    break;
                case "expires":
                    expires = attributeValue;
                    break;
                case "max-age":
                    if (int.TryParse(attributeValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out int seconds))
                    {
                        expires = DateTimeOffset.UtcNow.AddSeconds(seconds).ToString("o", CultureInfo.InvariantCulture);
                    }

                    break;
                case "secure":
                    secure = true;
                    break;
                case "httponly":
                    httpOnly = true;
                    break;
                case "samesite":
                    sameSite = attributeValue;
                    break;
            }
        }

        return new ApiCookieDto
        {
            Name = name,
            Value = value,
            Domain = domain ?? origin.Host,
            Path = path ?? "/",
            Expires = NormalizeExpires(expires),
            Secure = secure,
            HttpOnly = httpOnly,
            SameSite = sameSite,
        };
    }

    private static string? NormalizeExpires(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTimeOffset parsed))
        {
            return parsed.ToString("o", CultureInfo.InvariantCulture);
        }

        return value;
    }

    // ---------------------------------------------------------------------
    // 错误归类
    // ---------------------------------------------------------------------

    /// <summary>
    /// 失败 + 前端词条键：宿主不再写界面文案，参数里只放受控数据。
    /// </summary>
    private static ApiHttpResult FailureWithKey(
        string code,
        string messageKey,
        object? messageParams,
        Stopwatch total,
        IReadOnlyList<string>? redirects = null,
        int ttfb = 0) => new()
        {
            Ok = false,
            ErrorCode = code,
            ErrorMessage = string.Empty,
            ErrorMessageKey = messageKey,
            ErrorMessageParams = messageParams,
            TtfbMs = ttfb,
            TotalMs = (int)total.ElapsedMilliseconds,
            Redirects = redirects ?? [],
        };

    /// <summary>
    /// 把传输层异常翻成可读错误码 —— 前端只认码，文案自己组织（与各页一致的做法）。
    /// </summary>
    /// <remarks>
    /// TLS 失败在 .NET 里被 <see cref="HttpRequestException"/> 包了三层
    /// （<c>HttpRequestException</c> → <c>AuthenticationException</c> → 具体原因），
    /// 直接回 <c>ex.Message</c> 会得到「由于套接字异常，连接被强制关闭」这类无信息量的串，
    /// 故必须**下钻内层**取真正原因。
    /// </remarks>
    private static ApiHttpResult MapTransportError(Exception ex, Stopwatch total, IReadOnlyList<string> redirects)
    {
        for (Exception? cursor = ex; cursor is not null; cursor = cursor.InnerException)
        {
            if (cursor is AuthenticationException)
            {
                return FailureWithKey("TlsError", "pages.apiClientResponse.err.tls",
                    new { detail = Tail(ex) }, total, redirects);
            }

            if (cursor is System.Net.Sockets.SocketException socket)
            {
                return FailureWithKey("NetworkError", "pages.apiClientResponse.err.network",
                    new { detail = socket.Message }, total, redirects);
            }
        }

        return FailureWithKey("NetworkError", "pages.apiClientResponse.err.network",
            new { detail = Tail(ex) }, total, redirects);
    }

    /// <summary>
    /// 取最内层异常的消息（最内层才带真实原因）。
    /// </summary>
    private static string Tail(Exception ex)
    {
        Exception cursor = ex;
        while (cursor.InnerException is not null)
        {
            cursor = cursor.InnerException;
        }

        return cursor.Message;
    }
}
