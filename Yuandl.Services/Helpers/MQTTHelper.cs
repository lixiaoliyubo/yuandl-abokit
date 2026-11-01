// 【模块】Yuandl.Services/Helpers/MQTTHelper.cs
// 【前端入口】经宿主桥接 NativeBridge.Mqtt 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using MQTTnet;
using MQTTnet.Client;
using MQTTnet.Packets;
using MQTTnet.Server;
using System.Net;
using System.Text;
using Yuandl.Common.Helper;

namespace Yuandl.Services.Helpers;

/// <summary>
/// MQTT通讯相关的工具类
/// </summary>
public class MQTTHelper
{
    #region 变量
    /// <summary>
    /// 记录日志、输出、保存等操作
    /// </summary>
    private Action<ResultData_MQTT>? _Callback = null;
    #endregion 变量

    /// <summary>
    /// 构造带词条键的结果对象（界面文案走 <c>ResultMessageKey</c>，前端按语言渲染；
    /// <c>ResultMsg</c> 保留英文兜底）。
    /// </summary>
    /// <param name="key">词条键（对应前端 <c>pages.mqttDebug.log.*</c>）。</param>
    /// <param name="code">结果码（1 成功，-1 异常）。</param>
    /// <param name="msg">英文兜底文案。</param>
    /// <param name="ps">词条插值参数（键 == 词条占位符名）。</param>
    /// <returns>已填好词条键、结果码与参数的结果对象。</returns>
    private static ResultData_MQTT Tpl(string key, int code, string msg, params (string Key, object? Value)[] ps)
    {
        ResultData_MQTT data = new()
        {
            ResultMessageKey = key,
            ResultCode = code,
            ResultMsg = msg,
        };

        if (ps.Length > 0)
        {
            data.ResultParams = new Dictionary<string, object?>();
            foreach ((string k, object? v) in ps)
            {
                data.ResultParams[k] = v;
            }
        }

        return data;
    }

    #region Server
    /// <summary>
    /// MQTT服务
    /// </summary>
    MqttServer? _MqttServer = null;

    /// <summary>
    /// 创建MQTTServer并运行
    /// </summary>
    /// <param name="mqttServerOptionsBuilder">服务器配置构建器（由调用方决定端点与端口）。</param>
    /// <param name="callback">状态回调；可为 <c>null</c>。</param>
    /// <returns>启动结果，<c>ResultCode</c> 为 1 表示已启动、-1 表示失败。</returns>
    public async Task<ResultData_MQTT> CreateMQTTServerAndStart(MqttServerOptionsBuilder mqttServerOptionsBuilder, Action<ResultData_MQTT>? callback)
    {
        ResultData_MQTT resultData_MQTT = new ResultData_MQTT();

        _Callback = callback;
        try
        {
            MqttServerOptions mqttServerOptions = mqttServerOptionsBuilder.Build();
            _MqttServer = new MqttFactory().CreateMqttServer(mqttServerOptions);  // 创建服务（配置）

            _MqttServer.StartedAsync += StartedHandle;  // 服务器开启事件
            _MqttServer.StoppedAsync += StoppedHandle;  // 服务器关闭事件
            _MqttServer.ClientConnectedAsync += ClientConnectedHandle;        // 设置客户端连接成功后的处理程序
            _MqttServer.ClientDisconnectedAsync += ClientDisconnectedHandle;  // 设置客户端断开后的处理程序
            _MqttServer.ClientSubscribedTopicAsync += ClientSubscribedTopicHandle;      // 设置消息订阅通知
            _MqttServer.ClientUnsubscribedTopicAsync += ClientUnsubscribedTopicHandle;  // 设置消息退订通知
            _MqttServer.ApplicationMessageNotConsumedAsync += ApplicationMessageNotConsumedHandle;  // 设置消息处理程序

            await _MqttServer.StartAsync();  // 开启服务

            if (_MqttServer.IsStarted)
            {
                resultData_MQTT = Tpl("serverStartDone", 1, "MQTT server start executed successfully");
            }
            else
            {
                resultData_MQTT = Tpl("serverStartFailed", -1, "MQTT server start executed but failed");
            }
        }
        catch (Exception ex)
        {
            resultData_MQTT = Tpl("serverStartFailedDetail", -1, "MQTT server start failed: {detail}", ("detail", ex.Message));
        }

        _Callback?.Invoke(resultData_MQTT);
        return resultData_MQTT;
    }

