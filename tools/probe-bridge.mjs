/**
 * 宿主对象桥接探针（排查用）
 * 逐个尝试不同调用形式，定位失败发生在"方法解析"还是"返回值编组"。
 * 用法：node tools/probe-bridge.mjs [port]
 */

const port = process.argv[2] ?? '9222'
const targets = await (await fetch(`http://127.0.0.1:${port}/json/list`)).json()
const page = targets.find((t) => t.type === 'page')
if (!page) {
  console.error('未找到 page 目标')
  process.exit(1)
}

const socket = new WebSocket(page.webSocketDebuggerUrl)
const pending = new Map()
let nextId = 0
socket.addEventListener('message', (event) => {
  const message = JSON.parse(event.data)
  const resolver = pending.get(message.id)
  if (resolver) {
    pending.delete(message.id)
    resolver(message)
  }
})
await new Promise((resolve) => socket.addEventListener('open', resolve))

function send(method, params) {
  return new Promise((resolve) => {
    const id = ++nextId
    pending.set(id, resolve)
    socket.send(JSON.stringify({ id, method, params }))
  })
}

async function probe(label, expression) {
  const message = await send('Runtime.evaluate', {
    expression,
    awaitPromise: true,
    returnByValue: true,
  })
  const details = message.result?.exceptionDetails
  if (details) {
    console.log(`✗ ${label}\n    ${details.exception?.description?.split('\n')[0] ?? details.text}`)
    return
  }
  console.log(`✓ ${label}\n    ${JSON.stringify(message.result?.result?.value)}`)
}

console.log('\n=== 宿主对象存在性与形状 ===')
await probe('hostObjects 键', 'Object.getOwnPropertyNames(chrome.webview.hostObjects).join(",")')
await probe('shell 是否 promise', 'Object.prototype.toString.call(chrome.webview.hostObjects.shell)')
await probe('await shell 的类型', 'typeof (await chrome.webview.hostObjects.shell)')

console.log('\n=== 方法调用：小写 ping（前端契约写法） ===')
await probe('shell.ping("x")', 'chrome.webview.hostObjects.shell.ping("x")')

console.log('\n=== 方法调用：大写 Ping（C# 原名） ===')
await probe('shell.Ping("x")', 'chrome.webview.hostObjects.shell.Ping("x")')

console.log('\n=== 无参方法 GetHostInfo ===')
await probe('shell.GetHostInfo()', 'chrome.webview.hostObjects.shell.GetHostInfo()')
await probe('shell.getHostInfo()', 'chrome.webview.hostObjects.shell.getHostInfo()')

console.log('\n=== 同步代理 ===')
await probe('sync.shell.Ping("x")', 'chrome.webview.hostObjects.sync.shell.Ping("x")')

console.log('\n=== 选项 ===')
await probe(
  'forceLocalProperties',
  'chrome.webview.hostObjects.options.forceLocalProperties.join(",")',
)
await probe(
  'ignoreMemberNotFoundError',
  'String(chrome.webview.hostObjects.options.ignoreMemberNotFoundError)',
)

socket.close()
process.exit(0)
