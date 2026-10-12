/**
 * 本地云音乐桩服务（e2e 用）
 * ----------------------------------------------------------------------------
 *   node tools/stub-cloudmusic-server.mjs [端口]        # 默认 5051
 *
 * 为什么要有它：`verify-music-cloud.mjs` 要验的是「宿主把云音乐链路走对了」——
 * 搜索解析、分页、下载直链、入库、按歌名去重、歌词落库、错误分支的可读性 ——
 * 而不是「用户那个第三方服务今天通不通」。真发第三方接口既慢又不稳定，
 * 更关键的是**没法断言发出去的请求次数**（"二次点播零网络"这条只能靠请求计数证明）。
 *
 * 协议：**照抄用户真实服务的实测形态**（不是 NeteaseCloudMusicApi！）
 *
 *   GET /api/search?keyword={关键字}&page={页码}
 *   → 200 {
 *       keyword, page, totalPages, perPage, count, nextPageUrl, prevPageUrl,
 *       songs: [{ title, artist, album, coverUrl, mp3Url, quarkUrl, songUrl, lrcText }]
 *     }
 *
 * 实测出来的边界行为，桩里一并复刻（`verify-music-cloud.mjs` 逐条断言）：
 *   · 关键字为空        → **400** + `{"error":"keyword 不能为空"}`（错误在 body 里，不在状态码里）
 *   · 漏传 page         → **400** + **空 body**
 *   · page > totalPages → **不是 4xx**：`totalPages` 压成 1、`perPage`/`count` 归零、`songs: []`
 *   · 多余参数(limit/perPage/pageSize/type) → 服务端**直接忽略**，返回不受影响
 *   · 每条结果**内联** `mp3Url`（音频直链）与 `lrcText`（LRC 全文）—— 没有歌曲 id，也没有时长
 *
 * 端点：
 *   GET /api/search?keyword=&page=   搜索（见上）
 *   GET /media/<n>.wav               真实可解码的音频（内存生成的 120 秒 PCM，见 buildWav）
 *   GET /media/cover.svg             封面占位（SVG 音符）
 *   GET /song/<id>/                  歌曲详情页（`songUrl` 指过来，验证脚本不取，只为形态完整）
 *   GET /__requests                  收到的请求清单（断言"二次点播零网络"用；已滤掉 `/__` 控制端点）
 *   GET /__reset                     清空请求记录
 *   GET /__nonce?value=X             换一批歌名（每轮验证前调，保证歌还没入库）
 *   GET /__nonjson*                  200 + 非 JSON（验"地址填错了"的可读错误分支）
 *   GET /__apierror*                 400 + `{"error":"…"}`（验"错误在 body 里"能被提出来）
 *   GET /__apiempty*                 400 + 空 body（验空响应也有可读提示）
 *   GET /__shutdown                  退出进程（脚本收尾用）
 *
 * ⚠️ 只监听 127.0.0.1，不对外。
 */

import { createServer } from 'node:http'

// 默认 5051 而不是 5050：5050 是用户真实服务常用的端口，桩去抢会打起来
const port = Number(process.argv[2] ?? 5051)
const selfBase = `http://127.0.0.1:${port}`

/** 每页条数（真实服务固定 10，不可配 —— 多传 perPage/limit 会被忽略） */
const PER_PAGE = 10

/** 每轮跑验证都用不完的曲目总数：25 首 / 每页 10 = 3 页（第 3 页只 5 首，便于验尾页） */
const TOTAL_SONGS = 25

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

/** 封面占位（SVG 音符） */
const coverSvg = `<svg xmlns="http://www.w3.org/2000/svg" width="64" height="64" viewBox="0 0 64 64">
  <rect width="64" height="64" rx="8" fill="#E8EEF6"/>
  <path d="M40 12v25.2a8 8 0 1 1-4-6.9V20.6l-14 3.5v18.1a8 8 0 1 1-4-6.9V19.4l22-5.5z" fill="#8195B0"/>
</svg>`

