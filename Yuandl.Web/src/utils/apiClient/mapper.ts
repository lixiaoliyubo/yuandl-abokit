import type { ApiEngineOptions, AuditDto, HeaderParamsDto, RequestGroupDto, RequestInfoDto } from '@/types/host'
import { nowLocalIso } from '@/api/appData'
import {
  DEFAULT_ENGINE_OPTIONS,
  NodeTypeCode,
  createEmptyRequest,
  parseAuth,
  serializeAuth,
  type ApiCookieRow,
  type ApiEnvironmentModel,
  type ApiHistoryEntry,
  type ApiNodeModel,
  type ApiRequestModel,
  type ApiVariableModel,
} from './model'

/**
 * DTO ↔ 前端模型的双向映射
 * ----------------------------------------------------------------------------
 * 这一层存在的唯一理由是「把 JSON 字符串列解析成对象、改完再序列化回去」有且只有一个关口。
 * 若让页面各处自己 `JSON.parse`，必然会漏掉某条写回路径（表现是"改了变量保存后没了"）。
 *
 * 🔴 三条硬约定：
 *   1. 库里 HostParams 那四列由宿主 SqlSugar 用 **Newtonsoft 默认规则**序列化
 *      （PascalCase + 枚举整数）；经桥接往返则是 camelCase。故 DTO 类型里是
 *      `isCheck` / `valueType`，而进库是 `IsCheck` / `ValueType` —— 转换由宿主负责，
 *      前端只面对 camelCase。
 *   2. 新加的列全是 **JSON 字符串**，解析失败一律回落成空值而**不抛**：
 *      用户手改过库里的串、或旧版本写过别的形状，都不该让页面白屏。
 *   3. 页面上没编辑的列（`authJson` / `mockJson` / `children`）**原样带回**，
 *      否则一次保存就会把这些列清空。
 */

/** 安全解析 JSON 字符串；失败或非期望形状时回 `fallback` */
function safeParse<T>(json: string | null | undefined, fallback: T): T {
  if (!json || !json.trim()) return fallback
  try {
    const value: unknown = JSON.parse(json)
    if (value === null || value === undefined) return fallback
    return value as T
  } catch {
    return fallback
  }
}

/** 序列化；`null` / `undefined` 写成 `null`（列可空） */
function safeStringify(value: unknown, emptyAsNull = true): string | null {
  if (value === null || value === undefined) return null
  try {
    const text = JSON.stringify(value)
    if (emptyAsNull && (text === '[]' || text === '{}')) return null
    return text
  } catch {
    return null
  }
}

/** 变量列表（Typed）*/
export function parseVariables(json: string | null | undefined): ApiVariableModel[] {
  const list = safeParse<ApiVariableModel[]>(json, [])
  if (!Array.isArray(list)) return []
  return list
    .filter((item) => item && typeof item === 'object')
    .map((item) => ({
      name: typeof item.name === 'string' ? item.name : '',
      value: item.value === null || item.value === undefined ? '' : String(item.value),
      // 旧数据没有 type（这些列是本工程新增的），默认按字符串处理
      type: (['string', 'number', 'boolean', 'secret'] as const).includes(item.type) ? item.type : 'string',
      enabled: item.enabled !== false,
    }))
}

/** 环境列表 */
export function parseEnvironments(json: string | null | undefined): ApiEnvironmentModel[] {
  const list = safeParse<ApiEnvironmentModel[]>(json, [])
  if (!Array.isArray(list)) return []
  return list
    .filter((item) => item && typeof item === 'object' && typeof item.name === 'string')
    .map((item) => ({
      name: item.name,
      inherits: typeof item.inherits === 'string' ? item.inherits : '',
      vars: parseVariables(JSON.stringify(item.vars ?? [])),
    }))
}

