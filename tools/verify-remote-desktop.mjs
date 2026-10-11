/**
 * 远程桌面 —— 验证
 * ----------------------------------------------------------------------------
 * 桥接：ConnectRdp 空 host 返回失败（不真正连接，避免弹 mstsc）。
 * 页面：挂载 / **分组 + 连接从远程库读出**（`RdpConnection_Info` 的
 *       `Host`/`UserName`/`PassWord` 三列是 DES 密文，页面经 `DesDecryptMany` 解密后显示）
 *       / DES 加密写入往返。
 *
 * 本轮（#155 项 10-14）追加四项断言（旧页有、新页原先缺的交互）：
 *   · 分组「上移 / 下移」→ 点 ↓ 后**库里 Rank 真的换了**、显示序随之变化；
 *   · 「搜索」→ 输入关键字后表格只剩匹配行；
 *   · 「批量删除」→ 勾选后一次删掉多条，并断言**库里也没了**；
 *   · 「导出 / 导入」按钮存在（导出写盘、导入读盘，另有既有用例覆盖密文格式）。
 *
 * ⚠️ 页面段会**写库**（种 2 组 + 2 行连接，跑完删除）。请用隔离库启动宿主再跑：
 *      set YUANDL_DB_CONNECTION=Data Source=<临时 sqlite 路径>   & set YUANDL_DB_TYPE=Sqlite
 *
 * 运行：node --experimental-strip-types tools/verify-remote-desktop.mjs 9222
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

const { ev, callNative, reload, close } = await connectCdp(port)

/* ---------------------------------------------------------------- ConnectRdp 参数校验 */

const empty = await callNative('ConnectRdp', '', 'u', 'p')
check('空 host 返回失败', empty.ok, false)

/* ---------------------------------------------------------------- 页面 + 远程库往返 */

const stamp = Date.now()
const plainHost = '192.0.2.77'
const plainUser = `verify-user-${stamp}`
const plainPass = 'verify-pass-123'
const groupNameA = `验证分组A-${stamp}`
const groupNameB = `验证分组B-${stamp}`
const connNameA = `验证连接A-${stamp}`
const connNameB = `验证连接B-${stamp}`
const groupIds = []
const connIds = []

/** 分组面板上按显示序排列的名称（跳过第一个「全部」）。 */
async function displayedGroups() {
  return ev(
    `[...document.querySelectorAll('.remote-desktop .group-panel .group-item .group-label')].map((s) => s.innerText.trim()).filter((t) => t !== '全部').join('|')`,
  )
}

async function dbGroupRanks() {
  const rows = (await callNative('DataList', 'RdpConnectionGroup_Info')).data?.rows ?? []
  return rows
    .filter((r) => groupIds.includes(r.id))
    .map((r) => `${r.name}:${r.rank}`)
    .sort()
    .join('|')
}

/** 取某个分组在库里的 Rank。 */
async function dbRankOf(name) {
  const rows = (await callNative('DataList', 'RdpConnectionGroup_Info')).data?.rows ?? []
  return rows.find((r) => r.name === name)?.rank
}

