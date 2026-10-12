/**
 * 云音乐（音乐播放器 → 左侧「云音乐」菜单 + 设置页「云音乐」卡片）—— 端到端验证
 * ----------------------------------------------------------------------------
 * 验的是**三条链路真的接通了**，而不是"页面画出来了"：
 *
 *   1. **配置链路**：设置页写的 `Music:CloudApiBaseUrl` → 宿主读得到（无需重启）→
 *      页面据此切换「未配置引导」/「搜索面板」两种形态。
 *      顺带验地址**归一化**：裸 `host:port` 能补 scheme、把整条 `/api/search?…` 粘进来也能削成根地址。
 *   2. **搜索链路**：关键字 + 页码 → `GET {base}/api/search?keyword=&page=` → 解析
 *      歌名/歌手/专辑/封面/直链/歌词 → 渲染成表格；分页（上一页/下一页）以 `totalPages` 为准。
 *   3. **播放链路**：搜索结果的 `mp3Url`（内联直链）→ 下载 → 入库 → 播放 → `lrcText` 落库；
 *      以及**二次点播零网络**（按歌名+歌手去重，而不是按直链去重）。
 *
 * 与 `verify-music.mjs` 的分工：那边只做只读探针（不切歌、不写库、不污染用户会话），
 * 这边会**真的下载并往 Music_Info 写行**，因此**必须用隔离库启动宿主**：
 *
 *   node tools/stub-cloudmusic-server.mjs 5051
 *   YUANDL_DB_TYPE=Sqlite YUANDL_DB_CONNECTION="Data Source=E:\Yuandl.ToolsApp.Vue\bin\e2e-music-cloud.db" \
 *     Yuandl.DevTools.exe --webview2-debug-port=9222
 *   NO_PROXY='127.0.0.1,localhost' node tools/verify-music-cloud.mjs 9222 5051
 *
 * ⚠️ 起宿主时务必带 `NO_PROXY`：本机代理会吞掉 Node 到 CDP 的 fetch（ECONNREFUSED）。
 * ⚠️ 脚本会临时改 `Music.CloudApiBaseUrl`，**收尾时恢复原值**（无论中间是否失败）。
 * ⚠️ 别和用户同时用同一个宿主实例：脚本会改配置 + 往隔离库写行。
 */

import { connectCdp } from './lib/cdp.mjs'

const cdpPort = Number(process.argv[2] ?? 9222)
const stubPort = Number(process.argv[3] ?? 5051)
const stubBase = `http://127.0.0.1:${stubPort}`

/** 桩服务每页固定 10 条、共 25 首 → 3 页（第 3 页 5 首）。见 stub-cloudmusic-server.mjs */
const STUB_PER_PAGE = 10
const STUB_TOTAL_PAGES = 3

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

/**
 * 宿主发起的网络请求（滤掉两样**与"宿主有没有联网"无关**的东西）：
 *   · `/__*` 控制端点 —— 脚本自己的抓取会被记进去，不过滤则"零网络"永远 ≥ 1
 *   · `/media/cover.svg` —— 表格里的封面是**页面**（WebView2）直接加载的展示图，
 *     不是宿主为了播放去取的东西。断言"点播零网络"时把它算进去会得到假阳性失败。
 */
async function hostRequests() {
  return (await stubRequests()).filter(
    (r) => !r.path.startsWith('/__') && r.path !== '/media/cover.svg',
  )
}

