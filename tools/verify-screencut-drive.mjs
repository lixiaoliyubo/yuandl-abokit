/**
 * 截图覆盖层的**真鼠标**端到端（README §6.61 的人工验收自动化部分）
 * ----------------------------------------------------------------------------
 * 🔴 本脚本**分两相运行**（沙箱不允许从 node 里 spawn 子进程，
 *    鼠标注入必须由调用方单独跑 python）：
 *
 *   1) node --experimental-strip-types tools/verify-screencut-drive.mjs setup [端口]
 *        → 跳到截图页、挂 `screencut.done` 监听（window.__scDone）、ScreenCutBegin；
 *   2) python tools/sendinput-mouse.py drag 400 300 900 600        # 框出 500×300
 *   3) python tools/sendinput-mouse.py dblclick 650 450            # 选区中心双击 = 完成
 *   4) node --experimental-strip-types tools/verify-screencut-drive.mjs collect [端口]
 *        → 断言：done 消息 base64 非空、宽高 ≈ 500×300、剪贴板真的有图、
 *                页面 <img> 已挂上、会话 State.active=false。
 *
 * 前置：宿主带 `--webview2-debug-port` 启动；运行期间**别动鼠标**。
 * 标注绘制（矩形/椭圆/箭头/直线/文本）仍属人工验收（按钮坐标依赖布局，自动化脆）。
 */

import { fileURLToPath } from 'node:url'
import { dirname } from 'node:path'

const port = process.argv[3] ?? process.argv[2] ?? '9222'
const phase = process.argv[2] && process.argv[2] !== '9222' ? process.argv[2] : 'setup'
const baseUrl = `http://127.0.0.1:${port}`

let passed = 0
const failures = []
function check(name, actual, expected) {
  const ok = JSON.stringify(actual) === JSON.stringify(expected)
  if (ok) {
    passed += 1
    console.log(`  ✓ ${name}`)
  } else {
    failures.push(`${name}\n     期望: ${JSON.stringify(expected)}\n     实际: ${JSON.stringify(actual)}`)
    console.log(`  ✗ ${name}`)
  }
}

const targets = await (await fetch(`${baseUrl}/json/list`)).json()
const page = targets.find((t) => t.type === 'page')
if (!page) {
  console.log('❌ 未找到 page 目标（宿主未启动？）')
  process.exit(1)
}

