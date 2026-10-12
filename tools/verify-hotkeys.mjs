/**
 * 全局热键（导航卡片快捷键）—— 审计与对齐验证
 * ----------------------------------------------------------------------------
 * 对应「先实现页头收藏、全局热键，再实现屏幕录制」的第 ② 项。
 * 目的是把新实现（Win32 `RegisterHotKey`）与旧实现（`MainWindow` 上的低级键盘钩子
 * `keyboardMonitor.KeyboardPressed += Hook_KeyboardPressed`）**逐条对齐**，并证明
 * 新引入的「收藏增删 → 热键重建」这条链真的通。
 *
 * 覆盖四条：
 *   ① **注册口径**：只认 `KeyboardValue` 非空的启用行；未迁移页不注册；
 *      诊断摘要 `HomeCards.hotkeys` 的计数与库中数据一致；
 *   ② **收藏增删触发重建**：`HomeToggleFavorite` 收藏/取消后，注册表条目与
 *      `HomeCards` 里 `hotkeyRegistered` 状态同步变化（取消收藏必须释放组合键）；
 *   ③ **保存快捷键触发重建**：`HomeSetShortcut` 后旧组合注销、新组合可命中；
 *   ④ **真热键端到端**：`tools/press-hotkey.py`（真 `SendInput`）按组合键，
 *      断言页面真的 `router.push` 到目标路由 —— CDP 的 `Input.dispatchKeyEvent`
 *      只注入渲染进程，拿它验系统级热键是自证。
 *
 * ⚠️ 会**写库**（收藏 + 快捷键 + 清理）。必须用隔离库启动宿主：
 *      set YUANDL_DB_CONNECTION=Data Source=<临时 sqlite 路径>
 *      set YUANDL_DB_TYPE=Sqlite
 *      Yuandl.DevTools.exe --webview2-debug-port=9222
 *
 * 运行：node tools/verify-hotkeys.mjs 9222
 */

import { execFile } from 'node:child_process'
import { promisify } from 'node:util'
import { connectCdp } from './lib/cdp.mjs'

const run = promisify(execFile)

const port = process.argv[2] ?? '9222'
const PYTHON =
  process.env.YUANDL_PYTHON ?? 'C:/Users/Administrator/.workbuddy/binaries/python/versions/3.13.12/python.exe'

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

/** 组合键 JSON（宿主 `HotkeyCode` 的读写形态，PascalCase） */
const json = (ctrl = false, alt = false, shift = false, win = false, code = 0) =>
  JSON.stringify({ Win: win, Ctrl: ctrl, Alt: alt, Shift: shift, Code: code, Key: '' })

const CTRL_D = json(true, false, false, false, 68) // D
const CTRL_Y = json(true, false, false, false, 89) // Y

/**
 * 待选组合的字母序 —— **刻意避开 Ctrl+D / W / F**：真库 `NavigationCard` 的存量行
 * 已经占了这三组（PingPage / AdbToolPage / SerialPortPage），宿主按 KeyboardValue 判重，
 * 直接拿 Ctrl+D 去设会得到 `HotkeyDuplicate`。
 */
const COMBO_CANDIDATES = ['Y', 'U', 'I', 'P', 'J', 'K', 'L', 'O', 'T', 'G', 'H', 'B', 'M', 'R', 'E', 'Q', 'Z']

/**
 * 从**当前卡片数据**里挑一个没被占用的 Ctrl + 字母组合。
 *
 * 🔴 不要写死组合：写死就默认了"夹具里恰好没有别的卡片占着它" —— 2026-10-12 之前
 * 第 ③ 段写死 Ctrl + D，夹具换成真库快照（PingPage 有 Ctrl + D）后立刻变成假失败。
 */
function pickFreeCombo(cardsNow, avoid = []) {
  const taken = new Set(cardsNow.map((c) => (c.keyboardValue ?? '').trim()).filter(Boolean))
  for (const extra of avoid) taken.add(extra)
  for (const letter of COMBO_CANDIDATES) {
    const text = `Ctrl + ${letter}`
    if (!taken.has(text)) {
      return { json: json(true, false, false, false, letter.charCodeAt(0)), text }
    }
  }
  return null
}

const cdp = await connectCdp(port, { callTimeoutMs: 30000 })
const { ev, callNative, reload } = cdp