async function stubReset() {
  await fetch(`${stubBase}/__reset`, { signal: AbortSignal.timeout(4000) })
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

/** 数结果表里的行（用页面自己的 `.cloud-actions`，不赌 el-table 的内部 DOM 结构）。 */
const cloudRowCount = () => cdp.ev('document.querySelectorAll(".cloud-card .el-table .cloud-actions").length')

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

/** 走 UI 搜一次并等结果落到表格里。 */
async function searchViaUi(keywords) {
  await typeInto('.cloud-card .cloud-search input', keywords)
  await clickByText('.cloud-card .cloud-search button', '搜索')
  await waitFor(async () => (await cdp.ev(`!!document.querySelector(".cloud-card .el-table")`)), 20000, '结果表出现')
  await waitFor(
    async () => (await cdp.ev('document.querySelector(".cloud-card .el-table .el-loading-mask")?.style.display ?? "none"')) === 'none',
    25000,
    '搜索结果加载完',
  )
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
  console.log('\n[1/7] 未配置态的引导')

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

  check(
    '点「前往设置」跳到设置页',
    await (async () => {
      await clickByText('.cloud-card button', '前往设置')
      await sleep(900)
      return await cdp.ev(`location.hash.includes('/settings')`)
    })(),
    true,
  )

  /* ==================================================================
   * 二、设置页「云音乐」卡片（占位文案 + 保存）
   * ================================================================ */
  console.log('\n[2/7] 设置页「云音乐」卡片')

  /** 取「云音乐」卡片的 { 占位文案, 是否有测试连接按钮 }（按标题文本定位，不赌卡片序号）。 */
  const cloudCardProbe = await cdp.ev(`(() => {
    const card = [...document.querySelectorAll('.settings__card')]
      .find((c) => (c.querySelector('.settings__card-title')?.innerText || '').trim() === '云音乐')
    if (!card) return null
    const input = card.querySelector('input')
    return {
      placeholder: input?.getAttribute('placeholder') ?? '',
      hasTestButton: [...card.querySelectorAll('button')].some((b) => (b.innerText || '').includes('测试连接')),
    }
  })()`)
  check('设置页有「云音乐」卡片', cloudCardProbe !== null, true)
  check('占位文案指向默认地址 localhost:5050', cloudCardProbe?.placeholder, 'http://localhost:5050')
  check('卡片上有「测试连接」按钮', cloudCardProbe?.hasTestButton, true)

  // 先离开设置页再改配置：设置页的表单是挂载时一次性读入的，留在页面上写配置
  // 会让"改了但界面没变"的困惑留在截图里（也免得以后加了自动保存时两边打架）
  await gotoMusicPage()

  const saved = await cdp.callNative('SaveAppSettings', JSON.stringify({ Music: { CloudApiBaseUrl: stubBase } }))
  check('保存接口地址被接受（applied 含 Music）', (saved.data?.applied ?? []).includes('Music'), true)

  const statusOn = await cdp.callNative('MusicCloudStatus')
  check('MusicCloudStatus.configured = true', statusOn.data?.configured, true)
  check('MusicCloudStatus.baseUrl 与写入一致', statusOn.data?.baseUrl, stubBase)

  /* ==================================================================
   * 三、宿主搜索契约（分页 / 越界 / 地址归一化）
   * ================================================================ */
  console.log('\n[3/7] 宿主搜索契约')

  const probe = await cdp.callNative('MusicCloudTest', JSON.stringify({ baseUrl: stubBase }))
  check('MusicCloudTest 连通探测 ok', probe.data?.ok, true)
  check('MusicCloudTest 真的搜到了结果（不是只探端口）', (probe.data?.songCount ?? 0) >= 1, true)

  /** 直接问宿主搜一页（不经界面），用来钉住契约。 */
  const search = async (keywords, page) =>
    (await cdp.callNative('MusicCloudSearch', JSON.stringify({ keywords, page }))).data ?? {}

  const p1 = await search('云桩', 1)
  check('第 1 页 page 回显 1', p1.page, 1)
  check('第 1 页 totalPages = 3', p1.totalPages, STUB_TOTAL_PAGES)
  check('第 1 页 perPage = 10（服务端固定，不可配）', p1.perPage, STUB_PER_PAGE)
  check('第 1 页 count = 10', p1.count, STUB_PER_PAGE)
  check('第 1 页 songs 10 条', (p1.songs ?? []).length, STUB_PER_PAGE)

  const first = p1.songs?.[0] ?? {}
  const noLink = p1.songs?.[2] ?? {}
  const noLyric = p1.songs?.[3] ?? {}
  // 音频路径从直链里**算出来**，不写死：桩的直链带着每轮的 nonce（真实服务的直链也带时效段）
  const firstAudioPath = first.mp3Url ? new URL(first.mp3Url).pathname : ''
  check('直链字段 mp3Url 内联在搜索结果里', /^\/media\/t1-.+\.wav$/.test(firstAudioPath), true)
  check('歌词字段 lrcText 内联在搜索结果里', (first.lyric ?? '').includes('云桩歌词第二行'), true)
  check('playable = true（有直链）', first.playable, true)
  check('playable = false（第 3 条桩里没给直链）', noLink.playable, false)
  check('没有直链的条目 mp3Url 为空串', noLink.mp3Url, '')
  check('有的条目 lrcText 为空串（第 4 条）', noLyric.lyric, '')
  check('时长不在契约里（该接口不给）', first.durationSeconds, undefined)

  const p3 = await search('云桩', 3)
  check('第 3 页（尾页）songs 5 条', (p3.songs ?? []).length, 5)
  check('第 3 页 totalPages 仍是 3', p3.totalPages, STUB_TOTAL_PAGES)

  // 🔴 越界页：服务端不是 4xx，而是把 totalPages 压成 1 + 空列表。
  // 前端必须靠"页码夹取"挡住，否则页码会变成 "4 / 1"，翻页器作废。
  const overshoot = await search('云桩', 4)
  check('越界页 songs 为空（不是报错）', (overshoot.songs ?? []).length, 0)
  check('越界页 totalPages 被服务端压成 1（这就是前端要防的）', overshoot.totalPages, 1)

  // 地址归一化：用户在设置页很容易省 scheme，或者把整条搜索地址粘进来
  const bare = await cdp.callNative('MusicCloudTest', JSON.stringify({ baseUrl: `127.0.0.1:${stubPort}` }))
  check('裸 host:port 能补上 scheme（不用写 http://）', bare.data?.ok, true)

  const fullUrl = await cdp.callNative(
    'MusicCloudTest',
    JSON.stringify({ baseUrl: `${stubBase}/api/search?keyword=%E6%B5%8B&page=1` }),
  )
  check('把整条 /api/search?… 粘进来也能削成根地址', fullUrl.data?.ok, true)
  check('削地址后仍真的搜到了结果', (fullUrl.data?.songCount ?? 0) >= 1, true)

  /* ==================================================================
   * 四、界面：搜索结果 + 分页 + 无直链行
   * ================================================================ */
  console.log('\n[4/7] 界面渲染与分页')

  await gotoMusicPage()
  await openCloudMenu()
  check('已配置时渲染搜索框', await cdp.ev('!!document.querySelector(".cloud-card .cloud-search")'), true)
  check('已配置时不再渲染引导块', await cdp.ev('!!document.querySelector(".cloud-card .cloud-guide")'), false)

  await searchViaUi('云桩')
  check('界面渲染出 10 行搜索结果', await cloudRowCount(), STUB_PER_PAGE)

  const tableText = await textOf('.cloud-card .el-table')
  check('结果含歌名', tableText.includes(first.title), true)
  check('结果含歌手', tableText.includes(first.artist), true)
  check('结果含专辑', tableText.includes(first.album), true)
  check('结果里没有「时长」列（该接口不给时长）', tableText.includes('时长'), false)
  check('无直链的行标出「无直链」', tableText.includes('无直链'), true)
  check(
    '每行恰好两个动作（播放 / 加入待播 → 按钮组）',
    await cdp.ev('document.querySelector(".cloud-card .el-table .cloud-actions").querySelectorAll("button").length'),
    2,
  )

  const hint = await textOf('.cloud-card .cloud-hint')
  check('提示本页条数与无直链条数', hint.replace(/\s+/g, ''), '本页10首（2首无直链）')

  check('第 3 行的「播放」按钮被禁用（没有直链）', await cdp.ev(`
    document.querySelectorAll('.cloud-card .el-table .cloud-actions')[2].querySelectorAll('button')[0].disabled
  `), true)
  check('第 1 行的「播放」按钮可用', await cdp.ev(`
    document.querySelectorAll('.cloud-card .el-table .cloud-actions')[0].querySelectorAll('button')[0].disabled
  `), false)

  /* ---- 分页：上一页 / 下一页 ---- */
  check('分页显示 1 / 3', (await textOf('.cloud-card .cloud-pager__text')).replace(/\s+/g, ''), '1/3')
  check('第 1 页「上一页」禁用', await cdp.ev(`
    document.querySelector('.cloud-card .cloud-pager').querySelectorAll('button')[0].disabled
  `), true)

  await clickByText('.cloud-card .cloud-pager button', '下一页')
  await waitFor(async () => /^2\s*\/\s*3$/.test((await textOf('.cloud-card .cloud-pager__text')).trim()), 20000, '翻到第 2 页')
  check('第 2 页仍是 10 行', await cloudRowCount(), STUB_PER_PAGE)
  check('第 2 页首行歌名 = 桩的第 11 首', (await textOf('.cloud-card .el-table')).includes('云桩曲 11'), true)
  check('第 2 页「上一页」可用', await cdp.ev(`
    document.querySelector('.cloud-card .cloud-pager').querySelectorAll('button')[0].disabled
  `), false)

  await clickByText('.cloud-card .cloud-pager button', '下一页')
  await waitFor(async () => /^3\s*\/\s*3$/.test((await textOf('.cloud-card .cloud-pager__text')).trim()), 20000, '翻到第 3 页')
  check('第 3 页（尾页）只 5 行', await cloudRowCount(), 5)
  check('尾页「下一页」禁用', await cdp.ev(`
    document.querySelector('.cloud-card .cloud-pager').querySelectorAll('button')[1].disabled
  `), true)

  await clickByText('.cloud-card .cloud-pager button', '上一页')
  await waitFor(async () => /^2\s*\/\s*3$/.test((await textOf('.cloud-card .cloud-pager__text')).trim()), 20000, '翻回第 2 页')

  // 回到第 1 页再往下做播放测试（首行就是 first）
  await clickByText('.cloud-card .cloud-pager button', '上一页')
  await waitFor(async () => /^1\s*\/\s*3$/.test((await textOf('.cloud-card .cloud-pager__text')).trim()), 20000, '翻回第 1 页')

  /* ==================================================================
   * 五、播放：内联直链 → 下载 → 入库 → 播放 → 歌词落库
   * ================================================================ */
  console.log('\n[5/7] 播放（点行内「播放」按钮）')

  await stubReset()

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
  check('当前歌名 = 首行搜索结果', playing.songName, first.title)
  check('当前歌手 = 首行搜索结果', playing.author, first.artist)
  check('当前歌词已加载（来自 lrcText）', playing.hasLyric, true)

  const downloaded = await hostRequests()
  check('宿主确实去下载了搜索给的那条直链', downloaded.some((r) => r.path === firstAudioPath), true)
  check(
    '除下载音频外没有多余的宿主请求（不再二次换直链）',
    downloaded.filter((r) => r.path !== firstAudioPath).length,
    0,
  )

  const library = (await cdp.callNative('MusicLibrary')).data?.songs ?? []
  const added = library.find((s) => s.songName === first.title)
  check('云歌已写入本地歌库', Boolean(added), true)
  check('入库行有本地文件路径', (added?.localSongUrl ?? '').length > 0, true)
  check('入库行歌手 = 搜索结果的 artist', added?.author, first.artist)
  check('歌词已落库到这一行', (added?.lyric ?? '').includes('云桩歌词第二行'), true)

  await cdp.ev(`document.querySelector(${JSON.stringify(playButton)}).click(); "ok"`)
  await waitFor(async () => (await musicState()).playing === false, 20000, '停止播放')
  check('停止后 playing = false', (await musicState()).playing, false)

  /* ==================================================================
   * 六、去重：按歌名+歌手，不按直链 → 二次点播零网络
   * ================================================================ */
  console.log('\n[6/7] 二次点播（按歌名+歌手去重，零网络）')

  await stubReset()

  // 🔴 故意换一条**不同的直链**（同一个音频换个查询串也算不同 URL），
  // 断言它仍然命中缓存 —— 证明去重键是歌名+歌手，不是直链。
  const replay = await cdp.callNative(
    'MusicCloudPlay',
    JSON.stringify({
      url: `${first.mp3Url}?again=1`,
      name: first.title,
      artist: first.artist,
      lyric: first.lyric,
      enqueue: false,
    }),
  )
  check('二次点播 ok', replay.ok, true)
  check('二次点播没有重新下载（downloaded=false）', replay.data?.downloaded, false)
  check('二次点播零宿主网络请求（换了直链也照样命中缓存）', (await hostRequests()).length, 0)
  check('二次点播仍在播同一首', replay.data?.state?.songName, first.title)

  await cdp.callNative('MusicPlayOrStop', String((await musicState()).songId))
  await waitFor(async () => (await musicState()).playing === false, 20000, '停止二次点播')

  /* ---- 新歌「加入待播」走下载路径，且不抢当前播放 ---- */
  const second = p1.songs?.[1] ?? {}
  await stubReset()
  const enqueue = await cdp.callNative(
    'MusicCloudPlay',
    JSON.stringify({
      url: second.mp3Url,
      name: second.title,
      artist: second.artist,
      lyric: second.lyric,
      enqueue: true,
    }),
  )
  check('未入库的歌「加入待播」ok', enqueue.ok, true)
  check('未入库的歌走下载路径（downloaded=true）', enqueue.data?.downloaded, true)
  check('加入待播的情报里 lyricLoaded = true', enqueue.data?.lyricLoaded, true)
  // 🔴 响应里的 song 必须是**写完歌词之后**的那版：SetLyricAsync 只改库、不回填内存实体，
  // 曾经响应回来的是空歌词（DB 有、state.hasLyric=true，看着却像没写成功）
  check('响应里 song.lyric 已回填（不是写库前的空版本）', (enqueue.data?.song?.lyric ?? '').includes('云桩歌词第二行'), true)
  check('待播队列长度 ≥ 1', (enqueue.data?.state?.queueCount ?? 0) >= 1, true)
  check('加入待播不会自动开播', enqueue.data?.state?.playing, false)

  /* ---- 没给歌词的条目：不写歌词，也不去猜 ---- */
  await stubReset()
  const noLyricPlay = await cdp.callNative(
    'MusicCloudPlay',
    JSON.stringify({
      url: noLyric.mp3Url,
      name: noLyric.title,
      artist: noLyric.artist,
      lyric: noLyric.lyric,
      enqueue: true,
    }),
  )
  check('无歌词条目也能入库', noLyricPlay.data?.downloaded, true)
  check('无歌词条目 lyricLoaded = false', noLyricPlay.data?.lyricLoaded, false)
  check('无歌词条目入库行歌词为空', (noLyricPlay.data?.song?.Lyric ?? noLyricPlay.data?.song?.lyric ?? ''), '')

  /* ---- 已有歌词不被云端的空歌词冲掉 ---- */
  const noLyricId = noLyricPlay.data?.song?.Id ?? noLyricPlay.data?.song?.id
  await cdp.callNative('MusicSetLyric', JSON.stringify({ songId: noLyricId, lyric: '[00:00.00]用户手写的歌词\n' }))
  await stubReset()
  const keepLyric = await cdp.callNative(
    'MusicCloudPlay',
    JSON.stringify({
      url: noLyric.mp3Url,
      name: noLyric.title,
      artist: noLyric.artist,
      lyric: '',
      enqueue: true,
    }),
  )
  check('重复点播（空歌词）走缓存', keepLyric.data?.downloaded, false)
  const afterKeep = ((await cdp.callNative('MusicLibrary')).data?.songs ?? []).find(
    (s) => s.songName === noLyric.title,
  )
  check('用户手写的歌词没有被冲掉', (afterKeep?.lyric ?? '').includes('用户手写的歌词'), true)

  /* ---- 无直链的条目：前端拦住，宿主也应给出可读失败 ---- */
  const noLinkPlay = await cdp.callNative(
    'MusicCloudPlay',
    JSON.stringify({ url: '', name: noLink.title, artist: noLink.artist, enqueue: false }),
  )
  check('没有直链时宿主回业务失败（不抛异常）', noLinkPlay.ok, false)
  check('缺直链的失败码是 InvalidParams', noLinkPlay.code, 'InvalidParams')
  check('缺直链的提示说明缺什么', /url|name/.test(noLinkPlay.message ?? ''), true)

  /* ==================================================================
   * 七、错误路径
   * ================================================================ */
  console.log('\n[7/7] 错误路径')

  const bad = await cdp.callNative('MusicCloudTest', JSON.stringify({ baseUrl: 'http://127.0.0.1:9/nope' }))
  check('不可达地址 ok = false', bad.data?.ok, false)
  check('不可达地址给的是可读文案（不是异常栈）', /无法连接|超时|timeout|HTTP/i.test(bad.data?.message ?? ''), true)

  const noKeywords = await cdp.callNative('MusicCloudSearch', JSON.stringify({ keywords: '   ' }))
  check('空关键字回干净的业务失败（不抛异常）', noKeywords.ok, false)
  check('空关键字的失败码是 InvalidParams', noKeywords.code, 'InvalidParams')
  check('空关键字给可读提示', /关键字/.test(noKeywords.message ?? ''), true)

  // 400 + {"error":"…"} —— 服务端把原因写在 body 里，宿主要把它提出来
  const apiError = await cdp.callNative('MusicCloudTest', JSON.stringify({ baseUrl: `${stubBase}/__apierror` }))
  check('接口回 400 + error 时 ok = false', apiError.data?.ok, false)
  check('把 body 里的 error 原文提出来了（不是只报状态码）', /keyword 不能为空/.test(apiError.data?.message ?? ''), true)

  // 400 + 空 body
  const apiEmpty = await cdp.callNative('MusicCloudTest', JSON.stringify({ baseUrl: `${stubBase}/__apiempty` }))
  check('接口回 400 + 空 body 时 ok = false', apiEmpty.data?.ok, false)
  check('空响应给的是可读文案', /空响应|HTTP\s*400/.test(apiEmpty.data?.message ?? ''), true)

  // 200 + 非 JSON
  const notJson = await cdp.callNative('MusicCloudTest', JSON.stringify({ baseUrl: `${stubBase}/__nonjson` }))
  check('地址指向非 API 端点时给"不是 JSON"类可读错误', notJson.data?.ok, false)
  check('非 JSON 错误文案说明可能填错了地址', /JSON/.test(notJson.data?.message ?? ''), true)

  // 地址写法不合法
  const invalid = await cdp.callNative('MusicCloudTest', JSON.stringify({ baseUrl: 'ftp://example.com' }))
  check('非 http/https 地址直接判为未配置（ok = false）', invalid.data?.ok, false)
  check('非法地址提示里给出了正确写法', /5050/.test(invalid.data?.message ?? ''), true)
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
