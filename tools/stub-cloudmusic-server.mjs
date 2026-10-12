/**
 * 本地云音乐桩服务（e2e 用）
 * ----------------------------------------------------------------------------
 *   node tools/stub-cloudmusic-server.mjs [端口]        # 默认 3000
 *
 * 为什么要有它：`verify-music-cloud.mjs` 要验的是「宿主把云音乐链路走对了」——
 * 搜索解析、换直链、下载、入库、按歌名去重、歌词落库 —— 而不是
 * 「某个第三方 NeteaseCloudMusicApi 今天通不通」。真发第三方接口既慢又不稳定，
 * 更关键的是**没法断言发出去的请求次数**（"二次点播零网络"这条只能靠请求计数证明）。
 *
 * 协议：与 NeteaseCloudMusicApi 兼容的子集（`/search`、`/song/url/v1`、`/lyric`），
 * 字段形态按**旧版**（`artists` / `album` / `duration`）给，新版 `ar` / `al` / `dt`
 * 的容忍解析由 `verify-music-cloud.mjs` 的 `?shape=new` 分支覆盖。
 *
 * 端点：
 *   GET /search?keywords=&limit=&type=1    搜索结果（歌名里带上关键字，便于断言）
 *   GET /cloudsearch?...                   同 /search（宿主的新版回落端点）
 *   GET /song/url/v1?id=&level=            换直链 → 指回本桩的 /media/<id>.wav
 *   GET /song/url?id=                      旧版换直链（宿主回落端点）
 *   GET /lyric?id=                         LRC 歌词
 *   GET /media/<id>.wav                    真实可解码的音频（内存生成的 120 秒 PCM，见 buildWav）
 *   GET /media/cover.svg                   封面占位（SVG 音符）
 *   GET /__requests                        收到的请求清单（断言"二次点播零网络"用；不含 `/__` 控制端点）
 *   GET /__reset                           清空请求记录
 *   GET /__nonjson*                        200 + 非 JSON（验"接口地址填错了"的可读错误分支）
 *   GET /__shape?mode=old|new|fallback     切换返回结构：
 *                                            `old`      两端点都回旧字段（默认）；
 *                                            `new`      两端点都回新字段 ar/al/dt；
 *                                            `fallback` 让 /search 回"认不出"的空结构，
 *                                                       逼宿主自己回落到 /cloudsearch（新字段）
 *   GET /__nonce?value=X                   换一批歌名（每轮验证前调，保证歌还没入库）
 *   GET /__shutdown                        退出进程（脚本收尾用）
 *
 * ⚠️ 只监听 127.0.0.1，不对外。
 */

import { createServer } from 'node:http'

const port = Number(process.argv[2] ?? 3000)
const selfBase = `http://127.0.0.1:${port}`

/**
 * 生成一段真实可解码的 PCM WAV（8kHz 单声道 16bit，440Hz 正弦）。
 *
 * 🔴 **必须够长**（这里 120 秒）：播放引擎在「列表循环」模式下，音频一播完就会触发
 * `PlaybackEnded` → 从队列里把歌重新播起来。若给个 3 秒的短音频，测试期间每秒都在
 * "播完→重播"，会把"停止播放/切歌"这些操作**冲掉**（症状：点了停止仍在播、
 * 点了另一首却还是原来那首）—— 那是音频太短造成的假象，不是产品缺陷。
 *
 * 直接在内存里生成而不是提交一个 .wav 文件：仓库里少一个近 2MB 的二进制，
 * 时长也成为一个显式常量。
 */
function buildWav(seconds = 120) {
  const rate = 8000
  const frames = rate * seconds
  const dataBytes = frames * 2
  const buffer = Buffer.alloc(44 + dataBytes)

  buffer.write('RIFF', 0)
  buffer.writeUInt32LE(36 + dataBytes, 4)
  buffer.write('WAVE', 8)
  buffer.write('fmt ', 12)
  buffer.writeUInt32LE(16, 16)
  buffer.writeUInt16LE(1, 20) // PCM
  buffer.writeUInt16LE(1, 22) // mono
  buffer.writeUInt32LE(rate, 24)
  buffer.writeUInt32LE(rate * 2, 28)
  buffer.writeUInt16LE(2, 32)
  buffer.writeUInt16LE(16, 34)
  buffer.write('data', 36)
  buffer.writeUInt32LE(dataBytes, 40)

  for (let i = 0; i < frames; i += 1) {
    buffer.writeInt16LE(Math.round(12000 * Math.sin((2 * Math.PI * 440 * i) / rate)), 44 + i * 2)
  }

  return buffer
}

const wav = buildWav()

/** 1×1 透明 PNG */
const coverSvg = `<svg xmlns="http://www.w3.org/2000/svg" width="64" height="64" viewBox="0 0 64 64">
  <rect width="64" height="64" rx="8" fill="#E8EEF6"/>
  <path d="M40 12v25.2a8 8 0 1 1-4-6.9V20.6l-14 3.5v18.1a8 8 0 1 1-4-6.9V19.4l22-5.5z" fill="#8195B0"/>
</svg>`

/** 收到的请求（`{ method, path, query }`），供断言调用次数 */
const requests = []

/**
 * 返回结构档位：
 *   · `old`      —— 旧字段 `artists` / `album` / `duration`（默认）
 *   · `new`      —— 新字段 `ar` / `al` / `dt`
 *   · `fallback` —— `/search` 回一个"结构认不出"的空壳，逼宿主回落到 `/cloudsearch`（新字段）
 */
