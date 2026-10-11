/**
 * 截图工具（ScreenCutPage → /mediaing/screencut）—— 验证（README §6.61）
 * ----------------------------------------------------------------------------
 * 两类检查：
 *   · **静态一致性**（不需要宿主，永远跑）——
 *       1. 消息名成对：`WebMessages.cs` 的 `screencut.done` ↔ `api/messages.ts`；
 *       2. 桥接方法成对：`NativeBridge.ScreenCut.cs` 的 4 个方法 ↔ `host.ts` 的 `screenCut` 域；
 *       3. 三处同时补上：`LegacyPageRoutes.cs`、`router/index.ts`、`NavItem.cs`（§6.60 的约定）；
 *       4. 🔴 **OCR 裁剪证据**：新页面/新桥接里不得再出现 PaddleOCR；
 *          旧「OCR识别」按钮不得出现在新页面（功能点 #13-#18 明确裁掉）；
 *   · **端到端**（需要宿主带 `--webview2-debug-port` 启动）——
 *       ScreenCutState / ScreenCutCancel / ScreenCutReset 的空闲态行为；
 *       ScreenCutBegin → State.active=true → ScreenCutCancel → State.active=false
 *       （真开一次覆盖层再程序化取消 —— 截图没有"必须人工框选"的前置，
 *        与 GIF 脚本不同，这里可以安全地端到端跑一圈）；
 *       页面渲染锚点。
 *
 * 运行：node --experimental-strip-types tools/verify-screencut.mjs [CDP端口]
 */

