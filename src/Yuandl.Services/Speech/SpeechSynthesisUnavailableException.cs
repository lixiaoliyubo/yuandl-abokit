// 【模块】src/Yuandl.Services/Speech/SpeechSynthesisUnavailableException.cs
// 【前端入口】经宿主桥接 NativeBridge.Tts 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
namespace Yuandl.Services.Speech;

/// <summary>
/// 在线语音合成<b>未能产出音频</b>：服务端拒绝（401/403/429）、网络不可达，或未返回任何音频帧。
/// </summary>
/// <remarks>
/// 之所以不与 <see cref="InvalidOperationException"/> 混用，是为了让上层能把「服务不可用」
/// 与「帧损坏 / 磁盘写失败 / 参数非法」区分开：只有前者才允许前端降级到本机语音兜底试听，
/// 其余应原样报错。<br/>
/// 桥接层把它映射为 <c>BridgeResult</c> 的 <c>code = "TtsSynthesisUnavailable"</c>。
/// </remarks>
public sealed class SpeechSynthesisUnavailableException : Exception
{
    /// <summary>
    /// 失败原因的前端词条键。
    /// </summary>
    public string MessageKey { get; }

    /// <summary>
    /// 词条占位符参数。
    /// </summary>
    public Dictionary<string, string>? MessageParams { get; }

    /// <summary>
    /// 诊断原文（系统/服务端数据，不直接上屏）。
    /// </summary>
    public string? Detail { get; }

    /// <summary>
    /// 构造。
    /// </summary>
    /// <param name="messageKey">失败原因的**前端词条键**（界面文案由前端渲染）。</param>
    /// <param name="messageParams">词条占位符参数。</param>
    /// <param name="detail">诊断原文。</param>
    public SpeechSynthesisUnavailableException(
        string messageKey,
        Dictionary<string, string>? messageParams = null,
        string? detail = null)
        : base(detail ?? messageKey)
    {
        MessageKey = messageKey;
        MessageParams = messageParams;
        Detail = detail;
    }
}
