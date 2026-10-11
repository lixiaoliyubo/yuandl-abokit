/**
 * 数字进制转换（纯算法）
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Yuandl.Extensions/Helpers/NumberBaseConverter/`：
 *   - `NumberBaseDictionary.cs`（字符字典）
 *   - `NumberBaseFormat.cs`（进制格式定义）
 *   - `NumberBaseFormatter.cs`（StringToBase / LongToBase / FormatNumber）
 *   - `NumberBaseFormatBuilder.cs`（自定义字典校验）
 *
 * 按 README §6.9 的「服务层搬运判据」：本组**不触碰系统边界**（纯字符串/整数运算），
 * 故用前端实现，不搬运 C# —— 否则每次输入都要过一趟 COM 桥接，反而更慢。
 *
 * 与 C# 版的行为对齐要点：
 *   1. C# 用 `ulong`/`long`（64 位）。这里用 `BigInt` 并**显式模拟 64 位无符号回绕**
 *      （`BigInt.asUintN(64, x)`），否则负数的非十进制表示（补码）会与旧版不一致。
 *   2. 分组格式化是**从低位往高位**每 `groupSize` 位插一次分隔符（见 `formatNumber`）。
 *   3. 二进制**总是**左补 `0` 到 4 的整数倍 —— 注意这在旧版里**与是否格式化无关**。
 *   4. `char.IsLower` 语义：只有「小写字母」才算，非字母字符一律 false。
 */

export type RadixKind = 'binary' | 'octal' | 'decimal' | 'hexadecimal' | 'rfc4648' | 'custom'

/** 字符字典 */
export interface NumberBaseDictionary {
  readonly chars: string
  /** 是否允许格式化 —— 旧版用它决定「输出是否转大写」 */
  readonly allowsFormatting: boolean
}

/** 进制格式 */
export interface NumberBaseFormat {
  readonly id: string
  readonly displayName: string
  readonly kind: RadixKind
  /** 基数 */
  readonly baseNumber: number
  /** 分组大小 */
  readonly groupSize: number
  /** 分组分隔符 */
  readonly groupSeparator: string
  readonly dictionary: NumberBaseDictionary
}

/* -------------------------------------------------------------------------- */
/* 字典                                                                        */
/* -------------------------------------------------------------------------- */

const BASE16_DICT: NumberBaseDictionary = { chars: '0123456789ABCDEF', allowsFormatting: true }
const BASE32_DICT: NumberBaseDictionary = {
  chars: 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567',
  allowsFormatting: false,
}
const BASE32_HEX_DICT: NumberBaseDictionary = {
  chars: '0123456789ABCDEFGHIJKLMNOPQRSTUV',
  allowsFormatting: false,
}
const BASE64_DICT: NumberBaseDictionary = {
  chars: 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/',
  allowsFormatting: false,
}
const BASE64URL_DICT: NumberBaseDictionary = {
  chars: 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_',
  allowsFormatting: false,
}

/**
 * 旧版取 `CultureInfo.CurrentCulture.NumberFormat`（分组大小与分隔符随系统区域变化）。
 * 迁移时**固定为中文区域**（zh-CN）下的值，避免同一份输入在不同机器上格式化结果不同：
 * 三位分组、英文逗号分隔。
 */
const CULTURE_GROUP_SIZE = 3
const CULTURE_GROUP_SEPARATOR = ','

/* -------------------------------------------------------------------------- */
/* 格式定义                                                                    */
/* -------------------------------------------------------------------------- */

export const BINARY: NumberBaseFormat = {
  id: 'binary',
  displayName: '二进制',
  kind: 'binary',
  baseNumber: 2,
  groupSize: 4,
  groupSeparator: ' ',
  dictionary: BASE16_DICT,
}

export const OCTAL: NumberBaseFormat = {
  id: 'octal',
  displayName: '八进制',
  kind: 'octal',
  baseNumber: 8,
  groupSize: CULTURE_GROUP_SIZE,
  groupSeparator: ' ',
  dictionary: BASE16_DICT,
}

