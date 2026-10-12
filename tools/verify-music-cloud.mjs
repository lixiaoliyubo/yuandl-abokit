/**
 * 云音乐（音乐播放器 → 左侧「云音乐」菜单 + 设置页「云音乐」卡片）—— 端到端验证
 * ----------------------------------------------------------------------------
 * 验的是**三条链路真的接通了**，而不是"页面画出来了"：
 *
 *   1. **配置链路**：设置页写的 `Music:CloudApiBaseUrl` → 宿主读得到 → 页面据此切换
 *      「未配置引导」/「搜索面板」两种形态。
 *   2. **搜索链路**：关键字 → `/search` → 解析出 歌名/歌手/专辑/时长/封面 → 渲染成表格。
 *      另外两档由桩服务切换：`new` 档（`ar`/`al`/`dt` 字段）与 `fallback` 档
 *      （`/search` 给不出可解析结构 → 宿主自己回落到 `/cloudsearch`）。
 *   3. **播放链路**：平台歌曲 Id → 换直链 → 下载 → 入库 → 播放 → 歌词落库；
 *      以及**二次点播零网络**（按歌名+歌手去重，不再重新下载）。
 *
 * 与 `verify-music.mjs` 的分工：那边只做只读探针（不切歌、不写库、不污染用户会话），
 * 这边会**真的下载并往 Music_Info 写一行**，因此**必须用隔离库启动宿主**：
 *
 *   node tools/stub-cloudmusic-server.mjs 3000
 *   YUANDL_DB_TYPE=Sqlite YUANDL_DB_CONNECTION="Data Source=E:\Yuandl.ToolsApp.Vue\bin\e2e-music-cloud.db" \
 *     Yuandl.DevTools.exe --webview2-debug-port=9222
 *   node tools/verify-music-cloud.mjs 9222 3000
 *
 * 脚本会临时改 `Music.CloudApiBaseUrl`，**收尾时恢复原值**（无论中间是否失败）。
 */

import { connectCdp } from './lib/cdp.mjs'

const cdpPort = Number(process.argv[2] ?? 9222)
const stubPort = Number(process.argv[3] ?? 3000)
const stubBase = `http://127.0.0.1:${stubPort}`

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

const sleep = (ms) => new Promise((r) => setTimeout(r, ms))

/** 轮询直到 `fn()` 返回真值（返回它）；超时抛错落到 failures。 */
async function waitFor(fn, timeoutMs, label) {
  const deadline = Date.now() + timeoutMs
  for (;;) {
    let value = null
    try {
      value = await fn()
    } catch {
      value = null
    }
    if (value) return value
    if (Date.now() > deadline) throw new Error(`等待超时（${timeoutMs}ms）：${label}`)
    await sleep(250)
  }
}

/* ---- 桩服务控制 ---- */
async function stubRequests() {
  return await (await fetch(`${stubBase}/__requests`, { signal: AbortSignal.timeout(4000) })).json()
}

async function stubReset() {
  await fetch(`${stubBase}/__reset`, { signal: AbortSignal.timeout(4000) })
}

async function stubShape(mode) {
  await fetch(`${stubBase}/__shape?mode=${mode}`, { signal: AbortSignal.timeout(4000) })
}

/** 换一批歌名（每轮验证前调一次，保证「这首歌还没入库」的前提成立）。 */
async function stubNonce() {
  await fetch(`${stubBase}/__nonce?value=${Date.now()}`, { signal: AbortSignal.timeout(4000) })
}

/* ---- 前置检查：桩服务必须在跑 ---- */
try {
  await fetch(`${stubBase}/__requests`, { signal: AbortSignal.timeout(1500) })
} catch {
  console.log(`\n❌ 端口 ${stubPort} 上没有云音乐桩服务。先跑：node tools/stub-cloudmusic-server.mjs ${stubPort}`)
  process.exit(1)
}

let cdp = null
try {
  cdp = await connectCdp(cdpPort, { callTimeoutMs: 40000 })
} catch (error) {
  console.log(`\n⚠️  ${error.message}\n    跳过端到端（桩服务已在跑，静态检查请跑 verify-music.mjs）。`)
  process.exit(0)
}

/* ---- 页面内的点击 / 输入助手 ---- */
const clickByText = (selector, text) =>
  cdp.ev(`(() => {
    const hit = [...document.querySelectorAll(${JSON.stringify(selector)})]
      .find((n) => (n.innerText || '').trim().includes(${JSON.stringify(text)}))
    if (!hit) return false
    hit.click()
    return true
  })()`)

