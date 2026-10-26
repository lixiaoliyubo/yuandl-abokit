/**
 * 正则匹配 —— 语法树解析、代码生成、匹配/替换
 * ----------------------------------------------------------------------------
 * - 语法树解析器 `parseRegexPattern` 由 oracle 基准（`tools/oracle-regex-match`）逐字节比对验证。
 * - 代码生成 `generateCode` 产出 8 种语言的示例代码。
 * - 常用正则 `COMMON_PATTERNS` 共 18 条。
 *
 * ## 行为注意点
 * - 括号转义判断沿用历史表达式的语义（保持既有行为一致）。
 * - 节点字段用 PascalCase（`Text`/`Kind`/`StartIndex`/`EndIndex`/`IsExpanded`/`Children`），
 *   与 oracle 基准（Newtonsoft 序列化）键名一致，便于深度比对。
 * - 🔴 `Kind` 是**稳定的语义 id**（与语言无关），不是显示文案 ——
 *   显示文案由调用方按当前语言翻译（见 `pages.regexMatch.tree.*` 词条）。
 */

export interface RegexTreeNode {
  Text: string
  /** 稳定的语义 id（与语言无关）—— 显示文案由调用方翻译 */
  Kind: RegexTreeKind
  /** 译文插值参数（如命名捕获组的组名） */
  Params?: Record<string, string>
  StartIndex: number
  EndIndex: number
  IsExpanded: boolean
  Children: RegexTreeNode[]
}

/**
 * 语法树节点的语义 id 全集。
 *
 * 🔴 页面词条表（`src/locales/pages/regexMatch.ts`）用
 *    `Record<RegexTreeKind, string>` 声明 `tree` 词条 ——
 *    少写一个 id 就在编译期报错，不会漏译。
 */
export const REGEX_TREE_KINDS = [
  'expression',
  'boundary',
  'capture',
  'lazy',
  'fixed',
  'greedy',
  'namedCapture',
  'overall',
  'assertOrNonCapture',
  'negativeLookbehind',
  'positiveLookbehind',
  'ignoreCaseCapture',
  'nonCapture',
  'negativeLookahead',
  'positiveLookahead',
  'charRange',
  'badEscape',
  'or',
  'literal',
  'anyOf',
] as const

export type RegexTreeKind = (typeof REGEX_TREE_KINDS)[number]

/** 返回节点。 */
function node(kind: RegexTreeKind, text = '', startIndex = 0, endIndex = 0, isExpanded = true): RegexTreeNode {
  return { Text: text, Kind: kind, StartIndex: startIndex, EndIndex: endIndex, IsExpanded: isExpanded, Children: [] }
}

/* -------------------------------------------------------------------------- */
/* 语法树解析                                                                  */
/* -------------------------------------------------------------------------- */

const QUANT_RE = /^((\{\d+,\d+\})|(\{\d+,\})|(\{\d+\})|([+?*]*))/
const NAMED_GROUP_RE = /^\?(<([A-Za-z0-9-_]+)>)/
const ASSERT_RE = /^\?(<=|<!|<|>|!|=|:)/
const ESCAPE_RE = /^(\\(d|D|w|W|s|S|t|n|r|t|v|b|B))((\{\d+,\d*\})|(\{\d+,\})|(\{\d+\})|([+?*]*))/
const ESCAPE_CHAR_RE = /^\\(d|D|w|W|s|S|t|n|r|t|v|b|B)/

/** `new string(new char[]{ pattern[i], pattern[i-1] })` 的 JS 等价（顺序是 i 在前、i-1 在后） */
const twoChars = (s: string, i: number): string => s[i] + s[i - 1]

/** 解析正则模式。 */
export function parseRegexPattern(pattern: string): RegexTreeNode {
  const root = node('expression')
  parseInto(root, pattern, 0)
  return root
}

