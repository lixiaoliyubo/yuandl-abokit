/**
 * CSS 格式化 / 压缩
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Yuandl.Extensions/Helpers/CssPageHelper.cs`（约 100 行纯正则）。
 *
 * 这一批是**逐字符照搬**：正则、替换串、连执行顺序都保持一致，
 * 因此输出与旧实现**逐字节相同**（用 `tools/oracle-css/` 的基准验证）。
 * 几处看着像笔误的地方也照搬了，见下面的注释 —— 它们同样影响输出。
 *
 * ## .NET ↔ JS 正则的两处关键差异（移植时必须补上）
 *
 * 1. **`Regex.Replace` 默认替换全部匹配，而 JS `String.replace` 不带 `g` 时只替换第一个**
 *    —— 所有模式都必须加 `g` 标志；
 * 2. **`Regex` 无 `IgnoreCase` 时大小写敏感**，对应 JS 不加 `i`；唯一需要 `i` 的是关键词小写化那条。
 *
 * 另外 `\s` 在两边都包含 Unicode 空白（含 NBSP），行为一致。
 */

/** 属性名小写化用的模式（`RegexOptions.IgnoreCase` → JS 的 `i` 标志） */
const PROPERTY_PATTERN = /([\s{};])([a-z-]+)(\s*):/gi

/** 移除块注释 */
const BLOCK_COMMENT = /\/\*(.|\n)*?\*\//g

function lowerCasePropertyNames(css: string): string {
  return css.replace(PROPERTY_PATTERN, (match) => match.toLowerCase())
}

/**
 * 美化格式化（对应 `CssPageHelper.Format`）。
 *
 * 注意：缩进恒为 **一个制表符**，旧版没有任何"缩进宽度"选项。
 */
export function formatCss(
  input: string,
  removeComments: boolean,
  isHorizontal: boolean,
  toLowerCase: boolean,
): string {
  if (input === null || input === undefined) {
    return ''
  }

  let css = input

  // 去掉记号两侧的空白
  css = css.replace(/\s*([{}:;,])\s*/g, '$1')

  // 连续分号合一
  css = css.replace(/;\s*;/g, ';')

  // `,xxx{` 这种空选择器组直接并成 `{`
  css = css.replace(/,[\s.#\d]*\{/g, '{')

  // 左花括号后换行 + 缩进；右花括号换行
  css = css.replace(/([^\s])\{([^\s])/g, '$1 {\n\t$2')
  css = css.replace(/([^\s])\}([^\n]*)/g, '$1\n}\n$2')

  // 分号后换行 + 缩进
  css = css.replace(/([^\s]);([^\s}])/g, '$1;\n\t$2')

  if (removeComments) {
    // 注释换成"换行 + 缩进"（保留一个占位，不是直接删掉）
    css = css.replace(BLOCK_COMMENT, '\r\n\t')
  }

  if (isHorizontal) {
    // 横向排列：去掉所有换行与制表符，只在 `}` 后换行
    css = css.replace(/(\r|\n|\t)/g, '')
    css = css.replace(/(})/g, '$1\r\n')
  }

  if (toLowerCase) {
    css = lowerCasePropertyNames(css)
  }

  return css
}

/**
 * 压缩（对应 `CssPageHelper.Pack`）。
 *
 * ⚠️ 旧实现**第一步就无条件删掉了所有块注释**，末尾那个 `if (removeComments)`
 * 因此是死代码 —— 也就是说 `removeComments` 传 false 也照样删注释。这里照搬。
 */
export function packCss(input: string, toLowerCase: boolean, removeComments: boolean): string {
  if (input === null || input === undefined) {
    return ''
  }

  let css = input

  css = css.replace(BLOCK_COMMENT, '')
  css = css.replace(/\s*([{}:;,])\s*/g, '$1')
  css = css.replace(/,[\s.#\d]*\{/g, '{')
  css = css.replace(/;\s*;/g, ';')
  css = css.replace(/;\s*}/g, '}')
  css = css.replace(/([^\s])\{([^\s])/g, '$1{$2')
  // ⚠️ `[^\n]s*` 看着像 `[^\n]*` 的笔误（`s` 少了反斜杠），但它确实影响输出，照搬
  css = css.replace(/([^\s])\}([^\n]s*)/g, '$1}\n$2')
  css = css.replace(/\t/g, ' ')
  // ⚠️ 这条是"把空格换成空格"的空操作，旧实现里就有，删掉不影响结果，保留以示对照
  css = css.replace(/ /g, ' ')

  if (toLowerCase) {
    css = lowerCasePropertyNames(css)
  }

  if (removeComments) {
    css = css.replace(BLOCK_COMMENT, '')
  }

  return css
}

/**
 * 完全压缩（对应 `CssPageHelper.PackAdv`）。
 *
 * 最后一步用 `^\s*(\S+(\s+\S+)*)\s*$` 取"去掉首尾空白后的整段内容"；
 * 若整段只有空白则匹配失败、返回空串。
 */
export function packAdvCss(input: string): string {
  let css = input

  css = css.replace(BLOCK_COMMENT, '')
  css = css.replace(/\s*([{}:;,])\s*/g, '$1')
  css = css.replace(/,[\s.#\d]*\{/g, '{')
  css = css.replace(/;\s*;/g, ';')

  // 对应 .NET 的 Regex.Match（只取第一个匹配）→ JS 用非全局正则
  const match = /^\s*(\S+(\s+\S+)*)\s*$/.exec(css)
  return match ? match[1] : ''
}
