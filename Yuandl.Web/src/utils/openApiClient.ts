/**
 * OpenAPI → TypeScript 客户端代码生成（纯函数）
 * ----------------------------------------------------------------------------
 * 输入是 `utils/openapi.ts` 已经归一好的 `OpenApiDocument`（v2 / v3 都吃），
 * 输出两段可直接落盘的代码：
 *
 * - `types.ts`：组件 schema → `export interface`，外加每个接口自己的
 *   `<Fn>Request` / `<Fn>Response`（内联对象不内联进函数签名，单独命名才好复用）。
 * - `client.ts`：每个 operation → 一个函数，**路径参数是位置参数，其余全进 `options`**。
 *
 * ## 为什么签名统一成 `(pathParams, options?)`
 *
 * 直觉写法是「query 拆成一个个参数」，但 OpenAPI 里 query / header / body 的
 * 组合千变万化，拆参数会让同名冲突（一个接口里 `id` 既是 path 又是 query 这种烂设计
 * 现实里真的有）。统一进 `options` 之后：
 * 生成器逻辑只有一条路径、不会因为某个接口长得怪就吐出非法 TS；
 * 调用侧也只多一层 `{ query: { ... } }`，换来的是**所有接口手感一致**。
 *
 * ## 命名
 *
 * 优先用 `operationId`（后端写的名字通常最准），没有就按 `method + path` 造
 * （`GET /users/{id}/posts` → `getUsersIdPosts`）。重名时追加方法名去冲突 ——
 * 生成出来的代码必须能编译，重名是最常见的翻车点。
 */

import type { ApiOperation, ApiParameter, ApiResponse, NormalizedSchema, OpenApiDocument } from './openapi'

/* -------------------------------------------------------------------------- */
/* 类型                                                                        */
/* -------------------------------------------------------------------------- */

/** 生成选项 */
export interface OpenApiClientOptions {
  /** 基础地址（空 = 用 spec 里的 servers[0]） */
  baseUrl: string
  /** 客户端形态：axios / fetch */
  client: 'axios' | 'fetch'
  /** 是否把响应 / 请求体也生成命名类型 */
  namedPayloads: boolean
  /** interface 名字前缀（如 `I`） */
  prefix: string
  /** 是否包含 deprecated 接口 */
  includeDeprecated: boolean
  /** 是否按 tag 分组加注释分隔 */
  groupByTags: boolean
  /** axios 实例变量名 */
  httpVar: string
  /** fetch 模式下的包装函数名 */
  fetchFn: string
}

/** 生成结果 */
export interface OpenApiClientResult {
  /** types.ts 内容 */
  types: string
  /** client.ts 内容 */
  client: string
  /** 统计 */
  stats: {
    interfaces: number
    operations: number
    functions: number
    skipped: number
  }
  /** 提示（跳过 / 命名冲突等） */
  notes: string[]
}

/**
 * 没有 tags 的接口在 `openapi.ts` 里被归到的占位分组名。
 *
 * 🔴 必须与 `openapi.ts` 的 `UNTAGGED_TAG` 一致。这里之所以不 import：
 * 生成器要保持「只有类型依赖」，落盘注释不跟着界面语言走（换成英文 `untagged`）。
 */
const UNTAGGED_PLACEHOLDER = '（未分组）'

/** 默认选项 */
export const DEFAULT_CLIENT_OPTIONS: OpenApiClientOptions = {
  baseUrl: '',
  client: 'axios',
  namedPayloads: true,
  prefix: '',
  includeDeprecated: false,
  groupByTags: true,
  httpVar: 'http',
  fetchFn: 'request',
}

/* -------------------------------------------------------------------------- */
/* 小工具                                                                      */
/* -------------------------------------------------------------------------- */

/** TS 保留字（用作函数名时要避开） */
const RESERVED = new Set([
  'break', 'case', 'catch', 'class', 'const', 'continue', 'debugger', 'default', 'delete',
  'do', 'else', 'enum', 'export', 'extends', 'false', 'finally', 'for', 'function', 'if',
  'import', 'in', 'instanceof', 'new', 'null', 'return', 'super', 'switch', 'this', 'throw',
  'true', 'try', 'typeof', 'var', 'void', 'while', 'with', 'as', 'implements', 'interface',
  'let', 'package', 'private', 'protected', 'public', 'static', 'yield', 'any', 'boolean',
  'number', 'string', 'symbol', 'type', 'from', 'of',
])

