/**
 * Cron 表达式解析
 * ----------------------------------------------------------------------------
 * 库选择：
 *
 * - **描述**：`cronstrue` —— `CronExpressionDescriptor` 的 JS 原版；
 * - **下次执行时间**：`cron-parser`。
 *
 * ## 行为要点
 *
 * 1. **描述文案**。`cronstrue` 3.x 的中文译文更完整（`在上午 12:00, 限每月 1 号`）。
 * 2. **不支持 `W`（最近工作日）**：`cron-parser` 认不了 `15W`，会报错。
 *    该语法冷门，遇到就明确报错、不静默给错结果。
 * 3. **格式校验更宽松也更正确**（见下文「日期格式串」）。
 * 4. **错误信息更准确**：区分"cron 写错"与"输出日期时间格式无效"两类失败。
 *
 * ## 日期格式串
 *
 * 用户填 **.NET 自定义日期格式串**（默认 `yyyy-MM-dd ddd HH:mm:ss`）。
 * 「`ToString(InvariantCulture)` 再 `DateTime.Parse(InvariantCulture)`」的往返校验
 * **过度严格且不规律**：`yyyyMMddHHmmss` 这种完全合法的 .NET 格式会被误判无效
 * （因为 `20261009203849` 解析不成日期），而 `1-2-3` 这种无意义输入反而通过。
 *
 * 这里改为**按 .NET 自定义格式记号表校验**：所有字母记号都能识别即有效，
 * 误杀的合法格式会被接受。
 *
 * ### 标准格式说明符（单字符）
 *
 * .NET 里**单字符**格式串走标准说明符路径（`d/D/g/G/t/T/o/s/u/R/y` 等），空串等价于 `G`。
 * 这里一并支持，输出按 **zh-CN 文化**。⚠️ 这些输出是
 * **文化相关**的：本实现固定按 zh-CN 处理。
 */

import cronstrue from 'cronstrue'
// 只注册用得到的 zh_CN 语言包（i18n 全量构建约 196 kB，按需只要 5 kB）
import 'cronstrue/locales/zh_CN.js'
import { CronExpressionParser } from 'cron-parser'
import { getLocale } from '@/locales'

export interface CronParseResult {
  readonly ok: boolean
  /** 人类可读描述（中文） */
  readonly description: string
  /** 下次执行时间，逐行 */
  readonly schedule: string
  /** 失败原因；成功时为空串 */
  readonly error: string
}

const WEEKDAY_SHORT = ['周日', '周一', '周二', '周三', '周四', '周五', '周六']
const WEEKDAY_LONG = ['星期日', '星期一', '星期二', '星期三', '星期四', '星期五', '星期六']
/** zh-CN 的 `MMMM`：一月…十二月 */
const MONTH_NAME_CN = ['一', '二', '三', '四', '五', '六', '七', '八', '九', '十', '十一', '十二']
/** `R` 说明符用的英文缩写 */
const WEEKDAY_ABBR_EN = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat']
const MONTH_ABBR_EN = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec']
/** en-US 的 `MMMM` 完整月名 */
const MONTH_NAME_EN = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December']
/** en-US 的 `dddd` 完整周名 */
const WEEKDAY_FULL_EN = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday']

/** 当前语言是否英文（日期记号 / cronstrue 描述按语言分支） */
function isEn(): boolean {
  return getLocale() === 'en-US'
}

const pad = (value: number, width: number): string => String(value).padStart(width, '0')
const p2 = (value: number): string => pad(value, 2)

/* -------------------------------------------------------------------------- */
/* .NET 自定义日期格式串                                                       */
/* -------------------------------------------------------------------------- */

/** 格式串里的一段：字面量或一个日期记号 */
type FormatToken = { kind: 'literal'; text: string } | { kind: 'field'; token: string }

/** 记号表（长的优先，与 .NET 的贪心吸收一致） */
const FIELD_TOKENS =
  /^(yyyy|yyy|yy|y|MMMM|MMM|MM|M|dddd|ddd|dd|d|HH|H|hh|h|mm|m|ss|s|FFFFFFF|FFFFFF|FFFFF|FFFF|FFF|FF|F|fffffff|ffffff|fffff|ffff|fff|ff|f|tt|t|zzz|zz|z|K)/

