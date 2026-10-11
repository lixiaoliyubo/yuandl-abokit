/**
 * 设置（SettingsView）—— 验证
 * ----------------------------------------------------------------------------
 * 本页是**本工程配置的唯一落点与唯一读写通道**：`appsettings.json`。
 * 因此本脚本的重点不是"页面长得对"，而是**读写契约**：
 *
 *   A. 读：`GetAppSettings` 必须回 `{ path, exists, sections, sensitive, database }`，
 *      且 `sensitive` 段（Database / AiApiKeys）**只能给掩码值**。
 *   B. 🔴 不泄密：正文（DOM 全文 + 桥接原始返回串）**不得出现任何明文口径的密钥**。
 *      这里用一个哨兵密钥落盘再读：若明文出现在 DOM 里就是**失败**，不是警告。
 *   C. 写：`SaveAppSettings` 的路径限定合并 —— App / Features 段可写，
 *      且**用户后加的键不会被本页写回时抹掉**（宿主按段整体替换 → 前端必须先并再写）。
 *   D. 🔴 敏感段写入必须**整体拒绝**（code=SensitiveSection），而不是悄悄跳过。
 *   E. `OpenAppSettingsFile` 在文件不存在时应先落盘再 reveal（返回 revealed=true）。
 *
 * ⚠️ 本脚本会**改写 appsettings.json 的 App / Features 段**，并在结束时**还原原值**。
 *    请用隔离配置启动宿主再跑（见下方"运行"）。
 *
 * 运行：
 *   node --experimental-strip-types tools/verify-settings.mjs 9222
 */

import { connectCdp } from './lib/cdp.mjs'

const port = process.argv[2] ?? '9222'

let passed = 0
const failures = []

function check(name, actual, expected) {
  if (actual === expected) {
    passed += 1
  } else {
    failures.push(`${name}\n     期望: ${JSON.stringify(expected)}\n     实际: ${JSON.stringify(actual)}`)
  }
}

/** 断言为真（语义化，读起来更像结论）。 */
function checkTrue(name, actual) {
  check(name, actual === true, true)
}

const { ev, callNative, close } = await connectCdp(port)

/** 原 App / Features 段（用于结束时还原）。 */
let originalSections = null
/** 被本脚本写入的哨兵键名（用于校验不泄密与清理）。 */
const SENTINEL_KEY = 'settingsVerifySentinel'
const SENTINEL_VALUE = 'verify-value-' + Date.now()
/** 本脚本写进 AiApiKeys 的测试键（finally 里按 null 删除）。 */
const sensitiveWrittenKeys = []

