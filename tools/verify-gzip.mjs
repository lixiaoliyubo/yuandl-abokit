/**
 * GZip 压缩/解压页面 —— 端到端验收（CDP 驱动真实 UI）
 * ----------------------------------------------------------------------------
 * 算法层已由 `test-gzip.mjs` 与旧 C# 做过双向互操作验证，
 * 这里只验页面接线：压缩/解压切换、压缩率标签、非法输入占位串、复制/清空。
 *
 * 前置：Yuandl.DevTools.exe --webview2-debug-port=9222
 * 运行：node tools/verify-gzip.mjs 9222
 */

const port = process.argv[2] ?? '9222'
const baseUrl = `http://127.0.0.1:${port}`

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

/** 与 `tools/oracle-gzip` 产出的一条基准一致（.NET 压缩的 Base64） */
const SAMPLE_TEXT = 'Hello, 源动力工具箱！\n第二行。\n'

async function main() {
  console.log(`\n=== 连接 CDP（端口 ${port}） ===`)

  const targets = await (await fetch(`${baseUrl}/json/list`)).json()
  const page = targets.find((t) => t.type === 'page')
  if (!page) {
    console.error('✗ 未找到 page 目标')
    process.exit(1)
  }
  const client = await connectCdp(page.webSocketDebuggerUrl)

  await evaluate(client, `location.hash = '#/encoding/gzip'; 'ok'`)
  await sleep(300)
  await evaluate(client, `location.reload(); 'ok'`)
  await sleep(2200)

  const mounted = await evaluate(client, `!!document.querySelector('.gzip-codec')`)
  console.log(`\n=== 页面挂载：${mounted ? '成功' : '失败'} ===`)
  if (!mounted) {
    console.error('✗ 页面未渲染')
    process.exit(1)
  }

  await evaluate(
    client,
    `(function () {
       window.__gz = {
         root() { return document.querySelector('.gzip-codec') },
         inputArea() { return this.root().querySelector('.panes .pane:nth-child(1) textarea') },
         outputArea() { return this.root().querySelector('.panes .pane:nth-child(2) textarea') },
         setInput(text) {
           var el = this.inputArea()
           Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value').set.call(el, text)
           el.dispatchEvent(new Event('input', { bubbles: true }))
           return 'ok'
         },
         input() { return this.inputArea().value },
         output() { return this.outputArea().value },
         pickMode(text) {
           var list = this.root().querySelectorAll('.options .el-radio-button__inner')
           for (var i = 0; i < list.length; i++) {
             if (list[i].textContent.trim() === text) { list[i].click(); return 'ok' }
           }
           return 'no-radio:' + text
         },
         ratioTag() {
           var tags = this.root().querySelectorAll('.panes .pane:nth-child(2) .el-tag')
           for (var i = 0; i < tags.length; i++) {
             if (/压缩率|体积变化/.test(tags[i].textContent)) return tags[i].textContent.trim()
           }
           return ''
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

  console.log('\n=== 1) 压缩模式 ===')
  await evaluate(client, `__gz.setInput(${JSON.stringify(SAMPLE_TEXT)})`)
  await sleep(400)
  {
    const out = await evaluate(client, `__gz.output()`)
    check('输出为 Base64 且是 gzip（H4sI 开头）', out.startsWith('H4sI'), true)
    check('输出非空', out.length > 0, true)
    check('显示压缩率', (await evaluate(client, `__gz.ratioTag()`)).startsWith('压缩率'), true)
  }

  console.log('\n=== 2) 切到解压缩模式 → 还原原文 ===')
  const base64 = await evaluate(client, `__gz.output()`)
  check('切到解压', await evaluate(client, `__gz.pickMode('解压缩')`), 'ok')
  await sleep(250)
  await evaluate(client, `__gz.setInput(${JSON.stringify(base64)})`)
  await sleep(400)
  check('解压还原原文', await evaluate(client, `__gz.output()`), SAMPLE_TEXT)
  check('显示体积变化', (await evaluate(client, `__gz.ratioTag()`)).startsWith('体积变化'), true)

  console.log('\n=== 3) 非法 Base64 → 占位串（与旧版一致）===')
  await evaluate(client, `__gz.setInput('这不是合法的Base64!!!')`)
  await sleep(400)
  check('返回占位串', await evaluate(client, `__gz.output()`), '<非法的GZip数据>')

  console.log('\n=== 4) 合法 Base64 但不是 gzip → 占位串 ===')
  await evaluate(client, `__gz.setInput('aGVsbG8=')`)
  await sleep(400)
  check('返回占位串', await evaluate(client, `__gz.output()`), '<非法的GZip数据>')

  console.log('\n=== 5) 清空 ===')
  check('点击「清空」', await evaluate(client, `__gz.click('清空')`), 'ok')
  await sleep(250)
  check('输入已清空', await evaluate(client, `__gz.input()`), '')
  check('输出已清空', await evaluate(client, `__gz.output()`), '')

  client.close()

  console.log('\n=== 结论 ===')
  if (failures.length === 0) {
    console.log(`\n✅ GZip 压缩/解压页面端到端验收通过（${passed} 项）\n`)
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