    /// <summary>
    /// 简易创建MQTTServer并运行-不使用加密
    /// </summary>
    /// <param name="ip">IP</param>
    /// <param name="port">端口</param>
    /// <param name="withPersistentSessions">是否保持会话</param>
    /// <param name="callback">处理方法</param>
    /// <returns>启动结果，<c>ResultCode</c> 为 1 表示已启动、-1 表示失败。</returns>
    public async Task<ResultData_MQTT> CreateMQTTServerAndStart(string ip, int port, bool withPersistentSessions, Action<ResultData_MQTT>? callback)
    {
        ResultData_MQTT resultData_MQTT = new ResultData_MQTT();
        _Callback = callback;

        try
        {
            MqttServerOptionsBuilder mqttServerOptionsBuilder = new MqttServerOptionsBuilder();  // MQTT服务器配置
            mqttServerOptionsBuilder.WithDefaultEndpoint();
            mqttServerOptionsBuilder.WithDefaultEndpointBoundIPAddress(IPAddress.Parse(ip));  // 设置Server的IP
            mqttServerOptionsBuilder.WithDefaultEndpointPort(port);                           // 设置Server的端口号
                                                                                              //mqttServerOptionsBuilder.WithEncryptedEndpointPort(port);                        // 使用加密的端点端口
            mqttServerOptionsBuilder.WithPersistentSessions(withPersistentSessions);  // 持续会话
            mqttServerOptionsBuilder.WithConnectionBacklog(2000);                     // 最大连接数
            //mqttServerOptionsBuilder.WithConnectionValidator(c =>  // 鉴权-方法失效
            //{
            //    if (c.Username != uName || c.Password != uPwd)
            //    {
            //        c.ReasonCode = MqttConnectReasonCode.BadUserNameOrPassword;
            //    }
            //})

            MqttServerOptions mqttServerOptions = mqttServerOptionsBuilder.Build();
            _MqttServer = new MqttFactory().CreateMqttServer(mqttServerOptions);  // 创建服务（配置）

            _MqttServer.StartedAsync += StartedHandle;  // 服务器开启事件
            _MqttServer.StoppedAsync += StoppedHandle;  // 服务器关闭事件
            _MqttServer.ClientConnectedAsync += ClientConnectedHandle;        // 设置客户端连接成功后的处理程序
            _MqttServer.ClientDisconnectedAsync += ClientDisconnectedHandle;  // 设置客户端断开后的处理程序
            _MqttServer.ClientSubscribedTopicAsync += ClientSubscribedTopicHandle;      // 设置消息订阅通知
            _MqttServer.ClientUnsubscribedTopicAsync += ClientUnsubscribedTopicHandle;  // 设置消息退订通知
            _MqttServer.ValidatingConnectionAsync += ValidatingConnectionHandle;                    // 鉴权-未完
            _MqttServer.ApplicationMessageNotConsumedAsync += ApplicationMessageNotConsumedHandle;  // 设置消息处理程序

            await _MqttServer.StartAsync();  // 开启服务

            if (_MqttServer.IsStarted)
            {
                resultData_MQTT = Tpl("serverStartDone", 1, "MQTT server start executed successfully");
            }
            else
            {
                resultData_MQTT = Tpl("serverStartFailed", -1, "MQTT server start executed but failed");
            }
        }
        catch (Exception ex)
        {
            resultData_MQTT = Tpl("serverStartFailedDetail", -1, "MQTT server start failed: {detail}", ("detail", ex.Message));
        }

        _Callback?.Invoke(resultData_MQTT);
        return resultData_MQTT;
    }

