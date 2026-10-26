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
 * - 宿主日志正文（`payload.message`）是**数据**，不翻译。
 */

import type { PageMessages } from '../catalog-types/types'

const zh = {
  tabServer: "Broker 服务端",
  tabClient: "客户端（MQTTX 风格）",
  bridgeUnavailableTitle: "宿主桥接不可用：当前不在 WebView2 宿主中，MQTT 能力不可用",
  bridgeUnavailable: "宿主桥接不可用",
  btnStartListening: "开启监听",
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
} as const

const en: PageMessages<typeof zh> = {
  tabServer: "Broker server",
  tabClient: "Client (MQTTX style)",
  bridgeUnavailableTitle: "The host bridge is unavailable: MQTT is unavailable because the app is not running inside the WebView2 host",
  bridgeUnavailable: "The host bridge is unavailable",
  btnStartListening: "Start listening",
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
  tipSession: "The legacy version hardcodes persistent sessions; the ClientId is generated randomly by the client on every connection",
  connectedClientsTitle: "Connected clients",
  noClients: "No client connected",
  placeholderServer: "Broker log (start / stop, clients going online and offline, topic subscriptions, messages)",
  placeholderClient: "Client log (connections, subscriptions, messages sent and received)",
  cardConnection: "Connection",
  optValidator: "Validate the user name / password (disabled by default in the legacy version)",
  btnReconnect: "Reconnect",
  cardTopic: "Subscription topic",
  btnSubscribe: "Subscribe",
  btnUnsubscribe: "Unsubscribe",
  tipSubscribe: "Subscribe / unsubscribe results come back through the log (the legacy implementation is async void and returns nothing)",
  optRetained: "Retain the message",
  btnPublish: "Publish",
  friendlyTip: "Friendly reminder: {msg}",
  publishEmpty: "The message to publish cannot be empty!",
  stopServerFailed: "Failed to stop listening: {msg}",
  startServerFailed: "Failed to start listening: {msg}",
  stopClientFailed: "Failed to stop: {msg}",
  reconnectFailed: "Failed to reconnect: {msg}",
}

export default { zh, en }
