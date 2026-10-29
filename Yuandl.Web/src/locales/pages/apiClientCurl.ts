/**
 * apiClient 页「导入 cURL」对话框（ApiCurlImportDialog）的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - `warn.*` 与 `err.*` 的键名与 `utils/curlParser.ts` 的**稳定码一一对应**
 *   （`CurlWarningCode` / `CurlErrorCode`）—— 解析器不产出文案，只出码，这里负责翻译；
 * - HTTP 方法名、请求头名、`Content-Type` 值都是协议名，不翻译；
 * - cURL 片段以 `{detail}` 插值进提示，属数据，保持原样。
 */

import type { PageMessages } from '../catalog-types/types'

const zh = {
  title: "导入 cURL",
  subtitle: "把浏览器「Copy as cURL」或终端里的命令粘进来，自动拆成方法 / URL / 请求头 / 请求体",
  placeholder: "curl 'https://api.example.com/users?page=1' -H 'accept: application/json'",
  paste: "从剪贴板粘贴",
  sample: "填入示例",
  clear: "清空",
  target: "导入到",
  targetOverlay: "覆盖当前请求",
  targetOverlayHint: "保留请求名与所属分组，只替换方法 / URL / 请求头 / 请求体",
  targetNew: "新建为请求",
  targetNewHint: "挂到当前选中的分组下，请求名取 URL 末段",
  preview: "解析结果",
  previewEmpty: "粘贴命令后这里会显示解析结果",
  labelMethod: "方法",
  labelUrl: "URL",
  labelBody: "请求体",
  labelHeaders: "请求头",
  labelOptions: "选项",
  headerCount: "{count} 个",
  noHeaders: "无",
  noBody: "无",
  authBasic: "Basic 认证：{user}",
  optFollow: "跟随重定向（最多 {count} 次）",
  optInsecure: "跳过证书校验",
  optProxy: "代理 {url}",
  optTimeout: "超时 {ms} ms",
  warnTitle: "以下内容没能带进来",
  btnCancel: "取消",
  btnImport: "导入",
  msgImported: "已导入到当前请求（尚未保存）",
  msgImportedNew: "已按 cURL 新建请求「{name}」",
  errClipboard: "读不到剪贴板：{msg}",
  errNoTarget: "当前没有可挂载的分组，请先在左侧选中一个分组",
  defaultRequestName: "cURL 导入",
  warn: {
    unknownFlag: "不支持的选项 {detail}，已忽略",
    headerNoColon: "请求头 {detail} 没有冒号（删除头的写法），本页无法表达，已忽略",
    extraArgument: "多余的参数 {detail}，已忽略",
    cookieFile: "Cookie 来自文件 {detail}，需手动填写",
    authDigest: "认证方式 {detail} 不在本页支持范围内，已忽略（仅支持 Basic）",
    formStdin: "表单字段 {detail} 取自标准输入，无法还原",
    dataFromFile: "请求体来自文件 {detail}，已按原文带入",
    outputIgnored: "输出重定向 {detail} 与「发送请求」无关，已忽略",
    connectTimeoutIgnored: "建连超时 {detail} 与总超时不同语义，已忽略",
    uploadApproximated: "上传文件 {detail} 已近似为「二进制体 + PUT」",
  },
  err: {
    empty: "请先粘贴一段 cURL 命令",
    noUrl: "没找到 URL —— 命令里缺少地址，或引号没闭合把地址吞掉了",
    unterminatedQuote: "引号没有闭合，请检查命令是否被换行截断",
  },
  body: {
    none: "无",
    raw: "原始文本",
    urlencoded: "x-www-form-urlencoded",
    formdata: "form-data",
    binary: "二进制文件",
  },
}

const en: PageMessages<typeof zh> = {
  title: "Import cURL",
  subtitle:
    "Paste a “Copy as cURL” snippet or a terminal command — it is split into method / URL / headers / body",
  placeholder: "curl 'https://api.example.com/users?page=1' -H 'accept: application/json'",
  paste: "Paste from clipboard",
  sample: "Insert sample",
  clear: "Clear",
  target: "Import into",
  targetOverlay: "Overwrite current request",
  targetOverlayHint: "Keeps the name and group; only method / URL / headers / body are replaced",
  targetNew: "Create a new request",
  targetNewHint: "Added under the selected group; the request name comes from the URL tail",
  preview: "Result",
  previewEmpty: "The parsed result shows up here once you paste a command",
  labelMethod: "Method",
  labelUrl: "URL",
  labelBody: "Body",
  labelHeaders: "Headers",
  labelOptions: "Options",
  headerCount: "{count}",
  noHeaders: "None",
  noBody: "None",
  authBasic: "Basic auth: {user}",
  optFollow: "Follow redirects (up to {count})",
  optInsecure: "Skip certificate validation",
  optProxy: "Proxy {url}",
  optTimeout: "Timeout {ms} ms",
  warnTitle: "The following could not be carried over",
  btnCancel: "Cancel",
  btnImport: "Import",
  msgImported: "Imported into the current request (not saved yet)",
  msgImportedNew: "Created request “{name}” from the cURL command",
  errClipboard: "Could not read the clipboard: {msg}",
  errNoTarget: "No group is available — select a group in the tree first",
  defaultRequestName: "cURL import",
  warn: {
    unknownFlag: "Unsupported option {detail}, ignored",
    headerNoColon: "Header {detail} has no colon (header-removal syntax); this page cannot express it, ignored",
    extraArgument: "Extra argument {detail}, ignored",
    cookieFile: "Cookies come from a file {detail} and must be filled in manually",
    authDigest: "Auth scheme {detail} is not supported here, ignored (Basic only)",
    formStdin: "Form field {detail} reads from stdin and cannot be restored",
    dataFromFile: "The body comes from file {detail}; carried over as literal text",
    outputIgnored: "Output redirection {detail} is unrelated to sending, ignored",
    connectTimeoutIgnored: "Connect timeout {detail} has different semantics from the total timeout, ignored",
    uploadApproximated: "Upload {detail} was approximated as “binary body + PUT”",
  },
  err: {
    empty: "Paste a cURL command first",
    noUrl: "No URL found — the command has no address, or an unclosed quote swallowed it",
    unterminatedQuote: "Unclosed quote — check whether the command was cut off by a line break",
  },
  body: {
    none: "None",
    raw: "Raw text",
    urlencoded: "x-www-form-urlencoded",
    formdata: "form-data",
    binary: "Binary file",
  },
}

export default { zh, en }