    /// <summary>
    /// 关闭MQTTServer
    /// </summary>
    /// <returns>停止结果，<c>ResultCode</c> 为 1 表示已停止、-1 表示失败或本就未运行。</returns>
    public async Task<ResultData_MQTT> StopMQTTServer()
    {
        ResultData_MQTT resultData_MQTT = new ResultData_MQTT();

        try
        {
            if (_MqttServer == null)
            {
                resultData_MQTT = Tpl("serverStopNotRunning", -1, "MQTT server stop failed: server is not running");
            }
            else
            {
                foreach (var clientStatus in _MqttServer.GetClientsAsync().Result)
                {
                    await clientStatus.DisconnectAsync();
                }
                await _MqttServer.StopAsync();
                _MqttServer = null;

                resultData_MQTT = Tpl("serverStopDone", 1, "MQTT server stop executed successfully");
            }
        }
        catch (Exception ex)
        {
            resultData_MQTT = Tpl("serverStopFailedDetail", -1, "MQTT server stop failed: {detail}", ("detail", ex.Message));
        }

        _Callback?.Invoke(resultData_MQTT);
        return resultData_MQTT;
    }

    /// <summary>
    /// 获取所有的客户端
    /// </summary>
    /// <returns>当前已连接的客户端状态列表；服务未启动时返回空列表。</returns>
    public List<MqttClientStatus> GetClientsAsync()
    {
        return _MqttServer?.GetClientsAsync().Result.ToList() ?? new List<MqttClientStatus>();
    }

    /// <summary>
    /// 发送消息-未写
    /// </summary>
    /// <param name="Topic">主题</param>
    /// <param name="msg">消息</param>
    /// <returns>恒返回已完成的任务；当前实现未真正发送。</returns>
    public Task SedMessage(string Topic, string msg)
    {
        try
        {
            //var clients = _MqttServer?.GetClientsAsync().Result;

            //foreach (var client in clients)
            //{

            //}
        }
        catch { }
        return Task.CompletedTask;
    }
    #region 处理事件
    /// <summary>
    /// 开启Server的处理程序
    /// </summary>
    /// <param name="arg">事件参数（未使用）。</param>
    private Task StartedHandle(EventArgs arg)
    {
        _Callback?.Invoke(Tpl("serverStarted", 1, "MQTT server is running"));
        return Task.CompletedTask;
    }

    /// <summary>
    /// 关闭Server的处理程序
    /// </summary>
    /// <param name="arg">事件参数（未使用）。</param>
    private Task StoppedHandle(EventArgs arg)
    {
        _Callback?.Invoke(Tpl("serverStopped", 1, "MQTT server has stopped"));
        return Task.CompletedTask;
    }

    /// <summary>
    /// 设置客户端连接成功后的处理程序
    /// </summary>
    /// <param name="arg">连接事件参数，含客户端 Id。</param>
    private Task ClientConnectedHandle(ClientConnectedEventArgs arg)
    {
        var clients = _MqttServer?.GetClientsAsync().Result;

        _Callback?.Invoke(Tpl("clientConnected", 1,
            "Client '{clientId}' connected. Current client count: {count}",
            ("clientId", arg.ClientId), ("count", clients?.Count)));
        return Task.CompletedTask;
    }

    /// <summary>
    /// 设置客户端断开后的处理程序
    /// </summary>
    /// <param name="arg">断开事件参数，含客户端 Id。</param>
    private Task ClientDisconnectedHandle(ClientDisconnectedEventArgs arg)
    {
        var clients = _MqttServer?.GetClientsAsync().Result;
        _Callback?.Invoke(Tpl("clientDisconnected", 1,
            "Client '{clientId}' disconnected. Current client count: {count}",
            ("clientId", arg.ClientId), ("count", clients?.Count)));

        return Task.CompletedTask;
    }

