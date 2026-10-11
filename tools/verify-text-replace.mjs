/**
 * 本文批量替换 —— 端到端验收（CDP 驱动，聚焦桥接层）
 * ----------------------------------------------------------------------------
 * TextReplace 的核心逻辑在 C# 侧（`file.TextReplace`），前端只是参数收集。
 * 这里用**临时目录 + 夹具文件**验证查找 / 替换 / 备份 / 还原，直接通过 CDP 调宿主对象。
 * 页面接线（编码列表加载、按钮）只做挂载级验证。
 *
 * 前置：Yuandl.DevTools.exe --webview2-debug-port=9222
 * 运行：node tools/verify-text-replace.mjs 9222
 */

import { mkdtempSync, mkdirSync, writeFileSync, readFileSync, rmSync, existsSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'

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

/**
 * 读文件并去掉 BOM。
 * ⚠️ 旧版替换后会带上 BOM（StreamReader.CurrentEncoding 对无 BOM 文件返回带 BOM 的 UTF8Encoding，
 *   写回时 StreamWriter 沿用它）——这是旧版真实行为，e2e 只断言内容、不纠结 BOM。
 */
const readText = (p) => readFileSync(p, 'utf8').replace(/^\uFEFF/, '')

async function main() {
  // 夹具目录
  const root = mkdtempSync(join(tmpdir(), 'text-replace-'))
  const sub = join(root, 'sub')
  mkdirSync(sub)
  writeFileSync(join(root, 'a.txt'), 'hello world', 'utf8')
  writeFileSync(join(root, 'b.txt'), 'say hello world', 'utf8')
  writeFileSync(join(sub, 'c.txt'), 'hello again', 'utf8')
  writeFileSync(join(root, 'skip.cs'), 'hello cs', 'utf8') // 测试扩展名过滤（默认含 cs，会匹配）

  console.log(`\n=== 连接 CDP（端口 ${port}） ===`)
  const targets = await (await fetch(`${baseUrl}/json/list`)).json()
  const page = targets.find((t) => t.type === 'page')
  if (!page) {
    console.error('✗ 未找到 page 目标')
    rmSync(root, { recursive: true, force: true })
    process.exit(1)
  }
  const client = await connectCdp(page.webSocketDebuggerUrl)

  const callTextReplace = (params) =>
    evaluate(
      client,
      `window.chrome.webview.hostObjects.file.TextReplace(${JSON.stringify(JSON.stringify(params))})`,
    ).then((raw) => {
      const envelope = JSON.parse(raw)
      if (!envelope.ok) throw new Error(`${envelope.code}: ${envelope.message}`)
      return envelope.data
    })

  console.log('\n=== 1) 查找模式（含子目录，txt|cs）===')
  {
    const result = await callTextReplace({
      folderPath: root,
      childCheck: true,
      fileTypes: 'txt|cs',
      beforeText: 'hello',
      mode: 'search',
    })
    check('查找匹配 4 个文件', result.count, 4)
    check('包含子目录 c.txt', result.files.some((f) => f.endsWith('c.txt')), true)
  }

  console.log('\n=== 2) 替换模式 + 备份 ===')
  {
    const result = await callTextReplace({
      folderPath: root,
      childCheck: true,
      fileTypes: 'txt',
      beforeText: 'hello',
      afterText: 'hi',
      beforeBackup: true,
      mode: 'replace',
    })
    check('替换匹配 3 个 txt', result.count, 3)
    check('a.txt 内容已替换', readText(join(root, 'a.txt')), 'hi world')
    check('备份 .bak 存在', existsSync(join(root, 'a.txt.bak')), true)
    check('备份内容为原文', readFileSync(join(root, 'a.txt.bak'), 'utf8'), 'hello world')
    check('cs 文件未被替换（fileTypes=txt）', readText(join(root, 'skip.cs')), 'hello cs')
  }

  console.log('\n=== 3) 还原备份模式 ===')
  {
    const result = await callTextReplace({
      folderPath: root,
      childCheck: true,
      fileTypes: 'txt',
      mode: 'restore',
    })
    check('还原后 a.txt 内容还原', readText(join(root, 'a.txt')), 'hello world')
    check('.bak 已被移除', existsSync(join(root, 'a.txt.bak')), false)
  }

  console.log('\n=== 4) 正则查找 + 反向引用替换 ===')
  {
    const result = await callTextReplace({
      folderPath: root,
      childCheck: false,
      fileTypes: 'txt',
      beforeText: 'hello (\\w+)',
      afterText: '[$1]',
      regularCheck: true,
      mode: 'replace',
    })
    check('正则替换匹配 2 个（a.txt, b.txt）', result.count, 2)
    check('正则反向引用结果', readText(join(root, 'a.txt')), '[world]')
  }

  console.log('\n=== 5) 页面挂载 + 编码列表 ===')
  await evaluate(client, `location.hash = '#/string/text-replace'; 'ok'`)
  await sleep(2200)
  {
    const mounted = await evaluate(client, `!!document.querySelector('.text-replace')`)
    check('页面挂载', mounted, true)
    const encodings = await evaluate(client, `window.chrome.webview.hostObjects.file.GetEncodings()`).then((r) => JSON.parse(r).data.length)
    check('编码列表非空', encodings > 0, true)
  }

  console.log('\n=== 6) 异步启动 + 进度回推 + 完成 ===')
  {
    // 造 20 个子文件夹，让进度有多个回推点
    for (let i = 0; i < 20; i++) {
      mkdirSync(join(root, `prog${i}`))
      writeFileSync(join(root, `prog${i}`, 'x.txt'), 'hello world', 'utf8')
    }
    await evaluate(
      client,
      `window.__trEvents = []; window.__trHandler = (e) => { const m = e.data; if (m && m.name.startsWith('textreplace')) window.__trEvents.push(m); }; window.chrome.webview.addEventListener('message', window.__trHandler); 'ok'`,
    )
    const start = await evaluate(
      client,
      `window.chrome.webview.hostObjects.file.TextReplaceStart(${JSON.stringify(JSON.stringify({ folderPath: root, childCheck: true, fileTypes: 'txt', beforeText: 'hello', afterText: 'hi', mode: 'replace' }))})`,
    ).then((r) => JSON.parse(r).data)

    let done = null
    for (let i = 0; i < 100; i++) {
      await sleep(100)
      const events = await evaluate(client, `window.__trEvents`)
      const d = events.find((e) => e.name === 'textreplace.done' && e.payload.taskId === start.taskId)
      if (d) { done = d; break }
    }
    const events = await evaluate(client, `window.__trEvents`)
    const progressEvents = events.filter((e) => e.name === 'textreplace.progress' && e.payload.taskId === start.taskId)
    check('有进度回推事件', progressEvents.length > 0, true)
    check('最终进度到 100', progressEvents[progressEvents.length - 1]?.payload?.progress, 100)
    check('完成事件已到达', done !== null, true)
    check('完成事件 count', done?.payload?.count ?? -1, 21)
  }

  console.log('\n=== 7) 停止执行 ===')
  {
    const big = mkdtempSync(join(tmpdir(), 'text-replace-cancel-'))
    // ⚠️ 本环境 rmSync 极慢（约 27ms/文件），不能造几千个文件。
    //    改用 100 个较大文件（每个含 "hello" 约 2000 次），单文件替换变慢，
    //    保证 cancel（sleep 200ms 后）时任务仍在进行，且删除快。
    const bigContent = 'hello world '.repeat(2000)
    for (let i = 0; i < 100; i++) writeFileSync(join(big, `f${i}.txt`), bigContent, 'utf8')
    await evaluate(client, `window.__trEvents = []; 'ok'`)
    const start = await evaluate(
      client,
      `window.chrome.webview.hostObjects.file.TextReplaceStart(${JSON.stringify(JSON.stringify({ folderPath: big, childCheck: false, fileTypes: 'txt', beforeText: 'hello', afterText: 'hi', mode: 'replace' }))})`,
    ).then((r) => JSON.parse(r).data)
    await sleep(200)
    await evaluate(client, `window.chrome.webview.hostObjects.file.TextReplaceCancel(${JSON.stringify(start.taskId)})`)

    let done = null
    for (let i = 0; i < 100; i++) {
      await sleep(100)
      const events = await evaluate(client, `window.__trEvents`)
      const d = events.find((e) => e.name === 'textreplace.done' && e.payload.taskId === start.taskId)
      if (d) { done = d; break }
    }
    check('取消后完成事件 canceled=true', done?.payload?.canceled ?? false, true)
    await evaluate(client, `window.chrome.webview.removeEventListener('message', window.__trHandler); 'ok'`)
    rmSync(big, { recursive: true, force: true })
  }

  client.close()
  rmSync(root, { recursive: true, force: true })

  console.log('\n=== 结论 ===')
  if (failures.length === 0) {
    console.log(`\n✅ 本文批量替换端到端验收通过（${passed} 项）\n`)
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
