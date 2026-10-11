using System.IO;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;
using Yuandl.Entity.Enums;

namespace Yuandl.DevTools.Services.Chat;

/// <summary>按平台解析接入点（基地址 + Key）。生产实现见 <see cref="ChatAiOptions.Resolve"/>。</summary>
/// <param name="platform">平台。</param>
internal delegate ChatAiTarget ChatAiEndpointResolver(AIPlatformType platform);

/// <summary>
/// AI 平台的 OpenAI 兼容客户端（模型列表 + 流式对话）。
/// </summary>
/// <remarks>
/// <para>
/// 逐条搬运旧工程 <c>Yuandl.Extensions/Services/ChatAIProvider.cs</c>（下称"旧 Provider"），
/// 只保留**被页面真正调用**的两个能力：<see cref="ListModelsAsync"/> 与 <see cref="StreamChatAsync"/>。
/// 旧 Provider 的另外四个成员（<c>ChatAsync</c> 非流式、<c>GetUserBalanceAsync</c>、
/// 以及两个 <c>[Obsolete]</c> 的 <c>GetGiteeAITemporaryAsync</c> / <c>GetDeepDeekAsync</c>）
/// 在旧工程里**全仓零调用点**（已 grep 证实），属死代码，不迁入 —— 见 README §6.53 的删减登记。
/// </para>
/// <para>
/// 🔴 <b>为什么请求体在宿主侧装配</b>：采样参数（<c>max_tokens</c> = 2000、<c>temperature</c> = 0.7、
/// <c>top_p</c> = 0.7、<c>stream</c>、<c>response_format</c> = <c>json_object</c>、
/// <c>stream_options.include_usage</c>、以及两个恒为 0 的惩罚项）都是旧版的**写死常量**，
/// 属线上协议的一部分。密钥本就在宿主，把参数放同一侧可保证前后端不会漂移，
/// 也让"旧版请求字节 ↔ 新版请求字节"的比对（<c>tools/oracle-chat</c>）成立。
/// </para>
/// <para>
/// 🔴 <b>本文件被 <c>tools/oracle-chat</c> 原样 <c>Compile Include</c></b>，用于与旧 Provider 做逐字节比对。
/// 因此它**不得**依赖 WPF、桥接层或 <c>Yuandl.Common</c> —— 只允许 BCL + <c>Yuandl.Entity.Enums</c>
/// （后者在预言机里由旧 <c>AIPlatformType.cs</c> 提供，命名空间恰好同名）。
/// </para>
/// <para>
/// <b>实例状态</b>：<see cref="ErrorMsg"/> 是"上一次调用的错误原文"，与旧 Provider 语义相同；
/// 但旧 Provider 是 **DI 单例**，并发调用会互相覆盖这个字段。新版每次调用**新建一个实例**
/// （该类除 ErrorMsg 外无任何状态），既等价又消除了串扰 —— 旧版该问题无调用点，故无从观测。
/// </para>
/// </remarks>
internal sealed class ChatAiClient
{
    /// <summary>SSE 结束标记。</summary>
    private const string StreamDoneSign = "[DONE]";

    /// <summary>取模型列表的超时。取旧 <c>HttpClient</c> 的默认值（100 秒），保持失败时机一致。</summary>
    private static readonly TimeSpan ModelsTimeout = TimeSpan.FromSeconds(100);

