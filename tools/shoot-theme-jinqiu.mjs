// 截图留档：金秋龙狮（jinqiu）主题在真实宿主里的样子，外加深色对照组。
//
// 用法：宿主需带 --webview2-debug-port=9222
//   NO_PROXY='127.0.0.1,localhost' node tools/shoot-theme-jinqiu.mjs [端口]
//
// 说明：切主题走 localStorage + reload（等价于冷启动恢复路径），
// 顺带验证了"刷新后仍能记住上次选的主题"这条持久化链路。

import { connectCdp } from './lib/cdp.mjs'
import { writeFileSync } from 'node:fs'

const port = Number(process.argv[2] || 9222)
const wait = (ms) => new Promise((r) => setTimeout(r, ms))
const cdp = await connectCdp(port)

let seq = 0
async function shot(name) {
  const res = await cdp.send('Page.captureScreenshot', { format: 'png' })
  seq += 1
  const file = `tools/_theme-${String(seq).padStart(2, '0')}-${name}.png`
  writeFileSync(file, Buffer.from(res.result.data, 'base64'))
  console.log('  写出', file)
}

async function waitShell() {
  for (let i = 0; i < 40; i += 1) {
    if (await cdp.ev(`!!document.querySelector('.shell__theme-btn')`)) return true
    await wait(400)
  }
  return false
}

async function setTheme(theme) {
  await cdp.ev(`(function(){ try { localStorage.setItem('yd-theme', ${JSON.stringify(theme)}) } catch(e){}; return true })()`)
  await cdp.reload(2800)
  await waitShell()
  await wait(700)
}

async function goto(hash) {
  await cdp.ev(`location.hash = ${JSON.stringify(hash)}; 'ok'`)
  await wait(1400)
}

async function openThemeMenu() {
  await cdp.ev(`document.querySelector('.shell__theme-btn').click(); 'ok'`)
  await wait(600)
}
async function closeThemeMenu() {
  await cdp.ev(`document.body.click(); 'ok'`)
  await wait(400)
}

try {
  console.log('== 金秋龙狮 ==')
  await setTheme('jinqiu')
  console.log('  当前主题:', await cdp.ev(`document.documentElement.getAttribute('data-yd-theme')`))

  await goto('#/')
  await shot('jinqiu-home')

  await goto('#/settings')
  await shot('jinqiu-settings')

  // 主题下拉：展示四项
  await openThemeMenu()
  await shot('jinqiu-theme-menu')
  await closeThemeMenu()

  console.log('== 深色（对照）==')
  await setTheme('dark')
  await goto('#/settings')
  await shot('dark-settings')

  // 收尾：把主题留在金秋龙狮，方便人工继续看
  await setTheme('jinqiu')
  console.log('  收尾主题:', await cdp.ev(`document.documentElement.getAttribute('data-yd-theme')`))
} finally {
  cdp.close()
}
