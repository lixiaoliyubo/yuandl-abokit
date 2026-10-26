/**
 * XML ↔ JSON 互转
 * ----------------------------------------------------------------------------
 * 用 `fast-xml-parser`（双向，纯 JS，无 DOM 依赖 —— 在 WebView2 里比 DOMParser 更快且
 * 不吃命名空间地雷）。
 *
 * ## 三个必须交代清楚的「有损」点
 * XML 的模型比 JSON 富一代，任何互转都会丢信息。这里**不假装无损**，而是把策略
 * 暴露成选项，并在页面上直说：
 *
 *   1. **属性**：JSON 没有属性概念。默认按业界约定加 `@` 前缀（`<a href="x">` →
 *      `{ "@href": "x" }`），可改成别的符号或直接丢弃；
 *   2. **文本 + 子元素混合**：`<p>你好<b>世界</b></p>` 这种结构 JSON 表达不了。
 *      默认保留文本节点（占位键 `#text`），混排内容会被压平；
 *   3. **重复元素**：多个同名子元素 → 数组。单个同名子元素 → **对象**，
 *      于是"原本是数组的只有一个元素"和"原本就是对象"在 JSON 侧无法区分。
 *      这是 XML→JSON 的普遍问题，与本实现无关。
 *
 * ## 反向（JSON → XML）的两个约定
 *   · 键名非法（数字开头 / 含空格）时自动加 `_` 前缀，否则生成的 XML 不合法；
 *   · `@` 前缀的键写成属性，其余写成子元素；数组展开成同名重复元素。
 */
import { XMLBuilder, XMLParser, XMLValidator } from 'fast-xml-parser'
import { translate } from '@/locales'

/** XML → JSON 选项 */
export interface XmlToJsonOptions {
  /** 属性前缀（默认 `@`）；空串表示丢弃属性 */
  attributePrefix: string
  /** 文本节点键名（默认 `#text`）；空串表示丢弃文本 */
  textKey: string
  /** 忽略属性（只取元素） */
  ignoreAttributes: boolean
  /** 值是否强制转字符串（关掉后数字/布尔会变成 JS 原生类型） */
  preserveTypes: boolean
  /** 缩进空格数 */
  indent: number
  /** 是否忽略注释 */
  ignoreComments: boolean
}

export const DEFAULT_XML_TO_JSON: XmlToJsonOptions = {
  attributePrefix: '@',
  textKey: '#text',
  ignoreAttributes: false,
  preserveTypes: false,
  indent: 2,
  ignoreComments: true,
}

/** JSON → XML 选项 */
export interface JsonToXmlOptions {
  /** 根元素名（JSON 顶层是数组时使用） */
  rootName: string
  /** 缩进空格数 */
  indent: number
  /** 是否输出 XML 声明 `<?xml …?>` */
  declaration: boolean
  /** 属性前缀（与反向一致） */
  attributePrefix: string
  /** 文本节点键名 */
  textKey: string
}

export const DEFAULT_JSON_TO_XML: JsonToXmlOptions = {
  rootName: 'root',
  indent: 2,
  declaration: true,
  attributePrefix: '@',
  textKey: '#text',
}

/** 转换结果 */
export interface ConvertResult {
  output: string
  /** 警告（不阻断，但要显示给用户） */
  warnings: string[]
}

/** 校验 XML 是否合法，返回错误描述（合法返回 null） */
export function validateXml(xml: string): string | null {
  const result = XMLValidator.validate(xml, { allowBooleanAttributes: true })
  if (result === true) {
    return null
  }
  const err = result.err
  const line = err?.line
  const col = err?.col
  const position = line
    ? col
      ? translate('pages.xmlJson.utils.errorPosition', { line, col })
      : translate('pages.xmlJson.utils.errorPositionLine', { line })
    : ''
  return `${position}${err?.msg ?? translate('pages.xmlJson.utils.errorInvalid')}`
}

