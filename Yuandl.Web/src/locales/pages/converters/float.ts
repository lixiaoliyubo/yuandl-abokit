/**
 * float 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - `special.*` —— 位模式的特殊值判定（NaN / 无穷 / 非规格化 / ±0 / 规格化）。
 *   判定结果本身是**数据**（与语言无关的语义 id），显示文案走词条。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  switchedTo: "已切换到 float{width}",
  decToBits: "十进制 → 位模式",
  width64: "float64 / double（64 位）",
  width32: "float32 / single（32 位）",
  decimal: "十进制",
  decimalPlaceholder: "如 3.14、-0.1、1e308、nan",
  maxValue: "最大值",
  signLegend: "符号（{sign}）",
  expLegend: "指数（{exp}₂ = {biased}，阶码值 {value}）",
  mantissaLegend: "尾数（{count} 位）",
  hex: "十六进制",
  typeJudge: "类型判定",
  normalized: "规格化形式",
  invalidNumber: "输入不是合法数字（支持 nan / inf）",
  bitsToDec: "位模式 / 十六进制 → 十进制",
  hexOrBits: "HEX / 位串",
  hexPlaceholder: "如 400921FB54442D18（float64）或 40490FDB（float32）或 64 位二进制串",
  parseResult: "解析结果",
  hexLengthError: "十六进制长度须为 8（float32）或 16（float64）位，当前 {len}",
  tipWidth: "位宽按输入自动判定：十六进制 8 位 → float32、16 位 → float64；纯 0/1 串按长度（32/64）判定。",
  tipSpecial: "NaN / ±∞ 照常解析。",
  special: {
    nan: "NaN（非数）",
    infinity: "{sign}∞（无穷大）",
    denormal: "非规格化数（Denormal，指数固定为最小值）",
    zero: "±0",
    normal: "规格化数",
  },
} as const

const en: PageMessages<typeof zh> = {
  switchedTo: "Switched to float{width}",
  decToBits: "Decimal → bit pattern",
  width64: "float64 / double (64-bit)",
  width32: "float32 / single (32-bit)",
  decimal: "Decimal",
  decimalPlaceholder: "e.g. 3.14, -0.1, 1e308, nan",
  maxValue: "Max value",
  signLegend: "Sign ({sign})",
  expLegend: "Exponent ({exp}₂ = {biased}, unbiased {value})",
  mantissaLegend: "Mantissa ({count} bits)",
  hex: "Hexadecimal",
  typeJudge: "Type",
  normalized: "Normalized form",
  invalidNumber: "Not a valid number (nan / inf are supported)",
  bitsToDec: "Bit pattern / hex → decimal",
  hexOrBits: "HEX / bit string",
  hexPlaceholder: "e.g. 400921FB54442D18 (float64), 40490FDB (float32), or a 64-bit binary string",
  parseResult: "Parse result",
  hexLengthError: "Hex length must be 8 (float32) or 16 (float64) digits, got {len}",
  tipWidth: "The width is detected from the input: 8 hex digits → float32, 16 → float64; a plain 0/1 string is detected by length (32/64).",
  tipSpecial: "NaN / ±∞ are parsed as usual.",
  special: {
    nan: "NaN (not a number)",
    infinity: "{sign}∞ (infinity)",
    denormal: "Denormal (subnormal) — the exponent stays at the minimum",
    zero: "±0",
    normal: "Normalized",
  },
}

export default { zh, en }
