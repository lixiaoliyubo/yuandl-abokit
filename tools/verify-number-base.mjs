/**
 * 数字进制转换页面 —— 端到端验收（CDP 驱动真实 UI）
 * ----------------------------------------------------------------------------
 * 与 `test-number-base.mjs`（纯算法单测）分工：
 *   · 单测回答"算法对不对"；
 *   · 本脚本回答"页面接对没有" —— 真的往页面输入框里打字、真的点开关、真的选下拉，
 *     再读回 DOM 上的结果。
 *
 * 期望值**不引用页面代码**：基础转换用 JS 引擎自带的 `BigInt#toString(radix)` 推算，
 * 分组格式化在本脚本里另写一份朴素实现。这样若两边同时写错，才是真的一致；
 * 若只把页面输出和自己比，等于没测。
 *
 * 前置：
 *   1) Yuandl.DevTools.exe --webview2-debug-port=9222
 *   2) node tools/verify-number-base.mjs 9222
 */

const port = process.argv[2] ?? '9222'
const baseUrl = `http://127.0.0.1:${port}`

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
/* 独立预期值（不引用被测代码）                                         */
/* ------------------------------------------------------------------ */

/** 从右往左每 size 位插一次分隔符 */
function group(digits, size, sep) {
  const parts = []
  for (let end = digits.length; end > 0; end -= size) {
    parts.unshift(digits.slice(Math.max(0, end - size), end))
  }
  return parts.join(sep)
}

function padBinary(digits) {
  let out = digits
  while (out.length % 4 !== 0) {
    out = `0${out}`
  }
  return out
}

/**
 * 基础模式期望值：十进制输入 → 四种进制的展示字符串。
 * 用原生 BigInt 做进制换算（JS 引擎自带，与被测代码无关）。
 */
function expectedBasic(decimalText, formatted) {
  const value = BigInt(decimalText)
  const hex = value.toString(16).toUpperCase()
  const oct = value.toString(8)
  const dec = value.toString(10)
  const bin = padBinary(value.toString(2))

  if (!formatted) {
    return { hex, oct, dec, bin }
  }
  // 十六/二进制每 4 位、十进制逗号每 3 位、八进制空格每 3 位（与迁移时固定的 zh-CN 区域一致）
  return {
    hex: group(hex, 4, ' '),
    oct: group(oct, 3, ' '),
    dec: group(dec, 3, ','),
    bin: group(bin, 4, ' '),
  }
}

/* ------------------------------------------------------------------ */
/* 断言                                                                */
/* ------------------------------------------------------------------ */

let passed = 0
const failures = []

function check(name, actual, expected) {
  if (actual === expected) {
    passed += 1
  } else {
    failures.push(`${name}\n     期望: ${JSON.stringify(expected)}\n     实际: ${JSON.stringify(actual)}`)
  }
}

/* ------------------------------------------------------------------ */
/* 主流程                                                              */
/* ------------------------------------------------------------------ */

