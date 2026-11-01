import type { BodyKind } from './apiClient/model'

/**
 * cURL 命令解析器（清单 ⑧.64 —— API 客户端「粘贴 cURL 一键转请求模型」）
 * 为什么放前端：它只是把一段文本翻译成页面已有的请求模型，不碰系统边界；
 * 放宿主反而要多一次跨进程往返，改个 flag 表还得重新发布宿主。
 *
 * 为什么**自己写**而不是引 `curlconverter` 之类的包：
 *   1. 那个包体积大（含一整套 bash AST 与多语言后端），本项目要的只是
 *      「JSON 化的请求模型」这一种输出；
 *   2. 它的输出结构与本页模型不同，仍要写一层映射，省不掉工作量；
 *   3. 内置实现可保证**不引第三方依赖**（与宿主侧「不用 System.Management」同一原则）。
 *
 * 🔴 本模块**不产出任何界面文案** —— 告警与错误只回稳定码（`CurlWarningCode` /
 *    `CurlErrorCode`），由视图按当前语言查词条。否则切语言时这些提示会留在旧语言里。
 *
 * 支持的写法（覆盖真实粘贴场景）：
 * - 三种换行续行：`\`（bash）、`^`（cmd）、`` ` ``（PowerShell）
 * - 三种引号：`'…'`、`"…"`（含 `\"` / `\$` 转义）、`$'…'`（ANSI-C，`\n` `\t` `\xHH`）
 * - 短/长选项、`--flag=value`、`-XPOST` 这类粘连写法、`-sS` 这类布尔合并
 * - 请求体：`-d` / `--data-raw` / `--data-urlencode` / `--data-binary @file` /
 *   `-F` 表单 / `--json` / `-T` 上传
 * - 选项：`-L` `-k` `-x` `-m` `--max-redirs` `-A` `-e` `-b` `-u` `-G` `-I`
 */

/** 解析告警的稳定码（视图查 `pages.apiClientCurl.warn.<code>`） */
export type CurlWarningCode =
  /** 不认识的选项 —— 忽略，但要让用户知道「它有东西没带进来」 */
  | 'unknownFlag'
  /** `-H "X-Foo;"` 这类「只给键不给值」的删头写法，本页模型表达不了 */
  | 'headerNoColon'
  /** 出现了第二个 URL 位置参数（curl 只用一个） */
  | 'extraArgument'
  /** `-b @cookies.txt` —— Cookie 来自文件，需用户手动填 */
  | 'cookieFile'
  /** `--digest` / `--ntlm` 等认证方式，本页只支持 Basic */
  | 'authDigest'
  /** `-F name=<-` 表单字段来自标准输入 */
  | 'formStdin'
  /** `--data @file` / `--data-urlencode name@file` —— 体来自文件 */
  | 'dataFromFile'
  /** `-o/--output` 是「存到文件」，与「发请求」无关 */
  | 'outputIgnored'
  /** `--connect-timeout` 只覆盖建连阶段，本页只有一个总超时 */
  | 'connectTimeoutIgnored'
  /** `-T` 上传：已按「二进制体 + PUT」近似，非原样语义 */
  | 'uploadApproximated'

/** 一条告警 */
export interface CurlWarning {
  /** 告警类型码，视图据它查 `pages.apiClientCurl.warn.<code>` 的文案 */
  code: CurlWarningCode
  /** 原始片段（命令里的那一段），属数据，不翻译 */
  detail?: string
}

/** 解析失败原因（视图查 `pages.apiClientCurl.err.<code>`） */
export type CurlErrorCode = 'empty' | 'noUrl' | 'unterminatedQuote'

/** 解析出的请求头 */
export interface CurlHeader {
  /** 头名，保留用户原始大小写 */
  key: string
  /** 头值，已去掉首尾空白与包裹引号 */
  value: string
}

/** 解析出的表单/urlencoded 行 */
export interface CurlFormField {
  /** 字段名（`name=value` 里等号左侧） */
  key: string
  /** 字段值；文件字段时是用户书写的路径 */
  value: string
  /** 是否来自 `-F name=@file` 这类文件字段 */
  isFile: boolean
}

