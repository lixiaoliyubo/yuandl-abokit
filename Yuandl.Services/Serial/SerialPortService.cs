// 【模块】Yuandl.Services/Serial/SerialPortService.cs
// 【前端入口】经宿主桥接 NativeBridge.Serial 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.IO;
using System.IO.Ports;
using System.Text;

namespace Yuandl.Services.Serial;

/// <summary>
/// 串口调试服务。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么全在 C# 侧</b>：浏览器无法访问串口（属**系统边界**能力），按宿主边界判据必须留在宿主。
/// </para>
/// <para>
/// <b>为什么显示缓冲也留在 C# 侧</b>：「十六进制显示」切换会对**已有显示文本**做
/// 重新编码（<c>Encoding.Default.GetBytes</c> 转十六进制 / 反向解码），而「发送框」切换
/// 同样如此。这套转换依赖 .NET 的编码器，前端无法等价复现，故显示缓冲由本服务持有，
/// 前端只做镜像渲染。
/// </para>
/// <para>
/// <b>编码语义</b>：同时用到两种编码 —— <see cref="SerialPort.Encoding"/>（默认
/// <see cref="Encoding.ASCII"/>，用于 <c>Write(string)</c> / <c>ReadExisting()</c>）和
/// <c>Encoding.Default</c>（用于十六进制切换时的重编码）。本实现**不显式设置**
/// <see cref="SerialPort.Encoding"/>、并原样使用 <c>Encoding.Default</c>。
/// </para>
/// <para>
/// <b>注意</b>：<c>Encoding.Default</c> 是 **UTF-8** 而非
/// 系统 ANSI 代码页（.NET Framework 与 .NET Core+ 的语义差异）。
/// 不要「顺手」改成 <c>Encoding.GetEncoding(936)</c>，那会改变行为。
/// </para>
/// </remarks>
public sealed class SerialPortService : IDisposable
{
    /// <summary>
    /// 可选的波特率（固定项，顺序固定）。
    /// </summary>
    public static readonly string[] BaudRates = { "9600", "19200", "38400", "57600", "115200" };

    /// <summary>
    /// 可选的校验位（按索引 0~4 映射，名称顺序固定）。
    /// </summary>
    public static readonly string[] Parities = { "NONE", "ODD", "EVEN", "MARK", "SPACE" };

    /// <summary>
    /// 可选的数据位（默认选中索引 3 = 8）。
    /// </summary>
    public static readonly string[] DataBitsOptions = { "5", "6", "7", "8" };

    /// <summary>
    /// 可选的停止位（<c>1.5</c> 会报"参数错误"，故只有 1 / 2）。
    /// </summary>
    public static readonly string[] StopBitsOptions = { "1", "2" };

    /// <summary>
    /// 接收区时间戳格式（<c>ToString("【yyyy-MM-dd HH:mm:ss:ffff】")</c>）。
    /// </summary>
    private const string TimeFormat = "【yyyy-MM-dd HH:mm:ss:ffff】";

    private readonly Action<SerialState> _onState;
    private readonly Action<string, bool> _onRx;
    private readonly object _gate = new();

    private readonly SerialPort _port = new();

    /// <summary>
    /// 显示缓冲（接收区文本镜像；十六进制切换时就地重编码）。
    /// </summary>
    private string _rxText = string.Empty;

    private int _rxCount;
    private int _txCount;
    private bool _rxHex;
    private bool _rxShowTime;
    private bool _paused;
    private string _portText = string.Empty;
    private bool _disposed;

    /// <summary>
    /// 构造服务。
    /// </summary>
    /// <param name="onState">状态回推（开关/计数/状态文本变化时调用）。</param>
    /// <param name="onRx">接收区文本回推。第二参数 <c>append</c>：<see langword="true"/> 表示追加一段，<see langword="false"/> 表示**整体替换**（十六进制切换、取消暂停时使用）。</param>
    public SerialPortService(Action<SerialState> onState, Action<string, bool> onRx)
    {
        _onState = onState;
        _onRx = onRx;
        _port.DataReceived += OnDataReceived;
    }

    /// <summary>
    /// 枚举本机串口（<c>GetPortNames()</c> + <c>Array.Sort</c>）。
    /// </summary>
    /// <remarks>
    /// <c>Array.Sort</c> 是**字典序**，故 <c>COM10</c> 排在 <c>COM2</c> 之前（固定行为）。
    /// </remarks>
    /// <returns>本机串口名数组（已按字典序排序）；无串口时为空数组。</returns>
    public static string[] GetPortNames()
    {
        string[] ports = SerialPort.GetPortNames();
        Array.Sort(ports);
        return ports;
    }

