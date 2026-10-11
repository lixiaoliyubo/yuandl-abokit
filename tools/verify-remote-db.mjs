/**
 * 远程数据库冒烟 —— 验证 README §6.47 的 D2 决策落地
 * ----------------------------------------------------------------------------
 * 目标：证明宿主的**默认**连接（`appsettings.json` → 远程 TiDB）真的能用，
 * 而不是只有 e2e 的临时 SQLite 覆盖模式能跑。
 *
 * 覆盖：
 *   A. 连通（只读）
 *      1. `PostgresProxy` 直连 —— `native.PortProxyList` 返回 ok:true（远程表存在但 0 行）；
 *      2. `native.DbSyncListTasks` 返回 ok:true 且能读出**远程已有**的任务（1 行），
 *         证明历史数据可读、AES 解密链路通。
 *   B. 通用表数据层（只读部分）
 *      3. `DataList` 读 `CheckedItem`（131 行、`FilterType` 全为 1）与 `Bookmark_Info`（597 行）
 *         —— 表的白名单、camelCase 契约与远程真实数据对得上；
 *      4. 未登记表名回 `UnknownTable`（白名单是真的在拦）。
 *   C. DES 桥接（只读）
 *      5. `DesDecryptMany` 解出的 RDP 主机名是**可读文本**而非 base64 垃圾；
 *      6. `DesEncryptMany(DesDecryptMany(x)) === x` —— 与**旧实现写入的存量密文**来回一致，
 *         即新 `EncodeHelper` 与旧实现互操作（这是比合成向量更强的证据）。
 *   D. 写入往返（**只碰 `Color_Info`** —— 探测时该表 0 行，不触碰任何用户历史数据）
 *      7. `DataInsert` → 自增主键 > 0；
 *      8. `DataUpdate` **只提交一列**时另一列不被清空（PATCH 语义；这正是
 *         `Updateable(entity)` 一把梭会踩的坑：未提交的列会以 CLR 默认值落库）；
 *      9. `DataDeleteMany` 清理干净、行数回到操作前。
 *
 * 🔴 除 D 段的 `Color_Info` 自建自删之外全程只读；不触碰书签/剪贴板/RDP/过滤目录等
 * 任何用户数据。D 段用 `try/finally` 保证异常路径也会清理。
 *
 * 运行：
 *   1) 用**默认配置**启动宿主（**不要**带 YUANDL_PORTPROXY_DB / YUANDL_DBSYNC_DB 覆盖，
 *      否则会落到临时 SQLite 而不是远程库）：
 *        ./Yuandl.DevTools.exe --webview2-debug-port=9222
 *   2) node tools/verify-remote-db.mjs 9222
 *
 * 因此本脚本**不并入** `test-all.mjs` 的常规批次（那一批带有临时库覆盖）。
 */

const port = process.argv[2] ?? '9222'

let passed = 0
const failures = []
function check(name, actual, expected) {
  if (actual === expected) {
    passed += 1
    console.log(`  ✓ ${name}`)
  } else {
    failures.push(`${name}\n     期望: ${JSON.stringify(expected)}\n     实际: ${JSON.stringify(actual)}`)
    console.log(`  ✗ ${name}\n     期望: ${JSON.stringify(expected)}\n     实际: ${JSON.stringify(actual)}`)
  }
}

const targets = await (await fetch(`http://127.0.0.1:${port}/json/list`)).json()
const page = targets.find((t) => t.type === 'page')
if (!page) {
  console.error('未找到 page 目标（宿主是否已用 --webview2-debug-port 启动？）')
  process.exit(1)
}

const socket = new WebSocket(page.webSocketDebuggerUrl)
const pending = new Map()
let nextId = 0
socket.addEventListener('message', (event) => {
  const message = JSON.parse(event.data)
  const resolver = pending.get(message.id)
  if (resolver) {
    pending.delete(message.id)
    resolver(message)
  }
})
await new Promise((resolve) => socket.addEventListener('open', resolve))

function send(method, params) {
  return new Promise((resolve) => {
    const id = ++nextId
    pending.set(id, resolve)
    socket.send(JSON.stringify({ id, method, params }))
  })
}

async function evaluate(expression) {
  const message = await send('Runtime.evaluate', {
    expression,
    awaitPromise: true,
    returnByValue: true,
  })
  const details = message.result?.exceptionDetails
  if (details) {
    throw new Error(details.exception?.description ?? details.text)
  }
  return message.result?.result?.value
}

/** 调宿主方法并解析统一契约 BridgeResult。 */
async function hostCall(method, ...args) {
  const literal = args.map((a) => JSON.stringify(a)).join(', ')
  const raw = await evaluate(
    `(async () => { const r = await chrome.webview.hostObjects.native.${method}(${literal}); return r })()`,
  )
  try {
    return JSON.parse(raw)
  } catch {
    return { ok: false, code: 'Unparsable', message: String(raw) }
  }
}

console.log('\n=== A 远程库连通（默认配置） ===')

const list = await hostCall('PortProxyList')
check('PortProxyList ok', list.ok, true)
check('PortProxyList 无 code', list.code ?? null, null)
check('PortProxyList 返回数组', Array.isArray(list.data?.rules), true)
console.log(`    远程 PortProxy 现有规则数：${list.data?.rules?.length ?? '未知'}`)