/** 单字符标准说明符（`U` 在 .NET 的 `DateTimeOffset.ToString` 上会抛异常，单列） */
const STANDARD_SPECIFIERS = new Set([
  'd', 'D', 'f', 'F', 'g', 'G', 'm', 'M', 'o', 'O', 'r', 'R', 's', 't', 'T', 'u', 'U', 'y', 'Y',
])

/**
 * 逐个解析格式串。无法识别的字符按 .NET 规则**原样输出**（退化为字面量）。
 */
function tokenizeFormat(format: string): FormatToken[] {
  const tokens: FormatToken[] = []
  let i = 0

  while (i < format.length) {
    const ch = format[i]

    // 转义：\x 原样输出一个字符
    if (ch === '\\') {
      tokens.push({ kind: 'literal', text: format[i + 1] ?? '' })
      i += 2
      continue
    }

    // 引号包裹的字面量
    if (ch === "'" || ch === '"') {
      const end = format.indexOf(ch, i + 1)
      if (end < 0) {
        throw new Error('日期格式中存在未闭合的引号')
      }
      tokens.push({ kind: 'literal', text: format.slice(i + 1, end) })
      i = end + 1
      continue
    }

    // 非字母记号原样输出（`: / - . 空格 年月日` 等）
    if (!/[A-Za-z]/.test(ch)) {
      let text = ''
      while (i < format.length && !/[A-Za-z]/.test(format[i])) {
        text += format[i]
        i += 1
      }
      tokens.push({ kind: 'literal', text })
      continue
    }

    const match = FIELD_TOKENS.exec(format.slice(i))
    if (!match) {
      // .NET 的规则：无法识别的字符**原样输出**（不报错）。例如 `yyyy-MM-ddTHH:mm:ss` 里的 `T`
      // 就是字面量。所以这里退化成单字符字面量，而不是抛错。
      tokens.push({ kind: 'literal', text: ch })
      i += 1
      continue
    }

    tokens.push({ kind: 'field', token: match[1] })
    i += match[1].length
  }

  return tokens
}

/** 缓存：同一格式串会被反复用到（每次输入都重算） */
const formatCache = new Map<string, FormatToken[]>()

function tokensFor(format: string): FormatToken[] {
  let cached = formatCache.get(format)
  if (!cached) {
    cached = tokenizeFormat(format)
    formatCache.set(format, cached)
  }
  return cached
}

/** 时区偏移（如 `+08:00`；`withColon=false` 时为 `+0800`） */
function offsetText(date: Date, withColon: boolean): string {
  const minutes = -date.getTimezoneOffset()
  const sign = minutes < 0 ? '-' : '+'
  const hours = Math.floor(Math.abs(minutes) / 60)
  const rest = Math.abs(minutes) % 60
  return withColon ? `${sign}${p2(hours)}:${p2(rest)}` : `${sign}${p2(hours)}${p2(rest)}`
}

