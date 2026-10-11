/**
 * JSON → 实体类代码（7 种目标语言）
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Yuandl.Extensions/Helpers/ConverterEntity/`：
 *   `JsonConverterFactory` + `Json2CSharp` / `Json2Java` / `Json2Cpp` / `Json2Go`
 *   / `Json2Php` / `Json2TypeScript` / `Json2Xml`
 *
 * 按 README §6.9 的搬运判据：这是**纯字符串生成**，不触碰系统边界 → 前端实现。
 *
 * ## 保真度
 * 输出与旧 C# 实现**逐字节一致**，并用「参考预言机」验证
 * （`tools/oracle-json2code/` 把 7 个原版 .cs 编译进来跑同一批 fixtures，
 *  再与这里的输出做全等比对）。因此下面那些看起来"丑"的地方都是**刻意保留**的：
 *
 *   · 成员行没有注释时缩进是 **8 空格**（模板 `"    {comment}    public ..."` 中
 *     `comment` 为空串，两段 4 空格直接相接）；
 *   · Java 的 getter/setter 反而不缩进到 8 格（模板里没有第二段 `"    "`）；
 *   · Go 结构体名与字段名会**首字母大写**，其余语言不改；
 *   · `_allClass.Join("\r\n")` 使得每个类型定义之间空一行，且**嵌套类排在父类之前**。
 *
 * ## 有意的偏离（各一处，见 README §6.16）
 *   1. 注释文本里的换行会被压成空格 —— 旧版直接把多行值塞进块注释，会生成非法代码；
 *   2. 中文判定用「整串是否含 CJK」；旧版正则因 `.` 不匹配换行，
 *      实际只在**最后一行**含中文时才成立（这是 bug，不照搬）。
 */

// ⚠️ 相对导入必须带 `.ts` 后缀：`tsconfig` 已开 `allowImportingTsExtensions`，
//    这样 Node 的 `--experimental-strip-types` 才能直接加载本模块跑单测（Vite 同样识别）。
import { parseJson, type JsonNode } from './jsonParser.ts'

/* -------------------------------------------------------------------------- */
/* 对外类型                                                                    */
/* -------------------------------------------------------------------------- */

export type TargetLanguage =
  | 'csharp'
  | 'java'
  | 'cpp'
  | 'go'
  | 'php'
  | 'typescript'
  | 'xml'

export interface TargetLanguageInfo {
  readonly id: TargetLanguage
  /** 下拉显示名（取自旧枚举的 `[Description]`；旧页面没绑 DisplayMemberPath，显示的是 "CSharp" 这类枚举名） */
  readonly label: string
  /** 默认文件扩展名 */
  readonly extension: string
  /** 保存对话框过滤器 */
  readonly filter: string
}

export interface ConvertOptions {
  /** 类名 / 结构体名 / 接口名 / XML 根元素名 */
  readonly className: string
  /** 命名空间（部分语言不支持；Go 为空时用 `main`） */
  readonly nameSpace: string
}

/**
 * 顺序与旧版 `JsonConverterFactory.GetSupportedLanguages()` 一致。
 * 注意旧枚举里还有 Python / Kotlin / Swift / Dart / Rust，但**没有对应实现**，故不列出。
 */
export const TARGET_LANGUAGES: readonly TargetLanguageInfo[] = [
  { id: 'csharp', label: 'C#', extension: '.cs', filter: 'C# 文件 (*.cs)|*.cs|所有文件 (*.*)|*.*' },
  { id: 'java', label: 'Java', extension: '.java', filter: 'Java 文件 (*.java)|*.java|所有文件 (*.*)|*.*' },
  { id: 'cpp', label: 'C++', extension: '.cpp', filter: 'C++ 文件 (*.cpp)|*.cpp|所有文件 (*.*)|*.*' },
  { id: 'go', label: 'Go', extension: '.go', filter: 'Go 文件 (*.go)|*.go|所有文件 (*.*)|*.*' },
  { id: 'php', label: 'PHP', extension: '.php', filter: 'PHP 文件 (*.php)|*.php|所有文件 (*.*)|*.*' },
  {
    id: 'typescript',
    label: 'TypeScript',
    extension: '.ts',
    filter: 'TypeScript 文件 (*.ts)|*.ts|所有文件 (*.*)|*.*',
  },
  { id: 'xml', label: 'XML', extension: '.xml', filter: 'XML 文件 (*.xml)|*.xml|所有文件 (*.*)|*.*' },
]

