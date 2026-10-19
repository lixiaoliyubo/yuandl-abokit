namespace Yuandl.DevTools.Services.Network;

/// <summary>
/// TCP 调试日志级别。
/// </summary>
/// <remarks>
/// 着色归前端，宿主只传级别，由页面按主题决定实际颜色。
/// </remarks>
public enum TcpLogLevel
{
    /// <summary>普通输出</summary>
    Info,

    /// <summary>错误输出</summary>
    Error,
}

/// <summary>
/// 一条 TCP 调试日志。
/// </summary>
/// <remarks>
/// 渲染格式为 <c>{HH:mm:ss} &gt; {text}\n</c>：<see cref="Time"/> 单独给出，
/// 由前端拼 <c>" &gt; "</c> 前缀 —— 便于前端按自己的时间格式展示。
/// </remarks>
/// <param name="Level">级别（决定前端着色）。</param>
/// <param name="Message">正文，可能含 <c>\r\n</c>（多行块）。</param>
/// <param name="Time">时间戳，格式 <c>HH:mm:ss</c>。</param>
public sealed record TcpLogEntry(TcpLogLevel Level, string Message, string Time)
{
    /// <summary>构造一条普通日志。</summary>
    public static TcpLogEntry Info(string message) => new(TcpLogLevel.Info, message, DateTime.Now.ToString("HH:mm:ss"));

    /// <summary>构造一条错误日志。</summary>
    public static TcpLogEntry Error(string message) => new(TcpLogLevel.Error, message, DateTime.Now.ToString("HH:mm:ss"));
}

/// <summary>一条已建立的连接（服务端的客户端列表项）。</summary>
/// <remarks>
/// <c>ConnId</c> 用自增计数的字符串，前端只当不透明标识用，不做算术。
/// </remarks>
/// <param name="ConnId">连接标识（前端空值判断用字符串）。</param>
/// <param name="Ip">对端 IP。</param>
/// <param name="Port">对端端口。</param>
public sealed record TcpConnectionInfo(string ConnId, string Ip, int Port);

/// <summary>
/// 连接开关状态（服务端 / 客户端按钮的文案与开关位）。
/// </summary>
/// <remarks>
/// 把「开关位 + 文案」成对回推，文案固定为：
/// 服务端 <c>开启监听 → 停止监听 → 开始监听</c>；客户端 <c>开启连接 → 断开连接 → 开始连接</c>。
/// </remarks>
/// <param name="On">是否处于开启状态。</param>
/// <param name="Text">按钮文案。</param>
public sealed record TcpToggleState(bool On, string Text);

/// <summary>
/// 客户端状态快照（比 <see cref="TcpToggleState"/> 多两个字段，供页面显示状态指示）。
/// </summary>
/// <remarks>
/// 页面需要「已连接/未连接」指示与当前 connId，故在开关位与文案之外一并回推。
/// </remarks>
/// <param name="On">按钮是否处于开启态。</param>
/// <param name="Text">按钮文案。</param>
/// <param name="Connected">底层 socket 是否已连接（比 <paramref name="On"/> 更精确：连接中时 On=true 但 Connected=false）。</param>
/// <param name="ConnId">当前连接的标识（未连接时为空串）。</param>
public sealed record TcpClientState(bool On, string Text, bool Connected, string ConnId);

/// <summary>服务层操作结果（与桥接层 <c>BridgeResult</c> 的字段一一对应，便于直接转 JSON）。</summary>
/// <param name="Ok">业务是否成功。</param>
/// <param name="Code">失败码（成功时为空串）。</param>
/// <param name="Message">附加说明（成功时可为空串）。</param>
public sealed record TcpOperationResult(bool Ok, string Code, string Message)
{
    /// <summary>成功（无附加说明）。</summary>
    public static readonly TcpOperationResult Success = new(true, string.Empty, string.Empty);

    /// <summary>构造失败结果。</summary>
    public static TcpOperationResult Fail(string code, string message) => new(false, code, message);

    /// <summary>构造成功结果（带附加说明）。</summary>
    public static TcpOperationResult FromOk(string message = "") => new(true, string.Empty, message);
}
