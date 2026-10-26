/**
 * 数据格式化工具（零依赖）
 * ----------------------------------------------------------------------------
 *
 * **为什么是零依赖实现**：
 * - JSON 用原生 `JSON.parse` / `JSON.stringify` —— .NET 侧也是 `JsonSerializer`，语义一致；
 * - XML 用浏览器原生 `DOMParser` 解析 + **手写序列化**。不引第三方 XML 美化库，
 *   是因为缩进规则本身很简单，而多一个依赖就多一处版本与体积负担。
 */

// ---------------------------------------------------------------------------
// JSON
// ---------------------------------------------------------------------------

/** 缩进宽度（空格数） */
export const JSON_INDENT_WIDTH = 4

/** 格式化 JSON。 */
export function formatJson(text: string): string {
  const value: unknown = JSON.parse(text)
  return JSON.stringify(value, null, JSON_INDENT_WIDTH)
}

/** 返回压缩 JSON。 */
export function compressJson(text: string): string {
  const value: unknown = JSON.parse(text)
  return JSON.stringify(value)
}

/** JSON 树节点类型 */
export type JsonNodeKind = 'object' | 'array' | 'string' | 'number' | 'boolean' | 'null'

/** 供 `el-tree` 使用的节点 */
export interface JsonTreeNode {
  /** 展示文本，如 `name: "value"` 或 `[2 项]` */
  label: string
  /** 唯一键（el-tree 需要） */
  key: string
  /** 节点类型，用于着色 */
  kind: JsonNodeKind
  /** 值的简短预览（叶子节点） */
  preview: string
  children?: JsonTreeNode[]
}

/** 构建 JSON 树。 */
export function buildJsonTree(value: unknown, key = 'root', label = 'root'): JsonTreeNode {
  const kind = detectKind(value)
  const node: JsonTreeNode = {
    label: `${label}: ${describeKind(kind)}`,
    key,
    kind,
    preview: previewOf(value, kind),
  }

  if (kind === 'object') {
    node.children = Object.entries(value as Record<string, unknown>).map(([childKey, childValue], index) =>
      buildJsonTree(childValue, `${key}.${childKey}`, childKey || `[${index}]`),
    )
  } else if (kind === 'array') {
    node.children = (value as unknown[]).map((childValue, index) =>
      buildJsonTree(childValue, `${key}[${index}]`, `[${index}]`),
    )
  }

  return node
}

/** 检测种类。 */
function detectKind(value: unknown): JsonNodeKind {
  if (value === null) {
    return 'null'
  }
  if (Array.isArray(value)) {
    return 'array'
  }

  switch (typeof value) {
    case 'object':
      return 'object'
    case 'string':
      return 'string'
    case 'number':
      return 'number'
    case 'boolean':
      return 'boolean'
    default:
      return 'null'
  }
}

/** 描述种类。 */
function describeKind(kind: JsonNodeKind): string {
  switch (kind) {
    case 'object':
    case 'array':
      return ''
    case 'string':
      return '字符串'
    case 'number':
      return '数字'
    case 'boolean':
      return '布尔'
    default:
      return 'null'
  }
}

/** 返回预览图。 */
function previewOf(value: unknown, kind: JsonNodeKind): string {
  switch (kind) {
    case 'object':
      return `{ ${Object.keys(value as object).length} 项 }`
    case 'array':
      return `[ ${(value as unknown[]).length} 项 ]`
    case 'string':
      return JSON.stringify(value)
    case 'number':
    case 'boolean':
      return String(value)
    default:
      return 'null'
  }
}

// ---------------------------------------------------------------------------
// JSON 解析（宽松模式 + 友好错误 + 节点计数）
// ---------------------------------------------------------------------------

/**
 * 🔴 i18n 说明：错误文案**不直接写死中文**，而是产出
 *    `{ key, params }` 结构，由页面用
 *    `t('pages.jsonFormat.errors.' + key, params)` 渲染。
 */
export interface JsonErrorText {
  /** 词条 key 后缀（拼在 `pages.jsonFormat.errors.` 之后） */
  key: string
  /** 词条插值参数 */
  params?: Record<string, unknown>
}

/** JSON 错误位置 */
export interface JsonErrorLocation {
  line: number
  col: number
}

/** JSON 解析结果（空 / 成功 / 失败 三态） */
export type JsonParseOutcome =
  | { status: 'empty' }
  | { status: 'ok'; value: unknown; elapsedMs: number }
  | {
      status: 'error'
      /** 错误文案（词条 key + 参数，由页面 t() 渲染） */
      error: JsonErrorText
      /** 原始英文错误（备查） */
      raw: string
      location: JsonErrorLocation | null
      elapsedMs: number
    }

