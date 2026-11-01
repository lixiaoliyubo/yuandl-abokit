// 【模块】Yuandl.Services/Ai/AiToolService.cs
// 【前端入口】经宿主桥接 NativeBridge.Ai 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Runtime.CompilerServices;
using Yuandl.Entity.Enums;
using Yuandl.Services.Chat;

namespace Yuandl.Services.Ai;

/// <summary>
/// 多轮追问里的一条历史消息。
/// </summary>
public sealed class AiHistoryMessage
{
    /// <summary>
    /// 角色：<c>user</c> / <c>assistant</c>。
    /// </summary>
    public string? Role { get; set; }

    /// <summary>
    /// 该轮的正文（助手侧是模型上一次的原始输出）。
    /// </summary>
    public string? Content { get; set; }
}

/// <summary>
/// 一次 AI 工具请求（前端 <c>hostApi.ai.start</c> 的入参）。
/// </summary>
/// <remarks>
/// 🔴 <b>不含任何采样参数</b>：<c>max_tokens</c> / <c>temperature</c> / <c>response_format</c>
/// 由 <c>ChatAiClient.BuildRequest</c> 按写死常量装配 —— 与「密钥留在宿主」同属线上协议，
/// 放两处必然漂移（详见 <see cref="ChatAiClient"/> 的类注释）。
/// </remarks>
public sealed class AiToolInput
{
    /// <summary>
    /// 工具名（<c>codeReview</c> / <c>regex</c> / <c>diagnose</c> / <c>sqlOptimize</c> / <c>explain</c>）。
    /// </summary>
    public string? Tool { get; set; }

    /// <summary>
    /// 平台名（<see cref="AIPlatformType"/> 的成员名）。
    /// </summary>
    public string? Platform { get; set; }

    /// <summary>
    /// 模型 ID。
    /// </summary>
    public string? Model { get; set; }

    /// <summary>
    /// 主输入（代码 / 异常栈 / SQL / 需求描述）。
    /// </summary>
    public string? Text { get; set; }

    /// <summary>
    /// 附加上下文（相关代码、日志、建表语句），可空。
    /// </summary>
    public string? Context { get; set; }

    /// <summary>
    /// 代码语言（代码审查 / 代码解释使用），可空。
    /// </summary>
    public string? Language { get; set; }

    /// <summary>
    /// 追问文本（报错诊断的多轮追问），可空。
    /// </summary>
    public string? FollowUp { get; set; }

    /// <summary>
    /// 追问前的对话历史（只取最近 <see cref="AiToolService.MaxHistoryMessages"/> 条）。
    /// </summary>
    public List<AiHistoryMessage>? History { get; set; }
}

/// <summary>
/// 一次已通过校验、可直接发车的 AI 请求。
/// </summary>
/// <remarks>
/// 把「校验 + 拼消息」与「发请求」分开，是为了让未配置 / 超长这类问题在**发出请求之前**
/// 就以稳定错误码结束（页面不必等十几秒再看到一个 401）。
/// </remarks>
public sealed class AiToolPrepared
{
    /// <summary>
    /// 工具种类。
    /// </summary>
    public AiToolKind Kind { get; init; }

    /// <summary>
    /// 平台。
    /// </summary>
    public AIPlatformType Platform { get; init; }

    /// <summary>
    /// 模型 ID。
    /// </summary>
    public string Model { get; init; } = string.Empty;

    /// <summary>
    /// 已拼好的上下文消息（system + 历史 + user）。
    /// </summary>
    public IReadOnlyList<Message> Messages { get; init; } = [];

    /// <summary>
    /// 送进模型的正文总字符数（用于日志与「输入已截断」提示）。
    /// </summary>
    public int PromptChars { get; init; }

    /// <summary>
    /// 是否因超过软上限被截断。
    /// </summary>
    public bool Truncated { get; init; }
}

/// <summary>
/// AI 工具统一入口（方案 §5.1）：校验输入 → 拼提示词 → 流式转发。
/// </summary>
/// <remarks>
/// <para>
/// <b>这里不做 HTTP</b>：请求与 SSE 解析全在 <see cref="ChatAiClient"/>（已被
/// <c>tools/oracle-chat</c> 逐字节比对过），本类只负责"给 AI 看什么"和"错误怎么归类"。
/// </para>
/// <para>
/// <b>实例状态</b>：<see cref="ErrorCode"/> / <see cref="ErrorDetail"/> 是"本次调用的失败原因"，
/// 每次请求**新建一个实例**（与 <see cref="ChatAiClient"/> 同一约定），避免并发互相覆盖。
/// </para>
/// <para>
/// 🔴 <b>日志不落内容</b>：只记工具、模型、字符数、耗时 —— 用户贴进来的是源码与堆栈，
/// 属敏感数据；Key 更不可能出现在日志里（它从头到尾没离开 <c>ChatAiOptions</c>）。
/// </para>
/// </remarks>
public sealed class AiToolService
{
    /// <summary>
    /// 正文字符软上限：超过就截断并置 <see cref="AiToolPrepared.Truncated"/>。
    /// </summary>
    /// <remarks>
    /// 24000 字符 ≈ 8000 token 量级，留足回答空间；各家上下文窗口差异大，
    /// 与其让平台回 400，不如在本地先截断并如实告知。
    /// </remarks>
    public const int SoftInputLimit = 24_000;

