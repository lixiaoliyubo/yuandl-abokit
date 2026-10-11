/**
 * JSON 解析器（保序 + 保留数字原文）
 * ----------------------------------------------------------------------------
 * 为什么不用原生 `JSON.parse`？旧工程走的是 `System.Text.Json.JsonDocument`，
 * 它在三件事上与 `JSON.parse` 不同，而这些差异**会直接改变生成结果**：
 *
 *   1. **键顺序**：`JSON.parse` 会把"整数样式的键"提前
 *      （`{"2":"a","1":"b"}` → `Object.keys` 得到 `["1","2"]`），
 *      而 `JsonDocument.EnumerateObject()` 严格保持出现顺序。
 *   2. **重复键**：`JSON.parse` 后者覆盖前者；`EnumerateObject` 会把重复键**逐个列出**。
 *   3. **数字原文**：`JsonElement.ToString()` 对数字返回**原始文本**，
 *      所以 `1.0` 会被判成浮点（含 `.`），而 `JSON.parse` 只给 `1`（整数）→ 类型判断会翻。
 *
 * 因此这里手写一个递归下降解析器，输出结构直接镜像 `JsonElement` 的 `ValueKind` 语义。
 * 它同样是纯逻辑，按 README §6.9 的判据放在前端。
 */

/** 解析结果节点 —— 与 `JsonElement.ValueKind` 一一对应 */
export type JsonNode =
  | { readonly kind: 'object'; readonly members: readonly JsonMember[] }
  | { readonly kind: 'array'; readonly items: readonly JsonNode[] }
  | { readonly kind: 'string'; readonly value: string }
  | { readonly kind: 'number'; readonly raw: string }
  | { readonly kind: 'boolean'; readonly value: boolean }
  | { readonly kind: 'null' }

export interface JsonMember {
  readonly name: string
  readonly value: JsonNode
}

/** 与 `JsonDocumentOptions.MaxDepth` 的默认值保持一致 */
const MAX_DEPTH = 64

export class JsonParseError extends Error {
  readonly position: number

  constructor(message: string, position: number) {
    super(`${message}（第 ${position + 1} 个字符）`)
    this.name = 'JsonParseError'
    this.position = position
  }
}

const WHITESPACE = new Set([' ', '\t', '\n', '\r'])

class JsonReader {
  // ⚠️ 刻意不写 `constructor(private readonly text: string)`：
  //    TS 的「参数属性」不是可擦除语法，Node 的 `--experimental-strip-types`
  //    会直接拒绝（单测需要直接加载本文件）。同理不能用 enum / namespace。
  private readonly text: string
  private pos = 0

  constructor(text: string) {
    this.text = text
  }

  read(): JsonNode {
    this.skipWhitespace()
    if (this.pos >= this.text.length) {
      throw new JsonParseError('输入为空', this.pos)
    }

    const node = this.readValue(0, '根节点')
    this.skipWhitespace()
    if (this.pos < this.text.length) {
      throw new JsonParseError('根节点结束后仍有内容', this.pos)
    }
    return node
  }

  private readValue(depth: number, context: string): JsonNode {
    if (depth > MAX_DEPTH) {
      throw new JsonParseError(`嵌套层级超过 ${MAX_DEPTH} 层（与 .NET 默认上限一致）`, this.pos)
    }

    const ch = this.text[this.pos]
    switch (ch) {
      case '{':
        return this.readObject(depth, context)
      case '[':
        return this.readArray(depth, context)
      case '"':
        return { kind: 'string', value: this.readString() }
      case 't':
        this.expectLiteral('true')
        return { kind: 'boolean', value: true }
      case 'f':
        this.expectLiteral('false')
        return { kind: 'boolean', value: false }
      case 'n':
        this.expectLiteral('null')
        return { kind: 'null' }
      default:
        if (ch === '-' || (ch >= '0' && ch <= '9')) {
          return { kind: 'number', raw: this.readNumber() }
        }
        throw new JsonParseError(`意外的字符 ${JSON.stringify(ch)}`, this.pos)
    }
  }

