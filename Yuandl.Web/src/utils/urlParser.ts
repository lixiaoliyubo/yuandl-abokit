/**
 * URL 解析 / 构建
 * ----------------------------------------------------------------------------
 * 与「URL 编码/解码」页的分工：
 *   · URL 编码 = 只做 `encodeURIComponent` 的来回，**不关心结构**；
 *   · URL 解析 = 把一串 URL 拆成 protocol / host / port / path / query / hash 六段，
 *     每一段单独看得见、改得了，再拼回去。
 *
 * ## 为什么不用 `new URL()` 一把梭
 * 原生 `URL` 很严格：缺 scheme 的 `example.com/a?b=1`、带空格的路径、
 * 未编码的中文 query 都会抛 `TypeError`。而日常粘进来的 URL 十有八九是这种半成品。
 * 这里走「正则先切结构 + 原生 URL 做标准化校验」两段式：
 *   1. 正则宽松切段（缺 scheme 也能切，scheme 缺失时按 http 猜并给出提示）；
 *   2. 切完再用原生 `URL` 试构造，成功则拿它的标准化结果（补端口、解 punycode 等）做校验参照。
 *
 * ## query 的顺序
 * `URLSearchParams` 会保留插入顺序，但**同名键**的语义容易被忽略：
 * `?a=1&a=2` 是两条独立记录，不是数组。这里一律按「有序键值对数组」保存，
 * 不用对象 —— 用对象会丢重复键，也会打乱顺序（用户粘贴的顺序本身有信息量）。
 */

/* -------------------------------------------------------------------------- */
/* 类型                                                                        */
/* -------------------------------------------------------------------------- */

/** 一个 query 键值对（值可为空串，表示 `?flag` 这种无值参数） */
export interface QueryPair {
  key: string
  value: string
  /** 该行是否启用（取消勾选后拼 URL 时跳过，便于试参数） */
  enabled: boolean
}

/** 解析结果 */
export interface ParsedUrl {
  /** 原始输入（去首尾空白后） */
  raw: string
  /** 协议，不含 `://`；缺失时为空串 */
  scheme: string
  /** 用户名（`user:pass@host` 的 user 段） */
  username: string
  password: string
  host: string
  /** 端口字符串（保留原样；空串表示未显式指定） */
  port: string
  /** 路径，以 `/` 开头（有 host 时）；无 host 的 mailto: 之类保留原样 */
  path: string
  /** query 键值对（保持粘贴顺序，含重复键） */
  query: QueryPair[]
  /** hash，不含 `#` */
  hash: string
  /** 是否为相对路径 / 无法识别主机的形态 */
  relative: boolean
  /** 解析过程中的提示（词条 key + 插值参数，由页面翻译） */
  notes: UrlNote[]
}

/**
 * 解析提示。
 *
 * 🔴 只存**词条 key**与插值参数，不存文案 —— 文案在 `locales/pages/urlParser.ts`
 *    里成对维护（中/英），页面用 `t(note.key, note.params)` 渲染。
 */
export interface UrlNote {
  /** 词条 key，如 `pages.urlParser.notes.missingScheme` */
  key: string
  /** 插值参数 */
  params?: Record<string, unknown>
}

/** 构建选项 */
export interface BuildOptions {
  /** 是否对 path 做编码（默认开） */
  encodePath: boolean
  /** 是否对 query 的键值做编码（默认开） */
  encodeQuery: boolean
  /** query 中值为空的参数是否输出成裸键（`?debug` 而非 `?debug=`） */
  bareEmptyValue: boolean
}

/* -------------------------------------------------------------------------- */
/* 判断                                                                        */
/* -------------------------------------------------------------------------- */

/** 形如 `scheme:` 的开头（后面可能直接跟 `//`，也可能是 `mailto:` 这种） */
const SCHEME_RE = /^([a-zA-Z][a-zA-Z0-9+.-]*):/

/**
 * 常见协议的中文说明，用于结果面板。
 *
 * 🔴 只存**词条 key** —— 文案在 `locales/pages/urlParser.ts` 里成对维护（中/英），
 *    页面用 `t(SCHEME_HINT_KEYS[scheme])` 取本地化说明。
 */
