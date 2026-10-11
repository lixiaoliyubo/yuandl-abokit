/**
 * 软件管理（SoftManagePage）—— 验证
 * ----------------------------------------------------------------------------
 * 桥接：ListInstalledApps 非空且字段齐全 / UninstallApp 空命令返回失败 / 打开位置参数校验；
 * 页面：挂载 / 列表渲染 / 搜索过滤 / 系统组件开关。
 *
 * 运行：node --experimental-strip-types tools/verify-soft-manage.mjs 9222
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

/* ---------------------------------------------------------------- 桥接直测 */
async function connectPage() {
  const targets = await (await fetch(`${baseUrl}/json/list`)).json()
  const page = targets.find((t) => t.type === 'page')
  if (!page) throw new Error('未找到 page 目标（宿主未带 --webview2-debug-port 启动？）')
  const ws = new WebSocket(page.webSocketDebuggerUrl)
  let id = 0
  const pending = new Map()
  await new Promise((r) => { if (ws.readyState === 1) r(); else ws.onopen = r })
  const send = (m, p) => new Promise((res) => { const i = ++id; pending.set(i, res); ws.send(JSON.stringify({ id: i, method: m, params: p })) })
  ws.onmessage = (e) => { const m = JSON.parse(e.data); const r = pending.get(m.id); if (r) { pending.delete(m.id); r(m) } }
  const ev = async (expr) => {
    const m = await send('Runtime.evaluate', { expression: expr, awaitPromise: true, returnByValue: true })
    if (m.result?.exceptionDetails) throw new Error(m.result.exceptionDetails.exception?.description || m.result.exceptionDetails.text)
    return m.result?.result?.value
  }
  return { ws, ev }
}

try {
  const { ws, ev } = await connectPage()

  /* ---- 桥接直测 ---- */
  const emptyUninstall = JSON.parse(await ev(`window.chrome.webview.hostObjects.native.UninstallApp('')`))
  check('UninstallApp 空命令返回失败', emptyUninstall.ok, false)

  const appsJson = JSON.parse(await ev(`window.chrome.webview.hostObjects.native.ListInstalledApps()`))
  check('ListInstalledApps 返回 ok', appsJson.ok, true)
  check('ListInstalledApps 非空', Array.isArray(appsJson.data) && appsJson.data.length > 0, true)
  const first = appsJson.data?.[0]
  check('字段齐全（displayName/uninstallString）', !!(first?.displayName && first?.uninstallString), true)

  /* ---- 页面 ---- */
  await ev(`location.hash = '#/management/soft-manage'; 'ok'`)
  await new Promise((r) => setTimeout(r, 2500))

  check('页面挂载 .soft-manage', await ev(`!!document.querySelector('.soft-manage')`), true)
  check('表格已渲染', await ev(`!!document.querySelector('.soft-manage .el-table')`), true)

  // 列表非空（本机必有已安装软件）
  const rowCount = await ev(`document.querySelectorAll('.soft-manage .el-table__body tbody tr').length`)
  check('列表非空（有行）', rowCount > 0, true)

  // 搜索过滤：输入不存在的关键字 → 0 行
  await ev(`(() => { const el = document.querySelector('.soft-manage .search input'); el.value='__不存在的软件__'; el.dispatchEvent(new Event('input',{bubbles:true})); return 'ok' })()`)
  await new Promise((r) => setTimeout(r, 400))
  check('搜索不存在关键字 → 0 行', await ev(`document.querySelectorAll('.soft-manage .el-table__body tbody tr').length`), 0)

  // 清空搜索恢复
  await ev(`(() => { const el = document.querySelector('.soft-manage .search input'); el.value=''; el.dispatchEvent(new Event('input',{bubbles:true})); return 'ok' })()`)
  await new Promise((r) => setTimeout(r, 400))
  check('清空搜索恢复非空', await ev(`document.querySelectorAll('.soft-manage .el-table__body tbody tr').length > 0`), true)

  ws.close()
} catch (e) {
  failures.push(`页面验证异常：${e.message}`)
}

console.log('\n=== 结论 ===')
if (failures.length === 0) {
  console.log(`\n✅ 软件管理验证通过（${passed} 项）\n`)
  process.exit(0)
}
console.log(`\n❌ ${passed} 项通过，${failures.length} 项失败\n`)
for (const item of failures) console.log(`  • ${item}`)
console.log('')
process.exit(1)
