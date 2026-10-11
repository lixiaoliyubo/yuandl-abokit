/**
 * 字符串工具 —— 大小写/命名转换、排序、文本统计
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `ViewModels/Pages/String/StringUtilitiesToolPageViewModel.cs`（958 行）。
 * 纯逻辑，零依赖。行为与旧版**逐字节一致**，由 `tools/oracle-string-utils`（转录式预言机）
 * 产出基准、`tools/test-string-utils.mjs` 比对。
 *
 * ## 三个必须照搬的 .NET 行为（都由预言机实测确认）
 *
 * 1. **换行是 CRLF 且用 `\r` 识别**：旧版 WPF TextBox 的换行是 `\r\n`，VM 里 `Split('\r')`
 *    会把 `\n` 留在下一行行首（`"a\r\nb".Split('\r')` = `["a", "\nb"]`）。这直接改变排序结果
 *    （`\n` 开头的行因权重小排最前）。前端 `<textarea>` 是 LF，所以公开 API 统一接受 **LF 文本**，
 *    内部先 `replace(/\n/g, '\r\n')` 转 CRLF 再跑逻辑，结果仍以 CRLF 返回。
 * 2. **`\w` 是 Unicode 的**：.NET `\w` = `[\p{L}\p{Mn}\p{Nd}\p{Pc}]`（中文、ß 都算单词），
 *    JS 的 `\w` 只有 `[A-Za-z0-9_]` → 必须用 Unicode 正则替代。
 * 3. **`char.IsLetterOrDigit` 按 UTF-16 code unit 判**：emoji 等非 BMP 字符的 surrogate 对
 *    会被拆成两个 lone surrogate，各自都「不是字母数字」→ 进入字符分布时被单独计数。
 *
 * ## 大小写映射的坑（Windows NLS vs JS/ICU）
 *
 * - 旧版用 `char.ToUpperInvariant` / `ToLowerInvariant`（**1:1 映射**）以及
 *   `string.ToUpperInvariant`（Windows NLS 下同样**不扩展**）。实测 `ß` → `ß`（不变），
 *   而 JS `"ß".toUpperCase()` = `"SS"`。所以这里用「结果仍是单 code unit 才替换，否则保持原样」
 *   来对齐（`toUpperInvariantChar` / `toLowerInvariantChar`）。
 * - `İ`（U+0130）的小写在 .NET 是 `İ`（不变，因为 1:1 映射不存在），JS 是 `i̇`（1:2）→ 同样被上面的规则挡住。
 *
 * ## 排序的 culture
 *
 * 排序命令用 `StringComparer.CurrentCulture`，分布里的 `ThenBy(m.Key)` 对 string 用
 * `Comparer<string>.Default`（也是 CurrentCulture）→ 都用 `Intl.Collator('zh-CN', { sensitivity: 'accent' })`
 * 对齐（case-insensitive）。而**字符分布**的 `ThenBy(m.Key)` 对 char 用 `Comparer<char>.Default`
 * （ordinal，按 UTF-16 code unit）→ 用 code unit 数值序。
 */

export type TransformOp =
  | 'sentenceCase'
  | 'lowerCase'
  | 'upperCase'
  | 'titleCase'
  | 'camelCase'
  | 'pascalCase'
  | 'snakeCase'
  | 'constantCase'
  | 'kebabCase'
  | 'cobolCase'
  | 'trainCase'
  | 'alternatingCase'
  | 'inverseCase'
  | 'alphabetize'
  | 'reverseAlphabetize'
  | 'alphabetizeLast'
  | 'reverseAlphabetizeLast'
  | 'reverse'
  | 'randomize'

export interface TextStatistics {
  characters: number
  words: number
  lines: number
  sentences: number
  paragraphs: number
  bytes: number
  wordDistribution: string
  characterDistribution: string
}

/* -------------------------------------------------------------------------- */
/* 基础 helper                                                                 */
/* -------------------------------------------------------------------------- */

/** 单个 UTF-16 code unit 是否为 C# `char.IsLetterOrDigit`（Unicode 字母或十进制数字） */
function isLetterOrDigit(ch: string): boolean {
  return /[\p{L}\p{Nd}]/u.test(ch)
}

/** 模拟 C# `char.ToUpperInvariant`（1:1 映射；结果超 1 个 code unit 则保持原样，如 ß → ß） */
function toUpperInvariantChar(ch: string): string {
  const up = ch.toUpperCase()
  return up.length === 1 ? up : ch
}

/** 模拟 C# `char.ToLowerInvariant`（1:1 映射；如 İ → İ） */
function toLowerInvariantChar(ch: string): string {
  const lo = ch.toLowerCase()
  return lo.length === 1 ? lo : ch
}