export const SCHEME_HINT_KEYS: Record<string, string> = {
  http: 'pages.urlParser.schemeHints.http',
  https: 'pages.urlParser.schemeHints.https',
  ws: 'pages.urlParser.schemeHints.ws',
  wss: 'pages.urlParser.schemeHints.wss',
  ftp: 'pages.urlParser.schemeHints.ftp',
  file: 'pages.urlParser.schemeHints.file',
  'mailto': 'pages.urlParser.schemeHints.mailto',
  'tel': 'pages.urlParser.schemeHints.tel',
  git: 'pages.urlParser.schemeHints.git',
  ssh: 'pages.urlParser.schemeHints.ssh',
  'mongodb': 'pages.urlParser.schemeHints.mongodb',
  'redis': 'pages.urlParser.schemeHints.redis',
  'mysql': 'pages.urlParser.schemeHints.mysql',
  'postgres': 'pages.urlParser.schemeHints.postgres',
  'jdbc': 'pages.urlParser.schemeHints.jdbc',
  'data': 'pages.urlParser.schemeHints.data',
  'blob': 'pages.urlParser.schemeHints.blob',
}

/** 各协议默认端口（用于提示「端口是否多余」；页面也会读它做占位提示） */
export const DEFAULT_PORTS_UI: Record<string, string> = {
  http: '80',
  https: '443',
  ws: '80',
  wss: '443',
  ftp: '21',
  git: '9418',
  ssh: '22',
  mongodb: '27017',
  redis: '6379',
  mysql: '3306',
  postgres: '5432',
}

/* -------------------------------------------------------------------------- */
/* 解析                                                                        */
/* -------------------------------------------------------------------------- */

/** 安全解码：非法的 `%` 序列原样保留，不抛异常 */
export function safeDecode(value: string): string {
  try {
    return decodeURIComponent(value.replace(/\+/g, ' '))
  } catch {
    // 逐段尝试：把坏的 `%` 换成 `%25` 再解，尽最大努力还原
    try {
      return decodeURIComponent(value.replace(/%(?![0-9a-fA-F]{2})/g, '%25').replace(/\+/g, ' '))
    } catch {
      return value
    }
  }
}

/** 拆 query 字符串（不含 `?`）为有序键值对 */
export function parseQuery(queryString: string): QueryPair[] {
  const text = queryString.replace(/^\?/, '')
  if (!text) {
    return []
  }
  return text.split('&').map((segment) => {
    if (!segment) {
      return { key: '', value: '', enabled: true }
    }
    const index = segment.indexOf('=')
    if (index < 0) {
      return { key: safeDecode(segment), value: '', enabled: true }
    }
    return {
      key: safeDecode(segment.slice(0, index)),
      value: safeDecode(segment.slice(index + 1)),
      enabled: true,
    }
  })
}

/**
 * 解析 URL。
 *
 * 宽容策略（都是粘贴真实 URL 时会遇到的情况）：
 *   · 缺 scheme → 按 `http` 补，并在 notes 里说明；
 *   · 路径 / query 含空格或中文 → 解码展示，notes 提示需编码；
 *   · 只有路径（`/a/b?c=1`）→ `relative = true`，host 为空；
 *   · 无法构造原生 URL → 只靠正则结果，notes 提示可能不规范。
 */
