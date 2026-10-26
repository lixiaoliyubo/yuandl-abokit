/**
 * 方法注释覆盖率检查（AST 精确版）。
 * ---------------------------------------------------------------------------
 * 需求 5：「vue、js、ts 页面中所有方法需要注释说明」。
 *
 * 🔴 为什么用 TypeScript 编译器 API 而不是正则：
 *    正则版 `classMethod` 会把 `if (...) {`、`t('key', {`、对象字面量方法
 *    一律当成方法 —— 实测 5979 次命中里只有 42 次真的在 class 块内，
 *    误报率 >99%。AST 能精确区分：
 *      · FunctionDeclaration / MethodDeclaration（class 里的方法）
 *      · FunctionExpression / ArrowFunction（具名赋值）
 *      · 普通调用表达式（**不是**方法，不统计）
 *
 * 判定「需要注释的方法」：
 *   · 函数声明 `function name(...)`
 *   · 类方法 / 对象字面量方法 `name(...) { }`
 *   · 具名箭头函数 `const name = (...) => ...`
 *
 * 不要求注释：
 *   · 匿名回调（`arr.map(x => ...)` 里的参数）—— 没有名字；
 *   · 单行箭头函数（`const f = () => 1`）—— 意图一目了然。
 *
 * 注释形态：紧邻上一行的行注释或块注释任意一种都算「有注释」。
 *
 * 用法：`node tools/check-fn-comments.cjs [--verbose]`
 */
const fs = require('node:fs')
const path = require('node:path')
const ts = require('typescript')

const SRC = path.resolve(__dirname, '../src')
const EXT = new Set(['.vue', '.ts', '.js', '.tsx', '.jsx'])

const verbose = process.argv.includes('--verbose')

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

/** 取 <script> 块内容（.vue）与起始行偏移；非 .vue 则是全文 */
function scriptOf(file, text) {
  if (path.extname(file) !== '.vue') {
    return { code: text, offset: 0 }
  }
  const m = /<script[^>]*>([\s\S]*?)<\/script>/.exec(text)
  if (!m) return null
  return { code: m[1], offset: text.slice(0, m.index).split(/\r?\n/).length }
}

/**
 * 遍历 AST，收集所有「具名函数」节点。
 * @returns {Array<{name,kind,line,lineText}>}
 */
function collectFunctions(code, fileName) {
  const sf = ts.createSourceFile(fileName, code, ts.ScriptTarget.Latest, true, ts.ScriptKind.TSX)
  const out = []

  /** 从节点里取函数名；取不到说明是匿名回调 → 不统计 */
  const nameOf = (node) => {
    if (
      ts.isFunctionDeclaration(node) ||
      ts.isFunctionExpression(node) ||
      ts.isMethodDeclaration(node) ||
      ts.isGetAccessorDeclaration(node) ||
      ts.isSetAccessorDeclaration(node)
    ) {
      return node.name ? node.name.getText(sf) : null
    }
    if (ts.isArrowFunction(node) || ts.isFunctionExpression(node)) {
      // 具名赋值：const name = (...) => ...
      const parent = node.parent
      if (ts.isVariableDeclaration(parent) && ts.isIdentifier(parent.name)) {
        return parent.name.getText(sf)
      }
      // class 字段赋值：name = (...) => ...
      if (ts.isPropertyDeclaration(parent) && ts.isIdentifier(parent.name)) {
        return parent.name.getText(sf)
      }
      return null
    }
    return null
  }

  const visit = (node) => {
    let kind = null
    if (ts.isFunctionDeclaration(node)) kind = 'function'
    else if (ts.isMethodDeclaration(node)) kind = 'method'
    else if (ts.isGetAccessorDeclaration(node) || ts.isSetAccessorDeclaration(node)) kind = 'accessor'
    else if (ts.isArrowFunction(node) || ts.isFunctionExpression(node)) kind = 'arrow'

    if (kind) {
      const name = nameOf(node)
      // 🔴 具名箭头函数的「名字」在变量声明上，注释应加在**声明行**，
      //    而不是在箭头函数体那一行。
      let anchor = node
      if (kind === 'arrow' && ts.isVariableDeclaration(node.parent)) anchor = node.parent

      const { line } = sf.getLineAndCharacterOfPosition(anchor.getStart(sf))
      const text = anchor.getText(sf).split('\n')[0].trim().slice(0, 100)

      if (name) out.push({ name, kind, line, lineText: text })
    }
    ts.forEachChild(node, visit)
  }

  visit(sf)
  return out
}

const missing = []
let total = 0

for (const file of collectFiles()) {
  const rel = path.relative(SRC, file).replace(/\\/g, '/')
  const text = fs.readFileSync(file, 'utf8')
  const s = scriptOf(file, text)
  if (!s) continue

  const lines = s.code.split(/\r?\n/)

  /** 往前找最近的非空行，看是不是注释 */
  const hasCommentAbove = (lineIdx) => {
    for (let i = lineIdx - 1; i >= 0 && i >= lineIdx - 3; i--) {
      const t = lines[i].trim()
      if (t === '') continue
      return t.startsWith('//') || t.startsWith('/*') || t.startsWith('*') || t.endsWith('*/')
    }
    return false
  }

  for (const fn of collectFunctions(s.code, file)) {
    // 单行箭头函数（`const f = () => 1`）不要求注释
    if (fn.kind === 'arrow' && !fn.lineText.includes('{')) continue

    total++
    if (!hasCommentAbove(fn.line)) {
      missing.push({
        rel,
        line: fn.line + 1 + s.offset,
        name: fn.name,
        kind: fn.kind,
        lineText: fn.lineText
      })
    }
  }
}

console.log(
  `方法总数 ${total}，缺注释 ${missing.length} 个（覆盖率 ${(((total - missing.length) / total) * 100 || 0).toFixed(1)}%）`
)

if (verbose) {
  const byFile = new Map()
  for (const m of missing) {
    if (!byFile.has(m.rel)) byFile.set(m.rel, [])
    byFile.get(m.rel).push(m)
  }
  for (const [rel, list] of [...byFile.entries()].sort((a, b) => b[1].length - a[1].length)) {
    console.log(`\n${rel}  (${list.length})`)
    for (const m of list.slice(0, 12)) {
      console.log(`  ${String(m.line).padStart(5)}  ${m.kind.padEnd(8)} ${m.name}`)
    }
    if (list.length > 12) console.log(`  …还有 ${list.length - 12} 个`)
  }
}

process.exit(missing.length === 0 ? 0 : 1)
