/**
 * 数据库同步（DatabaseSyncPage）—— 验证
 * ----------------------------------------------------------------------------
 * 本页几乎全部依赖宿主侧（SqlSugar / 外部 CLI / SQLite 任务库），浏览器侧无法自证，
 * 因此这里按「能确定性复现」的原则分七段，全部走真实桥接：
 *
 *   A 连接字符串解析    `DbSyncParseConnectionString` —— 六种库的特征串 + 垃圾串默认分支
 *   B 任务清单 CRUD     `DbSyncListTasks/AddTask/SaveTask/DeleteTask`（落临时 SQLite 库）
 *   C 连接测试          `DbSyncTestConnection` —— 不可达端口回「事实」而非抛异常
 *   D 备份 / 还原       `DbSyncBackup/Restore` —— SQLite 走真实文件复制，可验真
 *   E 差异对比失败码    `DbSyncCompare` —— 源/目标不可达分别回 Source/TargetUnreachable
 *   F 同步回推通道      `DbSyncStartSync` + `dbsync.progress/completed` 两条消息
 *   G 页面接线          `#/debugging/database-sync` 挂载 / 选中 / 测试连接 / 开始同步 /
 *                       对比差异 / 保存 / 添加 / 删除（校验页面拼的话术与进度渲染）
 *
 * 运行：node --experimental-strip-types tools/verify-dbsync.mjs 9222
 *
 * 前提：宿主带 `--webview2-debug-port=9222` 启动，且 **`YUANDL_DBSYNC_DB` 指向临时库**
 *（否则 B/G 两段会往真实工作目录的 `myDatabase.db` 里塞/删任务）。
 */

import { existsSync, mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'

const port = process.argv[2] ?? '9222'
const baseUrl = `http://127.0.0.1:${port}`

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
  check(name, Boolean(actual), true)
}
function section(title) {
  console.log(`\n--- ${title} ---`)
}

const targets = await (await fetch(`${baseUrl}/json/list`)).json()
const page = targets.find((t) => t.type === 'page')
if (!page) {
  console.log('❌ 未找到 page 目标（宿主未带 --webview2-debug-port 启动？）')
  process.exit(1)
}
const ws = new WebSocket(page.webSocketDebuggerUrl)
let id = 0
const pending = new Map()
await new Promise((r) => {
  if (ws.readyState === 1) r()
  else ws.onopen = r
})
const send = (m, p) =>
  new Promise((res) => {
    const i = ++id
    pending.set(i, res)
    ws.send(JSON.stringify({ id: i, method: m, params: p }))
  })
ws.onmessage = (e) => {
  const m = JSON.parse(e.data)
  const r = pending.get(m.id)
  if (r) {
    pending.delete(m.id)
    r(m)
  }
}
const ev = async (expr) => {
  const m = await send('Runtime.evaluate', {
    expression: expr,
    awaitPromise: true,
    returnByValue: true,
  })
  if (m.result?.exceptionDetails) {
    throw new Error(
      m.result.exceptionDetails.exception?.description || m.result.exceptionDetails.text,
    )
  }
  return m.result?.result?.value
}
const callNative = async (method, ...args) =>
  JSON.parse(
    await ev(
      `window.chrome.webview.hostObjects.native.${method}(${args
        .map((a) => JSON.stringify(a))
        .join(',')})`,
    ),
  )

/** 轮询等待页面条件成立 */
async function waitFor(expr, timeoutMs = 10000, intervalMs = 200) {
  const deadline = Date.now() + timeoutMs
  while (Date.now() < deadline) {
    if (await ev(expr)) {
      return true
    }
    await new Promise((r) => setTimeout(r, intervalMs))
  }
  return false
}

// 页面侧错误留痕（失败时一并打印，省去再开一轮排查）
await ev(`
  window.__errs = []
  window.addEventListener('error', (e) => window.__errs.push('error: ' + e.message))
  window.addEventListener('unhandledrejection', (e) =>
    window.__errs.push('reject: ' + (e.reason?.message ?? e.reason)),
  )
  'ok'
`)

const statusText = () => ev(`document.querySelector('.status-text')?.textContent.trim() ?? ''`)
const taskNames = () =>
  ev(`Array.from(document.querySelectorAll('.task-item .task-name')).map((n) => n.textContent.trim())`)