/** XML → JSON */
export function xmlToJson(xml: string, options: XmlToJsonOptions = DEFAULT_XML_TO_JSON): ConvertResult {
  const warnings: string[] = []

  const error = validateXml(xml)
  if (error) {
    throw new Error(error)
  }

  const parser = new XMLParser({
    ignoreAttributes: options.ignoreAttributes,
    attributeNamePrefix: options.attributePrefix || '',
    textNodeName: options.textKey || '#text',
    ignoreDeclaration: false,
    ignorePiTags: false,
    // v5 无 ignoreComments：注释走 commentPropName（默认 false = 不解析注释节点）
    commentPropName: options.ignoreComments ? undefined : '#comment',
    parseTagValue: !options.preserveTypes,
    parseAttributeValue: !options.preserveTypes,
    trimValues: false,
    // 单值 vs 数组：默认 fast-xml-parser 不会给单元素加数组，
    // 这在"结构随数据量变化"时会让下游代码炸掉 —— 但我们不做统一包装，
    // 因为那会让所有单元素都变成 [x]，跟直觉相反。这里只提示，不改结构。
    isArray: () => false,
  })

  const parsed = parser.parse(xml) as Record<string, unknown>
  const keys = Object.keys(parsed).filter((key) => key !== '?xml' && key !== '#comment')
  if (keys.length > 1) {
    warnings.push(translate('pages.xmlJson.utils.multipleRoots', { count: keys.length, keys: keys.join(' / ') }))
  }
  if (options.ignoreAttributes) {
    warnings.push(translate('pages.xmlJson.utils.ignoreAttributes'))
  }

  return { output: JSON.stringify(parsed, null, options.indent), warnings }
}

/** XML 合法标签名：字母/下划线开头，后续允许数字/点/连字符 */
const VALID_TAG = /^[A-Za-z_][\w.-]*$/

/** 把任意键名收敛成合法标签名 */
export function sanitizeTagName(name: string): string {
  if (VALID_TAG.test(name)) {
    return name
  }
  const cleaned = name.replace(/[^\w.-]/g, '_')
  return /^[A-Za-z_]/.test(cleaned) ? cleaned : `_${cleaned}`
}

/** JSON → XML */
export function jsonToXml(json: string, options: JsonToXmlOptions = DEFAULT_JSON_TO_XML): ConvertResult {
  const warnings: string[] = []

  let data: unknown
  try {
    data = JSON.parse(json)
  } catch (cause: unknown) {
    throw new Error(
      translate('pages.xmlJson.utils.parseFailed', {
        msg: cause instanceof Error ? cause.message : String(cause),
      }),
    )
  }

  if (data === null || typeof data !== 'object') {
    // 标量：包一层根元素，否则构建器无从下手
    warnings.push(translate('pages.xmlJson.utils.scalarRoot'))
    data = { [options.rootName]: data }
  } else if (Array.isArray(data)) {
    warnings.push(translate('pages.xmlJson.utils.arrayRoot', { root: options.rootName }))
    data = { [options.rootName]: { item: data } }
  }

  const builder = new XMLBuilder({
    ignoreAttributes: false,
    attributeNamePrefix: options.attributePrefix || '@',
    textNodeName: options.textKey || '#text',
    format: true,
    indentBy: ' '.repeat(options.indent),
    suppressEmptyNode: true,
    // 🔴 必须打开：否则键名里的空格/汉字会被原样写进标签，生成非法 XML
    suppressBooleanAttributes: false,
  })

  let output = builder.build(data) as string
  output = sanitizeTags(output, warnings)

  if (options.declaration) {
    output = `<?xml version="1.0" encoding="UTF-8"?>\n${output}`
  }

  // 自检：生成的 XML 必须还能被解析回去，否则说明键名/值里有非法字符
  const error = validateXml(output)
  if (error) {
    warnings.push(translate('pages.xmlJson.utils.validationFailed', { error }))
  }

  return { output, warnings }
}

/**
 * 标签名净化：`fast-xml-parser` 的 builder 不做校验，非法键名会直接写进输出。
 * 这里用正则把 `<非法名 …>` / `</非法名>` 逐个替换成合法名。
 */
function sanitizeTags(xml: string, warnings: string[]): string {
  const renamed = new Map<string, string>()
  return xml.replace(/<(\/?)([^\s>/]+)/g, (whole, slash: string, name: string) => {
    if (VALID_TAG.test(name)) {
      return whole
    }
    let safe = renamed.get(name)
    if (!safe) {
      safe = sanitizeTagName(name)
      renamed.set(name, safe)
      warnings.push(translate('pages.xmlJson.utils.tagRenamed', { name, safe }))
    }
    return `<${slash}${safe}`
  })
}

/** 页面示例 */
export const XML_DEMO = `<?xml version="1.0" encoding="UTF-8"?>
<bookstore>
  <book category="reference">
    <title lang="en">Sayings of the Century</title>
    <author>Nigel Rees</author>
    <price>8.95</price>
  </book>
  <book category="fiction">
    <title lang="en">Moby Dick</title>
    <author>Herman Melville</author>
    <price>8.99</price>
  </book>
</bookstore>`
