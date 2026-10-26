/**
 * 数字进制转换（纯算法）
 * ----------------------------------------------------------------------------
 * 行为对齐要点：
 *   1. 用 `BigInt` 并**显式模拟 64 位无符号回绕**（`BigInt.asUintN(64, x)`），
 *      负数的非十进制表示（补码）才是 64 位语义。
 *   2. 分组格式化是**从低位往高位**每 `groupSize` 位插一次分隔符（见 `formatNumber`）。
 *   3. 二进制**总是**左补 `0` 到 4 的整数倍 —— 与是否格式化无关。
 *   4. `char.IsLower` 语义：只有「小写字母」才算，非字母字符一律 false。
 *
 * 🔴 i18n 说明：本文件的**进制名称**存词条 key（`labelKey`），由视图 `t(labelKey)` 取值；
 *    **错误文案**走 `translate()`（非组件翻译入口）—— 错误是抛出那一刻的快照。
 */

import { translate } from '@/locales'

export type RadixKind = 'binary' | 'octal' | 'decimal' | 'hexadecimal' | 'rfc4648' | 'custom'

/** 字符字典 */
export interface NumberBaseDictionary {
  readonly chars: string
  /** 是否允许格式化 —— 决定「输出是否转大写」 */
  readonly allowsFormatting: boolean
}