const CRLF = '\r\n'

/* -------------------------------------------------------------------------- */
/* JSON 值语义辅助                                                             */
/* -------------------------------------------------------------------------- */

const CJK_PATTERN = /[\u4e00-\u9fa5]/

/**
 * `JsonElement.TryGetDateTime` 接受的语法（用参考预言机逐例探测出来的）：
 *
 *   YYYY-MM-DD
 *     [ 'T' HH ':' MM [ ':' SS [ '.' 1..N位小数 ] ] [ 'Z' | ±HH | ±HH:MM ] ]
 *
 * 探测确认的边界：
 *   · 只接受大写 `T`（`t` 与小写 `z` 都判否）
 *   · 偏移可省分钟（`+08` 合法）但分钟必须两位（`+08:0` 非法）
 *   · 偏移**不能单独出现在日期后**（`2024-01-02Z` 非法）
 *   · 秒/分/时越界、月日不合法（含闰年）一律判否
 *   · 年份必须 4 位且 1~9999
 */
const ISO_DATE_TIME =
  /^(\d{4})-(\d{2})-(\d{2})(?:T(\d{2}):(\d{2})(?::(\d{2})(?:\.(\d+))?)?(Z|[+-]\d{2}(?::\d{2})?)?)?$/

function daysInMonth(year: number, month: number): number {
  const lengths = [31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31]
  if (month === 2) {
    const isLeap = (year % 4 === 0 && year % 100 !== 0) || year % 400 === 0
    return isLeap ? 29 : 28
  }
  return lengths[month - 1]
}

export function isIsoDateTime(text: string): boolean {
  const match = ISO_DATE_TIME.exec(text)
  if (!match) {
    return false
  }

  const year = Number(match[1])
  const month = Number(match[2])
  const day = Number(match[3])

  if (year < 1 || year > 9999 || month < 1 || month > 12) {
    return false
  }
  if (day < 1 || day > daysInMonth(year, month)) {
    return false
  }

  if (match[4] !== undefined) {
    if (Number(match[4]) > 23 || Number(match[5]) > 59) {
      return false
    }
    if (match[6] !== undefined && Number(match[6]) > 59) {
      return false
    }
  }

  const offset = match[8]
  if (offset !== undefined && offset !== 'Z') {
    const [hours, minutes] = offset.slice(1).split(':')
    if (Number(hours) > 23) {
      return false
    }
    if (minutes !== undefined && Number(minutes) > 59) {
      return false
    }
  }

  return true
}

/** 只有「字符串且含中文」才生成注释 */
function commentText(node: JsonNode): string {
  if (node.kind !== 'string') {
    return ''
  }
  // 偏离点 1：换行压成空格，避免撑破 /** */ 结构
  const text = node.value.replace(/\r\n|\r|\n/g, ' ')
  return CJK_PATTERN.test(text) ? text : ''
}

function capitalize(text: string): string {
  return text.length === 0 ? text : text[0].toUpperCase() + text.slice(1)
}

/* -------------------------------------------------------------------------- */
/* 语言档案                                                                    */
/* -------------------------------------------------------------------------- */

interface MemberSpec {
  /** 最终标识符（可能已做关键字规避） */
  name: string
  /** 原始属性名（Go 的 json tag 用它） */
  rawName: string
  type: string
  comment: string
}

interface ClassSpec {
  name: string
  members: MemberSpec[]
}

interface TypeMapping {
  number(raw: string): string
  string(isDateTime: boolean): string
  boolean(): string
  null(): string
  arrayItem(itemType: string): string
  emptyArray(): string
  object(className: string): string
  fallback(): string
}

interface LanguageProfile {
  readonly info: TargetLanguageInfo
  readonly keywords: ReadonlySet<string>
  fixKeyword(name: string): string
  /** 声明名的变换（仅 Go 首字母大写） */
  declareName(name: string): string
  readonly types: TypeMapping
  /** 注释块；无注释返回空串 */
  commentBlock(text: string): string
  /** 一条成员（含结尾 CRLF） */
  member(spec: MemberSpec): string
  /** 一个类型定义（含结尾 CRLF） */
  classBlock(spec: ClassSpec): string
  /** 文件装配 */
  assemble(blocks: string[], className: string, nameSpace: string): string
}

