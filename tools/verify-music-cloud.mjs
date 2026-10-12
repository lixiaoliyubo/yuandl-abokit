/**
 * 云音乐（音乐播放器 → 左侧「云音乐」菜单 + 设置页「云音乐」卡片）—— 端到端验证
 * ----------------------------------------------------------------------------
 * 验的是**四条链路真的接通了**，而不是"页面画出来了"：
 *
 *   1. **配置链路**：设置页写的 `Music:CloudApiBaseUrl` → 宿主读得到（无需重启）→
 *      页面据此切换「未配置引导」/「搜索面板」两种形态。
 *      顺带验地址**归一化**：裸 `host:port` 能补 scheme、把整条 `/api/search?…` 粘进来也能削成根地址。
 *   2. **搜索链路**：关键字 + 页码 → `GET {base}/api/search?keyword=&page=` → 解析
 *      歌名/歌手/专辑/封面/直链/歌词 → 渲染成表格；分页（上一页/下一页）以 `totalPages` 为准。
 *   3. **点播链路：只缓存、不入库**（用户 2026-10-12 要求）——「播放」把音频下到
 *      `cache/songs` 后直接播，**不写 `Music_Info`**，所以「本地音乐」里看不到它；
 *      同一首歌二次点播（哪怕直链换了）**零网络**。
 *   4. **下载链路：显式入库**——「下载」复用点播时已缓存的文件（**不再下一遍**）后插库，
 *      此后它才出现在「本地音乐」里；已在库的歌幂等（`added=false`）。
 *   5. **「播放全部」= 把当前页加入播放列表**（用户 2026-10-12 要求）——整批**一次**桥接调用，
 *      整页进队列并从第一首开始播；仍然**只缓存不入库**；**没搜到列表时按钮必须禁用**。
 *
 * 另外钉一条**已修缺陷的回归**（第 9 段 ③）：待播队列非空时点「停止」，不能被引擎那句
 * "播完自动下一首"撤销（旧实现在 ~50ms 内自己又播起来，播的还是队列第一首）。
 * 这条**必须在队列非空时测** —— 队列为空时 `NextSongPlayAsync` 直接返回，症状不发作。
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
 *
 * 🔴 操作列的定位方式（踩过的坑）：云结果行的操作 **3 个动作 → 收进 `RowActionMenu` 下拉**，
 * 原来那个「一行两个按钮」的 `.cloud-actions` 按钮组已经没有了。所以：
 *   · 行锚点用**页面自有的 `.cloud-song`**（每行恰好一个，在非固定列里），再 `closest('tr')`
 *     （EP 2.14 的 `fixed` 列是 sticky、不会重渲染第二份 DOM，但仍不该赌）；
 *   · 触发器按 `button[aria-haspopup="menu"]` 精确取；开关状态读它自己的 `aria-expanded`；
 *   · 菜单项按 `aria-controls` 指向的节点 id 取 —— EP 给每个下拉**都预渲染了菜单节点**
 *     （本页 10 行 → 11 个节点，只有 1 个可见），按可见性/序号挑都可能挑错；
 *   · 收起要 `dispatchEvent(new PointerEvent('pointerdown'))` —— EP 的 click-outside 只认它，
 *     只 `dispatch('click')` 关不掉；而 EP 下拉是 **toggle**，所以每次打开前先收起归零。
 *   · ⚠️ 「本地歌库行数」类断言一律写成**相对量**（基线 ± n）—— 隔离库可能带着上一轮的
 *     行启动（脚本不负责清库），写成绝对值会在第二次跑时假失败。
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
 *     不是宿主为了播放去取的东西。断言"点播/下载零网络"时把它算进去会得到假阳性失败。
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

/** 本地歌库（「本地音乐」筛选视图的数据源）。 */
const librarySongs = async () => (await cdp.callNative('MusicLibrary')).data?.songs ?? []

/**
 * 前置：确保宿主当前**没有在播**。
 *
 * 🔴 必须做。上一轮验证若在「停止」那步失败，宿主会带着一首云歌继续播；下一轮进来时
 * `waitFor(playing === true)` 会**立刻假通过**，于是"当前歌名 = 搜索结果"之类的断言全对不上，
 * 报出来的是上一轮那首歌 —— 看着像产品缺陷，其实是测试没清场（踩过整整一轮）。
 */
