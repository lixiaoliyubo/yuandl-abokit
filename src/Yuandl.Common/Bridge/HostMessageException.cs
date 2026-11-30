// 【模块】src/Yuandl.Common/Bridge/HostMessageException.cs
// 【性质】通用工具库（宿主与 Services 共用，无前端直连）
namespace Yuandl.Common.Bridge;

/// <summary>
/// 服务层「已知失败」异常：只携带词条键与参数，不携带任何界面文案。
/// </summary>
/// <remarks>
/// <para>
/// 服务层做参数校验时（空路径 / 不支持的格式 / 目录不存在等）无法直接返回
/// <see cref="BridgeResult"/>，只能抛异常。若在异常里写中文，桥接层只能把原文当
/// <c>{detail}</c> 透出 —— 英文界面下就会露出中文。
/// </para>
/// <para>
/// 因此约定：这类**自撰**失败一律抛本异常；桥接层用
/// <see cref="BridgeResult.FailJsonFromException"/> 统一映射成
/// <c>code + messageKey + messageParams</c>。
/// 系统/第三方异常（<see cref="IOException"/> 等）不受影响，仍按 <c>{detail}</c> 透出原文。
/// </para>
/// </remarks>
public sealed class HostMessageException : Exception
{
    /// <summary>
    /// 前端词条键（如 <c>pages.host.errors.FFmpegFormatMissing</c>）。
    /// </summary>
    public string MessageKey { get; }

    /// <summary>
    /// 词条占位符参数。
    /// </summary>
    public Dictionary<string, string>? MessageParams { get; }

    /// <summary>
    /// 可选的诊断原文（异常原文 / 文件路径等，仅作数据，界面不直接展示）。
    /// </summary>
    public string? Detail { get; }

    public HostMessageException(
        string messageKey,
        Dictionary<string, string>? messageParams = null,
        string? detail = null,
        Exception? innerException = null)
        : base(detail ?? messageKey, innerException)
    {
        MessageKey = messageKey;
        MessageParams = messageParams;
        Detail = detail;
    }

    /// <summary>
    /// 单参数便捷构造。
    /// </summary>
    /// <param name="messageKey">前端词条键。</param>
    /// <param name="paramKey">词条占位符名（不含花括号）。</param>
    /// <param name="paramValue">占位符取值（路径 / 格式名等数据）。</param>
    /// <param name="detail">可选诊断原文。</param>
    /// <returns>只带一个占位符取值的异常实例（供 throw 直接使用）。</returns>
    public static HostMessageException With(
        string messageKey,
        string paramKey,
        object? paramValue,
        string? detail = null) =>
        new(messageKey, new Dictionary<string, string>
        {
            [paramKey] = paramValue?.ToString() ?? string.Empty,
        }, detail);
}
