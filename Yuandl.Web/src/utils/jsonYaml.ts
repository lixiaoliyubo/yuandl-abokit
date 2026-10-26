/**
 * JSON ↔ YAML 互转
 * ----------------------------------------------------------------------------
 * ## 为什么这一批**用了第三方库**（`js-yaml`）
 *
 * YAML 要处理锚点/别名、合并键、块标量（`|` `>` 及其 chomping 修饰）、
 * 流式风格、显式标签、多文档……手写必然残缺且会在真实输入上出错。
 *
 * 约束原文是"**不使用第三方 UI 组件**"，与通用解析库无关 ——
 * 项目本来就有 vue-router / pinia / Element Plus 这些依赖。
 *
 * ## 行为要点
 *
 * `js-yaml` 会为**类型易混**的标量（`"123"` / `"true"` / `"null"` / `"~"`）加引号，
 * 避免读回来时类型丢失。
 */

import yaml from 'js-yaml'

/** 缩进：只提供 2 / 4 两种 */
export type IndentSize = 2 | 4

/**
 * 缩进选项。
 *
 * 🔴 这里存的是**词条 key** 而不是文案 —— 工具函数不该写死语言，
 *    视图侧用 `t(item.labelKey)` 取值（`pages.jsonYaml.indent2` / `indent4`）。
 */
export const INDENT_OPTIONS: readonly { value: IndentSize; labelKey: string }[] = [
  { value: 2, labelKey: 'pages.jsonYaml.indent2' },
  { value: 4, labelKey: 'pages.jsonYaml.indent4' },
]

/**
 * 解析错误 —— 携带**词条 key** 与插值参数，
 * 由调用方按当前语言拼出文案（工具里不写死语言）。
 *
 * 🔴 只用于 `jsonToYaml` / `yamlToJson`（JSON ↔ YAML 互转页）；
 *    YAML 格式化页走 `parseYamlWithIssue`，不受影响。
 */
export class JsonYamlParseError extends Error {
  constructor(
    readonly key: 'jsonParse' | 'yamlParse' | 'yamlParseAt',
    readonly params: Record<string, string | number> = {},
  ) {
    super(key)
    this.name = 'JsonYamlParseError'
  }
}

export type ConvertDirection = 'json-to-yaml' | 'yaml-to-json'

const CRLF = '\r\n'

/** 纯整数（预检用） */
const PURE_INTEGER = /^[+-]?\d+$/

/** 换行统一为 CRLF */
function toCrlf(text: string): string {
  return text.replace(/\n/g, CRLF)
}

/** js-yaml 异常的原因文本（不含位置） */
function yamlErrorReason(cause: unknown): string {
  if (cause instanceof yaml.YAMLException) {
    return cause.reason ?? cause.message
  }
  return cause instanceof Error ? cause.message : String(cause)
}

/* -------------------------------------------------------------------------- */
/* JSON → YAML                                                                 */
/* -------------------------------------------------------------------------- */

/**
 * JSON 文本转 YAML。
 *
 * 用原生 `JSON.parse` 而非 `utils/jsonParser.ts`，理由：
 *   · 整数样式的键会被排到最前并升序（`{"2":..,"1":..}` → `0,1,2,10,b` 这种顺序），
 *     与历史输出顺序一致；
 *   · 大整数会经 double 丢精度（`9007199254740993` → `...992`），同样保持一致。
 *
 * ⚠️ 代价：`JSON.parse` 较严格（不接受尾逗号 / 注释 / 单引号），这是有意的。
 */
export function jsonToYaml(json: string, indent: IndentSize): string {
  if (!json.trim()) {
    return ''
  }

  let value: unknown
  try {
    value = JSON.parse(json)
  } catch (cause: unknown) {
    throw new JsonYamlParseError('jsonParse', {
      msg: cause instanceof Error ? cause.message : String(cause),
    })
  }

  return toCrlf(
    yaml.dump(value, {
      indent,
      schema: yaml.CORE_SCHEMA,
      // 不折行
      lineWidth: -1,
      // 输出是 JSON 解析出来的树，不存在共享引用，禁用别名保证可读
      noRefs: true,
      quotingType: "'",
      forceQuotes: false,
    }),
  )
}

/* -------------------------------------------------------------------------- */
/* YAML → JSON                                                                 */
/* -------------------------------------------------------------------------- */

