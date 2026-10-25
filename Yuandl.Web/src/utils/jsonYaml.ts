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
  /** 常见错误的「怎么办」提示 */
  advice: string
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
    return { message: reason, line, column, snippet, advice: suggestYamlFix(reason, snippet) }
  }
  return {
    message: cause instanceof Error ? cause.message : String(cause),
    line: 0,
    column: 0,
    snippet: '',
    advice: '',
  }
}

/** 按错误原文给「怎么改」的具体建议（js-yaml 的 message 已经算清楚，这里只补动作） */
export function suggestYamlFix(message: string, snippet: string): string {
  const reason = message.toLowerCase()
  if (reason.includes('tab')) {
    return 'YAML 不允许用 Tab 缩进，把该行的 Tab 换成空格'
  }
  if (reason.includes('bad indentation') || reason.includes('indent')) {
    return '缩进不一致：同一层的键必须左对齐，子级比父级多固定个数的空格（推荐 2 个）'
  }
  if (reason.includes('unidentified alias') || reason.includes('unknown anchor')) {
    return '引用了未定义的锚点（别名必须有对应的 &anchor）'
  }
  if (reason.includes('duplicated mapping key')) {
    return '同一个对象里出现了重复的键，YAML 会报错（与 JSON 不同）'
  }
  if (reason.includes('could not find expected') || reason.includes('expected')) {
    // 从片段里猜是哪种缺失
    if (snippet.endsWith(':')) {
      return '「键:」后面缺值，补一个值或明确写 null'
    }
    if (snippet.includes(': ') === false && snippet.includes(':')) {
      return '键与值之间必须有空格：写 `key: value` 而不是 `key:value`'
    }
    if (snippet.startsWith('-')) {
      return '列表项后面缺内容，或与上一行的缩进不一致'
    }
    return '这里缺了某个符号（常见是冒号后的空格、引号未闭合、或 `]` `}` 未配对）'
  }
  if (reason.includes('unacceptable character')) {
    return '出现了不可见控制字符（常见是从网页复制带来的零宽空格 / BOM）'
  }
  if (reason.includes('end of the stream') || reason.includes('unexpected end')) {
    return '文档意外结束：检查引号、括号、块标量（| 或 >）是否没写完'
  }
  if (reason.includes('multiline key')) {
    return '键名不能跨行，长键可以用引号包起来写在一行'
  }
  if (reason.includes('incomplete explicit mapping pair')) {
    return '显式映射（? key / : value）写法不完整'
  }
  return '检查该行的冒号、缩进与引号'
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
export function formatYaml(text: string, options: YamlFormatOptions): { output: string; notes: string[] } {
  const notes: string[] = []
  const source = text.replace(/\r\n?/g, '\n')
  if (!source.trim()) {
    return { output: '', notes }
  }

  if (!options.keepComments) {
    const parsed = parseYamlWithIssue(source)
    if (!parsed.ok) {
      throw new Error(`${parsed.issue.message}（第 ${parsed.issue.line} 行${parsed.issue.advice ? '：' + parsed.issue.advice : ''}）`)
    }
    if (parsed.value === undefined || parsed.value === null) {
      return { output: '', notes: ['内容为空的 YAML 文档'] }
    }
    const dumped = yaml.dump(parsed.value, {
      indent: options.indent,
      schema: yaml.CORE_SCHEMA,
      lineWidth: options.lineWidth,
      noRefs: true,
      quotingType: options.quotes,
      forceQuotes: options.forceQuotes,
    })
    notes.push('已丢弃注释并完全重排（按解析结果重新序列化）')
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
      notes.push(`检测到缩进步长 ${gcd}，已按每级 ${options.indent} 个空格重排`)
    }
  }

  if (convertedTabs > 0) {
    notes.push(`${convertedTabs} 行的缩进 Tab 已替换为空格（YAML 不允许 Tab 缩进）`)
  }
  if (options.forceQuotes) {
    notes.push('「强制加引号」需要重新序列化，本模式下不会生效；关闭「保留注释」后可用')
  }

  return { output: normalizeNewline(output, options.dropDocStart), notes }
}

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
