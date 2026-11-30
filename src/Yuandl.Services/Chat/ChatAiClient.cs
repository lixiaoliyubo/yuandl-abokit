// 【模块】src/Yuandl.Services/Chat/ChatAiClient.cs
// 【前端入口】经宿主桥接 NativeBridge.Settings、NativeBridge.Chat 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.IO;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;
using Yuandl.Entity.Enums;

namespace Yuandl.Services.Chat;

/// <summary>
/// 按平台解析接入点（基地址 + Key）。生产实现见 <see cref="ChatAiOptions.Resolve"/>。
/// </summary>
/// <param name="platform">平台。</param>
/// <returns>该平台的接入点（基地址 + API Key）；基地址始终以 <c>/</c> 结尾，Key 缺失时为空串。</returns>
internal delegate ChatAiTarget ChatAiEndpointResolver(AIPlatformType platform);

/// <summary>
/// AI 平台的 OpenAI 兼容客户端（模型列表 + 流式对话）。
/// </summary>
/// <remarks>
/// <para>
/// 只提供两个能力：<see cref="ListModelsAsync"/> 与 <see cref="StreamChatAsync"/>。
/// </para>
/// <para>
/// 🔴 <b>为什么请求体在宿主侧装配</b>：采样参数（<c>max_tokens</c> = 2000、<c>temperature</c> = 0.7、
/// <c>top_p</c> = 0.7、<c>stream</c>、<c>response_format</c> = <c>json_object</c>、
/// <c>stream_options.include_usage</c>、以及两个恒为 0 的惩罚项）都是**写死常量**，
/// 属线上协议的一部分。密钥本就在宿主，把参数放同一侧可保证前后端不会漂移，
/// 也让请求字节的比对（<c>tools/oracle-chat</c>）成立。
/// </para>
/// <para>
/// 🔴 <b>本文件被 <c>tools/oracle-chat</c> 原样 <c>Compile Include</c></b>，用于请求字节比对。
/// 因此它**不得**依赖 WPF、桥接层或 <c>Yuandl.Common</c> —— 只允许 BCL + <c>Yuandl.Entity.Enums</c>。
/// </para>
/// <para>
/// <b>实例状态</b>：<see cref="ErrorMsg"/> 是"上一次调用的错误原文"。
/// 每次调用**新建一个实例**（该类除 ErrorMsg 外无任何状态），避免并发调用互相覆盖该字段。
/// </para>
/// </remarks>
internal sealed class ChatAiClient
{
    /// <summary>
    /// SSE 结束标记。
    /// </summary>
    private const string StreamDoneSign = "[DONE]";

    /// <summary>
    /// 取模型列表的超时（100 秒）。
    /// </summary>
    private static readonly TimeSpan ModelsTimeout = TimeSpan.FromSeconds(100);

    /// <summary>
    /// 共享 <see cref="HttpClient"/>。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 用单例 <see cref="HttpClient"/> 复用 handler 与连接池。因为每个请求都要打**不同的**基地址，
    /// 所以不用 <c>BaseAddress</c>，一律拼绝对 URL、按请求挂 <c>Authorization</c> 头。
    /// </para>
    /// <para>
    /// 🔴 <c>Timeout = Infinite</c> 是**有意为之**：<c>HttpClient.Timeout</c> 计的是
    /// 「从发起到响应体读完」的总时长，默认 100 秒会在长回答流到一半时把连接掐断
    /// （<c>ResponseHeadersRead</c> 也照掐）。不设总超时后，流式对话只受"取消"控制；
    /// 但相应地必须自己兜住"连不上/卡住"，故显式给 <see cref="SocketsHttpHandler.ConnectTimeout"/> =
    /// 60 秒。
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
    /// 线上 JSON 设置。
    /// </summary>
    /// <remarks>
    /// <b>没有</b> <c>DefaultIgnoreCondition</c>：null 会被写进请求体（线上请求里确实带着
    /// <c>"tool_choice":null</c>）。这不是遗漏，是有意为之。
    /// </remarks>
    internal static readonly JsonSerializerOptions WireJson = new()
    {
        ReferenceHandler = ReferenceHandler.IgnoreCycles,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    };

    /// <summary>
    /// 平台 → 接入点（基地址 + Key）的解析器。
    /// </summary>
    private readonly ChatAiEndpointResolver _resolve;

    /// <summary>
    /// 构造客户端。
    /// </summary>
    /// <param name="resolve">平台 → 接入点的解析器（依赖倒置，便于把请求指向本地桩服务）。</param>
    public ChatAiClient(ChatAiEndpointResolver resolve) => _resolve = resolve;

    /// <summary>
    /// 最近一次调用的错误原文。
    /// </summary>
    /// <remarks>
    /// 成功时为 <c>""</c>；HTTP 非 2xx 时是 <c>{状态码}{响应体}</c>（形如
    /// <c>Unauthorized{"error":…}</c>）；请求超时是 <c>请求超时</c>。
    /// </remarks>
    public string? ErrorMsg { get; private set; }