    /// <summary>
    /// 设置消息订阅通知
    /// </summary>
    /// <param name="arg">订阅事件参数，含客户端 Id 与主题过滤器。</param>
    private Task ClientSubscribedTopicHandle(ClientSubscribedTopicEventArgs arg)
    {
        //if (!arg.Equals("admin"))
        //{
        //    var client = clients.Where(a => a.Id == arg.ClientId).FirstOrDefault();
        //    client?.DisconnectAsync();

        //    return Task.CompletedTask;
        //}

        _Callback?.Invoke(Tpl("clientSubscribed", 1,
            "Client '{clientId}' subscribed to topic '{topic}' with QoS '{qos}'",
            ("clientId", arg.ClientId), ("topic", arg.TopicFilter.Topic), ("qos", arg.TopicFilter.QualityOfServiceLevel)));

        return Task.CompletedTask;
    }

    /// <summary>
    /// 设置消息退订通知
    /// </summary>
    /// <param name="arg">退订事件参数，含客户端 Id 与主题。</param>
    private Task ClientUnsubscribedTopicHandle(ClientUnsubscribedTopicEventArgs arg)
    {
        _Callback?.Invoke(Tpl("clientUnsubscribed", 1,
            "Client {clientId} unsubscribed from topic {topic}",
            ("clientId", arg.ClientId), ("topic", arg.TopicFilter)));

        return Task.CompletedTask;
    }

    /// <summary>
    /// 鉴权-未写完
    /// </summary>
    /// <param name="arg">连接校验事件参数，含用户名与密码（当前实现不校验）。</param>
    /// <returns>恒返回已完成的任务。</returns>
    private Task ValidatingConnectionHandle(ValidatingConnectionEventArgs arg)  // 鉴权
    {
        if (arg.UserName != "Admin" || arg.Password != "Admin123")
        {

        }
        return Task.CompletedTask;
    }

    /// <summary>
    /// 设置消息处理程序
    /// </summary>
    /// <param name="arg">未被消费的消息事件参数，含发送方与消息体。</param>
    private Task ApplicationMessageNotConsumedHandle(ApplicationMessageNotConsumedEventArgs arg)
    {
        _Callback?.Invoke(Tpl("messagePublished", -1,
            "Client '{senderId}' published: topic '{topic}', payload '{payload}', QoS {qos}, retain {retain}",
            ("senderId", arg.SenderId),
            ("topic", arg.ApplicationMessage.Topic),
            ("payload", Encoding.UTF8.GetString(arg.ApplicationMessage.PayloadSegment)),
            ("qos", arg.ApplicationMessage.QualityOfServiceLevel),
            ("retain", arg.ApplicationMessage.Retain)));

        return Task.CompletedTask;
    }
    #endregion 处理事件
    #endregion Server

    #region Client
    /// <summary>
    /// 客户端
    /// </summary>
    IMqttClient? _MqttClient = null;

