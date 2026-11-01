/**
 * HTTP 原始报文解析
 * 粘贴浏览器 DevTools 里「Copy as cURL」的响应、或 `curl -v` 的输出、
 * 或直接从抓包工具复制的原始报文，解析成结构化表格。
 *
 * 解析要点（都是实际踩过的坑）：
 *   1. **CRLF vs LF**：HTTP 规范要求 CRLF，但很多工具导出时写成 LF，两种都要吃；
 *   2. **头部折行**：RFC 7230 允许 header 续行（下一行以空格/Tab 开头），要拼接；
 *   3. **chunked 编码**：body 前面有 `size\r\n` 分块标记，要还原；
 *   4. **首行是请求行还是状态行**：以 `HTTP/` 开头是响应，否则是 `METHOD path HTTP/x`。
 */

/** 报文类型：请求行开头 / 状态行开头 / 都识别不出 */
export type MessageKind = 'request' | 'response' | 'unknown'

/** 一个 HTTP 头部（已拼接折行，值为去掉首尾空白后的结果） */
export interface HttpHeader {
  /** 头部名，保留原始大小写 */
  name: string
  /** 头部值 */
  value: string
}

/**
 * 解析过程中的提示。
 * 🔴 只带 **key + 参数**，不带成品文案 —— 成品文案在词条表里，
 *    由页面用 `t('pages.httpMessage.notes.' + note.key, note.params)` 取值。
 */
export interface HttpNote {
  /** 词条 key（`pages.httpMessage.notes.*`） */
  key: string
  /** 插值参数，如折行条数 `count`、无法解析的头部原文 `line` */
  params?: Record<string, string | number>
}

/** 解析结果 */
export interface ParsedHttp {
  /** 报文类型，决定下方哪些字段有值 */
  kind: MessageKind
  /** 请求行/状态行的原始文本 */
  startLine: string
  /** 请求 */
  method?: string
  /** 请求路径（含查询串）；仅请求报文有 */
  path?: string
  /** 响应 */
  statusCode?: number
  /** 状态行里的原因短语（如 `OK`）；仅响应报文有 */
  statusText?: string
  /** 响应或请求所用的 HTTP 版本 */
  version?: string
  /** 头部列表，按报文出现顺序，重复头部各自保留 */
  headers: HttpHeader[]
  /** 原始 body（已解 chunked） */
  body: string
  /** body 的字节数 */
  bodyBytes: number
  /** 是否解过 chunked */
  dechunked: boolean
  /** 解析过程中的提示（如头部折行已拼接） */
  notes: HttpNote[]
}

/** 归一化换行：CRLF / CR → LF */
function normalizeNewlines(text: string): string {
  return text.replace(/\r\n/g, '\n').replace(/\r/g, '\n')
}

/** 解 chunked 编码；失败则原样返回 */
export function dechunk(body: string): { text: string; ok: boolean } {
  const lines = body.split('\n')
  const out: string[] = []
  let index = 0
  let ok = true

  while (index < lines.length) {
    const sizeLine = lines[index].trim()
    if (!sizeLine) {
      index++
      continue
    }
    // 去掉 chunk 扩展（`1a; ext=val`）
    const sizeHex = sizeLine.split(';')[0].trim()
    if (!/^[0-9a-fA-F]+$/.test(sizeHex)) {
      ok = false
      break
    }
    const size = parseInt(sizeHex, 16)
    if (size === 0) {
      // 末尾可能有 trailer，忽略
      break
    }
    // chunk 数据从下一行开始，占 size 个字符（按 UTF-8 近似：这里用行重组）
    let collected = ''
    let consumed = 0
    let cursor = index + 1
    while (cursor < lines.length && consumed < size) {
      const piece = lines[cursor]
      collected += piece
      consumed += piece.length + 1 // +1 是换行
      cursor++
    }
    out.push(collected.slice(0, size))
    index = cursor
  }

  if (!ok || out.length === 0) {
    return { text: body, ok: false }
  }
  return { text: out.join(''), ok: true }
}

/** 尝试 pretty-print JSON body */
export function prettifyBody(body: string, contentType: string): string {
  const trimmed = body.trim()
  if (!trimmed) {
    return ''
  }
  const looksJson =
    /json/i.test(contentType) || trimmed.startsWith('{') || trimmed.startsWith('[')
  if (!looksJson) {
    return body
  }
  try {
    return JSON.stringify(JSON.parse(trimmed), null, 2)
  } catch {
    return body
  }
}

