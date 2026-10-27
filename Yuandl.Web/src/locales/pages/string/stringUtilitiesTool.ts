/**
 * stringUtilitiesTool 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 转换 / 排序按钮的**中文名**在 `ops` / `sorts` 下；
 *   英文侧直接用该命名规范的标准英文名（camelCase、CONSTANT_CASE 等）——
 *   这些是**技术名词**，不翻译。
 * - 单词分布 / 字符分布的统计结果是**被展示的数据**，不翻译。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  sortHeading: "排序行",
  stringPane: "字符串",
  paste: "粘贴",
  copy: "复制",
  inputPlaceholder: "在此输入文本…",
  selectionTitle: "选择",
  statisticsTitle: "统计",
  wordDistribution: "单词分布",
  charDistribution: "字符分布",
  copied: "复制成功",
  copyFailed: "复制失败：{msg}",
  pasteFailed: "粘贴失败：{msg}",
  stats: {
    line: "行：",
    column: "列：",
    position: "位置：",
    characters: "字符：",
    words: "单词：",
    lines: "行：",
    sentences: "句子：",
    paragraphs: "段落：",
    bytes: "字节：",
  },
  ops: {
    original: "原始字符串",
    sentenceCase: "句子首字母大写转换",
    lowerCase: "小写转换",
    upperCase: "大写转换（UPPER CASE）",
    titleCase: "单词首字母大写转换（Title Case）",
    camelCase: "驼峰式命名法转换（camelCase）",
    pascalCase: "帕斯卡命名法转换（PascalCase）",
    snakeCase: "蛇形命名法转换（snake_case）",
    constantCase: "常量大写转换（CONSTANT_CASE）",
    kebabCase: "短横线命名法转换（kebab-case）",
    cobolCase: "变量字母大写转换（COBOL-CASE）",
    trainCase: "变量首字母大写转换（Train-Case）",
    alternatingCase: "交替大小写转换（aLtErNaTiNg cAsE）",
    inverseCase: "反式交替大小写转换（InVeRsE CaSe）",
  },
  sorts: {
    alphabetize: "按字母升序",
    reverseAlphabetize: "按字母降序",
    alphabetizeLast: "按最后一个单词字母升序",
    reverseAlphabetizeLast: "按最后一个单词字母降序",
    reverse: "反向",
    randomize: "随机",
  },
} as const

const en: PageMessages<typeof zh> = {
  sortHeading: "Sorting",
  stringPane: "Text",
  paste: "Paste",
  copy: "Copy",
  inputPlaceholder: "Enter text here…",
  selectionTitle: "Selection",
  statisticsTitle: "Statistics",
  wordDistribution: "Word distribution",
  charDistribution: "Character distribution",
  copied: "Copied",
  copyFailed: "Copy failed: {msg}",
  pasteFailed: "Paste failed: {msg}",
  stats: {
    line: "Line:",
    column: "Column:",
    position: "Position:",
    characters: "Characters:",
    words: "Words:",
    lines: "Lines:",
    sentences: "Sentences:",
    paragraphs: "Paragraphs:",
    bytes: "Bytes:",
  },
  ops: {
    original: "Original string",
    sentenceCase: "Sentence case",
    lowerCase: "Lower case",
    upperCase: "UPPER CASE",
    titleCase: "Title Case",
    camelCase: "camelCase",
    pascalCase: "PascalCase",
    snakeCase: "snake_case",
    constantCase: "CONSTANT_CASE",
    kebabCase: "kebab-case",
    cobolCase: "COBOL-CASE",
    trainCase: "Train-Case",
    alternatingCase: "aLtErNaTiNg cAsE",
    inverseCase: "InVeRsE CaSe",
  },
  sorts: {
    alphabetize: "A to Z",
    reverseAlphabetize: "Z to A",
    alphabetizeLast: "Last word A to Z",
    reverseAlphabetizeLast: "Last word Z to A",
    reverse: "Reverse",
    randomize: "Random",
  },
}

export default { zh, en }
