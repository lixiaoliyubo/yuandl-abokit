/**
 * JS / TS / JSON 格式化 —— Prettier 浏览器端封装
 * 用 `prettier/standalone` + babel / estree 插件，纯前端完成格式化，不触系统边界。
 *
 * ## 为什么选 Prettier 而不是 js-beautify
 * · 语义正确：按 AST 重排，不会像 token 级美化器那样把正则/模板串/ASI 边界改坏；
 * · 有语法校验：语法错误会带行列号与代码帧，工具页可以就地提示，而不是输出一坨
 *   看似格式化成功的坏代码；
 * · 多语言一套配置：JS / JSX / TS / TSX / JSON 只换 parser（`babel-ts` 由 babel 插件
 *   提供，无需再拉 ~3MB 的 typescript 插件）。
 *
 * ## 体积
 * standalone 84KB + babel 312KB + estree 208KB（未压缩）。
 * 🔴 全部**动态 import**（`formatJs` 首次调用时加载，之后走模块缓存）——
 *    静态引的话这 ~600KB 会打进 JsFormatView 页面 chunk，页面打开就要等它；
 *    动态引后页面骨架秒开，解析器只在真正点「格式化」时拉取。
 */
import type { Options } from 'prettier'

/** 支持的语法解析器。 */
export type JsParser = 'babel' | 'babel-ts' | 'json'

/** 解析器元信息（供页面下拉展示）。 */
/**
 * 可选解析器。
 *
 * 🔴 `hint` 存的是**词条 key**（不是文案）—— 中文/英文由页面用 `t()` 取，
 *    这样两种语言不会各写一份、也不可能漏改一边。
 *    `label` 是语言名（JavaScript / TypeScript / JSON），属于技术名词，不翻译。
 */
export const JS_PARSERS: { value: JsParser; label: string; hintKey: string }[] = [
  { value: 'babel', label: 'JavaScript', hintKey: 'pages.jsFormat.parserBabelHint' },
  { value: 'babel-ts', label: 'TypeScript', hintKey: 'pages.jsFormat.parserTsHint' },
  { value: 'json', label: 'JSON', hintKey: 'pages.jsFormat.parserJsonHint' },
]

/** 尾逗号策略。 */
export type TrailingComma = 'none' | 'es5' | 'all'

/** 格式化选项。 */
export interface JsFormatOptions {
  /** 解析器：`babel` 处理 JS/JSX，`babel-ts` 处理 TS/TSX，`json` 处理 JSON */
  parser: JsParser
  /** 缩进宽度（useTabs 为真时表示制表符宽度） */
  indent: number
  /** 用制表符缩进 */
  useTabs: boolean
  /** 语句末尾加分号 */
  semi: boolean
  /** 字符串用单引号 */
  singleQuote: boolean
  /** 每行最大宽度（超过则换行） */
  printWidth: number
  /** 尾逗号 */
  trailingComma: TrailingComma
}

/** 默认选项：与 Prettier 默认对齐，仅缩进按国内习惯默认 2 空格。 */
export const DEFAULT_JS_FORMAT_OPTIONS: JsFormatOptions = {
  parser: 'babel',
  indent: 2,
  useTabs: false,
  semi: true,
  singleQuote: true,
  printWidth: 100,
  trailingComma: 'es5',
}

/**
 * 单文件体积上限（字符数）。
 * Prettier 在超大压缩包上会明显卡住主线程，宁可直接提示，也不让页面假死。
 */
const MAX_CHARS = 2_000_000

/** 格式化失败的结构化信息（页面据此渲染行列 + 代码帧）。 */
export interface JsFormatErrorInfo {
  /** 错误摘要（Prettier 原文，通常是英文语法提示） */
  message: string
  /** 出错行号，1 基；解析器不给位置时为空 */
  line?: number
  /** 出错列号，1 基 */
  column?: number
  /** 带上下文与 `>` 指示符的代码帧文本，用于在详情里直接定位 */
  codeFrame?: string
}

/** 带行列信息的格式化异常。 */
export class JsFormatError extends Error {
  readonly info: JsFormatErrorInfo

  constructor(info: JsFormatErrorInfo) {
    super(info.message)
    this.name = 'JsFormatError'
    this.info = info
  }
}

/**
 * 按文件扩展名推断解析器（拖入文件 / 打开文件时用）。
 * @returns 无法判断时返回 null（调用方保留用户当前选择）
 */
export function detectParser(fileName: string): JsParser | null {
  const lower = fileName.toLowerCase()
  if (lower.endsWith('.ts') || lower.endsWith('.tsx') || lower.endsWith('.mts') || lower.endsWith('.cts')) {
    return 'babel-ts'
  }
  if (lower.endsWith('.json') || lower.endsWith('.jsonc')) {
    return 'json'
  }
  if (
    lower.endsWith('.js') ||
    lower.endsWith('.mjs') ||
    lower.endsWith('.cjs') ||
    lower.endsWith('.jsx')
  ) {
    return 'babel'
  }
  return null
}

/** Prettier 抛出的 SyntaxError 上挂的位置信息（Prettier 3 未在类型里声明）。 */
interface PrettierSyntaxError extends Error {
  /** Prettier 挂上的出错位置（行列均为 1 基） */
  loc?: { start?: { line?: number; column?: number } }
  /** Prettier 生成的代码帧，含出错行的上下文 */
  codeFrame?: string
}

/** 转换为格式化错误。 */
function toFormatError(cause: unknown): JsFormatError {
  if (cause instanceof JsFormatError) {
    return cause
  }
  if (cause instanceof Error) {
    const syntax = cause as PrettierSyntaxError
    const line = syntax.loc?.start?.line
    const column = syntax.loc?.start?.column
    // Prettier 的 message 首行形如 "Unexpected token (3:5)"，行列已单独取到则去掉尾巴
    const raw = syntax.message.split('\n')[0].replace(/\s*\(\d+:\d+\)\s*$/, '')
    return new JsFormatError({
      message: raw || '语法解析失败',
      line,
      column,
      codeFrame: syntax.codeFrame,
    })
  }
  return new JsFormatError({ message: String(cause) })
}

/**
 * 格式化源码。
 *
 * @throws {JsFormatError} 语法错误 / 超出体积上限时抛出，`info` 里带行列与代码帧。
 */
export async function formatJs(code: string, options: JsFormatOptions): Promise<string> {
  if (code.length > MAX_CHARS) {
    throw new JsFormatError({
      message: `内容超过 ${Math.round(MAX_CHARS / 10_000)} 万字符，为避免页面卡死已停止格式化，请分段处理`,
    })
  }

  const [{ format }, babelPlugin, estreePlugin] = await Promise.all([
    import('prettier/standalone'),
    import('prettier/plugins/babel'),
    import('prettier/plugins/estree'),
  ])

  const prettierOptions: Options = {
    parser: options.parser,
    plugins: [babelPlugin, estreePlugin],
    tabWidth: options.indent,
    useTabs: options.useTabs,
    semi: options.semi,
    singleQuote: options.singleQuote,
    printWidth: options.printWidth,
    trailingComma: options.trailingComma,
    // JSON 不支持尾逗号/引号风格，交给 Prettier 自行忽略
    endOfLine: 'lf',
  }

  try {
    // Prettier 3 输出末尾恒有一个换行，页面里去掉，避免多出一行空白
    return (await format(code, prettierOptions)).replace(/\n$/, '')
  } catch (cause: unknown) {
    throw toFormatError(cause)
  }
}
