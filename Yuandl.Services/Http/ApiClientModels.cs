// 【模块】Yuandl.Services/Http/ApiClientModels.cs
// 【前端入口】经宿主桥接 NativeBridge.Http 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
namespace Yuandl.Services.Http;

/// <summary>
/// API 客户端 —— 一次请求的**发送请求体**（前端 → 宿主）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么整包走一个 JSON 字符串</b>：桥接方法参数只支持字符串（README §6.48），
/// 且一次请求要带 URL / 头 / Cookie / 五选一的 body / 一整套引擎选项，
/// 逐个参数传会立刻撞上参数个数与转义的泥潭。整包 JSON 也让「请求可序列化」成为副产品
/// —— 请求历史与代码生成直接复用同一份结构。
/// </para>
/// <para>
/// 🔴 <b><c>{{变量}}</c> 的插值由前端在发车前完成</b>：宿主只看见最终 URL/头/体。
/// 这样变量作用域链（请求&gt;文件夹&gt;集合&gt;环境&gt;全局）的逻辑只有一份，
/// 且前端能在「插入变量」面板里实时预览替换结果。
/// </para>
/// </remarks>
internal sealed class ApiSendRequest
{
    /// <summary>
    /// 协议名：<c>rest</c> / <c>graphql</c> / <c>soap</c>（WebSocket / gRPC 走各自入口）。
    /// </summary>
    public string? Protocol { get; init; }

    /// <summary>
    /// HTTP 方法（大写），REST 生效；GraphQL 恒 POST、SOAP 恒 POST。
    /// </summary>
    public string? Method { get; init; }

    /// <summary>
    /// URL（已插值）。
    /// </summary>
    public string? Url { get; init; }

    /// <summary>
    /// 请求头（已插值），只发送 <see cref="ApiRequestHeaderDto.Enabled"/> 为真的行。
    /// </summary>
    public IReadOnlyList<ApiRequestHeaderDto>? Headers { get; init; }

    /// <summary>
    /// 额外 Cookie（来自集合级 Cookie 管理器）。
    /// </summary>
    public IReadOnlyList<ApiRequestCookieDto>? Cookies { get; init; }

    /// <summary>
    /// 请求体。
    /// </summary>
    public ApiRequestBodyDto? Body { get; init; }

    /// <summary>
    /// 引擎选项。
    /// </summary>
    public ApiEngineOptionsDto? Options { get; init; }
}

/// <summary>
/// 请求头一行。
/// </summary>
internal sealed class ApiRequestHeaderDto
{
    /// <summary>
    /// 头名。
    /// </summary>
    public string? Key { get; init; }

    /// <summary>
    /// 头值（已插值）。
    /// </summary>
    public string? Value { get; init; }

    /// <summary>
    /// 是否启用；缺省视为启用。
    /// </summary>
    public bool Enabled { get; init; } = true;
}

/// <summary>
/// Cookie 一行。
/// </summary>
internal sealed class ApiRequestCookieDto
{
    /// <summary>
    /// Cookie 名。
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// Cookie 值。
    /// </summary>
    public string? Value { get; init; }

    /// <summary>
    /// 作用域域；为空时按目标主机自动匹配。
    /// </summary>
    public string? Domain { get; init; }

    /// <summary>
    /// 作用域路径；为空时按 <c>/</c>。
    /// </summary>
    public string? Path { get; init; }
}

/// <summary>
/// 请求体（五选一，由 <see cref="Kind"/> 决定用哪几个字段）。
/// </summary>
/// <remarks>
/// <c>Kind</c> 取值用字符串传以免枚举值
/// 在前后端各自漂移：<c>none</c> / <c>raw</c> / <c>urlencoded</c> / <c>formdata</c> / <c>binary</c>。
/// </remarks>
internal sealed class ApiRequestBodyDto
{
    /// <summary>
    /// 体形态。
    /// </summary>
    public string? Kind { get; init; }

    /// <summary>
    /// <c>raw</c> 时的正文；GraphQL 查询文本与 SOAP 信封也走这里。
    /// </summary>
    public string? Text { get; init; }

    /// <summary>
    /// <c>raw</c> 时的 Content-Type（前端按协议/编辑器语言给，缺省 UTF-8 文本）。
    /// </summary>
    public string? ContentType { get; init; }

    /// <summary>
    /// <c>urlencoded</c> / <c>formdata</c> 的键值行。
    /// </summary>
    public IReadOnlyList<ApiFormRowDto>? Rows { get; init; }

    /// <summary>
    /// <c>binary</c> 时的文件绝对路径。
    /// </summary>
    public string? FilePath { get; init; }

    /// <summary>
    /// <c>binary</c> 时的 Content-Type（前端按扩展名查 MIME 表给出）。
    /// </summary>
    public string? FileContentType { get; init; }
}