export const DECIMAL: NumberBaseFormat = {
  id: 'decimal',
  displayName: '十进制',
  kind: 'decimal',
  baseNumber: 10,
  groupSize: CULTURE_GROUP_SIZE,
  groupSeparator: CULTURE_GROUP_SEPARATOR,
  dictionary: BASE16_DICT,
}

export const HEXADECIMAL: NumberBaseFormat = {
  id: 'hexadecimal',
  displayName: '十六进制',
  kind: 'hexadecimal',
  baseNumber: 16,
  groupSize: 4,
  groupSeparator: ' ',
  dictionary: BASE16_DICT,
}

/** 基础模式的四种进制（顺序与旧版 `BaseNumbers` 一致） */
export const BASIC_FORMATS: readonly NumberBaseFormat[] = [OCTAL, BINARY, DECIMAL, HEXADECIMAL]

export const RFC4648_BASE16: NumberBaseFormat = {
  id: 'rfc4648-base16',
  displayName: 'RFC-4648 Base16',
  kind: 'rfc4648',
  baseNumber: 16,
  groupSize: 4,
  groupSeparator: ' ',
  dictionary: BASE16_DICT,
}

export const RFC4648_BASE32: NumberBaseFormat = {
  id: 'rfc4648-base32',
  displayName: 'RFC-4648 Base32',
  kind: 'rfc4648',
  baseNumber: 32,
  groupSize: 4,
  groupSeparator: ' ',
  dictionary: BASE32_DICT,
}

export const RFC4648_BASE32_EXT_HEX: NumberBaseFormat = {
  id: 'rfc4648-base32-exthex',
  displayName: 'RFC-4648 Base32 Extended Hex',
  kind: 'rfc4648',
  baseNumber: 32,
  groupSize: 4,
  groupSeparator: ' ',
  dictionary: BASE32_HEX_DICT,
}

export const RFC4648_BASE64: NumberBaseFormat = {
  id: 'rfc4648-base64',
  displayName: 'RFC-4648 Base64',
  kind: 'rfc4648',
  baseNumber: 64,
  groupSize: 4,
  groupSeparator: ' ',
  dictionary: BASE64_DICT,
}

export const RFC4648_BASE64_URL: NumberBaseFormat = {
  id: 'rfc4648-base64url',
  displayName: 'RFC-4648 Base64 Url Encode',
  kind: 'rfc4648',
  baseNumber: 64,
  groupSize: 4,
  groupSeparator: ' ',
  dictionary: BASE64URL_DICT,
}

/** 自定义字典的「哨兵」项 —— 选中它会展开自定义字典输入框 */
export const CUSTOM_FORMAT: NumberBaseFormat = {
  id: 'custom',
  displayName: 'Custom format',
  kind: 'custom',
  baseNumber: 16,
  groupSize: 4,
  groupSeparator: ' ',
  dictionary: BASE16_DICT,
}

/** 高级模式的可选格式（顺序与旧版一致） */
export const ADVANCED_FORMATS: readonly NumberBaseFormat[] = [
  RFC4648_BASE16,
  RFC4648_BASE32,
  RFC4648_BASE32_EXT_HEX,
  RFC4648_BASE64,
  RFC4648_BASE64_URL,
  CUSTOM_FORMAT,
]

/* -------------------------------------------------------------------------- */
/* 常量                                                                        */
/* -------------------------------------------------------------------------- */

const MAX_LONG = 9223372036854775807n
/** |long.MinValue| —— 旧版对十进制**允许**取到 long.MinValue，故正数侧放宽一位 */
const MAX_LONG_MAGNITUDE = 9223372036854775808n
const MAX_ULONG = 18446744073709551615n

const OVERFLOW_MESSAGE = `无法解析超过最大值 ${MAX_LONG} 的当前值`

/* -------------------------------------------------------------------------- */
/* 去格式化                                                                    */
/* -------------------------------------------------------------------------- */

/**
 * 移除空白与区域分组分隔符（旧版 `NumberBaseFormatter.RemoveFormatting`）。
 * 注意旧版**只**去空白与当前区域的数字分组符，不会去其它符号。
 */
export function removeFormatting(value: string | null | undefined): string {
  if (value == null || value.trim() === '') {
    return ''
  }

  let result = ''
  for (const ch of value) {
    if (!/\s/.test(ch) && ch !== CULTURE_GROUP_SEPARATOR) {
      result += ch
    }
  }
  return result
}

