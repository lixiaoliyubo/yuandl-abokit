// 【模块】Yuandl.Services/Speech/EdgeTTSService.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.IO;
using System.Net.WebSockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Yuandl.Common.Helper;
using Yuandl.Entity.ExtModels;
using Yuandl.Entity.VMModel;

namespace Yuandl.Services.Speech;

/// <summary>
/// 语音合成服务接口
/// https://speech.platform.bing.com/consumer/speech/synthesize/readaloud/voices/list?trustedclienttoken=6A5AA1D4EAFF4E9FB37E23D68491D6F4
/// </summary>
/// <remarks>
/// 🔴 <b>握手身份（已登记 README §6.57 / tools/probe-tts-ws*.mjs）</b>：
/// 微软按 <c>User-Agent</c> 里的 Chromium 大版本校验来源。同一 GEC、同一主机、同一时刻的受控对照实测：
/// 大版本 130 → <c>403 Forbidden</c>，143 → <c>101 Switching Protocols</c>
/// （<c>Accept-Encoding</c>、<c>Sec-MS-GEC-Version</c> 经 2×2 因子隔离证明<b>均无影响</b>）。
/// 故必须补发与 Edge 一致的握手头。<br/>
/// 合成失败时<b>抛出显式异常</b>，由上层转成可见提示。
/// </remarks>
public class EdgeTTSService : IEdgeTTSService
{
    /// <summary>
    /// 用于派生握手身份与 <c>Sec-MS-GEC-Version</c> 的 Chromium 完整版本。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>单一真源</b>：<c>User-Agent</c>（取大版本）与 <c>Sec-MS-GEC-Version</c>
    /// （形如 <c>1-{完整版本}</c>）都由本常量派生，避免二者各自漂移。服务端收紧校验时<b>只改这一处</b>。
    /// 取值对齐参考实现 edge-tts（<c>src/edge_tts/constants.py</c> 的 CHROMIUM_FULL_VERSION）。
    /// </remarks>
    private const string ChromiumFullVersion = "143.0.3650.75";

    /// <summary>
    /// Edge「朗读」扩展使用的一次性客户端令牌（公开常量，非机密）。
    /// </summary>
    private const string TrustedClientToken = "6A5AA1D4EAFF4E9FB37E23D68491D6F4";

    /// <summary>
    /// Chromium 大版本（<see cref="UserAgent"/> 用）。
    /// </summary>
    private static readonly string ChromiumMajorVersion = ChromiumFullVersion[..ChromiumFullVersion.IndexOf('.')];

