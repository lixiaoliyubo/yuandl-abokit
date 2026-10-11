/**
 * 概览页 · 导航卡片（旧 HomePage）—— 验证
 * ----------------------------------------------------------------------------
 * 覆盖三条链路：
 *   ① **数据投影**：远程表 `NavigationCard`（本地 SQLite 隔离副本，18 行 =
 *      16 行真实存量 + 2 行临时卡片）→ `native.HomeCards` 的字段形状；
 *   ② **快捷键换算**：`native.HomeDescribeShortcut` / `native.HomeSetShortcut`
 *      （有效性、Alt Gr、辅助功能键、重复校验、只更新三列、保存后重建热键）；
 *   ③ **全局热键端到端**：用 `tools/press-hotkey.py`（真正的 `SendInput`）按 **Ctrl + D**，
 *      断言页面**真的跳到了/`#/debugging/ping`** —— CDP 的 `Input.dispatchKeyEvent`
 *      只注入渲染进程，拿它验系统级热键是自证。
 *
 * ⚠️ 会**写库**（保存快捷键 + 清理）。必须用隔离库启动宿主：
 *      set YUANDL_DB_CONNECTION=Data Source=<临时 sqlite 路径>
 *      set YUANDL_DB_TYPE=Sqlite
 *      Yuandl.DevTools.exe --webview2-debug-port=9222
 *
 * 运行：node tools/verify-navcard.mjs 9222
 */

import { execFile } from 'node:child_process'
import { promisify } from 'node:util'
import { connectCdp } from './lib/cdp.mjs'

const run = promisify(execFile)

const port = process.argv[2] ?? '9222'
const PYTHON =
  process.env.YUANDL_PYTHON ?? 'C:/Users/Administrator/.workbuddy/binaries/python/versions/3.13.12/python.exe'

/** 临时卡片（由种子脚本写入，收尾时删除） */
const TEMP_A = 990001
const TEMP_B = 990002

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

/** 组合键 JSON（宿主 `HotkeyCode` 的读写形态，PascalCase） */
const json = (ctrl = false, alt = false, shift = false, win = false, code = 0) =>
  JSON.stringify({ Win: win, Ctrl: ctrl, Alt: alt, Shift: shift, Code: code, Key: '' })

const CTRL_D = json(true, false, false, false, 68)
const CTRL_W = json(true, false, false, false, 87)
const CTRL_Y = json(true, false, false, false, 89)
const CTRL_NUMPAD5 = json(true, false, false, false, 101)
const CTRL_ALT_D = json(true, true, false, false, 68)
const SHIFT_TAB = json(false, false, true, false, 9)
const WIN_D = json(false, false, false, true, 68)
const ONLY_D = json(false, false, false, false, 70)

const cdp = await connectCdp(port, { callTimeoutMs: 30000 })
const { ev, callNative, reload, send } = cdp

const readCards = async () => {
  const result = await callNative('HomeCards')
  return result
}

