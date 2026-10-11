/**
 * 本地 AI 桩服务（e2e 用）
 * ----------------------------------------------------------------------------
 *   node tools/stub-ai-server.mjs [端口]        # 默认 8765
 *
 * 为什么要有它：`verify-chat.mjs` 要验的是「宿主把请求拼对了、把 SSE 帧收全了」，
 * 而不是「GiteeAI 今天通不通」。真发第三方接口既慢又不稳定，还会消耗配额，
 * 更关键的是**没法断言发出去的字节**。
 *
 * 与 `tools/oracle-chat/StubServer.cs` 的分工：
 *   · `StubServer.cs` —— 给**参考预言机**用，跑在 .NET 内、与旧实现同进程，比对请求体逐字节；
 *   · 本文件 —— 给**端到端**用，跨进程，供宿主经真实 HTTP 访问，并把收到的请求留给脚本断言。
 *
 * 端点：
 *   GET  /v1/models              模型列表（含一个 `Coder` + `Instruct` 的 Id，用于验证默认选中）
 *   POST /v1/chat/completions    SSE 流式回复（分片间隔由 `/__delay` 控制）
 *   GET  /__last                 最近一次收到的请求（方法/路径/头/正文），供断言
 *   POST /__reset                清空抓取记录
 *   GET  /__delay?ms=N           设置每片间隔（毫秒，默认 120）；取消测试要调大
 *   GET  /__malformed?on=1|0     插入一条畸形帧（未闭合 JSON），触发宿主的 JsonException 分支
 *   GET  /__shutdown             退出进程（脚本收尾用）
 *
 * ⚠️ 只监听 127.0.0.1，不对外。
 */

import { createServer } from 'node:http'

const port = Number(process.argv[2] ?? 8765)

/** 每次流式回复推送的内容分片（拼起来就是完整的 AI 回复） */
const CONTENT_FRAMES = ['你好', '，这是一段', '流式回复。']

/** 一条 SSE 数据帧 */
const sse = (payload) => `data: ${JSON.stringify(payload)}\n\n`

/**
 * 完整帧序列 —— 中间**故意混入各类非内容帧**，用来验证宿主解析器的取舍
 * （这些取舍在 `tools/oracle-chat` 里已与旧实现逐条比对过，两边必须一致）：
 *   · `: keep-alive` 注释行       → 不以 `data: ` 开头，应被跳过；
 *   · `data: {}` / `data: null`   → 旧 `IsNullOrEmpty` 语义判空，应被跳过；
 *   · `data:`（无空格）            → 不以 `data: ` 开头，应被跳过；
 *   · `choices: []`（用量帧）      → 无 choice，应被跳过；
 *   · `delta: {}`（无 content）    → 无正文，应被跳过；
 *   · `delta.content === null`    → 无正文，应被跳过。
 *
 * ⚠️ `[DONE]` 由 `streamFrames` 在帧序列之后补发（真实服务也是"发完收尾再关连接"）。
 *    旧实现遇 `[DONE]` 只是 `continue`、**并不终止循环**，靠连接关闭才结束 ——
 *    这条已由 `tools/oracle-chat` 的「`[DONE]` 之后的帧」场景取证，此处不再重复探针
 *    （若在这里塞一帧，两边都会把它当正文收下）。
 */
function buildFrames() {
  // 畸形帧模式：塞一条**未闭合的 JSON**，用来确定性地触发宿主的 `JsonException` 分支
  // （旧版同样会抛；那条分支才会把消息角色改成 `system`，而"用户点停止"不会）
  const malformed = malformedFrames ? ['data: {"choices":[\n\n'] : []
  return [
    sse({ choices: [{ index: 0, delta: { role: 'assistant', content: CONTENT_FRAMES[0] } }] }),
    ': keep-alive\n\n',
    ...malformed,
    sse({ choices: [{ index: 0, delta: { content: CONTENT_FRAMES[1] } }] }),
    'data: {}\n\n',
    'data: null\n\n',
    'data:\n\n',
    sse({ choices: [] }),
    sse({ choices: [{ index: 0, delta: { content: CONTENT_FRAMES[2] } }] }),
    sse({ choices: [{ index: 0, delta: {} }], usage: { total_tokens: 42 } }),
    sse({ choices: [{ index: 0, delta: { content: null } }] }),
  ]
}

