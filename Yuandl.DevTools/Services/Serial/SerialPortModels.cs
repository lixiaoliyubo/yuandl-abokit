namespace Yuandl.DevTools.Services.Serial;

/// <summary>
/// 串口状态快照（页面挂载/每次开关后对齐用）。
/// </summary>
/// <remarks>
/// 旧版把这些状态**直接写在控件上**（<c>buttonOpenCommPort.Content</c>、
/// <c>textBoxCommPortStatus.Text</c>、<c>comboBoxCommPort.ItemsSource</c>、
/// <c>textBoxRxCnt</c>/<c>textBoxTxCnt</c>）。新架构下控件归 Vue，故成对回推。
/// </remarks>
/// <param name="Open">串口是否已打开（旧版 <c>serialPort1.IsOpen</c>）。</param>
/// <param name="ButtonText">按钮文案，沿用旧版原文：<c>打开串口</c> / <c>关闭串口</c>。</param>
/// <param name="PortText">
/// 串口状态文本（旧版 <c>textBoxCommPortStatus</c>），格式
/// <c>{PortName},{BaudRate},{Parity},{DataBits},{StopBits}</c>；未打开时为空串。
/// </param>
/// <param name="Ports">当前可用串口名（旧版 <c>SerialPort.GetPortNames()</c> 后 <c>Array.Sort</c>）。</param>
/// <param name="RxCount">累计接收字节数（旧版 <c>mRxDatCnt</c>）。</param>
/// <param name="TxCount">累计发送字节数（旧版 <c>mTxDatCnt</c>）。</param>
/// <param name="Paused">是否暂停显示（旧版 XAML 有该复选框但**未接任何处理**，见差异表）。</param>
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
/// 比 <c>TcpOperationResult</c> 多一个 <paramref name="Title"/>：旧版两处报错用了**不同标题**
/// —— <c>Notification.Error("友情提示", "请先选择串口")</c> 与
/// <c>Notification.Error("错误提示", ex.Message)</c>，前端要按原标题还原；
/// Tcp 那组只有一种提示形态，故未合并（合并会迫使 Tcp 侧多带一个恒定的标题字段）。
/// </remarks>
/// <param name="Ok">业务是否成功。</param>
/// <param name="Code">失败码（成功时为空串）。</param>
/// <param name="Title">失败提示标题（旧版 <c>Notification.Error</c> 的首参）。</param>
/// <param name="Message">失败提示正文。</param>
public sealed record SerialResult(bool Ok, string Code, string Title, string Message)
{
    /// <summary>成功（无附加说明）。</summary>
    public static readonly SerialResult Success = new(true, string.Empty, string.Empty, string.Empty);

    /// <summary>构造失败结果。</summary>
    /// <param name="code">失败码。</param>
    /// <param name="title">提示标题（旧版原文）。</param>
    /// <param name="message">提示正文。</param>
    public static SerialResult Fail(string code, string title, string message) =>
        new(false, code, title, message);
}
