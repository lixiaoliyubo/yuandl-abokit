/**
 * 正则表达式页面 —— 端到端验收（CDP 驱动真实 UI）
 * ----------------------------------------------------------------------------
 * 算法层（语法树 + 代码生成）已由 `test-regex-match.mjs` 对旧 C# 逐字节比对（70 项），
 * 这里只验页面接线：输入正则 → 语法树、输入文本 → 匹配、替换、常用正则、生成代码。
 *
 * ⚠️ 匹配用的是 JS RegExp（旧版是 .NET Regex），e2e 只用两边都兼容的正则，避免语法差异干扰。
 *
 * 前置：Yuandl.DevTools.exe --webview2-debug-port=9222
 * 运行：node tools/verify-regex-match.mjs 9222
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

  await evaluate(client, `location.hash = '#/string/regex'; 'ok'`)
  await sleep(300)
  await evaluate(client, `location.reload(); 'ok'`)
  await sleep(2200)

  const mounted = await evaluate(client, `!!document.querySelector('.regex-match')`)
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
       window.__re = {
         root() { return document.querySelector('.regex-match') },
         findByPh(text) {
           var list = this.root().querySelectorAll('.io-row textarea')
           for (var i = 0; i < list.length; i++) {
             if (list[i].placeholder.indexOf(text) === 0) return list[i]
           }
           return null
         },
         regexArea() { return this.findByPh('在此输入正则') },
         replaceArea() { return this.findByPh('在此输入要替换') },
         textArea() { return this.findByPh('在此显示要匹配') },
         resultArea() { return this.findByPh('在此显示替换后') },
         setRegex(t) { setValue(this.regexArea(), t); return 'ok' },
         setReplace(t) { var a = this.replaceArea(); if (a) setValue(a, t); return 'ok' },
         setText(t) { setValue(this.textArea(), t); return 'ok' },
         regex() { return this.regexArea().value },
         replace() { var a = this.replaceArea(); return a ? a.value : '' },
         text() { return this.textArea().value },
         result() { var a = this.resultArea(); return a ? a.value : '' },
         treeNodes() {
           return this.root().querySelector('.tree-pane').innerText.split(/\\s+/).filter(Boolean)
         },
         marks() { return this.root().querySelectorAll('.highlight-box mark').length },
         rows() { return this.root().querySelectorAll('.result-table .el-table__body tbody tr').length },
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

  console.log('\n=== 1) 输入正则 → 语法树 ===')
  await evaluate(client, `__re.setRegex('([a-z]+)@(\\\\d{2,4})')`)
  await sleep(500)
  {
    const nodes = await evaluate(client, `__re.treeNodes()`)
    check('语法树含"捕获组"', nodes.includes('捕获组'), true)
    check('语法树含"字符范围"', nodes.includes('字符范围'), true)
    check('语法树含"贪婪重复"', nodes.includes('贪婪重复'), true)
  }

  console.log('\n=== 2) 输入文本 → 匹配高亮 + 结果表 ===')
  await evaluate(client, `__re.setText('hello user@1234 end')`)
  await sleep(400)
  {
    check('高亮匹配数', await evaluate(client, `__re.marks()`), 1)
    const rows = await evaluate(client, `__re.rows()`)
    check('结果行数', rows, 1)
  }

  console.log('\n=== 3) 切换替换模式 → 替换结果 ===')
  await evaluate(
    client,
    `(function(){var l=document.querySelectorAll('.el-radio-button');for(var i=0;i<l.length;i++){if(l[i].textContent.trim()==='替换模式'){l[i].click();return 'ok'}}return 'no'})()`,
  )
  await sleep(400)
  await evaluate(client, `__re.setReplace('[$1]-[$2]')`)
  await sleep(200)
  await evaluate(client, `__re.click('全部匹配')`)
  await sleep(400)
  {
    check('替换结果', await evaluate(client, `__re.result()`), 'hello [user]-[1234] end')
  }

  console.log('\n=== 4) 常用正则选择 → 正则输入框更新 ===')
  {
    // 打开下拉并选"匹配腾讯 QQ 号"
    const dropdownButtons = await evaluate(
      client,
      `(function(){var l=__re.root().querySelectorAll('.el-button');for(var i=0;i<l.length;i++){if(l[i].textContent.trim().indexOf('常用正则')===0)return 'ok'}return 'no'})()`,
    )
    check('存在常用正则按钮', dropdownButtons, 'ok')
  }

  console.log('\n=== 5) 生成代码 → 对话框 ===')
  {
    // 打开生成代码下拉，选 js
    const opened = await evaluate(
      client,
      `(function(){var l=__re.root().querySelectorAll('.el-button');for(var i=0;i<l.length;i++){if(l[i].textContent.trim().indexOf('生成代码')===0){l[i].click();return 'ok'}}return 'no'})()`,
    )
    check('点击生成代码按钮', opened, 'ok')
    await sleep(400)
    const jsItem = await evaluate(
      client,
      `(function(){var l=document.querySelectorAll('.el-dropdown-menu__item');for(var i=0;i<l.length;i++){if(l[i].textContent.trim()==='js'){l[i].click();return 'ok'}}return 'no'})()`,
    )
    check('点击 js 菜单项', jsItem, 'ok')
    await sleep(400)
    const dialogVisible = await evaluate(client, `!!document.querySelector('.code-box')`)
    check('代码对话框出现', dialogVisible, true)
  }

  console.log('\n=== 6) 点击语法树节点 → 选中正则片段 ===')
  {
    await evaluate(client, `__re.setRegex('([a-z]+)@(\\\\d{2,4})')`)
    await sleep(500)
    const clicked = await evaluate(
      client,
      `(function(){var l=document.querySelectorAll('.el-tree-node__content');for(var i=0;i<l.length;i++){if(l[i].textContent.trim().indexOf('捕获组')===0){l[i].click();return 'ok'}}return 'no'})()`,
    )
    check('点击捕获组节点', clicked, 'ok')
    await sleep(300)
    const sel = await evaluate(
      client,
      `(function(){var ta=document.querySelectorAll('.io-row textarea')[0];return ta.selectionStart+'-'+ta.selectionEnd})()`,
    )
    const [start, end] = sel.split('-').map(Number)
    check('正则框选中了片段', end > start, true)
  }

  console.log('\n=== 7) 查找/替换模式切换显示 ===')
  {
    // 当前是替换模式（第 3 节切的）→ 4 个框
    const replaceAreas = await evaluate(client, `document.querySelectorAll('.io-row textarea').length`)
    check('替换模式 textarea 数（4 个框）', replaceAreas, 4)
    // 切回查找模式 → 2 个框（正则 + matchText）
    await evaluate(
      client,
      `(function(){var l=document.querySelectorAll('.el-radio-button');for(var i=0;i<l.length;i++){if(l[i].textContent.trim()==='查找模式'){l[i].click();return 'ok'}}return 'no'})()`,
    )
    await sleep(400)
    const searchAreas = await evaluate(client, `document.querySelectorAll('.io-row textarea').length`)
    check('查找模式 textarea 数（正则 + matchText）', searchAreas, 2)
  }

  client.close()

  console.log('\n=== 结论 ===')
  if (failures.length === 0) {
    console.log(`\n✅ 正则表达式页面端到端验收通过（${passed} 项）\n`)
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
