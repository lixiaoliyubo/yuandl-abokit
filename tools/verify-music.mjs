/**
 * 音乐播放器（MusicPage → /mediaing/music）—— 验证
 * ----------------------------------------------------------------------------
 * 两类检查：
 *   · **静态一致性**（不需要宿主，永远跑）——
 *       1. 消息名成对：`WebMessages.cs` 的 `music.state`/`music.library` ↔ `api/messages.ts`；
 *       2. 播放模式名成对：C# `PlayModelEnum` ↔ TS `MusicStatePayload.mode` 联合类型
 *          （桥接回推的是 `mode.ToString()`，拼错静默失效）；
 *       3. 桥接方法成对：`NativeBridge.Music.cs` ↔ `host.ts` 的 `music` 域；
 *       4. 云歌曲「播放只缓存 / 下载才入库」的分工没被改回去（用户 2026-10-12 要求）。
 *   · **端到端**（需要宿主带 `--webview2-debug-port` 启动）——
 *       只做**只读**探针（绝不切歌/调音量/开窗，避免污染用户会话）：
 *       `MusicState`（ok + 字段形状 + 合法模式名）、`MusicLibrary`（ok + 数组）、
 *       `MusicQueue`（ok + 数组）、`MusicTogglePlay` 无当前歌时是干净 no-op。
 *     真实播放的验收（声音/进度/小窗/歌词）是物理行为，见 README §6.56 的人工验收清单。
 *
 * 运行：node --experimental-strip-types tools/verify-music.mjs [CDP端口]
 */

import { existsSync, readFileSync } from 'node:fs'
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

for (const [key, value] of [
  ['MusicState', 'music.state'],
  ['MusicLibrary', 'music.library'],
]) {
  check(`C# HostMessageNames.${key} = '${value}'`, csMessages.includes(`public const string ${key} = "${value}"`), true)
  check(`TS HostMessageNames.${key} = '${value}'`, tsMessages.includes(`${key}: '${value}'`), true)
}

// 播放模式名成对
const csEnumFile = readFileSync(join(root, 'Yuandl.Entity/Enums/PlayModelEnum.cs'), 'utf8')
const csModes = [...csEnumFile.matchAll(/^\s{4}(\w+),/gm)].map((m) => m[1])
const tsModeBody = tsMessages.slice(tsMessages.indexOf("mode: 'ListLoop'"), tsMessages.indexOf('queueCount'))
const tsModes = [...tsModeBody.matchAll(/'(\w+)'/g)].map((m) => m[1])
check('播放模式名两侧逐字一致', [...csModes].sort(), [...tsModes].sort())

// 桥接方法成对
const csMusic = readFileSync(join(root, 'Yuandl.DevTools/Bridge/NativeBridge.Music.cs'), 'utf8')
const tsHost = readFileSync(join(root, 'Yuandl.Web/src/api/host.ts'), 'utf8')
for (const method of [
  'MusicState',
  'MusicLibrary',
  'MusicPlayOrStop',
  'MusicTogglePlay',
  'MusicPrevious',
  'MusicNext',
  'MusicSeek',
  'MusicSetVolume',
  'MusicToggleMute',
  'MusicCycleMode',
  'MusicPlayAll',
  'MusicEnqueue',
  'MusicRemoveFromQueue',
  'MusicQueue',
  'MusicToggleLike',
  'MusicDeleteSong',
  'MusicImportLocal',
  'MusicAddByUrl',
  'MusicSetLyric',
  'MusicToggleMini',
  'MusicToggleLyric',
  'MusicPageMounted',
  'MusicPageUnmounted',
  'MusicSaveState',
  // 云音乐（搜索 → 仅缓存播放 → 显式下载入库 → 整页播放全部）
  'MusicCloudStatus',
  'MusicCloudSearch',
  'MusicCloudPlay',
  'MusicCloudPlayAll',
  'MusicCloudDownload',
  'MusicCloudTest',
]) {
  check(`C# 桥接方法 ${method}`, new RegExp(`Task<string> ${method}\\(`).test(csMusic), true)
  check(`TS music 域调用 '${method}'`, tsHost.includes(`'${method}'`), true)
}

