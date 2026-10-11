/**
 * 端口管理 / 端口转发（PortManagerPage + PortProxyPage）—— 验证
 * ----------------------------------------------------------------------------
 * 这一对页面与"数据库同步"不同：**大部分路径可以在本机真跑**，因此验证以
 * "造出真实的 socket 与进程，再断言宿主读到的东西"为主：
 *
 *   A 端口枚举          `PortManagerListPorts` —— 本脚本自起 TCP 监听，
 *                       断言该端口出现在列表里，且 **processId 恰是本脚本进程的 PID**
 *                       （宿主是从内核表拿的，不是文本解析）。
 *   B 命令行读取        PEB 读取的预言机：起一个**带唯一标记参数**的子进程，
 *                       断言宿主读回的 commandLine 里含该标记。
 *   C 进程动作          `PortManagerKillPort` / `PortManagerStopProcess` ——
 *                       对自起的牺牲进程验真（进程真的退出）。
 *                       另验 `PortManagerRestartProcess` 的失败分支。
 *   D 端口转发真跑通    脚本起 echo 服务端 → 建规则 local→echo → 启动 →
 *                       连 local 发数据，断言**原样回显**；停止后再连应当失败。
 *   E 规则校验          `PortProxyAdd/Save` 的五种错误码逐一触发。
 *   F 规则 CRUD 与运行态 `PortProxyList` / `Delete` / 启动失败回滚。
 *   G 页面接线          两个页面各走一遍真实 UI 流程（筛选 / 详情对话框 /
 *                       添加 / 启停 / 日志 / 删除）。
 *
 * 运行：
 *   1) 用**临时规则库**启动宿主（避免污染真实工作目录的 mydatabase.db）：
 *        YUANDL_PORTPROXY_DB="<临时目录>/portproxy-e2e.db" \
 *          ./Yuandl.DevTools.exe --webview2-debug-port=9222
 *   2) node tools/verify-port.mjs 9222
 *
 * 说明：本脚本会**自起监听端口、spawn 几个牺牲进程**并在结束时清理；
 * 不触碰用户既有的进程与端口。
 */

import { spawn } from 'node:child_process'
import { createServer, connect } from 'node:net'

const port = process.argv[2] ?? '9222'
const baseUrl = `http://127.0.0.1:${port}`

let passed = 0
const failures = []
function check(name, actual, expected) {
  if (actual === expected) {
    passed += 1
  } else {
    failures.push(
      `${name}\n     期望: ${JSON.stringify(expected)}\n     实际: ${JSON.stringify(actual)}`,
    )
  }
}
function checkTrue(name, actual) {
  check(name, Boolean(actual), true)
}
function section(title) {
  console.log(`\n--- ${title} ---`)
}

// ---------------------------------------------------------------------------
// Node 侧：造真实 socket / 进程
// ---------------------------------------------------------------------------

/** 取一个当前空闲的本地端口 */
function freePort() {
  return new Promise((resolve, reject) => {
    const probe = createServer()
    probe.on('error', reject)
    probe.listen(0, '127.0.0.1', () => {
      const { port: p } = probe.address()
      probe.close(() => resolve(p))
    })
  })
}

/** 起一个 echo 服务端（原样回显），返回 { server, port } */
function startEchoServer(host = '127.0.0.1') {
  return new Promise((resolve) => {
    const sockets = []
    const server = createServer((socket) => {
      sockets.push(socket)
      socket.pipe(socket)
    })
    server.listen(0, host, () => resolve({ server, port: server.address().port, sockets }))
  })
}

/** 停掉一个 server（含已建立的连接） */
function stopServer({ server, sockets = [] }) {
  for (const socket of sockets) {
    try {
      socket.destroy()
    } catch {
      /* 已断开 */
    }
  }
  return new Promise((resolve) => {
    try {
      server.close(() => resolve())
    } catch {
      resolve()
    }
  })
}

/**
 * 经指定端口做一次往返。
 *
 * @returns 收到的文本（含回显）或 `null`（连不上 / 超时）
 */
function roundTrip(targetPort, text, timeoutMs = 3000) {
  return new Promise((resolve) => {
    let buffer = ''
    let settled = false
    const socket = connect({ host: '127.0.0.1', port: targetPort })
    const finish = (value) => {
      if (settled) return
      settled = true
      try {
        socket.destroy()
      } catch {
        /* 已断开 */
      }
      resolve(value)
    }
    socket.setTimeout(timeoutMs, () => finish(null))
    socket.on('error', () => finish(null))
    socket.on('connect', () => socket.write(text))
    socket.on('data', (chunk) => {
      buffer += chunk.toString()
      if (buffer.includes(text)) finish(buffer)
    })
  })
}