    /// <summary>
    /// 取当前状态快照。
    /// </summary>
    /// <returns>含开关状态、端口参数文本、串口列表、收发计数与暂停标志的快照。</returns>
    public SerialState GetState()
    {
        lock (_gate)
        {
            return SnapshotLocked();
        }
    }

    /// <summary>
    /// 打开串口。
    /// </summary>
    /// <param name="portName">串口号。</param>
    /// <param name="baudRate">波特率文本。</param>
    /// <param name="parity">校验位名称（<c>NONE</c>/<c>ODD</c>/<c>EVEN</c>/<c>MARK</c>/<c>SPACE</c>）。</param>
    /// <param name="dataBits">数据位文本。</param>
    /// <param name="stopBits">停止位文本（<c>1</c>/<c>2</c>）。</param>
    /// <remarks>
    /// 「打开/关闭」拆成 <see cref="Open"/> / <see cref="Close"/> 两个显式方法，
    /// 由前端按当前状态选择。
    /// </remarks>
    /// <returns>成功结果；失败时带错误码（<c>NoPort</c> / <c>OpenFailed</c>）与异常原文。</returns>
    public SerialResult Open(
        string portName, string baudRate, string parity, string dataBits, string stopBits)
    {
        if (string.IsNullOrWhiteSpace(portName))
        {
            // 未选择串口
            return SerialResult.Fail("NoPort", string.Empty);
        }

        try
        {
            // 先设参数再 Open
            _port.PortName = portName.Trim();
            _port.BaudRate = int.Parse(baudRate.Trim());
            _port.Parity = parity.Trim().ToUpperInvariant() switch
            {
                "ODD" => Parity.Odd,
                "EVEN" => Parity.Even,
                "MARK" => Parity.Mark,
                "SPACE" => Parity.Space,
                _ => Parity.None,
            };
            _port.StopBits = stopBits.Trim() == "2" ? StopBits.Two : StopBits.One;
            _port.DataBits = int.Parse(dataBits.Trim());

            string portText = string.Join(
                ',',
                _port.PortName,
                _port.BaudRate.ToString(),
                parity.Trim(),
                _port.DataBits.ToString(),
                stopBits.Trim());

            _port.Open();

            lock (_gate)
            {
                _portText = portText;
            }

            PushState();
            return SerialResult.Success;
        }
        catch (Exception ex)
        {
            // 打开失败时不回显参数（保持空串），避免"显示着参数却没打开"的误导。
            PushState();
            return SerialResult.Fail("OpenFailed", ex.Message);
        }
    }

    /// <summary>
    /// 关闭串口并刷新串口列表。
    /// </summary>
    /// <returns>成功结果；关闭异常时带错误码 <c>CloseFailed</c> 与异常原文。</returns>
    public SerialResult Close()
    {
        try
        {
            _port.Close();

            lock (_gate)
            {
                _portText = string.Empty;
            }

            PushState();
            return SerialResult.Success;
        }
        catch (Exception ex)
        {
            PushState();
            return SerialResult.Fail("CloseFailed", ex.Message);
        }
    }

    /// <summary>
    /// 手动发送当前发送区内容。
    /// </summary>
    /// <param name="text">发送区文本（十六进制模式下为十六进制串）。</param>
    /// <param name="txHex">是否处于"十六进制发送"模式。</param>
    /// <remarks>
    /// 不检查串口是否打开，未打开时靠 <c>Write</c> 抛异常 → 统一提示（固定行为）。
    /// </remarks>
    /// <returns>成功结果；内容为空或写入异常时带错误码（<c>EmptyMessage</c> / <c>SendFailed</c>）。</returns>
    public SerialResult Send(string text, bool txHex)
    {
        if (text.Length <= 0)
        {
            // 内容为空
            return SerialResult.Fail("EmptyMessage", string.Empty);
        }

        try
        {
            if (txHex)
            {
                // 十六进制发送分支
                string stripped = text.Replace(" ", string.Empty);
                byte[] buffer = StrToHexBytes(stripped);
                _port.Write(buffer, 0, buffer.Length);
                lock (_gate)
                {
                    _txCount += stripped.Length / 2;
                }
            }
            else
            {
                _port.Write(text);
                lock (_gate)
                {
                    _txCount += text.Length;
                }
            }

            PushState();
            return SerialResult.Success;
        }
        catch (Exception ex)
        {
            return SerialResult.Fail("SendFailed", ex.Message);
        }
    }