/** 收到的业务请求（`{ method, path, query }`），供断言调用次数 */
const requests = []

/**
 * 歌名后缀（本轮跑验证的随机标识）。换一轮就换一批歌名，
 * 让「这首歌还没入库」这个前提每轮都成立。
 */
let nonce = ''

/**
 * 第 `index` 首（1 起）曲目 —— 字段形态照抄真实服务。
 *
 * 刻意的坑位：
 *   · `index % 7 === 3` → **没有 mp3Url**（id 3 / 10 / 17 / 24）：验「无直链」行禁用播放按钮，
 *     以及前端「本页 N 首（M 首无直链）」的提示。第 1 页必有一条。
 *   · `index % 5 === 4` → **没有 lrcText**（id 4 / 9 / 14 / 19 / 24）：验「歌词为空时不去覆盖库里已有歌词」。
 *
 * 歌名里**带关键字**是刻意的：端到端脚本搜 "云桩" 后就能断言界面上真的出现了
 * 这条结果，而不是"表格里随便有几行"。
 *
 * 🔴 歌名还带着 `nonce`（见 `/__nonce`）：验证脚本每轮换一个 nonce，
 * 保证"这首歌还没入库"这个前提成立 —— 不然上一轮下载过的歌会命中
 * 「按歌名+歌手去重」路径，`downloaded` 就不再是 true，断言全乱。
 *
 * 🔴 **`mp3Url` 也必须每轮不同**（所以它带着 `${nonce}`）。踩过的坑：早先只给前一个固定的
 * `/media/t<n>.wav`，于是 `AddByUrlAsync` 那条**同地址幂等**（`SongUrl == url` 就直接返回旧行）
 * 把**上一轮那一行**捞了回来 —— 结果点"A 歌"却在播上一轮同名的旧歌名，界面按歌名判"是不是正在播"
 * 对不上，行内按钮永远不变「停止」，测试超时 60s。真实服务给的直链本来就带时效路径段
 * （如 `/6accae12/…`），每轮不同才是**忠实**的模拟。
 */
function buildSong(keywords, index) {
  const playable = index % 7 !== 3
  const hasLyric = index % 5 !== 4

  return {
    title: `${keywords} 云桩曲 ${index}${nonce}`,
    artist: `云桩歌手 ${(index % 2) + 1}`,
    album: `云桩专辑 ${index}`,
    coverUrl: `${selfBase}/media/cover.svg`,
    mp3Url: playable ? `${selfBase}/media/t${index}-${nonce || 'x'}.wav` : '',
    quarkUrl: `https://pan.quark.cn/s/stub${index}`,
    songUrl: `${selfBase}/song/${index}/`,
    lrcText: hasLyric
      ? `[00:00.00]${keywords} 云桩曲 ${index}\r\n[00:02.50]云桩歌词第二行 ${index}${nonce}\r\n[00:05.00]云桩歌词第三行 ${index}\r\n`
      : '',
  }
}

/** 造一页搜索结果（含越界页那套"压扁"响应）。 */
function buildPage(keywords, page) {
  const totalPages = Math.ceil(TOTAL_SONGS / PER_PAGE)

  // 🔴 越界页：不是 4xx，而是 totalPages 压成 1 + 空列表（真实服务实测如此）
  if (page > totalPages) {
    return {
      keyword: keywords,
      page,
      totalPages: 1,
      perPage: 0,
      count: 0,
      nextPageUrl: '',
      prevPageUrl: page > 1 ? `${selfBase}/so/${encodeURIComponent(keywords)}/${page - 1}/` : '',
      songs: [],
    }
  }

  const start = (page - 1) * PER_PAGE
  const songs = []
  for (let i = start; i < Math.min(start + PER_PAGE, TOTAL_SONGS); i += 1) {
    songs.push(buildSong(keywords, i + 1))
  }

  return {
    keyword: keywords,
    page,
    totalPages,
    perPage: songs.length,
    count: songs.length,
    nextPageUrl: page < totalPages ? `${selfBase}/so/${encodeURIComponent(keywords)}/${page + 1}/` : '',
    prevPageUrl: page > 1 ? `${selfBase}/so/${encodeURIComponent(keywords)}/${page - 1}/` : '',
    songs,
  }
}

