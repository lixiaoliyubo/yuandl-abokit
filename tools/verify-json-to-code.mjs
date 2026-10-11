/**
 * JSON 转实体类页面 —— 端到端验收（CDP 驱动真实 UI）
 * ----------------------------------------------------------------------------
 * 三层分工：
 *   · `test-json-to-code.mjs`  → 生成逻辑与旧 C# 是否**逐字节**一致（含 CRLF）
 *   · `test-json-parser.mjs`   → 自研 JSON 解析器的正确性与报错
 *   · **本脚本**               → 页面接线：真的在界面上打字、选下拉、点「转换」，
 *                                再把输出框内容与**旧 C# 基准**比对
 *
 * 期望值直接取自 `tools/fixtures/json-to-code.reference.json`（旧实现跑出来的），
 * 而不是重算一遍 —— 这样才真正验证"页面交付的内容就是旧版会给出的内容"。
 *
 * ⚠️ 比对前会把换行统一成 `\n`：`<textarea>` 按 HTML 规范会把值里的 CRLF 规范化成 LF，
 *    这是**显示层**行为。真正的字符串（被复制/写文件的那个）仍带 CRLF，
 *    由 `test-json-to-code.mjs` 的逐字节比对保证。
 *
 * 前置：
 *   1) Yuandl.DevTools.exe --webview2-debug-port=9222
 *   2) node tools/verify-json-to-code.mjs 9222
 */

import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

const here = dirname(fileURLToPath(import.meta.url))
const fixtures = JSON.parse(readFileSync(join(here, 'fixtures/json-to-code.fixtures.json'), 'utf8'))
const reference = JSON.parse(readFileSync(join(here, 'fixtures/json-to-code.reference.json'), 'utf8'))

const port = process.argv[2] ?? '9222'
const baseUrl = `http://127.0.0.1:${port}`

const normalize = (text) => text.replace(/\r\n/g, '\n')

function fixtureOf(name) {
  const found = fixtures.find((item) => item.name === name)
  if (!found) {
    throw new Error(`夹具里没有 ${name}`)
  }
  return found
}

function expectedOf(name, languageEnum) {
  const record = reference.find((item) => item.fixture === name && item.language === languageEnum)
  if (!record) {
    throw new Error(`基准里没有 ${name} / ${languageEnum}`)
  }
  return record
}

/* ------------------------------------------------------------------ */
/* CDP 基础设施                                                        */
/* ------------------------------------------------------------------ */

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

/* ------------------------------------------------------------------ */
/* 断言                                                                */
/* ------------------------------------------------------------------ */

let passed = 0
const failures = []

function check(name, actual, expectedValue) {
  if (actual === expectedValue) {
    passed += 1
  } else {
    const brief = (v) =>
      typeof v === 'string' ? JSON.stringify(v.slice(0, 140)) : JSON.stringify(v)
    failures.push(`${name}\n     期望: ${brief(expectedValue)}\n     实际: ${brief(actual)}`)
  }
}

/* ------------------------------------------------------------------ */
/* 驱动一个夹具                                                        */
/* ------------------------------------------------------------------ */

/**
 * 把页面配置成指定夹具 + 语言，点转换，返回输出框内容。
 * 配置项必须显式设置 —— 否则会拿着上一轮的类名/命名空间去比对一个不同夹具的基准。
 */
async function runFixture(client, fixtureName, languageLabel) {
  const item = fixtureOf(fixtureName)

  await evaluate(client, `__jc.setOption(0, ${JSON.stringify(item.nameSpace)})`)
  await evaluate(client, `__jc.setOption(1, ${JSON.stringify(item.className)})`)
  await sleep(150)
  await evaluate(client, `__jc.pickLanguage(${JSON.stringify(languageLabel)})`)
  await sleep(250)
  await evaluate(client, `__jc.setInput(${JSON.stringify(item.json)})`)
  await sleep(150)
  await evaluate(client, `__jc.click('转换')`)
  await sleep(350)

  return evaluate(client, `__jc.output()`)
}

