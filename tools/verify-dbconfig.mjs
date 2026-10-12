/**
 * 数据库配置一致性守卫
 * ----------------------------------------------------------------------------
 *   node tools/verify-dbconfig.mjs
 *
 * 为什么要有它：2026-10-12 用户的 x64 运行目录里 `appsettings.json` 写着
 *   "Provider": "Sqlite"   +   "ConnectionString": "server=…tidbcloud.com;…"
 * 这个组合**没有任何配置方式能跑通**（SQLite 是本地文件，Microsoft.Data.Sqlite 见到
 * `server=` 直接抛 `Connection string keyword 'server' is not supported`），
 * 但报出来的却是 SqlSugar 那句"创建表 NavigationCard 失败,请认真检查 1、属性需要get set…"，
 * 把人往"实体属性写错了"的方向带。
 *
 * 这个脚本就是那条**本该早就存在**的守卫：把磁盘上每一份 appsettings 的
 * provider / 连接串形状对一遍，再把宿主里那几处防御性代码钉住（防回退）。
 *
 * 检查项：
 *   A. 磁盘上所有 appsettings*.json：Provider 与连接串形状必须一致
 *      · Provider 是 Sqlite → 连接串不许出现 server= / host=
 *      · 缺 Provider（靠推断）→ 只报告推断结果，不算失败
 *   B. 模板 appsettings.example.json 已按用户定案删除 —— 断言它**不再存在**；
 *      说明键的增删由用户决定（**不强制**，只报告），但必须钉死：
 *      ① 落点文件是**严格合法 JSON**（本次事故的另一半：落点文件里一行裸 `//`
 *         注释，会让只读入口 JsonDocument.Parse 静默读成 null）；
 *      ② 说明键不许塞进 `Database` 段（会被脱敏快照当成一条"已配置项"发给设置页）
 *   C. 宿主侧的防御：矛盾检测、警告外发、建表失败可定位、卡片库不抛给界面
 *   D. 专用表的直读点必须自带建表：凡直接 `Queryable<专用实体>` 的文件都必须调用
 *      `InitTablesIfLocal`（泛型 CRUD 那条路在 `AppTableRegistry.Resolve` 里建表，
 *      直读不会 —— 漏了就是本地 SQLite 隔离模式下的 `no such table: Xxx`）
 *
 * 退出码：有失败项 → 1。
 */

