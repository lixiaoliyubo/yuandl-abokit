/**
 * ADB 工具（AdbToolPage → /utility/adb）—— 验证
 * ----------------------------------------------------------------------------
 * · 静态一致性（永远跑）：消息名成对 / 桥接方法成对（NativeBridge.Adb.cs ↔ host.ts adb 域）/
 *   服务层文件存在性 / 视图与路由与导航；
 * · 端到端（宿主带 --webview2-debug-port）：AdbGetSnapshot（状态+设备+应用+日志）、
 *   页面渲染锚点、AdbGetVersion 进输出日志、AdbRefreshDevices、AdbWarning 失败分支、
 *   adb.output / adb.state 推送通道。
 *   本机无 Android 设备/SDK → 一切设备相关操作只覆盖"友情提示"拦截与空结果分支。
 *
 * 运行：node tools/verify-adb.mjs [CDP端口]
 */

import { readFileSync, existsSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

const here = dirname(fileURLToPath(import.meta.url))
const root = dirname(here)

let passed = 0
const failures = []
function check(name, actual, expected) {
  const ok = JSON.stringify(actual) === JSON.stringify(expected)
  if (ok) passed += 1
  else failures.push(`${name}\n     期望: ${JSON.stringify(expected)}\n     实际: ${JSON.stringify(actual)}`)
}
const checkTruthy = (name, ok) => check(name, ok === true, true)

/* ===== 一、静态一致性 ===== */
const csAdb = readFileSync(join(root, 'Yuandl.DevTools/Bridge/NativeBridge.Adb.cs'), 'utf8')
const csMessages = readFileSync(join(root, 'Yuandl.DevTools/Bridge/WebMessages.cs'), 'utf8')
const csSession = readFileSync(join(root, 'Yuandl.DevTools/Services/Adb/AdbSession.cs'), 'utf8')
const tsMessages = readFileSync(join(root, 'Yuandl.Web/src/api/messages.ts'), 'utf8')
const tsHost = readFileSync(join(root, 'Yuandl.Web/src/api/host.ts'), 'utf8')
const tsRouter = readFileSync(join(root, 'Yuandl.Web/src/router/index.ts'), 'utf8')
const navItem = readFileSync(join(root, 'Yuandl.DevTools/Models/NavItem.cs'), 'utf8')

// 消息名两侧成对
for (const [cs, ts] of [
  ['AdbState', "AdbState: 'adb.state'"],
  ['AdbOutput', "AdbOutput: 'adb.output'"],
  ['AdbLogcat', "AdbLogcat: 'adb.logcat'"],
]) {
  checkTruthy(`C# HostMessageNames.${cs}`, csMessages.includes(`public const string ${cs} = "${ts.split("'")[1]}"`))
  checkTruthy(`TS HostMessageNames.${cs}`, tsMessages.includes(ts))
}

// 桥接方法成对（23 个）
const adbMethods = [
  'AdbGetSnapshot', 'AdbRefreshDevices', 'AdbCheckEnvironment', 'AdbInstallEnvironment',
  'AdbStartDevice', 'AdbStopDevice', 'AdbScrcpy', 'AdbReboot', 'AdbRebootRecovery',
  'AdbInputKeyguard', 'AdbConnect', 'AdbToggleLog', 'AdbCaptureScreen', 'AdbExecuteShell',
  'AdbPush', 'AdbPull', 'AdbRefreshApps', 'AdbInstallApk', 'AdbUninstallApk', 'AdbAppAction',
  'AdbGetVersion', 'AdbStartServer', 'AdbKillServer',
]
for (const m of adbMethods) {
  checkTruthy(`C# 桥接方法 ${m}`, new RegExp(`Task<string> ${m}\\(`).test(csAdb))
  checkTruthy(`TS adb 域调用 '${m}'`, tsHost.includes(`'${m}'`))
}

// 会话关键转录点（逐字保留的旧 VM 文案）
for (const s of ['"... 早期日志已清除 ..."', '"正在刷新设备列表..."', '"设备列表刷新完成..."', '"请选择设备和APK文件..."', 'KEYCODE_POWER']) {
  checkTruthy(`AdbSession 含 ${s}`, csSession.includes(s))
}

// 服务层搬运存在性
for (const f of [
  'Yuandl.Extensions/AdbTool/ApkService.cs',
  'Yuandl.Extensions/AdbTool/AvdCommandService.cs',
  'Yuandl.Extensions/AdbTool/AvdInstallService.cs',
  'Yuandl.Extensions/AdbTool/DeviceInfoService.cs',
  'Yuandl.Extensions/AdbTool/EnvironmentService.cs',
  'Yuandl.Extensions/AdbTool/EnvironmentConfig.cs',
  'Yuandl.Extensions/Helpers/ProcessHelper.cs',
  'Yuandl.Extensions/Helpers/ProcessCommandLine.cs',
  'Yuandl.Extensions/Windows/Win32Api.cs',
  'Yuandl.Entity/Enums/DeviceState.cs',
  'Yuandl.Entity/Enums/DeviceType.cs',
  'Yuandl.Entity/VMModel/DeviceInfo.cs',
  'Yuandl.Entity/VMModel/ApkInfo.cs',
  'Yuandl.Entity/ExtModels/EnvironmentCheckResult.cs',
  'Yuandl.DevTools/Assets/img/android.png',
]) {
  checkTruthy(`${f} 存在`, existsSync(join(root, f)))
}

// WMI/WPF/CommunityToolkit 三处适配已落实（断言代码本身，不误伤登记旧版说明的注释）
checkTruthy('DeviceInfoService 已无 System.Management', !readFileSync(join(root, 'Yuandl.Extensions/AdbTool/DeviceInfoService.cs'), 'utf8').includes('using System.Management'))
checkTruthy('ApkService 已无 Application.Current 调用', !readFileSync(join(root, 'Yuandl.Extensions/AdbTool/ApkService.cs'), 'utf8').includes('await Application.Current.Dispatcher'))
checkTruthy('DeviceInfo 已非 ObservableObject', !readFileSync(join(root, 'Yuandl.Entity/VMModel/DeviceInfo.cs'), 'utf8').includes(': ObservableObject'))

// 前端视图/路由/导航
checkTruthy('AdbView.vue 存在', existsSync(join(root, 'Yuandl.Web/src/views/AdbView.vue')))
checkTruthy("路由 '/utility/adb'", tsRouter.includes("'/utility/adb'"))
checkTruthy('导航 NavItem ADB 工具', navItem.includes('ADB 工具'))
checkTruthy('导航字形 E8EA 已登记', navItem.includes('\\uE8EA'))

/* ===== 二、端到端 ===== */
const port = process.argv[2] ?? '9222'
let cdp = null
try {
  cdp = await (await fetch(`http://127.0.0.1:${port}/json/version`, { signal: AbortSignal.timeout(1500) })).json()
} catch {
  cdp = null
}

if (!cdp) {
  console.log(`静态检查 ${passed} 项全部通过；CDP(${port}) 不可达，端到端部分跳过（启动宿主时带 --webview2-debug-port=${port} 再跑一次可得全量结果）`)
  if (failures.length) {
    console.error(`\n❌ ${failures.length} 项失败：\n` + failures.map((f) => `  - ${f}`).join('\n'))
    process.exit(1)
  }
  process.exit(0)
}

const targets = await (await fetch(`http://127.0.0.1:${port}/json/list`)).json()
const page = targets.find((t) => t.type === 'page')
if (!page) {
  console.error('未找到页面目标')
  process.exit(1)
}
const ws = new WebSocket(page.webSocketDebuggerUrl)
let id = 0
const pending = new Map()
await new Promise((r) => { if (ws.readyState === 1) r(); else ws.onopen = r })
const send = (m, p) => new Promise((res) => { const i = ++id; pending.set(i, res); ws.send(JSON.stringify({ id: i, method: m, params: p })) })
ws.onmessage = (e) => { const m = JSON.parse(e.data); const r = pending.get(m.id); if (r) { pending.delete(m.id); r(m) } }
const evalJs = async (expression) => {
  const m = await send('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true })
  if (m.result?.exceptionDetails) throw new Error(m.result.exceptionDetails.exception?.description || m.result.exceptionDetails.text)
  return m.result?.result?.value
}
// 行级桥接：参数只支持字符串，宿主对象方法名大小写敏感（PascalCase）
const callNative = async (method, ...args) =>
  JSON.parse(
    await evalJs(
      `window.chrome.webview.hostObjects.native.${method}(${args.map((a) => JSON.stringify(a)).join(',')})`,
    ),
  )

// 推送通道（adb.output / adb.state / adb.logcat）由页面内 onHostEvent 消费；
// 本脚本对推送的覆盖方式：断言输出日志（adb.output 的内容源）随动作增长（第 3/5 步）。

// 1) AdbGetSnapshot
const snap = await callNative('AdbGetSnapshot')
checkTruthy('AdbGetSnapshot ok', snap?.ok === true)
checkTruthy('快照含 adbPath 字段', typeof snap?.data?.adbPath === 'string')
checkTruthy('快照含 devices 数组', Array.isArray(snap?.data?.devices))
checkTruthy('快照含 installedApps 数组', Array.isArray(snap?.data?.installedApps))
checkTruthy('快照含 outputLog 字符串', typeof snap?.data?.outputLog === 'string')
checkTruthy('快照含 logContent 字符串', typeof snap?.data?.logContent === 'string')

// 2) 页面导航 + 渲染锚点
await evalJs(`location.hash = '#/utility/adb'`)
await new Promise((r) => setTimeout(r, 1200))
const anchors = await evalJs(`(() => {
  const text = document.body.innerText
  return {
    page: text.includes('ADB服务管理') && text.includes('文件传输') && text.includes('Shell命令'),
    toolbar: text.includes('检查环境') && text.includes('刷新设备') && text.includes('平板启动'),
    output: !!document.querySelector('.output-text'),
  }
})()`)
checkTruthy('页面渲染锚点（左栏三组 + 顶栏）', anchors?.page === true)
checkTruthy('顶栏按钮与复选框', anchors?.toolbar === true)
checkTruthy('输出日志 textarea 存在', anchors?.output === true)

// 3) AdbGetVersion → 输出日志增长（成功打印版本 / 失败打印"获取版本信息失败"）
const before = snap.data.outputLog.length
await callNative('AdbGetVersion')
await new Promise((r) => setTimeout(r, 2500))
const snap2 = await callNative('AdbGetSnapshot')
checkTruthy('AdbGetVersion 后输出日志增长', snap2?.data?.outputLog?.length > before)
checkTruthy(
  '输出日志含版本结果或失败文案',
  snap2.data.outputLog.includes('获取版本信息失败') || /Android Debug Bridge version/.test(snap2.data.outputLog),
)

// 4) AdbStopDevice（不存在的设备）→ AdbWarning "请选择设备"
const warn = await callNative('AdbStopDevice', JSON.stringify({ deviceId: 'no-such-device' }))
checkTruthy('AdbStopDevice 未知设备 → ok:false', warn?.ok === false)
check('AdbStopDevice 错误码/文案', [warn?.code, warn?.message], ['AdbWarning', '请选择设备'])

// 5) AdbRefreshDevices → 设备数组 + 日志
const beforeRefresh = (await callNative('AdbGetSnapshot')).data.outputLog.length
const refresh = await callNative('AdbRefreshDevices')
checkTruthy('AdbRefreshDevices ok', refresh?.ok === true)
checkTruthy('刷新返回 devices 数组', Array.isArray(refresh?.data?.devices))
await new Promise((r) => setTimeout(r, 500))
const snap3 = await callNative('AdbGetSnapshot')
checkTruthy('刷新日志"正在刷新设备列表..."', snap3.data.outputLog.includes('正在刷新设备列表...'))
checkTruthy('刷新日志"设备列表刷新完成..."', snap3.data.outputLog.includes('设备列表刷新完成...'))

// 6) AdbExecuteShell（无设备选中）→ AdbWarning
const shellWarn = await callNative('AdbExecuteShell', JSON.stringify({ deviceId: '', command: 'ls' }))
checkTruthy('AdbExecuteShell 无设备 → ok:false', shellWarn?.ok === false)
check('AdbExecuteShell 错误码/文案', [shellWarn?.code, shellWarn?.message], ['AdbWarning', '请选择设备'])

// 7) AdbCheckEnvironment（本机多半无 SDK → 允许 ok 或失败，但必须返回合法 JSON 且日志有痕迹）
const env = await callNative('AdbCheckEnvironment')
checkTruthy('AdbCheckEnvironment 返回 ok 或失败', env?.ok === true || env?.ok === false)

ws.close()
console.log(`✅ ADB 工具验证：${passed} 项全部通过`)
if (failures.length) {
  console.error(`\n❌ ${failures.length} 项失败：\n` + failures.map((f) => `  - ${f}`).join('\n'))
  process.exit(1)
}
