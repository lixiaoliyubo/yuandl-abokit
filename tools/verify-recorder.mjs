/**
 * 屏幕录制（RecorderPage → /mediaing/recorder）—— 验证（README §6.65）
 * ----------------------------------------------------------------------------
 * 三类检查：
 *   · **静态一致性**（不需要宿主，永远跑）——
 *       1. 消息名成对：`WebMessages.cs` 的 `recorder.state` / `recorder.done` ↔ `api/messages.ts`；
 *       2. 桥接方法成对：`NativeBridge.Recorder.cs` 的 5 个方法 ↔ `host.ts` 的 `recorder` 域；
 *       3. 三处同时补上：`LegacyPageRoutes.cs`、`router/index.ts`、`NavItem.cs`（§6.60 的约定）；
 *       4. 会话层关键机制在位（防"只写了壳"）：25 项配置逐项构建、多屏覆盖层、首按者赢、
 *          阶段机、取消删半成品、收尾还原宿主窗口；
 *       5. 依赖证据：`ScreenRecorderLib.dll` 在位（旧库文件曾被认为缺失，实际存在）。
 *   · **端到端（只读探测）**（需要宿主带 `--webview2-debug-port` 启动）——
 *       RecorderState / RecorderStatePull 的空闲态行为；
 *       页面渲染锚点。
 *
 * 🔴 **为什么端到端不真开一次录制**：`RecorderStart` 会最小化宿主窗口并铺满所有显示器的
 *    置顶覆盖层，接管真实鼠标键盘 —— 在无人值守的脚本里跑会留下无法回收的覆盖层，
 *    并且"录到一半"的 mp4 会落在磁盘上。区别于截图（Begin 后可直接程序化 Cancel），
 *    录制的取消路径必须先经过"框选"，脚本无法可靠模拟。故这里只验证：
 *      ① 未开录时各接口的空闲态语义正确；
 *      ② 参数校验在各非法输入下确实拒绝（真调 RecorderStart 但**故意给非法参数**，
 *         宿主在校验处就返回，不会真的起会话）；
 *      ③ 页面渲染正确。
 *    真正的"开录 → 暂停 → 完成"留给人工验收（README §6.65 有步骤）。
 *
 * 运行：node tools/verify-recorder.mjs [CDP端口]
 */

