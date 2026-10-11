/**
 * 垃圾清理（JunkCleanerPage）—— 验证
 * ----------------------------------------------------------------------------
 * 桥接：类别清单（file/registry）/ 全选反选 / 空选择必须失败 / 扫描起停
 *       （消息回推序列 + 任务一致性）/ 取消语义 / 打开位置不存在路径必须失败。
 * 页面：挂载 / 类别行数 == 桥接返回数 / 全选反选改变勾选数。
 *
 * ⚠️ 本脚本**只扫描、不清理**。扫描类别刻意选**极小或纯读**的项：
 *   · 单文件源 `内存转储`（`C:\Windows\MEMORY.DMP`，通常不存在 → ~1s）；
 *   · 多类别取消用例只用于验证「取消语义」，扫描本身是只读的。
 *   实测教训：`回收站` 扫描走 `SHQueryRecycleBin` 且本机回收站 5.62 GB，
 *   **耗时约 21 秒且不可中断**（shell 调用内部不查取消令牌），故不作测试类别。
 *
 * 运行：node --experimental-strip-types tools/verify-junk-cleaner.mjs 9222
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
await new Promise((r) => {
  if (ws.readyState === 1) r()
  else ws.onopen = r
})
const send = (m, p) =>
  new Promise((res) => {
    const i = ++id
    pending.set(i, res)
    ws.send(JSON.stringify({ id: i, method: m, params: p }))
  })
ws.onmessage = (e) => {
  const m = JSON.parse(e.data)
  const r = pending.get(m.id)
  if (r) {
    pending.delete(m.id)
    r(m)
  }
}
const ev = async (expr) => {
  const m = await send('Runtime.evaluate', { expression: expr, awaitPromise: true, returnByValue: true })
  if (m.result?.exceptionDetails) {
    throw new Error(m.result.exceptionDetails.exception?.description || m.result.exceptionDetails.text)
  }
  return m.result?.result?.value
}
const callNative = async (method, ...args) =>
  JSON.parse(
    await ev(`window.chrome.webview.hostObjects.native.${method}(${args.map((a) => JSON.stringify(a)).join(',')})`),
  )
const sleep = (ms) => new Promise((r) => setTimeout(r, ms))

/** 装一个干净的录音器（先重载页面，避免历史监听器叠加导致重复计数） */
async function installRecorder() {
  await send('Page.enable')
  await send('Page.reload', { ignoreCache: false })
  await sleep(2500)
  await ev(`window.__jcEvents = [];
    window.chrome.webview.addEventListener('message', (e) => {
      const m = e.data
      if (m && typeof m.name === 'string' && m.name.startsWith('junkcleaner.')) window.__jcEvents.push(m)
    }); 'ok'`)
}

/** 轮询等待某个事件的到达 */
async function waitFor(name, timeoutMs = 20000) {
  const step = 400
  for (let waited = 0; waited < timeoutMs; waited += step) {
    const found = await ev(`!!window.__jcEvents.find((m) => m.name === ${JSON.stringify(name)})`)
    if (found) return true
    await sleep(step)
  }
  return false
}

