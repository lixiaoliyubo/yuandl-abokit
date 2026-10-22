/**
 * 速查数据：HTTP 状态码 / 常见 User-Agent / Content-Type
 * ----------------------------------------------------------------------------
 * 纯数据 + 纯函数，无副作用。放在 utils 而不是写死在视图里，
 * 是为了让「MIME 查询」页将来也能复用 CONTENT_TYPES（避免第三份表）。
 *
 * 数据来源与取舍：
 *   · 状态码：RFC 9110 + 常用扩展（418/422/429/451…），只收录**实际会遇到**的，
 *     不追求"全集"—— 一本 200 条的表没人会读；
 *   · UA：取自各浏览器/爬虫**真实上报过的**主版本串，用于日志排查与 UA 伪装；
 *   · Content-Type：与 `mimeType.ts` 的扩展名表**方向相反**（这边是"类型 → 用途/示例"），
 *     两边刻意不合并：那边要穷举扩展名，这边只列写接口时最常手写的十几种。
 */

/** HTTP 状态码条目 */
export interface StatusCodeEntry {
  code: number
  /** 标准短语，如 `Not Found` */
  phrase: string
  /** 中文含义 */
  meaning: string
  /** 典型触发场景 / 排查要点 */
  note: string
}

/** 状态码分组 */
export interface StatusCodeGroup {
  title: string
  /** 分组主色（对应 Element Plus 的语义色名） */
  tone: 'success' | 'info' | 'warning' | 'danger' | 'primary'
  items: StatusCodeEntry[]
}

