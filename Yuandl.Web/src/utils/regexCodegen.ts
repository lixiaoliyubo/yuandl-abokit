/**
 * 正则跨语言代码生成
 * ----------------------------------------------------------------------------
 * 同一个正则，在 JS / C# / Python / Java / Go / PHP / Rust 里的**写法不一样**，
 * 差异集中在三处，每处都踩过坑：
 *
 * 1. **反斜杠层级**：正则写在字符串字面量里，字符串本身要先转义一层。
 *    `\d` 在 JS / C# / Java / Go / Rust / PHP 的普通字符串里必须写成 `\\d`，
 *    否则 `\d` 先被字符串解析器吃掉（JS 里 `"\d"` 得到 `d`）。
 *    Python 用原始字符串 `r"\d"` 一劳永逸；C# 的 `@"\d"` 同理；PHP 单引号串里
 *    `\d` 也只保留 `\d`（但 `\\` 要写成 `\\\\`，所以**不全可靠**，这里照样双写）。
 *
 * 2. **命名分组语法**：这是最容易出错的地方，四套写法互不兼容：
 *    · JS / .NET / Rust：`(?<name>...)`（JS 也认 `(?P<name>)` 但推荐前者）
 *    · Python：`(?P<name>...)`
 *    · Java：`(?<name>...)`，但**不允许**同名组重复
 *    · Go（RE2）：**完全不支持**命名分组，只能退回编号组 `(...)`
 *
 * 3. **选项（flags）的传法**：JS 是 `new RegExp(pattern, 'gimsu')`，
 *    C# 是 `RegexOptions` 位标志，Python 是 `re.IGNORECASE | re.MULTILINE`，
 *    Go 只能在模式串开头写 `(?i)(?m)`，PHP 是 `/pattern/gim` 的修饰符。
 *
 * 本文件把这些差异集中成一张表，页面只负责选语言与展示。
 */

/* -------------------------------------------------------------------------- */
/* 类型                                                                        */
/* -------------------------------------------------------------------------- */

/** 支持的代码语言 */
export type CodegenLanguage = 'javascript' | 'typescript' | 'csharp' | 'python' | 'java' | 'go' | 'php' | 'rust'

/** 一个语言的生成结果 */
export interface CodegenResult {
  language: CodegenLanguage
  label: string
  /** 生成的代码片段 */
  code: string
  /** 该语言的能力限制提示（如 Go 不支持命名分组） */
  warnings: CodegenWarning[]
}

/**
 * 一条能力限制提示。
 *
 * 🔴 存的是**词条 key** 而不是现成的文案 —— 工具层不碰语言，
 *    由视图 `t(messageKey, params)` 翻译（切换语言立即生效）。
 */
export interface CodegenWarning {
  /** 词条 key（`pages.regexCodegen.*`） */
  messageKey: string
  /** 占位符参数（如被降级的分组名） */
  params?: Record<string, string>
}

/** 生成选项 */
export interface CodegenOptions {
  /** 传给正则的测试文本（生成「提取全部匹配」的示例代码时会用） */
  sampleText: string
  /** 是否生成「提取所有匹配」的循环代码（否则只给一个匹配） */
  allMatches: boolean
  /** 是否只生成正则字面量（不要调用代码） */
  patternOnly: boolean
  /** 是否把 pattern 转成该语言的命名分组语法 */
  convertNamedGroups: boolean
  /** 生成的目标函数名 / 变量名 */
  functionName: string
}

/* -------------------------------------------------------------------------- */
/* flags 解析                                                                  */
/* -------------------------------------------------------------------------- */

/**
 * 标准 flags 及各语言的支持情况。
 *
 * 🔴 存的是**词条 key**（`labelKey` / `noteKey`）—— 工具层不碰语言，
 *    由视图 `t(labelKey)` 翻译。
 */