async function main() {
  console.log(`\n=== 连接 CDP（端口 ${port}） ===`)

  const response = await fetch(`${baseUrl}/json/list`)
  const targets = await response.json()
  const page = targets.find((t) => t.type === 'page')
  if (!page) {
    console.error('✗ 未找到 page 目标')
    process.exit(1)
  }

  const client = await connectCdp(page.webSocketDebuggerUrl)

  // 进入目标页面 —— 先跳路由再**整页重载**，把上一次运行残留的开关/输入状态清干净，
  // 否则第二次跑脚本时 advancedMode 会停在上一轮的反相状态，出现"假失败"
  await evaluate(client, `location.hash = '#/converters/number-base'; 'ok'`)
  await sleep(300)
  await evaluate(client, `location.reload(); 'ok'`)
  await sleep(2000)

  const mounted = await evaluate(
    client,
    `!!document.querySelector('.number-base') && document.querySelectorAll('.number-base .field').length`,
  )
  console.log(`\n=== 页面挂载：命中 .number-base 字段数 = ${mounted} ===`)
  if (!mounted) {
    console.error('✗ 页面未渲染')
    process.exit(1)
  }

  // 注入 DOM 操作助手
  await evaluate(
    client,
    `(function () {
       window.__nb = {
         fields() { return Array.prototype.slice.call(document.querySelectorAll('.number-base .field')) },
         fieldByLabel(label) {
           var list = this.fields()
           for (var i = 0; i < list.length; i++) {
             var t = list[i].querySelector('.field-label')
             if (t && t.textContent.trim() === label) return list[i]
           }
           return null
         },
         value(label) {
           var f = this.fieldByLabel(label)
           return f ? f.querySelector('textarea').value : null
         },
         set(label, text) {
           var f = this.fieldByLabel(label)
           if (!f) return 'no-field:' + label
           var el = f.querySelector('textarea')
           var setter = Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value').set
           setter.call(el, text)
           el.dispatchEvent(new Event('input', { bubbles: true }))
           return 'ok'
         },
         blur(label) {
           var f = this.fieldByLabel(label)
           if (f) f.querySelector('textarea').dispatchEvent(new Event('blur', { bubbles: true }))
           return 'ok'
         },
         toggleSwitch(index) {
           var list = document.querySelectorAll('.number-base .switches .el-switch')
           if (!list[index]) return 'no-switch'
           list[index].click()
           return 'ok'
         },
         pickSelect(index, text) {
           return new Promise(function (resolve) {
             var selects = document.querySelectorAll('.number-base .advanced-select')
             var el = selects[index]
             if (!el) return resolve('no-select:' + index)
             // Element Plus 的展开处理器挂在内层 wrapper 上，点根元素不会冒泡下去
             var trigger = el.querySelector('.el-select__wrapper') ||
                           el.querySelector('.el-input__wrapper') ||
                           el.querySelector('input') ||
                           el
             trigger.click()
             setTimeout(function () {
               // ⚠️ 两个 el-select 共用同一份选项列表，且**两个 popper 都常驻 DOM**。
               //    上一个下拉的关闭动画未完成时，它的 aria-hidden 可能仍是 false，
               //    所以「取最后一个可见 popper」不可靠。
               //    双保险判据：① aria-hidden !== "true" 且 offsetParent 非空；
               //    ② 若有多个可见，取**与被点击 select 垂直距离最近**的那个。
               var elRect = el.getBoundingClientRect()
               var poppers = Array.prototype.slice.call(document.querySelectorAll('.el-select-dropdown'))
                 .filter(function (d) {
                   var popper = d.closest('.el-popper')
                   var hidden = popper && popper.getAttribute('aria-hidden') === 'true'
                   return !hidden && d.offsetParent !== null
                 })
               if (poppers.length === 0) return resolve('no-popper')
               var popper = poppers[0]
               if (poppers.length > 1) {
                 var best = Infinity
                 for (var i = 0; i < poppers.length; i++) {
                   var rect = poppers[i].getBoundingClientRect()
                   var dist = Math.abs(rect.top - elRect.bottom)
                   if (dist < best) { best = dist; popper = poppers[i] }
                 }
               }
               var items = popper.querySelectorAll('.el-select-dropdown__item')
               for (var i = 0; i < items.length; i++) {
                 if (items[i].textContent.trim() === text) { items[i].click(); return resolve('ok') }
               }
               resolve('no-item:' + Array.prototype.map.call(items, function (x) { return x.textContent.trim() }).join('|'))
             }, 400)
           })
         },
         dictInputs() {
           return Array.prototype.slice.call(document.querySelectorAll('.number-base .advanced-dict'))
         },
         setDictInput(index, text) {
           var list = this.dictInputs()
           var el = list[index]
           if (!el) return 'no-dict:' + index
           var input = el.querySelector('input')
           var setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set
           setter.call(input, text)
           input.dispatchEvent(new Event('input', { bubbles: true }))
           return 'ok'
         },
         alertText() {
           var a = document.querySelector('.number-base .el-alert .el-alert__description')
           return a ? a.textContent.trim() : ''
         },
         advancedVisible() {
           return !!document.querySelector('.number-base .advanced')
         }
       }
       return 'ok'
     })()`,
  )

  /* -------------------- 基础模式 -------------------- */

  console.log('\n=== 1) 基础模式：十进制 255 ===')
  await evaluate(client, `__nb.set('十进制', '255')`)
  await sleep(150)
  {
    const e = expectedBasic('255', true)
    check('255 → 十六进制', await evaluate(client, `__nb.value('十六进制')`), e.hex)
    check('255 → 八进制', await evaluate(client, `__nb.value('八进制')`), e.oct)
    check('255 → 二进制', await evaluate(client, `__nb.value('二进制')`), e.bin)
    check('十进制输入框保留用户原文', await evaluate(client, `__nb.value('十进制')`), '255')
    check('无错误提示', await evaluate(client, `__nb.alertText()`), '')
  }

  console.log('\n=== 2) 基础模式：1234567（验证分组）===')
  await evaluate(client, `__nb.set('十进制', '1234567')`)
  await sleep(150)
  {
    const e = expectedBasic('1234567', true)
    check('1234567 → 十六进制分组', await evaluate(client, `__nb.value('十六进制')`), e.hex)
    check('1234567 → 二进制分组', await evaluate(client, `__nb.value('二进制')`), e.bin)
  }

  console.log('\n=== 3) 基础模式：从十六进制输入 0xFF（反向联动）===')
  await evaluate(client, `__nb.set('十六进制', 'FF')`)
  await sleep(150)
  {
    const e = expectedBasic('255', true)
    check('FF → 十进制', await evaluate(client, `__nb.value('十进制')`), e.dec)
    check('FF → 八进制', await evaluate(client, `__nb.value('八进制')`), e.oct)
    check('FF → 二进制', await evaluate(client, `__nb.value('二进制')`), e.bin)
    check('十六进制框保留原文（未回填）', await evaluate(client, `__nb.value('十六进制')`), 'FF')
  }

  console.log('\n=== 4) 基础模式：负数十进制 -1（非十进制走 64 位补码）===')
  await evaluate(client, `__nb.set('十进制', '-1')`)
  await sleep(150)
  {
    check('十进制 -1 → 十六进制补码', await evaluate(client, `__nb.value('十六进制')`), 'FFFF FFFF FFFF FFFF')
    check('十进制 -1 → 二进制补码', await evaluate(client, `__nb.value('二进制')`), group('1'.repeat(64), 4, ' '))
    check('十进制 -1 保留符号', await evaluate(client, `__nb.value('十进制')`), '-1')
  }

  console.log('\n=== 5) 基础模式：非法输入应报错并清空其余字段 ===')
  await evaluate(client, `__nb.set('十六进制', 'ZZ')`)
  await sleep(150)
  {
    const alert = await evaluate(client, `__nb.alertText()`)
    check('出现错误提示', alert.includes('十六进制'), true)
    check('错误时其他字段被清空', await evaluate(client, `__nb.value('十进制')`), '')
  }

  console.log('\n=== 6) 关闭「数字格式化」===')
  await evaluate(client, `__nb.set('十六进制', '12345678')`)
  await sleep(150)
  await evaluate(client, `__nb.toggleSwitch(0)`)
  await sleep(200)
  {
    const e = expectedBasic('305419896', false)
    check('未格式化：十进制', await evaluate(client, `__nb.value('十进制')`), e.dec)
    check('未格式化：二进制', await evaluate(client, `__nb.value('二进制')`), e.bin)
    check('未格式化：十六进制', await evaluate(client, `__nb.value('十六进制')`), e.hex)
  }

  console.log('\n=== 7) 重新开启「数字格式化」并进入高级模式 ===')
  await evaluate(client, `__nb.toggleSwitch(0)`)
  await sleep(150)
  await evaluate(client, `__nb.toggleSwitch(1)`)
  await sleep(300)
  check('高级模式已渲染', await evaluate(client, `__nb.advancedVisible()`), true)

  /* -------------------- 高级模式 -------------------- */

  // 默认：输入 RFC-4648 Base16，输出 RFC-4648 Base64
  console.log('\n=== 8) 高级模式默认字典：Base16 → Base64 ===')
  await evaluate(client, `__nb.set('输入', 'FF')`)
  await sleep(200)
  check('FF(base16) → base64', await evaluate(client, `__nb.value('输出')`), 'D/')

  console.log('\n=== 9) 输出字典切到 RFC-4648 Base32 ===')
  {
    const picked = await evaluate(client, `__nb.pickSelect(1, 'RFC-4648 Base32')`)
    check('选中 Base32', picked, 'ok')
    await sleep(250)
    check('255 → base32', await evaluate(client, `__nb.value('输出')`), 'H7')
  }

  console.log('\n=== 10) 输出字典切到 Base32 Extended Hex ===')
  {
    const picked = await evaluate(client, `__nb.pickSelect(1, 'RFC-4648 Base32 Extended Hex')`)
    check('选中 Base32 ExtHex', picked, 'ok')
    await sleep(250)
    check('255 → base32 ext-hex', await evaluate(client, `__nb.value('输出')`), '7V')
  }

  console.log('\n=== 11) 输出字典切到 Base64 Url Encode ===')
  {
    const picked = await evaluate(client, `__nb.pickSelect(1, 'RFC-4648 Base64 Url Encode')`)
    check('选中 Base64Url', picked, 'ok')
    await sleep(250)
    check('255 → base64url', await evaluate(client, `__nb.value('输出')`), 'D_')
  }

  console.log('\n=== 12) 输出字典切到 Custom format（默认字典 0123456789ABCDEF）===')
  {
    const picked = await evaluate(client, `__nb.pickSelect(1, 'Custom format')`)
    check('选中 Custom format', picked, 'ok')
    await sleep(250)
    // 此刻只有**输出**字典是自定义，故只应出现 1 个字典输入框
    check('输出侧出现自定义字典输入框', await evaluate(client, `__nb.dictInputs().length`), 1)
    check('255 → 自定义 base16', await evaluate(client, `__nb.value('输出')`), 'FF')
  }

  console.log('\n=== 13) 输入字典切到 Custom format，字典改为十进制 0123456789 ===')
  {
    const picked = await evaluate(client, `__nb.pickSelect(0, 'Custom format')`)
    check('输入选中 Custom format', picked, 'ok')
    await sleep(250)
    check('两侧均有自定义字典输入框', await evaluate(client, `__nb.dictInputs().length`), 2)
    await evaluate(client, `__nb.setDictInput(0, '0123456789')`)
    await sleep(200)
    await evaluate(client, `__nb.set('输入', '255')`)
    await sleep(200)
    check('十进制字典 255 → 自定义 base16 输出', await evaluate(client, `__nb.value('输出')`), 'FF')
    check('此时无错误提示', await evaluate(client, `__nb.alertText()`), '')
  }

  console.log('\n=== 14) 自定义字典过短应报错 ===')
  {
    await evaluate(client, `__nb.setDictInput(0, '0')`)
    await sleep(250)
    const alert = await evaluate(client, `__nb.alertText()`)
    check('字典长度 1 报错', alert.includes('字典的大小应该大于1'), true)
  }

  console.log('\n=== 15) 高级模式非法输入 ===')
  {
    await evaluate(client, `__nb.setDictInput(0, '0123456789ABCDEF')`)
    await sleep(200)
    await evaluate(client, `__nb.set('输入', 'G')`)
    await sleep(200)
    const alert = await evaluate(client, `__nb.alertText()`)
    check('非法字符报错', alert.includes('不是有效的'), true)
    check('输出被清空', await evaluate(client, `__nb.value('输出')`), '')
  }

  client.close()

  /* -------------------- 汇总 -------------------- */

  console.log('\n=== 结论 ===')
  if (failures.length === 0) {
    console.log(`\n✅ 数字进制转换页面端到端验收通过（${passed} 项）\n`)
    process.exit(0)
  } else {
    console.log(`\n❌ ${passed} 项通过，${failures.length} 项失败\n`)
    for (const item of failures) {
      console.log(`  • ${item}`)
    }
    console.log('')
    process.exit(1)
  }
}

main().catch((error) => {
  console.error('验证脚本异常：', error.message)
  process.exit(1)
})