export const STATUS_CODE_GROUPS: readonly StatusCodeGroup[] = [
  {
    title: '1xx 信息（请求已收到，继续处理）',
    tone: 'info',
    items: [
      { code: 100, phrase: 'Continue', meaning: '继续', note: '已收到请求头，等待客户端发 body（大文件上传 / Expect: 100-continue）' },
      { code: 101, phrase: 'Switching Protocols', meaning: '切换协议', note: 'WebSocket 握手成功的标准响应' },
      { code: 103, phrase: 'Early Hints', meaning: '早期提示', note: '在最终响应前先推 Link 头做预加载' },
    ],
  },
  {
    title: '2xx 成功',
    tone: 'success',
    items: [
      { code: 200, phrase: 'OK', meaning: '成功', note: '最常见的成功响应' },
      { code: 201, phrase: 'Created', meaning: '已创建', note: 'POST 新建资源成功，通常配合 Location 头返回新地址' },
      { code: 202, phrase: 'Accepted', meaning: '已接受', note: '异步任务受理，结果需另行查询' },
      { code: 204, phrase: 'No Content', meaning: '无内容', note: 'DELETE / PUT 成功但无响应体，**不能**带 body' },
      { code: 206, phrase: 'Partial Content', meaning: '部分内容', note: '断点续传 / 视频拖动进度时的 Range 响应' },
    ],
  },
  {
    title: '3xx 重定向',
    tone: 'primary',
    items: [
      { code: 301, phrase: 'Moved Permanently', meaning: '永久重定向', note: '浏览器会缓存；换域名/换成 https 常用' },
      { code: 302, phrase: 'Found', meaning: '临时重定向', note: '登录跳转常用；对 POST 会被改写成 GET' },
      { code: 304, phrase: 'Not Modified', meaning: '未修改', note: '协商缓存命中，响应无 body —— 看到"空响应"先怀疑它' },
      { code: 307, phrase: 'Temporary Redirect', meaning: '临时重定向（保持方法）', note: '与 302 的区别：**不会**把 POST 改成 GET' },
      { code: 308, phrase: 'Permanent Redirect', meaning: '永久重定向（保持方法）', note: '301 的方法保持版' },
    ],
  },
  {
    title: '4xx 客户端错误',
    tone: 'warning',
    items: [
      { code: 400, phrase: 'Bad Request', meaning: '请求有误', note: '参数格式不对 / JSON 解析失败 —— 先看请求体' },
      { code: 401, phrase: 'Unauthorized', meaning: '未认证', note: '**没登录或 token 失效**；和 403 的区别：401 是"你是谁不知道"' },
      { code: 403, phrase: 'Forbidden', meaning: '无权限', note: '身份已知但**不许访问**（角色不足 / IP 白名单 / 防盗链）' },
      { code: 404, phrase: 'Not Found', meaning: '资源不存在', note: '路径错 / 路由未注册 / 反向代理转发规则漏了' },
      { code: 405, phrase: 'Method Not Allowed', meaning: '方法不允许', note: '用了 GET 打只支持 POST 的接口，响应头 Allow 会列出可用方法' },
      { code: 406, phrase: 'Not Acceptable', meaning: '不接受', note: 'Accept 头要求的格式服务端给不了' },
      { code: 408, phrase: 'Request Timeout', meaning: '请求超时', note: '客户端迟迟没发完请求，服务端主动断开' },
      { code: 409, phrase: 'Conflict', meaning: '冲突', note: '并发写入 / 唯一键重复 / 乐观锁版本号不匹配' },
      { code: 410, phrase: 'Gone', meaning: '已永久删除', note: '比 404 更明确：资源曾经存在，现已移除' },
      { code: 412, phrase: 'Precondition Failed', meaning: '前置条件失败', note: 'If-Match / If-Unmodified-Since 不满足' },
      { code: 413, phrase: 'Content Too Large', meaning: '请求体过大', note: '上传超过 nginx client_max_body_size 是常见原因' },
      { code: 415, phrase: 'Unsupported Media Type', meaning: '媒体类型不支持', note: 'Content-Type 写错（常见：JSON 写成 text/plain）' },
      { code: 418, phrase: "I'm a teapot", meaning: '我是茶壶', note: '愚人节彩蛋（RFC 2324），部分接口拿它当"业务拒绝"用' },
      { code: 422, phrase: 'Unprocessable Content', meaning: '语义校验失败', note: '格式对但内容不合法（如密码强度不足），后端校验常用它' },
      { code: 429, phrase: 'Too Many Requests', meaning: '请求过多', note: '限流触发；看 Retry-After 头决定等多久' },
      { code: 451, phrase: 'Unavailable For Legal Reasons', meaning: '因法律原因不可用', note: '地区合规封禁' },
    ],
  },
  {
    title: '5xx 服务端错误',
    tone: 'danger',
    items: [
      { code: 500, phrase: 'Internal Server Error', meaning: '服务器内部错误', note: '未捕获异常 —— 看服务端日志，别在前端找原因' },
      { code: 501, phrase: 'Not Implemented', meaning: '未实现', note: '服务端不认识这个请求方法' },
      { code: 502, phrase: 'Bad Gateway', meaning: '网关错误', note: '反向代理连不上上游（后端没起 / 端口错 / 容器挂了）' },
      { code: 503, phrase: 'Service Unavailable', meaning: '服务不可用', note: '过载或维护中；配合 Retry-After' },
      { code: 504, phrase: 'Gateway Timeout', meaning: '网关超时', note: '上游太久没响应（慢查询 / 死锁 / 代理超时设置过短）' },
      { code: 507, phrase: 'Insufficient Storage', meaning: '存储不足', note: '磁盘写满，常见于日志没轮转' },
    ],
  },
]

/** User-Agent 条目 */
export interface UserAgentEntry {
  label: string
  ua: string
  note: string
}

export const USER_AGENTS: readonly UserAgentEntry[] = [
  {
    label: 'Edge · Windows',
    ua: 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36 Edg/131.0.0.0',
    note: 'Chromium 内核，尾巴上的 Edg/ 是关键标识',
  },
  {
    label: 'Chrome · Windows',
    ua: 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36',
    note: '注意：不含 Edg/，与 Edge 只差结尾',
  },
  {
    label: 'Firefox · Windows',
    ua: 'Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:133.0) Gecko/20100101 Firefox/133.0',
    note: 'Gecko 内核',
  },
  {
    label: 'Safari · macOS',
    ua: 'Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.1 Safari/605.1.15',
    note: 'Version/ 与 Safari/ 两处版本号都要有',
  },
  {
    label: 'Chrome · Android（手机）',
    ua: 'Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Mobile Safari/537.36',
    note: '关键字 Mobile + Android',
  },
  {
    label: 'Safari · iPhone',
    ua: 'Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.1 Mobile/15E148 Safari/604.1',
    note: 'iPhone + Mobile 双重特征',
  },
  {
    label: '微信内置浏览器',
    ua: 'Mozilla/5.0 (Linux; Android 14; V2309A Build/UP1A.231005.007; wv) AppleWebKit/537.36 (KHTML, like Gecko) Version/4.0 Chrome/122.0.6261.120 Mobile Safari/537.36 XWEB/1220097 MMWEBSDK/20240404 MMWEBID/1234 MicroMessenger/8.0.49.2600(0x2800313D) WeChat/arm64 Weixin NetType/WIFI Language/zh_CN ABI/arm64',
    note: 'MicroMessenger / Weixin 是判定微信的唯一可靠依据',
  },
  {
    label: '微信开发者工具',
    ua: 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/107.0.0.0 Safari/537.36 wechatdevtools/1.06.2405020 MicroMessenger/7.0.20.1781(0x6700143B) WindowsWechat(0x63090a13)',
    note: '带 wechatdevtools/ 前缀',
  },
  {
    label: 'Googlebot',
    ua: 'Mozilla/5.0 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)',
    note: 'SEO / 反爬排查用',
  },
  {
    label: 'Postman Runtime',
    ua: 'PostmanRuntime/7.39.0',
    note: '接口联调时最常见的"非浏览器"来源',
  },
  {
    label: 'curl',
    ua: 'curl/8.7.1',
    note: '脚本 / CI 里的默认 UA',
  },
  {
    label: 'Python Requests',
    ua: 'python-requests/2.32.3',
    note: '爬虫与脚本常客',
  },
]

