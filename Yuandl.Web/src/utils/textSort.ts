/**
 * 文本行处理：排序 / 去重 / 统计 / 前后缀 / 正则分组
 * ----------------------------------------------------------------------------
 * 为什么单开一层纯函数，而不是全写在 SFC 里：
 *   · 每个能力都可以单独组合（先排序 → 再去重 → 再计数），串成管线比在模板里堆 v-if 清楚；
 *   · 纯函数好测、好读，页面只负责「收集选项 + 展示结果」；
 *   · 正则来自用户输入，`new RegExp` 会抛语法错，这里统一收敛成 `{ ok, error }` 而不让页面崩。
 *
 * ## 排序的稳定性
 * `Array.prototype.sort` 在 ES2019 起保证稳定，但「按长度排序」时等长行的**相对顺序**
 * 会依赖原始位置。这里显式带上原始下标做第二关键字，不依赖引擎实现。
 *
 * ## 「自然排序」为什么不用 localeCompare 的 numeric 选项
 * `Intl.Collator` 每次比较都要过 ICU，十万行时明显发烫。这里用「数字串切成数值 token」的
 * 手写比较器：把 `item2` / `item10` 拆成 `['item', 2]` / `['item', 10]`，逐段比。
 * 顺带说明：切分结果缓存进 Map，避免同一行反复分词。
 */
import type { ByteHashResult } from './hash'

/* -------------------------------------------------------------------------- */
/* 类型                                                                        */
/* -------------------------------------------------------------------------- */

/** 排序方式 */
export type SortMode =
  | 'none'
  | 'asc'
  | 'desc'
  | 'natural'
  | 'length-asc'
  | 'length-desc'
  | 'random'
  | 'reverse'

/** 去重方式 */
export type DedupMode = 'off' | 'keep-first' | 'keep-last'

/** 空行处理 */
export type BlankMode = 'keep' | 'remove' | 'trim-blank'

/** 去重时的比较口径 */
export type DedupCase = 'exact' | 'ignore-case' | 'trim' | 'trim-ignore-case'

/** 前后缀操作 */
export type AffixMode = 'prefix-add' | 'suffix-add' | 'prefix-remove' | 'suffix-remove' | 'wrap'

/** 行处理选项 */
export interface LineProcessOptions {
  sort: SortMode
  dedup: DedupMode
  dedupCase: DedupCase
  /** 排序是否也按 dedupCase 的口径比较，默认与去重一致 */
  sortIgnoreCase: boolean
  blank: BlankMode
  /** 是否去掉每行首尾空格 */
  trim: boolean
  /** 输出前加行号（`1. ` / `1) ` / 纯数字 + 制表符） */
  lineNumber: 'off' | 'dot' | 'paren' | 'tab'
  /** 行号起始值 */
  lineNumberStart: number
  /** 每行都要执行的前后缀操作 */
  affix: AffixMode
  /** 前缀 / 后缀文本（add / remove 用） */
  affixText: string
  /** wrap 模式下的左、右包裹文本 */
  wrapLeft: string
  wrapRight: string
}

/** 统计结果 */
export interface TextStats {
  /** 行数（不含末尾换行产生的空行） */
  lines: number
  /** 非空行数 */
  nonEmptyLines: number
  /** 空行数（含全空白行） */
  blankLines: number
  /** 字符数（UTF-16 码元，与 JS `length` 一致） */
  chars: number
  /** 字符数（按码点，emoji 算 1） */
  codePoints: number
  /** 字节数（UTF-8） */
  bytes: number
  /** 词数（按空白切分） */
  words: number
  /** 最长行长度与内容（截断 80 字符） */
  longest: { length: number; line: string }
  /** 重复行数量（按 exact 口径，只统计出现 ≥2 次的额外行） */
  duplicateLines: number
  /** 不同行数（按 exact 口径） */
  uniqueLines: number
}

/** 词频 / 行频统计的一行 */
export interface FrequencyRow {
  value: string
  count: number
  /** 占总数的百分比（0–100，保留两位） */
  ratio: number
}

/** 正则分组统计结果 */
export interface GroupStat {
  key: string
  count: number
  /** 该组第一条命中的整段文本（截断） */
  sample: string
}

/** 正则分组统计结果集 */
export interface RegexGroupResult {
  ok: boolean
  error: string
  /** 命中总次数 */
  matches: number
  /** 有多少行至少命中一次 */
  hitLines: number
  groups: GroupStat[]
}