/** 解析出的引擎选项（只含 curl 能表达的那几项） */
export interface CurlOptions {
  /** 对应 `-L/--location`：是否自动跟随 3xx 重定向 */
  followRedirects: boolean
  /** 对应 `--max-redirs`：最大重定向次数，0 表示不限（curl 默认 -1 也记 0） */
  maxRedirects: number
  /** 对应 `-k/--insecure`：是否跳过 TLS 证书校验 */
  ignoreSslErrors: boolean
  /** 对应 `-x/--proxy`：代理地址，空串表示直连 */
  proxyUrl: string
  /** 对应 `-m/--max-time` 换算成毫秒的总超时，0 表示不设限 */
  timeoutMs: number
}

/** 解析结果（`ok === false` 时只有 `error` 有意义） */
export interface CurlParseResult {
  /** 解析是否成功；false 时只有 `error` 有意义，其余字段为默认值 */
  ok: boolean
  /** 失败原因码（`ok === true` 时为 undefined） */
  error?: CurlErrorCode
  /** 请求方法，大写；未显式指定按 curl 规则推导（默认 GET，有体则 POST） */
  method: string
  /** 目标 URL 原文（含 query，未做编码变换） */
  url: string
  /** 解析出的请求头（已剔除 curl 自身选项消费掉的） */
  headers: CurlHeader[]
  /** `-u user:pass` —— 交给页面的 Auth 页签（不在头里重复塞 Authorization） */
  basicAuth: { username: string; password: string } | null
  /** 请求体类型：none / raw / urlencoded / formdata / binary */
  bodyKind: BodyKind
  /** 非表单类请求体的原文（json/text 直接用） */
  raw: string
  /** 显式声明的 Content-Type，未声明为空串 */
  contentType: string
  /** `BodyKind === 'urlencoded'` 时的行 */
  urlencoded: CurlFormField[]
  /** `BodyKind === 'formdata'` 时的行 */
  formFields: CurlFormField[]
  /** `BodyKind === 'binary'` 时的文件路径 */
  binaryFile: string
  /** 从命令里识别出的传输层选项 */
  options: CurlOptions
  /** 解析告警：忽略或近似处理的写法，供页面提示 */
  warnings: CurlWarning[]
}

/** 空结果（解析过程中逐步填） */
function emptyResult(): CurlParseResult {
  return {
    ok: false,
    method: 'GET',
    url: '',
    headers: [],
    basicAuth: null,
    bodyKind: 'none',
    raw: '',
    contentType: '',
    urlencoded: [],
    formFields: [],
    binaryFile: '',
    options: {
      followRedirects: false,
      maxRedirects: 0,
      ignoreSslErrors: false,
      proxyUrl: '',
      timeoutMs: 0,
    },
    warnings: [],
  }
}

/** 需要「一个值」的短选项（粘连写法 `-XPOST` / `-H'X: y'` 也靠它识别） */
const VALUE_SHORT_FLAGS = new Set([
  'X',
  'H',
  'd',
  'F',
  'u',
  'b',
  'A',
  'e',
  'x',
  'm',
  'o',
  'w',
  'T',
  'U',
  'z',
  'r',
  'c',
  'C',
])

/** 不带值的短选项（可与其它布尔项合并，如 `-sS`） */
const BOOL_SHORT_FLAGS = new Set([
  'L',
  'k',
  's',
  'S',
  'v',
  'i',
  'I',
  'G',
  'f',
  'N',
  'g',
  'q',
  '4',
  '6',
  'j',
  'O',
  'J',
])

/** 需要「一个值」的长选项 */
const VALUE_LONG_FLAGS = new Set([
  'request',
  'header',
  'data',
  'data-raw',
  'data-ascii',
  'data-binary',
  'data-urlencode',
  'form',
  'form-string',
  'user',
  'cookie',
  'user-agent',
  'referer',
  'proxy',
  'max-time',
  'connect-timeout',
  'max-redirs',
  'url',
  'output',
  'write-out',
  'cacert',
  'cert',
  'key',
  'json',
  'upload-file',
  'range',
  'resolve',
])

/** 不取值、也不影响请求语义的长选项（静默忽略） */
const NOOP_LONG_FLAGS = new Set([
  'silent',
  'show-error',
  'verbose',
  'fail',
  'no-buffer',
  'compressed',
  'globoff',
  'http1.0',
  'http1.1',
  'http2',
  'http2-prior-knowledge',
  'progress-bar',
  'no-progress-meter',
  'dump-header',
  'location-trusted',
  'tcp-nodelay',
  'raw',
])