/**
 * YAML 文本转 JSON。
 *
 * `CORE_SCHEMA` 是与目标行为最接近的预置 schema（实测比对后选定）：
 *   · `2024-01-02` / `2024-01-02T03:04:05Z` 保持**字符串**（`DEFAULT_SCHEMA` 会转成 Date）；
 *   · `yes` / `no` / `on` / `off` 保持字符串；
 *   · `true` / `TRUE` / `null` / `~` 正常解析为布尔与空值。
 */
export function yamlToJson(text: string, indent: IndentSize): string {
  if (!text.trim()) {
    return ''
  }

  let value: unknown
  try {
    value = yaml.load(text, { schema: yaml.CORE_SCHEMA })
  } catch (cause: unknown) {
    const mark = cause instanceof yaml.YAMLException ? cause.mark : null
    if (mark) {
      throw new JsonYamlParseError('yamlParseAt', {
        msg: yamlErrorReason(cause),
        line: mark.line + 1,
        column: mark.column + 1,
      })
    }
    throw new JsonYamlParseError('yamlParse', { msg: yamlErrorReason(cause) })
  }

  // 空文档 / 只有注释 / 裸 `null` —— 三种情况都返回空串
  if (value === undefined || value === null) {
    return ''
  }

  return toCrlf(JSON.stringify(value, null, indent))
}

/* -------------------------------------------------------------------------- */
/* 合法性判定（页面切换模式时用它决定要不要把输出搬到输入）                     */
/* -------------------------------------------------------------------------- */

export function isValidJson(text: string | null | undefined): boolean {
  if (text === null || text === undefined) {
    return false
  }
  const trimmed = text.trim()
  if (trimmed === '' || PURE_INTEGER.test(trimmed)) {
    return false
  }
  try {
    JSON.parse(trimmed)
    return true
  } catch {
    return false
  }
}

/** 判断是否有效的 YAML。 */
export function isValidYaml(text: string | null | undefined): boolean {
  if (text === null || text === undefined) {
    return false
  }
  const trimmed = text.trim()
  // 排除纯数字串与纯空白
  if (trimmed === '' || PURE_INTEGER.test(trimmed)) {
    return false
  }

  try {
    const value = yaml.load(trimmed, { schema: yaml.CORE_SCHEMA })
    // 标量（字符串）不算"可转换的 YAML"
    return value !== null && value !== undefined && typeof value !== 'string'
  } catch {
    return false
  }
}

/* -------------------------------------------------------------------------- */
/* YAML 格式化专用（YAML 格式化页）                                             */
/* -------------------------------------------------------------------------- */

/** YAML 语法错误的定位信息 */
export interface YamlIssue {
  message: string
  /** 1 基行号；拿不到时为 0 */
  line: number
  /** 1 基列号；拿不到时为 0 */
  column: number
  /** 取到的是哪一段原始文本（便于高亮） */
  snippet: string
  /**
   * 「怎么办」提示的**词条 key 后缀**（拼在 `pages.yamlFormat.advice.` 之后）。
   * 🔴 不直接给成品文案 —— 页面按当前语言渲染，切语言时能即时刷新。
   */
  adviceKey: string
}

/** 格式化过程中的提示（结构化，由页面翻译） */
export interface YamlNote {
  /** 词条 key 后缀（拼在 `pages.yamlFormat.notes.` 之后） */
  key: string
  /** 词条插值参数 */
  params?: Record<string, unknown>
}

/**
 * 🔴 格式化失败时抛出的**结构化**错误。
 *
 * 为什么不直接抛中文消息：错误消息会直接显示在页面上，
 * 而 `formatYaml` 在 `utils/` 里拿不到组件的 `useI18n()`。
 * 所以这里只带「原始报错 + 行号 + 建议的词条 key」，
 * 由页面用 `t()` 拼成成品文案（能随语言切换）。
 */
export class YamlFormatError extends Error {
  /** 原始报错（js-yaml 的 reason，多为英文 —— 是**被展示的数据**） */
  readonly reason: string
  /** 1 基行号 */
  readonly line: number
  /** 建议的词条 key 后缀 */
  readonly adviceKey: string

  constructor(reason: string, line: number, adviceKey: string) {
    super(reason)
    this.name = 'YamlFormatError'
    this.reason = reason
    this.line = line
    this.adviceKey = adviceKey
  }
}

/** 缩进风格 */
export type YamlIndentStyle = '2' | '4' | 'keep'