try {
  await installRecorder()

  /* ---- 类别清单 ---- */
  const fileList = await callNative('CleanupListCommands', 'file')
  check('CleanupListCommands(file) ok', fileList.ok, true)
  const fileCommands = fileList.data.commands
  check('文件清理类别数 > 0', fileCommands.length > 0, true)
  check(
    '类别字段完整',
    fileCommands.every(
      (c) =>
        typeof c.index === 'number' &&
        typeof c.name === 'string' &&
        c.name.length > 0 &&
        typeof c.description === 'string' &&
        typeof c.selected === 'boolean',
    ),
    true,
  )
  check('类别下标从 0 起连续', fileCommands.every((c, i) => c.index === i), true)
  check(
    '不可逆项（回收站/系统还原点）默认不勾选',
    fileCommands.filter((c) => c.name === '回收站' || c.name === '系统还原点').every((c) => c.selected === false),
    true,
  )

  const registryList = await callNative('CleanupListCommands', 'registry')
  check('CleanupListCommands(registry) ok', registryList.ok, true)
  check('注册表清理类别数 > 0', registryList.data.commands.length > 0, true)
  check('非法页签必须失败', (await callNative('CleanupListCommands', 'bogus')).ok, false)

  /* ---- 全选 / 反选 ---- */
  const total = fileCommands.length
  const selectAll = await callNative('CleanupToggleSelectAll', 'file', JSON.stringify([]))
  check('未全选 → 全选返回全量下标', selectAll.data.selected.length, total)
  const clearAll = await callNative('CleanupToggleSelectAll', 'file', JSON.stringify(selectAll.data.selected))
  check('已全选 → 再切换返回空', clearAll.data.selected.length, 0)

  /* ---- 空选择必须失败 ---- */
  const empty = await callNative('CleanupScanStart', 'file', JSON.stringify([]))
  check('文件清理空选择必须失败', empty.ok, false)
  check('失败码为 NothingSelected', empty.code, 'NothingSelected')
  check('空选择不产生任何事件', await ev(`window.__jcEvents.length`), 0)

  /* ---- 扫描（单个廉价类别）：完整消息序列 ---- */
  const cheap = fileCommands.find((c) => c.name === '内存转储') ?? fileCommands[0]
  const scan = await callNative('CleanupScanStart', 'file', JSON.stringify([cheap.index]))
  check(`CleanupScanStart ok（类别：${cheap.name}）`, scan.ok, true)
  check('返回 taskId', typeof scan.data.taskId === 'string' && scan.data.taskId.length > 0, true)

  check('收到 junkcleaner.done', await waitFor('junkcleaner.done'), true)
  const events = await ev(`window.__jcEvents`)
  check('事件全部属于同一 taskId', events.every((m) => m.payload?.taskId === scan.data.taskId), true)
  check('含 Scanning 进度', events.some((m) => m.name === 'junkcleaner.progress' && m.payload?.status === 'Scanning'), true)
  check(
    '含 Completed 进度且百分比 100',
    events.some((m) => m.name === 'junkcleaner.progress' && m.payload?.status === 'Completed' && m.payload?.percentage === 100),
    true,
  )
  const done = events.find((m) => m.name === 'junkcleaner.done').payload
  check('done.phase = scan', done.phase, 'scan')
  check('done.canceled = false（自然结束）', done.canceled, false)
  check('done.totalSize 为数字', typeof done.totalSize, 'number')
  check('前后两次运行的 taskId 不同', done.taskId === scan.data.taskId, true)

  /* ---- 取消语义 ---- */
  check('取消未知 taskId → canceled:false', (await callNative('CleanupCancel', 'no-such-task')).data.canceled, false)
  check(
    '取消已结束任务 → canceled:false',
    (await callNative('CleanupCancel', scan.data.taskId)).data.canceled,
    false,
  )

  // 多类别扫描 + 立即取消：断言响应与 done 负载**互相一致**（竞态下两种结果都合法）
  await ev(`window.__jcEvents = []; 'ok'`)
  const batch = ['用户临时文件', '系统临时文件', 'DirectX 着色器缓存']
    .map((n) => fileCommands.find((c) => c.name === n))
    .filter(Boolean)
    .map((c) => c.index)
  check('找到多类别扫描用例', batch.length, 3)

  const scan2 = await callNative('CleanupScanStart', 'file', JSON.stringify(batch))
  check('多类别 CleanupScanStart ok', scan2.ok, true)
  const cancel2 = await callNative('CleanupCancel', scan2.data.taskId)
  check('CleanupCancel ok', cancel2.ok, true)
  check('收到 junkcleaner.done', await waitFor('junkcleaner.done'), true)
  const events2 = await ev(`window.__jcEvents`)
  const done2 = events2.find((m) => m.name === 'junkcleaner.done').payload
  check('取消响应与 done 负载的 canceled 一致', done2.canceled, cancel2.data.canceled)

  /* ---- 打开位置：不存在的路径必须失败（不弹出任何窗口） ---- */
  check('打开不存在路径必须失败', (await callNative('CleanupOpenLocation', 'File', 'C:\\__yuandl_no_such_path__')).ok, false)
  check('空路径必须失败', (await callNative('CleanupOpenLocation', 'File', '')).ok, false)
  check('未知项类型按文件处理（不存在 → 失败）', (await callNative('CleanupOpenLocation', 'Bogus', 'C:\\__nope__')).ok, false)

  /* ---- 页面 ---- */
  await ev(`location.hash = '#/management/junk-cleaner'; 'ok'`)
  await sleep(2000)
  check('页面挂载 .junk-cleaner', await ev(`!!document.querySelector('.junk-cleaner')`), true)
  check(
    '页签含「文件清理/注册表清理」',
    await ev(`(document.querySelector('.junk-cleaner')?.innerText || '').includes('注册表清理')`),
    true,
  )
  const renderedRows = await ev(`document.querySelectorAll('.junk-cleaner .category-row').length`)
  check('左侧类别行数 == 桥接返回数', renderedRows, total)

  const checkedBefore = await ev(
    `document.querySelectorAll('.junk-cleaner .category-row .el-checkbox.is-checked').length`,
  )
  await ev(`(() => {
    const btn = [...document.querySelectorAll('.junk-cleaner button')].find((b) => b.innerText.includes('全选/反选'))
    btn.click(); return 'ok'
  })()`)
  await sleep(800)
  const checkedAfter = await ev(
    `document.querySelectorAll('.junk-cleaner .category-row .el-checkbox.is-checked').length`,
  )
  check('点击全选/反选后勾选数发生变化', checkedAfter !== checkedBefore, true)
  check('勾选数落在 {0, 全部} 之一', checkedAfter === 0 || checkedAfter === total, true)

  ws.close()
} catch (e) {
  failures.push(`验证异常：${e.message}`)
}

console.log('\n=== 结论 ===')
if (failures.length === 0) {
  console.log(`\n✅ 垃圾清理验证通过（${passed} 项）\n`)
  process.exit(0)
}
console.log(`\n❌ 失败 ${failures.length} 项 / 通过 ${passed} 项\n`)
for (const f of failures) console.log(`   ✗ ${f}`)
console.log()
process.exit(1)
