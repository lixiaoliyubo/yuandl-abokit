using System.Text;
using ChatOracle;
using LegacyEntity = Yuandl.Entity.ExtModels;
using LegacyProvider = Yuandl.Extensions.Services;
using NewChat = Yuandl.DevTools.Services.Chat;
using Yuandl.Entity.Enums;

namespace ChatOracle;

/// <summary>
/// 「AI 助手」线上协议预言机 —— 用同一个本地桩服务驱动**旧实现本人**与**新实现**，逐项比对。
/// </summary>
/// <remarks>
/// 比对的四档（对应 README 的可信度口径）：
/// <list type="number">
///   <item><b>逐字节</b>：<c>POST chat/completions</c> 的请求体字节、请求头（Content-Type / Authorization / User-Agent）；</item>
///   <item><b>逐字节</b>：<c>GET models</c> 的请求路径与其响应映射出的 (Id, Object, OwnedBy) 三元组；</item>
///   <item><b>语义</b>：SSE 各帧解析出的非空正文片段序列 + 拼接结果（含畸形帧、空增量、[DONE]）；</item>
///   <item><b>语义</b>：非 2xx 时的 <c>ErrorMsg</c> 原文（页面会把整段替换进消息里，改一个字都能看出来）。</item>
/// </list>
/// 另有第五项**已知有意差异**（对数概率帧）：旧模型把 <c>logprob</c> 声明成 <c>ulong</c>，
/// 而真实帧里是负数，旧版会在这一帧当场抛异常；新版不映射该字段，因而能正常收完。
/// 这一项只做**事实陈述**（谁抛谁不抛），不计入失败 —— 它正是被登记的那处放宽。
/// </remarks>
internal static class Program
{
    /// <summary>GiteeAI 的假 Key（桩服务不校验，只为比对请求头）。</summary>
    private const string TestKey = "test-key-1234567890";

    private const string UserText = "你好，介绍一下你自己";

    private const string ModelId = "Qwen2.5-Coder-32B-Instruct";

    private static readonly List<string> Problems = [];

    private static async Task<int> Main()
    {
        try
        {
            Console.OutputEncoding = Encoding.UTF8;
        }
        catch (Exception)
        {
            // 输出被重定向到非控制台时该赋值会失败；只是中文显示问题，不该中断比对
        }

        Console.WriteLine("== AI 助手线上协议：旧实现 ↔ 新实现 逐字节比对 ==");
        Console.WriteLine();

        await CheckStreamingAsync();
        await CheckModelListAsync();
        await CheckErrorStatusAsync();
        await CheckMalformedFramesAsync();
        await CheckDeepSeekUserAgentAsync();
        await CheckLogprobsFrameAsync();

        Console.WriteLine();
        if (Problems.Count == 0)
        {
            Console.WriteLine("全部一致 ✅（差异集合为空）");
            return 0;
        }

        Console.WriteLine($"发现 {Problems.Count} 处不一致 ❌");
        foreach (string problem in Problems)
        {
            Console.WriteLine("  · " + problem);
        }

        return 1;
    }

    // -----------------------------------------------------------------------
    // 场景 1：正常流式回复 —— 请求体逐字节 + 帧解析序列
    // -----------------------------------------------------------------------

