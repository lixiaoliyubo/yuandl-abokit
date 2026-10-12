/**
 * 探针：设置页「保存」不得回退刚折叠的卡片状态
 * ----------------------------------------------------------------------------
 *   node tools/_probe-settings-collapse-save.mjs [CDP端口] [隔离配置文件路径]
 *
 * 背景：折叠状态落 `App:SettingsCollapsed` 后，`save()` 里的 `mergedApp` 是
 * **进页面时那份快照** + 三个布尔开关。合并是按键粒度 —— 快照里带着旧的
 * `SettingsCollapsed`，照搬写回就会把用户刚折的卡又弹回去。
 * 本探针就是这个回归的因子隔离：读页面快照 → 折一张卡 → 立刻点保存 → 直读盘核对。
 *
 * 若失败，说明 `save()` 的 mergedApp 又漏掉了 `SettingsCollapsed: { ...collapsed.value }`。
 */

import { readFileSync } from 'node:fs'
import { connectCdp } from './lib/cdp.mjs'

const port = process.argv[2] ?? '9222'
const configPath = process.argv[3] ?? 'C:/Users/Administrator/AppData/Local/Temp/yd-e2e-ah/appsettings.json'

const sleep = (ms) => new Promise((r) => setTimeout(r, ms))
const readCollapsed = () => JSON.parse(readFileSync(configPath, 'utf8'))?.App?.SettingsCollapsed ?? null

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

const cdp = await connectCdp(port)
const { ev, close } = cdp

/** 与 SettingsView 的 COLLAPSE_DEFAULT 一致 */
const DEFAULTS = { app: false, features: true, tools: true, ai: false, cloud: false, database: true, about: true }

try {
  // 复位成出厂默认，再进页 —— 让页面快照 = 默认值
  await ev(`location.hash = '#/other'; 'ok'`)
  await sleep(400)
  await ev(
    `chrome.webview.hostObjects.native.SaveAppSettings(JSON.stringify({ App: { SettingsCollapsed: ${JSON.stringify(
      DEFAULTS,
    )} } }))`,
  )
  await ev(`location.hash = '#/settings'; 'ok'`)
  await sleep(2200)
  check('起跑线：配置里是出厂默认', readCollapsed(), DEFAULTS)

  // 折一张卡（页面里的 App 快照仍是旧的）
  const clickedHead = await ev(`(function(){
    var h = Array.prototype.slice.call(document.querySelectorAll('.settings .settings__head'))
      .find(function(x){ return (x.innerText||'').indexOf('AI 模型配置') >= 0 })
    if (!h) return false
    h.click()
    return true
  })()`)
  check('点到「AI 模型配置」标题栏', clickedHead, true)
  await sleep(700)
  check('折卡立刻落配置（ai → true）', readCollapsed()?.ai, true)

  // 紧接着点页面底部「保存」
  const clickedSave = await ev(`(function(){
    var b = Array.prototype.slice.call(document.querySelectorAll('.settings__footer button'))
      .find(function(x){ return (x.innerText||'').indexOf('保存') >= 0 })
    if (!b) return false
    b.click()
    return true
  })()`)
  check('点到「保存」按钮', clickedSave, true)
  await sleep(2500)

  const after = readCollapsed()
  check('🔴 保存后刚折的卡没被快照回退（ai 仍 true）', after?.ai, true)
  check('保存没顺带改别的卡（features 仍 true）', after?.features, true)
  check('保存没顺带改别的卡（app 仍 false）', after?.app, false)
} catch (error) {
  failures.push(`探针异常：${error.message}`)
} finally {
  close()
}

console.log(
  `\n✅ 通过 ${passed} 项` +
    (failures.length === 0 ? '' : `，❌ 失败 ${failures.length} 项：\n\n${failures.join('\n---\n')}`),
)
process.exit(failures.length === 0 ? 0 : 1)
