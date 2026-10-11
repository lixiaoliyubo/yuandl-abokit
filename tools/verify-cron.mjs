/**
 * Cron 表达式解析页面 —— 端到端验收（CDP 驱动真实 UI）
 * ----------------------------------------------------------------------------
 * 算法层已由 `test-cron.mjs` 与旧 C# 做过比对（32 组基准 + 55 组格式电池），
 * 这里只验页面接线：输入即解析、含秒开关、格式串、错误提示、复制/清空。
 *
 * 前置：Yuandl.DevTools.exe --webview2-debug-port=9222
 * 运行：node tools/verify-cron.mjs 9222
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

async function main() {
  console.log(`\n=== 连接 CDP（端口 ${port}） ===`)

  const targets = await (await fetch(`${baseUrl}/json/list`)).json()
  const page = targets.find((t) => t.type === 'page')
  if (!page) {
    console.error('✗ 未找到 page 目标')
    process.exit(1)
  }
  const client = await connectCdp(page.webSocketDebuggerUrl)

  await evaluate(client, `location.hash = '#/encoding/cron'; 'ok'`)
  await sleep(300)
  await evaluate(client, `location.reload(); 'ok'`)
  await sleep(2200)

  const mounted = await evaluate(client, `!!document.querySelector('.cron-parser')`)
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
       window.__cron = {
         root() { return document.querySelector('.cron-parser') },
         expressionInput() { return this.root().querySelector('.block .el-input__inner') },
         formatInput() { return this.root().querySelector('.format-input .el-input__inner') },
         setExpression(text) { setValue(this.expressionInput(), text); return 'ok' },
         setFormat(text) { setValue(this.formatInput(), text); return 'ok' },
         toggleSeconds() {
           var el = this.root().querySelector('.options .el-switch')
           if (!el) return 'no-switch'
           el.click()
           return 'ok'
         },
         secondsOn() {
           var el = this.root().querySelector('.options .el-switch')
           return !!el && el.classList.contains('is-checked')
         },
         blockArea(index) {
           var areas = this.root().querySelectorAll('.block textarea')
           return areas[index] || null
         },
         description() { return this.blockArea(0) ? this.blockArea(0).value : '' },
         output() { return this.blockArea(1) ? this.blockArea(1).value : '' },
         alertText() {
           var a = this.root().querySelector('.el-alert .el-alert__description')
           return a ? a.textContent.trim() : ''
         },
         alertTitle() {
           var a = this.root().querySelector('.el-alert .el-alert__title')
           return a ? a.textContent.trim() : ''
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

  console.log('\n=== 1) 默认：`* * * * * *`（含秒）===')
  await sleep(400)
  check('含秒开关默认打开', await evaluate(client, `__cron.secondsOn()`), true)
  check('表达式默认值', await evaluate(client, `__cron.expressionInput().value`), '* * * * * *')
  check('输出格式默认值', await evaluate(client, `__cron.formatInput().value`), 'yyyy-MM-dd ddd HH:mm:ss')
  {
    const desc = await evaluate(client, `__cron.description()`)
    const out = normalize(await evaluate(client, `__cron.output()`))
    check('描述已生成（每秒）', desc, '每秒')
    check('输出 5 行', out.split('\n').filter(Boolean).length, 5)
    check('输出含中文星期', /周[一二三四五六日]/.test(out), true)
    check('无错误提示', await evaluate(client, `__cron.alertText()`), '')
  }

  console.log('\n=== 2) 换成工作日 9 点（输入即解析）===')
  await evaluate(client, `__cron.setExpression('0 0 9 * * MON-FRI')`)
  await sleep(400)
  {
    const out = normalize(await evaluate(client, `__cron.output()`))
    check('输出 5 行', out.split('\n').filter(Boolean).length, 5)
    check('只落在工作日', /周[一二三四五]/.test(out) && !/周六|周日/.test(out), true)
    check('无错误提示', await evaluate(client, `__cron.alertText()`), '')
  }

  console.log('\n=== 3) 关掉含秒模式 → 6 段表达式应报错 ===')
  await evaluate(client, `__cron.toggleSeconds()`)
  await sleep(400)
  check('含秒开关已关', await evaluate(client, `__cron.secondsOn()`), false)
  check('出现错误提示', (await evaluate(client, `__cron.alertText()`)).length > 0, true)
  check('输出被清空', await evaluate(client, `__cron.output()`), '')

  console.log('\n=== 4) 改成 5 段表达式 → 恢复 ===')
  await evaluate(client, `__cron.setExpression('0 9 * * 1')`)
  await sleep(400)
  check('无错误提示', await evaluate(client, `__cron.alertText()`), '')
  {
    const out = normalize(await evaluate(client, `__cron.output()`))
    check('输出 5 行', out.split('\n').filter(Boolean).length, 5)
    check('只在周一', /^.*周一 /m.test(out), true)
  }

  console.log('\n=== 5) 改输出格式为 `yyyy/MM/dd` ===')
  await evaluate(client, `__cron.setFormat('yyyy/MM/dd')`)
  await sleep(400)
  check('输出使用斜杠分隔', /^\d{4}\/\d{2}\/\d{2}$/m.test(normalize(await evaluate(client, `__cron.output()`))), true)

  console.log('\n=== 6) 改回含秒 + 非法格式说明符 `U` → 报"格式无效" ===')
  await evaluate(client, `__cron.toggleSeconds()`)
  await sleep(300)
  await evaluate(client, `__cron.setFormat('U')`)
  await sleep(400)
  check('提示标题为格式无效', await evaluate(client, `__cron.alertTitle()`), '输出日期时间格式无效')
  check('输出被清空', await evaluate(client, `__cron.output()`), '')

  console.log('\n=== 7) 非法 cron 表达式 → 提示为"无法解析"（与格式错误区分）===')
  await evaluate(client, `__cron.setFormat('yyyy-MM-dd HH:mm:ss')`)
  await sleep(200)
  await evaluate(client, `__cron.setExpression('99 99 99 * * *')`)
  await sleep(400)
  check('提示标题为无法解析', await evaluate(client, `__cron.alertTitle()`), '无法解析该 Cron 表达式')

  console.log('\n=== 8) 清空 ===')
  check('点击「清空」', await evaluate(client, `__cron.click('清空')`), 'ok')
  await sleep(300)
  check('表达式已清空', await evaluate(client, `__cron.expressionInput().value`), '')
  check('输出已清空', await evaluate(client, `__cron.output()`), '')

  client.close()

  console.log('\n=== 结论 ===')
  if (failures.length === 0) {
    console.log(`\n✅ Cron 表达式解析页面端到端验收通过（${passed} 项）\n`)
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
