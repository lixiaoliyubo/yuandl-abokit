import type {
  ApiEngineOptions,
  ApiHttpResponse,
  HeaderParamsDto,
  RequestGroupDto,
  RequestInfoDto,
} from '@/types/host'
import { nowLocalIso } from '@/api/appData'

/**
 * API 客户端页面的前端领域模型
 * 为什么要多这一层（而不是直接用 `Request_info` 的 DTO）：
 *   1. 库里四个 JSON 列（Headers/Params/FormData/XFormData）在宿主侧由 SqlSugar
 *      以 Newtonsoft 默认规则序列化 —— 进库是 PascalCase + 枚举整数，
 *      经桥接往返是 camelCase。页面若直接用 DTO 会被这套双命名规则污染；
 *   2. 新增列（Auth / Options / Vars / Doc）都存 **JSON 字符串**，
 *      页面需要一个"解析成对象、改完再序列化回去"的关口，
 *      否则每个编辑点都要自己 JSON.parse/stringify（必然漏掉某处）。
 */

/** 与 C# `HttpMethodEnum` 数值一致（含占位成员 `HHEAD = 6`） */
export const HttpMethodCode = {
  GET: 0,
  POST: 1,
  PATCH: 2,
  DELETE: 3,
  PUT: 4,
  OPTIONS: 5,
  /** 历史拼写遗留，仅用于读数据时识别，界面不展示 */
  HHEAD: 6,
  HEAD: 7,
} as const

/** 与 C# `DataFormatEnum` 数值一致 */
export const BodyKindCode = {
  None: 0,
  FormData: 1,
  XWwwFormUrlencoded: 2,
  Raw: 3,
  Binary: 4,
} as const

/** 与 C# `ApiProtocolEnum` 数值一致 */
export const ProtocolCode = {
  Rest: 0,
  GraphQl: 1,
  Soap: 2,
  WebSocket: 3,
  Grpc: 4,
} as const

/** 与 C# `ApiNodeTypeEnum` 数值一致 */
export const NodeTypeCode = {
  Folder: 0,
  Collection: 1,
  Workspace: 2,
  Global: 3,
} as const

/** 页面用的协议名（与 C# 侧 `ApiSendRequest.Protocol` 字符串一致） */
export type ApiProtocol = 'rest' | 'graphql' | 'soap' | 'websocket' | 'grpc'

/** 页面用的请求体形态（与 C# 侧 `ApiRequestBody.Kind` 字符串一致） */
export type BodyKind = 'none' | 'raw' | 'urlencoded' | 'formdata' | 'binary'

/**
 * 方法下拉候选 —— 配色沿用 Swagger UI 的一套。
 *
 * ⚠️ 顺序不是枚举值顺序：界面顺序是 GET/POST/PUT/DELETE/PATCH/HEAD/OPTIONS，
 * 而枚举里 PATCH=2、PUT=4。故此处显式列出，不从枚举派生。
 */
// 🔴 收敛说明（视觉值替换，非逻辑改动）：
//   `color` 的取值由 HEX 字面量改为 CSS 变量引用。字段名、数组结构、返回类型（仍是 string）
//   与全部调用点均不变；消费方（ApiHistoryPanel / ApiTreePanel / ApiClientView）
//   一律把它塞进 `:style="{ color|background: … }"`，浏览器对 inline style 里的 var() 完全支持。
//   该字段是**展示元数据**，不是跨进程契约（`RequestInfoDto.method` 传的是数字序号），
//   颜色从未参与序列化，故可安全 token 化 —— 主题切换后三种协议色自动跟随。
export const HTTP_METHODS = [
  { code: HttpMethodCode.GET, name: 'GET', color: 'var(--ydl-method-get)' },
  { code: HttpMethodCode.POST, name: 'POST', color: 'var(--ydl-method-post)' },
  { code: HttpMethodCode.PUT, name: 'PUT', color: 'var(--ydl-method-put)' },
  { code: HttpMethodCode.DELETE, name: 'DELETE', color: 'var(--ydl-method-delete)' },
  { code: HttpMethodCode.PATCH, name: 'PATCH', color: 'var(--ydl-method-patch)' },
  { code: HttpMethodCode.HEAD, name: 'HEAD', color: 'var(--ydl-method-head)' },
  { code: HttpMethodCode.OPTIONS, name: 'OPTIONS', color: 'var(--ydl-method-options)' },
] as const

