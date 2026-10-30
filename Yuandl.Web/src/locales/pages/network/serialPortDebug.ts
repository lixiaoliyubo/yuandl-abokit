/**
 * serialPortDebug 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 🔴 转义提醒：字面花括号写成 `\\{` `\\}`（源码两个反斜杠），
 *    否则 vue-i18n 会当占位符解析并**静默吞掉**后半段。
 */

import type { PageMessages } from "../../catalog-types/types";

const zh = {
  serialParams: "串口参数",
  portName: "串口号",
  baudRate: "波特率",
  parity: "校验位",
  dataBits: "数据位",
  stopBits: "停止位",
  receive: "接收",
  showRxTime: "显示接收时间",
  pauseDisplay: "暂停显示",
  hexDisplay: "十六进制显示",
  saveData: "保存数据",
  clearData: "清空数据",
  send: "发送",
  hexSend: "十六进制发送",
  clearAfterSend: "发送完自动清空",
  autoSend: "自动发送",
  periodMs: "周期(ms)",
  legacySecondsNote: "旧版此处按「秒」执行（标签写作 ms），已照留其行为。",
  manualSend: "手动发送",
  clearSend: "清除发送",
  selectFile: "选择文件",
  sendFile: "发送文件",
  rxLabel: "接收：",
  txLabel: "发送：",
  clearCounter: "清空计数",
  bridgeUnavailableTitle: "宿主桥接不可用：串口操作需在桌面宿主中运行",
  noPortPlaceholder: "无可用串口",
  rxPlaceholder: "接收区",
  txPlaceholder: "发送区",
  filePathPlaceholder: "待发送文件路径",
  noPortDetected: "本机未检测到串口",
  openPort: "打开串口",
  closePort: "关闭串口",
  bridgeUnavailable: "宿主桥接不可用",
  errEmptySend: "错误提示：发送内容不能为空",
  errPortClosed: "错误提示：端口未打开",
  errBadPeriod: "错误提示：发送周期必须大于 0",
  opened: "已打开 {p0}",
  /** 任务注册名：关闭标签页前的确认框里展示 */
  taskOpen: "串口已打开",
  savedTo: "已保存到 {p0}",
  /** 宿主串口失败码对应的提示（宿主只回 messageKey + 参数） */
  errors: {
    noPort: "请先选择串口",
    openFailed: "打开串口失败：{msg}",
    closeFailed: "关闭串口失败：{msg}",
    emptyMessage: "发送内容不能为空",
    sendFailed: "发送失败：{msg}",
    notOpen: "端口未打开",
    sendFileFailed: "发送文件失败：{msg}",
    saveRxFailed: "保存接收数据失败：{msg}",
  },
};

const en: PageMessages<typeof zh> = {
  serialParams: "Serial parameters",
  portName: "Port",
  baudRate: "Baud rate",
  parity: "Parity",
  dataBits: "Data bits",
  stopBits: "Stop bits",
  receive: "Receive",
  showRxTime: "Show receive time",
  pauseDisplay: "Pause display",
  hexDisplay: "Hex display",
  saveData: "Save data",
  clearData: "Clear data",
  send: "Send",
  hexSend: "Hex send",
  clearAfterSend: "Clear after sending",
  autoSend: "Auto send",
  periodMs: "Period (ms)",
  legacySecondsNote:
    "Earlier versions ran this on seconds (the label says ms); that behavior is kept as-is.",
  manualSend: "Send manually",
  clearSend: "Clear send",
  selectFile: "Select file",
  sendFile: "Send file",
  rxLabel: "Received:",
  txLabel: "Sent:",
  clearCounter: "Reset counters",
  bridgeUnavailableTitle:
    "Host bridge unavailable: serial operations need the desktop host",
  noPortPlaceholder: "No serial port available",
  rxPlaceholder: "Receive area",
  txPlaceholder: "Send area",
  filePathPlaceholder: "Path of the file to send",
  noPortDetected: "No serial port detected on this machine",
  openPort: "Open port",
  closePort: "Close port",
  bridgeUnavailable: "Host bridge unavailable",
  errEmptySend: "Error hint: the content to send cannot be empty",
  errPortClosed: "Error hint: the port is not open",
  errBadPeriod: "Error hint: the send period must be greater than 0",
  opened: "{p0} opened",
  /** Task label shown in the close-confirmation dialog */
  taskOpen: "Serial port open",
  savedTo: "Saved to {p0}",
  /** 宿主串口失败码对应的提示（宿主只回 messageKey + 参数） */
  errors: {
    noPort: "Please select a serial port first",
    openFailed: "Failed to open the serial port: {msg}",
    closeFailed: "Failed to close the serial port: {msg}",
    emptyMessage: "The content to send cannot be empty",
    sendFailed: "Failed to send: {msg}",
    notOpen: "The port is not open",
    sendFileFailed: "Failed to send the file: {msg}",
    saveRxFailed: "Failed to save the received data: {msg}",
  },
};

export default { zh, en };

