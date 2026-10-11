/**
 * CSS 格式化页面 —— 端到端验收（CDP 驱动真实 UI）
 * ----------------------------------------------------------------------------
 * 算法层已由 `test-css-format.mjs` 与旧 C# 逐字节比对（312/312），
 * 这里只验**页面接线**：开关有没有真的传下去、按钮有没有走对分支。
 * 因此断言的是"可观察的性质"（注释没了 / 缩进是制表符 / 压缩成一行），
 * 而不是整段输出文本。
 *
 * 前置：Yuandl.DevTools.exe --webview2-debug-port=9222
 * 运行：node tools/verify-css-format.mjs 9222
 */

const port = process.argv[2] ?? '9222'
const baseUrl = `http://127.0.0.1:${port}`
const normalize = (text) => text.replace(/\r\n/g, '\n')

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
    const brief = (v) => (typeof v === 'string' ? JSON.stringify(v.slice(0, 160)) : JSON.stringify(v))
    failures.push(`${name}\n     期望: ${brief(expected)}\n     实际: ${brief(actual)}`)
  }
}

const CSS_WITH_COMMENT = `/* 注释 */
.a , .b { MARGIN: 0; COLOR: red; }
.c { padding: 8px; }`

async function main() {
  console.log(`\n=== 连接 CDP（端口 ${port}） ===`)

  const targets = await (await fetch(`${baseUrl}/json/list`)).json()
  const page = targets.find((t) => t.type === 'page')
  if (!page) {
    console.error('✗ 未找到 page 目标')
    process.exit(1)
  }
  const client = await connectCdp(page.webSocketDebuggerUrl)

  await evaluate(client, `location.hash = '#/dataformat/css'; 'ok'`)
  await sleep(300)
  await evaluate(client, `location.reload(); 'ok'`)
  await sleep(2000)

  const mounted = await evaluate(client, `!!document.querySelector('.css-format')`)
  console.log(`\n=== 页面挂载：${mounted ? '成功' : '失败'} ===`)
  if (!mounted) {
    console.error('✗ 页面未渲染')
    process.exit(1)
  }

  await evaluate(
    client,
    `(function () {
       window.__css = {
         inputArea() { return document.querySelector('.css-format .panes .pane:nth-child(1) textarea') },
         outputArea() { return document.querySelector('.css-format .panes .pane:nth-child(2) textarea') },
         setInput(text) {
           var el = this.inputArea()
           var setter = Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value').set
           setter.call(el, text)
           el.dispatchEvent(new Event('input', { bubbles: true }))
           return 'ok'
         },
         input() { return this.inputArea().value },
         output() { return this.outputArea().value },
         boxes() {
           return Array.prototype.slice.call(
             document.querySelectorAll('.css-format .options .el-checkbox'))
         },
         boxState() { return this.boxes().map(function (b) { return b.classList.contains('is-checked') }) },
         toggle(index) {
           var b = this.boxes()[index]
           if (!b) return 'no-box:' + index
           b.click()
           return 'ok'
         },
         click(label) {
           var list = document.querySelectorAll('.css-format .el-button')
           for (var i = 0; i < list.length; i++) {
             if (list[i].textContent.trim() === label) { list[i].click(); return 'ok' }
           }
           return 'no-button:' + label
         }
       }
       return 'ok'
     })()`,
  )

  console.log('\n=== 1) 默认开关状态（属性转小写开，其余关） ===')
  check('三个开关分别对应 删除注释/属性转小写/横向排列', await evaluate(client, `__css.boxes().length`), 3)
  check('默认状态 = [关, 开, 关]', await evaluate(client, `JSON.stringify(__css.boxState())`), '[false,true,false]')

  console.log('\n=== 2) 格式化：去空白 + 小写属性名 ===')
  await evaluate(client, `__css.setInput(${JSON.stringify(CSS_WITH_COMMENT)})`)
  await sleep(200)
  check('点击「格式化」', await evaluate(client, `__css.click('格式化')`), 'ok')
  await sleep(300)
  {
    const text = normalize(await evaluate(client, `__css.output()`))
    check('属性名已转小写', text.includes('margin:0') && !text.includes('MARGIN'), true)
    check('选择器逗号已规整', text.includes('.a,.b'), true)
    check('按块换行（含制表符缩进）', text.includes('\n\t'), true)
    check('注释保留（未勾选删除注释）', text.includes('/*'), true)
  }

  console.log('\n=== 3) 勾选「删除注释」再格式化 ===')
  await evaluate(client, `__css.toggle(0)`)
  await sleep(150)
  check('开关已勾选', await evaluate(client, `__css.boxState()[0]`), true)
  await evaluate(client, `__css.click('格式化')`)
  await sleep(300)
  check('注释已移除', (await evaluate(client, `__css.output()`)).includes('/*'), false)

  console.log('\n=== 4) 取消「属性转小写」 ===')
  await evaluate(client, `__css.toggle(1)`)
  await sleep(150)
  await evaluate(client, `__css.click('格式化')`)
  await sleep(300)
  check(
    '属性名保持大写',
    (await evaluate(client, `__css.output()`)).includes('MARGIN'),
    true,
  )

  console.log('\n=== 5) 「横向排列」===')
  await evaluate(client, `__css.toggle(2)`)
  await sleep(150)
  await evaluate(client, `__css.click('格式化')`)
  await sleep(300)
  {
    const text = normalize(await evaluate(client, `__css.output()`))
    // 横向排列会去掉所有换行与制表符，只在 `}` 后补换行
    check('没有制表符', text.includes('\t'), false)
    check('每条规则占一行', text.split('\n').filter((line) => line.trim()).length >= 2, true)
  }

  console.log('\n=== 6) 压缩 / 完全压缩 ===')
  await evaluate(client, `__css.click('压缩')`)
  await sleep(300)
  {
    const text = normalize(await evaluate(client, `__css.output()`))
    check('压缩后无多余空白', /\s{2,}/.test(text), false)
    check('压缩后保留结构', text.includes('{') && text.includes('}'), true)
  }
  await evaluate(client, `__css.click('完全压缩')`)
  await sleep(300)
  {
    const text = normalize(await evaluate(client, `__css.output()`))
    check('完全压缩后首尾无空白', text, text.trim())
    check('完全压缩后不含注释', text.includes('/*'), false)
  }

  console.log('\n=== 7) 示例 / 清空 ===')
  await evaluate(client, `__css.click('清空')`)
  await sleep(200)
  check('输入已清空', await evaluate(client, `__css.input()`), '')
  check('输出已清空', await evaluate(client, `__css.output()`), '')

  check('点击「示例」', await evaluate(client, `__css.click('示例')`), 'ok')
  await sleep(250)
  check('示例已填入', (await evaluate(client, `__css.input()`)).includes('.card'), true)
  await evaluate(client, `__css.click('格式化')`)
  await sleep(300)
  check('示例可正常格式化', (await evaluate(client, `__css.output()`)).length > 0, true)

  client.close()

  console.log('\n=== 结论 ===')
  if (failures.length === 0) {
    console.log(`\n✅ CSS 格式化页面端到端验收通过（${passed} 项）\n`)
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