    /// <summary>
    /// 发送文件内容。
    /// </summary>
    /// <param name="filePath">文件路径（前端经 <c>file.pickOpen</c> 选择）。</param>
    /// <remarks>
    /// 注意：<c>SerialPort.Encoding</c> 默认 ASCII 且写的是 <c>string</c>，
    /// 中文会收到「？」—— 固定行为。
    /// </remarks>
    /// <returns>成功结果；端口未打开或读取失败时带错误码（<c>NotOpen</c> / <c>SendFileFailed</c>）。</returns>
    public SerialResult SendFile(string filePath)
    {
        if (!_port.IsOpen)
        {
            // 端口未打开
            return SerialResult.Fail("NotOpen", string.Empty);
        }

        try
        {
            using var reader = new StreamReader(filePath.Trim(), Encoding.Default);
            _port.Write(reader.ReadToEnd());
            reader.Close();
            return SerialResult.Success;
        }
        catch (Exception ex)
        {
            return SerialResult.Fail("SendFileFailed", ex.Message);
        }
    }

    /// <summary>
    /// 切换"十六进制显示"。
    /// </summary>
    /// <param name="hex">是否启用十六进制显示。</param>
    /// <remarks>
    /// 对**已有显示文本**就地重编码：开启时用 <c>Encoding.Default.GetBytes</c> 转十六进制，
    /// 关闭时把十六进制解回字节再解码。空文本时不做任何处理。
    /// </remarks>
    /// <returns>恒为成功结果；转换后的整段文本经接收区回调推送。</returns>
    public SerialResult SetRxHex(bool hex)
    {
        string converted;
        lock (_gate)
        {
            _rxHex = hex;
            converted = _rxText.Length > 0 ? ConvertText(_rxText, hex) : _rxText;
            _rxText = converted;
        }

        _onRx(converted, false);
        PushState();
        return SerialResult.Success;
    }

    /// <summary>
    /// 切换"显示接收时间"（仅影响后续接收行的前缀）。
    /// </summary>
    /// <param name="show">是否显示时间。</param>
    /// <returns>恒为成功结果。</returns>
    public SerialResult SetRxShowTime(bool show)
    {
        lock (_gate)
        {
            _rxShowTime = show;
        }

        return SerialResult.Success;
    }

    /// <summary>
    /// 暂停/恢复显示。
    /// </summary>
    /// <remarks>
    /// 暂停期间不再追加显示，但**计数照常**，
    /// 恢复时一次性回推完整缓冲，不丢数据。
    /// </remarks>
    /// <param name="paused">是否暂停显示。</param>
    /// <returns>恒为成功结果；恢复显示时缓冲内容经接收区回调整体替换。</returns>
    public SerialResult SetPaused(bool paused)
    {
        string full;
        lock (_gate)
        {
            _paused = paused;
            full = _rxText;
        }

        if (!paused)
        {
            _onRx(full, false);
        }

        PushState();
        return SerialResult.Success;
    }

    /// <summary>
    /// 清空接收区。
    /// </summary>
    /// <returns>恒为成功结果；清空后的空串经接收区回调整体替换。</returns>
    public SerialResult ClearRx()
    {
        lock (_gate)
        {
            _rxText = string.Empty;
        }

        _onRx(string.Empty, false);
        return SerialResult.Success;
    }

    /// <summary>
    /// 保存接收区内容到文件。
    /// </summary>
    /// <param name="filePath">保存路径（前端经 <c>file.pickSave</c> 选择）。</param>
    /// <remarks>
    /// 写失败按结果模式回报，不抛出。
    /// </remarks>
    /// <returns>成功结果；写入异常时带错误码 <c>SaveRxFailed</c> 与异常原文。</returns>
    public SerialResult SaveRx(string filePath)
    {
        try
        {
            string content;
            lock (_gate)
            {
                content = _rxText;
            }

            using var writer = new StreamWriter(filePath, false);
            writer.Write(content);
            writer.Close();
            return SerialResult.Success;
        }
        catch (Exception ex)
        {
            return SerialResult.Fail("SaveRxFailed", ex.Message);
        }
    }

    /// <summary>
    /// 清空收发计数。
    /// </summary>
    /// <returns>恒为成功结果；清零后立即推送新状态。</returns>
    public SerialResult ClearCounters()
    {
        lock (_gate)
        {
            _rxCount = 0;
            _txCount = 0;
        }

        PushState();
        return SerialResult.Success;
    }

