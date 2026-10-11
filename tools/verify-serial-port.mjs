/**
 * 串口调试 —— 端到端验证
 * ----------------------------------------------------------------------------
 * 覆盖三层：桥接方法 → 消息通道回推 → Vue 页面渲染。
 *
 * 运行（宿主需带调试端口启动）：
 *   Yuandl.DevTools.exe --webview2-debug-port=9222
 *   node tools/verify-serial-port.mjs 9222
 *
 * ⚠️ **本机没有物理串口**（`SerialPort.GetPortNames()` 返回空），因此本脚本
 * **测不到任何真实收发**。硬件相关路径一律只覆盖「校验/失败分支」：
 *   · 未选串口 → 友情提示：请先选择串口
 *   · 未打开端口自动发送 → 错误提示：端口未打开
 *   · 周期 ≤ 0 → 错误提示：发送周期必须大于 0
 *   · 发送内容为空 → 错误提示：发送内容不能为空
 *   · 打开不存在的串口 → 错误提示：…（宿主连 catch 文案一起回推）
 * 十六进制互转走 `SerialConvertText`（与接收区重编码同一实现），故该路径可完整验证。
 *
 * 未覆盖（都是**模态系统对话框**，无法自动化）：保存数据 / 选择文件 / 发送文件。
 * 若将来接入虚拟串口对（如 com0com），可在此脚本基础上补真实收发用例。
 *
 * 断言方式上的坑（沿自 Socket/MQTT 脚本）：
 *   1. 页面**本地**弹的提示（`ElMessage`）不走宿主消息通道，必须查 DOM。
 *   2. 按钮/复选框状态会随动作变，断言要查 DOM，不要用"点一下"来验证。
 */

const port = process.argv[2] ?? '9222'
const baseUrl = `http://127.0.0.1:${port}`

