/**
 * WebSocket 调试（WsDebugView）—— 页面文案
 * ---------------------------------------------------------------------------
 * 命名空间：`wsDebug`
 *
 * 🔴 **数据 vs 文案**：收发的报文内容（`m.text`）是**数据**（用户自己发的/服务器回的），
 *    不翻译；方向标签、连接状态、系统提示、按钮与空状态才是界面文案。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  // ---- 连接栏 ----
  urlLabel: "地址",
  connect: "连接",
  disconnect: "断开",
  stateConnected: "已连接",
  stateConnecting: "连接中",
  stateDisconnected: "未连接",

  // ---- 心跳 ----
  heartbeat: "心跳",
  heartbeatPayload: "秒一次，内容：",

  // ---- 消息时间轴 ----
  timeline: "消息时间轴（{count}）",
  hexView: "二进制 HEX",
  autoScroll: "自动滚动",
  clear: "清空",
  dirOut: "↑ 发",
  dirIn: "↓ 收",
  dirSys: "· 系",
  /** 二进制报文未开 HEX 时的占位说明 */
  binaryHint: "（二进制 {size} 字节，勾选上方 HEX 查看）",
  emptyTimeline: "连接后收发的消息会记录在这里",
  /** HEX 预览被截断时的尾部说明 */
  hexTruncated: "…（共 {count} 字节）",

  // ---- 发送区 ----
  sendPlaceholder: "要发送的文本 / JSON；连接后 Ctrl+Enter 发送",
  send: "发送",
  prettyJson: "格式化 JSON",
  sendFile: "发送文本文件",
  ctrlEnterTip: "Ctrl+Enter 发送",

  // ---- 最近地址 ----
  recentUrls: "最近地址：",

  // ---- 时间轴里的系统消息 ----
  sysConnecting: "连接 {target} …",
  sysCreateFailed: "创建连接失败：{msg}",
  sysError: "发生错误（详见断线原因）",
  sysDisconnected: "已断开（code={code}{reason}{manual}）",
  /** 任务注册名：关闭标签页前的确认框里展示 */
  taskConnected: "WebSocket 连接",
  sysDisconnectReason: "，原因：{reason}",
  sysManualClose: "（手动关闭）",

  // ---- 提示消息 ----
  urlInvalid: "地址需以 ws:// 或 wss:// 开头",
  sendEmpty: "发送内容为空",
  notJson: "不是合法 JSON，保持原样",
} as const

const en: PageMessages<typeof zh> = {
  urlLabel: "Address",
  connect: "Connect",
  disconnect: "Disconnect",
  stateConnected: "Connected",
  stateConnecting: "Connecting",
  stateDisconnected: "Not connected",

  heartbeat: "Heartbeat",
  heartbeatPayload: "seconds each, payload:",

  timeline: "Message timeline ({count})",
  hexView: "Binary HEX",
  autoScroll: "Auto scroll",
  clear: "Clear",
  dirOut: "↑ Out",
  dirIn: "↓ In",
  dirSys: "· Sys",
  binaryHint: "({size} binary bytes — tick HEX above to view them)",
  emptyTimeline: "Messages sent and received after connecting show up here",
  hexTruncated: "… ({count} bytes total)",

  sendPlaceholder: "Text / JSON to send — press Ctrl+Enter once connected",
  send: "Send",
  prettyJson: "Format JSON",
  sendFile: "Send a text file",
  ctrlEnterTip: "Ctrl+Enter to send",

  recentUrls: "Recent addresses:",

  sysConnecting: "Connecting to {target} …",
  sysCreateFailed: "Failed to create the connection: {msg}",
  sysError: "An error occurred (see the disconnect reason below)",
  sysDisconnected: "Disconnected (code={code}{reason}{manual})",
  /** Task label shown in the close-confirmation dialog */
  taskConnected: "WebSocket connection",
  sysDisconnectReason: ", reason: {reason}",
  sysManualClose: ", closed manually",

  urlInvalid: "The address must start with ws:// or wss://",
  sendEmpty: "There is nothing to send",
  notJson: "Not valid JSON — keeping it as is",
}

export default { zh, en }
