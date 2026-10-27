/**
 * Base 家族编解码页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 界面文案（标题 / 按钮 / 提示 / 报错）在本文件；
 * - 字母表本身（Base32 的 A-Z2-7、Base58 的 Bitcoin 表等）是**被展示的数据**，
 *   但它的中文说明（"A-Z、2-7（RFC 4648）"）属于界面文案，要翻译；
 * - 示例文本（"Hello 工具箱"）是数据，不翻译。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {

  title: "Base 家族编解码",
  hint: "Base32 / 58 / 62 / 85 四族手写实现，UTF-8 兜底，Base64 请去「Base64 加密/解密」页",
  dirEncode: "编码",
  dirDecode: "解码",
  sample: "示例",
  panePlain: "原文",
  paneCipher: "密文",
  clear: "清空",
  copy: "复制",
  placeholderEncode: "输入要编码的文本（支持中文等任意 Unicode）…",
  placeholderDecode: "粘贴要解码的 Base 字符串…",
  resultPlaceholder: "结果…",
  swapTitle: "把结果换到输入侧并反转方向",
  stats: "输入 {src} 字符 → 输出 {n} 字符（{ratio}%）",
  footNote: "输入即自动转换（防抖 200ms）；⇄ 一键把输出换到输入侧并反转方向。",
  copied: "已复制",
  errBadChar32: "非法 Base32 字符：{ch}",
  errBadChar58: "非法 Base58 字符：{ch}（0/O/I/l 均不在字母表内）",
  errBadChar62: "非法 Base62 字符：{ch}",
  errBadChar85: "非法 Ascii85 字符：{ch}",
  errOverflow85: "Ascii85 组溢出（数值超过 2^32）",
  alphabet: {
    base32: "A-Z、2-7（RFC 4648）",
    base58: "Bitcoin 字母表（去 0OIl）",
    base62: "0-9、A-Z、a-z",
    base85: "Ascii85（!–u）",
  },
  famHint: {
    base32: "大小写不敏感、忽略空白与换行，DNS/ human 可转录场景",
    base58: "无填充；区块链地址、IPFS CID 用",
    base62: "无填充；短链 ID、有序主键压缩",
    base85: "Git diff 二进制、PDF 流用；支持 z 压缩全零组",
  },
  sampleHello: 'Hello 工具箱',
} as const

const en: PageMessages<typeof zh> = {

  title: "Base family encode / decode",
  hint: "Hand-written Base32 / 58 / 62 / 85 with UTF-8 fallback; for Base64 see the “Base64 encode / decode” page",
  dirEncode: "Encode",
  dirDecode: "Decode",
  sample: "Sample",
  panePlain: "Plain text",
  paneCipher: "Encoded text",
  clear: "Clear",
  copy: "Copy",
  placeholderEncode: "Text to encode (any Unicode, including Chinese)…",
  placeholderDecode: "Paste the Base string to decode…",
  resultPlaceholder: "Result…",
  swapTitle: "Move the result to the input side and flip the direction",
  stats: "{src} chars in → {n} chars out ({ratio}%)",
  footNote: "Converts as you type (200 ms debounce); ⇄ moves the output to the input side and flips the direction.",
  copied: "Copied",
  errBadChar32: "Invalid Base32 character: {ch}",
  errBadChar58: "Invalid Base58 character: {ch} (0, O, I and l are not in the alphabet)",
  errBadChar62: "Invalid Base62 character: {ch}",
  errBadChar85: "Invalid Ascii85 character: {ch}",
  errOverflow85: "Ascii85 group overflow (value exceeds 2^32)",
  alphabet: {
    base32: "A-Z, 2-7 (RFC 4648)",
    base58: "Bitcoin alphabet (without 0, O, I, l)",
    base62: "0-9, A-Z, a-z",
    base85: "Ascii85 (!–u)",
  },
  famHint: {
    base32: "Case-insensitive; ignores whitespace and line breaks; handy for DNS / human-transcribable text",
    base58: "No padding; used for blockchain addresses and IPFS CIDs",
    base62: "No padding; short-link IDs and compact ordered primary keys",
    base85: "Used by Git binary diffs and PDF streams; supports z for all-zero groups",
  },
  sampleHello: 'Hello toolbox',
}

export default { zh, en }