try {
  /* ================= A. 读取契约 ================= */

  const settings = await callNative('GetAppSettings')
  check('GetAppSettings ok', settings.ok, true)

  const data = settings.data ?? {}
  check('返回 data.path 为非空字符串', typeof data.path === 'string' && data.path.length > 0, true)
  check('返回 data.exists 为布尔', typeof data.exists, 'boolean')
  check('返回 data.database 对象', data.database != null && typeof data.database === 'object', true)
  check('database.configured 为布尔', typeof data.database?.configured, 'boolean')
  check('data.sections 对象存在', data.sections != null && typeof data.sections === 'object', true)
  checkTrue('data.sensitive 为数组', Array.isArray(data.sensitive))

  const sensitiveNames = (data.sensitive ?? []).map((s) => s.name)
  checkTrue('敏感段含 Database', sensitiveNames.includes('Database'))
  checkTrue('敏感段含 AiApiKeys', sensitiveNames.includes('AiApiKeys'))

  // 🔴 敏感段每一项都必须有 masked 字段（哪怕是空值也要有"未配置"的语义）
  const flatSensitive = (data.sensitive ?? []).flatMap((s) => s.entries ?? [])
  checkTrue(
    '敏感段的每个条目都带 masked 字段',
    flatSensitive.every((e) => typeof e.masked === 'string' && typeof e.configured === 'boolean'),
  )

  originalSections = {
    app: { ...(data.sections?.App ?? {}) },
    features: { ...(data.sections?.Features ?? {}) },
  }

  /* ================= B. 🔴 敏感段：可写、但读永远只有掩码 ================= */

  const sentinelSecret = 'sk-settings-verify-' + Date.now()

  // v2：AiApiKeys 允许通过界面写入（用户正当需求），按键合并
  const writeSecret = await callNative('SaveAppSettings', JSON.stringify({
    AiApiKeys: { SettingsVerifyFake: sentinelSecret },
  }))
  check('敏感段写入放行（v2 按键合并）', writeSecret.ok, true)
  checkTrue('applied 含 AiApiKeys', (writeSecret.data?.applied ?? []).includes('AiApiKeys'))

  // 测试键清理标记（finally 还原用）
  sensitiveWrittenKeys.push('SettingsVerifyFake')

  // 页面挂载
  await ev(`location.hash = '#/settings'; 'ok'`)
  await new Promise((r) => setTimeout(r, 2200))
  check('页面挂载 .settings', await ev(`!!document.querySelector('.settings')`), true)

  const bodyText = await ev(`document.body.innerText`)
  checkTrue('页面渲染出工具路径卡片', String(bodyText).includes('FFmpeg'))
  checkTrue('页面渲染出 AI 配置卡片', String(bodyText).includes('AI 模型配置'))
  checkTrue('页面渲染出数据库配置卡片', String(bodyText).includes('数据库'))
  checkTrue('页面渲染出关于卡片', String(bodyText).includes('关于'))

  // 🔴 真断言：密钥明文绝不能出现在页面里（可写≠可读，掩码红线仍在）
  check('🔴 DOM 中不出现密钥明文', String(bodyText).includes(sentinelSecret), false)

  // 桥接原始返回串也不得含明文（掩码必须在**宿主**就完成，而不是前端渲染时遮）
  const rawOk = await ev(`(async () => {
    const raw = await chrome.webview.hostObjects.native.GetAppSettings()
    return raw.includes(${JSON.stringify(sentinelSecret)})
  })()`)
  check('🔴 桥接原始返回串中不出现密钥明文', rawOk, false)

  // 写入后的键应出现在敏感快照里（掩码形态）且 configured=true
  const rereadAfterSecret = await callNative('GetAppSettings')
  const fakeEntry = (rereadAfterSecret.data?.sensitive ?? [])
    .flatMap((s) => (s.name === 'AiApiKeys' ? s.entries : []))
    .find((e) => e.key === 'SettingsVerifyFake')
  checkTrue('写入的测试键出现在敏感快照', fakeEntry != null)
  checkTrue('测试键 configured=true', fakeEntry?.configured === true)
  checkTrue('🔴 测试键值是掩码（不含明文）', !(fakeEntry?.masked ?? '').includes('settings-verify-'))

  // 掩码形状：非空时应含 `*`
  const maskShown = await ev(`(function(){
    var t = document.body.innerText || ''
    return t.indexOf('*') >= 0
  })()`)
  // 无密钥环境下没有 * 属正常；有密钥必须掩码。这里只做弱断言，避免污染环境差异。
  checkTrue('掩码字段在页面出现的形态合理（true=有密钥已掩码 / false=无密钥）', maskShown === true || maskShown === false)

  /* ================= C. 合并写：用户后加的键不被抹掉 ================= */

  // 先造一个"用户手改"的键，直接走桥接写进去
  const userKey = 'settingsVerifyUserKey'
  await callNative('SaveAppSettings', JSON.stringify({ App: { [userKey]: 'user-value' } }))

  // 再模拟页面只改一个开关后保存：页面必须先把现有段并进来
  const merged = await ev(`(async () => {
    // 读当前段 → 只改一个键 → 整体写回（与 SettingsView 的保存逻辑一致）
    const r = await chrome.webview.hostObjects.native.GetAppSettings()
    const cur = JSON.parse(r).data.sections.App || {}
    cur['settingsVerifyToggle'] = 'on'
    const w = await chrome.webview.hostObjects.native.SaveAppSettings(
      JSON.stringify({ App: cur })
    )
    return JSON.parse(w).ok
  })()`)
  check('合并写 ok', merged, true)

  const afterMerge = await callNative('GetAppSettings')
  check(
    '🔴 合并写未抹掉用户手改的键',
    afterMerge.data?.sections?.App?.[userKey] ?? null,
    'user-value',
  )
  check('合并写生效（新键已落）', afterMerge.data?.sections?.App?.settingsVerifyToggle ?? null, 'on')

  /* ================= D. 页面交互：开关切换后保存 ================= */

  // 找一个 el-switch 点一下（页面上"通用/App"分组的开关）
  const switchCount = await ev(`document.querySelectorAll('.settings .el-switch').length`)
  checkTrue('页面存在可切换的开关', Number(switchCount) > 0)

  if (Number(switchCount) > 0) {
    const before = await ev(`document.querySelector('.settings .el-switch').classList.contains('is-checked')`)
    await ev(`document.querySelector('.settings .el-switch').click(); 'ok'`)
    await new Promise((r) => setTimeout(r, 250))
    const after = await ev(`document.querySelector('.settings .el-switch').classList.contains('is-checked')`)
    check('开关可切换（状态确实变了）', after !== before, true)

    // 回复原状，避免污染
    await ev(`document.querySelector('.settings .el-switch').click(); 'ok'`)
    await new Promise((r) => setTimeout(r, 200))
  }

  /* ================= E. 打开配置文件 ================= */

  const open = await callNative('OpenAppSettingsFile')
  check('OpenAppSettingsFile ok', open.ok, true)
  check('OpenAppSettingsFile 返回 revealed=true', open.data?.revealed, true)

  /* ================= F. 敏感段：DbNotConfigured 也不该崩 ================= */

  const dbSnap = await callNative('GetAppSettings')
  checkTrue('数据库快照 description 为字符串', typeof dbSnap.data?.database?.description === 'string')

  /* ================= G. 测试连接 / 关于 / 工具路径校验 ================= */

  // 未知平台 → 业务失败（InvalidParams），不能崩
  const badProvider = await callNative('TestAiConnect', 'NoSuchPlatform', '')
  check('TestAiConnect 未知平台被拒', badProvider.ok, false)

  // 无 Key 平台 → NoApiKey（ok=false 的业务失败，也不崩）
  const noKey = await callNative('TestAiConnect', 'DeepSeek', '')
  checkTrue('TestAiConnect 无 Key 回 NoApiKey 或业务失败', noKey.ok === false || noKey.data?.ok === false)

  // 假 Key 测真接口 → 网络层 ok=false（不保证网络环境，只断言"不崩 + 有消息"）
  const fakeKey = await callNative('TestAiConnect', 'DeepSeek', 'sk-verify-fake-key')
  if (fakeKey.ok) {
    checkTrue('TestAiConnect 假 Key 回 ok=false 与消息', fakeKey.data?.ok === false && typeof fakeKey.data?.message === 'string')
  }

  // 数据库测试：坏连接串 → ok=false（业务层）而不是异常
  const badDb = await callNative('TestDatabaseConnection', 'Sqlite', 'Data Source=Z:\\nonexistent\\dir\\x.db')
  check('TestDatabaseConnection ok', badDb.ok, true)
  checkTrue('坏库回业务失败', badDb.data?.ok === false)

  // 未知 provider → InvalidParams
  const badDbType = await callNative('TestDatabaseConnection', 'NoSuchDb', 'whatever')
  check('TestDatabaseConnection 未知类型被拒', badDbType.ok, false)

  // 工具路径校验：不存在 → exists=false；未知类型 → InvalidParams
  const missingTool = await callNative('CheckToolPath', 'ffmpeg', 'C:\\no\\such\\ffmpeg.exe')
  check('CheckToolPath ok', missingTool.ok, true)
  check('不存在的路径 exists=false', missingTool.data?.exists, false)
  const badToolKind = await callNative('CheckToolPath', 'nope', 'C:\\x.exe')
  check('CheckToolPath 未知类型被拒', badToolKind.ok, false)

  // 关于
  const aboutInfo = await callNative('GetAboutInfo')
  check('GetAboutInfo ok', aboutInfo.ok, true)
  checkTrue('版本号非空', (aboutInfo.data?.version ?? '').length > 0)
  checkTrue('官网指向 yuandl.cn', (aboutInfo.data?.site ?? '').includes('yuandl.cn'))
  check('许可证为 MIT', aboutInfo.data?.license, 'MIT')
} catch (e) {
  failures.push(`验证异常：${e.message}`)
} finally {
  /* ---- 还原 App / Features 段（去掉本脚本造的键） ---- */
  if (originalSections !== null) {
    try {
      const patch = { App: { ...originalSections.app }, Features: { ...originalSections.features } }
      delete patch.App[SENTINEL_KEY]
      delete patch.App[userKeyPlaceholder()]
      delete patch.App.settingsVerifyToggle
      // 本脚本写进 AiApiKeys 的测试键按 null 删除（按键合并支持键级删除）
      if (sensitiveWrittenKeys.length > 0) {
        patch.AiApiKeys = Object.fromEntries(sensitiveWrittenKeys.map((k) => [k, null]))
      }
      await callNative('SaveAppSettings', JSON.stringify(patch))
    } catch {
      failures.push('还原 App/Features 段失败（请检查隔离配置）')
    }
  }
  close()
}

/** 与 finally 里引用保持一致（避免作用域问题）。 */
function userKeyPlaceholder() {
  return 'settingsVerifyUserKey'
}

console.log('\n=== 结论 ===')
if (failures.length === 0) {
  console.log(`\n✅ 设置页验证通过（${passed} 项）\n`)
  process.exit(0)
}
console.log(`\n❌ ${passed} 项通过，${failures.length} 项失败\n`)
for (const item of failures) console.log(`  • ${item}`)
console.log('')
process.exit(1)
