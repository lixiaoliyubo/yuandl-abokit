/**
 * OpenAPI / Swagger 解析（纯函数，不碰 DOM 与网络）
 * ----------------------------------------------------------------------------
 * 目标不是"完整实现 OpenAPI 规范"，而是**把一份 spec 变成一张能查的接口清单**：
 *   「这服务有哪些接口、要什么参数、返回什么、有没有鉴权、哪些已废弃」。
 * 因此只抽取阅读时真正会看的部分，遇到不懂的字段就跳过并记一条 notes。
 *
 * ## 同时支持 v2 / v3（这是本文件最大的复杂度来源）
 *
 * | 概念 | Swagger 2.0 | OpenAPI 3.x |
 * |---|---|---|
 * | 服务地址 | `schemes` + `host` + `basePath` | `servers[].url` |
 * | 请求体 | `parameters` 里 `in: 'body'` | 独立 `requestBody.content.<mime>.schema` |
 * | 参数结构 | `type` 平铺在参数上 | `schema.type` 嵌套 |
 * | 响应 | `responses.<code>.schema` | `responses.<code>.content.<mime>.schema` |
 * | 引用 | `#/definitions/X` | `#/components/schemas/X` |
 * | 鉴权定义 | `securityDefinitions` | `components.securitySchemes` |
 *
 * 解析时统一归一成 v3 的形状（`normalizeSchema` 把 v2 的平铺 type 补成 schema），
 * 后续逻辑就只用写一套。
 */

/* -------------------------------------------------------------------------- */
/* 类型                                                                        */
/* -------------------------------------------------------------------------- */

/** 归一后的 schema（只保留展示需要的字段） */
export interface NormalizedSchema {
  /** 类型：object / array / string / integer / number / boolean / null / 未知 */
  type: string
  /** 格式（date-time / int64 / email …） */
  format?: string
  /** 枚举值 */
  enum?: unknown[]
  /** 对象属性 */
  properties?: Record<string, NormalizedSchema>
  /** 必填字段名 */
  required?: string[]
  /** 数组元素 */
  items?: NormalizedSchema
  /** `$ref` 的短名（如 `User`），已解开内容但仍保留名字供显示 */
  ref?: string
  /** 说明 */
  description?: string
  /** 默认值 */
  default?: unknown
  /** 可为 null */
  nullable?: boolean
}

/** 参数（含 body / header / query / path / cookie） */
export interface ApiParameter {
  name: string
  /** 位置：path / query / header / cookie / body / formData */
  location: string
  required: boolean
  /** 归一后的类型描述（一句话） */
  typeText: string
  schema?: NormalizedSchema
  description?: string
  /** 示例值（可能来自 example / default / example 对象） */
  example?: string
}

/** 响应 */
export interface ApiResponse {
  /** 状态码字符串（`200` / `default` / `4XX`） */
  code: string
  description: string
  /** 主要媒体类型（content 的第一个 key） */
  mediaType?: string
  /** 归一后的 schema */
  schema?: NormalizedSchema
  /** 示例（JSON 字符串，格式化过） */
  example?: string
}

/** 一个接口 */
export interface ApiOperation {
  /** 唯一键：`method path` */
  key: string
  method: string
  path: string
  summary: string
  description: string
  tags: string[]
  deprecated: boolean
  operationId?: string
  parameters: ApiParameter[]
  requestBody?: {
    required: boolean
    description?: string
    mediaType?: string
    schema?: NormalizedSchema
    example?: string
  }
  responses: ApiResponse[]
  /** 该接口显式声明的 security（空表示继承全局） */
  security: string[]
}

/** 鉴权方案 */
export interface SecurityScheme {
  name: string
  /** http / apiKey / oauth2 / openIdConnect / basic(v2) */
  type: string
  /** 一句话描述（如 `Bearer`、`Header: X-API-Key`） */
  detail: string
}

