/**
 * UUID / 密码生成器 —— 验证（结构验证 + 页面挂载）
 * ----------------------------------------------------------------------------
 * 输出随机，无法逐字节比对 → 判据是**结构验证**：
 *   UUID：格式（8-4-4-4-12 / 32 字符）、版本位、variant 位、v7 时间戳接近当前；
 *   密码：长度正确、字符来自选中字符集、至少含每种选中字符集一个字符。
 *
 * 运行：node --experimental-strip-types tools/verify-generators.mjs 9222
 */

import { generateUuid } from '../Yuandl.Web/src/utils/uuid.ts'
import { generatePasswords, PASSWORD_CHARSETS } from '../Yuandl.Web/src/utils/password.ts'

const port = process.argv[2] ?? '9222'
const baseUrl = `http://127.0.0.1:${port}`

let passed = 0
const failures = []
function check(name, actual, expected) {
  if (actual === expected) {
    passed += 1
  } else {
    failures.push(`${name}\n     期望: ${JSON.stringify(expected)}\n     实际: ${JSON.stringify(actual)}`)
  }
}

const UUID_RE = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/
const UUID_NOHYPHEN_RE = /^[0-9a-f]{32}$/

/* ---------------------------------------------------------------- UUID 单测 */

for (const version of [1, 4, 7]) {
  const u = generateUuid(version, true, false)
  check(`v${version} 格式`, UUID_RE.test(u), true)
  check(`v${version} 版本位`, u[14], String(version))
  check(`v${version} variant 位`, ['8', '9', 'a', 'b'].includes(u[19]), true)
}

// v7 时间戳前缀接近当前 Unix 毫秒（前 12 位 hex → 解析成 ms，与 Date.now 差 < 1 分钟）
{
  const u = generateUuid(7, true, false)
  const tsHex = u.slice(0, 8) + u.slice(9, 13) // 去掉连字符后前 12 字符
  const tsMs = Number.parseInt(tsHex, 16)
  check('v7 时间戳接近当前', Math.abs(tsMs - Date.now()) < 60000, true)
}

// 无连字符 + 大写
{
  const u = generateUuid(4, false, false)
  check('v4 无连字符 32 字符', UUID_NOHYPHEN_RE.test(u), true)
  const up = generateUuid(4, true, true)
  check('v4 大写全大写', up === up.toUpperCase() && up !== up.toLowerCase(), true)
  check('v4 大写仍合法格式', UUID_RE.test(up.toLowerCase()), true)
}

/* ---------------------------------------------------------------- 密码单测 */

{
  const pws = generatePasswords({ uppercase: true, lowercase: true, numbers: true, special: true, length: 30, count: 20 })
  check('密码数量', pws.length, 20)
  for (const pw of pws) {
    check('密码长度 30', pw.length, 30)
    check('密码字符来自字符集', /^[A-Za-z0-9!@#$%^&*]+$/.test(pw), true)
    check('含大写', /[A-Z]/.test(pw), true)
    check('含小写', /[a-z]/.test(pw), true)
    check('含数字', /[0-9]/.test(pw), true)
    check('含特殊', /[!@#$%^&*]/.test(pw), true)
  }
  // 字符集缺字验证
  check('大写缺 I/O', PASSWORD_CHARSETS.uppercase.includes('I'), false)
  check('小写缺 l', PASSWORD_CHARSETS.lowercase.includes('l'), false)
}

// 只选一种字符集
{
  const pws = generatePasswords({ uppercase: false, lowercase: false, numbers: true, special: false, length: 10, count: 5 })
  for (const pw of pws) {
    check('纯数字密码', /^[0-9]{10}$/.test(pw), true)
  }
}

// 无字符集 → 空数组
{
  const pws = generatePasswords({ uppercase: false, lowercase: false, numbers: false, special: false, length: 10, count: 5 })
  check('无字符集返回空', pws.length, 0)
}

/* ---------------------------------------------------------------- 页面挂载 */

async function checkPageMount(route, selector) {
  const targets = await (await fetch(`${baseUrl}/json/list`)).json()
  const page = targets.find((t) => t.type === 'page')
  const ws = new WebSocket(page.webSocketDebuggerUrl)
  let id = 0
  const pending = new Map()
  await new Promise((r) => { if (ws.readyState === 1) r(); else ws.onopen = r })
  const send = (m, p) => new Promise((res) => { const i = ++id; pending.set(i, res); ws.send(JSON.stringify({ id: i, method: m, params: p })) })
  ws.onmessage = (e) => { const m = JSON.parse(e.data); const r = pending.get(m.id); if (r) { pending.delete(m.id); r(m) } }
  const ev = async (expr) => { const m = await send('Runtime.evaluate', { expression: expr, awaitPromise: true, returnByValue: true }); return m.result?.result?.value }
  await ev(`location.hash = '${route}'; 'ok'`)
  await new Promise((r) => setTimeout(r, 2200))
  const mounted = await ev(`!!document.querySelector('${selector}')`)
  check(`${route} 页面挂载`, mounted, true)
  ws.close()
}

await checkPageMount('#/utility/uuid', '.uuid-generator')
await checkPageMount('#/utility/password', '.password-generator')

console.log('\n=== 结论 ===')
if (failures.length === 0) {
  console.log(`\n✅ UUID / 密码生成器验证通过（${passed} 项）\n`)
  process.exit(0)
}
console.log(`\n❌ ${passed} 项通过，${failures.length} 项失败\n`)
for (const item of failures) console.log(`  • ${item}`)
console.log('')
process.exit(1)