    private static async Task CheckStreamingAsync()
    {
        Section("场景 1／正常流式回复：请求字节与逐帧解析");

        // 帧序列刻意混入：空 content、无 content 的 delta、空 choices、用量帧、被注释行
        string[] frames =
        [
            "data: {\"id\":\"c1\",\"object\":\"chat.completion.chunk\",\"created\":1,\"model\":\"m\",\"choices\":[{\"index\":0,\"delta\":{\"role\":\"assistant\",\"content\":\"\"},\"finish_reason\":null}]}\n",
            "data: {\"id\":\"c1\",\"choices\":[{\"index\":0,\"delta\":{\"content\":\"你好\"}}]}\n",
            "\n",
            ": keep-alive\n",
            "data: {\"id\":\"c1\",\"choices\":[{\"index\":0,\"delta\":{\"content\":\"，\"}}]}\n",
            "data: {\"id\":\"c1\",\"choices\":[{\"index\":0,\"delta\":{\"content\":\"世界\"},\"finish_reason\":\"stop\"}]}\n",
            "data: {\"id\":\"c1\",\"choices\":[],\"usage\":{\"prompt_tokens\":11,\"completion_tokens\":7,\"total_tokens\":18}}\n",
            "data: [DONE]\n",
            "data: {\"id\":\"c1\",\"choices\":[{\"index\":0,\"delta\":{\"content\":\"不会被读到\"}}]}\n",
        ];

        using var server = new StubServer(request =>
            request.Path.EndsWith("/chat/completions", StringComparison.Ordinal)
                ? StubResponse.EventStream(3, frames)
                : StubResponse.Json(404, "Not Found", "{}"));

        (string legacyText, List<string> legacyPieces) = await RunLegacyAsync(server, AIPlatformType.GiteeAI, TestKey);
        (string modernText, List<string> modernPieces) = await RunModernAsync(server, TestKey);

        List<CapturedRequest> posts = [.. server.Requests.Where(r => r.Method == "POST")];
        if (posts.Count != 2)
        {
            Problem($"期望捕获 2 个 POST，实际 {posts.Count}");
            return;
        }

        Equal("POST 路径", posts[0].Path, posts[1].Path);
        Equal("Content-Type", posts[0].ContentType, posts[1].ContentType);
        Equal("Authorization", posts[0].Authorization, posts[1].Authorization);
        Equal("User-Agent", posts[0].UserAgent, posts[1].UserAgent);
        Equal("请求体长度", posts[0].Body.Length, posts[1].Body.Length);
        Equal("请求体字节", Encoding.UTF8.GetString(posts[0].Body), Encoding.UTF8.GetString(posts[1].Body));

        Equal("正文片段序列", string.Join(" | ", legacyPieces), string.Join(" | ", modernPieces));
        Equal("拼接结果", legacyText, modernText);

        Console.WriteLine($"    请求体（{posts[0].Body.Length} 字节）：{Encoding.UTF8.GetString(posts[0].Body)}");
        Console.WriteLine($"    正文片段：{legacyPieces.Count} 片 →「{legacyText}」");
    }

    // -----------------------------------------------------------------------
    // 场景 2：模型列表
    // -----------------------------------------------------------------------

    private static async Task CheckModelListAsync()
    {
        Section("场景 2／模型列表：请求路径与映射字段");

        const string modelsJson =
            "{\"object\":\"list\",\"data\":["
            + "{\"id\":\"Qwen2.5-Coder-32B-Instruct\",\"object\":\"model\",\"owned_by\":\"gitee\"},"
            + "{\"id\":\"deepseek-chat\",\"object\":\"model\",\"owned_by\":\"gitee-ai\"},"
            + "{\"id\":\"Qwen2.5-72B-Instruct\",\"object\":\"model\"}]}";

        using var server = new StubServer(request =>
            request.Path.EndsWith("/models", StringComparison.Ordinal)
                ? StubResponse.Json(200, "OK", modelsJson)
                : StubResponse.Json(404, "Not Found", "{}"));

        string legacySummary = await RunLegacyModelsAsync(server, TestKey);
        string modernSummary = await RunModernModelsAsync(server, TestKey);

        List<CapturedRequest> gets = [.. server.Requests.Where(r => r.Method == "GET")];
        if (gets.Count != 2)
        {
            Problem($"期望捕获 2 个 GET，实际 {gets.Count}");
            return;
        }

        Equal("GET 路径", gets[0].Path, gets[1].Path);
        Equal("Authorization", gets[0].Authorization, gets[1].Authorization);
        Equal("模型映射结果", legacySummary, modernSummary);

        Console.WriteLine($"    模型映射：{legacySummary}");
    }

    // -----------------------------------------------------------------------
    // 场景 3：非 2xx —— ErrorMsg 原文
    // -----------------------------------------------------------------------

    private static async Task CheckErrorStatusAsync()
    {
        Section("场景 3／非 2xx：错误原文与「零正文」");

        const string errorJson = "{\"error\":{\"message\":\"invalid api key\",\"type\":\"auth\"}}";

        using var server = new StubServer(_ => StubResponse.Json(401, "Unauthorized", errorJson));

        (string legacyText, List<string> legacyPieces, string legacyError) =
            await RunLegacyWithErrorAsync(server, TestKey);
        (string modernText, List<string> modernPieces, string modernError) =
            await RunModernWithErrorAsync(server, TestKey);

        Equal("ErrorMsg", legacyError, modernError);
        Equal("正文片段数", legacyPieces.Count, modernPieces.Count);
        Equal("拼接结果", legacyText, modernText);

        // 页面会把 ErrorMsg 整段替换进消息里，所以它必须真的带上状态码与响应体
        Contains("ErrorMsg 含状态码", legacyError, "Unauthorized");
        Contains("ErrorMsg 含响应体", legacyError, "invalid api key");

        Console.WriteLine($"    ErrorMsg：{legacyError}");
    }

