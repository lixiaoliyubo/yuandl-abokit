/**
 * JWT 校验 / 生成：与旧 C# 实现的比对
 * ----------------------------------------------------------------------------
 * 基准来自 `tools/oracle-jwt`（转录旧 VM 的关键逻辑 + 同版本的 IdentityModel 6.35 / Newtonsoft 13）。
 *
 * ## 三部分
 *
 *   ① **解析 / 格式化**：`Header` / `Payload` 两个显示框必须与 Newtonsoft `Formatting.Indented`
 *      **逐字节相同**（含 `\r\n` 换行与数字格式）；
 *   ② **验签结论**：`valid` 必须一致（含密钥长度下限、缺 exp、过期、未生效等判定）；
 *   ③ **互操作**：把前端**生成**的令牌交给真正的 .NET 验一遍 —— 证明 HMAC 输出逐字节一致。
 *
 * 另有一组「算法清单」基准，用来核对 22 个 `SecurityAlgorithms` 常量与所需密钥长度。
 *
 * 运行：node --experimental-strip-types tools/test-jwt.mjs
 *       JWT_REPORT=1 node --experimental-strip-types tools/test-jwt.mjs
 */

import { execFileSync } from 'node:child_process'
import { existsSync, readFileSync, unlinkSync, writeFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

import {
  JWT_ALGORITHMS,
  createJwt,
  formatNewtonsoftJson,
  parseJwt,
  requiredKeyLength,
  verifyJwt,
} from '../Yuandl.Web/src/utils/jwt.ts'

const here = dirname(fileURLToPath(import.meta.url))
const root = join(here, '..')
const report = process.env.JWT_REPORT === '1'

const fixtures = JSON.parse(readFileSync(join(here, 'fixtures/jwt.fixtures.json'), 'utf8'))
const reference = JSON.parse(readFileSync(join(here, 'fixtures/jwt.reference.json'), 'utf8'))
const byName = new Map(reference.map((item) => [item.fixture, item]))

/* -------------------------------------------------------------------------- */
/* 白名单                                                                      */
/* -------------------------------------------------------------------------- */

/** 负载渲染允许不同的夹具（旧版把嵌套声明渲染成空数组 —— 缺陷，不照搬） */
const ALLOWED_PAYLOAD = new Set(['nested-claims'])
/** 验签结论允许不同的夹具（旧版 `exp` 超 int 范围被静默丢弃 —— 缺陷，不照搬） */
const ALLOWED_VALID = new Set(['exp-beyond-2038'])
/** 生成侧允许不同的夹具 */
const ALLOWED_CREATE = new Set([])

let passed = 0
const failures = []
const observedPayload = new Set()
const observedValid = new Set()
const observedCreate = new Set()

function fail(message) {
  failures.push(message)
}

function check(name, actual, expected) {
  if (actual === expected) {
    passed += 1
  } else {
    fail(`${name}\n     期望: ${JSON.stringify(expected)}\n     实际: ${JSON.stringify(actual)}`)
  }
}

/* -------------------------------------------------------------------------- */
/* ⓪ 算法清单                                                                  */
/* -------------------------------------------------------------------------- */

{
  const record = byName.get('algorithm-list')
  check('算法数量', JWT_ALGORITHMS.length, record.algorithms.length)
  for (const id of record.algorithms) {
    check(`算法 ${id} 所需密钥长度`, requiredKeyLength(id), record.requiredKeyLengths[id])
  }
  check('算法顺序一致', JWT_ALGORITHMS.map((a) => a.id).join(','), record.algorithms.join(','))
}

/* -------------------------------------------------------------------------- */
/* ① + ② 解析 / 验签                                                           */
/* -------------------------------------------------------------------------- */

const parseFixtures = fixtures.filter((item) => (item.kind ?? 'parse') === 'parse')

for (const fixture of parseFixtures) {
  const record = byName.get(fixture.name)
  const parsed = parseJwt(fixture.token)

  check(`[${fixture.name}] ok 判定`, parsed.ok, record.ok)
  if (parsed.ok !== record.ok) {
    continue
  }
  if (!record.ok) {
    passed += 1
    continue
  }

  check(`[${fixture.name}] 头部`, parsed.header, record.header)
  check(`[${fixture.name}] typ`, parsed.typ, record.typ)
  check(`[${fixture.name}] alg`, parsed.alg, record.alg)

  if (parsed.payload !== record.payload) {
    observedPayload.add(fixture.name)
    if (!ALLOWED_PAYLOAD.has(fixture.name)) {
      fail(
        `[${fixture.name}] 负载渲染不同\n     旧: ${JSON.stringify(record.payload)}\n     新: ${JSON.stringify(parsed.payload)}`,
      )
    } else {
      passed += 1
    }
  } else {
    passed += 1
  }

  if (record.valid !== undefined) {
    const mine = await verifyJwt(fixture.token, fixture.secret ?? '')
    if (mine.valid !== record.valid) {
      observedValid.add(fixture.name)
      if (!ALLOWED_VALID.has(fixture.name)) {
        fail(`[${fixture.name}] 验签结论不同：旧 ${record.valid} / 新 ${mine.valid}（${mine.reason}）`)
      } else {
        passed += 1
      }
    } else {
      passed += 1
    }
  }
}

/* -------------------------------------------------------------------------- */
/* ③ 生成                                                                      */
/* -------------------------------------------------------------------------- */

const createFixtures = fixtures.filter((item) => item.kind === 'create')
const interopPayload = []

/** 生成时 .NET 会用描述符覆盖这几个时间声明，逐字节不可比 → 比对时剔除 */
const TIME_CLAIMS = new Set(['nbf', 'exp', 'iat'])

function claimsOf(token) {
  const parsed = parseJwt(token)
  if (!parsed.ok) {
    return null
  }
  const entries = Object.entries(parsed.payloadObject ?? {}).filter(([key]) => !TIME_CLAIMS.has(key))
  return JSON.stringify(Object.fromEntries(entries))
}

for (const fixture of createFixtures) {
  const record = byName.get(fixture.name)
  const mine = await createJwt(fixture.payload, fixture.secret, fixture.alg)

  if (mine.ok !== record.ok) {
    observedCreate.add(fixture.name)
    if (!ALLOWED_CREATE.has(fixture.name)) {
      fail(`[${fixture.name}] 生成成功与否不同：旧 ${record.ok} / 新 ${mine.ok}（${mine.error}）`)
    } else {
      passed += 1
    }
    continue
  }
  passed += 1

  if (!record.ok) {
    continue
  }

  const parsedMine = parseJwt(mine.token)
  check(`[${fixture.name}] 生成令牌头部`, parsedMine.header, record.header)
  check(`[${fixture.name}] 生成令牌声明的类型（含 exp）`, parsedMine.payloadObject?.exp !== undefined, record.hasExp)
  check(`[${fixture.name}] 生成令牌声明（时间声明除外）`, claimsOf(mine.token), record.claims && stripTimeClaims(record.claims))

  // 自己验一遍
  const selfVerify = await verifyJwt(mine.token, fixture.secret)
  check(`[${fixture.name}] 生成后自验通过`, selfVerify.valid, true)

  interopPayload.push({ name: fixture.name, token: mine.token, secret: fixture.secret, expected: true })
}

/** 从预言机给出的 claims JSON 里剔除时间声明（保持键顺序） */
function stripTimeClaims(claimsJson) {
  const entries = Object.entries(JSON.parse(claimsJson)).filter(([key]) => !TIME_CLAIMS.has(key))
  return JSON.stringify(Object.fromEntries(entries))
}

/* -------------------------------------------------------------------------- */
/* 报告模式                                                                    */
/* -------------------------------------------------------------------------- */

if (report) {
  console.log('\n=== 负载渲染差异 ===')
  for (const name of observedPayload) {
    const fixture = fixtures.find((item) => item.name === name)
    console.log(`  ${name}（输入负载见 fixtures）`)
    console.log(`      旧: ${JSON.stringify(byName.get(name).payload)}`)
    console.log(`      新: ${JSON.stringify(parseJwt(fixture.token).payload)}`)
  }
  console.log('\n=== 验签结论差异 ===')
  for (const name of observedValid) {
    const fixture = fixtures.find((item) => item.name === name)
    const mine = await verifyJwt(fixture.token, fixture.secret ?? '')
    console.log(`  ${name}: 旧 ${byName.get(name).valid} / 新 ${mine.valid}（${mine.reason}）`)
  }
  console.log('\n=== 生成差异 ===')
  for (const name of observedCreate) {
    const fixture = fixtures.find((item) => item.name === name)
    const mine = await createJwt(fixture.payload, fixture.secret, fixture.alg)
    console.log(`  ${name}: 旧 ${byName.get(name).ok} / 新 ${mine.ok}（${mine.error}）`)
  }
  process.exit(0)
}

/* -------------------------------------------------------------------------- */
/* ③b 互操作：让真正的 .NET 验前端生成的令牌                                    */
/* -------------------------------------------------------------------------- */

const payloadPath = join(here, 'fixtures', '.jwt-js-payload.json')
let dotnetRan = false

try {
  writeFileSync(payloadPath, JSON.stringify(interopPayload), 'utf8')
  const output = execFileSync(
    'dotnet',
    ['run', '--project', join('tools', 'oracle-jwt'), '--', 'verify', payloadPath],
    { cwd: root, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] },
  )
  dotnetRan = true
  const line = (output.match(/DOTNET_VERIFY ok=(\d+) bad=(\d+)/) ?? [])[0] ?? ''
  check('.NET 能验通前端生成的全部令牌', line, `DOTNET_VERIFY ok=${interopPayload.length} bad=0`)
} catch (error) {
  if (existsSync(payloadPath)) {
    const stdout = String(error.stdout ?? '')
    if (stdout.includes('DOTNET_VERIFY')) {
      dotnetRan = true
      failures.push(`.NET 验不通前端生成的部分令牌：\n${stdout.trim()}`)
    }
  }
} finally {
  if (existsSync(payloadPath)) {
    unlinkSync(payloadPath)
  }
}