function languageInfo(id: TargetLanguage): TargetLanguageInfo {
  const found = TARGET_LANGUAGES.find((item) => item.id === id)
  if (!found) {
    throw new Error(`未知目标语言：${id}`)
  }
  return found
}

/* -------------------------------- 关键字表 -------------------------------- */

const CSHARP_KEYWORDS = new Set([
  'abstract', 'as', 'base', 'bool', 'break', 'byte', 'case', 'catch', 'char', 'checked', 'class',
  'const', 'continue', 'decimal', 'default', 'delegate', 'do', 'double', 'else', 'enum', 'event',
  'explicit', 'extern', 'false', 'finally', 'fixed', 'float', 'for', 'foreach', 'goto', 'if',
  'implicit', 'in', 'int', 'interface', 'internal', 'is', 'lock', 'long', 'namespace', 'new',
  'null', 'object', 'operator', 'out', 'override', 'params', 'private', 'protected', 'public',
  'readonly', 'ref', 'return', 'sbyte', 'sealed', 'short', 'sizeof', 'stackalloc', 'static',
  'string', 'struct', 'switch', 'this', 'throw', 'true', 'try', 'typeof', 'uint', 'ulong',
  'unchecked', 'unsafe', 'ushort', 'using', 'virtual', 'void', 'volatile', 'while', 'add', 'alias',
  'ascending', 'descending', 'dynamic', 'from', 'get', 'global', 'group', 'into', 'join', 'let',
  'orderby', 'partial', 'remove', 'select', 'set',
])

const JAVA_KEYWORDS = new Set([
  'abstract', 'assert', 'boolean', 'break', 'byte', 'case', 'catch', 'char', 'class', 'const',
  'continue', 'default', 'do', 'double', 'else', 'enum', 'extends', 'final', 'finally', 'float',
  'for', 'goto', 'if', 'implements', 'import', 'instanceof', 'int', 'interface', 'long', 'native',
  'new', 'package', 'private', 'protected', 'public', 'return', 'short', 'static', 'strictfp',
  'super', 'switch', 'synchronized', 'this', 'throw', 'throws', 'transient', 'try', 'void',
  'volatile', 'while',
])

const CPP_KEYWORDS = new Set([
  'alignas', 'alignof', 'and', 'and_eq', 'asm', 'auto', 'bitand', 'bitor', 'bool', 'break', 'case',
  'catch', 'char', 'char8_t', 'char16_t', 'char32_t', 'class', 'compl', 'concept', 'const',
  'consteval', 'constexpr', 'const_cast', 'continue', 'co_await', 'co_return', 'co_yield',
  'decltype', 'default', 'delete', 'do', 'double', 'dynamic_cast', 'else', 'enum', 'explicit',
  'export', 'extern', 'false', 'float', 'for', 'friend', 'goto', 'if', 'inline', 'int', 'long',
  'mutable', 'namespace', 'new', 'noexcept', 'not', 'not_eq', 'nullptr', 'operator', 'or', 'or_eq',
  'private', 'protected', 'public', 'register', 'reinterpret_cast', 'return', 'short', 'signed',
  'sizeof', 'static', 'static_assert', 'struct', 'switch', 'template', 'this', 'thread_local',
  'throw', 'true', 'try', 'typedef', 'typeid', 'typename', 'union', 'unsigned', 'using', 'virtual',
  'void', 'volatile', 'wchar_t', 'while', 'xor', 'xor_eq',
])

const GO_KEYWORDS = new Set([
  'break', 'default', 'func', 'interface', 'select', 'case', 'defer', 'go', 'map', 'struct', 'chan',
  'else', 'goto', 'package', 'switch', 'const', 'fallthrough', 'if', 'range', 'type', 'continue',
  'for', 'import', 'return', 'var',
])