export function parseUrl(input: string): ParsedUrl {
  const raw = input.trim()
  const notes: UrlNote[] = []
  const result: ParsedUrl = {
    raw,
    scheme: '',
    username: '',
    password: '',
    host: '',
    port: '',
    path: '',
    query: [],
    hash: '',
    relative: false,
    notes,
  }

  if (!raw) {
    return result
  }

  let rest = raw

  // 1. hash：先摘掉，避免 `#` 后面的 `?`/`/` 干扰结构识别
  const hashIndex = rest.indexOf('#')
  if (hashIndex >= 0) {
    result.hash = rest.slice(hashIndex + 1)
    rest = rest.slice(0, hashIndex)
  }

  // 2. scheme
  const schemeMatch = SCHEME_RE.exec(rest)
  if (schemeMatch) {
    result.scheme = schemeMatch[1].toLowerCase()
    rest = rest.slice(schemeMatch[0].length)
  } else if (rest.startsWith('//')) {
    notes.push({ key: 'pages.urlParser.notes.leadingSlash' })
  } else if (!rest.startsWith('/')) {
    // 形如 example.com/a → 补 http
    if (/^[\w.-]+(:\d+)?(\/|$)/.test(rest) && !/^\d/.test(rest)) {
      result.scheme = 'http'
      notes.push({ key: 'pages.urlParser.notes.missingScheme' })
    } else {
      result.relative = true
    }
  } else {
    result.relative = true
  }

  // 3. `//authority`
  let authority = ''
  if (rest.startsWith('//')) {
    rest = rest.slice(2)
    const end = rest.search(/[/?]/)
    if (end < 0) {
      authority = rest
      rest = ''
    } else {
      authority = rest.slice(0, end)
      rest = rest.slice(end)
    }
  }

  // 4. authority 里的 user:pass@host:port
  if (authority) {
    const atIndex = authority.lastIndexOf('@')
    if (atIndex >= 0) {
      const credentials = authority.slice(0, atIndex)
      authority = authority.slice(atIndex + 1)
      const colonIndex = credentials.indexOf(':')
      if (colonIndex >= 0) {
        result.username = safeDecode(credentials.slice(0, colonIndex))
        result.password = safeDecode(credentials.slice(colonIndex + 1))
      } else {
        result.username = safeDecode(credentials)
      }
    }

    // IPv6 字面量：[::1]:8080
    if (authority.startsWith('[')) {
      const close = authority.indexOf(']')
      if (close >= 0) {
        result.host = authority.slice(0, close + 1)
        const tail = authority.slice(close + 1)
        if (tail.startsWith(':')) {
          result.port = tail.slice(1)
        }
      } else {
        result.host = authority
      }
    } else {
      const colonIndex = authority.lastIndexOf(':')
      if (colonIndex >= 0 && /^\d*$/.test(authority.slice(colonIndex + 1))) {
        result.host = authority.slice(0, colonIndex)
        result.port = authority.slice(colonIndex + 1)
      } else {
        result.host = authority
      }
    }

    if (!result.host) {
      notes.push({ key: 'pages.urlParser.notes.noHost' })
    }
  } else if (!result.relative) {
    // mailto: / tel: / data: 这类没有 authority，其余全算路径
    result.relative = false
  }

  // 5. path 与 query
  const queryIndex = rest.indexOf('?')
  if (queryIndex >= 0) {
    result.path = rest.slice(0, queryIndex)
    result.query = parseQuery(rest.slice(queryIndex + 1))
  } else {
    result.path = rest
  }

  // 6. 用原生 URL 复核（只在有 scheme 时试，相对路径必然抛）
  if (result.scheme && result.scheme !== 'data') {
    try {
      const native = new URL(raw.startsWith('/') ? raw : raw)
      if (native.host && !result.host) {
        result.host = native.hostname
        result.port = native.port
        notes.push({ key: 'pages.urlParser.notes.hostFromNative' })
      }
    } catch {
      if (!result.relative) {
        notes.push({ key: 'pages.urlParser.notes.nativeParseFailed' })
      }
    }
  }

  if (/[^\x20-\x7E]/.test(result.path) || /\s/.test(result.path)) {
    notes.push({ key: 'pages.urlParser.notes.pathNeedsEncoding' })
  }
  if (result.port && DEFAULT_PORTS_UI[result.scheme] === result.port) {
    notes.push({ key: 'pages.urlParser.notes.defaultPort', params: { port: result.port } })
  }

  return result
}

/* -------------------------------------------------------------------------- */
/* 构建                                                                        */
/* -------------------------------------------------------------------------- */

/** 编码 path：保留 `/` 与已编码的 `%XX`，其余交给 encodeURIComponent 分段处理 */
export function encodePath(path: string): string {
  const text = path.trim()
  if (!text) {
    return ''
  }
  const leadingSlash = text.startsWith('/')
  const body = leadingSlash ? text.slice(1) : text
  const encoded = body
    .split('/')
    .map((segment) => encodeSegment(segment))
    .join('/')
  return leadingSlash ? `/${encoded}` : encoded
}

/** 单段编码：已编码的 `%XX` 不二次编码（粘贴的 URL 常带回环） */
function encodeSegment(segment: string): string {
  let output = ''
  let index = 0
  while (index < segment.length) {
    if (segment[index] === '%' && /^[0-9a-fA-F]{2}$/.test(segment.slice(index + 1, index + 3))) {
      output += segment.slice(index, index + 3).toUpperCase()
      index += 3
      continue
    }
    const char = segment[index]
    output += encodeURIComponent(char)
    index++
  }
  return output
}

/**
 * 把解析结果拼回 URL 字符串。
 *
 * 与 `parseUrl` 对称：只输出**用户填了的**段，空段一律省略（不产出 `?:` 这种噪音）。
 */