/** Cookie 列表 */
export function parseCookies(json: string | null | undefined): ApiCookieRow[] {
  const list = safeParse<ApiCookieRow[]>(json, [])
  if (!Array.isArray(list)) return []
  return list
    .filter((item) => item && typeof item === 'object' && typeof item.name === 'string')
    .map((item, index) => ({
      id: typeof item.id === 'string' && item.id ? item.id : `cookie-${index}-${item.name}`,
      name: item.name,
      value: item.value === null || item.value === undefined ? '' : String(item.value),
      domain: typeof item.domain === 'string' ? item.domain : '',
      path: typeof item.path === 'string' ? item.path : '/',
      secure: item.secure === true,
      httpOnly: item.httpOnly === true,
      expires: typeof item.expires === 'string' ? item.expires : '',
    }))
}

/** 请求历史 */
export function parseHistory(json: string | null | undefined): ApiHistoryEntry[] {
  const list = safeParse<ApiHistoryEntry[]>(json, [])
  if (!Array.isArray(list)) return []
  return list.filter((item) => item && typeof item === 'object' && typeof item.url === 'string')
}

/** 引擎选项（列里存的是 JSON；缺字段用缺省补齐） */
export function parseEngineOptions(json: string | null | undefined): ApiEngineOptions {
  const parsed = safeParse<ApiEngineOptions>(json, {})
  return { ...DEFAULT_ENGINE_OPTIONS, ...(parsed && typeof parsed === 'object' ? parsed : {}) }
}

/** 树节点 DTO → 前端模型 */
export function nodeFromDto(dto: RequestGroupDto): ApiNodeModel {
  // 环境列表只解析一次：下面还要从中取「默认环境名」，重复调用会把同一段 JSON 解析两遍
  const environments = parseEnvironments(dto.envJson)

  return {
    id: dto.id,
    name: dto.name ?? '',
    parentId: dto.parentId ?? 0,
    // 旧数据没有本列，建列时回落的 0 即「文件夹」——与旧版"新建目录"语义一致
    nodeType: dto.nodeType ?? NodeTypeCode.Folder,
    sort: dto.sort ?? 0,
    childrenRaw: dto.children ?? '[]',
    // 🔴 保留 Typed 列表原形，**不要在这里压平**：变量编辑器要 名称/值/类型/启用 四项，
    // 压平成 Record 会丢掉三项，且 `collectScopes` 里的 `flattenTyped` 收的是数组
    // （压平是它的职责，只在算作用域那一刻做一次）
    vars: parseVariables(dto.varsJson),
    environments,
    // 当前环境名不与 CRUD 列混存：它属于"本机偏好"，跟着环境列表名走即可，
    // 这里取"第一个环境"作为默认（Bruno 亦如此：新建环境后自动切过去）
    activeEnv: environments[0]?.name ?? '',
    cookies: parseCookies(dto.cookieJson),
    history: parseHistory(dto.historyJson),
    doc: dto.doc ?? '',
    raw: { authJson: dto.authJson ?? null },
    children: [],
    requests: [],
  }
}

/** 请求 DTO → 前端模型 */
export function requestFromDto(dto: RequestInfoDto): ApiRequestModel {
  return {
    id: dto.id,
    groupId: dto.groupId ?? 0,
    name: dto.name ?? '',
    url: dto.url ?? '',
    method: dto.method ?? 0,
    dataFormat: dto.dataFormat ?? 0,
    protocol: dto.protocol ?? 0,
    sort: dto.sort ?? 0,
    headers: normalizeRows(dto.headers),
    params: normalizeRows(dto.params),
    formData: normalizeRows(dto.formData),
    xFormData: normalizeRows(dto.xFormData),
    raw: dto.raw ?? '',
    binaryFile: dto.binaryFile ?? '',
    contentType: '',
    options: parseEngineOptions(dto.optionsJson),
    vars: parseVariables(dto.varsJson),
    auth: parseAuth(dto.authJson),
    doc: dto.doc ?? '',
    rawExtra: { mockJson: dto.mockJson ?? null },
  }
}

/** 参数行归一（缺字段的行也要能渲染，故逐字段兜底） */
function normalizeRows(rows: HeaderParamsDto[] | null | undefined): HeaderParamsDto[] {
  if (!Array.isArray(rows)) return []
  return rows.map((row) => ({
    key: row?.key ?? '',
    value: row?.value ?? '',
    // ⚠️ 默认 true 与 C# `HeaderParamsModel.IsCheck` 的默认值一致；写成 false 会让
    // 旧数据里没带该字段的行在界面上显示为"未勾选"
    isCheck: row?.isCheck !== false,
    valueType: typeof row?.valueType === 'number' ? row.valueType : 1,
    description: row?.description ?? '',
  }))
}