/** 每片之间的间隔（毫秒） */
let frameDelayMs = 120

/** 是否插入畸形帧（触发宿主的 JsonException 分支） */
let malformedFrames = false

/** 最近一次收到的请求 */
let lastRequest = null

const MODELS = [
  { id: 'plain-model', object: 'model', owned_by: 'stub' },
  // 必须排在后面才说明「默认选中」是挑出来的、而不是取第一条
  { id: 'Qwen2.5-Coder-32B-Instruct', object: 'model', owned_by: 'stub' },
]

/** 读取请求正文 */
function readBody(req) {
  return new Promise((resolve) => {
    const chunks = []
    req.on('data', (chunk) => chunks.push(chunk))
    req.on('end', () => resolve(Buffer.concat(chunks).toString('utf8')))
  })
}

function sendJson(res, status, payload) {
  const body = JSON.stringify(payload)
  res.writeHead(status, {
    'Content-Type': 'application/json; charset=utf-8',
    'Content-Length': Buffer.byteLength(body),
  })
  res.end(body)
}

/** 逐帧写 SSE（**不写 Content-Length**，靠关连接表示流结束 —— 与真实 SSE 一致） */
function streamFrames(res, frames) {
  res.writeHead(200, {
    'Content-Type': 'text/event-stream; charset=utf-8',
    'Cache-Control': 'no-cache',
    Connection: 'keep-alive',
  })

  let index = 0
  let aborted = false
  res.on('close', () => {
    aborted = true
  })

  const timer = setInterval(() => {
    if (aborted) {
      clearInterval(timer)
      return
    }
    if (index >= frames.length) {
      clearInterval(timer)
      res.write('data: [DONE]\n\n')
      res.end()
      return
    }
    res.write(frames[index])
    index += 1
  }, frameDelayMs)
}

const server = createServer(async (req, res) => {
  const url = new URL(req.url, `http://127.0.0.1:${port}`)
  const path = url.pathname

  if (path === '/__shutdown') {
    sendJson(res, 200, { ok: true })
    setTimeout(() => process.exit(0), 50)
    return
  }

  if (path === '/__reset') {
    lastRequest = null
    frameDelayMs = 120
    malformedFrames = false
    sendJson(res, 200, { ok: true })
    return
  }

  if (path === '/__malformed') {
    malformedFrames = url.searchParams.get('on') !== '0'
    sendJson(res, 200, { ok: true, malformedFrames })
    return
  }

  if (path === '/__delay') {
    frameDelayMs = Number(url.searchParams.get('ms') ?? '120')
    sendJson(res, 200, { ok: true, frameDelayMs })
    return
  }

  if (path === '/__last') {
    sendJson(res, 200, lastRequest ?? { none: true })
    return
  }

  if (path === '/v1/models' && req.method === 'GET') {
    sendJson(res, 200, { object: 'list', data: MODELS })
    return
  }

  if (path === '/v1/chat/completions' && req.method === 'POST') {
    const body = await readBody(req)
    lastRequest = {
      method: req.method,
      path,
      contentType: req.headers['content-type'] ?? null,
      authorization: req.headers['authorization'] ?? null,
      userAgent: req.headers['user-agent'] ?? null,
      body,
    }

    streamFrames(res, buildFrames())
    return
  }

  sendJson(res, 404, { error: { message: `stub: 未实现的路径 ${path}` } })
})

server.listen(port, '127.0.0.1', () => {
  console.log(`AI 桩服务已启动：http://127.0.0.1:${port}/v1/`)
  console.log(`  模型：${MODELS.map((m) => m.id).join(' / ')}`)
  console.log(`  分片：${CONTENT_FRAMES.join('')}（间隔 ${frameDelayMs}ms）`)
})