/** 改 `location.hash` 并等待页面挂载 */
async function goto(path, waitMs = 700) {
  await ev(`location.hash = ${JSON.stringify(`#${path}`)}; 'ok'`)
  await new Promise((r) => setTimeout(r, waitMs))
}

/* ============================================================ ① 数据投影 */

// 🔴 **先归零临时卡片的快捷键**，脚本才可重复运行：
// ③ 段的对话框测试会把 `临时卡片A` 存成 `Ctrl + Y`，直接重跑会让基线漂移
// （摘要变「注册 5」、后面的 NotFound 用例被 Ctrl + Y 抢占而回 HotkeyDuplicate）。
try {
  const reset = await callNative('HomeSetShortcut', String(TEMP_A), '{}')
  if (!reset.ok) {
    failures.push(`归零临时卡片失败：${reset.code} ${reset.message}`)
  }
} catch (e) {
  failures.push(`归零临时卡片异常：${e.message}`)
}

let baseline = null
try {
  baseline = await readCards()
  check('HomeCards 调用成功', baseline.ok, true)

  const cards = baseline.data?.cards ?? []
  check('卡片数（16 存量 + 2 临时）', cards.length, 18)

  const byName = (name) => cards.find((c) => c.name === name)
  const byId = (id) => cards.find((c) => c.id === id)

  // ---- ADB 卡：图标换算 + 快捷键 + 路由 + 热键已注册 ----
  const adb = byName('AdbToolPage')
  check('ADB 卡存在', !!adb, true)
  check('ADB 卡路由', adb?.route, '/utility/adb')
  check('ADB 卡 migrated', adb?.migrated, true)
  check('ADB 卡图标名', adb?.iconFluent, 'Bug24')
  check('ADB 卡图标码位（Bug24 → E8EA）', adb?.iconGlyph, 0xe8ea)
  check('ADB 卡图标命中映射', adb?.iconKnown, true)
  check('ADB 卡逐键列表', JSON.stringify(adb?.keys), JSON.stringify(['Ctrl', 'W']))
  check('ADB 卡快捷键文本', adb?.keysText, 'Ctrl + W')
  check('ADB 卡全局热键已注册', adb?.hotkeyRegistered, true)
  check('ADB 卡 Shortcut 原文保留', adb?.shortcutJson?.includes('"Code":87'), true)

  // ---- 未迁移卡（TranslatePage）：能渲染但不能跳、不注册热键 ----
  const translate = byName('TranslatePage')
  check('语言翻译卡存在', !!translate, true)
  check('未迁移卡 route 为 null', translate?.route ?? null, null)
  check('未迁移卡 migrated 为 false', translate?.migrated, false)
  check('未迁移卡不注册热键', translate?.hotkeyRegistered, false)
  check('未迁移卡图标码位（Translate24 → E774）', translate?.iconGlyph, 0xe774)

  // ---- 存量不一致要照留：第 4 行 Shortcut 有值（Code=87）而 KeyboardValue 为 NULL ----
  // 旧页把逐键预览绑在 **Shortcut** 上（`Shortcut, Converter=HotkeyCodeToListConverter`），
  // 所以卡片上**仍会画出 Ctrl / W 两片**，只是全局热键不注册（旧版按 KeyboardValue 匹配）。
  // 这不是 bug，是旧数据的固有形态 —— 照留，并靠 `hotkeyRegistered` 让前端能区分。
  const colorPicker = byName('ColorPickerPage')
  check('取色工具卡仍画出 Shortcut 的键（忠实旧页绑定）', JSON.stringify(colorPicker?.keys), JSON.stringify(['Ctrl', 'W']))
  check('取色工具卡 keyboardValue 为 null', colorPicker?.keyboardValue ?? null, null)
  check('取色工具卡全局热键未注册（KeyboardValue 为 NULL）', colorPicker?.hotkeyRegistered, false)
  check('取色工具卡 Shortcut 里的 Code 仍在', colorPicker?.shortcutJson?.includes('"Code":87'), true)

  // ---- Shortcut 为 `{}` 的卡片：逐键预览为空 ----
  const keytool = byName('AndroidKeytoolPage')
  check('Android 证书卡无快捷键', JSON.stringify(keytool?.keys), JSON.stringify([]))
  check('Android 证书卡快捷键文本为空', keytool?.keysText, '')

  // ---- 未知 Fluent 名 → 兜底字形 ----
  const tempB = byId(TEMP_B)
  check('未知图标走兜底字形（E8A9）', tempB?.iconGlyph, 0xe8a9)
  check('未知图标 iconKnown 为 false', tempB?.iconKnown, false)

  // ---- 热键重建摘要 ----
  check(
    '热键摘要（注册 4 / 未设 14 / 未迁移 0 / 无效 0 / 被占用 0）',
    baseline.data?.hotkeys,
    '卡片热键：注册 4，未设快捷键 14，页面未迁移 0，组合无效 0，被占用 0',
  )
  check('库目标描述可读', typeof baseline.data?.db === 'string' && baseline.data.db.length > 0, true)
} catch (e) {
  failures.push(`① 数据投影异常：${e.message}`)
}

/* ==================================================== ② 快捷键换算与保存 */

try {
  const describe = async (payload) => {
    const result = await callNative('HomeDescribeShortcut', payload)
    return result.data
  }

  // ---- 换算（键名只在宿主算一份） ----
  const numpad = await describe(CTRL_NUMPAD5)
  check('Ctrl + NumPad5 文本', numpad?.text, 'Ctrl + NumPad5')
  check('Ctrl + NumPad5 逐键', JSON.stringify(numpad?.keys), JSON.stringify(['Ctrl', 'NumPad5']))
  check('Ctrl + NumPad5 有效', numpad?.valid, true)
  check('Ctrl + NumPad5 可保存', numpad?.savable, true)

  const winD = await describe(WIN_D)
  check('Win 键在逐键列表里是 92', JSON.stringify(winD?.keys), JSON.stringify([92, 'D']))
  check('Win + D 文本', winD?.text, 'Win + D')

  const altGr = await describe(CTRL_ALT_D)
  check('Ctrl + Alt + D 提示 Alt Gr', altGr?.altGr, true)
  check('Ctrl + Alt + D 文本', altGr?.text, 'Ctrl + Alt + D')

  const onlyD = await describe(ONLY_D)
  check('单按 D：无效', onlyD?.valid, false)
  check('单按 D：不可保存', onlyD?.savable, false)
  check('单按 D：只一个非修饰键', onlyD?.singleNonModifier, true)

  const shiftTab = await describe(SHIFT_TAB)
  check('Shift + Tab：辅助功能键', shiftTab?.accessible, true)
  check('Shift + Tab：无效但不是「非法」', shiftTab?.valid, false)

  const ctrlAltOnly = await describe(json(true, true, false, false, 0))
  check('只有修饰键时 hasMainKey 为 false', ctrlAltOnly?.hasMainKey, false)
  check('只有修饰键时不给 Alt Gr 提示', ctrlAltOnly?.altGr, false)

  const empty = await describe('{}')
  check('空组合 isEmpty', empty?.isEmpty, true)
  check('空组合不可保存', empty?.savable, false)
  check('空组合逐键为空', empty?.keys?.length, 0)

  // ---- 重复校验 ----
  const dup = await callNative('HomeSetShortcut', String(TEMP_A), CTRL_D)
  check('与存量行重复 → ok:false', dup.ok, false)
  check('重复错误码', dup.code, 'HotkeyDuplicate')
  check('重复错误文案逐字对齐旧提示', dup.message, '快捷键设置重复')

  // ---- 非法组合 ----
  const invalid = await callNative('HomeSetShortcut', String(TEMP_A), ONLY_D)
  check('单键非法 → ok:false', invalid.ok, false)
  check('非法组合错误码', invalid.code, 'InvalidShortcut')

  // ---- 找不到卡片 ----
  const notFound = await callNative('HomeSetShortcut', '999999', CTRL_Y)
  check('不存在的卡片 → NotFound', notFound.code, 'NotFound')

  // ---- 正常保存 ----
  const saved = await callNative('HomeSetShortcut', String(TEMP_A), CTRL_Y)
  check('保存成功', saved.ok, true)
  check('保存后返回的卡片快捷键文本', saved.data?.card?.keysText, 'Ctrl + Y')
  check('保存后热键已注册', saved.data?.card?.hotkeyRegistered, true)
  check(
    '保存后摘要：注册 5 / 未设 13',
    saved.data?.hotkeys,
    '卡片热键：注册 5，未设快捷键 13，页面未迁移 0，组合无效 0，被占用 0',
  )

  // 重拉一次证明**写进了库**（`HomeCards` 是重新查表，不是回显入参）
  const afterSave = await readCards()
  const tempACard = (afterSave.data?.cards ?? []).find((c) => c.id === TEMP_A)
  check('重拉后读到的快捷键文本', tempACard?.keysText, 'Ctrl + Y')
  check('重拉后 keyboardValue 已落库', tempACard?.keyboardValue, 'Ctrl + Y')

  // ---- 清空（宿主支持 `{}`，但对话框不暴露该入口 —— 与旧控件一致） ----
  const cleared = await callNative('HomeSetShortcut', String(TEMP_A), '{}')
  check('清空成功', cleared.ok, true)
  check('清空后快捷键文本为空', cleared.data?.card?.keysText, '')
  check('清空后热键已注销', cleared.data?.card?.hotkeyRegistered, false)
  check(
    '清空后摘要：注册 4 / 未设 14',
    cleared.data?.hotkeys,
    '卡片热键：注册 4，未设快捷键 14，页面未迁移 0，组合无效 0，被占用 0',
  )
} catch (e) {
  failures.push(`② 快捷键换算与保存异常：${e.message}`)
}

/* ======================================================= ③页面渲染与交互 */

try {
  await ev(`location.hash = '#/'; 'ok'`)
  await reload()

  check('概览页挂载 .home__wall', await ev(`!!document.querySelector('.home__wall')`), true)
  check('卡片槽位 18 个', await ev(`document.querySelectorAll('.card-slot').length`), 18)

  const titles = await ev(
    `[...document.querySelectorAll('.card__title')].map((e) => e.innerText.trim()).join('|')`,
  )
  for (const title of ['ADB工具', '取色工具', '系统工具', '语言翻译', '截图工具', '临时卡片A']) {
    check(`卡片渲染「${title}」`, titles.includes(title), true)
  }

  // 未迁移：语言翻译 / 环境部署 / 截图工具
  check(
    '未迁移卡片 3 张（语言翻译 / 环境部署 / 截图工具）',
    await ev(`document.querySelectorAll('.card--unmigrated').length`),
    3,
  )
  check(
    '卡片上有「未迁移」角标',
    await ev(`[...document.querySelectorAll('.card__badge')].map((e) => e.innerText.trim()).join('|')`),
    '未迁移|未迁移|未迁移',
  )

  // 逐键预览：ADB 卡应显示 Ctrl 与 W 两片
  check(
    'ADB 卡逐键预览显示 Ctrl / W',
    await ev(`(() => {
      const card = [...document.querySelectorAll('.card')].find((c) => c.innerText.includes('ADB工具'))
      return [...card.querySelectorAll('.keys__item')].map((e) => e.innerText.trim()).join('+')
    })()`),
    'Ctrl+W',
  )

  check(
    'Android 证书卡没有逐键预览（Shortcut 为 {}）',
    await ev(`(() => {
      const card = [...document.querySelectorAll('.card')].find((c) => c.innerText.includes('Android证书生成'))
      return card.querySelectorAll('.card__keys').length
    })()`),
    0,
  )

  // ---- 点卡片跳页 ----
  await ev(`(() => {
    const card = [...document.querySelectorAll('.card')].find((c) => c.innerText.includes('ADB工具'))
    card.click()
    return 'ok'
  })()`)
  await new Promise((r) => setTimeout(r, 500))
  check('点 ADB 卡跳到 /utility/adb', await ev(`location.hash`), '#/utility/adb')

  // ---- 未迁移卡：原地不动 + 给提示 ----
  await ev(`location.hash = '#/'; 'ok'`)
  await new Promise((r) => setTimeout(r, 500))
  await ev(`(() => {
    const card = [...document.querySelectorAll('.card')].find((c) => c.innerText.includes('语言翻译'))
    card.click()
    return 'ok'
  })()`)
  await new Promise((r) => setTimeout(r, 400))
  check('点未迁移卡不跳页', await ev(`location.hash`), '#/')
  check(
    '未迁移卡给出提示',
    await ev(`document.body.innerText.includes('尚未迁移到新工程')`),
    true,
  )

  /* ------------------------------------------------ 快捷键设置对话框 */

  const openDialog = async (title) => {
    await ev(`(() => {
      const card = [...document.querySelectorAll('.card')].find((c) => c.innerText.includes('${title}'))
      card.querySelector('.card__edit').click()
      return 'ok'
    })()`)
    await new Promise((r) => setTimeout(r, 500))
  }

  /** 用 CDP 造一次真实 keydown（`windowsVirtualKeyCode` 就是页面看到的 `keyCode`） */
  const keyDown = async (vk, modifiers = 0) => {
    await send('Input.dispatchKeyEvent', {
      type: 'rawKeyDown',
      modifiers, // 1=Alt 2=Ctrl 4=Meta 8=Shift
      windowsVirtualKeyCode: vk,
      nativeVirtualKeyCode: vk,
    })
    await new Promise((r) => setTimeout(r, 350))
  }

  const dialogText = () =>
    ev(`(() => {
      const d = document.querySelector('.hotkey-dialog')
      return d ? d.innerText.replace(/\\s+/g, ' ').trim() : ''
    })()`)

  const saveDisabled = () =>
    ev(`(() => {
      const btns = [...document.querySelectorAll('.el-dialog__footer button')]
      const save = btns.find((b) => b.innerText.trim() === '保存')
      return save ? save.disabled || save.classList.contains('is-disabled') : null
    })()`)

  /**
   * 对话框是否**真的可见**。
   *
   * 🔴 不能只查 `.hotkey-dialog` 是否存在：Element Plus 的 `el-overlay` 是 `v-show`，
   * 关闭后 DOM 仍在（只是被 `display:none` 挡住）—— 用「存在性」判开关会永远为真。
   * 这里用「有尺寸」判：祖先 `display:none` 时 `getBoundingClientRect()` 全为 0。
   * （也不能用 `offsetParent !== null`：overlay 是 `position: fixed`，fixed 元素的 offsetParent 恒为 null。）
   */
  const dialogOpen = () =>
    ev(`(() => {
      const d = document.querySelector('.hotkey-dialog')
      if (!d) return false
      const r = d.getBoundingClientRect()
      return r.width > 0 && r.height > 0
    })()`)

  await openDialog('临时卡片A')
  check('对话框已打开且可见', await dialogOpen(), true)
  check('对话框标题为「激活快捷键」', await ev(`document.querySelector('.el-dialog__title')?.innerText.trim()`), '激活快捷键')
  check('对话框有「按组合键可更改此快捷方式」', (await dialogText()).includes('按组合键可更改此快捷方式'), true)
  check('对话框有 Windows/Ctrl/Alt/Shift 说明', (await dialogText()).includes('开头的快捷键才有效'), true)
  check('初始态（库里的 {}）保存按钮不可用', await saveDisabled(), true)

  // 单按一个非修饰键 → 报「无效快捷键」且不可保存
  await keyDown(70, 0)
  check('单按 F：出现「无效快捷键」', (await dialogText()).includes('无效快捷键'), true)
  check('单按 F：保存不可用', await saveDisabled(), true)

  // Ctrl + D → 复用存量行的组合，保存时应被宿主判重复
  await keyDown(68, 2)
  check('Ctrl + D：逐键方块 2 片', await ev(`document.querySelectorAll('.hotkey-dialog__keys .keys__item').length`), 2)
  check('Ctrl + D：显示组合文本', (await dialogText()).includes('Ctrl + D'), true)
  check('Ctrl + D：不再报无效', (await dialogText()).includes('无效快捷键'), false)
  check('Ctrl + D：保存可用', await saveDisabled(), false)

  await ev(`[...document.querySelectorAll('.el-dialog__footer button')].find((b) => b.innerText.trim() === '保存').click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 900))
  check('重复组合保存被拒（提示文案逐字对齐旧版）', await ev(`document.body.innerText.includes('快捷键设置重复')`), true)
  check('被拒后对话框仍开着', await dialogOpen(), true)

  // Ctrl + Y → 正常保存
  await keyDown(89, 2)
  check('Ctrl + Y：保存可用', await saveDisabled(), false)
  await ev(`[...document.querySelectorAll('.el-dialog__footer button')].find((b) => b.innerText.trim() === '保存').click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 1200))
  check('保存成功提示', await ev(`document.body.innerText.includes('快捷键设置已保存')`), true)
  check('保存后对话框关闭', await dialogOpen(), false)
  check(
    '卡片上出现新快捷键 Ctrl + Y',
    await ev(`(() => {
      const card = [...document.querySelectorAll('.card')].find((c) => c.innerText.includes('临时卡片A'))
      return [...card.querySelectorAll('.keys__item')].map((e) => e.innerText.trim()).join('+')
    })()`),
    'Ctrl+Y',
  )

  // 重开：初始态取自库里的 Shortcut
  await openDialog('临时卡片A')
  check('重开后回填已保存的 Ctrl + Y', (await dialogText()).includes('Ctrl + Y'), true)

  // 「重置」回到已保存值，且没有新按键时保存禁用
  await keyDown(68, 2)
  check('改动后显示 Ctrl + D', (await dialogText()).includes('Ctrl + D'), true)
  await ev(`[...document.querySelectorAll('.el-dialog__footer button')].find((b) => b.innerText.trim() === '重置').click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 500))
  check('重置回到已保存的 Ctrl + Y', (await dialogText()).includes('Ctrl + Y'), true)
  check('重置后（无新按键）保存禁用', await saveDisabled(), true)

  await ev(`[...document.querySelectorAll('.el-dialog__footer button')].find((b) => b.innerText.trim() === '取消').click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 500))
  check('取消关闭对话框', await dialogOpen(), false)
} catch (e) {
  failures.push(`③ 页面渲染与交互异常：${e.message}`)
}

/* ==================================================== ④ 全局热键（真键盘） */

try {
  await goto('/', 900)

  const expectJump = async (combo, expectedHash, label) => {
    await ev(`location.hash = '#/'; 'ok'`)
    await new Promise((r) => setTimeout(r, 400))

    // 脚本按「仓库根目录」调用（`node tools/verify-navcard.mjs`），故相对路径即可
    const { stderr } = await run(PYTHON, ['tools/press-hotkey.py', combo], { cwd: process.cwd() })
    if (stderr) {
      failures.push(`④ 发送 ${combo} 时出错：${stderr.trim()}`)
    }

    await new Promise((r) => setTimeout(r, 1200))
    check(`${label}：${combo} 命中并跳到 ${expectedHash}`, await ev(`location.hash`), expectedHash)
  }

  // 存量行 5：PingPage → /debugging/ping
  await expectJump('Ctrl + D', '#/debugging/ping', '存量行 PingPage')
  // 存量行 2：AdbToolPage → /utility/adb
  await expectJump('Ctrl + W', '#/utility/adb', '存量行 AdbToolPage')
} catch (e) {
  failures.push(`④ 全局热键异常：${e.message}`)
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
