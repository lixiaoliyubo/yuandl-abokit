/**
 * Socket 调试 / MQTT 测试 —— 端到端验证
 * ----------------------------------------------------------------------------
 * 覆盖三层：桥接方法 → 消息通道回推 → Vue 页面渲染。
 *
 * 运行（宿主需带调试端口启动）：
 *   Yuandl.DevTools.exe --webview2-debug-port=9222
 *   node tools/verify-socket-mqtt.mjs 9222
 *
 * 本脚本**只在本机回环上开监听**（17605 / 17606 两个高位端口），不触碰任何外部服务，
 * 结束时会把两个页面的服务端/客户端一并停掉（页面卸载本身也会 reset）。
 *
 * 重点验的几处「旧版行为」：
 *   · 回显闭环：旧版服务端回显不带 \r\n，自带客户端永远收不到 → 新版默认补终止符；
 *     勾选"兼容旧版"后应能复现"收不到回显"的旧行为。
 *   · 广播：旧版固定追加 \r\n，并逐客户端记录接收结果。
 *   · 断开文案：errorCode 0 → 客户端主动断开；10061 → 连接被对方拒绝。
 *   · 手动断开**不**自动重连（旧版会 5 秒后自己连回来，属修正项）。
 *   · 发送内容加 JSON 引号（旧版 `JsonConvert.SerializeObject` 怪癖）可开关复现。
 *   · MQTT：broker + 客户端 + 订阅 + 发布 全链路；用户名/密码校验仅在开关打开时生效。
 *
 * ⚠️ 三处断言方式上的坑（已踩过，记在这里）：
 *   1. 页面**本地**追加的日志（如"发送信息不可为空！"）不走宿主消息通道，
 *      录制器抓不到 —— 必须断言 DOM（`consoleText()`）。
 *   2. 按钮文案会随状态变（开启连接 → 断开连接 → 开始连接），
 *      断言"某个文案存在"要查 DOM，不要用"点一下"来验证（点停会改变状态）。
 *   3. **连接被拒**（10061）在 .NET 侧实测约 2s 才抛异常（`准备连接` 与
 *      `error code: ConnectionRefused` 相隔约 2 秒），固定 sleep 会假失败 ——
 *      用 `waitForLog()` 轮询等待日志真正到达。
 */

const port = process.argv[2] ?? '9222'
const baseUrl = `http://127.0.0.1:${port}`

const SOCKET_PORT = '17605'
const MQTT_PORT = '17606'
const CLOSED_PORT = '17607' // 无人监听，用于验证 10061

