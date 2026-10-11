using System.IO;
using System.IO.Ports;
using System.Text;

namespace Yuandl.DevTools.Services.Serial;

/// <summary>
/// 串口调试服务——转录旧工程 <c>Views/Pages/Debugging/SerialPortPage.xaml.cs</c>（603 行，自包含 code-behind）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么全在 C# 侧</b>：浏览器无法访问串口（属**系统边界**能力），按搬运判据必须留在宿主。
/// </para>
/// <para>
/// <b>为什么显示缓冲也留在 C# 侧</b>：旧版的"十六进制显示"切换会对**已有显示文本**做
/// 重新编码（<c>Encoding.Default.GetBytes</c> 转十六进制 / 反向解码），而"发送框"切换
/// 同样如此。这套转换依赖 .NET 的编码器，前端无法等价复现，故显示缓冲由本服务持有，
/// 前端只做镜像渲染。
/// </para>
/// <para>
/// <b>编码语义照搬</b>：旧版同时用了两种编码 —— <see cref="SerialPort.Encoding"/>（默认
/// <see cref="Encoding.ASCII"/>，用于 <c>Write(string)</c> / <c>ReadExisting()</c>）和
/// <c>Encoding.Default</c>（用于十六进制切换时的重编码）。本实现**不显式设置**
/// <see cref="SerialPort.Encoding"/>、并原样使用 <c>Encoding.Default</c>，因此与旧版逐字节一致。
/// </para>
/// <para>
/// <b>注意</b>：旧工程与本工程都是 .NET 8，故 <c>Encoding.Default</c> 是 **UTF-8** 而非
/// 系统 ANSI 代码页（这是 .NET Framework 与 .NET Core+ 的语义差异）。两边同为 UTF-8，
/// 行为一致；不要"顺手"改成 <c>Encoding.GetEncoding(936)</c>，那会改变行为。
/// </para>
/// </remarks>
public sealed class SerialPortService : IDisposable
{
    /// <summary>可选的波特率（旧版 <c>comboBoxBaundRate</c> 的固定项，顺序照旧）。</summary>
    public static readonly string[] BaudRates = { "9600", "19200", "38400", "57600", "115200" };

    /// <summary>可选的校验位（旧版按 <c>SelectedIndex</c> 0~4 映射，名称顺序照旧）。</summary>
    public static readonly string[] Parities = { "NONE", "ODD", "EVEN", "MARK", "SPACE" };

    /// <summary>可选的数据位（旧版默认选中索引 3 = 8）。</summary>
    public static readonly string[] DataBitsOptions = { "5", "6", "7", "8" };

    /// <summary>
    /// 可选的停止位（旧版把 <c>1.5</c> 注释掉并注明"参数错误"，故只有 1 / 2）。
    /// </summary>
    public static readonly string[] StopBitsOptions = { "1", "2" };

    /// <summary>接收区时间戳格式（与旧版 <c>ToString("【yyyy-MM-dd HH:mm:ss:ffff】")</c> 一致）。</summary>
    private const string TimeFormat = "【yyyy-MM-dd HH:mm:ss:ffff】";

    private readonly Action<SerialState> _onState;
    private readonly Action<string, bool> _onRx;
    private readonly object _gate = new();

    private readonly SerialPort _port = new();

    /// <summary>显示缓冲（镜像旧版 <c>textBoxRx.Text</c>；十六进制切换时就地重编码）。</summary>
    private string _rxText = string.Empty;

    private int _rxCount;
    private int _txCount;
    private bool _rxHex;
    private bool _rxShowTime;
    private bool _paused;
    private string _portText = string.Empty;
    private bool _disposed;

    /// <summary>构造服务。</summary>
    /// <param name="onState">状态回推（开关/计数/状态文本变化时调用）。</param>
    /// <param name="onRx">
    /// 接收区文本回推。第二参数 <c>append</c>：<see langword="true"/> 表示追加一段，
    /// <see langword="false"/> 表示**整体替换**（十六进制切换、取消暂停时使用）。
    /// </param>
    public SerialPortService(Action<SerialState> onState, Action<string, bool> onRx)
    {
        _onState = onState;
        _onRx = onRx;
        _port.DataReceived += OnDataReceived;
    }