/** 按可见文本点击（按钮 / 单选 / 复选） */
function clickText(text) {
  return ev(`
    (() => {
      const nodes = Array.from(
        document.querySelectorAll('.el-button, .el-radio, .el-checkbox'),
      )
      const target = nodes.find((n) => n.textContent.trim() === ${JSON.stringify(text)})
      if (!target) return false
      target.click()
      return true
    })()
  `)
}

/** 点选左侧列表项（整项的 textContent 含名称/描述/时间，故按 .task-name 精确匹配） */
function clickTask(name) {
  return ev(`
    (() => {
      const item = Array.from(document.querySelectorAll('.task-item')).find(
        (n) => (n.querySelector('.task-name')?.textContent ?? '').trim() === ${JSON.stringify(name)},
      )
      if (!item) return false
      item.click()
      return true
    })()
  `)
}

/**
 * 记录状态栏的**每一次**变化。
 *
 * 同步一组动作会连续改写状态栏（`正在同步…` → `同步完成：…` → 进度消息覆盖回 `同步完成`），
 * 后到的消息会盖掉前一条，只读「末次值」会漏判话术是否真的拼对过 —— 故用 MutationObserver 留痕。
 */
async function installStatusLog() {
  return ev(`
    (() => {
      const node = document.querySelector('.status-text')
      if (!node) return false
      window.__statusLog = []
      const record = () => window.__statusLog.push((node.textContent ?? '').trim())
      record()
      window.__statusObserver?.disconnect()
      window.__statusObserver = new MutationObserver(record)
      window.__statusObserver.observe(node, { childList: true, characterData: true, subtree: true })
      return true
    })()
  `)
}

const stamp = Date.now()
const workDir = mkdtempSync(join(tmpdir(), 'dbsync-e2e-'))
const sqliteDb = join(workDir, 'source.db')
const sqliteDbTarget = join(workDir, 'target.db')
const backupDir = join(workDir, 'backup')
writeFileSync(sqliteDb, Buffer.alloc(0))
writeFileSync(sqliteDbTarget, Buffer.alloc(0))

/** 不可达的 MySQL（127.0.0.1:1 立刻 ECONNREFUSED，不会拖到超时） */
const unreachableMySql = {
  name: 'e2e-unreachable',
  databaseType: 0,
  connectionString: '',
  server: '127.0.0.1',
  port: 1,
  database: 'e2e_db',
  username: 'root',
  password: 'root',
  options: {},
  createTime: new Date().toISOString(),
  isEnabled: true,
}

/** 真实可连的 SQLite（临时文件，备份/还原/同步都能真跑） */
function sqliteConfig(name, file = sqliteDb) {
  return {
    name,
    databaseType: 4,
    connectionString: '',
    server: '',
    port: 0,
    database: file,
    username: '',
    password: '',
    options: {},
    createTime: new Date().toISOString(),
    isEnabled: true,
  }
}

function taskConfig(name) {
  return {
    id: 0,
    name,
    description: 'e2e',
    sourceDatabase: sqliteConfig('源数据库'),
    // 源/目标分别指向不同文件：同文件双连接会引入 SQLite 写锁竞争，
    // 与本页要验的行为无关，排除掉以免误报
    targetDatabase: sqliteConfig('目标数据库', sqliteDbTarget),
    syncMode: 0,
    syncContent: 2,
    forceRebuild: false,
    intervalMinutes: 60,
    tables: [],
    excludeTables: [],
    handlePrimaryKeyConflict: true,
    conflictResolutionStrategy: 1,
    useTransaction: true,
    batchSize: 1000,
    isEnabled: true,
    createTime: new Date().toISOString(),
    status: 0,
    isSyncing: false,
  }
}