/** 解析 pattern —— 把节点挂到 root.Children */
function parseInto(root: RegexTreeNode, pattern: string, index: number): void {
  let remaining = pattern
  let idx = index
  let row = 0

  while (remaining.length > 0 && row < 100) {
    if (remaining.startsWith('^') && !remaining.startsWith('\\^')) {
      const newNode = node('boundary', '^', idx, idx + remaining.indexOf('^') + 1)
      root.Children.push(newNode)
      remaining = remaining.substring(remaining.indexOf('^') + 1)
      idx += 1
    } else if (remaining.startsWith('$') && !remaining.startsWith('\\$')) {
      const newNode = node('boundary', '$', idx, idx + remaining.indexOf('$') + 1)
      root.Children.push(newNode)
      remaining = remaining.substring(remaining.indexOf('$') + 1)
      idx += 1
    } else if (remaining.startsWith('(') && !remaining.startsWith('\\(') && remaining.includes(')')) {
      let text = ''
      let i = 0
      let showCountL = 0
      let showCountR = 0
      for (i = 0; i < remaining.length; i++) {
        text += remaining[i]
        if ((i === 0 && remaining[i] === ')') || (i > 0 && twoChars(remaining, i) !== '\\)' && remaining[i] === ')')) {
          showCountR++
          if (showCountL === showCountR) break
        } else if ((i === 0 && remaining[i] === '(') || (twoChars(remaining, i) !== '\\(' && remaining[i] === '(')) {
          showCountL++
        }
      }
      let nextLength = 0
      const newNode = node('capture', text, idx, idx + text.length)
      const quantMatch = remaining.substring(i + 1).match(QUANT_RE)
      if (quantMatch && quantMatch[0].length > 0) {
        if (quantMatch[0].endsWith('?') && !quantMatch[0].endsWith('\\?')) {
          newNode.Kind = 'lazy'
        } else {
          newNode.Kind = /\{(\d*)+\}/.test(quantMatch[1]) ? 'fixed' : 'greedy'
        }
        newNode.Text = text + quantMatch[0]
        newNode.StartIndex = idx
        newNode.EndIndex = idx + text.length + quantMatch[0].length
        nextLength = quantMatch[0].length
      }
      root.Children.push(newNode)
      if (text.startsWith('(') && text.endsWith(')')) {
        const str = text.substring(1, text.length - 1)
        const namedMatch = str.match(NAMED_GROUP_RE)
        if (namedMatch) {
          if (nextLength > 0) {
            const newNode1 = node('namedCapture', text, idx, idx + text.length)
            newNode1.Params = { name: namedMatch[1] }
            newNode.Children.push(newNode1)
            const newNode2 = node('overall', str.substring(namedMatch[0].length), idx + text.indexOf(namedMatch[0]) + namedMatch[0].length, idx + text.indexOf(namedMatch[0]) + str.substring(0, namedMatch[0].length).length + str.substring(namedMatch[0].length).length)
            newNode1.Children.push(newNode2)
            parseInto(newNode2, str.substring(namedMatch[0].length), idx + text.indexOf(namedMatch[0]) + namedMatch[0].length)
          } else {
            newNode.Kind = 'namedCapture'
            newNode.Params = { name: namedMatch[1] }
            const newNode1 = node('overall', str.substring(namedMatch[0].length), idx + text.indexOf(namedMatch[0]) + namedMatch[0].length, idx + text.indexOf(namedMatch[0]) + str.substring(0, namedMatch[0].length).length + str.substring(namedMatch[0].length).length)
            newNode.Children.push(newNode1)
            parseInto(newNode1, str.substring(namedMatch[0].length), idx + text.indexOf(namedMatch[0]) + namedMatch[0].length)
          }
        } else {
          const assertMatch = str.match(ASSERT_RE)
          if (assertMatch) {
            let kind: RegexTreeKind = 'assertOrNonCapture'
            switch (assertMatch[1]) {
              case '<!': kind = 'negativeLookbehind'; break
              case '<=': kind = 'positiveLookbehind'; break
              case 'i:': kind = 'ignoreCaseCapture'; break
              case ':': kind = 'nonCapture'; break
              case '!': kind = 'negativeLookahead'; break
              case '=': kind = 'positiveLookahead'; break
              case '>': kind = 'nonCapture'; break
              default: break
            }
            if (nextLength > 0) {
              const newNode1 = node(kind, text, idx, idx + text.length)
              newNode.Children.push(newNode1)
              parseInto(newNode1, str.substring(assertMatch[0].length), idx + text.indexOf(assertMatch[0]) + assertMatch[0].length)
            } else {
              newNode.Kind = kind
              parseInto(newNode, str.substring(assertMatch[0].length), idx + text.indexOf(assertMatch[0]) + assertMatch[0].length)
            }
          } else {
            if (nextLength > 0) {
              const newNode1 = node('capture', text, idx, idx + text.length)
              newNode.Children.push(newNode1)
              parseInto(newNode1, str, idx + remaining.indexOf(str))
            } else {
              parseInto(newNode, str, idx + remaining.indexOf(str))
            }
          }
        }
      }
      remaining = remaining.substring(text.length + nextLength)
      if (remaining.length === 0 && root.Kind === 'capture' && root.Children.some((a) => a.Kind === 'capture') && root.Children.some((a) => a.Kind === 'or') && !root.Children.some((a) => a.Kind !== 'capture' && a.Kind !== 'or')) {
        const newNode1 = node('anyOf', text, root.StartIndex + 1, root.EndIndex - 1)
        newNode1.Children = root.Children
        root.Children = [newNode1]
      }
      idx += text.length + nextLength
    } else if (remaining.startsWith('[') && !remaining.startsWith('\\[') && remaining.includes(']')) {
      let text = ''
      let i = 0
      for (i = 0; i < remaining.length; i++) {
        text += remaining[i]
        if ((i === 0 && remaining[i] === ']') || (i > 0 && twoChars(remaining, i) !== '\\]' && remaining[i] === ']')) {
          break
        }
      }
      let nextLength = 0
      const newNode = node('charRange', text, idx, idx + text.length)
      const quantMatch = remaining.substring(i + 1).match(QUANT_RE)
      if (quantMatch && quantMatch[0].length > 0) {
        if (quantMatch[0].endsWith('?') && !quantMatch[0].endsWith('\\?')) {
          newNode.Kind = 'lazy'
        } else {
          newNode.Kind = /\{(\d+)\}/.test(quantMatch[1]) ? 'fixed' : 'greedy'
        }
        newNode.Text = text + quantMatch[0]
        newNode.StartIndex = idx
        newNode.EndIndex = idx + text.length + quantMatch[0].length
        nextLength = quantMatch[0].length
        const newNode1 = node('charRange', text, idx, idx + text.length)
        newNode.Children.push(newNode1)
      }
      root.Children.push(newNode)
      remaining = remaining.substring(text.length + nextLength)
      idx += text.length + nextLength
    } else {
      const escapeMatch = remaining.match(ESCAPE_RE)
      if (escapeMatch) {
        const startStr = escapeMatch[0]
        if (startStr.endsWith('?') && !startStr.endsWith('\\?')) {
          const newNode = node('lazy', startStr, idx, idx + startStr.length)
          root.Children.push(newNode)
          parseInto(newNode, remaining.substring(startStr.length), idx + startStr.length)
          remaining = remaining.substring(startStr.length)
          idx += startStr.length
        } else if (escapeMatch[3].length > 0 && /\{,\d*\}/.test(escapeMatch[3])) {
          const newNode = node('badEscape', startStr, idx, idx + startStr.length)
          root.Children.push(newNode)
          remaining = remaining.substring(startStr.length)
          idx += startStr.length
        } else if (/\{\d+\}/.test(escapeMatch[3])) {
          const newNode = node('fixed', remaining.substring(0, startStr.length), idx, idx + startStr.length)
          root.Children.push(newNode)
          const newNode1 = node('charRange', escapeMatch[1], idx, idx + escapeMatch[1].length)
          newNode.Children.push(newNode1)
          remaining = remaining.substring(startStr.length)
          idx += startStr.length
        } else if (escapeMatch[3].length > 0) {
          const newNode = node('greedy', remaining.substring(0, startStr.length), idx, idx + startStr.length)
          root.Children.push(newNode)
          remaining = remaining.substring(startStr.length)
          idx += startStr.length
        } else {
          const newNode1 = node('charRange', remaining.substring(0, startStr.length), idx, idx + startStr.length)
          root.Children.push(newNode1)
          remaining = remaining.substring(startStr.length)
          idx += startStr.length
        }
      } else if ((remaining.startsWith('|') && !remaining.endsWith('\\|')) || (remaining.startsWith('.') && !remaining.endsWith('\\.'))) {
        const kind: RegexTreeKind = remaining.substring(0, 1) === '|' ? 'or' : remaining.substring(0, 1) === '.' ? 'charRange' : 'literal'
        const newNode = node(kind, remaining.substring(0, 1), idx, idx + 1)
        root.Children.push(newNode)
        remaining = remaining.substring(1)
        idx += 1
      } else {
        let row2 = 0
        let text = ''
        let p = remaining
        while (row2 < remaining.length) {
          if (row2 === 0) {
            if (
              remaining[row2] === '(' ||
              remaining[row2] === '[' ||
              remaining[row2] === 'c' ||
              remaining[row2] === '?' ||
              remaining[row2] === '*' ||
              remaining[row2] === '$' ||
              remaining[row2] === '|' ||
              remaining[row2] === '^' ||
              remaining[row2] === '.' ||
              (remaining.length > row2 + 1 && ESCAPE_CHAR_RE.test(remaining[row2] + remaining[row2 + 1]))
            ) {
              break
            }
          } else {
            if (
              (remaining[row2] === '(' && remaining[row2 - 1] !== '\\') ||
              (remaining[row2] === '[' && remaining[row2 - 1] !== '\\') ||
              (remaining[row2] === '+' && remaining[row2 - 1] !== '\\') ||
              (remaining[row2] === '?' && remaining[row2 - 1] !== '\\') ||
              (remaining[row2] === '*' && remaining[row2 - 1] !== '\\') ||
              (remaining[row2] === '$' && remaining[row2 - 1] !== '\\') ||
              (remaining[row2] === '|' && remaining[row2 - 1] !== '\\') ||
              (remaining[row2] === '^' && remaining[row2 - 1] !== '\\') ||
              (remaining[row2] === '.' && remaining[row2 - 1] !== '\\') ||
              (remaining.length > row2 + 1 && ESCAPE_CHAR_RE.test(remaining[row2] + remaining[row2 + 1]))
            ) {
              break
            }
          }
          text += p.substring(0, 1)
          p = p.substring(1)
          row2++
        }
        if (row2 > 0) {
          const newNode = node('literal', text, idx, idx + row2)
          root.Children.push(newNode)
          idx += row2
          remaining = p
        } else {
          const newNode = node('literal', remaining, idx, idx + remaining.length)
          root.Children.push(newNode)
          idx += remaining.length
          remaining = ''
        }
      }
    }
    row++
  }
}

