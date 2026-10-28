/**
 * urlParser 页的词条（中文 / English 成对）。
 *
 * 🔴 与其它页面一样：两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 * 🔴 **协议说明 / 解析提示 / 示例名称**：`utils/urlParser.ts` 里存**词条 key**
 *    （`SCHEME_HINT_KEYS` / `notes[].key` / `demo.labelKey`），页面用 `t()` 翻译。
 *    示例的 **URL 本身是数据**（工具要处理的内容），保持原样不翻译。
 *
 * 🔴 **文件对话框 filter 的竖线**：`|` 是 vue-i18n 的复数分隔符，
 *    所以 filter 拆成不含 `|` 的四条词条，由页面用 `join('|')` 拼回去
 *    （见 `UrlParserView.vue` 的 `pickFilter`）。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  // ---- 输入区 ----
  rawUrl: "原始 URL",
  paste: "粘贴",
  openFile: "打开文件",
  clear: "清空",
  inputPlaceholder: "粘贴任意形态的 URL：带中文、缺协议、含账号密码都可以",
  demo: "示例",

  // ---- 结构面板 ----
  structure: "结构",
  relativePath: "相对路径",
  scheme: "协议",
  account: "账号",
  host: "主机",
  port: "端口",
  path: "路径",
  hash: "锚点",
  usernamePlaceholder: "用户名（可空）",
  passwordPlaceholder: "密码（可空）",
  hashPlaceholder: "（# 之后的部分）",
  defaultPortPlaceholder: "默认 {port}",
  portOptional: "可空",
  defaultPortTag: "默认端口，可省略",

  // ---- 查询参数面板 ----
  queryTitle: "查询参数（{enabled} / {total} 启用）",
  add: "添加",
  sortByName: "按名排序",
  enableAll: "全启用",
  disableAll: "全禁用",
  distinctKeys: "{count} 个不同键",
  duplicateKeys: "重复键：{keys}",
  encode: "编码",
  bareEmptyValue: "空值输出裸键",
  noQueryParams: "没有查询参数",
  keyPlaceholder: "键",
  valuePlaceholder: "值",
  copyValue: "复制值",
  remove: "删除",
  queryLabel: "query 串",
  emptyParen: "（空）",

  // ---- 重拼结果 ----
  rebuildTitle: "重拼结果",
  encodePath: "编码路径",
  copyUrl: "复制 URL",
  noContent: "（无内容）",
  unencodedCompare: "未编码对比",

  // ---- 说明（拆成片段，模板里保留 <strong> / <code> 标记）----
  hintIntro: "解析用宽松正则（缺协议自动补 http、中文原样展示），结构由原生",
  hintIntroAfter: "复核。",
  hintQueryBefore: "query 按",
  hintQueryStrong: "有序键值对",
  hintQueryAfter: "保存，重复键（如",
  hintQueryEnd: "）不会被合并 —— 它们在服务端是两条独立记录。",
  hintToggle: "取消勾选某行的「启用」可以临时去掉参数试效果，不用删。",

  // ---- 协议说明（utils/urlParser.ts 的 SCHEME_HINT_KEYS 指向这里）----
  schemeHints: {
    http: "明文 HTTP，默认端口 80",
    https: "TLS 加密 HTTP，默认端口 443",
    ws: "WebSocket 明文，默认端口 80",
    wss: "WebSocket over TLS，默认端口 443",
    ftp: "文件传输，默认端口 21",
    file: "本地文件路径",
    mailto: "邮件地址（无主机段）",
    tel: "电话号码（无主机段）",
    git: "Git 只读协议，默认端口 9418",
    ssh: "SSH，默认端口 22",
    mongodb: "MongoDB，默认端口 27017",
    redis: "Redis，默认端口 6379",
    mysql: "MySQL，默认端口 3306",
    postgres: "PostgreSQL，默认端口 5432",
    jdbc: "JDBC 连接串",
    data: "内联数据（data URL）",
    blob: "Blob 引用",
  },

  // ---- 解析提示（utils/urlParser.ts 返回词条 key，由页面翻译）----
  notes: {
    leadingSlash: "以 // 开头，已按当前协议（http）处理",
    missingScheme: "缺少协议，已按 http 补全",
    noHost: "未识别出主机名",
    hostFromNative: "主机名由原生 URL 解析补全",
    nativeParseFailed: "该 URL 无法被浏览器原生解析，可能是拼写不完整（缺斜杠 / 非法字符）",
    pathNeedsEncoding: "路径含中文或空格，实际请求前需编码",
    defaultPort: "端口 {port} 是该协议的默认端口，可以省略",
  },

  // ---- 示例名称（utils/urlParser.ts 的 DEMO_URLS 指向这里）----
  demos: {
    withQueryAndHash: "带 query 与锚点",
    withChineseParam: "含中文参数",
    duplicateKeys: "重复键（数组语义）",
    withCredentials: "带账号密码",
    missingScheme: "缺协议（常见粘贴形态）",
    webSocket: "WebSocket",
  },

  // ---- 提示消息 ----
  contentLabel: "内容",
  copied: "{label}已复制",
  copyFailed: "复制失败：{msg}",
  demoLoaded: "已载入示例",
  clipboardEmpty: "剪贴板里没有文本",
  readClipboardFailed: "读取剪贴板失败：{msg}",
  pickTitle: "选择含 URL 的文件",
  loadedFromFile: "已载入文件中的第一条 URL",
  fileEmpty: "文件里没有可用内容",
  openFailed: "打开文件失败：{msg}",

  // ---- 原生「打开文件」对话框 ----
  /** filter 的每一段都是「描述|通配符」，拆开存，页面用 `|` 拼接 */
  pickFilterText: "文本文件 (*.txt;*.log;*.json;*.csv;*.md)",
  pickFilterTextPattern: "*.txt;*.log;*.json;*.csv;*.md",
  pickFilterAll: "所有文件 (*.*)",
  pickFilterAllPattern: "*.*",

  // ---- 拖放提示 ----
  dropHint: "松开载入文件中的 URL",
} as const

