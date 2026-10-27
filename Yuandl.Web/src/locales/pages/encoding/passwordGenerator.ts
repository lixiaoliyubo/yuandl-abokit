/**
 * passwordGenerator 页的词条（中文 / English 成对）。
 *
 * 🔴 与其它页面一样：两种语言在同一文件里对照，改的时候不可能漏改一边。 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
      digits: "数字",
      upper: "大写字母",
      lower: "小写字母",
      special: "特殊字符",
      lengthLabel: "密码长度：",
      countLabel: "生成数量：",
      generate: "生成",
      copy: "复制",
      outputPlaceholder: "生成的密码将显示在这里",
      needOneType: "请至少选择一种字符类型",
      copied: "复制成功",
      copyFailed: "复制失败：{msg}",
    } as const

const en: PageMessages<typeof zh> = {
      digits: "Digits",
      upper: "Uppercase letters",
      lower: "Lowercase letters",
      special: "Special characters",
      lengthLabel: "Password length:",
      countLabel: "Count:",
      generate: "Generate",
      copy: "Copy",
      outputPlaceholder: "Generated passwords appear here",
      needOneType: "Select at least one character type",
      copied: "Copied",
      copyFailed: "Copy failed: {msg}",
    }

export default { zh, en }
