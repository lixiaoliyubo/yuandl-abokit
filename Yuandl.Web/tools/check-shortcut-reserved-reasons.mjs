/**
 * 快捷键「系统保留组合」跨语言契约校验。
 * ---------------------------------------------------------------------------
 * 宿主（`Yuandl.DevTools/Models/HotkeyCode.cs`）负责判定一个组合是不是
 * Windows 的保留快捷键，并回传一个**稳定标识**（如 `taskManager`）；
 * 前端（`Yuandl.Web/src/locales/common.ts`）拿标识查 i18n 词条渲染。
 *
 * 🔴 两边必须严格对齐：
 *    宿主多一个标识 → 前端查不到词条 → 界面上糊出 key 路径；
 *    前端多一个词条 → 宿主永远不会回它 → 死词条。
 *
 * 这个脚本就是防这两种漂移的门禁（可复跑）。
 *
 * 用法：`node tools/check-shortcut-reserved-reasons.mjs`
 */
import { readFileSync } from 'node:fs'
import { dirname, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..')
const repoRoot = resolve(root, '..')

/** 读宿主的原因标识常量：`public const string ReasonXxx = "value";` */
function readHostReasonKeys() {
  const file = resolve(repoRoot, 'Yuandl.DevTools/Models/HotkeyCode.cs')
  const text = readFileSync(file, 'utf8')
  const keys = new Set()
  const re = /public\s+const\s+string\s+Reason\w+\s*=\s*"([^"]+)"/g
  let m
  while ((m = re.exec(text)) !== null) {
    keys.add(m[1])
  }
  return keys
}

/** 读前端 `shortcutReserved.reasons` 下的词条 key。 */
function readLocaleReasonKeys() {
  const file = resolve(root, 'src/locales/common.ts')
  const text = readFileSync(file, 'utf8')

  // 只截 `shortcutReserved` 块里的 `reasons` 子块，避免误抓别处的同形结构
  const blockStart = text.indexOf('shortcutReserved: {')
  if (blockStart < 0) {
    throw new Error('common.ts 里找不到 shortcutReserved 块')
  }
  const reasonsStart = text.indexOf('reasons: {', blockStart)
  if (reasonsStart < 0) {
    throw new Error('common.ts 里找不到 shortcutReserved.reasons 块')
  }

  // 用括号配平截出 reasons 的内容（避免正则跨行误伤）
  let depth = 0
  let end = -1
  for (let i = reasonsStart + 'reasons: '.length; i < text.length; i++) {
    const ch = text[i]
    if (ch === '{') depth++
    else if (ch === '}') {
      depth--
      if (depth === 0) {
        end = i
        break
      }
    }
  }
  if (end < 0) {
    throw new Error('common.ts 的 shortcutReserved.reasons 块没闭合')
  }

  const body = text.slice(reasonsStart + 'reasons: '.length + 1, end)
  const keys = new Set()
  const re = /^\s*([A-Za-z]\w*):/gm
  let m
  while ((m = re.exec(body)) !== null) {
    keys.add(m[1])
  }
  return keys
}

const hostKeys = readHostReasonKeys()
const localeKeys = readLocaleReasonKeys()

if (hostKeys.size === 0) {
  console.error('❌ 宿主没解析出任何 Reason* 常量 —— 脚本本身失效了')
  process.exit(1)
}
if (localeKeys.size === 0) {
  console.error('❌ 前端没解析出任何 reasons 词条 —— 脚本本身失效了')
  process.exit(1)
}

const missingInLocale = [...hostKeys].filter((k) => !localeKeys.has(k)).sort()
const missingInHost = [...localeKeys].filter((k) => !hostKeys.has(k)).sort()

let failed = false

if (missingInLocale.length > 0) {
  failed = true
  console.error(`❌ 宿主会回传、但前端没有词条（界面上会糊出 key 路径）：${missingInLocale.join(', ')}`)
}

if (missingInHost.length > 0) {
  failed = true
  console.error(`❌ 前端有词条、但宿主永远不会回它（死词条）：${missingInHost.join(', ')}`)
}

if (failed) {
  process.exit(1)
}

console.log(`✅ 快捷键系统保留原因标识对齐（宿主 ${hostKeys.size} 个 ↔ 词条 ${localeKeys.size} 个）`)