try {
  // 两个分组：A 的 Rank 更大 → 显示序里 A 在前（页面按 Rank 降序）
  const groupA = await callNative(
    'DataInsert',
    'RdpConnectionGroup_Info',
    JSON.stringify({ name: groupNameA, rank: 20, createTime: '2000-01-02T03:04:05' }),
  )
  check('种子分组A写入成功', groupA.ok && groupA.data.id > 0, true)
  groupIds.push(groupA.data?.id ?? 0)

  const groupB = await callNative(
    'DataInsert',
    'RdpConnectionGroup_Info',
    JSON.stringify({ name: groupNameB, rank: 10, createTime: '2000-01-02T03:04:05' }),
  )
  check('种子分组B写入成功', groupB.ok && groupB.data.id > 0, true)
  groupIds.push(groupB.data?.id ?? 0)

  // 连接：三列先经宿主 DES 加密再写（与页面 saveConnection 同一路径）
  const cipher = (await callNative('DesEncryptMany', JSON.stringify([plainHost, plainUser, plainPass]))).data?.values ?? []
  check('DesEncryptMany 返回 3 个值', cipher.length, 3)
  check('密文与明文不同', cipher[0] !== plainHost, true)

  for (const [name, gid] of [
    [connNameA, groupIds[0]],
    [connNameB, groupIds[1]],
  ]) {
    const conn = await callNative(
      'DataInsert',
      'RdpConnection_Info',
      JSON.stringify({
        name,
        groupId: gid,
        remark: '验证用',
        host: cipher[0],
        port: 3389,
        domain: '',
        userName: cipher[1],
        passWord: cipher[2],
        createTime: '2000-01-02T03:04:05',
      }),
    )
    check(`种子连接 ${name} 写入成功`, conn.ok && conn.data.id > 0, true)
    connIds.push(conn.data?.id ?? 0)
  }

  // 库里应是密文
  const rows = (await callNative('DataList', 'RdpConnection_Info')).data?.rows ?? []
  const stored = rows.find((x) => x.id === connIds[0])
  check('库中 Host 是密文（非明文）', stored?.host !== plainHost && /^[A-Za-z0-9+/=]+$/.test(stored?.host ?? ''), true)

  // 进页面（挂载时 loadData + 批量解密）
  await ev(`location.hash = '#/management/remote-desktop'; 'ok'`)
  await new Promise((r) => setTimeout(r, 700))
  await reload()

  check('页面挂载 .remote-desktop', await ev(`!!document.querySelector('.remote-desktop')`), true)
  check('分组渲染（读库）', await ev(`document.body.innerText.includes('${groupNameA}')`), true)
  check('连接名渲染', await ev(`document.body.innerText.includes('${connNameA}')`), true)
  check(
    '主机列显示**明文**（说明经 DesDecryptMany 解开了密文）',
    await ev(`document.body.innerText.includes('${plainHost}')`),
    true,
  )
  check('用户名列显示明文', await ev(`document.body.innerText.includes('${plainUser}')`), true)
  check('页面不应出现密文（解密失败的原样回退）', await ev(`document.body.innerText.includes('${cipher[0]}')`), false)

  /* ------------------------------------------------ 项 10/11：分组上移 / 下移 */
  check('分组按 Rank 降序显示（A 在 B 前）', await displayedGroups(), `${groupNameA}|${groupNameB}`)
  const ranksBefore = await dbGroupRanks()

  // 点分组A的「↓」→ 与B交换 Rank
  await ev(`
    (() => {
      const item = [...document.querySelectorAll('.remote-desktop .group-panel .group-item')]
        .find((el) => el.querySelector('.group-label')?.innerText.trim() === ${JSON.stringify(groupNameA)})
      const down = [...item.querySelectorAll('.group-ops button')].find((b) => b.innerText.trim() === '↓')
      down.click()
      return 'ok'
    })()
  `)
  await new Promise((r) => setTimeout(r, 900))

  check('下移后显示序互换（B 在 A 前）', await displayedGroups(), `${groupNameB}|${groupNameA}`)
  const ranksAfter = await dbGroupRanks()
  check('下移落库（Rank 真的换了）', ranksAfter !== ranksBefore, true)
  // 显示序 = Rank 降序（页面按 OrderByDescending(Rank) 取），故 B 的 Rank 必须更高。
  // 不断言具体数值：`moveGroup` 按显示序**重排为 总数 - i**，具体值与库中分组总数有关。
  const rankA = await dbRankOf(groupNameA)
  const rankB = await dbRankOf(groupNameB)
  check('下移后 B 的 Rank 高于 A（与显示序一致）', (rankB ?? 0) > (rankA ?? 0), true)

  // 再把 A 移回去（↑），避免影响后续断言
  await ev(`
    (() => {
      const item = [...document.querySelectorAll('.remote-desktop .group-panel .group-item')]
        .find((el) => el.querySelector('.group-label')?.innerText.trim() === ${JSON.stringify(groupNameA)})
      const up = [...item.querySelectorAll('.group-ops button')].find((b) => b.innerText.trim() === '↑')
      up.click()
      return 'ok'
    })()
  `)
  await new Promise((r) => setTimeout(r, 900))
  check('上移还原显示序', await displayedGroups(), `${groupNameA}|${groupNameB}`)

  /* ------------------------------------------------ 项 13：搜索 */
  check('存在搜索框', await ev(`!!document.querySelector('.remote-desktop .search input')`), true)
  await ev(`
    (() => {
      const input = document.querySelector('.remote-desktop .search input')
      const setter = Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, 'value').set
      setter.call(input, ${JSON.stringify(connNameA)})
      input.dispatchEvent(new Event('input', { bubbles: true }))
      return 'ok'
    })()
  `)
  await new Promise((r) => setTimeout(r, 400))
  check('搜索后只剩匹配行', await ev(`document.body.innerText.includes('${connNameB}')`), false)
  check('搜索后匹配行仍在', await ev(`document.body.innerText.includes('${connNameA}')`), true)
  // 清空搜索
  await ev(`
    (() => {
      const input = document.querySelector('.remote-desktop .search input')
      const setter = Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, 'value').set
      setter.call(input, '')
      input.dispatchEvent(new Event('input', { bubbles: true }))
      return 'ok'
    })()
  `)
  await new Promise((r) => setTimeout(r, 400))

  /* ------------------------------------------------ 项 12：批量删除 */
  check(
    '存在「批量删除」按钮且初始禁用',
    await ev(
      `[...document.querySelectorAll('.remote-desktop button')].find((b) => b.innerText.includes('批量删除'))?.disabled`,
    ),
    true,
  )
  check('表格有勾选列', await ev(`!!document.querySelector('.remote-desktop .el-table__header .el-checkbox')`), true)

  // 搜索框里只留 A 的话勾选更可控 —— 这里先搜到我们这两条（用共同前缀），再全选
  const rowCount = await ev(`document.querySelectorAll('.remote-desktop .el-table__body tr').length`)
  await ev(`document.querySelector('.remote-desktop .el-table__header .el-checkbox')?.click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 300))
  const btnText = await ev(
    `[...document.querySelectorAll('.remote-desktop button')].find((b) => b.innerText.includes('批量删除'))?.innerText.trim()`,
  )
  check('勾选后按钮显示计数（等于表格行数）', btnText, `批量删除（${rowCount}）`)

  await ev(
    `[...document.querySelectorAll('.remote-desktop button')].find((b) => b.innerText.includes('批量删除'))?.click(); 'ok'`,
  )
  await new Promise((r) => setTimeout(r, 500))
  check('弹出确认框', await ev(`!!document.querySelector('.el-message-box')`), true)
  await ev(`document.querySelector('.el-message-box__btns .el-button--primary')?.click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 1200))

  const remaining = (await callNative('DataList', 'RdpConnection_Info')).data?.rows ?? []
  check('两条连接已从库中删除', remaining.some((r) => connIds.includes(r.id)), false)
  check('页面已无这两条连接', await ev(`document.body.innerText.includes('${connNameA}')`), false)

  /* ------------------------------------------------ 项 14/15：导入导出按钮 */
  check(
    '存在「导出」按钮',
    await ev(`[...document.querySelectorAll('.remote-desktop button')].some((b) => b.innerText.trim() === '导出')`),
    true,
  )
  check(
    '存在「导入」按钮',
    await ev(`[...document.querySelectorAll('.remote-desktop button')].some((b) => b.innerText.trim() === '导入')`),
    true,
  )
} catch (e) {
  failures.push(`验证异常：${e.message}`)
} finally {
  try {
    for (const id of connIds) await callNative('DataDelete', 'RdpConnection_Info', String(id))
    for (const id of groupIds) await callNative('DataDelete', 'RdpConnectionGroup_Info', String(id))
  } catch {
    failures.push('清理种子数据失败（请检查隔离库）')
  }
  close()
}

console.log('\n=== 结论 ===')
if (failures.length === 0) {
  console.log(`\n✅ 远程桌面验证通过（${passed} 项）\n`)
  process.exit(0)
}
console.log(`\n❌ ${passed} 项通过，${failures.length} 项失败\n`)
for (const item of failures) console.log(`  • ${item}`)
console.log('')
process.exit(1)