    // -----------------------------------------------------------------------
    // 场景 4：畸形帧 —— "空"的判定口径
    // -----------------------------------------------------------------------

    private static async Task CheckMalformedFramesAsync()
    {
        Section("场景 4／畸形帧：{} / 空 / null / 无 data 前缀");

        string[] frames =
        [
            "data: {}\n",
            "data: \n",
            "data:\n",
            "data: null\n",
            "data:   \n",
            "data: {\"choices\":null}\n",
            "data: {\"choices\":[{\"index\":0,\"delta\":{}}]}\n",
            "data: {\"choices\":[{\"index\":0,\"delta\":{\"content\":null}}]}\n",
            "data: {\"choices\":[{\"index\":0,\"delta\":{\"content\":\"保留我\"}}]}\n",
            "data: [DONE]\n",
        ];

        using var server = new StubServer(_ => StubResponse.EventStream(1, frames));

        (string legacyText, List<string> legacyPieces) = await RunLegacyAsync(server, AIPlatformType.GiteeAI, TestKey);
        (string modernText, List<string> modernPieces) = await RunModernAsync(server, TestKey);

        Equal("正文片段序列", string.Join(" | ", legacyPieces), string.Join(" | ", modernPieces));
        Equal("拼接结果", legacyText, modernText);
        Equal("存活片段数", 1, legacyPieces.Count);

        Console.WriteLine($"    存活片段：{legacyPieces.Count} 片 →「{legacyText}」");
    }

    // -----------------------------------------------------------------------
    // 场景 5：平台条件请求头（DeepSeek 专属 User-Agent）
    // -----------------------------------------------------------------------

    private static async Task CheckDeepSeekUserAgentAsync()
    {
        Section("场景 5／DeepSeek 专属 User-Agent，以及无 Key 时不发 Authorization");

        using var server = new StubServer(_ => StubResponse.EventStream(1, "data: [DONE]\n"));

        // Key 传空串：旧版 DI 注册根本没给 DeepSeek 配 Key，这里复现那个形态
        await RunLegacyAsync(server, AIPlatformType.DeepSeek, string.Empty);
        await RunModernAsync(server, string.Empty, AIPlatformType.DeepSeek);

        List<CapturedRequest> posts = [.. server.Requests.Where(r => r.Method == "POST")];
        if (posts.Count != 2)
        {
            Problem($"期望捕获 2 个 POST，实际 {posts.Count}");
            return;
        }

        Equal("User-Agent", posts[0].UserAgent, posts[1].UserAgent);
        Equal("Authorization", posts[0].Authorization, posts[1].Authorization);
        Equal("无 Key 时 Authorization 为空", string.Empty, posts[1].Authorization);
        Equal("DeepSeek 的 User-Agent", "Yuandl.ToolsApp", posts[1].UserAgent);

        Console.WriteLine($"    User-Agent：{(posts[1].UserAgent.Length == 0 ? "(无)" : posts[1].UserAgent)}");
    }

    // -----------------------------------------------------------------------
    // 场景 6：对数概率帧 —— 已知有意差异（只陈述，不计失败）
    // -----------------------------------------------------------------------

    private static async Task CheckLogprobsFrameAsync()
    {
        Section("场景 6／对数概率帧：**已知有意差异**（新版不再映射该字段）");

        // 真实帧里的 logprob 是负数，而旧模型把它声明成 ulong
        string[] frames =
        [
            "data: {\"choices\":[{\"index\":0,\"delta\":{\"content\":\"A\"},\"logprobs\":{\"content\":[{\"token\":\"A\",\"logprob\":-0.5,\"bytes\":[65]}]}}]}\n",
            "data: [DONE]\n",
        ];

        using var server = new StubServer(_ => StubResponse.EventStream(1, frames));

        string legacyOutcome;
        try
        {
            (string text, _) = await RunLegacyAsync(server, AIPlatformType.GiteeAI, TestKey);
            legacyOutcome = $"正常收完「{text}」";
        }
        catch (Exception ex)
        {
            legacyOutcome = $"抛 {ex.GetType().Name}";
        }

        string modernOutcome;
        try
        {
            (string text, _) = await RunModernAsync(server, TestKey);
            modernOutcome = $"正常收完「{text}」";
        }
        catch (Exception ex)
        {
            modernOutcome = $"抛 {ex.GetType().Name}";
            Problem("新版在含 logprobs 的帧上抛异常 —— 本应容忍（该字段已被有意移除）");
        }

        Console.WriteLine($"    旧实现：{legacyOutcome}");
        Console.WriteLine($"    新实现：{modernOutcome}");
        Console.WriteLine("    → 该差异已登记（README §6.53 保留怪癖／有意放宽表）");
    }

