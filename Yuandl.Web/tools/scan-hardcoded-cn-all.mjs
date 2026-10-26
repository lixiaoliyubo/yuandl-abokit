#!/usr/bin/env node
/**
 * 全站硬编码中文扫描（src/ 全覆盖，含布局层与组件）。
 *
 * 与 `scan-hardcoded-cn.mjs` 的区别：
 *   - 范围从 `src/views` 扩到整个 `src/`（**布局层 App.vue 也在内** ——
 *     之前只扫 views，导致侧边栏「菜单加载失败」这类壳层文案被漏掉）；
 *   - 🔴 修正换行计数 bug（旧的版本遇到块注释会把后续行号算错）；
 *   - 排除 `src/locales/`（词条本身就是中文，属于翻译源，不算硬编码）。
 *
 * 判定规则（贴近「真实可见文案」）：
 *   - 跳过注释（// / 块注释 / HTML 注释）
 *   - 跳过 import 行
 *   - 剩余含中日韩统一表意文字的行都算残留
 *
 * 用法：node tools/scan-hardcoded-cn-all.mjs
 */
import fs from 'node:fs'
import path from 'node:path'
import { fileURLToPath } from 'node:url'

const __dirname = path.dirname(fileURLToPath(import.meta.url))
const ROOT = path.resolve(__dirname, '..')
const SRC = path.join(ROOT, 'src')
const CJK = /[\u4e00-\u9fff]/

/** 收集 src 下所有 .vue / .ts（排除 locales） */
function collect(dir, out = []) {
  for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
    if (e.name === 'locales' || e.name === 'node_modules') continue
    const p = path.join(dir, e.name)
    if (e.isDirectory()) collect(p, out)
    else if (/\.(vue|ts)$/.test(e.name) && !e.name.endsWith('.d.ts')) out.push(p)
  }
  return out
}

/**
 * 把注释和字符串字面量挖掉（用等长空白替换，保持行列号不变）。
 * 🔴 块注释必须保留其中的换行 —— 否则后面的行号全错。
 */
function blank(src) {
  const out = []
  let i = 0
  const n = src.length
  const push = (ch) => out.push(ch)
  const blankRange = (from, to) => {
    for (let k = from; k < to; k++) push(src[k] === '\n' ? '\n' : ' ')
  }
  while (i < n) {
    const c = src[i]
    if (c === '<' && src.startsWith('<!--', i)) {
      const end = src.indexOf('-->', i + 4)
      const stop = end < 0 ? n : end + 3
      blankRange(i, stop)
      i = stop
      continue
    }
    if (c === '/' && src[i + 1] === '/') {
      let j = i
      while (j < n && src[j] !== '\n') j++
      blankRange(i, j)
      i = j
      continue
    }
    if (c === '/' && src[i + 1] === '*') {
      const end = src.indexOf('*/', i + 2)
      const stop = end < 0 ? n : end + 2
      blankRange(i, stop)
      i = stop
      continue
    }
    if (c === '"' || c === "'" || c === '`') {
      const q = c
      let j = i + 1
      while (j < n) {
        if (src[j] === '\\') {
          j += 2
          continue
        }
        if (src[j] === q) {
          j++
          break
        }
        if (src[j] === '\n' && q !== '`') break
        j++
      }
      blankRange(i, j)
      i = j
      continue
    }
    push(c)
    i++
  }
  return out.join('')
}

const files = collect(SRC)
let total = 0
const perFile = []

for (const f of files) {
  const src = fs.readFileSync(f, 'utf8')
  const lines = blank(src).split(/\r?\n/)
  const hits = []
  lines.forEach((line, idx) => {
    if (!CJK.test(line)) return
    // import 行不算
    if (/^\s*import\b/.test(line)) return
    hits.push({ line: idx + 1, text: line.trim() })
  })
  if (hits.length) {
    perFile.push({ file: path.relative(ROOT, f), hits })
    total += hits.length
  }
}

console.log(`⚠ 发现 ${total} 行疑似残留中文（${files.length} 个文件）：\n`)
for (const { file, hits } of perFile) {
  console.log(`── ${file} (${hits.length})`)
  for (const h of hits) {
    console.log(`   L${h.line}: ${h.text.slice(0, 160)}`)
  }
  console.log('')
}
console.log(`合计 ${total} 行 / ${perFile.length} 个文件`)
