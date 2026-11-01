/**
 * 样式残片检测 —— 抓「批量替换 / 脚本改写」留下的碎片。
 * ---------------------------------------------------------------------------
 * 🔴 为什么需要它：本项目吃过两次亏 ——
 *   ① 字号令牌化脚本的偏移量 bug，把 119 个文件改成
 *      `cursor: pfont-size: var(--ydl-font-xs)-size: 12.5px;` 这种断句；
 *   ② 改写 `_base.scss` 时残留了一行孤立的 `<tim`（4 个字符的 HTML 片段），
 *      sass 直接报 `expected "{"` —— 整个站点编译不出来。
 *
 * 判据只收**零误报**的那几条：
 *   · 样式上下文里出现 `<` —— CSS 里 `<` 只可能出现在字符串 / url() 中；
 *   · 样式上下文里出现 JS 语句（const/let/function/return/import…）。
 *
 * ⚠️ 断句损坏（规则①那类）最终由 **sass 编译**报出来 —— 构建本身就是门禁。
 *    本脚本的价值是**在构建之前**把碎片指出来，改一行就能定位。
 *
 * 用法：`node tools/check-style-corruption.cjs`
 */
const fs = require('node:fs')
const path = require('node:path')

const SRC = path.resolve(__dirname, '../src')
const EXT = new Set(['.vue', '.scss', '.css'])

/** 收集要检查的文件 */
function collectFiles() {
  const out = []
  ;(function walk(dir) {
    for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
      const p = path.join(dir, entry.name)
      if (entry.isDirectory()) walk(p)
      else if (EXT.has(path.extname(entry.name))) out.push(p)
    }
  })(SRC)
  return out
}

/** 去掉字符串字面量与 url(...) —— 里面的 `<` 是合法的 */
function stripLiterals(line) {
  return line
    .replace(/url\([^)]*\)/gi, 'url(…)')
    .replace(/"[^"]*"/g, '""')
    .replace(/'[^']*'/g, "''")
}

/**
 * 标记「哪些行属于样式上下文」。
 * @returns {boolean[]} 下标 0 对应第 1 行
 */
function styleLineMask(file, text, lines) {
  const mask = new Array(lines.length + 2).fill(false)

  if (path.extname(file) !== '.vue') {
    for (let i = 0; i <= lines.length; i++) mask[i] = true
    return mask
  }

  const re = /<style[^>]*>([\s\S]*?)<\/style>/g
  let m
  while ((m = re.exec(text)) !== null) {
    const tagLine = text.slice(0, m.index).split(/\r?\n/).length
    const closeLine = text.slice(0, m.index + m[0].length).split(/\r?\n/).length
    for (let i = tagLine + 1; i <= closeLine - 1 && i < mask.length; i++) {
      mask[i] = true
    }
  }
  return mask
}

const problems = []

for (const file of collectFiles()) {
  const rel = path.relative(SRC, file).replace(/\\/g, '/')
  const text = fs.readFileSync(file, 'utf8')
  const lines = text.split(/\r?\n/)
  const mask = styleLineMask(file, text, lines)

  let inBlockComment = false

  lines.forEach((raw, idx) => {
    if (!mask[idx + 1]) return

    // ---- 块注释跨行：必须按行推进状态，否则注释里的 `<b>` 会被当成碎片 ----
    let line = raw
    if (inBlockComment) {
      const end = line.indexOf('*/')
      if (end < 0) return
      line = line.slice(end + 2)
      inBlockComment = false
    }
    const open = line.indexOf('/*')
    if (open >= 0) {
      const close = line.indexOf('*/', open + 2)
      if (close < 0) {
        inBlockComment = true
        return
      }
      line = line.slice(0, open) + ' ' + line.slice(close + 2)
    }

    // ---- SCSS 的 `//` 行注释也要去掉 ----
    const slash = line.indexOf('//')
    if (slash >= 0 && !/["']/.test(line.slice(0, slash))) {
      line = line.slice(0, slash)
    }

    line = stripLiterals(line)
    const trimmed = line.trim()
    if (trimmed === '') return

    // ---- 规则一：样式里出现 HTML 标签起始符 → 一定是碎片 ----
    if (/</.test(line)) {
      problems.push({ rel, line: idx + 1, text: raw.trim(), why: '样式里出现 "<"（HTML 片段）' })
      return
    }

    // ---- 规则二：JS 语句混进样式 ----
    //   ⚠️ `var(--x)` 是 CSS 自定义属性函数，不是 JS 的 var —— 必须排除。
    if (/^(const|let|var|function|return|import|export|if|for|while)\s+[A-Za-z_$]/.test(trimmed)) {
      problems.push({ rel, line: idx + 1, text: raw.trim(), why: '样式里混进了 JS 代码' })
    }
  })
}

if (problems.length === 0) {
  console.log('✅ 未发现样式残片')
  process.exit(0)
}

console.log(`❌ 发现 ${problems.length} 处样式残片：\n`)
problems.slice(0, 60).forEach((p) => {
  console.log(`  ${p.rel}:${p.line}  ${p.why}`)
  console.log(`     ${p.text.slice(0, 140)}`)
})
if (problems.length > 60) {
  console.log(`\n  …还有 ${problems.length - 60} 处`)
}
process.exit(1)
