/**
 * SQL 格式化页面 —— 端到端验收（CDP 驱动真实 UI）
 * ----------------------------------------------------------------------------
 * 算法层已由 `test-sql-format.mjs` 与旧 C# 做**结构等价**比对（798 组），
 * 这里只验页面接线：方言/缩进有没有真的传下去、方言不匹配时有没有报错、按钮与清空是否正常。
 *
 * 前置：Yuandl.DevTools.exe --webview2-debug-port=9222
 * 运行：node tools/verify-sql-format.mjs 9222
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
    const brief = (v) => (typeof v === 'string' ? JSON.stringify(v.slice(0, 200)) : JSON.stringify(v))
    failures.push(`${name}\n     期望: ${brief(expected)}\n     实际: ${brief(actual)}`)
  }
}

const SQL = `select u.id, u.name, o.total from users u join orders o on u.id = o.user_id where u.age > 18 order by o.total desc limit 10;`

/** MySQL 反引号标识符（在 PostgreSQL 方言下应当被拒） */
const MYSQL_QUOTED_SQL = 'select `id`, `name` from `users`'

async function main() {
  console.log(`\n=== 连接 CDP（端口 ${port}） ===`)

  const targets = await (await fetch(`${baseUrl}/json/list`)).json()
  const page = targets.find((t) => t.type === 'page')
  if (!page) {
    console.error('✗ 未找到 page 目标')
    process.exit(1)
  }
  const client = await connectCdp(page.webSocketDebuggerUrl)

  await evaluate(client, `location.hash = '#/dataformat/sql'; 'ok'`)
  await sleep(300)
  await evaluate(client, `location.reload(); 'ok'`)
  await sleep(2000)

  const mounted = await evaluate(client, `!!document.querySelector('.sql-format')`)
  console.log(`\n=== 页面挂载：${mounted ? '成功' : '失败'} ===`)
  if (!mounted) {
    console.error('✗ 页面未渲染')
    process.exit(1)
  }

  await evaluate(
    client,
    `(function () {
       window.__sql = {
         inputArea() { return document.querySelector('.sql-format .panes .pane:nth-child(1) textarea') },
         outputArea() { return document.querySelector('.sql-format .panes .pane:nth-child(2) textarea') },
         setInput(text) {
           var el = this.inputArea()
           var setter = Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value').set
           setter.call(el, text)
           el.dispatchEvent(new Event('input', { bubbles: true }))
           return 'ok'
         },
         input() { return this.inputArea().value },
         output() { return this.outputArea().value },
         pickDialect(text) {
           return new Promise(function (resolve) {
             var el = document.querySelector('.sql-format .options .el-select')
             if (!el) return resolve('no-select')
             var trigger = el.querySelector('.el-select__wrapper') ||
                           el.querySelector('.el-input__wrapper') || el
             trigger.click()
             setTimeout(function () {
               var poppers = Array.prototype.slice.call(
                 document.querySelectorAll('.el-select-dropdown')).filter(function (d) {
                   var p = d.closest('.el-popper')
                   var hidden = p && p.getAttribute('aria-hidden') === 'true'
                   return !hidden && d.offsetParent !== null
                 })
               var popper = poppers[poppers.length - 1]
               if (!popper) return resolve('no-popper')
               var items = popper.querySelectorAll('.el-select-dropdown__item')
               for (var i = 0; i < items.length; i++) {
                 if (items[i].textContent.trim() === text) { items[i].click(); return resolve('ok') }
               }
               resolve('no-item:' + text)
             }, 400)
           })
         },
         pickIndent(text) {
           var list = document.querySelectorAll('.sql-format .options .el-radio-button__inner')
           for (var i = 0; i < list.length; i++) {
             if (list[i].textContent.trim() === text) { list[i].click(); return 'ok' }
           }
           return 'no-radio:' + text
         },
         click(label) {
           var list = document.querySelectorAll('.sql-format .el-button')
           for (var i = 0; i < list.length; i++) {
             if (list[i].textContent.trim() === label) { list[i].click(); return 'ok' }
           }
           return 'no-button:' + label
         },
         alertText() {
           var a = document.querySelector('.sql-format .el-alert .el-alert__description')
           return a ? a.textContent.trim() : ''
         }
       }
       return 'ok'
     })()`,
  )

  console.log('\n=== 1) 默认：标准 SQL + 2 空格 ===')
  await evaluate(client, `__sql.setInput(${JSON.stringify(SQL)})`)
  await sleep(200)
  check('点击「格式化」', await evaluate(client, `__sql.click('格式化')`), 'ok')
  await sleep(400)
  {
    const text = normalize(await evaluate(client, `__sql.output()`))
    check('关键字已大写', text.startsWith('SELECT'), true)
    check('顶层子句各占一行', /^FROM$/m.test(text) && /^WHERE$/m.test(text), true)
    check('缩进为 2 个空格', /^ {2}u\.id,$/m.test(text), true)
    check('无错误提示', await evaluate(client, `__sql.alertText()`), '')
  }

  console.log('\n=== 2) 缩进切到 4 个空格 ===')
  await evaluate(client, `__sql.pickIndent('4 个空格')`)
  await sleep(200)
  await evaluate(client, `__sql.click('格式化')`)
  await sleep(400)
  check(
    '缩进为 4 个空格',
    /^ {4}u\.id,$/m.test(normalize(await evaluate(client, `__sql.output()`))),
    true,
  )

  console.log('\n=== 3) 缩进切到制表符 ===')
  await evaluate(client, `__sql.pickIndent('1 个制表符')`)
  await sleep(200)
  await evaluate(client, `__sql.click('格式化')`)
  await sleep(400)
  check(
    '缩进为制表符',
    /^\tu\.id,$/m.test(normalize(await evaluate(client, `__sql.output()`))),
    true,
  )

  console.log('\n=== 4) 换方言：MySQL 方言下反引号可用 ===')
  await evaluate(client, `__sql.pickIndent('2 个空格')`)
  await sleep(150)
  check('选 MySQL', await evaluate(client, `__sql.pickDialect('MySQL')`), 'ok')
  await sleep(250)
  await evaluate(client, `__sql.setInput(${JSON.stringify(MYSQL_QUOTED_SQL)})`)
  await sleep(200)
  await evaluate(client, `__sql.click('格式化')`)
  await sleep(400)
  {
    const text = normalize(await evaluate(client, `__sql.output()`))
    check('MySQL 反引号被保留', text.includes('`id`'), true)
    check('MySQL 下无错误', await evaluate(client, `__sql.alertText()`), '')
  }

  console.log('\n=== 5) 同一段 SQL 切到 PostgreSQL 方言应报错（新版会校验方言语法）===')
  check('选 PostgreSQL', await evaluate(client, `__sql.pickDialect('PostgreSQL')`), 'ok')
  await sleep(250)
  await evaluate(client, `__sql.click('格式化')`)
  await sleep(400)
  {
    const alert = await evaluate(client, `__sql.alertText()`)
    check('出现错误提示', alert.includes('解析失败') || alert.length > 0, true)
    check('输出被清空', await evaluate(client, `__sql.output()`), '')
  }

  console.log('\n=== 6) 回到合法 SQL 恢复 ===')
  await evaluate(client, `__sql.pickDialect('标准 SQL')`)
  await sleep(250)
  await evaluate(client, `__sql.setInput(${JSON.stringify(SQL)})`)
  await sleep(200)
  await evaluate(client, `__sql.click('格式化')`)
  await sleep(400)
  check('恢复正常输出', (await evaluate(client, `__sql.output()`)).length > 0, true)
  check('错误提示消失', await evaluate(client, `__sql.alertText()`), '')

  console.log('\n=== 7) 示例 / 清空 ===')
  await evaluate(client, `__sql.click('清空')`)
  await sleep(200)
  check('输入已清空', await evaluate(client, `__sql.input()`), '')
  check('输出已清空', await evaluate(client, `__sql.output()`), '')

  check('点击「示例」', await evaluate(client, `__sql.click('示例')`), 'ok')
  await sleep(250)
  check('示例已填入', (await evaluate(client, `__sql.input()`)).includes('orders'), true)
  await evaluate(client, `__sql.click('格式化')`)
  await sleep(400)
  check('示例可正常格式化', (await evaluate(client, `__sql.output()`)).startsWith('SELECT'), true)

  client.close()

  console.log('\n=== 结论 ===')
  if (failures.length === 0) {
    console.log(`\n✅ SQL 格式化页面端到端验收通过（${passed} 项）\n`)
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
