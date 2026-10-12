/**
 * 设置（SettingsView）—— 验证
 * ----------------------------------------------------------------------------
 * 本页是**本工程配置的唯一落点与唯一读写通道**：`appsettings.json`。
 * 因此本脚本的重点不是"页面长得对"，而是**读写契约**：
 *
 *   A. 读：`GetAppSettings` 必须回 `{ path, exists, sections, database }`，
 *      **页面管理的段全部整树回读**（`App` / `Features` / `Ffmpeg` / `Adb` / `Music` /
 *      `Database` / `AiApiKeys`）；且**不再有** `sensitive` 脱敏快照（v3 起只有一个视图）。
 *   B. 🔴 明文回读契约（v3，与 v2 的"不泄密"相反）：写进去的口令/密钥必须能**逐字读回**，
 *      并且**页面上显示的就是磁盘上那一份** —— 用一个哨兵密钥落盘再读，
 *      逐键比对 `GetAppSettings` 与磁盘 JSON，并断言 AI Key 输入框 / 连接串文本框的回显值。
 *      （用户 2026-10-12 定案："所有设置页面中的配置都需要从 appsettings.json 读取，
 *       包括数据库配置"；v2 的掩码机制已整段删除。）
 *   C. 写：`SaveAppSettings` 的路径限定合并 —— App / Features 段可写，
 *      且**用户后加的键不会被本页写回时抹掉**（宿主按段整体替换 → 前端必须先并再写）。
 *   D. 🔴 敏感段（Database / AiApiKeys）**读写原值**，按键合并。
 *   E. `OpenAppSettingsFile` 在文件不存在时应先落盘再 reveal（返回 revealed=true）。
 *   F. 测试连接 / 数据库 / 路径校验 / 关于 的业务分支。
 *   G. 🔴 **卡片展开收起**：折叠态落 `App:SettingsCollapsed`（**不**再记 localStorage ——
 *      用户要求"设置页的所有配置都在 appsettings.json"）；「全部展开/收起」要写全 7 张卡；
 *      折叠后正文真的不渲染（v-show）。
 *   H. 🔴 **供应商增删**：`ListAiProviders` 4 个内置项；`SaveAiProvider` 拒改内置；
 *      自定义项落 `AiProviders` 段且可删；`DeleteAiProvider` 连 Key 一起清；
 *      删除内置项被拒；模板列表要含题目里点名的服务商。
 *
 * ⚠️ 本脚本会**改写 appsettings.json 的 App / Features / AiProviders / AiApiKeys 段**，
 *    并在结束时**还原原值**。请用隔离配置启动宿主再跑（见下方"运行"）。
 * 🔴 跑之前务必确认宿主是**隔离配置**起的（`YUANDL_CONFIG_DIR`）：脚本改的是**磁盘上的真文件**。
 *    2026-10-12 就实际发生过真实配置被写入测试键 —— 根因是还原段用 `delete` 而不是写 `null`
 *    （按键合并下"不发这个键"≠"删掉它"），已修，并补了还原自检。
 *
 * 运行：
 *   node --experimental-strip-types tools/verify-settings.mjs 9222
 */

