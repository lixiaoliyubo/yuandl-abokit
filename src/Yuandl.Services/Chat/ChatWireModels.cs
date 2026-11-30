// 【模块】src/Yuandl.Services/Chat/ChatWireModels.cs
// 【前端入口】经宿主桥接 NativeBridge.Ai、FileBridge、HostEventHub、NativeBridge 暴露 —— 前端 hostApi.native.*、hostApi.file.*（Yuandl.Web/src/api/host.ts）
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Yuandl.Services.Chat;

/// <summary>
/// 「AI 助手」页与各家 OpenAI 兼容接口之间的**线上模型**（wire models）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么这些类型不放在 <c>Yuandl.Entity</c></b>：它们不是数据库实体，也不进 <c>AppTableRegistry</c>
/// 白名单；它们是"发给 AI 平台 / 从 AI 平台收回"的 HTTP 报文形状。放这里还有一个工程性理由：
/// <c>tools/oracle-chat</c> 需要把这些文件<b>原样 <c>Compile Include</c></b> 进预言机
/// 做逐字节比对，因此它们必须零 WPF / 零桥接依赖。
/// </para>
/// <para>
/// 🔴 <b>逐字节保真的三处细节</b>（不得"顺手清理"）：
/// <list type="number">
///   <item>序列化选项 <c>PropertyNamingPolicy = SnakeCaseLower</c> + <c>IgnoreCycles</c> +
///         <c>UnicodeRanges.All</c> 编码器，与原实现完全一致；</item>
///   <item>没有 <c>DefaultIgnoreCondition</c> → <b>null 也会被写出去</b>，
///         所以请求体里确实带着 <c>"tool_choice":null</c>；</item>
///   <item>属性声明顺序 = JSON 输出顺序，改顺序会让 <c>tools/oracle-chat</c> 的逐字节比对失败
///         （虽然服务端不在意顺序，但比对门槛高一点更省心）。</item>
/// </list>
/// </para>
/// </remarks>
public static class ChatWireModels
{
    /// <summary>
    /// 线上模型常量 —— 存储所有可用的 AI 聊天模型标识符。
    /// </summary>
    public static class ChatAllModel
    {
        /// <summary>
        /// 默认聊天模型。
        /// </summary>
        public const string ChatModel = "deepseek-chat";

        /// <summary>
        /// 推理模型。
        /// </summary>
        public const string ReasonerModel = "deepseek-reasoner";

        /// <summary>
        /// Gitee 平台 DeepSeek Coder 模型。
        /// </summary>
        public const string GiteeDeepseekCoderModel = "deepseek-coder-33B-instruct";

        /// <summary>
        /// Gitee 平台 Qwen2.5 模型。
        /// </summary>
        public const string GiteeQwen25Model = "Qwen2.5-72B-Instruct";

        /// <summary>
        /// Gitee 平台 Qwen2.5 Coder 模型。
        /// </summary>
        public const string GiteeQwen2CoderModel = "Qwen2.5-Coder-32B-Instruct";
    }

    /// <summary>
    /// 响应格式类型常量。
    /// </summary>
    public static class ResponseFormatTypes
    {
        /// <summary>
        /// 文本格式。
        /// </summary>
        public const string Text = "text";

        /// <summary>
        /// JSON 对象格式。
        /// </summary>
        public const string JsonObject = "json_object";
    }
}

/// <summary>
/// 一条对话消息（请求与响应共用）。
/// </summary>
public sealed class Message
{
    /// <summary>
    /// 角色：<c>system</c> / <c>user</c> / <c>assistant</c>。
    /// </summary>
    [JsonPropertyName("role")]
    public string? Role { get; set; }

    /// <summary>
    /// 内容。
    /// </summary>
    [JsonPropertyName("content")]
    public string? Content { get; set; }
}

/// <summary>
/// 请求的 <c>response_format</c> 段。
/// </summary>
public sealed class ResponseFormat
{
    /// <summary>
    /// <c>text</c> 或 <c>json_object</c>。
    /// </summary>
    [JsonPropertyName("type")]
    public string Type { get; set; } = ChatWireModels.ResponseFormatTypes.Text;
}

/// <summary>
/// 请求的 <c>stream_options</c> 段。
/// </summary>
public sealed class StreamOptions
{
    /// <summary>
    /// 流式响应末尾是否附一条用量帧。
    /// </summary>
    [JsonPropertyName("include_usage")]
    public bool IncludeUsage { get; set; } = true;
}