    /// <summary>
    /// 装配一次对话请求体（写死常量）。
    /// </summary>
    /// <param name="model">模型 ID。</param>
    /// <param name="messages">上下文消息（已按规则筛过、排过序）。</param>
    /// <returns>装配好常量参数的对话请求体（尚未序列化）。</returns>
    /// <remarks>
    /// 取值：<c>MaxTokens = 2000</c>、
    /// <c>Temperature = 0.7</c>、<c>TopP = 0.7</c>、<c>Stream = true</c>、
    /// <c>ResponseFormat.Type = JsonObject</c>。两个惩罚项保持类型默认值 0。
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

    /// <summary>
    /// 取指定平台的可用模型列表；失败时返回 <see langword="null"/> 并填 <see cref="ErrorMsg"/>。
    /// </summary>
    /// <param name="platform">平台。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>模型列表；HTTP 非 2xx、超时或取消时返回 <c>null</c>，并填 <see cref="ErrorMsg"/>。</returns>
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

            // 原文就是这个拼接形态，页面提示词 `${获取模型列表失败：}${ErrorMsg}` 直接吃它
            ErrorMsg = response.StatusCode + result;
            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // 降级成一条可展示的失败（而不是让 TaskCanceledException 逃出去）。
            // 🔴 宿主不给文案：留空 ErrorMsg，由调用方按词条键渲染「超时」。
            ErrorMsg = string.Empty;
            return null;
        }
    }

    /// <summary>
    /// 流式对话 —— 逐片吐出增量正文。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 读取循环把取消令牌传给 <c>ReadLineAsync(token)</c>，
    /// 这样"停止"按钮在响应头已到达后也能立即断流
    /// （否则 <c>while</c> 条件要等到下一行数据到达才会再次求值，若对端没有后续数据就会一直挂着）。
    /// </para>
    /// <para>
    /// 非 2xx 时**不抛异常**：把错误原文填进 <see cref="ErrorMsg"/> 后正常结束序列，
    /// 由调用方判断并覆盖消息内容。
    /// </para>
    /// </remarks>
    /// <param name="platform">平台。</param>
    /// <param name="model">模型 ID。</param>
    /// <param name="messages">上下文消息。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>增量正文片段序列；非 2xx 时不产出片段，改由 <see cref="ErrorMsg"/> 携带错误原文。</returns>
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

        // 🔴 不要用 reader.EndOfStream 做循环条件：它是同步阻塞读，在 SSE 流上会占着线程等数据
        //    （CA2024）。以 ReadLineAsync 返回 null 作为流结束判据即可。
        while (!cancellationToken.IsCancellationRequested)
        {
            string? line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null)
            {
                break;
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
    /// 字符串判空（先 <c>Trim</c>，再判空串 / 全空白 / <c>"undefined"</c> / <c>"null"</c> / <c>"{}"</c>）。
    /// </summary>
    /// <remarks>
    /// 流式循环对**同一批畸形帧**做同样的取舍 ——
    /// 换成 <c>string.IsNullOrEmpty</c> 会把 <c>" {} "</c> 这类帧送进 <c>JsonSerializer</c>。
    /// </remarks>
    /// <param name="value">待判定的文本。</param>
    /// <returns>空白、<c>undefined</c>、<c>null</c>、<c>{}</c> 之一时返回 <c>true</c>（视为可跳过的畸形帧）。</returns>
    private static bool IsNullOrEmptyLegacy(string? value) =>
        string.IsNullOrWhiteSpace(value) || value.Trim() is "undefined" or "null" or "{}";

    /// <summary>
    /// 拼一个指向某平台相对路径的请求，并按规则挂请求头。
    /// </summary>
    /// <param name="method">HTTP 方法。</param>
    /// <param name="platform">平台。</param>
    /// <param name="relative">相对路径，如 <c>chat/completions</c>。</param>
    /// <returns>已挂好 <c>Authorization</c>（Key 非空时）与 DeepSeek 专用 <c>User-Agent</c> 的请求对象。</returns>
    private HttpRequestMessage CreateRequest(HttpMethod method, AIPlatformType platform, string relative)
    {
        ChatAiTarget target = _resolve(platform);
        var request = new HttpRequestMessage(method, new Uri(new Uri(target.BaseUrl), relative));

        if (!string.IsNullOrEmpty(target.ApiKey))
        {
            request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {target.ApiKey}");
        }

        // 只给 DeepSeek 挂 User-Agent —— 某些网关会按 UA 分流，改掉可能换来不同的限流/风控表现
        if (platform == AIPlatformType.DeepSeek)
        {
            request.Headers.TryAddWithoutValidation("User-Agent", "Yuandl.ToolsApp");
        }

        return request;
    }
}
