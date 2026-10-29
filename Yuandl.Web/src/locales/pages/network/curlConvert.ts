/**
 * cURL ↔ 多语言代码互转页（CurlConvertView）词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 生成出来的代码本身是**数据**，不进词条（否则切语言会把用户正在抄的代码翻成另一种语言）；
 * - 解析告警复用 `pages.apiClientCurl.warn.*`（与 `utils/curlParser.ts` 的稳定码一一对应），
 *   这里不重复写一套；
 * - HTTP 方法名、请求头名、语言名都是专有名词，不翻译。
 */

import type { PageMessages } from "../../catalog-types/types";

const zh = {
  title: "cURL ↔ 代码互转",
  subtitle: "粘贴 cURL 生成 JS / Python / C# / Go / Java / PHP 调用代码，请求参数可先改再生成",
  inputTitle: "cURL 命令",
  inputPlaceholder: "curl 'https://api.example.com/users' -H 'accept: application/json'",
  paste: "粘贴",
  sample: "填入示例",
  clear: "清空",
  parseEmpty: "粘贴命令后这里会实时解析，右侧同步生成代码",
  parseError: "命令解析失败",
  requestTitle: "请求预览",
  requestHint: "生成前可直接改，右侧代码跟着变",
  labelMethod: "方法",
  labelUrl: "URL",
  labelHeaders: "请求头",
  labelBody: "请求体",
  addHeader: "加一行",
  colKey: "名称",
  colValue: "值",
  colAction: "操作",
  noHeaders: "无请求头",
  noBody: "无请求体",
  bodyKindRaw: "文本",
  bodyKindUrlencoded: "表单（urlencoded）",
  bodyKindFormdata: "表单（multipart）",
  bodyKindBinary: "二进制文件",
  keyPlaceholder: "名称",
  valuePlaceholder: "值",
  removeRow: "删除",
  outputTitle: "生成代码",
  copy: "复制",
  copyOk: "已复制代码",
  copyFailed: "复制失败：{msg}",
  warnTitle: "解析提示",
  fragment: "片段",
  authNote: "已含 Basic 认证：{user}",
  optionNote: "引擎选项：{text}",
  optFollow: "跟随重定向",
  optInsecure: "跳过证书校验",
  optTimeout: "超时 {ms} ms",
  optProxy: "代理 {url}",
  fileNote: "文件字段需自行替换成本地路径",
  langFetch: "JS · fetch",
  langAxios: "JS · axios",
  langPython: "Python",
  langCsharp: "C#",
  langGo: "Go",
  langJava: "Java",
  langPhp: "PHP",
}

const en: PageMessages<typeof zh> = {
  title: "cURL ↔ Code",
  subtitle:
    "Paste a cURL command to generate JS / Python / C# / Go / Java / PHP code; tweak the request first if needed",
  inputTitle: "cURL command",
  inputPlaceholder: "curl 'https://api.example.com/users' -H 'accept: application/json'",
  paste: "Paste",
  sample: "Fill sample",
  clear: "Clear",
  parseEmpty: "Paste a command — it parses live and the code is generated on the right",
  parseError: "Failed to parse the command",
  requestTitle: "Request preview",
  requestHint: "Edit before generating — the code follows",
  labelMethod: "Method",
  labelUrl: "URL",
  labelHeaders: "Headers",
  labelBody: "Body",
  addHeader: "Add row",
  colKey: "Name",
  colValue: "Value",
  colAction: "Actions",
  noHeaders: "No headers",
  noBody: "No body",
  bodyKindRaw: "Raw",
  bodyKindUrlencoded: "Form (urlencoded)",
  bodyKindFormdata: "Form (multipart)",
  bodyKindBinary: "Binary file",
  keyPlaceholder: "Name",
  valuePlaceholder: "Value",
  removeRow: "Delete",
  outputTitle: "Generated code",
  copy: "Copy",
  copyOk: "Code copied",
  copyFailed: "Copy failed: {msg}",
  warnTitle: "Parser notes",
  fragment: "fragment",
  authNote: "Basic auth included: {user}",
  optionNote: "Engine options: {text}",
  optFollow: "follow redirects",
  optInsecure: "skip TLS verification",
  optTimeout: "timeout {ms} ms",
  optProxy: "proxy {url}",
  fileNote: "Replace the file field with a real local path",
  langFetch: "JS · fetch",
  langAxios: "JS · axios",
  langPython: "Python",
  langCsharp: "C#",
  langGo: "Go",
  langJava: "Java",
  langPhp: "PHP",
}

export default { zh, en }
