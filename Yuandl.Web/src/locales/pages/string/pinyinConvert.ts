/**
 * 拼音转换页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {

  inputTitle: "输入（{count} 字）",
  inputPlaceholder: "输入中文文本…",
  pinyinTitle: "拼音转换",
  toneSymbol: "声调符号",
  toneNumber: "声调数字",
  toneNone: "无声调",
  useV: "ü 用 v",
  firstLetterOnly: "只取首字母",
  separatorPlaceholder: "分隔符",
  copyPinyin: "复制拼音",
  copyConverted: "复制简繁结果",
  polyphonicTip: "多音字按整句智能匹配（如「重庆」「银行」「长大」）；分段视图便于逐字对齐",
  convertTitle: "简繁转换",
  convS2t: "简 → 繁（大陆）",
  convT2s: "繁 → 简",
  convS2hk: "简 → 繁（香港）",
  convTw2s: "繁（台湾）→ 简",
  convHk2s: "繁（香港）→ 简",
  openccTip: "基于 OpenCC 词库：不只是逐字映射，「内存」「软件」「鼠标」等词汇按目标地区习惯转换（如「内存→記憶體」「软件→軟體」）",
  sampleText: '中文工具箱，长风破浪会有时。',
} as const

const en: PageMessages<typeof zh> = {

  inputTitle: "Input ({count} chars)",
  inputPlaceholder: "Enter Chinese text…",
  pinyinTitle: "Pinyin conversion",
  toneSymbol: "Tone marks",
  toneNumber: "Tone numbers",
  toneNone: "No tone",
  useV: "ü written as v",
  firstLetterOnly: "Initials only",
  separatorPlaceholder: "Separator",
  copyPinyin: "Copy pinyin",
  copyConverted: "Copy conversion result",
  polyphonicTip:
    "Polyphonic characters are matched against the whole sentence (e.g. 「重庆」「银行」「长大」); the segmented view makes it easy to align them one by one",
  convertTitle: "Simplified / traditional conversion",
  convS2t: "Simplified → traditional (mainland)",
  convT2s: "Traditional → simplified",
  convS2hk: "Simplified → traditional (Hong Kong)",
  convTw2s: "Traditional (Taiwan) → simplified",
  convHk2s: "Traditional (Hong Kong) → simplified",
  openccTip:
    "Based on the OpenCC dictionary: not just per-character mapping — words such as 「内存」「软件」「鼠标」 follow the conventions of the target region (e.g. 「内存→記憶體」「软件→軟體」)",
  sampleText: '中文工具箱，长风破浪会有时。',
}

export default { zh, en }
