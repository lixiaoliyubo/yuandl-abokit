/**
 * 字符串工具夹具生成器
 * ----------------------------------------------------------------------------
 * 产出 fixtures/string-utils.fixtures.json 与 string-utils.reference.json。
 *
 * ⚠️ 约束（踩过）：
 *   ① fixture 的 text 是**旧版 TextBox 语义 = CRLF 换行**（WPF TextBox 用 \r\n），
 *      这里用模板字符串写真实 LF，再用 `crlf()` 统一转 CRLF；
 *   ② 换行必须用模板字符串里的**真实换行**，不要手写 \n 转义（会被中间层改写）；
 *   ③ reference 由 `tools/oracle-string-utils` 转录旧 VM 产出（stdin → stdout）。
 *
 * 运行：node tools/fixtures/build-string-utils-fixtures.mjs
 */

import { execFileSync } from 'node:child_process'
import { writeFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

const here = dirname(fileURLToPath(import.meta.url))
const root = join(here, '..', '..')

/** 把 LF 转成 CRLF（模拟 WPF TextBox 的换行） */
const crlf = (s) => s.replace(/\n/g, '\r\n')

const fixtures = []
const push = (name, text, selections = [0]) => {
  fixtures.push({ name, text: crlf(text), selections })
}

/* ---------------------------------------------------------------- 大小写 / 命名 */

push('empty', ``)
push('single-word', `hello`)
push('two-words', `hello world`)
push('sentence', `hello world. how are you?`)
push('multi-sentence', `This is a test. Yes! Really?`)
push('camel-source', `thisIsCamelCase`)
push('snake-source', `this_is_snake`)
push('kebab-source', `this-is-kebab`)
push('mixed-separators', `foo bar_baz-qux`)
push('consecutive-spaces', `a  b   c`)
push('leading-trailing-space', `  hello  `)
push('tabs', `a\tb\tc`)
push('punctuation-heavy', `a, b; c: d! e? f.`)
push('numbers', `abc123 def456`)

/* ---------------------------------------------------------------- 多行 / 换行 */

push('crlf-3lines', `first line
second line
third line`, [0, 5, 11, 12, 13, 26])
push('mixed-case-lines', `Apple
banana
Cherry
apple`)
push('sort-numbers', `10
2
1
20`)
push('sort-last-word', `John Smith
Jane Doe
Bob`)
push('empty-lines', `a

b`)
push('leading-newline', `
abc
`)
push('cr-only', `a\rb\rc`)

/* ---------------------------------------------------------------- Unicode */

push('chinese', `你好世界`)
push('chinese-mixed', `中文 English 混合`)
push('chinese-sentence', `这是第一句。这是第二句！这是第三句？`)
push('accents', `café naïve résumé`)
push('special-chars', `ß İ é Ñ ø`)
push('german-eszett', `straße STRAẞE groß ß`)
push('emoji', `hello 😀 world 🚀`)
push('emoji-only', `😀😀`)
push('emoji-mixed', `中文😀emoji`)
push('duplicate-words', `apple apple banana`)
push('whitespace-only', `   `)
push('long-text', `The quick brown fox jumps over the lazy dog. The quick brown fox jumps over the lazy dog again.`)

/* ---------------------------------------------------------------- 自检 */

const names = fixtures.map((item) => item.name)
const duplicated = names.filter((name, index) => names.indexOf(name) !== index)
if (duplicated.length > 0) {
  throw new Error(`夹具名重复：${duplicated.join(', ')}`)
}
// 自检：确认没有把 \n 改写掉（真实换行应保留为 LF，再被 crlf 转成 CRLF）
const sample = fixtures.find((f) => f.name === 'crlf-3lines')
if (!sample || !sample.text.includes('\r\n')) {
  throw new Error('自检失败：多行夹具的 CRLF 转换未生效')
}

writeFileSync(join(here, 'string-utils.fixtures.json'), `${JSON.stringify(fixtures, null, 2)}\n`, 'utf8')
console.log(`已写出 ${fixtures.length} 条 StringUtils 夹具 → fixtures/string-utils.fixtures.json`)

/* ---------------------------------------------------------------- 生成基准 */

const exe = join(root, 'tools/oracle-string-utils/bin/Release/net8.0/StringUtilsOracle.exe')
const reference = execFileSync(exe, [], { input: JSON.stringify(fixtures), encoding: 'utf8' })
writeFileSync(join(here, 'string-utils.reference.json'), `${reference}\n`, 'utf8')
console.log(`已生成 ${fixtures.length} 条 StringUtils 基准 → fixtures/string-utils.reference.json`)
