#!/usr/bin/env node
/**
 * 全量词条编译验证 —— 把**每一条**词条都过一遍 vue-i18n 的 message 编译器。
 *
 * 用法：npx vite-node tools/check-catalog-compile.mjs
 *
 * ---------------------------------------------------------------------------
 * 🔴 为什么需要这个脚本
 *
 * 静态检查（`check-i18n-special-chars.cjs`）只能覆盖已知的特殊字符。
 * 但 vue-i18n 的 message 编译器还有别的坑，而且**报错是运行时才炸**：
 * 词条所在的那一页整块渲染失败（App.vue 捕获后显示「页面加载失败」），
 * 控制台报 `SyntaxError: 2` / `SyntaxError: 10`，堆栈在 vue-i18n 内部。
 *
 * 实测踩过的两次：
 *   1. 裸 `@` → `Invalid linked format`（@ 是 linked message 起始符）
 *   2. 裸 `||` → `Plural must have messages`（| 是复数分隔符）
 *
 * 本脚本把**所有命名空间的所有词条**逐条 `t()` 一遍，
 * 编译不过的直接报出**完整 key 路径** —— 精确定位，不用猜。
 *
 * ---------------------------------------------------------------------------
 * 🔴 关键：必须走**真实 import**（vite-node），不能自己解析词条文件
 *
 * 词条值在源码里是**转义前**的形态（源码 `\\|` = 运行时 `\|` = 输出 `|`），
 * 两层解析只差一层就会得出相反结论。
 *
 * 之前用正则从文件里抠字符串来判断，等于拿「源码形态」去喂编译器 ——
 * 于是把**本来正确**的 `\\|` 报成「裸竖线」，误报一片。
 *
 * 走真实 import 时，拿到的是 **TS 解析后的运行时值**，
 * 和浏览器里跑的完全是同一个东西，判断才准。
 */
import zhCN from '../src/locales/zh-CN'
import enUS from '../src/locales/en-US'
import { createI18n } from 'vue-i18n'

/** 递归摊平成 `path → 字符串` 列表 */
function flatten(node, prefix, out) {
  for (const [k, v] of Object.entries(node)) {
    const p = prefix ? `${prefix}.${k}` : k
    if (typeof v === 'string') out.push([p, v])
    else if (v && typeof v === 'object') flatten(v, p, out)
  }
  return out
}

const TREES = [
  ['zh-CN', zhCN],
  ['en-US', enUS],
]

let total = 0
const failures = []

for (const [locale, tree] of TREES) {
  const i18n = createI18n({
    legacy: false,
    locale,
    fallbackLocale: 'zh-CN',
    messages: { 'zh-CN': zhCN, 'en-US': enUS },
  })
  for (const [p, v] of flatten(tree, '', [])) {
    total++
    try {
      i18n.global.t(p)
    } catch (e) {
      failures.push({ locale, key: p, value: v, message: String(e.message).split('\n')[0] })
    }
  }
}

if (!failures.length) {
  console.log(`✅ 全部 ${total} 条词条（zh-CN + en-US）编译通过`)
  process.exit(0)
}

console.log(`❌ ${failures.length} / ${total} 条词条编译失败：\n`)
for (const f of failures) {
  console.log(`  [${f.locale}] ${f.key}`)
  console.log(`      ${JSON.stringify(f.value).slice(0, 110)}`)
  console.log(`      → ${f.message}`)
  console.log('')
}
console.log('修复提示：')
console.log('  竖线 → 源码写 \\\\|   花括号 → 源码写 \\\\{ \\\\}   @ → 源码写 \\\\@')
console.log('  （两个反斜杠；单个会被 TS 字符串层吃掉，运行时仍是裸字符）')
process.exit(1)
