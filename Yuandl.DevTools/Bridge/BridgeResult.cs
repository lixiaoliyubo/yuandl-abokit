namespace Yuandl.DevTools.Bridge;

/// <summary>
/// 桥接方法统一返回值（结果模式）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么不直接抛异常</b>：宿主对象方法跨 COM 边界抛出时，前端拿到的错误信息
/// 会被包成难以辨识的 HRESULT（实测形如 <c>E_INVALIDARG (0x80070057)</c>），
/// 既看不出原因，也无法区分"业务失败"（文件不存在）与"调用姿势错误"（方法名大小写写错）。
/// </para>
/// <para>
/// 因此约定：<b>业务失败走 <see cref="Ok"/>=false</b>，前端只判 <c>ok</c> 字段；
/// 只有"桥接本身不可用"（宿主对象未注入）才由 JS 侧的 Promise reject 表达。
/// </para>
/// </remarks>
internal sealed class BridgeResult
{
    /// <summary>
    /// 业务是否成功。
    /// </summary>
    public bool Ok { get; init; }

    /// <summary>
    /// 成功时的数据（任意可序列化对象；无返回值时为 <c>null</c>）。
    /// </summary>
    public object? Data { get; init; }

    /// <summary>
    /// 失败时机器可读错误码（如 <c>NotFound</c> / <c>Denied</c> / <c>InvalidPath</c>）。
    /// </summary>
    public string? Code { get; init; }

    /// <summary>
    /// 失败时面向用户的说明。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>这是兜底文本，不是界面文案的正式来源</b>：界面文案一律由前端按
    /// <see cref="MessageKey"/> 渲染。这里保留英文短句是为了「前端词条缺键」时
    /// 至少还能说清楚发生了什么。
    /// </remarks>
    public string? Message { get; init; }

    /// <summary>
    /// 失败时的**词条键**（如 <c>pages.adb.warn.deviceRequired</c>）。
    /// </summary>
    /// <remarks>
    /// 前端 <c>formatHostError</c> 的三级降级里排第一：有它就按当前语言渲染，
    /// 没有才退到 <c>pages.host.errors.&lt;code&gt;</c>，再退到通用兜底。
    /// </remarks>
    public string? MessageKey { get; init; }

    /// <summary>
    /// 词条占位符参数（键名与前端词条里的 <c>{xxx}</c> 一致）。
    /// </summary>
    public object? MessageParams { get; init; }

    public static BridgeResult Success(object? data = null) => new() { Ok = true, Data = data };

    public static BridgeResult Failure(string code, string message) =>
        new() { Ok = false, Code = code, Message = message };

    /// <summary>
    /// 失败 + 词条键（推荐：界面文案由前端按语言渲染）。
    /// </summary>
    public static BridgeResult Failure(
        string code,
        string message,
        string messageKey,
        object? messageParams = null) =>
        new()
        {
            Ok = false,
            Code = code,
            Message = message,
            MessageKey = messageKey,
            MessageParams = messageParams,
        };

    /// <summary>
    /// 直接产出成功回复的 JSON —— 即宿主对象方法的返回形态。
    /// </summary>
    public static string OkJson(object? data = null) => BridgeJson.Serialize(Success(data));

    /// <summary>
    /// 直接产出失败回复的 JSON —— 即宿主对象方法的返回形态。
    /// </summary>
    public static string FailJson(string code, string message) =>
        BridgeJson.Serialize(Failure(code, message));

    /// <summary>
    /// 直接产出「失败 + 词条键」回复的 JSON。
    /// </summary>
    public static string FailJson(
        string code,
        string message,
        string messageKey,
        object? messageParams = null) =>
        BridgeJson.Serialize(Failure(code, message, messageKey, messageParams));

    /// <summary>
    /// 把异常映射成失败回复：已知失败走它自带的词条键，其余异常按 <c>{detail}</c> 透出原文。
    /// </summary>
    /// <param name="code">
    /// 机器可读错误码。
    /// </param>
    /// <param name="exception">
    /// 捕获到的异常。
    /// </param>
    public static string FailJsonFromException(string code, Exception exception)
    {
        // 服务层自撰失败：文案完全由前端词条渲染
        if (exception is HostMessageException known)
        {
            return FailJson(code, known.Detail ?? string.Empty, known.MessageKey, known.MessageParams);
        }

        // 系统/第三方异常：原文只作数据参数，由前端套模板展示
        return FailJson(code, exception.Message, "pages.host.detail.failed", new { detail = exception.Message });
    }
}