try {
  // -------------------------------------------------------------------------
  section('A 连接字符串解析')
  // -------------------------------------------------------------------------

  const cases = [
    ['MySQL', 'Server=10.0.0.5;Port=3307;Database=demo;Uid=root;Pwd=root;', 0, '10.0.0.5'],
    ['SQLServer', 'Server=10.0.0.6;Initial Catalog=demo;User Id=sa;Password=P@ss;', 1, '10.0.0.6'],
    ['Oracle', 'Data Source=10.0.0.7:1521/orcl;User Id=system;Password=oracle;', 2, '10.0.0.7'],
    ['PostgreSQL', 'Host=10.0.0.8;Port=5432;Database=demo;Username=postgres;Password=pg;', 3, '10.0.0.8'],
    ['SQLite', `Data Source=${sqliteDb};`, 4, ''],
    ['Access', 'Provider=Microsoft.Jet.OLEDB.4.0;Data Source=C:\\db\\demo.mdb;', 5, ''],
  ]

  for (const [label, connectionString, expectedType, expectedServer] of cases) {
    const parsed = await callNative('DbSyncParseConnectionString', connectionString)
    check(`解析 ${label} 成功`, parsed.ok, true)
    check(`解析 ${label} 类型`, parsed.data?.databaseType, expectedType)
    if (expectedServer) {
      check(`解析 ${label} 服务器`, parsed.data?.config?.server, expectedServer)
    }
  }

  const mySqlParsed = await callNative('DbSyncParseConnectionString', cases[0][1])
  check('MySQL 解析端口', mySqlParsed.data?.config?.port, 3307)
  check('MySQL 解析库名', mySqlParsed.data?.config?.database, 'demo')
  check('MySQL 解析用户名', mySqlParsed.data?.config?.username, 'root')

  // 无特征键 → 落到 MySQL 默认分支（旧版 PasteSql 对垃圾串同样不报错，只填默认值）
  const garbage = await callNative('DbSyncParseConnectionString', 'not a conn string')
  check('垃圾串仍回 ok（默认 MySQL 分支）', garbage.ok, true)
  check('垃圾串识别为 MySQL', garbage.data?.databaseType, 0)

  // -------------------------------------------------------------------------
  section('B 任务清单 CRUD')
  // -------------------------------------------------------------------------

  const seeded = await callNative('DbSyncSaveTask', JSON.stringify(taskConfig(`e2e-task-${stamp}`)))
  check('SaveTask 插入成功', seeded.ok, true)
  checkTrue('SaveTask 回填主键', seeded.data?.id > 0)
  const seededId = seeded.data?.id

  const listed = await callNative('DbSyncListTasks')
  check('ListTasks ok', listed.ok, true)
  checkTrue('ListTasks 含新建任务', listed.data?.tasks?.some((t) => t.id === seededId))
  check(
    'ListTasks 回明文连接配置',
    listed.data?.tasks?.find((t) => t.id === seededId)?.sourceDatabase?.database,
    sqliteDb,
  )

  const renamed = `e2e-task-renamed-${stamp}`
  const saved = await callNative(
    'DbSyncSaveTask',
    JSON.stringify({ ...taskConfig(renamed), id: seededId }),
  )
  check('SaveTask 更新成功', saved.ok, true)
  check('SaveTask 更新主键不变', saved.data?.id, seededId)

  const afterSave = await callNative('DbSyncListTasks')
  check(
    '更新后的名称已落库',
    afterSave.data?.tasks?.find((t) => t.id === seededId)?.name,
    renamed,
  )

  const addDefault = await callNative('DbSyncAddTask')
  check('AddTask ok', addDefault.ok, true)
  check('AddTask 默认名称', addDefault.data?.task?.name, '新同步任务')
  check('AddTask 默认源类型 MySQL', addDefault.data?.task?.sourceDatabase?.databaseType, 0)
  check('AddTask 默认源服务器', addDefault.data?.task?.sourceDatabase?.server, 'localhost')
  check('AddTask 默认端口', addDefault.data?.task?.sourceDatabase?.port, 3306)
  check('AddTask 默认同步内容', addDefault.data?.task?.syncContent, 2)
  check('AddTask 默认间隔', addDefault.data?.task?.intervalMinutes, 60)
  const addedId = addDefault.data?.id

  check('DeleteTask 删除新增任务', (await callNative('DbSyncDeleteTask', String(addedId))).data?.removed, 1)
  check('DeleteTask 删除种子任务', (await callNative('DbSyncDeleteTask', String(seededId))).data?.removed, 1)
  check('DeleteTask 重复删除为 0', (await callNative('DbSyncDeleteTask', String(seededId))).data?.removed, 0)

  const badId = await callNative('DbSyncDeleteTask', 'abc')
  check('DeleteTask 非法 ID 失败', badId.ok, false)
  check('DeleteTask 非法 ID 错误码', badId.code, 'InvalidId')

  const badConfig = await callNative('DbSyncSaveTask', '')
  check('SaveTask 空配置失败', badConfig.ok, false)
  check('SaveTask 空配置错误码', badConfig.code, 'InvalidConfig')

  // -------------------------------------------------------------------------
  section('C 连接测试（事实而非话术）')
  // -------------------------------------------------------------------------

  const down = await callNative('DbSyncTestConnection', JSON.stringify(unreachableMySql))
  check('不可达库回 ok（测试本身成功执行）', down.ok, true)
  check('不可达库 ok=false', down.data?.ok, false)
  check('不可达库 timedOut=false', down.data?.timedOut, false)
  check('未配置超时回兜底 15 秒', down.data?.timeoutSeconds, 15)

  const customTimeout = await callNative(
    'DbSyncTestConnection',
    JSON.stringify({ ...unreachableMySql, connectionTimeout: 3 }),
  )
  check('配置超时原样回传', customTimeout.data?.timeoutSeconds, 3)

  const reachable = await callNative('DbSyncTestConnection', JSON.stringify(sqliteConfig('local')))
  check('可达 SQLite 连接成功', reachable.data?.ok, true)

  const testBadConfig = await callNative('DbSyncTestConnection', '')
  check('TestConnection 空配置失败', testBadConfig.ok, false)
  check('TestConnection 空配置错误码', testBadConfig.code, 'InvalidConfig')

  // -------------------------------------------------------------------------
  section('D 备份 / 还原（SQLite 真实文件）')
  // -------------------------------------------------------------------------

  mkdirSync(backupDir, { recursive: true })
  const backup = await callNative(
    'DbSyncBackup',
    JSON.stringify(sqliteConfig('本地库')),
    backupDir,
  )
  check('Backup ok', backup.ok, true)
  checkTrue('Backup 返回文件路径', typeof backup.data?.filePath === 'string' && backup.data.filePath)
  checkTrue('Backup 文件已落盘', backup.data?.filePath && existsSync(backup.data.filePath))

  const restore = await callNative(
    'DbSyncRestore',
    JSON.stringify(sqliteConfig('本地库')),
    backup.data?.filePath ?? '',
  )
  check('Restore ok', restore.ok, true)
  check('Restore 回 ok:true', restore.data?.ok, true)
  checkTrue('Restore 后库文件仍在', existsSync(sqliteDb))

  const badBackup = await callNative('DbSyncBackup', JSON.stringify(unreachableMySql), backupDir)
  check('Backup 不可达库失败', badBackup.ok, false)
  check('Backup 失败错误码', badBackup.code, 'BackupFailed')

  const badRestore = await callNative(
    'DbSyncRestore',
    JSON.stringify(sqliteConfig('本地库')),
    join(workDir, 'not-exists.sql'),
  )
  check('Restore 缺文件失败', badRestore.ok, false)
  check('Restore 失败错误码', badRestore.code, 'RestoreFailed')

  // -------------------------------------------------------------------------
  section('E 差异对比失败码')
  // -------------------------------------------------------------------------

  const compareDown = await callNative(
    'DbSyncCompare',
    JSON.stringify(unreachableMySql),
    JSON.stringify(unreachableMySql),
  )
  check('源不可达 → 失败', compareDown.ok, false)
  check('源不可达错误码', compareDown.code, 'SourceUnreachable')

  const compareTargetDown = await callNative(
    'DbSyncCompare',
    JSON.stringify(sqliteConfig('源')),
    JSON.stringify(unreachableMySql),
  )
  check('目标不可达 → 失败', compareTargetDown.ok, false)
  check('目标不可达错误码', compareTargetDown.code, 'TargetUnreachable')

  const compareOk = await callNative(
    'DbSyncCompare',
    JSON.stringify(sqliteConfig('源')),
    JSON.stringify(sqliteConfig('目标')),
  )
  check('同结构空库对比成功', compareOk.ok, true)
  checkTrue('对比结果含表差异数组', Array.isArray(compareOk.data?.tableDifferences))
  checkTrue('对比结果含源库信息', typeof compareOk.data?.sourceDatabaseInfo === 'string')

  // -------------------------------------------------------------------------
  section('F 同步回推通道')
  // -------------------------------------------------------------------------

  // 空 SQLite 库 → 0 张表 → 一轮同步立刻完成，全链路确定性可复现
  const syncConfig = { ...taskConfig(`e2e-sync-${stamp}`), id: 1 }
  await ev(`
    window.__dbEvents = []
    window.chrome.webview.addEventListener('message', (e) => {
      const d = e.data
      if (d && typeof d === 'object' && typeof d.name === 'string' && d.name.startsWith('dbsync.')) {
        window.__dbEvents.push(d)
      }
    })
    'ok'
  `)

  const started = await callNative('DbSyncStartSync', JSON.stringify(syncConfig))
  check('StartSync ok', started.ok, true)
  checkTrue('StartSync 回任务 ID', started.data?.taskId > 0)
  const syncTaskId = started.data?.taskId

  await waitFor(`window.__dbEvents.filter((e) => e.name === 'dbsync.completed').length >= 2`, 15000)
  const events = await ev(`window.__dbEvents`)

  const progresses = (events ?? []).filter((e) => e.name === 'dbsync.progress')
  const completeds = (events ?? []).filter((e) => e.name === 'dbsync.completed')
  checkTrue('收到 dbsync.progress', progresses.length > 0)
  checkTrue('收到两轮 dbsync.completed', completeds.length >= 2)
  check('progress 任务 ID 一致', progresses[0]?.payload?.taskId, syncTaskId)
  check('progress 状态=已完成', progresses[progresses.length - 1]?.payload?.status, 2)
  check('progress 消息=同步完成', progresses[progresses.length - 1]?.payload?.message, '同步完成')
  check('progress 总表数=0', progresses[progresses.length - 1]?.payload?.totalTables, 0)

  const roundDone = completeds.find((e) => e.payload?.isComple === false)
  const taskDone = completeds.find((e) => e.payload?.isComple === true)
  checkTrue('存在「单轮结束」回推（isComple=false）', roundDone)
  checkTrue('存在「任务退出」回推（isComple=true）', taskDone)
  check('单轮结束状态=已完成', roundDone?.payload?.status, 2)
  check('任务退出状态恒为已完成', taskDone?.payload?.status, 2)
  check('任务退出消息恒为「任务完成」', taskDone?.payload?.message, '任务完成')

  const stopped = await callNative('DbSyncStopSync', String(syncTaskId))
  check('StopSync ok', stopped.ok, true)

  // -------------------------------------------------------------------------
  section('G 页面接线')
  // -------------------------------------------------------------------------

  // 先释放上一轮可能残留的宿主会话（含仍在跑的孤儿任务 —— 否则其进度回推会串到本页）
  await callNative('DbSyncReset')

  // 清场：只留本段自己造的任务，保证页面加载后列表可预期
  const clean = await callNative('DbSyncListTasks')
  for (const t of clean.data?.tasks ?? []) {
    await callNative('DbSyncDeleteTask', String(t.id))
  }

  const pageTaskName = `e2e-page-${stamp}`
  const created = await callNative('DbSyncSaveTask', JSON.stringify(taskConfig(pageTaskName)))
  check('页面用例任务已建', created.ok, true)

  // 先回根路由再进目标路由：保证组件**重新挂载**（停留在同一 hash 不会触发 onMounted，
  // 会残留上一轮的镜像状态），同时借卸载触发宿主侧 reset
  await ev(`location.hash = '#/'; 'ok'`)
  await new Promise((r) => setTimeout(r, 600))
  await ev(`location.hash = '#/debugging/database-sync'; 'ok'`)
  checkTrue('页面已挂载 .dbsync-page', await waitFor(`!!document.querySelector('.dbsync-page')`))
  checkTrue('任务列表渲染出种子任务', await waitFor(`document.body.innerText.includes('${pageTaskName}')`))
  check('状态栏初始为「就绪」', await statusText(), '就绪')

  checkTrue('点选任务成功', await clickTask(pageTaskName))
  await new Promise((r) => setTimeout(r, 300))
  check(
    '任务名称回填到基本信息',
    await ev(`document.querySelector('.form-row .el-input__inner')?.value ?? ''`),
    pageTaskName,
  )
  checkTrue(
    '进度详情渲染 表进度 0/0',
    await ev(`document.querySelector('.progress-grid')?.innerText.replace(/\\s+/g, '') === '表进度：0/0行进度：0/0当前表：总体进度：0.00%'`),
  )

  checkTrue('状态栏变化留痕已装', await installStatusLog())

  // 页面拼话术：连接测试（源为可达 SQLite）
  checkTrue('点「测试连接」成功', await clickText('测试连接'))
  checkTrue(
    '状态栏回「源数据库 连接成功」',
    await waitFor(`document.querySelector('.status-text')?.textContent.trim() === '源数据库 连接成功'`),
  )

  // 页面拼话术：开始同步（0 张表，立刻完成）
  checkTrue('点「开始同步」成功', await clickText('开始同步'))
  checkTrue(
    '状态栏出现过「同步完成：{名称},时间：…」',
    await waitFor(
      `window.__statusLog.some((s) => /^同步完成：${pageTaskName},时间：\\d{4}-\\d{2}-\\d{2} \\d{2}:\\d{2}:\\d{2}$/.test(s))`,
      20000,
    ),
  )
  checkTrue(
    '同步结束后按钮回到「开始同步」',
    await waitFor(
      `Array.from(document.querySelectorAll('.ops-row .el-button')).some((b) => b.textContent.trim() === '开始同步')`,
    ),
  )
  const finalStatus = await statusText()
  checkTrue('末次状态为「同步完成…」', /^同步完成(：.*)?$/.test(finalStatus))

  if (process.env.DBSYNC_DEBUG) {
    console.log('  [debug] 状态栏留痕:', JSON.stringify(await ev(`window.__statusLog ?? []`)))
    console.log('  [debug] 页面错误:', JSON.stringify(await ev(`window.__errs ?? []`)))
    console.log(
      '  [debug] ops 按钮:',
      JSON.stringify(await ev(`Array.from(document.querySelectorAll('.ops-row .el-button')).map((b) => b.textContent.trim())`)),
    )
    console.log(
      '  [debug] 进度详情:',
      JSON.stringify(await ev(`document.querySelector('.progress-grid')?.innerText`)),
    )
  }

  // 差异对比对话框
  checkTrue('点「对比差异」成功', await clickText('对比差异'))
  checkTrue(
    '差异对话框已弹出',
    await waitFor(`document.querySelector('.el-dialog__title')?.textContent === '数据库差异对比'`),
  )
  const dialogText = await ev(
    `(document.querySelector('.el-dialog')?.innerText ?? '').replace(/\\s+/g, '')`,
  )
  checkTrue('对话框含源库信息行', dialogText.includes('源数据库：'))
  checkTrue('对话框含目标库信息行', dialogText.includes('目标数据库：'))
  checkTrue('对话框含差异统计行', dialogText.includes('差异统计：'))
  checkTrue('对话框含差异树标题', dialogText.includes('数据库差异'))
  checkTrue('点「关闭」成功', await clickText('关闭'))

  // 保存 / 添加 / 删除
  checkTrue('点「保存」成功', await clickText('保存'))
  checkTrue(
    '状态栏回「保存成功」',
    await waitFor(`document.querySelector('.status-text')?.textContent.trim() === '保存成功'`),
  )
  checkTrue('保存后选中项仍在（不丢选中）', (await taskNames()).includes(pageTaskName))
  checkTrue(
    '同步时间已落库并回显（上次同步 yyyy-MM-dd）',
    await ev(
      `/上次同步：\\d{4}-\\d{2}-\\d{2} \\d{2}:\\d{2}:\\d{2}/.test(document.querySelector('.task-time')?.textContent ?? '')`,
    ),
  )

  const beforeAdd = (await taskNames()).length
  checkTrue('点「添加任务」成功', await clickText('添加任务'))
  checkTrue(
    '列表新增一项',
    await waitFor(`document.querySelectorAll('.task-item').length === ${beforeAdd + 1}`),
  )
  checkTrue('新任务默认名为「新同步任务」', (await taskNames()).includes('新同步任务'))

  checkTrue('点「删除」成功', await clickText('删除'))
  checkTrue(
    '列表回到原数量',
    await waitFor(`document.querySelectorAll('.task-item').length === ${beforeAdd}`),
  )

  const reset = await callNative('DbSyncReset')
  check('Reset ok', reset.ok, true)
  check('Reset 回 reset:true', reset.data?.reset, true)

  ws.close()
} catch (e) {
  failures.push(`验证异常：${e.message}`)
  try {
    const statusLog = await ev(`window.__statusLog ?? []`)
    const errs = await ev(`window.__errs ?? []`)
    failures.push(`  状态栏留痕：${JSON.stringify(statusLog)}`)
    failures.push(`  页面错误：${JSON.stringify(errs)}`)
  } catch {
    /* 页面已不可达则跳过诊断 */
  }
} finally {
  try {
    rmSync(workDir, { recursive: true, force: true })
  } catch {
    /* 临时目录清理失败不影响结论 */
  }
}

console.log('\n=== 结论 ===')
if (failures.length === 0) {
  console.log(`\n✅ 数据库同步验证通过（${passed} 项）\n`)
  process.exit(0)
}
console.log(`\n❌ ${passed} 项通过，${failures.length} 项失败\n`)
for (const item of failures) console.log(`  • ${item}`)
console.log('')
process.exit(1)
