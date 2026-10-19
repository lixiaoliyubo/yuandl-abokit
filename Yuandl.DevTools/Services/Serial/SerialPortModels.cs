namespace Yuandl.DevTools.Services.Serial;

/// <summary>
/// 串口状态快照（页面挂载/每次开关后对齐用）。
/// </summary>
/// <remarks>
/// 界面控件归 Vue，故状态与文案成对回推。
/// </remarks>
/// <param name="Open">串口是否已打开。</param>
/// <param name="ButtonText">按钮文案：<c>打开串口</c> / <c>关闭串口</c>。</param>
/// <param name="PortText">
/// 串口状态文本，格式
/// <c>{PortName},{BaudRate},{Parity},{DataBits},{StopBits}</c>；未打开时为空串。
/// </param>
/// <param name="Ports">当前可用串口名（<c>SerialPort.GetPortNames()</c> 后 <c>Array.Sort</c>）。</param>
/// <param name="RxCount">累计接收字节数。</param>
/// <param name="TxCount">累计发送字节数。</param>
/// <param name="Paused">是否暂停显示。</param>
public sealed record SerialState(
    bool Open,
    string ButtonText,
    string PortText,
    IReadOnlyList<string> Ports,
    int RxCount,
    int TxCount,
    bool Paused);

/// <summary>
/// 串口操作结果。
/// </summary>
/// <remarks>
/// 比 <c>TcpOperationResult</c> 多一个 <paramref name="Title"/>：
/// 串口侧的两种失败提示用了**不同标题**（"友情提示" / "错误提示"），
/// 前端要按原标题还原；
/// Tcp 那组只有一种提示形态，故未合并（合并会迫使 Tcp 侧多带一个恒定的标题字段）。
/// </remarks>
/// <param name="Ok">业务是否成功。</param>
/// <param name="Code">失败码（成功时为空串）。</param>
/// <param name="Title">失败提示标题。</param>
/// <param name="Message">失败提示正文。</param>
public sealed record SerialResult(bool Ok, string Code, string Title, string Message)
{
    /// <summary>成功（无附加说明）。</summary>
    public static readonly SerialResult Success = new(true, string.Empty, string.Empty, string.Empty);

    /// <summary>构造失败结果。</summary>
    /// <param name="code">失败码。</param>
    /// <param name="title">提示标题。</param>
    /// <param name="message">提示正文。</param>
    public static SerialResult Fail(string code, string title, string message) =>
        new(false, code, title, message);
}
