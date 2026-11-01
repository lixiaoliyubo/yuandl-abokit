// 【宿主桥接】Yuandl.DevTools/Bridge/ai/AiDto.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— （方法名与前端词条未能自动配对，人工核对）
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>ai.stream</c> 的负载：AI 工具回复的一段增量正文。
/// </summary>
/// <remarks>
/// 经 <see cref="BridgeJson.Api"/> 序列化，字段名到前端即 camelCase。
/// 一次请求会产生很多条（每收到一个 SSE 帧一条），前端按 <c>taskId</c> 追加。
/// </remarks>
internal sealed class AiStreamPayload
{
    /// <summary>
    /// 任务 Id（与 <c>ai.done</c> / <c>ai.failed</c> 配对，用于丢弃迟到的增量）。
    /// </summary>
    public string TaskId { get; init; } = string.Empty;

    /// <summary>
    /// 本次增量正文（非空，宿主已过滤空帧）。
    /// </summary>
    public string Content { get; init; } = string.Empty;
}

/// <summary>
/// <c>ai.done</c> 的负载：一次 AI 工具调用的正常收尾（含用户取消）。
/// </summary>
/// <remarks>
/// <c>content</c> 是宿主侧累积的**完整正文**：前端虽也在拼增量，但以这里为准落库/渲染，
/// 避免任何一帧丢失导致结果与宿主不一致。取消时同样带已流出的部分。
/// </remarks>
internal sealed class AiDonePayload
{
    /// <summary>
    /// 任务 Id。
    /// </summary>
    public string TaskId { get; init; } = string.Empty;

    /// <summary>
    /// 是否被用户取消（「停止」按钮）。取消也走 <c>ai.done</c>，不算失败。
    /// </summary>
    public bool Canceled { get; init; }

    /// <summary>
    /// 完整正文（模型原始输出，通常是 JSON 字符串；解析由前端做）。
    /// </summary>
    public string Content { get; init; } = string.Empty;

    /// <summary>
    /// 从发请求到收尾的耗时（毫秒），用于"本次耗时"提示。
    /// </summary>
    public long ElapsedMs { get; init; }

    /// <summary>
    /// 输入是否因超过软上限被截断（前端据此提示"只送了前 24000 字"）。
    /// </summary>
    public bool Truncated { get; init; }

    /// <summary>
    /// 送进模型的字符数（提示词 + 历史 + 输入），用于成本估算展示。
    /// </summary>
    public int PromptChars { get; init; }
}

/// <summary>
/// <c>ai.failed</c> 的负载：一次 AI 工具调用的失败收尾。
/// </summary>
/// <remarks>
/// 🔴 <b>宿主只给稳定码 + 词条键，不给界面文案</b>：与 <c>BridgeResult</c> 同一约定，
/// 文案一律由前端按当前语言渲染。<see cref="Detail"/> 是上游原文（属数据，可展示但不当文案）。
/// </remarks>
internal sealed class AiFailedPayload
{
    /// <summary>
    /// 任务 Id。
    /// </summary>
    public string TaskId { get; init; } = string.Empty;

    /// <summary>
    /// 稳定错误码：<c>ai.notConfigured</c> / <c>ai.rateLimited</c> / <c>ai.contentTooLong</c> /
    /// <c>ai.upstreamError</c> / <c>ai.invalidPayload</c>。
    /// </summary>
    public string Code { get; init; } = string.Empty;

    /// <summary>
    /// 该错误码对应的词条键（前端优先用它渲染，缺键时再按 <see cref="Code"/> 兜底）。
    /// </summary>
    public string MessageKey { get; init; } = string.Empty;

    /// <summary>
    /// 上游错误原文或本地说明；可能为空。
    /// </summary>
    public string Detail { get; init; } = string.Empty;
}
