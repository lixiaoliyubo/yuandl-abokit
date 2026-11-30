// 【宿主桥接】Yuandl.DevTools/Bridge/network/NativeBridge.Mqtt.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using MQTTnet.Server;
using Yuandl.Services.Network;
using Yuandl.Services.Helpers;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象——MQTT 调试（MQTT 测试页）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么全在 C# 侧</b>：MQTTnet 的 broker（<c>MqttServer</c>）与客户端
/// （<c>IMqttClient</c>）都要开监听端口/建裸 TCP 连接；浏览器侧没有 MQTT 能力，
/// 且 broker 必须在进程内运行（否则"本机自测"闭环不成立）。故整块放在宿主，
/// 复用 <see cref="MQTTHelper"/>（<c>Yuandl.Services/Helpers</c>）。
/// </para>
/// <para>
/// <b>两个独立实例</b>：<see cref="MQTTHelper"/> 的 <c>_Callback</c> 是**单播**字段，
/// broker 与 client 必须各持一个实例，否则后启动的一侧会顶掉前者的日志回调。
/// </para>
/// <para>
/// <b>日志级别的判定依据</b>：<see cref="ResultData_MQTT.ResultCode"/> **不能**当作严重级别
/// —— <c>ApplicationMessageNotConsumedHandle</c>（客户端发布消息的正常路径）返回的是 <c>-1</c>。
/// 因此日志<b>全部按普通输出</b>，只把含「失败 / 出错 / 错误信息」字样的消息标为错误。/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// broker / 客户端实例与运行标志的互斥锁（桥调用可能并发到达）。
    /// </summary>
    private readonly object _mqttGate = new();

    /// <summary>
    /// broker 侧 helper（首次启动时创建，<c>MqttReset</c> 后置空）。
    /// </summary>
    private MQTTHelper? _mqttServer;

    /// <summary>
    /// 客户端侧 helper（与 broker 分开实例，避免共享单播日志回调）。
    /// </summary>
    private MQTTHelper? _mqttClient;

    /// <summary>
    /// broker 是否在运行。
    /// </summary>
    /// <remarks>
    /// 由桥接层自己记录，不新增成员去暴露内部 <c>_MqttServer</c> 状态。
    /// </remarks>
    private bool _mqttServerRunning;

    /// <summary>
    /// 客户端是否已连接（同 <see cref="_mqttServerRunning"/>，由桥接层记录）。
    /// </summary>
    private bool _mqttClientRunning;

    // Broker（服务端）

    /// <summary>
    /// 启动内置 MQTT broker。
    /// </summary>
    /// <param name="ip">监听 IP。</param>
    /// <param name="port">端口（十进制字符串）；<c>0</c> 或无法解析时回落 <c>902</c>。</param>
    /// <param name="persistentSessions">是否保持会话。</param>
    /// <returns>成功为 <c>{ running: true, port }</c>（port 为实际监听端口）；失败为 <c>ok=false</c>（<c>StartFailed</c>）。</returns>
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

        PublishMqttServerState(running);

        return running
            ? BridgeResult.OkJson(new { running = true, port = actualPort })
            : BridgeResult.FailJson("StartFailed", result.ResultMsg, "pages.host.detail.failed", new { detail = result.ResultMsg });
    }

    /// <summary>
    /// 停止 broker。
    /// </summary>
    /// <returns><c>{ running: false }</c>；未启动过时同样返回成功。</returns>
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

        PublishMqttServerState(false);
        await PublishMqttServerClientsAsync().ConfigureAwait(false);

        return BridgeResult.OkJson(new { running = false });
    }

    /// <summary>
    /// 取 broker 开关状态（供页面挂载时对齐）。
    /// </summary>
    /// <returns><c>{ running }</c>，取自桥接层记录的运行标志。</returns>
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
            
        }));
    }

    /// <summary>
    /// 取 broker 当前已连接客户端列表。
    /// </summary>
    /// <returns><c>{ clients: [{ clientId, endpoint }] }</c>；broker 未启动或读取异常时为空数组。</returns>
    public async Task<string> MqttServerClients()
    {
        IReadOnlyList<object> clients = await ReadMqttClientsAsync().ConfigureAwait(false);
        return BridgeResult.OkJson(new { clients });
    }

    // 客户端

    /// <summary>
    /// 启动 MQTT 客户端。
    /// </summary>
    /// <param name="ip">broker 地址。</param>
    /// <param name="port">broker 端口；<c>0</c> 或无法解析时回落 <c>902</c>。</param>
    /// <param name="userName">用户名（仅在 <paramref name="isValidator"/> 打开时校验）。</param>
    /// <param name="password">密码（仅在 <paramref name="isValidator"/> 打开时校验）。</param>
    /// <param name="isValidator">是否校验用户名/密码。</param>
    /// <returns>成功为 <c>{ running: true, port }</c>；校验失败（<c>EmptyUserName</c> / <c>EmptyPassword</c>）或连接失败（<c>ConnectFailed</c>）时 <c>ok=false</c>。</returns>
    public async Task<string> MqttClientStart(
        string ip, string port, string userName, string password, string isValidator)
    {
        bool validate = bool.TryParse(isValidator, out bool parsed) && parsed;

        if (validate)
        {
            // 失败提示走 Notification 风格文案，文案与判定语义照原样保留
            if (LegacyInput.IsNullOrEmpty(userName))
            {
                return BridgeResult.FailJson("EmptyUserName", string.Empty, "pages.host.errors.EmptyUserName");
            }

            if (LegacyInput.IsNullOrEmpty(password))
            {
                return BridgeResult.FailJson("EmptyPassword", string.Empty, "pages.host.errors.EmptyPassword");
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
            ? BridgeResult.OkJson(new { running = true, port = actualPort })
            : BridgeResult.FailJson("ConnectFailed", result.ResultMsg, "pages.host.detail.failed", new { detail = result.ResultMsg });
    }

    /// <summary>
    /// 断开 MQTT 客户端。
    /// </summary>
    /// <returns><c>{ running: false }</c>；未连接时同样返回成功。</returns>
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
        return BridgeResult.OkJson(new { running = false });
    }

    /// <summary>
    /// MQTT 客户端重连。
    /// </summary>
    /// <returns><c>{ running }</c>：当前记录的连接标志（重连成败只经 <c>mqtt.log</c> 回推，不据此改动）；从未启动过则 <c>ok=false</c>（<c>NotStarted</c>）。</returns>
    public async Task<string> MqttClientReconnect()
    {
        MQTTHelper? helper;
        lock (_mqttGate)
        {
            helper = _mqttClient;
        }

        if (helper is null)
        {
            return BridgeResult.FailJson("NotStarted", string.Empty, "pages.host.errors.NotStarted");
        }

        // 重连的结果只经回调日志回来，不据返回值改状态：
        // 真实结果由 mqtt.log 的「执行了MQTTClient重连_成功/失败」体现。
        await helper.ReconnectAsync_Client().ConfigureAwait(false);

        bool running;
        lock (_mqttGate)
        {
            running = _mqttClientRunning;
        }

        return BridgeResult.OkJson(new { running });
    }

    /// <summary>
    /// 取客户端开关状态（供页面挂载时对齐）。
    /// </summary>
    /// <returns><c>{ running }</c>，取自桥接层记录的连接标志。</returns>
    public Task<string> MqttClientState()
    {
        bool running;
        lock (_mqttGate)
        {
            running = _mqttClientRunning;
        }

        return Task.FromResult(BridgeResult.OkJson(new { running }));
    }

    /// <summary>
    /// 订阅主题（结果只经日志回来）。
    /// </summary>
    /// <param name="topic">主题（会先 <c>Trim()</c>）。</param>
    /// <returns><c>{ topic }</c>（已去空白的主题）；主题为空（<c>EmptyTopic</c>）或客户端未启动（<c>NotStarted</c>）时 <c>ok=false</c>。</returns>
    public Task<string> MqttClientSubscribe(string topic)
    {
        string trimmed = (topic ?? string.Empty).Trim();
        if (LegacyInput.IsNullOrEmpty(trimmed))
        {
            return Task.FromResult(BridgeResult.FailJson("EmptyTopic", string.Empty, "pages.host.errors.EmptyTopic"));
        }

        MQTTHelper? helper;
        lock (_mqttGate)
        {
            helper = _mqttClient;
        }

        if (helper is null)
        {
            return Task.FromResult(BridgeResult.FailJson("NotStarted", string.Empty, "pages.host.errors.NotStarted"));
        }

        // 订阅结果只能经回调日志返回
        helper.SubscribeAsync_Client(trimmed);
        return Task.FromResult(BridgeResult.OkJson(new { topic = trimmed }));
    }

    /// <summary>
    /// 退订主题。
    /// </summary>
    /// <param name="topic">主题（会先 <c>Trim()</c>）。</param>
    /// <returns><c>{ topic }</c>（已去空白的主题）；主题为空（<c>EmptyTopic</c>）或客户端未启动（<c>NotStarted</c>）时 <c>ok=false</c>。</returns>
    public Task<string> MqttClientUnsubscribe(string topic)
    {
        string trimmed = (topic ?? string.Empty).Trim();
        if (LegacyInput.IsNullOrEmpty(trimmed))
        {
            return Task.FromResult(BridgeResult.FailJson("EmptyTopic", string.Empty, "pages.host.errors.EmptyTopic"));
        }

        MQTTHelper? helper;
        lock (_mqttGate)
        {
            helper = _mqttClient;
        }

        if (helper is null)
        {
            return Task.FromResult(BridgeResult.FailJson("NotStarted", string.Empty, "pages.host.errors.NotStarted"));
        }

        helper.UnsubscribeAsync_Client(trimmed);
        return Task.FromResult(BridgeResult.OkJson(new { topic = trimmed }));
    }

    /// <summary>
    /// 发布消息。
    /// </summary>
    /// <param name="topic">主题。</param>
    /// <param name="message">消息内容。</param>
    /// <param name="retained">是否保留。</param>
    /// <returns>成功为 <c>{ published: true }</c>；消息为空（<c>EmptyMessage</c>）、未订阅主题（<c>NoTopic</c>）、未启动（<c>NotStarted</c>）或发送异常（<c>PublishFailed</c>）时 <c>ok=false</c>。</returns>
    public async Task<string> MqttClientPublish(string topic, string message, string retained)
    {
        if (LegacyInput.IsNullOrEmpty(message))
        {
            PublishMqttLog("client", new ResultData_MQTT
            {
                ResultCode = -1,
                ResultMsg = "The message to send cannot be empty",
                ResultMessageKey = "publishEmpty",
            });
            return BridgeResult.FailJson("EmptyMessage", string.Empty, "pages.host.errors.EmptyMessage");
        }

        // "未订阅主题" 是哨兵值（TopicName 的初始值之一）
        if (LegacyInput.IsNullOrEmpty(topic) || topic == "未订阅主题")
        {
            return BridgeResult.FailJson("NoTopic", string.Empty, "pages.host.errors.NoTopic");
        }

        bool retain = bool.TryParse(retained, out bool parsed) && parsed;

        MQTTHelper? helper;
        lock (_mqttGate)
        {
            helper = _mqttClient;
        }

        if (helper is null)
        {
            return BridgeResult.FailJson("NotStarted", string.Empty, "pages.host.errors.NotStarted");
        }

        try
        {
            await helper.PublishAsync_Client(topic, message, retain).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // 发布异常按错误日志回推（带词条键，前端按语言渲染；detail 为异常原文，按约定不翻译）
            PublishMqttLog("client", new ResultData_MQTT
            {
                ResultCode = -1,
                ResultMsg = "TCP server broadcast aborted: " + ex.Message,
                ResultMessageKey = "publishAbortedDetail",
                ResultParams = new Dictionary<string, object?> { ["detail"] = ex.Message },
            });

            return BridgeResult.FailJson("PublishFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }

        return BridgeResult.OkJson(new { published = true });
    }

    /// <summary>
    /// 释放 MQTT 会话（页面卸载时调用）。
    /// </summary>
    /// <returns><c>{ reset: true }</c>；断开与停止过程中的异常不向上抛，状态一律归零。</returns>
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

        PublishMqttServerState(false);
        PublishMqttClientState(false);
        return BridgeResult.OkJson(new { reset = true });
    }

    // 内部辅助

    /// <summary>
    /// 回推 broker 开关状态。
    /// </summary>
    /// <param name="running">broker 当前是否在运行。</param>
    private void PublishMqttServerState(bool running) =>
        _eventHub.Publish(HostMessageNames.MqttServerState, new { running });

    /// <summary>
    /// 回推客户端开关状态。
    /// </summary>
    /// <param name="running">客户端当前是否已连接。</param>
    private void PublishMqttClientState(bool running) =>
        _eventHub.Publish(HostMessageNames.MqttClientState, new { running });

    /// <summary>
    /// 回推一行 MQTT 调试日志（带词条键，前端按当前语言渲染；级别判定见类注释）。
    /// </summary>
    /// <param name="source">来源：<c>server</c> 或 <c>client</c>。</param>
    /// <param name="data">宿主结果对象（含词条键与插值参数）。</param>
    private void PublishMqttLog(string source, ResultData_MQTT data) =>
        _eventHub.Publish(HostMessageNames.MqttLog, new
        {
            source,
            level = IsMqttFailureText(data) ? "error" : "info",
            message = data.ResultMsg,
            messageKey = string.IsNullOrEmpty(data.ResultMessageKey) ? null : data.ResultMessageKey,
            messageParams = data.ResultParams,
            time = DateTime.Now.ToString("HH:mm:ss"),
        });

    /// <summary>
    /// 「友好提示」的等价判定：优先按词条键（含 Failed/Error/NotStarted 等字样）判定，无键时按文案关键字兜底。
    /// </summary>
    /// <param name="data">待判定的宿主结果对象。</param>
    /// <returns>应标为错误级别时为 <c>true</c>。</returns>
    private static bool IsMqttFailureText(ResultData_MQTT data)
    {
        string key = data.ResultMessageKey ?? string.Empty;
        if (key.Length > 0)
        {
            return key.Contains("Failed", StringComparison.OrdinalIgnoreCase)
                || key.Contains("Error", StringComparison.OrdinalIgnoreCase)
                || key.Contains("NotRunning", StringComparison.OrdinalIgnoreCase)
                || key.Contains("NotStarted", StringComparison.OrdinalIgnoreCase);
        }

        return data.ResultMsg.Contains("fail", StringComparison.OrdinalIgnoreCase)
            || data.ResultMsg.Contains("error", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 读取 broker 已连接客户端（放入线程池，避免 <c>GetClientsAsync().Result</c> 阻塞 UI 线程）。
    /// </summary>
    /// <returns>客户端匿名对象列表（clientId / endpoint）；broker 未启动或读取失败时为空列表。</returns>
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

    /// <summary>
    /// 回推 broker 客户端列表。
    /// </summary>
    private async Task PublishMqttServerClientsAsync()
    {
        IReadOnlyList<object> clients = await ReadMqttClientsAsync().ConfigureAwait(false);
        _eventHub.Publish(HostMessageNames.MqttServerClients, new { clients });
    }
}