/** 树节点 → 新建/更新用的 DTO（只带要写的列，配合宿主侧 PATCH 语义） */
export function nodeToDto(node: ApiNodeModel): Partial<RequestGroupDto> {
  return {
    id: node.id || undefined,
    name: node.name,
    parentId: node.parentId,
    nodeType: node.nodeType,
    sort: node.sort,
    varsJson: safeStringify(node.vars),
    // 保留未编辑的列：认证配置本轮（Phase A）不做编辑入口，但**不能**把它清空
    authJson: node.raw.authJson,
    envJson: safeStringify(node.environments),
    cookieJson: safeStringify(node.cookies),
    doc: node.doc || null,
    ...auditFields(node.id),
  }
}

/** 请求 → 保存用的 DTO */
export function requestToDto(request: ApiRequestModel): Partial<RequestInfoDto> {
  return {
    id: request.id || undefined,
    groupId: request.groupId,
    name: request.name,
    url: request.url,
    method: request.method,
    dataFormat: request.dataFormat,
    protocol: request.protocol,
    sort: request.sort,
    headers: request.headers,
    params: request.params,
    formData: request.formData,
    xFormData: request.xFormData,
    raw: request.raw,
    binaryFile: request.binaryFile,
    optionsJson: safeStringify(stripDefaultOptions(request.options)),
    varsJson: safeStringify(request.vars),
    doc: request.doc || null,
    // 认证：`kind === 'none'` 且全空时序列化为 null（见 serializeAuth 的注释）；
    // Mock 仍无编辑入口，原样回传**不能**清空
    authJson: serializeAuth(request.auth),
    mockJson: request.rawExtra.mockJson,
    // 审计列按「插入 / 更新」分两种走法，见 auditFields 的注释
    ...auditFields(request.id),
  }
}

/**
 * 审计列：插入与更新必须走不同的分支。
 *
 * 🔴 插入**必须**带 `createTime`：远程库 `CreateTime` 是 `NOT NULL` 且无 DB 默认值，
 * 漏传会以 `0001-01-01` 落库并报 1292（见 `docs/_ledger/07-remote-baseline.md`）。
 *
 * 🔴 更新**绝不能**带 `createTime`：宿主 `AppTable<T>.Update` 是 PATCH 语义
 * （只有 JSON 里真出现的键才写），带上它会把「创建时间」改成「最后保存时间」。
 * 旧实现正是这么干的 —— `ApiClientPageViewModel.cs:481` 在插入与更新两条路径上都
 * 无条件 `request.CreateTime = DateTime.Now`，创建时间被每次保存覆盖
 * （登记于 README §6.50 的缺陷修正表）。本版只在插入时写 `createTime`，
 * 更新时改写 `modifyTime`（这才是修改时间该落的列）。
 *
 * 两处时间都**必须**用本地无时区 ISO：`toISOString()` 是 UTC，落进 `datetime` 会差 8 小时。
 */
function auditFields(id: number): Partial<AuditDto> {
  const now = nowLocalIso()
  return id > 0 ? { modifyTime: now } : { createTime: now, modifyTime: null }
}

/**
 * 引擎选项只存**非缺省**的字段。
 *
 * 为什么：这一列是可空 JSON，全存缺省值会让"用户确认过的默认"和"用户没动过的默认"
 * 无法区分 —— 将来改缺省值时，老数据会固执地用旧缺省。留空即"跟随当前缺省"。
 */
function stripDefaultOptions(options: ApiEngineOptions): ApiEngineOptions {
  const result: ApiEngineOptions = {}
  for (const [key, value] of Object.entries(options) as Array<[keyof ApiEngineOptions, unknown]>) {
    const fallback = DEFAULT_ENGINE_OPTIONS[key]
    if (value !== undefined && value !== null && value !== '' && value !== fallback) {
      ;(result as Record<string, unknown>)[key] = value
    }
  }

  return result
}