/** 解析结果 */
/**
 * 没有 tags 的接口归到的分组名。
 *
 * 页面上要把它显示成「未分组」，生成器落盘时要换成中性词 `untagged`，
 * 所以集中在这里定义，别在两处各写一遍字面量。
 */
export const UNTAGGED_TAG = '（未分组）'

export interface OpenApiDocument {
  /** 规范版本（`2.0` / `3.0.3` …） */
  version: string
  title: string
  description: string
  /** 服务地址列表 */
  servers: string[]
  /** 接口列表（按 tags → path 排序） */
  operations: ApiOperation[]
  /** 全部 tag（按出现顺序） */
  tags: string[]
  /** 鉴权方案 */
  securitySchemes: SecurityScheme[]
  /** 全局 security 引用名 */
  globalSecurity: string[]
  /** 组件 schema 名 → 归一结果（供展开查看） */
  components: Record<string, NormalizedSchema>
  /** 解析过程中的提示（未支持的字段、坏引用等） */
  notes: string[]
  /** 统计 */
  stats: {
    operations: number
    byMethod: Record<string, number>
    deprecated: number
  }
}

/* -------------------------------------------------------------------------- */
/* 小工具                                                                      */
/* -------------------------------------------------------------------------- */

const HTTP_METHODS = ['get', 'post', 'put', 'patch', 'delete', 'head', 'options', 'trace'] as const

/** 判断是否记录。 */
function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

/** 返回字符串。 */
function asString(value: unknown): string {
  return typeof value === 'string' ? value : ''
}

/** 返回数组。 */
function asArray(value: unknown): unknown[] {
  return Array.isArray(value) ? value : []
}

/** `$ref` 的短名：`#/components/schemas/User` → `User` */
function refName(ref: string): string {
  const parts = ref.split('/')
  return parts[parts.length - 1] ?? ref
}

/** JSON 美化（失败就原样返回） */
function prettyJson(value: unknown): string {
  try {
    return JSON.stringify(value, null, 2)
  } catch {
    return String(value)
  }
}

/* -------------------------------------------------------------------------- */
/* schema 归一                                                                 */
/* -------------------------------------------------------------------------- */

/**
 * 把 schema 归一成 {@link NormalizedSchema}。
 *
 * @param raw       原始 schema（v2 的平铺写法也能吃）
 * @param root      整份文档的根（用于解 `$ref`）
 * @param depth     递归深度（防循环引用无限展开）
 * @param seenRefs  当前路径上已展开的引用名（再遇到就停，只留名字）
 */
