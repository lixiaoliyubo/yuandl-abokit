/**
 * 字符串工具页面 —— 端到端验收（CDP 驱动真实 UI）
 * ----------------------------------------------------------------------------
 * 算法层已由 `test-string-utils.mjs` 与旧 C# 做过逐字节比对（967 项），
 * 这里只验页面接线：输入即统计、转换按钮、备份语义、恢复、排序、分布框。
 *
 * 前置：Yuandl.DevTools.exe --webview2-debug-port=9222
 * 运行：node tools/verify-string-utils.mjs 9222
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
    failures.push(`${name}\n     期望: ${JSON.stringify(expected)}\n     实际: ${JSON.stringify(actual)}`)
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

  await evaluate(client, `location.hash = '#/string/utilities'; 'ok'`)
  await sleep(300)
  await evaluate(client, `location.reload(); 'ok'`)
  await sleep(2200)

  const mounted = await evaluate(client, `!!document.querySelector('.string-utils')`)
  console.log(`\n=== 页面挂载：${mounted ? '成功' : '失败'} ===`)
  if (!mounted) {
    console.error('✗ 页面未渲染')
    process.exit(1)
  }

  await evaluate(
    client,
    `(function () {
       function setValue(el, text) {
         Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value').set.call(el, text)
         el.dispatchEvent(new Event('input', { bubbles: true }))
       }
       window.__su = {
         root() { return document.querySelector('.string-utils') },
         input() { return this.root().querySelector('.text-input') },
         setInput(text) { setValue(this.input(), text); return 'ok' },
         value() { return this.input().value },
         click(label) {
           var list = this.root().querySelectorAll('.el-button')
           for (var i = 0; i < list.length; i++) {
             if (list[i].textContent.trim() === label) { list[i].click(); return 'ok' }
           }
           return 'no-button:' + label
         },
         stat(label) {
           var labels = this.root().querySelectorAll('.stats-grid .label')
           for (var i = 0; i < labels.length; i++) {
             if (labels[i].textContent.trim() === label) {
               return labels[i].nextElementSibling.textContent.trim()
             }
           }
           return 'no-stat:' + label
         },
         distBoxes() { return this.root().querySelectorAll('.dist-box') }
       }
       return 'ok'
     })()`,
  )

  console.log('\n=== 1) 输入即统计 ===')
  await evaluate(client, `__su.setInput('hello world')`)
  await sleep(300)
  {
    check('字符', await evaluate(client, `__su.stat('字符：')`), '11')
    check('单词', await evaluate(client, `__su.stat('单词：')`), '2')
    check('行', await evaluate(client, `__su.stat('行：')`), '1')
    check('字节', await evaluate(client, `__su.stat('字节：')`), '11')
  }

  console.log('\n=== 2) 大写转换 → 基于输入 ===')
  await evaluate(client, `__su.click('大写转换（UPPER CASE）')`)
  await sleep(200)
  check('大写结果', await evaluate(client, `__su.value()`), 'HELLO WORLD')

  console.log('\n=== 3) 备份语义：再点小写仍基于原始输入 ===')
  await evaluate(client, `__su.click('小写转换')`)
  await sleep(200)
  check('小写结果（基于原始输入）', await evaluate(client, `__su.value()`), 'hello world')

  console.log('\n=== 4) 驼峰 → 蛇形（连续转换都基于原始输入）===')
  await evaluate(client, `__su.click('驼峰式命名法转换（camelCase）')`)
  await sleep(200)
  check('驼峰结果', await evaluate(client, `__su.value()`), 'helloWorld')
  await evaluate(client, `__su.click('蛇形命名法转换（snake_case）')`)
  await sleep(200)
  check('蛇形结果（基于原始输入）', await evaluate(client, `__su.value()`), 'hello_world')

  console.log('\n=== 5) 恢复原始字符串 ===')
  await evaluate(client, `__su.click('原始字符串')`)
  await sleep(200)
  check('恢复结果', await evaluate(client, `__su.value()`), 'hello world')

  console.log('\n=== 6) 多行排序（LF 输入，按字母升序）===')
  await evaluate(client, `__su.setInput('banana\\napple\\ncherry')`)
  await sleep(200)
  await evaluate(client, `__su.click('按字母升序')`)
  await sleep(200)
  // ⚠️ 旧版用 `Split('\\r')` 处理 CRLF，会让 `\\n` 留在第二行起的行首，
  //    排序时 `\\n` 权重最小 → 带 `\\n` 前缀的行排最前，第一行（无前缀）排最后。
  //    这是旧版的既定行为，单测已对基准逐字节断言。
  check('升序结果（旧版 \n 前缀怪癖）', await evaluate(client, `__su.value()`), ['', 'apple', 'cherry', 'banana'].join('\n'))

  console.log('\n=== 7) 单词分布 / 字符分布框 ===')
  await evaluate(client, `__su.setInput('apple apple banana')`)
  await sleep(300)
  {
    const boxes = await evaluate(client, `(function(){var b=__su.distBoxes();return [b[0].value, b[1].value]})()`)
    check('单词分布', boxes[0], 'apple: 2\nbanana: 1\n')
    check('字符分布含空格替换符', boxes[1].includes('⎵: 2'), true)
  }

  console.log('\n=== 8) 清空后统计归零 ===')
  await evaluate(client, `__su.setInput('')`)
  await sleep(200)
  check('字符归零', await evaluate(client, `__su.stat('字符：')`), '0')

  client.close()

  console.log('\n=== 结论 ===')
  if (failures.length === 0) {
    console.log(`\n✅ 字符串工具页面端到端验收通过（${passed} 项）\n`)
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