/// <summary>
/// <c>chat/completions</c> 的请求体。
/// </summary>
/// <remarks>
/// 属性顺序见 <see cref="ChatWireModels"/> 的类注释。
/// <c>Stop</c> / <c>Tools</c> / <c>Logprobs</c> / <c>TopLogprobs</c> 不在此模型中
/// （它们从未被序列化过）。
/// </remarks>
public sealed class ChatRequest
{
    /// <summary>
    /// 消息列表。
    /// </summary>
    [JsonPropertyName("messages")]
    public List<Message> Messages { get; set; } = [];

    /// <summary>
    /// 模型 ID。
    /// </summary>
    [JsonPropertyName("model")]
    public string Model { get; set; } = ChatWireModels.ChatAllModel.ChatModel;

    /// <summary>
    /// 频率惩罚（-2.0 ~ 2.0）。
    /// </summary>
    [JsonPropertyName("frequency_penalty")]
    public double FrequencyPenalty { get; set; }

    /// <summary>
    /// 单次请求最大生成 token 数。
    /// </summary>
    [JsonPropertyName("max_tokens")]
    public long MaxTokens { get; set; } = 4096;

    /// <summary>
    /// 存在惩罚（-2.0 ~ 2.0）。
    /// </summary>
    [JsonPropertyName("presence_penalty")]
    public double PresencePenalty { get; set; }

    /// <summary>
    /// 响应格式。
    /// </summary>
    [JsonPropertyName("response_format")]
    public ResponseFormat? ResponseFormat { get; set; }

    /// <summary>
    /// 是否 SSE 流式返回。
    /// </summary>
    [JsonPropertyName("stream")]
    public bool Stream { get; set; }

    /// <summary>
    /// 工具选择（恒为 <c>null</c>，但照旧发出去）。
    /// </summary>
    [JsonPropertyName("tool_choice")]
    public JsonElement? ToolChoice { get; set; }

    /// <summary>
    /// 流式选项。
    /// </summary>
    [JsonPropertyName("stream_options")]
    public StreamOptions? StreamOptions { get; set; } = new();

    /// <summary>
    /// 采样温度（0 ~ 2）。
    /// </summary>
    [JsonPropertyName("temperature")]
    public double Temperature { get; set; } = 1;

    /// <summary>
    /// 核采样阈值。
    /// </summary>
    [JsonPropertyName("top_p")]
    public double TopP { get; set; } = 1;
}

/// <summary>
/// AI 接口的响应体。
/// </summary>
/// <remarks>
/// 只保留**会被读取**的字段。<c>Logprobs</c> / <c>Content</c> / <c>TopLogprobs</c>
/// 不在此模型中：请求体从不索取 <c>logprobs</c>，其反序列化分支永不触发；
/// 且对数概率若声明成 <c>ulong</c>（实际值是负数），真收到会当场抛 <c>JsonException</c>。
/// </remarks>
public sealed class ChatResponse
{
    /// <summary>
    /// 响应 ID。
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    /// <summary>
    /// 对象类型。
    /// </summary>
    [JsonPropertyName("object")]
    public string? Object { get; set; }

    /// <summary>
    /// 创建时间戳。
    /// </summary>
    [JsonPropertyName("created")]
    public long Created { get; set; }

    /// <summary>
    /// 模型名称。
    /// </summary>
    [JsonPropertyName("model")]
    public string? Model { get; set; }

    /// <summary>
    /// 系统指纹。
    /// </summary>
    [JsonPropertyName("system_fingerprint")]
    public string? SystemFingerprint { get; set; }

    /// <summary>
    /// 候选列表。
    /// </summary>
    [JsonPropertyName("choices")]
    public List<Choice>? Choices { get; set; }

    /// <summary>
    /// 用量统计。
    /// </summary>
    [JsonPropertyName("usage")]
    public Usage? Usage { get; set; }
}

/// <summary>
/// 一个候选（流式帧里承载增量）。
/// </summary>
public sealed class Choice
{
    /// <summary>
    /// 非流式响应时的完整消息。
    /// </summary>
    [JsonPropertyName("message")]
    public Message? Message { get; set; }

    /// <summary>
    /// 结束原因。
    /// </summary>
    [JsonPropertyName("finish_reason")]
    public string? FinishReason { get; set; }