    /// <summary>
    /// 创建MQTTClient并运行
    /// </summary>
    /// <param name="mqttClientOptionsBuilder">MQTTClient连接配置</param>
    /// <param name="callback">信息处理逻辑</param>
    /// <returns>连接结果，<c>ResultCode</c> 为 1 表示已连接、-1 表示失败。</returns>
    public async Task<ResultData_MQTT> CreateMQTTClientAndStart(MqttClientOptionsBuilder mqttClientOptionsBuilder, Action<ResultData_MQTT>? callback)
    {
        ResultData_MQTT resultData_MQTT = new ResultData_MQTT();

        _Callback = callback;
        try
        {
            MqttClientOptions options = mqttClientOptionsBuilder.Build();

            _MqttClient = new MqttFactory().CreateMqttClient();
            _MqttClient.ConnectedAsync += ConnectedHandle;        // 服务器连接事件
            _MqttClient.DisconnectedAsync += DisconnectedHandle;  // 服务器断开事件（可以写入重连事件）
            _MqttClient.ApplicationMessageReceivedAsync += ApplicationMessageReceivedHandle;  // 发送消息事件
            await _MqttClient.ConnectAsync(options);  // 连接

            if (_MqttClient?.IsConnected == true)
            {
                resultData_MQTT = Tpl("clientStartDone", 1, "MQTT client start executed successfully");
            }
            else
            {
                resultData_MQTT = Tpl("clientStartFailed", -1, "MQTT client start executed but failed");
            }
        }
        catch (Exception ex)
        {
            resultData_MQTT = Tpl("clientStartFailedDetail", -1, "MQTT client start failed: {detail}", ("detail", ex.Message));
        }

        _Callback?.Invoke(resultData_MQTT);
        return resultData_MQTT;
    }

    /// <summary>
    /// 简易创建MQTTClient并运行
    /// </summary>
    /// <param name="mqttServerUrl">mqttServer的Url</param>
    /// <param name="port">mqttServer的端口</param>
    /// <param name="userName">认证用用户名</param>
    /// <param name="userPassword">认证用密码</param>
    /// <param name="callback">信息处理逻辑</param>
    /// <returns>连接结果，<c>ResultCode</c> 为 1 表示已连接、-1 表示失败。</returns>
    public async Task<ResultData_MQTT> CreateMQTTClientAndStart(string mqttServerUrl, int port, string userName, string userPassword, Action<ResultData_MQTT>? callback)
    {
        ResultData_MQTT resultData_MQTT = new ResultData_MQTT();

        _Callback = callback;
        try
        {
            MqttClientOptionsBuilder mqttClientOptionsBuilder = new MqttClientOptionsBuilder();
            mqttClientOptionsBuilder.WithTcpServer(mqttServerUrl, port);          // 设置MQTT服务器地址
            if (!userName.IsNullOrEmpty())
            {
                mqttClientOptionsBuilder.WithCredentials(userName, userPassword);  // 设置鉴权参数
            }
            mqttClientOptionsBuilder.WithClientId(Guid.NewGuid().ToString("N"));  // 设置客户端序列号
            MqttClientOptions options = mqttClientOptionsBuilder.Build();

            _MqttClient = new MqttFactory().CreateMqttClient();
            _MqttClient.ConnectedAsync += ConnectedHandle;        // 服务器连接事件
            _MqttClient.DisconnectedAsync += DisconnectedHandle;  // 服务器断开事件（可以写入重连事件）
            _MqttClient.ApplicationMessageReceivedAsync += ApplicationMessageReceivedHandle;  // 发送消息事件
            await _MqttClient.ConnectAsync(options);  // 连接

            if (_MqttClient?.IsConnected == true)
            {
                resultData_MQTT = Tpl("clientStartDone", 1, "MQTT client start executed successfully");
            }
            else
            {
                resultData_MQTT = Tpl("clientStartFailed", -1, "MQTT client start executed but failed");
            }
        }
        catch (Exception ex)
        {
            resultData_MQTT = Tpl("clientStartFailedDetail", -1, "MQTT client start failed: {detail}", ("detail", ex.Message));
        }
        _Callback?.Invoke(resultData_MQTT);
        return resultData_MQTT;
    }

