/**
 * mockServer 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  port: "端口",
  start: "启动",
  stop: "停止",
  runningTag: "运行中 · http://127.0.0.1:{port}",
  notRunning: "未运行",
  copyBaseUrl: "复制 BaseURL",
  addRule: "新增规则",
  importJson: "导入 JSON",
  exportJson: "导出 JSON",
  tip: "只绑定 127.0.0.1 回环，外部机器访问不到；路径前缀匹配、最长优先，未命中回 404；修改规则后需重启生效",
  colMethod: "方法",
  colPath: "路径（前缀匹配）",
  colStatus: "状态码",
  colDelay: "延迟(ms)",
  colBody: "响应体",
  colHeaders: "响应头（Key: Value 每行）",
  /** 示例里的 JSON 花括号是**字面量** —— 必须转义，否则 vue-i18n 当成占位符解析直接报错 */
  emptyDescription: "新增规则开始 Mock，如 GET /api/user → 200 \\{\"id\":1\\}",
  logHeader: "访问日志（2s 轮询，最近 200 条）",
  logEmpty: "暂无请求；curl http://127.0.0.1:{port}/your-path 试一下",
  needRule: "先添加至少一条规则",
  started: "Mock Server 已启动：http://127.0.0.1:{port}/（{count} 条规则）",
  startFailed: "启动失败：{msg}",
  stopped: "已停止",
  stopFailed: "停止失败：{msg}",
  /** 任务注册名：关闭标签页前的确认框里展示 */
  taskRunning: "Mock 服务监听",
  baseUrlCopied: "已复制 BaseURL",
  copyFailed: "复制失败",
  imported: "已导入 {count} 条规则",
  importFailed: "导入失败：{msg}",
  importBadFormat: "格式需为数组",
} as const

const en: PageMessages<typeof zh> = {
  port: "Port",
  start: "Start",
  stop: "Stop",
  runningTag: "Running · http://127.0.0.1:{port}",
  notRunning: "Not running",
  copyBaseUrl: "Copy BaseURL",
  addRule: "Add rule",
  importJson: "Import JSON",
  exportJson: "Export JSON",
  tip: "Binds to the 127.0.0.1 loopback only, so other machines cannot reach it; paths match by prefix, longest first, and unmatched requests get a 404; rule changes take effect after a restart",
  colMethod: "Method",
  colPath: "Path (prefix match)",
  colStatus: "Status code",
  colDelay: "Delay(ms)",
  colBody: "Response body",
  colHeaders: "Response headers (Key: Value per line)",
  emptyDescription: "Add a rule to start mocking, e.g. GET /api/user → 200 \\{\"id\":1\\}",
  logHeader: "Access log (polled every 2s, last 200 entries)",
  logEmpty: "No requests yet; try curl http://127.0.0.1:{port}/your-path",
  needRule: "Add at least one rule first",
  started: "Mock Server started: http://127.0.0.1:{port}/ ({count} rules)",
  startFailed: "Failed to start: {msg}",
  stopped: "Stopped",
  stopFailed: "Failed to stop: {msg}",
  /** Task label shown in the close-confirmation dialog */
  taskRunning: "Mock server listener",
  baseUrlCopied: "BaseURL copied",
  copyFailed: "Copy failed",
  imported: "Imported {count} rules",
  importFailed: "Import failed: {msg}",
  importBadFormat: "The format must be an array",
}

export default { zh, en }
