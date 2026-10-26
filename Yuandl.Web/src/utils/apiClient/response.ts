import type { ApiHttpResponse } from '@/types/host'
import { parseJson, type JsonNode } from '../jsonParser.ts'

/**
 * 响应呈现相关的纯函数
 * ----------------------------------------------------------------------------
 * 全部放前端：只是"把宿主回推的字节流渲染成人能看的东西"，不碰系统边界。
 */

/**
 * 字节数 → 人类可读。
 *
 * ```csharp
 * string[] sizes = { "B", "KB", "MB", "GB" };   // 只到 GB，没有 TB
 * int order = 0; double len = bytes;
 * while (len >= 1024 && order < sizes.Length - 1) { order++; len /= 1024; }
 * return $"{len:0.##} {sizes[order]}";           // 最多两位小数，去掉尾零
 * ```
 *
 * 🔴 `0.##` 是"**去尾零**"而不是"固定两位"：1024 → `1 KB`（不是 `1.00 KB`）、
 * 1536 → `1.5 KB`（不是 `1.50 KB`）。写成 `toFixed(2)` 会让每个响应大小
 * 多两个字符。单位表也**不含 TB**：上限是 GB，
 * 4 TiB 会显示成 `4096 GB` —— 这是旧行为，照搬。
 */
export function formatBytes(bytes: number): string {
  if (!Number.isFinite(bytes) || bytes < 0) return '-'

  const units = ['B', 'KB', 'MB', 'GB']
  let order = 0
  let value = bytes
  while (value >= 1024 && order < units.length - 1) {
    order += 1
    value /= 1024
  }

  // `toFixed(2)` 后剥掉尾零与孤立的小数点，等价于 C# 的 `0.##`
  const text = value.toFixed(2).replace(/\.?0+$/, '')
  return `${text} ${units[order]}`
}

/**
 * 耗时文本。
 *
 * ⚠️ 超过 1 秒改用秒展示，纯呈现层改动，不改变任何数值。
 */
export function formatDuration(ms: number): string {
  if (!Number.isFinite(ms)) return '-'
  if (ms < 1000) return `${ms} ms`
  return `${(ms / 1000).toFixed(2)} s`
}

/**
 * 无损 JSON 美化。
 *
 * 🔴 不用 `JSON.stringify(JSON.parse(text))`：那样会把**数字原文**丢掉 ——
 * `{"id": 1234567890123456789}` 这类雪花 ID / i64 主键会变成
 * `1234567890123456800`，而接口调试工具呈现出错位的 ID 是致命的。
 * 这里复用工程已有的保序+保原文解析器（`utils/jsonParser.ts`，
 * 当初为「JSON 转实体类」逐字节对齐而写）。
 */
export function prettyJsonLossless(text: string, indentWidth = 2): string {
  const root = parseJson(text)
  return serializeJson(root, 0, indentWidth)
}

/** 序列化 JSON。 */
function serializeJson(node: JsonNode, depth: number, width: number): string {
  const pad = ' '.repeat(depth * width)
  const padInner = ' '.repeat((depth + 1) * width)

  switch (node.kind) {
    case 'object': {
      if (node.members.length === 0) return '{}'
      const body = node.members
        .map((member) => `${padInner}${JSON.stringify(member.name)}: ${serializeJson(member.value, depth + 1, width)}`)
        .join(',\n')
      return `{\n${body}\n${pad}}`
    }
    case 'array': {
      if (node.items.length === 0) return '[]'
      const body = node.items
        .map((item) => `${padInner}${serializeJson(item, depth + 1, width)}`)
        .join(',\n')
      return `[\n${body}\n${pad}]`
    }
    case 'string':
      return JSON.stringify(node.value)
    case 'number':
      // 原样回写：这是本函数存在的唯一理由
      return node.raw
    case 'boolean':
      return node.value ? 'true' : 'false'
    default:
      return 'null'
  }
}

/**
 * XML 美化（零依赖，不引第三方库）。
 *
 * 判据很窄：只在"标签结构规整"时才重排，遇到 CDATA / 注释 / 处理指令就整段放弃美化、
 * 原样返回 —— 带内联脚本或特殊段的 XML 盲目重排会改语义，宁可不美化也不能改错。
 */