const PHP_KEYWORDS = new Set([
  '__halt_compiler', 'abstract', 'and', 'array', 'as', 'break', 'callable', 'case', 'catch',
  'class', 'clone', 'const', 'continue', 'declare', 'default', 'die', 'do', 'echo', 'else',
  'elseif', 'empty', 'enddeclare', 'endfor', 'endforeach', 'endif', 'endswitch', 'endwhile',
  'eval', 'exit', 'extends', 'final', 'for', 'foreach', 'function', 'global', 'goto', 'if',
  'implements', 'include', 'include_once', 'instanceof', 'insteadof', 'interface', 'isset', 'list',
  'namespace', 'new', 'or', 'print', 'private', 'protected', 'public', 'require', 'require_once',
  'return', 'static', 'switch', 'throw', 'trait', 'try', 'unset', 'use', 'var', 'while', 'xor',
  'yield', 'yield from',
])

const TYPESCRIPT_KEYWORDS = new Set([
  'break', 'case', 'catch', 'class', 'const', 'continue', 'debugger', 'default', 'delete', 'do',
  'else', 'enum', 'export', 'extends', 'false', 'finally', 'for', 'function', 'if', 'import', 'in',
  'instanceof', 'new', 'null', 'return', 'super', 'switch', 'this', 'throw', 'true', 'try',
  'typeof', 'var', 'void', 'while', 'with', 'implements', 'interface', 'let', 'package', 'private',
  'protected', 'public', 'static', 'yield', 'any', 'boolean', 'constructor', 'declare', 'get',
  'module', 'require', 'number', 'set', 'string', 'symbol', 'type', 'from', 'of', 'as', 'readonly',
])

/* -------------------------------- 档案定义 -------------------------------- */

const CSHARP: LanguageProfile = {
  info: languageInfo('csharp'),
  keywords: CSHARP_KEYWORDS,
  fixKeyword: (name) => `@${name}`,
  declareName: (name) => name,
  types: {
    number: (raw) => (raw.includes('.') ? 'double' : 'int'),
    string: (isDate) => (isDate ? 'DateTime' : 'string'),
    boolean: () => 'bool',
    null: () => 'object',
    arrayItem: (itemType) => `List<${itemType}>`,
    emptyArray: () => 'List<object>',
    object: (className) => className,
    fallback: () => 'string',
  },
  commentBlock: (text) =>
    text === '' ? '' : `/// <summary>${CRLF}    /// ${text}${CRLF}    /// </summary>${CRLF}`,
  member: (spec) =>
    `    ${CSHARP.commentBlock(spec.comment)}    public ${spec.type} ${spec.name} { get; set; }${CRLF}`,
  classBlock: (spec) =>
    `public class ${spec.name}${CRLF}{${CRLF}${spec.members.map(CSHARP.member).join('')}}${CRLF}`,
  assemble: (blocks, _className, nameSpace) => {
    const code = blocks.join(CRLF)
    const header =
      `using System;${CRLF}using System.Collections.Generic;${CRLF}` +
      `using System.Text.Json.Serialization;${CRLF}${CRLF}`
    return nameSpace === ''
      ? header + code
      : `${header}namespace ${nameSpace}${CRLF}{${CRLF}${code}${CRLF}}${CRLF}`
  },
}

const JAVA: LanguageProfile = {
  info: languageInfo('java'),
  keywords: JAVA_KEYWORDS,
  fixKeyword: (name) => `_${name}`,
  declareName: (name) => name,
  types: {
    number: (raw) => (raw.includes('.') ? 'Double' : 'Integer'),
    string: () => 'String',
    boolean: () => 'Boolean',
    null: () => 'Object',
    arrayItem: (itemType) => `List<${itemType}>`,
    emptyArray: () => 'List<Object>',
    object: (className) => className,
    fallback: () => 'String',
  },
  commentBlock: (text) =>
    text === '' ? '' : `/**${CRLF}     * ${text}${CRLF}     */${CRLF}`,
  member: (spec) => {
    const c = JAVA.commentBlock(spec.comment)
    const { name, type } = spec
    return (
      `    ${c}    private ${type} ${name};${CRLF}` +
      `    public ${type} get${name}() { return ${name}; }${CRLF}` +
      `    public void set${name}(${type} ${name}) { this.${name} = ${name}; }${CRLF}`
    )
  },
  classBlock: (spec) =>
    `public class ${spec.name}${CRLF}{${CRLF}${spec.members.map(JAVA.member).join('')}}${CRLF}`,
  assemble: (blocks, _className, nameSpace) => {
    const code = blocks.join(CRLF)
    return nameSpace === '' ? code : `package ${nameSpace};${CRLF}${CRLF}${code}`
  },
}

