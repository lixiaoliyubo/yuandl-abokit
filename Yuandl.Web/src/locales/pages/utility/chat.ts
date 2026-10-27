/**
 * chat 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 界面文案（按钮 / 空状态 / 占位符 / 角色名）在本文件；
 * - 远程库失败的话术（`dbNotConfigured` / `unknownTable` / `*Failed`）也在本文件 ——
 *   本页不用共享层 `describeDataError`（那里面写死了中文）。
 */

import type { PageMessages } from "../../catalog-types/types";

const zh = {
  newSession: "新建会话",
  newSessionName: "新会话 {time}",
  emptySessions: "暂无会话",
  emptyHint: "选择或新建会话后开始对话",
  modelPlaceholder: "模型",
  inputPlaceholder: "输入消息，Enter 发送，Shift + Enter 换行",
  send: "发送",
  stop: "停止",
  copy: "复制",
  roleUser: "我",
  roleAssistant: "AI 助手",
  roleSystem: "系统",
  roleUnknown: "未知",
  copied: "复制成功",
  copyFailed: "复制失败：{msg}",
  sendFailed: "发送消息失败：{msg}",
  stopFailed: "停止失败：{msg}",
  stopped: "已停止生成",
  noticeTitle: "友情提示",
  loadModelsFailed: "获取模型列表失败：{msg}",
  loadSessionsFailed: "加载会话列表失败：{msg}",
  loadMessagesFailed: "加载消息记录失败：{msg}",
  createSessionFailed: "新建会话失败：{msg}",
  saveAiMessageFailed: "保存 AI 回复失败：{msg}",
  dbNotConfigured: "数据库未配置 —— {msg}",
  unknownTable: "数据表未登记 —— {msg}",
  modelsTimeout: "请求超时",
} as const;

const en: PageMessages<typeof zh> = {
  newSession: "New session",
  newSessionName: "New session {time}",
  emptySessions: "No sessions yet",
  emptyHint: "Pick or create a session to start the conversation",
  modelPlaceholder: "Model",
  inputPlaceholder:
    "Type a message — Enter to send, Shift + Enter for a new line",
  send: "Send",
  stop: "Stop",
  copy: "Copy",
  roleUser: "Me",
  roleAssistant: "AI assistant",
  roleSystem: "System",
  roleUnknown: "Unknown",
  copied: "Copied",
  copyFailed: "Copy failed: {msg}",
  sendFailed: "Failed to send the message: {msg}",
  stopFailed: "Failed to stop: {msg}",
  stopped: "Generation stopped",
  noticeTitle: "Heads up",
  loadModelsFailed: "Failed to load the model list: {msg}",
  loadSessionsFailed: "Failed to load the session list: {msg}",
  loadMessagesFailed: "Failed to load the messages: {msg}",
  createSessionFailed: "Failed to create the session: {msg}",
  saveAiMessageFailed: "Failed to save the AI reply: {msg}",
  dbNotConfigured: "Database is not configured — {msg}",
  unknownTable: "Data table is not registered — {msg}",
  modelsTimeout: "The request timed out",
};

export default { zh, en };