    // -----------------------------------------------------------------------
    // 驱动两侧实现
    // -----------------------------------------------------------------------

    /// <summary>用旧 Provider 跑一次流式对话（按旧 VM 的写法装配请求）。</summary>
    /// <remarks>
    /// 请求参数逐条对应旧 <c>ChatPageViewModel.SendMessage</c>（<c>:241-253</c>）：
    /// <c>MaxTokens = 2000</c>、<c>Temperature = 0.7</c>、<c>TopP = 0.7</c>、<c>Stream = true</c>、
    /// <c>ResponseFormat.Type = JsonObject</c>，两个惩罚项保持默认 0。
    /// 这几行是"新实现该发什么"的**唯一人工转录点**，也是本预言机唯一没有自动对齐的地方。
    /// </remarks>
    private static async Task<(string Text, List<string> Pieces)> RunLegacyAsync(
        StubServer server,
        AIPlatformType platform,
        string apiKey)
    {
        var provider = new LegacyProvider.ChatAIProvider(new StubHttpClientFactory(server.BaseUrl, apiKey));
        var request = new LegacyEntity.ChatRequest
        {
            Messages = [new LegacyEntity.Message { Role = "user", Content = UserText }],
            MaxTokens = 2000,
            Temperature = 0.7,
            TopP = 0.7,
            Stream = true,
            ResponseFormat = new LegacyEntity.ResponseFormat { Type = LegacyEntity.ResponseFormatTypes.JsonObject },
            Model = ModelId,
        };

        var pieces = new List<string>();
        var text = new StringBuilder();
        await foreach (LegacyEntity.Choice choice in provider.ChatStreamAsync(platform, request, CancellationToken.None))
        {
            string content = choice.Delta?.Content;
            text.Append(content);
            if (!string.IsNullOrEmpty(content))
            {
                pieces.Add(content);
            }
        }

        return (text.ToString(), pieces);
    }

    /// <summary>用旧 Provider 跑一次流式对话，并把 <c>ErrorMsg</c> 一并带出。</summary>
    private static async Task<(string Text, List<string> Pieces, string Error)> RunLegacyWithErrorAsync(
        StubServer server,
        string apiKey)
    {
        var provider = new LegacyProvider.ChatAIProvider(new StubHttpClientFactory(server.BaseUrl, apiKey));
        var request = new LegacyEntity.ChatRequest
        {
            Messages = [new LegacyEntity.Message { Role = "user", Content = UserText }],
            Model = ModelId,
        };

        var pieces = new List<string>();
        var text = new StringBuilder();
        await foreach (LegacyEntity.Choice choice in provider.ChatStreamAsync(
            AIPlatformType.GiteeAI, request, CancellationToken.None))
        {
            text.Append(choice.Delta?.Content);
            if (!string.IsNullOrEmpty(choice.Delta?.Content))
            {
                pieces.Add(choice.Delta!.Content!);
            }
        }

        return (text.ToString(), pieces, provider.ErrorMsg ?? string.Empty);
    }

    /// <summary>用旧 Provider 取一次模型列表，输出与新版可比的摘要串。</summary>
    private static async Task<string> RunLegacyModelsAsync(StubServer server, string apiKey)
    {
        var provider = new LegacyProvider.ChatAIProvider(new StubHttpClientFactory(server.BaseUrl, apiKey));
        LegacyEntity.ModelResponse? response = await provider.ListModelsAsync(AIPlatformType.GiteeAI, CancellationToken.None);

        return response is null
            ? $"(null) ErrorMsg={provider.ErrorMsg}"
            : string.Join(" ; ", response.Data.Select(model =>
                $"{model.Id}|{model.Object}|{(model.OwnedBy ?? "(null)")}"));
    }