    /// <summary>
    /// 硬上限：超过直接判 <c>ai.contentTooLong</c>，不发请求。
    /// </summary>
    public const int HardInputLimit = 90_000;

    /// <summary>
    /// 追问时最多带多少条历史消息（一问一答算两条）。
    /// </summary>
    public const int MaxHistoryMessages = 8;

    /// <summary>
    /// 机器可读错误码：<c>ai.notConfigured</c> / <c>ai.contentTooLong</c> /
    /// <c>ai.rateLimited</c> / <c>ai.upstreamError</c>；为空表示没有失败。
    /// </summary>
    public string? ErrorCode { get; private set; }

    /// <summary>
    /// 失败详情（上游原文或本地说明）。只作数据，界面文案由前端按错误码渲染。
    /// </summary>
    public string? ErrorDetail { get; private set; }

    /// <summary>
    /// 校验输入并拼好上下文消息；失败时返回 <see langword="null"/> 并填 <see cref="ErrorCode"/>。
    /// </summary>
    /// <param name="input">前端请求包。</param>
    /// <param name="kind">已解析的工具种类。</param>
    /// <returns>可直接发车的请求；校验失败时返回 <see langword="null"/>，原因写入 <see cref="ErrorCode"/> 与 <see cref="ErrorDetail"/>。</returns>
    public AiToolPrepared? Prepare(AiToolInput input, AiToolKind kind)
    {
        ErrorCode = null;
        ErrorDetail = null;

        if (!ChatAiOptions.TryParsePlatform(input.Platform, out AIPlatformType platform))
        {
            return Fail("ai.notConfigured", $"unknown platform: {input.Platform}");
        }

        string model = input.Model?.Trim() ?? string.Empty;
        if (model.Length == 0)
        {
            return Fail("ai.notConfigured", "model is empty");
        }

        // Key 为空时不发请求：各家会回 401，但"没配 Key"与"Key 错了"是两件事，
        // 前者用户自己能修，值得一条明确提示。
        if (string.IsNullOrWhiteSpace(ChatAiOptions.Resolve(platform).ApiKey))
        {
            return Fail("ai.notConfigured", $"api key is empty for {platform}");
        }

        string text = input.Text ?? string.Empty;
        if (text.Trim().Length == 0)
        {
            // 调用方姿势错误（页面本该在输入为空时禁用按钮）。留一个独立码便于排障，
            // 前端对未知码统一降级成"请求无效"，不会漏出英文给用户。
            return Fail("ai.invalidPayload", "text is empty");
        }

        string context = input.Context ?? string.Empty;
        if (text.Length > HardInputLimit || context.Length > HardInputLimit)
        {
            return Fail("ai.contentTooLong", $"{text.Length}+{context.Length} chars");
        }

        bool truncated = false;
        if (text.Length > SoftInputLimit)
        {
            text = text[..SoftInputLimit];
            truncated = true;
        }

        if (context.Length > SoftInputLimit)
        {
            context = context[..SoftInputLimit];
            truncated = true;
        }

        var messages = new List<Message>(MaxHistoryMessages + 2)
        {
            new() { Role = "system", Content = AiToolPrompts.System(kind) },
        };

        messages.AddRange(TakeHistory(input.History));

        messages.Add(new Message
        {
            Role = "user",
            Content = AiToolPrompts.BuildUser(kind, text, context, input.Language, input.FollowUp),
        });

        int promptChars = messages.Sum(message => message.Content?.Length ?? 0);
        return new AiToolPrepared
        {
            Kind = kind,
            Platform = platform,
            Model = model,
            Messages = messages,
            PromptChars = promptChars,
            Truncated = truncated,
        };
    }

