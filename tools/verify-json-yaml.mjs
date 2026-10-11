/**
 * JSON / YAML 互转页面 —— 端到端验收（CDP 驱动真实 UI）
 * ----------------------------------------------------------------------------
 * 三层分工：
 *   · `test-json-yaml.mjs` → 与旧 C# 实现的**语义**比对（差异白名单）
 *   · **本脚本**           → 页面接线 + **往返性质**
 *
 * 这里刻意不断言具体输出文本，而是断言**与实现无关的性质**：
 *   · JSON → YAML → 再把 YAML 解析回来，应当与原 JSON **深度相等**
 *     （这正是旧版做不到的：字符串 "100000"/"true" 会被写成裸数字/布尔而丢类型）
 *   · YAML → JSON → JSON.parse 回来，应当与原 YAML 解析结果相等
 *   · 缩进选项要真的改变输出的缩进宽度
 *
 * 前置：
 *   1) Yuandl.DevTools.exe --webview2-debug-port=9222
 *   2) node tools/verify-json-yaml.mjs 9222
 */

import { createRequire } from 'node:module'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

const here = dirname(fileURLToPath(import.meta.url))
const requireFromWeb = createRequire(join(here, '../Yuandl.Web/package.json'))
const yaml = requireFromWeb('js-yaml')

const port = process.argv[2] ?? '9222'
const baseUrl = `http://127.0.0.1:${port}`

const normalize = (text) => text.replace(/\r\n/g, '\n')

/* ------------------------------------------------------------------ */
/* CDP                                                                */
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

function check(name, actual, expected) {
  if (actual === expected) {
    passed += 1
  } else {
    const brief = (v) => (typeof v === 'string' ? JSON.stringify(v.slice(0, 200)) : JSON.stringify(v))
    failures.push(`${name}\n     期望: ${brief(expected)}\n     实际: ${brief(actual)}`)
  }
}

/** 与实现无关的深度相等（比 JSON.stringify 可靠：键顺序无关） */
function deepEqual(a, b) {
  if (a === b) return true
  if (typeof a !== typeof b || a === null || b === null) return false
  if (typeof a !== 'object') return false
  if (Array.isArray(a) !== Array.isArray(b)) return false
  if (Array.isArray(a)) {
    return a.length === b.length && a.every((item, i) => deepEqual(item, b[i]))
  }
  const keysA = Object.keys(a).sort()
  const keysB = Object.keys(b).sort()
  return keysA.length === keysB.length && keysA.every((k, i) => k === keysB[i] && deepEqual(a[k], b[k]))
}

/* ------------------------------------------------------------------ */
/* 夹具                                                                */
/* ------------------------------------------------------------------ */

const SAMPLE_JSON = JSON.stringify(
  {
    id: 1,
    name: '张三',
    age: 25,
    isActive: true,
    address: { city: '北京', zipCode: '100000' },
    hobbies: ['读书', '游泳'],
    mixed: { numStr: '123', boolStr: 'true', nullStr: 'null', tilde: '~', realNull: null },
  },
  null,
  2,
)