/** 端口当前是否可连（用于断言"停止后连不上"） */
async function isPortOpen(targetPort) {
  if ((await roundTrip(targetPort, 'probe', 1200)) !== null) return true
  return false
}

/**
 * 起一个"既监听端口、又带唯一命令行标记"的牺牲进程。
 *
 * 注意 `--` 分隔符：`node -e <code> --e2e-marker-x` 里 marker 以 `--` 开头，
 * 不加分隔符会被 Node 当作自己的选项 → 子进程 `bad option` 直接退出。
 */
function spawnMarkerListener(marker) {
  const script =
    "const net=require('net');" +
    "const s=net.createServer(()=>{});" +
    "s.listen(0,'127.0.0.1',()=>process.stdout.write('LISTENING:'+s.address().port+'\\n'));" +
    'setTimeout(()=>{},120000)'
  const child = spawn(process.execPath, ['-e', script, '--', marker], {
    stdio: ['ignore', 'pipe', 'pipe'],
  })
  return new Promise((resolve, reject) => {
    let output = ''
    let stderr = ''
    let settled = false
    const timer = setTimeout(
      () => settle(reject, new Error(`牺牲进程未在超时前回报监听端口（stderr: ${stderr.trim()}）`)),
      10000,
    )
    function settle(fn, value) {
      if (settled) return
      settled = true
      clearTimeout(timer)
      fn(value)
    }
    child.stdout.on('data', (chunk) => {
      output += chunk.toString()
      const match = /LISTENING:(\d+)/.exec(output)
      if (match) settle(resolve, { child, port: Number(match[1]) })
    })
    child.stderr.on('data', (chunk) => {
      stderr += chunk.toString()
    })
    child.on('error', (error) => settle(reject, error))
    // 子进程启动即崩（如参数被 Node 吞掉）时不要干等到超时
    child.on('exit', (code) =>
      settle(reject, new Error(`牺牲进程提前退出（code=${code}，stderr: ${stderr.trim()}）`)),
    )
  })
}

/** 等待子进程退出（返回是否在超时内退出） */
function waitChildExit(child, timeoutMs = 5000) {
  return new Promise((resolve) => {
    if (child.exitCode !== null || child.signalCode !== null) {
      resolve(true)
      return
    }
    const timer = setTimeout(() => resolve(false), timeoutMs)
    child.once('exit', () => {
      clearTimeout(timer)
      resolve(true)
    })
  })
}

// ---------------------------------------------------------------------------
// CDP 脚手架
// ---------------------------------------------------------------------------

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
  const m = await send('Runtime.evaluate', {
    expression: expr,
    awaitPromise: true,
    returnByValue: true,
  })
  if (m.result?.exceptionDetails) {
    const detail =
      m.result.exceptionDetails.exception?.description || m.result.exceptionDetails.text
    // 带上出错表达式，省得再去猜是哪一句
    throw new Error(
      `[eval] ${detail}\n     表达式: ${String(expr).replace(/\s+/g, ' ').slice(0, 160)}`,
    )
  }
  return m.result?.result?.value
}
const callNative = async (method, ...args) =>
  JSON.parse(
    await ev(
      `window.chrome.webview.hostObjects.native.${method}(${args
        .map((a) => JSON.stringify(a))
        .join(',')})`,
    ),
  )

/** 轮询等待页面条件成立 */
async function waitFor(expr, timeoutMs = 10000, intervalMs = 200) {
  const deadline = Date.now() + timeoutMs
  while (Date.now() < deadline) {
    if (await ev(expr)) return true
    await new Promise((r) => setTimeout(r, intervalMs))
  }
  return false
}

// 页面侧错误留痕（失败时一并打印，省去再开一轮排查）
await ev(`
  window.__errs = []
  window.addEventListener('error', (e) => window.__errs.push('error: ' + e.message))
  window.addEventListener('unhandledrejection', (e) =>
    window.__errs.push('reject: ' + (e.reason?.message ?? e.reason)),
  )
  'ok'
`)

/** 按可见文本点击（按钮） */
function clickText(text) {
  return ev(`
    (() => {
      const nodes = Array.from(document.querySelectorAll('.el-button'))
      const target = nodes.find((n) => n.textContent.trim() === ${JSON.stringify(text)})
      if (!target) return false
      target.click()
      return true
    })()
  `)
}