    /// <summary>
    /// 发起流式请求，逐片吐出增量正文；结束（或失败）后可从
    /// <see cref="ErrorCode"/> / <see cref="ErrorDetail"/> 读到归类结果。
    /// </summary>
    /// <remarks>
    /// 🔴 非 2xx **不抛异常**：<see cref="ChatAiClient.StreamChatAsync"/> 把错误原文塞进
    /// <c>ErrorMsg</c> 后正常结束序列，这里在 <c>finally</c> 把它归类成稳定错误码。
    /// 取消（用户点「停止」）走的也是"正常结束"路径，此时 <c>ErrorMsg</c> 为空 → 不置错误码。
    /// </remarks>
    /// <param name="prepared">已校验的请求。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>增量正文的异步序列；上游非 2xx 不抛异常，而是正常结束并在 <see cref="ErrorCode"/> 留码。</returns>
    public async IAsyncEnumerable<string> StreamAsync(
        AiToolPrepared prepared,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        // 每次调用新建客户端：ErrorMsg 是实例状态，共享实例在并发时会串
        var client = new ChatAiClient(ChatAiOptions.Resolve);
        try
        {
            await foreach (string delta in client
                .StreamChatAsync(prepared.Platform, prepared.Model, prepared.Messages, cancellationToken)
                .ConfigureAwait(false))
            {
                yield return delta;
            }
        }
        finally
        {
            string detail = client.ErrorMsg ?? string.Empty;
            if (detail.Length > 0)
            {
                ErrorDetail = detail;
                ErrorCode = Classify(detail);
            }
        }
    }

    /// <summary>
    /// 记录一次调用的用量（只记模型、字符数、耗时、是否截断，**不记内容**）。
    /// </summary>
    /// <param name="prepared">本次请求。</param>
    /// <param name="elapsed">耗时。</param>
    /// <param name="outputChars">输出字符数。</param>
    public static void LogUsage(AiToolPrepared prepared, TimeSpan elapsed, int outputChars)
    {
        // 🔴 不写「Common.Logging.AppLog」这种相对命名空间前缀：项目里存在
        //    Yuandl.Services.Common 命名空间（CancelableJobRegistry）后，相对解析
        //    会在内层命中它而找不到 Logging。全局 using 已导入 Yuandl.Common.Logging。
        AppLog.Info(
            $"[Ai] tool={prepared.Kind} model={prepared.Model} in={prepared.PromptChars} " +
            $"out={outputChars} elapsed={elapsed.TotalMilliseconds:F0}ms truncated={prepared.Truncated}");
    }

    /// <summary>
    /// 把上游错误原文归类成稳定错误码。
    /// </summary>
    /// <remarks>
    /// 只做"能稳定判断"的归类：限流（429）与其余上游错误。其它一律 <c>ai.upstreamError</c>
    /// —— 细分下去只会得到一堆不可靠的字符串匹配。
    /// </remarks>
    /// <param name="detail">错误原文（形如 <c>TooManyRequests{"error":…}</c>）。</param>
    /// <returns><c>ai.rateLimited</c>（429 / 限流）或 <c>ai.upstreamError</c>（其余全部）。</returns>
    private static string Classify(string detail)
    {
        bool rateLimited =
            detail.StartsWith("429", StringComparison.Ordinal) ||
            detail.Contains("TooManyRequests", StringComparison.OrdinalIgnoreCase) ||
            detail.Contains("rate limit", StringComparison.OrdinalIgnoreCase);

        return rateLimited ? "ai.rateLimited" : "ai.upstreamError";
    }

    /// <summary>
    /// 取最近若干条历史消息（过滤空内容与非法角色）。
    /// </summary>
    /// <param name="history">前端传来的历史。</param>
    /// <returns>最多 <see cref="MaxHistoryMessages"/> 条最近的合法消息；无可用历史时为空序列。</returns>
    private static IEnumerable<Message> TakeHistory(List<AiHistoryMessage>? history)
    {
        if (history is null || history.Count == 0)
        {
            return [];
        }

        var usable = history
            .Where(item => !string.IsNullOrWhiteSpace(item.Content))
            .Where(item => item.Role is "user" or "assistant")
            .TakeLast(MaxHistoryMessages)
            .Select(item => new Message { Role = item.Role, Content = item.Content })
            .ToList();

        return usable;
    }

    /// <summary>
    /// 置错误码并返回 <see langword="null"/>（统一 <see cref="Prepare"/> 的失败出口）。
    /// </summary>
    /// <param name="code">错误码。</param>
    /// <param name="detail">仅供日志与排障的说明。</param>
    /// <returns>恒为 <see langword="null"/>，供调用方直接 <c>return Fail(...)</c>。</returns>
    private AiToolPrepared? Fail(string code, string detail)
    {
        ErrorCode = code;
        ErrorDetail = detail;
        return null;
    }
}