export const FLAG_INFO: Array<{ flag: string; labelKey: string; noteKey: string }> = [
  { flag: 'g', labelKey: 'pages.regexCodegen.flagG', noteKey: 'pages.regexCodegen.flagGNote' },
  { flag: 'i', labelKey: 'pages.regexCodegen.flagI', noteKey: 'pages.regexCodegen.flagINote' },
  { flag: 'm', labelKey: 'pages.regexCodegen.flagM', noteKey: 'pages.regexCodegen.flagMNote' },
  { flag: 's', labelKey: 'pages.regexCodegen.flagS', noteKey: 'pages.regexCodegen.flagSNote' },
  { flag: 'u', labelKey: 'pages.regexCodegen.flagU', noteKey: 'pages.regexCodegen.flagUNote' },
  { flag: 'x', labelKey: 'pages.regexCodegen.flagX', noteKey: 'pages.regexCodegen.flagXNote' },
]

/** flags 字符串 → Set */
export function parseFlags(flags: string): Set<string> {
  return new Set(flags.replace(/[^gimsuyx]/g, '').split(''))
}

/* -------------------------------------------------------------------------- */
/* 命名分组转换                                                                */
/* -------------------------------------------------------------------------- */

/** 各语言的命名分组写法 */
const NAMED_GROUP_STYLES: Record<CodegenLanguage, 'angle' | 'python' | 'none'> = {
  javascript: 'angle',
  typescript: 'angle',
  csharp: 'angle',
  python: 'python',
  java: 'angle',
  go: 'none',
  php: 'angle',
  rust: 'angle',
}

/**
 * 把任意写法的命名分组统一成目标写法。
 *
 * 先把 `(?<name>` 与 `(?P<name>` 都归一成中间态，再按目标输出 —— 这样来回转不会叠加转义。
 * Go 的 `none` 会降级成普通捕获组，并让调用方给出警告（编号会移位，必须提示）。
 */