/** 管线执行结果 */
export interface LineProcessResult {
  text: string
  /** 处理前后的行数对比，用于展示「去掉了多少行」 */
  before: number
  after: number
}

/* -------------------------------------------------------------------------- */
/* 拆分 / 合并                                                                 */
/* -------------------------------------------------------------------------- */

/**
 * 拆成行。**统一处理 CRLF**：Windows 上复制来的文本混着 `\r\n` 和 `\n`，
 * 不归一的话 `split('\n')` 会留下行尾 `\r`，导致去重、长度排序全部错位。
 */
export function splitLines(text: string): string[] {
  if (!text) {
    return []
  }
  const normalized = text.replace(/\r\n?/g, '\n')
  const lines = normalized.split('\n')
  // 末尾换行会多出一个空串，不算作一行
  if (lines.length > 0 && lines[lines.length - 1] === '') {
    lines.pop()
  }
  return lines
}

/** 合并行。换行符可配（Windows 记事本只认 CRLF） */
export function joinLines(lines: string[], newline: '\n' | '\r\n' = '\n'): string {
  return lines.join(newline)
}

/* -------------------------------------------------------------------------- */
/* 自然排序比较器                                                              */
/* -------------------------------------------------------------------------- */

/** 把字符串切成「文本 / 数字」交替的 token 序列，缓存避免重复分词 */
const naturalTokenCache = new Map<string, Array<string | number>>()

/** 返回自然令牌。 */
function naturalTokens(value: string): Array<string | number> {
  const cached = naturalTokenCache.get(value)
  if (cached) {
    return cached
  }
  const tokens: Array<string | number> = []
  const pattern = /(\d+)|(\D+)/g
  let match: RegExpExecArray | null = pattern.exec(value)
  while (match !== null) {
    if (match[1] !== undefined) {
      tokens.push(Number(match[1]))
    } else {
      tokens.push(match[2].toLowerCase())
    }
    match = pattern.exec(value)
  }
  naturalTokenCache.set(value, tokens)
  // 缓存无上限会随输入增长，超过 5 万条整体清空（比 LRU 简单且够用）
  if (naturalTokenCache.size > 50_000) {
    naturalTokenCache.clear()
  }
  return tokens
}

/** 自然序比较：数字段按数值比，文本段忽略大小写比 */
export function compareNatural(a: string, b: string): number {
  const ta = naturalTokens(a)
  const tb = naturalTokens(b)
  const len = Math.min(ta.length, tb.length)
  for (let i = 0; i < len; i++) {
    const va = ta[i]
    const vb = tb[i]
    if (typeof va === 'number' && typeof vb === 'number') {
      if (va !== vb) {
        return va - vb
      }
      continue
    }
    const sa = String(va)
    const sb = String(vb)
    if (sa !== sb) {
      return sa < sb ? -1 : 1
    }
  }
  return ta.length - tb.length
}

/* -------------------------------------------------------------------------- */
/* 排序                                                                        */
/* -------------------------------------------------------------------------- */

/** Fisher–Yates 洗牌（原地）。不用 `sort(() => Math.random() - 0.5)`：那个分布不均 */
function shuffle<T>(items: T[]): T[] {
  for (let i = items.length - 1; i > 0; i--) {
    const j = Math.floor(Math.random() * (i + 1))
    const tmp = items[i]
    items[i] = items[j]
    items[j] = tmp
  }
  return items
}

/**
 * 按指定方式排序。
 * 返回**新数组**，不改入参 —— 页面可能同时保留原始文本与排序结果。
 */
export function sortLines(lines: string[], mode: SortMode, ignoreCase = false): string[] {
  if (mode === 'none') {
    return [...lines]
  }
  if (mode === 'reverse') {
    return [...lines].reverse()
  }
  if (mode === 'random') {
    return shuffle([...lines])
  }

  // 带上原始下标做稳定的第二关键字，不依赖引擎的稳定排序实现
  const indexed = lines.map((value, index) => ({ value, index }))
  const key = ignoreCase ? (value: string) => value.toLowerCase() : (value: string) => value

  indexed.sort((a, b) => {
    let diff = 0
    switch (mode) {
      case 'asc':
        diff = key(a.value) < key(b.value) ? -1 : key(a.value) > key(b.value) ? 1 : 0
        break
      case 'desc':
        diff = key(a.value) > key(b.value) ? -1 : key(a.value) < key(b.value) ? 1 : 0
        break
      case 'natural':
        diff = compareNatural(a.value, b.value)
        break
      case 'length-asc':
        diff = a.value.length - b.value.length
        break
      case 'length-desc':
        diff = b.value.length - a.value.length
        break
      default:
        diff = 0
    }
    return diff !== 0 ? diff : a.index - b.index
  })

  return indexed.map((item) => item.value)
}