const en: PageMessages<typeof zh> = {
  rawUrl: "Raw URL",
  paste: "Paste",
  openFile: "Open file",
  clear: "Clear",
  inputPlaceholder: "Paste a URL in any shape — with CJK characters, without a scheme, or with credentials",
  demo: "Samples",

  structure: "Structure",
  relativePath: "Relative path",
  scheme: "Scheme",
  account: "Credentials",
  host: "Host",
  port: "Port",
  path: "Path",
  hash: "Hash",
  usernamePlaceholder: "Username (optional)",
  passwordPlaceholder: "Password (optional)",
  hashPlaceholder: "(the part after #)",
  defaultPortPlaceholder: "Default {port}",
  portOptional: "Optional",
  defaultPortTag: "Default port — can be omitted",

  queryTitle: "Query parameters ({enabled} / {total} enabled)",
  add: "Add",
  sortByName: "Sort by name",
  enableAll: "Enable all",
  disableAll: "Disable all",
  distinctKeys: "{count} distinct keys",
  duplicateKeys: "Duplicate keys: {keys}",
  encode: "Encode",
  bareEmptyValue: "Output bare keys for empty values",
  noQueryParams: "No query parameters",
  keyPlaceholder: "Key",
  valuePlaceholder: "Value",
  copyValue: "Copy value",
  remove: "Remove",
  queryLabel: "query string",
  emptyParen: "(empty)",

  rebuildTitle: "Rebuilt URL",
  encodePath: "Encode path",
  copyUrl: "Copy URL",
  noContent: "(no content)",
  unencodedCompare: "Unencoded comparison",

  hintIntro: "Parsing uses a lenient regex (a missing scheme is filled in as http, CJK characters are kept as-is), and the structure is cross-checked by the native",
  hintIntroAfter: ".",
  hintQueryBefore: "The query is kept as",
  hintQueryStrong: "ordered key/value pairs",
  hintQueryAfter: "; duplicate keys (such as",
  hintQueryEnd: ") are not merged — they are two independent records on the server.",
  hintToggle: "Untick \"enabled\" on a row to drop that parameter temporarily without deleting it.",

  schemeHints: {
    http: "Plaintext HTTP, default port 80",
    https: "TLS-encrypted HTTP, default port 443",
    ws: "Plaintext WebSocket, default port 80",
    wss: "WebSocket over TLS, default port 443",
    ftp: "File transfer, default port 21",
    file: "Local file path",
    mailto: "Email address (no host part)",
    tel: "Telephone number (no host part)",
    git: "Git read-only protocol, default port 9418",
    ssh: "SSH, default port 22",
    mongodb: "MongoDB, default port 27017",
    redis: "Redis, default port 6379",
    mysql: "MySQL, default port 3306",
    postgres: "PostgreSQL, default port 5432",
    jdbc: "JDBC connection string",
    data: "Inline data (data URL)",
    blob: "Blob reference",
  },

  notes: {
    leadingSlash: "Starts with // — handled as the current scheme (http)",
    missingScheme: "No scheme given — http has been filled in",
    noHost: "No host name could be identified",
    hostFromNative: "The host name was completed by the native URL parser",
    nativeParseFailed: "The browser could not parse this URL natively — it may be incomplete (missing slash / illegal characters)",
    pathNeedsEncoding: "The path contains CJK characters or spaces — it must be encoded before the request",
    defaultPort: "Port {port} is the default port for this scheme and can be omitted",
  },

  demos: {
    withQueryAndHash: "With query and hash",
    withChineseParam: "With a CJK parameter",
    duplicateKeys: "Duplicate keys (array semantics)",
    withCredentials: "With credentials",
    missingScheme: "No scheme (a common paste shape)",
    webSocket: "WebSocket",
  },

  contentLabel: "Content",
  copied: "{label} copied",
  copyFailed: "Copy failed: {msg}",
  demoLoaded: "Sample loaded",
  clipboardEmpty: "The clipboard holds no text",
  readClipboardFailed: "Failed to read the clipboard: {msg}",
  pickTitle: "Pick a file containing URLs",
  loadedFromFile: "Loaded the first URL from the file",
  fileEmpty: "The file contains no usable content",
  openFailed: "Failed to open the file: {msg}",

  pickFilterText: "Text files (*.txt;*.log;*.json;*.csv;*.md)",
  pickFilterTextPattern: "*.txt;*.log;*.json;*.csv;*.md",
  pickFilterAll: "All files (*.*)",
  pickFilterAllPattern: "*.*",

  dropHint: "Release to load a URL from the file",
}

export default { zh, en }