    /// <summary>
    /// 枚举本机串口（转录旧版 <c>SerialPortCommTool_Loaded</c> 的
    /// <c>GetPortNames()</c> + <c>Array.Sort</c>）。
    /// </summary>
    /// <remarks>
    /// <c>Array.Sort</c> 是**字典序**，故 <c>COM10</c> 排在 <c>COM2</c> 之前 —— 属旧版行为，照留。
    /// </remarks>
    public static string[] GetPortNames()
    {
        string[] ports = SerialPort.GetPortNames();
        Array.Sort(ports);
        return ports;
    }

    /// <summary>取当前状态快照。</summary>
    public SerialState GetState()
    {
        lock (_gate)
        {
            return SnapshotLocked();
        }
    }

    /// <summary>
    /// 打开串口（转录旧版 <c>ButtonOpenCommPort_Click</c> 的打开分支）。
    /// </summary>
    /// <param name="portName">串口号（旧版 <c>comboBoxCommPort.Text</c>）。</param>
    /// <param name="baudRate">波特率文本。</param>
    /// <param name="parity">校验位名称（<c>NONE</c>/<c>ODD</c>/<c>EVEN</c>/<c>MARK</c>/<c>SPACE</c>）。</param>
    /// <param name="dataBits">数据位文本。</param>
    /// <param name="stopBits">停止位文本（<c>1</c>/<c>2</c>）。</param>
    /// <remarks>
    /// 旧版把"打开/关闭"写在同一个按钮里、按 <c>serialPort1.IsOpen</c> 隐式分流；
    /// 新实现拆成 <see cref="Open"/> / <see cref="Close"/> 两个显式方法，由前端按当前状态选择，
    /// 语义等价且不必依赖"点两下"式的隐式状态。
    /// </remarks>
    public SerialResult Open(
        string portName, string baudRate, string parity, string dataBits, string stopBits)
    {
        if (string.IsNullOrWhiteSpace(portName))
        {
            // 旧版：Notification.Error("友情提示", "请先选择串口")
            return SerialResult.Fail("NoPort", "友情提示", "请先选择串口");
        }

        try
        {
            // 转录 SetSerialPortProperty（旧版先设参数再 Open）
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
            // 旧版：Notification.Error("错误提示", ex.Message)
            // 差异：旧版在 SetSerialPortProperty 里已把参数回显写进状态栏，失败后仍残留；
            // 新实现只在打开成功后回显（失败时保持空串），避免"显示着参数却没打开"的误导。
            PushState();
            return SerialResult.Fail("OpenFailed", "错误提示", ex.Message);
        }
    }

