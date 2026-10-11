/**
 * 运行时验证脚本（阶段 1 验收用）
 * ----------------------------------------------------------------------------
 * 通过 WebView2 的 CDP 远程调试端口，核验五件事：
 *   1. 页面入口形态是否可识别（开发态 → Vite dev server；发布态 → 虚拟主机）
 *   2. Vue 是否挂载成功（#app 有内容）
 *   3. 三个桥接域（shell / file / native）是否都已注册
 *   4. shell 域 ping 往返是否成功（BridgeResult 信封）
 *   5. 事件回推闭环：前端 postMessage 上报 → 宿主广播 route.synced 回来
 *
 * 用法：
 *   1) set YUANDL_WEBVIEW2_DEBUG_PORT=9222
 *   2) .\Yuandl.DevTools\bin\Debug\net8.0-windows\Yuandl.DevTools.exe
 *   3) node tools\verify-runtime.mjs 9222
 *
 * 仅用于开发/验收；不设置环境变量时宿主不会开启调试端口。
 */

const port = process.argv[2] ?? '9222'
const baseUrl = `http://127.0.0.1:${port}`

/** 阶段 1 起宿主按域注册三个宿主对象 */
const EXPECTED_DOMAINS = ['shell', 'file', 'native']

/**
 * 判定页面来自哪种入口形态。
 * 开发态宿主直连 Vite dev server、发布态走虚拟主机，两者都是"正常"，
 * 因此不能只认其中一种，否则开发期会给出误导性的失败结论。
 */
function detectEntryMode(url) {
  if (url.startsWith('https://app.yuandl/')) {
    return { ok: true, label: `发布形态 · 虚拟主机 ${url}` }
  }

  if (/localhost:|127\.0\.0\.1:/.test(url)) {
    return { ok: true, label: `开发形态 · Vite dev server ${url}` }
  }

  return { ok: false, label: `未知入口 ${url}` }
}

/** 连接 CDP WebSocket，返回一个 send(method, params) 函数 */
function connectCdp(webSocketUrl) {
  return new Promise((resolve, reject) => {
    const socket = new WebSocket(webSocketUrl)
    const pending = new Map()
    let nextId = 0

    socket.addEventListener('open', () =>
      resolve({
        send(method, params) {
          return new Promise((resolveSend) => {
            const id = ++nextId
            pending.set(id, resolveSend)
            socket.send(JSON.stringify({ id, method, params }))
          })
        },
        close: () => socket.close(),
      }),
    )

    socket.addEventListener('error', () => reject(new Error('CDP WebSocket 连接失败')))
    socket.addEventListener('message', (event) => {
      const message = JSON.parse(event.data)
      const resolver = pending.get(message.id)
      if (resolver) {
        pending.delete(message.id)
        resolver(message)
      }
    })
  })
}

/** 在页面里执行表达式并取回值（自动等待 Promise） */
async function evaluate(client, expression) {
  const message = await client.send('Runtime.evaluate', {
    expression,
    awaitPromise: true,
    returnByValue: true,
  })

  const details = message.result?.exceptionDetails
  if (details) {
    throw new Error(details.text + ' ' + (details.exception?.description ?? ''))
  }

  return message.result?.result?.value
}

function line(label, value) {
  console.log(`  ${label}：${value}`)
}