let shapeMode = 'old'

/**
 * 歌名后缀（本轮跑验证的随机标识）。换一轮就换一批歌名，
 * 让「这首歌还没入库」这个前提每轮都成立。
 */
let nonce = ''

/**
 * 造三条搜索结果。
 *
 * 歌名里**带关键字**是刻意的：端到端脚本搜 "云桩" 后就能断言界面上真的出现了
 * 这条结果，而不是"表格里随便有几行"。
 *
 * 🔴 歌名还带着 `nonce`（见 `/__nonce`）：验证脚本每轮换一个 nonce，
 * 保证"这首歌还没入库"这个前提成立 —— 不然上一轮下载过的歌会命中
 * 「按歌名+歌手去重」路径，`downloaded` 就不再是 true，断言全乱。
 */
function buildSongs(keywords, limit, shape) {
  const count = Math.max(1, Math.min(Number(limit) || 30, 3))
  const songs = []

  for (let i = 1; i <= count; i += 1) {
    const id = 1000 + i
    const base = {
      id,
      name: `${keywords} 测试曲 ${i}${nonce}`,
      album: { name: `云桩专辑 ${i}`, picUrl: `${selfBase}/media/cover.svg` },
      duration: 180000 + i * 1000,
    }

    songs.push(
      shape === 'new'
        ? { ...base, ar: [{ name: `云桩歌手 ${i}` }], al: base.album, dt: base.duration }
        : { ...base, artists: [{ name: `云桩歌手 ${i}` }] },
    )
  }

  return songs
}

function json(res, payload) {
  const body = JSON.stringify(payload)
  res.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8' })
  res.end(body)
}

const server = createServer((req, res) => {
  const url = new URL(req.url, selfBase)
  const path = url.pathname
  requests.push({ method: req.method, path, query: Object.fromEntries(url.searchParams) })

  /* ---- 音频与封面（下载直链真去取这两个） ---- */
  if (path === '/media/cover.svg') {
    res.writeHead(200, { 'Content-Type': 'image/svg+xml; charset=utf-8' })
    res.end(coverSvg)
    return
  }

  if (path.startsWith('/media/')) {
    res.writeHead(200, { 'Content-Type': 'audio/wav', 'Content-Length': wav.length })
    res.end(wav)
    return
  }

  /* ---- 抓取与收尾 ---- */
  if (path === '/__requests') {
    // 控制端点自己不算"业务请求"，否则断言"零网络"永远至少为 1（脚本自己这次抓取就被记进去了）
    json(res, requests.filter((r) => !r.path.startsWith('/__')))
    return
  }

  // 故意回 200 + 非 JSON：验宿主"地址填错了"那条可读错误分支
  if (path.startsWith('/__nonjson')) {
    res.writeHead(200, { 'Content-Type': 'text/plain; charset=utf-8' })
    res.end('this is definitely not json')
    return
  }

  if (path === '/__reset') {
    requests.length = 0
    json(res, { ok: true })
    return
  }

  if (path === '/__shutdown') {
    json(res, { ok: true })
    setTimeout(() => process.exit(0), 50)
    return
  }

  if (path === '/__shape') {
    const mode = url.searchParams.get('mode') ?? 'old'
    if (!['old', 'new', 'fallback'].includes(mode)) {
      res.writeHead(400, { 'Content-Type': 'application/json; charset=utf-8' })
      res.end(JSON.stringify({ ok: false, message: 'mode 只能是 old / new / fallback' }))
      return
    }
    shapeMode = mode
    json(res, { ok: true, mode })
    return
  }

  if (path === '/__nonce') {
    nonce = url.searchParams.get('value') ?? ''
    json(res, { ok: true, nonce })
    return
  }

  /* ---- 兼容端点 ---- */
  if (path === '/search' || path === '/cloudsearch') {
    // fallback 档：/search 故意回"结构认不出"（有 result 没有 songs）——
    // 宿主应把它当"试下一个端点"而不是报错，最终落到 /cloudsearch
    if (shapeMode === 'fallback' && path === '/search') {
      json(res, { code: 200, result: {} })
      return
    }

    const shape = shapeMode === 'old' ? 'old' : 'new'
    const keywords = url.searchParams.get('keywords') ?? ''
    const songs = buildSongs(keywords, url.searchParams.get('limit'), shape)
    json(res, { code: 200, result: { songCount: songs.length, songs } })
    return
  }

  if (path === '/song/url/v1' || path === '/song/url') {
    const id = url.searchParams.get('id') ?? '0'
    json(res, {
      code: 200,
      data: [{ id: Number(id), url: `${selfBase}/media/${id}.wav`, br: 128000, size: wav.length }],
    })
    return
  }

  if (path === '/lyric') {
    json(res, {
      code: 200,
      lrc: { lyric: '[00:00.00]云桩歌词第一行\n[00:01.00]云桩歌词第二行\n' },
    })
    return
  }

  res.writeHead(404, { 'Content-Type': 'application/json; charset=utf-8' })
  res.end(JSON.stringify({ code: 404, message: `unknown endpoint ${path}` }))
})

server.listen(port, '127.0.0.1', () => {
  console.log(`云音乐桩服务已启动：${selfBase}`)
})