import { existsSync, readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

const here = dirname(fileURLToPath(import.meta.url))
const root = dirname(here)

let passed = 0
const failures = []
function check(name, actual, expected) {
  const ok = JSON.stringify(actual) === JSON.stringify(expected)
  if (ok) {
    passed += 1
  } else {
    failures.push(`${name}\n     期望: ${JSON.stringify(expected)}\n     实际: ${JSON.stringify(actual)}`)
  }
}

/* ======================================================================
 * 一、静态一致性
 * ==================================================================== */

const csMessages = readFileSync(join(root, 'Yuandl.DevTools/Bridge/WebMessages.cs'), 'utf8')
const tsMessages = readFileSync(join(root, 'Yuandl.Web/src/api/messages.ts'), 'utf8')

// 1. 消息名成对
check(`C# HostMessageNames.ScreenCutDone = 'screencut.done'`, csMessages.includes('public const string ScreenCutDone = "screencut.done"'), true)
check(`TS HostMessageNames.ScreenCutDone = 'screencut.done'`, tsMessages.includes(`ScreenCutDone: 'screencut.done'`), true)
check(`TS ScreenCutDonePayload 已定义`, tsMessages.includes('interface ScreenCutDonePayload'), true)

// 2. 桥接方法成对
const csBridge = readFileSync(join(root, 'Yuandl.DevTools/Bridge/NativeBridge.ScreenCut.cs'), 'utf8')
const tsHost = readFileSync(join(root, 'Yuandl.Web/src/api/host.ts'), 'utf8')
for (const method of ['ScreenCutBegin', 'ScreenCutCancel', 'ScreenCutState', 'ScreenCutReset']) {
  check(`C# 桥接方法 ${method}`, new RegExp(`Task<string> ${method}\\(`).test(csBridge), true)
  check(`TS screenCut 域调用 '${method}'`, tsHost.includes(`'${method}'`), true)
}

// 3. 三处同时补上（§6.60 约定：路由表 / 前端 router / 原生导航）
const csRoutes = readFileSync(join(root, 'Yuandl.DevTools/Services/Home/LegacyPageRoutes.cs'), 'utf8')
const tsRouter = readFileSync(join(root, 'Yuandl.Web/src/router/index.ts'), 'utf8')
const csNav = readFileSync(join(root, 'Yuandl.DevTools/Models/NavItem.cs'), 'utf8')
check('LegacyPageRoutes 含 ScreenCutPage → /mediaing/screencut', csRoutes.includes('["ScreenCutPage"] = "/mediaing/screencut"'), true)
check('前端路由含 /mediaing/screencut', tsRouter.includes("path: '/mediaing/screencut'"), true)
check('前端路由组件指向 ScreenCutView', tsRouter.includes("@/views/ScreenCutView.vue"), true)
check('原生导航含「截图工具」', csNav.includes('new NavItem("截图工具", "/mediaing/screencut"'), true)

// 4. OCR 裁剪证据（页面/模板注释里**说明**裁掉 OCR 是合法的 —— 只查按钮与真正的代码）
const view = readFileSync(join(root, 'Yuandl.Web/src/views/ScreenCutView.vue'), 'utf8')
const viewTemplate = view.slice(view.indexOf('<template>'))
check('新页面模板没有「OCR识别」按钮', viewTemplate.includes('>OCR识别<'), false)
check('新页面不含 PaddleOCREngine 调用', view.includes('PaddleOCREngine'), false)
check('新宿主服务不引 PaddleOCRSharp 包', /PaddleOCRSharp/i.test(csBridge), false)
const csSession = readFileSync(join(root, 'Yuandl.DevTools/Services/ScreenCut/ScreenCutSession.cs'), 'utf8')
const csCapture = readFileSync(join(root, 'Yuandl.DevTools/Services/ScreenCut/ScreenCutCapture.cs'), 'utf8')
check('ScreenCutSession 不引 PaddleOCR', /PaddleOCRSharp/i.test(csSession), false)
check('ScreenCutCapture 不引 PaddleOCR', /PaddleOCRSharp/i.test(csCapture), false)

// 5. 会话层关键机制在位（防"只写了壳"）
check('覆盖层窗口存在', csSession.includes('ScreenCutOverlayWindow'), true)
check('会话在 Show 之前抓快照（SetSnapshot 在 Show 之前）',
  csSession.indexOf('SetSnapshot') >= 0 && csSession.indexOf('SetSnapshot') < csSession.indexOf('overlay.Show()'), true)
check('完成回调含剪贴板', csSession.includes('Clipboard.SetImage'), true)
check('旧提示文案逐字保留「截图成功并复制到剪贴板」', csSession.includes('截图成功并复制到剪贴板'), true)
check('旧提示文案逐字保留「截图已取消」', csSession.includes('截图已取消'), true)
check('覆盖层含微信式工具集（矩形/椭圆/箭头/画笔/马赛克/文本）',
  ['DrawMultipleControl', 'DrawArrowControl', 'DrawInkControl', 'DrawMosaic', 'BuildMosaicSource', 'OpenTextEditor', 'CommitTextEditor', 'Pin']
    .every((m) => readFileSync(join(root, 'Yuandl.DevTools/Views/ScreenCutOverlayWindow.xaml.cs'), 'utf8').includes(m)), true)
check('钉图悬浮窗存在（ScreenPinWindow，微信钉图语义）',
  existsSync(join(root, 'Yuandl.DevTools/Views/ScreenPinWindow.xaml.cs'))
  && readFileSync(join(root, 'Yuandl.DevTools/Services/ScreenCut/ScreenCutSession.cs'), 'utf8').includes('ScreenPinWindow'), true)
check('钉图窗含悬停控制条（置顶切换/最大化/最小化/关闭，移入显示移出隐藏）',
  (() => {
    const xaml = readFileSync(join(root, 'Yuandl.DevTools/Views/ScreenPinWindow.xaml'), 'utf8')
    const cs = readFileSync(join(root, 'Yuandl.DevTools/Views/ScreenPinWindow.xaml.cs'), 'utf8')
    const interop = readFileSync(join(root, 'Yuandl.DevTools/Interop/MonitorLayout.cs'), 'utf8')
    // XAML：四个按钮 + 控制条（Pad #01000000 防分层窗口透明区点击穿透 → 间隙 MouseLeave 闪烁）
    const xamlOk = ['PinBar', 'PinTopmostButton', 'PinMaximizeButton', 'PinMinimizeButton', 'PinCloseButton', '#01000000']
      .every((m) => xaml.includes(m))
    // 代码：悬停显隐 + 锚点回算 + 工作区最大化（贴 rcWork 不盖任务栏）+ 最小化临时进任务栏
    const csOk = ['MouseEnter', 'MouseLeave', 'PlaceBar', 'MaximizeToWorkArea', 'RestoreSize', 'ShowInTaskbar = true']
      .every((m) => cs.includes(m))
    const interopOk = interop.includes('GetWorkArea') && interop.includes('rcWork')
    return xamlOk && csOk && interopOk
  })(), true)
check('文本提交后工具归位 + 编辑期吞点击（用户实测缺陷回归）',
  readFileSync(join(root, 'Yuandl.DevTools/Views/ScreenCutOverlayWindow.xaml.cs'), 'utf8').includes('CommitTextEditor();\n            return;'), true)

/* ======================================================================
 * 二、端到端（宿主未启动则明确跳过）
 * ==================================================================== */

const port = process.argv[2] ?? '9222'
const baseUrl = `http://127.0.0.1:${port}`
let cdp = null
try {
  cdp = await (await fetch(`${baseUrl}/json/version`, { signal: AbortSignal.timeout(1500) })).json()
} catch {
  cdp = null
}

if (cdp) {
  const targets = await (await fetch(`${baseUrl}/json/list`)).json()
  const page = targets.find((t) => t.type === 'page')
  if (!page) {
    console.log('⚠️ 未找到 page 目标，跳过端到端')
  } else {
    const ws = new WebSocket(page.webSocketDebuggerUrl)
    let id = 0
    const pending = new Map()
    await new Promise((r) => { if (ws.readyState === 1) r(); else ws.onopen = r })
    const send = (m, p) => new Promise((res) => { const i = ++id; pending.set(i, res); ws.send(JSON.stringify({ id: i, method: m, params: p })) })
    ws.onmessage = (e) => { const m = JSON.parse(e.data); const r = pending.get(m.id); if (r) { pending.delete(m.id); r(m) } }
    const callNative = async (method, ...args) =>
      JSON.parse(
        await (
          await send('Runtime.evaluate', {
            expression: `window.chrome.webview.hostObjects.native.${method}(${args.map((a) => JSON.stringify(a)).join(',')})`,
            awaitPromise: true,
            returnByValue: true,
          })
        ).result?.result?.value,
      )
    const ev = async (expression) => {
      const m = await send('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true })
      if (m.result?.exceptionDetails) {
        throw new Error(m.result.exceptionDetails.exception?.description || m.result.exceptionDetails.text)
      }
      return m.result?.result?.value
    }

    /* ---- 空闲态：State / Cancel / Reset 都不炸 ---- */
    const state = await callNative('ScreenCutState')
    check('ScreenCutState ok', state.ok, true)
    check('ScreenCutState 返回 active 字段', typeof state.data.active === 'boolean', true)

    const reset = await callNative('ScreenCutReset')
    check('ScreenCutReset 无会话 ok', reset.ok, true)
    check('ScreenCutReset 无会话返回 canceled=false', reset.data.canceled, false)

    const cancel = await callNative('ScreenCutCancel')
    check('ScreenCutCancel 无会话 ok', cancel.ok, true)
    check('ScreenCutCancel 无会话返回 canceled=false', cancel.data.canceled, false)

    /* ---- 页面渲染：直接跳路由，断言真实挂载 ---- */
    await ev("location.hash = '#/mediaing/screencut'")
    await new Promise((r) => setTimeout(r, 1200))
    const pageText = await ev('document.body.innerText')
    for (const anchor of ['选择文件', '保存文件', '开始截图']) {
      check(`截图页面渲染含「${anchor}」`, String(pageText).includes(anchor), true)
    }
    // OCR 已裁掉：渲染出的页面上不得再出现旧按钮
    check('截图页面不再含「OCR识别」按钮', String(pageText).includes('OCR识别'), false)
    check('截图页面占位文案不再是「OCR识别」', viewTemplate.includes('>OCR识别<'), false)

    /* ---- 端到端开一次覆盖层再取消（不需要人工框选） ---- */
    const begin = await callNative('ScreenCutBegin')
    check('ScreenCutBegin ok', begin.ok, true)
    check('ScreenCutBegin 返回 started', begin.data.started, true)

    await new Promise((r) => setTimeout(r, 2500)) // 200ms 最小化延时 + 窗口创建 + 快照
    const duringState = await callNative('ScreenCutState')
    check('会话进行中 State.active=true', duringState.data.active, true)

    const stop = await callNative('ScreenCutCancel')
    check('ScreenCutCancel 有会话 ok', stop.ok, true)

    await new Promise((r) => setTimeout(r, 800))
    const afterState = await callNative('ScreenCutState')
    check('取消后 State.active=false', afterState.data.active, false)

    // 取消后应能再开一轮（会话收尾干净，没有把窗口留在半途）
    const begin2 = await callNative('ScreenCutBegin')
    check('取消后可再次 Begin', begin2.ok, true)
    await new Promise((r) => setTimeout(r, 2500))
    const during2 = await callNative('ScreenCutState')
    check('第二轮会话 active=true', during2.data.active, true)
    await callNative('ScreenCutCancel')
    await new Promise((r) => setTimeout(r, 800))
    const after2 = await callNative('ScreenCutState')
    check('第二轮取消后 active=false', after2.data.active, false)

    ws.close()
  }
} else {
  console.log(`\n⚠️  端口 ${port} 上没有 CDP 端点 —— 跳过端到端（静态一致性已全部跑过）。`)
}

/* ====================================================================== */

console.log(`\n✅ 通过 ${passed} 项` + (failures.length === 0 ? '' : `，❌ 失败 ${failures.length} 项：\n\n${failures.join('\n---\n')}`))
process.exit(failures.length === 0 ? 0 : 1)