let passed = 0
const failures = []
function check(name, actual, expected) {
  if (JSON.stringify(actual) === JSON.stringify(expected)) {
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

/** 重新加载页面并等待前端挂载 + 桥接就绪（必做，见 Socket 脚本的同类注释） */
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

/** 进入指定 hash 路由并等待页面挂载 */
async function goto(route, readySelector) {
  await ev(`location.hash = ${JSON.stringify(`#${route}`)}`)
  for (let attempt = 0; attempt < 40; attempt += 1) {
    if (await ev(`!!document.querySelector(${JSON.stringify(readySelector)})`)) {
      return true
    }
    await sleep(150)
  }
  return false
}

// ---------------------------------------------------------------------------
// 交互辅助
// ---------------------------------------------------------------------------

/** 当前页面上 el-message 的文案 */
const toasts = () => ev(`[...document.querySelectorAll('.el-message')].map(e => e.textContent.trim())`)

/** 清掉已有提示，避免干扰后续断言 */
const clearToasts = () => ev(`(() => { document.querySelectorAll('.el-message').forEach(e => e.remove()); return true })()`)

/** 按文本找按钮并点击 */
async function clickButton(text) {
  return ev(`(() => {
    const el = [...document.querySelectorAll('button')].find(b => b.textContent.trim() === ${JSON.stringify(text)})
    if (!el) return 'not-found:' + [...document.querySelectorAll('button')].map(b => b.textContent.trim()).join('|')
    el.click()
    return 'clicked'
  })()`)
}

const buttonTexts = () => ev(`[...document.querySelectorAll('button')].map(b => b.textContent.trim())`)
const hasButton = async (text) => (await buttonTexts()).includes(text)

/**
 * 写入页面上的输入控件。
 *
 * ⚠️ `.period-input` / `.file-path` / `.counter` 这些类名挂在 Element Plus 的
 * `el-input` **外层 div** 上，直接对 div 调 `HTMLInputElement` 的 value setter 会抛
 * `Illegal invocation` —— 故这里统一往下找一层真正的 `input` / `textarea`。
 */
async function setValue(selector, value) {
  return ev(`(() => {
    const root = document.querySelector(${JSON.stringify(selector)})
    if (!root) return 'not-found'
    const el = (root.tagName === 'INPUT' || root.tagName === 'TEXTAREA')
      ? root
      : root.querySelector('input, textarea')
    if (!el) return 'no-input'
    const proto = el.tagName === 'TEXTAREA' ? HTMLTextAreaElement.prototype : HTMLInputElement.prototype
    Object.getOwnPropertyDescriptor(proto, 'value').set.call(el, ${JSON.stringify(value)})
    el.dispatchEvent(new Event('input', { bubbles: true }))
    return el.value
  })()`)
}

/** 读取输入控件的当前值（同样自动下钻到真正的 input / textarea） */
const readValue = (selector) =>
  ev(`(() => {
    const root = document.querySelector(${JSON.stringify(selector)})
    if (!root) return null
    const el = (root.tagName === 'INPUT' || root.tagName === 'TEXTAREA')
      ? root
      : root.querySelector('input, textarea')
    return el ? el.value : null
  })()`)

/** 读两个计数框：[接收, 发送] */
const readCounters = () =>
  ev(`[...document.querySelectorAll('.counter')].map(root => {
    const el = (root.tagName === 'INPUT') ? root : root.querySelector('input')
    return el ? el.value : null
  })`)

/** 勾选/取消某个复选框（按标签文本包含匹配），返回是否真的发生切换 */
async function setCheckbox(fragment, checked) {
  return ev(`(() => {
    const label = [...document.querySelectorAll('.el-checkbox')].find(c => c.textContent.includes(${JSON.stringify(fragment)}))
    if (!label) return 'not-found:' + [...document.querySelectorAll('.el-checkbox')].map(c => c.textContent.trim()).join('|')
    const input = label.querySelector('input[type=checkbox]')
    if (input.checked === ${checked ? 'true' : 'false'}) return 'already'
    input.click()
    return 'clicked'
  })()`)
}

/** 读取某个复选框的勾选状态 */
const checkboxChecked = (fragment) =>
  ev(`(() => {
    const label = [...document.querySelectorAll('.el-checkbox')].find(c => c.textContent.includes(${JSON.stringify(fragment)}))
    return label ? label.querySelector('input[type=checkbox]').checked : null
  })()`)

// ---------------------------------------------------------------------------
// 消息录制：直接监听 chrome.webview 的 message 事件
// ---------------------------------------------------------------------------

async function installRecorder() {
  await ev(`(() => {
    if (window.__dbgInstalled) { window.__serialDbg = []; return 'reset' }
    window.__serialDbg = []
    window.__dbgInstalled = true
    window.chrome.webview.addEventListener('message', (e) => {
      const d = e.data
      if (!d || typeof d.name !== 'string') return
      if (d.name === 'serial.state' || d.name === 'serial.rx') {
        window.__serialDbg.push({ name: d.name, payload: d.payload })
      }
    })
    return 'installed'
  })()`)
}

const dbgPush = (name) => ev(`window.__serialDbg.filter(l => l.name === ${JSON.stringify(name)}).length`)

/** 通过页面调用宿主桥接（用于验证服务层失败分支与选项契约） */
async function callHost(method, ...args) {
  const params = args.map((a) => JSON.stringify(a)).join(',')
  return ev(`(async () => {
    try {
      const raw = await window.chrome.webview.hostObjects.native.${method}(${params})
      return { ok: true, raw: typeof raw === 'string' ? raw : JSON.stringify(raw) }
    } catch (error) {
      return { ok: false, raw: String(error && error.message ? error.message : error) }
    }
  })()`)
}

/** 解析宿主返回的 BridgeResult JSON */
function parseBridge(call) {
  try {
    return JSON.parse(call.raw)
  } catch {
    return null
  }
}

try {
  check('页面重载并就绪', await reloadAndWait(), true)
  await installRecorder()

  check('串口调试页挂载', await goto('/debugging/serial', '.serial-page'), true)
  await sleep(600)

  // --- 页面结构：与旧版 XAML 的控件一一对应 ---
  checkTrue('接收区存在', await ev(`!!document.querySelector('.rx-box')`))
  checkTrue('发送区存在', await ev(`!!document.querySelector('.tx-box')`))
  checkTrue('串口号下拉存在', await ev(`!!document.querySelector('.port-select')`))
  checkTrue('自动发送周期输入存在', await ev(`!!document.querySelector('.period-input')`))
  checkTrue('文件路径输入存在', await ev(`!!document.querySelector('.file-path')`))
  checkTrue('收发计数框两个', (await ev(`document.querySelectorAll('.counter').length`)) === 2)
  const initialButtons = await buttonTexts()
  const missingButtons = ['打开串口', '手动发送', '清除发送', '选择文件', '发送文件', '保存数据', '清空数据', '清空计数']
    .filter((t) => !initialButtons.includes(t))
  check('按钮齐全（缺项应为空）', missingButtons, [])

  // --- 下拉候选由宿主给出（单一来源，避免与解析分支漂移）---
  const optionsCall = await callHost('SerialOptions')
  const options = parseBridge(optionsCall)
  checkTrue('宿主返回下拉候选', options?.ok === true)
  check('波特率 5 项', options?.data?.baudRates, ['9600', '19200', '38400', '57600', '115200'])
  check('校验位 5 项', options?.data?.parities, ['NONE', 'ODD', 'EVEN', 'MARK', 'SPACE'])
  check('数据位 4 项（默认 8）', options?.data?.dataBitsOptions, ['5', '6', '7', '8'])
  // 旧版把 1.5 注释掉并注明"参数错误"，故只有 1 / 2
  check('停止位 2 项（无 1.5）', options?.data?.stopBitsOptions, ['1', '2'])
  checkTrue('串口列表由宿主给出（本机可为空数组）', Array.isArray(options?.data?.ports))

  // --- 初始状态 ---
  check('初始按钮文案', await hasButton('打开串口'), true)
  check('初始接收计数', await readValue('.counter'), '0')
  checkTrue('初始无提示', (await toasts()).length === 0)

  // 本机无串口时页面应给出提示（有条件断言：接了真实串口的机器上跳过）
  const portCount = (options?.data?.ports ?? []).length
  if (portCount === 0) {
    checkTrue('无可用串口时给出提示', await ev(`document.body.innerText.includes('本机未检测到串口')`))
  }

  // --- 未选串口就打开 → 友情提示 ---
  await clearToasts()
  check('点击「打开串口」', await clickButton('打开串口'), 'clicked')
  await sleep(600)
  check('未选串口提示（沿用旧版标题）', await toasts(), ['友情提示：请先选择串口'])
  // 差异项：旧版在打开前就把参数回显写进状态栏（失败后仍残留），新实现只在成功后回显
  const statusText = await ev(`document.querySelector('.status-text')?.textContent?.trim() ?? ''`)
  checkTrue('打开失败后不残留参数回显（差异项）', !/^[^,]+,\d+,/.test(statusText), statusText)

  // --- 发送内容为空 → 错误提示 ---
  await clearToasts()
  check('清空发送区', await setValue('.tx-box', ''), '')
  check('点击「手动发送」', await clickButton('手动发送'), 'clicked')
  await sleep(500)
  check('空内容提示', await toasts(), ['错误提示：发送内容不能为空'])
  check('空内容不计入发送计数', await readCounters(), ['0', '0'])

  // --- 未打开串口发送非空内容 → 宿主抛错并回推旧版格式文案 ---
  await clearToasts()
  check('写入发送内容', await setValue('.tx-box', 'hello'), 'hello')
  check('点击「手动发送」', await clickButton('手动发送'), 'clicked')
  await sleep(700)
  const sendFailToasts = await toasts()
  checkTrue('端口未打开时发送报错（错误提示：前缀）',
    sendFailToasts.length === 1 && sendFailToasts[0].startsWith('错误提示：'),
    sendFailToasts.join('|'))

  // --- 自动发送：未打开端口 → 提示并回退勾选（旧版 IsChecked = false）---
  await clearToasts()
  check('勾选「自动发送」', await setCheckbox('自动发送', true), 'clicked')
  await sleep(500)
  check('未打开端口提示', await toasts(), ['错误提示：端口未打开'])
  check('自动发送复选框回退', await checkboxChecked('自动发送'), false)

  // --- 自动发送：周期 ≤ 0 分支在本机**不可达** ---
  // 旧版 `CheckBoxAutoTx_CheckedChanged` 的判序是「先判 !IsOpen → 再判周期」，
  // 本实现照搬该判序；而本机无串口 ⇒ 端口永远打不开 ⇒ 周期校验分支进不去。
  // 故这里改为断言"先判端口"这一既有顺序（本身就是可验证的旧版行为），
  // 周期校验留待接入虚拟串口对后再补用例。
  await clearToasts()
  check('周期改为 0', await setValue('.period-input', '0'), '0')
  check('再次勾选「自动发送」', await setCheckbox('自动发送', true), 'clicked')
  await sleep(500)
  check('端口未打开时优先报「端口未打开」（旧版判序）', await toasts(), ['错误提示：端口未打开'])
  check('自动发送复选框再次回退', await checkboxChecked('自动发送'), false)
  check('周期改回 500', await setValue('.period-input', '500'), '500')

  // --- 十六进制互转（与接收区重编码同一实现，故一并覆盖）---
  check('写入 ASCII 文本', await setValue('.tx-box', 'ABC'), 'ABC')
  check('勾选「十六进制发送」', await setCheckbox('十六进制发送', true), 'clicked')
  await sleep(600)
  check('ASCII → 十六进制（UTF-8 编码，旧版 Encoding.Default）', await readValue('.tx-box'), '41 42 43 ')
  check('取消勾选「十六进制发送」', await setCheckbox('十六进制发送', false), 'clicked')
  await sleep(600)
  check('十六进制 → ASCII 回原文', await readValue('.tx-box'), 'ABC')

  check('写入中文', await setValue('.tx-box', '中'), '中')
  check('勾选「十六进制发送」', await setCheckbox('十六进制发送', true), 'clicked')
  await sleep(600)
  check('中文 → UTF-8 十六进制 E4 B8 AD', await readValue('.tx-box'), 'E4 B8 AD ')
  check('取消勾选「十六进制发送」', await setCheckbox('十六进制发送', false), 'clicked')
  await sleep(600)
  check('还原为中文', await readValue('.tx-box'), '中')

  // --- 打开不存在的串口 → 服务层失败分支（文案含"错误提示："前缀）---
  const openFail = await callHost('SerialOpen', 'COM99', '9600', 'NONE', '8', '1')
  const openFailJson = parseBridge(openFail)
  checkTrue('打开不存在的串口返回业务失败', openFailJson?.ok === false)
  checkTrue('失败码为 OpenFailed', openFailJson?.code === 'OpenFailed', openFailJson?.code)
  checkTrue('失败文案沿用旧版「错误提示：」前缀',
    typeof openFailJson?.message === 'string' && openFailJson.message.startsWith('错误提示：'),
    openFailJson?.message)

  // --- 状态通道：清空计数 / 暂停显示会回推 serial.state ---
  const statePushesBefore = await dbgPush('serial.state')
  check('点击「清空计数」', await clickButton('清空计数'), 'clicked')
  await sleep(500)
  checkTrue('清空计数回推 serial.state', (await dbgPush('serial.state')) > statePushesBefore)

  const statePushesBeforePause = await dbgPush('serial.state')
  check('勾选「暂停显示」', await setCheckbox('暂停显示', true), 'clicked')
  await sleep(500)
  checkTrue('暂停显示回推 serial.state', (await dbgPush('serial.state')) > statePushesBeforePause)
  check('取消勾选「暂停显示」', await setCheckbox('暂停显示', false), 'clicked')
  await sleep(300)

  // --- 十六进制显示切换会回推 serial.rx（整体替换语义）---
  await clearToasts()
  const rxPushesBefore = await dbgPush('serial.rx')
  check('勾选「十六进制显示」', await setCheckbox('十六进制显示', true), 'clicked')
  await sleep(600)
  checkTrue('切换十六进制显示回推 serial.rx', (await dbgPush('serial.rx')) > rxPushesBefore)
  const lastRx = await ev(`(() => { const list = window.__serialDbg.filter(l => l.name === 'serial.rx'); return list.length ? list[list.length - 1].payload : null })()`)
  check('接收区整体替换时 append=false', lastRx?.append, false)
  check('取消勾选「十六进制显示」', await setCheckbox('十六进制显示', false), 'clicked')
  await sleep(400)

  // --- 清空数据 ---
  check('点击「清空数据」', await clickButton('清空数据'), 'clicked')
  await sleep(400)
  check('清空后接收区为空', await readValue('.rx-box'), '')

  // --- 页面卸载 → 释放串口会话 ---
  check('离开页面', await goto('/debugging/ping', '.ping-view, .page, body'), true)
  await sleep(900)
  check('回到串口页', await goto('/debugging/serial', '.serial-page'), true)
  await sleep(800)
  check('重进后按钮为「打开串口」', await hasButton('打开串口'), true)
  check('重进后计数归零', await readValue('.counter'), '0')
} finally {
  ws.close()
}

console.log(`\n串口调试端到端验证：${passed}/${passed + failures.length} 通过`)
if (failures.length === 0) {
  console.log('✅ 全部通过')
} else {
  console.log('\n失败项：')
  for (const item of failures) {
    console.log(`  ❌ ${item}`)
  }
  process.exitCode = 1
}