/** 解析原始 HTTP 报文 */
export function parseHttpMessage(raw: string): ParsedHttp {
  const notes: HttpNote[] = []
  const text = normalizeNewlines(raw).replace(/^\n+/, '')

  const result: ParsedHttp = {
    kind: 'unknown',
    startLine: '',
    headers: [],
    body: '',
    bodyBytes: 0,
    dechunked: false,
    notes,
  }

  if (!text.trim()) {
    return result
  }

  const separatorIndex = text.indexOf('\n\n')
  const headPart = separatorIndex >= 0 ? text.slice(0, separatorIndex) : text
  let bodyPart = separatorIndex >= 0 ? text.slice(separatorIndex + 2) : ''

  const headLines = headPart.split('\n')
  result.startLine = headLines[0].trim()

  // 首行判定
  if (/^HTTP\/\d/i.test(result.startLine)) {
    result.kind = 'response'
    const match = /^(HTTP\/[\d.]+)\s+(\d{3})\s*(.*)$/i.exec(result.startLine)
    if (match) {
      result.version = match[1]
      result.statusCode = Number(match[2])
      result.statusText = match[3].trim()
    }
  } else {
    const match = /^([A-Z]+)\s+(\S+)\s+(HTTP\/[\d.]+)$/i.exec(result.startLine)
    if (match) {
      result.kind = 'request'
      result.method = match[1].toUpperCase()
      result.path = match[2]
      result.version = match[3]
    }
  }

  // 头部（含续行拼接）
  let currentName = ''
  let currentValue = ''
  let folded = 0

  /** 冲刷。 */
  const flush = (): void => {
    if (currentName) {
      result.headers.push({ name: currentName, value: currentValue.trim() })
      currentName = ''
      currentValue = ''
    }
  }

  for (let i = 1; i < headLines.length; i++) {
    const line = headLines[i]
    if (!line.trim()) {
      continue
    }
    if (/^[ \t]/.test(line)) {
      // 折行续接
      currentValue += ` ${line.trim()}`
      folded++
      continue
    }
    flush()
    const colon = line.indexOf(':')
    if (colon < 0) {
      notes.push({ key: 'unparsableHeader', params: { line: line.slice(0, 60) } })
      continue
    }
    currentName = line.slice(0, colon).trim()
    currentValue = line.slice(colon + 1).trim()
  }
  flush()

  if (folded > 0) {
    notes.push({ key: 'foldedHeaders', params: { count: folded } })
  }

  // chunked
  const transferEncoding = result.headers.find((h) => h.name.toLowerCase() === 'transfer-encoding')
  if (transferEncoding && /chunked/i.test(transferEncoding.value) && bodyPart) {
    const { text: decoded, ok } = dechunk(bodyPart)
    if (ok) {
      bodyPart = decoded
      result.dechunked = true
      notes.push({ key: 'chunkedDecoded' })
    } else {
      notes.push({ key: 'chunkedIncomplete' })
    }
  }

  result.body = bodyPart
  result.bodyBytes = new TextEncoder().encode(bodyPart).length
  return result
}

/** 取某个头部的值（大小写不敏感） */
export function headerValue(headers: readonly HttpHeader[], name: string): string {
  const target = name.toLowerCase()
  return headers.find((h) => h.name.toLowerCase() === target)?.value ?? ''
}

/** 生成 curl 命令（仅对请求有效） */
export function toCurl(parsed: ParsedHttp, baseUrl = ''): string {
  if (parsed.kind !== 'request') {
    return ''
  }

  const host = headerValue(parsed.headers, 'host')
  const url = baseUrl || (host ? `http://${host}${parsed.path ?? '/'}` : (parsed.path ?? ''))

  const parts: string[] = [`curl -X ${parsed.method ?? 'GET'}`]
  parts.push(`  '${url}'`)

  for (const header of parsed.headers) {
    const lower = header.name.toLowerCase()
    // Host / Content-Length / Connection 由 curl 自己处理
    if (lower === 'host' || lower === 'content-length' || lower === 'connection') {
      continue
    }
    parts.push(`  -H '${header.name}: ${header.value}'`)
  }

  if (parsed.body) {
    parts.push(`  --data-raw '${parsed.body.replace(/'/g, "'\\''")}'`)
  }

  return parts.join(' \\\n')
}

/** 状态码 → 语义 */
export function statusTone(code: number | undefined): 'success' | 'info' | 'warning' | 'danger' | 'primary' {
  if (!code) return 'info'
  if (code < 200) return 'info'
  if (code < 300) return 'success'
  if (code < 400) return 'primary'
  if (code < 500) return 'warning'
  return 'danger'
}

/** 演示报文 */
export const REQUEST_DEMO = `POST /api/v1/users HTTP/1.1
Host: api.example.com
User-Agent: Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36
Content-Type: application/json
Accept: application/json, text/plain, */*
Authorization: Bearer eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiIxMjM0In0.abc
Content-Length: 52

{"name":"张三","email":"zhangsan@example.com","age":28}`

export const RESPONSE_DEMO = `HTTP/1.1 200 OK
Date: Wed, 22 Oct 2026 15:30:00 GMT
Content-Type: application/json; charset=utf-8
Content-Length: 96
Connection: keep-alive
Cache-Control: no-cache
X-Request-Id: 7f3c2a9e-1b4d-4e8f-9a2c-5d6e7f8a9b0c

{"code":0,"message":"ok","data":{"id":1024,"name":"张三","roles":["admin","user"]}}`