async function main() {
  console.log(`\n=== 连接 CDP（端口 ${port}） ===`)

  const response = await fetch(`${baseUrl}/json/list`)
  const targets = await response.json()
  const page = targets.find((t) => t.type === 'page')

  if (!page) {
    console.error('✗ 未找到 page 目标，页面可能尚未导航')
    process.exit(1)
  }

  console.log('\n=== 1) 页面加载 ===')
  line('URL   ', page.url)
  line('标题  ', page.title)

  const entry = detectEntryMode(page.url)
  line('入口形态', entry.label)

  const client = await connectCdp(page.webSocketDebuggerUrl)

  console.log('\n=== 2) 前端挂载 ===')
  line('readyState', await evaluate(client, 'document.readyState'))

  const appHtmlLength = await evaluate(
    client,
    'document.getElementById("app")?.innerHTML.length ?? 0',
  )
  line('#app 内容长度', appHtmlLength)
  const mounted = appHtmlLength > 0

  // 注意：宿主对象是 COM 代理，其属性**不可枚举**（getOwnPropertyNames 取不到），
  // 只能逐个按下标访问判断存在性。访问不存在的域会抛异常，故逐个 try 包住。
  const registeredDomains = await evaluate(
    client,
    `${JSON.stringify(EXPECTED_DOMAINS)}.filter(function (name) {
       try { return !!window.chrome.webview.hostObjects[name] } catch (e) { return false }
     }).join(',')`,
  )
  line('已注册域', registeredDomains || '(无)')
  const registeredList = (registeredDomains || '').split(',').filter(Boolean)
  const domainsOk = EXPECTED_DOMAINS.every((name) => registeredList.includes(name))

  console.log('\n=== 3) shell 域 ping 往返 ===')
  let pingPayload = null
  let pingError = null

  try {
    const raw = await evaluate(
      client,
      'window.chrome.webview.hostObjects.shell.Ping("verify-from-cdp")',
    )
    pingPayload = JSON.parse(raw)
    line('应答', pingPayload?.data?.reply ?? raw)
  } catch (error) {
    pingError = error.message
    line('错误', pingError)
  }

  const hostInfoRaw = await evaluate(
    client,
    'window.chrome.webview.hostObjects.shell.GetHostInfo()',
  )
  if (hostInfoRaw) {
    const payload = JSON.parse(hostInfoRaw)
    const info = payload?.data ?? payload
    console.log('\n=== 宿主信息 ===')
    for (const [key, value] of Object.entries(info)) {
      line(key, value)
    }
  }

  console.log('\n=== 4) 事件回推闭环 ===')
  let eventEcho = null
  let eventError = null

  try {
    const raw = await evaluate(
      client,
      `new Promise(function (resolve) {
         var wv = window.chrome.webview;
         function onMessage(e) {
           if (e.data && e.data.name === 'route.synced') {
             wv.removeEventListener('message', onMessage);
             resolve(JSON.stringify(e.data));
           }
         }
         wv.addEventListener('message', onMessage);
         wv.postMessage({ name: 'route.changed', payload: { path: '/bridge' } });
         setTimeout(function () {
           wv.removeEventListener('message', onMessage);
           resolve('__timeout__');
         }, 3000);
       })`,
    )

    if (raw === '__timeout__') {
      line('结果', '✗ 3 秒内未收到 route.synced（通道未打通）')
    } else {
      eventEcho = JSON.parse(raw)
      line('收到事件', eventEcho.name)
      line('负载    ', JSON.stringify(eventEcho.payload))
    }
  } catch (error) {
    eventError = error.message
    line('错误', eventError)
  }

  console.log('\n=== 5) file / native 域方法抽样（只读，不产生副作用） ===')
  const samples = [
    {
      label: 'file.GetSpecialFolder("temp")',
      expression: 'window.chrome.webview.hostObjects.file.GetSpecialFolder("temp")',
    },
    {
      label: 'file.Exists("C:\\\\Windows")',
      expression: 'window.chrome.webview.hostObjects.file.Exists("C:\\\\Windows")',
    },
    {
      label: 'native.ReadClipboardText()',
      expression: 'window.chrome.webview.hostObjects.native.ReadClipboardText()',
    },
    {
      label: 'native.GetHotkeys()',
      expression: 'window.chrome.webview.hostObjects.native.GetHotkeys()',
    },
  ]

  let samplesOk = true
  for (const sample of samples) {
    try {
      const raw = await evaluate(client, sample.expression)
      const parsed = JSON.parse(raw)
      if (parsed?.ok) {
        line(sample.label, `✓ ${JSON.stringify(parsed.data)}`)
      } else {
        line(sample.label, `✗ ${parsed?.code}: ${parsed?.message}`)
        samplesOk = false
      }
    } catch (error) {
      line(sample.label, `✗ ${error.message}`)
      samplesOk = false
    }
  }

  client.close()

  console.log('\n=== 结论 ===')
  const checks = [
    ['入口形态可识别', entry.ok],
    ['Vue 已挂载', mounted],
    [`三个桥接域已注册（${EXPECTED_DOMAINS.join('/')}）`, domainsOk],
    ['ping 往返成功', pingPayload?.ok === true && typeof pingPayload?.data?.reply === 'string'],
    ['事件回推闭环成功', eventEcho?.name === 'route.synced'],
    ['file / native 域方法可用', samplesOk],
  ]
  for (const [name, ok] of checks) {
    console.log(`  ${ok ? '✓' : '✗'} ${name}`)
  }

  const allPassed = checks.every(([, ok]) => ok)
  console.log(`\n${allPassed ? '✅ 运行时验收通过' : '❌ 存在未通过项'}\n`)
  process.exit(allPassed ? 0 : 1)
}

main().catch((error) => {
  console.error('验证脚本异常：', error.message)
  process.exit(1)
})
