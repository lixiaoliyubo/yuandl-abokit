/**
 * 探针 #2：Edge TTS 换主机 / 换协议路径能否拿到 101
 * ----------------------------------------------------------------------------
 * 背景：`speech.platform.bing.com/...edge/v1` 在本机全请求头组合均 403（探针 #1），
 * 时钟正常（偏差 2s）、GEC 算法与 edge-tts 一致 → 怀疑端点已迁移到
 * `api.msedgeservices.com/tts/cognitiveservices/websocket/v1`（新版 Edge 所用）。
 *
 * ⚠️ 该假设**已被证伪**（本探针 H–L 全 403，与端点无关）：真因是 **User-Agent 的 Chromium
 *    品牌大版本过旧**——探针 #1/#2 用的都是 130，改成 143 后**旧主机即返回 101**。
 *    完整结论与修法见 README §6.57.1；复现请用 `probe-tts-ws3.mjs`。
 *
 * 运行：node tools/probe-tts-ws2.mjs
 */

import { connect } from 'node:tls'
import { randomBytes, createHash } from 'node:crypto'

const TOKEN = '6A5AA1D4EAFF4E9FB37E23D68491D6F4'

function secMsGec() {
  const epochToFileTime = 116444736000000000n
  let ticks = (BigInt(Date.now()) * 10000n) + epochToFileTime
  ticks -= ticks % 3000000000n
  return createHash('sha256').update(`${ticks}${TOKEN}`, 'ascii').digest('hex').toUpperCase()
}

const EDGE_HEADERS = {
  Origin: 'chrome-extension://jdiccldimpdaibmpdkjnbmckianbfold',
  'User-Agent':
    'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36 Edg/130.0.0.0',
  Pragma: 'no-cache',
  'Cache-Control': 'no-cache',
  'Accept-Encoding': 'gzip, deflate, br',
  'Accept-Language': 'en-US,en;q=0.9',
}

function handshake({ name, host, path, headers = EDGE_HEADERS, timeout = 15000 }) {
  return new Promise((resolve) => {
    const key = randomBytes(16).toString('base64')
    const all = { Host: host, Upgrade: 'websocket', Connection: 'Upgrade', 'Sec-WebSocket-Version': '13', 'Sec-WebSocket-Key': key, ...headers }
    const req = `GET ${path} HTTP/1.1\r\n` + Object.entries(all).map(([k, v]) => `${k}: ${v}\r\n`).join('') + '\r\n'
    const socket = connect({ host, port: 443, servername: host, timeout }, () => socket.write(req))
    let buf = ''
    let done = false
    const finish = (verdict, detail = '') => {
      if (done) return
      done = true
      try { socket.destroy() } catch { /* ignore */ }
      resolve(`${name.padEnd(52)} ${verdict}${detail ? '  ' + detail : ''}`)
    }
    socket.on('data', (chunk) => {
      buf += chunk.toString('latin1')
      if (buf.includes('\r\n\r\n')) {
        const head = buf.split('\r\n\r\n')[0]
        const status = head.split('\r\n')[0]
        const pick = (h) => {
          const m = head.match(new RegExp(`^${h}: (.*)$`, 'mi'))
          return m ? `${h}=${m[1].trim()}` : null
        }
        const detail = ['upgrade', 'sec-websocket-accept', 'content-length', 'x-msedge-ref'].map(pick).filter(Boolean).join(' ')
        finish(status, detail)
      }
    })
    socket.on('timeout', () => finish('TIMEOUT', `(${timeout / 1000}s 无响应)`))
    socket.on('error', (e) => finish('ERROR', e.code ?? e.message))
    socket.on('close', () => finish('CLOSED', '未收到完整响应头'))
  })
}

const gec = secMsGec()
const q = (ver) => `?TrustedClientToken=${TOKEN}&Sec-MS-GEC=${gec}&Sec-MS-GEC-Version=${ver}`

console.log(`GEC = ${gec}\n`)

const cases = [
  // 新版 Edge 走的边缘服务主机（注意路径里没有再带 /consumer）
  ['H msedgeservices + 1-130.0.2849.68', 'api.msedgeservices.com', `/tts/cognitiveservices/websocket/v1${q('1-130.0.2849.68')}`],
  ['I msedgeservices + 1-133.0.3065.92', 'api.msedgeservices.com', `/tts/cognitiveservices/websocket/v1${q('1-133.0.3065.92')}`],
  ['J msedgeservices + 1-140.0.3485.14', 'api.msedgeservices.com', `/tts/cognitiveservices/websocket/v1${q('1-140.0.3485.14')}`],
  // 对照组：旧主机同参数（应仍 403）
  ['K 旧主机 speech.platform（对照）', 'speech.platform.bing.com', `/consumer/speech/synthesize/readaloud/edge/v1${q('1-130.0.2849.68')}`],
  // 不带 TrustedClientToken（看是否 401/403 区分）
  ['L msedgeservices 无 token', 'api.msedgeservices.com', `/tts/cognitiveservices/websocket/v1?Sec-MS-GEC=${gec}&Sec-MS-GEC-Version=1-130.0.2849.68`],
]

for (const [name, host, path] of cases) {
  console.log(await handshake({ name, host, path }))
}