/**
 * 协议下拉候选。
 *
 * 🔴 **不含 gRPC —— 已明确不做**（见 README §6.50）。但 `ProtocolCode.Grpc` 与
 * `protocolFromCode(4) === 'grpc'` 的解析**必须保留**：旧库里可能有 `Protocol = 4` 的行，
 * 读进来要能如实显示、并提示"请改用其它协议"，而不是崩在未知枚举上。
 *
 * 🔴 `hint` 存的是**词条 key**（`pages.apiClientRequest.protocolHint*`）而不是现成文案 ——
 * 工具层不碰语言，由视图 `t(item.hintKey)` 翻译（切换语言立即生效）。
 */
export const PROTOCOLS: Array<{
  /** 页面协议名，与 `ApiProtocol` 一致，落库进 `ApiSendRequest.Protocol` 字符串 */
  value: ApiProtocol
  /** 下拉里显示的协议名（产品名，无需翻译，故不建词条） */
  label: string
  /** 对应的枚举序号，用于读写旧数据时的 `Protocol` 列 */
  code: number
  /** 提示文案的词条 key（`pages.apiClientRequest.protocolHint*`），由视图 `t()` 翻译 */
  hintKey: string
}> = [
  {
    value: 'rest',
    label: 'REST',
    code: ProtocolCode.Rest,
    hintKey: 'pages.apiClientRequest.protocolHintRest',
  },
  {
    value: 'graphql',
    label: 'GraphQL',
    code: ProtocolCode.GraphQl,
    hintKey: 'pages.apiClientRequest.protocolHintGraphql',
  },
  {
    value: 'soap',
    label: 'SOAP',
    code: ProtocolCode.Soap,
    hintKey: 'pages.apiClientRequest.protocolHintSoap',
  },
  {
    value: 'websocket',
    label: 'WebSocket',
    code: ProtocolCode.WebSocket,
    hintKey: 'pages.apiClientRequest.protocolHintWebsocket',
  },
]

/**
 * 「新建示例请求」预置的 9 个请求头。
 *
 * <b>本工程不自动预置</b> —— 见 {@link createEmptyRequest} 的注释；
 * 这组常量保留下来供「新建示例请求」菜单项使用，作用是**不丢能力**：
 * 仍能一键拿到这 9 个头。
 */
export const LEGACY_DEFAULT_HEADERS: HeaderParamsDto[] = [
  { key: 'Host', value: 'www.baidu.com', isCheck: false, valueType: 1, description: '' },
  {
    key: 'User-Agent',
    value:
      'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36 Edg/131.0.0.0',
    isCheck: true,
    valueType: 1,
    description: '',
  },
  { key: 'Accept-Encoding', value: 'gzip, deflate, br, zstd', isCheck: false, valueType: 1, description: '' },
  {
    key: 'Accept-Language',
    value: 'zh-CN,zh;q=0.9,en;q=0.8,en-GB;q=0.7,en-US;q=0.6',
    isCheck: false,
    valueType: 1,
    description: '',
  },
  { key: 'Connection', value: 'keep-alive', isCheck: false, valueType: 1, description: '' },
  { key: 'Accept', value: '*/*', isCheck: true, valueType: 1, description: '' },
  { key: 'referer', value: 'https://www.baidu.com', isCheck: true, valueType: 1, description: '' },
  { key: 'Content-Type', value: 'text/html;charset=utf-8', isCheck: true, valueType: 1, description: '' },
  { key: 'X-Requested-With', value: 'XMLHttpRequest', isCheck: true, valueType: 1, description: '' },
]

/** 引擎选项缺省值（与 C# 侧 `ApiEngineOptionsDto` 的缺省保持一致） */
export const DEFAULT_ENGINE_OPTIONS: Required<
  Pick<
    ApiEngineOptions,
    'timeoutMs' | 'followRedirects' | 'maxRedirects' | 'decompress' | 'ignoreSslErrors' | 'headOnly'
  >
> &
  ApiEngineOptions = {
  timeoutMs: 100_000,
  followRedirects: true,
  maxRedirects: 10,
  decompress: true,
  ignoreSslErrors: false,
  headOnly: false,
  proxyUrl: '',
  proxyUserName: '',
  proxyPassword: '',
  caCertificatePath: '',
  clientCertificatePath: '',
  clientCertificatePassword: '',
}

