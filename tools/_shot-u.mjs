// 临时脚本：请求 U 改动页的截图（命令行 + 按钮尺寸统一）
import { connectCdp } from './lib/cdp.mjs'
import { writeFileSync } from 'node:fs'

const port = Number(process.argv[2] || 9222)
const cdp = await connectCdp(port)
const wait = (ms) => new Promise((r) => setTimeout(r, ms))

const targets = [
  ['process', '/management/process', 3500],
  ['soft-manage', '/management/soft-manage', 3000],
  ['bookmark', '/management/bookmark', 2000],
  ['settings', '/settings', 2000],
  ['clipboard', '/utility/clipboard', 1500],
  ['xml', '/dataformat/xml', 1500],
  ['regex', '/string/regex', 1500],
  ['css', '/dataformat/css', 1500],
  ['string-utils', '/string/utilities', 1500],
  ['mouse-key', '/management/mouse-key', 2000],
]

try {
  for (const [name, route, waitMs] of targets) {
    await cdp.ev(`location.hash = '${route}'; 'ok'`)
    await wait(waitMs)
    const res = await cdp.send('Page.captureScreenshot', { format: 'png' })
    writeFileSync(`tools/_u-${name}.png`, Buffer.from(res.result.data, 'base64'))
    console.log(`  已截图 ${name}`)
  }
} finally {
  cdp.close()
}
