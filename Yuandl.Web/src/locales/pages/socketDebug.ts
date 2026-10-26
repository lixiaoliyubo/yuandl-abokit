/**
 * socketDebug 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 按钮文案按**运行状态**派生，不直接用宿主下发的 `payload.text`
 *   （那是宿主写死的中文，直接用会在英文态下留中文）—— 与 MqttDebug 页一致；
 * - 宿主推送的**日志正文**是数据（宿主侧产生），不翻译。
 */

import type { PageMessages } from '../catalog-types/types'

const zh = {
  bridgeUnavailable: "宿主桥接不可用：当前不在 WebView2 宿主中，Socket 能力不可用",
  tabServer: "服务端（监听）",
  tabClient: "客户端",
  tcpAddress: "Tcp地址：",
  btnStartListening: "开启监听",
  btnStopListening: "停止监听",
  btnStartClient: "启动客户端",
  btnStartClientConnect: "开启连接",
  btnDisconnect: "断开连接",
  stateListening: "监听中（{count} 个连接）",
  stateNotListening: "未监听",
  stateConnected: "已连接{conn}",
  stateConnecting: "连接中…",
  stateNotConnected: "未连接",
  compatEcho: "兼容旧版（回显不补 \\r\\n）",
  compatEchoTip: "旧版回显不带终止符，用自带客户端永远收不到回显；默认已修正为补 \\r\\n",
  heartbeatLabel: "心跳包数据（可选）：",
  heartbeatPlaceholder: "留空则不发心跳；心跳间隔固定 3 秒",
  compatQuoted: "兼容旧版（发送内容加 JSON 引号）",
  send: "发送",
  clearLog: "清空日志",
  connectedClients: "已连接客户端",
  noClients: "暂无客户端连接",
  clientNo: "{id} 号",
  serverLogPlaceholder: "服务端日志（监听、收发、断开）",
  clientLogPlaceholder: "客户端日志（连接、收发、心跳、重连）",
  bridgeUnavailableShort: "宿主桥接不可用",
  stopFailed: "停止监听失败：{msg}",
  startFailed: "开启监听失败：{msg}",
  listening: "已监听 {address}:{port}",
  broadcastFailed: "广播失败：{msg}",
  disconnectFailed: "断开失败：{msg}",
  connectFailed: "连接失败：{msg}",
  sendFailed: "发送失败：{msg}",
  emptyMessage: "发送信息不可为空！",
} as const

const en: PageMessages<typeof zh> = {
  bridgeUnavailable: "Host bridge unavailable: not running inside a WebView2 host, so the Socket features are unavailable",
  tabServer: "Server (listening)",
  tabClient: "Client",
  tcpAddress: "TCP address:",
  btnStartListening: "Start listening",
  btnStopListening: "Stop listening",
  btnStartClient: "Start the client",
  btnStartClientConnect: "Connect",
  btnDisconnect: "Disconnect",
  stateListening: "Listening ({count} connection(s))",
  stateNotListening: "Not listening",
  stateConnected: "Connected{conn}",
  stateConnecting: "Connecting…",
  stateNotConnected: "Not connected",
  compatEcho: "Legacy mode (echo without a terminator)",
  compatEchoTip: "The legacy echo carries no terminator, so the bundled client never receives it; by default a terminator is appended now",
  heartbeatLabel: "Heartbeat payload (optional):",
  heartbeatPlaceholder: "Leave empty to send no heartbeat; the interval is fixed at 3 seconds",
  compatQuoted: "Legacy mode (wrap the sent text in JSON quotes)",
  send: "Send",
  clearLog: "Clear the log",
  connectedClients: "Connected clients",
  noClients: "No client is connected",
  clientNo: "No. {id}",
  serverLogPlaceholder: "Server log (listening, send/receive, disconnects)",
  clientLogPlaceholder: "Client log (connecting, send/receive, heartbeat, reconnect)",
  bridgeUnavailableShort: "Host bridge unavailable",
  stopFailed: "Failed to stop listening: {msg}",
  startFailed: "Failed to start listening: {msg}",
  listening: "Listening on {address}:{port}",
  broadcastFailed: "Broadcast failed: {msg}",
  disconnectFailed: "Failed to disconnect: {msg}",
  connectFailed: "Failed to connect: {msg}",
  sendFailed: "Failed to send: {msg}",
  emptyMessage: "The message to send cannot be empty!",
}

export default { zh, en }