const typeInto = (selector, value) =>
  cdp.ev(`(() => {
    const input = document.querySelector(${JSON.stringify(selector)})
    if (!input) return false
    const setter = Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, 'value').set
    setter.call(input, ${JSON.stringify(value)})
    input.dispatchEvent(new Event('input', { bubbles: true }))
    return true
  })()`)

const textOf = (selector) => cdp.ev(`document.querySelector(${JSON.stringify(selector)})?.innerText ?? ''`)

/** 读一次 MusicState。 */
const musicState = async () => (await cdp.callNative('MusicState')).data ?? {}

async function gotoMusicPage() {
  await cdp.ev(`location.hash = '#/mediaing/music'; 'ok'`)
  await sleep(1200)
}

/** 切到「云音乐」菜单（点侧栏菜单项，走真实交互路径）。 */
async function openCloudMenu() {
  const clicked = await clickByText('.menu-card li.el-menu-item', '云音乐')
  check('左侧菜单能点到「云音乐」', clicked, true)
  await sleep(500)
}

/* ======================================================================
 * 收尾与异常都要能恢复现场 —— 先备份原配置
 * ==================================================================== */

const settingsBefore = await cdp.callNative('GetAppSettings')
const originalCloudUrl = settingsBefore?.data?.sections?.Music?.CloudApiBaseUrl ?? null