const cards = async () => {
  const r = await callNative('HomeCards')
  return { cards: r.data?.cards ?? [], summary: r.data?.hotkeys ?? '' }
}
const toggle = (route) => callNative('HomeToggleFavorite', route)
const setShortcut = (id, j) => callNative('HomeSetShortcut', String(id), j)
const pageState = (route) => callNative('HomePageState', route)

/** 从诊断摘要里抠出「注册 N」的 N（形如「卡片热键：注册 2，未设快捷键 5…」） */
function registeredCount(summary) {
  const m = /注册\s*(\d+)/.exec(summary ?? '')
  return m ? Number(m[1]) : -1
}

async function goto(path, waitMs = 900) {
  await ev(`location.hash = ${JSON.stringify(`#${path}`)}; 'ok'`)
  await new Promise((r) => setTimeout(r, waitMs))
}

async function pressHotkey(text) {
  await run(PYTHON, ['tools/press-hotkey.py', text], { cwd: process.cwd(), timeout: 15000 })
}

/* ============================================== ① 注册口径（只读） */

console.log('\n① 注册口径')

const snap0 = await cards()
checkTrue('① HomeCards 成功', Array.isArray(snap0.cards))
checkTrue('① 诊断摘要含「卡片热键」', snap0.summary.includes('卡片热键'))

// 只认 KeyboardValue 非空的行：非空行数必须 == 摘要里的「注册 + 被占用 + 组合无效」
// （前两项取决于 route/shortcut，这里只校验「未设快捷键」计数与库一致）
const withKv = snap0.cards.filter((c) => !!(c.keyboardValue ?? '').trim())
const withoutKv = snap0.cards.filter((c) => !(c.keyboardValue ?? '').trim())
const notSetMatch = /未设快捷键\s*(\d+)/.exec(snap0.summary)
check('① 未设快捷键计数 == 库里 KeyboardValue 为空的行数', Number(notSetMatch?.[1] ?? -1), withoutKv.length)

// 未迁移页绝不注册：所有 migrated=false 的行，hotkeyRegistered 必须为 false
for (const c of snap0.cards.filter((c) => c.migrated === false)) {
  check(`① 未迁移页「${c.title}」不注册热键`, c.hotkeyRegistered, false)
}

// migrated=true 且 hotkeyRegistered 的行，其 route 必须非空（可跳）
for (const c of snap0.cards.filter((c) => c.hotkeyRegistered === true)) {
  checkTrue(`① 已注册热键的「${c.title}」必须有路由`, !!c.route)
  checkTrue(`① 已注册热键的「${c.title}」migrated`, c.migrated === true)
}

/* ============================== ② 收藏增删 → 热键重建 */

console.log('\n② 收藏增删触发重建')

const TARGET_ROUTE = '/debugging/port-manager'
const TARGET_NAME = 'PortManagerPage'

// 归零：确保目标页初始未收藏
const pre = await cards()
if (pre.cards.some((c) => c.name === TARGET_NAME)) {
  await toggle(TARGET_ROUTE)
}

const baseCount = registeredCount((await cards()).summary)

// 收藏（新卡片无快捷键）→ 注册数不变；但该卡片应出现在列表且 hotkeyRegistered=false
const added = await toggle(TARGET_ROUTE)
checkTrue('② 收藏成功', added.ok)
const addedId = added.data?.card?.id
checkTrue('② 收藏回卡片 id>0', typeof addedId === 'number' && addedId > 0)
check('② 新卡片未注册热键', added.data?.card?.hotkeyRegistered, false)
check('② 收藏后注册数不变', registeredCount((await cards()).summary), baseCount)

// 给新卡片设快捷键 → 注册数 +1（组合从数据里挑，不写死）
const combo2 = pickFreeCombo((await cards()).cards)
checkTrue('② 找到一个未被占用的组合', !!combo2)
const set1 = await setShortcut(addedId, combo2.json)
checkTrue('② 保存快捷键成功', set1.ok)
check('② 保存后卡片 hotkeyRegistered=true', set1.data?.card?.hotkeyRegistered, true)
check('② 保存后注册数 +1', registeredCount((await cards()).summary), baseCount + 1)
check('② keyboardValue 已落库', set1.data?.card?.keyboardValue, combo2.text)

// 🔴 取消收藏 → 该卡片连同它的热键一起消失，注册数回落（组合键必须释放）
const removed = await toggle(TARGET_ROUTE)
check('② 取消收藏 favorited=false', removed.data?.favorited, false)
check('② 取消收藏后注册数回落', registeredCount((await cards()).summary), baseCount)
const afterRemove = await cards()
check('② 取消收藏后卡片已消失', afterRemove.cards.some((c) => c.name === TARGET_NAME), false)

/* ============================== ③ 保存快捷键触发重建（已迁移页） */

console.log('\n③ 保存快捷键触发重建')

// 隔离库可能是空的 —— 自己没有存量卡片，就先造一张（复用②的目标页）
let target = (await cards()).cards.find((c) => c.migrated === true && c.route)
if (!target) {
  await toggle(TARGET_ROUTE)
  target = (await cards()).cards.find((c) => c.migrated === true && c.route)
}
checkTrue('③ 找到（或造出）一张已迁移卡片', !!target)
if (target) {
  const originalJson = target.shortcutJson
  const hadKv = !!(target.keyboardValue ?? '').trim()
  const countBefore = registeredCount((await cards()).summary)

  // 设一个未被占用的组合
  const combo1 = pickFreeCombo((await cards()).cards)
  checkTrue('③ 找到一个未被别张卡片占用的组合', !!combo1)
  if (combo1) {
    const s = await setShortcut(target.id, combo1.json)
    checkTrue(`③ 设 ${combo1.text} 成功`, s.ok)
    check('③ 设后 hotkeyRegistered=true', s.data?.card?.hotkeyRegistered, true)
    checkTrue('③ 设后注册数未降', registeredCount((await cards()).summary) >= countBefore)

    // 换成另一个未被占用的组合
    const comboSwap = pickFreeCombo((await cards()).cards)
    checkTrue('③ 找到另一个未被占用的组合', !!comboSwap)
    const s2 = await setShortcut(target.id, comboSwap.json)
    checkTrue(`③ 换 ${comboSwap?.text} 成功`, s2.ok)
    check('③ 换后 keyboardValue 已更新', s2.data?.card?.keyboardValue, comboSwap?.text)
  }

  // 还原（保留原有的「有/无」状态）
  const restore = hadKv ? originalJson : json()
  const s3 = await setShortcut(target.id, restore)
  checkTrue('③ 还原成功', s3.ok)
  check('③ 还原后注册数回到初始', registeredCount((await cards()).summary), countBefore)

  // 若③是自己造的卡片，收尾删掉，保证④从干净状态起步
  if (target.name === TARGET_NAME && (await pageState(TARGET_ROUTE)).data?.favorited === true) {
    await toggle(TARGET_ROUTE)
  }
}

/* ============================== ④ 真热键端到端（SendInput） */

console.log('\n④ 真热键端到端')

try {
  // 造一张临时收藏 + 一个未被占用的快捷键，按下去应跳到它的路由
  await toggle(TARGET_ROUTE)
  const again = await cards()
  const row = again.cards.find((c) => c.name === TARGET_NAME)
  checkTrue('④ 临时卡片已在库', !!row)
  const combo4 = pickFreeCombo(again.cards)
  checkTrue('④ 找到一个未被占用的组合', !!combo4)
  const s = await setShortcut(row.id, combo4.json)
  checkTrue(`④ 设置 ${combo4?.text} 成功`, s.ok)

  // 先离开目标页，便于观察跳转
  await goto('/utility/adb')
  check('④ 跳转前在 adb 页', (await ev(`location.hash`)), '#/utility/adb')

  // 真键盘输入
  await pressHotkey(combo4.text)
  await new Promise((r) => setTimeout(r, 1500))

  const hashAfter = await ev(`location.hash`)
  check(`④ 按 ${combo4.text} 后跳到端口管理`, hashAfter, `#${TARGET_ROUTE}`)

  // 收尾：取消收藏，清掉临时热键
  await toggle(TARGET_ROUTE)
  check('④ 收尾取消收藏', (await pageState(TARGET_ROUTE)).data?.favorited, false)
} catch (e) {
  failures.push(`④ 热键端到端异常：${e.message}`)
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