/* ---- 云音乐配置落点：段名/键名/白名单三处必须一致 ----
   🔴 这三处任一处漏了都是"**保存成功但读不到**"的静默失效：
      · 段名与 `AppSettingsFile.ReadString` 不一致 → 客户端永远读不到地址；
      · 段不在 `WritableRoots` 白名单 → 保存被丢弃（还不报错）；
      · 段不进 `GetAppSettings` 快照 → 设置页回读为空、每次进页面都像没配。 */
const csCloudApi = readFileSync(join(root, 'Yuandl.DevTools/Services/Music/MusicCloudApi.cs'), 'utf8')
const csSettingsStore = readFileSync(join(root, 'Yuandl.DevTools/Services/Config/AppSettingsStore.cs'), 'utf8')
const csSettingsBridge = readFileSync(join(root, 'Yuandl.DevTools/Bridge/NativeBridge.Settings.cs'), 'utf8')
const tsSettings = readFileSync(join(root, 'Yuandl.Web/src/views/SettingsView.vue'), 'utf8')

check('云音乐配置段名 = Music（客户端常量）', csCloudApi.includes('Section = "Music"'), true)
check('云音乐配置键名 = CloudApiBaseUrl（客户端常量）', csCloudApi.includes('BaseUrlKey = "CloudApiBaseUrl"'), true)
check('Music 段在可写白名单里（否则保存被静默丢弃）', /"Music",/.test(csSettingsStore), true)
check('Music 段进 GetAppSettings 快照（否则设置页回读为空）', csSettingsBridge.includes('"Music"'), true)
check('设置页写的是 CloudApiBaseUrl 键', tsSettings.includes('CloudApiBaseUrl:'), true)

/* ---- 空地址必须回可读错误码而不是抛异常：前端靠它切回"未配置"引导态 ---- */
check('宿主未配置时回 CloudNotConfigured 码', csMusic.includes('CloudNotConfigured'), true)
check('前端按 CloudNotConfigured 码判定（不做文案匹配）', readFileSync(join(root, 'Yuandl.Web/src/views/MusicView.vue'), 'utf8').includes("'CloudNotConfigured'"), true)

/* ---- 搜索契约：只传 keyword + page，且错误要从 body 里挖 ----
   🔴 这几条都是"实测出来的接口脾气"，改动一旦违反就是线上才发现的静默失效：
      · 多传 perPage/limit 之类服务端会忽略，但也没必要传（每页固定 10，改不了）；
      · page 必传（漏了服务端回 400 + 空 body）；
      · 关键字为空时服务端回 400 + `{"error":"…"}` —— 只看状态码会把原因丢掉；
      · 用户很容易把整条 `/api/search?…` 粘进配置项，必须能削成根地址。 */
check('搜索只带 keyword 与 page（不多传 perPage/limit）', /keyword=\{Uri\.EscapeDataString\(keywords\)\}&page=\{requested\}/.test(csCloudApi), true)
check('客户端不打 perPage/limit 这类参数', /[\?&](perPage|limit|pageSize)=/.test(csCloudApi), false)
check('从错误 body 里提出 error/message 字段', csCloudApi.includes('TryReadError'), true)
check('归一化会削掉结尾的 /api/search（用户可能粘整条地址）', /SearchPath \+ "\?"/.test(csCloudApi), true)

/* ---- 设置页文案不能还指着老的 NeteaseCloudMusicApi / 3000 端口 ---- */
check('设置页占位文案已换成用户的服务地址', tsSettings.includes("'http://localhost:5050'"), true)
check('设置页不再提 NeteaseCloudMusicApi', /NeteaseCloudMusicApi/.test(tsSettings), false)

/* ---- 云歌曲：「播放只缓存 / 下载才入库」的分工（用户 2026-10-12 明确要求）----
   🔴 这几条钉的是**行为边界**，不是文案。三条链路各有一个"回头就退化成老行为"的入口：
      · 播放链路一旦回头去调 `AddByUrlAsync`，就又是"点一下顺带进本地音乐"；
      · 前端 `onCloudPlay` 一旦调 `upsertLibrarySong`，左侧歌单会出现宿主库里并不存在的条目；
      · 「下载」链路一旦不再复用缓存文件，「先播后下载」就要白下一遍。
   静态断言只能钉住"代码形态"，真实语义由 `verify-music-cloud.mjs` 端到端兜住。 */

