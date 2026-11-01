// 【宿主桥接】Yuandl.DevTools/Bridge/utility/ChatDto.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— （方法名与前端词条未能自动配对，人工核对）
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>chat.delta</c> 的负载：一段增量正文。
/// </summary>
/// <remarks>
/// 经 <see cref="BridgeJson.Api"/> 序列化，故字段名到前端就是 camelCase。
/// </remarks>
internal sealed class ChatDeltaPayload
{
    /// <summary>
    /// 任务 Id（与 <c>chat.done</c> 配对，用于丢弃迟到的增量）。
    /// </summary>
    public string TaskId { get; init; } = string.Empty;

    /// <summary>
    /// 本次增量正文（非空，宿主已过滤空帧）。
    /// </summary>
    public string Content { get; init; } = string.Empty;
}

/// <summary>
/// <c>chat.done</c> 的负载：一次流式对话的收尾结果。
/// </summary>
/// <remarks>
/// 三个标志位各自对应一种收尾情形，页面按它们决定"正文要不要被覆盖"与"角色要不要改成 system"。
/// 详细对应关系见 <see cref="HostMessageNames.ChatDone"/> 的注释。
/// </remarks>
internal sealed class ChatDonePayload
{
    /// <summary>
    /// 任务 Id。
    /// </summary>
    public string TaskId { get; init; } = string.Empty;

    /// <summary>
    /// 是否被用户取消（「停止」按钮）。仅用于界面提示，不改变落库内容。
    /// </summary>
    public bool Canceled { get; init; }

    /// <summary>
    /// 是否发生了**异常** —— 页面据此把消息角色改成 <c>system</c>。
    /// </summary>
    /// <remarks>
    /// 🔴 与 <see cref="Canceled"/> **不等价**：用户点「停止」大多是"循环条件退出"（不抛异常）
    /// 这一路径，此时 <c>failed</c> 为 <see langword="false"/>、角色保持 <c>assistant</c>
    /// —— 只有流式过程真抛异常（畸形帧、网络中断等）才为 <see langword="true"/>；
    /// 用户主动停止不算异常。
    /// 详见 <c>NativeBridge.RunChatStreamAsync</c> 的 finally 注释。
    /// </remarks>
    public bool Failed { get; init; }

    /// <summary>
    /// 平台返回的错误原文（旧 <c>IChatAIProvider.ErrorMsg</c>）；为空表示这一轮没有协议级错误。
    /// </summary>
    /// <remarks>
    /// 非空时页面必须用它**整段替换**已流出的正文，而不是追加 ——
    /// 这是用户能看见"到底错在哪"的唯一途径。
    /// </remarks>
    public string ErrorMessage { get; init; } = string.Empty;
}