const tasks = await hostCall('DbSyncListTasks')
check('DbSyncListTasks ok', tasks.ok, true)
check('DbSyncListTasks 返回数组', Array.isArray(tasks.data?.tasks), true)
const remoteTasks = tasks.data?.tasks ?? []
check('远程已有历史任务（1 行）', remoteTasks.length, 1)
if (remoteTasks.length > 0) {
  const t = remoteTasks[0]
  check('任务读数成功且已解密（有名称）', typeof t.name === 'string' && t.name.length > 0, true)
  console.log(`    远程任务名：${t.name}`)
  console.log(`    源库类型值：${t.sourceDatabase?.databaseType ?? t.sourceDatabase?.DatabaseType ?? '未知'}`)
}

console.log('\n=== B 通用表数据层（只读） ===')

const checked = await hostCall('DataList', 'CheckedItem')
check('CheckedItem 列表 ok', checked.ok, true)
const checkedRows = checked.data?.rows ?? []
check('CheckedItem 131 行（旧 FilterDir 默认数组）', checkedRows.length, 131)
check('CheckedItem 全为 FilterType=1（FilterDir）', checkedRows.every((r) => r.filterType === 1), true)
check(
  'CheckedItem 首行为 C:\\Windows（与旧数组同序）',
  checkedRows[0]?.value ?? null,
  'C:\\Windows',
)

const bookmarks = await hostCall('DataList', 'Bookmark_Info')
const bookmarkRows = bookmarks.data?.rows ?? []
check('Bookmark_Info 597 行', bookmarkRows.length, 597)
check(
  'Bookmark_Info camelCase 契约（有 name/url/categoryId）',
  bookmarkRows.length > 0 &&
    bookmarkRows.every(
      (r) => typeof r.name === 'string' && typeof r.url === 'string' && typeof r.categoryId === 'number',
    ),
  true,
)

const unknown = await hostCall('DataList', 'SqliteMaster')
check('未登记表名被白名单拦下', unknown.ok, false)
check('未登记表名 code = UnknownTable', unknown.code ?? null, 'UnknownTable')

console.log('\n=== C DES 桥接（只读，含与存量密文互操作） ===')

const rdp = await hostCall('DataList', 'RdpConnection_Info')
const rdpRows = rdp.data?.rows ?? []
check('RdpConnection_Info 4 行', rdpRows.length, 4)
check('Host 列在库里是密文（非明文主机名）', /^[A-Za-z0-9+/=]+$/.test(rdpRows[0]?.host ?? ''), true)

const plainHosts = (await hostCall('DesDecryptMany', JSON.stringify(rdpRows.map((r) => r.host)))).data
  ?.values
check('DesDecryptMany 返回等长数组', plainHosts?.length, rdpRows.length)
check(
  '解密结果像主机名（可打印、无控制字符）',
  (plainHosts ?? []).every((h) => typeof h === 'string' && h.length > 0 && !/[\u0000-\u001f]/.test(h)),
  true,
)
console.log(`    解出的主机名：${(plainHosts ?? []).join(' / ')}`)

const reEncrypted = (await hostCall('DesEncryptMany', JSON.stringify(plainHosts ?? []))).data?.values
check(
  '重新加密 == 库中原密文（新 EncodeHelper 与旧实现互操作）',
  JSON.stringify(reEncrypted),
  JSON.stringify(rdpRows.map((r) => r.host)),
)

console.log('\n=== D 写入往返（仅 Color_Info，自建自删） ===')

const colorBefore = (await hostCall('DataList', 'Color_Info')).data?.rows?.length ?? -1
let createdId = 0
try {
  const inserted = await hostCall('DataInsert', 'Color_Info', JSON.stringify({ colorCode: '#010203', createTime: '2000-01-02T03:04:05' }))
  createdId = inserted.data?.id ?? 0
  check('DataInsert 返回自增主键', createdId > 0, true)

  // 🔴 PATCH 语义：只提交 isChecked 之外的一列，未提交的列必须保持库中原值
  const updated = await hostCall('DataUpdate', 'Color_Info', JSON.stringify({ id: createdId, colorCode: '#0A0B0C' }))
  check('DataUpdate 影响 1 行', updated.data?.affected ?? 0, 1)

  const afterRows = (await hostCall('DataList', 'Color_Info')).data?.rows ?? []
  const row = afterRows.find((r) => r.id === createdId)
  check('更新后的列已生效', row?.colorCode ?? null, '#0A0B0C')
  check(
    '未提交的 CreateTime 未被清空（PATCH 而非整行覆盖）',
    row?.createTime ?? null,
    '2000-01-02T03:04:05',
  )
} finally {
  if (createdId > 0) {
    const removed = await hostCall('DataDeleteMany', 'Color_Info', String(createdId))
    check('DataDeleteMany 清理成功', removed.data?.removed ?? 0, 1)
  }
}

const colorAfter = (await hostCall('DataList', 'Color_Info')).data?.rows?.length ?? -1
check('Color_Info 行数回到操作前', colorAfter, colorBefore)

console.log('\n=== 结论 ===')
if (failures.length === 0) {
  console.log(`\n✅ 远程数据库连通冒烟通过（${passed} 项）\n`)
  socket.close()
  process.exit(0)
}

console.log(`\n❌ ${failures.length} 项失败：\n`)
for (const f of failures) console.log(`  · ${f}`)
socket.close()
process.exit(1)
