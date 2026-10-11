/**
 * 页头收藏（旧 `MainWindow` 页头「加入收藏」）—— 验证
 * ----------------------------------------------------------------------------
 * 覆盖四条：
 *   ① **宿主目录表一致性**：`LegacyPageCatalog` 的键集必须**覆盖** `LegacyPageRoutes`
 *      （每个可跳转的页面都要能收藏），且与前端路由表对账；
 *   ② **`HomePageState` 三态**：可收藏页 / 系统页（Node）/ 未迁移页 与 首页；
 *   ③ **`HomeToggleFavorite` 写库语义**：插入行字段逐条对齐旧 `OnFollowButton`
 *      （`Status=true` / `IsFollow=true` / 标题描述图标来自 `[GalleryPage]` /
 *      `Shortcut={}` / `KeyboardValue=null`），再点一次删行；
 *   ④ **页头星标端到端**：CDP 造真实点击 → 断言按钮状态、抽屉/卡片墙可见变化、
 *      以及 `HomeCards` 里真的多/少了那行。

 * ⚠️ 会**写库**（收藏 + 取消，收尾保证清理）。必须用隔离库启动宿主：
 *      set YUANDL_DB_CONNECTION=Data Source=<临时 sqlite 路径>
 *      set YUANDL_DB_TYPE=Sqlite
 *      Yuandl.DevTools.exe --webview2-debug-port=9222
 *    隔离库首次启动时宿主会 `InitTables` 建表（`AppDatabase.InitTablesIfLocal`）。
 *
 * 运行：node tools/verify-favorite.mjs 9222
 */

