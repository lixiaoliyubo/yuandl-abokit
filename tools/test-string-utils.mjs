/**
 * 字符串工具：与旧 C# 实现的比对
 * ----------------------------------------------------------------------------
 * 基准来自 `tools/oracle-string-utils`（转录旧 VM 的 20 个转换 + 统计 + 选择统计）。
 *
 * 判据：**逐字节全等**（转换、统计、选择统计都有唯一答案）。
 * 白名单：`randomize`（旧版 `OrderBy(_ => _random.Next())` 产出不可复现）→ 只验「行集合不变」。
 *
 * 运行：node --experimental-strip-types tools/test-string-utils.mjs
 *       STRING_UTILS_REPORT=1 node --experimental-strip-types tools/test-string-utils.mjs
 */

import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

import { applyTransform, computeStatisticsFromLf, computeSelectionCrlf } from '../Yuandl.Web/src/utils/stringUtils.ts'

const here = dirname(fileURLToPath(import.meta.url))
const root = join(here, '..')
const report = process.env.STRING_UTILS_REPORT === '1'

const fixtures = JSON.parse(readFileSync(join(here, 'fixtures/string-utils.fixtures.json'), 'utf8'))
const reference = JSON.parse(readFileSync(join(here, 'fixtures/string-utils.reference.json'), 'utf8'))
const byName = new Map(reference.map((item) => [item.name, item]))

const OPS = [
  'sentenceCase',
  'lowerCase',
  'upperCase',
  'titleCase',
  'camelCase',
  'pascalCase',
  'snakeCase',
  'constantCase',
  'kebabCase',
  'cobolCase',
  'trainCase',
  'alternatingCase',
  'inverseCase',
  'alphabetize',
  'reverseAlphabetize',
  'alphabetizeLast',
  'reverseAlphabetizeLast',
  'reverse',
]

const STAT_KEYS = ['characters', 'words', 'lines', 'sentences', 'paragraphs', 'bytes', 'wordDistribution', 'characterDistribution']

let passed = 0
const failures = []

function check(name, actual, expected) {
  if (actual === expected) {
    passed += 1
  } else {
    failures.push(`${name}\n  期望: ${JSON.stringify(expected)}\n  实际: ${JSON.stringify(actual)}`)
  }
}

/** CRLF → LF（模拟 textarea 读取） */
const toLf = (s) => s.replace(/\r\n/g, '\n')

for (const fixture of fixtures) {
  const ref = byName.get(fixture.name)
  if (!ref) {
    failures.push(`${fixture.name}: 基准缺失`)
    continue
  }
  const lfText = toLf(fixture.text)

  for (const op of OPS) {
    const actual = applyTransform(lfText, op)
    check(`${fixture.name}.${op}`, actual, ref.transformations[op])
  }

  const stats = computeStatisticsFromLf(lfText)
  for (const key of STAT_KEYS) {
    check(`${fixture.name}.stats.${key}`, stats[key], ref.statistics[key])
  }

  for (const sel of ref.selections) {
    const actual = computeSelectionCrlf(fixture.text, sel.selectionStart)
    check(`${fixture.name}.sel@${sel.selectionStart}.line`, actual.line, sel.line)
    check(`${fixture.name}.sel@${sel.selectionStart}.column`, actual.column, sel.column)
  }

  // randomize：只验行集合不变（多行 + 行内容集合一致）
  const actual = applyTransform(lfText, 'randomize')
  const expectedLines = ref.text.split('\r').sort()
  const actualLines = actual.split('\r').sort()
  check(`${fixture.name}.randomize.行集合`, JSON.stringify(actualLines), JSON.stringify(expectedLines))
}

console.log('\n=== 结论 ===')
if (failures.length === 0) {
  console.log(`✅ 字符串工具与旧实现一致（${passed} 项断言）\n`)
  process.exit(0)
}

console.log(`❌ ${passed} 项通过，${failures.length} 项失败\n`)
const shown = failures.slice(0, report ? failures.length : 20)
for (const item of shown) {
  console.log(`  • ${item}`)
}
if (!report && failures.length > shown.length) {
  console.log(`  …（还有 ${failures.length - shown.length} 项，用 STRING_UTILS_REPORT=1 查看全部）`)
}
console.log('')
process.exit(1)