export function prettyXml(text: string, indentWidth = 2): string {
  if (/<!\[CDATA\[|<!--|<\?/.test(text)) {
    return text
  }

  const tokens = text.replace(/>\s*</g, '><').split(/(?=<)/).filter((token) => token.trim().length > 0)
  const lines: string[] = []
  let depth = 0

  for (const token of tokens) {
    const trimmed = token.trim()
    const isClosing = /^<\//.test(trimmed)
    const isSelfClosing = /\/>$/.test(trimmed)
    const isDeclaration = /^<[?!]/.test(trimmed)
    const isOpen = /^<[^/?!]/.test(trimmed) && !isSelfClosing

    if (isClosing) depth = Math.max(0, depth - 1)
    lines.push(' '.repeat(depth * indentWidth) + trimmed)
    if (isOpen && !isClosing && !isDeclaration) depth++
  }

  return lines.join('\n')
}

/** 响应正文的语言判定（决定要不要格式化、用哪套格式、代码高亮走哪条路） */
export type BodyLanguage = 'json' | 'xml' | 'html' | 'text' | 'binary'

/** 检测语言。 */
export function detectLanguage(contentType: string | null | undefined, body: string): BodyLanguage {
  const type = (contentType ?? '').toLowerCase()

  if (type.includes('json') || type.includes('+json')) return 'json'
  if (type.includes('html')) return 'html'
  if (type.includes('xml') || type.includes('+xml') || type.includes('soap')) return 'xml'

  const trimmed = body.trimStart()
  if (trimmed.startsWith('{') || trimmed.startsWith('[')) return 'json'
  if (trimmed.startsWith('<?xml') || /^<[A-Za-z_][\w.:-]*[\s>/]/.test(trimmed)) return 'xml'
  if (/^<!doctype html/i.test(trimmed) || /^<html/i.test(trimmed)) return 'html'

  return 'text'
}

/** 美化尝试结果 */
export interface PrettyResult {
  text: string
  /** 是否真的美化成功；失败时 `text` 是原文，`error` 给出原因 */
  applied: boolean
  error?: string
}

/**
 * 尝试美化正文；**失败不抛异常**，返回原文 + 原因。
 *
 * 不抛的理由：响应正文是"用户给什么就显示什么"的不可信输入，
 * 一个格式错误不该把整个响应面板打成异常态 —— 原始文本本身仍有价值。
 */
export function prettyBody(body: string, language: BodyLanguage): PrettyResult {
  if (language === 'binary' || !body) {
    return { text: body ?? '', applied: false }
  }

  try {
    if (language === 'json') {
      return { text: prettyJsonLossless(body), applied: true }
    }
    if (language === 'xml') {
      const pretty = prettyXml(body)
      return { text: pretty, applied: pretty !== body }
    }
  } catch (error) {
    return {
      text: body,
      applied: false,
      error: error instanceof Error ? error.message : String(error),
    }
  }

  return { text: body, applied: false }
}

/** 响应状态行的语义分类（「未发送 / 已取消」这两类固定文案由视图层翻译） */
export type StatusLineKind = 'notSent' | 'canceled' | 'error' | 'ok'

/**
 * 状态行的语义分类。
 *
 * 🔴 「未发送 / 已取消」是**界面文案**，工具层不碰语言 —— 由视图按 kind
 *    取对应词条（`pages.apiClientResponse.statusNotSent` / `statusCanceled`）。
 */
export function statusLineKind(response: ApiHttpResponse | null): StatusLineKind {
  if (!response) return 'notSent'
  if (!response.ok) return response.errorCode === 'Canceled' ? 'canceled' : 'error'
  return 'ok'
}

/** 响应状态行的展示文本，如 `200 OK`（仅在有实际响应时有值） */
export function statusLine(response: ApiHttpResponse | null): string {
  if (!response) return ''
  if (!response.ok) return response.errorCode ?? 'Error'

  const text = response.statusText?.trim()
  return text ? `${response.statusCode} ${text}` : String(response.statusCode)
}

/** 从 `Content-Type` 推断字符集展示（响应区小字提示） */
export function charsetLabel(response: ApiHttpResponse | null): string {
  if (!response?.charset) return ''
  return response.charset
}

/** 把响应头里的某个头取出来（大小写不敏感） */
export function headerValue(headers: Array<{ key: string; value: string }>, name: string): string {
  const found = headers.find((h) => h.key.toLowerCase() === name.toLowerCase())
  return found?.value ?? ''
}
