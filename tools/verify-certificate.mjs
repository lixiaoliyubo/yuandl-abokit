/**
 * 证书解析 —— 验证（桥接层 + 页面挂载 + 拖拽投放）
 * ----------------------------------------------------------------------------
 * 用 .NET 生成自签名证书（PEM + Base64 两种格式），验证 `file.DecodeCertificate` 的解码详情；
 * 再用 CDP 的 `Input.dispatchDragEvent` **模拟系统级拖拽**，验证「拖拽投放文件」这条路：
 *
 *     DataTransfer.files
 *       → chrome.webview.postMessageWithAdditionalObjects   （前端，侧信道）
 *       → CoreWebView2WebMessageReceivedEventArgs.AdditionalObjects → CoreWebView2File.Path
 *       → 宿主回推 drop.paths                               （宿主 → 前端）
 *       → file.ParseCertificateFile(路径)
 *
 * 🔴 为什么非要用 CDP 造真拖拽：DOM 侧 `DataTransferItem.getAsFileSystemHandle()` /
 * `webkitGetAsEntry()` 在 WebView2 里**都不可用**，前端拿不到路径；若测试自己伪造一个
 * `File`（`new File([...])`），宿主拿到的 `Path` 是空串 —— 那就成了"自证"，证明不了任何事。
 * `Input.dispatchDragEvent` 的 `data.files` 会造出**带真实路径**的 File，才是有效证据。
 *
 * 运行：node tools/verify-certificate.mjs 9222
 */

import { readFileSync } from 'node:fs'
import { spawn } from 'node:child_process'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'
import { connectCdp } from './lib/cdp.mjs'

const port = process.argv[2] ?? '9222'
const here = dirname(fileURLToPath(import.meta.url))

// 动态生成自签名证书夹具（.NET CertificateRequest），避免依赖手工生成的产物
await new Promise((resolve, reject) => {
  const child = spawn('dotnet', ['run', '-c', 'Release', '--project', join(here, '_gencert')], { stdio: 'inherit' })
  child.on('error', reject)
  child.on('close', (code) => (code === 0 ? resolve() : reject(new Error(`gencert 退出码 ${code}`))))
})

const pem = readFileSync(join(here, '_gencert', 'cert.pem'), 'utf8')
const b64 = readFileSync(join(here, '_gencert', 'cert.b64'), 'utf8')