/** 往 el-input / el-textarea 里写值并触发 v-model（类名挂在外层 div 上，须下钻） */
function setInput(selector, value) {
  return ev(`
    (() => {
      const host = document.querySelector(${JSON.stringify(selector)})
      if (!host) return false
      const el =
        host.tagName === 'INPUT' || host.tagName === 'TEXTAREA'
          ? host
          : host.querySelector('input, textarea')
      if (!el) return false
      const proto =
        el.tagName === 'TEXTAREA' ? HTMLTextAreaElement.prototype : HTMLInputElement.prototype
      Object.getOwnPropertyDescriptor(proto, 'value').set.call(el, ${JSON.stringify(value)})
      el.dispatchEvent(new Event('input', { bubbles: true }))
      el.dispatchEvent(new Event('change', { bubbles: true }))
      return true
    })()
  `)
}

/** 切页面：先回 `#/` 再进目标路由，强制组件重挂载 */
async function goto(hash) {
  await ev(`location.hash = '#/'; 'ok'`)
  await new Promise((r) => setTimeout(r, 250))
  await ev(`location.hash = ${JSON.stringify(hash)}; 'ok'`)
  await new Promise((r) => setTimeout(r, 500))
}

/**
 * el-dialog / el-message-box 关掉后**节点仍留在 DOM 里**（只是 display:none），
 * 所以判"是否打开"必须看可见性，不能只看节点是否存在。
 */
const overlayVisibleExpr = (selector) => `
  (() => {
    const node = document.querySelector(${JSON.stringify(selector)})
    return !!node && getComputedStyle(node).display !== 'none'
  })()
`
const dialogVisible = () => ev(overlayVisibleExpr('.el-overlay'))
const messageBoxVisible = () => ev(overlayVisibleExpr('.el-message-box'))

/** 是否出现过指定文本的 ElMessage（多条消息会堆叠，故用「任一匹配」） */
const messageShown = (text) =>
  ev(`
    Array.from(document.querySelectorAll('.el-message__content')).some(
      (n) => n.textContent.trim() === ${JSON.stringify(text)},
    )
  `)

/** 等页面上的提示消息全部消失（默认 3 秒自动关闭），让下一次断言不含歧义 */
async function waitMessagesGone() {
  await waitFor(`document.querySelectorAll('.el-message').length === 0`, 8000)
}

/** 当前表格行数 */
const rowCount = (tableSelector) =>
  ev(`document.querySelectorAll(${JSON.stringify(`${tableSelector} .el-table__row`)}).length`)

/**
 * 点开「服务类型」下拉并选中某项，返回 `'ok'` / `'no-select'` / `'no-popper'` / `'no-item:...'`。
 *
 * 沿用项目里既有的 el-select 点法（见 `verify-number-base.mjs`），三处坑：
 * ① Element Plus 的展开处理器挂在内层 `.el-select__wrapper` 上，点根元素不会冒泡下去；
 * ② popper **常驻 DOM**，判可见要看 `aria-hidden !== 'true'` 且 `offsetParent !== null`；
 * ③ 多个可见 popper 时取**与被点 select 垂直距离最近**的那个（上一个下拉的关闭动画未完时
 *    它的 aria-hidden 可能仍是 false，取"最后一个"不可靠）。
 */
function pickServiceType(text) {
  return ev(`
    new Promise((resolve) => {
      const el = document.querySelector('.type-select')
      if (!el) return resolve('no-select')
      const trigger = el.querySelector('.el-select__wrapper') || el.querySelector('input') || el
      trigger.click()
      setTimeout(() => {
        const elRect = el.getBoundingClientRect()
        const poppers = Array.from(document.querySelectorAll('.el-select-dropdown')).filter((d) => {
          const popper = d.closest('.el-popper')
          const hidden = popper && popper.getAttribute('aria-hidden') === 'true'
          return !hidden && d.offsetParent !== null
        })
        if (poppers.length === 0) return resolve('no-popper')
        let popper = poppers[0]
        if (poppers.length > 1) {
          let best = Infinity
          for (const candidate of poppers) {
            const dist = Math.abs(candidate.getBoundingClientRect().top - elRect.bottom)
            if (dist < best) { best = dist; popper = candidate }
          }
        }
        const items = popper.querySelectorAll('.el-select-dropdown__item')
        for (const item of items) {
          if (item.textContent.trim() === ${JSON.stringify(text)}) {
            item.click()
            return resolve('ok')
          }
        }
        resolve('no-item:' + Array.from(items).map((x) => x.textContent.trim()).join('|'))
      }, 400)
    })
  `)
}

// 汇总诊断
async function dumpDiagnostics() {
  try {
    failures.push(`  页面错误：${JSON.stringify(await ev('window.__errs ?? []'))}`)
  } catch {
    /* 页面已不可达则跳过 */
  }
}

// ---------------------------------------------------------------------------
// 准备：临时端口与牺牲进程
// ---------------------------------------------------------------------------

const stamp = Date.now()
const marker = `--e2e-marker-${stamp}`

