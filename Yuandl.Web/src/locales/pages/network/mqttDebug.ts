/**
 * mqttDebug 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 按钮文案按「状态」派生（开 / 停 / 启停一体），**不直接用宿主下发的中文字符串**
 *   —— 否则英文态下按钮上会留中文；
 * - IP / 端口 / 用户名 / 密码 / 主题 / 消息体是**用户输入的数据**，不入词条；
 * - 宿主日志：有限模板走 `log.*` 词条（host 回 `messageKey` + 参数，前端按语言渲染）；
 *   自由文本（异常原文/路径等）按约定原样输出宿主 `message`。
 */

import type { PageMessages } from "../../catalog-types/types";

const zh = {
  tabServer: "Broker 服务端",
  tabClient: "客户端（MQTTX 风格）",
  bridgeUnavailableTitle:
    "宿主桥接不可用：当前不在 WebView2 宿主中，MQTT 能力不可用",
  bridgeUnavailable: "宿主桥接不可用",
  btnStartListening: "开启监听",
  /** 任务注册名：关闭标签页前的确认框里展示 */
  taskRunning: "MQTT Broker / 客户端",
  btnStopListening: "停止监听",
  btnStartStop: "启动/停止",
  btnStartClient: "启动客户端",
  labelIp: "IP地址",
  labelPort: "端口",
  labelUserName: "用户名",
  labelPassword: "密码",
  labelTopic: "主题",
  /** 带冒号的行内标签（中英排版不同，冒号单独成条；行内 flex 已有间距） */
  labelIpColon: "IP地址：",
  labelPortColon: "端口：",
  labelTopicColon: "主题：",
  runningWithClients: "运行中（{count} 个客户端）",
  notRunning: "未运行",
  connected: "已连接",
  notConnected: "未连接",
  keepSession: "保持会话（持久会话）",
  btnRefreshClients: "刷新客户端",
  tipSession: "旧版硬编码为保持会话；ClientId 由客户端每次连接随机生成",
  connectedClientsTitle: "已连接客户端",
  noClients: "暂无客户端连接",
  placeholderServer: "Broker 日志（启停、客户端上下线、主题订阅、消息）",
  placeholderClient: "客户端日志（连接、订阅、收发的消息）",
  cardConnection: "连接",
  optValidator: "校验用户名/密码（旧版默认关闭）",
  btnReconnect: "重连",
  cardTopic: "订阅主题",
  btnSubscribe: "订阅",
  btnUnsubscribe: "退订",
  tipSubscribe: "订阅/退订结果经日志返回（旧实现为 async void，无返回值）",
  optRetained: "是否保留",
  btnPublish: "发送",
  friendlyTip: "友情提示：{msg}",
  publishEmpty: "发送信息不可为空！",
  stopServerFailed: "停止监听失败：{msg}",
  startServerFailed: "开启监听失败：{msg}",
  stopClientFailed: "停止失败：{msg}",
  reconnectFailed: "重连失败：{msg}",

  /** 宿主日志模板（messageKey → 此处词条；占位符与宿主实传参数名一致） */
  log: {
    serverStartDone: "执行了开启 MQTT 服务_成功！",
    serverStartFailed: "执行了开启 MQTT 服务_失败！",
    serverStartFailedDetail: "执行了开启 MQTT 服务_失败！错误信息：{detail}",
    serverStarted: "MQTT 服务已开启！",
    serverStopped: "MQTT 服务已关闭！",
    serverStopNotRunning: "执行了关闭 MQTT 服务_出错！服务未在运行。",
    serverStopDone: "执行了关闭 MQTT 服务_成功！",
    serverStopFailedDetail: "执行了关闭 MQTT 服务_失败！错误信息：{detail}",
    clientConnected:
      "客户端'{clientId}'已成功连接！当前客户端连接数：{count}个。",
    clientDisconnected:
      "客户端'{clientId}'已断开连接！当前客户端连接数：{count}个。",
    clientSubscribed:
      "客户端'{clientId}'订阅了主题'{topic}'，主题服务质量：'{qos}'！",
    clientUnsubscribed: "客户端{clientId}退订了主题{topic}！",
    messagePublished:
      "客户端：'{senderId}'发布了消息：主题：'{topic}'！内容：'{payload}'；服务质量：{qos}；保留：{retain}",
    clientStartDone: "执行了开启 MQTT 客户端_成功！",
    clientStartFailed: "执行了开启 MQTT 客户端_失败！",
    clientStartFailedDetail: "执行了开启 MQTT 客户端_失败！错误信息：{detail}",
    clientStopDone: "执行了关闭 MQTT 客户端_成功！",
    clientStopNotStarted: "执行了关闭 MQTT 客户端_失败！客户端未开启连接！",
    clientStopFailedDetail: "执行了关闭 MQTT 客户端_失败！错误信息：{detail}",
    clientReconnectDone: "执行了 MQTT 客户端重连_成功！",
    clientReconnectNotStarted:
      "执行了 MQTT 客户端重连_失败！未设置客户端连接！",
    clientReconnectFailedDetail:
      "执行了 MQTT 客户端重连_失败！错误信息：{detail}",
    subscribeDone: "MQTT 客户端执行了订阅'{topic}'_成功！",
    subscribeFailedDetail:
      "MQTT 客户端执行了订阅'{topic}'_失败！错误信息：{detail}",
    unsubscribeDone: "MQTT 客户端执行了退订'{topic}'_成功！",
    unsubscribeFailedDetail:
      "MQTT 客户端执行退订'{topic}'_失败！错误信息：{detail}",
    publishDone:
      "执行了发布信息_成功！主题:'{topic}'，信息:'{msg}'，是否保留:'{retained}'",
    publishNotStarted: "执行了发布信息_失败！客户端未开启连接！",
    publishFailedDetail: "执行了发布信息_失败！错误信息：{detail}",
    publishEmpty: "发送信息不可为空！",
    publishAbortedDetail: "TCP 服务器广播内容中止！错误信息：{detail}",
    connected: "已连接到 MQTT 服务器！",
    disconnected: "已断开与 MQTT 服务器的连接！",
    messageReceived:
      "MQTT 客户端'{clientId}'内容：'{payload}'；主题：'{topic}'，消息等级 Qos：[{qos}]，是否保留：[{retain}]",
  },
} as const;

