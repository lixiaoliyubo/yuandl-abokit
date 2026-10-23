// 扫描 .vue/.ts 源码里的中文字符串字面量与模板文本，输出频次清单（i18n 词典依据）
import fs from 'node:fs'
import path from 'node:path'

const ROOT = 'src'
const exts = new Set(['.vue', '.ts'])
const files = []
;(function walk(dir) {
  for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
    const p = path.join(dir, e.name)
    if (e.isDirectory()) walk(p)
    else if (exts.has(path.extname(e.name))) files.push(p)
  }
})(ROOT)

const freq = new Map()
const CJK = /[\u4e00-\u9fff]/
function add(s) {
  const t = s.trim()
  if (!t || !CJK.test(t)) return
  // 拆短语：按标点/空白切，保留含中文片段
  const parts = t.split(/[，。；：、！？（）《》“”‘’…—\s·]+/).filter((x) => CJK.test(x))
  for (const p of parts) {
    if (p.length >= 2 && p.length <= 20) freq.set(p, (freq.get(p) || 0) + 1)
  }
  // 整句（词典精确匹配用）
  if (t.length <= 40) freq.set(t, (freq.get(t) || 0) + 1)
}

for (const f of files) {
  const src = fs.readFileSync(f, 'utf8')
  const tpl = src.replace(/<script[\s\S]*?<\/script>/g, '')
  for (const m of tpl.matchAll(/>([^<>{}]+)</g)) add(m[1])
  for (const m of tpl.matchAll(/(?:label|title|placeholder|tooltip|text|description|content)="([^"]*[\u4e00-\u9fff][^"]*)"/g)) add(m[1])
  const script = src.match(/<script[^>]*>([\s\S]*?)<\/script>/)?.[1] ?? ''
  for (const m of script.matchAll(/["'`]([^"'`\n]*[\u4e00-\u9fff][^"'`\n]*)["'`]/g)) add(m[1])
  if (f.endsWith('.ts')) for (const m of src.matchAll(/["'`]([^"'`\n]*[\u4e00-\u9fff][^"'`\n]*)["'`]/g)) add(m[1])
}

const out = [...freq.entries()].sort((a, b) => b[1] - a[1])
fs.writeFileSync('scripts/strings-report.txt', out.map(([k, v]) => `${v}\t${k}`).join('\n'))
console.log('unique phrases:', out.length, '| total occurrences:', out.reduce((s, [, v]) => s + v, 0))
