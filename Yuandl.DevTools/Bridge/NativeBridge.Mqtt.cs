using MQTTnet.Server;
using Yuandl.DevTools.Services.Network;
using Yuandl.Extensions.Helpers;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象——MQTT 调试（MQTT 测试页）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么全在 C# 侧</b>：旧实现直接跑 MQTTnet 的 broker（<c>MqttServer</c>）与客户端
/// （<c>IMqttClient</c>），二者都要开监听端口/建裸 TCP 连接；浏览器侧没有 MQTT 能力，
/// 且 broker 必须在进程内运行（否则"本机自测"闭环不成立）。故整块搬运，
/// 复用已是逐行搬运的 <see cref="MQTTHelper"/>（<c>Yuandl.Extensions/Helpers</c>）。
/// </para>
/// <para>
/// <b>两个独立实例</b>：<see cref="MQTTHelper"/> 的 <c>_Callback</c> 是**单播**字段，
/// broker 与 client 必须各持一个实例，否则后启动的一侧会顶掉前者的日志回调
/// （旧版正是如此：页面持一个 broker 实例，每个客户端窗口持自己的实例）。
/// </para>
/// <para>
/// <b>日志级别的判定依据</b>：<see cref="ResultData_MQTT.ResultCode"/> **不能**当作严重级别
/// —— <c>ApplicationMessageNotConsumedHandle</c>（客户端发布消息的正常路径）返回的是 <c>-1</c>。
/// 因此按旧版「全部白色输出」的等价做法，只把含「失败 / 出错 / 错误信息」字样的消息标为错误，
/// 其余一律普通输出（差异已登记 README §7 差异表）。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    private readonly object _mqttGate = new();

    private MQTTHelper? _mqttServer;
    private MQTTHelper? _mqttClient;

    /// <summary>
    /// broker 是否在运行。
    /// </summary>
    /// <remarks>
    /// 由桥接层自己记录：<see cref="MQTTHelper"/> 是逐行搬运的既有实现（保持与原工程字节级一致），
    /// 不新增成员去暴露内部 <c>_MqttServer</c> 状态。
    /// </remarks>
    private bool _mqttServerRunning;

    /// <summary>客户端是否已连接（同 <see cref="_mqttServerRunning"/>，由桥接层记录）。</summary>
    private bool _mqttClientRunning;

    // ---------------------------------------------------------------------
    // Broker（服务端）
    // ---------------------------------------------------------------------

    /// <summary>
    /// 启动内置 MQTT broker（转录旧版 <c>MqttPage.StartBtn_Click</c> 的启动分支）。
    /// </summary>
    /// <param name="ip">监听 IP。</param>
    /// <param name="port">端口（十进制字符串）；<c>0</c> 或无法解析时回落 <c>902</c>。</param>
    /// <param name="persistentSessions">是否保持会话（旧版硬编码 <c>true</c>）。</param>
    public async Task<string> MqttServerStart(string ip, string port, string persistentSessions)
    {
        bool persistent = !string.Equals(persistentSessions, "false", StringComparison.OrdinalIgnoreCase);
        int actualPort = LegacyInput.ToInt32(port) == 0 ? 902 : LegacyInput.ToInt32(port);

        MQTTHelper helper;
        lock (_mqttGate)
        {
            helper = _mqttServer ??= new MQTTHelper();
        }

        ResultData_MQTT result = await helper
            .CreateMQTTServerAndStart(ip, actualPort, persistent, data => PublishMqttLog("server", data))
            .ConfigureAwait(false);

        bool running = result.ResultCode > 0;
        lock (_mqttGate)
        {
            _mqttServerRunning = running;
        }

        PublishMqttServerState(running, running ? "停止监听" : "开始监听");

        return running
            ? BridgeResult.OkJson(new { running = true, text = "停止监听", port = actualPort })
            : BridgeResult.FailJson("StartFailed", result.ResultMsg);
    }

    /// <summary>停止 broker（转录旧版 <c>StopMQTTServer</c>）。</summary>
    public async Task<string> MqttServerStop()
    {
        MQTTHelper? helper;
        lock (_mqttGate)
        {
            helper = _mqttServer;
        }

        if (helper is not null)
        {
            await helper.StopMQTTServer().ConfigureAwait(false);
        }

        lock (_mqttGate)
        {
            _mqttServerRunning = false;
        }

        PublishMqttServerState(false, "开始监听");
        await PublishMqttServerClientsAsync().ConfigureAwait(false);

        return BridgeResult.OkJson(new { running = false, text = "开始监听" });
    }

    /// <summary>取 broker 开关状态（供页面挂载时对齐）。</summary>
    public Task<string> MqttServerState()
    {
        bool running;
        lock (_mqttGate)
        {
            running = _mqttServerRunning;
        }

        return Task.FromResult(BridgeResult.OkJson(new
        {
            running,
            text = running ? "停止监听" : "开始监听",
        }));
    }

    /// <summary>取 broker 当前已连接客户端列表。</summary>
    public async Task<string> MqttServerClients()
    {
        IReadOnlyList<object> clients = await ReadMqttClientsAsync().ConfigureAwait(false);
        return BridgeResult.OkJson(new { clients });
    }

    // ---------------------------------------------------------------------
    // 客户端
    // ---------------------------------------------------------------------

    /// <summary>
    /// 启动 MQTT 客户端（转录旧版 <c>Controls/MqttClient.StartBtn_Click</c>）。
    /// </summary>
    /// <param name="ip">broker 地址。</param>
    /// <param name="port">broker 端口；<c>0</c> 或无法解析时回落 <c>902</c>。</param>
    /// <param name="userName">用户名（仅在 <paramref name="isValidator"/> 打开时校验）。</param>
    /// <param name="password">密码（仅在 <paramref name="isValidator"/> 打开时校验）。</param>
    /// <param name="isValidator">是否校验用户名/密码（旧版 <c>ViewModel.IsValidator</c>，默认关闭）。</param>
    public async Task<string> MqttClientStart(
        string ip, string port, string userName, string password, string isValidator)
    {
        bool validate = bool.TryParse(isValidator, out bool parsed) && parsed;

        if (validate)
        {
            // 旧版走 Notification.Error("友情提示", …)，文案与判定语义照原样保留
            if (LegacyInput.IsNullOrEmpty(userName))
            {
                return BridgeResult.FailJson("EmptyUserName", "用户名不可为空");
            }

            if (LegacyInput.IsNullOrEmpty(password))
            {
                return BridgeResult.FailJson("EmptyPassword", "密码不可为空");
            }
        }

        int raw = LegacyInput.ToInt32(port);
        int actualPort = raw == 0 ? 902 : raw;

        MQTTHelper helper;
        lock (_mqttGate)
        {
            helper = _mqttClient ??= new MQTTHelper();
        }

        ResultData_MQTT result = await helper
            .CreateMQTTClientAndStart(ip, actualPort, userName, password, data => PublishMqttLog("client", data))
            .ConfigureAwait(false);

        bool running = result.ResultCode > 0;
        lock (_mqttGate)
        {
            _mqttClientRunning = running;
        }

        PublishMqttClientState(running);

        return running
            ? BridgeResult.OkJson(new { running = true, text = "启动/停止", port = actualPort })
            : BridgeResult.FailJson("ConnectFailed", result.ResultMsg);
    }

    /// <summary>断开 MQTT 客户端（转录旧版 <c>DisconnectAsync_Client</c>）。</summary>
    public async Task<string> MqttClientStop()
    {
        MQTTHelper? helper;
        lock (_mqttGate)
        {
            helper = _mqttClient;
        }

        if (helper is not null)
        {
            await helper.DisconnectAsync_Client().ConfigureAwait(false);
        }

        lock (_mqttGate)
        {
            _mqttClientRunning = false;
        }

        PublishMqttClientState(false);
        return BridgeResult.OkJson(new { running = false, text = "启动/停止" });
    }

    /// <summary>MQTT 客户端重连（转录旧版 <c>ReconnectAsync_Client</c>）。</summary>
    public async Task<string> MqttClientReconnect()
    {
        MQTTHelper? helper;
        lock (_mqttGate)
        {
            helper = _mqttClient;
        }

        if (helper is null)
        {
            return BridgeResult.FailJson("NotStarted", "请先启动客户端");
        }

        // 旧版 ReconnectAsync_Client 返回 Task（结果只经回调日志回来），
        // 故这里不据返回值改状态：真实结果由 mqtt.log 的「执行了MQTTClient重连_成功/失败」体现。
        await helper.ReconnectAsync_Client().ConfigureAwait(false);

        bool running;
        lock (_mqttGate)
        {
            running = _mqttClientRunning;
        }

        return BridgeResult.OkJson(new { running, text = "启动/停止" });
    }

    /// <summary>取客户端开关状态（供页面挂载时对齐）。</summary>
    public Task<string> MqttClientState()
    {
        bool running;
        lock (_mqttGate)
        {
            running = _mqttClientRunning;
        }

        return Task.FromResult(BridgeResult.OkJson(new
        {
            running,
            text = "启动/停止",
        }));
    }

    /// <summary>订阅主题（转录旧版 <c>Subscribe_Click</c>；结果只经日志回来）。</summary>
    /// <param name="topic">主题（会先 <c>Trim()</c>，与旧版一致）。</param>
    public Task<string> MqttClientSubscribe(string topic)
    {
        string trimmed = (topic ?? string.Empty).Trim();
        if (LegacyInput.IsNullOrEmpty(trimmed))
        {
            return Task.FromResult(BridgeResult.FailJson("EmptyTopic", "订阅主题不能为空！"));
        }

        MQTTHelper? helper;
        lock (_mqttGate)
        {
            helper = _mqttClient;
        }

        if (helper is null)
        {
            return Task.FromResult(BridgeResult.FailJson("NotStarted", "请先启动客户端"));
        }

        // 旧版 subscribe 是 async void（结果只能经回调日志返回），此处保持同构
        helper.SubscribeAsync_Client(trimmed);
        return Task.FromResult(BridgeResult.OkJson(new { topic = trimmed }));
    }

    /// <summary>退订主题（转录旧版 <c>Unsubscribe_Click</c>）。</summary>
    public Task<string> MqttClientUnsubscribe(string topic)
    {
        string trimmed = (topic ?? string.Empty).Trim();
        if (LegacyInput.IsNullOrEmpty(trimmed))
        {
            return Task.FromResult(BridgeResult.FailJson("EmptyTopic", "退订主题不能为空！"));
        }

        MQTTHelper? helper;
        lock (_mqttGate)
        {
            helper = _mqttClient;
        }

        if (helper is null)
        {
            return Task.FromResult(BridgeResult.FailJson("NotStarted", "请先启动客户端"));
        }

        helper.UnsubscribeAsync_Client(trimmed);
        return Task.FromResult(BridgeResult.OkJson(new { topic = trimmed }));
    }

    /// <summary>发布消息（转录旧版 <c>SendBtn_Click</c>）。</summary>
    /// <param name="topic">主题。</param>
    /// <param name="message">消息内容。</param>
    /// <param name="retained">是否保留（旧版 <c>ViewModel.IsRetained</c>，默认 true）。</param>
    public async Task<string> MqttClientPublish(string topic, string message, string retained)
    {
        if (LegacyInput.IsNullOrEmpty(message))
        {
            PublishMqttLog("client", new ResultData_MQTT { ResultCode = -1, ResultMsg = "发送信息不可为空！" });
            return BridgeResult.FailJson("EmptyMessage", "发送信息不可为空！");
        }

        // 旧版把 "未订阅主题" 当作哨兵值（TopicName 的初始值之一）
        if (LegacyInput.IsNullOrEmpty(topic) || topic == "未订阅主题")
        {
            return BridgeResult.FailJson("NoTopic", "请先指定主题!");
        }

        bool retain = bool.TryParse(retained, out bool parsed) && parsed;

        MQTTHelper? helper;
        lock (_mqttGate)
        {
            helper = _mqttClient;
        }

        if (helper is null)
        {
            return BridgeResult.FailJson("NotStarted", "请先启动客户端");
        }

        try
        {
            await helper.PublishAsync_Client(topic, message, retain).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // 旧版此处沿用了 TCP 的文案（MQTT 侧怪癖），照原样保留
            PublishMqttLog("client", new ResultData_MQTT
            {
                ResultCode = -1,
                ResultMsg = "TCPServer服务器广播内容中止！错误信息：" + ex.Message,
            });

            return BridgeResult.FailJson("PublishFailed", ex.Message);
        }

        return BridgeResult.OkJson(new { published = true });
    }

    /// <summary>释放 MQTT 会话（页面卸载时调用，转录旧版 <c>Page_UnLoaded</c>）。</summary>
    public async Task<string> MqttReset()
    {
        MQTTHelper? server;
        MQTTHelper? client;

        lock (_mqttGate)
        {
            server = _mqttServer;
            client = _mqttClient;
            _mqttServer = null;
            _mqttClient = null;
            _mqttServerRunning = false;
            _mqttClientRunning = false;
        }

        if (client is not null)
        {
            await client.DisconnectAsync_Client().ConfigureAwait(false);
        }

        if (server is not null)
        {
            await server.StopMQTTServer().ConfigureAwait(false);
        }

        PublishMqttServerState(false, "开始监听");
        PublishMqttClientState(false);
        return BridgeResult.OkJson(new { reset = true });
    }

    // ---------------------------------------------------------------------
    // 内部辅助
    // ---------------------------------------------------------------------

    /// <summary>回推 broker 开关状态。</summary>
    private void PublishMqttServerState(bool running, string text) =>
        _eventHub.Publish(HostMessageNames.MqttServerState, new { running, text });

    /// <summary>回推客户端开关状态。</summary>
    private void PublishMqttClientState(bool running) =>
        _eventHub.Publish(HostMessageNames.MqttClientState, new { running, text = "启动/停止" });

    /// <summary>
    /// 回推一行 MQTT 调试日志。
    /// </summary>
    /// <remarks>级别判定见类注释（不能用 <c>ResultCode</c>）。</remarks>
    private void PublishMqttLog(string source, ResultData_MQTT data) =>
        _eventHub.Publish(HostMessageNames.MqttLog, new
        {
            source,
            level = IsMqttFailureText(data.ResultMsg) ? "error" : "info",
            message = data.ResultMsg,
            time = DateTime.Now.ToString("HH:mm:ss"),
        });

    /// <summary>旧版「友好提示」的等价判定：文案含失败/出错字样即视为错误输出。</summary>
    private static bool IsMqttFailureText(string message) =>
        message.Contains("失败", StringComparison.Ordinal)
        || message.Contains("出错", StringComparison.Ordinal)
        || message.Contains("错误信息", StringComparison.Ordinal);

    /// <summary>读取 broker 已连接客户端（放入线程池，避免 <c>GetClientsAsync().Result</c> 阻塞 UI 线程）。</summary>
    private async Task<IReadOnlyList<object>> ReadMqttClientsAsync()
    {
        MQTTHelper? helper;
        lock (_mqttGate)
        {
            helper = _mqttServer;
        }

        if (helper is null)
        {
            return Array.Empty<object>();
        }

        try
        {
            return await Task.Run(() => helper.GetClientsAsync()
                    .Select(status => (object)new
                    {
                        clientId = status.Id,
                        endpoint = status.Endpoint,
                    })
                    .ToList())
                .ConfigureAwait(false);
        }
        catch (Exception)
        {
            return Array.Empty<object>();
        }
    }

    /// <summary>回推 broker 客户端列表。</summary>
    private async Task PublishMqttServerClientsAsync()
    {
        IReadOnlyList<object> clients = await ReadMqttClientsAsync().ConfigureAwait(false);
        _eventHub.Publish(HostMessageNames.MqttServerClients, new { clients });
    }
}
