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
    /// <summary>业务是否成功。</summary>
    public bool Ok { get; init; }

    /// <summary>成功时的数据（任意可序列化对象；无返回值时为 <c>null</c>）。</summary>
    public object? Data { get; init; }

    /// <summary>失败时的机器可读错误码（如 <c>NotFound</c> / <c>Denied</c> / <c>InvalidPath</c>）。</summary>
    public string? Code { get; init; }

    /// <summary>失败时面向用户的说明。</summary>
    public string? Message { get; init; }

    public static BridgeResult Success(object? data = null) => new() { Ok = true, Data = data };

    public static BridgeResult Failure(string code, string message) =>
        new() { Ok = false, Code = code, Message = message };

    /// <summary>直接产出成功回复的 JSON —— 即宿主对象方法的返回形态。</summary>
    public static string OkJson(object? data = null) => BridgeJson.Serialize(Success(data));

    /// <summary>直接产出失败回复的 JSON —— 即宿主对象方法的返回形态。</summary>
    public static string FailJson(string code, string message) =>
        BridgeJson.Serialize(Failure(code, message));
}
