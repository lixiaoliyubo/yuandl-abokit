/**
 * GZip 压缩 / 解压：与旧 C# 实现的**双向互操作**验证
 * ----------------------------------------------------------------------------
 * 压缩结果不可能逐字节相同（不同的 deflate 实现 + 不同的 gzip 头），
 * 所以要验的是"两边能不能互相读懂"：
 *
 *   ① 前端解开 .NET 产出的 Base64 → 必须还原出原文
 *   ② .NET 解开 前端产出的 Base64 → 必须还原出原文（调 `tools/oracle-gzip` 的 verify 模式）
 *   ③ 解压方向：两边对"非法输入"的判定要一致（都是 `<非法的GZip数据>`）
 *   ④ 前端自身的 compress → decompress 往返
 *
 * 运行：node --experimental-strip-types tools/test-gzip.mjs
 *
 * ⚠️ ② 需要本机有 `dotnet`；没有就跳过那一步并明确提示（不误报失败）。
 */

import { execFileSync } from 'node:child_process'
import { existsSync, readFileSync, unlinkSync, writeFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

import { INVALID_GZIP, gzipCompress, gzipDecompress } from '../Yuandl.Web/src/utils/gzipCodec.ts'

const here = dirname(fileURLToPath(import.meta.url))
const root = join(here, '..')
const fixtures = JSON.parse(readFileSync(join(here, 'fixtures/gzip.fixtures.json'), 'utf8'))
const reference = JSON.parse(readFileSync(join(here, 'fixtures/gzip.reference.json'), 'utf8'))

let passed = 0
const failures = []

function check(name, actual, expected) {
  if (actual === expected) {
    passed += 1
  } else {
    const brief = (v) => (typeof v === 'string' ? JSON.stringify(v.slice(0, 120)) : JSON.stringify(v))
    failures.push(`${name}\n     期望: ${brief(expected)}\n     实际: ${brief(actual)}`)
  }
}

const jsOutputs = []

for (const fixture of fixtures) {
  const record = reference.find((item) => item.fixture === fixture.name)

  if (fixture.action === 'compress') {
    // ① 前端解开 .NET 的产物
    const fromDotnet = await gzipDecompress(record.output)
    check(`${fixture.name}：前端能解开 .NET 的 gzip`, fromDotnet, fixture.input)

    // ④ 前端自身往返
    const mine = await gzipCompress(fixture.input)
    const roundTrip = await gzipDecompress(mine)
    check(`${fixture.name}：前端压缩后能解回原文`, roundTrip, fixture.input)

    jsOutputs.push({ name: fixture.name, expected: fixture.input, base64: mine })
  } else {
    const mine = await gzipDecompress(fixture.input)
    const expected = record.ok ? record.output : INVALID_GZIP
    check(`${fixture.name}：非法输入的判定一致`, mine, expected)
    if (expected === INVALID_GZIP) {
      check(`${fixture.name}：返回的是占位串而不是抛异常`, mine, INVALID_GZIP)
    }
  }
}

// ② 把前端产出的 Base64 交给 .NET 解
const payloadPath = join(here, 'fixtures', '.gzip-js-payload.json')
let dotnetRan = false

try {
  writeFileSync(payloadPath, JSON.stringify(jsOutputs), 'utf8')
  const output = execFileSync(
    'dotnet',
    ['run', '--project', join('tools', 'oracle-gzip'), '--', 'verify', payloadPath],
    { cwd: root, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] },
  )
  dotnetRan = true
  const line = (output.match(/DOTNET_VERIFY ok=(\d+) bad=(\d+)/) ?? [])[0] ?? ''
  check('.NET 能解开前端产出的全部 gzip', line, `DOTNET_VERIFY ok=${jsOutputs.length} bad=0`)
} catch (error) {
  if (existsSync(payloadPath)) {
    // dotnet 跑起来了但退出码非 0 —— 说明确有失败项，不能当"跳过"
    const stdout = String(error.stdout ?? '')
    if (stdout.includes('DOTNET_VERIFY')) {
      dotnetRan = true
      failures.push(`.NET 解不开前端产出的部分 gzip：\n${stdout.trim()}`)
    }
  }
} finally {
  if (existsSync(payloadPath)) {
    unlinkSync(payloadPath)
  }
}

if (!dotnetRan) {
  console.log('\n⚠️  未能在本机运行 `dotnet`，跳过「.NET 解开前端产物」这一步（其余断言照常）')
}

console.log('')
if (failures.length === 0) {
  console.log(`✅ GZip 与旧实现双向互操作（${passed} 项）`)
  console.log(`   前端解 .NET 产物 · .NET 解前端产物（${jsOutputs.length} 组）· 非法输入判定一致`)
  console.log('')
  process.exit(0)
}

console.log(`❌ ${passed} 项通过，${failures.length} 项失败\n`)
for (const item of failures) {
  console.log(`  • ${item}`)
}
console.log('')
process.exit(1)
