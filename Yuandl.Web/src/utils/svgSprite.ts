/**
 * SVG 精灵图（sprite）生成（#59）—— 纯函数，不引第三方依赖。
 *
 * 只做三件事：**校验 → 抽取 → 重组**。
 * 1. 校验：根节点必须是 `<svg>`，且不能带脚本/事件属性（精灵图会被插入到页面里，
 *    一处恶意属性就是一条 XSS 入口）；
 * 2. 抽取：取 `viewBox`（缺失时退 `width` / `height`）与内部内容；
 * 3. 重组：一层 `<symbol id="...">`，由 `<use href="#id">` 引用。
 *
 * 🔴 为什么不用 `npm create` 式的 DOM 解析：本模块同时要在 Node 里跑真跑断言，
 *    依赖 `DOMParser` 会把校验路径绑死在浏览器上。SVG 根节点结构简单，
 *    轻量扫描足够，且能做「不合法就明确报错」而不是静默产出坏 sprite。
 */

/** 单个输入图标 */
export interface SvgIconInput {
  /** 原始文件名（用于派生 symbol id 与报错定位） */
  name: string
  /** SVG 源码 */
  source: string
}

/** 解析成功的图标 */
export interface SvgIcon {
  /** symbol id（含前缀，唯一） */
  id: string
  /** 原始文件名 */
  name: string
  /** 视框 */
  viewBox: string
  /** symbol 内部内容 */
  content: string
  /** 原始字节数（UTF-8 估算） */
  bytes: number
  /** 与哪个图标内容重复（重复项不进入输出） */
  duplicateOf?: string
}

/** 解析失败项 */
export interface SvgIconError {
  /** 原始文件名 */
  name: string
  /** 失败原因（机器可读标识，展示文案由页面翻译） */
  reason: 'empty' | 'notSvg' | 'unsafe' | 'noViewBox'
}

/** 生成选项 */
export interface SpriteOptions {
  /** symbol id 前缀，默认 `icon-` */
  prefix: string
  /** 移除硬编码 fill / stroke，改由 currentColor 继承 */
  stripColor: boolean
}

/** 生成结果 */
export interface SpriteResult {
  /** 去重后进入输出的图标 */
  icons: SvgIcon[]
  /** 重复项 */
  duplicates: SvgIcon[]
  /** 失败项 */
  errors: SvgIconError[]
  /** HTML 片段（`<svg>` 内嵌 `<symbol>`） */
  html: string
  /** Vue 单文件组件源码 */
  vue: string
}

/** 打开根标签：第一个 `<svg` 到其 `>` */
const ROOT_OPEN = /<svg\b([^>]*)>/i

/**
 * 读取某个属性值。
 * @param attrs 属性串
 * @param name 属性名
 * @returns 属性值；不存在返回空串
 */
function readAttr(attrs: string, name: string): string {
  const match = new RegExp(`\\b${name}\\s*=\\s*("([^"]*)"|'([^']*)')`, 'i').exec(attrs)
  if (!match) {
    return ''
  }
  return (match[2] ?? match[3] ?? '').trim()
}

/**
 * 把文件名转成合法的 symbol id（小写、仅保留字母数字与连字符）。
 * @param name 原始文件名
 * @param prefix 前缀
 * @returns 规整后的 id（可能为空串，由调用方补默认名）
 */
export function toSymbolId(name: string, prefix: string): string {
  const base = name
    .replace(/\.svg$/i, '')
    // 先按非字母数字切段，再拼回去：`arrow_left` / `arrow left` / `Arrow.Left` 都变成 arrow-left
    .replace(/[^a-zA-Z0-9]+/g, '-')
    .replace(/^-+|-+$/g, '')
    .toLowerCase()

  return `${prefix}${base || 'icon'}`
}

/**
 * 移除脚本与事件属性等不安全内容。
 * @param source SVG 源码
 * @returns 清理后的源码
 */
