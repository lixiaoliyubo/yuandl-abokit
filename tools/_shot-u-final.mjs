import { connectCdp } from './lib/cdp.mjs'
import { writeFileSync } from 'node:fs'
const port = Number(process.argv[2] || 9222)
const cdp = await connectCdp(port)
const wait = (ms) => new Promise((r) => setTimeout(r, ms))
try {
  for (const [name, route, ms] of [['u-process', '/management/process', 3500], ['u-bookmark', '/management/bookmark', 2000], ['u-settings', '/settings', 2000]]) {
    await cdp.ev(`location.hash = '${route}'; 'ok'`)
    await wait(ms)
    const res = await cdp.send('Page.captureScreenshot', { format: 'png' })
    writeFileSync(`bin/${name}.png`, Buffer.from(res.result.data, 'base64'))
    console.log('  已截图 ' + name)
  }
} finally { cdp.close() }