/** YAML 格式化选项 */
export interface YamlFormatOptions {
  indent: IndentSize
  /** 是否保留注释（js-yaml 的 dump 会丢注释，这里用「原地重排」而非序列化实现） */
  keepComments: boolean
  /** 引号风格 */
  quotes: "'" | '"'
  /** 是否强制给所有字符串加引号（防 `yes`/`on` 被误读成布尔） */
  forceQuotes: boolean
  /** 是否去掉文档起始 `---` */
  dropDocStart: boolean
  /** 是否把多行字符串折行（lineWidth，-1 表示不折） */
  lineWidth: number
}

/**
 * 解析 YAML 并返回错误定位。
 * 成功时返回 `{ ok: true, value }`。
 */
export function parseYamlWithIssue(text: string): { ok: true; value: unknown } | { ok: false; issue: YamlIssue } {
  try {
    const value = yaml.load(text, { schema: yaml.CORE_SCHEMA })
    return { ok: true, value }
  } catch (cause: unknown) {
    const issue = describeYamlIssue(cause, text)
    return { ok: false, issue }
  }
}

/** 把 js-yaml 的异常转成带行号与建议的 YamlIssue */
function describeYamlIssue(cause: unknown, text: string): YamlIssue {
  if (cause instanceof yaml.YAMLException) {
    const mark = cause.mark
    const line = mark ? mark.line + 1 : 0
    const column = mark ? mark.column + 1 : 0
    const snippet = mark ? (text.split(/\r?\n/)[mark.line] ?? '').trim() : ''
    const reason = cause.reason ?? cause.message
    return { message: reason, line, column, snippet, adviceKey: suggestYamlFix(reason, snippet) }
  }
  return {
    message: cause instanceof Error ? cause.message : String(cause),
    line: 0,
    column: 0,
    snippet: '',
    adviceKey: 'generic',
  }
}

/**
 * 按错误原文给出「怎么改」的建议 —— 返回的是**词条 key 后缀**。
 * （js-yaml 的 message 已经算清楚，这里只补动作；成品文案由页面翻译。）
 */
export function suggestYamlFix(message: string, snippet: string): string {
  const reason = message.toLowerCase()
  if (reason.includes('tab')) {
    return 'tabIndent'
  }
  if (reason.includes('bad indentation') || reason.includes('indent')) {
    return 'inconsistentIndent'
  }
  if (reason.includes('unidentified alias') || reason.includes('unknown anchor')) {
    return 'undefinedAnchor'
  }
  if (reason.includes('duplicated mapping key')) {
    return 'duplicateKey'
  }
  if (reason.includes('could not find expected') || reason.includes('expected')) {
    // 从片段里猜是哪种缺失
    if (snippet.endsWith(':')) {
      return 'missingValue'
    }
    if (snippet.includes(': ') === false && snippet.includes(':')) {
      return 'missingSpaceAfterColon'
    }
    if (snippet.startsWith('-')) {
      return 'missingListItem'
    }
    return 'missingSymbol'
  }
  if (reason.includes('unacceptable character')) {
    return 'controlCharacter'
  }
  if (reason.includes('end of the stream') || reason.includes('unexpected end')) {
    return 'unexpectedEnd'
  }
  if (reason.includes('multiline key')) {
    return 'multilineKey'
  }
  if (reason.includes('incomplete explicit mapping pair')) {
    return 'incompleteMapping'
  }
  return 'generic'
}

/**
 * 格式化 YAML。
 *
 * ## 为什么不是「parse → dump」
 * `js-yaml` 的 `dump` 会**丢掉所有注释**，而配置文件里的注释恰恰是最有价值的部分。
 * 所以这里走两步：
 *   1. **原地规整**：逐行处理缩进（Tab → 空格、按层级重排）、行尾空白、空行压缩；
 *   2. 若用户明确要求「丢弃注释并重排」，才走 parse → dump 的完全规范化路径。
 *
 * 缩进重排的做法：不解析结构（那会丢注释），而是按「相对缩进层级」归一化 ——
 * 统计每行现有缩进宽度，映射到最近的层级，再按目标缩进输出。
 * 这能修好「混用 1/3 空格」「混用 Tab」这类最常见的问题，且不会动注释。
 */
