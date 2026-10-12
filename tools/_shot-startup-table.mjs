import { connectCdp } from './lib/cdp.mjs'
import { writeFileSync } from 'node:fs'
const cdp = await connectCdp(Number(process.argv[2] || 9222))
const wait = (ms) => new Promise((r) => setTimeout(r, ms))
try {
  // 先关掉可能遗留的对话框（上一轮探针没关）
  await cdp.ev(`[...document.querySelectorAll('.el-dialog button')].find((b) => b.innerText.trim() === '确定')?.click(); 'ok'`)
  await wait(500)
  // 离开再回来，确保页面是 freshly mounted 的状态
  await cdp.ev(`location.hash = '#/management/process'; 'ok'`)
  await wait(1200)
  await cdp.ev(`location.hash = '#/management/win-startup'; 'ok'`)
  await wait(4500)
  const open = await cdp.ev(`!!document.querySelector('.el-dialog') && [...document.querySelectorAll('.el-dialog')].some((d) => d.offsetParent !== null || getComputedStyle(d).display !== 'none')`)
  console.log('有可见对话框?', open)
  const res = await cdp.send('Page.captureScreenshot', { format: 'png' })
  writeFileSync('bin/u-win-startup.png', Buffer.from(res.result.data, 'base64'))
} finally { cdp.close() }