function normalizeSchema(
  raw: unknown,
  root: unknown,
  depth = 0,
  seenRefs: string[] = [],
): NormalizedSchema | undefined {
  if (!isRecord(raw)) {
    return undefined
  }

  // $ref：解开一次，保留名字
  const ref = asString(raw.$ref)
  if (ref) {
    const name = refName(ref)
    if (seenRefs.includes(name) || depth > 6) {
      return { type: 'object', ref: name, description: '（递归引用，已折叠）' }
    }
    const target = resolvePointer(root, ref)
    const inner = normalizeSchema(target, root, depth + 1, [...seenRefs, name])
    return { ...(inner ?? { type: 'unknown' }), ref: name }
  }

  // allOf：合并成一个对象（只合 properties/required，够读）
  if (Array.isArray(raw.allOf)) {
    const merged: NormalizedSchema = { type: 'object', properties: {}, required: [] }
    for (const part of raw.allOf) {
      const normalized = normalizeSchema(part, root, depth + 1, seenRefs)
      if (!normalized) {
        continue
      }
      if (normalized.properties) {
        Object.assign(merged.properties!, normalized.properties)
      }
      if (normalized.required) {
        merged.required!.push(...normalized.required)
      }
      if (normalized.description && !merged.description) {
        merged.description = normalized.description
      }
    }
    if (raw.description) {
      merged.description = asString(raw.description)
    }
    if (merged.required!.length === 0) {
      delete merged.required
    }
    if (Object.keys(merged.properties!).length === 0) {
      delete merged.properties
      merged.type = 'unknown'
    }
    return merged
  }

  // oneOf / anyOf：取第一支作为"主类型"，其余在描述里列出
  const union = Array.isArray(raw.oneOf) ? raw.oneOf : Array.isArray(raw.anyOf) ? raw.anyOf : null
  if (union && union.length > 0) {
    const first = normalizeSchema(union[0], root, depth + 1, seenRefs) ?? { type: 'unknown' }
    const names = union.map((item) => {
      if (isRecord(item) && typeof item.$ref === 'string') {
        return refName(item.$ref)
      }
      return isRecord(item) ? asString(item.type) || '?' : '?'
    })
    return { ...first, description: [first.description, `可选类型：${names.join(' / ')}`].filter(Boolean).join('；') }
  }

  // v2 的平铺写法：type 直接在参数对象上；或 v3 的 schema.type
  const nested = isRecord(raw.schema) ? normalizeSchema(raw.schema, root, depth + 1, seenRefs) : undefined
  const rawType = asString(raw.type) || nested?.type || 'unknown'
  const result: NormalizedSchema = { type: rawType }

  const format = asString(raw.format) || nested?.format
  if (format) {
    result.format = format
  }
  if (Array.isArray(raw.enum)) {
    result.enum = raw.enum
  }
  if ('default' in raw) {
    result.default = raw.default
  }
  if (raw.nullable === true) {
    result.nullable = true
  }
  const description = asString(raw.description) || nested?.description
  if (description) {
    result.description = description
  }

  const props = isRecord(raw.properties) ? raw.properties : nested?.properties
  if (props) {
    result.properties = {}
    for (const [key, value] of Object.entries(props)) {
      const child = normalizeSchema(value, root, depth + 1, seenRefs)
      if (child) {
        result.properties[key] = child
      }
    }
    if (Array.isArray(raw.required)) {
      result.required = raw.required.filter((item): item is string => typeof item === 'string')
    } else if (nested?.required) {
      result.required = nested.required
    }
  } else if (rawType === 'array') {
    result.items = normalizeSchema(raw.items, root, depth + 1, seenRefs)
  } else if (nested?.items) {
    result.items = nested.items
  }

  return result
}

/** 解 `#/a/b/c` 这种 JSON Pointer 引用（只支持文档内引用） */
function resolvePointer(root: unknown, pointer: string): unknown {
  if (!pointer.startsWith('#')) {
    return undefined
  }
  const segments = pointer
    .slice(1)
    .split('/')
    .filter((segment) => segment.length > 0)
    .map((segment) => segment.replace(/~1/g, '/').replace(/~0/g, '~'))
  let current: unknown = root
  for (const segment of segments) {
    if (!isRecord(current)) {
      return undefined
    }
    current = current[segment]
  }
  return current
}

/* -------------------------------------------------------------------------- */
/* 类型描述（给表格用的一行文本）                                                */
/* -------------------------------------------------------------------------- */

/** 把归一后的 schema 压成一句话：`object{id, name, tags[]}` / `array<string>` / `string(date-time)` */
export function describeSchema(schema: NormalizedSchema | undefined, depth = 0): string {
  if (!schema) {
    return '—'
  }
  const prefix = schema.ref ? `${schema.ref} ` : ''
  if (schema.enum && schema.enum.length > 0 && schema.enum.length <= 8) {
    return `${prefix}${schema.type}(${schema.enum.map((item) => JSON.stringify(item)).join(' | ')})`
  }
  if (schema.type === 'array') {
    return `${prefix}array<${describeSchema(schema.items, depth + 1)}>`
  }
  if (schema.type === 'object' && schema.properties) {
    const keys = Object.keys(schema.properties)
    if (depth >= 1 || keys.length === 0) {
      return `${prefix}object{${keys.length} 字段}`
    }
    return `${prefix}object{${keys.slice(0, 6).join(', ')}${keys.length > 6 ? ', …' : ''}}`
  }
  return `${prefix}${schema.type}${schema.format ? `(${schema.format})` : ''}`
}

