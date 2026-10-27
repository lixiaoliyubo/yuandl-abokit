/**
 * htmlCodec 页的词条（中文 / English 成对）。
 *
 * 🔴 与其它页面一样：两种语言在同一文件里对照，改的时候不可能漏改一边。 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
      encode: "编码",
      decode: "解码",
      placeholder: "输入要编码或解码的 HTML",
    } as const

const en: PageMessages<typeof zh> = {
      encode: "Encode",
      decode: "Decode",
      placeholder: "Enter the HTML to encode or decode",
    }

export default { zh, en }
