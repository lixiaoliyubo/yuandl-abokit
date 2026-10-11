/**
 * JWT 解密/加密页面 —— 端到端验收（CDP 驱动真实 UI）
 * ----------------------------------------------------------------------------
 * 算法层已由 `test-jwt.mjs` 与旧 C# 做过比对（含与真 .NET 互验），
 * 这里只验页面接线：输入即解析、彩色分段、密钥长度提示、校验/创建按钮。
 *
 * 前置：Yuandl.DevTools.exe --webview2-debug-port=9222
 * 运行：node tools/verify-jwt.mjs 9222
 */

const port = process.argv[2] ?? '9222'
const baseUrl = `http://127.0.0.1:${port}`

/** 37 字节，够 HS256 用 */
const LONG_SECRET = 'a-256-bit-secret-that-is-long-enough!!'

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

const sleep = (ms) => new Promise((r) => setTimeout(r, ms))

let passed = 0
const failures = []

function check(name, actual, expected) {
  if (actual === expected) {
    passed += 1
  } else {
    const brief = (v) => (typeof v === 'string' ? JSON.stringify(v.slice(0, 200)) : JSON.stringify(v))
    failures.push(`${name}\n     期望: ${brief(expected)}\n     实际: ${brief(actual)}`)
  }
}

async function main() {
  console.log(`\n=== 连接 CDP（端口 ${port}） ===`)

  const targets = await (await fetch(`${baseUrl}/json/list`)).json()
  const page = targets.find((t) => t.type === 'page')
  if (!page) {
    console.error('✗ 未找到 page 目标')
    process.exit(1)
  }
  const client = await connectCdp(page.webSocketDebuggerUrl)

  await evaluate(client, `location.hash = '#/encoding/jwt'; 'ok'`)
  await sleep(300)
  await evaluate(client, `location.reload(); 'ok'`)
  await sleep(2200)

  const mounted = await evaluate(client, `!!document.querySelector('.jwt-check')`)
  console.log(`\n=== 页面挂载：${mounted ? '成功' : '失败'} ===`)
  if (!mounted) {
    console.error('✗ 页面未渲染')
    process.exit(1)
  }

  await evaluate(
    client,
    `(function () {
       function setValue(el, text) {
         var proto = el.tagName === 'TEXTAREA' ? HTMLTextAreaElement : HTMLInputElement
         Object.getOwnPropertyDescriptor(proto.prototype, 'value').set.call(el, text)
         el.dispatchEvent(new Event('input', { bubbles: true }))
       }
       window.__jwt = {
         root() { return document.querySelector('.jwt-check') },
         tokenArea() { return this.root().querySelector('.panes .pane:nth-child(1) textarea') },
         headerArea() { return this.root().querySelector('.right .pane:nth-child(1) textarea') },
         payloadArea() { return this.root().querySelector('.right .pane:nth-child(2) textarea') },
         secretArea() { return this.root().querySelector('.right .pane:nth-child(3) textarea') },
         setToken(text) { setValue(this.tokenArea(), text); return 'ok' },
         setPayload(text) { setValue(this.payloadArea(), text); return 'ok' },
         setSecret(text) { setValue(this.secretArea(), text); return 'ok' },
         token() { return this.tokenArea().value },
         header() { return this.headerArea().value },
         payload() { return this.payloadArea().value },
         segments() {
           var list = this.root().querySelectorAll('.segments .segment')
           return Array.prototype.map.call(list, function (s) { return s.textContent })
         },
         alerts() {
           var list = this.root().querySelectorAll('.el-alert')
           return Array.prototype.map.call(list, function (a) {
             var t = a.querySelector('.el-alert__title')
             var d = a.querySelector('.el-alert__description')
             return { title: t ? t.textContent.trim() : '', description: d ? d.textContent.trim() : '' }
           })
         },
         alert(title) {
           var list = this.alerts()
           for (var i = 0; i < list.length; i++) if (list[i].title === title) return list[i]
           return null
         },
         click(label) {
           var list = this.root().querySelectorAll('.el-button')
           for (var i = 0; i < list.length; i++) {
             if (list[i].textContent.trim() === label) { list[i].click(); return 'ok' }
           }
           return 'no-button:' + label
         }
       }
       return 'ok'
     })()`,
  )

  console.log('\n=== 1) 默认令牌：输入即解析 ===')
  await sleep(400)
  {
    const header = await evaluate(client, `__jwt.header()`)
    check('头部已解析出 alg', header.includes('"alg": "HS256"'), true)
    // ⚠️ <textarea> 会把 CRLF 规范化成 LF（HTML 规范），所以这里只能验"多行缩进"，
    //    真正的 CRLF 由 test-jwt.mjs 对着预言机基准逐字节断言
    check('头部为多行缩进格式', header.split('\n').length >= 3 && header.includes('  "alg"'), true)
    const payload = await evaluate(client, `__jwt.payload()`)
    check('负载含 sub', payload.includes('"sub": "1234567890"'), true)

    const segments = await evaluate(client, `__jwt.segments()`)
    check('彩色分段为 3 段', segments.length, 3)
  }

  console.log('\n=== 2) 默认密钥太短 → 提示条出现 ===')
  {
    const alert = await evaluate(client, `__jwt.alert('密钥长度不足')`)
    check('出现密钥长度提示', alert !== null, true)
    check('提示里写明 32 字节要求', String(alert?.description ?? '').includes('32 字节'), true)
  }

  console.log('\n=== 3) 用短密钥校验默认令牌 → 报无效（与旧版一致）===')
  await evaluate(client, `__jwt.click('校验')`)
  await sleep(400)
  {
    const alert = await evaluate(client, `__jwt.alert('友情提示')`)
    check('提示已出现', alert !== null, true)
    check('文案为"签名无效"', String(alert?.description ?? '').includes('签名无效'), true)
  }

  console.log('\n=== 4) 换成够长的密钥 → 创建Token → 校验应通过 ===')
  await evaluate(client, `__jwt.setSecret(${JSON.stringify(LONG_SECRET)})`)
  await sleep(300)
  check('密钥提示消失', await evaluate(client, `__jwt.alert('密钥长度不足')`), null)

  await evaluate(client, `__jwt.setPayload('{ "sub": "1234567890", "role": "admin" }')`)
  await sleep(200)
  check('点击「创建Token」', await evaluate(client, `__jwt.click('创建Token')`), 'ok')
  await sleep(600)
  {
    const token = await evaluate(client, `__jwt.token()`)
    check('令牌为 3 段', token.split('.').length, 3)
    check('令牌头部为 HS256', JSON.parse(atob(token.split('.')[0].replace(/-/g, '+').replace(/_/g, '/'))).alg, 'HS256')
    const payload = JSON.parse(atob(token.split('.')[1].replace(/-/g, '+').replace(/_/g, '/')))
    check('负载保留 sub', payload.sub, '1234567890')
    check('负载带上了 exp', typeof payload.exp, 'number')
    check('创建后头部框同步刷新', (await evaluate(client, `__jwt.header()`)).includes('"alg": "HS256"'), true)
  }

  await evaluate(client, `__jwt.click('校验')`)
  await sleep(400)
  {
    const alert = await evaluate(client, `__jwt.alert('友情提示')`)
    check('文案为"签名有效"', String(alert?.description ?? '').includes('签名有效'), true)
    check('算法为 HS256', String(alert?.description ?? '').includes('HS256'), true)
  }

  console.log('\n=== 5) 改掉签名末位 → 签名应失效（负载保持原样，避免连带解析失败）===')
  {
    const token = await evaluate(client, `__jwt.token()`)
    const parts = token.split('.')
    const last = parts[2].slice(-1)
    const tampered = `${parts[0]}.${parts[1]}.${parts[2].slice(0, -1)}${last === 'A' ? 'B' : 'A'}`
    await evaluate(client, `__jwt.setToken(${JSON.stringify(tampered)})`)
    await sleep(300)
    await evaluate(client, `__jwt.click('校验')`)
    await sleep(400)
    const alert = await evaluate(client, `__jwt.alert('友情提示')`)
    check('签名不匹配', String(alert?.description ?? '').includes('签名不匹配'), true)
  }

  console.log('\n=== 6) 负载不是合法 JSON → 不生成 ===')
  await evaluate(client, `__jwt.setToken(${JSON.stringify('a.b.c')})`)
  await sleep(200)
  await evaluate(client, `__jwt.setPayload('这不是 JSON')`)
  await sleep(200)
  check('点击「创建Token」', await evaluate(client, `__jwt.click('创建Token')`), 'ok')
  await sleep(500)
  check('令牌未被改动', await evaluate(client, `__jwt.token()`), 'a.b.c')

  console.log('\n=== 7) 清空 ===')
  await evaluate(client, `__jwt.setToken('abc.def.ghi')`)
  await sleep(300)
  check('点击「清空」', await evaluate(client, `__jwt.click('清空')`), 'ok')
  await sleep(300)
  check('令牌已清空', await evaluate(client, `__jwt.token()`), '')

  client.close()

  console.log('\n=== 结论 ===')
  if (failures.length === 0) {
    console.log(`\n✅ JWT 解密/加密页面端到端验收通过（${passed} 项）\n`)
    process.exit(0)
  }
  console.log(`\n❌ ${passed} 项通过，${failures.length} 项失败\n`)
  for (const item of failures) {
    console.log(`  • ${item}`)
  }
  console.log('')
  process.exit(1)
}

main().catch((error) => {
  console.error('验证脚本异常：', error.message)
  process.exit(1)
})