/** 资源树节点（前端模型） */
export interface ApiNodeModel {
  /** 节点主键；新建未保存的草稿为 `0` */
  id: number
  /** 节点显示名（文件夹 / 集合 / 工作区名，用户可改） */
  name: string
  /** 父节点主键；根节点为 `0` */
  parentId: number
  /** 节点类型序号，取值见 `NodeTypeCode`（0 文件夹 / 1 集合 / 2 工作区 / 3 全局） */
  nodeType: number
  /** 同级排序序号，升序展示；同值时的先后不做保证 */
  sort: number
  /** 历史遗留的只写不读列，原样透传 */
  childrenRaw: string
  /**
   * 节点级变量。
   *
   * 🔴 存 **Typed 列表**（不是扁平 `Record`）：变量编辑器要能展示
   * 名称 / 值 / 类型 / 启用状态四项，扁平表会把这四项塌成一项。
   * 压平成 `Record<string, string>` 是 `collectScopes` 的职责（`flattenTyped`），
   * 只在「算作用域」那一刻做一次。
   */
  vars: ApiVariableModel[]
  /** 节点级环境集合（已解析） */
  environments: ApiEnvironmentModel[]
  /** 当前选中的环境名（每个集合/工作区各留一份；存字符串以避免多存一列） */
  activeEnv: string
  /** 集合级 Cookie（已解析） */
  cookies: ApiCookieRow[]
  /** 请求历史（已解析） */
  history: ApiHistoryEntry[]
  /** 节点说明文档（Markdown 文本，Bruno 的 Docs 页签） */
  doc: string
  /** 原始 JSON 串（未在页面上编辑的列原样回传，避免误解构） */
  raw: Pick<RequestGroupDto, 'authJson'>
  /** 子节点与请求由 `buildTree` 装配 */
  children: ApiNodeModel[]
  /** 该分组下挂的请求（叶子节点为空数组） */
  requests: ApiRequestModel[]
}

/** 环境（清单 ③.3：多套环境 + 支持继承父环境） */
export interface ApiEnvironmentModel {
  /** 环境名，作为作用域解析时的查找键，集合内需唯一 */
  name: string
  /** 继承的父环境名；空串表示不继承 */
  inherits: string
  /** 变量值（Typed：字符串 / 数字 / 布尔 / 密文） */
  vars: ApiVariableModel[]
}

/** Typed 变量（清单 ③.4） */
export interface ApiVariableModel {
  /** 变量名，`{{名称}}` 插值时的匹配键 */
  name: string
  /** 变量原始值（一律按字符串存，`type` 只决定插值时的解释方式） */
  value: string
  /** `string` / `number` / `boolean` / `secret` */
  type: 'string' | 'number' | 'boolean' | 'secret'
  /** 是否参与作用域解析；关闭的行在界面上保留但不生效 */
  enabled: boolean
}

/** 集合级 Cookie */
export interface ApiCookieRow {
  /** 行内唯一标识（前端生成，仅用于列表 key 与增删定位，不落库） */
  id: string
  /** Cookie 名 */
  name: string
  /** Cookie 值（明文保存，`secret` 变量需在引用处自行插值） */
  value: string
  /** 生效域名，如 `example.com`；空表示不限域名 */
  domain: string
  /** 生效路径，如 `/api`；空表示不限路径 */
  path: string
  /** 是否仅经 HTTPS 发送 */
  secure: boolean
  /** 是否禁止 JavaScript 读取（仅影响宿主回传，前端无法真正施加） */
  httpOnly: boolean
  /** UTC ISO8601；空为会话 Cookie */
  expires: string
}

/** 请求历史一条（清单 ①.9：单集合独立请求历史） */
export interface ApiHistoryEntry {
  /** 行内唯一标识（前端生成，仅用于列表 key 与删除定位） */
  id: string
  /** 发送时间（本地 ISO8601 字符串，用于按时间倒序排列） */
  at: string
  /** HTTP 方法名（如 `GET`），已归一化成字符串而非枚举序号 */
  method: string
  /** 实际请求的完整 URL（已做变量插值，便于回看时直接复制） */
  url: string
  /** 协议名，取值见 `ApiProtocol` */
  protocol: ApiProtocol
  /** HTTP 响应状态码；网络层失败（未拿到响应）时为 `0` */
  statusCode: number
  /** 是否视为成功（宿主侧判据：状态码 2xx 且无传输错误） */
  ok: boolean
  /** 总耗时（毫秒，含 DNS / 连接 / 传输全过程） */
  totalMs: number
  /** 响应体字节数（解压后的长度） */
  sizeBytes: number
  /** 出错时的错误码 */
  errorCode?: string
}

