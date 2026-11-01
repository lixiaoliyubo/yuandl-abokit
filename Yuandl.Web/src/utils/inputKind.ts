/**
 * 输入内容类型的基础识别 —— 给「格式化 / 转换」类工具做格式错配提示。
 *
 * 用途：用户把一个 HTML 片段粘进 JS 格式化器时，至少要提示「内容看起来不是 JS」，
 * 而不是只抛一句语法错误。这里只做**低成本启发式判断**，不追求完备解析：
 *   · 明确能解析成 JSON 的就是 JSON；
 *   · 以 `<` 开头且像标签的按 html / xml / svg 归类；
 *   · 关键字、选择器、段落标记各自打分，命中多数即判定；
 *   · 判断不出来一律返回 `plain` —— **`plain` 永远不触发提示**，
 *     宁可漏报也不要误报（误报会让用户不信任提示）。
 */

/** 可识别的内容类型（`plain` = 无法判断，不参与提示） */
export type ContentKind =
  | 'json'
  | 'javascript'
  | 'html'
  | 'xml'
  | 'css'
  | 'sql'
  | 'yaml'
  | 'toml'
  | 'markdown'
  | 'graphql'
  | 'plain'

/** 类型 → 词条后缀（pages.inputKind.<后缀>） */
export const KIND_LABEL_KEY: Record<ContentKind, string> = {
  json: 'kindJson',
  javascript: 'kindJavascript',
  html: 'kindHtml',
  xml: 'kindXml',
  css: 'kindCss',
  sql: 'kindSql',
  yaml: 'kindYaml',
  toml: 'kindToml',
  markdown: 'kindMarkdown',
  graphql: 'kindGraphql',
  plain: 'kindPlain',
}

/**
 * 各工具「可接受」的类型集合。
 * 放宽的几处都是真正常见的合法输入：JSON 是合法 JS、HTML 本质是 XML 的宽松形式。
 */
export const ACCEPTED_KINDS: Record<string, ContentKind[]> = {
  json: ['json', 'javascript'],
  javascript: ['javascript', 'json'],
  html: ['html', 'xml'],
  xml: ['xml', 'html'],
  css: ['css'],
  sql: ['sql'],
  yaml: ['yaml'],
  toml: ['toml'],
  markdown: ['markdown', 'html'],
  graphql: ['graphql'],
}

/** 尝试按 JSON 解析（成功即认定 JSON） */
function looksLikeJson(text: string): boolean {
  const head = text.trim()[0]
  if (head !== '{' && head !== '[' && head !== '"') return false
  try {
    JSON.parse(text)
    return true
  } catch {
    return false
  }
}

/** HTML 特征标签（避开 XML 常用的自定义标签） */
const HTML_TAG_RE = /<\/?(?:html|head|body|div|span|p|a|img|ul|ol|li|table|tr|td|input|button|script|style|meta|link|h[1-6])\b[^>]*>/i

/**
 * 识别文本内容类型。
 * 判断不出来时返回 `plain`（调用方据此跳过提示）。
 */
export function detectContentKind(raw: string): ContentKind {
  const text = raw.trim()
  if (text.length < 8) return 'plain'

  // —— JSON：能解析就确定 ——
  if (looksLikeJson(text)) return 'json'

  // —— 标记语言：以 < 开头或含成对标签 ——
  if (/^<!doctype\s+html/i.test(text) || /<html[\s>]/i.test(text)) return 'html'
  if (HTML_TAG_RE.test(text)) return 'html'
  if (/^<\?xml/i.test(text) || /<svg[\s>]/i.test(text)) return 'xml'
  if (/^<[a-z][\w:-]*(\s[^>]*)?>/i.test(text) && /<\/[a-z][\w:-]*>/i.test(text)) return 'xml'

  // —— GraphQL：操作关键字 + 选择集 ——
  if (/\b(query|mutation|subscription|fragment)\b\s*\w*\s*[({]/i.test(text)) return 'graphql'

  // —— SQL：动词 + 子句同时出现 ——
  const sqlVerb = /\b(select|insert\s+into|update\s+\w+\s+set|delete\s+from|create\s+(table|database|index)|alter\s+table|drop\s+table)\b/i
  if (sqlVerb.test(text) && /\b(from|values|where|set|into|table)\b/i.test(text)) return 'sql'

  // —— CSS / SCSS：声明块 + 选择器特征 ——
  const cssDecl = /(^|[\s{;])[-\w]+\s*:\s*[^;{}]+;/m
  const cssSelector = /(^|\n)\s*(?:[.#][\w-]+|[a-z][\w-]*|\*|&)[^{}\n]*\{/im
  const cssAtRule = /@(media|keyframes|supports|font-face|import|use|mixin)\b/i
  if (cssAtRule.test(text) || (cssDecl.test(text) && cssSelector.test(text))) return 'css'

  // —— TOML / INI：段名 + 键值等号 ——
  const section = text.match(/^\s*\[\[?[\w.\-"']+\]\]?\s*$/m)
  const keyEq = /^\s*[\w.\-"']+\s*=/m
  if (section && keyEq.test(text)) return 'toml'
  if (section) return 'toml'

  // —— JS / TS：声明关键字、箭头函数、模块语法 ——
  const jsHint =
    /(^|\n)\s*(import|export)\s+[\s\S]{0,120}?\bfrom\b/.test(text) ||
    /\b(function|const|let|var|class)\s+[\w$]+\s*[=(]/.test(text) ||
    /=>/.test(text) ||
    /\bconsole\.(log|warn|error)\s*\(/.test(text)
  if (jsHint) return 'javascript'

  // —— YAML：键冒号 + 缩进结构（排除 http:// 之类的行内冒号）——
  const yamlKeys = text.match(/^\s*[\w.-]+\s*:\s*(?:$|[^\n]*)/gm) ?? []
  const yamlList = /^\s*-\s+\S/m.test(text)
  const hasUrlLine = /^\s*[a-z][\w+.-]*:\/\//im.test(text)
  if (yamlKeys.length >= 2 && !text.includes('{') && !hasUrlLine) return 'yaml'
  if (yamlList && yamlKeys.length >= 1) return 'yaml'

  // —— Markdown：标题 / 代码块 / 列表 ——
  if (/^#{1,6}\s+\S/m.test(text) || /^```/m.test(text)) return 'markdown'

  return 'plain'
}

/**
 * 判断内容是否与工具预期不符（`plain` 永不判为不符）。
 * @param detected 检测出的类型
 * @param expected 工具的预期类型（ACCEPTED_KINDS 的键）
 */
export function isKindMismatch(detected: ContentKind, expected: string): boolean {
  if (detected === 'plain') return false
  const accepted = ACCEPTED_KINDS[expected]
  if (!accepted) return false
  return !accepted.includes(detected)
}