const ws = new WebSocket(page.webSocketDebuggerUrl)
await new Promise((r) => { if (ws.readyState === 1) r(); else ws.onopen = r })
let id = 0
const pending = new Map()
ws.onmessage = (e) => { const m = JSON.parse(e.data); const r = pending.get(m.id); if (r) { pending.delete(m.id); r(m) } }
const send = (m, p) => new Promise((res) => { const i = ++id; pending.set(i, res); ws.send(JSON.stringify({ id: i, method: m, params: p })) })
const ev = async (expression) => {
  const m = await send('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true })
  if (m.result?.exceptionDetails) {
    throw new Error(m.result.exceptionDetails.exception?.description || m.result.exceptionDetails.text)
  }
  return m.result?.result?.value
}
const callNative = (method, ...args) =>
  ev(`window.chrome.webview.hostObjects.native.${method}(${args.map((a) => JSON.stringify(a)).join(',')})`).then(JSON.parse)

const sleep = (ms) => new Promise((r) => setTimeout(r, ms))

if (phase === 'setup') {
  console.log('\n== setup：跳到截图页 + 挂监听 + Begin ==')
  await ev("location.hash = '#/mediaing/screencut'")
  await sleep(1000)

  // 🔴 幂等清场：上一相/上一轮若半途中断（例如鼠标注入没跑），覆盖层会留在屏幕上
  //    并让会话保持 active → 本次 Begin 会拿到 {ok:false, code:"Busy"}。
  //    先 Reset 一次保证从空闲态起跑（无会话时 Reset 是 no-op，返回 canceled:false）。
  const wipe = await callNative('ScreenCutReset')
  check('起跑前 ScreenCutReset 幂等成功', wipe.ok, true)
  const idle = await callNative('ScreenCutState')
  check('起跑前 State.active=false（无残留会话）', idle.data.active, false)

  await ev(`window.__scDone = []; window.__scMark = Date.now(); window.chrome.webview.addEventListener('message', (e) => { if (e.data && e.data.name === 'screencut.done') window.__scDone.push(e.data.payload) })`)
  const dpr = await ev('window.devicePixelRatio')
  check('devicePixelRatio = 1（DIP=物理，框选尺寸可精确预期）', dpr, 1)

  const begin = await callNative('ScreenCutBegin')
  check('ScreenCutBegin ok', begin.ok, true)
  if (!begin.ok) console.log(`  ↳ 失败详情：code=${begin.code} message=${begin.message}`)
  await sleep(2600) // 200ms 最小化延时 + 窗口创建 + 整屏快照
  console.log('\n  现在运行：python tools/sendinput-mouse.py drag 400 300 900 600')
  console.log('  然后　　：python tools/sendinput-mouse.py dblclick 650 450')
  console.log('  最后　　：node --experimental-strip-types tools/verify-screencut-drive.mjs collect')
} else if (phase === 'collect') {
  // 可选参数：collect [端口] [期望宽|'snap'] [期望高]
  //   'snap' = 「吸附后误点击 → 双击完成」专项（README §6.61 用户实测缺陷的回归）：
  //            完成时应拿到**被吸附的窗口矩形**（尺寸未知 → 只做下界断言 ≥100），
  //            若误点击把选区清空了，这里会拿到 ≤4×4 的碎图或干脆收不到 done。
  const expectW = process.argv[4] ?? '500'
  const expectH = process.argv[5] ?? '300'
  const snapMode = expectW === 'snap'
  console.log(`\n== collect：断言成品与剪贴板（期望 ${snapMode ? '被吸附窗口矩形(≥100)' : `${expectW}×${expectH}`}） ==`)
  await sleep(1500)

  // 哨兵：setup 相写下的时间戳还在 → 两步之间页面**没有重载**，
  // 那么 __scDone 为空就只可能是消息没到（而不是被 reload 冲掉）。
  const mark = await ev('window.__scMark ?? null')
  check('页面未在两步之间重载（哨兵仍在）', typeof mark === 'number', true)

  const done = await ev('window.__scDone?.[0] ?? null')
  check('收到 screencut.done', done !== null, true)
  check('未被取消', done?.canceled, false)
  check('成品 base64 非空', (done?.base64 ?? '').length > 0, true)
  if (snapMode) {
    check('误点击后吸附选区幸存（宽 ≥100）', (done?.width ?? 0) >= 100, true)
    check('误点击后吸附选区幸存（高 ≥100）', (done?.height ?? 0) >= 100, true)
  } else {
    check(`宽度 ≈ ${expectW}（容差 6px）`, Math.abs((done?.width ?? 0) - Number(expectW)) <= 6, true)
    check(`高度 ≈ ${expectH}（容差 6px）`, Math.abs((done?.height ?? 0) - Number(expectH)) <= 6, true)
  }
  check('剪贴板已写入', done?.clipboardCopied, true)
  check('提示文案 = 旧实现逐字「截图成功并复制到剪贴板」', done?.notice, '截图成功并复制到剪贴板')

  const state = await callNative('ScreenCutState')
  check('完成后 State.active=false', state.data.active, false)

  const clip = await callNative('ReadClipboardImage')
  check('系统剪贴板真的有图（ReadClipboardImage 非空）', (clip.data?.base64 ?? '').length > 0, true)

  const imgBox = await ev(`(() => {
    const img = document.querySelector('.image')
    if (!img) return null
    return { loaded: img.complete && img.naturalWidth > 0, natural: img.naturalWidth + 'x' + img.naturalHeight }
  })()`)
  check('页面 <img> 已挂上并解码成功', imgBox?.loaded, true)
  check('页面显示的自然尺寸 = 成品物理尺寸', imgBox?.natural, `${done?.width}x${done?.height}`)
} else if (phase === 'clickpin') {
  // 从诊断日志读「钉图」按钮的物理屏幕中心（见 ScreenCutOverlayWindow.LogToolbarGeometry），
  // 打印出来给调用方注入 —— 工具条位置取决于选区，静态算不出来。
  // 用法：setup 相 Begin → drag 框选 → 本相打印坐标 → python click <x> <y> → collectpin
  const logPath = 'Yuandl.DevTools/bin/Debug/net8.0-windows/startup-status.txt'
  const { readFileSync } = await import('node:fs')
  const { join, dirname } = await import('node:path')
  const { fileURLToPath } = await import('node:url')
  const root = join(dirname(fileURLToPath(import.meta.url)), '..')
  const text = readFileSync(join(root, logPath), 'utf8')
  const line = text.split(/\r?\n/).filter((l) => l.includes('[截图] ToolBar=')).pop()
  if (!line) {
    console.log('❌ 诊断日志里没有 ToolBar 几何（选区还没定稿？先跑 setup + drag）')
    process.exit(1)
  }
  const pin = /钉图=(\d+),(\d+)/.exec(line)
  console.log('\n== clickpin：工具条几何 ==')
  console.log(`  ${line}`)
  if (!pin) {
    console.log('❌ 没解析到「钉图」按钮坐标')
    process.exit(1)
  }
  check('解析到「钉图」按钮坐标', pin.length, 3)
  console.log(`\n  运行：python tools/sendinput-mouse.py click ${pin[1]} ${pin[2]}`)
  console.log('  然后：node --experimental-strip-types tools/verify-screencut-drive.mjs collectpin 9222')
} else if (phase === 'pin') {
  // 钉图轮（README §6.61 差异表 #15/#16）：
  //   框出选区 → 点工具条「钉图」→ 断言 done 的 notice 走"已钉图"分支、剪贴板**未**写入。
  //   钉图窗本身是 WPF 窗口（CDP 够不着），它的控制条/最大化/最小化由 verify-screencut.mjs
  //   的静态断言保证代码形态在位；此处只保证"点了钉图会真的走钉图路径"。
  console.log('\n== pin：框选 + 点「钉图」按钮 ==')
  await ev("location.hash = '#/mediaing/screencut'")
  await sleep(600)

  const wipe = await callNative('ScreenCutReset')
  check('起跑前 ScreenCutReset 幂等成功', wipe.ok, true)

  await ev(`window.__scDone = []; window.__scMark = Date.now(); window.chrome.webview.addEventListener('message', (e) => { if (e.data && e.data.name === 'screencut.done') window.__scDone.push(e.data.payload) })`)

  const begin = await callNative('ScreenCutBegin')
  check('ScreenCutBegin ok', begin.ok, true)
  if (!begin.ok) console.log(`  ↳ 失败详情：code=${begin.code} message=${begin.message}`)
  await sleep(2600)
  console.log('\n  现在运行：python tools/sendinput-mouse.py drag 400 300 900 600')
  console.log('  然后　　：node --experimental-strip-types tools/verify-screencut-drive.mjs collect 9222 500 300')
  console.log('  （用 collect 证实「只框选不点工具」的基线成立后，再跑下面这条钉图专用 collect）')
  console.log('  钉图断言：node --experimental-strip-types tools/verify-screencut-drive.mjs collectpin')
} else if (phase === 'collectpin') {
  console.log('\n== collectpin：钉图路径断言（剪贴板不应被写入） ==')
  await sleep(1200)

  const done = await ev('window.__scDone?.[0] ?? null')
  check('收到 screencut.done', done !== null, true)
  check('钉图不是"取消"', done?.canceled, false)
  check('提示文案 = 钉图分支', done?.notice, '已钉图：双击图片或按 Esc 关闭')
  check('钉图 base64 为空（成品不回流页面）', (done?.base64 ?? '').length, 0)
  check('钉图不写剪贴板', done?.clipboardCopied, false)
  check('钉图尺寸合理（宽高 ≥100，下界断言：拖动落点可能被窗口吸附，尺寸不固定）',
    (done?.width ?? 0) >= 100 && (done?.height ?? 0) >= 100, true)
  console.log(`  ↳ 实际钉图尺寸：${done?.width}x${done?.height}`)

  const state = await callNative('ScreenCutState')
  check('钉图后 State.active=false', state.data.active, false)
} else {
  console.log(`未知相：${phase}（应为 setup / collect / pin / collectpin）`)
  process.exit(1)
}

ws.close()

console.log(`\n✅ 通过 ${passed} 项` + (failures.length === 0 ? '' : `，❌ 失败 ${failures.length} 项：\n\n${failures.join('\n---\n')}`))
process.exit(failures.length === 0 ? 0 : 1)
