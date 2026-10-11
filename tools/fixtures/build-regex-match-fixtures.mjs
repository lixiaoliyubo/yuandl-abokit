/**
 * 正则匹配夹具生成器
 * ----------------------------------------------------------------------------
 * 产出 fixtures/regex-tree.fixtures.json + regex-tree.reference.json（语法树）、
 *      fixtures/regex-code.fixtures.json + regex-code.reference.json（代码生成）。
 *
 * ⚠️ 正则里的反斜杠用 `String.raw` 写（`\d` 就是字面 `\d`），不要手写 `\\`，
 *    否则会被中间层改写成字面 `/` 之类。
 *
 * 运行：node tools/fixtures/build-regex-match-fixtures.mjs
 */

import { spawn } from 'node:child_process'
import { writeFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

const here = dirname(fileURLToPath(import.meta.url))
const root = join(here, '..', '..')
const exe = join(root, 'tools/oracle-regex-match/bin/Release/net8.0/RegexMatchOracle.exe')

/** 异步调 oracle（spawnSync 在 Windows 上对 .NET exe 会 EBUSY，改用异步 spawn） */
function runOracle(mode, input) {
  return new Promise((resolve, reject) => {
    const child = spawn(exe, [mode], { stdio: ['pipe', 'pipe', 'pipe'] })
    let stdout = ''
    let stderr = ''
    child.stdout.on('data', (d) => (stdout += d.toString('utf8')))
    child.stderr.on('data', (d) => (stderr += d.toString('utf8')))
    child.on('error', reject)
    child.on('close', (code) => {
      if (code === 0) {
        resolve(stdout)
      } else {
        reject(new Error(`oracle ${mode} 退出码 ${code}：${stderr}`))
      }
    })
    child.stdin.write(input)
    child.stdin.end()
  })
}

/* ---------------------------------------------------------------- 语法树 */

const treeFixtures = []
const tree = (name, pattern) => treeFixtures.push({ name, pattern })

tree('empty', '')
tree('anchor', String.raw`^abc$`)
tree('simple-group', String.raw`(abc)`)
tree('nested-group', String.raw`((ab)c)`)
tree('named-group', String.raw`(?<name>abc)`)
tree('named-group-quant', String.raw`(?<year>\d{4})`)
tree('lookahead', String.raw`(?=abc)`)
tree('lookbehind', String.raw`(?<=abc)`)
tree('negative-lookahead', String.raw`(?!abc)`)
tree('negative-lookbehind', String.raw`(?<!abc)`)
tree('noncapture', String.raw`(?:abc)`)
tree('ignorecase', String.raw`(?i:abc)`)
tree('char-class', String.raw`[a-z]`)
tree('char-class-quant', String.raw`[0-9]+`)
tree('escape-d', String.raw`\d+`)
tree('escape-w', String.raw`\w*`)
tree('escape-s', String.raw`\s`)
tree('escape-n', String.raw`\n`)
tree('fixed-repeat', String.raw`a{3}`)
tree('range-repeat', String.raw`a{2,4}`)
tree('open-repeat', String.raw`a{2,}`)
tree('lazy-repeat', String.raw`a+?`)
tree('alternation', String.raw`a|b|c`)
tree('dot', String.raw`a.b`)
tree('plain', String.raw`hello`)
tree('mixed', String.raw`^[a-z]+@\d{2,4}$`)
tree('complex-url', String.raw`(?<protocol>https?)://(?<host>[^/]+)/(?<path>.*)`)
tree('paren-escape', String.raw`\(abc\)`)
tree('bracket-escape', String.raw`\[abc\]`)
tree('error-quant', String.raw`a{,3}`)
tree('unicode-range', String.raw`[\u4e00-\u9fa5]`)
tree('or-with-group', String.raw`(a|b)c`)
tree('email-common', String.raw`[\w!#%&'+/=?^_` + '`' + String.raw`{|}~-]+)@(?:\w?.)+\w?`)
tree('qq-common', String.raw`[1-9][0-9]{4,}`)

/* ---------------------------------------------------------------- 代码生成 */

const LANGS = ['js', 'csharp', 'php', 'py', 'java', 'go', 'rb', 'vbnet']
const codeFixtures = []
const code = (name, pattern, text, lang) => codeFixtures.push({ name, pattern, text, lang })

const samples = [
  [String.raw`\d+`, 'abc123'],
  [String.raw`^[a-z]+@\d{2,4}$`, 'user@1234'],
  [String.raw`(?<year>\d{4})`, 'year 2024'],
  [String.raw`https?://\S+`, 'https://example.com'],
]

for (const [i, [pattern, text]] of samples.entries()) {
  for (const lang of LANGS) {
    code(`sample-${i}-${lang}`, pattern, text, lang)
  }
}
// 带引号/特殊字符的文本（测转义）
code('quote-text-js', String.raw`abc`, `say "hello" world`, 'js')
code('quote-text-java', String.raw`abc`, `say "hello" world`, 'java')
code('backslash-pattern-go', String.raw`\d+`, 'abc123', 'go')
code('backslash-pattern-js', String.raw`\d+`, 'abc123', 'js')

/* ---------------------------------------------------------------- 自检 + 写出 */

const treeNames = treeFixtures.map((x) => x.name)
const codeNames = codeFixtures.map((x) => x.name)
const dupTree = treeNames.filter((n, i) => treeNames.indexOf(n) !== i)
const dupCode = codeNames.filter((n, i) => codeNames.indexOf(n) !== i)
if (dupTree.length > 0 || dupCode.length > 0) {
  throw new Error(`夹具名重复：tree=[${dupTree}] code=[${dupCode}]`)
}

writeFileSync(join(here, 'regex-tree.fixtures.json'), `${JSON.stringify(treeFixtures, null, 2)}\n`, 'utf8')
writeFileSync(join(here, 'regex-code.fixtures.json'), `${JSON.stringify(codeFixtures, null, 2)}\n`, 'utf8')

const treeRef = await runOracle('tree', JSON.stringify(treeFixtures))
writeFileSync(join(here, 'regex-tree.reference.json'), `${treeRef}\n`, 'utf8')

const codeRef = await runOracle('code', JSON.stringify(codeFixtures))
writeFileSync(join(here, 'regex-code.reference.json'), `${codeRef}\n`, 'utf8')

console.log(`已产出语法树 ${treeFixtures.length} 条、代码生成 ${codeFixtures.length} 条`)
