/**
 * socketDebug 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 按钮文案按**运行状态**派生，不直接用宿主下发的 `text`
 *   （那是宿主写死的中文，直接用会在英文态下留中文）—— 与 MqttDebug 页一致；
 * - 宿主推送的日志走 `log.*` 词条（messageKey + 参数）；只有异常原文 / 报文
 *   这类**数据**才原样显示。
 */

import type { PageMessages } from "../../catalog-types/types";

const zh = {
  bridgeUnavailable:
    "宿主桥接不可用：当前不在 WebView2 宿主中，Socket 能力不可用",
  tabServer: "服务端（监听）",
  tabClient: "客户端",
  tcpAddress: "Tcp地址：",
  btnStartListening: "开启监听",
  /** 任务注册名：关闭标签页前的确认框里展示 */
  taskRunning: "Socket 监听 / 连接",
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
  compatEchoTip:
    "旧版回显不带终止符，用自带客户端永远收不到回显；默认已修正为补 \\r\\n",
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
  log: {
    prepareConnect: "准备连接（{ip}:{port}），实现版本：{runtime}",
    reconnectTimerReset: "连接成功，已重置重连定时器",
    clientConnected: "新连接：{ip}:{port}（connId {connId}）",
    connectFailed: "连接失败（错误码 {code}）：{detail}",
    reconnectFailed: "重连失败，继续等待下一次重连",
    received: "接收数据：{payload}",
    heartbeatSent: "发送心跳数据包",
    closed: "连接断开：connId {connId}，错误码 {code}（{reason}）",
    sendEmpty: "发送内容不能为空",
    clientError: "客户端错误：{detail}",
    serverError: "服务端错误：{detail}",
    invalidListenIp: "无法解析监听 IP 地址：{address}",
    serverStartFailed: "服务端启动失败：{detail}",
    serverListening: "服务端已开启监听：{ip}:{port}",
    serverClosed: "服务端已关闭监听",
    broadcastStart: "服务端广播：{message}",
    broadcastClients: "客户端数量：{count}",
    broadcastClientClosed: "客户端[{connId}] 接收失败：连接已断开",
    broadcastClientFailed: "客户端[{connId}] 接收失败：{detail}",
    acceptFailed: "接受连接失败：{detail}",
    payloadTooLarge: "接收缓冲超过 {limit} 字节仍未收到包终止符，连接已关闭",
    sent: "发送到客户端[{connId}] {ip}:{port}，长度 {length}：{payload}",
    clientRemoved: "已移除连接 connId {connId}",
    clientRemoveMissing: "移除连接失败 connId {connId}",
    clientNotFound: "未找到连接 connId {connId}",
  },
  reason: {
    clientClosed: "客户端主动断开",
    abnormal: "客户端异常断开",
    refused: "连接被对方拒绝",
    serverClosed: "服务已关闭",
    unknown: "未知原因",
  },
} as const;

const en: PageMessages<typeof zh> = {
  bridgeUnavailable:
    "Host bridge unavailable: not running inside a WebView2 host, so the Socket features are unavailable",
  tabServer: "Server (listening)",
  tabClient: "Client",
  tcpAddress: "TCP address:",
  btnStartListening: "Start listening",
  /** Task label shown in the close-confirmation dialog */
  taskRunning: "Socket listener / connection",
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
  compatEchoTip:
    "The legacy echo carries no terminator, so the bundled client never receives it; by default a terminator is appended now",
  heartbeatLabel: "Heartbeat payload (optional):",
  heartbeatPlaceholder:
    "Leave empty to send no heartbeat; the interval is fixed at 3 seconds",
  compatQuoted: "Legacy mode (wrap the sent text in JSON quotes)",
  send: "Send",
  clearLog: "Clear the log",
  connectedClients: "Connected clients",
  noClients: "No client is connected",
  clientNo: "No. {id}",
  serverLogPlaceholder: "Server log (listening, send/receive, disconnects)",
  clientLogPlaceholder:
    "Client log (connecting, send/receive, heartbeat, reconnect)",
  bridgeUnavailableShort: "Host bridge unavailable",
  stopFailed: "Failed to stop listening: {msg}",
  startFailed: "Failed to start listening: {msg}",
  listening: "Listening on {address}:{port}",
  broadcastFailed: "Broadcast failed: {msg}",
  disconnectFailed: "Failed to disconnect: {msg}",
  connectFailed: "Failed to connect: {msg}",
  sendFailed: "Failed to send: {msg}",
  emptyMessage: "The message to send cannot be empty!",
  log: {
    prepareConnect: "Preparing to connect ({ip}:{port}), runtime: {runtime}",
    reconnectTimerReset: "Connected; the reconnect timer was reset",
    clientConnected: "New connection: {ip}:{port} (connId {connId})",
    connectFailed: "Connection failed (error code {code}): {detail}",
    reconnectFailed: "Reconnect failed; waiting for the next attempt",
    received: "Received: {payload}",
    heartbeatSent: "Sent a heartbeat packet",
    closed: "Connection closed: connId {connId}, error code {code} ({reason})",
    sendEmpty: "The message to send cannot be empty",
    clientError: "Client error: {detail}",
    serverError: "Server error: {detail}",
    invalidListenIp: "Unable to parse the listen IP address: {address}",
    serverStartFailed: "Failed to start the server: {detail}",
    serverListening: "The server is listening on {ip}:{port}",
    serverClosed: "The server stopped listening",
    broadcastStart: "Server broadcast: {message}",
    broadcastClients: "Client count: {count}",
    broadcastClientClosed:
      "Client [{connId}] receive failed: the connection is closed",
    broadcastClientFailed: "Client [{connId}] receive failed: {detail}",
    acceptFailed: "Failed to accept a connection: {detail}",
    payloadTooLarge:
      "The receive buffer exceeded {limit} bytes without a packet terminator; the connection was closed",
    sent: "Sent to client [{connId}] {ip}:{port}, length {length}: {payload}",
    clientRemoved: "Removed connection connId {connId}",
    clientRemoveMissing: "Failed to remove connection connId {connId}",
    clientNotFound: "Connection connId {connId} was not found",
  },
  reason: {
    clientClosed: "the client closed it",
    abnormal: "the client disconnected abnormally",
    refused: "the connection was refused",
    serverClosed: "the server was shut down",
    unknown: "unknown reason",
  },
};

export default { zh, en };

