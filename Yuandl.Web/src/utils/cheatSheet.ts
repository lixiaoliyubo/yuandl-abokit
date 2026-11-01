/**
 * 速查数据：HTTP 状态码 / 常见 User-Agent / Content-Type
 * 纯数据 + 纯函数，无副作用。放在 utils 而不是写死在视图里，
 * 是为了让「MIME 查询」页将来也能复用 CONTENT_TYPES（避免第三份表）。
 *
 * 数据来源与取舍：
 *   · 状态码：RFC 9110 + 常用扩展（418/422/429/451…），只收录**实际会遇到**的，
 *     不追求"全集"—— 一本 200 条的表没人会读；
 *   · UA：取自各浏览器/爬虫**真实上报过的**主版本串，用于日志排查与 UA 伪装；
 *   · Content-Type：与 `mimeType.ts` 的扩展名表**方向相反**（这边是"类型 → 用途/示例"），
 *     两边刻意不合并：那边要穷举扩展名，这边只列写接口时最常手写的十几种。
 *
 * 🔴 **中英双语字段**：每条数据都带 `xxx`（中文）与 `xxxEn`（英文）两份文案，
 *    视图按当前语言（`locale.value`）二选一渲染 —— 与 `ColorView` 的
 *    `colorTitle` / `name` 同一套路。语言中立的部分（码值 / 短语 / UA 串 /
 *    MIME 值）只有一份，不重复。
 */

/** HTTP 状态码条目 */
export interface StatusCodeEntry {
  /** 三位状态码数值，如 `404` */
  code: number
  /** 标准短语，如 `Not Found` */
  phrase: string
  /** 中文含义 */
  meaning: string
  /** 英文含义 */
  meaningEn: string
  /** 典型触发场景 / 排查要点 */
  note: string
  /** 英文说明 */
  noteEn: string
}

/** 状态码分组 */
export interface StatusCodeGroup {
  /** 分组中文标题，如 `4xx 客户端错误`（含一句括号说明） */
  title: string
  /** 英文标题 */
  titleEn: string
  /** 分组主色（对应 Element Plus 的语义色名） */
  tone: 'success' | 'info' | 'warning' | 'danger' | 'primary'
  /** 该分组下的状态码条目，按码值升序 */
  items: StatusCodeEntry[]
}

