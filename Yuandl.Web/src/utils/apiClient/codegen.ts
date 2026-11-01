import type { ApiEngineOptions, ApiFormRow, ApiHeaderPair } from '@/types/host'
import type { BodyKind } from './model'

/**
 * 代码片段生成（清单 ①.10）
 * 纯逻辑，放前端：它只把「已经插值好的请求」翻译成另一种文本表示，不碰系统边界。
 * 放在宿主反而要多一次跨进程往返，且改了模板还得重启应用。
 *
 * 🔴 生成用的是**插值后的实际请求**（`httpSend` 同一份数据），
 * 不是编辑区里的原始模板 —— 否则复制出来的 curl 会带着 `{{baseUrl}}` 这种没法直接跑的东西。
 */

/** 生成代码所需的「有效请求」（已完成变量插值） */
export interface EffectiveRequest {
  /** HTTP 方法（如 `GET` / `POST`，原样透传大小写） */
  method: string
  /** 已完成变量插值的完整 URL（含 query） */
  url: string
  /** 协议：`http` / `https` / `ws` / `wss` */
  protocol: string
  /** 用户填写的请求头键值对（尚未剔除空键） */
  headers: ApiHeaderPair[]
  /** Cookie 管理器里生效的 Cookie（已拼成 `k=v; k2=v2`，为空则不发） */
  cookieHeader: string
  /** 请求体类型，决定生成哪种 body 片段 */
  bodyKind: BodyKind
  /** raw 正文（GraphQL / SOAP 也是它） */
  bodyText: string
  /** raw / binary 的 Content-Type */
  contentType: string
  /** urlencoded 体的行（键值对 + 启用状态） */
  urlencodedRows: ApiFormRow[]
  /** multipart/form-data 体的行（可含文件项） */
  formRows: ApiFormRow[]
  /** binary 体的本地文件绝对路径 */
  binaryFile: string
  /** 引擎选项（超时、代理、重定向、SSL 校验等） */
  options: ApiEngineOptions
}

