/**
 * 探针：Edge TTS WSS handshake 到底因何 403
 * ----------------------------------------------------------------------------
 * 复刻旧/新 EdgeTTSService 的握手（同一 GEC 算法），只改**请求头组合**，
 * 逐个打印 HTTP 状态行 —— 用来区分「服务端拒绝该网络」与「我们少发了头」。
 *
 * ⚠️ 本探针的对照组**结论已被 probe-tts-ws3.mjs 取代**，勿据此下"IP 被拒"的判断：
 *    这里的 UA 全部是 Chromium 130，而真因是**UA 品牌大版本过旧**（130 → 403 / 143 → 101），
 *    所以 A–G 全 403 只能证明"这些组合都用了过旧 UA"，不能证明网络被封。
 *    完整结论与修法见 README §6.57.1。
 *
 * 运行：node tools/probe-tts-ws.mjs
 */

import { connect } from 'node:tls'
import { randomBytes } from 'node:crypto'
import { createHash } from 'node:crypto'

const TOKEN = '6A5AA1D4EAFF4E9FB37E23D68491D6F4'
const HOST = 'speech.platform.bing.com'

/** 复刻 GenerateSecMsGecToken：FILETIME 秒级向下取整到 5 分钟窗，sha256(ticks+token) 大写十六进制 */
function secMsGec() {
  const now = BigInt(Date.now())
  const epochToFileTime = 116444736000000000n
  let ticks = (now * 10000n) + epochToFileTime
  ticks -= ticks % 3000000000n
  return createHash('sha256').update(`${ticks}${TOKEN}`, 'ascii').digest('hex').toUpperCase()
}

const BASE_HEADERS = {
  Upgrade: 'websocket',
  Connection: 'Upgrade',
  'Sec-WebSocket-Version': '13',
}

/** Edge 扩展身份（edge-tts 等实现都带；缺它服务端常直接 403） */
const EDGE_HEADERS = {
  Origin: 'chrome-extension://jdiccldimpdaibmpdkjnbmckianbfold',
  'User-Agent':
    'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36 Edg/130.0.0.0',
  Pragma: 'no-cache',
  'Cache-Control': 'no-cache',
  'Accept-Encoding': 'gzip, deflate, br',
  'Accept-Language': 'en-US,en;q=0.9',
}

function variantUrl(gecVersion) {
  return `/consumer/speech/synthesize/readaloud/edge/v1?TrustedClientToken=${TOKEN}&Sec-MS-GEC=${secMsGec()}&Sec-MS-GEC-Version=${gecVersion}`
}

function handshake({ name, path, headers }) {
  return new Promise((resolve) => {
    const key = randomBytes(16).toString('base64')
    const all = { Host: HOST, ...BASE_HEADERS, 'Sec-WebSocket-Key': key, ...headers }
    const req =
      `GET ${path} HTTP/1.1\r\n` +
      Object.entries(all)
        .map(([k, v]) => `${k}: ${v}\r\n`)
        .join('') +
      '\r\n'

    const socket = connect({ host: HOST, port: 443, servername: HOST, timeout: 15000 }, () => socket.write(req))
    let buf = ''
    let done = false
    const finish = (verdict, detail = '') => {
      if (done) return
      done = true
      try { socket.destroy() } catch { /* ignore */ }
      resolve(`${name.padEnd(46)} ${verdict}${detail ? '  ' + detail : ''}`)
    }
    socket.on('data', (chunk) => {
      buf += chunk.toString('latin1')
      if (buf.includes('\r\n\r\n')) {
        const status = buf.split('\r\n')[0]
        const headersBlock = buf.split('\r\n\r\n')[0]
        const interesting = ['upgrade', 'sec-websocket-accept', 'x-msedge-ref', 'content-length', 'server']
          .map((h) => {
            const m = headersBlock.match(new RegExp(`^${h}: (.*)$`, 'mi'))
            return m ? `${h}=${m[1].trim()}` : null
          })
          .filter(Boolean)
          .join(' ')
        finish(status, interesting)
      }
    })
    socket.on('timeout', () => finish('TIMEOUT', '(15s 无响应)'))
    socket.on('error', (e) => finish('ERROR', e.code ?? e.message))
    socket.on('close', () => finish('CLOSED', '未收到完整响应头'))
  })
}

console.log(`GEC = ${secMsGec()}  （当前 UTC ${new Date().toISOString()}）\n`)

const cases = [
  ['A 仅最小头（现状：旧代码就这样）', variantUrl('1-130.0.2849.68'), {}],
  ['B 最小头 + Origin', variantUrl('1-130.0.2849.68'), { Origin: EDGE_HEADERS.Origin }],
  ['C 最小头 + Edge UA', variantUrl('1-130.0.2849.68'), { 'User-Agent': EDGE_HEADERS['User-Agent'] }],
  ['D Origin + UA + Pragma/Cache-Control（edge-tts 组合）', variantUrl('1-130.0.2849.68'), EDGE_HEADERS],
  ['E 同 D 但 GEC-Version=1-131.0.2903.86', variantUrl('1-131.0.2903.86'), EDGE_HEADERS],
  ['F 同 D 但 GEC-Version=1-133.0.3065.92', variantUrl('1-133.0.3065.92'), EDGE_HEADERS],
  ['G 同 D 但 GEC-Version=1-140.0.3485.14', variantUrl('1-140.0.3485.14'), EDGE_HEADERS],
]

for (const [name, path, headers] of cases) {
  console.log(await handshake({ name, path, headers }))
}