export const STATUS_CODE_GROUPS: readonly StatusCodeGroup[] = [
  {
    title: '1xx 信息（请求已收到，继续处理）',
    titleEn: '1xx Info (request received, continue)',
    tone: 'info',
    items: [
      { code: 100, phrase: 'Continue', meaning: '继续', meaningEn: 'Continue', note: '已收到请求头，等待客户端发 body（大文件上传 / Expect: 100-continue）', noteEn: 'Request headers received, awaiting body (large uploads / Expect: 100-continue)' },
      { code: 101, phrase: 'Switching Protocols', meaning: '切换协议', meaningEn: 'Switching Protocols', note: 'WebSocket 握手成功的标准响应', noteEn: 'Standard success response of the WebSocket handshake' },
      { code: 103, phrase: 'Early Hints', meaning: '早期提示', meaningEn: 'Early Hints', note: '在最终响应前先推 Link 头做预加载', noteEn: 'Pushes Link headers for preloading before the final response' },
    ],
  },
  {
    title: '2xx 成功',
    titleEn: '2xx Success',
    tone: 'success',
    items: [
      { code: 200, phrase: 'OK', meaning: '成功', meaningEn: 'Success', note: '最常见的成功响应', noteEn: 'The most common success response' },
      { code: 201, phrase: 'Created', meaning: '已创建', meaningEn: 'Created', note: 'POST 新建资源成功，通常配合 Location 头返回新地址', noteEn: 'POST created a resource; usually returns the new address via Location header' },
      { code: 202, phrase: 'Accepted', meaning: '已接受', meaningEn: 'Accepted', note: '异步任务受理，结果需另行查询', noteEn: 'Async task accepted; poll for the result' },
      { code: 204, phrase: 'No Content', meaning: '无内容', meaningEn: 'No Content', note: 'DELETE / PUT 成功但无响应体，**不能**带 body', noteEn: 'DELETE / PUT succeeded with no body — a body is **not allowed**' },
      { code: 206, phrase: 'Partial Content', meaning: '部分内容', meaningEn: 'Partial Content', note: '断点续传 / 视频拖动进度时的 Range 响应', noteEn: 'Range response for resume / video seeking' },
    ],
  },
  {
    title: '3xx 重定向',
    titleEn: '3xx Redirection',
    tone: 'primary',
    items: [
      { code: 301, phrase: 'Moved Permanently', meaning: '永久重定向', meaningEn: 'Moved Permanently', note: '浏览器会缓存；换域名/换成 https 常用', noteEn: 'Browsers cache it; common when switching domain / to https' },
      { code: 302, phrase: 'Found', meaning: '临时重定向', meaningEn: 'Temporary Redirect', note: '登录跳转常用；对 POST 会被改写成 GET', noteEn: 'Common for login redirects; POST gets rewritten to GET' },
      { code: 304, phrase: 'Not Modified', meaning: '未修改', meaningEn: 'Not Modified', note: '协商缓存命中，响应无 body —— 看到"空响应"先怀疑它', noteEn: 'Conditional cache hit, no body — suspect this when you see an "empty response"' },
      { code: 307, phrase: 'Temporary Redirect', meaning: '临时重定向（保持方法）', meaningEn: 'Temporary Redirect (keeps method)', note: '与 302 的区别：**不会**把 POST 改成 GET', noteEn: 'Unlike 302: does **not** rewrite POST to GET' },
      { code: 308, phrase: 'Permanent Redirect', meaning: '永久重定向（保持方法）', meaningEn: 'Permanent Redirect (keeps method)', note: '301 的方法保持版', noteEn: '301 with method preserved' },
    ],
  },
  {
    title: '4xx 客户端错误',
    titleEn: '4xx Client Error',
    tone: 'warning',
    items: [
      { code: 400, phrase: 'Bad Request', meaning: '请求有误', meaningEn: 'Bad Request', note: '参数格式不对 / JSON 解析失败 —— 先看请求体', noteEn: 'Malformed params / JSON parse failed — inspect the request body first' },
      { code: 401, phrase: 'Unauthorized', meaning: '未认证', meaningEn: 'Unauthorized', note: '**没登录或 token 失效**；和 403 的区别：401 是"你是谁不知道"', noteEn: '**Not logged in or token expired**; vs 403: 401 means "who are you?"' },
      { code: 403, phrase: 'Forbidden', meaning: '无权限', meaningEn: 'Forbidden', note: '身份已知但**不许访问**（角色不足 / IP 白名单 / 防盗链）', noteEn: 'Known identity but **access denied** (insufficient role / IP allowlist / hotlink protection)' },
      { code: 404, phrase: 'Not Found', meaning: '资源不存在', meaningEn: 'Not Found', note: '路径错 / 路由未注册 / 反向代理转发规则漏了', noteEn: 'Wrong path / route not registered / reverse-proxy rule missing' },
      { code: 405, phrase: 'Method Not Allowed', meaning: '方法不允许', meaningEn: 'Method Not Allowed', note: '用了 GET 打只支持 POST 的接口，响应头 Allow 会列出可用方法', noteEn: 'GET on a POST-only endpoint; the Allow header lists valid methods' },
      { code: 406, phrase: 'Not Acceptable', meaning: '不接受', meaningEn: 'Not Acceptable', note: 'Accept 头要求的格式服务端给不了', noteEn: 'Server cannot produce the format requested by the Accept header' },
      { code: 408, phrase: 'Request Timeout', meaning: '请求超时', meaningEn: 'Request Timeout', note: '客户端迟迟没发完请求，服务端主动断开', noteEn: 'Client took too long to send; server gave up' },
      { code: 409, phrase: 'Conflict', meaning: '冲突', meaningEn: 'Conflict', note: '并发写入 / 唯一键重复 / 乐观锁版本号不匹配', noteEn: 'Concurrent writes / duplicate unique key / optimistic-lock version mismatch' },
      { code: 410, phrase: 'Gone', meaning: '已永久删除', meaningEn: 'Permanently deleted', note: '比 404 更明确：资源曾经存在，现已移除', noteEn: 'Sharper than 404: the resource existed and was removed' },
      { code: 412, phrase: 'Precondition Failed', meaning: '前置条件失败', meaningEn: 'Precondition Failed', note: 'If-Match / If-Unmodified-Since 不满足', noteEn: 'If-Match / If-Unmodified-Since not met' },
      { code: 413, phrase: 'Content Too Large', meaning: '请求体过大', meaningEn: 'Payload Too Large', note: '上传超过 nginx client_max_body_size 是常见原因', noteEn: 'Often caused by exceeding nginx client_max_body_size' },
      { code: 415, phrase: 'Unsupported Media Type', meaning: '媒体类型不支持', meaningEn: 'Unsupported Media Type', note: 'Content-Type 写错（常见：JSON 写成 text/plain）', noteEn: 'Wrong Content-Type (common: JSON sent as text/plain)' },
      { code: 418, phrase: "I'm a teapot", meaning: '我是茶壶', meaningEn: "I'm a teapot", note: '愚人节彩蛋（RFC 2324），部分接口拿它当"业务拒绝"用', noteEn: 'April Fools (RFC 2324); some APIs use it as a "business rejection" joke' },
      { code: 422, phrase: 'Unprocessable Content', meaning: '语义校验失败', meaningEn: 'Semantic validation failed', note: '格式对但内容不合法（如密码强度不足），后端校验常用它', noteEn: 'Syntax OK but content invalid (e.g. weak password); common in backend validation' },
      { code: 429, phrase: 'Too Many Requests', meaning: '请求过多', meaningEn: 'Too Many Requests', note: '限流触发；看 Retry-After 头决定等多久', noteEn: 'Rate limited; check the Retry-After header' },
      { code: 451, phrase: 'Unavailable For Legal Reasons', meaning: '因法律原因不可用', meaningEn: 'Unavailable for legal reasons', note: '地区合规封禁', noteEn: 'Regional compliance block' },
    ],
  },
  {
    title: '5xx 服务端错误',
    titleEn: '5xx Server Error',
    tone: 'danger',
    items: [
      { code: 500, phrase: 'Internal Server Error', meaning: '服务器内部错误', meaningEn: 'Internal Server Error', note: '未捕获异常 —— 看服务端日志，别在前端找原因', noteEn: 'Uncaught exception — check server logs, not the frontend' },
      { code: 501, phrase: 'Not Implemented', meaning: '未实现', meaningEn: 'Not Implemented', note: '服务端不认识这个请求方法', noteEn: 'Server does not recognize this method' },
      { code: 502, phrase: 'Bad Gateway', meaning: '网关错误', meaningEn: 'Bad Gateway', note: '反向代理连不上上游（后端没起 / 端口错 / 容器挂了）', noteEn: 'Reverse proxy cannot reach upstream (backend down / wrong port / dead container)' },
      { code: 503, phrase: 'Service Unavailable', meaning: '服务不可用', meaningEn: 'Service Unavailable', note: '过载或维护中；配合 Retry-After', noteEn: 'Overloaded or under maintenance; pair with Retry-After' },
      { code: 504, phrase: 'Gateway Timeout', meaning: '网关超时', meaningEn: 'Gateway Timeout', note: '上游太久没响应（慢查询 / 死锁 / 代理超时设置过短）', noteEn: 'Upstream too slow (slow query / deadlock / proxy timeout set too low)' },
      { code: 507, phrase: 'Insufficient Storage', meaning: '存储不足', meaningEn: 'Insufficient Storage', note: '磁盘写满，常见于日志没轮转', noteEn: 'Disk full — often unrotated logs' },
    ],
  },
]