/**
 * 解析一段 JSON 文本（带"保留转义"开关，与参考工具 `parseJson` 行为一致）。
 *
 * `keepEscape` 打开时先对反斜杠与 `"` 做一次再转义 —— 用于兼容从日志 / 代码
 * 里粘贴出来的、本身已带一层转义的 JSON 串。
 *
 * 失败时返回**结构化的位置信息**，供状态条展示"第 N 行第 M 列"并支持点击定位。
 */
export function parseJsonLoose(text: string, keepEscape: boolean): JsonParseOutcome {
  if (!text.trim()) {
    return { status: 'empty' }
  }

  const started = performance.now()
  const content = keepEscape ? text.replace(/\\/g, '\\\\').replace(/\\"/g, '\\\\"') : text

  try {
    return { status: 'ok', value: JSON.parse(content), elapsedMs: performance.now() - started }
  } catch (cause: unknown) {
    const raw = cause instanceof Error ? cause.message : String(cause)
    return {
      status: 'error',
      error: friendlyJsonError(raw),
      raw,
      location: locateJsonError(raw, text),
      elapsedMs: performance.now() - started,
    }
  }
}

/** 定位 JSON 错误。 */
export function locateJsonError(raw: string, text: string): JsonErrorLocation | null {
  const lineCol = raw.match(/line (\d+) column (\d+)/)
  if (lineCol) {
    return { line: Number(lineCol[1]), col: Number(lineCol[2]) }
  }

  const posMatch = raw.match(/at position (\d+)/)
  if (posMatch) {
    const before = text.slice(0, Number(posMatch[1]))
    const lines = before.split('\n')
    return { line: lines.length, col: lines[lines.length - 1].length + 1 }
  }

  return null
}

/**
 * 把 V8 的英文 JSON 报错映射成**词条 key + 参数**（未命中则退回 `unknown`）。
 *
 * 🔴 这里**不产出成品文案** —— 成品文案要交给页面的 `t()` 渲染，
 *    否则英文态下错误提示仍是中文。
 */
export function friendlyJsonError(raw: string): JsonErrorText {
  const table: Array<[RegExp, string]> = [
    [/Unexpected token '?(.+?)'?(?:,| in JSON)/, 'unexpectedToken'],
    [/Unexpected string in JSON/, 'unexpectedString'],
    [/Unterminated string in JSON/, 'unexpectedString'],
    [/Unexpected end of JSON input/, 'unexpectedEnd'],
    [/Expected double-quoted property name/, 'expectedQuotedKey'],
    [/Unexpected number in JSON/, 'unexpectedNumber'],
    [/Expected ',' or '}' after property value/, 'missingComma'],
    [/Unexpected non-whitespace character/, 'illegalChar'],
  ]

  for (const [pattern, key] of table) {
    const matched = raw.match(pattern)
    if (matched) {
      return key === 'unexpectedToken'
        ? { key, params: { token: matched[1] ?? '' } }
        : { key }
    }
  }

  return { key: 'unknown', params: { msg: raw } }
}

/** 统计 JSON 节点。 */
export function countJsonNodes(value: unknown): number {
  if (value === null || typeof value !== 'object') {
    return 1
  }

  let total = 1
  if (Array.isArray(value)) {
    for (const item of value) {
      total += countJsonNodes(item)
    }
  } else {
    for (const child of Object.values(value as Record<string, unknown>)) {
      total += countJsonNodes(child)
    }
  }
  return total
}

// ---------------------------------------------------------------------------
// JSON 自绘树模型（供 JsonFormatView 的递归树组件消费）
// ---------------------------------------------------------------------------

/** 标量节点类型（决定着色） */
export type JsonScalarKind = 'str' | 'num' | 'bool' | 'nul'

/** 自绘树的一个节点 */
export interface JsonTreeRow {
  /** 节点路径（数组下标为 number，对象键为 string） */
  path: Array<string | number>
  /** 键展示文本（根节点为空串；数组下标不带引号） */
  keyLabel: string
  /** 是否为数组元素 */
  isIndex: boolean
  /** 容器类型；标量节点为 null */
  container: null | 'object' | 'array'
  /** 容器项数 */
  size: number
  /** 标量类型；容器节点为 null */
  scalarKind: JsonScalarKind | null
  /** 标量展示文本（字符串带引号） */
  scalarText: string
  /**
   * 标量**编辑态**文本（不带引号，见 `formatScalarRaw`）。
   * 仅用于就地编辑输入框的预填值 —— 编辑时不该让用户看到 JSON 的包裹引号。
   */
  scalarRawText: string
  children: JsonTreeRow[]
}

/** 返回标量种类。 */
function scalarKindOf(value: unknown): JsonScalarKind {
  if (value === null) {
    return 'nul'
  }
  if (typeof value === 'string') {
    return 'str'
  }
  if (typeof value === 'number') {
    return 'num'
  }
  return 'bool'
}

/** 格式化标量。 */
function formatScalar(value: unknown): string {
  return typeof value === 'string' ? `"${value.replace(/\\/g, '\\\\').replace(/"/g, '\\"')}"` : String(value)
}

/**
 * 标量**编辑态**文本：就地编辑时输入框里预填的内容。
 * 与 `formatScalar` 的区别 —— 字符串**不带包裹引号**（引号只是 JSON 的展示语法，
 * 用户改的是字符串本身，不该逼他去拆引号；非字符串类型两者一致）。
 */
function formatScalarRaw(value: unknown): string {
  return typeof value === 'string' ? value : String(value)
}

/** 构建 JSON 树行。 */
export function buildJsonTreeRows(
  value: unknown,
  key: string | number | null,
  isIndex: boolean,
  path: Array<string | number> = [],
): JsonTreeRow {
  const node: JsonTreeRow = {
    path,
    keyLabel: key === null ? '' : isIndex ? `${key}` : `"${key}"`,
    isIndex,
    container: null,
    size: 0,
    scalarKind: null,
    scalarText: '',
    scalarRawText: '',
    children: [],
  }

  if (value !== null && typeof value === 'object') {
    if (Array.isArray(value)) {
      node.container = 'array'
      node.size = value.length
      node.children = value.map((item, index) => buildJsonTreeRows(item, index, true, [...path, index]))
    } else {
      node.container = 'object'
      const entries = Object.entries(value as Record<string, unknown>)
      node.size = entries.length
      node.children = entries.map(([childKey, childValue]) =>
        buildJsonTreeRows(childValue, childKey, false, [...path, childKey]),
      )
    }
    return node
  }

  node.scalarKind = scalarKindOf(value)
  node.scalarText = formatScalar(value)
  node.scalarRawText = formatScalarRaw(value)
  return node
}

/** 返回 JSON 行键。 */
export function jsonRowKey(path: Array<string | number>): string {
  return JSON.stringify(path)
}

// ---------------------------------------------------------------------------
// JSON 树就地编辑（点键改键名 / 点值改值）
// ---------------------------------------------------------------------------

export function normalizeJsonKey(raw: string): string {
  let key = String(raw).trim()
  if (key.length >= 2 && key.startsWith('"') && key.endsWith('"')) {
    key = key.slice(1, -1).trim()
  }
  return key
}

/**
 * 把用户在输入框里敲的原始字符串还原成 JSON 值。
 * 先按 JSON 解析（这样 `123` / `true` / `null` / `"x"` 能保留类型），
 * 失败则退化为普通字符串（与参考工具 `parseScalar` 一致）。
 */
export function parseJsonScalar(raw: string): unknown {
  const trimmed = raw.trim()
  if (!trimmed) {
    return ''
  }
  try {
    return JSON.parse(trimmed)
  } catch {
    return trimmed
  }
}

/** 设置 JSON 按照路径。 */
export function setJsonByPath(root: unknown, path: Array<string | number>, value: unknown): unknown {
  if (path.length === 0) {
    return value
  }

  let cursor = root as Record<string, unknown>
  for (let i = 0; i < path.length - 1; i += 1) {
    cursor = cursor[String(path[i])] as Record<string, unknown>
  }
  cursor[String(path[path.length - 1])] = value
  return root
}

/**
 * 按键路径改写对象键名。
 * 仅当父节点是**普通对象**（非数组）时有效；若目标键已存在则返回 false（不改）。
 */
export function renameJsonKey(
  root: unknown,
  path: Array<string | number>,
  newKey: string,
): boolean {
  if (path.length === 0) {
    return false
  }

  const parentPath = path.slice(0, -1)
  let parent: unknown = root
  for (const step of parentPath) {
    parent = (parent as Record<string, unknown>)[String(step)]
  }

  if (!parent || typeof parent !== 'object' || Array.isArray(parent)) {
    return false
  }

  const oldKey = String(path[path.length - 1])
  const target = parent as Record<string, unknown>
  if (oldKey === newKey) {
    return false
  }
  if (Object.prototype.hasOwnProperty.call(target, newKey)) {
    return false
  }

  // 保持键顺序：重建对象，在原位置替换键名
  const entries: Array<[string, unknown]> = Object.entries(target).map(([key, value]) =>
    key === oldKey ? [newKey, value] : [key, value],
  )
  for (const key of Object.keys(target)) {
    delete target[key]
  }
  for (const [key, value] of entries) {
    target[key] = value
  }
  return true
}

// ---------------------------------------------------------------------------
// JSON → XML
// ---------------------------------------------------------------------------

function safeXmlTag(name: string, fallback: string): string {
  return name.replace(/[^\w\u4e00-\u9fa5.-]/g, '_') || fallback
}

/** 转义 XML 文本。 */
function escapeXmlText(value: string): string {
  return value.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;')
}

/**
 * 把 JSON 值递归转换为 XML 文本。
 *
 * 规则（对齐参考工具 `jsonToXml`，也与常见 JSON→XML 约定一致）：
 * - 数组：**每一项复用同一个标签名**（不生成 `<item>` 包裹层）；
 * - 空对象 / 空数组：输出自闭合标签 `<key/>`；
 * - `null`：输出 `<key>null</key>`（保留 null 语义，不丢字段）；
 * - 字符串做实体转义，数字 / 布尔直接 `String()`；
 * - 标签名经 `safeXmlTag` 净化，非法字符 → `_`，避免产出坏 XML。
 *
 * @param value 已解析的 JSON 值
 * @param rootName 根标签名（默认 `root`）
 */
export function jsonToXml(value: unknown, rootName = 'root'): string {
  const lines: string[] = []
  const root = safeXmlTag(String(rootName || 'root'), 'root')

  /** 返回遍历结果。 */
  function walk(node: unknown, key: string, depth: number): void {
    const pad = '  '.repeat(depth)
    const tag = safeXmlTag(String(key), 'item')

    if (node === null) {
      lines.push(`${pad}<${tag}>null</${tag}>`)
      return
    }

    if (Array.isArray(node)) {
      if (node.length === 0) {
        lines.push(`${pad}<${tag}/>`)
      } else {
        for (const item of node) {
          walk(item, tag, depth)
        }
      }
      return
    }

    if (typeof node === 'object') {
      const entries = Object.entries(node as Record<string, unknown>)
      if (entries.length === 0) {
        lines.push(`${pad}<${tag}/>`)
      } else {
        lines.push(`${pad}<${tag}>`)
        for (const [childKey, childValue] of entries) {
          walk(childValue, childKey, depth + 1)
        }
        lines.push(`${pad}</${tag}>`)
      }
      return
    }

    if (typeof node === 'string') {
      lines.push(`${pad}<${tag}>${escapeXmlText(node)}</${tag}>`)
      return
    }

    lines.push(`${pad}<${tag}>${String(node)}</${tag}>`)
  }

  walk(value, root, 0)
  return lines.join('\n')
}

// ---------------------------------------------------------------------------
// 行号
// ---------------------------------------------------------------------------

/**
 * 生成行号槽文本（`1\n2\n...\nn`）。
 *
 * 与 `components/apiclient/ApiResponsePanel.vue` 的 `gutterText` 同源做法：
 * 行号槽与内容区**共用同一套行高 / 字号**，所以两边天然对齐；
 * 一旦开启自动换行（一个逻辑行会占多个视觉行），行号必然错位，
 * 因此调用方应在折行时隐藏行号槽而不是继续显示。
 */
export function gutterText(text: string): string {
  const count = text ? text.split('\n').length : 0
  return Array.from({ length: count }, (_, index) => String(index + 1)).join('\n')
}

// ---------------------------------------------------------------------------
// XML
// ---------------------------------------------------------------------------

/** 缩进模式 */
export type XmlIndentMode = 'two' | 'four' | 'tab' | 'minified'

export interface XmlFormatOptions {
  indent: XmlIndentMode
  /** 每个属性单独一行 */
  newLineOnAttributes: boolean
}

const INDENT_UNITS: Record<Exclude<XmlIndentMode, 'minified'>, string> = {
  two: '  ',
  four: '    ',
  tab: '\t',
}

/**
 * 格式化 XML。
 *
 * 用 `DOMParser` 解析（浏览器原生，能报告结构错误），再手写遍历输出 ——
 * 不依赖 `XMLSerializer`，因为它的输出格式不受控，还要再做一遍字符串处理。
 */
export function formatXml(text: string, options: XmlFormatOptions): string {
  if (!text.trim()) {
    return ''
  }

  const doc = new DOMParser().parseFromString(text, 'application/xml')

  // DOMParser 不抛异常，而是把错误塞进 <parsererror> —— 不检查的话会"成功"输出一个错误节点
  const parseError = doc.querySelector('parsererror')
  if (parseError) {
    throw new Error(parseError.textContent?.trim() ?? 'XML 解析失败')
  }

  const minified = options.indent === 'minified'
  const unit = minified
    ? ''
    : INDENT_UNITS[options.indent as Exclude<XmlIndentMode, 'minified'>]

  const declaration = text.match(/^\s*<\?xml[^?]*\?>/)?.[0] ?? ''
  const lines: string[] = []

  if (declaration) {
    lines.push(minified ? declaration.trim() : declaration.trim())
  }

  for (const child of Array.from(doc.childNodes)) {
    appendNode(child, 0)
  }

  return lines.join(minified ? '' : '\n')

  /** 追加节点。 */
  function appendNode(node: Node, depth: number): void {
    switch (node.nodeType) {
      case Node.ELEMENT_NODE:
        appendElement(node as Element, depth)
        break

      case Node.COMMENT_NODE:
        push(`<!--${node.nodeValue ?? ''}-->`, depth)
        break

      case Node.PROCESSING_INSTRUCTION_NODE:
        push(`<?${node.nodeName} ${node.nodeValue ?? ''}?>`, depth)
        break

      case Node.TEXT_NODE:
      case Node.CDATA_SECTION_NODE: {
        const content = (node.nodeValue ?? '').trim()
        if (content) {
          push(node.nodeType === Node.CDATA_SECTION_NODE ? `<![CDATA[${content}]]>` : content, depth)
        }
        break
      }

      default:
        break
    }
  }

  /** 追加元素。 */
  function appendElement(element: Element, depth: number): void {
    const name = element.nodeName
    const attributes = Array.from(element.attributes)

    let openTag = `<${name}`

    if (attributes.length > 0) {
      const separator = options.newLineOnAttributes && !minified ? `\n${unit.repeat(depth + 1)}` : ' '
      openTag += attributes
        .map((attr, index) => {
          const piece = `${attr.name}="${escapeAttribute(attr.value)}"`
          return index === 0 ? ` ${piece}` : `${separator}${piece}`
        })
        .join('')
    }

    const childElements = Array.from(element.childNodes).filter(
      (child) => child.nodeType === Node.ELEMENT_NODE,
    )
    const textContent = Array.from(element.childNodes)
      .filter((child) => child.nodeType === Node.TEXT_NODE || child.nodeType === Node.CDATA_SECTION_NODE)
      .map((child) => (child.nodeValue ?? '').trim())
      .filter(Boolean)
      .join(' ')
    const hasChildren = childElements.length > 0 || textContent.length > 0

    if (!hasChildren) {
      push(`${openTag}/>`, depth, /* isClosingTag */ false)
      return
    }

    // 只有纯文本内容时保持单行（与 .NET XmlWriter 的行为一致）
    if (childElements.length === 0) {
      const inline = element.childNodes.length > 0 && containsCData(element)
        ? renderInline(element)
        : escapeText(textContent)

      push(`${openTag}>${inline}</${name}>`, depth, false)
      return
    }

    push(`${openTag}>`, depth, false)

    for (const child of Array.from(element.childNodes)) {
      appendNode(child, depth + 1)
    }

    push(`</${name}>`, depth, true)
  }

  /** 返回 contains C 数据。 */
  function containsCData(element: Element): boolean {
    return Array.from(element.childNodes).some(
      (child) => child.nodeType === Node.CDATA_SECTION_NODE,
    )
  }

  /** 渲染行内。 */
  function renderInline(element: Element): string {
    return Array.from(element.childNodes)
      .map((child) => {
        if (child.nodeType === Node.CDATA_SECTION_NODE) {
          return `<![CDATA[${child.nodeValue ?? ''}]]>`
        }
        return escapeText((child.nodeValue ?? '').trim())
      })
      .join('')
  }

  /** 返回推送。 */
  function push(content: string, depth: number, closingTag = false): void {
    if (minified) {
      lines.push(content)
      return
    }

    const prefix = closingTag ? unit.repeat(Math.max(depth, 0)) : unit.repeat(depth)
    lines.push(`${prefix}${content}`)
  }
}

/** 转义文本。 */
function escapeText(value: string): string {
  return value.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;')
}

/** 转义属性。 */
function escapeAttribute(value: string): string {
  return escapeText(value).replace(/"/g, '&quot;')
}