async function ensureStopped() {
  for (let i = 0; i < 3; i += 1) {
    const state = await musicState()
    if (!state.active || !state.playing) return
    await cdp.callNative('MusicPlayOrStop', String(state.songId))
    await sleep(600)
  }
}

/** 按「歌名 + 歌手」在本地歌库里找一行。 */
const findInLibrary = async (song) =>
  (await librarySongs()).find((s) => s.songName === song.title && (s.author ?? '') === (song.artist ?? ''))

/**
 * 数云结果表的**数据行** —— 锚在页面自有的 `.cloud-song` 上（每行一个），
 * 不赌 el-table 的内部结构、也不依赖操作列现在长什么样。
 */
const cloudRowCount = () => cdp.ev('document.querySelectorAll(".cloud-card .el-table .cloud-song").length')

/** 关掉所有下拉 —— EP 的 click-outside 监听的是 `pointerdown`（只 dispatch `click` 关不掉）。 */
async function closeMenus() {
  await cdp.ev(`document.body.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true })); document.body.click(); 'ok'`)
  await sleep(250)
}

/** 轮询一个布尔表达式（超时返回 false，不抛 —— 便于断言而不是中断）。 */
async function pollBool(expression, timeoutMs = 6000) {
  const deadline = Date.now() + timeoutMs
  for (;;) {
    if (await cdp.ev(expression)) return true
    if (Date.now() > deadline) return false
    await sleep(120)
  }
}

/**
 * 第 `index` 行的「操作」触发器。
 *
 * 🔴 用 `button[aria-haspopup="menu"]` 精确定位，而不是"行里第一个按钮" ——
 * 将来若某行多出一个按钮，这个选择器不会悄悄指错。
 */
const triggerOf = (index) =>
  `document.querySelectorAll('.cloud-card .el-table .cloud-song')[${index}]?.closest('tr')?.querySelector('button[aria-haspopup="menu"]')`

/**
 * 确保第 `index` 行的下拉**处于打开状态**。
 *
 * 🔴 两个坑一起绕开（都踩过）：
 *   1. EP 的下拉是 **toggle**：已开着再点一下就收起了。所以每次都先 `closeMenus()` 归零，
 *      再点一次 —— 不猜当前是开是关；
 *   2. 点开后 popper 是**异步**挂载的，立刻读会读到空。用触发器自己的 `aria-expanded`
 *      轮询到 `true` 再往下走（EP 会同步维护这个属性）。
 */
async function openRowMenu(index) {
  await closeMenus()
  const ok = await cdp.ev(`(() => {
    const btn = ${triggerOf(index)}
    if (!btn) return false
    btn.click()
    return true
  })()`)
  if (!ok) return false
  return await pollBool(`(${triggerOf(index)})?.getAttribute('aria-expanded') === 'true'`)
}

/**
 * 读第 `index` 行**自己的**下拉菜单项 `[{ text, disabled }]`。
 *
 * 🔴 按 `aria-controls` 指向的节点 id 取菜单，而不是"页面上可见的那个"：
 * EP 给每个下拉都预渲染了菜单节点（本页 10 行 → 11 个节点），按可见性/序号挑都可能挑错。
 */
const rowMenuItems = (index) =>
  cdp.ev(`(() => {
    const btn = ${triggerOf(index)}
    const menu = btn && document.getElementById(btn.getAttribute('aria-controls'))
    if (!menu || menu.offsetParent === null) return []
    return [...menu.querySelectorAll('.el-dropdown-menu__item')].map((i) => ({
      text: (i.innerText || '').trim(),
      disabled: i.className.includes('is-disabled'),
    }))
  })()`)

/** 读一眼第 `index` 行的下拉项，然后**收回**（不留开着状态给后面的调用）。 */
async function rowMenu(index) {
  if (!(await openRowMenu(index))) return []
  const items = await rowMenuItems(index)
  await closeMenus()
  return items
}

