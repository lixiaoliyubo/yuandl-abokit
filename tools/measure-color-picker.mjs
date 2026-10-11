/**
 * 取色跟随性能采样 —— 驱动脚本
 * ----------------------------------------------------------------------------
 * 目的：给"取色窗口跟随鼠标有点卡"这个问题**取证**，而不是猜。
 *
 * 分工：
 *   · 宿主侧 —— `YUANDL_PICKER_PERF=1` 启动的宿主把分段采样写 `picker-perf.log`
 *     （钩子回调 / HUD 定位 / 放大镜抓图拆分 / 显示器查询 / 帧间隔 / 前端回填往返）。
 *   · 前端侧 —— 本脚本用 `Page.addScriptToEvaluateOnNewDocument` 在**页面脚本之前**
 *     注入探针（**不进产品代码**）：
 *       ① 包一层 `chrome.webview.addEventListener` → 数 `colorpicker.color` 回推条数
 *          🔴 必须在挂载前注入：页面的处理函数是 onMounted 时注册的，
 *             挂载后再挂自己的监听虽然也能收到消息，但拿不到"处理函数被调用"的时序。
 *       ② `requestAnimationFrame` 帧间隔 → 渲染进程帧时序列（卡顿的直观来源）
 *
 * 注意：本脚本**不移动鼠标**。真实鼠标位移由外部产生（宿主靠 WH_MOUSE_LL 才能看到），
 * 见 tools/drive-picker-mouse.ps1（必须用 `mouse_event`，`SetCursorPos` 到不了钩子）。
 *
 * 运行：node tools/measure-color-picker.mjs 9222 [保持毫秒数]
 */

import { connectCdp } from './lib/cdp.mjs'

const port = process.argv[2] ?? '9222'
const holdMs = Number(process.argv[3] ?? 14000)

const { ev, callNative, reload, send, close } = await connectCdp(port, { callTimeoutMs: 30000 })

const sleep = (ms) => new Promise((r) => setTimeout(r, ms))

/** 在**文档开始时**注入的探针源码（每个新文档各装一次，幂等）。 */
const PROBE_SOURCE = `(() => {
  if (window.__pickerProbe) return
  window.__pickerProbe = { raf: [], colorMsgs: 0, colorMsgTimes: [], lastPayload: '' }

  let last = performance.now()
  const tick = () => {
    const now = performance.now()
    window.__pickerProbe.raf.push(Math.round(now - last))
    last = now
    requestAnimationFrame(tick)
  }
  requestAnimationFrame(tick)

  try {
    const target = chrome.webview
    const original = target.addEventListener.bind(target)
    target.addEventListener = function (type, handler, options) {
      if (type !== 'message' || typeof handler !== 'function') {
        return original(type, handler, options)
      }
      const wrapped = function (event) {
        const started = performance.now()
        try {
          const d = JSON.parse(event.data)
          if (d && d.name === 'colorpicker.color') {
            window.__pickerProbe.colorMsgs += 1
            window.__pickerProbe.colorMsgTimes.push(Math.round(started))
            window.__pickerProbe.lastPayload = event.data
          }
        } catch { /* 非 JSON 消息忽略 */ }
        return handler.call(this, event)
      }
      return original(type, wrapped, options)
    }
  } catch { /* 某些上下文没有 chrome.webview */ }
})()`

try {
  // 探针必须在页面脚本之前装好，走 addScriptToEvaluateOnNewDocument + 重载
  await send('Page.enable', {})
  await send('Page.addScriptToEvaluateOnNewDocument', { source: PROBE_SOURCE })
  await reload(2600)

  await ev(`location.hash = '#/debugging/color-picker'; 'ok'`)
  await sleep(1500)

  const probeReady = await ev(`!!window.__pickerProbe`)
  console.log(`探针已注入：${probeReady}`)

  // 清零计数，从"按下取色按钮"这一刻开始算
  await ev(`(() => {
    const p = window.__pickerProbe
    p.raf.length = 0
    p.colorMsgs = 0
    p.colorMsgTimes.length = 0
    return 'ok'
  })()`)

  const started = await callNative('StartColorPicker')
  console.log(`StartColorPicker → ${JSON.stringify(started)}`)

  console.log(`保持 ${holdMs}ms（请在此期间运行鼠标驱动脚本）…`)
  await sleep(holdMs)

  const snapshot = await ev(`(() => {
    const p = window.__pickerProbe
    return JSON.stringify({
      frames: p.raf.slice(),
      colorMsgs: p.colorMsgs,
      colorMsgTimes: p.colorMsgTimes.slice(),
      lastPayload: p.lastPayload,
    })
  })()`)

  const canceled = await callNative('CancelColorPicker')
  console.log(`CancelColorPicker → ${JSON.stringify(canceled)}`)

  const data = JSON.parse(snapshot)
  const frames = data.frames
  const sorted = [...frames].sort((a, b) => a - b)
  const quantile = (arr, q) => (arr.length === 0 ? 0 : arr[Math.min(arr.length - 1, Math.floor(arr.length * q))])

  console.log('\n--- 前端渲染帧间隔（requestAnimationFrame，毫秒）---')
  console.log(`  帧数=${frames.length}  p50=${quantile(sorted, 0.5)}  p90=${quantile(sorted, 0.9)}  p99=${quantile(sorted, 0.99)}  max=${sorted.at(-1) ?? 0}`)
  const over = (ms) => frames.filter((f) => f > ms).length
  console.log(`  >33ms（丢 2 帧）=${over(33)}  >50ms=${over(50)}  >100ms=${over(100)}`)

  // 相邻 colorMsg 的间隔分布 → 回推实际频率
  const gaps = []
  for (let i = 1; i < data.colorMsgTimes.length; i++) gaps.push(data.colorMsgTimes[i] - data.colorMsgTimes[i - 1])
  const gapSorted = [...gaps].sort((a, b) => a - b)

  console.log('\n--- 前端收到的 colorpicker.color 回推 ---')
  console.log(`  条数=${data.colorMsgs}  间隔 p50=${quantile(gapSorted, 0.5)}ms  p90=${quantile(gapSorted, 0.9)}ms  max=${gapSorted.at(-1) ?? 0}ms`)
  console.log(`  末条载荷=${data.lastPayload}`)
} finally {
  close()
}