/// <summary>
/// 表单一行。
/// </summary>
internal sealed class ApiFormRowDto
{
    /// <summary>
    /// 键。
    /// </summary>
    public string? Key { get; init; }

    /// <summary>
    /// 值；<see cref="IsFile"/> 为真时是文件绝对路径。
    /// </summary>
    public string? Value { get; init; }

    /// <summary>
    /// 该行是否为文件（<c>formdata</c> 才有意义）。
    /// </summary>
    public bool IsFile { get; init; }

    /// <summary>
    /// 是否启用。
    /// </summary>
    public bool Enabled { get; init; } = true;
}

/// <summary>
/// 引擎选项 —— 清单 ①.8「网络：HTTP/SOCKS 代理、自定义 SSL CA、客户端证书、关闭 SSL 校验」
/// 与超时/重定向的落点。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么这些必须在宿主做</b>：浏览器 <c>fetch</c> 既不能指定代理、也不能关闭
/// 证书校验、更不能挂客户端证书 —— 全是进程级网络栈能力。这也是本页请求
/// 必须经宿主而非前端直发的根本原因（另一原因是 CORS：页面源是
/// <c>https://app.yuandl/</c>，<c>fetch</c> 任意第三方接口会被同源策略拦死）。
/// </para>
/// <para>
/// 全部字段都有合理缺省，前端可以只传关心的几个。
/// </para>
/// </remarks>
internal sealed class ApiEngineOptionsDto
{
    /// <summary>
    /// 总超时（毫秒），含建立连接与读体；缺省 100 秒。
    /// </summary>
    public int TimeoutMs { get; init; } = 100_000;

    /// <summary>
    /// 是否自动跟随 3xx 重定向。
    /// </summary>
    public bool FollowRedirects { get; init; } = true;

    /// <summary>
    /// 最大跟随跳数，防环。
    /// </summary>
    public int MaxRedirects { get; init; } = 10;

    /// <summary>
    /// 代理地址，支持 <c>http://</c> / <c>https://</c> / <c>socks4://</c> / <c>socks5://</c>。
    /// </summary>
    public string? ProxyUrl { get; init; }

    /// <summary>
    /// 代理用户名。
    /// </summary>
    public string? ProxyUserName { get; init; }

    /// <summary>
    /// 代理口令。
    /// </summary>
    public string? ProxyPassword { get; init; }

    /// <summary>
    /// 关闭 SSL 校验（自签名证书场景）。
    /// </summary>
    public bool IgnoreSslErrors { get; init; }

    /// <summary>
    /// 自定义根 CA 证书文件（PEM 或 PFX），用于私有 CA 签发的服务端证书。
    /// </summary>
    public string? CaCertificatePath { get; init; }

    /// <summary>
    /// 客户端证书文件（PFX/PEM）。
    /// </summary>
    public string? ClientCertificatePath { get; init; }

    /// <summary>
    /// 客户端证书口令。
    /// </summary>
    public string? ClientCertificatePassword { get; init; }

    /// <summary>
    /// 是否自动解压 gzip/deflate/br 响应。
    /// </summary>
    public bool Decompress { get; init; } = true;

    /// <summary>
    /// 只取响应头、不读正文（HEAD / 探测大文件）。
    /// </summary>
    public bool HeadOnly { get; init; }
}

/// <summary>
/// 响应头 / 请求头一行。
/// </summary>
internal sealed class ApiHeaderPairDto
{
    /// <summary>
    /// 头名。
    /// </summary>
    public string? Key { get; init; }

    /// <summary>
    /// 头值（多值已按 <c>, </c> 合并）。
    /// </summary>
    public string? Value { get; init; }

    /// <summary>
    /// 是否由传输层自动添加（前端在响应区灰显，便于解释"我没发这个头"）。
    /// </summary>
    public bool Auto { get; init; }
}

/// <summary>
/// 响应 Cookie 一行（已解析的属性集）。
/// </summary>
internal sealed class ApiCookieDto
{
    /// <summary>
    /// 名。
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// 值。
    /// </summary>
    public string? Value { get; init; }

    /// <summary>
    /// 域。
    /// </summary>
    public string? Domain { get; init; }

    /// <summary>
    /// 路径。
    /// </summary>
    public string? Path { get; init; }

    /// <summary>
    /// 过期时间（UTC ISO8601）；会话 Cookie 为空。
    /// </summary>
    public string? Expires { get; init; }

    /// <summary>
    /// 是否仅 HTTPS。
    /// </summary>
    public bool Secure { get; init; }

    /// <summary>
    /// 是否禁脚本读取。
    /// </summary>
    public bool HttpOnly { get; init; }

    /// <summary>
    /// SameSite 属性原文（<c>Strict</c> / <c>Lax</c> / <c>None</c>）。
    /// </summary>
    public string? SameSite { get; init; }
}