/** 模拟 C# `string.ToUpperInvariant`（Windows NLS 下不扩展：ß → ß） */
function toUpperInvariant(text: string): string {
  let out = ''
  for (let i = 0; i < text.length; i += 1) {
    out += toUpperInvariantChar(text[i])
  }
  return out
}

/** 模拟 C# `string.ToLowerInvariant` */
function toLowerInvariant(text: string): string {
  let out = ''
  for (let i = 0; i < text.length; i += 1) {
    out += toLowerInvariantChar(text[i])
  }
  return out
}

/** `\w` 的 Unicode 等价（.NET = [\p{L}\p{Mn}\p{Nd}\p{Pc}]） */
const WORD_RE = /[\p{L}\p{Mn}\p{Nd}\p{Pc}]+/gu

/** CurrentCulture 排序（zh-CN，case 作第三权重、小写在前，区分重音 —— 对齐 .NET CompareOptions.None） */
const collator = new Intl.Collator('zh-CN', { sensitivity: 'variant' })

/** 把 LF（textarea 语义）转成 CRLF（旧版 TextBox 语义） */
const toCrlf = (s: string): string => s.replace(/\n/g, '\r\n')

/** 把 LF 语义下的光标位置映射到 CRLF 语义下 */
function lfPosToCrlf(lfText: string, lfPos: number): number {
  return lfText.slice(0, lfPos).replace(/\n/g, '\r\n').length
}

/* -------------------------------------------------------------------------- */
/* 转换（照抄 VM 的 OnXxx）                                                     */
/* -------------------------------------------------------------------------- */

function sentenceCase(text: string): string {
  const chars = text.split('')
  let newSentence = true
  for (let i = 0; i < chars.length; i += 1) {
    if (chars[i] === '.' || chars[i] === '?' || chars[i] === '!' || chars[i] === '\r') {
      newSentence = true
      continue
    }
    if (isLetterOrDigit(chars[i])) {
      if (newSentence) {
        chars[i] = toUpperInvariantChar(chars[i])
        newSentence = false
      } else {
        chars[i] = toLowerInvariantChar(chars[i])
      }
    }
  }
  return chars.join('')
}

function titleCase(text: string): string {
  const chars = text.split('')
  for (let i = 0; i < chars.length; i += 1) {
    if (i === 0 || !isLetterOrDigit(chars[i - 1])) {
      chars[i] = toUpperInvariantChar(chars[i])
    } else {
      chars[i] = toLowerInvariantChar(chars[i])
    }
  }
  return chars.join('')
}

function camelCase(text: string): string {
  let out = ''
  let nextLetterOrDigitShouldBeUppercase = false
  for (let i = 0; i < text.length; i += 1) {
    const c = text[i]
    if (isLetterOrDigit(c)) {
      if (nextLetterOrDigitShouldBeUppercase) {
        out += toUpperInvariantChar(c)
        nextLetterOrDigitShouldBeUppercase = false
      } else {
        out += toLowerInvariantChar(c)
      }
    } else if (c === '\r') {
      nextLetterOrDigitShouldBeUppercase = false
      out += c
    } else {
      nextLetterOrDigitShouldBeUppercase = true
    }
  }
  return out
}

function pascalCase(text: string): string {
  let out = ''
  let nextLetterOrDigitShouldBeUppercase = true
  for (let i = 0; i < text.length; i += 1) {
    const c = text[i]
    if (isLetterOrDigit(c)) {
      if (nextLetterOrDigitShouldBeUppercase) {
        out += toUpperInvariantChar(c)
        nextLetterOrDigitShouldBeUppercase = false
      } else {
        out += toLowerInvariantChar(c)
      }
    } else {
      nextLetterOrDigitShouldBeUppercase = true
      if (c === '\r') {
        out += c
      }
    }
  }
  return out
}

function snakeConstantKebabCobolCaseConverter(text: string, spaceReplacement: string, isUpperCase: boolean): string {
  let out = ''
  let nextNonLetterOrDigitShouldBeIgnored = true
  for (let i = 0; i < text.length; i += 1) {
    const c = text[i]
    if (isLetterOrDigit(c)) {
      nextNonLetterOrDigitShouldBeIgnored = false
      out += isUpperCase ? toUpperInvariantChar(c) : toLowerInvariantChar(c)
    } else if (c === '\r') {
      nextNonLetterOrDigitShouldBeIgnored = true
      out += c
    } else if (!nextNonLetterOrDigitShouldBeIgnored) {
      if (i < text.length - 1 && isLetterOrDigit(text[i + 1])) {
        nextNonLetterOrDigitShouldBeIgnored = true
        out += spaceReplacement
      }
    }
  }
  return out
}

