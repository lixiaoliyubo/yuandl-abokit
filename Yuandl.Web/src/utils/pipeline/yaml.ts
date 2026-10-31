/**
 * YAML 拼装工具 —— 手写行拼接的公共底板（不引 js-yaml）。
 * ---------------------------------------------------------------------------
 * 为什么不用序列化库：生成的配置是**给人读、给人改**的，注释、空行、步骤顺序
 * 都是交付物的一部分，结构化序列化会把这些全部抹掉，还会把 `${{ }}` 之类的
 * 模板表达式加引号。
 *
 * 🔴 因此缩进必须由各 emitter 自己负责：工具只提供「按层加空格」和「标量何时
 *    必须加引号」两个判断，不做自动排版。
 */

/** 给每行加缩进（空行保持空，避免产生只有空格的行） */
export function pad(lines: string[], spaces: number): string[] {
  const prefix = ' '.repeat(spaces)
  return lines.map((line) => (line ? prefix + line : line))
}

/** 单引号包裹的标量（YAML 单引号内 `\` `$` `{{` 全是字面量，只需翻倍单引号） */
export function quote(value: string): string {
  return `'${value.replace(/'/g, "''")}'`
}

/**
 * 需要引号时用单引号包裹，否则原样输出。
 * 判定依据：YAML plain scalar 不能以指示符开头、不能含 `: ` 或 ` #`、
 * 首尾不能有空白、不能含会破坏解析的单引号。
 */
export function scalar(value: string, force = false): string {
  const text = value ?? ''
  const needs =
    force ||
    text === '' ||
    text !== text.trim() ||
    /^[-?:,[\]{}#&*!|>'"%@`]/.test(text) ||
    /: | #|\t/.test(text) ||
    text.includes("'") ||
    /^(true|false|yes|no|on|off|null|~)$/i.test(text)
  return needs ? quote(text) : text
}

/** 生成 YAML 序列项（`- 命令`），必要时整体加单引号 */
export function cmdLine(line: string): string {
  return `- ${scalar(line)}`
}

/** 逗号（或换行）分隔的列表 → 去空、去重、保序的数组 */
export function splitList(input: string, fallback: string[] = []): string[] {
  const seen = new Set<string>()
  const out: string[] = []
  for (const part of (input || '').split(/[,\n]/)) {
    const value = part.trim()
    if (!value || seen.has(value)) continue
    seen.add(value)
    out.push(value)
  }
  return out.length > 0 ? out : fallback
}

/** 任意名称 → kebab-case（流水线 ID / 产物名用） */
export function slug(input: string): string {
  return (
    (input || '')
      .trim()
      .toLowerCase()
      .replace(/[^a-z0-9]+/g, '-')
      .replace(/^-+|-+$/g, '') || 'app'
  )
}

/** 多行文本 → YAML 块标量（`|` 之后的缩进内容），空行保留 */
export function blockScalarLines(indent: number, text: string): string[] {
  const prefix = ' '.repeat(indent)
  return (text || '')
    .split('\n')
    .map((line) => (line ? prefix + line : line))
}

/** 去掉多余空行（连续 2 个以上空行压成 1 个），并在末尾补一个换行 */
export function tidy(lines: string[]): string {
  return `${lines.join('\n').replace(/\n{3,}/g, '\n\n').replace(/\s+$/, '')}\n`
}

/**
 * 注释分隔块（生成文件头用）。
 * @param title 主标题
 * @param details 副标题行
 */
export function headerBlock(title: string, details: string[]): string[] {
  const bar = '# ' + '='.repeat(76)
  return [bar, `# ${title}`, ...details.map((line) => `# ${line}`), bar, '']
}