/// <summary>
/// 一次请求的**完整结果**（宿主 → 前端）。
/// </summary>
/// <remarks>
/// <b>成败两条路都在本对象里</b>：网络层失败（DNS 不通 / TLS 握手失败 / 超时）
/// 不是桥接失败，而是"请求这件事做完了、结论是失败" —— 因此 <see cref="Ok"/> 为
/// <see langword="false"/> 时仍带着耗时与已发生的重定向链，前端的时间线面板
/// 才能把失败过程画出来。这与 <c>BridgeResult</c> 的「业务失败不抛异常」同一思路。
/// </remarks>
internal sealed class ApiHttpResult
{
    /// <summary>
    /// 是否拿到了 HTTP 响应（4xx/5xx 也算 true）。
    /// </summary>
    public bool Ok { get; init; }

    /// <summary>
    /// 失败时的机器可读错误码（<c>Timeout</c> / <c>TlsError</c> / <c>NetworkError</c> / <c>Canceled</c> / <c>InvalidUrl</c> / <c>FileMissing</c>）。
    /// </summary>
    public string? ErrorCode { get; init; }

    /// <summary>
    /// 失败时的面向用户说明（🔴 宿主自撰文案已迁空，改由 <see cref="ErrorMessageKey"/> 渲染；此处仅异常原文）
    /// </summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// 失败原因的**词条键**（前端按当前语言渲染，如 <c>pages.apiClientResponse.err.timeout</c>）。
    /// </summary>
    public string? ErrorMessageKey { get; init; }

    /// <summary>
    /// 失败原因的词条参数。
    /// </summary>
    public object? ErrorMessageParams { get; init; }

    /// <summary>
    /// 状态码；未拿到响应时为 0。
    /// </summary>
    public int StatusCode { get; init; }

    /// <summary>
    /// 状态短语（如 <c>OK</c> / <c>Not Found</c>）。
    /// </summary>
    public string? StatusText { get; init; }

    /// <summary>
    /// 实际使用的 HTTP 版本（<c>1.1</c> / <c>2</c>）。
    /// </summary>
    public string? HttpVersion { get; init; }

    /// <summary>
    /// 实际发送的方法（重定向后可能与请求的不同）。
    /// </summary>
    public string? Method { get; init; }

    /// <summary>
    /// 最终落点 URL（跟随重定向后）。
    /// </summary>
    public string? FinalUrl { get; init; }

    /// <summary>
    /// 从发起到达响应头的时间（ms）。
    /// </summary>
    public int TtfbMs { get; init; }

    /// <summary>
    /// 从发起到读完正文的总时间（ms）。
    /// </summary>
    public int TotalMs { get; init; }

    /// <summary>
    /// 正文字节数（自动解压<b>后</b>的长度）。
    /// </summary>
    public long SizeBytes { get; init; }

    /// <summary>
    /// 响应头里的 <c>Content-Length</c> 原文（解压前长度，便于对比）。
    /// </summary>
    public string? ContentLengthHeader { get; init; }

    /// <summary>
    /// 响应的 Content-Type（不含 charset）。
    /// </summary>
    public string? ContentType { get; init; }

    /// <summary>
    /// 响应声明的字符集。
    /// </summary>
    public string? Charset { get; init; }

    /// <summary>
    /// 响应头（含 <c>Set-Cookie</c>）。
    /// </summary>
    public IReadOnlyList<ApiHeaderPairDto> Headers { get; init; } = [];

    /// <summary>
    /// 实际发出的请求头（含传输层自动添加的），供时间线核对。
    /// </summary>
    public IReadOnlyList<ApiHeaderPairDto> RequestHeaders { get; init; } = [];

    /// <summary>
    /// 解析后的响应 Cookie。
    /// </summary>
    public IReadOnlyList<ApiCookieDto> Cookies { get; init; } = [];

    /// <summary>
    /// <c>Set-Cookie</c> 原始行（属性解析有歧义时以前端展示原文为准）。
    /// </summary>
    public IReadOnlyList<string> SetCookieRaw { get; init; } = [];

    /// <summary>
    /// 重定向链（每跳一个绝对 URL，含首跳目标）。
    /// </summary>
    public IReadOnlyList<string> Redirects { get; init; } = [];

    /// <summary>
    /// 文本正文；二进制响应或 <c>HeadOnly</c> 时为空。
    /// </summary>
    public string? BodyText { get; init; }

    /// <summary>
    /// 二进制正文的 Base64；文本响应时为空。
    /// </summary>
    public string? BodyBase64 { get; init; }

    /// <summary>
    /// 正文是否被判为二进制（判据见 <c>ApiHttpEngine.LooksBinary</c>）。
    /// </summary>
    public bool BodyIsBinary { get; init; }
}