    /// <summary>用新客户端跑一次流式对话。</summary>
    private static async Task<(string Text, List<string> Pieces)> RunModernAsync(
        StubServer server,
        string apiKey,
        AIPlatformType platform = AIPlatformType.GiteeAI)
    {
        var client = new NewChat.ChatAiClient(_ => new NewChat.ChatAiTarget(server.BaseUrl, apiKey));

        var pieces = new List<string>();
        var text = new StringBuilder();
        await foreach (string piece in client.StreamChatAsync(
            platform,
            ModelId,
            [new NewChat.Message { Role = "user", Content = UserText }],
            CancellationToken.None))
        {
            text.Append(piece);
            pieces.Add(piece);
        }

        return (text.ToString(), pieces);
    }

    /// <summary>用新客户端跑一次流式对话，并把 <c>ErrorMsg</c> 一并带出。</summary>
    private static async Task<(string Text, List<string> Pieces, string Error)> RunModernWithErrorAsync(
        StubServer server,
        string apiKey)
    {
        (string text, List<string> pieces) = await RunModernAsync(server, apiKey);
        var client = new NewChat.ChatAiClient(_ => new NewChat.ChatAiTarget(server.BaseUrl, apiKey));
        await foreach (string _ in client.StreamChatAsync(
            AIPlatformType.GiteeAI,
            ModelId,
            [new NewChat.Message { Role = "user", Content = UserText }],
            CancellationToken.None))
        {
            // 这里只关心 ErrorMsg，正文片段由上面那次提供
        }

        return (text, pieces, client.ErrorMsg ?? string.Empty);
    }

    /// <summary>用新客户端取一次模型列表，输出与旧版可比的摘要串。</summary>
    private static async Task<string> RunModernModelsAsync(StubServer server, string apiKey)
    {
        var client = new NewChat.ChatAiClient(_ => new NewChat.ChatAiTarget(server.BaseUrl, apiKey));
        NewChat.ModelResponse? response = await client.ListModelsAsync(AIPlatformType.GiteeAI, CancellationToken.None);

        return response is null
            ? $"(null) ErrorMsg={client.ErrorMsg}"
            : string.Join(" ; ", response.Data.Select(model =>
                $"{model.Id}|{model.Object}|{(model.OwnedBy ?? "(null)")}"));
    }

    // -----------------------------------------------------------------------
    // 断言
    // -----------------------------------------------------------------------

    private static void Section(string title)
    {
        Console.WriteLine(title);
    }

    private static void Equal<T>(string label, T expected, T actual)
    {
        if (EqualityComparer<T>.Default.Equals(expected, actual))
        {
            Console.WriteLine($"    ✓ {label}");
            return;
        }

        Problem($"{label} 不一致：旧=「{expected}」 新=「{actual}」");
    }

    private static void Contains(string label, string haystack, string needle)
    {
        if (haystack?.Contains(needle, StringComparison.Ordinal) == true)
        {
            Console.WriteLine($"    ✓ {label}");
            return;
        }

        Problem($"{label}：在「{haystack}」里找不到「{needle}」");
    }

    private static void Problem(string message)
    {
        Console.WriteLine($"    ✗ {message}");
        Problems.Add(message);
    }
}

/// <summary>把桩服务的基地址与假 Key 包装成旧 Provider 需要的 <see cref="IHttpClientFactory"/>。</summary>
/// <remarks>
/// 旧工程用 <c>services.AddHttpClient("GiteeAI", …)</c> 给每个平台配 BaseAddress 与 Authorization，
/// 这里等价地手工造一个（<c>IHttpClientFactory</c> 的契约就一条：给名字、还 <see cref="HttpClient"/>）。
/// </remarks>
internal sealed class StubHttpClientFactory : IHttpClientFactory
{
    private readonly string _baseUrl;
    private readonly string _apiKey;

    public StubHttpClientFactory(string baseUrl, string apiKey)
    {
        _baseUrl = baseUrl;
        _apiKey = apiKey;
    }

    /// <inheritdoc />
    public HttpClient CreateClient(string name)
    {
        var client = new HttpClient { BaseAddress = new Uri(_baseUrl) };
        if (!string.IsNullOrEmpty(_apiKey))
        {
            client.DefaultRequestHeaders.Add("Authorization", $"Bearer {_apiKey}");
        }

        // 旧工程只给 DeepSeek 那个 client 注册了 User-Agent
        if (string.Equals(name, "DeepSeek", StringComparison.Ordinal))
        {
            client.DefaultRequestHeaders.Add("User-Agent", "Yuandl.ToolsApp");
        }

        return client;
    }
}