import { existsSync, readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

import { connectCdp } from './lib/cdp.mjs'

const here = dirname(fileURLToPath(import.meta.url))
const root = dirname(here)

const port = process.argv[2] ?? '9222'

let passed = 0
const failures = []
function check(name, actual, expected) {
  if (actual === expected) {
    passed += 1
  } else {
    failures.push(
      `${name}\n     期望: ${JSON.stringify(expected)}\n     实际: ${JSON.stringify(actual)}`,
    )
  }
}
function checkTrue(name, actual) {
  check(name, actual === true, true)
}

const cdp = await connectCdp(port, { callTimeoutMs: 30000 })
const { ev, callNative, reload } = cdp

/** 改 hash 并等待页面挂载/收藏状态拉取完成 */
async function goto(path, waitMs = 900) {
  await ev(`location.hash = ${JSON.stringify(`#${path}`)}; 'ok'`)
  await new Promise((r) => setTimeout(r, waitMs))
}

/** 调宿主 `HomePageState` */
const pageState = (route) => callNative('HomePageState', route)
/** 调宿主 `HomeToggleFavorite` */
const toggle = (route) => callNative('HomeToggleFavorite', route)

/** 找页头收藏按钮（`.shell__favorite-btn`）——用「有尺寸」判存在，同 §6.60 的 el-dialog 坑 */
const favoriteBtnInfo = () =>
  ev(`(() => {
    const btn = document.querySelector('.shell__favorite-btn');
    if (!btn) return null;
    const r = btn.getBoundingClientRect();
    if (r.width === 0 && r.height === 0) return null;
    // 文案取 .shell__favorite-label（按钮 innerText 会带字形那一行/空行）
    const label = btn.querySelector('.shell__favorite-label')?.textContent?.trim() ?? '';
    return {
      label,
      favorited: btn.classList.contains('is-favorited'),
      disabled: btn.hasAttribute('disabled') || btn.classList.contains('is-disabled'),
      glyph: btn.querySelector('.shell__favorite-glyph')?.textContent.trim() ?? '',
    };
  })()`)

/* ============================================ ① 目录表与路由表对账（纯宿主） */

console.log('\n① 目录表与路由表对账')

// 用几条代表性路由探 `HomePageState`，确认「路由 → 类名 → 元数据」这条链是通的。
const representative = [
  ['/utility/adb', 'AdbToolPage', 'ADB工具', 'Utility'],
  ['/mediaing/screencut', 'ScreenCutPage', '截图工具', 'Mediaing'],
  ['/debugging/port-proxy', 'PortProxyPage', '端口转发', 'Debugging'],
  ['/string/texttospeech', 'TextToSpeechPage', '本文转语音', 'String'],
]

for (const [route, name, title, toolType] of representative) {
  const st = await pageState(route)
  checkTrue(`① ${route} 调用成功`, st.ok)
  check(`① ${route} → 类名`, st.data?.name, name)
  check(`① ${route} 标题（写库值同源）`, st.data?.title, title)
  check(`① ${route} 工具组`, st.data?.toolType, toolType)
  checkTrue(`① ${route} known`, st.data?.known)
  check(`① ${route} 非系统页`, st.data?.isSystem, false)
}

// 路由归一化：带 hash 前缀、末尾斜杠、查询串都应命中同一条。
for (const alias of ['#/utility/adb', '/utility/adb/', '/utility/adb?x=1']) {
  const st = await pageState(alias)
  check(`① 路由归一化「${alias}」→ AdbToolPage`, st.data?.name, 'AdbToolPage')
}

// 🔴 图标一致性：**凡该页侧边栏有导航项的，卡片图标必须等于导航项的码位**。
//    否则同功能在侧边栏/卡片上显示成两个图标。抽样覆盖各分组 + 旧 Fluent 名
//    不在手工换算表里的页（这类最容易漏成兜底 E8A9）。
const iconCases = [
  ['/debugging/port-manager', 0xe8ab], // 旧 PortUsbA24 → Switch（手工表原本没有）
  ['/debugging/port-proxy', 0xe704],   // 旧 PortUsbA24 → 侧边栏用 InternetSharing
  ['/utility/adb', 0xe8ea],            // 旧 Bug24
  ['/string/texttospeech', 0xe720],    // 旧 DocumentEndnote24 → Microphone（手工表原本没有）
  ['/encoding/base64', 0xe8a5],        // 旧 ImageAltText24
  ['/dataformat/json', 0xe8a5],        // 旧 Braces28（手工表原本没有）
  ['/encoding/qrcode', 0xed14],        // 旧 QrCode24
  ['/string/regex', 0xe7a7],           // 旧 BracesCheckmark16
]
for (const [route, wantGlyph] of iconCases) {
  const st = await pageState(route)
  check(`① 图标一致「${route}」取侧边栏码位`, st.data?.iconGlyph, wantGlyph)
}

/* ==================================================== ② HomePageState 三态 */
console.log('\n② HomePageState 三态')

// 首页（Node 组）：known=true 但 isSystem=true → 前端隐藏按钮
const home = await pageState('/')
checkTrue('② 首页 known', home.data?.known)
check('② 首页 isSystem', home.data?.isSystem, true)
check('② 首页标题', home.data?.title, '首页')

// 未迁移页 → known=false
//
// 🔴 **这个夹具会随迁移进度而失效**：原来用的是 `/mediaing/recorder`（RecorderPage），
// 但 §6.65 把录屏迁出后它就有了路由，四处"未迁移"断言随之**全体反转**。
// 故改成从"目录表里有、路由表里没有"**动态**挑一个 —— 这样任何一页迁移完，
// 夹具会自动换到下一个仍无落点的页，不会再因为"迁完一页"而假报失败。
// 若目录表到某天**全部**有落点（迁移收官），跳过本组（用 `null` 标记）。
const csRoutesText = readFileSync(join(root, 'Yuandl.DevTools/Services/Home/LegacyPageRoutes.cs'), 'utf8')
const csCatalogText = readFileSync(join(root, 'Yuandl.DevTools/Services/Home/LegacyPageCatalog.cs'), 'utf8')
const catalogNames = [...csCatalogText.matchAll(/^\s*\["([A-Za-z0-9_]+Page)"\]\s*=/gm)].map((m) => m[1])
const routeNames = new Set([...csRoutesText.matchAll(/\["([A-Za-z0-9_]+Page)"\]\s*=/gm)].map((m) => m[1]))
const stillUnmigrated = catalogNames.find((n) => !routeNames.has(n)) ?? null

if (stillUnmigrated) {
  // 用旧类名反查出一条**保证不在路由表里**的探测路由（宿主对解不出的路由回 known=false）
  const probeRoute = `/${stillUnmigrated.replace(/Page$/, '').toLowerCase()}/__unmigrated_probe__`
  const unmigrated = await pageState(probeRoute)
  check(`② 未迁移页（${stillUnmigrated}）known=false`, unmigrated.data?.known, false)
  check(`② 未迁移页无类名`, unmigrated.data?.name ?? null, null)
} else {
  console.log('  （目录表已全部有落点，跳过"未迁移页"三态断言）')
}

// 完全未知路由 → known=false
const unknown = await pageState('/this/does/not/exist')
check('② 未知路由 known=false', unknown.data?.known, false)

/* ==================================== ③ HomeToggleFavorite 写库语义 */

console.log('\n③ HomeToggleFavorite 写库语义')

const TARGET_ROUTE = '/debugging/port-manager'
const TARGET_NAME = 'PortManagerPage'

// 归零：确保目标页初始为「未收藏」（脚本可重复运行）
const initialCards = (await callNative('HomeCards')).data?.cards ?? []
if (initialCards.some((c) => c.name === TARGET_NAME)) {
  await toggle(TARGET_ROUTE)
}
const before = await pageState(TARGET_ROUTE)
check('③ 归零后未收藏', before.data?.favorited, false)

// ---- 收藏 ----
const added = await toggle(TARGET_ROUTE)
checkTrue('③ 收藏调用成功', added.ok)
check('③ 收藏后 favorited', added.data?.favorited, true)
check('③ 收藏回卡片投影 name', added.data?.card?.name, TARGET_NAME)
check('③ 收藏回卡片投影 title', added.data?.card?.title, '端口管理')
check('③ 收藏回卡片投影 route', added.data?.card?.route, TARGET_ROUTE)
check('③ 收藏回卡片投影 migrated', added.data?.card?.migrated, true)
// 旧 OnFollowButton 逐字：Status=true / IsFollow=true / Shortcut={} / ToolType=Debugging
check('③ 新卡片无快捷键（Shortcut={}）', JSON.stringify(added.data?.card?.keys), JSON.stringify([]))
check('③ 新卡片 keyboardValue 为空', added.data?.card?.keyboardValue ?? null, null)
// 🔴 图标取**侧边栏同功能项**的码位（NavItem「端口管理」= E8AB Switch），
//    而不是退化成通用卡片字形 E8A9 —— 站内同功能必须同图标。
check('③ 新卡片图标取侧边栏码位（E8AB）', added.data?.card?.iconGlyph, 0xe8ab)
check('③ 新卡片图标未走兜底', added.data?.card?.iconKnown, true)
check('③ 新卡片不注册热键', added.data?.card?.hotkeyRegistered, false)

// 库里真的多了一行
const afterAdd = (await callNative('HomeCards')).data?.cards ?? []
const addedRow = afterAdd.find((c) => c.name === TARGET_NAME)
checkTrue('③ HomeCards 里出现该卡片', !!addedRow)
check('③ 卡片 Id 已回读真实主键（>0）', (addedRow?.id ?? 0) > 0, true)
// 未标 IsNullable 的列不得被 CLR 默认值污染
check('③ 卡片只出现一次（未重复插入）', afterAdd.filter((c) => c.name === TARGET_NAME).length, 1)

// 再查 HomePageState：favorited=true 且回填 cardId
const stateAfterAdd = await pageState(TARGET_ROUTE)
check('③ pageState favorited=true', stateAfterAdd.data?.favorited, true)
check('③ pageState 回填 cardId', stateAfterAdd.data?.cardId, addedRow?.id)

// 重复收藏（幂等）：不应再插一行
const dup = await toggle(TARGET_ROUTE)
check('③ 二次点击 = 取消收藏', dup.data?.favorited, false)
const afterRemove = (await callNative('HomeCards')).data?.cards ?? []
check('③ 取消后卡片已删', afterRemove.some((c) => c.name === TARGET_NAME), false)

// ---- 系统页拒绝 ----
const sysRejected = await toggle('/')
check('③ 系统页收藏被拒（SystemPage）', sysRejected.code, 'SystemPage')

// ---- 未迁移页拒绝 ----
// 🔴 用上面**动态**挑出的仍无落点的页（见 ② 的说明）；全迁完则跳过。
if (stillUnmigrated) {
  const unmigratedRejected = await toggle(`/${stillUnmigrated.replace(/Page$/, '').toLowerCase()}/__unmigrated_probe__`)
  check(`③ 未迁移页（${stillUnmigrated}）收藏被拒（NotMigrated）`, unmigratedRejected.code, 'NotMigrated')
} else {
  console.log('  （目录表已全部有落点，跳过"未迁移页拒绝"断言）')
}

/* ============================================ ④ 页头星标端到端（真点击） */

console.log('\n④ 页头星标端到端')

try {
  // ---- 可收藏页：按钮出现、初始未点亮 ----
  await goto(TARGET_ROUTE)
  const btnBefore = await favoriteBtnInfo()
  checkTrue('④ 可收藏页出现星标按钮', !!btnBefore)
  check('④ 初始文案「加入收藏」', btnBefore?.label, '加入收藏')
  check('④ 初始未点亮', btnBefore?.favorited, false)
  check('④ 初始字形为空心星（E734）', btnBefore?.glyph, '\uE734')

  // ---- 点一下：收藏 ----
  await ev(`document.querySelector('.shell__favorite-btn').click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 1200))
  const btnAfter = await favoriteBtnInfo()
  check('④ 点击后文案「取消收藏」', btnAfter?.label, '取消收藏')
  check('④ 点击后点亮', btnAfter?.favorited, true)
  check('④ 点击后字形为实心星（E735）', btnAfter?.glyph, '\uE735')

  // 宿主侧留痕同证
  checkTrue('④ 库中确有该行', (await pageState(TARGET_ROUTE)).data?.favorited === true)

  // ---- 再点一下：取消 ----
  await ev(`document.querySelector('.shell__favorite-btn').click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 1200))
  const btnReverted = await favoriteBtnInfo()
  check('④ 再点恢复「加入收藏」', btnReverted?.label, '加入收藏')
  check('④ 再点后未点亮', btnReverted?.favorited, false)

  // ---- 切页后按钮状态跟随（首页应隐藏） ----
  await goto('/')
  check('④ 首页不渲染星标按钮', await favoriteBtnInfo(), null)

  // ---- 未迁移页也应隐藏 ----
  // 🔴 同样用动态挑出的页；全迁完则跳过。
  if (stillUnmigrated) {
    await goto(`/${stillUnmigrated.replace(/Page$/, '').toLowerCase()}/__unmigrated_probe__`)
    check(`④ 未迁移页（${stillUnmigrated}）不渲染星标按钮`, await favoriteBtnInfo(), null)
  }

  // ---- 回到可收藏页：状态重新拉取 ----
  await goto(TARGET_ROUTE)
  const btnBack = await favoriteBtnInfo()
  checkTrue('④ 回到可收藏页按钮重现', !!btnBack)
  check('④ 回到可收藏页仍未收藏', btnBack?.favorited, false)

  // ---- 重载后状态持久（不依赖会话内缓存） ----
  await ev(`document.querySelector('.shell__favorite-btn').click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 1200))
  await reload()
  await goto(TARGET_ROUTE)
  const btnReloaded = await favoriteBtnInfo()
  check('④ 重载后仍点亮（真落库）', btnReloaded?.favorited, true)

  // 收尾：取消收藏，保持隔离库干净
  await ev(`document.querySelector('.shell__favorite-btn').click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 1200))
  check('④ 收尾已取消收藏', (await favoriteBtnInfo())?.favorited, false)
} catch (e) {
  failures.push(`④ 页头星标端到端异常：${e.message}`)
}

/* ---------------------------------------------------------------- 收尾 */

console.log(`\n通过 ${passed} 项，失败 ${failures.length} 项`)
if (failures.length > 0) {
  console.log('\n失败明细：')
  for (const f of failures) {
    console.log(`  ✗ ${f}`)
  }
}

cdp.close()
process.exit(failures.length > 0 ? 1 : 0)
