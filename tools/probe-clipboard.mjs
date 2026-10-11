/**
 * 剪贴板桥接探针（诊断用）
 * ----------------------------------------------------------------------------
 * 用途：量出 `CopyText` / `ReadClipboardText` 的**真实耗时**与返回内容。
 * 为什么要单独一个探针：`lib/cdp.mjs` 的默认超时是 15s，而剪贴板被外部进程占用时，
 * 桥接内部的重试可能远超过它——此时 e2e 只会报「CDP 调用超时」，
 * 完全看不出到底是"慢"还是"卡死"。本探针把超时放宽到 60s 并打出耗时。
 *
 * 背景：本机 `AweSun.exe`（向日葵远控）会间歇占用系统剪贴板，
 * 令 `OpenClipboard` 返回 ERROR_ACCESS_DENIED(5)，WPF/裸 Win32 写入一起失败。
 *
 * 运行：node --experimental-strip-types tools/probe-clipboard.mjs 9222
 */

import { connectCdp } from './lib/cdp.mjs'

const port = process.argv[2] ?? '9222'

async function timed(label, fn) {
  const t0 = Date.now()
  try {
    const value = await fn()
    console.log(`${label}  ${Date.now() - t0}ms\n   → ${JSON.stringify(value)}`)
    return value
  } catch (e) {
    console.log(`${label}  ${Date.now() - t0}ms\n   → 异常: ${e.message}`)
    return null
  }
}

const cdp = await connectCdp(port, { callTimeoutMs: 60000 })

console.log('=== 剪贴板桥接探针 ===')

await timed('ReadClipboardText', () => cdp.callNative('ReadClipboardText'))

const marker = `probe-clip-${Date.now()}`
const copy = await timed(`CopyText("${marker}")`, () => cdp.callNative('CopyText', marker))

const read = await timed('ReadClipboardText（写后读回）', () => cdp.callNative('ReadClipboardText'))
console.log(`   读回内容与写入一致: ${read?.data?.text === marker ? '✅' : '❌'}（实际 "${read?.data?.text ?? ''}"）`)

console.log(`\n结论：CopyText ${copy?.ok ? '成功' : '失败'}${copy?.data?.degraded ? '（degraded，走了兜底/读回校准）' : ''}`)
cdp.close()