export function convertNamedGroups(pattern: string, language: CodegenLanguage): { pattern: string; downgraded: string[] } {
  const style = NAMED_GROUP_STYLES[language]
  const names: string[] = []

  // 统一成 (?<name>
  let normalized = pattern
    .replace(/\(\?P<([A-Za-z_]\w*)>/g, (_match, name: string) => {
      names.push(name)
      return `(?<${name}>`
    })
    .replace(/\(\?<([A-Za-z_]\w*)>/g, (_match, name: string) => {
      names.push(name)
      return `(?<${name}>`
    })

  if (style === 'angle') {
    return { pattern: normalized, downgraded: [] }
  }
  if (style === 'python') {
    normalized = normalized.replace(/\(\?<([A-Za-z_]\w*)>/g, (_match, name: string) => `(?P<${name}>`)
    return { pattern: normalized, downgraded: [] }
  }
  // Go：不支持命名分组，降级为普通组
  normalized = normalized.replace(/\(\?<([A-Za-z_]\w*)>/g, '(')
  return { pattern: normalized, downgraded: names }
}

/* -------------------------------------------------------------------------- */
/* 字符串字面量转义                                                            */
/* -------------------------------------------------------------------------- */

/** 各语言里「正则用双反斜杠」的语言（普通字符串） */
const DOUBLE_ESCAPE_LANGUAGES: CodegenLanguage[] = ['javascript', 'typescript', 'csharp', 'java', 'go', 'rust', 'php']

/** 把 pattern 转成该语言字符串字面量的内容（不含引号） */
export function escapeForString(pattern: string, language: CodegenLanguage): string {
  if (language === 'python') {
    // 原始字符串：只需处理结尾奇数的反斜杠与引号
    let body = pattern.replace(/"/g, '\\"')
    if (/(^|[^\\])(\\\\)*\\$/.test(body)) {
      body += '\\'
    }
    return `r"${body}"`
  }
  if (!DOUBLE_ESCAPE_LANGUAGES.includes(language)) {
    return `"${pattern}"`
  }
  // 其他语言：反斜杠翻倍，双引号转义
  const body = pattern.replace(/\\/g, '\\\\').replace(/"/g, '\\"')
  if (language === 'csharp') {
    // C# 有逐字字符串 @"..."，更贴近原 pattern 且只转义引号
    return `@"${pattern.replace(/"/g, '""')}"`
  }
  return `"${body}"`
}

/** JS 正则字面量：`/pattern/flags`（需转义未转义的 `/`） */
export function jsLiteral(pattern: string, flags: string): string {
  const body = pattern.replace(/(^|[^\\])\//g, '$1\\/')
  return `/${body}/${flags.replace(/[^gimsuy]/g, '')}`
}

/* -------------------------------------------------------------------------- */
/* 各语言生成                                                                  */
/* -------------------------------------------------------------------------- */

/** 用于代码里的示例文本字面量 */
function quoteSample(text: string, language: CodegenLanguage): string {
  if (language === 'python') {
    return `"""${text.replace(/"""/g, '\\"\\"\\"')}"""`
  }
  return `"${text.replace(/\\/g, '\\\\').replace(/"/g, '\\"').replace(/\n/g, '\\n')}"`
}

/** 语言标签 */
export const LANGUAGE_LABELS: Record<CodegenLanguage, string> = {
  javascript: 'JavaScript / Node',
  typescript: 'TypeScript',
  csharp: 'C# / .NET',
  python: 'Python',
  java: 'Java',
  go: 'Go',
  php: 'PHP',
  rust: 'Rust',
}

/**
 * 主入口：把 pattern + flags 生成目标语言的代码。
 */
export function generateCode(
  rawPattern: string,
  rawFlags: string,
  language: CodegenLanguage,
  options: CodegenOptions,
): CodegenResult {
  const warnings: CodegenWarning[] = []
  const flags = parseFlags(rawFlags)

  // 命名分组按目标语言改写
  const converted = options.convertNamedGroups
    ? convertNamedGroups(rawPattern, language)
    : { pattern: rawPattern, downgraded: [] as string[] }
  const pattern = converted.pattern
  if (converted.downgraded.length > 0) {
    warnings.push({
      messageKey: 'pages.regexCodegen.warnGoNamedGroups',
      params: { names: converted.downgraded.join(', ') },
    })
  }

  // 不支持的 flags
  if (language !== 'javascript' && language !== 'typescript') {
    if (flags.has('g')) {
      warnings.push({ messageKey: 'pages.regexCodegen.warnFlagG' })
    }
    if (flags.has('u')) {
      warnings.push({ messageKey: 'pages.regexCodegen.warnFlagU' })
    }
    if (flags.has('y')) {
      warnings.push({ messageKey: 'pages.regexCodegen.warnFlagY' })
    }
  }
  if (flags.has('x') && (language === 'javascript' || language === 'typescript')) {
    warnings.push({ messageKey: 'pages.regexCodegen.warnJsNoX' })
  }

  const sample = options.sampleText || '示例文本 example@test.com 13800138000'
  // 变量名：patternOnly 之外只用于注释里的函数名提示，故这里只做展示用途
  const fnName = options.functionName || 'extract'
  const all = options.allMatches
  void fnName

  let code = ''

  switch (language) {
    case 'javascript':
    case 'typescript': {
      const literal = jsLiteral(pattern, rawFlags)
      const typePrefix = language === 'typescript' ? ': string[]' : ''
      const typeMatch = language === 'typescript' ? ': RegExpMatchArray' : ''
      if (options.patternOnly) {
        code = `const re = ${literal}`
        break
      }
      if (flags.has('g')) {
        code = [
          `const re = ${literal}`,
          '',
          `const text = ${quoteSample(sample, language)}`,
          `const matches = [...text.matchAll(re)]`,
          '',
          `// 每项[0]是整段匹配，[1..]是捕获组，groups 是命名分组`,
          `for (const m of matches) {`,
          `  console.log(m[0], m.groups ?? {})`,
          `}`,
        ].join('\n')
      } else {
        code = [
          `const re = ${literal}`,
          '',
          `const text = ${quoteSample(sample, language)}`,
          `const m = text.match(re)${typeMatch}`,
          '',
          `if (m) {`,
          `  console.log(m[0], m.groups ?? {})`,
          `}`,
        ].join('\n')
      }
      if (all && !flags.has('g')) {
        warnings.push({ messageKey: 'pages.regexCodegen.warnNeedGlobalFlag' })
      }
      void typePrefix
      break
    }

    case 'csharp': {
      const optionsList = buildDotNetOptions(flags)
      const literal = escapeForString(pattern, language)
      if (options.patternOnly) {
        code = `var re = new Regex(${literal}${optionsList ? `, ${optionsList}` : ''});`
        break
      }
      code = [
        `using System.Text.RegularExpressions;`,
        ``,
        `var re = new Regex(${literal}${optionsList ? `, ${optionsList}` : ''});`,
        `var text = ${quoteSample(sample, language)};`,
        ``,
        `// Regex.Matches 本身就会遍历全部匹配`,
        `foreach (Match m in re.Matches(text))`,
        `{`,
        `    Console.WriteLine(m.Value);`,
        `    // 命名分组：m.Groups["name"].Value`,
        `}`,
      ].join('\n')
      break
    }

    case 'python': {
      const literal = escapeForString(pattern, language)
      const importLine = 'import re'
      if (options.patternOnly) {
        code = [importLine, '', `pattern = re.compile(${literal}${buildPythonFlags(flags)})`].join('\n')
        break
      }
      code = [
        importLine,
        '',
        `pattern = re.compile(${literal}${buildPythonFlags(flags)})`,
        `text = ${quoteSample(sample, language)}`,
        '',
        all ? `for m in pattern.finditer(text):` : `m = pattern.search(text)`,
        `    if m:`,
        `        print(m.group(0), m.groupdict())`,
      ].join('\n')
      break
    }

    case 'java': {
      const literal = escapeForString(pattern, language)
      const javaFlags = buildJavaFlags(flags)
      if (options.patternOnly) {
        code = `Pattern pattern = Pattern.compile(${literal}${javaFlags ? `, ${javaFlags}` : ''});`
        break
      }
      code = [
        `import java.util.regex.*;`,
        ``,
        `Pattern pattern = Pattern.compile(${literal}${javaFlags ? `, ${javaFlags}` : ''});`,
        `Matcher matcher = pattern.matcher(${quoteSample(sample, language)});`,
        ``,
        `while (matcher.find()) {`,
        `    System.out.println(matcher.group());`,
        `    // 命名分组：matcher.group("name")`,
        `}`,
      ].join('\n')
      warnings.push({ messageKey: 'pages.regexCodegen.warnJavaNamedGroups' })
      break
    }

    case 'go': {
      // Go 用反引号原始字符串最省事；pattern 里有反引号时退回双引号
      const needsEscape = pattern.includes('`')
      const literal = needsEscape ? escapeForString(pattern, language) : `\`${pattern}\``
      const flagPrefix = buildGoFlagPrefix(flags)
      if (options.patternOnly) {
        code = `re := regexp.MustCompile(${flagPrefix}${literal})`
        break
      }
      code = [
        `import (`,
        `    "fmt"`,
        `    "regexp"`,
        `)`,
        ``,
        `func main() {`,
        `    re := regexp.MustCompile(${flagPrefix}${literal})`,
        `    text := ${quoteSample(sample, language)}`,
        ``,
        all ? `    for _, m := range re.FindAllStringSubmatch(text, -1) {` : `    if m := re.FindStringSubmatch(text); m != nil {`,
        all ? `        fmt.Println(m[0], m[1:])` : `        fmt.Println(m[0], m[1:])`,
        `    }`,
        `}`,
      ].join('\n')
      warnings.push({ messageKey: 'pages.regexCodegen.warnGoDotAll' })
      break
    }

    case 'php': {
      const delimiter = '/'
      const body = pattern.replace(/(^|[^\\])\//g, '$1\\/')
      const phpFlags = [...flags].filter((flag) => ['i', 'm', 's', 'x'].includes(flag)).join('')
      const literal = `${delimiter}${body}${delimiter}${phpFlags}`
      if (options.patternOnly) {
        code = `$pattern = '${literal}';`
        break
      }
      code = [
        `$pattern = '${literal}';`,
        `$text = '${sample.replace(/\\/g, '\\\\').replace(/'/g, "\\'")}';`,
        ``,
        `preg_match_all($pattern, $text, $matches, PREG_SET_ORDER);`,
        `foreach ($matches as $m) {`,
        `    echo $m[0], PHP_EOL;`,
        `}`,
      ].join('\n')
      warnings.push({ messageKey: 'pages.regexCodegen.warnPhpDelimiter' })
      break
    }

    case 'rust': {
      const crate = all ? 'regex' : 'regex'
      const literal = escapeForString(pattern, language)
      const rustFlags = buildRustFlags(flags)
      if (options.patternOnly) {
        code = `let re = Regex::new(${literal})?;`
        break
      }
      code = [
        `use ${crate}::Regex;`,
        ``,
        `fn main() -> Result<(), Box<dyn std::error::Error>> {`,
        `    let re = Regex::new(${literal})?;`,
        `    let text = ${quoteSample(sample, language)};`,
        ``,
        all ? `    for cap in re.captures_iter(text) {` : `    if let Some(cap) = re.captures(text) {`,
        `        println!("{}", &cap[0]);`,
        `    }`,
        `    Ok(())`,
        `}`,
      ].join('\n')
      if (rustFlags) {
        warnings.push({
          messageKey: 'pages.regexCodegen.warnRustInlineFlags',
          params: { flags: rustFlags },
        })
      }
      warnings.push({ messageKey: 'pages.regexCodegen.warnRustNoBackref' })
      break
    }

    default:
      code = ''
  }

  return { language, label: LANGUAGE_LABELS[language], code, warnings }
}

/** .NET 的 RegexOptions 位标志 */
function buildDotNetOptions(flags: Set<string>): string {
  const parts: string[] = []
  if (flags.has('i')) {
    parts.push('RegexOptions.IgnoreCase')
  }
  if (flags.has('m')) {
    parts.push('RegexOptions.Multiline')
  }
  if (flags.has('s')) {
    parts.push('RegexOptions.Singleline')
  }
  if (flags.has('x')) {
    parts.push('RegexOptions.IgnorePatternWhitespace')
  }
  return parts.join(' | ')
}

/** Python 的 re 标志 */
function buildPythonFlags(flags: Set<string>): string {
  const parts: string[] = []
  if (flags.has('i')) {
    parts.push('re.IGNORECASE')
  }
  if (flags.has('m')) {
    parts.push('re.MULTILINE')
  }
  if (flags.has('s')) {
    parts.push('re.DOTALL')
  }
  if (flags.has('x')) {
    parts.push('re.VERBOSE')
  }
  return parts.length > 0 ? `, ${parts.join(' | ')}` : ''
}

/** Java 的 Pattern 常量 */
function buildJavaFlags(flags: Set<string>): string {
  const parts: string[] = []
  if (flags.has('i')) {
    parts.push('Pattern.CASE_INSENSITIVE')
  }
  if (flags.has('m')) {
    parts.push('Pattern.MULTILINE')
  }
  if (flags.has('s')) {
    parts.push('Pattern.DOTALL')
  }
  if (flags.has('x')) {
    parts.push('Pattern.COMMENTS')
  }
  return parts.join(' | ')
}

/** Go 只能写内联标志前缀 */
function buildGoFlagPrefix(flags: Set<string>): string {
  const inline = [...flags].filter((flag) => ['i', 'm', 's'].includes(flag)).join('')
  return inline ? `(?${inline})` : ''
}

/** Rust 的内联标志前缀 */
function buildRustFlags(flags: Set<string>): string {
  return [...flags].filter((flag) => ['i', 'm', 's', 'x'].includes(flag)).join('')
}

/* -------------------------------------------------------------------------- */
/* 批量                                                                        */
/* -------------------------------------------------------------------------- */

/** 一次性生成全部语言（页面默认展示这个） */
export function generateAll(rawPattern: string, rawFlags: string, options: CodegenOptions): CodegenResult[] {
  const languages: CodegenLanguage[] = ['javascript', 'typescript', 'csharp', 'python', 'java', 'go', 'php', 'rust']
  return languages.map((language) => generateCode(rawPattern, rawFlags, language, options))
}

/* -------------------------------------------------------------------------- */
/* 示例                                                                        */
/* -------------------------------------------------------------------------- */

export const DEMO_PATTERN = '(?<user>[\\w.+-]+)@(?<domain>[\\w-]+\\.[\\w.]+)'
export const DEMO_FLAGS = 'gi'
export const DEMO_SAMPLE = '联系 admin@example.com 或 support@yuandl.dev 获取帮助'

export const DEFAULT_OPTIONS: CodegenOptions = {
  sampleText: DEMO_SAMPLE,
  allMatches: true,
  patternOnly: false,
  convertNamedGroups: true,
  functionName: 'extract',
}
