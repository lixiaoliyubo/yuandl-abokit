/**
 * `.gitignore` / `.editorconfig` 模板生成 —— **纯逻辑**，不碰文件系统。
 * 两个文件都是「多选技术栈 → 合并成一份」的典型场景，难点不在模板本身，在**合并**：
 *
 * 1. **重复规则**：`.idea/` 同时出现在 Rider 与 JetBrains 两组，直接拼接会写两遍；
 *    这里按「归一化后的模式」去重并保留首次出现（连同它所在的组注释），
 *    这样用户看到的仍是「哪一组带来了这条规则」。
 * 2. **例外规则的位置**：gitignore 的 `!pattern` 只对它**前面**的规则生效，
 *    顺序错了例外就是废的 —— `validateGitignore` 会报出来。
 * 3. **`.editorconfig` 的 `trim_trailing_whitespace`**：Markdown 靠行尾两个空格做硬换行，
 *    全局开着会把这些空格删掉。默认给 `*.md` 单独关掉（唯一写进默认值的分节）。
 */

/** `.gitignore` 可选技术栈（顺序即界面与输出顺序）。 */
export type GitignoreStack =
  | 'node'
  | 'vue'
  | 'dotnet'
  | 'rider'
  | 'vscode'
  | 'jetbrains'
  | 'macos'
  | 'windows'

/** 一个技术栈模板：组名进注释，`lines` 是规则行。 */
export interface GitignoreGroup {
  /** 稳定标识 */
  id: GitignoreStack
  /**
   * 组名，写进 `# ---- 组名 ----` 注释。
   *
   * 🔴 这里是**产品/技术专名**（Node、.NET、Rider、VS Code…），两种语言一致，不进词条。
   */
  title: string
  /** 规则行（不含注释，空行会被丢弃） */
  lines: string[]
}

/**
 * 技术栈模板表。
 *
 * 🔴 每条规则都必须是**常见项目的真实产物**：模板里塞无用规则比漏掉更糟 ——
 *    用户不会逐行核对，多出来的规则会在某天把该提交的文件挡住。
 */
export const GITIGNORE_GROUPS: readonly GitignoreGroup[] = [
  {
    id: 'node',
    title: 'Node',
    lines: [
      'node_modules/',
      'npm-debug.log*',
      'yarn-debug.log*',
      'yarn-error.log*',
      'pnpm-debug.log*',
      'dist/',
      'dist-ssr/',
      '*.local',
      '.npm/',
      '.cache/',
      '.eslintcache',
    ],
  },
  {
    id: 'vue',
    title: 'Vue / Vite',
    lines: [
      '.vite/',
      '.env',
      '.env.*',
      '!.env.example',
      '*.tsbuildinfo',
      'coverage/',
    ],
  },
  {
    id: 'dotnet',
    title: '.NET',
    lines: [
      '[Bb]in/',
      '[Oo]bj/',
      '*.user',
      '*.suo',
      '*.userosscache',
      '*.sln.docstates',
      'packages/',
      '*.nupkg',
      '*.snupkg',
      '[Tt]est[Rr]esult*/',
      '.vs/',
    ],
  },
  {
    id: 'rider',
    title: 'Rider',
    lines: ['.idea/', '*.sln.iml', '_ReSharper*/', '*.DotSettings.user'],
  },
  {
    id: 'vscode',
    title: 'VS Code',
    lines: [
      '.vscode/*',
      '!.vscode/settings.json',
      '!.vscode/launch.json',
      '!.vscode/extensions.json',
      '!.vscode/tasks.json',
      '.history/',
    ],
  },
  {
    id: 'jetbrains',
    title: 'JetBrains',
    lines: ['.idea/', '*.iml', '*.iws', '*.ipr', 'out/'],
  },
  {
    id: 'macos',
    title: 'macOS',
    lines: ['.DS_Store', '.AppleDouble', '.LSOverride', '._*'],
  },
  {
    id: 'windows',
    title: 'Windows',
    lines: ['Thumbs.db', 'ehthumbs.db', 'Desktop.ini', '$RECYCLE.BIN/', '*.lnk'],
  },
]

/** 自定义规则的组名（与内置组区分，便于说明来源）。 */
const CUSTOM_TITLE = 'Custom'

/** `.gitignore` 生成参数。 */
export interface GitignoreOptions {
  /** 选中的技术栈 */
  stacks: GitignoreStack[]
  /** 用户追加的规则，一行一条（`#` 开头视为注释，原样保留） */
  custom: string
}

/** `.editorconfig` 缩进风格。 */
export type EditorIndentStyle = 'space' | 'tab'