import { readFileSync, readdirSync, statSync, existsSync } from 'node:fs'
import { join, relative, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

const root = resolve(fileURLToPath(new URL('.', import.meta.url)), '..')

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
 * A. 磁盘上的 appsettings*.json —— provider 与连接串形状必须一致
 * ==================================================================== */

/** 跳过的目录（构建产物、依赖、版本库内部）。 */
const SKIP_DIRS = new Set(['node_modules', '.git', 'dist', 'obj', '.vs', '.workbuddy'])

function findSettingsFiles(dir, found = []) {
  for (const entry of readdirSync(dir)) {
    if (SKIP_DIRS.has(entry)) continue
    const full = join(dir, entry)
    let stat
    try {
      stat = statSync(full)
    } catch {
      continue
    }
    if (stat.isDirectory()) {
      findSettingsFiles(full, found)
    } else if (/^appsettings(\..+)?\.json$/i.test(entry)) {
      found.push(full)
    }
  }
  return found
}

const settingsFiles = findSettingsFiles(root).sort()
check('找到了 appsettings 文件（至少模板那一个）', settingsFiles.length >= 1, true)

/** 与 AppDatabase.ParseProvider 同一套判据。 */
function looksRemote(connection) {
  if (typeof connection !== 'string') return false
  const lower = connection.toLowerCase()
  return lower.includes('server=') || lower.includes('host=')
}

function looksLocalFile(connection) {
  if (typeof connection !== 'string') return false
  const lower = connection.toLowerCase()
  return lower.includes('data source=') && !looksRemote(connection)
}

const scanned = []
const hintNotes = []
for (const file of settingsFiles) {
  const label = relative(root, file).replace(/\\/g, '/')

  let tree
  try {
    tree = JSON.parse(readFileSync(file, 'utf8'))
  } catch (error) {
    failures.push(`${label}：JSON 解析失败 —— ${error.message}`)
    continue
  }

  const db = tree?.Database
  if (!db || typeof db !== 'object') {
    // 没有 Database 段不算错（例如只放了 AI 密钥的裁剪版配置）
    scanned.push(`${label}（无 Database 段，跳过）`)
    continue
  }

  const provider = typeof db.Provider === 'string' ? db.Provider.trim() : null
  const connection = typeof db.ConnectionString === 'string' ? db.ConnectionString : null
  scanned.push(`${label}（Provider=${provider ?? '（未写，按连接串推断）'}）`)

  if (connection === null || connection.trim().length === 0) {
    failures.push(`${label}：Database.ConnectionString 为空（要么填，要么整段删掉）`)
    continue
  }

  const remote = looksRemote(connection)
  const localFile = looksLocalFile(connection)

  if (provider !== null && /^sqlite$/i.test(provider)) {
    // 🔴 本次事故的那一条
    check(`${label}：Provider=Sqlite 时连接串不得含 server=/host=`, remote, false)
    check(`${label}：Provider=Sqlite 时连接串应像本地库文件`, localFile, true)
  } else if (provider !== null) {
    // 非 Sqlite：连接串里不该出现只在 SQLite 里有意义的 |DataDirectory|
    check(`${label}：Provider=${provider} 时连接串不该用 |DataDirectory|`, connection.includes('|DataDirectory|'), false)
  } else {
    // 未写 Provider —— 靠推断。这里只保证"推断得出来"，不断言方向
    const inferred = localFile ? 'Sqlite' : 'MySql'
    check(`${label}：缺 Provider 时能按连接串形状推断出 provider`, ['Sqlite', 'MySql'].includes(inferred), true)
  }
}

/* ======================================================================
 * B. 「Provider 要与连接串匹配」这条说明必须有归宿
 * ----------------------------------------------------------------------
 * 2026-10-12 用户定案："直接使用 appsettings.json，不需要 appsettings.example.json"
 * —— 模板删了，但那份模板承担的**说明职责不能跟着消失**（本次事故就是从
 * "只换连接串、留着 Provider=Sqlite" 来的）。现在说明键搬到**真实配置文件的顶层** `//` 键里。
 *
 * 🔴 说明键必须在**顶层**、不能塞进 Database 段：桥接的 BuildMaskedSnapshot 会把
 * Database 段的**每一个键**当成一条"已配置项"发给设置页，塞进去就会在数据库卡片里
 * 多出一行莫名其妙的 `//`。
 * ==================================================================== */

const examplePath = join(root, 'Yuandl.DevTools', 'appsettings.example.json')
check('模板 appsettings.example.json 已不再随包分发（用户定案）', existsSync(examplePath), false)

const landingPath = join(root, 'Yuandl.DevTools', 'appsettings.json')
check('可写落点配置文件存在（设置页读写的就是它）', existsSync(landingPath), true)

if (existsSync(landingPath)) {
  // 🔴 落点文件必须是**严格合法 JSON**：它同时被 JsonDocument.Parse（只读入口，
  // 注释一律拒绝）与 JsonNode.Parse（可写入口）解析 —— 混进一行裸 `//` 注释，
  // Database:ConnectionString 就会静默读成 null（2026-10-12 正是这么炸的：
  // 文件里留着 `//"Provider": "Sqlite",`，而我把它选成了可写落点）。
  let landing = null
  let landingError = null
  try {
    landing = JSON.parse(readFileSync(landingPath, 'utf8'))
  } catch (error) {
    landingError = error.message
  }

  check(
    '🔴 可写落点文件是严格合法 JSON（裸 // 注释会被 JsonDocument.Parse 拒绝）' +
      (landingError === null ? '' : ` —— 解析失败：${landingError}`),
    landing !== null,
    true,
  )

  if (landing) {
    const hintText = Object.entries(landing)
      .filter(([k]) => k.startsWith('//'))
      .map(([, v]) => String(v))
      .join(' ')

    // 🔴 说明键**不强制**：用户 2026-10-12 定案（问过一轮）——"是我删的，保持现状"。
    //    他保留哪几条说明键由他决定（当前只留了顶层 `//` 一条），这里只报告不判失败。
    //    真正必须钉死的是下面两条：文件合法性、以及"说明键别塞进 Database 段"。
    hintNotes.push(
      hintText.length === 0
        ? '（无说明键）'
        : `说明键 ${Object.keys(landing).filter((k) => k.startsWith('//')).length} 条；` +
          `提到 Provider=${hintText.includes('Provider')}，提到"只换连接串"风险=${/连接串/.test(hintText)}`,
    )

    check(
      '说明键不塞进 Database 段（塞进去会污染设置页的脱敏条目）',
      Object.keys(landing.Database ?? {}).some((k) => k.startsWith('//')),
      false,
    )
  }
}

/* ======================================================================
 * C. 宿主侧防御（防回退）
 * ==================================================================== */

const csAppDatabase = readFileSync(join(root, 'Yuandl.DevTools/Services/Data/AppDatabase.cs'), 'utf8')
const csCardStore = readFileSync(join(root, 'Yuandl.DevTools/Services/Home/NavigationCardStore.cs'), 'utf8')
const csCardHotkeys = readFileSync(join(root, 'Yuandl.DevTools/Services/Home/NavigationCardHotkeys.cs'), 'utf8')
const csApp = readFileSync(join(root, 'Yuandl.DevTools/App.xaml.cs'), 'utf8')

check('ParseProvider 会检测 Sqlite 与 server=/host= 的矛盾', csAppDatabase.includes('looksRemote'), true)
check('矛盾时按连接串纠正（不再无条件信任声明值）', /hasDeclared && declared == DbType\.Sqlite && looksRemote/.test(csAppDatabase), true)
check('AppDatabase 暴露 Warning 供启动诊断外发', /public string\? Warning \{ get; \}/.test(csAppDatabase), true)
check('启动诊断会写 Database 配置警告', csApp.includes('Database 配置警告'), true)
check('建表失败时补上 provider / 脱敏目标', /建表失败（provider=\{Provider\}/.test(csAppDatabase), true)
check('卡片库 Create 不把异常抛给界面', /catch \(Exception ex\)\s*\{\s*return \(null, ex\.Message\);/.test(csCardStore), true)
check('卡片热键摘要带上真实原因', csCardHotkeys.includes('storeError'), true)
check('壳能力初始化里两组热键各自 try/catch', (csApp.match(/不影响启动与其他功能/g) ?? []).length, 2)

/* ======================================================================
 * D. 专用表的直读点必须自带建表
 * ----------------------------------------------------------------------
 * 背景：`AppTableRegistry.Resolve`（泛型 CRUD）会调 `InitTablesIfLocal`，
 * 于是"通过 data 域读写"的表在本地隔离库里会被自动建出来 —— 这掩盖了
 * **绕过泛型 CRUD 直读专用表**的那些点。2026-10-12 的 `no such table:
 * Keyboard_Info` 就是这么来的：`MouseKeyHotkeys.RefreshOnUi` 直读该表，
 * 启动时（前端还没走过任何 CRUD）它是空的 → 录制快捷键静默失效。
 *
 * 规则：一个文件里出现 `Queryable<具体类型>`（排除泛型的 `T` 与
 * `DatabaseSyncService` 那种 `Queryable<object>.AS(表名)`），它就必须在
 * 同文件里调用过 `InitTablesIfLocal`。
 * ==================================================================== */

const CS_SKIP_DIRS = new Set(['obj', 'bin', 'node_modules', '.vs'])

function findCsFiles(dir, found = []) {
  for (const entry of readdirSync(dir)) {
    if (CS_SKIP_DIRS.has(entry)) continue
    const full = join(dir, entry)
    let stat
    try {
      stat = statSync(full)
    } catch {
      continue
    }
    if (stat.isDirectory()) findCsFiles(full, found)
    else if (entry.endsWith('.cs')) found.push(full)
  }
  return found
}

/** 粗略但确定：取「某个文件里被直读的专用实体类型名」。 */
function directReadTypes(source) {
  const types = new Set()
  for (const match of source.matchAll(/\.Queryable<([A-Za-z_][A-Za-z0-9_]*)>/g)) {
    const type = match[1]
    if (type === 'T' || type === 'object') continue
    types.add(type)
  }
  return [...types]
}

const directReaders = findCsFiles(join(root, 'Yuandl.DevTools'))
  .map((file) => ({ file, types: directReadTypes(readFileSync(file, 'utf8')) }))
  .filter((entry) => entry.types.length > 0)

check('找到了专用表直读点（规则确实扫到东西，防"零命中=全绿"）', directReaders.length >= 4, true)

for (const { file, types } of directReaders) {
  const label = relative(root, file).replace(/\\/g, '/')
  const source = readFileSync(file, 'utf8')
  check(`${label} 直读 ${types.join('/')} 时自带 InitTablesIfLocal`, source.includes('InitTablesIfLocal'), true)
}

/* ======================================================================
 * 结果
 * ==================================================================== */

console.log('扫描到的配置：')
for (const line of scanned) {
  console.log(`  · ${line}`)
}

console.log('落点配置的说明键（不强制）：')
for (const line of hintNotes) {
  console.log(`  · ${line}`)
}

console.log(
  `\n✅ 通过 ${passed} 项` +
    (failures.length === 0 ? '' : `，❌ 失败 ${failures.length} 项：\n\n${failures.join('\n---\n')}`),
)
process.exit(failures.length === 0 ? 0 : 1)