/** 用 .NET 风格的自定义日期格式串格式化（常用子集） */
function formatCustom(date: Date, format: string): string {
  let out = ''

  for (const item of tokensFor(format)) {
    if (item.kind === 'literal') {
      out += item.text
      continue
    }

    const { token } = item
    const width = token.length

    switch (token) {
      case 'y':
      case 'yy':
      case 'yyy':
      case 'yyyy':
        out += width <= 2 ? p2(date.getFullYear() % 100) : pad(date.getFullYear(), width)
        break
      case 'M':
        out += String(date.getMonth() + 1)
        break
      case 'MM':
        out += p2(date.getMonth() + 1)
        break
      case 'MMM':
        // zh-CN：MMM 是 "10月"；en-US：缩写 "Oct"
        out += isEn() ? MONTH_ABBR_EN[date.getMonth()] : `${date.getMonth() + 1}月`
        break
      case 'MMMM':
        // zh-CN：MMMM 是 "十月"；en-US：完整月名 "October"
        out += isEn() ? MONTH_NAME_EN[date.getMonth()] : `${MONTH_NAME_CN[date.getMonth()]}月`
        break
      case 'd':
        out += String(date.getDate())
        break
      case 'dd':
        out += p2(date.getDate())
        break
      case 'ddd':
        out += isEn() ? WEEKDAY_ABBR_EN[date.getDay()] : WEEKDAY_SHORT[date.getDay()]
        break
      case 'dddd':
        out += isEn() ? WEEKDAY_FULL_EN[date.getDay()] : WEEKDAY_LONG[date.getDay()]
        break
      case 'H':
        out += String(date.getHours())
        break
      case 'HH':
        out += p2(date.getHours())
        break
      case 'h':
        out += String(date.getHours() % 12 || 12)
        break
      case 'hh':
        out += p2(date.getHours() % 12 || 12)
        break
      case 'm':
        out += String(date.getMinutes())
        break
      case 'mm':
        out += p2(date.getMinutes())
        break
      case 's':
        out += String(date.getSeconds())
        break
      case 'ss':
        out += p2(date.getSeconds())
        break
      case 'tt':
        out += isEn() ? (date.getHours() < 12 ? 'AM' : 'PM') : date.getHours() < 12 ? '上午' : '下午'
        break
      case 't':
        // `t` 是 AM/PM 设计符的**首字符**（zh-CN：上/下）
        out += isEn() ? (date.getHours() < 12 ? 'A' : 'P') : date.getHours() < 12 ? '上' : '下'
        break
      case 'z':
      case 'zz':
      case 'zzz': {
        const minutes = -date.getTimezoneOffset()
        const sign = minutes < 0 ? '-' : '+'
        const hours = Math.floor(Math.abs(minutes) / 60)
        const rest = Math.abs(minutes) % 60
        out +=
          token === 'z' ? `${sign}${hours}` : token === 'zz' ? `${sign}${p2(hours)}` : `${sign}${p2(hours)}:${p2(rest)}`
        break
      }
      case 'K':
        // DateTimeOffset 的本地时间：K 输出偏移（与 zzz 同形）
        out += offsetText(date, true)
        break
      default: {
        // f 系列：小数秒，补足到 7 位再截断；F 系列额外裁掉尾零
        const raw = `${pad(date.getMilliseconds(), 3)}0000`.slice(0, width)
        out += token[0] === 'F' ? raw.replace(/0+$/, '') : raw
        break
      }
    }
  }

  return out
}

/* -------------------------------------------------------------------------- */
/* .NET 标准格式说明符（单字符）                                               */
/* -------------------------------------------------------------------------- */

/** zh-CN 短日期（实测含星期） */
const shortDateCn = (d: Date): string => `${d.getFullYear()}/${d.getMonth() + 1}/${d.getDate()} ${WEEKDAY_LONG[d.getDay()]}`
/** zh-CN 长日期 */
const longDateCn = (d: Date): string => `${d.getFullYear()}年${d.getMonth() + 1}月${d.getDate()}日`
/** zh-CN 短时间 `H:mm` */
const shortTime = (d: Date): string => `${d.getHours()}:${p2(d.getMinutes())}`
/** zh-CN 长时间 `H:mm:ss` */
const longTime = (d: Date): string => `${d.getHours()}:${p2(d.getMinutes())}:${p2(d.getSeconds())}`

function formatStandard(date: Date, spec: string): string {
  switch (spec) {
    case 'd':
      return shortDateCn(date)
    case 'D':
      return longDateCn(date)
    case 'f':
      return `${longDateCn(date)} ${shortTime(date)}`
    case 'F':
      return `${longDateCn(date)} ${longTime(date)}`
    case 'g':
      return `${shortDateCn(date)} ${shortTime(date)}`
    case 'G':
      return `${shortDateCn(date)} ${longTime(date)}`
    case 'm':
    case 'M':
      return `${date.getMonth() + 1}月${date.getDate()}日`
    case 'o':
    case 'O':
      return (
        `${date.getFullYear()}-${p2(date.getMonth() + 1)}-${p2(date.getDate())}` +
        `T${p2(date.getHours())}:${p2(date.getMinutes())}:${p2(date.getSeconds())}` +
        `.${pad(date.getMilliseconds(), 3)}0000${offsetText(date, true)}`
      )
    case 'r':
    case 'R':
      return (
        `${WEEKDAY_ABBR_EN[date.getUTCDay()]}, ${p2(date.getUTCDate())} ${MONTH_ABBR_EN[date.getUTCMonth()]} ` +
        `${date.getUTCFullYear()} ${p2(date.getUTCHours())}:${p2(date.getUTCMinutes())}:${p2(date.getUTCSeconds())} GMT`
      )
    case 's':
      return (
        `${date.getFullYear()}-${p2(date.getMonth() + 1)}-${p2(date.getDate())}` +
        `T${p2(date.getHours())}:${p2(date.getMinutes())}:${p2(date.getSeconds())}`
      )
    case 't':
      return shortTime(date)
    case 'T':
      return longTime(date)
    case 'u':
      return (
        `${date.getUTCFullYear()}-${p2(date.getUTCMonth() + 1)}-${p2(date.getUTCDate())} ` +
        `${p2(date.getUTCHours())}:${p2(date.getUTCMinutes())}:${p2(date.getUTCSeconds())}Z`
      )
    case 'y':
    case 'Y':
      return `${date.getFullYear()}年${date.getMonth() + 1}月`
    default:
      // 'U'：.NET 的 DateTimeOffset.ToString("U") 会抛异常
      throw new Error(`标准格式说明符 "${spec}" 不受支持`)
  }
}

