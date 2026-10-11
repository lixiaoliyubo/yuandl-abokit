/**
 * 探针 #3：Edge TTS 403 —— 权威复现（UA 品牌大版本 + DNS 落点 + 版本号 + 参数删减）
 * ----------------------------------------------------------------------------
 * 🔴 **结论（README §6.57.1）**：403 的真因是 **User-Agent 里的 Chromium 品牌大版本过旧**。
 *    受控对照（同一秒 / 同一 GEC / 同一主机）：**130 → 403，143 → 101**；
 *    `Sec-MS-GEC-Version` 与 `Accept-Encoding` **均无影响**。
 *    另一组对照证明服务端在**按参数**报错、而非按来源 IP 封禁：
 *    无 query → **401**、只给 GEC 不给 token → **401**、只给 token 不给 GEC → **403**。
 *
 * 探针 #1/#2 的假设均已被本探针证伪（留档避免重走）：
 *   ·「少发请求头」——不是，那批探针的 UA 全部是 130，本来就踩在雷上；
 *   ·「GEC 版本号漂移」——不是，四段式完整版本号同样 403；
 *   ·「主机迁移到 api.msedgeservices.com」——不是，而且**新主机即便配上正确 UA 仍 403**
 *     （②b 组），故正确组合是「**旧主机 + 新 UA**」，不要往新主机"迁移"；
 *   ·「本地时钟偏」——不是，与微软 `Date:` 头仅差 2 秒；
 *   ·「IP 被封」——不是，401/403 可区分证明是参数校验。
 *
 * 运行：node tools/probe-tts-ws3.mjs
 */

import { connect } from 'node:tls'
import { lookup } from 'node:dns/promises'
import { randomBytes, createHash } from 'node:crypto'

const TOKEN = '6A5AA1D4EAFF4E9FB37E23D68491D6F4'

function secMsGec() {
  const epochToFileTime = 116444736000000000n
  let ticks = (BigInt(Date.now()) * 10000n) + epochToFileTime
  ticks -= ticks % 3000000000n
  return createHash('sha256').update(`${ticks}${TOKEN}`, 'ascii').digest('hex').toUpperCase()
}

/**
 * 构造握手头。
 * @param uaMajor User-Agent 里的 Chromium **品牌大版本**（经隔离实验证明的决定性因子）。
 */
function edgeHeaders(uaMajor) {
  return {
    Origin: 'chrome-extension://jdiccldimpdaibmpdkjnbmckianbfold',
    'User-Agent':
      'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) ' +
      `Chrome/${uaMajor}.0.0.0 Safari/537.36 Edg/${uaMajor}.0.0.0`,
    Pragma: 'no-cache',
    'Cache-Control': 'no-cache',
    'Accept-Encoding': 'gzip, deflate, br, zstd',
    'Accept-Language': 'en-US,en;q=0.9',
  }
}

/** 与 `EdgeTTSService.ChromiumFullVersion` 对齐的参考实现版本（edge-tts constants.py）。 */
const CHROMIUM_FULL_VERSION = '143.0.3650.75'

function handshake({ name, host, path, headers = edgeHeaders(143), timeout = 15000 }) {
  return new Promise((resolve) => {
    const key = randomBytes(16).toString('base64')
    const all = { Host: host, Upgrade: 'websocket', Connection: 'Upgrade', 'Sec-WebSocket-Version': '13', 'Sec-WebSocket-Key': key, ...headers }
    const req = `GET ${path || '/'} HTTP/1.1\r\n` + Object.entries(all).map(([k, v]) => `${k}: ${v}\r\n`).join('') + '\r\n'
    const socket = connect({ host, port: 443, servername: host, timeout }, () => socket.write(req))
    let buf = ''
    let done = false
    const finish = (verdict, detail = '') => {
      if (done) return
      done = true
      try { socket.destroy() } catch { /* ignore */ }
      resolve(`${name.padEnd(50)} ${verdict}${detail ? '  ' + detail : ''}`)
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
        const detail = ['upgrade', 'content-length', 'x-msedge-ref', 'server', 'x-azure-ref']
          .map(pick).filter(Boolean).join(' ')
        finish(status, detail)
      }
    })
    socket.on('timeout', () => finish('TIMEOUT', `(${timeout / 1000}s 无响应)`))
    socket.on('error', (e) => finish('ERROR', e.code ?? e.message))
    socket.on('close', () => finish('CLOSED', '未收到完整响应头'))
  })
}

