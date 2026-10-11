/**
 * Android 证书生成（AndroidKeytoolPage）—— 验证
 * ----------------------------------------------------------------------------
 * 桥接：FindKeytoolPath ok / GenerateKeystore 缺字段失败 / 不存在的 keytool 失败。
 * 页面：挂载 / 表单渲染。
 *
 * 运行：node --experimental-strip-types tools/verify-android-keytool.mjs 9222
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
if (!page) {
  console.log('❌ 未找到 page 目标（宿主未带 --webview2-debug-port 启动？）')
  process.exit(1)
}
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
const callNative = async (method, ...args) =>
  JSON.parse(await ev(`window.chrome.webview.hostObjects.native.${method}(${args.map((a) => JSON.stringify(a)).join(',')})`))

try {
  /* ---- FindKeytoolPath ---- */
  const find = await callNative('FindKeytoolPath')
  check('FindKeytoolPath ok', find.ok, true)
  check('返回 path 字符串', typeof find.data.path === 'string' && find.data.path.length > 0, true)

  /* ---- 缺字段失败 ---- */
  const missing = await callNative('GenerateKeystore', JSON.stringify({ alias: '', keyPassword: '', storePassword: '', outputPath: '' }))
  check('缺字段返回失败', missing.ok, false)

  /* ---- 不存在的 keytool 失败 ---- */
  const badTool = await callNative(
    'GenerateKeystore',
    JSON.stringify({
      alias: 'test', keyPassword: 'p', storePassword: 'p', validityYears: '1',
      commonName: 'x', organizationalUnit: 'x', organization: 'x', city: 'x', state: 'x', country: 'CN',
      outputPath: 'C:\\Windows\\Temp\\_noop.keystore', keytoolPath: 'C:\\nonexistent\\keytool.exe',
    }),
  )
  check('不存在的 keytool 返回失败', badTool.ok, false)

  /* ---- 页面挂载 ---- */
  await ev(`location.hash = '#/utility/android-keytool'; 'ok'`)
  await new Promise((r) => setTimeout(r, 2500))
  check('页面挂载 .keytool-page', await ev(`!!document.querySelector('.keytool-page')`), true)
  check('表单输入框渲染', await ev(`document.querySelectorAll('.keytool-page .el-input').length > 0`), true)

  ws.close()
} catch (e) {
  failures.push(`验证异常：${e.message}`)
}

console.log('\n=== 结论 ===')
if (failures.length === 0) {
  console.log(`\n✅ Android 证书生成验证通过（${passed} 项）\n`)
  process.exit(0)
}
console.log(`\n❌ ${passed} 项通过，${failures.length} 项失败\n`)
for (const item of failures) console.log(`  • ${item}`)
console.log('')
process.exit(1)