    /// <summary>关闭串口并刷新串口列表（转录旧版 <c>ButtonOpenCommPort_Click</c> 的关闭分支）。</summary>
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
            return SerialResult.Fail("CloseFailed", "错误提示", ex.Message);
        }
    }

    /// <summary>
    /// 手动发送当前发送区内容（转录旧版 <c>SerialPortSendTextDat</c>）。
    /// </summary>
    /// <param name="text">发送区文本（十六进制模式下为十六进制串）。</param>
    /// <param name="txHex">是否处于"十六进制发送"模式。</param>
    /// <remarks>
    /// 旧版这里**不检查串口是否打开**，未打开时靠 <c>Write</c> 抛异常 → 统一提示；
    /// 该行为照留（差异见 README §6.44）。
    /// </remarks>
    public SerialResult Send(string text, bool txHex)
    {
        if (text.Length <= 0)
        {
            // 旧版：Notification.Error("错误提示", "发送内容不能为空")
            return SerialResult.Fail("EmptyMessage", "错误提示", "发送内容不能为空");
        }

        try
        {
            if (txHex)
            {
                // 转录旧版 bTxHexChecked == true 分支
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
            return SerialResult.Fail("SendFailed", "错误提示", ex.Message);
        }
    }

    /// <summary>发送文件内容（转录旧版 <c>ButtonTxFile_Click</c>）。</summary>
    /// <param name="filePath">文件路径（前端经 <c>file.pickOpen</c> 选择）。</param>
    /// <remarks>
    /// 旧版注释指出"不能发送中文，中文接收到的都是？？？？？"—— 因为
    /// <c>SerialPort.Encoding</c> 默认 ASCII 且写的是 <c>string</c>。该行为照留。
    /// 旧版另有一个按行发送的 <c>SerialSendFileThread</c>，**从未被调用**（死代码），故不迁。
    /// </remarks>
    public SerialResult SendFile(string filePath)
    {
        if (!_port.IsOpen)
        {
            // 旧版：Notification.Error("错误提示", "端口未打开")
            return SerialResult.Fail("NotOpen", "错误提示", "端口未打开");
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
            return SerialResult.Fail("SendFileFailed", "错误提示", ex.Message);
        }
    }

    /// <summary>切换"十六进制显示"（转录旧版 <c>CheckBoxRxHEX_CheckedChanged</c>）。</summary>
    /// <param name="hex">是否启用十六进制显示。</param>
    /// <remarks>
    /// 旧版对**已有显示文本**就地重编码：开启时用 <c>Encoding.Default.GetBytes</c> 转十六进制，
    /// 关闭时把十六进制解回字节再解码。空文本时不做任何处理。
    /// </remarks>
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

    /// <summary>切换"显示接收时间"（旧版 <c>checkBoxRxTime</c>，仅影响后续接收行的前缀）。</summary>
    /// <param name="show">是否显示时间。</param>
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
    /// <b>差异</b>：旧版 XAML 有 <c>checkBoxPauseRx</c>「暂停显示」但**没有接任何事件处理**
    /// （点了没反应）。新实现把它做成真正的功能：暂停期间不再追加显示，但**计数照常**，
    /// 恢复时一次性回推完整缓冲，不丢数据。
    /// </remarks>
    /// <param name="paused">是否暂停显示。</param>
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

    /// <summary>清空接收区（转录旧版 <c>ButtonEmptyRxBuffer_Click</c>）。</summary>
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
    /// 保存接收区内容到文件（转录旧版 <c>ButtonSaveRxData_Click</c>）。
    /// </summary>
    /// <param name="filePath">保存路径（前端经 <c>file.pickSave</c> 选择）。</param>
    /// <remarks>差异：旧版此处**没有 try/catch**（写失败会直接冒泡），新实现按结果模式回报。</remarks>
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
            return SerialResult.Fail("SaveRxFailed", "错误提示", ex.Message);
        }
    }

    /// <summary>清空收发计数（转录旧版 <c>ButtonCleanTxRxCnt_Click</c>）。</summary>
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
    /// 文本 ↔ 十六进制互转（转录旧版十六进制切换时的重编码，供发送框就地转换复用）。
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

    /// <summary>释放（关闭串口；页面卸载时调用）。</summary>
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

    // ---------------------------------------------------------------------
    // 内部实现
    // ---------------------------------------------------------------------

    /// <summary>
    /// 串口数据到达（转录旧版 <c>SerialPort1_DataReceived</c>）。
    /// </summary>
    /// <remarks>
    /// <b>差异</b>：旧版先 <c>mRxDatCnt += BytesToRead</c>、随后（同一分支内）**再读一次**
    /// <c>BytesToRead</c> 申请数组——两次取值之间若有新数据到达会导致计数与读取长度不一致。
    /// 新实现只取一次 <c>BytesToRead</c> 并贯穿使用，消除该竞争。
    /// </remarks>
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
                // 关端口瞬间可能抛，与旧版一致地静默结束本次回调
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

    /// <summary>把十六进制串解析为字节（转录旧版 <c>StrToHexBytes</c>）。</summary>
    /// <remarks>
    /// <b>怪癖照留</b>：奇数长度时旧版是 <c>Insert(Length - 1, "0")</c> —— 把 0 插在**倒数第二位**，
    /// 而不是补在末尾。例：<c>"ABC" → "AB0C"</c>（0xAB, 0x0C），而非直觉的 <c>"ABC0"</c>。
    /// </remarks>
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

    /// <summary>回推状态（须在锁外调用）。</summary>
    private void PushState()
    {
        SerialState state;
        lock (_gate)
        {
            state = SnapshotLocked();
        }

        _onState(state);
    }

    /// <summary>组装状态快照（调用方须已持锁）。</summary>
    private SerialState SnapshotLocked() => new(
        _port.IsOpen,
        _port.IsOpen ? "关闭串口" : "打开串口",
        _portText,
        GetPortNames(),
        _rxCount,
        _txCount,
        _paused);
}
