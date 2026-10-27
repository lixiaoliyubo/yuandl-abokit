/**
 * 正则代码生成页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  patternLabel: "正则",
  patternPlaceholder: "如",
  commonFlags: "常用",
  flagG: "g 全局",
  flagI: "i 忽略大小写",
  flagM: "m 多行",
  flagS: "s dotAll",
  flagU: "u Unicode",
  flagX: "x 扩展模式",
  flagGNote: "JS 专有：不加只匹配第一个",
  flagINote: "全语言支持",
  flagMNote: "^ $ 匹配每行首尾",
  flagSNote: ". 也匹配换行",
  flagUNote: "JS 专有：按码点解释 \\u\\{...\\}",
  flagXNote: "忽略空白与 # 注释（JS 不支持）",
  demo: "示例",
  copyAll: "复制全部语言",
  sampleTextLabel: "测试文本",
  sampleTextPlaceholder: "用于在下方预览匹配结果",
  allMatches: "遍历全部匹配",
  patternOnly: "只要正则字面量",
  convertNamedGroups: "转换命名分组语法",
  hint: "本页只生成代码，用在目标语言里仍需自己跑一遍。三处最容易踩的差异已自动处理：反斜杠层级（各语言选最省心的字面量写法）、命名分组语法（Go 不支持，会降级并警告）、选项传法（`RegexOptions` / `re.IGNORECASE` / `(?i)` 前缀 / 修饰符）。",
  compileFailed: "当前正则在本页无法编译",
  emptyPattern: "正则为空",
  localMatchCount: "本页验证：匹配 {count} 处",
  languagePane: "语言",
  copy: "复制",
  codePlaceholder: "生成的代码",
  copied: "{label}已复制",
  copyFailed: "复制失败：{msg}",
  codeLabel: "代码",
  allLanguagesLabel: "全部语言代码",
  demoLoaded: "已载入示例（邮箱 + 命名分组）",
  warnGoNamedGroups: "Go 的正则引擎（RE2）不支持命名分组，已把 {names} 降级为普通捕获组 —— 编号会移位，取值时请按编号。",
  warnFlagG: "`g` 是 JS 专有标志：其他语言的「全局」由「是否继续下次匹配」决定，已在代码里体现。",
  warnFlagU: "`u` 是 JS 专有标志，其他语言默认按 Unicode 处理（Go 默认按字节，注意中文）。",
  warnFlagY: "`y`（粘性匹配）是 JS 专有标志，其他语言没有等价物。",
  warnJsNoX: "JS 不支持 `x`（扩展模式，忽略空白与注释），需要手写时把空白去掉。",
  warnNeedGlobalFlag: "要遍历全部匹配，flags 需加上 `g`（`match` 不加 g 只返回第一个）。",
  warnJavaNamedGroups: "Java 的命名分组不允许同名重复；`\\d` 这类转义写在字符串里必须双写。",
  warnGoDotAll: "Go 的 `.` 默认不匹配换行，多行内容需要 `(?s)` 前缀；RE2 不支持回溯类语法（反向引用、前后顾）。",
  warnPhpDelimiter: "PHP 的 PCRE 用 `/` 作分隔符，模式里的 `/` 必须转义成 `\\/`（已处理）。",
  warnRustInlineFlags: "Rust 的 regex crate 用前缀 `(?i)` 这类内联标志（已加：{flags}）。",
  warnRustNoBackref: "Rust 的 regex crate 不支持反向引用与前后顾；需要时改用 fancy-regex。",
} as const

const en: PageMessages<typeof zh> = {
  patternLabel: "Pattern",
  patternPlaceholder: "e.g.",
  commonFlags: "Common",
  flagG: "g global",
  flagI: "i ignore case",
  flagM: "m multiline",
  flagS: "s dotAll",
  flagU: "u Unicode",
  flagX: "x extended",
  flagGNote: "JavaScript only: without it only the first match is returned",
  flagINote: "Supported by every language",
  flagMNote: "^ and $ match the start and end of each line",
  flagSNote: ". also matches newlines",
  flagUNote: "JavaScript only: interprets \\u\\{...\\} by code point",
  flagXNote: "Ignores whitespace and # comments (not supported by JavaScript)",
  demo: "Demo",
  copyAll: "Copy all languages",
  sampleTextLabel: "Test text",
  sampleTextPlaceholder: "Used to preview the matches below",
  allMatches: "Match every occurrence",
  patternOnly: "Pattern literal only",
  convertNamedGroups: "Convert named group syntax",
  hint: "This page only generates code — you still need to run it in the target language. The three trickiest differences are handled automatically: backslash levels (each language picks its most convenient literal form), named group syntax (Go does not support it, so it is downgraded with a warning), and how the options are passed (`RegexOptions` / `re.IGNORECASE` / `(?i)` prefix / modifiers).",
  compileFailed: "This pattern cannot be compiled on this page",
  emptyPattern: "The pattern is empty",
  localMatchCount: "Local check: {count} match(es)",
  languagePane: "Language",
  copy: "Copy",
  codePlaceholder: "Generated code",
  copied: "{label} copied",
  copyFailed: "Copy failed: {msg}",
  codeLabel: "code",
  allLanguagesLabel: "all language code",
  demoLoaded: "Demo loaded (email + named groups)",
  warnGoNamedGroups:
    "Go's regex engine (RE2) does not support named groups; {names} have been downgraded to plain capturing groups — the numbering shifts, so read the values by index.",
  warnFlagG:
    "`g` is a JavaScript-only flag: in other languages 'global' is expressed by whether the next match continues, which the generated code already reflects.",
  warnFlagU:
    "`u` is a JavaScript-only flag; other languages handle Unicode by default (Go works on bytes — watch out for Chinese text).",
  warnFlagY: "`y` (sticky matching) is a JavaScript-only flag; other languages have no equivalent.",
  warnJsNoX:
    "JavaScript does not support `x` (extended mode, which ignores whitespace and comments); strip the whitespace manually when you need it.",
  warnNeedGlobalFlag: "To iterate over every match, add `g` to the flags (`match` without `g` only returns the first one).",
  warnJavaNamedGroups:
    "Java does not allow duplicate named groups; escapes such as `\\d` must be doubled inside a string literal.",
  warnGoDotAll:
    "In Go `.` does not match newlines by default — multi-line input needs the `(?s)` prefix; RE2 does not support backtracking syntax (back references, lookaround).",
  warnPhpDelimiter:
    "PHP's PCRE uses `/` as the delimiter, so every `/` in the pattern must be escaped as `\\/` (already handled).",
  warnRustInlineFlags: "Rust's regex crate takes inline flags such as the `(?i)` prefix (added: {flags}).",
  warnRustNoBackref:
    "Rust's regex crate does not support back references or lookaround; switch to fancy-regex when you need them.",
}

export default { zh, en }
