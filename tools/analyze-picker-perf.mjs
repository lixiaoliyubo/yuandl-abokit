/**
 * 取色性能采样 —— 汇总脚本
 * ----------------------------------------------------------------------------
 * 读宿主落盘的 `picker-perf.log`（见 Interop/PickerPerf.cs），打印各段耗时的分位数。
 *
 * 🔴 为什么用分位数而不是平均值：卡顿的观感来自"偶发的长帧"，
 *    平均值会把一次 40ms 的卡顿摊进几百帧里抹平；p95/p99/max 才是要看的。
 *
 * 运行：node tools/analyze-picker-perf.mjs [日志路径] [标签]
 * 默认读取 Yuandl.DevTools/bin/Debug/net8.0-windows/picker-perf.log
 */

import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, resolve } from 'node:path'

const here = dirname(fileURLToPath(import.meta.url))
const logPath = resolve(process.argv[2] ?? resolve(here, '../Yuandl.DevTools/bin/Debug/net8.0-windows/picker-perf.log'))
const label = process.argv[3] ?? ''

const lines = readFileSync(logPath, 'utf8')
  .replace(/^\uFEFF/, '')
  .split(/\r?\n/)
  .filter((l) => l.length > 0)
const summary = lines.find((l) => l.startsWith('# summary')) ?? '(缺 summary 行)'

/** 记录行 → { kind, nums[] } */
const buckets = new Map()
for (const line of lines) {
  if (line.startsWith('#')) continue
  const parts = line.split(',')
  const kind = parts[0]
  if (!buckets.has(kind)) buckets.set(kind, [])
  buckets.get(kind).push(parts.slice(1).map(Number))
}

function stats(nums) {
  if (nums.length === 0) return null
  const sorted = [...nums].sort((a, b) => a - b)
  const at = (q) => sorted[Math.min(sorted.length - 1, Math.floor(sorted.length * q))]
  const sum = sorted.reduce((a, b) => a + b, 0)
  return {
    n: sorted.length,
    p50: at(0.5),
    p90: at(0.9),
    p95: at(0.95),
    p99: at(0.99),
    max: sorted.at(-1),
    avg: Math.round(sum / sorted.length),
    sum,
  }
}

const fmt = (s, unit = 'µs') =>
  s === null
    ? '（无数据）'
    : `n=${String(s.n).padStart(5)}  p50=${String(s.p50).padStart(7)}${unit}  p90=${String(s.p90).padStart(7)}${unit}  ` +
      `p95=${String(s.p95).padStart(7)}${unit}  p99=${String(s.p99).padStart(7)}${unit}  max=${String(s.max).padStart(7)}${unit}  合计=${(s.sum / 1000).toFixed(1)}ms`

console.log(`\n${'='.repeat(100)}`)
if (label) console.log(`取色性能汇总 —— ${label}`)
console.log(`日志：${logPath}`)
console.log(`${'='.repeat(100)}`)
console.log(summary)

const idx = {
  // picker-perf.log 的列序：见 PickerPerf.Hook / Sample / Apply / MonitorLookup / OverlayBack
  hook: { us: 1, forced: null },
  sample: { read: 1, forced: 2 },
  apply: { total: 1, hud: 2, magnifier: 3, publish: 4 },
  monitor: { us: 1 },
  overlay: { roundTripMs: 1, us: 2 },
}

const pick = (kind, field) => (buckets.get(kind) ?? []).map((r) => r[idx[kind][field]])

console.log('\n-- 全局钩子回调（UI 线程；🔴 期间整个系统鼠标输入被挂起）--')
console.log(`  回调总计   ${fmt(stats(pick('hook', 'us')))}`)

console.log('\n-- 采样线程：读屏 + 出帧（本机一次读屏 = 一个刷新周期）--')
console.log(`  单次采样   ${fmt(stats(pick('sample', 'read')))}`)

console.log('\n-- UI 线程：应用一帧 --')
console.log(`  单帧总计   ${fmt(stats(pick('apply', 'total')))}`)
console.log(`  ├ HUD 定位 ${fmt(stats(pick('apply', 'hud')))}`)
console.log(`  ├ 放大镜   ${fmt(stats(pick('apply', 'magnifier')))}`)
console.log(`  └ 前端回推 ${fmt(stats(pick('apply', 'publish')))}`)

console.log('\n-- 显示器查询（EnumDisplayMonitors + GetMonitorInfo，每帧一次）--')
console.log(`  查询       ${fmt(stats(pick('monitor', 'us')))}`)

console.log('\n-- 前端回填往返（发布 → 前端算完 → 回推宿主）--')
console.log(`  往返毫秒   ${fmt(stats(pick('overlay', 'roundTripMs')), 'ms')}`)
console.log(`  应用耗时   ${fmt(stats(pick('overlay', 'us')))}`)
console.log('')