/* -------------------------------------------------------------------------- */
/* 主解析                                                                      */
/* -------------------------------------------------------------------------- */

/**
 * 解析一份 OpenAPI / Swagger 文档。
 *
 * @param doc 已 `JSON.parse` 或 `yaml.load` 得到的对象
 */
export function parseOpenApi(doc: unknown): OpenApiDocument {
  const notes: string[] = []
  if (!isRecord(doc)) {
    throw new Error('文档根节点必须是对象（JSON / YAML 的顶层 map）')
  }
  if (!isRecord(doc.paths)) {
    throw new Error('缺少 paths 字段 —— 这看起来不是一份 OpenAPI / Swagger 文档')
  }

  const isV2 = asString(doc.swagger).startsWith('2')
  const version = isV2 ? asString(doc.swagger) : asString(doc.openapi)
  const info = isRecord(doc.info) ? doc.info : {}

  // 服务地址
  const servers: string[] = []
  if (isV2) {
    const host = asString(doc.host)
    const basePath = asString(doc.basePath)
    const schemes = asArray(doc.schemes).filter((item): item is string => typeof item === 'string')
    if (host) {
      for (const scheme of schemes.length > 0 ? schemes : ['http']) {
        servers.push(`${scheme}://${host}${basePath}`)
      }
    } else if (basePath) {
      servers.push(basePath)
    }
  } else {
    for (const server of asArray(doc.servers)) {
      if (isRecord(server) && typeof server.url === 'string') {
        servers.push(server.url)
      }
    }
  }

  // 组件 schema
  const componentsRaw = isRecord(doc.components) ? doc.components : {}
  const schemasRaw = isRecord(componentsRaw.schemas)
    ? componentsRaw.schemas
    : isRecord(doc.definitions)
      ? doc.definitions
      : {}
  const components: Record<string, NormalizedSchema> = {}
  for (const [name, value] of Object.entries(schemasRaw)) {
    const normalized = normalizeSchema(value, doc, 0, [name])
    if (normalized) {
      components[name] = normalized
    }
  }

  // 鉴权方案
  const securitySchemes: SecurityScheme[] = []
  const schemesRaw = isRecord(componentsRaw.securitySchemes)
    ? componentsRaw.securitySchemes
    : isRecord(doc.securityDefinitions)
      ? doc.securityDefinitions
      : {}
  for (const [name, value] of Object.entries(schemesRaw)) {
    if (!isRecord(value)) {
      continue
    }
    const type = asString(value.type) || 'unknown'
    let detail = ''
    if (type === 'http') {
      detail = `HTTP ${asString(value.scheme) || '?'}${value.bearerFormat ? ` / ${asString(value.bearerFormat)}` : ''}`
    } else if (type === 'apiKey') {
      detail = `${asString(value.in) || 'header'}: ${asString(value.name) || '?'}`
    } else if (type === 'oauth2') {
      const flows = isRecord(value.flows) ? Object.keys(value.flows) : []
      detail = flows.length > 0 ? `OAuth2（${flows.join(', ')}）` : 'OAuth2'
    } else if (type === 'basic') {
      detail = 'HTTP Basic'
    } else if (type === 'openIdConnect') {
      detail = asString(value.openIdConnectUrl) || 'OpenID Connect'
    }
    securitySchemes.push({ name, type, detail })
  }

  // 全局 security
  const globalSecurity = readSecurityNames(doc.security)

  // 接口
  const operations: ApiOperation[] = []
  const tagOrder: string[] = []
  const byMethod: Record<string, number> = {}
  let deprecatedCount = 0

  for (const [path, pathItem] of Object.entries(doc.paths as Record<string, unknown>)) {
    if (!isRecord(pathItem)) {
      continue
    }
    // path 级别的 parameters 会被每个 operation 继承（v2/v3 同规则）
    const pathParams = asArray(pathItem.parameters)

    for (const method of HTTP_METHODS) {
      const raw = pathItem[method]
      if (!isRecord(raw)) {
        continue
      }
      byMethod[method] = (byMethod[method] ?? 0) + 1

      const tags = asArray(raw.tags)
        .filter((item): item is string => typeof item === 'string')
        .concat(asArray(raw.tags).length === 0 ? [UNTAGGED_TAG] : [])
      for (const tag of tags) {
        if (!tagOrder.includes(tag)) {
          tagOrder.push(tag)
        }
      }

      const parameters = [...pathParams, ...asArray(raw.parameters)]
        .map((item) => parseParameter(item, doc, isV2))
        .filter((item): item is ApiParameter => item !== null)

      // v2 的 body 参数 → requestBody
      let requestBody: ApiOperation['requestBody']
      const bodyParamIndex = parameters.findIndex((item) => item.location === 'body')
      if (bodyParamIndex >= 0) {
        const body = parameters.splice(bodyParamIndex, 1)[0]
        requestBody = {
          required: body.required,
          description: body.description,
          mediaType: 'application/json',
          schema: body.schema,
          example: body.example,
        }
      }

      // v3 的 requestBody
      if (!requestBody && isRecord(raw.requestBody)) {
        const content = isRecord(raw.requestBody.content) ? raw.requestBody.content : {}
        const [mediaType, mediaValue] = firstEntry(content)
        const media = isRecord(mediaValue) ? mediaValue : {}
        requestBody = {
          required: raw.requestBody.required === true,
          description: asString(raw.requestBody.description) || undefined,
          mediaType: mediaType ?? undefined,
          schema: normalizeSchema(media.schema, doc),
          example: readExample(media),
        }
      }

      const responses = parseResponses(raw.responses, doc, isV2)
      const deprecated = raw.deprecated === true
      if (deprecated) {
        deprecatedCount++
      }

      operations.push({
        key: `${method.toUpperCase()} ${path}`,
        method: method.toUpperCase(),
        path,
        summary: asString(raw.summary),
        description: asString(raw.description),
        tags,
        deprecated,
        operationId: asString(raw.operationId) || undefined,
        parameters,
        requestBody,
        responses,
        security: readSecurityNames(raw.security),
      })
    }
  }

  if (isV2) {
    notes.push('检测到 Swagger 2.0 文档：已把 body 参数与 definitions 归一，显示口径同 OpenAPI 3。')
  }
  if (operations.length === 0) {
    notes.push('paths 里没有任何接口（检查是否只写了 components / definitions）。')
  }

  return {
    version,
    title: asString(info.title) || '（未命名）',
    description: asString(info.description),
    servers,
    operations,
    tags: tagOrder,
    securitySchemes,
    globalSecurity,
    components,
    notes,
    stats: {
      operations: operations.length,
      byMethod,
      deprecated: deprecatedCount,
    },
  }
}