/** User-Agent 条目 */
export interface UserAgentEntry {
  /** 中文标签，如 `微信内置浏览器`；列表项的展示名 */
  label: string
  /** 英文标签（只有自造名如「微信内置浏览器」才需要） */
  labelEn: string
  /** 完整 UA 字符串，可直接复制到请求头 `User-Agent` */
  ua: string
  /** 中文说明：识别要点 / 适用场景 */
  note: string
  /** 英文说明 */
  noteEn: string
}

export const USER_AGENTS: readonly UserAgentEntry[] = [
  {
    label: 'Edge · Windows',
    labelEn: 'Edge · Windows',
    ua: 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36 Edg/131.0.0.0',
    note: 'Chromium 内核，尾巴上的 Edg/ 是关键标识',
    noteEn: 'Chromium-based; the trailing Edg/ token is the key marker',
  },
  {
    label: 'Chrome · Windows',
    labelEn: 'Chrome · Windows',
    ua: 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36',
    note: '注意：不含 Edg/，与 Edge 只差结尾',
    noteEn: 'Note: no Edg/ token — differs from Edge only at the end',
  },
  {
    label: 'Firefox · Windows',
    labelEn: 'Firefox · Windows',
    ua: 'Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:133.0) Gecko/20100101 Firefox/133.0',
    note: 'Gecko 内核',
    noteEn: 'Gecko engine',
  },
  {
    label: 'Safari · macOS',
    labelEn: 'Safari · macOS',
    ua: 'Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.1 Safari/605.1.15',
    note: 'Version/ 与 Safari/ 两处版本号都要有',
    noteEn: 'Both Version/ and Safari/ version tokens present',
  },
  {
    label: 'Chrome · Android（手机）',
    labelEn: 'Chrome · Android (mobile)',
    ua: 'Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Mobile Safari/537.36',
    note: '关键字 Mobile + Android',
    noteEn: 'Keywords: Mobile + Android',
  },
  {
    label: 'Safari · iPhone',
    labelEn: 'Safari · iPhone',
    ua: 'Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.1 Mobile/15E148 Safari/604.1',
    note: 'iPhone + Mobile 双重特征',
    noteEn: 'Both iPhone and Mobile markers',
  },
  {
    label: '微信内置浏览器',
    labelEn: 'WeChat built-in browser',
    ua: 'Mozilla/5.0 (Linux; Android 14; V2309A Build/UP1A.231005.007; wv) AppleWebKit/537.36 (KHTML, like Gecko) Version/4.0 Chrome/122.0.6261.120 Mobile Safari/537.36 XWEB/1220097 MMWEBSDK/20240404 MMWEBID/1234 MicroMessenger/8.0.49.2600(0x2800313D) WeChat/arm64 Weixin NetType/WIFI Language/zh_CN ABI/arm64',
    note: 'MicroMessenger / Weixin 是判定微信的唯一可靠依据',
    noteEn: 'MicroMessenger / Weixin is the only reliable WeChat signal',
  },
  {
    label: '微信开发者工具',
    labelEn: 'WeChat DevTools',
    ua: 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/107.0.0.0 Safari/537.36 wechatdevtools/1.06.2405020 MicroMessenger/7.0.20.1781(0x6700143B) WindowsWechat(0x63090a13)',
    note: '带 wechatdevtools/ 前缀',
    noteEn: 'Has a wechatdevtools/ prefix',
  },
  {
    label: 'Googlebot',
    labelEn: 'Googlebot',
    ua: 'Mozilla/5.0 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)',
    note: 'SEO / 反爬排查用',
    noteEn: 'For SEO / anti-crawler checks',
  },
  {
    label: 'Postman Runtime',
    labelEn: 'Postman Runtime',
    ua: 'PostmanRuntime/7.39.0',
    note: '接口联调时最常见的"非浏览器"来源',
    noteEn: 'The most common "non-browser" source during API debugging',
  },
  {
    label: 'curl',
    labelEn: 'curl',
    ua: 'curl/8.7.1',
    note: '脚本 / CI 里的默认 UA',
    noteEn: 'Default UA in scripts / CI',
  },
  {
    label: 'Python Requests',
    labelEn: 'Python Requests',
    ua: 'python-requests/2.32.3',
    note: '爬虫与脚本常客',
    noteEn: 'Common crawler/script UA',
  },
]