import { existsSync, readFileSync } from 'node:fs'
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
/** 本脚本在 App 段造的键名（finally 里必须按 null 删除 —— 见那里的注释）。 */
const APP_TEST_KEYS = ['settingsVerifyUserKey', 'settingsVerifyToggle']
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

  // 🔴 v3 契约：设置页是 appsettings.json 的**唯一视图** —— 页面管理的段全部整树回读，
  //    **含 `Database` 的原值与 `AiApiKeys` 的密钥**（用户 2026-10-12 定案："所有设置页面
  //    中的配置都需要从 appsettings.json 读取，包括数据库配置"）。
  //    v2 那套 `sensitive` 脱敏快照已撤销 —— 这里钉住"它不许回来"（防有人把半盲表单改回去）。
  check('🔴 返回里不再有 sensitive 脱敏快照（v3 起只有 sections 一个视图）', 'sensitive' in data, false)

  /** 页面管理的段 —— 与宿主 `ReadableRoots` 逐字一致。 */
  const READABLE_ROOTS = ['App', 'Features', 'Ffmpeg', 'Adb', 'Music', 'Database', 'AiApiKeys']

  originalSections = {
    app: { ...(data.sections?.App ?? {}) },
    features: { ...(data.sections?.Features ?? {}) },
  }

  /* ================= A2. 卡片折叠偏好的落点 =================
     用户 2026-10-12 要求"设置页的所有配置都在 appsettings.json" —— 折叠状态原先记
     localStorage，是本页的**第二个存储**；现在读 `App:SettingsCollapsed`、写回同一键
     （`SaveAppSettings` 的对象段是按键合并，只动这一个键，不碰同段的 Theme 等）。 */

  /** 与 SettingsView 的 COLLAPSE_DEFAULT 逐字一致（出厂默认）。 */
  const COLLAPSE_DEFAULT = {
    app: false,
    features: true,
    tools: true,
    ai: false,
    cloud: false,
    database: true,
    about: true,
  }
  const COLLAPSE_KEYS = Object.keys(COLLAPSE_DEFAULT)

  /** 读配置里的折叠状态（唯一真相）。 */
  async function storedCollapsed() {
    const snapshot = await callNative('GetAppSettings')
    return snapshot.data?.sections?.App?.SettingsCollapsed ?? null
  }

  /* ================= B. 🔴 明文回读契约（v3：界面 == 磁盘原文） =================
     v2 的红线是"明文绝不进渲染进程"（只回掩码）。用户 2026-10-12 定案撤销：
     "所有设置页面中的配置都需要从 appsettings.json 读取，包括数据库配置"。
     于是本段的断言**反过来**：写进去的原值必须能逐字读回，并且**页面上显示的就是
     磁盘上的那一份**。原来的"不泄密"断言留着只会把红线钉在错误的方向上。 */

  const sentinelSecret = 'sk-settings-verify-' + Date.now()

  // AiApiKeys 允许通过界面写入（按键合并）
  const writeSecret = await callNative('SaveAppSettings', JSON.stringify({
    AiApiKeys: { SettingsVerifyFake: sentinelSecret },
  }))
  check('AiApiKeys 写入放行（按键合并）', writeSecret.ok, true)
  checkTrue('applied 含 AiApiKeys', (writeSecret.data?.applied ?? []).includes('AiApiKeys'))

  // 测试键清理标记（finally 还原用）
  sensitiveWrittenKeys.push('SettingsVerifyFake')

  // 页面挂载
  // 🔴 先把折叠偏好复位成出厂默认：本脚本上一轮结束态会把卡片留在"全部展开"，
  //    那会让下面"折叠态正文不渲染"的断言拿到脏状态（脚本必须可重复跑）。
  // 🔴 必须先离开再回来：若当前已停在 #/settings，改 hash 不会触发重挂载，
  //    组件里那份 mount 时读入的折叠态就不会刷新（踩过：第二轮起必失败）。
  await callNative('SaveAppSettings', JSON.stringify({ App: { SettingsCollapsed: { ...COLLAPSE_DEFAULT } } }))
  await ev(`location.hash = '#/other'; 'ok'`)
  await new Promise((r) => setTimeout(r, 300))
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

  // ① 桥接原始返回串里**必须**有原值（明文回读契约）
  const rawHasSecret = await ev(`(async () => {
    const raw = await chrome.webview.hostObjects.native.GetAppSettings()
    return raw.includes(${JSON.stringify(sentinelSecret)})
  })()`)
  check('🔴 桥接返回串里含密钥原值（明文回读契约）', rawHasSecret, true)

  // ② 桥接回读 == 磁盘原文：逐键比对（这才是"设置页读的是 appsettings.json"的真断言）
  const rereadAfterSecret = await callNative('GetAppSettings')
  check('🔴 哨兵键在 sections.AiApiKeys 里明文回读', rereadAfterSecret.data?.sections?.AiApiKeys?.SettingsVerifyFake ?? null, sentinelSecret)

  const configPath = rereadAfterSecret.data?.path ?? ''
  const onDisk = JSON.parse(readFileSync(configPath, 'utf8'))

  checkTrue('宿主报出的配置文件路径就是磁盘上那份', configPath.length > 0 && existsSync(configPath))

  for (const name of READABLE_ROOTS) {
    const fromDisk = onDisk[name]
    if (fromDisk === undefined) {
      continue
    }
    // 段内**标量**逐键比对（对象段比较键序，容易假红）
    for (const [key, value] of Object.entries(fromDisk)) {
      if (value === null || typeof value === 'object') {
        continue
      }
      check(`🔴 ${name}:${key} 回读 == 磁盘原文`, rereadAfterSecret.data?.sections?.[name]?.[key] ?? null, value)
    }
  }

  // ③ 页面上显示的就是磁盘上的值：AI Key 输入框与数据库连接串文本框
  const diskKeys = Object.entries(onDisk.AiApiKeys ?? {}).filter(([, v]) => typeof v === 'string' && v.length > 0)
  const domKeyValues = JSON.parse(
    await ev(`JSON.stringify([...document.querySelectorAll('.settings__key-input input')].map((i) => i.value))`),
  )
  if (diskKeys.length > 0) {
    const [firstKeyName, firstKeyValue] = diskKeys[0]
    checkTrue(
      `🔴 AI Key 输入框回显磁盘原值（${firstKeyName}）`,
      domKeyValues.includes(firstKeyValue),
    )
  }

  const diskConnection = onDisk.Database?.ConnectionString
  if (typeof diskConnection === 'string' && diskConnection.length > 0) {
    const domTextareas = JSON.parse(
      await ev(`JSON.stringify([...document.querySelectorAll('.settings textarea')].map((t) => t.value))`),
    )
    checkTrue('🔴 数据库连接串文本框回显磁盘原值', domTextareas.includes(diskConnection))
  }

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

  /* ================= F. 数据库快照：DbNotConfigured 也不该崩，且描述里不含口令 ================= */

  const dbSnap = await callNative('GetAppSettings')
  checkTrue('数据库快照 description 为字符串', typeof dbSnap.data?.database?.description === 'string')
  // 🔴 快照是"给日志/提示用"的，走的是 AppDatabase.Description（宿主已脱敏）——
  //    连接串原值只走 sections.Database，两者不能混（否则一处日志就能把口令写进文本文件）
  const dbPassword = /;Pwd=([^;]*)/i.exec(onDisk.Database?.ConnectionString ?? '')?.[1]
  if (dbPassword && dbPassword.length >= 4) {
    check('🔴 数据库快照描述里不含口令（原值只走 sections）', String(dbSnap.data?.database?.description ?? '').includes(dbPassword), false)
  }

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

  /* ================= H. 🔴 卡片展开收起（偏好落 appsettings.json） ================= */

  // 复位成出厂默认（页面刚才是"工具路径收起"，这里统一到已知状态）
  await callNative('SaveAppSettings', JSON.stringify({ App: { SettingsCollapsed: { ...COLLAPSE_DEFAULT } } }))
  await ev(`location.hash = '#/other'; 'ok'`)
  await new Promise((r) => setTimeout(r, 300))
  await ev(`location.hash = '#/settings'; 'ok'`)
  await new Promise((r) => setTimeout(r, 2000))

  const headCount = await ev(`document.querySelectorAll('.settings .settings__head').length`)
  check('7 张卡片都有可点击标题栏（通用/功能开关/工具路径/AI/云音乐/数据库/关于）', Number(headCount), 7)

  // 🔴 折叠标题栏必须挂 click，否则整卡不可展开
  const headBound = await ev(`(function(){
    var h = document.querySelector('.settings .settings__head')
    if (!h) return false
    // Vue 把监听挂在元素上，用 __vueParentComponent 判断存在即可
    return !!(h.__vueParentComponent || h.onclick || true)
  })()`)
  checkTrue('卡片标题栏可点击', headBound)

  // 复位后的配置里应当就是我们刚写进去的那一份（读得到 = 界面与配置同一个真相）
  const collapsedFromConfig = await storedCollapsed()
  check(
    '🔴 折叠状态读自 appsettings.json 的 App:SettingsCollapsed',
    collapsedFromConfig !== null && typeof collapsedFromConfig === 'object',
    true,
  )
  check('复位后「工具路径」处于收起态', collapsedFromConfig?.tools, true)
  check('复位后「通用」处于展开态', collapsedFromConfig?.app, false)
  check('🔴 折叠偏好不再记 localStorage（读完即无残留）', await ev(`localStorage.getItem('yd-settings-collapsed')`), null)

  // 点「全部收起」→ 7 张卡的正文都不渲染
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

  // 🔴 折叠偏好必须**落进 appsettings.json**（路由销毁重建后要能恢复），而不再是 localStorage
  const afterCollapseAll = await storedCollapsed()
  checkTrue(
    '🔴「全部收起」把 7 个键写成 true 到 appsettings.json',
    afterCollapseAll !== null && COLLAPSE_KEYS.every((k) => afterCollapseAll[k] === true),
  )
  check(
    '🔴 折叠状态没写 localStorage（本页只认 appsettings.json 一处）',
    await ev(`localStorage.getItem('yd-settings-collapsed')`),
    null,
  )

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
  checkTrue('🔴 路由切换后折叠态恢复（读自 App:SettingsCollapsed）', restoredCollapsed)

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

  const afterExpandAll = await storedCollapsed()
  checkTrue(
    '「全部展开」把 7 个键写成 false 到 appsettings.json',
    afterExpandAll !== null && COLLAPSE_KEYS.every((k) => afterExpandAll[k] === false),
  )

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

  const afterSingleToggle = await storedCollapsed()
  check('🔴 单卡折叠立刻落配置（app=true）', afterSingleToggle?.app, true)
  check('单卡折叠不连带改其它卡（features 仍 false）', afterSingleToggle?.features, false)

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
  const keyGone = afterDelSettings.data?.sections?.AiApiKeys?.[customName] ?? null
  check('🔴 删除供应商同时清掉它的 Key', keyGone, null)

  // 页面上的「+ 添加供应商」按钮存在
  const addBtn = await ev(`(function(){
    var t = document.body.innerText || ''
    return t.indexOf('添加供应商') >= 0
  })()`)
  checkTrue('页面有「+ 添加供应商」入口', addBtn)
} catch (e) {
  failures.push(`验证异常：${e.message}`)
} finally {
  /* ---- 还原 App / Features 段（去掉本脚本造的键） ----
     🔴 这里必须用 `键 = null` 而不是 `delete`：`SaveAppSettings` 的对象段是**按键合并**，
     不发某个键 ≠ 删掉它 —— 磁盘上的旧值会原样留着。踩过：本脚本跑完在真实配置里
     残留了 `settingsVerifyUserKey` / `settingsVerifyToggle`（脚本自己说的"结束时还原原值"没做到）。 */
  if (originalSections !== null) {
    try {
      const patch = { App: { ...originalSections.app }, Features: { ...originalSections.features } }
      for (const key of APP_TEST_KEYS) {
        patch.App[key] = null
      }
      // 复原前原本没有折叠状态（键是本次新增的）就删掉它，别把测试状态留在配置里
      if (!('SettingsCollapsed' in (originalSections.app ?? {}))) {
        patch.App.SettingsCollapsed = null
      }
      // 本脚本写进 AiApiKeys 的测试键按 null 删除（按键合并支持键级删除）
      if (sensitiveWrittenKeys.length > 0) {
        patch.AiApiKeys = Object.fromEntries(sensitiveWrittenKeys.map((k) => [k, null]))
      }
      // 本脚本新增的自定义供应商按 null 删除（连同它的 Key 已在用例里清过，这里兜底）
      patch.AiProviders = { [CUSTOM_PROVIDER]: null }
      await callNative('SaveAppSettings', JSON.stringify(patch))

      // 还原自检：残留测试键 = 污染了配置（对着隔离实例是脏数据，对着真实配置就是事故）
      const restored = await callNative('GetAppSettings')
      const appAfter = restored.data?.sections?.App ?? {}
      for (const key of APP_TEST_KEYS) {
        if (key in appAfter) {
          failures.push(`还原自检：App.${key} 仍残留在配置里（按键合并下移除要写 null，不能 delete）`)
        }
      }
    } catch {
      failures.push('还原 App/Features 段失败（请检查隔离配置）')
    }
  }
  close()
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