/** 读 `security: [{ bearerAuth: [] }]` 里的方案名 */
function readSecurityNames(raw: unknown): string[] {
  const list = asArray(raw)
  const names: string[] = []
  for (const item of list) {
    if (isRecord(item)) {
      names.push(...Object.keys(item))
    }
  }
  return names
}

/** 返回首个条目。 */
function firstEntry(record: Record<string, unknown>): [string, unknown] | [undefined, undefined] {
  const keys = Object.keys(record)
  if (keys.length === 0) {
    return [undefined, undefined]
  }
  return [keys[0], record[keys[0]]]
}

/** 从媒体类型对象里取示例（`example` 优先，其次 `examples` 的第一个 value） */
function readExample(media: Record<string, unknown>): string | undefined {
  if ('example' in media) {
    return typeof media.example === 'string' ? media.example : prettyJson(media.example)
  }
  if (isRecord(media.examples)) {
    const [, value] = firstEntry(media.examples)
    if (isRecord(value) && 'value' in value) {
      return typeof value.value === 'string' ? value.value : prettyJson(value.value)
    }
    if (value !== undefined) {
      return typeof value === 'string' ? value : prettyJson(value)
    }
  }
  return undefined
}

/** 解析 Parameter。 */
function parseParameter(raw: unknown, root: unknown, isV2: boolean): ApiParameter | null {
  if (!isRecord(raw)) {
    return null
  }
  // v2 允许 { $ref: '#/parameters/X' }
  if (typeof raw.$ref === 'string') {
    const target = resolvePointer(root, raw.$ref)
    return parseParameter(target, root, isV2)
  }
  const name = asString(raw.name) || '?'
  const location = asString(raw.in) || (isV2 ? 'query' : 'query')
  const schema = normalizeSchema(isV2 ? raw : raw.schema ?? raw, root)
  let example: string | undefined
  if ('example' in raw) {
    example = typeof raw.example === 'string' ? raw.example : prettyJson(raw.example)
  } else if (schema && 'default' in schema) {
    example = typeof schema.default === 'string' ? schema.default : prettyJson(schema.default)
  }
  return {
    name,
    location,
    required: raw.required === true || location === 'path',
    typeText: describeSchema(schema),
    schema,
    description: asString(raw.description) || undefined,
    example,
  }
}