    /// <summary>
    /// 序号。
    /// </summary>
    [JsonPropertyName("index")]
    public int Index { get; set; }

    /// <summary>
    /// 补全接口（非对话）的文本。
    /// </summary>
    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;

    /// <summary>
    /// 流式响应的**增量**消息 —— 页面追加的就是它的 <c>content</c>。
    /// </summary>
    [JsonPropertyName("delta")]
    public Message? Delta { get; set; }
}

/// <summary>
/// 用量统计。
/// </summary>
public sealed class Usage
{
    /// <summary>
    /// 补全 token 数。
    /// </summary>
    [JsonPropertyName("completion_tokens")]
    public int CompletionTokens { get; set; }

    /// <summary>
    /// 提示 token 数。
    /// </summary>
    [JsonPropertyName("prompt_tokens")]
    public int PromptTokens { get; set; }

    /// <summary>
    /// 命中缓存的提示 token 数。
    /// </summary>
    [JsonPropertyName("prompt_cache_hit_tokens")]
    public int PromptCacheHitTokens { get; set; }

    /// <summary>
    /// 未命中缓存的提示 token 数。
    /// </summary>
    [JsonPropertyName("prompt_cache_miss_tokens")]
    public int PromptCacheMissTokens { get; set; }

    /// <summary>
    /// 总 token 数。
    /// </summary>
    [JsonPropertyName("total_tokens")]
    public int TotalTokens { get; set; }

    /// <summary>
    /// 提示 token 细分。
    /// </summary>
    [JsonPropertyName("prompt_tokens_details")]
    public CompletionTokensDetails? Details { get; set; }

    /// <summary>
    /// 提示 token 细分。
    /// </summary>
    public sealed class CompletionTokensDetails
    {
        /// <summary>
        /// 推理 token 数。
        /// </summary>
        [JsonPropertyName("reasoning_tokens")]
        public int ReasoningTokens { get; set; }

        /// <summary>
        /// 缓存命中 token 数。
        /// </summary>
        [JsonPropertyName("cached_tokens")]
        public int CachedTokens { get; set; }
    }
}

/// <summary>
/// <c>GET models</c> 的响应体。
/// </summary>
public sealed class ModelResponse
{
    /// <summary>
    /// 对象类型。
    /// </summary>
    [JsonPropertyName("object")]
    public string Object { get; set; } = string.Empty;

    /// <summary>
    /// 模型列表。
    /// </summary>
    [JsonPropertyName("data")]
    public List<ModelInfo> Data { get; set; } = [];
}

/// <summary>
/// 单个模型条目。
/// </summary>
public sealed class ModelInfo
{
    /// <summary>
    /// 模型 ID —— 界面下拉框显示的就是它。
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    /// <summary>
    /// 对象类型。
    /// </summary>
    [JsonPropertyName("object")]
    public string? Object { get; set; }

    /// <summary>
    /// 归属方。
    /// </summary>
    [JsonPropertyName("owned_by")]
    public string? OwnedBy { get; set; }
}

/// <summary>
/// 前端发来的一次发送请求（桥接参数只支持字符串，故整体是一个 JSON 串）。
/// </summary>
/// <remarks>
/// 🔴 只带「平台 + 模型 + 上下文消息」三项：采样参数（<c>max_tokens</c> / <c>temperature</c> /
/// <c>top_p</c> / <c>response_format</c> / <c>stream_options</c>）由宿主按写死常量统一装配
/// —— 它们与"密钥在宿主"同属线上协议，放一处则不可能前后端漂移。
/// </remarks>
public sealed class ChatSendInput
{
    /// <summary>
    /// 平台名（<c>AIPlatformType</c> 的成员名）。
    /// </summary>
    public string? Platform { get; set; }

    /// <summary>
    /// 模型 ID。
    /// </summary>
    public string? Model { get; set; }

    /// <summary>
    /// 上下文消息（已按规则筛过、排过序）。
    /// </summary>
    public List<Message> Messages { get; set; } = [];
}

/// <summary>
/// 某个 AI 平台的接入点（基地址 + 令牌）。
/// </summary>
/// <param name="BaseUrl">以 <c>/</c> 结尾的基地址，如 <c>https://api.deepseek.com/v1/</c>。</param>
/// <param name="ApiKey">API Key；为空表示该平台不带 <c>Authorization</c> 头（DeepSeek 即如此）。</param>
public sealed record ChatAiTarget(string BaseUrl, string ApiKey);
