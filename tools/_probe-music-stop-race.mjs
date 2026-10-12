/**
 * 临时探针（因子隔离，第二版）：手动「停止」后**自己又播起来**，是否必须有非空待播队列？
 *
 * 🔴 上一版探针的错：没在播时调 `MusicPlayOrStop` 是**开播**（它是 toggle），
 * 于是"停止后观察"观察的其实是刚被开播的状态。这版严格做到"确认在播 → 才停 → 再盯"。
 *
 *   A. 队列非空 → 确保在播 → 停 → 盯 5s
 *   B. 队列清空 → 确保在播（直接播库行）→ 停 → 盯 5s
 * 判据：只有 A 会自恢复 → 指向 `OnEngineEnded` → `NextSongPlayAsync`（count==0 时它直接返回）。
 */
import { connectCdp } from './lib/cdp.mjs'

const cdp = await connectCdp(9222, { callTimeoutMs: 30000 })
const sleep = (ms) => new Promise((r) => setTimeout(r, ms))
const state = async () => (await cdp.callNative('MusicState')).data ?? {}
const queueIds = async () => ((await cdp.callNative('MusicQueue')).data?.songs ?? []).map((s) => s.id)
const libIds = async () => ((await cdp.callNative('MusicLibrary')).data?.songs ?? []).map((s) => s.id)

/** 确保正在播；返回停止前的状态。 */
async function ensurePlaying(fallbackId) {
  for (let i = 0; i < 12; i += 1) {
    const s = await state()
    if (s.playing) return s
    await cdp.callNative('MusicPlayOrStop', String(s.songId || fallbackId))
    await sleep(500)
  }
  return await state()
}

/** 确认在播后停止，然后每 50ms 盯 5 秒。 */
async function stopAndWatch(label) {
  const before = await state()
  if (!before.playing) {
    console.log(`\n[${label}] ⚠️ 前置失败：并不在播（id=${before.songId}），本次不构成证据`)
    return null
  }
  const resp = await cdp.callNative('MusicPlayOrStop', String(before.songId))
  const samples = []
  let restartAt = -1
  for (let i = 0; i < 100; i += 1) {
    await sleep(50)
    const s = await state()
    if (s.playing) {
      samples.push(s)
      if (restartAt < 0) restartAt = (i + 1) * 50
    }
  }
  console.log(`\n[${label}] 在播 id=${before.songId} queue=${before.queueCount}；stop 回包 playing=${resp.data?.playing}`)
  console.log(`  续播采样 ${samples.length}/100，首次续播 ≈ ${restartAt < 0 ? '（无）' : restartAt + 'ms'}`)
  if (samples[0]) console.log(`  续播的是 id=${samples[0].songId} name=${samples[0].songName} pos=${samples[0].positionSeconds}`)
  return { restarted: samples.length > 0, first: samples[0] ?? null, queue: await queueIds() }
}

/* ---- A：队列非空 ---- */
const lib = await libIds()
console.log('库行 id =', lib, '当前队列 =', await queueIds())
for (const id of lib.slice(0, 2)) {
  await cdp.callNative('MusicEnqueue', String(id))
  await sleep(150)
}
console.log('先入队两首 → 队列 =', await queueIds())

const target = (await ensurePlaying(lib[0])).songId
console.log('A 前置：在播 id =', target)
const caseA = await stopAndWatch('A 队列非空')

/* ---- B：队列清空 ---- */
for (let guard = 0; guard < 30; guard += 1) {
  const ids = await queueIds()
  if (ids.length === 0) break
  await cdp.callNative('MusicRemoveFromQueue', String(ids[0]))
  await sleep(150)
}
console.log('\n队列已清空 =', await queueIds())
const targetB = (await ensurePlaying(lib[0])).songId
console.log('B 前置：在播 id =', targetB)
const caseB = await stopAndWatch('B 队列已清空')

console.log(
  `\n结论：队列非空自恢复=${caseA?.restarted}（首续 id=${caseA?.first?.songId}）；` +
    `队列清空自恢复=${caseB?.restarted}（首续 id=${caseB?.first?.songId}）`,
)
cdp.close()