const CPP: LanguageProfile = {
  info: languageInfo('cpp'),
  keywords: CPP_KEYWORDS,
  fixKeyword: (name) => `_${name}`,
  declareName: (name) => name,
  types: {
    number: (raw) => (raw.includes('.') ? 'double' : 'int'),
    string: () => 'std::string',
    boolean: () => 'bool',
    null: () => 'std::optional<std::string>',
    arrayItem: (itemType) => `std::vector<${itemType}>`,
    emptyArray: () => 'std::vector<nlohmann::json>',
    object: (className) => className,
    fallback: () => 'std::string',
  },
  commentBlock: (text) => (text === '' ? '' : `/// ${text}${CRLF}    `),
  member: (spec) => `    ${CPP.commentBlock(spec.comment)}    ${spec.type} ${spec.name};${CRLF}`,
  classBlock: (spec) =>
    `class ${spec.name}${CRLF}{${CRLF}public:${CRLF}${spec.members.map(CPP.member).join('')}};${CRLF}`,
  // C++ 忽略命名空间参数（旧版就是如此）
  assemble: (blocks) =>
    `#pragma once${CRLF}#include <string>${CRLF}#include <vector>${CRLF}` +
    `#include <optional>${CRLF}#include <nlohmann/json.hpp>${CRLF}${CRLF}${blocks.join(CRLF)}`,
}

const GO: LanguageProfile = {
  info: languageInfo('go'),
  keywords: GO_KEYWORDS,
  fixKeyword: (name) => `${name}_`,
  declareName: capitalize,
  types: {
    number: (raw) => (raw.includes('.') ? 'float64' : 'int'),
    string: (isDate) => (isDate ? 'time.Time' : 'string'),
    boolean: () => 'bool',
    null: () => '*string',
    arrayItem: (itemType) => `[]${itemType}`,
    emptyArray: () => '[]interface{}',
    object: (className) => className,
    fallback: () => 'string',
  },
  commentBlock: (text) => (text === '' ? '' : `// ${text}${CRLF}    `),
  member: (spec) =>
    `    ${GO.commentBlock(spec.comment)}${capitalize(spec.name)} ${spec.type} ` +
    `\`json:"${spec.rawName}"\`${CRLF}`,
  classBlock: (spec) =>
    `type ${spec.name} struct {${CRLF}${spec.members.map(GO.member).join('')}}${CRLF}`,
  assemble: (blocks, _className, nameSpace) => {
    const pkg = nameSpace === '' ? 'main' : nameSpace
    return `package ${pkg}${CRLF}${CRLF}${blocks.join(CRLF)}`
  },
}

const PHP: LanguageProfile = {
  info: languageInfo('php'),
  keywords: PHP_KEYWORDS,
  fixKeyword: (name) => `_${name}`,
  declareName: (name) => name,
  types: {
    number: (raw) => (raw.includes('.') ? 'float' : 'int'),
    string: (isDate) => (isDate ? 'DateTime' : 'string'),
    boolean: () => 'bool',
    null: () => 'mixed',
    // PHP 的数组一律是 array，但**仍然会为对象元素生成嵌套类**（旧版如此），
    // 因此这里必须保留 itemType 的计算（有副作用），只是不使用它。
    arrayItem: () => 'array',
    emptyArray: () => 'array',
    object: (className) => className,
    fallback: () => 'string',
  },
  commentBlock: (text) =>
    text === '' ? '' : `/**${CRLF}     * ${text}${CRLF}     */${CRLF}`,
  member: (spec) => `    ${PHP.commentBlock(spec.comment)}    public ${spec.type} $${spec.name};${CRLF}`,
  classBlock: (spec) =>
    `class ${spec.name}${CRLF}{${CRLF}${spec.members.map(PHP.member).join('')}}${CRLF}`,
  assemble: (blocks, _className, nameSpace) => {
    const code = blocks.join(CRLF)
    return nameSpace === '' ? code : `namespace ${nameSpace};${CRLF}${CRLF}${code}`
  },
}