    /// <summary>
    /// 关闭MQTTClient
    /// </summary>
    public async Task DisconnectAsync_Client()
    {
        ResultData_MQTT resultData_MQTT = new ResultData_MQTT();
        try
        {
            if (_MqttClient != null && _MqttClient.IsConnected)
            {
                await _MqttClient.DisconnectAsync();
                _MqttClient.Dispose();
                _MqttClient = null;

                resultData_MQTT = Tpl("clientStopDone", 1, "MQTT client stop executed successfully");
            }
            else
            {
                resultData_MQTT = Tpl("clientStopNotStarted", -1, "MQTT client stop failed: client is not connected");
            }
        }
        catch (Exception ex)
        {
            resultData_MQTT = Tpl("clientStopFailedDetail", -1, "MQTT client stop failed: {detail}", ("detail", ex.Message));
        }
        _Callback?.Invoke(resultData_MQTT);
    }

    /// <summary>
    /// 重连
    /// </summary>
    public async Task ReconnectAsync_Client()
    {
        ResultData_MQTT resultData_MQTT = new ResultData_MQTT();
        try
        {
            if (_MqttClient != null)
            {
                await _MqttClient.ReconnectAsync();
                resultData_MQTT = Tpl("clientReconnectDone", 1, "MQTT client reconnect executed successfully");
            }
            else
            {
                resultData_MQTT = Tpl("clientReconnectNotStarted", -1, "MQTT client reconnect failed: client is not set");
            }
        }
        catch (Exception ex)
        {
            resultData_MQTT = Tpl("clientReconnectFailedDetail", -1, "MQTT client reconnect failed: {detail}", ("detail", ex.Message));
        }
        _Callback?.Invoke(resultData_MQTT);
    }

    /// <summary>
    /// 订阅
    /// </summary>
    /// <param name="topic">主题</param>
    public async void SubscribeAsync_Client(string topic)
    {
        ResultData_MQTT resultData_MQTT = new ResultData_MQTT();
        try
        {
            MqttTopicFilter topicFilter = new MqttTopicFilterBuilder().WithTopic(topic).Build();
            await _MqttClient.SubscribeAsync(topicFilter, CancellationToken.None);

            resultData_MQTT = Tpl("subscribeDone", 1, "MQTT client subscribed to '{topic}' successfully", ("topic", topic));
        }
        catch (Exception ex)
        {
            resultData_MQTT = Tpl("subscribeFailedDetail", -1,
                "MQTT client failed to subscribe to '{topic}': {detail}",
                ("topic", topic), ("detail", ex.Message));
        }
        _Callback?.Invoke(resultData_MQTT);
    }
    /// <summary>
    /// 退订阅
    /// </summary>
    /// <param name="topic">主题</param>
    public async void UnsubscribeAsync_Client(string topic)
    {
        ResultData_MQTT resultData_MQTT = new ResultData_MQTT();
        try
        {
            await MqttClientExtensions.UnsubscribeAsync(_MqttClient, topic, CancellationToken.None);
            resultData_MQTT = Tpl("unsubscribeDone", 1, "MQTT client unsubscribed from '{topic}' successfully", ("topic", topic));
        }
        catch (Exception ex)
        {
            resultData_MQTT = Tpl("unsubscribeFailedDetail", -1,
                "MQTT client failed to unsubscribe from '{topic}': {detail}",
                ("topic", topic), ("detail", ex.Message));
        }
        _Callback?.Invoke(resultData_MQTT);
    }

    /// <summary>
    /// 发布消息( 必须在成功连接以后才生效 )
    /// </summary>
    /// <param name="topic">主题</param>
    /// <param name="msg">信息</param>
    /// <param name="retained">是否保留</param>
    public async Task PublishAsync_Client(string topic, string msg, bool retained)
    {
        ResultData_MQTT resultData_MQTT = new ResultData_MQTT();

        try
        {
            MqttApplicationMessageBuilder mqttApplicationMessageBuilder = new MqttApplicationMessageBuilder();
            mqttApplicationMessageBuilder.WithTopic(topic);          // 主题
            mqttApplicationMessageBuilder.WithPayload(msg);          // 信息
            mqttApplicationMessageBuilder.WithRetainFlag(retained);  // 保留

            MqttApplicationMessage messageObj = mqttApplicationMessageBuilder.Build();

            if (_MqttClient?.IsConnected == true)
            {
                await _MqttClient.PublishAsync(messageObj, CancellationToken.None);

                resultData_MQTT = Tpl("publishDone", 1,
                    "Publish executed successfully. Topic: '{topic}', payload: '{msg}', retained: '{retained}'",
                    ("topic", topic), ("msg", msg), ("retained", retained));
            }
            else
            {
                // 未连接
                resultData_MQTT = Tpl("publishNotStarted", -1, "Publish failed: the MQTT client is not connected");
            }
        }
        catch (Exception ex)
        {
            resultData_MQTT = Tpl("publishFailedDetail", -1, "Publish failed: {detail}", ("detail", ex.Message));
        }

        _Callback?.Invoke(resultData_MQTT);
    }