/** 是否是合法标识符 */
export function isValidIdentifier(name: string): boolean {
  return /^[A-Za-z_$][A-Za-z0-9_$]*$/.test(name)
}

/** 把任意文本变成 PascalCase 标识符 */
export function toPascalCase(text: string): string {
  const parts = text
    .replace(/[^A-Za-z0-9]+/g, ' ')
    .trim()
    .split(/\s+/)
    .filter((part) => part.length > 0)

  const joined = parts.map((part) => part.charAt(0).toUpperCase() + part.slice(1)).join('')
  if (!joined) {
    return 'Generated'
  }

  return /^\d/.test(joined) ? `T${joined}` : joined
}

/** 把任意文本变成 camelCase 标识符 */
export function toCamelCase(text: string): string {
  const pascal = toPascalCase(text)
  const camel = pascal.charAt(0).toLowerCase() + pascal.slice(1)
  return RESERVED.has(camel) ? `${camel}Value` : camel
}

/** 路径 → 函数名片段（`/users/{id}/posts` → `UsersIdPosts`） */
export function pathToName(path: string): string {
  return toPascalCase(path.replace(/[{}]/g, '').replace(/\//g, ' '))
}

/** 属性名按需加引号 */
export function quoteProp(name: string): string {
  return isValidIdentifier(name) ? name : JSON.stringify(name)
}

/** 转义注释里的 `*\/`，避免提前闭合 */
function commentText(text: string): string {
  return text.replace(/\*\//g, '*\\/').replace(/\s+/g, ' ').trim()
}

/** 生成 JSDoc 注释（没有内容返回空串） */
function jsdoc(text: string, indent: string): string {
  const clean = commentText(text)
  if (!clean) {
    return ''
  }

  const single = clean.length <= 72 && !clean.includes('\n')
  return single ? `${indent}/** ${clean} */\n` : `${indent}/**\n${indent} * ${clean}\n${indent} */\n`
}

/* -------------------------------------------------------------------------- */
/* schema → TS 类型                                                            */
/* -------------------------------------------------------------------------- */

/** 类型名映射上下文 */
interface TypeContext {
  prefix: string
  /** 已生成的 interface（名字 → 代码），生成顺序即输出顺序 */
  interfaces: Map<string, string>
  /** 命名冲突记录 */
  notes: string[]
  /** 匿名对象计数（用于起名） */
  anonymous: number
}

/** 引用名（带前缀） */
function refName(context: TypeContext, ref: string): string {
  return `${context.prefix}${toPascalCase(ref)}`
}

/**
 * 把归一后的 schema 变成 TS 类型表达式。
 *
 * @param schema 归一 schema
 * @param context 上下文
 * @param indent 缩进（内联对象换行用）
 * @param depth 递归深度（防御自引用）
 */
export function tsType(
  schema: NormalizedSchema | undefined,
  context: TypeContext,
  indent = '  ',
  depth = 0,
): string {
  if (!schema) {
    return 'unknown'
  }

  if (depth > 8) {
    return 'unknown'
  }

  if (schema.ref) {
    return refName(context, schema.ref)
  }

  if (schema.enum && schema.enum.length > 0) {
    const literals = schema.enum
      .map((value) => (typeof value === 'string' ? JSON.stringify(value) : String(value)))
      .filter((value) => value !== 'undefined')
    if (literals.length > 0 && literals.length <= 24) {
      return literals.join(' | ')
    }
  }

  const base = (() => {
    switch (schema.type) {
      case 'string':
        return 'string'
      case 'integer':
      case 'number':
        return 'number'
      case 'boolean':
        return 'boolean'
      case 'null':
        return 'null'
      case 'array': {
        const inner = tsType(schema.items, context, indent, depth + 1)
        return /[|&\s]/.test(inner) && !inner.endsWith('[]') ? `(${inner})[]` : `${inner}[]`
      }
      case 'object': {
        const properties = schema.properties ?? {}
        const names = Object.keys(properties)
        if (names.length === 0) {
          return 'Record<string, unknown>'
        }

        const required = new Set(schema.required ?? [])
        const lines = names.map((name) => {
          const prop = properties[name]
          const optional = required.has(name) ? '' : '?'
          const doc = prop?.description ? jsdoc(prop.description, `${indent}  `) : ''
          return `${doc}${indent}  ${quoteProp(name)}${optional}: ${tsType(prop, context, `${indent}  `, depth + 1)}`
        })

        return `{\n${lines.join('\n')}\n${indent}}`
      }
      default:
        return 'unknown'
    }
  })()

  return schema.nullable && base !== 'null' && base !== 'unknown' ? `${base} | null` : base
}

/* -------------------------------------------------------------------------- */
/* 生成 interface                                                              */
/* -------------------------------------------------------------------------- */

/**
 * 新增一个 interface（重名则追加数字后缀）。
 *
 * 🔴 `build` 必须接收**最终名字**再拼代码：先算 body 再改名会出现
 * 「声明叫 `Pet2`、引用叫 `Pet`」的静默错位，编译能过但类型是错的。
 */
function addInterface(
  context: TypeContext,
  name: string,
  build: (finalName: string) => string,
): string {
  let finalName = name
  let index = 2
  while (context.interfaces.has(finalName)) {
    finalName = `${name}${index}`
    index++
  }

  if (finalName !== name) {
    context.notes.push(`rename:${name}->${finalName}`)
  }

  context.interfaces.set(finalName, build(finalName))
  return finalName
}

/** 把组件 schema 生成为 interface */
function generateInterfaces(doc: OpenApiDocument, context: TypeContext): void {
  const entries = Object.entries(doc.components ?? {})
  for (const [name, schema] of entries) {
    const interfaceName = refName(context, name)
    const props = schema.properties ?? {}
    const names = Object.keys(props)

    if (names.length === 0) {
      // 非对象组件（如 type: string 的枚举）用 type 别名更准
      const alias = tsType({ ...schema, ref: undefined }, context, '  ')
      addInterface(context, interfaceName, (finalName) => `export type ${finalName} = ${alias}\n`)
      continue
    }

    const required = new Set(schema.required ?? [])
    const lines = names.map((propName) => {
      const prop = props[propName]
      const optional = required.has(propName) ? '' : '?'
      const doc = prop?.description ? jsdoc(prop.description, '  ') : ''
      return `${doc}  ${quoteProp(propName)}${optional}: ${tsType(prop, context, '  ')}`
    })

    const head = schema.description ? jsdoc(schema.description, '') : ''
    addInterface(
      context,
      interfaceName,
      (finalName) => `${head}export interface ${finalName} {\n${lines.join('\n')}\n}\n`,
    )
  }
}

/** 把内联对象命名成独立 interface 并返回名字 */
function namedPayload(
  context: TypeContext,
  baseName: string,
  schema: NormalizedSchema | undefined,
  enabled: boolean,
): string {
  if (!schema) {
    return 'unknown'
  }

  if (schema.ref) {
    return refName(context, schema.ref)
  }

  const isPlainObject = schema.type === 'object' && (schema.properties ?? {}) && Object.keys(schema.properties ?? {}).length > 0
  if (!enabled || !isPlainObject) {
    return tsType(schema, context)
  }

  const name = toPascalCase(baseName)
  const props = schema.properties ?? {}
  const required = new Set(schema.required ?? [])
  const lines = Object.keys(props).map((propName) => {
    const prop = props[propName]
    const optional = required.has(propName) ? '' : '?'
    const doc = prop?.description ? jsdoc(prop.description, '  ') : ''
    return `${doc}  ${quoteProp(propName)}${optional}: ${tsType(prop, context, '  ')}`
  })

  return addInterface(
    context,
    `${context.prefix}${name}`,
    (finalName) => `export interface ${finalName} {\n${lines.join('\n')}\n}\n`,
  )
}

/* -------------------------------------------------------------------------- */
/* 生成函数                                                                    */
/* -------------------------------------------------------------------------- */

/** 每个 operation 的生成产物 */
interface OperationPlan {
  operation: ApiOperation
  name: string
  pathParams: ApiParameter[]
  queryParams: ApiParameter[]
  headerParams: ApiParameter[]
  bodyType: string
  responseType: string
}

/** 找「成功的响应」（优先 200，其次 2xx，最后 default） */
export function pickSuccessResponse(operation: ApiOperation): ApiResponse | undefined {
  const list = operation.responses ?? []
  return (
    list.find((item) => item.code === '200') ??
    list.find((item) => /^2\d\d$/.test(item.code)) ??
    list.find((item) => item.code === '2XX') ??
    list.find((item) => item.code === 'default')
  )
}

/** 生成一个函数的代码 */
function renderFunction(plan: OperationPlan, options: OpenApiClientOptions): string {
  const { operation, name } = plan
  const args = plan.pathParams.map((param) => `${toCamelCase(param.name)}: string`)
  const optionLines: string[] = []

  // query 参数类型里若出现对组件的引用，用只读上下文解析（不新增 interface）
  const queryContext: TypeContext = { prefix: options.prefix, interfaces: new Map(), notes: [], anonymous: 0 }

  if (plan.queryParams.length > 0) {
    const queryLines = plan.queryParams.map((param) => {
      const optional = param.required ? '' : '?'
      const type = param.schema ? tsType(param.schema, queryContext, '    ') : 'string'
      const doc = param.description ? jsdoc(param.description, '    ') : ''
      return `${doc}    ${quoteProp(toCamelCase(param.name))}${optional}: ${type}`
    })
    optionLines.push(`  query${plan.queryParams.some((param) => param.required) ? '' : '?'}: {\n${queryLines.join('\n')}\n  }`)
  }

  if (plan.bodyType !== 'unknown') {
    optionLines.push(`  body${operation.requestBody?.required ? '' : '?'}: ${plan.bodyType}`)
  }

  if (plan.headerParams.length > 0 || plan.bodyType !== 'unknown' || plan.queryParams.length > 0) {
    optionLines.push('  headers?: Record<string, string>')
  }

  if (optionLines.length > 0) {
    args.push(`options${optionLines.some((line) => !line.includes('?')) ? '' : '?'}: {\n${optionLines.join('\n')}\n}`)
  }

  // 路径模板：`/users/{id}` → `` `/users/${id}` ``
  const urlTemplate = operation.path.replace(/\{([^}]+)\}/g, (_match, raw: string) => `\${${toCamelCase(raw)}}`)
  const url = `\`${urlTemplate}\``

  const configParts: string[] = [`url: ${url}`, `method: '${operation.method.toUpperCase()}'`]
  if (plan.queryParams.length > 0) {
    configParts.push('params: options?.query')
  }

  if (plan.bodyType !== 'unknown') {
    configParts.push('data: options?.body')
  }

  if (plan.headerParams.length > 0) {
    configParts.push('headers: options?.headers')
  }

  const head = jsdoc(
    [operation.summary, operation.description, operation.deprecated ? '@deprecated' : '']
      .filter((text) => text.length > 0)
      .join(' '),
    '',
  )

  const body =
    options.client === 'axios'
      ? `  return ${options.httpVar}.request<${plan.responseType}>({\n    ${configParts.join(',\n    ')},\n  }).then((response) => response.data)`
      : `  return ${options.fetchFn}<${plan.responseType}>({\n    ${configParts.join(',\n    ')},\n  })`

  return `${head}export function ${name}(${args.join(', ')}): Promise<${plan.responseType}> {\n${body}\n}\n`
}

/** 生成 fetch 包装函数 */
function renderFetchHelper(baseUrl: string, fnName: string): string {
  return `/** Minimal fetch wrapper: builds the query string, sends JSON, throws on error responses. */
export interface RequestConfig {
  url: string
  method: string
  params?: Record<string, unknown>
  data?: unknown
  headers?: Record<string, string>
}

async function ${fnName}<T>(config: RequestConfig): Promise<T> {
  const url = new URL(config.url, ${JSON.stringify(baseUrl || 'http://localhost')})

  for (const [key, value] of Object.entries(config.params ?? {})) {
    if (value === undefined || value === null) {
      continue
    }

    if (Array.isArray(value)) {
      for (const item of value) {
        url.searchParams.append(key, String(item))
      }
    } else {
      url.searchParams.set(key, String(value))
    }
  }

  const response = await fetch(url.toString(), {
    method: config.method,
    headers: {
      'Content-Type': 'application/json',
      ...(config.headers ?? {}),
    },
    body: config.data === undefined ? undefined : JSON.stringify(config.data),
  })

  if (!response.ok) {
    const text = await response.text()
    throw new Error(\`\${response.status} \${response.statusText}: \${text.slice(0, 500)}\`)
  }

  if (response.status === 204) {
    return undefined as T
  }

  return (await response.json()) as T
}
`
}

/* -------------------------------------------------------------------------- */
/* 主入口                                                                      */
/* -------------------------------------------------------------------------- */

/**
 * 生成客户端代码。
 *
 * @param doc 解析后的 OpenAPI 文档
 * @param partial 选项（缺省取 {@link DEFAULT_CLIENT_OPTIONS}）
 * @returns types / client 两段代码与统计
 */
export function generateClient(
  doc: OpenApiDocument,
  partial: Partial<OpenApiClientOptions> = {},
): OpenApiClientResult {
  const options: OpenApiClientOptions = { ...DEFAULT_CLIENT_OPTIONS, ...partial }
  const baseUrl = options.baseUrl.trim() || doc.servers[0] || ''
  const context: TypeContext = { prefix: options.prefix, interfaces: new Map(), notes: [], anonymous: 0 }

  generateInterfaces(doc, context)

  const used = new Set<string>(Array.from(context.interfaces.keys()))
  const plans: OperationPlan[] = []
  let skipped = 0

  const operations = options.includeDeprecated
    ? doc.operations
    : doc.operations.filter((operation) => !operation.deprecated)

  skipped += doc.operations.length - operations.length

  for (const operation of operations) {
    // 🔴 method 要先小写再拼：`GET` + `PetsPetIdPhoto` 拼出来的 `GETPets...`
    // 经 toCamelCase 只降首字母，会得到 `gETPetsPetIdPhoto` 这种畸形函数名
    const rawName =
      operation.operationId?.trim() || `${operation.method.toLowerCase()}${pathToName(operation.path)}`
    let name = toCamelCase(rawName)

    if (RESERVED.has(name)) {
      name = `${name}Request`
    }

    if (used.has(name)) {
      const fallback = toCamelCase(`${rawName}${operation.method}`)
      if (used.has(fallback)) {
        skipped++
        context.notes.push(`skip:${operation.key}`)
        continue
      }

      context.notes.push(`rename:${name}->${fallback}`)
      name = fallback
    }

    used.add(name)

    const pathParams = operation.parameters.filter((param) => param.location === 'path')
    const queryParams = operation.parameters.filter((param) => param.location === 'query')
    const headerParams = operation.parameters.filter((param) => param.location === 'header')

    const bodySchema =
      operation.requestBody?.schema ??
      operation.parameters.find((param) => param.location === 'body' || param.location === 'formData')?.schema

    const bodyType = bodySchema
      ? namedPayload(context, `${toPascalCase(name)}Request`, bodySchema, options.namedPayloads)
      : 'unknown'

    const success = pickSuccessResponse(operation)
    const responseType = success?.schema
      ? namedPayload(context, `${toPascalCase(name)}Response`, success.schema, options.namedPayloads)
      : 'unknown'

    plans.push({ operation, name, pathParams, queryParams, headerParams, bodyType, responseType })
  }

  /* ---- types.ts ---- */
  const typeChunks: string[] = [
    '/* eslint-disable */',
    '// Generated by OpenAPI -> TS Client. Do not edit by hand.',
    `// Source: ${doc.title || 'OpenAPI'} v${doc.version}, ${doc.operations.length} operations`,
    '',
  ]

  const entries = Array.from(context.interfaces.entries())
  const refs = entries
  for (const [, body] of refs) {
    typeChunks.push(body.trimEnd())
    typeChunks.push('')
  }

  const types = typeChunks.join('\n')

  /* ---- client.ts ---- */
  const clientChunks: string[] = [
    '/* eslint-disable */',
    '// Generated by OpenAPI -> TS Client. Do not edit by hand.',
    `// Base URL: ${baseUrl || '(not set - edit BASE_URL)'}`,
    '',
  ]

  if (options.client === 'axios') {
    clientChunks.push(
      `import axios from 'axios'`,
      '',
      `const ${options.httpVar} = axios.create({`,
      `  baseURL: ${JSON.stringify(baseUrl || '')},`,
      '  timeout: 30000,',
      '})',
      '',
    )
  } else {
    clientChunks.push(renderFetchHelper(baseUrl, options.fetchFn))
  }

  if (entries.length > 0) {
    clientChunks.push(`import type {`, ...refs.map(([name]) => `  ${name},`), `} from './types'`, '')
  }

  let lastTag = ''
  for (const plan of plans) {
    const tag = plan.operation.tags[0] ?? 'default'
    if (options.groupByTags && tag !== lastTag) {
      const label = tag === UNTAGGED_PLACEHOLDER ? 'untagged' : tag
      clientChunks.push(`// ${'-'.repeat(6)} ${label} ${'-'.repeat(6)}`, '')
      lastTag = tag
    }

    clientChunks.push(renderFunction(plan, options))
    clientChunks.push('')
  }

  const client = clientChunks.join('\n')

  return {
    types,
    client,
    stats: {
      interfaces: entries.length,
      operations: doc.operations.length,
      functions: plans.length,
      skipped,
    },
    notes: Array.from(new Set(context.notes)),
  }
}