const TYPESCRIPT: LanguageProfile = {
  info: languageInfo('typescript'),
  keywords: TYPESCRIPT_KEYWORDS,
  fixKeyword: (name) => `_${name}`,
  declareName: (name) => name,
  types: {
    number: () => 'number',
    string: (isDate) => (isDate ? 'Date' : 'string'),
    boolean: () => 'boolean',
    null: () => 'any',
    arrayItem: (itemType) => `${itemType}[]`,
    emptyArray: () => 'any[]',
    object: (className) => className,
    fallback: () => 'string',
  },
  commentBlock: (text) => (text === '' ? '' : `/** ${text} */${CRLF}    `),
  member: (spec) =>
    `    ${TYPESCRIPT.commentBlock(spec.comment)}${spec.name}: ${spec.type};${CRLF}`,
  classBlock: (spec) =>
    `interface ${spec.name}${CRLF}{${CRLF}${spec.members.map(TYPESCRIPT.member).join('')}}${CRLF}`,
  assemble: (blocks, _className, nameSpace) => {
    const code = blocks.join(CRLF)
    return nameSpace === ''
      ? code
      : `namespace ${nameSpace} {${CRLF}${code}${CRLF}}${CRLF}`
  },
}

export const CLASS_PROFILES: Readonly<Record<Exclude<TargetLanguage, 'xml'>, LanguageProfile>> = {
  csharp: CSHARP,
  java: JAVA,
  cpp: CPP,
  go: GO,
  php: PHP,
  typescript: TYPESCRIPT,
}

/* -------------------------------------------------------------------------- */
/* 类模型构建（对应 GenClassCode / GenTypeByProp 的递归）                       */
/* -------------------------------------------------------------------------- */

function buildClass(
  node: JsonNode,
  name: string,
  classes: ClassSpec[],
  profile: LanguageProfile,
): void {
  const base = name === '' ? 'Root' : name
  const members: MemberSpec[] = []

  if (node.kind === 'object') {
    for (const member of node.members) {
      const trimmed = member.name.trim()
      const fixed = profile.keywords.has(trimmed) ? profile.fixKeyword(trimmed) : trimmed
      members.push({
        name: fixed,
        rawName: member.name,
        type: resolveType(fixed, member.value, classes, profile),
        comment: commentText(member.value),
      })
    }
  }

  // 父类在子类之后入列 —— 与旧版 `_allClass.Add` 的时机一致
  classes.push({ name: profile.declareName(base), members })
}

function resolveType(
  name: string,
  node: JsonNode,
  classes: ClassSpec[],
  profile: LanguageProfile,
): string {
  const { types } = profile
  switch (node.kind) {
    case 'number':
      return types.number(node.raw)
    case 'string':
      return types.string(isIsoDateTime(node.value))
    case 'boolean':
      return types.boolean()
    case 'null':
      return types.null()
    case 'object': {
      const nested = capitalize(name)
      buildClass(node, nested, classes, profile)
      return types.object(nested)
    }
    case 'array': {
      if (node.items.length > 0) {
        return types.arrayItem(resolveType(`${name}Item`, node.items[0], classes, profile))
      }
      return types.emptyArray()
    }
  }
}

/* -------------------------------------------------------------------------- */
/* XML                                                                         */
/* -------------------------------------------------------------------------- */

interface XmlElement {
  name: string
  children: XmlElement[]
  /** 文本内容；`null` 表示未设置过 InnerText（→ 自闭合 `<x />`） */
  text: string | null
}

const XML_LETTER_OR_DIGIT = /[\p{L}\p{Nd}]/u
const XML_DIGIT = /^\p{Nd}$/u
const XML_NAME = /^[\p{L}_:][\p{L}\p{Nd}._:-]*$/u

/** 对应旧版 `SanitizeXmlElementName` */
function sanitizeXmlName(name: string): string {
  if (name.trim() === '') {
    return 'Element'
  }

  let sanitized = name.trim()
  if (XML_DIGIT.test(sanitized[0])) {
    sanitized = `_${sanitized}`
  }

  // char.IsLetterOrDigit 是 Unicode 感知的，中文会被保留
  sanitized = [...sanitized].filter((ch) => XML_LETTER_OR_DIGIT.test(ch) || ch === '_' || ch === '-' || ch === '.').join('')

  if (sanitized === '') {
    // 旧版此处会由 XmlDocument.CreateElement("") 抛 ArgumentException
    throw new Error(`属性名 ${JSON.stringify(name)} 清洗后为空，无法作为 XML 元素名`)
  }
  return sanitized
}

