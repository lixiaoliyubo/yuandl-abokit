/**
 * 时间戳工具（TimestampToolPage）—— 验证
 * ----------------------------------------------------------------------------
 * 桥接直测：ListTimeZones 非空 / ConvertTimestamp 时间戳→日期 与已知值一致 /
 *           字段变更方向（改年）往返一致 / 无效时区返回失败。
 * 页面：挂载 / 时区下拉 / 字段渲染。
 *
 * 运行：node --experimental-strip-types tools/verify-timestamp.mjs 9222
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
  /* ---- ListTimeZones ---- */
  const tz = await callNative('ListTimeZones')
  check('ListTimeZones ok', tz.ok, true)
  check('时区列表非空', Array.isArray(tz.data.timezones) && tz.data.timezones.length > 0, true)
  check('含本地显示名', typeof tz.data.localDisplayName === 'string' && tz.data.localDisplayName.length > 0, true)

  // 取一个已知时区：UTC
  const utc = tz.data.timezones.find((x) => x.id === 'UTC')
  const utcId = utc?.id ?? tz.data.timezones[0].id

  /* ---- ConvertTimestamp：时间戳 → 日期（UTC 时区，0 → 1970-01-01 00:00:00） ---- */
  const r0 = await callNative('ConvertTimestamp', JSON.stringify({ timestamp: 0, timezoneId: utcId }))
  check('ConvertTimestamp(0) ok', r0.ok, true)
  check('timestamp 0 → 年 1970', r0.data.year, 1970)
  check('timestamp 0 → 月 1', r0.data.month, 1)
  check('timestamp 0 → 日 1', r0.data.day, 1)
  check('timestamp 0 → 偏移 +00:00', r0.data.dstOffsetValue, '+00:00')

  /* ---- ConvertTimestamp：字段变更（改年 1970→2000，UTC） ---- */
  const r1 = await callNative('ConvertTimestamp', JSON.stringify({ timestamp: 0, timezoneId: utcId, changeField: 'year', changeValue: 2000 }))
  check('改年 2000 → ok', r1.ok, true)
  check('改年 2000 → 年 2000', r1.data.year, 2000)
  // 2000-01-01 00:00:00 UTC = 946684800
  check('改年 2000 → 时间戳 946684800', r1.data.timestamp, 946684800)

  /* ---- 无效时区 ---- */
  const bad = await callNative('ConvertTimestamp', JSON.stringify({ timestamp: 0, timezoneId: 'NoSuchZone' }))
  check('无效时区返回失败', bad.ok, false)

  /* ---- 页面挂载 ---- */
  await ev(`location.hash = '#/utility/timestamp'; 'ok'`)
  await new Promise((r) => setTimeout(r, 2500))
  check('页面挂载 .timestamp-tool', await ev(`!!document.querySelector('.timestamp-tool')`), true)
  check('时区下拉存在', await ev(`!!document.querySelector('.timestamp-tool .el-select')`), true)
  check('字段输入框 6 个', await ev(`document.querySelectorAll('.timestamp-tool .el-input-number').length`), 6)

  ws.close()
} catch (e) {
  failures.push(`验证异常：${e.message}`)
}

console.log('\n=== 结论 ===')
if (failures.length === 0) {
  console.log(`\n✅ 时间戳工具验证通过（${passed} 项）\n`)
  process.exit(0)
}
console.log(`\n❌ ${passed} 项通过，${failures.length} 项失败\n`)
for (const item of failures) console.log(`  • ${item}`)
console.log('')
process.exit(1)
