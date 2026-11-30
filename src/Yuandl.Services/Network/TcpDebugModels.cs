// 【模块】src/Yuandl.Services/Network/TcpDebugModels.cs
// 【前端入口】经宿主桥接 NativeBridge.Socket 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
namespace Yuandl.Services.Network;

/// <summary>
/// TCP 调试日志级别。
/// </summary>
/// <remarks>
/// 着色归前端，宿主只传级别，由页面按主题决定实际颜色。
/// </remarks>
public enum TcpLogLevel
{
    /// <summary>
    /// 普通输出
    /// </summary>
    Info,

    /// <summary>
    /// 错误输出
    /// </summary>
    Error,
}

/// <summary>
/// 一条 TCP 调试日志。
/// </summary>
/// <remarks>
/// 渲染格式为 <c>{HH:mm:ss} &gt; {text}\n</c>：<see cref="Time"/> 单独给出，
/// 由前端拼 <c>" &gt; " </c> 前缀 —— 便于前端按自己的时间格式展示。
/// <para>
/// 🔴 **界面文案不在这里**：有限模板只给 <see cref="MessageKey"/> + <see cref="MessageParams"/>，
/// 由前端按当前语言渲染；<see cref="Message"/> 仅承载原始输出（异常原文 / 收到的报文等数据）。
/// </para>
/// </remarks>
/// <param name="Level">级别（决定前端着色）。</param>
/// <param name="Message">原始文本（多行块 / 异常原文 / 收到的报文），无词条时原样显示。</param>
/// <param name="Time">时间戳，格式 <c>HH:mm:ss</c>。</param>
/// <param name="MessageKey">词条键（可带完整 <c>pages.</c> 前缀，或由前端补前缀的短键）。</param>
/// <param name="MessageParams">词条占位符参数。</param>
public sealed record TcpLogEntry(
    TcpLogLevel Level,
    string Message,
    string Time,
    string? MessageKey = null,
    Dictionary<string, string>? MessageParams = null)
{
    /// <summary>
    /// 构造一条普通日志（原始文本）。
    /// </summary>
    /// <param name="message">原始输出文本，原样展示。</param>
    /// <returns>级别为 Info、时间戳取当前时刻的日志项。</returns>
    public static TcpLogEntry Info(string message) => new(TcpLogLevel.Info, message, Now());

    /// <summary>
    /// 构造一条错误日志（原始文本）。
    /// </summary>
    /// <param name="message">原始输出文本，原样展示。</param>
    /// <returns>级别为 Error、时间戳取当前时刻的日志项。</returns>
    public static TcpLogEntry Error(string message) => new(TcpLogLevel.Error, message, Now());

    /// <summary>
    /// 构造一条普通日志（词条键 + 参数）。
    /// </summary>
    /// <param name="messageKey">词条键。</param>
    /// <param name="parameters">词条占位符的名值对（<c>params</c> 可变参数）。</param>
    /// <returns>原文为空、带词条键与参数的 Info 日志项。</returns>
    public static TcpLogEntry InfoKey(string messageKey, params (string Key, object? Value)[] parameters) =>
        new(TcpLogLevel.Info, string.Empty, Now(), messageKey, ToParams(parameters));

    /// <summary>
    /// 构造一条错误日志（词条键 + 参数）。
    /// </summary>
    /// <param name="messageKey">词条键。</param>
    /// <param name="parameters">词条占位符的名值对（<c>params</c> 可变参数）。</param>
    /// <returns>原文为空、带词条键与参数的 Error 日志项。</returns>
    public static TcpLogEntry ErrorKey(string messageKey, params (string Key, object? Value)[] parameters) =>
        new(TcpLogLevel.Error, string.Empty, Now(), messageKey, ToParams(parameters));

    /// <summary>
    /// 当前时间戳（<c>HH:mm:ss</c>）。
    /// </summary>
    /// <returns>本地时间格式化为 <c>HH:mm:ss</c> 的字符串。</returns>
    private static string Now() => DateTime.Now.ToString("HH:mm:ss");

    /// <summary>
    /// 把成对的参数转成前端词条插值用的字典。
    /// </summary>
    /// <param name="parameters">名值对数组；值为 <c>null</c> 时按空串存入。</param>
    /// <returns>键为参数名、值为字符串形式的字典。</returns>
    private static Dictionary<string, string> ToParams((string Key, object? Value)[] parameters)
    {
        var result = new Dictionary<string, string>(parameters.Length);
        foreach ((string key, object? value) in parameters)
        {
            result[key] = value?.ToString() ?? string.Empty;
        }

        return result;
    }
}

/// <summary>
/// 一条已建立的连接（服务端的客户端列表项）。
/// </summary>
/// <remarks>
/// <c>ConnId</c> 用自增计数的字符串，前端只当不透明标识用，不做算术。
/// </remarks>
/// <param name="ConnId">连接标识（前端空值判断用字符串）。</param>
/// <param name="Ip">对端 IP。</param>
/// <param name="Port">对端端口。</param>
/// <returns>服务端客户端列表中的一条连接信息。</returns>
public sealed record TcpConnectionInfo(string ConnId, string Ip, int Port);

/// <summary>
/// 客户端状态快照（供页面显示连接指示）。
/// </summary>
/// <remarks>
/// 🔴 只回**开关位 / 连接态 / 连接标识**；按钮文案由前端按状态派生，宿主不提供文案。
/// </remarks>
/// <param name="On">按钮是否处于开启态。</param>
/// <param name="Connected">底层 socket 是否已连接（比 <paramref name="On"/> 更精确：连接中时 On=true 但 Connected=false）。</param>
/// <param name="ConnId">当前连接的标识（未连接时为空串）。</param>
/// <returns>推给前端渲染连接指示的状态快照。</returns>
public sealed record TcpClientState(bool On, bool Connected, string ConnId);

/// <summary>
/// 服务层操作结果（与桥接层 <c>BridgeResult</c> 的字段一一对应，便于直接转 JSON）。
/// </summary>
/// <param name="Ok">业务是否成功。</param>
/// <param name="Code">失败码（成功时为空串）。</param>
/// <param name="Message">附加说明（🔴 界面文案不在此处：宿主只回 <paramref name="Code"/>，文案由前端词条渲染）</param>
/// <returns>服务层操作结果；成功时 <paramref name="Code"/> 为空串。</returns>
public sealed record TcpOperationResult(bool Ok, string Code, string Message)
{
    /// <summary>
    /// 成功（无附加说明）。
    /// </summary>
    public static readonly TcpOperationResult Success = new(true, string.Empty, string.Empty);

    /// <summary>
    /// 构造失败结果（只给错误码；说明字段留给异常原文，界面不直接展示）。
    /// </summary>
    /// <param name="code">失败码。</param>
    /// <param name="message">附加说明（异常原文等，界面不直接展示）。</param>
    /// <returns><c>Ok=false</c> 的结果对象。</returns>
    public static TcpOperationResult Fail(string code, string message) => new(false, code, message);

    /// <summary>
    /// 构造成功结果（带附加说明）。
    /// </summary>
    /// <param name="message">附加说明，默认空串。</param>
    /// <returns><c>Ok=true</c> 且失败码为空串的结果对象。</returns>
    public static TcpOperationResult FromOk(string message = "") => new(true, string.Empty, message);
}