function toXmlElement(name: string, node: JsonNode): XmlElement {
  switch (node.kind) {
    case 'object':
      return {
        name,
        children: node.members.map((member) => toXmlElement(sanitizeXmlName(member.name), member.value)),
        text: null,
      }
    case 'array':
      return {
        name,
        children: node.items.map((item) => toXmlElement('Item', item)),
        text: null,
      }
    case 'string':
      return { name, children: [], text: node.value }
    case 'number':
      return { name, children: [], text: node.raw }
    case 'boolean':
      return { name, children: [], text: node.value ? 'true' : 'false' }
    case 'null':
      return { name, children: [], text: '' }
  }
}

function escapeXmlText(text: string): string {
  // NewLineHandling.Replace：文本里的换行统一成 CRLF
  return text
    .replace(/\r\n|\r|\n/g, CRLF)
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
}

function writeCompact(element: XmlElement): string {
  if (element.children.length > 0) {
    return `<${element.name}>${element.children.map(writeCompact).join('')}</${element.name}>`
  }
  if (element.text === null) {
    // 从未设置过 InnerText（空对象 / 空数组）→ 自闭合
    return `<${element.name} />`
  }
  // 设置过 InnerText（哪怕是空串，如 null 值）→ 会有文本节点，写成成对标签
  return `<${element.name}>${escapeXmlText(element.text)}</${element.name}>`
}

function isWellFormed(element: XmlElement): boolean {
  if (!XML_NAME.test(element.name)) {
    return false
  }
  return element.children.every(isWellFormed)
}

function prettyPrint(element: XmlElement, depth: number): string {
  const pad = '    '.repeat(depth)

  if (element.children.length === 0) {
    return element.text === null
      ? `${pad}<${element.name} />`
      : `${pad}<${element.name}>${escapeXmlText(element.text)}</${element.name}>`
  }

  const inner = element.children.map((child) => prettyPrint(child, depth + 1)).join(CRLF)
  return `${pad}<${element.name}>${CRLF}${inner}${CRLF}${pad}</${element.name}>`
}

/**
 * 生成 XML。
 * 旧版流程是「先 XmlDocument.OuterXml，再 XmlWriter 美化」，其中美化那步**失败会被吞掉**、
 * 原样返回紧凑串 —— 所以根元素名非法时（如 `1Bad`）会输出未格式化的单行 XML。这里照搬。
 */
function generateXml(root: JsonNode, rootName: string): string {
  const element = toXmlElement(rootName, root)
  const declaration = '<?xml version="1.0" encoding="UTF-8"?>'

  if (!isWellFormed(element)) {
    return declaration + writeCompact(element)
  }
  return `${declaration}${CRLF}${prettyPrint(element, 0)}`
}

/* -------------------------------------------------------------------------- */
/* 入口                                                                        */
/* -------------------------------------------------------------------------- */

/**
 * 把 JSON 文本转换为目标语言的实体类代码。
 *
 * @throws {JsonParseError} JSON 语法错误
 * @throws {Error} 根节点不是对象（代码生成器需要），或 XML 元素名无法清洗
 */
export function convertJsonToCode(
  json: string,
  language: TargetLanguage,
  options: ConvertOptions,
): string {
  const root = parseJson(json)

  if (language === 'xml') {
    return generateXml(root, options.className)
  }

  if (root.kind !== 'object') {
    // 旧版是 obj.EnumerateObject() 抛 InvalidOperationException；换成可读文案
    throw new Error('根节点必须是 JSON 对象（数组或标量无法生成实体类）')
  }

  const profile = CLASS_PROFILES[language]
  const classes: ClassSpec[] = []
  buildClass(root, options.className, classes, profile)

  return profile.assemble(classes.map(profile.classBlock), options.className, options.nameSpace)
}

/** 旧版页面里的示例数据 */
export const DEMO_JSON = `{
  "id": 1,
  "name": "张三",
  "age": 25,
  "email": "zhangsan@example.com",
  "isActive": true,
  "address": {
    "street": "北京市朝阳区",
    "city": "北京",
    "zipCode": "100000"
  },
  "hobbies": ["读书", "游泳", "编程"],
  "scores": [85, 92, 78]
}`

export const DEFAULT_CLASS_NAME = 'RootObject'
export const DEFAULT_NAME_SPACE = 'Yuandl.ToolsApp.Models'