const en: PageMessages<typeof zh> = {
  tabServer: "Broker server",
  tabClient: "Client (MQTTX style)",
  bridgeUnavailableTitle:
    "The host bridge is unavailable: MQTT is unavailable because the app is not running inside the WebView2 host",
  bridgeUnavailable: "The host bridge is unavailable",
  btnStartListening: "Start listening",
  /** Task label shown in the close-confirmation dialog */
  taskRunning: "MQTT broker / client",
  btnStopListening: "Stop listening",
  btnStartStop: "Start/Stop",
  btnStartClient: "Start the client",
  labelIp: "IP address",
  labelPort: "Port",
  labelUserName: "User name",
  labelPassword: "Password",
  labelTopic: "Topic",
  labelIpColon: "IP address:",
  labelPortColon: "Port:",
  labelTopicColon: "Topic:",
  runningWithClients: "Running ({count} clients)",
  notRunning: "Not running",
  connected: "Connected",
  notConnected: "Not connected",
  keepSession: "Keep the session (persistent session)",
  btnRefreshClients: "Refresh clients",
  tipSession:
    "The legacy version hardcodes persistent sessions; the ClientId is generated randomly by the client on every connection",
  connectedClientsTitle: "Connected clients",
  noClients: "No client connected",
  placeholderServer:
    "Broker log (start / stop, clients going online and offline, topic subscriptions, messages)",
  placeholderClient:
    "Client log (connections, subscriptions, messages sent and received)",
  cardConnection: "Connection",
  optValidator:
    "Validate the user name / password (disabled by default in the legacy version)",
  btnReconnect: "Reconnect",
  cardTopic: "Subscription topic",
  btnSubscribe: "Subscribe",
  btnUnsubscribe: "Unsubscribe",
  tipSubscribe:
    "Subscribe / unsubscribe results come back through the log (the legacy implementation is async void and returns nothing)",
  optRetained: "Retain the message",
  btnPublish: "Publish",
  friendlyTip: "Friendly reminder: {msg}",
  publishEmpty: "The message to publish cannot be empty!",
  stopServerFailed: "Failed to stop listening: {msg}",
  startServerFailed: "Failed to start listening: {msg}",
  stopClientFailed: "Failed to stop: {msg}",
  reconnectFailed: "Failed to reconnect: {msg}",

  /** Host log templates (messageKey → entry here; placeholders match the host parameter names) */
  log: {
    serverStartDone: "Executed starting the MQTT server - success",
    serverStartFailed: "Executed starting the MQTT server - failed",
    serverStartFailedDetail: "Failed to start the MQTT server: {detail}",
    serverStarted: "The MQTT server is running",
    serverStopped: "The MQTT server has stopped",
    serverStopNotRunning: "Failed to stop the MQTT server: it is not running",
    serverStopDone: "Executed stopping the MQTT server - success",
    serverStopFailedDetail: "Failed to stop the MQTT server: {detail}",
    clientConnected:
      "Client '{clientId}' connected. Current client count: {count}",
    clientDisconnected:
      "Client '{clientId}' disconnected. Current client count: {count}",
    clientSubscribed:
      "Client '{clientId}' subscribed to topic '{topic}' with QoS '{qos}'",
    clientUnsubscribed: "Client {clientId} unsubscribed from topic {topic}",
    messagePublished:
      "Client '{senderId}' published: topic '{topic}', payload '{payload}', QoS {qos}, retain {retain}",
    clientStartDone: "Executed starting the MQTT client - success",
    clientStartFailed: "Executed starting the MQTT client - failed",
    clientStartFailedDetail: "Failed to start the MQTT client: {detail}",
    clientStopDone: "Executed stopping the MQTT client - success",
    clientStopNotStarted: "Failed to stop the MQTT client: it is not connected",
    clientStopFailedDetail: "Failed to stop the MQTT client: {detail}",
    clientReconnectDone: "Executed reconnecting the MQTT client - success",
    clientReconnectNotStarted:
      "Failed to reconnect the MQTT client: no client connection is set",
    clientReconnectFailedDetail:
      "Failed to reconnect the MQTT client: {detail}",
    subscribeDone: "The MQTT client subscribed to '{topic}' - success",
    subscribeFailedDetail:
      "The MQTT client failed to subscribe to '{topic}': {detail}",
    unsubscribeDone: "The MQTT client unsubscribed from '{topic}' - success",
    unsubscribeFailedDetail:
      "The MQTT client failed to unsubscribe from '{topic}': {detail}",
    publishDone:
      "Executed publishing - success. Topic: '{topic}', payload: '{msg}', retained: '{retained}'",
    publishNotStarted: "Failed to publish: the client is not connected",
    publishFailedDetail: "Failed to publish: {detail}",
    publishEmpty: "The message to publish cannot be empty!",
    publishAbortedDetail: "The TCP server broadcast was aborted: {detail}",
    connected: "Connected to the MQTT server",
    disconnected: "Disconnected from the MQTT server",
    messageReceived:
      "MQTT client '{clientId}': payload '{payload}'; topic '{topic}', QoS [{qos}], retained [{retain}]",
  },
};

export default { zh, en };