/** `.editorconfig` 换行符。 */
export type EditorEndOfLine = 'lf' | 'crlf' | 'cr'

/** `.editorconfig` 字符集。 */
export type EditorCharset = 'utf-8' | 'utf-8-bom' | 'latin1' | 'utf-16be'

/** `.editorconfig` 生成参数。 */
export interface EditorConfigOptions {
  /** 是否写 `root = true`（子目录项目应关掉，否则会截断上层配置） */
  root: boolean
  /** 缩进用空格还是制表符，写进 `indent_style` */
  indentStyle: EditorIndentStyle
  /** 缩进宽度，1 ~ 8 */
  indentSize: number
  /** 换行符，写进 `end_of_line` */
  endOfLine: EditorEndOfLine
  /** 文件编码，写进 `charset`（`utf-8-bom` 会带 BOM） */
  charset: EditorCharset
  /** 删行尾空白（Markdown 的硬换行依赖它，故 `*.md` 分节固定为 false） */
  trimTrailingWhitespace: boolean
  /** 文件末尾补空行 */
  insertFinalNewline: boolean
  /** 单行长度上限，0 = 不写该字段 */
  maxLineLength: number
}

/** `.editorconfig` 默认参数（对齐本仓库现状：2 空格 / LF / UTF-8）。 */
export const DEFAULT_EDITOR_CONFIG: EditorConfigOptions = {
  root: true,
  indentStyle: 'space',
  indentSize: 2,
  endOfLine: 'lf',
  charset: 'utf-8',
  trimTrailingWhitespace: true,
  insertFinalNewline: true,
  maxLineLength: 0,
}

/** 生成结果里的一个问题（`code` 由页面翻成文案）。 */
export interface DevConfigIssue {
  /** 问题码 */
  code: string
  /** 出问题的原始行（有的话，便于定位） */
  detail?: string
}

/**
 * 规则归一化 —— 只用于**去重比较**，不改变写进文件的原文。
 *
 * 🔴 去掉尾部 `/` 是必须的：`node_modules` 与 `node_modules/` 在 git 里等价，
 *    但两个技术栈很容易一个写带斜杠、一个不带，不去重就会重复两遍。
 */
function normalizePattern(line: string): string {
  return line.trim().replace(/\/+$/, '')
}

/**
 * 生成 `.gitignore` 文本。
 *
 * 组顺序 = 技术栈表的固定顺序（与勾选顺序无关），保证同一组勾选永远产出同一份文件；
 * 自定义规则追加在最后，并参与去重。
 */
export function generateGitignore(options: GitignoreOptions): string {
  const seen = new Set<string>()
  const blocks: string[] = []

  /** 把一组规则拼成带注释的块（全被去重掉则整块省略） */
  const pushBlock = (title: string, lines: string[]): void => {
    const kept: string[] = []
    for (const raw of lines) {
      const line = raw.trim()
      if (line.length === 0 || line.startsWith('#')) {
        continue
      }
      const key = normalizePattern(line)
      if (seen.has(key)) {
        continue
      }
      seen.add(key)
      kept.push(line)
    }
    if (kept.length > 0) {
      blocks.push(`# ---- ${title} ----\n${kept.join('\n')}`)
    }
  }

  for (const group of GITIGNORE_GROUPS) {
    if (!options.stacks.includes(group.id)) {
      continue
    }
    pushBlock(group.title, group.lines)
  }

  pushBlock(CUSTOM_TITLE, options.custom.split(/\r?\n/))

  return blocks.length > 0 ? `${blocks.join('\n\n')}\n` : ''
}

/**
 * 把 gitignore 模式转成正则源。
 *
 * 只处理 `**`、`*`、`?` 三种通配，其余按字面量转义；
 * `[Bb]in` 这类字符类**不转义**（保留原生正则语义，正好对上 git 的写法）。
 */
function globToSource(pattern: string): string {
  let source = ''
  for (let index = 0; index < pattern.length; index += 1) {
    const char = pattern[index]!
    if (char === '*') {
      if (pattern[index + 1] === '*') {
        source += '.*'
        index += 1
      } else {
        source += '[^/]*'
      }
    } else if (char === '?') {
      source += '[^/]'
    } else if ('\\^$.|+(){}'.includes(char)) {
      source += `\\${char}`
    } else {
      source += char
    }
  }
  return source
}

/**
 * 判断一条忽略规则能否匹配目标路径。
 *
 * 近似 git 语义：目录/通配规则同时覆盖其下内容（`dist/` 能匹配 `dist/a.js`），
 * 所以统一允许 `(?:/.*)?` 后缀。要精确复刻 git 的「`*` 不跨目录」等细则代价太高，
 * 这里只用于判断例外规则有没有意义，宁可宽松（少误报）。
 */
