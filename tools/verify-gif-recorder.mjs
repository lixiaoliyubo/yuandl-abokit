/**
 * GIF 录制（GifGatherPage → /mediaing/gif）—— 验证
 * ----------------------------------------------------------------------------
 * 两类检查：
 *   · **静态一致性**（不需要宿主，永远跑）——
 *       1. 消息名成对：`WebMessages.cs` 的 `gif.state`/`gif.done` ↔ `api/messages.ts`；
 *       2. 阶段名成对：`GifRecorderPhase`（C# 枚举）↔ `GifRecorderPhaseName`（TS 联合类型），
 *          两侧集合必须逐字相等（桥接回推的是 `phase.ToString()`，拼错静默失效）；
 *       3. 桥接方法成对：`NativeBridge.Gif.cs` 的 5 个方法 ↔ `host.ts` 的 `gif` 域；
 *   · **端到端**（需要宿主带 `--webview2-debug-port` 启动）——
 *       `GifState()` 返回 ok + Idle 快照；`GifReset()` 幂等不炸；
 *       `GifCancel()` 在无会话时返回失败（而非崩溃）。
 *     全程**不真的开录**：选区要人手在覆盖层上拖，自动化没法替代，
 *     真实录制的验收靠人工（README §6.55 的"人工验收清单"）。
 *
 * 运行：node --experimental-strip-types tools/verify-gif-recorder.mjs [CDP端口]
 */

import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

const here = dirname(fileURLToPath(import.meta.url))
const root = dirname(here)

let passed = 0
const failures = []
function check(name, actual, expected) {
  const ok = JSON.stringify(actual) === JSON.stringify(expected)
  if (ok) {
    passed += 1
  } else {
    failures.push(`${name}\n     期望: ${JSON.stringify(expected)}\n     实际: ${JSON.stringify(actual)}`)
  }
}

/* ======================================================================
 * 一、静态一致性
 * ==================================================================== */

const csMessages = readFileSync(join(root, 'Yuandl.DevTools/Bridge/WebMessages.cs'), 'utf8')
const tsMessages = readFileSync(join(root, 'Yuandl.Web/src/api/messages.ts'), 'utf8')

// 1. 消息名成对
for (const [key, value] of [
  ['GifState', 'gif.state'],
  ['GifDone', 'gif.done'],
]) {
  check(`C# HostMessageNames.${key} = '${value}'`, csMessages.includes(`public const string ${key} = "${value}"`), true)
  check(`TS HostMessageNames.${key} = '${value}'`, tsMessages.includes(`${key}: '${value}'`), true)
}

// 2. 阶段名成对（集合相等，顺序无关）
const csPhaseFile = readFileSync(join(root, 'Yuandl.DevTools/Services/Gif/GifRecorderTypes.cs'), 'utf8')
const csPhaseBody = csPhaseFile.slice(csPhaseFile.indexOf('enum GifRecorderPhase'), csPhaseFile.indexOf('}'))
const csPhases = [...csPhaseBody.matchAll(/^ {4}(\w+),/gm)].map((m) => m[1])
const tsHostTypes = readFileSync(join(root, 'Yuandl.Web/src/types/host.d.ts'), 'utf8')
const tsPhaseBody = tsHostTypes.slice(tsHostTypes.indexOf('GifRecorderPhaseName'), tsHostTypes.indexOf('};', tsHostTypes.indexOf('GifRecorderPhaseName')))
const tsPhases = [...tsPhaseBody.matchAll(/'(\w+)'/g)].map((m) => m[1])
check('阶段名两侧逐字一致', [...csPhases].sort(), [...tsPhases].sort())

// 3. 桥接方法成对
const csGif = readFileSync(join(root, 'Yuandl.DevTools/Bridge/NativeBridge.Gif.cs'), 'utf8')
const tsHost = readFileSync(join(root, 'Yuandl.Web/src/api/host.ts'), 'utf8')
for (const method of ['GifBegin', 'GifStop', 'GifCancel', 'GifState', 'GifReset']) {
  check(`C# 桥接方法 ${method}`, new RegExp(`Task<string> ${method}\\(`).test(csGif), true)
  check(`TS gif 域调用 '${method}'`, tsHost.includes(`'${method}'`), true)
}

/* ======================================================================
 * 二、端到端（宿主未启动则明确跳过）
 * ==================================================================== */

const port = process.argv[2] ?? '9222'
const baseUrl = `http://127.0.0.1:${port}`
let cdp = null
try {
  cdp = await (await fetch(`${baseUrl}/json/version`, { signal: AbortSignal.timeout(1500) })).json()
} catch {
  cdp = null
}

if (cdp) {
  const targets = await (await fetch(`${baseUrl}/json/list`)).json()
  const page = targets.find((t) => t.type === 'page')
  if (!page) {
    console.log('⚠️ 未找到 page 目标，跳过端到端')
  } else {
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

    /* ---- GifState：ok + 合法阶段名 ---- */
    const state = await callNative('GifState')
    check('GifState ok', state.ok, true)
    check('GifState 返回 active 字段', typeof state.data.active === 'boolean', true)
    check('GifState 阶段名在合法集合内', tsPhases.includes(state.data.phase), true)

    /* ---- GifReset：幂等（无会话时 canceled=false，不炸） ---- */
    const reset = await callNative('GifReset')
    check('GifReset ok', reset.ok, true)
    check('GifReset 无会话返回 canceled=false', reset.data.canceled, false)

    /* ---- GifCancel：无会话返回失败而非崩溃 ---- */
    const cancel = await callNative('GifCancel')
    check('GifCancel 无会话不崩溃（ok 或失败均为合法 JSON）', typeof cancel.ok === 'boolean', true)

    /* ---- 页面渲染：直接跳路由，断言真实挂载（其他 verify 脚本同款的接线检查） ---- */
    const ev = async (expression) => {
      const m = await send('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true })
      if (m.result?.exceptionDetails) {
        throw new Error(m.result.exceptionDetails.exception?.description || m.result.exceptionDetails.text)
      }
      return m.result?.result?.value
    }
    await ev("location.hash = '#/mediaing/gif'")
    await new Promise((r) => setTimeout(r, 1200))
    const pageText = await ev('document.body.innerText')
    for (const anchor of ['录制鼠标', '帧率', '保存目录', '开始录制']) {
      check(`GIF 页面渲染含「${anchor}」`, String(pageText).includes(anchor), true)
    }

    ws.close()
  }
} else {
  console.log(`\n⚠️  端口 ${port} 上没有 CDP 端点 —— 跳过端到端（静态一致性已全部跑过）。`)
}

/* ====================================================================== */

console.log(`\n✅ 通过 ${passed} 项` + (failures.length === 0 ? '' : `，❌ 失败 ${failures.length} 项：\n\n${failures.join('\n---\n')}`))
process.exit(failures.length === 0 ? 0 : 1)
