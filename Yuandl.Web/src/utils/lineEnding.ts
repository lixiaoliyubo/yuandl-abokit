/**
 * 换行符检测与统一（清单 ⑧.68）
 * ----------------------------------------------------------------------------
 * 纯逻辑模块，不碰界面也不碰宿主：换行符是**文本层面**的事，
 * 与字符编码（`utils/encoding.ts`）正交 —— 混在一起会让两个功能互相牵制
 * （转码要按字节走、换行要按字符走）。
 *
 * 三种换行：
 * - `crlf`（`\r\n`，Windows / HTTP 头 / 绝大多数编辑器默认）
 * - `lf`（`\n`，Unix / macOS / Git 仓库里保存的形态）
 * - `cr`（`\r`，经典 Mac / 老式打字机，只在极老文件里出现）
 *
 * 🔴 混排文件（同一份里既有 CRLF 又有 LF）是「Git 里 diff 满屏、脚本报
 *    `bad interpreter: /bin/bash^M`」的直接原因，本模块先如实统计再统一。
 *
 * 🔴 本模块**不产出界面文案**：`lineEndingLabelKey()` 只回词条 key，
 *    由视图 `t()` 取值（切语言立即生效）。
 */

/** 换行符形态 */
export type LineEndingKind = 'crlf' | 'lf' | 'cr'

/** 无换行时的占位形态 */
export type LineEndingDominant = LineEndingKind | 'none'

/** 检测结果 */
export interface LineEndingStats {
  /** `\r\n` 数量 */
  crlf: number
  /** 单独 `\n` 数量（前面不是 `\r`） */
  lf: number
  /** 单独 `\r` 数量（后面不是 `\n`） */
  cr: number
  /** 换行总数 */
  total: number
  /** 是否混排（同时存在两种以上） */
  mixed: boolean
  /** 占比最高的形态（无换行为 `none`） */
  dominant: LineEndingDominant
  /** 文本是否以换行结尾 */
  trailing: boolean
  /** 行数（空文本为 0） */
  lines: number
}

/** 空统计（空输入用） */
function emptyStats(): LineEndingStats {
  return {
    crlf: 0,
    lf: 0,
    cr: 0,
    total: 0,
    mixed: false,
    dominant: 'none',
    trailing: false,
    lines: 0,
  }
}

/**
 * 统计文本里的换行符。
 *
 * @param text 待检测文本
 */
export function inspectLineEndings(text: string): LineEndingStats {
  if (!text) return emptyStats()

  let crlf = 0
  let lf = 0
  let cr = 0

  for (let index = 0; index < text.length; index += 1) {
    const code = text.charCodeAt(index)
    if (code === 13) {
      // CR 后面跟 LF 才算一个 CRLF，否则是孤立的 CR（经典 Mac）
      if (text.charCodeAt(index + 1) === 10) {
        crlf += 1
        index += 1
      } else {
        cr += 1
      }
      continue
    }
    if (code === 10) lf += 1
  }

  const total = crlf + lf + cr
  const kinds = (crlf > 0 ? 1 : 0) + (lf > 0 ? 1 : 0) + (cr > 0 ? 1 : 0)
  const dominant: LineEndingDominant =
    total === 0 ? 'none' : crlf >= lf && crlf >= cr ? 'crlf' : lf >= cr ? 'lf' : 'cr'
  const trailing = text.endsWith('\n') || text.endsWith('\r')

  return {
    crlf,
    lf,
    cr,
    total,
    mixed: kinds > 1,
    dominant,
    trailing,
    // 以换行结尾时行数就等于换行数（最后一行的「空尾」不算一行）
    lines: total + (trailing ? 0 : 1),
  }
}

/** 形态 → 换行字符串 */
function eolOf(kind: LineEndingKind): string {
  if (kind === 'crlf') return '\r\n'
  if (kind === 'cr') return '\r'
  return '\n'
}

/**
 * 把文本的换行符统一为目标形态。
 *
 * @param text 原文
 * @param target 目标形态
 * @param addTrailing 末尾缺换行时是否补一个（默认**不补**：不擅自改动文件结尾语义）
 */
export function normalizeLineEndings(
  text: string,
  target: LineEndingKind,
  addTrailing = false,
): string {
  if (!text) return text

  // 先一律归到 LF（一次替换两种旧形态），再按目标展开 —— 分两步才能
  // 避免「CRLF 被先换成 LF 又被第二次替换吃掉」这类顺序坑
  let normalized = text.replace(/\r\n/g, '\n').replace(/\r/g, '\n')
  if (addTrailing && !normalized.endsWith('\n')) normalized += '\n'

  const eol = eolOf(target)
  return eol === '\n' ? normalized : normalized.replace(/\n/g, eol)
}

/**
 * 统计「还需要转换多少处换行」。
 *
 * 用来告诉用户「这次统一实际改了什么」，否则统一完看不出差别（尤其文本很长时）。
 *
 * @param stats 统一前的统计
 * @param target 目标形态
 */
export function countConverted(stats: LineEndingStats, target: LineEndingKind): number {
  const already = target === 'crlf' ? stats.crlf : target === 'lf' ? stats.lf : stats.cr
  return stats.total - already
}

/** 形态 → 词条 key（视图 `t()` 取值） */
export function lineEndingLabelKey(kind: LineEndingDominant): string {
  return `pages.encodingFix.le.kind.${kind}`
}
