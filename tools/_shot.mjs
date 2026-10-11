// 临时脚本：剪贴板页开关跨页保持
import { connectCdp } from './lib/cdp.mjs'
import { writeFileSync } from 'node:fs'

const port = Number(process.argv[2] || 9222)
const cdp = await connectCdp(port)
const wait = (ms) => new Promise((r) => setTimeout(r, ms))

try {
  await cdp.ev(`(function(){ try { localStorage.removeItem('yd-clipboard-listen') } catch(e){}; location.hash = '#/utility/clipboard'; return true })()`)
  await wait(1500)
  const sel = `.clipboard-page .el-switch`
  const shot = async (n) => {
    const res = await cdp.send('Page.captureScreenshot', { format: 'png' })
    writeFileSync(`tools/_cb-${n}.png`, Buffer.from(res.result.data, 'base64'))
  }

  console.log('初始开启:', await cdp.ev(`document.querySelector('${sel}').classList.contains('is-checked')`))
  await shot('1-on')

  await cdp.ev(`document.querySelector('${sel}').click(); 'ok'`)
  await wait(300)
  console.log('点后关闭:', await cdp.ev(`document.querySelector('${sel}').classList.contains('is-checked')`))
  await shot('2-off')

  await cdp.ev(`location.hash = '#/utility/uuid'; 'ok'`)
  await wait(1000)
  await cdp.ev(`location.hash = '#/utility/clipboard'; 'ok'`)
  await wait(1500)
  const stillOff = await cdp.ev(`document.querySelector('${sel}').classList.contains('is-checked')`)
  console.log('切回后仍开启?', stillOff, '（应为 false）')
  await shot('3-back')

  await cdp.ev(`(function(){ try { localStorage.removeItem('yd-clipboard-listen') } catch(e){}; return 'ok' })()`)
} finally {
  cdp.close()
}