function stripUnsafe(source: string): string {
  return source
    .replace(/<script\b[\s\S]*?<\/script>/gi, '')
    .replace(/\son[a-z]+\s*=\s*("[^"]*"|'[^']*')/gi, '')
    .replace(/(xlink:href|href)\s*=\s*("javascript:[^"]*"|'javascript:[^']*')/gi, '')
}

/**
 * 是否仍含不安全内容（脚本、事件属性、javascript 协议）。
 * @param source SVG 源码
 * @returns 命中任一危险模式时为 `true`
 */
function hasUnsafe(source: string): boolean {
  return (
    /<script\b/i.test(source) ||
    /\son[a-z]+\s*=/i.test(source) ||
    /("javascript:|'javascript:)/i.test(source)
  )
}

/**
 * 去掉硬编码的填充/描边色，保留 `none`（`fill="none"` 是形状语义，不是颜色）。
 * @param content symbol 内容
 * @returns 处理后的内容
 */
function stripColors(content: string): string {
  return content
    .replace(/\sfill\s*=\s*("[^"]*"|'[^']*')/gi, (whole, value: string) => {
      const raw = value.slice(1, -1).trim().toLowerCase()
      return raw === 'none' || raw === 'currentcolor' ? whole : ''
    })
    .replace(/\sstroke\s*=\s*("[^"]*"|'[^']*')/gi, (whole, value: string) => {
      const raw = value.slice(1, -1).trim().toLowerCase()
      return raw === 'none' ? whole : ''
    })
}

/**
 * 压缩标签之间的空白，去掉 XML 声明 / 注释 / doctype。
 * @param content 内容
 * @returns 压缩后的内容
 */
function normalize(content: string): string {
  return content
    .replace(/<\?xml[\s\S]*?\?>/gi, '')
    .replace(/<!DOCTYPE[\s\S]*?>/gi, '')
    .replace(/<!--[\s\S]*?-->/g, '')
    .replace(/>\s+</g, '><')
    .trim()
}

/**
 * FNV-1a 32 位哈希（去重用，不要求抗碰撞）。
 * @param text 文本
 * @returns 8 位十六进制串
 */
function hashText(text: string): string {
  let hash = 0x811c9dc5
  for (let index = 0; index < text.length; index += 1) {
    hash ^= text.charCodeAt(index)
    hash = Math.imul(hash, 0x01000193) >>> 0
  }
  return hash.toString(16).padStart(8, '0')
}

/**
 * 解析单个 SVG。
 * @param input 输入（文件名 + 源码）
 * @param prefix id 前缀
 * @param stripColor 是否移除硬编码颜色
 * @returns 成功返回图标，失败返回原因
 */
export function parseSvgIcon(
  input: SvgIconInput,
  prefix: string,
  stripColor: boolean,
): SvgIcon | SvgIconError {
  const source = input.source.trim()
  if (source === '') {
    return { name: input.name, reason: 'empty' }
  }

  if (hasUnsafe(source)) {
    return { name: input.name, reason: 'unsafe' }
  }

  const open = ROOT_OPEN.exec(source)
  if (!open) {
    return { name: input.name, reason: 'notSvg' }
  }

  const attrs = open[1] ?? ''
  const startIndex = open.index + open[0].length
  const endIndex = source.toLowerCase().lastIndexOf('</svg>')
  if (endIndex < startIndex) {
    return { name: input.name, reason: 'notSvg' }
  }

  let viewBox = readAttr(attrs, 'viewBox')
  if (viewBox === '') {
    // 只有宽高没有 viewBox 的图标仍可显示：按像素尺寸补一个等价视框
    const width = Number.parseFloat(readAttr(attrs, 'width'))
    const height = Number.parseFloat(readAttr(attrs, 'height'))
    if (Number.isFinite(width) && Number.isFinite(height) && width > 0 && height > 0) {
      viewBox = `0 0 ${width} ${height}`
    } else {
      return { name: input.name, reason: 'noViewBox' }
    }
  }

  let content = normalize(source.slice(startIndex, endIndex))
  content = stripUnsafe(content)
  if (stripColor) {
    content = stripColors(content)
  }

  return {
    id: toSymbolId(input.name, prefix),
    name: input.name,
    viewBox,
    content,
    bytes: new TextEncoder().encode(source).length,
  }
}

/**
 * 判断解析结果是否为失败项。
 * @param value 解析结果
 * @returns 失败项时为 `true`
 */
function isError(value: SvgIcon | SvgIconError): value is SvgIconError {
  return (value as SvgIconError).reason !== undefined
}

/**
 * 给整块内容统一缩进。
 * @param text 内容
 * @param spaces 缩进空格数
 * @returns 缩进后的内容
 */
function indent(text: string, spaces: number): string {
  const pad = ' '.repeat(spaces)
  return text
    .split('\n')
    .map((line) => (line.trim() === '' ? line : `${pad}${line}`))
    .join('\n')
}

/**
 * 生成精灵图。
 * @param inputs 输入图标列表
 * @param options 生成选项
 * @returns 图标、重复项、失败项与两种输出格式
 */
export function buildSprite(inputs: SvgIconInput[], options: SpriteOptions): SpriteResult {
  const icons: SvgIcon[] = []
  const duplicates: SvgIcon[] = []
  const errors: SvgIconError[] = []
  const usedIds = new Set<string>()
  const byHash = new Map<string, string>()

  for (const input of inputs) {
    const parsed = parseSvgIcon(input, options.prefix, options.stripColor)
    if (isError(parsed)) {
      errors.push(parsed)
      continue
    }

    const hash = hashText(`${parsed.viewBox}|${parsed.content}`)
    const existing = byHash.get(hash)
    if (existing) {
      duplicates.push({ ...parsed, duplicateOf: existing })
      continue
    }

    // id 冲突（不同文件同名）时追加序号，避免后一个覆盖前一个
    let id = parsed.id
    let suffix = 2
    while (usedIds.has(id)) {
      id = `${parsed.id}-${suffix}`
      suffix += 1
    }
    usedIds.add(id)
    byHash.set(hash, id)

    icons.push({ ...parsed, id })
  }

  // 每个 symbol 缩进两格；Vue 版本整体再缩两格（要落在 <template> 内）
  const symbolBlocks = icons.map((icon) =>
    indent(
      `<symbol id="${icon.id}" viewBox="${icon.viewBox}">\n${indent(icon.content, 2)}\n</symbol>`,
      2,
    ),
  )
  const htmlBody = symbolBlocks.length === 0 ? '' : `\n${symbolBlocks.join('\n')}\n`
  const vueBody = symbolBlocks.length === 0 ? '' : `\n${symbolBlocks.map((block) => indent(block, 2)).join('\n')}\n`

  const open = '<svg xmlns="http://www.w3.org/2000/svg" style="display:none" aria-hidden="true">'
  const html = `${open}${htmlBody}</svg>`

  const vue = [
    '<template>',
    '  <!-- 图标精灵：用 <svg><use href="#icon-xxx" /></svg> 引用 -->',
    `  ${open}${vueBody}  </svg>`,
    '</template>',
    '',
  ].join('\n')

  return { icons, duplicates, errors, html, vue }
}