/* ── ① DNS 落点 ── */
console.log('── DNS 落点 ──')
for (const host of ['speech.platform.bing.com', 'api.msedgeservices.com', 'www.bing.com']) {
  try {
    const addrs = await lookup(host, { all: true })
    console.log(`${host.padEnd(30)} → ${addrs.map((a) => `${a.address}(${a.family})`).join(', ')}`)
  } catch (e) {
    console.log(`${host.padEnd(30)} → DNS 失败: ${e.code ?? e.message}`)
  }
}

const gec = secMsGec()
console.log(`\nGEC = ${gec}  (UTC ${new Date().toISOString()})\n`)

/* ── ① 决定性因子：UA 品牌大版本（2×2 因子隔离） ── */
const q = (ver) => `?TrustedClientToken=${TOKEN}&Sec-MS-GEC=${gec}&Sec-MS-GEC-Version=${ver}`
const OLD = '/consumer/speech/synthesize/readaloud/edge/v1'
const NEW = '/tts/cognitiveservices/websocket/v1'

console.log('── ① 因子隔离：UA 品牌大版本 × Accept-Encoding（GV 固定为当前完整版本）──')
for (const uaMajor of [130, 143]) {
  for (const acceptEncoding of ['gzip, deflate, br', 'gzip, deflate, br, zstd']) {
    const headers = { ...edgeHeaders(uaMajor), 'Accept-Encoding': acceptEncoding }
    console.log(
      await handshake({
        name: `UA=${uaMajor}  AE=${acceptEncoding.includes('zstd') ? 'br,zstd' : 'br'}`,
        host: 'speech.platform.bing.com',
        path: `${OLD}${q(`1-${CHROMIUM_FULL_VERSION}`)}`,
        headers,
      }),
    )
  }
}

console.log('\n── ①b 反向验证：新 UA 配**旧** GEC-Version（证明版本号不是决定因子）──')
for (const ver of ['1-130.0.2849.68', '1-138.0.3351.65']) {
  console.log(
    await handshake({ name: `UA=143  GV=${ver}`, host: 'speech.platform.bing.com', path: `${OLD}${q(ver)}`, headers: edgeHeaders(143) }),
  )
}

/* ── ② 完整四段版本号 + ③ 参数删减 ── */
console.log('\n── ② 完整四段版本号（旧主机 / 新 UA）──')
for (const ver of ['1-140.0.3485.14', '1-142.0.3595.48', `1-${CHROMIUM_FULL_VERSION}`]) {
  console.log(await handshake({ name: ver, host: 'speech.platform.bing.com', path: `${OLD}${q(ver)}`, headers: edgeHeaders(143) }))
}

console.log('\n── ②b 新主机（api.msedgeservices.com / 新 UA）──')
for (const ver of ['1-140.0.3485.14', `1-${CHROMIUM_FULL_VERSION}`]) {
  console.log(await handshake({ name: ver, host: 'api.msedgeservices.com', path: `${NEW}${q(ver)}`, headers: edgeHeaders(143) }))
}

console.log('\n── ③ 参数删减（证明「按参数报错」而非「按来源封禁」）──')
console.log(await handshake({ name: 'M 旧主机 无任何 query', host: 'speech.platform.bing.com', path: OLD, headers: edgeHeaders(143) }))
console.log(await handshake({ name: 'N 旧主机 仅 token', host: 'speech.platform.bing.com', path: `${OLD}?TrustedClientToken=${TOKEN}`, headers: edgeHeaders(143) }))
console.log(await handshake({ name: 'O 旧主机 仅 GEC', host: 'speech.platform.bing.com', path: `${OLD}?Sec-MS-GEC=${gec}&Sec-MS-GEC-Version=1-${CHROMIUM_FULL_VERSION}`, headers: edgeHeaders(143) }))
console.log(await handshake({ name: 'P 旧主机 故意坏 GEC（对照）', host: 'speech.platform.bing.com', path: `${OLD}?TrustedClientToken=${TOKEN}&Sec-MS-GEC=DEADBEEF&Sec-MS-GEC-Version=1-${CHROMIUM_FULL_VERSION}`, headers: edgeHeaders(143) }))

console.log('\n判据：① 组里 UA=143 应为 101、UA=130 应为 403（AE 无关）；③ 组里 401/403 应可区分。')
