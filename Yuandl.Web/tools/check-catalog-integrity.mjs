#!/usr/bin/env node
/**
 * 词条文件体检：检查 src/locales/pages/*.ts 的
 *   1. `{X}` 未转成 `{p0}`（运行时 vue-i18n 找不到变量 → 渲染出字面量 `{X}`）
 *   2. zh/en 段 key 不一致（`PageMessages<typeof zh>` 编译期会报错，但先自查更友好）
 *   3. 同一 key 在 zh/en 里语义错位（zh 值相同但 en 值不同 → 翻译串味）
 *   4. 重复 key
 *
 * 用法：node tools/check-catalog-integrity.mjs
 */
import fs from 'node:fs'
import path from 'node:path'
import { fileURLToPath } from 'node:url'

const __dirname = path.dirname(fileURLToPath(import.meta.url))
const PAGES = path.resolve(__dirname, '../src/locales/pages')

function parse(src) {
  const zhStart = src.indexOf('const zh = {')
  const enStart = src.indexOf('const en')
  if (zhStart < 0 || enStart < 0) return null
  const enEnd = src.indexOf('export default', enStart)
  // 🔴 只取**顶层** key（行首恰好 2 个空格）——
  //    嵌套对象里的 key 缩进更深，不能算进来（否则误报"重复 key"）。
  const re = /^ {2}([A-Za-z_$][\w$]*)\s*:\s*('(?:[^'\\]|\\.)*'|"(?:[^"\\]|\\.)*")/gm

  function pick(from, to) {
    const body = src.slice(from, to)
    const out = new Map()
    const dups = []
    let m
    while ((m = re.exec(body))) {
      if (out.has(m[1])) dups.push(m[1])
      out.set(m[1], m[2])
    }
    return { map: out, dups }
  }

  const zh = pick(zhStart, enStart)
  const en = pick(enStart, enEnd < 0 ? src.length : enEnd)
  return { zh, en }
}

const problems = []

for (const f of fs.readdirSync(PAGES)) {
  if (!f.endsWith('.ts')) continue
  const file = path.join(PAGES, f)
  const src = fs.readFileSync(file, 'utf8')
  const parsed = parse(src)
  if (!parsed) continue
  const { zh, en } = parsed

  // 1. {X} 未转换
  for (const [key, val] of [...zh.map, ...en.map]) {
    if (/\{X\}/.test(val)) {
      problems.push({ file: f, type: '{X} 未转成 {p0}', key, val })
    }
  }

  // 2. key 不一致
  for (const key of zh.map.keys()) {
    if (!en.map.has(key)) problems.push({ file: f, type: 'en 段缺 key', key })
  }
  for (const key of en.map.keys()) {
    if (!zh.map.has(key)) problems.push({ file: f, type: 'zh 段缺 key', key })
  }

  // 3. 同一 zh 值对应多个 en 值 → 翻译串味
  const zhToEn = new Map()
  for (const [key, zv] of zh.map) {
    const ev = en.map.get(key)
    if (ev === undefined) continue
    if (!zhToEn.has(zv)) zhToEn.set(zv, new Set())
    zhToEn.get(zv).add(ev)
  }
  for (const [zv, evs] of zhToEn) {
    if (evs.size > 1) {
      problems.push({
        file: f,
        type: '同一 zh 值对应多个 en 值（翻译串味）',
        key: JSON.stringify(zv),
        val: [...evs].join('  ||  '),
      })
    }
  }

  // 4. 重复 key
  for (const d of [...new Set(zh.dups), ...new Set(en.dups)]) {
    problems.push({ file: f, type: '重复 key', key: d, val: '' })
  }
}

if (!problems.length) {
  console.log('✅ 所有词条文件结构完好（占位符 / key 对齐 / 翻译一致性）')
  process.exit(0)
}

console.log(`⚠ 发现 ${problems.length} 处词条文件问题：\n`)
const byFile = new Map()
for (const p of problems) {
  if (!byFile.has(p.file)) byFile.set(p.file, [])
  byFile.get(p.file).push(p)
}
for (const [f, list] of byFile) {
  console.log(`── ${f}`)
  list.forEach((p) => {
    console.log(`   [${p.type}] ${p.key}`)
    if (p.val) console.log(`      ${p.val.slice(0, 130)}`)
  })
}