/* -------------------------------------------------------------------------- */
/* 字符 → 数值                                                                 */
/* -------------------------------------------------------------------------- */

function digitValue(ch: string, format: NumberBaseFormat): number {
  const dict = format.dictionary.chars
  const limit = Math.min(format.baseNumber, dict.length)
  for (let i = 0; i < limit; i += 1) {
    const candidate = dict[i]
    if (format.dictionary.allowsFormatting) {
      // 旧版对「允许格式化」的字典做大小写不敏感匹配（所以 hex 输入小写 abcdef 合法）
      if (candidate.toLowerCase() === ch.toLowerCase()) {
        return i
      }
    } else if (candidate === ch) {
      return i
    }
  }
  return -1
}

/* -------------------------------------------------------------------------- */
/* 字符串 → 数值                                                               */
/* -------------------------------------------------------------------------- */

/**
 * 把任意进制的字符串解析为数值。
 *
 * @returns 空/纯空白输入返回 `null`（旧版返回 `long?` 的 `null`）；
 *          非法字符抛错；溢出抛错；负数仅十进制合法。
 */
export function stringToBase(value: string | null | undefined, format: NumberBaseFormat): bigint | null {
  if (value == null || value.trim() === '') {
    return null
  }

  const digits = removeFormatting(value).split('')
  const length = digits.length
  let index = 0
  let sign = 1n

  if (length > 0 && digits[index] === '-') {
    if (format.kind !== 'decimal') {
      throw new Error(`Base ${format.displayName} can't have a negative number`)
    }
    sign = -1n
    index += 1
  } else if (length > 0 && digits[index] === '+') {
    index += 1
  }

  const magnitude = parseDigits(format, digits, index, length)

  if (format.kind !== 'decimal') {
    return magnitude
  }

  // 十进制按符号分别取界：正数 ≤ long.MaxValue，负数 ≤ |long.MinValue|。
  // 旧版 C# 用 long 运算，`9223372036854775808` 会**静默**变成 long.MinValue
  // （ParseNumbers 的收尾判断恰好放行了这一例）；这里改成显式报错，避免错误值被当成结果。
  const limit = sign < 0n ? MAX_LONG_MAGNITUDE : MAX_LONG
  if (magnitude > limit) {
    throw new Error(OVERFLOW_MESSAGE)
  }
  return magnitude * sign
}

function parseDigits(
  format: NumberBaseFormat,
  digits: readonly string[],
  index: number,
  length: number,
): bigint {
  const base = BigInt(format.baseNumber)
  const max = format.kind === 'decimal' ? MAX_LONG_MAGNITUDE : MAX_ULONG
  let result = 0n
  let cursor = index

  while (cursor < length) {
    const current = digitValue(digits[cursor], format)
    if (current < 0) {
      throw new Error(`当前输入的数字不是有效的 ${format.displayName}`)
    }

    result = result * base + BigInt(current)
    if (result > max) {
      throw new Error(OVERFLOW_MESSAGE)
    }
    cursor += 1
  }

  return result
}

/* -------------------------------------------------------------------------- */
/* 数值 → 字符串                                                               */
/* -------------------------------------------------------------------------- */

/**
 * 把数值按指定格式输出（旧版 `NumberBaseFormatter.LongToBase`）。
 *
 * 要点：非十进制负数按 **64 位补码**输出（如 -1 → `FFFFFFFFFFFFFFFF`），十进制则输出 `-` 号。
 */
export function bigintToBase(
  value: bigint,
  format: NumberBaseFormat,
  isFormatted: boolean,
): string {
  const chars: string[] = []
  let isNegative = false
  let ul: bigint

  if (value < 0n) {
    isNegative = true
    // 十进制写 -num，其它进制写 64 位补码位型
    ul = format.kind === 'decimal' ? -value : BigInt.asUintN(64, value)
  } else {
    ul = value
  }

  let index: number
  if (ul === 0n) {
    chars[0] = format.dictionary.chars[0]
    index = 1
  } else {
    index = 0
    const base = BigInt(format.baseNumber)
    // 67 = 二进制最长可能长度（含符号位）
    for (let i = 0; i < 67; i += 1) {
      const div = ul / base
      const charVal = Number(ul % base)
      ul = div
      chars[i] = format.dictionary.chars[charVal]
      if (ul === 0n) {
        index = i + 1
        break
      }
    }
  }

  if (format.kind === 'decimal' && isNegative) {
    chars[index] = '-'
    index += 1
  }

  return formatNumber(chars, format, isFormatted, index)
}