let stoppedForCleanup = false
try {
  // 每轮换一批歌名，保证「未入库」这个前提成立
  await stubNonce()

  /* ==================================================================
   * 一、未配置态：整块换成引导，不给搜索框
   * ================================================================ */
  console.log('\n[1/5] 未配置态的引导')

  const cleared = await cdp.callNative('SaveAppSettings', JSON.stringify({ Music: { CloudApiBaseUrl: null } }))
  check('清空配置被接受（applied 含 Music）', (cleared.data?.applied ?? []).includes('Music'), true)

  const statusOff = await cdp.callNative('MusicCloudStatus')
  check('清空后 MusicCloudStatus.configured = false', statusOff.data?.configured, false)

  await gotoMusicPage()
  await openCloudMenu()

  const guide = await textOf('.cloud-card')
  check('未配置时显示引导文案', guide.includes('还没有配置云音乐 API 接口地址'), true)
  check('未配置时给出「前往设置」按钮', guide.includes('前往设置'), true)
  check('未配置时不渲染搜索框', await cdp.ev('!!document.querySelector(".cloud-card .cloud-search")'), false)
  check('未配置时不渲染结果表', await cdp.ev('!!document.querySelector(".cloud-card .el-table")'), false)

  check('点「前往设置」跳到设置页', await (async () => {
    await clickByText('.cloud-card button', '前往设置')
    await sleep(900)
    return await cdp.ev(`location.hash.includes('/settings')`)
  })(), true)

  /* ==================================================================
   * 二、写入配置 → 搜索面板出现（旧字段结构）
   * ================================================================ */
  console.log('\n[2/5] 配置后搜索（旧字段 artists/album/duration）')

  const saved = await cdp.callNative('SaveAppSettings', JSON.stringify({ Music: { CloudApiBaseUrl: stubBase } }))
  check('保存接口地址被接受（applied 含 Music）', (saved.data?.applied ?? []).includes('Music'), true)

  const statusOn = await cdp.callNative('MusicCloudStatus')
  check('MusicCloudStatus.configured = true', statusOn.data?.configured, true)
  check('MusicCloudStatus.baseUrl 与写入一致', statusOn.data?.baseUrl, stubBase)

  const probe = await cdp.callNative('MusicCloudTest', JSON.stringify({ baseUrl: stubBase }))
  check('MusicCloudTest 连通探测 ok', probe.data?.ok, true)
  check('MusicCloudTest 真的搜到了结果（不是只探端口）', (probe.data?.songCount ?? 0) >= 1, true)

  await gotoMusicPage()
  await openCloudMenu()
  check('已配置时渲染搜索框', await cdp.ev('!!document.querySelector(".cloud-card .cloud-search")'), true)
  check('已配置时不再渲染引导块', await cdp.ev('!!document.querySelector(".cloud-card .cloud-guide")'), false)

  // 先拿到桩给的清单，后面所有断言都引用它（歌名带 nonce，每轮都不同）
  const listed = await cdp.callNative('MusicCloudSearch', JSON.stringify({ keywords: '云桩', limit: 3 }))
  const first = listed.data?.songs?.[0] ?? null
  const second = listed.data?.songs?.[1] ?? null
  if (!first || !second) {
    throw new Error('桩服务没给出足够的搜索结果（应 3 首）')
  }
  check('搜索返回 3 首', (listed.data?.songs ?? []).length, 3)

  await typeInto('.cloud-card .cloud-search input', '云桩')
  await clickByText('.cloud-card .cloud-search button', '搜索')

  const rows = await waitFor(
    async () => {
      // 用页面自己的 `.cloud-actions` 数行，不赌 el-table 的内部 DOM 结构（`fixed` 列的实现换过）
      const n = await cdp.ev('document.querySelectorAll(".cloud-card .el-table .cloud-actions").length')
      return n > 0 ? n : 0
    },
    25000,
    '搜索结果渲染',
  )
  check('界面渲染出 3 行搜索结果', rows, 3)

  const tableText = await textOf('.cloud-card .el-table')
  check('结果含歌名', tableText.includes(first.name), true)
  check('结果含歌手（artists[].name）', tableText.includes(first.artist), true)
  check('结果含专辑（album.name）', tableText.includes(first.album), true)
  check('时长按毫秒→秒换算正确（181000ms → 03:01）', tableText.includes('03:01'), true)
  check(
    '每行恰好两个动作（播放 / 加入待播 → 按钮组）',
    await cdp.ev('document.querySelector(".cloud-card .el-table .cloud-actions").querySelectorAll("button").length'),
    2,
  )

  /* ---- 新版字段 ar / al / dt ---- */
  await stubShape('new')
  const newShape = await cdp.callNative('MusicCloudSearch', JSON.stringify({ keywords: '云桩', limit: 3 }))
  const firstNew = newShape.data?.songs?.[0] ?? {}
  check('新版字段 ar[].name 解析出歌手', firstNew.artist, '云桩歌手 1')
  check('新版字段 al.name 解析出专辑', firstNew.album, '云桩专辑 1')
  check('新版字段 dt（毫秒）解析出时长', firstNew.durationSeconds, 181)

  /* ---- /search 结构认不出时回落到 /cloudsearch ---- */
  await stubShape('fallback')
  await stubReset()
  const fallback = await cdp.callNative('MusicCloudSearch', JSON.stringify({ keywords: '云桩', limit: 3 }))
  check('结构认不出时回落搜索仍成功', (fallback.data?.songs ?? []).length, 3)
  const fallbackRequests = await stubRequests()
  check('确实走了 /cloudsearch 回落端点', fallbackRequests.some((r) => r.path === '/cloudsearch'), true)
  check('回落后歌手仍解析正确', fallback.data?.songs?.[0]?.artist, '云桩歌手 1')

  await stubShape('old')
  await stubReset()

  /* ==================================================================
   * 三、播放：换直链 → 下载 → 入库 → 播放 → 歌词
   * ================================================================ */
  console.log('\n[3/5] 播放（点行内「播放」按钮）')

  const playButton = '.cloud-card .el-table .cloud-actions button'
  await cdp.ev(`document.querySelector(${JSON.stringify(playButton)}).click(); "ok"`)

  await waitFor(
    async () => (await textOf(playButton)).includes('停止'),
    60000,
    '播放完成（整首下载完才开始播，引擎只吃本地文件）',
  )
  check('播放后行内按钮变成「停止」', (await textOf(playButton)).includes('停止'), true)

  const playing = await musicState()
  check('宿主状态 active', playing.active, true)
  check('宿主状态 playing', playing.playing, true)
  check('当前歌名 = 首行搜索结果', playing.songName, first.name)
  check('当前歌手 = 首行搜索结果', playing.author, first.artist)
  check('当前歌词已加载', playing.hasLyric, true)

  const library = (await cdp.callNative('MusicLibrary')).data?.songs ?? []
  const added = library.find((s) => s.songName === first.name)
  check('云歌已写入本地歌库', Boolean(added), true)
  check('入库行有本地文件路径', (added?.localSongUrl ?? '').length > 0, true)
  check('歌词已落库到这一行', (added?.lyric ?? '').includes('云桩歌词第一行'), true)

  await cdp.ev(`document.querySelector(${JSON.stringify(playButton)}).click(); "ok"`)
  await waitFor(async () => (await musicState()).playing === false, 20000, '停止播放')
  check('停止后 playing = false', (await musicState()).playing, false)

  /* ==================================================================
   * 四、去重：二次点播零网络
   * ================================================================ */
  console.log('\n[4/5] 二次点播（按歌名+歌手去重，零网络）')

  await stubReset()
  const replay = await cdp.callNative(
    'MusicCloudPlay',
    JSON.stringify({ id: first.id, name: first.name, artist: first.artist, enqueue: false }),
  )
  check('二次点播 ok', replay.ok, true)
  check('二次点播没有重新下载（downloaded=false）', replay.data?.downloaded, false)
  check('二次点播零网络请求（连换直链都没发）', (await stubRequests()).length, 0)
  check('二次点播仍在播同一首', replay.data?.state?.songName, first.name)

  await cdp.callNative('MusicPlayOrStop', String((await musicState()).songId))
  await waitFor(async () => (await musicState()).playing === false, 20000, '停止二次点播')

  /* ---- 新歌「加入待播」走下载路径，且不抢当前播放 ---- */
  await stubReset()
  const enqueue = await cdp.callNative(
    'MusicCloudPlay',
    JSON.stringify({ id: second.id, name: second.name, artist: second.artist, enqueue: true }),
  )
  check('未入库的歌「加入待播」ok', enqueue.ok, true)
  check('未入库的歌走下载路径（downloaded=true）', enqueue.data?.downloaded, true)
  check('待播队列长度 ≥ 1', (enqueue.data?.state?.queueCount ?? 0) >= 1, true)
  check('加入待播不会自动开播', enqueue.data?.state?.playing, false)

  /* ==================================================================
   * 五、错误路径
   * ================================================================ */
  console.log('\n[5/5] 错误路径')

  const bad = await cdp.callNative('MusicCloudTest', JSON.stringify({ baseUrl: 'http://127.0.0.1:9/nope' }))
  check('不可达地址 ok = false', bad.data?.ok, false)
  check('不可达地址给的是可读文案（不是异常栈）', /无法连接|超时|timeout|HTTP/i.test(bad.data?.message ?? ''), true)

  const noKeywords = await cdp.callNative('MusicCloudSearch', JSON.stringify({ keywords: '   ' }))
  check('空关键字回干净的业务失败（不抛异常）', noKeywords.ok, false)
  check('空关键字给可读提示', /关键字/.test(noKeywords.message ?? ''), true)

  const notJson = await cdp.callNative('MusicCloudTest', JSON.stringify({ baseUrl: `${stubBase}/__nonjson` }))
  check('地址指向非 API 端点时给"不是 JSON"类可读错误', notJson.data?.ok, false)
  check('非 JSON 错误文案说明可能填错了地址', /JSON/.test(notJson.data?.message ?? ''), true)
} catch (error) {
  failures.push(`执行中断：${error.message}`)
} finally {
  /* ---- 恢复现场：原配置 + 停掉播放 + 回首页 ---- */
  try {
    const state = await musicState()
    if (state.active && state.playing) {
      await cdp.callNative('MusicPlayOrStop', String(state.songId))
      stoppedForCleanup = true
    }
  } catch {
    /* 忽略 */
  }

  try {
    await cdp.callNative('SaveAppSettings', JSON.stringify({ Music: { CloudApiBaseUrl: originalCloudUrl } }))
    // 用 GetAppSettings 读回**原始值**做比对：MusicCloudStatus 会做归一化（补 scheme / 去尾斜杠），
    // 拿它比对"恢复成功"会在原值是裸域名时误报失败
    const readBack = await cdp.callNative('GetAppSettings')
    check('收尾已恢复原接口地址', readBack.data?.sections?.Music?.CloudApiBaseUrl ?? null, originalCloudUrl ?? null)
  } catch (error) {
    failures.push(`收尾恢复配置失败：${error.message}`)
  }

  try {
    await stubShape('old')
    await stubReset()
  } catch {
    // 桩服务可能已被关掉，不影响结论
  }

  try {
    await cdp.ev(`location.hash = '#/'`)
    await sleep(600)
  } catch {
    /* 忽略 */
  }

  cdp.close()
}

console.log(
  `\n${stoppedForCleanup ? '（收尾时停掉了脚本开启的播放）\n' : ''}` +
    `✅ 通过 ${passed} 项` +
    (failures.length === 0 ? '' : `，❌ 失败 ${failures.length} 项：\n\n${failures.join('\n---\n')}`),
)
process.exit(failures.length === 0 ? 0 : 1)