/** 请求（前端模型） */
export interface ApiRequestModel {
  /** 请求主键；新建未保存的草稿为 `0` */
  id: number
  /** 所属节点主键（对应 `ApiNodeModel.id`） */
  groupId: number
  /** 请求显示名（保存时落在 `Request_info.Name`） */
  name: string
  /** 请求地址，可含 `{{变量}}`，发送前由作用域解析插值 */
  url: string
  /** HTTP 方法序号，取值见 `HttpMethodCode`（0 GET / 1 POST / 2 PATCH / 3 DELETE / 4 PUT / 5 OPTIONS / 7 HEAD） */
  method: number
  /** 请求体形态序号，取值见 `BodyKindCode`（0 none / 1 formdata / 2 urlencoded / 3 raw / 4 binary） */
  dataFormat: number
  /** 协议序号，取值见 `ProtocolCode`（0 rest / 1 graphql / 2 soap / 3 websocket / 4 grpc） */
  protocol: number
  /** 请求在所属节点内的排序序号，升序展示 */
  sort: number
  /** 请求头行；`isCheck` 为 false 的行不发送 */
  headers: HeaderParamsDto[]
  /** URL 查询参数行；发送前由前端拼到 `url` 之后 */
  params: HeaderParamsDto[]
  /** `multipart/form-data` 行（`valueType` 决定是文本还是文件路径） */
  formData: HeaderParamsDto[]
  /** `application/x-www-form-urlencoded` 行 */
  xFormData: HeaderParamsDto[]
  /** 原始请求体文本（`dataFormat` 为 raw 时生效，可含 `{{变量}}`） */
  raw: string
  /** 二进制请求体：待上传文件的绝对路径（`dataFormat` 为 binary 时生效） */
  binaryFile: string
  /** 请求体 Content-Type（raw / binary 用；空则由页面按协议推默认） */
  contentType: string
  /** 引擎选项（已解析） */
  options: ApiEngineOptions
  /** 请求级变量（已解析） */
  vars: ApiVariableModel[]
  /** 认证方案（Bruno 的 Auth 页签；发送时翻译成请求头 / 查询参数） */
  auth: ApiAuthModel
  /** 请求说明文档（Markdown 文本，Bruno 的 Docs 页签） */
  doc: string
  /** 未在页面上编辑的列原样回传 */
  rawExtra: Pick<RequestInfoDto, 'mockJson'>
}

// 认证（Bruno 的 Auth 页签）
/** 认证方案形态。Phase A 先支持四种最常用的，够覆盖绝大多数真实接口 */
export type AuthKind = 'none' | 'bearer' | 'basic' | 'apikey'

export interface ApiAuthModel {
  /** 认证方案，取值见 `AuthKind`；`none` 表示不加任何认证信息 */
  kind: AuthKind
  /** bearer：令牌（不发 `Bearer ` 前缀，发送时自动补） */
  token: string
  /** basic：用户名 / 口令，发送时 `Base64(用户名:口令)` */
  username: string
  /** basic：口令部分，与 `username` 拼成 `用户名:口令` 后做 UTF-8 Base64 */
  password: string
  /** apikey：参数名 / 值 */
  key: string
  /** apikey：参数值，允许含 `{{变量}}`，发送前由调用方插值 */
  value: string
  /** apikey 放哪：请求头 / 查询参数（Bruno 两种都给） */
  addTo: 'header' | 'query'
}

export const DEFAULT_AUTH: ApiAuthModel = {
  kind: 'none',
  token: '',
  username: '',
  password: '',
  key: '',
  value: '',
  addTo: 'header',
}

/**
 * 空请求。
 *
 * @param name 请求名（UI 生成的**数据**，由调用方按当前语言传入）
 */
