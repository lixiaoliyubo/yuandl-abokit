/**
 * 编解码工具（纯前端实现）
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Yuandl.Extensions/Helpers/UrlHelper.cs`、`HtmlHelper.cs`
 * 与 `Yuandl.Common/Helper/StringHelper.cs`。
 *
 * **为什么没有搬 C# 代码**：这些都是纯逻辑 Helper（只依赖 BCL 的字符串与编码 API），
 * Web 侧有等价实现 —— 搬到 C# 只会多一次桥接往返。
 * 判据见 README §6.9：按「是否触碰系统边界」分类，纯逻辑用前端实现。
 */

/** 转换方向 */
export type CodecMode = 'encode' | 'decode'

// ---------------------------------------------------------------------------
// URL
// ---------------------------------------------------------------------------

/**
 * URL 编码。
 *
 * ⚠️ **与 C# `Uri.EscapeDataString` 有细微差异，这里已补齐**：
 * JS 的 `encodeURIComponent` 不编码 `! ' ( ) *`，而 `EscapeDataString` 会编码它们。
 * 不补这一步的话，同一段文本在旧版与新版会产出**不同结果**（虽然都能解码），
 * 对"逐字符比对"式的验收会造成假失败。
 */
export function encodeUrl(value: string): string {
  return encodeURIComponent(value).replace(
    /[!'()*]/g,
    (char) => `%${char.charCodeAt(0).toString(16).toUpperCase()}`,
  )
}

/**
 * URL 解码。
 *
 * 非法百分号序列会抛 `URIError` —— 由调用方捕获后展示给用户（旧实现是返回异常消息字符串，
 * 会把它和正常结果混在一起，容易误当成解码成功）。
 */
export function decodeUrl(value: string): string {
  return decodeURIComponent(value)
}

// ---------------------------------------------------------------------------
// HTML
// ---------------------------------------------------------------------------

/**
 * HTML 编码，对齐 .NET `HttpUtility.HtmlEncode`：编码 `& < > " '`
 * （`'` 输出 `&#39;`，与 .NET 一致）。
 */
export function encodeHtml(value: string): string {
  return value
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/'/g, '&#39;')
}

/** 常见命名实体（只收录会实际遇到的；其余保持原样，避免"猜错不如不改"） */
const NAMED_ENTITIES: Record<string, string> = {
  amp: '&',
  lt: '<',
  gt: '>',
  quot: '"',
  apos: "'",
  nbsp: '\u00A0',
}

/**
 * HTML 解码：处理命名实体与十进制 / 十六进制数字实体。
 *
 * **刻意不用 `textarea.innerHTML` 技巧**：那会引入一次真实 DOM 解析，
 * 行为依赖浏览器对非标准标记的容错，不如这里的显式白名单可控 ——
 * 解码这类"看起来无害"的操作，恰恰最不该隐藏解析器。
 */
export function decodeHtml(value: string): string {
  return value.replace(
    /&(#[xX]?[0-9a-fA-F]+|[a-zA-Z][a-zA-Z0-9]*);/g,
    (match, body: string) => {
      if (body.startsWith('#x') || body.startsWith('#X')) {
        return fromCodePoint(match, Number.parseInt(body.slice(2), 16))
      }

      if (body.startsWith('#')) {
        return fromCodePoint(match, Number.parseInt(body.slice(1), 10))
      }

      return NAMED_ENTITIES[body.toLowerCase()] ?? match
    },
  )
}

function fromCodePoint(original: string, code: number): string {
  if (!Number.isInteger(code) || code < 0 || code > 0x10ffff) {
    return original
  }

  try {
    return String.fromCodePoint(code)
  } catch {
    return original
  }
}

// ---------------------------------------------------------------------------
// 字符串转义（C# 风格转义序列）
// ---------------------------------------------------------------------------

/**
 * 把不可见控制字符转成可见的转义序列。
 *
 * ⚠️ **相对旧实现补了一处**：旧版**没有转义反斜杠本身**，
 * 于是 `\n`（换行）与字面量 `\n`（两个字符）转义后**长得一样**，无法可靠还原。
 * 这里把 `\` 一并转义，保证 `unescape(escape(x)) === x`。
 */
export function escapeString(value: string): string {
  // 顺序关键：先处理反斜杠，否则会把后面新生成的 `\` 再转义一次
  return value
    .replace(/\\/g, '\\\\')
    .replace(/\n/g, '\\n')
    .replace(/\r/g, '\\r')
    .replace(/\t/g, '\\t')
    .replace(/\f/g, '\\f')
    .replace(/\v/g, '\\v')
    .replace(/\0/g, '\\0')
}

/** 反转义；未知转义序列**原样保留**（不猜、不丢字符） */
export function unescapeString(value: string): string {
  return value.replace(/\\(.)/g, (match, char: string) => {
    switch (char) {
      case 'n':
        return '\n'
      case 'r':
        return '\r'
      case 't':
        return '\t'
      case 'f':
        return '\f'
      case 'v':
        return '\v'
      case '0':
        return '\0'
      case '\\':
        return '\\'
      default:
        return match
    }
  })
}