/** Content-Type 条目 */
export interface ContentTypeEntry {
  value: string
  usage: string
  note: string
}

export const CONTENT_TYPES: readonly ContentTypeEntry[] = [
  { value: 'application/json', usage: 'JSON 接口请求/响应', note: '**最常用**；务必配合 UTF-8 时写 application/json; charset=utf-8' },
  { value: 'application/x-www-form-urlencoded', usage: '普通表单提交', note: '浏览器 form 默认；需要 URL 编码' },
  { value: 'multipart/form-data', usage: '文件上传 / 混合表单', note: '必须带 boundary，由浏览器或 HTTP 客户端自动生成' },
  { value: 'text/plain', usage: '纯文本', note: '调试 JSON 时误写成它会拿到 415' },
  { value: 'text/html', usage: 'HTML 页面', note: '返回给浏览器的页面' },
  { value: 'text/css', usage: '样式表', note: '静态资源服务用' },
  { value: 'text/javascript', usage: 'JS 脚本', note: '与 application/javascript 等价，倾向后者' },
  { value: 'application/javascript', usage: 'JS 脚本', note: '现代推荐写法' },
  { value: 'application/xml', usage: 'XML 报文', note: 'SOAP / 老系统接口' },
  { value: 'text/xml', usage: 'XML（旧写法）', note: '与 application/xml 并存，字符集缺省不同' },
  { value: 'application/octet-stream', usage: '二进制下载', note: '**通用兜底**：不知道类型时用它，浏览器会直接下载' },
  { value: 'application/pdf', usage: 'PDF 文件', note: '内联预览需配合 Content-Disposition: inline' },
  { value: 'application/zip', usage: 'ZIP 压缩包', note: '批量导出常用' },
  { value: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet', usage: 'Excel (.xlsx)', note: '导出表格必用；写错会导致 Excel 打不开' },
  { value: 'application/vnd.ms-excel', usage: 'Excel (.xls)', note: '老格式' },
  { value: 'image/png', usage: 'PNG 图片', note: '截图 / 图标' },
  { value: 'image/jpeg', usage: 'JPEG 图片', note: '照片' },
  { value: 'image/svg+xml', usage: 'SVG 矢量图', note: '注意 +xml 后缀' },
  { value: 'image/webp', usage: 'WebP 图片', note: '体积小的现代格式' },
  { value: 'audio/mpeg', usage: 'MP3 音频', note: '流式播放需要支持 Range' },
  { value: 'video/mp4', usage: 'MP4 视频', note: '拖动进度条依赖 206 响应' },
  { value: 'application/problem+json', usage: '标准错误响应', note: 'RFC 7807，字段固定为 type/title/status/detail' },
  { value: 'application/graphql', usage: 'GraphQL 请求体', note: '部分实现仍要求 application/json' },
  { value: 'text/event-stream', usage: 'SSE 服务端推送', note: '大模型流式输出的标准做法；需关闭代理缓冲' },
]

/** 通用的关键字过滤：三个 Tab 共用 */
export function matchesKeyword(values: (string | number)[], keyword: string): boolean {
  const key = keyword.trim().toLowerCase()
  if (!key) {
    return true
  }
  return values.some((value) => String(value).toLowerCase().includes(key))
}
