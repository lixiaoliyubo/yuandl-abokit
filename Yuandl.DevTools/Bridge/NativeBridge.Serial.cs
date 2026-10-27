using Yuandl.Extensions.Services.Serial;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象——串口调试（SerialPort 页）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么全在 C# 侧</b>：浏览器无法访问串口设备（属**系统边界**能力，同 Socket / 文件搜索）。
/// </para>
/// <para>
/// <b>会话状态留在宿主侧</b>：<see cref="SerialPortService"/> 持有 <c>SerialPort</c> 与接收缓冲，
/// 无法跨 COM 序列化；前端只持有从 <c>serial.state</c> / <c>serial.rx</c> 收到的镜像。
/// </para>
/// <para>
/// <b>错误提示文案在 C# 侧拼好</b>：提示是"标题 + 正文"两段式，而前端只拿到一个字符串，
/// 故这里按 <c>{标题}：{正文}</c> 拼好再放进 <c>BridgeResult.Message</c>，前端直接展示。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    private readonly object _serialGate = new();

    private SerialPortService? _serial;

    // ---------------------------------------------------------------------
    // 状态与选项
    // ---------------------------------------------------------------------

    /// <summary>
    /// 取串口当前状态（页面挂载时对齐）。
    /// </summary>
    /// <remarks>
    /// 首次调用会**惰性创建**服务实例，按需创建可避免用户从未打开串口页时占用句柄。
    /// </remarks>
    public Task<string> SerialGetState()
    {
        lock (_serialGate)
        {
            return Task.FromResult(BridgeResult.OkJson(GetOrCreateSerialLocked().GetState()));
        }
    }

    /// <summary>
    /// 取下拉选项（串口列表 + 波特率 / 校验位 / 数据位 / 停止位候选）。
    /// </summary>
    /// <remarks>
    /// 选项由 C# 侧给出，保证与 <see cref="SerialPortService"/> 的解析分支**单一来源**，
    /// 避免前端另抄一份常量后与宿主漂移。
    /// </remarks>
    public Task<string> SerialOptions() =>
        Task.FromResult(BridgeResult.OkJson(new
        {
            ports = SerialPortService.GetPortNames(),
            baudRates = SerialPortService.BaudRates,
            parities = SerialPortService.Parities,
            dataBitsOptions = SerialPortService.DataBitsOptions,
            stopBitsOptions = SerialPortService.StopBitsOptions,
        }));

    // ---------------------------------------------------------------------
    // 开关
    // ---------------------------------------------------------------------

    /// <summary>
    /// 打开串口。
    /// </summary>
    public Task<string> SerialOpen(
        string portName, string baudRate, string parity, string dataBits, string stopBits)
    {
        SerialResult result;
        lock (_serialGate)
        {
            result = GetOrCreateSerialLocked().Open(portName, baudRate, parity, dataBits, stopBits);
        }

        return Task.FromResult(ToSerialJson(result));
    }

    /// <summary>
    /// 关闭串口。
    /// </summary>
    public Task<string> SerialClose()
    {
        SerialResult result;
        lock (_serialGate)
        {
            result = GetOrCreateSerialLocked().Close();
        }

        return Task.FromResult(ToSerialJson(result));
    }

    // ---------------------------------------------------------------------
    // 收发
    // ---------------------------------------------------------------------

    /// <summary>
    /// 手动发送发送区内容。
    /// </summary>
    /// <param name="text">
    /// 发送区文本（十六进制模式下为十六进制串）。
    /// </param>
    /// <param name="txHex">
    /// 是否处于"十六进制发送"模式（字符串 <c>"true"</c>）。
    /// </param>
    public Task<string> SerialSend(string text, string txHex)
    {
        SerialResult result;
        lock (_serialGate)
        {
            result = GetOrCreateSerialLocked().Send(text, IsTrue(txHex));
        }

        return Task.FromResult(ToSerialJson(result));
    }

    /// <summary>
    /// 发送文件内容。
    /// </summary>
    /// <param name="filePath">
    /// 文件路径（前端经 <c>file.PickOpen</c> 选择）。
    /// </param>
    public Task<string> SerialSendFile(string filePath)
    {
        SerialResult result;
        lock (_serialGate)
        {
            result = GetOrCreateSerialLocked().SendFile(filePath);
        }

        return Task.FromResult(ToSerialJson(result));
    }

    /// <summary>
    /// 保存接收区内容到文件。
    /// </summary>
    /// <param name="filePath">
    /// 保存路径（前端经 <c>file.PickSave</c> 选择）。
    /// </param>
    public Task<string> SerialSaveRx(string filePath)
    {
        SerialResult result;
        lock (_serialGate)
        {
            result = GetOrCreateSerialLocked().SaveRx(filePath);
        }

        return Task.FromResult(ToSerialJson(result));
    }

    // ---------------------------------------------------------------------
    // 显示选项
    // ---------------------------------------------------------------------

    /// <summary>
    /// 切换"十六进制显示"（会对已有显示文本就地重编码）。
    /// </summary>
    public Task<string> SerialSetRxHex(string on)
    {
        SerialResult result;
        lock (_serialGate)
        {
            result = GetOrCreateSerialLocked().SetRxHex(IsTrue(on));
        }

        return Task.FromResult(ToSerialJson(result));
    }

    /// <summary>
    /// 切换"显示接收时间"（仅影响后续接收行的前缀）。
    /// </summary>
    public Task<string> SerialSetRxShowTime(string on)
    {
        SerialResult result;
        lock (_serialGate)
        {
            result = GetOrCreateSerialLocked().SetRxShowTime(IsTrue(on));
        }

        return Task.FromResult(ToSerialJson(result));
    }

    /// <summary>
    /// 暂停 / 恢复显示（新实现补全的能力，见差异表）。
    /// </summary>
    public Task<string> SerialSetPaused(string on)
    {
        SerialResult result;
        lock (_serialGate)
        {
            result = GetOrCreateSerialLocked().SetPaused(IsTrue(on));
        }

        return Task.FromResult(ToSerialJson(result));
    }

    /// <summary>
    /// 文本 ↔ 十六进制互转（供发送框在切换"十六进制发送"时就地转换）。
    /// </summary>
    /// <remarks>
    /// 转换依赖 .NET 编码器（<c>Encoding.Default</c>，即 UTF-8），前端无法等价复现，
    /// 故这一步也走桥接；返回转换后的文本。
    /// </remarks>
    /// <param name="text">
    /// 待转换文本。
    /// </param>
    /// <param name="toHex">
    /// <c>"true"</c> = 转十六进制。
    /// </param>
    public Task<string> SerialConvertText(string text, string toHex) =>
        Task.FromResult(BridgeResult.OkJson(new
        {
            text = SerialPortService.ConvertText(text, IsTrue(toHex)),
        }));

    // ---------------------------------------------------------------------
    // 计数与清空
    // ---------------------------------------------------------------------

    /// <summary>
    /// 清空接收区。
    /// </summary>
    public Task<string> SerialClearRx()
    {
        SerialResult result;
        lock (_serialGate)
        {
            result = GetOrCreateSerialLocked().ClearRx();
        }

        return Task.FromResult(ToSerialJson(result));
    }

    /// <summary>
    /// 清空收发计数。
    /// </summary>
    public Task<string> SerialClearCounters()
    {
        SerialResult result;
        lock (_serialGate)
        {
            result = GetOrCreateSerialLocked().ClearCounters();
        }

        return Task.FromResult(ToSerialJson(result));
    }

    /// <summary>
    /// 释放串口会话（页面卸载时调用）。
    /// </summary>
    public Task<string> SerialReset()
    {
        SerialPortService? service;
        lock (_serialGate)
        {
            service = _serial;
            _serial = null;
        }

        service?.Dispose();
        return Task.FromResult(BridgeResult.OkJson(new { reset = true }));
    }

    // ---------------------------------------------------------------------
    // 内部辅助
    // ---------------------------------------------------------------------

    /// <summary>
    /// 取服务实例，无则创建（调用方须持锁）。
    /// </summary>
    private SerialPortService GetOrCreateSerialLocked()
    {
        if (_serial is not null)
        {
            return _serial;
        }

        _serial = new SerialPortService(
            state => _eventHub.Publish(HostMessageNames.SerialState, new
            {
                open = state.Open,
                portText = state.PortText,
                ports = state.Ports,
                rxCount = state.RxCount,
                txCount = state.TxCount,
                paused = state.Paused,
            }),
            (text, append) => _eventHub.Publish(HostMessageNames.SerialRx, new { text, append }));

        return _serial;
    }

    /// <summary>
    /// 把服务层结果转成桥接 JSON；失败时回失败码 + 词条键（文案归前端）。
    /// </summary>
    private static string ToSerialJson(SerialResult result)
    {
        if (result.Ok)
        {
            return BridgeResult.OkJson(new { ok = true });
        }

        // code → 词条键：`NoPort` → `pages.serialPortDebug.errors.noPort`
        string key = $"pages.serialPortDebug.errors.{char.ToLowerInvariant(result.Code[0])}{result.Code[1..]}";
        return BridgeResult.FailJson(result.Code, result.Message, key, new { msg = result.Message });
    }

    /// <summary>
    /// 按桥接约定把字符串参数当布尔解析（<c>"true"</c> 才算真）。
    /// </summary>
    private static bool IsTrue(string value) =>
        bool.TryParse(value, out bool parsed) && parsed;
}
