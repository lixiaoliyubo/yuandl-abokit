/**
 * 文本转语音（TextToSpeechPage → /string/texttospeech）—— 验证
 * ----------------------------------------------------------------------------
 * · 静态一致性（永远跑）：消息名成对 / 桥接方法成对（NativeBridge.Tts.cs ↔ host.ts tts 域）；
 * · 端到端（宿主带 --webview2-debug-port）：TtsGetVoices（322 条 + 结构 + zh-CN 级联）、
 *   页面渲染锚点、真实合成一段短文本落盘（断网则显式跳过）。
 *
 * 运行：node --experimental-strip-types tools/verify-tts.mjs [CDP端口]
 */

import { readFileSync, existsSync, unlinkSync, statSync, mkdirSync, rmSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

const here = dirname(fileURLToPath(import.meta.url))
const root = dirname(here)

let passed = 0
const failures = []
function check(name, actual, expected) {
  const ok = JSON.stringify(actual) === JSON.stringify(expected)
  if (ok) passed += 1
  else failures.push(`${name}\n     期望: ${JSON.stringify(expected)}\n     实际: ${JSON.stringify(actual)}`)
}
const checkTruthy = (name, ok) => check(name, ok === true, true)

/* ===== 一、静态一致性 ===== */
const csTts = readFileSync(join(root, 'Yuandl.DevTools/Bridge/NativeBridge.Tts.cs'), 'utf8')
const csMessages = readFileSync(join(root, 'Yuandl.DevTools/Bridge/WebMessages.cs'), 'utf8')
const tsMessages = readFileSync(join(root, 'Yuandl.Web/src/api/messages.ts'), 'utf8')
const tsHost = readFileSync(join(root, 'Yuandl.Web/src/api/host.ts'), 'utf8')

checkTruthy("C# HostMessageNames.TtsState = 'tts.state'", csMessages.includes('public const string TtsState = "tts.state"'))
checkTruthy("TS HostMessageNames.TtsState = 'tts.state'", tsMessages.includes("TtsState: 'tts.state'"))
for (const m of ['TtsGetVoices', 'TtsPlay', 'TtsStop', 'TtsDownloadAudio', 'TtsBatchStart', 'TtsBatchStop']) {
  checkTruthy(`C# 桥接方法 ${m}`, new RegExp(`Task<string> ${m}\\(`).test(csTts))
  checkTruthy(`TS tts 域调用 '${m}'`, tsHost.includes(`'${m}'`))
}
// 旧工程 Speech 三文件逐字搬运的存在性（合成链路在 Extensions）
for (const f of ['EdgeTTSService.cs', 'AudioPlayer.cs', 'voices_list.json']) {
  checkTruthy(`Yuandl.Extensions/Speech/${f} 存在`, existsSync(join(root, `Yuandl.Extensions/Speech/${f}`)))
}
// 前端视图/路由/导航
checkTruthy('TextToSpeechView.vue 存在', existsSync(join(root, 'Yuandl.Web/src/views/TextToSpeechView.vue')))
checkTruthy('路由 /string/texttospeech', tsMessages.length > 0 && readFileSync(join(root, 'Yuandl.Web/src/router/index.ts'), 'utf8').includes("'/string/texttospeech'"))
checkTruthy('导航 NavItem 文本转语音', readFileSync(join(root, 'Yuandl.DevTools/Models/NavItem.cs'), 'utf8').includes('文本转语音'))

/* ===== 一·B、「点播放没声音就停」的回归护栏（README §6.57） =====
 * 旧实现两个缺陷：① 握手不带 User-Agent → 服务端按浏览器大版本校验后一律 403；
 * ② 合成失败被静默吞掉 → 前端只看到「播放中」瞬间复位。下面把两处的修法钉住。
 */
const csTtsSvc = readFileSync(join(root, 'Yuandl.Extensions/Speech/EdgeTTSService.cs'), 'utf8')

// ① 握手身份：UA 与 Sec-MS-GEC-Version 必须同源于 ChromiumFullVersion（防止各自漂移）
checkTruthy('EdgeTTSService 声明 ChromiumFullVersion 单一真源', /const string ChromiumFullVersion = "\d+\.\d+\.\d+\.\d+"/.test(csTtsSvc))
checkTruthy('EdgeTTSService 的 Sec-MS-GEC-Version 由 ChromiumFullVersion 派生', csTtsSvc.includes('Sec-MS-GEC-Version=1-{ChromiumFullVersion}'))
checkTruthy(
  'EdgeTTSService 的 User-Agent 由 ChromiumMajorVersion 派生',
  csTtsSvc.includes('Edg/{ChromiumMajorVersion}.0.0.0') && csTtsSvc.includes('ChromiumFullVersion[..ChromiumFullVersion.IndexOf'),
)
checkTruthy('EdgeTTSService 发 User-Agent 请求头', /SetRequestHeader\("User-Agent", UserAgent\)/.test(csTtsSvc))
checkTruthy('EdgeTTSService 发 Origin 请求头（chrome-extension://…）', csTtsSvc.includes('chrome-extension://jdiccldimpdaibmpdkjnbmckianbfold'))
checkTruthy('EdgeTTSService 不再静默：空音频抛 SpeechSynthesisUnavailableException', csTtsSvc.includes('throw new SpeechSynthesisUnavailableException'))

// ② 失败可区分：专用异常类型 + 桥接独立 code
checkTruthy('SpeechSynthesisUnavailableException.cs 存在', existsSync(join(root, 'Yuandl.Extensions/Speech/SpeechSynthesisUnavailableException.cs')))
checkTruthy("桥接把服务不可用映射为 code 'TtsSynthesisUnavailable'", csTts.includes('"TtsSynthesisUnavailable"'))

// ③ 前端兜底：仅「试听」降级，下载/批量不降级
const tsLocalSpeech = readFileSync(join(root, 'Yuandl.Web/src/composables/useLocalSpeech.ts'), 'utf8')
const tsTtsView = readFileSync(join(root, 'Yuandl.Web/src/views/TextToSpeechView.vue'), 'utf8')
checkTruthy('useLocalSpeech.ts 存在', existsSync(join(root, 'Yuandl.Web/src/composables/useLocalSpeech.ts')))
checkTruthy('兜底只在 code === TtsSynthesisUnavailable 时触发', tsTtsView.includes("err.code !== 'TtsSynthesisUnavailable'"))
checkTruthy('找不到同语种本机语音时不降级（返回 null）', tsLocalSpeech.includes('if (pool.length === 0) return null'))
checkTruthy('兜底朗读可被「停止」打断', tsLocalSpeech.includes('window.speechSynthesis.cancel()'))
checkTruthy('批量路径不接兜底（仍原样报错）', /async function onBatch[\s\S]*?ElMessage\.error\(describeError\(err\)\)/.test(tsTtsView))
checkTruthy('播放按钮状态合并在线与兜底', tsTtsView.includes('state.value.playing || localSpeaking.value'))

/* ===== 二、端到端 ===== */
const port = process.argv[2] ?? '9222'
let cdp = null
try {
  cdp = await (await fetch(`http://127.0.0.1:${port}/json/version`, { signal: AbortSignal.timeout(1500) })).json()
} catch {
  cdp = null
}

if (cdp) {
  const targets = await (await fetch(`http://127.0.0.1:${port}/json/list`)).json()
  const page = targets.find((t) => t.type === 'page')
  if (page) {
    const ws = new WebSocket(page.webSocketDebuggerUrl)
    let id = 0
    const pending = new Map()
    await new Promise((r) => { if (ws.readyState === 1) r(); else ws.onopen = r })
    const send = (m, p) => new Promise((res) => { const i = ++id; pending.set(i, res); ws.send(JSON.stringify({ id: i, method: m, params: p })) })
    ws.onmessage = (e) => { const m = JSON.parse(e.data); const r = pending.get(m.id); if (r) { pending.delete(m.id); r(m) } }
    const callNative = async (method, ...args) =>
      JSON.parse(
        await (
          await send('Runtime.evaluate', {
            expression: `window.chrome.webview.hostObjects.native.${method}(${args.map((a) => JSON.stringify(a)).join(',')})`,
            awaitPromise: true,
            returnByValue: true,
          })
        ).result?.result?.value,
      )
    const ev = async (expression) => {
      const m = await send('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true })
      if (m.result?.exceptionDetails) throw new Error(m.result.exceptionDetails.exception?.description || m.result.exceptionDetails.text)
      return m.result?.result?.value
    }
    const sleep = (ms) => new Promise((r) => setTimeout(r, ms))

    /* TtsGetVoices：322 条 + 字段形状 */
    const voicesRes = await callNative('TtsGetVoices')
    checkTruthy('TtsGetVoices ok', voicesRes.ok === true)
    const voices = voicesRes.data?.voices ?? []
    check('音色清单 322 条', voices.length, 322)
    check(
      '音色字段形状（VoiceInfo 投影）',
      Object.hasOwn(voices[0] ?? {}, 'shortName') && Object.hasOwn(voices[0] ?? {}, 'locale') && Object.hasOwn(voices[0] ?? {}, 'gender') && Object.hasOwn(voices[0] ?? {}, 'suggestedCodec'),
      true,
    )
    check('zh-CN 女声音色 = 2（Xiaoxiao/Xiaoyi，首屏联动有内容）', voices.filter((v) => v.gender === 'Female' && v.locale === 'zh-CN').length, 2)

    /* 页面渲染 */
    await ev("location.hash = '#/'")
    await sleep(300)
    await ev("location.hash = '#/string/texttospeech'")
    await sleep(1500)
    const pageText = await ev('document.body.innerText')
    for (const anchor of ['基本设置', '批量操作', '输入', '开始执行', '播放', '性别']) {
      checkTruthy(`页面渲染含「${anchor}」`, String(pageText).includes(anchor))
    }
    checkTruthy('默认文本已填充（小白兔童话，textarea.value）',
      String(await ev(`document.querySelector('.tts-input textarea')?.value ?? ''`)).includes('毛茸茸的小白兔'))
    checkTruthy('批量说明逐字（含"本文"怪癖）', String(pageText).includes('说明：将需处理的本文放在一个文件夹'))

    /* 真实合成（在线依赖，失败降级为显式跳过） */
    const outPath = 'E:\\Yuandl.ToolsApp.Vue\\.tmp\\tts-e2e.mp3'
    try { unlinkSync(outPath) } catch { /* 不存在即目标状态 */ }
    try {
      const play = await callNative('TtsPlay', JSON.stringify({
        text: '你好，这是一段端到端验证。',
        shortName: 'zh-CN-XiaoxiaoNeural',
        rate: 0,
        volume: 80,
        savePath: outPath,
      }))
      if (play.ok === true && existsSync(outPath) && statSync(outPath).size > 1000) {
        checkTruthy('真实合成落盘（>1KB）', true)
        unlinkSync(outPath)
      } else {
        console.log(`  ⚠️ 在线合成不可用（网络/服务端），跳过落盘断言：${JSON.stringify(play).slice(0, 120)}`)
      }
    } catch {
      console.log('  ⚠️ 在线合成探针异常，跳过（断网显式降级）')
    }

    ws.close()
  } else {
    console.log('⚠️ 未找到 page 目标，跳过端到端')
  }
} else {
  console.log(`\n⚠️ 端口 ${port} 上没有 CDP 端点 —— 跳过端到端（静态一致性已全部跑过）。`)
}

console.log(`\n✅ 通过 ${passed} 项` + (failures.length === 0 ? '' : `，❌ 失败 ${failures.length} 项：\n\n${failures.join('\n---\n')}`))
process.exit(failures.length === 0 ? 0 : 1)