/** 进制格式 */
export interface NumberBaseFormat {
  readonly id: string
  /**
   * 进制名称的**词条 key**（如 `pages.numberBase.formats.binary`）。
   *
   * 🔴 不存中文/英文字面量 —— 基础进制名要跟着语言走；
   *    视图用 `t(format.labelKey)` 取值。
   */
  readonly labelKey: string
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
 * 分组口径固定为中文区域（zh-CN）下的值（三位分组、英文逗号分隔），
 * 避免同一份输入在不同机器上格式化结果不同。
 */
const CULTURE_GROUP_SIZE = 3
const CULTURE_GROUP_SEPARATOR = ','

/* -------------------------------------------------------------------------- */
/* 格式定义                                                                    */
/* -------------------------------------------------------------------------- */

export const BINARY: NumberBaseFormat = {
  id: 'binary',
  labelKey: 'pages.numberBase.formats.binary',
  kind: 'binary',
  baseNumber: 2,
  groupSize: 4,
  groupSeparator: ' ',
  dictionary: BASE16_DICT,
}

export const OCTAL: NumberBaseFormat = {
  id: 'octal',
  labelKey: 'pages.numberBase.formats.octal',
  kind: 'octal',
  baseNumber: 8,
  groupSize: CULTURE_GROUP_SIZE,
  groupSeparator: ' ',
  dictionary: BASE16_DICT,
}

export const DECIMAL: NumberBaseFormat = {
  id: 'decimal',
  labelKey: 'pages.numberBase.formats.decimal',
  kind: 'decimal',
  baseNumber: 10,
  groupSize: CULTURE_GROUP_SIZE,
  groupSeparator: CULTURE_GROUP_SEPARATOR,
  dictionary: BASE16_DICT,
}

export const HEXADECIMAL: NumberBaseFormat = {
  id: 'hexadecimal',
  labelKey: 'pages.numberBase.formats.hexadecimal',
  kind: 'hexadecimal',
  baseNumber: 16,
  groupSize: 4,
  groupSeparator: ' ',
  dictionary: BASE16_DICT,
}

/** 基础模式的四种进制 */
export const BASIC_FORMATS: readonly NumberBaseFormat[] = [OCTAL, BINARY, DECIMAL, HEXADECIMAL]

export const RFC4648_BASE16: NumberBaseFormat = {
  id: 'rfc4648-base16',
  labelKey: 'pages.numberBase.formats.rfc4648Base16',
  kind: 'rfc4648',
  baseNumber: 16,
  groupSize: 4,
  groupSeparator: ' ',
  dictionary: BASE16_DICT,
}

export const RFC4648_BASE32: NumberBaseFormat = {
  id: 'rfc4648-base32',
  labelKey: 'pages.numberBase.formats.rfc4648Base32',
  kind: 'rfc4648',
  baseNumber: 32,
  groupSize: 4,
  groupSeparator: ' ',
  dictionary: BASE32_DICT,
}

export const RFC4648_BASE32_EXT_HEX: NumberBaseFormat = {
  id: 'rfc4648-base32-exthex',
  labelKey: 'pages.numberBase.formats.rfc4648Base32ExtHex',
  kind: 'rfc4648',
  baseNumber: 32,
  groupSize: 4,
  groupSeparator: ' ',
  dictionary: BASE32_HEX_DICT,
}

export const RFC4648_BASE64: NumberBaseFormat = {
  id: 'rfc4648-base64',
  labelKey: 'pages.numberBase.formats.rfc4648Base64',
  kind: 'rfc4648',
  baseNumber: 64,
  groupSize: 4,
  groupSeparator: ' ',
  dictionary: BASE64_DICT,
}

export const RFC4648_BASE64_URL: NumberBaseFormat = {
  id: 'rfc4648-base64url',
  labelKey: 'pages.numberBase.formats.rfc4648Base64Url',
  kind: 'rfc4648',
  baseNumber: 64,
  groupSize: 4,
  groupSeparator: ' ',
  dictionary: BASE64URL_DICT,
}

/** 自定义字典的「哨兵」项 —— 选中它会展开自定义字典输入框 */
export const CUSTOM_FORMAT: NumberBaseFormat = {
  id: 'custom',
  labelKey: 'pages.numberBase.formats.custom',
  kind: 'custom',
  baseNumber: 16,
  groupSize: 4,
  groupSeparator: ' ',
  dictionary: BASE16_DICT,
}

/** 高级模式的可选格式 */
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
/** 十进制负数下限取 |long.MinValue|，正数侧放宽一位 */
const MAX_LONG_MAGNITUDE = 9223372036854775808n
const MAX_ULONG = 18446744073709551615n

/** 溢出时的错误文案（`{max}` = 最大值） */
function overflowError(): Error {
  return new Error(translate('pages.numberBase.errors.overflow', { max: MAX_LONG.toString() }))
}

/* -------------------------------------------------------------------------- */
/* 去格式化                                                                    */
/* -------------------------------------------------------------------------- */

/**
 * 移除空白与区域分组分隔符。
 * 只去空白与当前区域的数字分组符，不会去其它符号。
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
      // 对「允许格式化」的字典做大小写不敏感匹配（所以 hex 输入小写 abcdef 合法）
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
 * @returns 空/纯空白输入返回 `null`；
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
      throw new Error(
        translate('pages.numberBase.errors.negativeNotAllowed', { name: translate(format.labelKey) }),
      )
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
  // 超界显式报错，避免错误值被当成结果。
  const limit = sign < 0n ? MAX_LONG_MAGNITUDE : MAX_LONG
  if (magnitude > limit) {
    throw overflowError()
  }
  return magnitude * sign
}

/** 解析数字位。 */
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
      throw new Error(
        translate('pages.numberBase.errors.invalidDigit', { name: translate(format.labelKey) }),
      )
    }

    result = result * base + BigInt(current)
    if (result > max) {
      throw overflowError()
    }
    cursor += 1
  }

  return result
}

/* -------------------------------------------------------------------------- */
/* 数值 → 字符串                                                               */
/* -------------------------------------------------------------------------- */

/**
 * 把数值按指定格式输出。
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

  // 二进制左补 0 到 4 的整数倍 —— 不格式化时也照补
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
 * 对「一个字符串形式的数值」做格式化。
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

/** `char.IsLower` 语义：只有小写字母为 true，非字母字符一律 false */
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
 * 由自定义字典字符串构建格式。
 *
 * **基数 = 字典长度**，二者恒等，因此"字典大小不能小于基数"的校验
 * 永远不会命中，这里不再保留该判断 ——
 * 否则用户从 16 位字典换成 4 位字典时会被误拒。
 */
export function buildCustomFormat(source: NumberBaseFormat, dictionary: string): NumberBaseFormat {
  if (dictionary.length < 2) {
    throw new Error(translate('pages.numberBase.errors.dictionaryTooSmall'))
  }

  const baseNumber = dictionary.length
  if (baseNumber < 2) {
    throw new Error(translate('pages.numberBase.errors.baseTooSmall'))
  }

  return {
    id: `custom:${dictionary}`,
    labelKey: source.labelKey,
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