function json(res, payload, status = 200) {
  res.writeHead(status, { 'Content-Type': 'application/json; charset=utf-8' })
  res.end(JSON.stringify(payload))
}

const server = createServer((req, res) => {
  const url = new URL(req.url, selfBase)
  const path = url.pathname
  requests.push({ method: req.method, path, query: Object.fromEntries(url.searchParams) })

  /* ---- 静态资源（下载直链真去取这两个） ---- */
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

  // `songUrl` 指过来的详情页；验证脚本不取它，只为形态完整给个 200
  if (path.startsWith('/song/')) {
    res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8' })
    res.end('<!doctype html><title>stub song page</title>stub')
    return
  }

  /* ---- 控制端点（可放在基地址里当"探测某条错误分支"的靶子） ---- */

  // 故意回 200 + 非 JSON：验宿主"地址填错了"那条可读错误分支
  // 用法：把接口地址填成 `{stubBase}/__nonjson`，请求会落到 `/__nonjson/api/search`
  if (path.startsWith('/__nonjson')) {
    res.writeHead(200, { 'Content-Type': 'text/plain; charset=utf-8' })
    res.end('this is definitely not json')
    return
  }

  // 400 + JSON 错误体：验"错误在 body 里"能被提出来（真实服务关键字为空时就是这条）
  if (path.startsWith('/__apierror')) {
    json(res, { error: 'keyword 不能为空' }, 400)
    return
  }

  // 400 + 空 body：验空响应也有可读提示（真实服务漏传 page 时就是这条）
  if (path.startsWith('/__apiempty')) {
    res.writeHead(400, { 'Content-Type': 'application/json; charset=utf-8' })
    res.end()
    return
  }

  if (path === '/__requests') {
    // 控制端点自己不算"业务请求"，否则断言"零网络"永远至少为 1（脚本自己这次抓取就被记进去了）
    json(res, requests.filter((r) => !r.path.startsWith('/__')))
    return
  }

  if (path === '/__reset') {
    requests.length = 0
    json(res, { ok: true })
    return
  }

  if (path === '/__nonce') {
    nonce = url.searchParams.get('value') ?? ''
    json(res, { ok: true, nonce })
    return
  }

  if (path === '/__shutdown') {
    json(res, { ok: true })
    setTimeout(() => process.exit(0), 50)
    return
  }

  /* ---- 业务端点 ---- */
  if (path === '/api/search') {
    const keywords = (url.searchParams.get('keyword') ?? '').trim()

    // 真实服务把错误写在 body 里 + 400
    if (keywords.length === 0) {
      json(res, { error: 'keyword 不能为空' }, 400)
      return
    }

    // page 必传：漏了是 400 + 空 body
    const rawPage = url.searchParams.get('page')
    if (rawPage === null || rawPage.trim().length === 0) {
      res.writeHead(400, { 'Content-Type': 'application/json; charset=utf-8' })
      res.end()
      return
    }

    const page = Number(rawPage)
    // 其余参数（limit / perPage / pageSize / type）一概忽略 —— 真实服务就是忽略
    json(res, buildPage(keywords, Number.isFinite(page) && page >= 1 ? Math.floor(page) : 1))
    return
  }

  res.writeHead(404, { 'Content-Type': 'application/json; charset=utf-8' })
  res.end(JSON.stringify({ error: `unknown endpoint ${path}` }))
})

server.listen(port, '127.0.0.1', () => {
  console.log(`云音乐桩服务已启动：${selfBase}`)
})
