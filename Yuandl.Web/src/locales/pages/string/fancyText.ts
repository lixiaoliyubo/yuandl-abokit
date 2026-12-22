/**
 * fancyText 页的词条（中文 / English 成对）。
 * 两种语言在同一文件里对照，改的时候不可能漏改一边。
 * 
 *   `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {

  inputLabel: "输入文本：",
  placeholder: "输入要转换的文本，输入即转换",
  emptyDesc: "输入文本后显示全部变体",
  copied: "已复制",
  copyFailed: "复制失败：{msg}",
  style: {
    bold: "粗体",
    italic: "斜体",
    boldItalic: "粗斜体",
    script: "花体",
    boldScript: "粗花体",
    fraktur: "哥特体",
    doubleStruck: "空心体 𝔻",
    sans: "无衬线",
    sansBold: "无衬线粗体",
    sansItalic: "无衬线斜体",
    monospace: "等宽",
    smallCaps: "小型大写",
    fullwidth: "全角",
    superscript: "上标",
    subscript: "下标",
    strikethrough: "删除线",
    underline: "下划线",
    overline: "上划线",
  },
  sampleText: '阿波技术栈开发站 Hello 123',
} as const

const en: PageMessages<typeof zh> = {

  inputLabel: "Input text:",
  placeholder: "Type the text to convert; it converts as you type",
  emptyDesc: "All variants appear once you enter some text",
  copied: "Copied",
  copyFailed: "Copy failed: {msg}",
  style: {
    bold: "Bold",
    italic: "Italic",
    boldItalic: "Bold Italic",
    script: "Script",
    boldScript: "Bold Script",
    fraktur: "Fraktur",
    doubleStruck: "Double-struck 𝔻",
    sans: "Sans-serif",
    sansBold: "Sans-serif Bold",
    sansItalic: "Sans-serif Italic",
    monospace: "Monospace",
    smallCaps: "Small Caps",
    fullwidth: "Fullwidth",
    superscript: "Superscript",
    subscript: "Subscript",
    strikethrough: "Strikethrough",
    underline: "Underline",
    overline: "Overline",
  },
  sampleText: 'Abo Tech Stack Dev Station Hello 123',
}

export default { zh, en }