    /// <summary>
    /// 握手身份：伪装成 Edge 的「朗读」扩展发起的连接（服务端按此校验）。
    /// </summary>
    private static readonly string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) " +
        $"Chrome/{ChromiumMajorVersion}.0.0.0 Safari/537.36 Edg/{ChromiumMajorVersion}.0.0.0";

    /// <summary>
    /// 合成端点地址模板（<c>{0}</c> 由 v2 令牌填充，<c>{1}</c> 为 ConnectionId）。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>2026-10 起微软强制 v2 令牌</b>：<c>Sec-MS-GEC-Version</c> 升至 <c>2-</c> 前缀，
    /// 令牌本体改走 <see cref="SecMsGecV2"/>（CS64 + 修改版 SHA256），
    /// 旧版纯 SHA256（v1）全球范围被 403 拒绝；请求需带 <c>ConnectionId</c> 与 <c>Cookie: muid=</c>
    /// （对齐 edge-tts 7.3.x 参考实现）。
    /// </remarks>
    private static readonly string WebSocketUrlFormat =
        $"wss://speech.platform.bing.com/consumer/speech/synthesize/readaloud/edge/v1?TrustedClientToken={TrustedClientToken}&ConnectionId={{1}}&Sec-MS-GEC={{0}}&Sec-MS-GEC-Version=2-{ChromiumFullVersion}";

    /// <summary>
    /// 当前合成使用的 WebSocket 连接（每次合成新建、收尾释放）。
    /// </summary>
    private ClientWebSocket? _webSocket;

    /// <summary>
    /// 最近一次合成累计收到的音频字节。
    /// </summary>
    private List<byte>  binarys = new List<byte>();

    /// <summary>
    /// 日志记录器。
    /// </summary>
    private readonly ILogger<EdgeTTSService> _logger;

    /// <summary>
    /// 构造服务。
    /// </summary>
    /// <param name="logger">日志记录器（合成失败时记录原始异常）。</param>
    public EdgeTTSService(ILogger<EdgeTTSService> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// 最近一次合成实际拿到的音频字节数（0 表示一个音频帧都没收到）。
    /// </summary>
    /// <remarks>
    /// 补入：提供可查询的成败信号，上层可判断「没声音」是取消了还是失败了。
    /// </remarks>
    public int LastAudioLength => binarys.Count;

    /// <summary>
    /// 最近一次失败原因的**词条键**；<see langword="null"/> 表示走原始异常文本兜底。
    /// </summary>
    public string? LastErrorKey { get; private set; }

    /// <summary>
    /// 失败词条的占位符参数。
    /// </summary>
    public Dictionary<string, string>? LastErrorParams { get; private set; }

    /// <summary>
    /// 最近一次失败原因的原始文本（系统/服务端诊断数据，不直接上屏）。
    /// </summary>
    public string? LastError { get; private set; }

    /// <summary>
    /// 直接下载音频文件
    /// </summary>
    /// <param name="savePath">落盘路径；为空或还没有音频数据时不写文件。</param>
    /// <returns>语音信息列表</returns>
    public bool DownloadAudio(string savePath) {
        if (binarys.Count > 0) {
            if (!savePath.IsNullOrEmpty())
            {
                File.WriteAllBytes(savePath, binarys.ToArray());
                return true;
            }
        }
        return false;
    }
    /// <summary>
    /// 连接到服务器，发送音频配置和 SSML 数据，接收并处理语音数据 <see cref="SpeechSettings"/>"/>
    /// </summary>
    /// <param name="settings">设置</param>
    /// <param name="cancellationToken">取消</param>
    /// <returns>异步任务</returns>
    /// <exception cref="OperationCanceledException">调用方主动取消。</exception>
    /// <exception cref="SpeechSynthesisUnavailableException">服务端未返回任何音频数据（含握手被拒，如 403）。</exception>
    public async Task PalyAudioAsync(SpeechSettings settings, CancellationToken cancellationToken)
    {
        binarys.Clear();
        LastError = null;
        LastErrorKey = null;
        LastErrorParams = null;
        var binary = new List<byte>();
        try
        {
            // 创建 WebSocket 客户端实例
            _webSocket = new ClientWebSocket();

            // 🔴 补发握手身份：缺 User-Agent 会被服务端按来源校验直接 403
            ApplyHandshakeHeaders(_webSocket);

            // 生成服务器连接地址（v2 令牌 + 随机 ConnectionId）
            var uri = new Uri(string.Format(
                WebSocketUrlFormat,
                SecMsGecV2.Generate(),
                Guid.NewGuid().ToString("N").ToUpperInvariant()));

            // 连接到 WebSocket 服务器
            await _webSocket.ConnectAsync(uri, cancellationToken);

            // 发送音频配置信息
            await SendAudioConfigAsync(settings.Codec);
            // 发送 SSML 数据（🔴 <voice name> 必须用短名如 zh-CN-XiaoxiaoNeural；
            // 传长显示名服务端会静默返回无音频的空 turn，不报错）
            await SendSsmlDataAsync(
                settings.Locale,
                string.IsNullOrWhiteSpace(settings.ShortName) ? settings.Name : settings.ShortName,
                settings.Rate, settings.Volume, settings.Text);

            // 接收并处理语音数据
            binary = await ReceiveAndProcessAudioDataAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            // 捕获并处理异常，显示错误消息
            HandleException(ex);
        }
        finally
        {
            binarys = binary;
            // 确保 WebSocket 客户端资源被正确释放
            _webSocket?.Dispose();
        }

        // 🔴 主动取消不是错误：保持 OperationCanceledException 语义，
        //    让「停止」与「失败」在上层可区分
        cancellationToken.ThrowIfCancellationRequested();

        // 🔴 binary 为空属于显式失败：把「没拿到音频」这个事实交给上层转成可见提示。
        if (binary.Count == 0)
        {
            // 已归类 → 用归类词条；仅有原始异常文本 → 用通用失败词条并把原文当参数透出
            string? key = LastErrorKey;
            Dictionary<string, string>? parameters = LastErrorParams;
            if (key is null)
            {
                if (LastError is null)
                {
                    key = "pages.textToSpeech.errors.noAudio";
                }
                else
                {
                    key = "pages.textToSpeech.errors.failed";
                    parameters = new Dictionary<string, string> { ["detail"] = LastError };
                }
            }

            throw new SpeechSynthesisUnavailableException(key, parameters, LastError);
        }

        if (settings.IsPlay) {
            // 播放接收到的音频数据
            await AudioPlayer.PlayToByteAsync(binary.ToArray(), settings.Volume, settings.Rate, cancellationToken);
        }
        if (!string.IsNullOrEmpty(settings.SavePath))
        {
            File.WriteAllBytes(settings.SavePath, binary.ToArray());
        }
    }

    /// <summary>
    /// 补发与服务端现行校验匹配的握手请求头。
    /// </summary>
    /// <remarks>
    /// 逐项对齐参考实现 edge-tts 的 <c>WSS_HEADERS</c>。其中只有 <c>User-Agent</c> 经
    /// 因子隔离证明是必需的；其余为对齐参考客户端、降低再次被风控的概率而保留。
    /// </remarks>
    /// <param name="webSocket">尚未连接、待补头部的 WebSocket 客户端。</param>
    private static void ApplyHandshakeHeaders(ClientWebSocket webSocket)
    {
        ClientWebSocketOptions options = webSocket.Options;
        options.SetRequestHeader("User-Agent", UserAgent);
        options.SetRequestHeader("Origin", "chrome-extension://jdiccldimpdaibmpdkjnbmckianbfold");
        options.SetRequestHeader("Pragma", "no-cache");
        options.SetRequestHeader("Cache-Control", "no-cache");
        options.SetRequestHeader("Accept-Encoding", "gzip, deflate, br, zstd");
        options.SetRequestHeader("Accept-Language", "en-US,en;q=0.9");
        options.SetRequestHeader("Cookie", $"muid={Guid.NewGuid().ToString("N").ToUpperInvariant()};");
    }

    /// <summary>
    /// 发送音频配置信息到服务器
    /// </summary>
    /// <param name="audioOutputFormat">音频输出格式</param>
    /// <returns>异步任务</returns>
    private async Task SendAudioConfigAsync(string audioOutputFormat)
    {
        // 生成音频配置字符串
        string audioConfig = ConvertToAudioFormatWebSocketString(audioOutputFormat);
        // 将字符串转换为字节数组
        byte[] audioConfigBytes = Encoding.UTF8.GetBytes(audioConfig);
        // 发送音频配置数据到服务器
        await _webSocket!.SendAsync(new ArraySegment<byte>(audioConfigBytes), WebSocketMessageType.Text, true, CancellationToken.None);
    }

    /// <summary>
    /// 发送 SSML 数据到服务器
    /// </summary>
    /// <param name="language">语言代码</param>
    /// <param name="voice">语音名称</param>
    /// <param name="rate">速率</param>
    /// <param name="volume">音量</param>
    /// <param name="text">要转换为语音的文本内容</param>
    /// <returns>异步任务</returns>
    private async Task SendSsmlDataAsync(string language, string voice, float rate, float volume, string text)
    {
        // 生成唯一的请求 ID
        string requestId = Guid.NewGuid().ToString().Replace("-", "");
        // 生成 SSML 数据字符串
        string ssml = ConvertToSsmlWebSocketString(requestId, language, voice, rate, volume, text);
        // 将字符串转换为字节数组
        byte[] ssmlBytes = Encoding.UTF8.GetBytes(ssml);
        // 发送 SSML 数据到服务器
        await _webSocket!.SendAsync(new ArraySegment<byte>(ssmlBytes), WebSocketMessageType.Text, true, CancellationToken.None);
    }

    /// <summary>
    /// 接收并处理服务器返回的语音数据
    /// </summary>
    /// <param name="cancellationToken">取消令牌；取消时返回已收到的部分音频。</param>
    /// <returns>异步任务</returns>
    private async Task<List<byte>> ReceiveAndProcessAudioDataAsync(CancellationToken cancellationToken)
    {
        var binary = new List<byte>();
        var buffer = new byte[4096];

        // 当 WebSocket 连接处于打开状态时，持续接收数据
        while (_webSocket!.State == WebSocketState.Open)
        {
            if (cancellationToken.IsCancellationRequested) {
                return binary;
            }
            try
            {
                using (var memoryStream = new MemoryStream())
                {
                    WebSocketReceiveResult result;
                    do
                    {
                        // 接收数据
                        result = await _webSocket!.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken);
                        // 将接收到的数据写入内存流
                        memoryStream.Write(buffer, 0, result.Count);
                    } while (!result.EndOfMessage);

                    var receivedData = memoryStream.ToArray();

                    // 根据消息类型处理数据
                    switch (result.MessageType)
                    {
                        case WebSocketMessageType.Binary:
                            await ProcessBinaryData(receivedData, binary);
                            break;
                        case WebSocketMessageType.Text:
                            await ProcessTextDataAsync(receivedData);
                            break;
                    }
                }
            }
            catch (Exception ex)
            {
                // 捕获并处理接收数据时的异常
                HandleException(ex, "接收数据时出错");
            }
        }
        return binary;
    }

    /// <summary>
    /// 处理二进制语音数据
    /// </summary>
    /// <remarks>
    /// 🔴 帧结构：<c>2 字节大端头长 + 头部（含 Path:audio）+ 音频载荷</c>。
    /// 载荷为空即音频发送结束标记。禁用旧式「首三字节 <c>00 67 58</c>」魔法判定——
    /// 那只是「头长 103 且以 X 开头」的巧合快照，服务端在音频帧头补 <c>X-StreamId</c>
    /// 后头长恰好也是 103，会把所有真实音频帧误判成结束标记全部丢弃（表现为「无音频」）。
    /// </remarks>
    /// <param name="data">接收到的二进制数据</param>
    /// <param name="binary">用于存储有效音频数据的列表</param>
    private Task ProcessBinaryData(byte[] data, List<byte> binary)
    {
        if (data.Length < 2)
        {
            return Task.CompletedTask;
        }

        int headerLength = (data[0] << 8) | data[1];
        if (data.Length < 2 + headerLength)
        {
            return Task.CompletedTask;
        }

        string header = Encoding.UTF8.GetString(data, 2, headerLength);
        if (!header.Contains("Path:audio"))
        {
            return Task.CompletedTask;
        }

        // 提取有效音频数据并添加到列表中（空载荷 = 结束标记）
        binary.AddRange(data[(2 + headerLength)..]);
        return Task.CompletedTask;
    }

    /// <summary>
    /// 处理文本消息数据
    /// </summary>
    /// <param name="receivedData">接收到的文本数据</param>
    /// <returns>异步任务</returns>
    private async Task ProcessTextDataAsync(byte[] receivedData)
    {
        var data = Encoding.UTF8.GetString(receivedData);
        var requestId = Regex.Match(data, @"X-RequestId:(?<requestId>.*?)\r\n").Groups["requestId"].Value;

        if (data.Contains("Path:turn.start"))
        {
            // 开始信号，不用处理
        }
        else if (data.Contains("Path:turn.end"))
        {
            // 关闭 WebSocket 连接
            await _webSocket!.CloseAsync(WebSocketCloseStatus.NormalClosure, "正常关闭", CancellationToken.None);
        }
        else if (data.Contains("Path:response"))
        {
            // 响应信号，无需处理
        }
        else
        {
            // 未知错误，通常不会发生
            Console.WriteLine("unknow message: " + data);
        }
        //Debug.WriteLine("\r\n\r\n" + data + "\r\n\r\n");
    }

    /// <summary>
    /// 处理异常并显示错误消息
    /// </summary>
    /// <param name="ex">异常对象</param>
    /// <param name="prefix">错误消息前缀</param>
    private void HandleException(Exception ex, string prefix = "Error")
    {
        // 补入：把失败原因留下来，供上层（桥接 → 前端）转成可见提示，
        // 不再让「合成失败」表现为「点了没反应」
        (LastErrorKey, LastErrorParams) = DescribeFailure(ex);
        LastError = ex.GetBaseException().Message;
        _logger.LogError(ex, $"{prefix}: {ex.Message}");
    }

    /// <summary>
    /// 把底层异常归成**词条键 + 参数**（界面文案归前端，宿主不拼句子）。
    /// </summary>
    /// <param name="ex">底层异常。</param>
    /// <returns>词条键与参数；无法归类时键为 <see langword="null"/>，由原始文本兜底。</returns>
    private static (string? Key, Dictionary<string, string>? Params) DescribeFailure(Exception ex)
    {
        if (ex is OperationCanceledException)
        {
            return ("pages.textToSpeech.errors.canceled", null);
        }

        // .NET 的 ClientWebSocket 对非 101 响应抛 WebSocketException，消息内含状态码
        string message = ex.GetBaseException().Message;
        Match status = Regex.Match(message, @"status code '(?<code>\d{3})'");
        if (!status.Success)
        {
            return (null, null);
        }

        string code = status.Groups["code"].Value;
        return code switch
        {
            "401" => ("pages.textToSpeech.errors.http401", null),
            "403" => ("pages.textToSpeech.errors.http403", null),
            "429" => ("pages.textToSpeech.errors.http429", null),
            _ => ("pages.textToSpeech.errors.httpStatus",
                new Dictionary<string, string> { ["code"] = code }),
        };
    }

    /// <summary>
    /// 生成音频配置的 WebSocket 字符串
    /// </summary>
    /// <param name="outputformat">音频输出格式</param>
    /// <returns>音频配置的 WebSocket 字符串</returns>
    private string ConvertToAudioFormatWebSocketString(string outputformat)
    {
        return $"Content-Type:application/json; charset=utf-8\r\nPath:speech.config\r\n\r\n{{\"context\":{{\"synthesis\":{{\"audio\":{{\"metadataoptions\":{{\"sentenceBoundaryEnabled\":\"false\",\"wordBoundaryEnabled\":\"false\"}},\"outputFormat\":\"{outputformat}\"}}}}}}}}";
    }
    /// <summary>
    /// 讲一个浮点型数值转换为百分比数值
    /// </summary>
    /// <param name="input">百分比数值（如 <c>1.5</c> 表示 +1.50%）。</param>
    /// <returns>保留两位小数的百分比文本；正数带 <c>+</c> 号。</returns>
    private string FromatPercentage(double input)
    {
        if (input > 0) {

            return $"+{input.ToString("F2")}%";
        }
        return $"{input.ToString("F2")}%";
    }
    /// <summary>
    /// 生成 SSML 文本
    /// </summary>
    /// <param name="lang">语言代码</param>
    /// <param name="voice">语音名称</param>
    /// <param name="rate">速率</param>
    /// <param name="volume">音量</param>
    /// <param name="text">要转换为语音的文本内容</param>
    /// <returns>SSML 文本</returns>
    private string ConvertToSsmlText(string lang, string voice, float rate, float volume, string text)
    {
        return $"<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' xmlns:mstts='https://www.w3.org/2001/mstts' xml:lang='{lang}'><voice name='{voice}'><prosody pitch='+0Hz' rate='{FromatPercentage(rate)}' volume='{volume}'>{text}</prosody></voice></speak>";
    }

    /// <summary>
    /// 生成 SSML 的 WebSocket 字符串
    /// </summary>
    /// <param name="requestId">请求 ID</param>
    /// <param name="lang">语言代码</param>
    /// <param name="voice">语音名称</param>
    /// <param name="rate">速率</param>
    /// <param name="volume">音量</param>
    /// <param name="msg">要转换为语音的文本内容</param>
    /// <returns>SSML 的 WebSocket 字符串</returns>
    private string ConvertToSsmlWebSocketString(string requestId, string lang, string voice, float rate, float volume, string msg)
    {
        return $"X-RequestId:{requestId}\r\nContent-Type:application/ssml+xml\r\nPath:ssml\r\n\r\n{ConvertToSsmlText(lang, voice, rate, volume, msg)}";
    }

    /// <summary>
    /// 获取支持的音频列表
    /// </summary>
    /// <returns>内嵌资源 <c>voices_list.json</c> 解析出的音色清单；资源缺失或解析失败时返回空列表。</returns>
    public List<VoiceInfo> GetVoiceInfos()
    {
        string result = string.Empty;
        // 获取当前程序集
        Assembly assembly = Assembly.GetExecutingAssembly();
        // 获取资源的名称，格式为 命名空间.文件夹名.文件名
        string resourceName = "Yuandl.Services.Speech.voices_list.json";

        try
        {
            // 从程序集中获取资源流
            using (Stream? stream = assembly.GetManifestResourceStream(resourceName))
            {
                if (stream != null)
                {
                    using (StreamReader reader = new StreamReader(stream))
                    {
                        // 读取资源文件的内容
                        result = reader.ReadToEnd();
                    }
                }
                else
                {
                    Console.WriteLine("未找到资源文件。");
                }
            }
        }
        catch (Exception ex)
        {
            HandleException(ex);
            throw;
        }
        return result.ToObject<List<VoiceInfo>>() ?? [];
    }
}