let passed = 0
const failures = []
function check(name, actual, expected) {
  if (actual === expected) {
    passed += 1
  } else {
    failures.push(`${name}\n     期望: ${JSON.stringify(expected)}\n     实际: ${JSON.stringify(actual)}`)
  }
}
function checkTrue(name, condition, detail = '') {
  check(detail ? `${name}（${detail}）` : name, Boolean(condition), true)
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
const sleep = (ms) => new Promise((r) => setTimeout(r, ms))

/**
 * 重新加载页面并等待前端挂载 + 桥接就绪。
 *
 * 必须 reload：① 同一 SPA 实例上重复安装 message 监听会累积（曾误判"消息重复投递"）；
 * ② 开发态下 Vite HMR 可能残留旧组件状态，导致按钮文案等与源码不一致。
 */
async function reloadAndWait() {
  await send('Page.enable')
  await send('Page.reload', { ignoreCache: true })
  for (let attempt = 0; attempt < 60; attempt += 1) {
    await sleep(250)
    try {
      const ready = await ev(
        `!!(window.chrome?.webview?.hostObjects?.native && document.querySelector('#app')?.children.length)`,
      )
      if (ready) {
        return true
      }
    } catch {
      // 文档尚未就绪时 evaluate 会失败，忽略后重试
    }
  }
  return false
}

// ---------------------------------------------------------------------------
// 通用交互辅助（都作用在**当前可见**的页签面板内，避免两个页签同时命中 DOM）
// ---------------------------------------------------------------------------

/** 当前可见的 el-tab-pane 表达式 */
const VISIBLE_PANE = `[...document.querySelectorAll('.el-tab-pane')].find(p => p.offsetParent !== null)`

/** 进入指定 hash 路由并等待页面挂载 */
async function goto(route, readySelector) {
  await ev(`location.hash = ${JSON.stringify(`#${route}`)}`)
  for (let attempt = 0; attempt < 40; attempt += 1) {
    const found = await ev(`!!document.querySelector(${JSON.stringify(readySelector)})`)
    if (found) {
      return true
    }
    await sleep(150)
  }
  return false
}

/** 当前可见面板内的按钮文案列表 */
const buttonTexts = () =>
  ev(`(() => {
    const pane = ${VISIBLE_PANE}
    return pane ? [...pane.querySelectorAll('button')].map(b => b.textContent.trim()) : []
  })()`)

/** 当前可见面板内是否存在指定文案的按钮（不要用"点一下"来验证文案） */
const hasButton = async (text) => (await buttonTexts()).includes(text)

/** 点击当前可见面板内、文本精确匹配的按钮 */
async function clickButton(text) {
  return ev(`(() => {
    const pane = ${VISIBLE_PANE}
    if (!pane) return 'no-pane'
    const el = [...pane.querySelectorAll('button')].find(b => b.textContent.trim() === ${JSON.stringify(text)})
    if (!el) return 'not-found:' + [...pane.querySelectorAll('button')].map(b => b.textContent.trim()).join('|')
    el.click()
    return 'clicked'
  })()`)
}

/** 依次尝试多个候选文案，命中即点（用于按钮文案随状态变化的场景） */
async function clickAny(texts) {
  for (const text of texts) {
    if ((await clickButton(text)) === 'clicked') {
      return text
    }
  }
  return `not-found:${(await buttonTexts()).join('|')}`
}

/** 切换页签（按标签文本包含匹配） */
async function switchTab(fragment) {
  return ev(`(() => {
    const el = [...document.querySelectorAll('.el-tabs__item')].find(t => t.textContent.includes(${JSON.stringify(fragment)}))
    if (!el) return 'not-found'
    el.click()
    return 'clicked'
  })()`)
}

/** 写入当前可见面板内某个 el-input（按外部类名定位） */
async function setInput(className, value, index = 0) {
  return ev(`(() => {
    const pane = ${VISIBLE_PANE}
    if (!pane) return 'no-pane'
    const list = [...pane.querySelectorAll(${JSON.stringify(`.${className}`)})].filter(root => root.querySelector('input, textarea'))
    const root = list[${index}]
    if (!root) return 'no-input:' + [...pane.querySelectorAll('input,textarea')].length
    const el = root.querySelector('input, textarea')
    const proto = el.tagName === 'TEXTAREA' ? HTMLTextAreaElement.prototype : HTMLInputElement.prototype
    const setter = Object.getOwnPropertyDescriptor(proto, 'value').set
    setter.call(el, ${JSON.stringify(value)})
    el.dispatchEvent(new Event('input', { bubbles: true }))
    return el.value
  })()`)
}

/** 勾选/取消当前可见面板内的某个 el-checkbox（按标签文本包含匹配） */
async function setCheckbox(fragment, checked) {
  return ev(`(() => {
    const pane = ${VISIBLE_PANE}
    if (!pane) return 'no-pane'
    const label = [...pane.querySelectorAll('.el-checkbox')].find(c => c.textContent.includes(${JSON.stringify(fragment)}))
    if (!label) return 'not-found:' + [...pane.querySelectorAll('.el-checkbox')].map(c => c.textContent.trim()).join('|')
    const input = label.querySelector('input[type=checkbox]')
    if (input.checked === ${checked ? 'true' : 'false'}) return 'already'
    input.click()
    return 'clicked'
  })()`)
}

/** 当前可见面板里的控制台纯文本（验证"界面真的渲染出来了"以及页面本地日志） */
async function consoleText() {
  return ev(`(() => {
    const pane = ${VISIBLE_PANE}
    const box = pane?.querySelector('.debug-console')
    return box ? box.innerText : ''
  })()`)
}

/** 当前页面上 el-message 的文案 */
async function toasts() {
  return ev(`[...document.querySelectorAll('.el-message')].map(e => e.textContent.trim())`)
}

// ---------------------------------------------------------------------------
// 消息录制：直接监听 chrome.webview 的 message 事件，拿到宿主回推的原始负载
// ---------------------------------------------------------------------------

async function installRecorder() {
  await ev(`(() => {
    // 同一 SPA 实例上重复 addEventListener 会导致监听器累积（曾误判"消息重复投递"），
    // 故这里只在首次安装监听，后续调用仅清空数组。
    if (window.__dbgInstalled) { window.__dbg = []; return 'reset' }
    window.__dbg = []
    window.__dbgInstalled = true
    window.chrome.webview.addEventListener('message', (e) => {
      const d = e.data
      if (!d || typeof d.name !== 'string') return
      if (d.name === 'socket.log' || d.name === 'mqtt.log') {
        window.__dbg.push({
          name: d.name,
          source: d.payload?.source,
          level: d.payload?.level,
          message: d.payload?.message ?? '',
          time: d.payload?.time,
        })
      }
    })
    return 'installed'
  })()`)
}

const dbgLogs = (name, source) =>
  ev(
    `window.__dbg.filter(l => l.name === ${JSON.stringify(name)} && l.source === ${JSON.stringify(source)}).map(l => l.message)`,
  )

const has = (list, needle) => list.some((message) => message.includes(needle))
const count = (list, needle) => list.filter((message) => message.includes(needle)).length

/**
 * 轮询等待某条日志出现（比固定 sleep 稳）。
 *
 * 必要性：**连接被拒**这条路径在 .NET 里实测要 ~2s 才抛 SocketException
 * （`准备连接` → `error code: ConnectionRefused` 相隔约 2 秒），
 * 固定 sleep 容易在日志到达前就断言，造成假失败。
 */
async function waitForLog(name, source, needle, timeoutMs = 8000) {
  const deadline = Date.now() + timeoutMs
  while (Date.now() < deadline) {
    if (has(await dbgLogs(name, source), needle)) {
      return true
    }
    await sleep(200)
  }
  return false
}

try {
  check('页面重载并就绪', await reloadAndWait(), true)
  await installRecorder()

  /* =======================================================================
   * 一、Socket 调试
   * ===================================================================== */

  check('Socket 页面挂载', await goto('/debugging/socket', '.socket-debug'), true)
  await sleep(500)
  checkTrue('默认停在服务端页签', await ev(`!!${VISIBLE_PANE}?.querySelector('.msg')`))
  checkTrue('首屏按钮文案沿用旧版「开启监听」', await hasButton('开启监听'), (await buttonTexts()).join('|'))

  // --- 服务端：开启监听 ---
  check('写入服务端端口', await setInput('port', SOCKET_PORT), SOCKET_PORT)
  check('点击「开启监听」', await clickButton('开启监听'), 'clicked')
  await sleep(700)

  let serverLogs = await dbgLogs('socket.log', 'server')
  checkTrue(
    '服务端监听日志',
    has(serverLogs, `Socket服务端已开启并监听，IP：127.0.0.1 端口：${SOCKET_PORT}`),
    serverLogs[0],
  )
  checkTrue('按钮文案切换为「停止监听」', await hasButton('停止监听'))
  checkTrue('控制台渲染了监听日志', (await consoleText()).includes('Socket服务端已开启并监听'))

  // --- 客户端：连接 ---
  check('切到客户端页签', await switchTab('客户端'), 'clicked')
  await sleep(400)
  checkTrue('首屏按钮文案沿用旧版「开启连接」', await hasButton('开启连接'), (await buttonTexts()).join('|'))
  check('写入客户端端口', await setInput('port', SOCKET_PORT), SOCKET_PORT)
  check('点击「开启连接」', await clickButton('开启连接'), 'clicked')
  await sleep(1500)

  let clientLogs = await dbgLogs('socket.log', 'client')
  checkTrue(
    '客户端准备连接日志（HPSocket 专有字段已替换）',
    has(clientLogs, '准备连接 (127.0.0.1:17605)'),
    clientLogs[0],
  )
  checkTrue('客户端连接成功日志', has(clientLogs, '连接成功时重置重连定时器'))
  checkTrue('客户端打印对端与 connId', has(clientLogs, '新的Socket Client IP：127.0.0.1 端口：'))
  checkTrue('客户端按钮文案为「断开连接」', await hasButton('断开连接'))

  serverLogs = await dbgLogs('socket.log', 'server')
  checkTrue('服务端记录新客户端接入', has(serverLogs, '新的Socket Client IP：127.0.0.1 端口：'))

  // --- 服务端客户端列表 ---
  check('切回服务端页签', await switchTab('服务端'), 'clicked')
  await sleep(400)
  check(
    '服务端客户端列表 1 条',
    await ev(`(() => {
      const pane = ${VISIBLE_PANE}
      return pane.querySelectorAll('.client-row').length
    })()`),
    1,
  )
  const listText = await ev(`(() => {
    const pane = ${VISIBLE_PANE}
    return [...pane.querySelectorAll('.client-row')].map(r => r.innerText.replace(/\\s+/g, ' ').trim()).join(' / ')
  })()`)
  checkTrue('列表显示 127.0.0.1', listText.includes('127.0.0.1'), listText)

  // --- 服务端广播 → 客户端收到 ---
  check('写入广播内容', await setInput('msg', 'broadcast from server'), 'broadcast from server')
  const beforeBroadcast = (await dbgLogs('socket.log', 'client')).length
  check('点击服务端「发送」', await clickButton('发送'), 'clicked')
  await sleep(800)

  serverLogs = await dbgLogs('socket.log', 'server')
  checkTrue('服务端广播汇总日志', has(serverLogs, 'TCPServer服务器广播了内容：“broadcast from server”'))
  checkTrue('服务端广播逐个客户端结果头', has(serverLogs, '客户端个数为1；客户端接收结果如下：'))
  clientLogs = await dbgLogs('socket.log', 'client')
  checkTrue('客户端收到广播（回显闭环）', has(clientLogs, '接收到的数据=broadcast from server'))
  checkTrue('客户端日志确有新增', clientLogs.length > beforeBroadcast)

  // --- 客户端发送 → 服务端记录 + 回显 ---
  check('切回客户端页签', await switchTab('客户端'), 'clicked')
  await sleep(400)
  check('写入客户端发送内容', await setInput('msg', 'hello from client'), 'hello from client')
  check('点击客户端「发送」', await clickButton('发送'), 'clicked')
  await sleep(800)

  serverLogs = await dbgLogs('socket.log', 'server')
  clientLogs = await dbgLogs('socket.log', 'client')
  checkTrue('服务端记录接收内容', has(serverLogs, '接收的数据：hello from client'))
  checkTrue('服务端回显日志（含字节长度）', has(serverLogs, 'TCP服务器发送数据到客户端['))
  checkTrue('客户端收到回显（修正项：旧版此处收不到）', has(clientLogs, '接收到的数据=hello from client'))

  // --- 兼容旧版：发送内容加 JSON 引号（按次生效，无需重连）---
  check('勾选兼容旧版引号', await setCheckbox('兼容旧版（发送内容加 JSON 引号）', true), 'clicked')
  check('写入待发文本', await setInput('msg', 'quoted'), 'quoted')
  check('再次发送', await clickButton('发送'), 'clicked')
  await sleep(800)
  serverLogs = await dbgLogs('socket.log', 'server')
  checkTrue('服务端收到带 JSON 引号的内容（怪癖复现）', has(serverLogs, '接收的数据："quoted"'))
  check('取消勾选兼容旧版引号', await setCheckbox('兼容旧版（发送内容加 JSON 引号）', false), 'clicked')

  // --- 空消息：只写一行红色日志（页面本地），不弹提示、不触达宿主 ---
  check('清空发送内容', await setInput('msg', ''), '')
  const clientLogCountBefore = (await dbgLogs('socket.log', 'client')).length
  check('空内容点发送', await clickButton('发送'), 'clicked')
  await sleep(500)
  checkTrue('空内容写入控制台错误行（页面本地）', (await consoleText()).includes('发送信息不可为空！'))
  check('空内容不产生宿主日志', (await dbgLogs('socket.log', 'client')).length - clientLogCountBefore, 0)
  check('空内容不弹提示', (await toasts()).length, 0)

  // --- 客户端主动断开（errorCode 0）+ 不自动重连 ---
  check('点击「断开连接」', await clickButton('断开连接'), 'clicked')
  await sleep(700)
  clientLogs = await dbgLogs('socket.log', 'client')
  checkTrue('断开文案为「客户端主动断开」', has(clientLogs, 'errorCode：0 客户端主动断开'))
  checkTrue('断开后按钮回到「开始连接」', await hasButton('开始连接'))
  const reconnectBefore = count(clientLogs, '重连')
  await sleep(6000) // 旧版会在 5 秒后自动重连；新版手动断开不应重连
  clientLogs = await dbgLogs('socket.log', 'client')
  check('手动断开后 5 秒内无自动重连', count(clientLogs, '重连'), reconnectBefore)

  // --- 连接被拒（10061）---
  check('改写客户端端口为无人监听端口', await setInput('port', CLOSED_PORT), CLOSED_PORT)
  check('点击「开始连接」', await clickButton('开始连接'), 'clicked')
  // 等日志真正到达（该路径在 .NET 侧约需 2s，固定 sleep 会假失败）
  await waitForLog('socket.log', 'client', '连接被对方拒绝')
  clientLogs = await dbgLogs('socket.log', 'client')
  checkTrue('连接被拒日志（errorCode 10061）', has(clientLogs, 'errorCode：10061 连接被对方拒绝'))
  checkTrue('打印 .NET 等价错误码名', has(clientLogs, 'error code: ConnectionRefused'))
  // 连接失败后按钮回到「开始连接」——与旧版 OnClose 里的 Tag=0/Content="开始连接" 一致。
  // 注意：此时**不能**再去点「断开连接」——按钮已经不是那个文案了（旧版亦然）。
  // 失败连接会排下一次重连（旧版 OnClose 无条件排），但它自带 `_sessionOpen` 保护，
  // 后续一旦连上就会自行停止，无需在此额外收口。
  checkTrue('连接失败后按钮回到「开始连接」', await hasButton('开始连接'))
  checkTrue('连接失败只在控制台体现、不弹提示', (await toasts()).length === 0)
  await sleep(500)

  // --- 兼容旧版：回显不带 \r\n（缺陷复现）---
  check('切回服务端页签', await switchTab('服务端'), 'clicked')
  await sleep(400)
  check('停止服务端', await clickButton('停止监听'), 'clicked')
  await sleep(700)
  serverLogs = await dbgLogs('socket.log', 'server')
  checkTrue('服务端关闭日志', has(serverLogs, 'Socket服务关闭'))

  check('勾选兼容旧版回显', await setCheckbox('兼容旧版（回显不补', true), 'clicked')
  check('重新开启监听', await clickButton('开始监听'), 'clicked')
  await sleep(700)

  check('切到客户端页签', await switchTab('客户端'), 'clicked')
  await sleep(400)
  check('客户端端口改回监听端口', await setInput('port', SOCKET_PORT), SOCKET_PORT)
  checkTrue('客户端重新连接', (await clickAny(['开始连接', '开启连接'])) !== 'not-found')
  await sleep(1500)
  check('写入待发文本', await setInput('msg', 'no-terminator'), 'no-terminator')
  check('点击发送', await clickButton('发送'), 'clicked')
  await sleep(1500)
  serverLogs = await dbgLogs('socket.log', 'server')
  clientLogs = await dbgLogs('socket.log', 'client')
  checkTrue('服务端仍记录到数据', has(serverLogs, '接收的数据：no-terminator'))
  check('旧版行为复现：客户端收不到无终止符的回显', count(clientLogs, '接收到的数据=no-terminator'), 0)

  // 收尾：停客户端 + 停服务端
  check('停止客户端', await clickButton('断开连接'), 'clicked')
  await sleep(500)
  check('切回服务端页签', await switchTab('服务端'), 'clicked')
  await sleep(400)
  check('停止服务端', await clickButton('停止监听'), 'clicked')
  await sleep(700)

  /* =======================================================================
   * 二、MQTT 测试
   * ===================================================================== */

  check('MQTT 页面挂载', await goto('/debugging/mqtt', '.mqtt-debug'), true)
  await sleep(600)
  checkTrue('默认停在 Broker 页签', await ev(`!!${VISIBLE_PANE}?.querySelector('.ip')`))

  // --- Broker：启动 ---
  check('写入 broker 端口', await setInput('port', MQTT_PORT), MQTT_PORT)
  check('点击「开启监听」', await clickButton('开启监听'), 'clicked')
  await sleep(1500)
  let mqttServerLogs = await dbgLogs('mqtt.log', 'server')
  checkTrue('broker 启动成功日志', has(mqttServerLogs, '执行了开启MQTTServer_成功！'), mqttServerLogs[0])
  checkTrue('broker 按钮切换为「停止监听」', await hasButton('停止监听'))

  // --- 客户端：连接 ---
  check('切到客户端页签', await switchTab('客户端'), 'clicked')
  await sleep(400)
  check('写入客户端端口', await setInput('port', MQTT_PORT), MQTT_PORT)
  check('点击「启动/停止」', await clickButton('启动/停止'), 'clicked')
  await sleep(2000)
  let mqttClientLogs = await dbgLogs('mqtt.log', 'client')
  checkTrue('客户端已连接日志', has(mqttClientLogs, '已连接到MQTT服务器！'), mqttClientLogs[0])
  checkTrue('客户端启动成功日志', has(mqttClientLogs, '执行了开启MQTTClient_成功！'))

  // --- 订阅 ---
  check('写入主题', await setInput('topic', 'TestTopic'), 'TestTopic')
  check('点击「订阅」', await clickButton('订阅'), 'clicked')
  await sleep(1200)
  mqttClientLogs = await dbgLogs('mqtt.log', 'client')
  checkTrue('订阅成功日志', has(mqttClientLogs, "MQTTClient执行了订阅'TestTopic'_成功！"))

  // --- 发布 → 自己订阅的客户端收到 ---
  check('写入发布内容', await setInput('payload', 'hello mqtt'), 'hello mqtt')
  check('点击「发送」', await clickButton('发送'), 'clicked')
  await sleep(2000)
  mqttClientLogs = await dbgLogs('mqtt.log', 'client')
  checkTrue('发布成功日志', has(mqttClientLogs, "执行了发布信息_成功！主题:'TestTopic'"))
  checkTrue(
    '客户端订阅到自己的消息（全链路闭环）',
    has(mqttClientLogs, "内容：'hello mqtt'") && has(mqttClientLogs, '主题：'),
  )

  // --- broker 侧客户端列表 ---
  check('切回 Broker 页签', await switchTab('Broker'), 'clicked')
  await sleep(400)
  check('点击「刷新客户端」', await clickButton('刷新客户端'), 'clicked')
  await sleep(900)
  const mqttRows = await ev(`(() => {
    const pane = ${VISIBLE_PANE}
    return pane.querySelectorAll('.client-row').length
  })()`)
  checkTrue('broker 客户端列表 ≥ 1', mqttRows >= 1, `实际 ${mqttRows}`)

  // --- 退订 ---
  check('切到客户端页签', await switchTab('客户端'), 'clicked')
  await sleep(400)
  check('点击「退订」', await clickButton('退订'), 'clicked')
  await sleep(1200)
  mqttClientLogs = await dbgLogs('mqtt.log', 'client')
  checkTrue('退订成功日志', has(mqttClientLogs, "MQTTClient执行了退订'TestTopic'_成功！"))

  // --- 校验开关：关闭时不校验、打开时校验 ---
  check('先停止客户端', await clickButton('启动/停止'), 'clicked')
  await sleep(1200)
  mqttClientLogs = await dbgLogs('mqtt.log', 'client')
  checkTrue('客户端关闭日志', has(mqttClientLogs, '执行了关闭MQTTClient_成功！'))

  check('勾选校验用户名/密码', await setCheckbox('校验用户名/密码', true), 'clicked')
  check('清空用户名', await setInput('username', ''), '')
  await sleep(300)
  check('点击「启动/停止」（应被校验拦住）', await clickButton('启动/停止'), 'clicked')
  await sleep(700)
  const toastList = await toasts()
  checkTrue('弹出「友情提示：用户名不可为空」', toastList.some((t) => t.includes('用户名不可为空')), toastList.join(' | '))
  check('被拦住时不产生新的启动成功日志', count(mqttClientLogs, '执行了开启MQTTClient_成功！'), 1)

  // 恢复用户名并关闭校验，避免影响后续页面状态
  check('恢复用户名', await setInput('username', 'admin'), 'admin')
  check('取消勾选校验', await setCheckbox('校验用户名/密码', false), 'clicked')

  // --- 主题为空 → 请先指定主题 ---
  check('清空主题', await setInput('topic', ''), '')
  check('点击「发送」（应提示先指定主题）', await clickButton('发送'), 'clicked')
  await sleep(700)
  const toastList2 = await toasts()
  checkTrue('弹出「友情提示：请先指定主题!」', toastList2.some((t) => t.includes('请先指定主题')), toastList2.join(' | '))

  // --- 空内容 → 只写一行本地日志（不触达宿主）---
  check('恢复主题', await setInput('topic', 'TestTopic'), 'TestTopic')
  check('清空发布内容', await setInput('payload', ''), '')
  const mqttLogCountBefore = (await dbgLogs('mqtt.log', 'client')).length
  check('点击「发送」（内容为空）', await clickButton('发送'), 'clicked')
  await sleep(700)
  checkTrue('空内容写入控制台错误行（页面本地）', (await consoleText()).includes('发送信息不可为空！'))
  check('空内容不产生宿主日志', (await dbgLogs('mqtt.log', 'client')).length - mqttLogCountBefore, 0)

  // 收尾：停 broker
  check('切回 Broker 页签', await switchTab('Broker'), 'clicked')
  await sleep(400)
  check('停止 broker', await clickButton('停止监听'), 'clicked')
  await sleep(1500)
  mqttServerLogs = await dbgLogs('mqtt.log', 'server')
  checkTrue('broker 关闭日志', has(mqttServerLogs, '执行了关闭MQTTServer_成功！'))
} catch (error) {
  failures.push(`脚本异常：${error instanceof Error ? error.message : String(error)}`)
} finally {
  const total = passed + failures.length
  console.log(`\nSocket / MQTT 端到端验证：${passed}/${total} 通过`)
  if (failures.length > 0) {
    console.log('\n失败项：')
    for (const failure of failures) {
      console.log(`  ❌ ${failure}`)
    }
    process.exitCode = 1
  } else {
    console.log('✅ 全部通过')
  }
  ws.close()
}