const csSession = readFileSync(join(root, 'Yuandl.DevTools/Services/Music/MusicPlayerSession.cs'), 'utf8')
const tsMusicView = readFileSync(join(root, 'Yuandl.Web/src/views/MusicView.vue'), 'utf8')

/**
 * 截一个成员的实现体：从签名处起，到下一个成员的文档注释止。
 * 用来断言"**这个方法体内**有没有某调用" —— 直接对整文件做正则会被同文件别处的同名调用带偏。
 *
 * 🔴 两种注释风格都要认：C# 成员前面是缩进的 `/// <summary>`，`<script setup>` 里的函数前面是顶格的 `/**`。
 * 只认前者会让 TS 函数一直吃到文件末尾（下一个函数的调用就被算成"这个函数里的"）——踩过。
 */
function memberBody(source, signature) {
  const start = source.indexOf(signature)
  if (start < 0) return ''
  const rest = source.slice(start + signature.length)
  const cuts = [rest.indexOf('\n    /// <summary>'), rest.indexOf('\n/**')].filter((i) => i >= 0)
  return cuts.length === 0 ? rest : rest.slice(0, Math.min(...cuts))
}

const playBody = memberBody(csSession, 'public async Task<CloudPlayOutcome> PlayCloudCachedAsync(')
check('宿主有「仅缓存播放」方法', playBody.length > 0, true)
check('仅缓存播放**不调** AddByUrlAsync（调了就又变成点播即入库）', /AddByUrlAsync/.test(playBody), false)
check('仅缓存播放**不插库**（体内没有 Insertable）', /Insertable/.test(playBody), false)
check('仅缓存播放会先找库里已有的那行（已在本地 → 播它、零网络）', /FindPlayableByNameAsync/.test(playBody), true)

const downloadBody = memberBody(csSession, 'public async Task<(Music_Info Song, bool Added, bool Downloaded)> AddCloudToLibraryAsync(')
check('宿主有「显式下载入库」方法', downloadBody.length > 0, true)
check('显式下载会插库（Insertable）', /Insertable/.test(downloadBody), true)
check('显式下载插完回读真实主键行（Id 是 IsIdentity）', /FirstAsync\(a => a\.LocalSongUrl == local\)/.test(downloadBody), true)
check('显式下载复用「仅缓存」下过的文件（查 _cacheOnlySongs，不重复下载）', /_cacheOnlySongs/.test(downloadBody), true)
check('显式下载对已在库的歌幂等（Added: false）', /Added: false/.test(downloadBody), true)

