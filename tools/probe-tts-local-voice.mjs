/**
 * 探针：本机语音（WebView2 speechSynthesis）到底有没有中文、能不能真发声
 * ----------------------------------------------------------------------------
 * 用途：为「在线合成不可用时的试听兜底」提供**可重跑的事实依据**。
 * 兜底实现在 `Yuandl.Web/src/composables/useLocalSpeech.ts`，本探针只量环境，不改任何东西。
 *
 * 前置：宿主带调试端口启动（`Yuandl.DevTools.exe --webview2-debug-port=9222`）。
 * 运行：node tools/probe-tts-local-voice.mjs [CDP端口]
 *
 * 量三件事：
 *   ① 全部可见语音（名 / 语言 / 是否本地）；
 *   ② 是否存在 zh 系语音（没有 → 兜底对中文无能为力，页面会照旧报错而不是乱读）；
 *   ③ `speak()` 是否真能走完 `start → end`（只有事件走通才算「能发声」）。
 *
 * 退出码：0 = 有 zh 语音且能发声；1 = 不满足。
 *
 * 背景与结论：README §6.57.1。
 */

const port = process.argv[2] ?? '9222'
const base = `http://127.0.0.1:${port}`

const targets = await (await fetch(`${base}/json/list`)).json()
const page = targets.find((t) => t.type === 'page' && t.webSocketDebuggerUrl)
if (!page) {
  console.log(`❌ 端口 ${port} 上没有 page 目标 —— 宿主没起来或没带 --webview2-debug-port`)
  process.exit(1)
}

const ws = new WebSocket(page.webSocketDebuggerUrl)
await new Promise((resolve, reject) => {
  ws.onopen = resolve
  ws.onerror = () => reject(new Error('CDP WebSocket 连接失败'))
})
let id = 0
const pending = new Map()
ws.onmessage = (event) => {
  const msg = JSON.parse(event.data)
  const resolve = pending.get(msg.id)
  if (resolve) {
    pending.delete(msg.id)
    resolve(msg)
  }
}
const send = (method, params) =>
  new Promise((resolve) => {
    const messageId = ++id
    pending.set(messageId, resolve)
    ws.send(JSON.stringify({ id: messageId, method, params }))
  })
const evaluate = async (expression) => {
  const msg = await send('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true })
  if (msg.result?.exceptionDetails) {
    throw new Error(msg.result.exceptionDetails.exception?.description ?? msg.result.exceptionDetails.text)
  }
  return msg.result?.result?.value
}

console.log(`页面: ${page.url}\n`)

/* ── ① 全部可见语音（首调常为空数组，故等一次 voiceschanged） ── */
const voices = await evaluate(`new Promise((resolve) => {
  const read = () => speechSynthesis.getVoices().map((v) => ({ name: v.name, lang: v.lang, local: v.localService }))
  const first = read()
  if (first.length) return resolve(first)
  let settled = false
  const finish = () => { if (settled) return; settled = true; resolve(read()) }
  speechSynthesis.addEventListener('voiceschanged', finish)
  setTimeout(finish, 3000)
})`)

console.log(`可见语音共 ${voices.length} 条：`)
for (const voice of voices) {
  console.log(`  ${voice.lang.padEnd(10)} ${voice.local ? '本地' : '联网'}  ${voice.name}`)
}

const chinese = voices.filter((v) => v.lang.toLowerCase().startsWith('zh'))
console.log(`\nzh 系语音：${chinese.length} 条${chinese.length ? ' → ' + chinese.map((v) => v.name).join(' / ') : ''}`)

/* ── ③ 真发声（开始 → 结束） ── */
let spoken = null
if (chinese.length > 0) {
  spoken = await evaluate(`new Promise((resolve) => {
    const target = speechSynthesis.getVoices().find((v) => v.lang.toLowerCase().startsWith('zh'))
    const u = new SpeechSynthesisUtterance('本机语音朗读测试。')
    u.voice = target
    u.lang = target.lang
    u.rate = 1
    u.volume = 1
    const events = []
    const done = (stage) => resolve({ stage, voice: target.name, events })
    u.onstart = () => events.push('start')
    u.onend = () => { events.push('end'); done('ended') }
    u.onerror = (e) => { events.push('error:' + e.error); done('error') }
    speechSynthesis.speak(u)
    setTimeout(() => done(speechSynthesis.speaking ? 'timeout-still-speaking' : 'timeout-silent'), 12000)
  })`)
  console.log(`\n试读结果：${spoken.stage}（voice=${spoken.voice}，events=${spoken.events.join(' → ') || '(无)'}）`)
}

ws.close()

const ok = chinese.length > 0 && spoken?.stage === 'ended'
console.log(ok ? '\n✅ 本机中文语音可用，可作试听兜底' : '\n❌ 本机中文语音不可用（兜底对中文应放弃，页面照旧报错）')
process.exit(ok ? 0 : 1)
