/**
 * 进程管理 —— 验证（ListProcesses + 页面挂载 + KillProcess 参数校验）
 * ----------------------------------------------------------------------------
 * 不真正结束进程（避免误杀），只验证：ListProcesses 返回列表、页面挂载、
 * KillProcess 对无效 PID 返回失败。
 *
 * 运行：node tools/verify-process.mjs 9222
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

/* ---------------------------------------------------------------- 进程列表 */

const list = JSON.parse(await ev(`window.chrome.webview.hostObjects.native.ListProcesses()`))
check('ListProcesses 返回成功', list.ok, true)
check('进程列表非空', Array.isArray(list.data) && list.data.length > 0, true)
const hasSelf = list.data?.some((p) => p.name === 'Yuandl.DevTools')
check('包含本应用进程', hasSelf, true)

/* ---------------------------------------------------------------- Kill 参数校验 */

const kill = JSON.parse(await ev(`window.chrome.webview.hostObjects.native.KillProcess('abc')`))
check('无效 PID 返回失败', kill.ok, false)

/* ---------------------------------------------------------------- 页面挂载 */

await ev(`location.hash = '#/management/process'; 'ok'`)
await new Promise((r) => setTimeout(r, 300))
await ev(`location.reload(); 'ok'`)
await new Promise((r) => setTimeout(r, 2200))
check('页面挂载', await ev(`!!document.querySelector('.process-page')`), true)

ws.close()

console.log('\n=== 结论 ===')
if (failures.length === 0) {
  console.log(`\n✅ 进程管理验证通过（${passed} 项）\n`)
  process.exit(0)
}
console.log(`\n❌ ${passed} 项通过，${failures.length} 项失败\n`)
for (const item of failures) console.log(`  • ${item}`)
console.log('')
process.exit(1)