/* -------------------------------------------------------------------------- */
/* 去重 / 空行 / 修剪                                                          */
/* -------------------------------------------------------------------------- */

/** 去重比较键 */
export function dedupKey(value: string, mode: DedupCase): string {
  switch (mode) {
    case 'ignore-case':
      return value.toLowerCase()
    case 'trim':
      return value.trim()
    case 'trim-ignore-case':
      return value.trim().toLowerCase()
    default:
      return value
  }
}

/**
 * 去重。
 * `keep-first` 保留第一次出现的位置，`keep-last` 保留最后一次出现的**位置**（值取最后一次）。
 */
export function dedupLines(lines: string[], mode: DedupMode, caseMode: DedupCase): string[] {
  if (mode === 'off') {
    return [...lines]
  }
  if (mode === 'keep-first') {
    const seen = new Set<string>()
    const result: string[] = []
    for (const line of lines) {
      const key = dedupKey(line, caseMode)
      if (seen.has(key)) {
        continue
      }
      seen.add(key)
      result.push(line)
    }
    return result
  }

  // keep-last：先标记「最后一次出现」的下标，再按下标升序取
  const lastIndex = new Map<string, number>()
  lines.forEach((line, index) => lastIndex.set(dedupKey(line, caseMode), index))
  const kept = new Set(lastIndex.values())
  return lines.filter((_line, index) => kept.has(index))
}

/** 按空行策略过滤 */
export function filterBlanks(lines: string[], mode: BlankMode): string[] {
  if (mode === 'keep') {
    return [...lines]
  }
  if (mode === 'remove') {
    return lines.filter((line) => line.length > 0)
  }
  return lines.filter((line) => line.trim().length > 0)
}

/* -------------------------------------------------------------------------- */
/* 前后缀                                                                      */
/* -------------------------------------------------------------------------- */

/** 加前缀 / 加后缀 / 去前缀 / 去后缀 / 左右包裹 */
export function applyAffix(lines: string[], options: LineProcessOptions): string[] {
  const { affix, affixText, wrapLeft, wrapRight } = options
  if (affix === 'prefix-add') {
    return lines.map((line) => affixText + line)
  }
  if (affix === 'suffix-add') {
    return lines.map((line) => line + affixText)
  }
  if (affix === 'prefix-remove') {
    if (!affixText) {
      return [...lines]
    }
    return lines.map((line) => (line.startsWith(affixText) ? line.slice(affixText.length) : line))
  }
  if (affix === 'suffix-remove') {
    if (!affixText) {
      return [...lines]
    }
    return lines.map((line) => (line.endsWith(affixText) ? line.slice(0, line.length - affixText.length) : line))
  }
  // wrap：空行不包裹，避免产出 `''` 这种噪音
  return lines.map((line) => (line.length === 0 ? line : wrapLeft + line + wrapRight))
}

/** 加行号 */
export function addLineNumbers(lines: string[], style: LineProcessOptions['lineNumber'], start: number): string[] {
  if (style === 'off') {
    return [...lines]
  }
  const width = String(lines.length + start - 1).length
  return lines.map((line, index) => {
    const number = String(index + start).padStart(style === 'tab' ? 0 : width, ' ')
    if (style === 'dot') {
      return `${number}. ${line}`
    }
    if (style === 'paren') {
      return `${number}) ${line}`
    }
    return `${number}\t${line}`
  })
}

/* -------------------------------------------------------------------------- */
/* 管线                                                                        */
/* -------------------------------------------------------------------------- */

/**
 * 按固定顺序执行：
 *   1. 拆行 → 2. 修剪首尾空格 → 3. 空行过滤 → 4. 排序 → 5. 去重 → 6. 前后缀 → 7. 行号
 *
 * 为什么「去重放在排序之后」：用户想要的通常是「排序并去重」，先排序能保证保留的是
 * 排序后位置上的那条，结果可预期；先去掉重再排序时，keep-last 的语义会变得很奇怪。
 */