    #region 事件
    /// <summary>
    /// 服务器连接事件
    /// </summary>
    /// <param name="arg">连接事件参数（未使用）。</param>
    private Task ConnectedHandle(MqttClientConnectedEventArgs arg)
    {
        _Callback?.Invoke(Tpl("connected", 1, "Connected to the MQTT server"));
        return Task.CompletedTask;
    }

    /// <summary>
    /// 服务器断开事件（可以写入重连事件）
    /// </summary>
    /// <param name="arg">断开事件参数（未使用）。</param>
    private Task DisconnectedHandle(MqttClientDisconnectedEventArgs arg)
    {
        _Callback?.Invoke(Tpl("disconnected", 1, "Disconnected from the MQTT server"));
        return Task.CompletedTask;
    }

    /// <summary>
    /// 发送消息事件
    /// </summary>
    /// <param name="arg">收到消息的事件参数，含客户端 Id 与消息体。</param>
    private Task ApplicationMessageReceivedHandle(MqttApplicationMessageReceivedEventArgs arg)
    {
        ResultData_MQTT received = Tpl("messageReceived", 1,
            "MQTT client '{clientId}': payload '{payload}'; topic '{topic}', QoS [{qos}], retained [{retain}]",
            ("clientId", arg.ClientId),
            ("payload", Encoding.UTF8.GetString(arg.ApplicationMessage.PayloadSegment)),
            ("topic", arg.ApplicationMessage.Topic),
            ("qos", arg.ApplicationMessage.QualityOfServiceLevel),
            ("retain", arg.ApplicationMessage.Retain));
        received.ResultObject1 = arg.ApplicationMessage.Topic;
        received.ResultObject2 = Encoding.UTF8.GetString(arg.ApplicationMessage.PayloadSegment);
        _Callback?.Invoke(received);
        return Task.CompletedTask;
    }
    #endregion 事件
    #endregion Client
}

/// <summary>
/// 信息载体
/// </summary>
public class ResultData_MQTT
{
    /// <summary>
    /// 结果Code
    /// 正常1，其他为异常；0不作为回复结果
    /// </summary>
    public int ResultCode { get; set; } = 0;

    /// <summary>
    /// 结果信息（英文兜底；界面文案一律走 <see cref="ResultMessageKey"/>，前端按语言渲染词条）
    /// </summary>
    public string ResultMsg { get; set; } = string.Empty;

    /// <summary>
    /// 消息词条键（对应前端 <c>pages.mqttDebug.log.*</c>；约定为受控英文标识，供前端按当前语言渲染）
    /// </summary>
    public string ResultMessageKey { get; set; } = string.Empty;

    /// <summary>
    /// 词条插值参数（与词条占位符一一对应，如 <c>{clientId}</c>）
    /// </summary>
    public Dictionary<string, object?>? ResultParams { get; set; }

    /// <summary>
    /// 扩展1
    /// </summary>
    public object? ResultObject1 { get; set; } = string.Empty;

    /// <summary>
    /// 扩展2
    /// </summary>
    public object? ResultObject2 { get; set; } = string.Empty;
}