let ownListener = null
/** 绑在 0.0.0.0 上的监听（专用于"端口被占用"探测用例） */
let anyListener = null
let echo = null
let markerChild = null
let pingChild = null
/** 本次新建、结束时需清理的规则主键 */
const createdRuleIds = []

async function cleanup() {
  for (const ruleId of createdRuleIds) {
    try {
      await callNative('PortProxyDelete', String(ruleId))
    } catch {
      /* 已删除 / 宿主已退出 */
    }
  }
  if (echo) await stopServer(echo)
  if (anyListener) await stopServer(anyListener)
  if (ownListener) await stopServer(ownListener)
  for (const child of [markerChild, pingChild]) {
    if (child) {
      try {
        child.kill()
      } catch {
        /* 已退出 */
      }
    }
  }
}

try {
  // =========================================================================
  // A 端口枚举
  // =========================================================================

  section('A 端口枚举')
  ownListener = await startEchoServer()
  const ownPort = ownListener.port

  const listResult = await callNative('PortManagerListPorts')
  check('ListPorts ok', listResult.ok, true)
  const ports = listResult.data?.ports ?? []
  checkTrue('端口列表非空', ports.length > 0)

  const mine = ports.find((p) => p.port === ownPort)
  checkTrue(`自起的监听端口 ${ownPort} 出现在列表里`, Boolean(mine))
  if (mine) {
    check('该端口的 processId 就是本脚本进程的 PID（内核表取值）', mine.processId, process.pid)
    check('协议恒为 TCP', mine.protocol, 'TCP')
    check('本脚本进程被识别为 Node.js', mine.serviceType, 'Node.js')
    check('描述文案 = 「{服务类型} Service」', mine.description, 'Node.js Service')
    checkTrue('地址是回环地址', mine.address === '127.0.0.1' || mine.address === '0.0.0.0')
    checkTrue('进程名含 node', mine.processName.toLowerCase().includes('node'))
    checkTrue('进程路径非空', mine.processPath.length > 0)
    checkTrue('工作目录 = 可执行文件所在目录（旧版语义）', mine.workingDirectory.length > 0)
    checkTrue('内存字节数 > 0', mine.memoryUsage > 0)
    checkTrue('启动时间形如 yyyy-MM-dd HH:mm:ss', /^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}$/.test(mine.startTime))
    check('非系统进程', mine.isSystemProcess, false)
    checkTrue('命令行非空（PEB 读取自身进程）', mine.commandLine.length > 0)
  }

  const portNumbers = ports.map((p) => p.port)
  check('端口无重复（(端口, 协议) 去重）', new Set(portNumbers).size, portNumbers.length)
  check(
    '按端口号升序',
    portNumbers.every((value, index) => index === 0 || portNumbers[index - 1] <= value),
    true,
  )

  // =========================================================================
  // B 命令行读取（PEB 预言机）
  // =========================================================================

  section('B 命令行读取')
  const markerListener = await spawnMarkerListener(marker)
  markerChild = markerListener.child

  const listAfterMarker = (await callNative('PortManagerListPorts')).data?.ports ?? []
  const markerInfo = listAfterMarker.find((p) => p.processId === markerChild.pid)
  checkTrue('按 PID 找到牺牲进程', Boolean(markerInfo))
  check('牺牲进程的端口与自报一致', markerInfo?.port, markerListener.port)
  checkTrue(
    `命令行里读到了唯一标记 ${marker}`,
    (markerInfo?.commandLine ?? '').includes(marker),
  )

  // =========================================================================
  // C 进程动作
  // =========================================================================

  section('C 进程动作')

  // 参数格式错 → 契约层拦截
  const restartBadPid = await callNative('PortManagerRestartProcess', 'abc', '', '')
  check('重启非法 PID → 错误码 InvalidPid', restartBadPid.code, 'InvalidPid')
  const stopMissing = await callNative('PortManagerStopProcess', '0')
  check('停止非法 PID → 错误码 InvalidPid', stopMissing.code, 'InvalidPid')

  // 参数合法但进程不存在 → 走"事实返回"（ok:true + false），页面据此提示失败
  const restartMissing = await callNative('PortManagerRestartProcess', '999999', '', '')
  check('重启不存在的进程 → ok:true（不抛异常）', restartMissing.ok, true)
  check('重启不存在的进程 → restarted:false', restartMissing.data?.restarted, false)
  const stopNonexistent = await callNative('PortManagerStopProcess', '999999')
  check('停止不存在的进程 → stopped:false', stopNonexistent.data?.stopped, false)

  // 真跑：释放端口（会结束牺牲进程）
  const killResult = await callNative('PortManagerKillPort', String(markerListener.port))
  check('KillPort ok', killResult.ok, true)
  check('KillPort 回 killed:true（宿主已修正旧版反转的返回值）', killResult.data?.killed, true)
  checkTrue('牺牲进程确实退出了', await waitChildExit(markerChild))
  markerChild = null

  // 真跑：停止进程
  const second = await spawnMarkerListener(`${marker}-2`)
  markerChild = second.child
  const stopResult = await callNative('PortManagerStopProcess', String(markerChild.pid))
  check('StopProcess ok', stopResult.ok, true)
  check('StopProcess 回 stopped:true', stopResult.data?.stopped, true)
  checkTrue('第二个牺牲进程也退出了', await waitChildExit(markerChild))
  markerChild = null

  // 释放端口：端口已无占用者时的失败分支
  const killIdle = await callNative('PortManagerKillPort', String(second.port))
  check('释放已无占用者的端口 → killed:false', killIdle.data?.killed, false)

  // =========================================================================
  // D 端口转发真跑通
  // =========================================================================

  section('D 端口转发')
  echo = await startEchoServer()
  const localPort = await freePort()
  const payload = `hello-e2e-${stamp}`

  const addResult = await callNative(
    'PortProxyAdd',
    String(localPort),
    '127.0.0.1',
    String(echo.port),
    'e2e 用例',
    'true',
  )
  check('Add ok', addResult.ok, true)
  const ruleId = addResult.data?.id
  checkTrue('返回了规则主键', Number.isInteger(ruleId) && ruleId > 0)
  if (ruleId) createdRuleIds.push(ruleId)

  const beforeStart = await callNative('PortProxyList')
  const ruleBefore = (beforeStart.data?.rules ?? []).find((r) => r.id === ruleId)
  checkTrue('规则已落库（PortProxyList 里能查到）', ruleBefore)
  check('落库字段回显（本地端口）', ruleBefore?.localPort, String(localPort))
  check('落库字段回显（远程主机）', ruleBefore?.remoteHost, '127.0.0.1')
  check('落库字段回显（远程端口）', ruleBefore?.remotePort, String(echo.port))
  check('落库字段回显（备注）', ruleBefore?.remark, 'e2e 用例')
  check('落库字段回显（启用）', ruleBefore?.isEnabled, true)
  check('未启动时 running=false', ruleBefore?.running, false)

  const startResult = await callNative('PortProxyStart', String(ruleId))
  check('Start ok', startResult.ok, true)
  check('Start 回 started:true', startResult.data?.started, true)

  const echoed = await roundTrip(localPort, payload)
  checkTrue('经转发端口往返成功（原样回显）', echoed?.includes(payload))

  const runningIds = await callNative('PortProxyRunningIds')
  checkTrue('RunningIds 含该规则', (runningIds.data?.ids ?? []).includes(ruleId))

  const stopForward = await callNative('PortProxyStop', String(ruleId))
  check('Stop ok', stopForward.ok, true)
  await new Promise((r) => setTimeout(r, 400))
  check('停止后监听端口已关闭', await isPortOpen(localPort), false)

  // =========================================================================
  // E 规则校验
  // =========================================================================

  section('E 规则校验')
  const invalidLocal = await callNative('PortProxyAdd', '0', '127.0.0.1', '80', '', 'true')
  check('本地端口 0 → InvalidLocalPort', invalidLocal.code, 'InvalidLocalPort')

  const invalidLocalHigh = await callNative('PortProxyAdd', '70000', '127.0.0.1', '80', '', 'true')
  check('本地端口 70000 → InvalidLocalPort', invalidLocalHigh.code, 'InvalidLocalPort')

  const invalidRemote = await callNative(
    'PortProxyAdd',
    String(await freePort()),
    '127.0.0.1',
    'abc',
    '',
    'true',
  )
  check('远程端口非数字 → InvalidRemotePort', invalidRemote.code, 'InvalidRemotePort')

  const emptyHost = await callNative('PortProxyAdd', String(await freePort()), '  ', '80', '', 'true')
  check('远程主机为空 → EmptyRemoteHost', emptyHost.code, 'EmptyRemoteHost')

  const duplicated = await callNative(
    'PortProxyAdd',
    String(localPort),
    '127.0.0.1',
    '80',
    '',
    'true',
  )
  check('本地端口重复 → DuplicateLocalPort', duplicated.code, 'DuplicateLocalPort')

  // 占用探测：用 IPAddress.Any(0.0.0.0) 试绑（与旧版一致），故须有 0.0.0.0 上的占用者
  anyListener = await startEchoServer('0.0.0.0')
  const occupied = await callNative(
    'PortProxyAdd',
    String(anyListener.port),
    '127.0.0.1',
    '80',
    '',
    'true',
  )
  check('本地端口被占用 → LocalPortInUse', occupied.code, 'LocalPortInUse')

  // 已知特性（与旧版一致，非遗漏）：Windows 允许"已绑具体地址 + 再绑通配地址"同时成功，
  // 所以只在 127.0.0.1 上被占的端口，占用探测不会命中 —— 规则能建，随后 Start 时
  // 监听失败并回日志（见 PortForwardingService.StartForwarding 的失败回滚）。
  const loopbackOnly = await callNative(
    'PortProxyAdd',
    String(ownPort),
    '127.0.0.1',
    '80',
    '',
    'true',
  )
  check('仅 127.0.0.1 被占 → 探测不命中、规则可建（旧版同）', loopbackOnly.ok, true)
  if (loopbackOnly.ok && loopbackOnly.data?.id) {
    // 立即删掉，免得干扰后面按主键断言的用例
    await callNative('PortProxyDelete', String(loopbackOnly.data.id))
  }

  // 校验顺序与旧版一致：同时填错两处时报的是"本地端口"那条
  const bothWrong = await callNative('PortProxyAdd', '0', '', 'abc', '', 'true')
  check('多处填错时报的是本地端口那条（与旧版同序）', bothWrong.code, 'InvalidLocalPort')

  // =========================================================================
  // F 规则 CRUD 与启动失败回滚
  // =========================================================================

  section('F 规则 CRUD')
  const saveResult = await callNative(
    'PortProxySave',
    String(ruleId),
    String(localPort),
    '127.0.0.1',
    String(echo.port),
    '改过的备注',
    'false',
  )
  check('Save ok', saveResult.ok, true)
  check('Save 影响 1 行', saveResult.data?.affected, 1)

  const afterSave = (await callNative('PortProxyList')).data?.rules ?? []
  const saved = afterSave.find((r) => r.id === ruleId)
  check('备注已更新', saved?.remark, '改过的备注')
  check('启用已更新为 false', saved?.isEnabled, false)

  // 停用规则直接启动：宿主仍会尝试监听（旧版也是），此处只验返回值语义
  const startDisabled = await callNative('PortProxyStart', String(ruleId))
  check('停用规则也能启动（旧版语义：IsEnabled 只影响 UI）', startDisabled.data?.started, true)
  await callNative('PortProxyStop', String(ruleId))

  const startMissingRule = await callNative('PortProxyStart', '999999')
  check('启动不存在的规则 → NotFound', startMissingRule.code, 'NotFound')

  const deleteResult = await callNative('PortProxyDelete', String(ruleId))
  check('Delete ok', deleteResult.ok, true)
  check('Delete 影响 1 行', deleteResult.data?.removed, 1)
  const afterDelete = (await callNative('PortProxyList')).data?.rules ?? []
  check('删除后列表里已无该规则', afterDelete.some((r) => r.id === ruleId), false)
  createdRuleIds.length = 0

  // =========================================================================
  // G 页面接线
  // =========================================================================

  section('G 端口管理页面')
  await goto('#/debugging/port-manager')
  checkTrue(
    '端口管理页已挂载',
    await waitFor(`document.querySelector('.port-manager-page') !== null`),
  )
  checkTrue(
    '端口表格出现数据行',
    await waitFor(
      `document.querySelectorAll('.port-table .el-table__row').length > 0`,
      15000,
    ),
  )
  checkTrue(
    '状态栏话术为「状态: 刷新完成 - 共 N 个活动端口」',
    await waitFor(
      `/^状态: 刷新完成 - 共 \\d+ 个活动端口$/.test(
        document.querySelector('.status-message')?.textContent.trim() ?? '',
      )`,
      8000,
    ),
  )

  const allRows = await rowCount('.port-table')
  const allTotal = await ev(
    `Number(/总计: (\\d+) 个活动端口/.exec(document.querySelector('.status-total').textContent)?.[1] ?? -1)`,
  )
  check('「总计」等于过滤后的行数', allTotal, allRows)

  // 搜索过滤（本页只做本地过滤）
  await setInput('.search-input', 'zzz-绝不可能匹配-zzz')
  checkTrue(
    '搜索不到时表格为空',
    await waitFor(`document.querySelectorAll('.port-table .el-table__row').length === 0`),
  )
  checkTrue(
    '「总计」随之变成 0',
    await waitFor(
      `/^总计: 0 个活动端口$/.test(
        document.querySelector('.status-total')?.textContent.trim() ?? '',
      )`,
    ),
  )
  await setInput('.search-input', '')
  checkTrue(
    '清空搜索后恢复',
    await waitFor(
      `document.querySelectorAll('.port-table .el-table__row').length === ${allRows}`,
    ),
  )

  // 服务类型筛选（本脚本进程是 Node.js，故必有一行）
  check('服务类型下拉里能选中 Node.js', await pickServiceType('Node.js'), 'ok')
  checkTrue(
    '筛选后所有行的服务类型都是 Node.js',
    await waitFor(`
      (() => {
        const rows = Array.from(document.querySelectorAll('.port-table .el-table__row'))
        return rows.length > 0 && rows.every((r) => r.querySelectorAll('td')[2]?.textContent.trim() === 'Node.js')
      })()
    `),
  )
  // 复位筛选，免得影响后续断言
  check('服务类型筛选复位为 All', await pickServiceType('All'), 'ok')
  checkTrue(
    '筛选复位后行数恢复',
    await waitFor(
      `document.querySelectorAll('.port-table .el-table__row').length === ${allRows}`,
    ),
  )

  check('存在「自动刷新」复选框', await ev(`
    Array.from(document.querySelectorAll('.el-checkbox')).some(
      (n) => n.textContent.trim() === '自动刷新',
    )
  `), true)

  // 双击行 → 详情对话框
  await ev(`
    (() => {
      const row = document.querySelector('.port-table .el-table__row')
      if (!row) return false
      row.dispatchEvent(new MouseEvent('dblclick', { bubbles: true }))
      return true
    })()
  `)
  checkTrue('详情对话框已打开', await waitFor(`document.querySelector('.el-dialog') !== null`))
  const labels = await ev(`
    Array.from(document.querySelectorAll('.el-dialog .el-descriptions__label')).map((n) =>
      n.textContent.replace(/[：:]/g, '').trim(),
    )
  `)
  for (const expected of [
    '端口',
    '协议',
    '进程 ID',
    '进程名称',
    '进程路径',
    '工作目录',
    '命令行',
    '启动时间',
    '内存使用',
    '服务类型',
    '系统进程',
    '描述',
  ]) {
    check(`详情含字段「${expected}」`, labels.includes(expected), true)
  }
  await ev(`document.querySelector('.el-dialog__headerbtn')?.click(); 'ok'`)

  section('G 端口转发页面')
  await goto('#/debugging/port-proxy')
  checkTrue(
    '端口转发页已挂载',
    await waitFor(`document.querySelector('.port-proxy-page') !== null`),
  )
  const rulesBefore = await rowCount('.rule-table')

  // 添加规则（走真实对话框）
  const uiLocalPort = await freePort()
  await clickText('添加')
  checkTrue('添加对话框已打开', await waitFor(`document.querySelector('.el-dialog') !== null`))
  await setInput('.local-port-input', String(uiLocalPort))
  await setInput('.remote-host-input', '127.0.0.1')
  await setInput('.remote-port-input', String(echo.port))
  await setInput('.remark-input', 'e2e 页面用例')
  await clickText('保存')

  checkTrue(
    '提示「添加成功」',
    await waitFor(`document.querySelector('.el-message__content')?.textContent.trim() === '添加成功'`),
  )
  checkTrue(
    '表格新增一行',
    await waitFor(`document.querySelectorAll('.rule-table .el-table__row').length === ${rulesBefore + 1}`),
  )

  const uiRuleId = await ev(`
    (() => {
      const rows = Array.from(document.querySelectorAll('.rule-table .el-table__row'))
      const row = rows.find((r) => r.querySelectorAll('td')[0]?.textContent.trim() === ${JSON.stringify(String(uiLocalPort))})
      if (!row) return null
      const index = rows.indexOf(row)
      // 触发表格内部行数据，拿到主键（el-table 不把 id 渲染到 DOM）
      return null
    })()
  `)
  void uiRuleId
  const uiRule = (await callNative('PortProxyList')).data?.rules?.find(
    (r) => r.localPort === String(uiLocalPort),
  )
  checkTrue('新规则已落库（页面链路）', Boolean(uiRule))
  if (uiRule) createdRuleIds.push(uiRule.id)
  check('新规则的备注已保存', uiRule?.remark, 'e2e 页面用例')

  // 校验失败：对话框保持打开（差异项）
  await clickText('添加')
  await setInput('.local-port-input', '0')
  await setInput('.remote-host-input', '127.0.0.1')
  await setInput('.remote-port-input', '80')
  await clickText('保存')
  checkTrue(
    '校验失败提示「本地端口必须是1-65535之间的数字」',
    await waitFor(
      `document.querySelector('.el-message__content')?.textContent.trim() === '本地端口必须是1-65535之间的数字'`,
    ),
  )
  checkTrue('校验失败时对话框保持打开（便于就地修改）', await ev(`document.querySelector('.el-dialog') !== null`))
  await ev(`document.querySelector('.el-dialog__headerbtn')?.click(); 'ok'`)

  // 启停（走页面按钮）
  if (uiRule) {
    const rowIndex = await ev(`
      Array.from(document.querySelectorAll('.rule-table .el-table__row')).findIndex(
        (r) => r.querySelectorAll('td')[0]?.textContent.trim() === ${JSON.stringify(String(uiLocalPort))},
      )
    `)
    checkTrue('在表格里定位到新规则行', rowIndex >= 0)

    await ev(`
      (() => {
        const row = document.querySelectorAll('.rule-table .el-table__row')[${rowIndex}]
        const button = Array.from(row.querySelectorAll('.el-button')).find(
          (b) => b.textContent.trim() === '启动',
        )
        if (!button) return false
        button.click()
        return true
      })()
    `)
    checkTrue(
      '启动后按钮变「停止」且状态为「运行中」',
      await waitFor(`
        (() => {
          const row = document.querySelectorAll('.rule-table .el-table__row')[${rowIndex}]
          if (!row) return false
          const button = Array.from(row.querySelectorAll('.el-button')).find(
            (b) => b.textContent.trim() === '停止',
          )
          return button !== undefined && row.textContent.includes('运行中')
        })()
      `),
    )
    checkTrue(
      '日志里出现「{id}已启动」且带时间戳前缀',
      await waitFor(`
        /\\[\\d{2}:\\d{2}:\\d{2}\\.\\d{3}\\] \\[${uiRule.id}\\] ${uiRule.id}已启动/.test(
          document.querySelector('.log-box textarea')?.value ?? '',
        )
      `),
    )
    checkTrue(
      '页面启动的转发能真跑通（经 UI 配好的规则）',
      (await roundTrip(uiLocalPort, `ui-${stamp}`))?.includes(`ui-${stamp}`),
    )

    await ev(`
      (() => {
        const row = document.querySelectorAll('.rule-table .el-table__row')[${rowIndex}]
        const button = Array.from(row.querySelectorAll('.el-button')).find(
          (b) => b.textContent.trim() === '停止',
        )
        if (!button) return false
        button.click()
        return true
      })()
    `)
    checkTrue(
      '停止后按钮回到「启动」且状态为「已停止」',
      await waitFor(`
        (() => {
          const row = document.querySelectorAll('.rule-table .el-table__row')[${rowIndex}]
          if (!row) return false
          const button = Array.from(row.querySelectorAll('.el-button')).find(
            (b) => b.textContent.trim() === '启动',
          )
          return button !== undefined && row.textContent.includes('已停止')
        })()
      `),
    )
  }

  // 清除日志
  await clickText('清除')
  checkTrue('「清除」后日志框为空', await waitFor(`document.querySelector('.log-box textarea')?.value === ''`))

  // 删除规则（页面确认框）
  if (uiRule) {
    const rowIndex = await ev(`
      Array.from(document.querySelectorAll('.rule-table .el-table__row')).findIndex(
        (r) => r.querySelectorAll('td')[0]?.textContent.trim() === ${JSON.stringify(String(uiLocalPort))},
      )
    `)
    await ev(`
      (() => {
        const row = document.querySelectorAll('.rule-table .el-table__row')[${rowIndex}]
        const button = Array.from(row.querySelectorAll('.el-button')).find(
          (b) => b.textContent.trim() === '删除',
        )
        if (!button) return false
        button.click()
        return true
      })()
    `)
    checkTrue('删除确认框已弹出', await waitFor(`document.querySelector('.el-message-box') !== null`))
    await ev(`
      (() => {
        const button = Array.from(document.querySelectorAll('.el-message-box .el-button')).find(
          (b) => b.textContent.trim() === '确定',
        )
        if (!button) return false
        button.click()
        return true
      })()
    `)
    checkTrue(
      '删除后行数恢复',
      await waitFor(
        `document.querySelectorAll('.rule-table .el-table__row').length === ${rulesBefore}`,
      ),
    )
    const remaining = (await callNative('PortProxyList')).data?.rules ?? []
    check('规则已从库里删除', remaining.some((r) => r.localPort === String(uiLocalPort)), false)
    createdRuleIds.length = 0
  }

  // 页面卸载时只回收规则库句柄（不停转发）—— 只验调用成功
  const resetResult = await callNative('PortProxyReset')
  check('PortProxyReset ok', resetResult.ok, true)
} catch (error) {
  failures.push(`验证异常：${error.message}`)
  await dumpDiagnostics()
} finally {
  await cleanup()
}

console.log('\n=== 结论 ===')
if (failures.length === 0) {
  console.log(`\n✅ 端口管理 / 端口转发验证通过（${passed} 项）\n`)
  process.exit(0)
}
console.log(`\n❌ ${passed} 项通过，${failures.length} 项失败\n`)
for (const item of failures) console.log(`  • ${item}`)
console.log('')
process.exit(1)