function trainCase(text: string): string {
  let out = ''
  let nextNonLetterOrDigitShouldBeIgnored = true
  for (let i = 0; i < text.length; i += 1) {
    const c = text[i]
    if (isLetterOrDigit(c)) {
      out += nextNonLetterOrDigitShouldBeIgnored ? toUpperInvariantChar(c) : toLowerInvariantChar(c)
      nextNonLetterOrDigitShouldBeIgnored = false
    } else if (c === '\r') {
      nextNonLetterOrDigitShouldBeIgnored = true
      out += c
    } else if (!nextNonLetterOrDigitShouldBeIgnored) {
      if (i < text.length - 1 && isLetterOrDigit(text[i + 1])) {
        nextNonLetterOrDigitShouldBeIgnored = true
        out += '-'
      }
    }
  }
  return out
}

function alternatingCase(text: string): string {
  const chars = text.split('')
  let lowerCase = true
  for (let i = 0; i < chars.length; i += 1) {
    chars[i] = lowerCase ? toLowerInvariantChar(chars[i]) : toUpperInvariantChar(chars[i])
    lowerCase = !lowerCase
  }
  return chars.join('')
}

function inverseCase(text: string): string {
  const chars = text.split('')
  for (let i = 0; i < chars.length; i += 1) {
    if (/[\p{Ll}]/u.test(chars[i])) {
      chars[i] = toUpperInvariantChar(chars[i])
    } else {
      chars[i] = toLowerInvariantChar(chars[i])
    }
  }
  return chars.join('')
}

/* -------------------------------------------------------------------------- */
/* 排序                                                                        */
/* -------------------------------------------------------------------------- */

function splitLines(text: string): string[] {
  return text.split('\r')
}

function joinLines(lines: string[]): string {
  return lines.join('\r')
}

function stableSort(lines: string[], compare: (a: string, b: string) => number): string[] {
  return lines.map((l, i) => ({ l, i })).sort((a, b) => {
    const c = compare(a.l, b.l)
    return c !== 0 ? c : a.i - b.i
  }).map((x) => x.l)
}

function alphabetize(text: string): string {
  return joinLines(stableSort(splitLines(text), (a, b) => collator.compare(a, b)))
}

function reverseAlphabetize(text: string): string {
  return joinLines(stableSort(splitLines(text), (a, b) => collator.compare(b, a)))
}

/** 取每行末尾连续字母数字片段（`line.Reverse().TakeWhile(IsLetterOrDigit).Reverse()`） */
function lastWord(line: string): string {
  let end = line.length
  while (end > 0 && isLetterOrDigit(line[end - 1])) {
    end -= 1
  }
  return line.slice(end)
}

function alphabetizeLast(text: string): string {
  return joinLines(stableSort(splitLines(text), (a, b) => collator.compare(lastWord(a), lastWord(b))))
}

function reverseAlphabetizeLast(text: string): string {
  return joinLines(stableSort(splitLines(text), (a, b) => collator.compare(lastWord(b), lastWord(a))))
}

function reverseLines(text: string): string {
  return joinLines(splitLines(text).reverse())
}

/** 随机排序（旧版 `OrderBy(_ => _random.Next())`，产出不可复现 → 只保证行集合不变） */
function randomize(text: string): string {
  const lines = splitLines(text)
  for (let i = lines.length - 1; i > 0; i -= 1) {
    const j = Math.floor(Math.random() * (i + 1))
    ;[lines[i], lines[j]] = [lines[j], lines[i]]
  }
  return joinLines(lines)
}

/* -------------------------------------------------------------------------- */
/* 统计（照抄 TreatComputationQueueAsync）                                      */
/* -------------------------------------------------------------------------- */

function isSpanEmptyOrNotLetterAndDigit(text: string, start: number, end: number): boolean {
  for (let i = start; i < end; i += 1) {
    if (isLetterOrDigit(text[i])) {
      return false
    }
  }
  return true
}

