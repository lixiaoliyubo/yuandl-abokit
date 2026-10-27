/**
 * stringEscape 页的词条（中文 / English 成对）。
 *
 * 🔴 与其它页面一样：两种语言在同一文件里对照，改的时候不可能漏改一边。 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
      encode: "转义",
      decode: "反转义",
      placeholder: "输入含控制字符的文本，转义为 \\n \\r \\t 等可见形式；反转义则反向还原",
    } as const

const en: PageMessages<typeof zh> = {
      encode: "Escape",
      decode: "Unescape",
      placeholder: "Enter text with control characters to escape them as visible \\n \\r \\t; unescape reverses it",
    }

export default { zh, en }
