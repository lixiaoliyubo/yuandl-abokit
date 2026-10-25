/**
 * graphqlFormat 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 说明：**示例 GraphQL 代码本身是数据**（不翻译，含中文注释的那段也保留原样）；
 *      界面文案与结构校验的提示语才走词条。
 */

import type { PageMessages } from '../catalog-types/types'

const zh = {
  title: "GraphQL 格式化",
  hint: "美化 / 压缩 / 结构校验 / 操作与变量提取，零依赖手写分词",
  sample: "示例",
  clear: "清空",
  pretty: "美化",
  minify: "压缩",
  issueCount: "结构问题：{count} 个",
  checkPassed: "结构检查通过",
  issueAtLine: "第 {line} 行：{msg}",
  inputPane: "输入",
  outputPane: "输出",
  copy: "复制",
  inputPlaceholder: "粘贴 GraphQL query / mutation / schema…",
  outputPlaceholder: "结果…",
  opsTitle: "操作",
  varsTitle: "变量声明",
  fragmentsTitle: "Fragment",
  directivesTitle: "指令",
  aliasCount: "别名引用约 {count} 处",
  anonymous: "（匿名）",
  cheatTitle: "语法速查（点击展开）",
  // ---- 结构校验的提示语 ----
  errBlockStringUnclosed: "块字符串未闭合（\"\"\"）",
  errStringUnclosed: "字符串未闭合",
  errExtraChar: "多余的 {ch}",
  errMismatch: "{ch} 与第 {line} 行的 {open} 不配对",
  errUnclosed: "{ch} 未闭合",
  // ---- 速查表各条标题 ----
  cheatBasic: "基础查询",
  cheatVars: "变量 + 默认值",
  cheatAlias: "别名",
  cheatDirective: "指令",
  cheatFragment: "Fragment 复用",
  cheatMutation: "变更 Mutation",
  copied: "已复制",
} as const

const en: PageMessages<typeof zh> = {
  title: "GraphQL formatter",
  hint: "Pretty-print / minify / structural validation / operation and variable extraction — hand-written tokenizer, zero dependencies",
  sample: "Sample",
  clear: "Clear",
  pretty: "Pretty",
  minify: "Minify",
  issueCount: "Structural issues: {count}",
  checkPassed: "Structure check passed",
  issueAtLine: "Line {line}: {msg}",
  inputPane: "Input",
  outputPane: "Output",
  copy: "Copy",
  inputPlaceholder: "Paste a GraphQL query / mutation / schema…",
  outputPlaceholder: "Result…",
  opsTitle: "Operations",
  varsTitle: "Variables",
  fragmentsTitle: "Fragments",
  directivesTitle: "Directives",
  aliasCount: "Alias references: about {count}",
  anonymous: "(anonymous)",
  cheatTitle: "Syntax cheat sheet (click to expand)",
  // ---- Structural validation messages ----
  errBlockStringUnclosed: "Block string is not closed (\"\"\")",
  errStringUnclosed: "String is not closed",
  errExtraChar: "Unexpected {ch}",
  errMismatch: "{ch} does not match the {open} opened on line {line}",
  errUnclosed: "{ch} is not closed",
  // ---- Cheat sheet titles ----
  cheatBasic: "Basic query",
  cheatVars: "Variables and defaults",
  cheatAlias: "Aliases",
  cheatDirective: "Directives",
  cheatFragment: "Fragment reuse",
  cheatMutation: "Mutation",
  copied: "Copied",
}

export default { zh, en }