export function buildUrl(parsed: Omit<ParsedUrl, 'raw' | 'notes'>, options: BuildOptions): string {
  const user = encodeURIComponent(parsed.username)
  const pass = encodeURIComponent(parsed.password)
  const credentials = parsed.username ? (parsed.password ? `${user}:${pass}@` : `${user}@`) : ''

  const port = parsed.port.trim()
  const authority = parsed.host ? `${credentials}${parsed.host}${port ? `:${port}` : ''}` : ''

  let path = parsed.path.trim()
  if (options.encodePath) {
    path = encodePath(path)
  } else if (path && authority && !path.startsWith('/')) {
    path = `/${path}`
  }

  const pairs = parsed.query
    .filter((pair) => pair.enabled && (pair.key || pair.value))
    .map((pair) => {
      const key = options.encodeQuery ? encodeURIComponent(pair.key) : pair.key
      if (!pair.value && options.bareEmptyValue) {
        return key
      }
      const value = options.encodeQuery ? encodeURIComponent(pair.value) : pair.value
      return `${key}=${value}`
    })
  const query = pairs.length > 0 ? `?${pairs.join('&')}` : ''

  const hash = parsed.hash ? `#${options.encodeQuery ? encodeURIComponent(parsed.hash) : parsed.hash}` : ''

  if (parsed.relative && !authority) {
    return `${path}${query}${hash}`
  }

  const scheme = parsed.scheme || 'http'
  // mailto: / tel: 这类无 authority 的形态拼成 `scheme:path`
  if (!authority) {
    return `${scheme}:${path}${query}${hash}`
  }
  return `${scheme}://${authority}${path || '/'}${query}${hash}`
}

/* -------------------------------------------------------------------------- */
/* query 工具                                                                  */
/* -------------------------------------------------------------------------- */

/** `{a: '1', b: '2'}` → QueryPair[]（对象字面量粘贴场景） */
export function pairsFromObject(source: Record<string, string | number | boolean>): QueryPair[] {
  return Object.entries(source).map(([key, value]) => ({ key, value: String(value), enabled: true }))
}

/** QueryPair[] → `a=1&b=2`（仅用于展示 / 复制，不做编码） */
export function pairsToQueryString(pairs: QueryPair[]): string {
  return pairs
    .filter((pair) => pair.enabled)
    .map((pair) => (pair.value ? `${pair.key}=${pair.value}` : pair.key))
    .join('&')
}

/** 所有键去重后排序（供「有哪些参数」一览） */
export function distinctKeys(pairs: QueryPair[]): string[] {
  return [...new Set(pairs.map((pair) => pair.key).filter(Boolean))].sort()
}

/** 重复键检测：返回出现多次的键 */
export function duplicateKeys(pairs: QueryPair[]): string[] {
  const counter = new Map<string, number>()
  for (const pair of pairs) {
    if (!pair.key) {
      continue
    }
    counter.set(pair.key, (counter.get(pair.key) ?? 0) + 1)
  }
  return [...counter.entries()].filter(([, count]) => count > 1).map(([key]) => key)
}

/* -------------------------------------------------------------------------- */
/* 示例                                                                        */
/* -------------------------------------------------------------------------- */

/**
 * 示例 URL。
 *
 * 🔴 `label` 存**词条 key** —— 示例名称是界面文案，要跟着语言走；
 *    `value`（URL 本身）是**数据**（工具要处理的内容），保持原样不翻译。
 */
export const DEMO_URLS = [
  {
    labelKey: 'pages.urlParser.demos.withQueryAndHash',
    value: 'https://www.example.com:8443/api/v1/users?page=2&size=20&sort=name#list',
  },
  {
    labelKey: 'pages.urlParser.demos.withChineseParam',
    value: 'https://search.example.com/s?q=源动力开发者工具箱&type=web',
  },
  {
    labelKey: 'pages.urlParser.demos.duplicateKeys',
    value: 'https://example.com/list?tag=c%23&tag=vue&tag=sql',
  },
  {
    labelKey: 'pages.urlParser.demos.withCredentials',
    value: 'ftp://admin:pa%40ss@files.example.com:2121/data/report.zip',
  },
  {
    labelKey: 'pages.urlParser.demos.missingScheme',
    value: 'localhost:8868/#/utility/hash?mode=compare',
  },
  {
    labelKey: 'pages.urlParser.demos.webSocket',
    value: 'wss://gateway.example.com/ws?token=abc.def.ghi&room=1',
  },
] as const
