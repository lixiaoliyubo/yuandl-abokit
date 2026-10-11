/**
 * 拖拽投放路径通道 —— 探针
 * ----------------------------------------------------------------------------
 * 目的：确认「CDP 模拟系统级拖拽」能否在 WebView2 里造出**带真实路径**的 File，
 * 并让 `postMessageWithAdditionalObjects → AdditionalObjects` 这条路走通。
 *
 * 为什么值得单独探一次：这个能力有三处不确定 ——
 *   1) CDP 的 `Input.dispatchDragEvent` 在 WebView2 的 Chromium 里是否可用；
 *   2) 它投出来的 `DataTransfer.files` 是「真文件」还是「只有名字的空壳」；
 *   3) 宿主 `AllowExternalDrop` 是否放行（内部合成的拖拽 vs 外部拖拽）。
 * 先把三处量清楚，再决定 e2e 断言怎么写 —— 否则写出来的断言可能只是"自证"。
 *
 * 运行：node tools/probe-drop.mjs 9222
 */

import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'
import { connectCdp } from './lib/cdp.mjs'

const port = process.argv[2] ?? '9222'
const here = dirname(fileURLToPath(import.meta.url))

const pemWindowsPath = join(here, '_gencert', 'cert.pem').replace(/\//g, '\\')
const b64WindowsPath = join(here, '_gencert', 'cert.b64').replace(/\//g, '\\')

const cdp = await connectCdp(port)

await cdp.ev(`location.hash = '#/encoding/certificate'; 'ok'`)
await cdp.reload()

const zone = await cdp.ev(`(function () {
  var z = document.querySelector('.certificate .drop-zone')
  if (!z) return null
  var r = z.getBoundingClientRect()
  return { x: Math.round(r.left + r.width / 2), y: Math.round(r.top + r.height / 2) }
})()`)

console.log('投放点：', zone)
if (!zone) {
  console.log('❌ 没找到投放区 —— 页面是否已重建？')
  process.exit(1)
}

// 在页面里挂一个探针：捕获 drop 事件，把 File 元信息与宿主回推的路径都记下来
await cdp.ev(`(function () {
  window.__dropProbe = []
  var z = document.querySelector('.certificate .drop-zone')
  z.addEventListener('drop', function (event) {
    var file = event.dataTransfer.files[0]
    var record = {
      name: file ? file.name : null,
      size: file ? file.size : null,
      lastModified: file ? file.lastModified : null,
      types: Array.prototype.slice.call(event.dataTransfer.types),
      paths: null,
      error: null,
    }
    window.__dropProbe.push(record)
    var requestId = 'probe-' + Date.now()
    function onMessage(e) {
      if (e.data && e.data.name === 'drop.paths') {
        window.chrome.webview.removeEventListener('message', onMessage)
        record.paths = e.data.payload.paths
      }
    }
    window.chrome.webview.addEventListener('message', onMessage)
    try {
      window.chrome.webview.postMessageWithAdditionalObjects(
        { name: 'drop.paths.request', payload: { requestId: requestId }, timestamp: Date.now() },
        [file],
      )
    } catch (error) {
      record.error = String(error)
    }
  })
  return 'hooked'
})()`)

async function dragDrop(filePath, label) {
  const data = { items: [], files: [filePath], dragOperationsMask: 1 }
  for (const type of ['dragEnter', 'dragOver', 'drop']) {
    const message = await cdp.send('Input.dispatchDragEvent', { type, x: zone.x, y: zone.y, data })
    const error = message.result?.exceptionDetails
    if (error) {
      console.log(`  ${type} → CDP 报错：`, error.exception?.description ?? error.text)
    }
  }
  await new Promise((r) => setTimeout(r, 800))
  console.log(`\n--- ${label} (${filePath}) ---`)
  console.log(JSON.stringify(await cdp.ev(`window.__dropProbe.pop() ?? null`), null, 2))
  // 证书页的 textarea 只有两个：输入区（0）、详情输出区（1）—— 密码框是 el-input 渲染的 <input>
  console.log('输入框长度：', await cdp.ev(`document.querySelectorAll('.certificate textarea')[0].value.length`))
  console.log(
    '输出的前 60 字：',
    await cdp.ev(`document.querySelectorAll('.certificate textarea')[1].value.slice(0, 60)`),
  )
  console.log(
    '最近一条提示：',
    await cdp.ev(`(document.querySelector('.el-message')?.innerText ?? '(无)').trim()`),
  )
}

console.log('\n运行时能力：', {
  postMessage: await cdp.ev(`typeof window.chrome.webview.postMessage`),
  postMessageWithAdditionalObjects: await cdp.ev(
    `typeof window.chrome.webview.postMessageWithAdditionalObjects`,
  ),
})

await dragDrop(pemWindowsPath, '合法证书 .pem')
await dragDrop(b64WindowsPath, '非法扩展名 .b64')

cdp.close()
console.log('\n探针结束\n')