    /// <summary>
    /// 文本 ↔ 十六进制互转（供发送框就地转换复用）。
    /// </summary>
    /// <param name="text">待转换文本。</param>
    /// <param name="toHex"><see langword="true"/> = 转十六进制；<see langword="false"/> = 十六进制转文本。</param>
    /// <returns>转换结果；空串原样返回。</returns>
    public static string ConvertText(string text, bool toHex)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        if (toHex)
        {
            byte[] bytes = Encoding.Default.GetBytes(text);
            var builder = new StringBuilder(bytes.Length * 3);
            foreach (byte b in bytes)
            {
                builder.Append(b.ToString("X2")).Append(' ');
            }

            return builder.ToString();
        }

        byte[] parsed = StrToHexBytes(text.Replace(" ", string.Empty));
        return Encoding.Default.GetString(parsed);
    }

    /// <summary>
    /// 释放（关闭串口；页面卸载时调用）。
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            _port.DataReceived -= OnDataReceived;
            if (_port.IsOpen)
            {
                _port.Close();
            }
        }
        catch (Exception)
        {
            // 释放路径不抛，避免卸载时炸掉页面
        }

        _port.Dispose();
    }

    // 内部实现

    /// <summary>
    /// 串口数据到达。
    /// </summary>
    /// <remarks>
    /// 只取一次 <c>BytesToRead</c> 并贯穿使用，
    /// 避免计数与读取长度之间因新数据到达产生不一致。
    /// </remarks>
    /// <param name="sender">串口实例（未使用）。</param>
    /// <param name="e">数据到达事件参数（未使用）。</param>
    private void OnDataReceived(object sender, SerialDataReceivedEventArgs e)
    {
        string appended;

        lock (_gate)
        {
            if (_disposed || !_port.IsOpen)
            {
                return;
            }

            int available;
            try
            {
                available = _port.BytesToRead;
            }
            catch (Exception)
            {
                // 关端口瞬间可能抛，静默结束本次回调
                return;
            }

            _rxCount += available;

            string chunk;
            if (_rxHex)
            {
                if (available <= 0)
                {
                    return;
                }

                byte[] buffer = new byte[available];
                _port.Read(buffer, 0, buffer.Length);
                var builder = new StringBuilder(buffer.Length * 3);
                foreach (byte b in buffer)
                {
                    builder.Append(b.ToString("X2")).Append(' ');
                }

                chunk = builder.ToString();
            }
            else
            {
                chunk = _port.ReadExisting();
            }

            appended = _rxShowTime
                ? DateTime.Now.ToString(TimeFormat) + chunk + "\n"
                : chunk;

            _rxText += appended;
        }

        if (!_paused)
        {
            _onRx(appended, true);
        }

        PushState();
    }

    /// <summary>
    /// 把十六进制串解析为字节。
    /// </summary>
    /// <remarks>
    /// <b>已知怪癖</b>：奇数长度时把 0 插在**倒数第二位**（<c>Insert(Length - 1, "0")</c>），
    /// 而不是补在末尾。例：<c>"ABC" → "AB0C"</c>（0xAB, 0x0C），而非直觉的 <c>"ABC0"</c>。
    /// </remarks>
    /// <param name="strToConv">纯十六进制字符（两位一字节，不含空格）。</param>
    /// <returns>解析出的字节数组；奇数长度按上述规则补 0。</returns>
    private static byte[] StrToHexBytes(string strToConv)
    {
        if (strToConv.Length % 2 != 0)
        {
            strToConv = strToConv.Insert(strToConv.Length - 1, "0");
        }

        byte[] bytesHex = new byte[strToConv.Length / 2];
        for (int i = 0; i < strToConv.Length / 2; i++)
        {
            bytesHex[i] = Convert.ToByte(strToConv.Substring(2 * i, 2), 16);
        }

        return bytesHex;
    }

    /// <summary>
    /// 回推状态（须在锁外调用）。
    /// </summary>
    private void PushState()
    {
        SerialState state;
        lock (_gate)
        {
            state = SnapshotLocked();
        }

        _onState(state);
    }

    /// <summary>
    /// 组装状态快照（调用方须已持锁）。
    /// </summary>
    /// <returns>按开关、参数文本、串口列表、收发计数、暂停标志顺序构造的状态对象。</returns>
    private SerialState SnapshotLocked() => new(
        _port.IsOpen,
        _portText,
        GetPortNames(),
        _rxCount,
        _txCount,
        _paused);
}