/**
 * 对「已反向（低位在前）」的字符数组做分组格式化。
 * 与 C# 的同名私有方法逐行对齐 —— 包括那个读起来很怪但必须保留的 `++index` 偏移。
 */
function formatNumber(
  buffer: readonly string[],
  format: NumberBaseFormat,
  isFormatted: boolean,
  index: number,
): string {
  let cursor = index
  let result = ''

  if (buffer[cursor - 1] === '-') {
    cursor -= 1
    result += '-'
  }

  for (let i = (cursor -= 1); i >= 0; i -= 1) {
    result += buffer[i] ?? ''
    if (isFormatted && i !== 0 && i % format.groupSize === 0) {
      result += format.groupSeparator
    }
  }

  // 二进制左补 0 到 4 的整数倍 —— 注意旧版在「不格式化」时也照补
  if (format.kind === 'binary') {
    cursor += 1
    const reminder = cursor % format.groupSize
    for (let pad = 0; reminder !== 0 && pad < format.groupSize - reminder; pad += 1) {
      result = `0${result}`
    }
  }

  return format.dictionary.allowsFormatting ? result.toUpperCase() : result
}

/**
 * 对「一个字符串形式的数值」做格式化（旧版 `NumberBaseFormatter.FormatNumber(string, format)`）。
 * 用于输入框失焦时把用户输入规整成分组形式。
 */
export function formatNumberString(value: string, format: NumberBaseFormat): string {
  const chars = removeFormatting(value).split('')
  chars.reverse()
  return formatNumber(chars, format, true, chars.length)
}

/* -------------------------------------------------------------------------- */
/* 自定义字典                                                                  */
/* -------------------------------------------------------------------------- */

/** 旧版 `char.IsLower`：只有小写字母为 true，非字母字符一律 false */
function isAllLowerCaseLetters(chars: string): boolean {
  if (chars.length === 0) {
    return false
  }
  for (const ch of chars) {
    const lower = ch.toLowerCase()
    const upper = ch.toUpperCase()
    // 无大小写区分的字符（数字、符号）→ IsLower 为 false
    if (lower === upper) {
      return false
    }
    if (ch !== lower) {
      return false
    }
  }
  return true
}

/**
 * 由自定义字典字符串构建格式（旧版 `NumberBaseFormatBuilder`）。
 * 基数 = 字典长度；校验失败抛错，错误文案与旧版一致。
 */
/**
 * 由自定义字典字符串构建格式（旧版 `NumberBaseFormatBuilder`）。
 *
 * **基数 = 字典长度**，因此旧版里 `AssertBuilder` 的
 * "字典大小不能小于基数" 分支实际永远不会命中（两值恒等），这里不再保留该判断 ——
 * 否则用户从 16 位字典换成 4 位字典时会被误拒。
 */
export function buildCustomFormat(source: NumberBaseFormat, dictionary: string): NumberBaseFormat {
  if (dictionary.length < 2) {
    throw new Error('字典的大小应该大于1。')
  }

  const baseNumber = dictionary.length
  if (baseNumber < 2) {
    throw new Error('基数应该大于1。')
  }

  return {
    id: `custom:${dictionary}`,
    displayName: source.displayName,
    kind: 'custom',
    baseNumber,
    groupSize: source.groupSize,
    groupSeparator: source.groupSeparator,
    dictionary: { chars: dictionary, allowsFormatting: isAllLowerCaseLetters(dictionary) },
  }
}
/* -------------------------------------------------------------------------- */
/* 预设                                                                        */
/* -------------------------------------------------------------------------- */

/** 自定义字典的默认值（选中「Custom format」时预填，省得用户从空串开始） */
export const DEFAULT_CUSTOM_DICTIONARY = '0123456789ABCDEF'
