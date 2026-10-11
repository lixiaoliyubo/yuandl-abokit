/**
 * 设置页截图helper。
 * 用法：node tools/_shot-settings.mjs [端口] [输出路径] [--expand]
 *   --expand  先点「全部展开」再截（默认只截首屏折叠态）
 */
import { connectCdp } from './lib/cdp.mjs'
import fs from 'node:fs'

const port = process.argv[2] ?? '9222'
const out = process.argv[3] ?? 'bin/shot-settings.png'
const expand = process.argv.includes('--expand')

const cdp = await connectCdp(port)

// 复位折叠偏好，保证截图可复现
await cdp.ev(`localStorage.removeItem('yd-settings-collapsed'); 'ok'`)
await cdp.ev(`location.hash = '#/other'; 'ok'`)
await new Promise((r) => setTimeout(r, 400))
await cdp.ev(`location.hash = '#/settings'; 'ok'`)
await new Promise((r) => setTimeout(r, 2500))

if (expand) {
  await cdp.ev(`(function(){
    var b = Array.from(document.querySelectorAll('.settings .settings__bar button'))
      .find(function(x){ return (x.innerText||'').indexOf('全部展开') >= 0 })
    if (b) b.click()
    return 'ok'
  })()`)
  await new Promise((r) => setTimeout(r, 600))
}

const res = await cdp.send('Page.captureScreenshot', { format: 'png' })
fs.writeFileSync(out, Buffer.from(res.result.data, 'base64'))
console.log('已截图 -> ' + out)
cdp.close()
process.exit(0)
