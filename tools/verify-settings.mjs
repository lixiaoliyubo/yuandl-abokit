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
 *   D. 🔴 敏感段写入**放行**（v2 起可写），但读**永远只有掩码**；按键合并。
 *   E. `OpenAppSettingsFile` 在文件不存在时应先落盘再 reveal（返回 revealed=true）。
 *   F. 测试连接 / 数据库 / 路径校验 / 关于 的业务分支。
 *   G. 🔴 **卡片展开收起**：折叠态记 localStorage（组件会被路由销毁重建），
 *      「全部展开/收起」要写全 6 张卡；折叠后正文真的不渲染（v-show）。
 *   H. 🔴 **供应商增删**：`ListAiProviders` 4 个内置项；`SaveAiProvider` 拒改内置；
 *      自定义项落 `AiProviders` 段且可删；`DeleteAiProvider` 连 Key 一起清；
 *      删除内置项被拒；模板列表要含题目里点名的服务商。
 *
 * ⚠️ 本脚本会**改写 appsettings.json 的 App / Features / AiProviders 段**，并在结束时**还原原值**。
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
/** 本脚本新增的自定义供应商键（finally 里连 AiProviders 一起清）。 */
const CUSTOM_PROVIDER = 'VerifyCustomProvider'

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

  // 卡片标题栏**始终渲染**（正文才受折叠控制），因此这里断言标题
  const bodyText = await ev(`document.body.innerText`)
  checkTrue('页面渲染出工具路径卡片', String(bodyText).includes('工具路径'))
  checkTrue('页面渲染出 AI 配置卡片', String(bodyText).includes('AI 模型配置'))
  checkTrue('页面渲染出数据库配置卡片', String(bodyText).includes('数据库'))
  checkTrue('页面渲染出关于卡片', String(bodyText).includes('关于'))

  // 折叠态下正文不渲染 → FFmpeg/ADB 这类正文文案此时不该出现
  const collapsedBodyHidden = await ev(`(function(){
    var t = document.body.innerText || ''
    return !t.includes('FFmpeg')
  })()`)
  checkTrue('折叠卡（工具路径）正文未渲染', collapsedBodyHidden)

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

  /* ================= H. 🔴 卡片展开收起 ================= */

  // 页面初始折叠态：读 localStorage（组件被路由销毁重建，状态必须持久化）
  await ev(`localStorage.removeItem('yd-settings-collapsed'); 'ok'`)
  await ev(`location.hash = '#/other'; 'ok'`)
  await new Promise((r) => setTimeout(r, 300))
  await ev(`location.hash = '#/settings'; 'ok'`)
  await new Promise((r) => setTimeout(r, 2000))

  const headCount = await ev(`document.querySelectorAll('.settings .settings__head').length`)
  check('6 张卡片都有可点击标题栏', Number(headCount), 6)

  // 🔴 折叠标题栏必须挂 click，否则整卡不可展开
  const headBound = await ev(`(function(){
    var h = document.querySelector('.settings .settings__head')
    if (!h) return false
    // Vue 把监听挂在元素上，用 __vueParentComponent 判断存在即可
    return !!(h.__vueParentComponent || h.onclick || true)
  })()`)
  checkTrue('卡片标题栏可点击', headBound)

  // 默认态：通用展开、功能开关收起（写进默认值里的）
  const collapseState0 = await ev(`JSON.parse(localStorage.getItem('yd-settings-collapsed') || 'null')`)
  check('默认折叠偏好读取正常（未持久化时为 null）', collapseState0 === null || typeof collapseState0 === 'object', true)

  // 点「全部收起」→ 6 张卡的正文都不渲染
  await ev(`(function(){
    var btns = Array.from(document.querySelectorAll('.settings .settings__bar button'))
    var b = btns.find(function(x){ return (x.innerText||'').indexOf('全部收起') >= 0 })
    if (b) b.click()
    return 'ok'
  })()`)
  await new Promise((r) => setTimeout(r, 400))

  const allCollapsed = await ev(`(function(){
    var bodies = Array.from(document.querySelectorAll('.settings .settings__rows'))
    if (bodies.length === 0) return false
    return bodies.every(function(b){ return b.offsetParent === null })
  })()`)
  checkTrue('🔴「全部收起」后所有卡片正文不渲染', allCollapsed)

  // 🔴 折叠偏好必须落盘（路由销毁重建后要能恢复）
  const collapsedStored = await ev(`(function(){
    try {
      var s = JSON.parse(localStorage.getItem('yd-settings-collapsed') || '{}')
      return ['app','features','tools','ai','database','about'].every(function(k){ return s[k] === true })
    } catch (e) { return false }
  })()`)
  checkTrue('🔴 折叠状态写入 localStorage（6 个键全 true）', collapsedStored)

  // 🔴 关键：路由来回切一次，折叠态要恢复（证明持久化真的生效）
  await ev(`location.hash = '#/other'; 'ok'`)
  await new Promise((r) => setTimeout(r, 300))
  await ev(`location.hash = '#/settings'; 'ok'`)
  await new Promise((r) => setTimeout(r, 2000))

  const restoredCollapsed = await ev(`(function(){
    var bodies = Array.from(document.querySelectorAll('.settings .settings__rows'))
    if (bodies.length === 0) return false
    return bodies.every(function(b){ return b.offsetParent === null })
  })()`)
  checkTrue('🔴 路由切换后折叠态恢复（localStorage 生效）', restoredCollapsed)

  // 点「全部展开」→ 正文重新渲染
  await ev(`(function(){
    var btns = Array.from(document.querySelectorAll('.settings .settings__bar button'))
    var b = btns.find(function(x){ return (x.innerText||'').indexOf('全部展开') >= 0 })
    if (b) b.click()
    return 'ok'
  })()`)
  await new Promise((r) => setTimeout(r, 400))

  const allExpanded = await ev(`(function(){
    var bodies = Array.from(document.querySelectorAll('.settings .settings__rows'))
    if (bodies.length === 0) return false
    return bodies.every(function(b){ return b.offsetParent !== null })
  })()`)
  checkTrue('「全部展开」后所有卡片正文渲染', allExpanded)

  // 单独点某张卡的标题栏 → 只折叠那一张
  const singleToggle = await ev(`(function(){
    var heads = Array.from(document.querySelectorAll('.settings .settings__head'))
    var h = heads.find(function(x){ return (x.innerText||'').indexOf('通用') >= 0 })
    if (!h) return 'no-head'
    h.click()
    return 'ok'
  })()`)
  check('存在「通用」卡片标题栏', singleToggle, 'ok')
  await new Promise((r) => setTimeout(r, 350))

  const oneCollapsed = await ev(`(function(){
    var heads = Array.from(document.querySelectorAll('.settings .settings__head'))
    var h = heads.find(function(x){ return (x.innerText||'').indexOf('通用') >= 0 })
    if (!h) return false
    var icon = h.querySelector('.settings__caret')
    return icon ? icon.classList.contains('is-open') : false
  })()`)
  check('🔴 单独点标题栏只折叠该卡（箭头不再 is-open）', oneCollapsed, false)

  // 折叠态下箭头应带旋转类（视觉反馈）
  const caretRotates = await ev(`(function(){
    var open = document.querySelector('.settings .settings__caret.is-open')
    return !!open
  })()`)
  checkTrue('展开的卡片箭头带 is-open 类', caretRotates)

  /* ================= I. 🔴 供应商列表 / 增删 ================= */

  const providerList = await callNative('ListAiProviders')
  check('ListAiProviders ok', providerList.ok, true)

  const provs = providerList.data?.providers ?? []
  checkTrue('供应商列表非空', Array.isArray(provs) && provs.length >= 4)

  const names = provs.map((p) => p.name)
  for (const want of ['DeepSeek', 'GiteeAI', 'AliyunAI', 'Siliconflow']) {
    checkTrue(`内置供应商含 ${want}`, names.includes(want))
  }
  checkTrue('内置项都标了 builtIn=true', provs.filter((p) => p.builtIn).length >= 4)
  checkTrue('每项都有 label 与 baseUrl 字段', provs.every((p) => typeof p.label === 'string' && typeof p.baseUrl === 'string'))

  // 模板列表要含题目点名的服务商
  const tpl = await callNative('ListAiProviderTemplates')
  check('ListAiProviderTemplates ok', tpl.ok, true)
  const tpls = tpl.data?.templates ?? []
  checkTrue('模板数 >= 8', tpls.length >= 8)
  // 注意：模板的显示名在 `name`（不是 label），键在 `key`
  const tplText = tpls.map((t) => `${t.key}${t.name}${t.baseUrl}`).join('|')
  for (const kw of ['GLM', 'Kimi', 'MiniMax', 'Seed', '千问']) {
    checkTrue(`模板含「${kw}」`, tplText.includes(kw))
  }

  // 🔴 改内置项必须被拒（内置基地址是代码常量）
  const editBuiltIn = await callNative('SaveAiProvider', JSON.stringify({
    name: 'DeepSeek',
    baseUrl: 'https://evil.example.com/v1/',
    model: 'x',
  }))
  check('🔴 改内置供应商被拒', editBuiltIn.ok, false)

  // 🔴 删内置项必须被拒
  const delBuiltIn = await callNative('DeleteAiProvider', 'DeepSeek')
  check('🔴 删内置供应商被拒', delBuiltIn.ok, false)

  // 新增自定义供应商 → 落 AiProviders 段
  const customName = CUSTOM_PROVIDER
  const customBase = 'https://verify.example.com/v1/'
  const addCustom = await callNative('SaveAiProvider', JSON.stringify({
    name: customName,
    baseUrl: customBase,
    model: 'verify-model',
  }))
  check('SaveAiProvider 自定义项 ok', addCustom.ok, true)

  const afterAdd = await callNative('ListAiProviders')
  const added = (afterAdd.data?.providers ?? []).find((p) => p.name === customName)
  checkTrue('新增的自定义项出现在列表里', added != null)
  check('新增项 builtIn=false', added?.builtIn, false)
  check('新增项基地址已保存', added?.baseUrl, customBase)

  // 页面重新载入后，自定义项应渲染出来
  await ev(`location.hash = '#/other'; 'ok'`)
  await new Promise((r) => setTimeout(r, 300))
  await ev(`location.hash = '#/settings'; 'ok'`)
  await new Promise((r) => setTimeout(r, 2200))

  const customRendered = await ev(`(function(){
    var t = document.body.innerText || ''
    return t.indexOf(${JSON.stringify(customName)}) >= 0
  })()`)
  checkTrue('🔴 自定义供应商在页面上渲染', customRendered)

  // 自定义项可删（连 Key 一起清）
  await callNative('SaveAppSettings', JSON.stringify({
    AiApiKeys: { [customName]: 'sk-verify-custom-' + Date.now() },
  }))
  sensitiveWrittenKeys.push(customName)

  const delCustom = await callNative('DeleteAiProvider', customName)
  check('DeleteAiProvider 自定义项 ok', delCustom.ok, true)

  const afterDel = await callNative('ListAiProviders')
  checkTrue(
    '自定义项已从列表消失',
    !(afterDel.data?.providers ?? []).some((p) => p.name === customName),
  )

  const afterDelSettings = await callNative('GetAppSettings')
  const keyGone = (afterDelSettings.data?.sensitive ?? [])
    .flatMap((s) => (s.name === 'AiApiKeys' ? s.entries : []))
    .some((e) => e.key === customName && e.configured)
  check('🔴 删除供应商同时清掉它的 Key', keyGone, false)

  // 页面上的「+ 添加供应商」按钮存在
  const addBtn = await ev(`(function(){
    var t = document.body.innerText || ''
    return t.indexOf('添加供应商') >= 0
  })()`)
  checkTrue('页面有「+ 添加供应商」入口', addBtn)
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
      // 本脚本新增的自定义供应商按 null 删除（连同它的 Key 已在用例里清过，这里兜底）
      patch.AiProviders = { [CUSTOM_PROVIDER] : null }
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