import { existsSync, readFileSync, statSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'
import { createHash } from 'node:crypto'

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
const csBridge = readFileSync(join(root, 'Yuandl.DevTools/Bridge/NativeBridge.Recorder.cs'), 'utf8')
const tsHost = readFileSync(join(root, 'Yuandl.Web/src/api/host.ts'), 'utf8')

// 1. 消息名成对（宿主 C# 常量 ↔ 前端常量）
check(`C# HostMessageNames.RecorderState = 'recorder.state'`, csMessages.includes('public const string RecorderState = "recorder.state"'), true)
check(`C# HostMessageNames.RecorderDone = 'recorder.done'`, csMessages.includes('public const string RecorderDone = "recorder.done"'), true)
check(`TS HostMessageNames.RecorderState = 'recorder.state'`, tsMessages.includes(`RecorderState: 'recorder.state'`), true)
check(`TS HostMessageNames.RecorderDone = 'recorder.done'`, tsMessages.includes(`RecorderDone: 'recorder.done'`), true)

// 2. payload 类型成对
check('TS RecorderStatePayload 已定义', tsMessages.includes('interface RecorderStatePayload'), true)
check('TS RecorderDonePayload 已定义', tsMessages.includes('interface RecorderDonePayload'), true)
check('TS RecorderDevicesPayload 已定义', tsMessages.includes('interface RecorderDevicesPayload'), true)
check('TS RecorderPhaseName 已定义', readFileSync(join(root, 'Yuandl.Web/src/types/host.d.ts'), 'utf8').includes('export type RecorderPhaseName'), true)

// 3. 桥接方法成对（C# 方法名大小写敏感，前后端必须逐字一致）
for (const method of ['RecorderState', 'RecorderStart', 'RecorderControl', 'RecorderCancel', 'RecorderStatePull']) {
  check(`C# 桥接方法 ${method}`, new RegExp(`Task<string> ${method}\\(`).test(csBridge), true)
}
for (const method of ['RecorderState', 'RecorderStart', 'RecorderControl', 'RecorderCancel', 'RecorderStatePull']) {
  check(`TS recorder 域调用 '${method}'`, tsHost.includes(`'${method}'`), true)
}

// 4. 三处同时补上（§6.60 约定：宿主路由表 / 前端 router / 原生导航树）
const csRoutes = readFileSync(join(root, 'Yuandl.DevTools/Services/Home/LegacyPageRoutes.cs'), 'utf8')
const tsRouter = readFileSync(join(root, 'Yuandl.Web/src/router/index.ts'), 'utf8')
const csNav = readFileSync(join(root, 'Yuandl.DevTools/Models/NavItem.cs'), 'utf8')
check('LegacyPageRoutes 含 RecorderPage → /mediaing/recorder', csRoutes.includes('["RecorderPage"] = "/mediaing/recorder"'), true)
check('前端路由含 /mediaing/recorder', tsRouter.includes("path: '/mediaing/recorder'"), true)
check('前端路由组件指向 RecorderView', tsRouter.includes('@/views/RecorderView.vue'), true)
check('原生导航含「录屏」', csNav.includes('new NavItem("录屏", "/mediaing/recorder"'), true)

// 4b. 目录表已把 RecorderPage 从"待迁移"移出（注释里不再并列 Recorder）
const csCatalog = readFileSync(join(root, 'Yuandl.DevTools/Services/Home/LegacyPageCatalog.cs'), 'utf8')
check('LegacyPageCatalog 的 Mediaing 注释不再含"Recorder / VideoCrop"', csCatalog.includes('含尚未迁移的 Recorder / VideoCrop'), false)
check('LegacyPageCatalog 仍保留 RecorderPage 条目（供收藏写库）', csCatalog.includes('["RecorderPage"] = new('), true)

// 5. 会话层关键机制在位（防"只写了壳"）
const csSession = readFileSync(join(root, 'Yuandl.DevTools/Services/Recorder/RecorderSession.cs'), 'utf8')
const csOverlaySession = readFileSync(join(root, 'Yuandl.DevTools/Services/Recorder/RecorderOverlaySession.cs'), 'utf8')
const csTypes = readFileSync(join(root, 'Yuandl.DevTools/Services/Recorder/RecorderTypes.cs'), 'utf8')
const csOverlay = readFileSync(join(root, 'Yuandl.DevTools/Views/RecorderOverlayWindow.xaml.cs'), 'utf8')

// 5a. 引擎包装：别名必须存在（否则 `Recorder` 命名空间遮蔽引擎类型，旧版踩过）
check('RecorderSession 用别名解命名空间遮蔽', csSession.includes('using SRecorder = ScreenRecorderLib.Recorder'), true)
check('RecorderSession 用别名解 RecorderOptions 遮蔽', csSession.includes('using SRRecorderOptions = ScreenRecorderLib.RecorderOptions'), true)

// 5b. 25 项配置逐项映射（数一遍 BuildOptions 里的赋值，不能漏项导致静默降级）
const buildStart = csSession.indexOf('private static SRRecorderOptions BuildOptions(')
const buildBody = buildStart >= 0 ? csSession.slice(buildStart, csSession.indexOf('\n    }', buildStart)) : ''
const optionCount = (buildBody.match(/\b(SourceOptions|OutputOptions|AudioOptions|VideoEncoderOptions|MouseOptions|LogOptions|SnapshotOptions|OverlayOptions)\b/g) ?? []).length
check('BuildOptions 覆盖 8 个选项子树', optionCount >= 8, true)
for (const field of ['Framerate', 'Bitrate', 'IsAudioEnabled', 'IsMouseClicksDetected', 'IsCaptureCam']) {
  check(`BuildOptions 映射 ${field}`, buildBody.includes(field), true)
}

// 5c. 阶段机 + 终态事件
for (const phase of ['Idle', 'Selecting', 'Starting', 'Recording', 'Paused', 'Stopping', 'Stopped']) {
  check(`RecorderPhase 含 ${phase}`, csTypes.includes(phase), true)
}
check('引擎暴露 Completed 事件', csSession.includes('public event Action<RecorderResult>? Completed'), true)
check('引擎暴露 Failed 事件', csSession.includes('public event Action<RecorderResult>? Failed'), true)

// 5d. 多屏覆盖层 + 首按者赢（旧 RecorderExtension 的静态 ScreenIndex 语义）
check('覆盖层会话逐显示器铺开', csOverlaySession.includes('RecorderDevices.Displays()'), true)
check('覆盖层会话用 MonitorLayout 拿物理边界（不是 SystemParameters）', csOverlaySession.includes('MonitorLayout.GetAll()'), true)
check('覆盖层会话用 SystemParameters 只做退化兜底', csOverlaySession.includes('SystemParameters.PrimaryScreenWidth'), true)
check('首按者赢：OwnershipTaken 分发', csOverlaySession.includes('OnOwnershipTaken'), true)
check('窗口侧 BecomeOwner 存在', csOverlay.includes('BecomeOwner'), true)

// 5e. 取消必须删半成品文件（旧版 Cancel 的语义）
check('引擎 Cancel 尝试删半成品', csSession.includes('TryDeletePartialFile'), true)
check('会话层 Cancel 走 Finish（幂等，不重复广播）', csOverlaySession.includes('Finish(RecorderResult.CanceledResult'), true)

// 5f. 收尾还原宿主窗口（🔴 旧版把还原注释掉了，窗口一直最小化 —— 这是有意修掉的手感问题）
check('会话收尾还原宿主窗口', csOverlaySession.includes('_setHostWindowMinimized?.Invoke(false)'), true)
check('会话开始时最小化宿主窗口', csOverlaySession.includes('_setHostWindowMinimized(true)'), true)

// 5g. 覆盖层窗口关键属性（置顶 + 分层 + 无边框 + 不进任务栏）
const overlayXaml = readFileSync(join(root, 'Yuandl.DevTools/Views/RecorderOverlayWindow.xaml'), 'utf8')
for (const prop of ['AllowsTransparency="True"', 'Topmost="True"', 'WindowStyle="None"', 'ShowInTaskbar="False"']) {
  check(`覆盖层 XAML 含 ${prop}`, overlayXaml.includes(prop), true)
}
// 分层窗口空洞垫色（否则透明区点击穿透 → 悬停显隐类 UI 闪烁）
check('选区矩形垫 #01000000 保命中测试', overlayXaml.includes('#01000000'), true)

// 5h. 工具条贴边翻转（旧版固定"选区右下角"，贴底时按钮被推出可视区）
check('工具条摆位含贴底翻转', csOverlay.includes('Root.Height - tb.Height'), true)

// 6. 依赖证据：ScreenRecorderLib.dll 在位且与旧工程字节一致
const dllPath = join(root, 'lib/ScreenRecorderLib.dll')
check('lib/ScreenRecorderLib.dll 存在', existsSync(dllPath), true)
if (existsSync(dllPath)) {
  const stat = statSync(dllPath)
  check('ScreenRecorderLib.dll 字节数 = 994816', stat.size, 994816)
  const hash = createHash('sha256').update(readFileSync(dllPath)).digest('hex')
  check(
    'ScreenRecorderLib.dll sha256 与旧工程一致',
    hash,
    '2c4ef5e0e2ab9de400ca844e07c474a7e9394a3921942474429df3d546e22227',
  )
}

// 7. 依赖声明：csproj 必须显式引这个 DLL 并锁 x64（旧库是 x64 托管程序集）
const csproj = readFileSync(join(root, 'Yuandl.DevTools/Yuandl.DevTools.csproj'), 'utf8')
check('csproj 引用 ScreenRecorderLib', csproj.includes('ScreenRecorderLib'), true)
check('csproj 锁 PlatformTarget=x64', csproj.includes('<PlatformTarget>x64</PlatformTarget>'), true)

// 8. 页面与桥接的字段名对齐（前端 defaults 的键 ↔ 宿主匿名对象的键）
const view = readFileSync(join(root, 'Yuandl.Web/src/views/RecorderView.vue'), 'utf8')
for (const field of ['saveFilePath', 'framerate', 'bitrate', 'isAudioEnabled', 'isMouseClicksDetected', 'isCaptureCam', 'inputVolume']) {
  check(`宿主 defaults 有 ${field}`, new RegExp(`\\b${field}\\s*=`).test(csBridge), true)
  check(`前端表单有 ${field}`, view.includes(field), true)
}

// 9. 页面渲染锚点（静态：模板里必须真的有这些控件文案）
const viewTemplate = view.slice(view.indexOf('<template>'))
for (const anchor of ['开始录制', '保存文件', '视频帧率', '音频输入设备', '检测鼠标点击']) {
  check(`页面模板含「${anchor}」`, viewTemplate.includes(anchor), true)
}

// 10. 页面只做配置 + 发起 + 收结果（选区不归 Vue）
check('页面不自己画选区（无 canvas 覆盖层）', /<canvas/.test(viewTemplate), false)
check('页面订阅 recorder.state', view.includes('HostMessageNames.RecorderState'), true)
check('页面订阅 recorder.done', view.includes('HostMessageNames.RecorderDone'), true)

/* ======================================================================
 * 二、端到端（只读探测；宿主未启动则明确跳过）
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

    /* ---- 空闲态：State 必须给出设备清单与默认值 ---- */
    const state = await callNative('RecorderState')
    check('RecorderState ok', state.ok, true)
    check('RecorderState 返回 defaults', typeof state.data.defaults === 'object' && state.data.defaults !== null, true)
    check('RecorderState defaults 有 saveFilePath', typeof state.data.defaults.saveFilePath === 'string', true)
    check('RecorderState defaults 帧率默认 60', state.data.defaults.framerate, 60)
    check('RecorderState defaults 比特率默认 5000', state.data.defaults.bitrate, 5000)
    check('RecorderState 返回 displays 数组', Array.isArray(state.data.displays), true)
    check('RecorderState 至少认出 1 台显示器', state.data.displays.length >= 1, true)
    check('RecorderState 返回 audioInputDevices 数组', Array.isArray(state.data.audioInputDevices), true)
    check('RecorderState 返回 cameras 数组', Array.isArray(state.data.cameras), true)
    check('RecorderState 空闲态 active=false', state.data.active, false)
    check('RecorderState 空闲态 phase=idle', state.data.phase, 'idle')

    /* ---- StatePull 空闲态：不报错、回空快照 ---- */
    const pull = await callNative('RecorderStatePull')
    check('RecorderStatePull ok（无会话也成功）', pull.ok, true)
    check('RecorderStatePull 空闲态 active=false', pull.data.active, false)
    check('RecorderStatePull 空闲态 phase=idle', pull.data.phase, 'idle')
    check('RecorderStatePull 空闲态 displayIndex=-1', pull.data.displayIndex, -1)

    /* ---- Control / Cancel 无会话时必须明确拒绝（而不是静默成功） ---- */
    const ctl = await callNative('RecorderControl', 'pause')
    check('RecorderControl 无会话 ok=false', ctl.ok, false)
    check('RecorderControl 无会话错误码 NoSession', ctl.code, 'NoSession')

    const canc = await callNative('RecorderCancel')
    check('RecorderCancel 无会话 ok=false', canc.ok, false)
    check('RecorderCancel 无会话错误码 NoSession', canc.code, 'NoSession')

    /* ---- 参数校验：故意给非法参数，宿主必须在**起会话之前**拒绝 ---- */
    const noPath = await callNative('RecorderStart', JSON.stringify({ saveFilePath: '', framerate: 60, bitrate: 5000 }))
    check('RecorderStart 空路径 ok=false', noPath.ok, false)
    check('RecorderStart 空路径错误码 NoSavePath', noPath.code, 'NoSavePath')

    const badFps = await callNative('RecorderStart', JSON.stringify({ saveFilePath: 'C:\\nonexistent\\x.mp4', framerate: 999, bitrate: 5000 }))
    check('RecorderStart 越界帧率 ok=false', badFps.ok, false)
    check('RecorderStart 越界帧率错误码 InvalidFramerate', badFps.code, 'InvalidFramerate')

    const badBit = await callNative('RecorderStart', JSON.stringify({ saveFilePath: 'C:\\nonexistent\\x.mp4', framerate: 60, bitrate: 1 }))
    check('RecorderStart 越界比特率 ok=false', badBit.ok, false)
    check('RecorderStart 越界比特率错误码 InvalidBitrate', badBit.code, 'InvalidBitrate')

    const badJson = await callNative('RecorderStart', '{ this is not json')
    check('RecorderStart 坏 JSON ok=false', badJson.ok, false)
    check('RecorderStart 坏 JSON 错误码 InvalidOptions', badJson.code, 'InvalidOptions')

    // 🔴 校验失败后不得留下半开会话（这正是"故意给非法参数"能安全跑的原因）
    const afterBad = await callNative('RecorderStatePull')
    check('非法参数后仍无活跃会话', afterBad.data.active, false)

    /* ---- 页面渲染：直接跳路由，断言真实挂载 ---- */
    await ev("location.hash = '#/mediaing/recorder'")
    await new Promise((r) => setTimeout(r, 1400))
    const pageText = await ev('document.body.innerText')
    for (const anchor of ['录屏设置', '开始录制', '保存文件', '视频帧率', '音频输入设备']) {
      check(`录屏页面渲染含「${anchor}」`, String(pageText).includes(anchor), true)
    }
    // 默认保存路径应已被宿主下发（%TEMP%\ScreenRecorder\...mp4）
    check('录屏页面显示默认保存文件名（.mp4）', /\.mp4/.test(String(pageText)), true)

    ws.close()
  }
} else {
  console.log(`\n⚠️  端口 ${port} 上没有 CDP 端点 —— 跳过端到端（静态一致性已全部跑过）。`)
}

/* ====================================================================== */

console.log(`\n✅ 通过 ${passed} 项` + (failures.length === 0 ? '' : `，❌ 失败 ${failures.length} 项：\n\n${failures.join('\n---\n')}`))
process.exit(failures.length === 0 ? 0 : 1)