export function processLines(
  text: string,
  options: LineProcessOptions,
  newline: '\n' | '\r\n' = '\n',
): LineProcessResult {
  const before = splitLines(text)
  let lines = before

  if (options.trim) {
    lines = lines.map((line) => line.replace(/^\s+|\s+$/g, ''))
  }
  lines = filterBlanks(lines, options.blank)
  lines = sortLines(lines, options.sort, options.sortIgnoreCase)
  lines = dedupLines(lines, options.dedup, options.dedupCase)
  lines = applyAffix(lines, options)
  lines = addLineNumbers(lines, options.lineNumber, options.lineNumberStart)

  return { text: joinLines(lines, newline), before: before.length, after: lines.length }
}

/* -------------------------------------------------------------------------- */
/* 统计                                                                        */
/* -------------------------------------------------------------------------- */

const utf8Encoder = new TextEncoder()

/** 全量统计。字节数用 TextEncoder 现算，不依赖宿主 */
export function computeStats(text: string): TextStats {
  const lines = splitLines(text)
  let blankLines = 0
  let longest = { length: 0, line: '' }
  const counter = new Map<string, number>()

  for (const line of lines) {
    if (line.trim().length === 0) {
      blankLines++
    }
    if (line.length > longest.length) {
      longest = { length: line.length, line: line.length > 80 ? `${line.slice(0, 80)}…` : line }
    }
    counter.set(line, (counter.get(line) ?? 0) + 1)
  }

  // 重复行 = 总行数 − 不同行数（这才是「去掉重后能少多少行」的真实含义）
  const extraLines = lines.length - counter.size

  return {
    lines: lines.length,
    nonEmptyLines: lines.length - blankLines,
    blankLines,
    chars: text.length,
    codePoints: [...text].length,
    bytes: utf8Encoder.encode(text).length,
    words: text.trim().length === 0 ? 0 : text.trim().split(/\s+/).length,
    longest,
    duplicateLines: extraLines,
    uniqueLines: counter.size,
  }
}

/** UTF-8 字节数（供其他页面复用） */
export function utf8ByteLength(text: string): number {
  return utf8Encoder.encode(text).length
}

/* -------------------------------------------------------------------------- */
/* 词频 / 行频                                                                 */
/* -------------------------------------------------------------------------- */

/**
 * 统计出现频次并降序排列。
 * - `unit = 'line'`：整行计数；
 * - `unit = 'word'`：按分隔符切词计数（`\s` + 可自定义符号）；
 * - `unit = 'char'`：按单字/字符计数（中文场景常用来找生僻字）。
 */
export function frequency(
  text: string,
  unit: 'line' | 'word' | 'char',
  splitChars = '，、;|',
  ignoreCase = false,
): FrequencyRow[] {
  const counter = new Map<string, number>()

  if (unit === 'line') {
    for (const line of splitLines(text)) {
      if (line.trim().length === 0) {
        continue
      }
      const key = ignoreCase ? line.toLowerCase() : line
      counter.set(key, (counter.get(key) ?? 0) + 1)
    }
  } else if (unit === 'word') {
    // 把用户指定的分隔符并进空白类，一次性 split
    const escaped = splitChars.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')
    const pattern = new RegExp(`[\\s${escaped}]+`)
    for (const word of text.split(pattern)) {
      if (!word) {
        continue
      }
      const key = ignoreCase ? word.toLowerCase() : word
      counter.set(key, (counter.get(key) ?? 0) + 1)
    }
  } else {
    for (const char of text) {
      if (/\s/.test(char)) {
        continue
      }
      const key = ignoreCase ? char.toLowerCase() : char
      counter.set(key, (counter.get(key) ?? 0) + 1)
    }
  }

  const total = [...counter.values()].reduce((sum, count) => sum + count, 0)
  return [...counter.entries()]
    .map(([value, count]) => ({
      value,
      count,
      ratio: total === 0 ? 0 : Math.round((count / total) * 10_000) / 100,
    }))
    .sort((a, b) => b.count - a.count || compareNatural(a.value, b.value))
}

/* -------------------------------------------------------------------------- */
/* 正则分组统计                                                                */
/* -------------------------------------------------------------------------- */

/**
 * 用正则抓取并分组统计。
 * - 正则带捕获组 → 按第 1 组聚合（没命中第 1 组时退回整个匹配）；
 * - 正则不带捕获组 → 按整个匹配聚合。
 * 正则非法返回 `ok: false`，不抛异常。
 */