/** 资源树装配结果 */
export interface TreeModel {
  /** 顶层节点（`parentId === 0` 且不是全局配置行） */
  roots: ApiNodeModel[]
  /** 全局配置单例行（`nodeType === 3`），不存在时为 `null` */
  globalNode: ApiNodeModel | null
  /** 全部节点（含全局行），用于按 Id 查找 */
  all: ApiNodeModel[]
}

/**
 * 把两张扁平表装配成资源树。
 *
 * 为什么先建 Map 再挂孩子：DTO 的顺序不保证父节点在前，一趟扫描 + 一趟挂载
 * 与顺序无关（旧版是"按 GroupId 过滤请求"的两层写法，没有这个问题，
 * 但四层树必须处理乱序与新加的一层）。
 */
export function buildTree(groups: RequestGroupDto[], requests: RequestInfoDto[]): TreeModel {
  const nodes = groups.map(nodeFromDto)
  const byId = new Map<number, ApiNodeModel>()
  for (const node of nodes) {
    byId.set(node.id, node)
  }

  let globalNode: ApiNodeModel | null = null
  const roots: ApiNodeModel[] = []

  for (const node of nodes) {
    if (node.nodeType === NodeTypeCode.Global) {
      globalNode = node
      continue
    }

    const parent = node.parentId > 0 ? byId.get(node.parentId) : undefined
    if (parent && parent !== node) {
      parent.children.push(node)
    } else {
      // 父节点缺失（被删 / 数据手改）时降级为顶层，而不是让它凭空消失
      roots.push(node)
    }
  }

  for (const node of nodes) {
    node.children.sort((a, b) => a.sort - b.sort || a.id - b.id)
  }

  roots.sort((a, b) => a.sort - b.sort || a.id - b.id)

  for (const dto of requests) {
    const owner = byId.get(dto.groupId)
    if (!owner) continue
    owner.requests.push(requestFromDto(dto))
  }

  for (const node of nodes) {
    node.requests.sort((a, b) => a.sort - b.sort || a.id - b.id)
  }

  return { roots, globalNode, all: nodes }
}

/** 取某节点的祖先链（**从外到内**），用于变量作用域与环境继承 */
export function ancestorsOf(tree: TreeModel, nodeId: number): ApiNodeModel[] {
  const byId = new Map(tree.all.map((node) => [node.id, node]))
  const chain: ApiNodeModel[] = []
  let cursor = byId.get(nodeId)
  const guard = new Set<number>()

  while (cursor && !guard.has(cursor.id)) {
    guard.add(cursor.id)
    chain.unshift(cursor)
    cursor = cursor.parentId > 0 ? byId.get(cursor.parentId) : undefined
  }

  // 全局配置行不在祖先链里（它是独立作用域，由 collectScopes 单独取）
  return chain.filter((node) => node.nodeType !== NodeTypeCode.Global)
}

/** 取某请求所属节点所在的"集合"（用于 Cookie / 历史 / 环境归属） */
export function collectionOf(tree: TreeModel, nodeId: number): ApiNodeModel | null {
  const chain = ancestorsOf(tree, nodeId)
  for (let i = chain.length - 1; i >= 0; i--) {
    if (chain[i].nodeType === NodeTypeCode.Collection) return chain[i]
  }

  // 没有集合层时退到最内层节点（旧数据只有一层文件夹，行为上等价）
  return chain.length > 0 ? chain[chain.length - 1] : null
}

/** 另存为一份请求草稿（`id = 0`，保存时走插入） */
export function cloneRequestDraft(source: ApiRequestModel, groupId: number): ApiRequestModel {
  return {
    ...source,
    id: 0,
    groupId,
    name: `${source.name} 副本`,
    headers: source.headers.map((row) => ({ ...row })),
    params: source.params.map((row) => ({ ...row })),
    formData: source.formData.map((row) => ({ ...row })),
    xFormData: source.xFormData.map((row) => ({ ...row })),
    options: { ...source.options },
    vars: source.vars.map((item) => ({ ...item })),
  }
}

/** 空请求草稿（挂在某节点下） */
export function draftFor(groupId: number): ApiRequestModel {
  return createEmptyRequest(groupId)
}
