/**
 * numberBase 页的词条（中文 / English 成对）。
 *
 * 🔴 与其它页面一样：两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 * 🔴 **进制名称**：`utils/numberBase.ts` 的格式常量存**词条 key**（`labelKey`），
 *    视图用 `t(format.labelKey)` 取本地化名称 —— 基础进制的名字要跟着语言走。
 *    RFC-4648 那几个是**标准名**，中英一致。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  // ---- 进制名称（utils/numberBase.ts 的 labelKey 指向这里）----
  formats: {
    binary: "二进制",
    octal: "八进制",
    decimal: "十进制",
    hexadecimal: "十六进制",
    rfc4648Base16: "RFC-4648 Base16",
    rfc4648Base32: "RFC-4648 Base32",
    rfc4648Base32ExtHex: "RFC-4648 Base32 Extended Hex",
    rfc4648Base64: "RFC-4648 Base64",
    rfc4648Base64Url: "RFC-4648 Base64 Url Encode",
    custom: "自定义格式",
  },

  // ---- 转换错误（utils/numberBase.ts 抛出）----
  errors: {
    negativeNotAllowed: "{name} 不支持负数",
    invalidDigit: "当前输入的数字不是有效的 {name}",
    overflow: "无法解析超过最大值 {max} 的当前值",
    dictionaryTooSmall: "字典的大小应该大于1。",
    baseTooSmall: "基数应该大于1。",
  },

  // ---- 开关 ----
  formatToggle: "数字格式化",
  formatToggleHint: "开启后按进制分组显示（二进制/十六进制每 4 位，十进制/八进制每 3 位）",
  advancedToggle: "高级模式",
  advancedToggleHint: "支持 RFC-4648 Base16 / Base32 / Base32Hex / Base64 / Base64Url 与自定义字典互转",

  // ---- 面板 ----
  errorTitle: "转换提示",
  basicTitle: "基础转换",
  inputBase: "输入进制：{name}",
  advancedTitle: "高级转换",
  clear: "清空",
  paste: "粘贴",
  copy: "复制",

  // ---- 基础模式 ----
  basicPlaceholder: "输入 {name} 数值，其余进制自动换算",

  // ---- 高级模式 ----
  inputDictionary: "输入字典",
  outputDictionary: "输出字典",
  selectPlaceholder: "请选择",
  customDictionaryPlaceholder: "自定义字典，如 0123456789ABCDEF",
  baseCount: "基数 {base}",
  inputLabel: "输入",
  inputValuePlaceholder: "输入待转换的数值",
  outputLabel: "输出",
  charCount: "{count} 字符",
  resultPlaceholder: "转换结果",

  // ---- 提示消息 ----
  copySucceeded: "复制成功",
  copyFailed: "复制失败：{msg}",
  pasteFailed: "粘贴失败：{msg}",
} as const

const en: PageMessages<typeof zh> = {
  formats: {
    binary: "Binary",
    octal: "Octal",
    decimal: "Decimal",
    hexadecimal: "Hexadecimal",
    rfc4648Base16: "RFC-4648 Base16",
    rfc4648Base32: "RFC-4648 Base32",
    rfc4648Base32ExtHex: "RFC-4648 Base32 Extended Hex",
    rfc4648Base64: "RFC-4648 Base64",
    rfc4648Base64Url: "RFC-4648 Base64 Url Encode",
    custom: "Custom format",
  },

  errors: {
    negativeNotAllowed: "{name} does not support negative numbers",
    invalidDigit: "The number entered is not a valid {name} value",
    overflow: "The current value cannot be parsed because it exceeds the maximum of {max}",
    dictionaryTooSmall: "The dictionary should be larger than 1.",
    baseTooSmall: "The base should be larger than 1.",
  },

  formatToggle: "Number formatting",
  formatToggleHint: "Group digits by base (every 4 for binary/hexadecimal, every 3 for decimal/octal)",
  advancedToggle: "Advanced mode",
  advancedToggleHint: "Convert between RFC-4648 Base16 / Base32 / Base32Hex / Base64 / Base64Url and custom dictionaries",

  errorTitle: "Conversion notice",
  basicTitle: "Basic conversion",
  inputBase: "Input base: {name}",
  advancedTitle: "Advanced conversion",
  clear: "Clear",
  paste: "Paste",
  copy: "Copy",

  basicPlaceholder: "Enter a {name} value — the other bases are converted automatically",

  inputDictionary: "Input dictionary",
  outputDictionary: "Output dictionary",
  selectPlaceholder: "Select one",
  customDictionaryPlaceholder: "Custom dictionary, e.g. 0123456789ABCDEF",
  baseCount: "Base {base}",
  inputLabel: "Input",
  inputValuePlaceholder: "Enter the value to convert",
  outputLabel: "Output",
  charCount: "{count} characters",
  resultPlaceholder: "Conversion result",

  copySucceeded: "Copied",
  copyFailed: "Copy failed: {msg}",
  pasteFailed: "Paste failed: {msg}",
}

export default { zh, en }