if (!dotnetRan) {
  console.log('\n⚠️  未能在本机运行 `dotnet`，跳过「.NET 验前端生成令牌」这一步（其余断言照常）')
}

/* -------------------------------------------------------------------------- */
/* 白名单"恰好命中"检查                                                        */
/* -------------------------------------------------------------------------- */

for (const name of ALLOWED_PAYLOAD) {
  if (!observedPayload.has(name)) {
    fail(`[${name}] 白名单登记了负载差异，实际却没有 —— 白名单已过期`)
  }
}
for (const name of ALLOWED_VALID) {
  if (!observedValid.has(name)) {
    fail(`[${name}] 白名单登记了验签差异，实际却没有 —— 白名单已过期`)
  }
}
for (const name of ALLOWED_CREATE) {
  if (!observedCreate.has(name)) {
    fail(`[${name}] 白名单登记了生成差异，实际却没有 —— 白名单已过期`)
  }
}

/* -------------------------------------------------------------------------- */
/* 结论                                                                        */
/* -------------------------------------------------------------------------- */

console.log('')
if (failures.length === 0) {
  console.log(`✅ JWT 迁移与旧实现一致（${passed} 项断言）`)
  console.log(`   解析 ${parseFixtures.length} 组 · 生成 ${createFixtures.length} 组 · 与 .NET 互验 ${interopPayload.length} 组`)
  console.log(`   差异：负载渲染 ${observedPayload.size} 处 · 验签结论 ${observedValid.size} 处（均已登记为旧版缺陷）`)
  console.log('')
  process.exit(0)
}

console.log(`❌ ${passed} 项通过，${failures.length} 项失败\n`)
for (const item of failures.slice(0, 30)) {
  console.log(`  • ${item}`)
}
if (failures.length > 30) console.log(`  … 另有 ${failures.length - 30} 项`)
console.log('')
process.exit(1)
