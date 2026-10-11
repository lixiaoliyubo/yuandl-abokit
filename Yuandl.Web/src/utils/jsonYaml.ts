/**
 * JSON ↔ YAML 互转
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Yuandl.Extensions/Helpers/JsonYaml/`
 * （`YamlHelper.cs` + `JsonHelper.cs` + `Core/*.cs`）。
 *
 * ## 为什么这一批**用了第三方库**（`js-yaml`）
 *
 * 前几批一律"前端自己实现"，是因为那些逻辑要么是纯算法（进制转换），
 * 要么是格式固定的字符串生成（7 种语言的实体类）。YAML 不是：
 * 它要处理锚点/别名、合并键、块标量（`|` `>` 及其 chomping 修饰）、
 * 流式风格、显式标签、多文档……手写必然残缺且会在真实输入上出错。
 *
 * 约束原文是"**不使用第三方 UI 组件**"，与通用解析库无关 ——
 * 项目本来就有 vue-router / pinia / Element Plus 这些依赖。
 * 旧实现自己也是靠 YamlDotNet + Newtonsoft.Json 才做成的。
 *
 * ## 与旧实现的行为差异（详见 README §6.17）
 *
 * 值得强调的一条：**旧版 JSON→YAML 会丢类型**。
 * YamlDotNet 只在"语法必须"时才加引号，所以字符串 `"123"` / `"true"` / `"null"` / `"~"`
 * 会被原样写成 `123` / `true` / `null` / `~`，读回来已不是字符串。
 * 实测把旧版输出再解析一遍：`{"t":"true","num":"123","nul":"null","tilde":"~"}`
 * 变成了 `{"t":true,"num":123,"nul":null,"tilde":null}`。
 * `js-yaml` 会为这些**类型易混**的标量加引号，从根上避免这个问题。
 */

import yaml from 'js-yaml'

/** 缩进：旧页面只提供 2 / 4 两种（`IndentationDisplayPair.TwoSpaces` / `FourSpaces`） */
export type IndentSize = 2 | 4

export const INDENT_OPTIONS: readonly { value: IndentSize; label: string }[] = [
  { value: 2, label: '2 个空格' },
  { value: 4, label: '4 个空格' },
]

export type ConvertDirection = 'json-to-yaml' | 'yaml-to-json'

const CRLF = '\r\n'

/** 纯整数（对应旧版的 `long.TryParse` 预检） */
const PURE_INTEGER = /^[+-]?\d+$/

/** 旧版在 Windows 上产出 CRLF（`Environment.NewLine`），这里保持一致 */
function toCrlf(text: string): string {
  return text.replace(/\n/g, CRLF)
}

function describeYamlError(cause: unknown): string {
  if (cause instanceof yaml.YAMLException) {
    const line = cause.mark ? `（第 ${cause.mark.line + 1} 行，第 ${cause.mark.column + 1} 列）` : ''
    return `${cause.reason ?? cause.message}${line}`
  }
  return cause instanceof Error ? cause.message : String(cause)
}

/* -------------------------------------------------------------------------- */
/* JSON → YAML                                                                 */
/* -------------------------------------------------------------------------- */

/**
 * JSON 文本转 YAML。
 *
 * 用原生 `JSON.parse` 而非 `utils/jsonParser.ts`，理由是**对齐旧实现**：
 *   · 旧版经 Newtonsoft 转 `ExpandoObject`，会把"整数样式的键"排到最前并升序
 *     （`{"2":..,"1":..}` → `0,1,2,10,b` 这种顺序）—— `JSON.parse` 的行为**完全一致**，
 *     而保序的自研解析器反而不一致；
 *   · 旧版大整数会经 double 丢精度（`9007199254740993` → `...992`），`JSON.parse` 同样如此。
 *
 * ⚠️ 代价：`JSON.parse` 比 Newtonsoft 严格（不接受尾逗号 / 注释 / 单引号）。
 *    这是有意的 —— 见 README §6.17 的偏离清单。
 */
export function jsonToYaml(json: string, indent: IndentSize): string {
  if (!json.trim()) {
    return ''
  }

  let value: unknown
  try {
    value = JSON.parse(json)
  } catch (cause: unknown) {
    throw new Error(`JSON 解析失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }

  return toCrlf(
    yaml.dump(value, {
      indent,
      schema: yaml.CORE_SCHEMA,
      // 旧实现不折行（实测 165 字符的长字符串仍在一行）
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
 * `CORE_SCHEMA` 是与旧实现最接近的预置 schema（实测比对后选定）：
 *   · `2024-01-02` / `2024-01-02T03:04:05Z` 保持**字符串**（`DEFAULT_SCHEMA` 会转成 Date，
 *     再序列化就成了 `2024-01-02T00:00:00.000Z`，与旧版不符）；
 *   · `yes` / `no` / `on` / `off` 保持字符串（旧版 YamlDotNet 亦然）；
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
    throw new Error(`YAML 解析失败：${describeYamlError(cause)}`)
  }

  // 空文档 / 只有注释 / 裸 `null` —— 旧版这三种情况都返回空串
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
  // 旧版同样排除纯数字串与纯空白
  if (trimmed === '' || PURE_INTEGER.test(trimmed)) {
    return false
  }

  try {
    const value = yaml.load(trimmed, { schema: yaml.CORE_SCHEMA })
    // 标量（字符串）不算"可转换的 YAML" —— 与旧版 `result is not null and not string` 一致
    return value !== null && value !== undefined && typeof value !== 'string'
  } catch {
    return false
  }
}