const SAMPLE_YAML = `name: 张三
age: 25
active: true
address:
  city: 北京
  nested:
    deep: 值
items:
  - 1
  - two
block: |
  line1
  line2
`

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

  await evaluate(client, `location.hash = '#/converters/json-yaml'; 'ok'`)
  await sleep(300)
  await evaluate(client, `location.reload(); 'ok'`)
  await sleep(2000)

  const mounted = await evaluate(client, `!!document.querySelector('.json-yaml')`)
  console.log(`\n=== 页面挂载：${mounted ? '成功' : '失败'} ===`)
  if (!mounted) {
    console.error('✗ 页面未渲染')
    process.exit(1)
  }

  await evaluate(
    client,
    `(function () {
       window.__jy = {
         inputArea() { return document.querySelector('.json-yaml .panes .pane:nth-child(1) textarea') },
         outputArea() { return document.querySelector('.json-yaml .panes .pane:nth-child(2) textarea') },
         setInput(text) {
           var el = this.inputArea()
           var setter = Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value').set
           setter.call(el, text)
           el.dispatchEvent(new Event('input', { bubbles: true }))
           return 'ok'
         },
         input() { return this.inputArea().value },
         output() { return this.outputArea().value },
         radio(text) {
           var list = document.querySelectorAll('.json-yaml .options .el-radio-button__inner')
           for (var i = 0; i < list.length; i++) {
             if (list[i].textContent.trim() === text) return list[i]
           }
           return null
         },
         pick(text) {
           var el = this.radio(text)
           if (!el) return 'no-radio:' + text
           el.click()
           return 'ok'
         },
         click(label) {
           var list = document.querySelectorAll('.json-yaml .el-button')
           for (var i = 0; i < list.length; i++) {
             if (list[i].textContent.trim() === label) { list[i].click(); return 'ok' }
           }
           return 'no-button:' + label
         },
         alertText() {
           var a = document.querySelector('.json-yaml .el-alert .el-alert__description')
           return a ? a.textContent.trim() : ''
         },
         activeDirection() {
           var list = document.querySelectorAll('.json-yaml .options .el-radio-button')
           for (var i = 0; i < 2; i++) {
             if (list[i] && list[i].classList.contains('is-active')) {
               return list[i].textContent.trim()
             }
           }
           return ''
         }
       }
       return 'ok'
     })()`,
  )

  /* -------------------- 1) 默认方向与缩进 -------------------- */

  console.log('\n=== 1) 默认状态 ===')
  check('默认方向为 JSON → YAML', await evaluate(client, `__jy.activeDirection()`), 'JSON → YAML')

  /* -------------------- 2) JSON → YAML 的往返性质 -------------------- */

  console.log('\n=== 2) JSON → YAML 往返不丢类型 ===')
  await evaluate(client, `__jy.setInput(${JSON.stringify(SAMPLE_JSON)})`)
  await sleep(300)
  {
    const text = await evaluate(client, `__jy.output()`)
    check('有输出', text.length > 0, true)

    const parsed = yaml.load(text, { schema: yaml.CORE_SCHEMA })
    check('往返后与原 JSON 深度相等（类型不丢）', deepEqual(parsed, JSON.parse(SAMPLE_JSON)), true)
    // 单独点一下最容易丢的那几个
    check('字符串 "100000" 仍是字符串', typeof parsed.address.zipCode, 'string')
    check('字符串 "123" 仍是字符串', typeof parsed.mixed.numStr, 'string')
    check('字符串 "true" 仍是字符串', typeof parsed.mixed.boolStr, 'string')
    check('字符串 "null" 仍是字符串', typeof parsed.mixed.nullStr, 'string')
    check('真 null 仍是 null', parsed.mixed.realNull, null)
    check(
      '缩进 2：嵌套键前有 2 个空格',
      text.split('\n').some((line) => /^ {2}city:/.test(line.replace(/\r$/, ''))),
      true,
    )
  }

  /* -------------------- 3) 缩进切到 4 -------------------- */

  console.log('\n=== 3) 缩进切到 4 个空格 ===')
  await evaluate(client, `__jy.pick('4 个空格')`)
  await sleep(300)
  {
    const text = await evaluate(client, `__jy.output()`)
    check(
      '缩进 4：嵌套键前有 4 个空格',
      text.split('\n').some((line) => /^ {4}city:/.test(line.replace(/\r$/, ''))),
      true,
    )
    check('往返仍深度相等', deepEqual(yaml.load(text, { schema: yaml.CORE_SCHEMA }), JSON.parse(SAMPLE_JSON)), true)
  }

  /* -------------------- 4) 切换方向 + 结果搬运 -------------------- */

  console.log('\n=== 4) 切到 YAML → JSON（应把输出搬到输入） ===')
  {
    const before = await evaluate(client, `__jy.output()`)
    check('点击 YAML → JSON', await evaluate(client, `__jy.pick('YAML → JSON')`), 'ok')
    await sleep(400)

    check('方向已切换', await evaluate(client, `__jy.activeDirection()`), 'YAML → JSON')
    check(
      '原输出被搬到输入框',
      normalize(await evaluate(client, `__jy.input()`)) === normalize(before),
      true,
    )

    const jsonText = await evaluate(client, `__jy.output()`)
    check(
      'YAML → JSON 的结果与原 JSON 深度相等',
      deepEqual(JSON.parse(jsonText), JSON.parse(SAMPLE_JSON)),
      true,
    )
  }

  /* -------------------- 5) 直接输入 YAML -------------------- */

  console.log('\n=== 5) 直接输入 YAML ===')
  await evaluate(client, `__jy.setInput(${JSON.stringify(SAMPLE_YAML)})`)
  await sleep(300)
  {
    const jsonText = await evaluate(client, `__jy.output()`)
    const parsed = JSON.parse(jsonText)
    check('解析为对象', typeof parsed, 'object')
    check('嵌套映射', parsed.address.nested.deep, '值')
    check('序列', deepEqual(parsed.items, [1, 'two']), true)
    check('块标量保留换行', parsed.block, 'line1\nline2\n')
    check('无错误提示', await evaluate(client, `__jy.alertText()`), '')
  }

  /* -------------------- 6) 缩进对 JSON 输出同样生效 -------------------- */

  console.log('\n=== 6) 缩进 4 对 JSON 输出生效 ===')
  await evaluate(client, `__jy.pick('4 个空格')`)
  await sleep(300)
  {
    const text = normalize(await evaluate(client, `__jy.output()`))
    check('JSON 缩进为 4', text.split('\n').some((line) => /^ {4}"age":/.test(line)), true)
  }
  await evaluate(client, `__jy.pick('2 个空格')`)
  await sleep(300)
  {
    const text = normalize(await evaluate(client, `__jy.output()`))
    check('JSON 缩进为 2', text.split('\n').some((line) => /^ {2}"age":/.test(line)), true)
  }

  /* -------------------- 7) 非法输入 -------------------- */

  console.log('\n=== 7) 非法输入 ===')
  // ⚠️ 必须显式切方向：上一步停在 YAML → JSON，而 `{ 这不是 JSON }` 恰好是
  //    合法的 YAML 流式映射（会解析成 {"这不是 JSON": null}），不切就会误判成"没报错"
  await evaluate(client, `__jy.pick('JSON → YAML')`)
  await sleep(300)
  await evaluate(client, `__jy.setInput('{ 这不是 JSON }')`)
  await sleep(300)
  {
    const alert = await evaluate(client, `__jy.alertText()`)
    check('出现错误提示', alert.includes('JSON'), true)
    check('输出被清空', await evaluate(client, `__jy.output()`), '')
  }

  await evaluate(client, `__jy.pick('YAML → JSON')`)
  await sleep(300)
  await evaluate(client, `__jy.setInput('a: [1, 2')`)
  await sleep(300)
  {
    const alert = await evaluate(client, `__jy.alertText()`)
    check('非法 YAML 也有提示', alert.includes('YAML'), true)
  }

  /* -------------------- 8) 清空 -------------------- */

  console.log('\n=== 8) 清空 ===')
  await evaluate(client, `__jy.click('清空')`)
  await sleep(250)
  check('输入已清空', await evaluate(client, `__jy.input()`), '')
  check('输出已清空', await evaluate(client, `__jy.output()`), '')
  check('错误提示消失', await evaluate(client, `__jy.alertText()`), '')

  /* -------------------- 9) 示例按钮 -------------------- */

  console.log('\n=== 9) 示例按钮 ===')
  check('点击「示例」', await evaluate(client, `__jy.click('示例')`), 'ok')
  await sleep(300)
  check('输入已填入示例', (await evaluate(client, `__jy.input()`)).includes('张三'), true)
  check('示例能正常转换', (await evaluate(client, `__jy.output()`)).length > 0, true)

  client.close()

  console.log('\n=== 结论 ===')
  if (failures.length === 0) {
    console.log(`\n✅ JSON / YAML 互转页面端到端验收通过（${passed} 项）\n`)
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