function computeStatistics(crlfText: string): TextStatistics {
  let characters = 0
  let words = 0
  let lines = 1
  let sentences = 0
  let paragraphs = 1
  let bytes = 0
  let wordDistribution = ''
  let characterDistribution = ''

  if (crlfText.length > 0) {
    characters = crlfText.length
    bytes = new TextEncoder().encode(crlfText).length

    const wordMatches = crlfText.match(WORD_RE) ?? []
    words = wordMatches.length

    const wordFrequency = new Map<string, number>()
    for (const m of wordMatches) {
      wordFrequency.set(m, (wordFrequency.get(m) ?? 0) + 1)
    }
    const wordSorted = [...wordFrequency.entries()].sort(
      (a, b) => b[1] - a[1] || collator.compare(a[0], b[0]),
    )
    wordDistribution = wordSorted.length > 0 ? `${wordSorted.map(([k, v]) => `${k}: ${v}`).join('\r\n')}\r\n` : ''

    const paragraphMatches = crlfText.match(/[^\r\n]*[^ \r\n]+[^\r\n]*((\r|\n|\r\n)[^\r\n]*[^ \r\n]+[^\r\n]*)*/g) ?? []
    paragraphs = paragraphMatches.length

    const characterFrequency = new Map<string, number>()
    let sentenceBeginningPosition = 0
    for (let i = 0; i < crlfText.length; i += 1) {
      let currentChar = crlfText[i]

      if (currentChar === '\r') {
        lines += 1
      }

      if (currentChar === '.' || currentChar === '?' || currentChar === '!' || currentChar === '\r') {
        if (!isSpanEmptyOrNotLetterAndDigit(crlfText, sentenceBeginningPosition, i)) {
          sentences += 1
          sentenceBeginningPosition = i + 1
        }
      }

      if (currentChar === '\r') {
        continue
      }

      if (currentChar === ' ') {
        currentChar = '⎵'
      }

      characterFrequency.set(currentChar, (characterFrequency.get(currentChar) ?? 0) + 1)
    }

    if (sentenceBeginningPosition < crlfText.length - 1 && !isSpanEmptyOrNotLetterAndDigit(crlfText, sentenceBeginningPosition, crlfText.length)) {
      sentences += 1
    }

    const charSorted = [...characterFrequency.entries()].sort(
      (a, b) => b[1] - a[1] || (a[0] < b[0] ? -1 : a[0] > b[0] ? 1 : 0),
    )
    characterDistribution = charSorted.length > 0 ? `${charSorted.map(([k, v]) => `${k}: ${v}`).join('\r\n')}\r\n` : ''
  }

  return { characters, words, lines, sentences, paragraphs, bytes, wordDistribution, characterDistribution }
}

function countLines(text: string, length: number): number {
  let lineCount = 1
  if (text.length === 0) {
    return lineCount
  }
  let index = -1
  for (;;) {
    index = text.indexOf('\r', index + 1)
    if (index === -1 || index >= length) {
      break
    }
    lineCount += 1
  }
  return lineCount
}

function computeSelection(crlfText: string, selectionStart: number): { line: number; column: number } {
  let column: number
  const line = countLines(crlfText, selectionStart)
  const beginningOfLinePosition = crlfText.lastIndexOf('\r', Math.max(0, Math.min(selectionStart - 1, crlfText.length - 1)))
  if (beginningOfLinePosition === -1) {
    column = selectionStart
  } else {
    column = Math.max(selectionStart - beginningOfLinePosition - 1, 0)
  }
  return { line, column }
}

/* -------------------------------------------------------------------------- */
/* 公开 API（接受 LF 文本，内部转 CRLF；返回 CRLF 结果）                         */
/* -------------------------------------------------------------------------- */

export function applyTransform(lfText: string, op: TransformOp): string {
  const text = toCrlf(lfText)
  switch (op) {
    case 'sentenceCase':
      return sentenceCase(text)
    case 'lowerCase':
      return toLowerInvariant(text)
    case 'upperCase':
      return toUpperInvariant(text)
    case 'titleCase':
      return titleCase(text)
    case 'camelCase':
      return camelCase(text)
    case 'pascalCase':
      return pascalCase(text)
    case 'snakeCase':
      return snakeConstantKebabCobolCaseConverter(text, '_', false)
    case 'constantCase':
      return snakeConstantKebabCobolCaseConverter(text, '_', true)
    case 'kebabCase':
      return snakeConstantKebabCobolCaseConverter(text, '-', false)
    case 'cobolCase':
      return snakeConstantKebabCobolCaseConverter(text, '-', true)
    case 'trainCase':
      return trainCase(text)
    case 'alternatingCase':
      return alternatingCase(text)
    case 'inverseCase':
      return inverseCase(text)
    case 'alphabetize':
      return alphabetize(text)
    case 'reverseAlphabetize':
      return reverseAlphabetize(text)
    case 'alphabetizeLast':
      return alphabetizeLast(text)
    case 'reverseAlphabetizeLast':
      return reverseAlphabetizeLast(text)
    case 'reverse':
      return reverseLines(text)
    case 'randomize':
      return randomize(text)
    default:
      return text
  }
}

export function computeStatisticsFromLf(lfText: string): TextStatistics {
  return computeStatistics(toCrlf(lfText))
}

/** CRLF 语义下的选择统计（供基准比对用，避免 LF↔CRLF 位置映射在 \r\n 中间产生歧义） */
export function computeSelectionCrlf(crlfText: string, crlfSelectionStart: number): { line: number; column: number } {
  return computeSelection(crlfText, crlfSelectionStart)
}

export function computeSelectionFromLf(lfText: string, lfSelectionStart: number): { line: number; column: number } {
  const text = toCrlf(lfText)
  return computeSelection(text, lfPosToCrlf(lfText, lfSelectionStart))
}