/** shell 单引号转义：`'` → `'\''` */
function sh(text: string): string {
  return `'${text.replace(/'/g, `'\\''`)}'`
}

/** JS / Python 里的字符串字面量（JSON 转义对两者都成立） */
function js(text: string): string {
  return JSON.stringify(text)
}

/** 把请求头整理成「实际会发出的清单」（含 Cookie 行，剔除空键） */
function effectiveHeaders(request: EffectiveRequest): Array<[string, string]> {
  const list: Array<[string, string]> = []
  for (const header of request.headers) {
    if (!header.key.trim()) continue
    list.push([header.key, header.value])
  }

  if (request.cookieHeader) {
    list.push(['Cookie', request.cookieHeader])
  }

  if (request.bodyKind === 'raw' && request.contentType && !list.some(([k]) => k.toLowerCase() === 'content-type')) {
    list.push(['Content-Type', request.contentType])
  }

  return list
}

/** urlencoded 体（拼成 `a=1&b=2`，键值都做百分号编码） */
function urlencodedBody(rows: ApiFormRow[]): string {
  return rows
    .filter((row) => row.enabled !== false && row.key)
    .map((row) => `${encodeURIComponent(row.key)}=${encodeURIComponent(row.value ?? '')}`)
    .join('&')
}

/** 生成 curl（清单 ①.10） */
export function generateCurl(request: EffectiveRequest): string {
  const parts: string[] = ['curl']

  if (request.method && request.method.toUpperCase() !== 'GET') {
    parts.push(`-X ${request.method.toUpperCase()}`)
  }

  // 跟随重定向：curl 默认不跟随，故显式打开
  if (request.options.followRedirects) {
    parts.push('--location')
    parts.push(`--max-redirs ${request.options.maxRedirects ?? 10}`)
  }

  if (request.options.ignoreSslErrors) {
    parts.push('--insecure')
  }

  if (request.options.proxyUrl) {
    parts.push(`--proxy ${sh(request.options.proxyUrl)}`)
  }

  if (request.options.timeoutMs && request.options.timeoutMs > 0) {
    parts.push(`--max-time ${Math.round(request.options.timeoutMs / 1000)}`)
  }

  for (const [key, value] of effectiveHeaders(request)) {
    parts.push(`-H ${sh(`${key}: ${value}`)}`)
  }

  if (request.bodyKind === 'raw' && request.bodyText) {
    parts.push(`--data-raw ${sh(request.bodyText)}`)
  } else if (request.bodyKind === 'urlencoded') {
    const body = urlencodedBody(request.urlencodedRows)
    if (body) parts.push(`--data ${sh(body)}`)
  } else if (request.bodyKind === 'formdata') {
    for (const row of request.formRows) {
      if (row.enabled === false || !row.key) continue
      parts.push(row.isFile ? `-F ${sh(`${row.key}=@${row.value}`)}` : `-F ${sh(`${row.key}=${row.value ?? ''}`)}`)
    }
  } else if (request.bodyKind === 'binary' && request.binaryFile) {
    parts.push(`--data-binary ${sh(`@${request.binaryFile}`)}`)
  }

  parts.push(sh(request.url))

  // 多行用「反斜杠 + 换行」拼，可直接粘贴到 bash / cmd（Windows curl 亦接受 ^ 之外的反斜杠换行）
  return parts.length <= 2 ? parts.join(' ') : `${parts[0]} \\\n  ${parts.slice(1).join(' \\\n  ')}`
}

/** 生成 JavaScript fetch 片段（清单 ①.10） */
export function generateJavaScript(request: EffectiveRequest): string {
  const headers = effectiveHeaders(request)
  const members: string[] = []

  members.push(`  method: ${js(request.method.toUpperCase())}`)

  if (headers.length > 0) {
    const entries = headers.map(([key, value]) => `    ${js(key)}: ${js(value)},`).join('\n')
    members.push(`  headers: {\n${entries}\n  }`)
  }

  const before: string[] = []
  if (request.bodyKind === 'raw' && request.bodyText) {
    members.push(`  body: ${js(request.bodyText)}`)
  } else if (request.bodyKind === 'urlencoded') {
    const body = urlencodedBody(request.urlencodedRows)
    if (body) members.push(`  body: ${js(body)}`)
  } else if (request.bodyKind === 'formdata') {
    // form-data 在 fetch 里只能用 FormData 对象，且要先逐项 append 再传给 body
    before.push('const form = new FormData();')
    for (const row of request.formRows) {
      if (row.enabled === false || !row.key) continue
      before.push(`form.append(${js(row.key)}, ${js(row.value ?? '')});`)
    }
    members.push('  body: form')
  }

  const lines: string[] = ['// Node 18+ / 浏览器内置 fetch']
  if (request.bodyKind === 'formdata') {
    // 浏览器里 `form.append("file", fileInput.files[0])` 直接可用；
    // Node 下没有 File 全局对象，得先 `new Blob([await fs.readFile(path)])`
    lines.push('// 文件项在 Node 下要先读成 Blob：form.append(key, new Blob([await fs.readFile(path)]))')
  }
  lines.push(...before)
  lines.push(`const response = await fetch(${js(request.url)}, {`)
  // 🔴 用 `join(',\n')` 一次性拼**全部**成员，不要把 body 另起一行 push：
  // 那样 headers 对象与 body 之间会漏掉逗号（生成出来的 JS 是语法错误）。
  // 成员文本里**不带**尾逗号，由 join 统一补 —— 最后一个成员才不会有悬空逗号。
  lines.push(members.join(',\n'))
  lines.push('});')
  lines.push('')
  lines.push('const text = await response.text();')
  lines.push('console.log(response.status, response.headers.get("content-type"));')
  lines.push('console.log(text);')

  return lines.join('\n')
}

/** 生成 Python requests 片段（清单 ①.10） */
export function generatePython(request: EffectiveRequest): string {
  const lines: string[] = ['import requests', '']

  const headers = effectiveHeaders(request)
  if (headers.length > 0) {
    lines.push('headers = {')
    for (const [key, value] of headers) {
      lines.push(`    ${js(key)}: ${js(value)},`)
    }
    lines.push('}')
  } else {
    lines.push('headers = {}')
  }

  const args: string[] = [js(request.url), 'headers=headers']

  if (request.bodyKind === 'raw' && request.bodyText) {
    lines.push('')
    lines.push(`payload = ${js(request.bodyText)}`)
    args.push('data=payload.encode("utf-8")')
  } else if (request.bodyKind === 'urlencoded') {
    lines.push('')
    lines.push(`payload = ${js(urlencodedBody(request.urlencodedRows))}`)
    args.push('data=payload')
  } else if (request.bodyKind === 'formdata') {
    lines.push('')
    lines.push('files = {')
    const texts: string[] = []
    for (const row of request.formRows) {
      if (row.enabled === false || !row.key) continue
      if (row.isFile) {
        lines.push(`    ${js(row.key)}: open(${js(row.value)}, "rb"),`)
      } else {
        texts.push(`    ${js(row.key)}: (None, ${js(row.value ?? '')}),`)
      }
    }
    lines.push('}')
    if (texts.length > 0) {
      lines.push('data = {')
      lines.push(texts.join('\n'))
      lines.push('}')
      args.push('data=data')
    }
    args.push('files=files')
  } else if (request.bodyKind === 'binary' && request.binaryFile) {
    lines.push('')
    lines.push(`with open(${js(request.binaryFile)}, "rb") as handle:`)
    lines.push('    payload = handle.read()')
    args.push('data=payload')
  }

  if (request.options.ignoreSslErrors) {
    args.push('verify=False')
  }

  if (request.options.proxyUrl) {
    lines.push('')
    lines.push(`proxies = {"http": ${js(request.options.proxyUrl)}, "https": ${js(request.options.proxyUrl)}}`)
    args.push('proxies=proxies')
  }

  lines.push(`response = requests.${request.method.toLowerCase()}(`)
  for (const arg of args) {
    lines.push(`    ${arg},`)
  }
  lines.push(')')
  lines.push('')
  lines.push('print(response.status_code)')
  lines.push('print(response.headers.get("content-type"))')
  lines.push('print(response.text)')

  return lines.join('\n')
}

/** 可选代码语言 */
export type CodeLanguage = 'curl' | 'javascript' | 'python'

/** 语言展示名 */
export const CODE_LANGUAGE_LABELS: Record<CodeLanguage, string> = {
  curl: 'cURL',
  javascript: 'JavaScript (fetch)',
  python: 'Python (requests)',
}

/** 按语言分派 */
export function generateCode(language: CodeLanguage, request: EffectiveRequest): string {
  switch (language) {
    case 'javascript':
      return generateJavaScript(request)
    case 'python':
      return generatePython(request)
    default:
      return generateCurl(request)
  }
}