/** 解析 Responses。 */
function parseResponses(raw: unknown, root: unknown, isV2: boolean): ApiResponse[] {
  if (!isRecord(raw)) {
    return []
  }
  const list: ApiResponse[] = []
  for (const [code, value] of Object.entries(raw)) {
    if (!isRecord(value)) {
      continue
    }
    // v2
    if (isV2) {
      const schema = normalizeSchema(value.schema, root)
      list.push({
        code,
        description: asString(value.description),
        mediaType: schema ? 'application/json' : undefined,
        schema,
        example: 'examples' in value && isRecord(value.examples) ? readExample({ examples: value.examples }) : undefined,
      })
      continue
    }
    // v3
    const content = isRecord(value.content) ? value.content : {}
    const [mediaType, mediaValue] = firstEntry(content)
    const media = isRecord(mediaValue) ? mediaValue : {}
    list.push({
      code,
      description: asString(value.description),
      mediaType: mediaType ?? undefined,
      schema: normalizeSchema(media.schema, root),
      example: readExample(media),
    })
  }
  // 2xx 在前，default 最后
  return list.sort((a, b) => {
    const rank = (code: string) => (code === 'default' ? 999 : Number.parseInt(code, 10) || 500)
    return rank(a.code) - rank(b.code)
  })
}

/* -------------------------------------------------------------------------- */
/* 导出便利函数                                                                */
/* -------------------------------------------------------------------------- */

/** 为 cURL 生成一条可复制命令（够用于联调） */
export function toCurl(doc: OpenApiDocument, operation: ApiOperation, baseUrl?: string): string {
  const base = (baseUrl || doc.servers[0] || '').replace(/\/$/, '')
  const url = `${base}${operation.path}`
  const lines: string[] = [`curl -X ${operation.method} '${url}'`]

  for (const param of operation.parameters) {
    if (param.location === 'header') {
      lines.push(`  -H '${param.name}: <${param.typeText}>'`)
    }
  }
  if (operation.requestBody) {
    lines.push(`  -H 'Content-Type: ${operation.requestBody.mediaType ?? 'application/json'}'`)
    lines.push(`  -d '${operation.requestBody.example ?? sampleFromSchema(operation.requestBody.schema)}'`)
  }
  return lines.join(' \\\n')
}