/** 拖拽用的 Windows 绝对路径（CDP 的 `data.files` 要的是宿主路径，不是 file:// URL） */
const pemPath = join(here, '_gencert', 'cert.pem').replace(/\//g, '\\')
const b64Path = join(here, '_gencert', 'cert.b64').replace(/\//g, '\\')

let passed = 0
const failures = []
function check(name, actual, expected) {
  if (actual === expected) {
    passed += 1
  } else {
    failures.push(`${name}\n     期望: ${JSON.stringify(expected)}\n     实际: ${JSON.stringify(actual)}`)
  }
}

const cdp = await connectCdp(port)

const decode = (data, password = '') =>
  cdp
    .ev(`window.chrome.webview.hostObjects.file.DecodeCertificate(${JSON.stringify(data)}, ${JSON.stringify(password)})`)
    .then((r) => {
      const envelope = JSON.parse(r)
      if (!envelope.ok) throw new Error(`${envelope.code}: ${envelope.message}`)
      return envelope.data
    })

/* ---------------------------------------------------------------- PEM 解码 */

{
  const result = await decode(pem)
  check('PEM 解码成功', result.ok, true)
  check('PEM 详情含 Subject', result.decoded.includes('CN=Test Cert'), true)
  check('PEM 详情含 Issuer', result.decoded.includes('Issuer'), true)
  check('PEM 详情含 Thumbprint', result.decoded.includes('Thumbprint'), true)
}

/* ---------------------------------------------------------------- Base64 解码 */

{
  const result = await decode(b64)
  check('Base64 解码成功', result.ok, true)
  check('Base64 详情含 CN', result.decoded.includes('CN=Test Cert'), true)
}

/* ---------------------------------------------------------------- 非法输入 */

{
  const result = await decode('not-a-valid-certificate')
  check('非法输入返回失败', result.ok, false)
}

/* ---------------------------------------------------------------- CSR 提示 */

{
  const result = await decode('-----BEGIN CERTIFICATE REQUEST-----\nABC\n-----END CERTIFICATE REQUEST-----')
  check('CSR 提示不支持', result.decoded.includes('目前尚不支持'), true)
}

/* ---------------------------------------------------------------- 页面挂载 */

await cdp.ev(`location.hash = '#/encoding/certificate'; 'ok'`)
await cdp.reload()
check('页面挂载', await cdp.ev(`!!document.querySelector('.certificate')`), true)

/* ---------------------------------------------------------------- 拖拽投放 */

check('拖拽投放区存在', await cdp.ev(`!!document.querySelector('.certificate .drop-zone')`), true)
check(
  '投放区按钮文案与旧版一致',
  await cdp.ev(`document.querySelector('.certificate .drop-zone button')?.innerText.trim() ?? null`),
  '选择一个证书文件 CER PFX PEM',
)
check(
  '运行时支持 postMessageWithAdditionalObjects',
  await cdp.ev(`typeof window.chrome.webview.postMessageWithAdditionalObjects`),
  'function',
)

/** 投放点 = 投放区中心 */
const zone = await cdp.ev(`(function () {
  var z = document.querySelector('.certificate .drop-zone')
  var r = z.getBoundingClientRect()
  return { x: Math.round(r.left + r.width / 2), y: Math.round(r.top + r.height / 2) }
})()`)

/**
 * 用 CDP 投一个真实文件到投放区。
 *
 * 拖拽必须按 `dragEnter → dragOver → drop` 顺序走完，WebView2 才会把 File 送进
 * `AdditionalObjects`（只发 drop 拿不到）。
 */
async function dragDrop(filePath) {
  const data = { items: [], files: [filePath], dragOperationsMask: 1 }
  for (const type of ['dragEnter', 'dragOver', 'drop']) {
    await cdp.send('Input.dispatchDragEvent', { type, x: zone.x, y: zone.y, data })
  }
  await new Promise((r) => setTimeout(r, 700))
}

/** 读取页面状态：输入区文本长度 / 详情文本 / 显示的证书路径 / 最近一条 ElMessage */
const readState = () =>
  cdp.ev(`(function () {
    var area = document.querySelectorAll('.certificate textarea')
    return {
      inputLength: area[0] ? area[0].value.length : -1,
      output: area[1] ? area[1].value : '',
      filePath: document.querySelector('.certificate .file-path')?.innerText.trim() ?? null,
      message: (document.querySelector('.el-message')?.innerText ?? '').trim(),
    }
  })()`)

{
  // 非文件拖拽（拖一段文本）不应点亮投放区 —— 否则用户拖选文字时界面会莫名高亮。
  // 放在文件拖拽**之前**，此时投放区必然是「未激活」的干净基线。
  const textData = { items: [{ mimeType: 'text/plain', data: 'hello' }], dragOperationsMask: 1 }
  for (const type of ['dragEnter', 'dragOver']) {
    await cdp.send('Input.dispatchDragEvent', { type, x: zone.x, y: zone.y, data: textData })
  }
  check(
    '拖文本不点亮投放区',
    await cdp.ev(`!!document.querySelector('.certificate .drop-zone.is-active')`),
    false,
  )
  await cdp.send('Input.dispatchDragEvent', { type: 'dragCancel', x: zone.x, y: zone.y, data: textData })
}

{
  await dragDrop(pemPath)
  const state = await readState()
  check('拖入 .pem 后输入区填入证书原文', state.inputLength, pem.length)
  check('拖入 .pem 后显示文件路径', state.filePath, pemPath)
  check('拖入 .pem 后详情已解码', state.output.includes('CN=Test Cert'), true)
  check('拖入 .pem 无错误提示', state.message, '')
}

{
  // 非法扩展名：旧实现 `AllowedFileExtensions` 白名单外会抛 NotSupportedException，
  // 新实现落在前端白名单拦截（提示文案更可读），输入区必须**保持不变**
  await cdp.ev(`document.querySelectorAll('.el-message').forEach(function (m) { m.remove() }); 'ok'`)
  await dragDrop(b64Path)
  const state = await readState()
  check('拖入 .b64 被拒绝（输入区不变）', state.inputLength, pem.length)
  check('拖入 .b64 给出可读提示', state.message.includes('不支持的文件类型'), true)
  check('拖入 .b64 提示列出允许扩展名', state.message.includes('.cer / .crt / .pfx / .pem'), true)
}

cdp.close()

console.log('\n=== 结论 ===')
if (failures.length === 0) {
  console.log(`\n✅ 证书解析验证通过（${passed} 项）\n`)
  process.exit(0)
}
console.log(`\n❌ ${passed} 项通过，${failures.length} 项失败\n`)
for (const item of failures) console.log(`  • ${item}`)
console.log('')
process.exit(1)