export function formatYaml(text: string, options: YamlFormatOptions): { output: string; notes: YamlNote[] } {
  const notes: YamlNote[] = []
  const source = text.replace(/\r\n?/g, '\n')
  if (!source.trim()) {
    return { output: '', notes }
  }

  if (!options.keepComments) {
    const parsed = parseYamlWithIssue(source)
    if (!parsed.ok) {
      // 🔴 抛出的错误消息是**结构化的**（key + params），由页面按语言渲染
      throw new YamlFormatError(parsed.issue.message, parsed.issue.line, parsed.issue.adviceKey)
    }
    if (parsed.value === undefined || parsed.value === null) {
      return { output: '', notes: [{ key: 'emptyDocument' }] }
    }
    const dumped = yaml.dump(parsed.value, {
      indent: options.indent,
      schema: yaml.CORE_SCHEMA,
      lineWidth: options.lineWidth,
      noRefs: true,
      quotingType: options.quotes,
      forceQuotes: options.forceQuotes,
    })
    notes.push({ key: 'commentsDropped' })
    return { output: normalizeNewline(dumped, options.dropDocStart), notes }
  }

  // 保留注释：只做缩进与空白规整
  const lines = source.split('\n')
  const result: string[] = []
  let lastBlank = false
  let convertedTabs = 0
  const widths = new Map<number, number>()

  for (const rawLine of lines) {
    if (rawLine.trim() === '') {
      // 连续空行压成一个
      if (!lastBlank && result.length > 0) {
        result.push('')
      }
      lastBlank = true
      continue
    }
    lastBlank = false

    // 统计并替换缩进里的 Tab
    const indentMatch = /^[ \t]*/.exec(rawLine)
    const indentRaw = indentMatch ? indentMatch[0] : ''
    if (indentRaw.includes('\t')) {
      convertedTabs++
    }
    const expanded = indentRaw.replace(/\t/g, '  ')
    const width = expanded.length
    widths.set(width, (widths.get(width) ?? 0) + 1)

    const body = rawLine.slice(indentRaw.length).replace(/\s+$/, '')
    result.push(`${' '.repeat(width)}${body}`)
  }

  // 若有 2 个以上不同缩进宽度，且不是目标缩进的整数倍，做一次层级归一化
  const distinctWidths = [...widths.keys()].sort((a, b) => a - b)
  let output = result.join('\n')
  if (distinctWidths.length > 1) {
    const gcd = distinctWidths.slice(1).reduce((acc, width) => gcdOf(acc, width), distinctWidths[0])
    if (gcd > 0 && gcd !== options.indent) {
      // 用 gcd 推断层级，再乘目标缩进
      output = result
        .map((line) => {
          const indent = /^ */.exec(line)?.[0].length ?? 0
          const body = line.slice(indent)
          if (!body) {
            return line
          }
          const level = Math.ceil(indent / gcd)
          return `${' '.repeat(level * options.indent)}${body}`
        })
        .join('\n')
      notes.push({ key: 'indentStepDetected', params: { gcd, indent: options.indent } })
    }
  }

  if (convertedTabs > 0) {
    notes.push({ key: 'tabsConverted', params: { count: convertedTabs } })
  }
  if (options.forceQuotes) {
    notes.push({ key: 'forceQuotesIgnored' })
  }

  return { output: normalizeNewline(output, options.dropDocStart), notes }
}

/** 返回最大公约数。 */
function gcdOf(a: number, b: number): number {
  return b === 0 ? a : gcdOf(b, a % b)
}

/** 统一换行为 LF，并可选去掉 `---` 文档起始标记 */
function normalizeNewline(text: string, dropDocStart: boolean): string {
  let output = text.replace(/\r\n?/g, '\n').replace(/\n+$/, '')
  if (dropDocStart) {
    output = output.replace(/^---\s*\n/, '')
  }
  return output
}

/** 统计顶层键数量（用于展示「文档里有什么」） */
export function topLevelKeys(value: unknown): string[] {
  if (value === null || typeof value !== 'object' || Array.isArray(value)) {
    return []
  }
  return Object.keys(value as Record<string, unknown>)
}

export const YAML_DEMO = `# 源动力工具箱 - 构建配置
name: yuandl-devtools

on:
  push:
    branches: [ main ]
  pull_request:
    branches: [ main ]

jobs:
  build:
    runs-on: windows-latest
    steps:
      - uses: actions/checkout@v4
      - name: Setup .NET
        uses: actions/setup-dotnet@v4
        with:
          dotnet-version: '8.0.x'
      - name: Restore
        run: dotnet restore
      - name: Build
        run: dotnet build -c Release --no-restore
      - name: Publish artifact
        uses: actions/upload-artifact@v4
        with:
            name: yuandl-devtools
            path: ./publish
`

export const YAML_BROKEN_DEMO = `server:
  port: 8080
  host: 127.0.0.1
	timeout: 30
  database:
     url: jdbc:mysql://localhost:3306/demo
    user: root
   password: 123456
`