export function createEmptyRequest(groupId: number, id = 0, name = 'New Request'): ApiRequestModel {
  return {
    id,
    groupId,
    name,
    url: '',
    method: HttpMethodCode.GET,
    dataFormat: BodyKindCode.None,
    protocol: ProtocolCode.Rest,
    sort: 0,
    // 🔴 默认请求头为空（对齐 Postman / Bruno）——预置 9 个头（含 baidu 专用的
    // Host / referer 与 `Content-Type: text/html`）对通用 API 客户端是**负资产**，
    // 每次新建请求都要先删掉三个错头。那 9 个头改为「新建示例请求」菜单项按需一键带入。
    headers: [],
    params: [],
    formData: [],
    xFormData: [],
    raw: '',
    binaryFile: '',
    contentType: '',
    options: { ...DEFAULT_ENGINE_OPTIONS },
    vars: [],
    auth: { ...DEFAULT_AUTH },
    doc: '',
    rawExtra: { mockJson: null },
  }
}

/** 空节点 */
export function createNodeDraft(nodeType: number, parentId: number, name: string): RequestGroupDto {
  return {
    id: 0,
    name,
    // 该列为 NOT NULL，插入必须给值；空数组即新建分组时的写法
    children: '[]',
    parentId,
    nodeType,
    sort: 0,
    varsJson: null,
    authJson: null,
    envJson: null,
    cookieJson: null,
    historyJson: null,
    doc: null,
    createTime: nowLocalIso(),
  }
}

/** 新建键值行（默认启用） */
export function createRow(key = '', value = '', valueType = 1): HeaderParamsDto {
  return { key, value, isCheck: true, valueType, description: '' }
}

/**
 * 节点类型名 → **词条 key**。
 *
 * 🔴 这里**不返回现成文案**（工具层不碰语言）：主视图的「已新建 XX」与
 *    树面板的节点徽标都要用它，由调用方 `t(nodeTypeLabelKey(nodeType))` 翻译。
 */
export function nodeTypeLabelKey(nodeType: number): string {
  switch (nodeType) {
    case NodeTypeCode.Workspace:
      return 'pages.apiClient.nodeTypeWorkspace'
    case NodeTypeCode.Collection:
      return 'pages.apiClient.nodeTypeCollection'
    case NodeTypeCode.Folder:
      return 'pages.apiClient.nodeTypeFolder'
    case NodeTypeCode.Global:
      return 'pages.apiClient.nodeTypeGlobal'
    default:
      return 'pages.apiClient.nodeTypeNode'
  }
}

/** 方法序号 → 名称（未知值回 `GET`，避免旧数据里出现 `undefined`） */
export function methodName(code: number): string {
  const found = HTTP_METHODS.find((m) => m.code === code)
  if (found) return found.name
  // HHEAD(6) 这类旧占位值：按 HEAD 处理，界面上不暴露 6 这个怪值
  return code === HttpMethodCode.HHEAD ? 'HEAD' : 'GET'
}

/** 方法序号 → 徽标配色 */
export function methodColor(code: number): string {
  return (HTTP_METHODS.find((m) => m.code === code) ?? HTTP_METHODS[0]).color
}

/** 协议序号 → 页面协议名 */
export function protocolOfCode(code: number): ApiProtocol {
  switch (code) {
    case ProtocolCode.GraphQl:
      return 'graphql'
    case ProtocolCode.Soap:
      return 'soap'
    case ProtocolCode.WebSocket:
      return 'websocket'
    case ProtocolCode.Grpc:
      return 'grpc'
    default:
      return 'rest'
  }
}

/** 请求体形态序号 → 页面形态名 */
export function bodyKindOfCode(code: number): BodyKind {
  switch (code) {
    case BodyKindCode.FormData:
      return 'formdata'
    case BodyKindCode.XWwwFormUrlencoded:
      return 'urlencoded'
    case BodyKindCode.Raw:
      return 'raw'
    case BodyKindCode.Binary:
      return 'binary'
    default:
      return 'none'
  }
}

/** 请求体形态名 → 序号 */
export function codeOfBodyKind(kind: BodyKind): number {
  switch (kind) {
    case 'formdata':
      return BodyKindCode.FormData
    case 'urlencoded':
      return BodyKindCode.XWwwFormUrlencoded
    case 'raw':
      return BodyKindCode.Raw
    case 'binary':
      return BodyKindCode.Binary
    default:
      return BodyKindCode.None
  }
}

