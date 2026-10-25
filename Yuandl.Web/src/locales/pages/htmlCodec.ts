/**
 * htmlCodec 页的词条（中文 / English 成对）。
 *
 * 🔴 与其它页面一样：两种语言在同一文件里对照，改的时候不可能漏改一边。
 *    `as const satisfies` 在编译期保证 `en` 与 `zh` 同构。
 */
export default {
    zh: {
      encode: "编码",
      decode: "解码",
      placeholder: "输入要编码或解码的 HTML",
    },
    en: {
      encode: "Encode",
      decode: "Decode",
      placeholder: "Enter the HTML to encode or decode",
    },
}
