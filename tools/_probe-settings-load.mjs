/**
 * 探针：设置页对 appsettings.json 的加载覆盖度 + 工具路径段的两种写法
 * ----------------------------------------------------------------------------
 *   node tools/_probe-settings-load.mjs [CDP端口] [配置文件路径]
 *
 * 背景（用户 2026-10-12 反馈："打开设置页面时并没有加载 appsettings.json 中的配置"）：
 * 要回答的不是"页面长得对"，而是**文件里每个键有没有进到界面**。所以本探针把
 * 配置文件与页面 DOM 摆在一起逐项对照：
 *
 *   · 宿主侧：`GetAppSettings` 原样返回的 `sections`（前端拿到的东西）；
 *   · 页面侧：每张卡片的展开态、输入框值、开关勾选、下拉选中项、标签文本。
 *
 * 工具路径段（`Ffmpeg` / `Adb`）另做一组矩阵 —— 它是"用户手改 JSON 的写法"最容易打架的地方：
 *
 *   ① 简写形态 `"Ffmpeg": "…"`  → 页面读得到；宿主 `FFConverterProbe` / `AdbGetSnapshot`
 *      也要解析到同一个 exe（否则界面填好了、功能页依旧找不到）
 *   ② 在页面上改路径再保存      → **沿用简写**回写（不擅自改成对象形态）
 *   ③ 标准形态 `{ "Path": "…" }`→ 页面读得到；保存后仍是对象形态且**同段其它键保留**
 *   ④ 清空后保存                → 简写写 `null`（删段）、对象形态移除 `Path`
 *   ⑤ 脏值（段是数字/数组）      → 页面不崩、输入框为空，保存不会把它展开成
 *      `{"0":"D","1":":",…}` 那种垃圾对象（旧实现会整段替换掉原文）
 *   ⑥ 🔴 数据库连接串 / AI Key    → 页面上必须**回显文件原文**（v3 明文回读契约：
 *      用户 2026-10-12 定案"所有设置页面中的配置都需要从 appsettings.json 读取，
 *      包括数据库配置"）。连接串看文本框、Key 看密码框。
 *
 * 用法（隔离实例）：
 *   set YUANDL_CONFIG_DIR=&lt;临时目录&gt;  set YUANDL_WEBVIEW2_DEBUG_PORT=9333
 *   set YUANDL_WEBVIEW2_USER_DATA=&lt;临时目录&gt;\webview2   ← 主实例在跑时必加，
 *        否则两个实例抢同一个 WebView2 用户数据目录，建 controller 会报 0x8007139F
 *   Yuandl.DevTools.exe
 *   node tools/_probe-settings-load.mjs 9333 &lt;临时目录&gt;/appsettings.json
 *
 * 退出码：有失败项 → 1。
 */

import { copyFileSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { connectCdp } from './lib/cdp.mjs'

const port = process.argv[2] ?? '9333'
const configPath = process.argv[3]

if (!configPath) {
  console.error('用法：node tools/_probe-settings-load.mjs <CDP端口> <配置文件路径>')
  process.exit(2)
}

const here = dirname(fileURLToPath(import.meta.url))
const repoRoot = dirname(here)

/** 路径比较：大小写与分隔符都不敏感（宿主回的是 `Path.GetFullPath` 的结果）。 */
const norm = (p) => String(p ?? '').replace(/\//g, '\\').toLowerCase()

const sleep = (ms) => new Promise((r) => setTimeout(r, ms))
const readConfig = () => JSON.parse(readFileSync(configPath, 'utf8'))
const writeConfig = (tree) => writeFileSync(configPath, JSON.stringify(tree, null, 2) + '\r\n', 'utf8')

/* --------------------------------------------------------------------------
 * 夹具：两个**真实存在**的 exe 当工具路径。
 * 🔴 解析器要求 `File.Exists` 才认配置值（不存在就继续回落探测），
 *    所以夹具必须是真文件，否则"配置读到了"这件事根本断言不出来。
 * ------------------------------------------------------------------------ */
const fixtureDir = join(dirname(configPath), 'probe-tools')
mkdirSync(fixtureDir, { recursive: true })
const hostExe = join(repoRoot, 'Yuandl.DevTools', 'bin', 'x64', 'Debug', 'net8.0-windows', 'Yuandl.DevTools.exe')
const fixture = {
  ffmpeg: join(fixtureDir, 'ffmpeg.exe'),
  adb: join(fixtureDir, 'adb.exe'),
}
copyFileSync(hostExe, fixture.ffmpeg)
copyFileSync(hostExe, fixture.adb)

/** 起手式：**简写形态**（用户当时的写法）写进隔离配置。 */
const file = readConfig()
file.Ffmpeg = fixture.ffmpeg
file.Adb = fixture.adb
writeConfig(file)

const cdp = await connectCdp(port)
const { ev, callNative, close } = cdp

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

/** 进设置页并等它加载完（每次都要重新挂载，组件是路由销毁重建的）。 */
async function openSettings() {
  await ev(`location.hash = '#/other'; 'ok'`)
  await sleep(400)
  await ev(`location.hash = '#/settings'; 'ok'`)
  await sleep(2200)
}

/** 逐卡片快照（标题 / 展开态 / 输入框 / 文本域 / 下拉 / 标签）。 */
async function snapshotCards() {
  return JSON.parse(
    await ev(`JSON.stringify([...document.querySelectorAll('.settings__card')].map((card) => {
      const title = card.querySelector('.settings__card-title')?.textContent?.trim() ?? ''
      const rows = card.querySelector('.settings__rows')
      return {
        title,
        expanded: rows ? getComputedStyle(rows).display !== 'none' : null,
        inputs: [...card.querySelectorAll('input')].map((i) => ({ type: i.type, value: i.value, checked: i.checked })),
        textareas: [...card.querySelectorAll('textarea')].map((t) => t.value),
        selects: [...card.querySelectorAll('.el-select')].map((s) => s.textContent.trim()),
        tags: [...card.querySelectorAll('.el-tag')].map((t) => t.textContent.trim()),
      }
    }))`),
  )
}

/** 取"工具路径"卡片里的两个输入框（顺序 = FFmpeg、ADB）。 */
const toolInputs = (cards) => cards.find((c) => c.title === '工具路径')?.inputs ?? []

/** 往设置页输入框里写字（要按 Vue 的 v-model 走：设值 + 派发 input 事件）。 */
async function typeToolInput(index, value) {
  await ev(`(() => {
    const card = [...document.querySelectorAll('.settings__card')].find((c) => c.querySelector('.settings__card-title')?.textContent?.trim() === '工具路径')
    const input = card.querySelectorAll('input')[${index}]
    const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set
    setter.call(input, ${JSON.stringify(value)})
    input.dispatchEvent(new Event('input', { bubbles: true }))
    return 'ok'
  })()`)
}

/** 点底栏「保存」并等往返 + 页面重载完成。 */
async function clickSave() {
  await ev(`(() => {
    const button = [...document.querySelectorAll('.settings__footer button')].find((b) => b.textContent.trim() === '保存')
    button.click()
    return 'ok'
  })()`)
  await sleep(1600)
}

try {
  /* ============ 一、加载覆盖度：文件 → 页面 ============ */

  const sections = (await callNative('GetAppSettings')).data?.sections ?? {}
  console.log('=== 宿主返回的 sections（Ffmpeg / Adb / Music / App） ===')
  console.log(
    JSON.stringify({ Ffmpeg: sections.Ffmpeg, Adb: sections.Adb, Music: sections.Music, App: sections.App }, null, 2),
  )

  await openSettings()
  const cards = await snapshotCards()

  console.log('\n=== 页面逐卡片快照 ===')
  for (const card of cards) {
    console.log(`\n【${card.title}】 展开=${card.expanded}`)
    if (card.inputs.length) console.log('  inputs  =', JSON.stringify(card.inputs))
    if (card.textareas.length) console.log('  textarea=', JSON.stringify(card.textareas))
    if (card.selects.length) console.log('  select  =', JSON.stringify(card.selects))
    if (card.tags.length) console.log('  tags    =', JSON.stringify(card.tags))
  }

  console.log('\n=== 逐键对照（文件 → 页面） ===')

  // 通用开关
  const appCard = cards.find((c) => c.title === '通用')
  check(
    'App 三个布尔开关',
    (appCard?.inputs ?? []).map((i) => i.checked),
    [file.App.restoreLastRoute, file.App.minimizeToTrayOnClose, file.App.enableDiagnostics],
  )

  // 折叠态（唯一真相 = App:SettingsCollapsed）
  const collapseTitles = {
    app: '通用',
    features: '功能开关',
    tools: '工具路径',
    ai: 'AI 模型配置',
    cloud: '云音乐',
    database: '数据库配置',
    about: '关于',
  }
  check(
    'App.SettingsCollapsed → 各卡展开态',
    Object.fromEntries(Object.entries(collapseTitles).map(([key, title]) => [key, !cards.find((c) => c.title === title)?.expanded])),
    file.App.SettingsCollapsed,
  )

  // 云音乐
  check(
    'Music.CloudApiBaseUrl → 接口地址输入框',
    (cards.find((c) => c.title === '云音乐')?.inputs ?? []).map((i) => i.value),
    [file.Music.CloudApiBaseUrl],
  )

  // 数据库（下拉渲染的是**选项标签**，文件里是枚举值 —— 标签文案属前端排版、随时可能调，
  // 所以只断言"标签确实指向该 provider"，不把 DB_PROVIDERS 再抄一份进脚本）
  const DB_LABEL_HINTS = {
    Sqlite: ['sqlite'],
    MySql: ['mysql', 'tidb'],
    SqlServer: ['sql server', 'mssql'],
    PostgreSQL: ['postgresql', 'postgres'],
  }
  const dbCard = cards.find((c) => c.title === '数据库配置')
  const dbSelectText = String((dbCard?.selects ?? []).join(' ')).toLowerCase()
  const dbHints = DB_LABEL_HINTS[file.Database.Provider] ?? [String(file.Database.Provider).toLowerCase()]
  check(
    `Database.Provider → 下拉显示对应标签（${file.Database.Provider}）`,
    dbHints.some((hint) => dbSelectText.includes(hint)),
    true,
  )
  // 🔴 连接串原值必须进页面（用户 2026-10-12："所有设置页面中的配置都需要从 appsettings.json
  //    读取，**包括数据库配置**"）—— 文本框里就该是文件里那一份，而不是空或掩码
  check('🔴 Database.ConnectionString → 连接串文本框回显文件原值', (dbCard?.textareas ?? []).map(norm), [
    norm(file.Database.ConnectionString),
  ])
  // 🔴 AI Key 同理：v3 起明文进渲染进程，每个 Key 都该在密码框里
  const aiInputValues = (cards.find((c) => c.title === 'AI 模型配置')?.inputs ?? []).map((i) => i.value)
  const missingKeys = Object.entries(file.AiApiKeys ?? {})
    .filter(([, v]) => typeof v === 'string' && v.length > 0)
    .map(([k]) => k)
    .filter((k) => !aiInputValues.includes(file.AiApiKeys[k]))
  check('🔴 AiApiKeys → 每个 Key 都在密码框里回显', missingKeys, [])

  // 工具路径（简写形态 —— 用户当时的实际写法）
  check('Ffmpeg 简写形态 → FFmpeg 路径输入框', toolInputs(cards).map((i) => i.value).map(norm), [
    norm(file.Ffmpeg),
    norm(file.Adb),
  ])

  /* ============ 二、简写形态要贯通到功能页 ============ */

  const ffProbe = (await callNative('FFConverterProbe')).data ?? {}
  check('FFConverterProbe.ffmpegPath 解析到简写配置的值', norm(ffProbe.ffmpegPath), norm(file.Ffmpeg))

  const adbSnapshot = (await callNative('AdbGetSnapshot')).data ?? {}
  check('AdbGetSnapshot.adbPath 解析到简写配置的值', norm(adbSnapshot.adbPath), norm(file.Adb))

  /* ============ 三、在页面上改路径 → 回写仍是简写 ============ */

  const edited = 'D:\\tools\\ffmpeg-edited.exe'
  await typeToolInput(0, edited)
  await clickSave()

  let after = readConfig()
  check('简写形态：保存后段值仍是字符串', typeof after.Ffmpeg, 'string')
  check('简写形态：保存后值已更新', after.Ffmpeg, edited)
  check('简写形态：保存没碰 Adb 段', after.Adb, file.Adb)

  /* ============ 四、标准对象形态：读得到、写回还是对象、同段其它键保留 ============ */

  after = readConfig()
  after.Ffmpeg = { Path: fixture.ffmpeg, Extra: 'keep-me' }
  writeConfig(after)
  await openSettings()

  check('对象形态 → FFmpeg 路径输入框', toolInputs(await snapshotCards()).map((i) => i.value).map(norm), [
    norm(fixture.ffmpeg),
    norm(file.Adb),
  ])

  // 宿主侧也要认对象形态（`ReadPathValue` 先试 { Path }）——否则界面填了、功能页找不到
  check('对象形态 → FFConverterProbe.ffmpegPath', norm((await callNative('FFConverterProbe')).data?.ffmpegPath), norm(fixture.ffmpeg))

  await clickSave()
  after = readConfig()
  check('对象形态：保存后仍是对象', typeof after.Ffmpeg, 'object')
  check('对象形态：Path 保持不变', norm(after.Ffmpeg?.Path), norm(fixture.ffmpeg))
  check('对象形态：同段其它键保留', after.Ffmpeg?.Extra, 'keep-me')

  /* ============ 五、清空 → 简写删段 / 对象移除 Path ============ */

  // 先清简写形态（Adb 段就是简写）
  await typeToolInput(1, '')
  await clickSave()
  after = readConfig()
  check('简写形态清空：段被删除（Adb 不在文件里）', 'Adb' in after, false)

  // 再清对象形态（此刻 Ffmpeg 是对象）
  await typeToolInput(0, '')
  await clickSave()
  after = readConfig()
  check('对象形态清空：Path 被移除', after.Ffmpeg?.Path, undefined)
  check('对象形态清空：同段其它键仍在', after.Ffmpeg?.Extra, 'keep-me')

  /* ============ 六、脏值不崩、不产生垃圾对象 ============ */

  after = readConfig()
  after.Ffmpeg = 123
  after.Adb = ['D:\\Android\\scrcpy\\adb.exe']
  writeConfig(after)
  await openSettings()

  check('脏值（数字/数组）→ 输入框为空而不是崩', toolInputs(await snapshotCards()).map((i) => i.value), ['', ''])

  await typeToolInput(0, 'D:\\tools\\ffmpeg-from-dirty.exe')
  await clickSave()
  after = readConfig()
  check(
    '脏值（数字）段被正常路径覆盖，且不是 {"0":"D",…} 垃圾对象',
    after.Ffmpeg,
    'D:\\tools\\ffmpeg-from-dirty.exe',
  )
  check('脏值（数组）段 + 空值 → 整段被删掉', 'Adb' in after, false)
} finally {
  close()
}

console.log(`\n=== 结论：通过 ${passed} 项，失败 ${failures.length} 项 ===`)
for (const f of failures) {
  console.log(`❌ ${f}`)
}
process.exit(failures.length === 0 ? 0 : 1)