/** Content-Type 条目 */
export interface ContentTypeEntry {
  /** MIME 值本体，写进 `Content-Type` 头的那一段（不含 `; charset=`） */
  value: string
  /** 中文用途：典型用在什么请求/响应上 */
  usage: string
  /** 英文用途 */
  usageEn: string
  /** 中文说明：坑点 / 注意事项 */
  note: string
  /** 英文说明 */
  noteEn: string
}

export const CONTENT_TYPES: readonly ContentTypeEntry[] = [
  { value: 'application/json', usage: 'JSON 接口请求/响应', usageEn: 'JSON APIs (request/response)', note: '**最常用**；务必配合 UTF-8 时写 application/json; charset=utf-8', noteEn: '**Most common**; always pair UTF-8: application/json; charset=utf-8' },
  { value: 'application/x-www-form-urlencoded', usage: '普通表单提交', usageEn: 'Plain form submission', note: '浏览器 form 默认；需要 URL 编码', noteEn: 'Browser form default; URL-encoded' },
  { value: 'multipart/form-data', usage: '文件上传 / 混合表单', usageEn: 'File upload / multipart forms', note: '必须带 boundary，由浏览器或 HTTP 客户端自动生成', noteEn: 'Requires a boundary, auto-generated by browser or HTTP client' },
  { value: 'text/plain', usage: '纯文本', usageEn: 'Plain text', note: '调试 JSON 时误写成它会拿到 415', noteEn: 'You get 415 if you accidentally send this while debugging JSON' },
  { value: 'text/html', usage: 'HTML 页面', usageEn: 'HTML page', note: '返回给浏览器的页面', noteEn: 'The page returned to the browser' },
  { value: 'text/css', usage: '样式表', usageEn: 'Stylesheet', note: '静态资源服务用', noteEn: 'For static asset serving' },
  { value: 'text/javascript', usage: 'JS 脚本', usageEn: 'JavaScript', note: '与 application/javascript 等价，倾向后者', noteEn: 'Equivalent to application/javascript; prefer that' },
  { value: 'application/javascript', usage: 'JS 脚本', usageEn: 'JavaScript', note: '现代推荐写法', noteEn: 'Modern recommended form' },
  { value: 'application/xml', usage: 'XML 报文', usageEn: 'XML payload', note: 'SOAP / 老系统接口', noteEn: 'SOAP / legacy system APIs' },
  { value: 'text/xml', usage: 'XML（旧写法）', usageEn: 'XML (legacy form)', note: '与 application/xml 并存，字符集缺省不同', noteEn: 'Coexists with application/xml; different default charset' },
  { value: 'application/octet-stream', usage: '二进制下载', usageEn: 'Binary download', note: '**通用兜底**：不知道类型时用它，浏览器会直接下载', noteEn: '**Universal fallback**; browsers download it directly' },
  { value: 'application/pdf', usage: 'PDF 文件', usageEn: 'PDF file', note: '内联预览需配合 Content-Disposition: inline', noteEn: 'Inline preview needs Content-Disposition: inline' },
  { value: 'application/zip', usage: 'ZIP 压缩包', usageEn: 'ZIP archive', note: '批量导出常用', noteEn: 'Common in bulk export' },
  { value: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet', usage: 'Excel (.xlsx)', usageEn: 'Excel (.xlsx)', note: '导出表格必用；写错会导致 Excel 打不开', noteEn: 'Required for spreadsheet export; wrong type breaks Excel' },
  { value: 'application/vnd.ms-excel', usage: 'Excel (.xls)', usageEn: 'Excel (.xls)', note: '老格式', noteEn: 'Legacy form' },
  { value: 'image/png', usage: 'PNG 图片', usageEn: 'PNG image', note: '截图 / 图标', noteEn: 'Screenshots / icons' },
  { value: 'image/jpeg', usage: 'JPEG 图片', usageEn: 'JPEG image', note: '照片', noteEn: 'Photos' },
  { value: 'image/svg+xml', usage: 'SVG 矢量图', usageEn: 'SVG vector image', note: '注意 +xml 后缀', noteEn: 'Note the +xml suffix' },
  { value: 'image/webp', usage: 'WebP 图片', usageEn: 'WebP image', note: '体积小的现代格式', noteEn: 'Modern, compact format' },
  { value: 'audio/mpeg', usage: 'MP3 音频', usageEn: 'MP3 audio', note: '流式播放需要支持 Range', noteEn: 'Streaming needs Range support' },
  { value: 'video/mp4', usage: 'MP4 视频', usageEn: 'MP4 video', note: '拖动进度条依赖 206 响应', noteEn: 'Seeking relies on 206 responses' },
  { value: 'application/problem+json', usage: '标准错误响应', usageEn: 'Standard error response', note: 'RFC 7807，字段固定为 type/title/status/detail', noteEn: 'RFC 7807; fixed fields: type/title/status/detail' },
  { value: 'application/graphql', usage: 'GraphQL 请求体', usageEn: 'GraphQL request body', note: '部分实现仍要求 application/json', noteEn: 'Some implementations still require application/json here' },
  { value: 'text/event-stream', usage: 'SSE 服务端推送', usageEn: 'SSE server push', note: '大模型流式输出的标准做法；需关闭代理缓冲', noteEn: 'Standard for LLM streaming; disable proxy buffering' },
]

/** 通用的关键字过滤：三个 Tab 共用 */
export function matchesKeyword(values: (string | number)[], keyword: string): boolean {
  const key = keyword.trim().toLowerCase()
  if (!key) {
    return true
  }
  return values.some((value) => String(value).toLowerCase().includes(key))
}
