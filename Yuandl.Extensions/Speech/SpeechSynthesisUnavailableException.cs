namespace Yuandl.Extensions.Speech;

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
    /// <summary>构造。</summary>
    /// <param name="message">可直接展示的「人话」原因。</param>
    public SpeechSynthesisUnavailableException(string message) : base(message)
    {
    }
}