/* -------------------------------------------------------------------------- */
/* 对外                                                                        */
/* -------------------------------------------------------------------------- */

/** 用 .NET 风格的日期格式串格式化（空串等价于 `G`，单字符走标准说明符） */
export function formatDateTime(date: Date, format: string): string {
  if (format === '') {
    // .NET 的 `DateTimeOffset.ToString("")` 走"常规"格式，**带**时区偏移
    // （与显式 `"G"` 不同：实测 `"G"` 不带偏移）
    return `${shortDateCn(date)} ${longTime(date)} ${offsetText(date, true)}`
  }
  if (format.length === 1 && STANDARD_SPECIFIERS.has(format)) {
    return formatStandard(date, format)
  }
  return formatCustom(date, format)
}

/**
 * 格式串是否可用。
 *
 * 规则（见文件头「日期格式串」）：空串 → 有效（等价 `G`）；单字符 → 须是已知标准说明符
 * 且不是 `U`；多字符 → 记号全部可识别，且**至少含一个日期记号**。
 */
export function isValidDateFormat(format: string): boolean {
  if (format === '') {
    return true
  }
  if (format.length === 1) {
    return STANDARD_SPECIFIERS.has(format) && format !== 'U'
  }
  try {
    return tokensFor(format).some((item) => item.kind === 'field')
  } catch {
    return false
  }
}

/**
 * 解析 Cron 表达式：给出中文描述与接下来 `limit` 次执行时间。
 *
 * @param from 起始时刻（默认现在；单测会指定固定值以对齐基准）
 */
export function parseCron(
  expression: string,
  dateFormat: string,
  includeSeconds: boolean,
  limit: number,
  from: Date = new Date(),
): CronParseResult {
  if (!expression) {
    return { ok: true, description: '', schedule: '', error: '' }
  }

  if (!isValidDateFormat(dateFormat)) {
    return { ok: false, description: '', schedule: '', error: '输出日期时间格式无效' }
  }

  const fields = expression.trim().split(/\s+/)
  const wanted = includeSeconds ? 6 : 5
  if (fields.length !== wanted) {
    return {
      ok: false,
      description: '',
      schedule: '',
      error: isEn()
        ? `Cron expression should have ${wanted} fields (${includeSeconds ? 'with seconds' : 'without seconds'}), got ${fields.length}`
        : `Cron 表达式应为 ${wanted} 段（${includeSeconds ? '含秒' : '不含秒'}），当前为 ${fields.length} 段`,
    }
  }

  let description: string
  try {
    description = isEn()
      ? cronstrue.toString(expression, { throwExceptionOnParseError: true })
      : cronstrue.toString(expression, { locale: 'zh_CN', throwExceptionOnParseError: true })
  } catch (cause: unknown) {
    return {
      ok: false,
      description: '',
      schedule: '',
      error: isEn()
        ? `Cannot parse cron expression: ${cause instanceof Error ? cause.message : String(cause)}`
        : `Cron 表达式无法解析：${cause instanceof Error ? cause.message : String(cause)}`,
    }
  }

  try {
    const iterator = CronExpressionParser.parse(expression, { currentDate: from })
    const lines: string[] = []
    for (let i = 0; i < limit; i += 1) {
      lines.push(formatDateTime(iterator.next().toDate(), dateFormat))
    }
    return { ok: true, description, schedule: lines.join('\r\n'), error: '' }
  } catch (cause: unknown) {
    return {
      ok: false,
      description,
      schedule: '',
      error: `Cron 表达式无法解析：${cause instanceof Error ? cause.message : String(cause)}`,
    }
  }
}
