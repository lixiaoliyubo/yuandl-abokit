/**
 * Ping 网络测试 —— 验证（桥接 + 页面挂载）
 * ----------------------------------------------------------------------------
 * 用 127.0.0.1（本地回环，稳定可达）验证 `native.Ping` 的输出回推。
 *
 * 运行：node tools/verify-ping.mjs 9222
 */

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

const targets = await (await fetch(`${baseUrl}/json/list`)).json()
const page = targets.find((t) => t.type === 'page')
const ws = new WebSocket(page.webSocketDebuggerUrl)
let id = 0
const pending = new Map()
await new Promise((r) => { if (ws.readyState === 1) r(); else ws.onopen = r })
const send = (m, p) => new Promise((res) => { const i = ++id; pending.set(i, res); ws.send(JSON.stringify({ id: i, method: m, params: p })) })
ws.onmessage = (e) => { const m = JSON.parse(e.data); const r = pending.get(m.id); if (r) { pending.delete(m.id); r(m) } }
const ev = async (expr) => { const m = await send('Runtime.evaluate', { expression: expr, awaitPromise: true, returnByValue: true }); return m.result?.result?.value }

/* ---------------------------------------------------------------- Ping 回推 */

await ev(`window.__pingEvents = []; window.chrome.webview.addEventListener('message', (e) => { const m = e.data; if (m && (m.name === 'ping.output' || m.name === 'ping.done')) window.__pingEvents.push(m); }); 'ok'`)

const startRaw = await ev(`window.chrome.webview.hostObjects.native.Ping('127.0.0.1', '32', '2000', '2')`)
const taskId = JSON.parse(startRaw).data.taskId
check('Ping 返回 taskId', typeof taskId === 'string' && taskId.length > 0, true)

// 轮询等 done
let done = null
for (let i = 0; i < 100; i++) {
  await new Promise((r) => setTimeout(r, 100))
  const events = await ev(`window.__pingEvents`)
  const d = events.find((e) => e.name === 'ping.done' && e.payload.taskId === taskId)
  if (d) { done = d; break }
}

const events = await ev(`window.__pingEvents`)
const outputs = events.filter((e) => e.name === 'ping.output' && e.payload.taskId === taskId).map((e) => e.payload.line)
check('有 ping 输出行', outputs.length > 0, true)
check('输出含 TTL/回复', outputs.some((l) => /TTL|回复|Reply|time/i.test(l)), true)
check('ping.done 到达', done !== null, true)

/* ---------------------------------------------------------------- 页面挂载 */

await ev(`location.hash = '#/debugging/ping'; 'ok'`)
await new Promise((r) => setTimeout(r, 300))
await ev(`location.reload(); 'ok'`)
await new Promise((r) => setTimeout(r, 2200))
check('页面挂载', await ev(`!!document.querySelector('.ping-page')`), true)

ws.close()

console.log('\n=== 结论 ===')
if (failures.length === 0) {
  console.log(`\n✅ Ping 网络测试验证通过（${passed} 项）\n`)
  process.exit(0)
}
console.log(`\n❌ ${passed} 项通过，${failures.length} 项失败\n`)
for (const item of failures) console.log(`  • ${item}`)
console.log('')
process.exit(1)