/** 从 schema 生成一个示例 JSON（用于 cURL / 文档） */
export function sampleFromSchema(schema: NormalizedSchema | undefined, depth = 0): string {
  if (!schema || depth > 4) {
    return '{}'
  }
  if (schema.enum && schema.enum.length > 0) {
    return JSON.stringify(schema.enum[0])
  }
  if ('default' in schema && schema.default !== undefined) {
    return JSON.stringify(schema.default)
  }
  switch (schema.type) {
    case 'object': {
      if (!schema.properties) {
        return '{}'
      }
      const entries = Object.entries(schema.properties).map(([key, value]) => {
        return `  "${key}": ${sampleFromSchema(value, depth + 1)}`
      })
      return `{\n${entries.join(',\n')}\n}`
    }
    case 'array':
      return `[${sampleFromSchema(schema.items, depth + 1)}]`
    case 'integer':
    case 'number':
      return '0'
    case 'boolean':
      return 'false'
    case 'string':
      if (schema.format === 'date-time') {
        return '"2024-01-01T00:00:00Z"'
      }
      if (schema.format === 'date') {
        return '"2024-01-01"'
      }
      if (schema.format === 'uuid') {
        return '"00000000-0000-0000-0000-000000000000"'
      }
      return '""'
    default:
      return 'null'
  }
}

/* -------------------------------------------------------------------------- */
/* 示例文档                                                                    */
/* -------------------------------------------------------------------------- */

export const DEMO_OPENAPI_YAML = `openapi: 3.0.3
info:
  title: 用户服务 API
  description: 演示用的最小可用 spec
  version: 1.2.0
servers:
  - url: https://api.example.com/v1
security:
  - bearerAuth: []
paths:
  /users:
    get:
      tags: [用户]
      summary: 分页查询用户
      parameters:
        - name: page
          in: query
          schema: { type: integer, default: 1 }
        - name: size
          in: query
          schema: { type: integer, default: 20, maximum: 100 }
        - name: keyword
          in: query
          description: 按昵称模糊匹配
          schema: { type: string }
      responses:
        '200':
          description: OK
          content:
            application/json:
              schema:
                type: object
                properties:
                  total: { type: integer }
                  items:
                    type: array
                    items: { $ref: '#/components/schemas/User' }
    post:
      tags: [用户]
      summary: 创建用户
      requestBody:
        required: true
        content:
          application/json:
            schema: { $ref: '#/components/schemas/UserInput' }
      responses:
        '201':
          description: 已创建
          content:
            application/json:
              schema: { $ref: '#/components/schemas/User' }
        '400':
          description: 参数错误
  /users/{id}:
    delete:
      tags: [用户]
      summary: 删除用户
      deprecated: true
      parameters:
        - name: id
          in: path
          required: true
          schema: { type: integer, format: int64 }
      responses:
        '204':
          description: 已删除
components:
  securitySchemes:
    bearerAuth:
      type: http
      scheme: bearer
      bearerFormat: JWT
  schemas:
    User:
      type: object
      required: [id, name]
      properties:
        id: { type: integer, format: int64 }
        name: { type: string, description: 昵称 }
        email: { type: string, format: email }
        role: { type: string, enum: [admin, member] }
        createdAt: { type: string, format: date-time }
    UserInput:
      type: object
      required: [name]
      properties:
        name: { type: string }
        email: { type: string, format: email }
        role: { type: string, enum: [admin, member] }
`

export const DEMO_SWAGGER_V2_JSON = JSON.stringify(
  {
    swagger: '2.0',
    info: { title: '订单服务（Swagger 2.0 示例）', version: '0.9.0' },
    host: 'order.example.com',
    basePath: '/api',
    schemes: ['https'],
    paths: {
      '/orders': {
        post: {
          tags: ['订单'],
          summary: '下单',
          parameters: [
            { name: 'X-Tenant', in: 'header', type: 'string', required: true },
            {
              name: 'body',
              in: 'body',
              required: true,
              schema: { $ref: '#/definitions/OrderInput' },
            },
          ],
          responses: {
            200: { description: '成功', schema: { $ref: '#/definitions/Order' } },
            409: { description: '库存不足' },
          },
        },
      },
    },
    definitions: {
      OrderInput: {
        type: 'object',
        required: ['skuId', 'count'],
        properties: {
          skuId: { type: 'string' },
          count: { type: 'integer', minimum: 1 },
        },
      },
      Order: {
        type: 'object',
        properties: {
          id: { type: 'string' },
          status: { type: 'string', enum: ['pending', 'paid', 'shipped'] },
        },
      },
    },
  },
  null,
  2,
)