/* -------------------------------------------------------------------------- */
/* 代码生成                                                                    */
/* -------------------------------------------------------------------------- */

/** 去掉文本末尾换行（沿用历史 -4/-2 的截断口径） */
function toStringRN(obj: string): string {
  if (obj.length > 0) {
    return obj.endsWith('\r\n') ? obj.substring(0, obj.length - 4) : obj.endsWith('\r') ? obj.substring(0, obj.length - 2) : obj
  }
  return ''
}

/** 生成代码。 */
export function generateCode(pattern: string, text: string, lang: string): string {
  let p = pattern
  if (lang === 'go' || lang === 'java' || lang === 'csharp' || lang === 'vbnet') {
    p = p.replace(/\\/g, '\\\\')
  } else {
    p = p.replace(/\\\\\//g, '\\/')
  }
  const str = toStringRN(text)

  const templates: Record<string, string> = {
    js: `var pattern = /${p}/,\n\tstr = '${str}';\nconsole.log(pattern.test(str));`,
    php: `$str = '${str}';\n$isMatched = preg_match('/${p}/', $str, $matches);\nvar_dump($isMatched, $matches);`,
    py: `import re\npattern = re.compile(r'${p}')\nstr = ''\nprint(pattern.search(str))`,
    java: `import java.util.regex.Matcher;\nimport java.util.regex.Pattern;\n\npublic class RegexMatches {\n\tpublic static void main(String args[]) {\n\t\tString str = "${str.replace(/"/g, '""')}";\n\t\tString pattern = "${p}";\n\n\t\tPattern r = Pattern.compile(pattern);\n\t\tMatcher m = r.matcher(str);\n\t\tSystem.out.println(m.matches());\n\t}\n}`,
    go: `package main\n\nimport (\n\t"fmt"\n\t"regexp"\n)\n\nfunc main() {\n\tstr := "${str}"\n\tmatched, err := regexp.MatchString("${p}", str)\n\tfmt.Println(matched, err)\n}`,
    rb: `pattern = /${p}/\nstr = '${str}'\np pattern.match(str)`,
    csharp: `using System;\nusing System.Text.RegularExpressions;\n\nnamespace RegexDemo{\n    class Program{\n        static void Main(string[] args){\n            string str = @"${str.replace(/"/g, '""')}";\n            string pattern = @"${p}";\n            Match m = Regex.Match(str, pattern);\n            Console.WriteLine(m.Value);\n        }\n    }\n}`,
    vbnet: `Imports System\nImports System.Text.RegularExpressions\n\nNamespace RegexDemo\n    Friend Class Program\n        Private Shared Sub Main(ByVal args As String())\n            Dim str As String = "${str.replace(/"/g, '""')}"\n            Dim pattern As String = "${p}"\n            Dim m As Match = Regex.Match(str, pattern)\n            Console.WriteLine(m.Value)\n        End Sub\n    End Class\nEnd Namespace`,
  }

  return templates[lang] ?? ''
}

/* -------------------------------------------------------------------------- */
/* 常用正则（18 条）                                                           */
/* -------------------------------------------------------------------------- */

export const COMMON_PATTERNS: { label: string; pattern: string }[] = [
  { label: '匹配中文字符', pattern: String.raw`[\u4e00-\u9fa5]` },
  { label: '匹配双字节字符 (包括汉字在内)', pattern: String.raw`[^\x00-\xff]` },
  { label: '匹配空白行', pattern: String.raw`\n\s*\r` },
  { label: '匹配 Email 地址', pattern: String.raw`[\w!#%&'+/=?^_` + '`' + String.raw`{|}~-]+)@(?:\w?.)+\w?` },
  { label: '匹配网址 URL', pattern: String.raw`[a-zA-z]+://[^\s]` },
  { label: '匹配国内电话号码', pattern: String.raw`\d {3}-\d {8}|\d {4}-{7,8}` },
  { label: '匹配腾讯 QQ 号', pattern: String.raw`[1-9][0-9]{4,}` },
  { label: '匹配中国邮政编码', pattern: String.raw`[1-9]\d {5}(?!\d)` },
  { label: '匹配 18 位身份证号', pattern: String.raw`^(\d {6})(\d {4})(\d {2})(\d {2})(\d {3})([0-9]|X)$` },
  { label: '匹配 IPV4 地址', pattern: String.raw`((2(5[0-5]|[0-4]\d))|[0-1]?\d{1,2})(.((2(5[0-5]|[0-4]\d))|[0-1]?\d{1,2})){3}` },
  { label: '匹配(年-月-日)格式日期', pattern: String.raw`([0-9]{3}[1-9]|[0-9]{2}[1-9][0-9]{1}|[0-9]{1}[1-9][0-9]{2}|[1-9][0-9]{3})-(((0[13578]|1[02])-(0[1-9]|[12][0-9]|3[01]))|((0[469]|11)-(0[1-9]|[12][0-9]|30))|(02-(0[1-9]|[1][0-9]|2[0-8])))` },
  { label: '匹配正整数', pattern: String.raw`^[1-9]\d` },
  { label: '匹配负整数', pattern: String.raw`^-\[1-9]\d*` },
  { label: '匹配整数', pattern: String.raw`^-?[1-9]\d*` },
  { label: '匹配非负整数（正整数 + 0）', pattern: String.raw`^\[1-9]\d\*|0` },
  { label: '匹配非正整数（负整数 + 0）', pattern: String.raw`^-[1-9]\d*|0` },
  { label: '匹配正浮点数', pattern: String.raw`^\[1-9]\d\*.\d\*|0.\d\*\[1-9]\d*` },
  { label: '匹配负浮点数', pattern: String.raw`^-[1-9]\d*.\d*|-0.\d*[1-9]\d*$` },
]

/* -------------------------------------------------------------------------- */
/* 匹配 / 替换（.NET Regex → JS RegExp，选项映射）                              */
/* -------------------------------------------------------------------------- */

export interface RegexOptions {
  ignoreCase: boolean
  singleline: boolean
  multiline: boolean
}

/**
 * .NET RegexOptions → JS flags。
 * - IgnoreCase → i，Multiline → m，Singleline → s（dotAll）
 * - Compiled（编译）JS 无意义、ExplicitCapture（显式捕获）JS 无对应 → 忽略
 */
export function buildRegexFlags(options: RegexOptions): string {
  let flags = ''
  if (options.ignoreCase) flags += 'i'
  if (options.singleline) flags += 's'
  if (options.multiline) flags += 'm'
  return flags
}

export interface MatchGroup {
  index: number
  length: number
  value: string
}

export interface MatchResult {
  groups: MatchGroup[]
}

/** 找全部匹配（对应 Regex.Matches），返回每组捕获（`group[0]` 是整体） */
export function findAllMatches(text: string, pattern: string, options: RegexOptions): MatchResult[] {
  if (!pattern) return []
  const flags = buildRegexFlags(options)
  const re = new RegExp(pattern, `${flags}g`)
  const out: MatchResult[] = []
  let m: RegExpExecArray | null
  while ((m = re.exec(text)) !== null) {
    out.push({ groups: Array.from(m, (g) => ({ index: m!.index, length: g?.length ?? 0, value: g ?? '' })) })
    if (m[0] === '') re.lastIndex++
  }
  return out
}

/** 替换全部（支持 `$n` 反向引用） */
export function replaceAll(text: string, pattern: string, replacement: string, options: RegexOptions): string {
  if (!pattern) return text
  const flags = buildRegexFlags(options)
  const re = new RegExp(pattern, `${flags}g`)
  const matches = text.match(re) ?? []
  let result = text
  for (const full of matches) {
    const m = new RegExp(pattern, flags).exec(full)
    let rep = replacement
    const backrefs = replacement.match(/\$(\d+)/g) ?? []
    for (const ref of backrefs) {
      const groupIndex = Number(ref.slice(1))
      const groupValue = m && m[groupIndex] !== undefined ? m[groupIndex] : ''
      rep = rep.split(ref).join(groupValue)
    }
    result = result.replace(full, rep)
  }
  return result
}

