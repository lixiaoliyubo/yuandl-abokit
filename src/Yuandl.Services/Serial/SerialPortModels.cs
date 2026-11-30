// 【模块】src/Yuandl.Services/Serial/SerialPortModels.cs
// 【前端入口】经宿主桥接 NativeBridge.Serial 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
namespace Yuandl.Services.Serial;

/// <summary>
/// 串口状态快照（页面挂载/每次开关后对齐用）。
/// </summary>
/// <remarks>
/// 🔴 只回状态数据，**按钮文案归前端**（按 <see cref="Open"/> 派生词条），
/// 避免中文/英文切换时宿主文案不跟随。
/// </remarks>
/// <param name="Open">串口是否已打开。</param>
/// <param name="PortText">串口状态文本，格式<c>{PortName},{BaudRate},{Parity},{DataBits},{StopBits}</c>；未打开时为空串。</param>
/// <param name="Ports">当前可用串口名（<c>SerialPort.GetPortNames()</c> 后 <c>Array.Sort</c>）。</param>
/// <param name="RxCount">累计接收字节数。</param>
/// <param name="TxCount">累计发送字节数。</param>
/// <param name="Paused">是否暂停显示。</param>
public sealed record SerialState(
    bool Open,
    string PortText,
    IReadOnlyList<string> Ports,
    int RxCount,
    int TxCount,
    bool Paused);

/// <summary>
/// 串口操作结果。
/// </summary>
/// <remarks>
/// 宿主只回**失败码**（界面文案 100% 归前端词条，随语言切换）；
/// <see cref="Message"/> 仅在底层抛出异常时带原文，属数据、原样透出。
/// </remarks>
/// <param name="Ok">业务是否成功。</param>
/// <param name="Code">失败码（成功时为空串；界面文案由前端按码渲染）。</param>
/// <param name="Message">底层异常原文（属数据，原样透出；可为空）。</param>
public sealed record SerialResult(bool Ok, string Code, string Message)
{
    /// <summary>
    /// 成功（无附加说明）。
    /// </summary>
    public static readonly SerialResult Success = new(true, string.Empty, string.Empty);

    /// <summary>
    /// 构造失败结果。
    /// </summary>
    /// <param name="code">失败码。</param>
    /// <param name="message">底层异常原文（可为空）。</param>
    /// <returns>失败结果（<c>Ok</c> 为 <c>false</c>）。</returns>
    public static SerialResult Fail(string code, string message) =>
        new(false, code, message);
}
