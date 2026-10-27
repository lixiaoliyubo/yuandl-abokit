/**
 * httpMessage 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - `notes.*` 是解析过程中的提示，由 `src/utils/httpMessage.ts` 以
 *   `{ key, params }` 形式产出，页面用 `t('pages.httpMessage.notes.' + key)` 取值；
 * - 报文内容（首行、头部值、body）是**数据**，不翻译。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  requestDemo: "请求示例",
  responseDemo: "响应示例",
  paste: "粘贴",
  clear: "清空",
  kindRequest: "请求",
  kindResponse: "响应",
  kindUnknown: "未知",
  headerCount: "{count} 个头部",
  bodyBytes: "body {count} 字节",
  rawMessage: "原始报文",
  rawHint: "支持 CRLF/LF、头部折行、chunked",
  rawPlaceholder: "粘贴 HTTP 原始报文，例如：\nGET /api/users HTTP/1.1\nHost: example.com\nAccept: application/json\n\n（空行之后是 body）",
  startLineRequest: "请求行",
  startLineResponse: "状态行",
  copy: "复制",
  factMethod: "方法",
  factPath: "路径",
  factHost: "Host",
  factStatusCode: "状态码",
  factReason: "原因短语",
  headersTitle: "头部（{count}）",
  filterPlaceholder: "筛选头部",
  copyAll: "复制全部",
  noMatchedHeaders: "没有匹配的头部",
  clickToCopyHeader: "点击复制 {name}",
  body: "Body",
  dechunked: "已解 chunked",
  copyRaw: "复制原始",
  copyPretty: "复制美化",
  curlTitle: "curl 命令",
  curlHint: "已自动剔除 Host / Content-Length / Connection（curl 会自行处理）。\nURL 按报文里的 Host 与路径拼接，如与实际协议不符请手动改成 https。",
  copied: "{label}已复制",
  copyFailed: "复制失败：{msg}",
  pasteFailed: "粘贴失败：{msg}",
  notes: {
    unparsableHeader: "忽略无法解析的头部行：{line}",
    foldedHeaders: "有 {count} 处头部折行已自动拼接",
    chunkedDecoded: "body 为 chunked 编码，已解码还原",
    chunkedIncomplete: "检出 chunked 编码，但分块格式不完整，body 保持原样",
  },
} as const

const en: PageMessages<typeof zh> = {
  requestDemo: "Request sample",
  responseDemo: "Response sample",
  paste: "Paste",
  clear: "Clear",
  kindRequest: "Request",
  kindResponse: "Response",
  kindUnknown: "Unknown",
  headerCount: "{count} headers",
  bodyBytes: "body {count} bytes",
  rawMessage: "Raw message",
  rawHint: "CRLF/LF, folded headers and chunked are supported",
  rawPlaceholder: "Paste the raw HTTP message, e.g.:\nGET /api/users HTTP/1.1\nHost: example.com\nAccept: application/json\n\n(everything after the blank line is the body)",
  startLineRequest: "Request line",
  startLineResponse: "Status line",
  copy: "Copy",
  factMethod: "Method",
  factPath: "Path",
  factHost: "Host",
  factStatusCode: "Status code",
  factReason: "Reason phrase",
  headersTitle: "Headers ({count})",
  filterPlaceholder: "Filter headers",
  copyAll: "Copy all",
  noMatchedHeaders: "No matching headers",
  clickToCopyHeader: "Click to copy {name}",
  body: "Body",
  dechunked: "Decoded from chunked",
  copyRaw: "Copy raw",
  copyPretty: "Copy formatted",
  curlTitle: "curl command",
  curlHint: "Host / Content-Length / Connection are stripped automatically (curl handles them itself).\nThe URL is built from the Host header and the path — change it to https manually if the real protocol differs.",
  copied: "{label} copied",
  copyFailed: "Copy failed: {msg}",
  pasteFailed: "Paste failed: {msg}",
  notes: {
    unparsableHeader: "Ignored an unparsable header line: {line}",
    foldedHeaders: "{count} folded header line(s) were joined automatically",
    chunkedDecoded: "The body was chunked-encoded and has been decoded",
    chunkedIncomplete: "Chunked encoding was detected but the chunk format is incomplete, so the body is kept as is",
  },
}

export default { zh, en }
