/**
 * AI 助手（ChatPage）—— 端到端验证
 * ----------------------------------------------------------------------------
 *   node tools/stub-ai-server.mjs 8765          # 先起桩服务
 *   node tools/verify-chat.mjs 9222             # 再跑本脚本
 *
 * 覆盖三段链路：
 *   1. **宿主 → AI 平台**（对桩服务断言**发出去的字节**：模型、上下文、采样参数、鉴权头）；
 *   2. **宿主 → 前端**（SSE 分片经 `chat.delta` 回推、`chat.done` 收尾，含"非内容帧"过滤）；
 *   3. **前端 → 远程库**（`ChatSession_Info` / `ChatMessage_Info` 的落库形状与旧版怪癖）。
 *
 * ⚠️ 会往**会话/消息表写真数据**（新建会话 + 两条消息 + 一条取消消息），跑完自行删除。
 *    仍建议用隔离库启动宿主（`YUANDL_DB_CONNECTION` + `YUANDL_DB_TYPE=Sqlite`）；
 *    用默认配置跑会写到远程 TiDB —— 建的是自己的会话、跑完删掉，不影响既有历史。
 *
 * 🔴 宿主必须以指向桩服务的基地址启动，否则会去请求真的 GiteeAI：
 *      set YUANDL_AI_BASE_GITEEAI=http://127.0.0.1:8765/v1/
 *
 * 剪贴板段（右键「复制」→ 蛇形命名）遇到剪贴板被第三方占用时**跳过**，不判失败
 * （同 `verify-clipboard.mjs` 的处置）。
 */

import { connectCdp } from './lib/cdp.mjs'

const cdpPort = process.argv[2] ?? '9222'
const stubPort = process.argv[3] ?? '8765'
const stub = `http://127.0.0.1:${stubPort}`

/** 桩服务推的三片正文（与 stub-ai-server.mjs 的 CONTENT_FRAMES 保持一致） */
const REPLY = '你好，这是一段流式回复。'

let passed = 0
const failures = []
const notes = []

function check(name, actual, expected) {
  if (actual === expected) {
    passed += 1
  } else {
    failures.push(`${name}\n     期望: ${JSON.stringify(expected)}\n     实际: ${JSON.stringify(actual)}`)
  }
}

function skip(name, reason) {
  notes.push(`${name}（跳过：${reason}）`)
}

const sleep = (ms) => new Promise((r) => setTimeout(r, ms))

/** 轮询直到 `probe()` 为真（返回它的值），超时返回最后一次结果 */
async function until(probe, timeoutMs = 8000, intervalMs = 200) {
  const deadline = Date.now() + timeoutMs
  let value = await probe()
  while (!value && Date.now() < deadline) {
    await sleep(intervalMs)
    value = await probe()
  }
  return value
}

/** 在页面里设置 el-input（textarea）的值并派发 input 事件，让 Vue 的 v-model 收到 */
function setTextExpression(selector, text) {
  return `(() => {
    const el = document.querySelector(${JSON.stringify(selector)})
    if (!el) return false
    el.value = ${JSON.stringify(text)}
    el.dispatchEvent(new Event('input', { bubbles: true }))
    return true
  })()`
}

const { ev, callNative, close } = await connectCdp(cdpPort)

/** 本次测试新建的会话 Id（收尾时连带其消息一起删） */
let createdSessionId = 0
let createdSessionKey = ''
let clipboardBlocked = null