function patternMatches(pattern: string, target: string): boolean {
  const body = pattern.replace(/^!?\/+/, '').replace(/\/+$/, '')
  if (body.length === 0) {
    return false
  }
  return new RegExp(`^${globToSource(body)}(?:/.*)?$`).test(target)
}

/**
 * 校验 `.gitignore` 参数。
 *
 * 只报**真会失效**的两类问题：
 * ① `!` 后为空（写了也没用）；② 例外规则前面没有能匹配它的忽略规则（git 只看前面的规则）。
 * 不做「模式是否合法」的全量校验 —— gitignore 的语法太宽，误报比漏报更烦。
 */
export function validateGitignore(options: GitignoreOptions): DevConfigIssue[] {
  const issues: DevConfigIssue[] = []

  if (options.stacks.length === 0 && options.custom.trim().length === 0) {
    issues.push({ code: 'empty' })
  }

  const customLines = options.custom
    .split(/\r?\n/)
    .map((line) => line.trim())
    .filter((line) => line.length > 0 && !line.startsWith('#'))

  // 内置模板排在自定义规则之前，所以它们也算「例外规则前面已有的忽略规则」
  const previousIgnores: string[] = []
  for (const group of GITIGNORE_GROUPS) {
    if (options.stacks.includes(group.id)) {
      previousIgnores.push(...group.lines.filter((line) => !line.startsWith('#')))
    }
  }

  for (const line of customLines) {
    if (line === '!') {
      issues.push({ code: 'negateEmpty', detail: line })
      continue
    }
    if (line.startsWith('!')) {
      const target = line.slice(1).trim()
      if (!previousIgnores.some((pattern) => patternMatches(pattern, target))) {
        issues.push({ code: 'negateBeforeIgnore', detail: line })
      }
      continue
    }
    previousIgnores.push(line)
  }

  return issues
}

/**
 * 生成 `.editorconfig` 文本。
 *
 * 字段顺序固定（charset → end_of_line → indent_* → insert_final_newline → trim → max_line_length），
 * 与 editorconfig.org 示例一致，方便人工比对。
 */
export function generateEditorConfig(options: EditorConfigOptions): string {
  const lines: string[] = ['# https://editorconfig.org']
  if (options.root) {
    lines.push('root = true')
  }

  lines.push('', '[*]')
  lines.push(`charset = ${options.charset}`)
  lines.push(`end_of_line = ${options.endOfLine}`)
  lines.push(`indent_style = ${options.indentStyle}`)
  lines.push(`indent_size = ${clampInt(options.indentSize, 1, 8, 2)}`)
  lines.push(`insert_final_newline = ${options.insertFinalNewline}`)
  lines.push(`trim_trailing_whitespace = ${options.trimTrailingWhitespace}`)
  if (options.maxLineLength > 0) {
    lines.push(`max_line_length = ${clampInt(options.maxLineLength, 40, 500, 100)}`)
  }

  // 🔴 Markdown 的硬换行 = 行尾两个空格，全局 trim 会把它吃掉，故固定关掉
  lines.push('', '[*.md]', 'trim_trailing_whitespace = false')

  return `${lines.join('\n')}\n`
}

/**
 * 校验 `.editorconfig` 参数。
 *
 * 数值字段在生成时会被夹到合法区间，这里只报「用户填了但会被改写」的情况，
 * 避免出现「界面显示 0、文件里是 1」这种静默差异。
 */
export function validateEditorConfig(options: EditorConfigOptions): DevConfigIssue[] {
  const issues: DevConfigIssue[] = []

  if (!Number.isInteger(options.indentSize) || options.indentSize < 1 || options.indentSize > 8) {
    issues.push({ code: 'indentSize', detail: String(options.indentSize) })
  }

  if (options.maxLineLength !== 0 && (options.maxLineLength < 40 || options.maxLineLength > 500)) {
    issues.push({ code: 'maxLineLength', detail: String(options.maxLineLength) })
  }

  return issues
}

/**
 * 把数值夹到区间内（非整数按最近整数取整）。
 *
 * 与 `Math.min/max` 链的区别：这里是**先取整再夹**，否则 2.7 会被写成 `2.7`（editorconfig 只认整数）。
 */
function clampInt(value: number, min: number, max: number, fallback: number): number {
  if (!Number.isFinite(value)) {
    return fallback
  }
  return Math.min(max, Math.max(min, Math.round(value)))
}