    /// <summary>
    /// 共享 <see cref="HttpClient"/>。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 旧 Provider 用 <c>IHttpClientFactory</c>（同一进程复用一个 handler，连接池受益）；
    /// 这里用单例 <see cref="HttpClient"/> 达到同样效果。因为每个请求都要打**不同的**基地址，
    /// 所以不用 <c>BaseAddress</c>，一律拼绝对 URL、按请求挂 <c>Authorization</c> 头
    /// —— 单例客户端 + 按请求头正是 <c>IHttpClientFactory</c> 官方推荐的用法之一。
    /// </para>
    /// <para>
    /// 🔴 <c>Timeout = Infinite</c> 是**有意为之的修正**：<c>HttpClient.Timeout</c> 计的是
    /// 「从发起到响应体读完」的总时长，旧版默认 100 秒会在长回答流到一半时把连接掐断
    /// （<c>ResponseHeadersRead</c> 也照掐）。改为不设总超时后，流式对话只受"取消"控制；
    /// 但相应地必须自己兜住"连不上/卡住"，故显式给 <see cref="SocketsHttpHandler.ConnectTimeout"/> =
    /// 60 秒 —— 这是**严格增强**（原本能成功的照旧成功，只是不再被截断）。
    /// </para>
    /// </remarks>
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        ConnectTimeout = TimeSpan.FromSeconds(60),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    })
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };

    /// <summary>
    /// 线上 JSON 设置 —— 与旧 Provider 的 <c>JsonSerializerOptions</c> 逐项一致。
    /// </summary>
    /// <remarks>
    /// ⚠️ <b>没有</b> <c>DefaultIgnoreCondition</c>：null 会被写进请求体（旧版请求里确实带着
    /// <c>"tool_choice":null</c>）。这不是遗漏，是保真。
    /// </remarks>
    internal static readonly JsonSerializerOptions WireJson = new()
    {
        ReferenceHandler = ReferenceHandler.IgnoreCycles,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    };

    private readonly ChatAiEndpointResolver _resolve;

    /// <summary>构造客户端。</summary>
    /// <param name="resolve">平台 → 接入点的解析器（依赖倒置，便于把请求指向本地桩服务）。</param>
    public ChatAiClient(ChatAiEndpointResolver resolve) => _resolve = resolve;

    /// <summary>
    /// 最近一次调用的错误原文（旧 Provider <c>ErrorMsg</c> 的等价物）。
    /// </summary>
    /// <remarks>
    /// 成功时为 <c>""</c>；HTTP 非 2xx 时是 <c>{状态码}{响应体}</c>（旧版用
    /// <c>response.StatusCode.ToString() + result</c> 拼出来，形如
    /// <c>Unauthorized{"error":…}</c>）；请求超时是 <c>请求超时</c>。
    /// </remarks>
    public string? ErrorMsg { get; private set; }

    /// <summary>
    /// 按旧版常量装配一次对话请求体。
    /// </summary>
    /// <param name="model">模型 ID。</param>
    /// <param name="messages">上下文消息（已按旧版规则筛过、排过序）。</param>
    /// <remarks>
    /// 取值逐条对应旧 <c>ChatPageViewModel.SendMessage</c>：<c>MaxTokens = 2000</c>、
    /// <c>Temperature = 0.7</c>、<c>TopP = 0.7</c>、<c>Stream = true</c>、
    /// <c>ResponseFormat.Type = JsonObject</c>。两个惩罚项与旧版一样保持类型默认值 0。
    /// </remarks>
    internal static ChatRequest BuildRequest(string model, IEnumerable<Message> messages) => new()
    {
        Messages = [.. messages],
        Model = model,
        MaxTokens = 2000,
        Temperature = 0.7,
        TopP = 0.7,
        Stream = true,
        ResponseFormat = new ResponseFormat { Type = ChatWireModels.ResponseFormatTypes.JsonObject },
    };

    /// <summary>取指定平台的可用模型列表；失败时返回 <see langword="null"/> 并填 <see cref="ErrorMsg"/>。</summary>
    /// <param name="platform">平台。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public async Task<ModelResponse?> ListModelsAsync(
        AIPlatformType platform,
        CancellationToken cancellationToken = default)
    {
        ErrorMsg = string.Empty;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ModelsTimeout);
        try
        {
            using HttpRequestMessage request = CreateRequest(HttpMethod.Get, platform, "models");
            using HttpResponseMessage response = await Http
                .SendAsync(request, timeout.Token)
                .ConfigureAwait(false);

            string result = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                return JsonSerializer.Deserialize<ModelResponse>(result, WireJson);
            }

            // 旧版原文就是这个拼接形态，页面提示词 `${获取模型列表失败：}${ErrorMsg}` 直接吃它
            ErrorMsg = response.StatusCode + result;
            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // 旧版此处会让 TaskCanceledException 逃出去（调用方是 async void → 未处理异常、
            // 界面无任何提示）。新版把它降级成一条可展示的错误。
            ErrorMsg = "请求超时";
            return null;
        }
    }

    /// <summary>
    /// 流式对话 —— 逐片吐出增量正文。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 与旧 Provider 的差别只有一处（有意修正）：读取循环把取消令牌传给
    /// <c>ReadLineAsync(token)</c>。旧版不传，于是"停止"按钮在响应头已到达后**断不掉流**
    /// —— <c>while</c> 条件要等到下一行数据到达才会再次求值，若对端不再发数据就会一直挂着。
    /// </para>
    /// <para>
    /// 非 2xx 时**不抛异常**：按旧版把错误原文填进 <see cref="ErrorMsg"/> 后正常结束序列，
    /// 由调用方判断并覆盖消息内容（旧版正是用 <c>ErrorMsg</c> 覆盖 AI 回复的）。
    /// </para>
    /// </remarks>
    /// <param name="platform">平台。</param>
    /// <param name="model">模型 ID。</param>
    /// <param name="messages">上下文消息。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public async IAsyncEnumerable<string> StreamChatAsync(
        AIPlatformType platform,
        string model,
        IReadOnlyList<Message> messages,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ErrorMsg = string.Empty;

        string body = JsonSerializer.Serialize(BuildRequest(model, messages), WireJson);
        using HttpRequestMessage request = CreateRequest(HttpMethod.Post, platform, "chat/completions");
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await Http
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            string failure = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            ErrorMsg = response.StatusCode + failure;
            yield break;
        }

        using Stream stream = await response
            .Content.ReadAsStreamAsync(cancellationToken)
            .ConfigureAwait(false);
        using var reader = new StreamReader(stream);

        while (!reader.EndOfStream && !cancellationToken.IsCancellationRequested)
        {
            string? line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null)
            {
                continue;
            }

            if (!line.StartsWith("data: ", StringComparison.Ordinal))
            {
                continue;
            }

            string json = line[6..];
            if (IsNullOrEmptyLegacy(json) || json == StreamDoneSign)
            {
                continue;
            }

            ChatResponse? chatResponse = JsonSerializer.Deserialize<ChatResponse>(json, WireJson);
            Choice? choice = chatResponse?.Choices?.FirstOrDefault();
            if (choice is null)
            {
                continue;
            }

            string? delta = choice.Delta?.Content;
            if (!string.IsNullOrEmpty(delta))
            {
                yield return delta;
            }
        }
    }

    /// <summary>
    /// 旧 <c>ConvertHelper.IsNullOrEmpty(this object?)</c> 在**字符串入参**下的等价转录。
    /// </summary>
    /// <remarks>
    /// 旧 Provider 用 <c>json.IsNullOrEmpty()</c> 判空，而那个扩展方法的语义是
    /// 「先 <c>Trim</c>，再判空串 / 全空白 / <c>"undefined"</c> / <c>"null"</c> / <c>"{}"</c>」
    /// （<c>Yuandl.Common/Helper/ConvertHelper.cs</c>，逐行转录自更早的实现）。
    /// 直接搬过来是为了让流式循环对**同一批畸形帧**做同样的取舍 ——
    /// 换成 <c>string.IsNullOrEmpty</c> 会把 <c>" {} "</c> 这类帧送进 <c>JsonSerializer</c>，
    /// 行为就不再等价了。
    /// </remarks>
    /// <param name="value">待判定的文本。</param>
    private static bool IsNullOrEmptyLegacy(string? value) =>
        string.IsNullOrWhiteSpace(value) || value.Trim() is "undefined" or "null" or "{}";

    /// <summary>拼一个指向某平台相对路径的请求，并按旧版规则挂请求头。</summary>
    /// <param name="method">HTTP 方法。</param>
    /// <param name="platform">平台。</param>
    /// <param name="relative">相对路径，如 <c>chat/completions</c>。</param>
    private HttpRequestMessage CreateRequest(HttpMethod method, AIPlatformType platform, string relative)
    {
        ChatAiTarget target = _resolve(platform);
        var request = new HttpRequestMessage(method, new Uri(new Uri(target.BaseUrl), relative));

        if (!string.IsNullOrEmpty(target.ApiKey))
        {
            request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {target.ApiKey}");
        }

        // 旧工程只给 DeepSeek 那个 client 注册了 User-Agent（ServiceCollectionExtension.cs:118），
        // 照搬 —— 某些网关会按 UA 分流，改掉可能换来不同的限流/风控表现
        if (platform == AIPlatformType.DeepSeek)
        {
            request.Headers.TryAddWithoutValidation("User-Agent", "Yuandl.ToolsApp");
        }

        return request;
    }
}