try {
  /* ------------------------------------------------------------------ */
  /* 0. 前置：桩服务可达                                                  */
  /* ------------------------------------------------------------------ */

  const reset = await fetch(`${stub}/__reset`, { method: 'POST' }).then((r) => r.json())
  check('桩服务可达（/__reset）', reset.ok, true)

  /* ------------------------------------------------------------------ */
  /* 1. 页面挂载 + 模型列表加载                                           */
  /* ------------------------------------------------------------------ */

  await ev(`location.hash = '#/management/chat'; 'ok'`)
  check(
    '页面挂载 .chat-page',
    await until(() => ev(`!!document.querySelector('.chat-page')`)),
    true,
  )

  // 模型列表来自桩服务；`pickPreferredModel` 应挑中「Coder + Instruct」那一条（列表里的**第二条**）
  const modelText = await until(async () => {
    const text = await ev(
      `(document.querySelector('.model-select')?.innerText ?? '').trim()`,
    )
    return text.includes('Qwen2.5-Coder-32B-Instruct') ? text : ''
  })
  check('模型下拉默认选中 Coder+Instruct 模型', modelText.includes('Qwen2.5-Coder-32B-Instruct'), true)

  /* ------------------------------------------------------------------ */
  /* 2. 新建会话（落库形状对齐旧版硬编码值）                              */
  /* ------------------------------------------------------------------ */

  await ev(`document.querySelector('.new-session').click(); 'ok'`)
  await sleep(900)

  const sessions = (await callNative('DataList', 'ChatSession_Info')).data?.rows ?? []
  const mine = sessions
    .filter((row) => typeof row.name === 'string' && row.name.startsWith('新会话 '))
    .sort((a, b) => b.id - a.id)[0]

  check('新建会话已落库 ChatSession_Info', mine != null, true)
  createdSessionId = mine?.id ?? 0
  createdSessionKey = mine?.sessionId ?? ''

  check('会话名以「新会话 」开头', (mine?.name ?? '').startsWith('新会话 '), true)
  // 旧版硬编码（与当前平台/模型选择无关）
  check('Provider 硬编码 DeepSeek', mine?.provider ?? null, 'DeepSeek')
  check('Model 硬编码 deepseek-chat', mine?.model ?? null, 'deepseek-chat')
  check('Content 为空串（NOT NULL 列已填）', mine?.content ?? null, '')
  check('SessionId 为 32 位无连字符', /^[0-9a-f]{32}$/.test(createdSessionKey), true)
  check('CreateTime 已填（NOT NULL 列）', typeof mine?.createTime === 'string', true)
  check('页面左侧列表已出现该会话', await ev(`document.body.innerText.includes(${JSON.stringify(mine?.name ?? '')})`), true)

  /* ------------------------------------------------------------------ */
  /* 3. 发送 → 流式接收 → 落库                                            */
  /* ------------------------------------------------------------------ */

  const userText = `验证消息 ${Date.now()}`
  check('写入输入框', await ev(setTextExpression('.message-input textarea', userText)), true)
  await ev(`document.querySelector('.send-btn').click(); 'ok'`)

  const streamed = await until(
    () => ev(`document.body.innerText.includes(${JSON.stringify(REPLY)})`),
    10000,
  )
  check('流式回复完整出现在页面上', streamed, true)

  const saved = await until(async () => {
    const rows = (await callNative('DataList', 'ChatMessage_Info')).data?.rows ?? []
    const mineRows = rows.filter((row) => row.sessionId === createdSessionKey)
    return mineRows.length >= 2 ? mineRows : null
  })

  check('两条消息已落库', Array.isArray(saved) && saved.length === 2, true)
  const userRow = (saved ?? []).find((row) => row.role === 'user')
  const aiRow = (saved ?? []).find((row) => row.role === 'assistant')
  check('用户消息正文一致', userRow?.content ?? null, userText)
  check('AI 消息正文为拼装后的完整回复', aiRow?.content ?? null, REPLY)
  // 🔴 保留怪癖：一问一答 sort 同值
  check('保留怪癖：一问一答 Sort 同值', userRow?.sort ?? -1, aiRow?.sort ?? -2)
  check('消息带 CreateTime', typeof aiRow?.createTime === 'string', true)

  // 会话摘要被更新成"最后一次用户输入"
  const afterSend = ((await callNative('DataList', 'ChatSession_Info')).data?.rows ?? []).find(
    (row) => row.id === createdSessionId,
  )
  check('会话摘要更新为用户输入', afterSend?.content ?? null, userText)
  // 🔴 保留 Bug：Provider 也被写成模型名
  check('保留 Bug：Provider 被写成模型名', afterSend?.provider ?? null, 'Qwen2.5-Coder-32B-Instruct')
  check('会话 Model 被写成模型名', afterSend?.model ?? null, 'Qwen2.5-Coder-32B-Instruct')
  // 有意差异：PATCH 语义不再把 CreateBy 抹成 NULL
  check('CreateBy 未被写坏（PATCH 语义）', afterSend?.createBy ?? null, mine?.createBy ?? null)

  /* --- 断言"发出去的字节"（桩服务抓到的请求） --- */

  const captured = await fetch(`${stub}/__last`).then((r) => r.json())
  check('桩服务收到了 chat/completions 请求', captured.path ?? null, '/v1/chat/completions')
  check('Content-Type 为 application/json', (captured.contentType ?? '').startsWith('application/json'), true)
  check('带 Authorization: Bearer（Key 由宿主注入）', (captured.authorization ?? '').startsWith('Bearer '), true)

  let body = null
  try {
    body = JSON.parse(captured.body)
  } catch {
    failures.push('请求体不是合法 JSON')
  }
  check('请求体 stream=true', body?.stream, true)
  check('请求体 model 为选中模型', body?.model ?? null, 'Qwen2.5-Coder-32B-Instruct')
  // 采样参数由宿主按旧版常量装配
  check('请求体 max_tokens=2000', body?.max_tokens ?? null, 2000)
  check('请求体 temperature=0.7', body?.temperature ?? null, 0.7)
  check('请求体 top_p=0.7', body?.top_p ?? null, 0.7)
  // 🔴 保留怪癖：聊天却强制 JSON 对象格式
  check('保留怪癖：response_format.type=json_object', body?.response_format?.type ?? null, 'json_object')
  // 🔴 `tool_choice` 必须**出现在**请求体里（旧模型没写 IgnoreCondition → null 也发出去）
  check('请求体含 tool_choice=null', 'tool_choice' in (body ?? {}), true)
  check('上下文只含本轮用户消息', JSON.stringify(body?.messages ?? null), JSON.stringify([
    { role: 'user', content: userText },
  ]))

  /* ------------------------------------------------------------------ */
  /* 4. 取消（「停止」）→ 取消的消息角色落成 system                        */
  /* ------------------------------------------------------------------ */

  await fetch(`${stub}/__delay?ms=900`)
  const cancelText = `取消测试 ${Date.now()}`
  const beforeCards = await ev(`document.querySelectorAll('.message-card').length`)
  await ev(setTextExpression('.message-input textarea', cancelText))
  await ev(`document.querySelector('.send-btn').click(); 'ok'`)

  // 等到「用户消息 + AI 占位」两张卡片都上屏
  const grew = await until(
    () => ev(`document.querySelectorAll('.message-card').length >= ${beforeCards + 2}`),
    8000,
  )
  check('取消测试：用户消息与 AI 占位已上屏', grew, true)

  // 桩服务 900ms 才推第一片 —— 等这一片到齐再点「停止」，才能验"部分正文也被落库"
  const partial = await until(
    () =>
      ev(
        `(() => { const cards = document.querySelectorAll('.message-card'); return cards.length > 0 && cards[cards.length - 1].innerText.includes('你好') })()`,
      ),
    8000,
  )
  check('取消前已收到部分回复', partial, true)
  check('生成中按钮变为「停止」', await ev(`document.querySelector('.send-btn').innerText.trim()`), '停止')

  await ev(`document.querySelector('.send-btn').click(); 'ok'`)

  const backToSend = await until(
    () => ev(`document.querySelector('.send-btn').innerText.trim() === '发送'`),
    8000,
  )
  check('取消后按钮复位为「发送」', backToSend, true)

  const cancelRow = await until(async () => {
    const rows = (await callNative('DataList', 'ChatMessage_Info')).data?.rows ?? []
    return rows.find((row) => row.sessionId === createdSessionKey && row.content === cancelText) ?? null
  })
  check('取消后用户消息已落库', cancelRow?.role ?? null, 'user')

  const cancelAiRow = await until(async () => {
    const rows = (await callNative('DataList', 'ChatMessage_Info')).data?.rows ?? []
    const mineRows = rows
      .filter((row) => row.sessionId === createdSessionKey && row.content !== cancelText)
      .sort((a, b) => b.id - a.id)
    return mineRows[0] ?? null
  })
  // 🔴 保留怪癖：**用户主动停止不会把角色改成 system**。
  //    `StreamChatAsync` 的循环条件 `!reader.EndOfStream && !token.IsCancellationRequested`
  //    在"读取之间"看到令牌已取消就直接退出（不抛异常），于是旧版的 `catch` 不执行、角色保持
  //    `assistant`，已流出的部分正文照常落库（旧版 `finally` 无条件 Insert）。读线程几乎总是阻塞在
  //    不感知令牌的 `EndOfStream` 上，所以这是取消的**常态**路径 —— 角色变 `system` 只在真异常时出现
  //    （见下一段的畸形帧场景）。
  check('取消后仍无条件落库（旧 finally 语义）', cancelAiRow != null, true)
  check('保留怪癖：取消不把角色改成 system', cancelAiRow?.role ?? null, 'assistant')
  check(
    '取消的消息保留了已流出的部分正文',
    typeof cancelAiRow?.content === 'string' && cancelAiRow.content.length > 0,
    true,
  )

  await fetch(`${stub}/__delay?ms=120`)

  /* ------------------------------------------------------------------ */
  /* 4b. 真异常（畸形帧）→ 角色才落成 system                              */
  /* ------------------------------------------------------------------ */

  await fetch(`${stub}/__malformed?on=1`)
  const malformedText = `异常测试 ${Date.now()}`
  await ev(setTextExpression('.message-input textarea', malformedText))
  await ev(`document.querySelector('.send-btn').click(); 'ok'`)

  const systemRow = await until(async () => {
    const rows = (await callNative('DataList', 'ChatMessage_Info')).data?.rows ?? []
    return rows.find((row) => row.sessionId === createdSessionKey && row.role === 'system') ?? null
  })
  check('保留怪癖：流式异常的消息角色为 system', systemRow != null, true)
  check('异常时保留已流出的部分正文', typeof systemRow?.content === 'string' && systemRow.content.length > 0, true)

  await fetch(`${stub}/__malformed?on=0`)

  /* ------------------------------------------------------------------ */
  /* 5. 右键「复制」→ 蛇形命名（剪贴板被占用时跳过）                       */
  /* ------------------------------------------------------------------ */

  await ev(`(() => {
    const card = document.querySelectorAll('.message-card')[0]
    if (!card) return false
    card.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: 120, clientY: 120 }))
    return true
  })()`)
  await sleep(300)
  const menuOpen = await ev(`!!document.querySelector('.ctx-menu .ctx-item')`)
  check('右键菜单出现「复制」', menuOpen, true)
  if (menuOpen) {
    await ev(`document.querySelector('.ctx-menu .ctx-item').click(); 'ok'`)
    await sleep(600)
    const clipboard = await callNative('ReadClipboardText')
    if (clipboard.ok === false && clipboard.code === 'ClipboardFailed' && !/是本进程自身/.test(clipboard.message ?? '')) {
      clipboardBlocked = clipboard.message
    } else {
      // 旧 `GenSnakeString`：按空格分词、每词前加 `_`、转小写、去掉首字符 —— 不是原样复制
      const expected = userText
        .split(' ')
        .map((part) => `_${part.toLowerCase()}`)
        .join('')
        .slice(1)
      check('保留怪癖：复制的内容经过蛇形命名转换', clipboard.data?.text ?? null, expected)
      // 复制成功提示（旧 `Notification.Success("复制成功")`）
      check('出现「复制成功」提示', await ev(`document.body.innerText.includes('复制成功')`), true)
    }
  }
} catch (e) {
  failures.push(`验证异常：${e.message}`)
} finally {
  /* ------------------------------------------------------------------ */
  /* 6. 收尾：删掉本次新建的会话与其全部消息                              */
  /* ------------------------------------------------------------------ */

  if (createdSessionKey) {
    try {
      const rows = (await callNative('DataList', 'ChatMessage_Info')).data?.rows ?? []
      const ids = rows.filter((row) => row.sessionId === createdSessionKey).map((row) => row.id)
      if (ids.length > 0) {
        await callNative('DataDeleteMany', 'ChatMessage_Info', ids.join(','))
      }
    } catch {
      failures.push('清理测试消息失败（请检查隔离库）')
    }
  }
  if (createdSessionId > 0) {
    try {
      await callNative('DataDelete', 'ChatSession_Info', String(createdSessionId))
    } catch {
      failures.push('清理测试会话失败（请检查隔离库）')
    }
  }
  close()
}

console.log('\n=== 结论 ===')
for (const note of notes) console.log(`  ⏭️ ${note}`)
if (clipboardBlocked) {
  console.log(`  ⏭️ 剪贴板段已跳过（被外部进程占用：${clipboardBlocked}）`)
}
if (failures.length === 0) {
  console.log(`\n✅ AI 助手验证通过（${passed} 项）\n`)
  process.exit(0)
}
console.log(`\n❌ ${passed} 项通过，${failures.length} 项失败\n`)
for (const item of failures) console.log(`  • ${item}`)
console.log('')
process.exit(1)