export function regexGroup(rawText: string, pattern: string, flags = 'g', sampleLimit = 40): RegexGroupResult {
  const empty: RegexGroupResult = { ok: false, error: '', matches: 0, hitLines: 0, groups: [] }
  if (!pattern) {
    return { ...empty, ok: true }
  }

  let regex: RegExp
  try {
    // 强制带 g，否则 exec 会死循环
    regex = new RegExp(pattern, flags.includes('g') ? flags : `${flags}g`)
  } catch (cause: unknown) {
    return { ...empty, error: cause instanceof Error ? cause.message : String(cause) }
  }

  const counter = new Map<string, { count: number; sample: string }>()
  let matches = 0
  let hitLines = 0

  for (const line of splitLines(rawText)) {
    regex.lastIndex = 0
    let lineHit = false
    let match: RegExpExecArray | null = regex.exec(line)
    while (match !== null) {
      const key = match[1] ?? match[0]
      const prev = counter.get(key)
      const sample = match[0].length > sampleLimit ? `${match[0].slice(0, sampleLimit)}…` : match[0]
      if (prev) {
        prev.count++
      } else {
        counter.set(key, { count: 1, sample })
      }
      matches++
      lineHit = true
      // 零宽匹配（如 `^` / `\b`）会让 lastIndex 不前进，手工 +1 防止死循环
      if (match[0].length === 0) {
        regex.lastIndex++
      }
      match = regex.exec(line)
    }
    if (lineHit) {
      hitLines++
    }
  }

  const groups: GroupStat[] = [...counter.entries()]
    .map(([key, info]) => ({ key, count: info.count, sample: info.sample }))
    .sort((a, b) => b.count - a.count || compareNatural(a.key, b.key))

  return { ok: true, error: '', matches, hitLines, groups }
}

/**
 * 常用正则预设（放这里而不是 SFC，方便以后其它页复用）。
 * 🔴 `labelKey` 存的是**词条 key** —— 展示文案由页面翻译，正则本身是数据。
 */
export const REGEX_PRESETS = [
  { labelKey: 'pages.textSort.regexPresets.url', pattern: 'https?://[^\\s"\'<>]+' },
  { labelKey: 'pages.textSort.regexPresets.email', pattern: '[\\w.+-]+@[\\w-]+\\.[\\w.]+' },
  { labelKey: 'pages.textSort.regexPresets.ipv4', pattern: '\\b(?:\\d{1,3}\\.){3}\\d{1,3}\\b' },
  { labelKey: 'pages.textSort.regexPresets.phone', pattern: '1[3-9]\\d{9}' },
  { labelKey: 'pages.textSort.regexPresets.chinese', pattern: '[\\u4e00-\\u9fa5]+' },
  { labelKey: 'pages.textSort.regexPresets.number', pattern: '-?\\d+(?:\\.\\d+)?' },
  { labelKey: 'pages.textSort.regexPresets.keyValue', pattern: '^(\\w+)\\s*[=:]' },
  { labelKey: 'pages.textSort.regexPresets.quoted', pattern: '"([^"]*)"' },
] as const

/* -------------------------------------------------------------------------- */
/* 字节 / 哈希统计联动                                                          */
/* -------------------------------------------------------------------------- */

/** 统计条要展示的「体积 + 指纹」摘要（指纹交给调用方按需计算，避免每次都跑 SHA） */
export function describeVolume(bytes: number): string {
  if (bytes < 1024) {
    return `${bytes} B`
  }
  if (bytes < 1024 * 1024) {
    return `${(bytes / 1024).toFixed(1)} KB`
  }
  return `${(bytes / 1024 / 1024).toFixed(2)} MB`
}

/** 供页面把哈希结果拼成单行摘要 */
export function hashSummary(result: ByteHashResult): string {
  return `MD5 ${result.md5}\nSHA-1 ${result.sha1}\nSHA-256 ${result.sha256}\nCRC32 ${result.crc32}`
}

/* -------------------------------------------------------------------------- */
/* 默认值                                                                      */
/* -------------------------------------------------------------------------- */

export const DEFAULT_OPTIONS: LineProcessOptions = {
  sort: 'none',
  dedup: 'off',
  dedupCase: 'exact',
  sortIgnoreCase: true,
  blank: 'keep',
  trim: false,
  lineNumber: 'off',
  lineNumberStart: 1,
  affix: 'prefix-add',
  affixText: '',
  wrapLeft: '"',
  wrapRight: '",',
}

/** 示例文本：包含重复行、空行、大小写、数字混排，能一次性演示全部能力 */
export const DEMO_TEXT = `apple
Banana
apple
cherry
item10
item2
item1

Banana
  cherry  
2024-01-01 ERROR db timeout
2024-01-02 INFO started
2024-01-03 ERROR db timeout
`