// 负数合成 Id = 「仅缓存」云歌曲；库内主键恒为正，两边不会撞号
check('「仅缓存」云歌曲用负数合成 Id 区分于库行', /IsCacheOnlyId\(int songId\) => songId < 0/.test(csSession), true)
check('缓存文件名键用 FNV-1a 稳定散列（不用按进程随机化的 string.GetHashCode）', /const uint offset = 2166136261/.test(csSession), true)
check('缓存文件名键不与库内主键撞号（6 亿段）', /600_000_000 \+ \(int\)\(hash % 100_000_000\)/.test(csSession), true)
check('身份键 = 歌名 + 歌手（与 FindPlayableByNameAsync 同口径）', /\$"\{songName\.Trim\(\)\}\\u0001\{artist\.Trim\(\)\}"/.test(csSession), true)
// 负数 Id 的当前歌可能不在待播队列里，SimpleLoop 会算出 _queue[-1]
check('切下一首对「当前歌不在队列里」有兜底', /if \(index < 0\)/.test(csSession), true)
// 仅缓存歌曲不在库里，lrc 回写会 UPDATE 到空行
check('歌词同伴文件回写只对库行做（负数 Id 跳过）', /if \(music\.Id > 0 &&/.test(csSession), true)

const cloudPlayCmd = memberBody(csMusic, 'public async Task<string> MusicCloudPlay(')
const cloudDownloadCmd = memberBody(csMusic, 'public async Task<string> MusicCloudDownload(')
check('MusicCloudPlay 走的是 PlayCloudCachedAsync', /PlayCloudCachedAsync/.test(cloudPlayCmd), true)
check('MusicCloudPlay 响应带 fetched（本次是否真下了缓存）', /fetched = outcome\.Fetched/.test(cloudPlayCmd), true)
check('MusicCloudPlay 响应带 inLibrary（已下载过 → 播的是库行）', /inLibrary = outcome\.InLibrary/.test(cloudPlayCmd), true)
check('MusicCloudDownload 走的是 AddCloudToLibraryAsync', /AddCloudToLibraryAsync/.test(cloudDownloadCmd), true)
check('MusicCloudDownload 失败码是 CloudDownloadFailed', /"CloudDownloadFailed"/.test(cloudDownloadCmd), true)
check('两个方法共用一份参数类型 MusicCloudSongOptions', /internal sealed class MusicCloudSongOptions/.test(csMusic), true)

// 前端：onCloudPlay 必须**不**并入本地库（并入就会出现宿主库里没有的条目）
const tsCloudPlay = memberBody(tsMusicView, 'async function onCloudPlay(')
const tsCloudDownload = memberBody(tsMusicView, 'async function onCloudDownload(')
check('前端有 onCloudPlay', tsCloudPlay.length > 0, true)
check('前端云播放不把结果并入本地库', /upsertLibrarySong\(/.test(tsCloudPlay), false)
check('前端云下载把结果并入本地库', /upsertLibrarySong\(/.test(tsCloudDownload), true)
check('前端云下载读的是 cloudDownload（不是云播放）', /hostApi\.music\.cloudDownload\(/.test(tsCloudDownload), true)
check('前端云操作列走 RowActionMenu 三项（>2 动作的项目规范）', /cloudRowActions\(row, \$index\)/.test(tsMusicView), true)
check('前端按「歌名 + 歌手」判断某行是否已下载', /function cloudInLibrary\(row: MusicCloudSongPayload\)/.test(tsMusicView), true)

/* ---- 云音乐「播放全部」：整页入队、只缓存不入库、没搜到不给点（用户 2026-10-12 要求）---- */
const playAllBody = memberBody(csSession, 'public async Task<CloudPlayAllOutcome> PlayCloudAllAsync(')
check('宿主有「播放全部」方法', playAllBody.length > 0, true)
check('播放全部**重建**队列（不是追加，免得连点两次把同一页塞两遍）', /_queue\.Clear\(\)/.test(playAllBody), true)
check('播放全部只缓存不入库（体内没有 Insertable）', /Insertable/.test(playAllBody), false)
check('播放全部复用「仅缓存」台账（未入库的歌下到 cache/songs）', /EnsureCacheOnlySongAsync/.test(playAllBody), true)
check('播放全部先找库内已有的行（已在本地 → 零网络）', /FindPlayableByNameAsync/.test(playAllBody), true)
check('播放全部单条失败不打断整批', /failed\+\+/.test(playAllBody), true)
check('播放全部从第一首开始播', /NextSongPlayAsync\(0, isLast: false\)/.test(playAllBody), true)

const cloudPlayAllCmd = memberBody(csMusic, 'public async Task<string> MusicCloudPlayAll(')
check('MusicCloudPlayAll 走的是 PlayCloudAllAsync', /PlayCloudAllAsync/.test(cloudPlayAllCmd), true)
check('MusicCloudPlayAll 空列表回 InvalidParams', /"InvalidParams"/.test(cloudPlayAllCmd), true)

const tsCloudPlayAll = memberBody(tsMusicView, 'async function onCloudPlayAll(')
check('前端有 onCloudPlayAll', tsCloudPlayAll.length > 0, true)
check('播放全部只取当前页里可播的那些', /cloudSongs\.value\.filter\(\(a\) => a\.playable\)/.test(tsCloudPlayAll), true)
check('播放全部调的是 cloudPlayAll（整批一次桥接调用，不在前端循环）', /hostApi\.music\.cloudPlayAll\(/.test(tsCloudPlayAll), true)
check('播放全部如实报出跳过的条数（无直链 / 下载失败不静默）', /result\.skipped/.test(tsCloudPlayAll) && /result\.failed/.test(tsCloudPlayAll), true)

// 🔴 可用性：用户明确说的"只有用户搜索到歌曲列表才可以点击"
const disabledDecl = tsMusicView.slice(tsMusicView.indexOf('const cloudAllDisabled'), tsMusicView.indexOf('const cloudAllDisabled') + 400)
check('「播放全部」没搜到列表时禁用', /cloudSearchedKeyword\.value\.length === 0/.test(disabledDecl), true)
check('「播放全部」一页全无直链时也禁用（点了必然空转）', /cloudPlayableCount\.value === 0/.test(disabledDecl), true)
check('按钮真的绑定了这个禁用条件', /:disabled="cloudAllDisabled"/.test(tsMusicView), true)
check('整页下载期间有独立忙碌态（行内动作让路）', /cloudAllBusy/.test(tsMusicView), true)
check('行内动作守卫走同一个 cloudBusy（DRY）', /if \(cloudBusy\.value\) return/.test(tsMusicView), true)

/* ---- 底部控制条里那行重复的「正在播放」已移除（顶部 .now-playing 已有同一份信息）---- */
const controlBar = tsMusicView.slice(
  tsMusicView.indexOf('<el-card shadow="never" class="control-bar">'),
  tsMusicView.indexOf('<!-- 待播列表抽屉 -->'),
)
check('底部控制条已找到', controlBar.length > 0, true)
check('底部控制条里不再有 now-playing-row', /now-playing-row/.test(controlBar), false)
check(
  '顶部仍有 now-playing-row（同一信息只留一处）',
  /class="now-playing-row"/.test(tsMusicView.slice(0, tsMusicView.indexOf('<div class="main-area">'))),
  true,
)
check('底部那行的死样式（np-title / np-lyric）已一并删掉', /np-title|np-lyric/.test(tsMusicView), false)

/* ---- 切页不丢状态：云搜索面板与左侧选中项放进 Pinia store（用户 2026-10-12 反馈） ----
   🔴 症状："搜索了云音乐，再切到其它页面又切回播放器后被初始化了"。
   根因：`MusicView` 没挂 `keep-alive`（**也不能挂** —— 宿主靠 `pageUnmounted` 决定
   离开页面时是否弹小窗口），组件一 unmount 局部 `ref` 就清空。
   修法：把"用户看得见的数据"提到模块级 store；**忙碌态必须留在组件里**
   （存进 store 会让下次进入时整列按钮被残留的 busyIndex 锁死）。 */

const storePath = join(root, 'Yuandl.Web/src/stores/music.ts')
check('存在音乐页 store（跨路由存活的视图状态）', existsSync(storePath), true)

const tsMusicStore = existsSync(storePath) ? readFileSync(storePath, 'utf8') : ''
check('store 用 setup 风格定义', /defineStore\('music', \(\) => \{/.test(tsMusicStore), true)
for (const key of [
  'activeMenu',
  'cloudConfigured',
  'cloudBaseUrl',
  'cloudKeyword',
  'cloudSongs',
  'cloudSearchedKeyword',
  'cloudSearchError',
  'cloudPage',
  'cloudTotalPages',
]) {
  check(`store 暴露 ${key}`, new RegExp(`const ${key} = ref[<(]`).test(tsMusicStore), true)
}
for (const busy of ['cloudLoading', 'cloudBusyIndex', 'cloudBusyAction', 'cloudAllBusy']) {
  check(
    `🔴 忙碌态 ${busy} 不进 store（否则下次进入界面被锁死）`,
    new RegExp(`const ${busy} = ref\\(`).test(tsMusicStore),
    false,
  )
}

check('MusicView 引入 music store', /import \{ useMusicStore \} from '@\/stores\/music'/.test(tsMusicView), true)
check('MusicView 用 storeToRefs 解构（模板里的名字保持不变，改动面最小）', /storeToRefs\(musicStore\)/.test(tsMusicView), true)

for (const key of ['activeMenu', 'cloudSongs', 'cloudKeyword', 'cloudSearchedKeyword', 'cloudPage', 'cloudTotalPages']) {
  check(`MusicView 不再本地声明 ${key}`, new RegExp(`const ${key} = ref\\(`).test(tsMusicView), false)
}
for (const busy of ['cloudLoading', 'cloudBusyIndex', 'cloudAllBusy']) {
  check(`MusicView 仍把 ${busy} 留在组件里`, new RegExp(`const ${busy} = ref\\(`).test(tsMusicView), true)
}
check(
  '兜底：离开页面仍会通知宿主（= 没改成 keep-alive，小窗口逻辑不受影响）',
  /onUnmounted\(async \(\) => \{[\s\S]{0,400}pageUnmounted\(\)/.test(tsMusicView),
  true,
)

/* ---- 左侧菜单：收窄 + 向左对齐（用户 2026-10-12 晚："没有向左对齐"，推翻白天那条"居中"）---- */
const menuCardBlock = tsMusicView.slice(tsMusicView.indexOf('.menu-card {'), tsMusicView.indexOf('.list-card {'))
check('左侧菜单卡片已找到', menuCardBlock.length > 0, true)
check('菜单宽度收到 140px（原 180px）', /width: 140px/.test(menuCardBlock), true)
check('不再用 180px', /width: 180px/.test(menuCardBlock), false)
check('菜单项向左对齐（不再 justify-content: center）', /justify-content: center/.test(menuCardBlock), false)
check('计数靠右（margin-left: auto），图标与文字贴左', /margin-left: auto/.test(menuCardBlock), true)
check('卡片内那条多余的菜单右竖线已去掉', /border-right: none/.test(menuCardBlock), true)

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

    /* ---- MusicState：ok + 字段形状（只读） ---- */
    const state = await callNative('MusicState')
    check('MusicState ok', state.ok, true)
    for (const field of [
      'active', 'playing', 'positionSeconds', 'totalSeconds', 'songId', 'songName',
      'author', 'volume', 'mode', 'queueCount', 'lyricLine', 'hasLyric', 'lyricVisible', 'miniVisible',
    ]) {
      check(`MusicState 快照含 ${field}`, Object.hasOwn(state.data ?? {}, field), true)
    }

    check('MusicState 模式名在合法集合内', tsModes.includes(state.data?.mode), true)

    /* ---- MusicLibrary / MusicQueue：ok + 数组（只读） ---- */
    const library = await callNative('MusicLibrary')
    check('MusicLibrary ok', library.ok, true)
    check('MusicLibrary 返回数组', Array.isArray(library.data?.songs), true)
    const queue = await callNative('MusicQueue')
    check('MusicQueue ok', queue.ok, true)
    check('MusicQueue 返回数组', Array.isArray(queue.data?.songs), true)

    /* ---- MusicTogglePlay：干净 no-op（会自清理，见下） ----
       🔴 远程 Music_Config 已有历史会话时（SongPlay 非空），TogglePlay 会恢复当前歌并开播
       （旧版行为：恢复引用，用户点播放才真正出声）。为兑现"只读"承诺，探完立刻停掉。 */
    if (!(state.data?.active === true)) {
      const toggle = await callNative('MusicTogglePlay')
      check('MusicTogglePlay ok', toggle.ok, true)
      if (toggle.ok && toggle.data?.playing) {
        const stop = await callNative('MusicPlayOrStop', String(toggle.data.songId))
        check('MusicTogglePlay 探后自清理（停止恢复的播放）', stop.ok, true)
      } else {
        check('MusicTogglePlay 空会话仍无当前歌', toggle.data?.active, false)
      }
    }

    /* ---- 页面渲染：跳路由后断言真实挂载 ----
       🔴 断言完**故意不离开本页**：`onUnmounted` 会调 `music.pageUnmounted()`
       （= 旧 MusicPage_Unloaded + Destroy()），那会往远程库 `Music_Config` **写一行**
       （当前基线 0 行）。本脚本承诺"只读"，所以留在本页收尾。 */
    const ev = async (expression) => {
      const m = await send('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true })
      if (m.result?.exceptionDetails) {
        throw new Error(m.result.exceptionDetails.exception?.description || m.result.exceptionDetails.text)
      }
      return m.result?.result?.value
    }
    await ev("location.hash = '#/mediaing/music'")
    await new Promise((r) => setTimeout(r, 1500))
    const pageText = await ev('document.body.innerText')
    for (const anchor of ['全部歌曲', '我喜欢', '本地音乐', '下载列表', '云音乐', '播放全部']) {
      check(`音乐页面渲染含「${anchor}」`, String(pageText).includes(anchor), true)
    }

    ws.close()
  }
} else {
  console.log(`\n⚠️  端口 ${port} 上没有 CDP 端点 —— 跳过端到端（静态一致性已全部跑过）。`)
}

/* ====================================================================== */

console.log(`\n✅ 通过 ${passed} 项` + (failures.length === 0 ? '' : `，❌ 失败 ${failures.length} 项：\n\n${failures.join('\n---\n')}`))
process.exit(failures.length === 0 ? 0 : 1)