/** 响应状态码的语义色（成功绿 / 失败红，`#2E7D32` / `#D32F2F`） */
export function statusTone(response: ApiHttpResponse | null): 'ok' | 'warn' | 'fail' | 'idle' {
  if (!response) return 'idle'
  if (!response.ok) return 'fail'
  if (response.statusCode >= 200 && response.statusCode < 300) return 'ok'
  if (response.statusCode >= 300 && response.statusCode < 400) return 'warn'
  return 'fail'
}

// 认证的解析 / 序列化 / 应用

/**
 * 解析 `authJson`。
 *
 * 这是**新增**的 JSON 列（没有历史数据要兼容）；
 * 但仍要兜底：手改库 / 跨版本字段增删都不能让它抛异常 —— 认证坏了顶多"没认证"，
 * 不该让整个页面打不开。
 */
export function parseAuth(json: string | null | undefined): ApiAuthModel {
  if (!json) return { ...DEFAULT_AUTH }
  try {
    const raw = JSON.parse(json) as Partial<ApiAuthModel> | null
    if (!raw || typeof raw !== 'object') return { ...DEFAULT_AUTH }
    const kind: AuthKind =
      raw.kind === 'bearer' || raw.kind === 'basic' || raw.kind === 'apikey' ? raw.kind : 'none'
    return {
      kind,
      token: typeof raw.token === 'string' ? raw.token : '',
      username: typeof raw.username === 'string' ? raw.username : '',
      password: typeof raw.password === 'string' ? raw.password : '',
      key: typeof raw.key === 'string' ? raw.key : '',
      value: typeof raw.value === 'string' ? raw.value : '',
      addTo: raw.addTo === 'query' ? 'query' : 'header',
    }
  } catch {
    return { ...DEFAULT_AUTH }
  }
}

/**
 * 序列化回 `authJson`。
 *
 * 🔴 `kind === 'none'` 且各字段全空时回 **`null`** 而不是 `'{"kind":"none"}'`：
 * 与 `stripDefaultOptions` 同一个理由 —— 让"用户明确选了无认证"和"用户没碰过认证"
 * 在库里不可区分，将来加新方案时老数据不会被钉死在旧缺省上。
 */
export function serializeAuth(auth: ApiAuthModel): string | null {
  const empty =
    !auth.token && !auth.username && !auth.password && !auth.key && !auth.value && auth.addTo === 'header'
  if (auth.kind === 'none' && empty) return null
  return JSON.stringify(auth)
}

/** UTF-8 安全的 Base64（Basic Auth 的用户名可能是中文 / emoji） */
export function utf8ToBase64(text: string): string {
  const bytes = new TextEncoder().encode(text)
  let binary = ''
  for (const byte of bytes) binary += String.fromCharCode(byte)
  return btoa(binary)
}

/**
 * 认证方案 → 要追加的请求头。
 *
 * 放在**前端**而不是宿主引擎：认证最终就是"多一个头 / 一个查询参数"，属纯字符串组装，
 * 搬去 C# 只会多一次桥接往返（服务层搬运判据：不碰系统边界的逻辑归前端）。
 * 值里的 `{{变量}}` 由调用方先插值 —— 认证值同样允许引用环境变量。
 */
export function authHeaderRows(auth: ApiAuthModel): Array<{ key: string; value: string }> {
  switch (auth.kind) {
    case 'bearer':
      return auth.token.trim() ? [{ key: 'Authorization', value: `Bearer ${auth.token.trim()}` }] : []
    case 'basic':
      // 任一字段为空就跳过 —— 半填的 Basic Auth 发出去只会得到 401，不如不发
      return auth.username || auth.password
        ? [{ key: 'Authorization', value: `Basic ${utf8ToBase64(`${auth.username}:${auth.password}`)}` }]
        : []
    case 'apikey':
      return auth.addTo === 'header' && auth.key.trim()
        ? [{ key: auth.key.trim(), value: auth.value }]
        : []
    default:
      return []
  }
}

/** API Key 走查询参数时的追加结果（处理「已有 / 没有 / 以 ? 或 & 结尾」三种 URL 形态） */
export function appendAuthQuery(url: string, auth: ApiAuthModel): string {
  if (auth.kind !== 'apikey' || auth.addTo !== 'query' || !auth.key.trim()) return url
  const pair = `${auth.key.trim()}=${auth.value}`
  if (!url) return `?${pair}`
  if (url.endsWith('?') || url.endsWith('&')) return `${url}${pair}`
  return url.includes('?') ? `${url}&${pair}` : `${url}?${pair}`
}