  private readObject(depth: number, context: string): JsonNode {
    this.pos += 1 // '{'
    const members: JsonMember[] = []
    this.skipWhitespace()

    if (this.text[this.pos] === '}') {
      this.pos += 1
      return { kind: 'object', members }
    }

    for (;;) {
      this.skipWhitespace()
      if (this.text[this.pos] !== '"') {
        throw new JsonParseError(`对象的键必须是双引号字符串（${context}）`, this.pos)
      }
      const name = this.readString()

      this.skipWhitespace()
      if (this.text[this.pos] !== ':') {
        throw new JsonParseError('键后面缺少冒号', this.pos)
      }
      this.pos += 1

      this.skipWhitespace()
      // 重复键**不合并** —— 与 EnumerateObject 的行为一致
      members.push({ name, value: this.readValue(depth + 1, `键 ${JSON.stringify(name)}`) })

      this.skipWhitespace()
      const next = this.text[this.pos]
      if (next === ',') {
        this.pos += 1
        continue
      }
      if (next === '}') {
        this.pos += 1
        return { kind: 'object', members }
      }
      throw new JsonParseError('对象中缺少逗号或右花括号', this.pos)
    }
  }

  private readArray(depth: number, context: string): JsonNode {
    this.pos += 1 // '['
    const items: JsonNode[] = []
    this.skipWhitespace()

    if (this.text[this.pos] === ']') {
      this.pos += 1
      return { kind: 'array', items }
    }

    for (;;) {
      this.skipWhitespace()
      items.push(this.readValue(depth + 1, `${context} 的元素`))

      this.skipWhitespace()
      const next = this.text[this.pos]
      if (next === ',') {
        this.pos += 1
        continue
      }
      if (next === ']') {
        this.pos += 1
        return { kind: 'array', items }
      }
      throw new JsonParseError('数组中缺少逗号或右方括号', this.pos)
    }
  }

  private readString(): string {
    this.pos += 1 // 开引号
    let result = ''

    for (;;) {
      if (this.pos >= this.text.length) {
        throw new JsonParseError('字符串没有闭合', this.pos)
      }

      const ch = this.text[this.pos]
      if (ch === '"') {
        this.pos += 1
        return result
      }

      if (ch === '\\') {
        this.pos += 1
        const escape = this.text[this.pos]
        switch (escape) {
          case '"':
            result += '"'
            break
          case '\\':
            result += '\\'
            break
          case '/':
            result += '/'
            break
          case 'b':
            result += '\b'
            break
          case 'f':
            result += '\f'
            break
          case 'n':
            result += '\n'
            break
          case 'r':
            result += '\r'
            break
          case 't':
            result += '\t'
            break
          case 'u': {
            const hex = this.text.slice(this.pos + 1, this.pos + 5)
            if (!/^[0-9a-fA-F]{4}$/.test(hex)) {
              throw new JsonParseError('\\u 转义需要 4 位十六进制', this.pos)
            }
            result += String.fromCharCode(parseInt(hex, 16))
            this.pos += 4
            break
          }
          default:
            throw new JsonParseError(`不支持的转义 \\${escape}`, this.pos)
        }
        this.pos += 1
        continue
      }

      // JSON 规范：控制字符必须转义
      if (ch < ' ') {
        throw new JsonParseError('字符串中存在未转义的控制字符', this.pos)
      }

      result += ch
      this.pos += 1
    }
  }

  private readNumber(): string {
    const rest = this.text.slice(this.pos)
    const match = /^-?(?:0|[1-9]\d*)(?:\.\d+)?(?:[eE][+-]?\d+)?/.exec(rest)
    if (!match) {
      throw new JsonParseError('数字格式不合法', this.pos)
    }

    // 关键：返回**原始文本**，不转成 number
    const raw = match[0]
    this.pos += raw.length
    return raw
  }

  private expectLiteral(literal: string): void {
    if (this.text.slice(this.pos, this.pos + literal.length) !== literal) {
      throw new JsonParseError(`期望字面量 ${literal}`, this.pos)
    }
    this.pos += literal.length
  }

  private skipWhitespace(): void {
    while (this.pos < this.text.length && WHITESPACE.has(this.text[this.pos])) {
      this.pos += 1
    }
  }
}

/** 解析 JSON 文本为可保序遍历的节点树 */
export function parseJson(text: string): JsonNode {
  return new JsonReader(text).read()
}
