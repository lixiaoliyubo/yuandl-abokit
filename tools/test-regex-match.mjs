/**
 * 正则匹配：与旧 C# 实现的比对
 * ----------------------------------------------------------------------------
 * 基准来自 `tools/oracle-regex-match`：
 *   - 语法树：`Compile Include` 原样引用旧工程 `RegexHelper` 产出（逐字节比对）
 *   - 代码生成：转录旧 VM `OnGenerateCode` 产出（逐字节比对）
 *
 * 运行：node --experimental-strip-types tools/test-regex-match.mjs
 *       REGEX_REPORT=1 node --experimental-strip-types tools/test-regex-match.mjs
 */

import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

import { parseRegexPattern, generateCode } from '../Yuandl.Web/src/utils/regexMatch.ts'

const here = dirname(fileURLToPath(import.meta.url))
const report = process.env.REGEX_REPORT === '1'

const treeFixtures = JSON.parse(readFileSync(join(here, 'fixtures/regex-tree.fixtures.json'), 'utf8'))
const treeRef = JSON.parse(readFileSync(join(here, 'fixtures/regex-tree.reference.json'), 'utf8'))
const codeFixtures = JSON.parse(readFileSync(join(here, 'fixtures/regex-code.fixtures.json'), 'utf8'))
const codeRef = JSON.parse(readFileSync(join(here, 'fixtures/regex-code.reference.json'), 'utf8'))

const treeByName = new Map(treeRef.map((x) => [x.name, x.tree]))
const codeByName = new Map(codeRef.map((x) => [x.name, x.code]))

let passed = 0
const failures = []

function check(name, actual, expected) {
  if (JSON.stringify(actual) === JSON.stringify(expected)) {
    passed += 1
  } else {
    failures.push(`${name}\n  期望: ${JSON.stringify(expected)}\n  实际: ${JSON.stringify(actual)}`)
  }
}

for (const fixture of treeFixtures) {
  const actual = parseRegexPattern(fixture.pattern)
  const expected = treeByName.get(fixture.name)
  check(`tree.${fixture.name}`, actual, expected)
}

for (const fixture of codeFixtures) {
  const actual = generateCode(fixture.pattern, fixture.text, fixture.lang)
  const expected = codeByName.get(fixture.name)
  check(`code.${fixture.name}`, actual, expected)
}

console.log('\n=== 结论 ===')
if (failures.length === 0) {
  console.log(`✅ 正则匹配与旧实现一致（${passed} 项断言：语法树 ${treeFixtures.length} · 代码生成 ${codeFixtures.length}）\n`)
  process.exit(0)
}

console.log(`❌ ${passed} 项通过，${failures.length} 项失败\n`)
const shown = failures.slice(0, report ? failures.length : 20)
for (const item of shown) {
  console.log(`  • ${item}`)
}
if (!report && failures.length > shown.length) {
  console.log(`  …（还有 ${failures.length - shown.length} 项，用 REGEX_REPORT=1 查看全部）`)
}
console.log('')
process.exit(1)