function checkFixture(client, fixtureName, languageLabel, languageEnum) {
  return runFixture(client, fixtureName, languageLabel).then((got) => {
    const want = expectedOf(fixtureName, languageEnum)
    check(
      `${fixtureName} → ${languageEnum} 与旧实现一致`,
      normalize(got),
      normalize(want.output),
    )
  })
}

/* ------------------------------------------------------------------ */
/* 主流程                                                              */
/* ------------------------------------------------------------------ */

async function main() {
  console.log(`\n=== 连接 CDP（端口 ${port}） ===`)

  const targets = await (await fetch(`${baseUrl}/json/list`)).json()
  const page = targets.find((t) => t.type === 'page')
  if (!page) {
    console.error('✗ 未找到 page 目标')
    process.exit(1)
  }
  const client = await connectCdp(page.webSocketDebuggerUrl)

  // 重载到确定初态（SPA 状态会跨脚本运行残留）
  await evaluate(client, `location.hash = '#/converters/json-to-code'; 'ok'`)
  await sleep(300)
  await evaluate(client, `location.reload(); 'ok'`)
  await sleep(2000)

  const mounted = await evaluate(client, `!!document.querySelector('.json-to-code')`)
  console.log(`\n=== 页面挂载：${mounted ? '成功' : '失败'} ===`)
  if (!mounted) {
    console.error('✗ 页面未渲染')
    process.exit(1)
  }

  await evaluate(
    client,
    `(function () {
       window.__jc = {
         optionInputs() {
           return Array.prototype.slice.call(
             document.querySelectorAll('.json-to-code .options .el-input input'))
         },
         setOption(index, text) {
           var el = this.optionInputs()[index]
           if (!el) return 'no-input:' + index
           var setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set
           setter.call(el, text)
           el.dispatchEvent(new Event('input', { bubbles: true }))
           return 'ok'
         },
         inputArea() { return document.querySelector('.json-to-code .panes .pane:nth-child(1) textarea') },
         outputArea() { return document.querySelector('.json-to-code .panes .pane:nth-child(2) textarea') },
         setInput(text) {
           var el = this.inputArea()
           var setter = Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value').set
           setter.call(el, text)
           el.dispatchEvent(new Event('input', { bubbles: true }))
           return 'ok'
         },
         output() { return this.outputArea().value },
         button(label) {
           var list = document.querySelectorAll('.json-to-code .el-button')
           for (var i = 0; i < list.length; i++) {
             if (list[i].textContent.trim() === label) return list[i]
           }
           return null
         },
         click(label) {
           var el = this.button(label)
           if (!el) return 'no-button:' + label
           el.click()
           return 'ok'
         },
         alertText() {
           var a = document.querySelector('.json-to-code .el-alert .el-alert__description')
           return a ? a.textContent.trim() : ''
         },
         pickLanguage(text) {
           return new Promise(function (resolve) {
             var el = document.querySelector('.json-to-code .options .el-select')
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
               resolve('no-item')
             }, 400)
           })
         }
       }
       return 'ok'
     })()`,
  )

  console.log('\n=== 1) 各语言的 demo 夹具 ===')
  check('选项输入框数量为 2（命名空间 / 类名）', await evaluate(client, `__jc.optionInputs().length`), 2)
  await checkFixture(client, 'demo', 'C#', 'CSharp')
  await checkFixture(client, 'demo', 'Java', 'Java')
  await checkFixture(client, 'demo', 'C++', 'Cpp')
  await checkFixture(client, 'demo', 'Go', 'Go')
  await checkFixture(client, 'demo', 'PHP', 'Php')
  await checkFixture(client, 'demo', 'TypeScript', 'TypeScript')
  await checkFixture(client, 'demo', 'XML', 'Xml')
  check('全程无错误提示', await evaluate(client, `__jc.alertText()`), '')

  console.log('\n=== 2) 关键字属性名（各语言前缀策略不同）===')
  await checkFixture(client, 'keywords', 'C#', 'CSharp')
  await checkFixture(client, 'keywords', 'Java', 'Java')
  await checkFixture(client, 'keywords', 'Go', 'Go')
  await checkFixture(client, 'keywords', 'TypeScript', 'TypeScript')

  console.log('\n=== 3) 数字原文（1.0 → double / 1e3 → int）===')
  await checkFixture(client, 'numbers', 'C#', 'CSharp')

  console.log('\n=== 4) 日期识别（ISO 语法边界）===')
  await checkFixture(client, 'dates', 'C#', 'CSharp')
  await checkFixture(client, 'dates-edge', 'C#', 'CSharp')
  await checkFixture(client, 'dates-edge2', 'Go', 'Go')

  console.log('\n=== 5) 整数样式键的顺序 + 重复键 ===')
  await checkFixture(client, 'integer-like-keys', 'C#', 'CSharp')
  await checkFixture(client, 'duplicate-keys', 'C#', 'CSharp')

  console.log('\n=== 6) 嵌套 / 空数组 / null / 空对象 ===')
  await checkFixture(client, 'nested', 'TypeScript', 'TypeScript')
  await checkFixture(client, 'empty-array', 'C#', 'CSharp')
  await checkFixture(client, 'nulls', 'C#', 'CSharp')
  await checkFixture(client, 'empty-object', 'C#', 'CSharp')

  console.log('\n=== 7) XML 专项（空元素写法 / 名称清洗 / 转义）===')
  await checkFixture(client, 'xml-special', 'XML', 'Xml')
  await checkFixture(client, 'empty-object', 'XML', 'Xml')
  await checkFixture(client, 'nulls', 'XML', 'Xml')
  await checkFixture(client, 'multiline-value', 'XML', 'Xml')

  console.log('\n=== 8) 「示例」按钮 ===')
  await evaluate(client, `__jc.click('清空')`)
  await sleep(200)
  check('点击「示例」', await evaluate(client, `__jc.click('示例')`), 'ok')
  await sleep(250)
  check(
    '输入框已填入示例',
    (await evaluate(client, `__jc.inputArea().value`)).includes('zhangsan@example.com'),
    true,
  )

  console.log('\n=== 9) 非法 JSON 应报错 ===')
  await evaluate(client, `__jc.setInput('{ not json }')`)
  await sleep(150)
  await evaluate(client, `__jc.click('转换')`)
  await sleep(300)
  check('出现错误提示', (await evaluate(client, `__jc.alertText()`)).length > 0, true)
  check('输出被清空', await evaluate(client, `__jc.output()`), '')

  console.log('\n=== 10) 根节点不是对象 ===')
  // 先切回 C#：上一步停在 XML，而 XML 本来就支持数组根
  await evaluate(client, `__jc.pickLanguage('C#')`)
  await sleep(250)
  await evaluate(client, `__jc.setInput('[1,2,3]')`)
  await sleep(150)
  await evaluate(client, `__jc.click('转换')`)
  await sleep(300)
  check(
    '提示根节点必须是对象',
    (await evaluate(client, `__jc.alertText()`)).includes('根节点必须是 JSON 对象'),
    true,
  )
  // 但 XML 支持数组根（与旧实现一致）
  await checkFixture(client, 'root-array', 'XML', 'Xml')

  console.log('\n=== 11) 清空 ===')
  await evaluate(client, `__jc.click('清空')`)
  await sleep(200)
  check('输入已清空', await evaluate(client, `__jc.inputArea().value`), '')
  check('输出已清空', await evaluate(client, `__jc.output()`), '')
  check('错误提示消失', await evaluate(client, `__jc.alertText()`), '')

  client.close()

  console.log('\n=== 结论 ===')
  if (failures.length === 0) {
    console.log(`\n✅ JSON 转实体类页面端到端验收通过（${passed} 项）\n`)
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
