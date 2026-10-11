/**
 * 系统工具 —— 验证（页面挂载 + 数据完整性）
 * ----------------------------------------------------------------------------
 * ShellRun 会真实拉起系统程序（cmd/regedit 等），不适合在测试里调用，只验证：
 * 页面挂载、4 个分组、41 个按钮、以及桥接方法可用性（用不存在的 exe 验证返回 LaunchFailed）。
 *
 * 运行：node tools/verify-system-tool.mjs 9222
 */

import { SYSTEM_TOOLS } from '../Yuandl.Web/src/utils/systemTools.ts'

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

/* 数据完整性（单测） */
check('分组数 4', SYSTEM_TOOLS.length, 4)
const total = SYSTEM_TOOLS.reduce((s, g) => s + g.items.length, 0)
check('按钮总数 41', total, 41)

/* 页面挂载 + 桥接可用性 */
const targets = await (await fetch(`${baseUrl}/json/list`)).json()
const page = targets.find((t) => t.type === 'page')
const ws = new WebSocket(page.webSocketDebuggerUrl)
let id = 0
const pending = new Map()
await new Promise((r) => { if (ws.readyState === 1) r(); else ws.onopen = r })
const send = (m, p) => new Promise((res) => { const i = ++id; pending.set(i, res); ws.send(JSON.stringify({ id: i, method: m, params: p })) })
ws.onmessage = (e) => { const m = JSON.parse(e.data); const r = pending.get(m.id); if (r) { pending.delete(m.id); r(m) } }
const ev = async (expr) => { const m = await send('Runtime.evaluate', { expression: expr, awaitPromise: true, returnByValue: true }); return m.result?.result?.value }

await ev(`location.hash = '#/management/system-tool'; 'ok'`)
await new Promise((r) => setTimeout(r, 300))
await ev(`location.reload(); 'ok'`)
await new Promise((r) => setTimeout(r, 2200))
check('页面挂载', await ev(`!!document.querySelector('.system-tool')`), true)
const groupCount = await ev(`document.querySelectorAll('.system-tool .el-card').length`)
check('页面分组 4', groupCount, 4)

// 桥接可用性：用不存在的 exe 验证返回 LaunchFailed（不真正拉起程序）
const result = JSON.parse(await ev(`window.chrome.webview.hostObjects.native.ShellRun('__nonexistent__.exe', '', '')`))
check('ShellRun 对不存在 exe 返回失败', result.ok, false)

ws.close()

console.log('\n=== 结论 ===')
if (failures.length === 0) {
  console.log(`\n✅ 系统工具验证通过（${passed} 项）\n`)
  process.exit(0)
}
console.log(`\n❌ ${passed} 项通过，${failures.length} 项失败\n`)
for (const item of failures) console.log(`  • ${item}`)
console.log('')
process.exit(1)