/**
 * 抹平「续行」与「命令行提示符」。
 *
 * 三种 shell 的续行符不同（bash `\`、cmd `^`、PowerShell `` ` ``），
 * 从终端复制出来的命令三种都会遇到；统一换成一个空格后再分词。
 */
function stripContinuations(input: string): string {
  return input
    .replace(/\r\n?/g, '\n')
    .replace(/\\\n/g, ' ')
    .replace(/\^\n/g, ' ')
    .replace(/`\n/g, ' ')
    .replace(/^\s*(?:PS[^>\n]*>|\$|>|#)\s*/i, '')
    .trim()
}

/**
 * 解析 `"…"` 段（已跳过开引号），返回内容与下一个下标。
 *
 * bash 双引号里只有 `\"` `\\` `\$` 与 `` \` `` 是转义，其余反斜杠原样保留 ——
 * 这对 Windows 路径（`"C:\temp\x"`）很关键，不能一律去掉反斜杠。
 */
function readDoubleQuoted(text: string, start: number): { text: string; next: number; closed: boolean } {
  let out = ''
  let index = start
  while (index < text.length) {
    const char = text[index]
    if (char === '"') return { text: out, next: index + 1, closed: true }
    if (char === '\\' && index + 1 < text.length) {
      const nextChar = text[index + 1]
      if (nextChar === '"' || nextChar === '\\' || nextChar === '$' || nextChar === '`') {
        out += nextChar
        index += 2
        continue
      }
      out += char
      index += 1
      continue
    }
    out += char
    index += 1
  }
  return { text: out, next: index, closed: false }
}

/**
 * 解析 `$'…'` 段（ANSI-C 字符串），返回内容与下一个下标。
 *
 * 常见于从 curl 文档或脚本里复制出来的 JSON 体：`$'{\n  "a": 1\n}'`。
 */
function readAnsiCQuoted(text: string, start: number): { text: string; next: number; closed: boolean } {
  let out = ''
  let index = start
  while (index < text.length) {
    const char = text[index]
    if (char === "'") return { text: out, next: index + 1, closed: true }
    if (char !== '\\' || index + 1 >= text.length) {
      out += char
      index += 1
      continue
    }
    const nextChar = text[index + 1]
    const simple: Record<string, string> = {
      n: '\n',
      t: '\t',
      r: '\r',
      '0': '\0',
      a: '\x07',
      b: '\b',
      f: '\f',
      v: '\v',
      '\\': '\\',
      "'": "'",
      '"': '"',
    }
    if (nextChar in simple) {
      out += simple[nextChar]
      index += 2
      continue
    }
    if (nextChar === 'x' && index + 3 < text.length) {
      out += String.fromCharCode(Number.parseInt(text.slice(index + 2, index + 4), 16) || 0)
      index += 4
      continue
    }
    if (nextChar === 'u' && index + 5 < text.length) {
      out += String.fromCharCode(Number.parseInt(text.slice(index + 2, index + 6), 16) || 0)
      index += 6
      continue
    }
    out += nextChar
    index += 2
  }
  return { text: out, next: index, closed: false }
}

/**
 * 把命令切成「参数」数组。
 *
 * 引号可以出现在一个参数的中间（`-H'X-A: 1'` 是一个参数），所以不能先按空格
 * split 再去引号 —— 必须一趟扫完、边扫边判断当前是否在引号里。
 */
function tokenize(text: string): { tokens: string[]; unterminated: boolean } {
  const tokens: string[] = []
  let current = ''
  let hasToken = false
  let index = 0
  let unterminated = false

  /** 收尾当前参数 */
  const flush = (): void => {
    if (hasToken) tokens.push(current)
    current = ''
    hasToken = false
  }

  while (index < text.length) {
    const char = text[index]

    if (char === ' ' || char === '\t' || char === '\n') {
      flush()
      index += 1
      continue
    }

    hasToken = true

    if (char === "'") {
      const end = text.indexOf("'", index + 1)
      if (end < 0) {
        unterminated = true
        current += text.slice(index + 1)
        index = text.length
        continue
      }
      current += text.slice(index + 1, end)
      index = end + 1
      continue
    }

    if (char === '"') {
      const read = readDoubleQuoted(text, index + 1)
      if (!read.closed) unterminated = true
      current += read.text
      index = read.next
      continue
    }

    if (char === '$' && text[index + 1] === "'") {
      const read = readAnsiCQuoted(text, index + 2)
      if (!read.closed) unterminated = true
      current += read.text
      index = read.next
      continue
    }

    if (char === '\\' && index + 1 < text.length) {
      current += text[index + 1]
      index += 2
      continue
    }

    current += char
    index += 1
  }

  flush()
  return { tokens, unterminated }
}

/**
 * 规范化 URL。
 *
 * 补协议（`localhost:8080/a` → `http://localhost:8080/a`）与 `//host/path` 写法，
 * 否则后面「发送」时会因为 URL 不合法直接失败。
 */
function normalizeUrl(raw: string): string {
  const text = raw.trim()
  if (!text) return ''
  if (/^[a-z][a-z0-9+.-]*:\/\//i.test(text)) return text
  if (text.startsWith('//')) return `http:${text}`
  return `http://${text}`
}

/** 取首个匹配的请求头值（键名大小写不敏感） */
function headerValue(headers: CurlHeader[], name: string): string {
  const lower = name.toLowerCase()
  const found = headers.find((item) => item.key.toLowerCase() === lower)
  return found ? found.value : ''
}

/** 是否已有该请求头（大小写不敏感） */
function hasHeader(headers: CurlHeader[], name: string): boolean {
  return headers.some((item) => item.key.toLowerCase() === name.toLowerCase())
}

/** 追加请求头（同名不再重复追加，先到先得） */
function addHeader(headers: CurlHeader[], key: string, value: string): void {
  if (!key.trim()) return
  if (hasHeader(headers, key)) return
  headers.push({ key: key.trim(), value })
}

/**
 * 猜「这段体是不是 urlencoded」。
 *
 * curl 的 `-d` 默认声明 `application/x-www-form-urlencoded`，所以 `-d a=1&b=2`
 * 在本页应落到 urlencoded 行（可逐项编辑），而不是一整段 raw 文本。
 * 但 `-d '{"a":1}'` 明显是 JSON，靠 `=`/`&` 的形状就区分开了。
 */
function looksUrlEncoded(body: string): boolean {
  if (!body) return false
  const trimmed = body.trim()
  if (trimmed.startsWith('{') || trimmed.startsWith('[') || trimmed.startsWith('<')) return false
  return /^[^=&\s]+=[^&]*(?:&[^=&\s]+=[^&]*)*$/.test(trimmed)
}

/** `a=1&b=2` → 行数组（值可能是百分号编码，解一次；解不开就保留原文） */
function parseUrlEncoded(body: string): CurlFormField[] {
  const rows: CurlFormField[] = []
  for (const pair of body.split('&')) {
    if (!pair) continue
    const equal = pair.indexOf('=')
    const rawKey = equal < 0 ? pair : pair.slice(0, equal)
    const rawValue = equal < 0 ? '' : pair.slice(equal + 1)
    rows.push({ key: safeDecode(rawKey), value: safeDecode(rawValue), isFile: false })
  }
  return rows
}

/** `decodeURIComponent` 的安全包装（遇到非法编码不抛错） */
function safeDecode(text: string): string {
  try {
    return decodeURIComponent(text.replace(/\+/g, ' '))
  } catch {
    return text
  }
}

/** `-u user:pass` → 拆用户名口令（口令里允许出现冒号，只按第一个冒号切） */
function splitUserInfo(raw: string): { username: string; password: string } {
  const colon = raw.indexOf(':')
  if (colon < 0) return { username: raw, password: '' }
  return { username: raw.slice(0, colon), password: raw.slice(colon + 1) }
}

/**
 * 解析一段 cURL 命令。
 *
 * @param input 用户粘贴的整段命令（可含续行与引号）
 */
export function parseCurl(input: string): CurlParseResult {
  const result = emptyResult()
  const text = stripContinuations(input)
  if (!text) {
    result.error = 'empty'
    return result
  }

  const { tokens, unterminated } = tokenize(text)
  if (unterminated) {
    result.error = 'unterminatedQuote'
    return result
  }
  if (tokens.length === 0) {
    result.error = 'empty'
    return result
  }

  // 首个参数可能是 `curl` / `curl.exe`（也可能用户只粘了后半截，故不强制）
  let index = /^curl(?:\.exe)?$/i.test(tokens[0]) ? 1 : 0

  const dataParts: string[] = []
  let method = ''
  let getMode = false
  let headMode = false
  let jsonBody: string | null = null
  let timeoutSeconds = 0
  let maxRedirs = 0
  let hasBinary = false

  /** 记录告警（同码同细节只记一次，避免刷屏） */
  const warn = (code: CurlWarningCode, detail?: string): void => {
    if (result.warnings.some((item) => item.code === code && item.detail === detail)) return
    result.warnings.push(detail === undefined ? { code } : { code, detail })
  }

  /** 记一个位置参数（只认第一个当 URL） */
  const setUrl = (value: string): void => {
    if (!result.url) {
      result.url = normalizeUrl(value)
      return
    }
    warn('extraArgument', value)
  }

  /** 处理带值选项（短/长选项共用） */
  const applyValueFlag = (name: string, value: string): void => {
    switch (name) {
      case 'X':
      case 'request':
        method = value.trim().toUpperCase()
        return
      case 'H':
      case 'header': {
        const colon = value.indexOf(':')
        if (colon < 0) {
          warn('headerNoColon', value)
          return
        }
        addHeader(result.headers, value.slice(0, colon), value.slice(colon + 1).trim())
        return
      }
      case 'd':
      case 'data':
      case 'data-raw':
      case 'data-ascii':
        dataParts.push(value)
        return
      case 'data-urlencode': {
        // `name=value` / `name@file` / `@file` / 裸内容：只有第一种能原样表达
        const at = value.indexOf('@')
        if (at >= 0) {
          warn('dataFromFile', value)
          dataParts.push(value)
          return
        }
        const equal = value.indexOf('=')
        if (equal < 0) {
          dataParts.push(encodeURIComponent(value))
          return
        }
        dataParts.push(`${value.slice(0, equal)}=${encodeURIComponent(value.slice(equal + 1))}`)
        return
      }
      case 'data-binary':
      case 'upload-file': {
        if (value.startsWith('@')) {
          result.binaryFile = value.slice(1)
          hasBinary = true
          if (name === 'upload-file') warn('uploadApproximated', value)
          return
        }
        dataParts.push(value)
        return
      }
      case 'F':
      case 'form':
      case 'form-string': {
        const equal = value.indexOf('=')
        const key = equal < 0 ? value : value.slice(0, equal)
        const rawValue = equal < 0 ? '' : value.slice(equal + 1)
        if (rawValue.startsWith('<-')) {
          warn('formStdin', value)
          result.formFields.push({ key, value: '', isFile: false })
          return
        }
        if (rawValue.startsWith('@') || rawValue.startsWith('<')) {
          result.formFields.push({ key, value: rawValue.slice(1), isFile: true })
          return
        }
        result.formFields.push({ key, value: rawValue, isFile: false })
        return
      }
      case 'u':
      case 'user':
        result.basicAuth = splitUserInfo(value)
        return
      case 'b':
      case 'cookie': {
        if (value.startsWith('@')) {
          warn('cookieFile', value)
          return
        }
        addHeader(result.headers, 'Cookie', value)
        return
      }
      case 'A':
      case 'user-agent':
        addHeader(result.headers, 'User-Agent', value)
        return
      case 'e':
      case 'referer':
        addHeader(result.headers, 'Referer', value)
        return
      case 'x':
      case 'proxy':
        result.options.proxyUrl = value
        return
      case 'm':
      case 'max-time':
        timeoutSeconds = Math.max(0, Math.round(Number(value) || 0))
        return
      case 'connect-timeout':
        warn('connectTimeoutIgnored', value)
        return
      case 'max-redirs':
        maxRedirs = Math.max(0, Math.round(Number(value) || 0))
        return
      case 'o':
      case 'output':
        warn('outputIgnored', value)
        return
      case 'json':
        jsonBody = value
        return
      case 'url':
        setUrl(value)
        return
      default:
        // 与「发送」无关的选项（写文件 / CA / 证书 / resolve 等）：静默或登记
        warn('unknownFlag', name)
    }
  }

  while (index < tokens.length) {
    const token = tokens[index]

    if (!token.startsWith('-')) {
      setUrl(token)
      index += 1
      continue
    }

    if (token === '-') {
      setUrl(token)
      index += 1
      continue
    }

    // 长选项：`--name` / `--name=value`
    if (token.startsWith('--')) {
      const equal = token.indexOf('=')
      const name = equal < 0 ? token.slice(2) : token.slice(2, equal)
      const inline = equal < 0 ? null : token.slice(equal + 1)

      if (name === 'digest' || name === 'ntlm' || name === 'negotiate') {
        warn('authDigest', `--${name}`)
        index += 1
        continue
      }
      if (name === 'insecure') {
        result.options.ignoreSslErrors = true
        index += 1
        continue
      }
      if (name === 'location') {
        result.options.followRedirects = true
        index += 1
        continue
      }
      if (name === 'get') {
        getMode = true
        index += 1
        continue
      }
      if (name === 'head') {
        headMode = true
        index += 1
        continue
      }
      if (NOOP_LONG_FLAGS.has(name)) {
        index += 1
        continue
      }
      if (VALUE_LONG_FLAGS.has(name)) {
        if (inline !== null) {
          applyValueFlag(name, inline)
          index += 1
          continue
        }
        const value = tokens[index + 1]
        if (value === undefined) {
          warn('unknownFlag', `--${name}`)
          index += 1
          continue
        }
        applyValueFlag(name, value)
        index += 2
        continue
      }

      warn('unknownFlag', `--${name}`)
      index += 1
      continue
    }

    // 短选项：可能是 `-XPOST`、`-L`、`-sS`
    const flags = token.slice(1)
    const first = flags[0]
    if (VALUE_SHORT_FLAGS.has(first) && flags.length > 1) {
      applyValueFlag(first, flags.slice(1))
      index += 1
      continue
    }
    if (VALUE_SHORT_FLAGS.has(first)) {
      const value = tokens[index + 1]
      if (value === undefined) {
        warn('unknownFlag', token)
        index += 1
        continue
      }
      applyValueFlag(first, value)
      index += 2
      continue
    }

    let allBool = flags.length > 0
    for (const flag of flags) {
      if (!BOOL_SHORT_FLAGS.has(flag)) {
        allBool = false
        break
      }
      if (flag === 'L') result.options.followRedirects = true
      else if (flag === 'k') result.options.ignoreSslErrors = true
      else if (flag === 'G') getMode = true
      else if (flag === 'I') headMode = true
    }
    if (!allBool) warn('unknownFlag', token)
    index += 1
  }

  if (!result.url) {
    result.error = 'noUrl'
    return result
  }

  // `--json` 的语义：体就是这段 JSON，并隐式声明两个头（curl 7.82+）
  let body = dataParts.join('&')
  if (jsonBody !== null) {
    body = jsonBody
    addHeader(result.headers, 'Content-Type', 'application/json')
    addHeader(result.headers, 'Accept', 'application/json')
  }

  // `-G` 把 `-d` 的内容拼进查询串而不是当请求体
  if (getMode && body) {
    const separator = result.url.includes('?') ? '&' : '?'
    result.url = `${result.url}${separator}${body}`
    body = ''
  }

  result.contentType = headerValue(result.headers, 'content-type')

  // 方法优先级：显式 -X > -I > -G > 有体则 POST > GET
  if (method) {
    result.method = method
  } else if (headMode) {
    result.method = 'HEAD'
  } else if (getMode) {
    result.method = 'GET'
  } else if (hasBinary || body || result.formFields.length > 0) {
    result.method = 'POST'
  } else {
    result.method = 'GET'
  }

  if (hasBinary) {
    result.bodyKind = 'binary'
  } else if (result.formFields.length > 0) {
    result.bodyKind = 'formdata'
  } else if (body) {
    const urlencodedContentType = /application\/x-www-form-urlencoded/i.test(result.contentType)
    if (urlencodedContentType || (!result.contentType && looksUrlEncoded(body))) {
      result.bodyKind = 'urlencoded'
      result.urlencoded = parseUrlEncoded(body)
    } else {
      result.bodyKind = 'raw'
      result.raw = body
    }
  }

  result.options.maxRedirects = maxRedirs
  result.options.timeoutMs = timeoutSeconds > 0 ? timeoutSeconds * 1000 : 0
  result.ok = true
  return result
}

/**
 * 解析结果 → 「体形态」的展示用键名（`pages.apiClientCurl.body.<kind>`）。
 *
 * 单独抽出来是为了让对话框与外部预览共用同一套命名，不各写一份 switch。
 */
export function bodyKindLabelKey(kind: BodyKind): string {
  return `pages.apiClientCurl.body.${kind}`
}
