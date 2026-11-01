// 【模块】Yuandl.Services/Http/ApiHttpEngine.cs
// 【前端入口】经宿主桥接 NativeBridge.Http 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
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

namespace Yuandl.Services.Http;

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

    /// <summary>
    /// 连接栈缓存条目上限，超出仅告警不淘汰。
    /// </summary>
    private const int MaxClients = 32;

    /// <summary>
    /// 保护 <see cref="_clients"/> 的互斥锁。
    /// </summary>
    private readonly object _gate = new();

    /// <summary>
    /// 代码页编码提供程序是否注册成功；决定 GBK 等非 Unicode 编码能否解析。
    /// </summary>
    private static readonly bool CodePagesReady = RegisterCodePages();

    /// <summary>
    /// 私有构造：实例只能经 <see cref="Shared"/> 获取，保证连接池全进程唯一。
    /// </summary>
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
    /// <returns>注册成功返回 <c>true</c>；已注册或失败返回 <c>false</c>（此时 GBK 解码会退回 UTF-8）。</returns>
    private static bool RegisterCodePages()
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Info($"[HTTP] 注册代码页编码提供程序失败：{ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// 发一次请求。**不抛异常**：网络层失败也走 <see cref="ApiHttpResult.Ok"/> = false 的正常返回。
    /// </summary>
    /// <param name="request">请求包。</param>
    /// <param name="token">取消令牌（前端「停止」按钮）。</param>
    /// <returns>请求结果；<see cref="ApiHttpResult.Ok"/> 为 <c>false</c> 时由 <c>ErrorCode</c> / 词条键描述失败原因。</returns>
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

    // 客户端与选项

    /// <summary>
    /// 按连接栈指纹取（或建）客户端，同一指纹复用同一连接池。
    /// </summary>
    /// <param name="options">引擎选项，其代理 / SSL / 解压配置参与指纹计算。</param>
    /// <returns>与本次选项指纹匹配的 <see cref="HttpClient"/> 实例。</returns>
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
                AppLog.Info(
                    $"[HTTP] 连接栈缓存已达 {MaxClients} 项（用户频繁改网络配置？）；不淘汰在飞连接池。");
            }

            HttpClient client = CreateClient(options);
            _clients[fingerprint] = client;
            return client;
        }
    }

    /// <summary>
    /// 按选项新建客户端（代理、证书校验回调、客户端证书、解压策略）。
    /// </summary>
    /// <param name="options">引擎选项。</param>
    /// <returns>新建的 <see cref="HttpClient"/>，超时为无限，由逐请求 CTS 控制。</returns>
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
    /// <param name="path">证书文件绝对路径。</param>
    /// <param name="password">PFX 密码；PEM 或无密码时可为 <c>null</c>。</param>
    /// <returns>加载到的证书；路径为空、文件不存在或格式不支持时返回 <c>null</c>。</returns>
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
    /// <param name="path">文件路径。</param>
    /// <returns>文件头含 <c>-----BEGIN</c> 时返回 <c>true</c>；读取失败按非 PEM 处理。</returns>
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

    /// <summary>
    /// 用自定义根证书校验服务端证书链，仅放行「链不受信」这一类错误。
    /// </summary>
    /// <param name="certificate">服务端返回的证书。</param>
    /// <param name="customRoot">用户导入的根证书。</param>
    /// <param name="errors">系统校验结果。</param>
    /// <returns>校验通过返回 <c>true</c>；名称不匹配或链无法用自定义根构建时返回 <c>false</c>。</returns>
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

    // 请求组装

    /// <summary>
    /// 归一化请求方法：GraphQL / SOAP 固定 POST，其余取用户填写的值（缺省 GET）。
    /// </summary>
    /// <param name="request">请求包。</param>
    /// <returns>大写 HTTP 方法名，如 <c>GET</c> / <c>POST</c>。</returns>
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
    /// <param name="request">请求包，按 <see cref="ApiRequestBodyDto.Kind"/> 选择构造方式。</param>
    /// <returns>每次调用产出一个新 <see cref="HttpContent"/> 的工厂；无请求体时返回 <c>null</c>。</returns>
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

    /// <summary>
    /// 设置请求体的 Content-Type；解析失败时保持原值不动。
    /// </summary>
    /// <param name="content">目标请求体。</param>
    /// <param name="contentType">媒体类型字符串，如 <c>application/json</c>。</param>
    private static void ApplyContentType(HttpContent content, string contentType)
    {
        if (MediaTypeHeaderValue.TryParse(contentType, out MediaTypeHeaderValue? parsed))
        {
            content.Headers.ContentType = parsed;
        }
    }

    /// <summary>
    /// 组装一次请求消息：请求体、用户头、内容头分流、Cookie 合并。
    /// </summary>
    /// <param name="uri">本跳的目标地址。</param>
    /// <param name="method">本跳使用的 HTTP 方法。</param>
    /// <param name="request">请求包。</param>
    /// <param name="bodyFactory">请求体工厂；重定向后不再携带请求体时可为 <c>null</c>。</param>
    /// <param name="withBody">是否携带请求体（303/301/302 降级为 GET 时为 <c>false</c>）。</param>
    /// <returns>待发送的请求消息，由调用方负责释放。</returns>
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

    /// <summary>
    /// 判断头名是否属于内容头（必须挂在 <see cref="HttpContent.Headers"/> 上）。
    /// </summary>
    /// <param name="key">头名，比较时忽略大小写。</param>
    /// <returns>属于内容头返回 <c>true</c>。</returns>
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

    // 响应处理

    /// <summary>
    /// 把响应体完整读入内存字节数组。
    /// </summary>
    /// <param name="response">响应消息。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>响应体原始字节；空响应返回空数组。</returns>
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
    /// <param name="body">响应体原始字节。</param>
    /// <param name="response">响应消息，用于读取声明的 Content-Type / charset。</param>
    /// <returns>文本与 Base64 二选一，<c>IsBinary</c> 指示按二进制返回；空体返回空字符串与 <c>false</c>。</returns>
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

    /// <summary>
    /// 判断媒体类型是否明显属于文本类。
    /// </summary>
    /// <param name="mediaType">Content-Type 的媒体类型部分，可为 <c>null</c>。</param>
    /// <returns>text/*、JSON、XML、YAML、CSV 等文本类型返回 <c>true</c>。</returns>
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

    /// <summary>
    /// 在前 512 字节内查找 NUL 字节，用于判定二进制内容。
    /// </summary>
    /// <param name="body">响应体原始字节。</param>
    /// <returns>出现 <c>0x00</c> 返回 <c>true</c>。</returns>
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

    /// <summary>
    /// 按 charset 解析编码；未声明或无法识别时退回 UTF-8。
    /// </summary>
    /// <param name="charset">响应头中的字符集名，可为 <c>null</c>。</param>
    /// <param name="mediaType">媒体类型，仅用于注释判断，可为 <c>null</c>。</param>
    /// <returns>用于解码响应体的 <see cref="Encoding"/> 实例。</returns>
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

    /// <summary>
    /// 拆出响应头里的媒体类型与字符集。
    /// </summary>
    /// <param name="response">响应消息。</param>
    /// <returns>媒体类型与字符集；未声明时两项均为 <c>null</c>。</returns>
    private static (string? ContentType, string? Charset) SplitContentType(HttpResponseMessage response)
    {
        MediaTypeHeaderValue? header = response.Content.Headers.ContentType;
        if (header is null)
        {
            return (null, null);
        }

        return (header.MediaType, header.CharSet);
    }

    /// <summary>
    /// 把响应头（含内容头）快照成键值对列表。
    /// </summary>
    /// <param name="response">响应消息。</param>
    /// <returns>头名与逗号拼接后的值；多值头合并为一项。</returns>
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

    /// <summary>
    /// 发送后快照请求头（含 HttpClient 自动补充的头），并标记哪些是自动生成。
    /// </summary>
    /// <param name="message">已发送的请求消息。</param>
    /// <param name="userHeaders">用户显式声明的头，用于区分自动头。</param>
    /// <returns>请求头列表，<c>Auto</c> 为 <c>true</c> 表示由运行时自动补充。</returns>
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

    // 重定向

    /// <summary>
    /// 判断状态码是否为需要跟随的重定向（301 / 302 / 303 / 307 / 308）。
    /// </summary>
    /// <param name="status">HTTP 状态码。</param>
    /// <returns>是重定向返回 <c>true</c>。</returns>
    private static bool IsRedirect(int status) => status is 301 or 302 or 303 or 307 or 308;

    /// <summary>
    /// 判断方法是不是 GET / HEAD（重定向降级判定用）。
    /// </summary>
    /// <remarks>
    /// 不用 <c>System.Net.Http.HttpMethods</c>：该类在 WPF 目标框架下编译期不可见
    /// （实测 CS0103），而这里只需要两个字面量比较，不值得为它引额外的引用。
    /// </remarks>
    /// <param name="method">HTTP 方法名。</param>
    /// <returns>是 GET 或 HEAD 返回 <c>true</c>。</returns>
    private static bool IsGetOrHead(string method) =>
        method.Equals("GET", StringComparison.OrdinalIgnoreCase) ||
        method.Equals("HEAD", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 把重定向的 Location 解析成绝对地址。
    /// </summary>
    /// <param name="current">当前跳的地址（作为相对地址的基准）。</param>
    /// <param name="location">响应头中的 Location。</param>
    /// <returns>绝对目标地址；无法解析时返回 <c>null</c>。</returns>
    private static Uri? ResolveRedirect(Uri current, Uri location) =>
        location.IsAbsoluteUri ? location : Uri.TryCreate(current, location, out Uri? next) ? next : null;

    // Cookie

    /// <summary>
    /// 解析一行 <c>Set-Cookie</c>。
    /// </summary>
    /// <remarks>
    /// 不借 <see cref="CookieContainer"/> 的原因：它**丢掉 <c>HttpOnly</c> / <c>SameSite</c>**，
    /// 而 Cookie 管理器（清单⑧）恰恰要把这些属性显示出来。原始行同时原样回给前端，
    /// 遇到本解析器没覆盖的属性时有原文兜底。
    /// </remarks>
    /// <param name="raw">一行 <c>Set-Cookie</c> 原文。</param>
    /// <param name="origin">产生该 Cookie 的请求地址，用于补全缺省 Domain。</param>
    /// <returns>解析出的 Cookie；行为空或缺 <c>name=value</c> 时返回 <c>null</c>。</returns>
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

    /// <summary>
    /// 把过期时间归一化为 ISO 8601（UTC）字符串。
    /// </summary>
    /// <param name="value">原始过期时间文本，可为 <c>null</c>。</param>
    /// <returns>归一化后的字符串；无法解析时原样返回，输入为空返回 <c>null</c>。</returns>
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

    // 错误归类

    /// <summary>
    /// 失败 + 前端词条键：宿主不再写界面文案，参数里只放受控数据。
    /// </summary>
    /// <param name="code">错误码（前端按码分类，如 <c>InvalidUrl</c> / <c>Timeout</c>）。</param>
    /// <param name="messageKey">界面文案词条键。</param>
    /// <param name="messageParams">词条占位符参数，可为 <c>null</c>。</param>
    /// <param name="total">已启动的计时器，用于给出耗时。</param>
    /// <param name="redirects">已发生的重定向链，可为 <c>null</c>。</param>
    /// <param name="ttfb">首字节耗时（毫秒），未知时为 <c>0</c>。</param>
    /// <returns>标记为失败的 <see cref="ApiHttpResult"/>。</returns>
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
    /// <param name="ex">捕获到的传输层异常。</param>
    /// <param name="total">已启动的计时器，用于给出耗时。</param>
    /// <param name="redirects">已发生的重定向链。</param>
    /// <returns>失败结果，错误码为 <c>TlsError</c> 或 <c>NetworkError</c>。</returns>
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
    /// <param name="ex">起始异常。</param>
    /// <returns>最内层异常的 <c>Message</c>。</returns>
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
