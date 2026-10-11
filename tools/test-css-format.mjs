/**
 * CSS 格式化 / 压缩：与旧 C# 实现的**逐字节比对**
 * ----------------------------------------------------------------------------
 * `CssPageHelper` 是约 100 行纯正则，可以原样照搬，因此这里要求**逐字节全等**
 * （包括那几个像笔误的地方）。
 *
 * 运行：node --experimental-strip-types tools/test-css-format.mjs
 *
 * 重新生成基准：
 *   node tools/fixtures/build-css-fixtures.mjs
 *   dotnet run --project tools/oracle-css -- \
 *     tools/fixtures/css.fixtures.json tools/fixtures/css.reference.json
 */

import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

import { formatCss, packAdvCss, packCss } from '../Yuandl.Web/src/utils/cssFormat.ts'

const here = dirname(fileURLToPath(import.meta.url))
const fixtures = JSON.parse(readFileSync(join(here, 'fixtures/css.fixtures.json'), 'utf8'))
const reference = JSON.parse(readFileSync(join(here, 'fixtures/css.reference.json'), 'utf8'))

let passed = 0
const failures = []

for (const record of reference) {
  const fixture = fixtures.find((item) => item.name === record.fixture)
  const key = `${record.fixture}/${record.op}(rm=${record.removeComments},h=${record.horizontal},lc=${record.toLowerCase})`

  let actual
  try {
    if (record.op === 'format') {
      actual = formatCss(fixture.input, record.removeComments, record.horizontal, record.toLowerCase)
    } else if (record.op === 'pack') {
      actual = packCss(fixture.input, record.toLowerCase, record.removeComments)
    } else {
      actual = packAdvCss(fixture.input)
    }
  } catch (error) {
    actual = `__THREW__ ${error.message}`
  }

  const expected = record.ok ? record.output : `__THREW__`

  if (actual === expected) {
    passed += 1
    continue
  }

  const limit = Math.min(actual.length, expected.length)
  let at = 0
  while (at < limit && actual[at] === expected[at]) {
    at += 1
  }
  failures.push(
    `${key}\n` +
      `     基准: ${JSON.stringify(expected.slice(Math.max(0, at - 20), at + 40))}\n` +
      `     前端: ${JSON.stringify(actual.slice(Math.max(0, at - 20), at + 40))}`,
  )
}

console.log('')
if (failures.length === 0) {
  console.log(`✅ CSS 格式化 / 压缩 与旧实现逐字节一致（${passed}/${reference.length}）\n`)
  process.exit(0)
}
console.log(`❌ ${passed}/${reference.length} 相同，${failures.length} 项不一致\n`)
for (const item of failures.slice(0, 12)) {
  console.log(`  • ${item}`)
}
if (failures.length > 12) {
  console.log(`  … 另有 ${failures.length - 12} 项`)
}
console.log('')
process.exit(1)