/** 打开第 `index` 行的下拉并点某一项（走真实交互路径；点完 EP 会自己收起）。 */
async function clickRowMenuItem(index, text) {
  if (!(await openRowMenu(index))) return false
  const clicked = await cdp.ev(`(() => {
    const btn = ${triggerOf(index)}
    const menu = btn && document.getElementById(btn.getAttribute('aria-controls'))
    if (!menu) return false
    const item = [...menu.querySelectorAll('.el-dropdown-menu__item')]
      .find((i) => (i.innerText || '').trim().includes(${JSON.stringify(text)}))
    if (!item) return false
    item.click()
    return true
  })()`)
  await sleep(200)
  return clicked
}

/** 某行歌曲单元格的文本（用于读「已下载」等标签）。 */
const rowSongText = (index) =>
  cdp.ev(`document.querySelectorAll('.cloud-card .el-table .cloud-song')[${index}]?.innerText ?? ''`)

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
  await closeMenus()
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

  // 上一轮可能留下正在播的云歌（见 ensureStopped 的注释）；先清场再开始断言
  await ensureStopped()
  check('起跑线上没有残留播放', (await musicState()).playing, false)

  /* ==================================================================
   * 一、未配置态：整块换成引导，不给搜索框
   * ================================================================ */
  console.log('\n[1/9] 未配置态的引导')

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
  console.log('\n[2/9] 设置页「云音乐」卡片')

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
  console.log('\n[3/9] 宿主搜索契约')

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
  const second = p1.songs?.[1] ?? {}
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
   * 四、界面：搜索结果 + 分页 + 操作列（下拉三项）
   * ================================================================ */
  console.log('\n[4/9] 界面渲染与分页')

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

  // 3 个动作 → 按项目操作列规范必须是 RowActionMenu 下拉，不是按钮组
  check('每行只有一个「操作」下拉按钮', await cdp.ev(`
    document.querySelectorAll('.cloud-card .el-table .cloud-song')[0].closest('tr').querySelectorAll('button').length
  `), 1)
  check('各行都收进了下拉（整页共 10 个「操作」按钮）', await cdp.ev(`
    [...document.querySelectorAll('.cloud-card .el-table button')].filter((b) => (b.innerText || '').trim().startsWith('操作')).length
  `), STUB_PER_PAGE)
  check('按钮组形态已撤掉（不再有 .cloud-actions）', await cdp.ev('!!document.querySelector(".cloud-card .el-table .cloud-actions")'), false)

  const row0Menu = await rowMenu(0)
  check('第 1 行下拉恰好三项', row0Menu.length, 3)
  check('三项是 播放 / 加入待播 / 下载', row0Menu.map((i) => i.text), ['播放', '加入待播', '下载'])
  check('未入库时「下载」可用', row0Menu[2].disabled, false)

  const hint = await textOf('.cloud-card .cloud-hint')
  check('提示本页条数与无直链条数', hint.replace(/\s+/g, ''), '本页10首（2首无直链）')

  // 云面板是本页唯一"卡片里塞一个 height=100% 的表格"的地方，最容易被压扁/裁切。
  // 判据与 `check-card-clip.mjs` 同款（卡片自身 scrollHeight 不得超出 clientHeight + 4）——
  // 那个工具只跑"路由默认面板"，够不到这里（云面板要先切菜单 + 搜索才有内容）。
  const clip = await cdp.ev(`(() => {
    const card = document.querySelector('.cloud-card')
    if (!card) return null
    return {
      selfCut: card.scrollHeight > card.clientHeight + 4,
      squished: card.clientHeight < 30 && card.scrollHeight > 30,
      height: card.clientHeight,
    }
  })()`)
  check('云卡片没有被裁切（内容放得下）', clip?.selfCut, false)
  check('云卡片没有被压扁', clip?.squished, false)
  check('云卡片有可用高度（表格不至于只露一行）', (clip?.height ?? 0) > 200, true)

  // 第 3 条没有直链 → 三个动作都不该能点
  const row2Menu = await rowMenu(2)
  check('无直链行：播放禁用', row2Menu[0].disabled, true)
  check('无直链行：加入待播禁用', row2Menu[1].disabled, true)
  check('无直链行：下载禁用', row2Menu[2].disabled, true)
  await closeMenus()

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
   * 五、点播：只有缓存、**不进本地音乐**（用户 2026-10-12 要求）
   * ================================================================ */
  console.log('\n[5/9] 点播（点行内「操作 → 播放」）')

  const libBeforePlay = (await librarySongs()).length
  check('点播前这首歌不在本地歌库', await findInLibrary(first), undefined)

  await ensureStopped()
  await stubReset()
  check('点第一行的「播放」', await clickRowMenuItem(0, '播放'), true)

  // 等待条件必须**锁定这首歌**（只等 playing=true 会被残留播放假通过）
  await waitFor(
    async () => {
      const s = await musicState()
      return s.playing === true && s.songName === first.title
    },
    60000,
    '播放完成（整首下到缓存才开始播，引擎只吃本地文件）',
  )

  const playing = await musicState()
  check('宿主状态 active', playing.active, true)
  check('宿主状态 playing', playing.playing, true)
  check('当前歌名 = 首行搜索结果', playing.songName, first.title)
  check('当前歌手 = 首行搜索结果', playing.author, first.artist)
  check('当前歌词已加载（来自 lrcText）', playing.hasLyric, true)
  // 「仅缓存」的云歌曲用负数合成 Id：库内主键恒为正，两边不会撞号
  check('当前歌是「仅缓存」实体（id < 0）', playing.songId < 0, true)

  const playbackRequests = await hostRequests()
  check('宿主确实去下载了搜索给的那条直链（下到缓存）', playbackRequests.some((r) => r.path === firstAudioPath), true)
  check(
    '除下载音频外没有多余的宿主请求（不再二次换直链）',
    playbackRequests.filter((r) => r.path !== firstAudioPath).length,
    0,
  )

  // 🔴 核心语义：点播**不写库** —— 「本地音乐」筛选的是 localSongUrl 非空的库行
  check('点播后这首歌仍**不在**本地歌库', await findInLibrary(first), undefined)
  check('点播没有让本地歌库多出任何行', (await librarySongs()).length, libBeforePlay)

  check('播放后行内下拉首项变成「停止」', (await rowMenu(0))[0].text, '停止')
  await clickRowMenuItem(0, '停止')
  await waitFor(async () => (await musicState()).playing === false, 20000, '停止播放')
  check('停止后 playing = false', (await musicState()).playing, false)

  /* ==================================================================
   * 六、「下载」：复用缓存 + 显式入库（此后才进本地音乐）
   * ================================================================ */
  console.log('\n[6/9] 下载入库（复用缓存，不重复下载）')

  // 先按「歌名 + 歌手」二次点播：**故意换一条不同的直链**（同一音频换个查询串也算不同 URL），
  // 断言它仍然命中缓存 —— 证明去重键是歌名+歌手，不是直链。
  await stubReset()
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
  check('二次点播没有重新下载（fetched=false）', replay.data?.fetched, false)
  check('二次点播仍是「仅缓存」（inLibrary=false）', replay.data?.inLibrary, false)
  check('二次点播零宿主网络请求（换了直链也照样命中缓存）', (await hostRequests()).length, 0)
  check('二次点播仍在播同一首', replay.data?.state?.songName, first.title)

  await cdp.callNative('MusicPlayOrStop', String((await musicState()).songId))
  await waitFor(async () => (await musicState()).playing === false, 20000, '停止二次点播')

  // 显式下载：文件已经在缓存里 → **不该再下一遍**
  const libBeforeDownload = (await librarySongs()).length
  await stubReset()
  const download = await cdp.callNative(
    'MusicCloudDownload',
    JSON.stringify({ url: first.mp3Url, name: first.title, artist: first.artist, lyric: first.lyric }),
  )
  check('下载 ok', download.ok, true)
  check('下载新插了一行（added=true）', download.data?.added, true)
  check('下载复用了点播时的缓存文件（downloaded=false）', download.data?.downloaded, false)
  check('下载零宿主网络请求（文件复用，没重下）', (await hostRequests()).length, 0)
  check('下载回的是库内真实主键行（id > 0）', (download.data?.song?.id ?? 0) > 0, true)

  const inLib = await findInLibrary(first)
  check('下载后这首歌出现在本地歌库', Boolean(inLib), true)
  check('库行有本地文件路径', (inLib?.localSongUrl ?? '').length > 0, true)
  check('库行歌手 = 搜索结果的 artist', inLib?.author, first.artist)
  check('歌词已随下载落库', (inLib?.lyric ?? '').includes('云桩歌词第二行'), true)
  check('库行数 +1（只多出这一行）', (await librarySongs()).length, libBeforeDownload + 1)

  // 已有直链（songUrl 非空）+ 本地文件 → 进「下载列表」筛选视图
  check('库行带着云直链（songUrl 非空）', (inLib?.songUrl ?? '').length > 0, true)

  // 幂等：再点一次「下载」不该插第二行、也不该再下
  await stubReset()
  const downloadAgain = await cdp.callNative(
    'MusicCloudDownload',
    JSON.stringify({ url: first.mp3Url, name: first.title, artist: first.artist, lyric: first.lyric }),
  )
  check('重复下载不插新行（added=false）', downloadAgain.data?.added, false)
  check('重复下载不重复下载文件（downloaded=false）', downloadAgain.data?.downloaded, false)
  check('重复下载零网络', (await hostRequests()).length, 0)
  check('重复下载后库行数没变', (await librarySongs()).length, libBeforeDownload + 1)

  // 入库后再点播 → 播的是库内那行（零网络；它本来就该在本地音乐里）
  await stubReset()
  const replayAfterDownload = await cdp.callNative(
    'MusicCloudPlay',
    JSON.stringify({ url: first.mp3Url, name: first.title, artist: first.artist, lyric: first.lyric, enqueue: false }),
  )
  check('入库后点播命中库行（inLibrary=true）', replayAfterDownload.data?.inLibrary, true)
  check('入库后点播不下载（fetched=false）', replayAfterDownload.data?.fetched, false)
  check('入库后点播零网络', (await hostRequests()).length, 0)
  check('入库后点播不是负数合成 Id', (replayAfterDownload.data?.song?.id ?? 0) > 0, true)
  await cdp.callNative('MusicPlayOrStop', String((await musicState()).songId))
  await waitFor(async () => (await musicState()).playing === false, 20000, '停止入库后点播')

  // UI 侧跟上：该行标「已下载」、下拉里「下载」变成禁用的「已在本地」
  await waitFor(async () => (await rowSongText(0)).includes('已下载'), 15000, '行内出现「已下载」标签')
  check('行内标出「已下载」', (await rowSongText(0)).includes('已下载'), true)
  const row0MenuAfter = await rowMenu(0)
  check('已下载行的下拉里有「已在本地」', row0MenuAfter.map((i) => i.text), ['播放', '加入待播', '已在本地'])
  check('「已在本地」是禁用的（不会重复下载）', row0MenuAfter[2].disabled, true)
  await closeMenus()

  /* ==================================================================
   * 七、加入待播 / 走 UI 下载 / 无歌词 / 无直链
   * ================================================================ */
  console.log('\n[7/9] 加入待播与 UI 下载')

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
  check('加入待播也会去下缓存（fetched=true）', enqueue.data?.fetched, true)
  check('加入待播的歌仍是「仅缓存」（inLibrary=false）', enqueue.data?.inLibrary, false)
  check(
    '加入待播真的下了这条直链（下到缓存，不是去插库）',
    (await hostRequests()).some((r) => r.path === new URL(second.mp3Url).pathname),
    true,
  )
  check('加入待播的情报里 lyricLoaded = true', enqueue.data?.lyricLoaded, true)
  // 🔴 响应里的 song 必须是**写完歌词之后**的那版：SetLyricAsync 只改库、不回填内存实体，
  // 曾经响应回来的是空歌词（DB 有、state.hasLyric=true，看着却像没写成功）
  check('响应里 song.lyric 已回填（不是写库前的空版本）', (enqueue.data?.song?.lyric ?? '').includes('云桩歌词第二行'), true)
  check('待播队列长度 ≥ 1', (enqueue.data?.state?.queueCount ?? 0) >= 1, true)
  check('加入待播不会自动开播', enqueue.data?.state?.playing, false)
  check('加入待播不进本地歌库', await findInLibrary(second), undefined)

  // 走 UI 点第 2 行的「下载」：此时歌词已经缓存好，文件复用、只插一行
  check('仍在第 1 页（第 2 行就是 second）', (await textOf('.cloud-card .cloud-pager__text')).replace(/\s+/g, ''), '1/3')
  const libBeforeUiDownload = (await librarySongs()).length
  await stubReset()
  check('点第 2 行的「下载」', await clickRowMenuItem(1, '下载'), true)
  await waitFor(async () => (await rowSongText(1)).includes('已下载'), 20000, '第 2 行标出「已下载」')
  check('UI 下载后第 2 行标出「已下载」', (await rowSongText(1)).includes('已下载'), true)
  const secondInLib = await findInLibrary(second)
  check('UI 下载后第 2 首进了本地歌库', Boolean(secondInLib), true)
  check('UI 下载复用了缓存（这一次没有下载请求）', (await hostRequests()).length, 0)
  check('库行数 +1', (await librarySongs()).length, libBeforeUiDownload + 1)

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
  check('无歌词条目也能仅缓存', noLyricPlay.data?.fetched, true)
  check('无歌词条目 lyricLoaded = false', noLyricPlay.data?.lyricLoaded, false)
  check('无歌词条目不入库', await findInLibrary(noLyric), undefined)
  check('无歌词条目再次点播命中缓存（零网络）', await (async () => {
    await stubReset()
    const again = await cdp.callNative('MusicCloudPlay', JSON.stringify({
      url: noLyric.mp3Url, name: noLyric.title, artist: noLyric.artist, lyric: '', enqueue: true,
    }))
    return again.data?.fetched === false && (await hostRequests()).length === 0
  })(), true)

  const noLyricId = noLyricPlay.data?.song?.id ?? noLyricPlay.data?.song?.Id
  check('无歌词条目的仅缓存实体 id < 0', noLyricId < 0, true)

  /* ---- 已有歌词不被云端的空歌词冲掉 ---- */
  await stubReset()
  const noLyricDl = await cdp.callNative(
    'MusicCloudDownload',
    JSON.stringify({ url: noLyric.mp3Url, name: noLyric.title, artist: noLyric.artist, lyric: '' }),
  )
  check('无歌词条目能下载入库', noLyricDl.data?.added, true)
  check('无歌词条目下载复用缓存（downloaded=false）', noLyricDl.data?.downloaded, false)
  check('无歌词条目下载后 lyricLoaded = false', noLyricDl.data?.lyricLoaded, false)
  const noLyricLibId = noLyricDl.data?.song?.id ?? noLyricDl.data?.song?.Id
  await cdp.callNative('MusicSetLyric', JSON.stringify({ songId: noLyricLibId, lyric: '[00:00.00]用户手写的歌词\n' }))
  await stubReset()
  const keepLyric = await cdp.callNative(
    'MusicCloudDownload',
    JSON.stringify({ url: noLyric.mp3Url, name: noLyric.title, artist: noLyric.artist, lyric: '' }),
  )
  check('重复下载（空歌词）仍是幂等', keepLyric.data?.added, false)
  const afterKeep = await findInLibrary(noLyric)
  check('用户手写的歌词没有被冲掉', (afterKeep?.lyric ?? '').includes('用户手写的歌词'), true)

  /* ---- 无直链的条目：前端拦住，宿主也应给出可读失败 ---- */
  const noLinkPlay = await cdp.callNative(
    'MusicCloudPlay',
    JSON.stringify({ url: '', name: noLink.title, artist: noLink.artist, enqueue: false }),
  )
  check('没有直链时宿主回业务失败（不抛异常）', noLinkPlay.ok, false)
  check('缺直链的失败码是 InvalidParams', noLinkPlay.code, 'InvalidParams')
  check('缺直链的提示说明缺什么', /url|name/.test(noLinkPlay.message ?? ''), true)

  const noLinkDl = await cdp.callNative(
    'MusicCloudDownload',
    JSON.stringify({ url: '', name: noLink.title, artist: noLink.artist }),
  )
  check('下载缺直链也回业务失败', noLinkDl.ok, false)
  check('下载缺直链的失败码是 InvalidParams', noLinkDl.code, 'InvalidParams')

  /* ==================================================================
   * 八、错误路径
   * ================================================================ */
  console.log('\n[8/9] 错误路径')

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

  /* ==================================================================
   * 九、「播放全部」（把当前页加入播放列表）+ 停止不被自动续播撤销
   * ================================================================ */
  console.log('\n[9/9] 播放全部（当前页入队）')

  const playableOnPage = (p1.songs ?? []).filter((a) => a.playable)

  /* ---- ① 还没搜过 → 按钮必须禁用（用户要求"只有搜到歌曲列表才可以点击"）---- */
  // 重载页面回到"刚进页面、还没搜过"的状态（搜索态只活在页面内存里）
  await cdp.reload()
  await gotoMusicPage()
  await openCloudMenu()
  check(
    '还没搜索时「播放全部」禁用',
    await cdp.ev(`document.querySelector('.cloud-card .cloud-play-all')?.disabled ?? null`),
    true,
  )
  check('按钮仍在（可见但不可点，而不是藏起来）', await cdp.ev(`!!document.querySelector('.cloud-card .cloud-play-all')`), true)

  await searchViaUi('云桩')
  check(
    '搜到列表后「播放全部」可点',
    await cdp.ev(`document.querySelector('.cloud-card .cloud-play-all')?.disabled ?? null`),
    false,
  )

  /* ---- ② 点它：当前页进队列、从第一首开始播、**不入库** ---- */
  const libBeforeAll = (await librarySongs()).length
  await stubReset()
  check('点「播放全部」', await clickByText('.cloud-card .cloud-play-all', '播放全部'), true)

  // 整页要先下到缓存（首次点播一首几秒），给足时间
  await waitFor(
    async () => ((await cdp.callNative('MusicQueue')).data?.songs ?? []).length === playableOnPage.length,
    180000,
    `当前页 ${playableOnPage.length} 首进队列`,
  )

  const queue = (await cdp.callNative('MusicQueue')).data?.songs ?? []
  check('队列 = 当前页可播的条数（8 首；2 首无直链被跳过）', queue.length, playableOnPage.length)
  check('队列第一首 = 搜索结果第一首', queue[0]?.songName, first.title)
  check(
    '队列顺序与页内顺序一致',
    queue.map((a) => a.songName),
    playableOnPage.map((a) => a.title),
  )
  check('未入库的歌是「仅缓存」实体（队列里有负数 Id）', queue.some((a) => a.id < 0), true)

  await waitFor(
    async () => {
      const s = await musicState()
      return s.playing === true && s.songName === first.title
    },
    60000,
    '从第一首开始播',
  )
  const afterAll = await musicState()
  check('播放全部后正在播', afterAll.playing, true)
  check('queueCount = 入队条数', afterAll.queueCount, playableOnPage.length)
  check('「播放全部」仍然只缓存、不入库', (await librarySongs()).length, libBeforeAll)

  /* ---- ③ 回归：队列非空时「停止」不能被"播完自动下一首"撤销 ----
     因子隔离过的真实缺陷：Stop 之后 NAudio 的 PlaybackStopped 仍会迟到触发，
     旧实现把它当"自然播完"→ 播放队列第一首，用户点的「停止」被撤销（约 50ms 内自己又播起来）。
     队列为空时不会发作（NextSongPlayAsync 直接返回）—— 所以这条必须在**队列非空**时测。 */
  const beforeStop = await musicState()
  check('回归前置：正在播且待播队列非空', beforeStop.playing === true && beforeStop.queueCount > 0, true)
  await cdp.callNative('MusicPlayOrStop', String(beforeStop.songId))
  await sleep(1500)
  check('「停止」没有被自动续播撤销（等了 1.5s 仍是停止态）', (await musicState()).playing, false)

  /* ---- ④ 底部那行重复的「正在播放」确实没了（DOM 侧对照静态断言）---- */
  check('底部控制条里没有重复的正在播放行', await cdp.ev(`!!document.querySelector('.control-bar .now-playing-row')`), false)
  check('顶部仍有正在播放行（同一信息只留一处）', await cdp.ev(`!!document.querySelector('.now-playing .now-playing-row')`), true)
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
