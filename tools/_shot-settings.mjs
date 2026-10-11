import { connectCdp } from './lib/cdp.mjs'
import fs from 'node:fs'
const cdp = await connectCdp(process.argv[2] ?? '9222')
await cdp.ev(`location.hash = '#/settings'; 'ok'`)
await new Promise((r) => setTimeout(r, 3000))
const res = await cdp.send('Page.captureScreenshot', { format: 'png' })
fs.writeFileSync(process.argv[3], Buffer.from(res.result.data, 'base64'))
console.log('已截图 -> ' + process.argv[3])
cdp.close(); process.exit(0)
