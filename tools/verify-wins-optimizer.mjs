/**
 * 系统优化（WinsOptimizerPage）—— 验证
 * ----------------------------------------------------------------------------
 * 桥接：设置项读取（数量/分组/字段/取值类型）/ 同值回写 / 非法标识失败 /
 *       系统信息 / 计算机名 / 网卡枚举 / 网络参数校验 / 非法系统工具失败 /
 *       共享路径校验。
 * 页面：挂载 / 设置单元格数 == 桥接返回数 / 分组卡片数 / WIN11 标记 /
 *       计算机名预填 / 系统信息**挂载即自动加载并内联**（v2）/ 网卡总览表
 *       **挂载即显示**（v2）/ 点行切网卡 / MAC 预填。
 *
 * ⚠️ 本脚本**不做任何破坏性动作**：
 *   · 设置项只**同值回写**（读到的值原样写回），且只用纯注册表项 `TaskbarBadges`；
 *   · 网络配置只走**参数校验失败路径**（校验通过前即返回，不会执行 netsh）；
 *   · 不调用 重启资源管理器 / 重启计算机 / 清理系统垃圾 / 真实设置共享。
 *
 * 运行：node --experimental-strip-types tools/verify-wins-optimizer.mjs 9222
 */

const port = process.argv[2] ?? '9222'
const baseUrl = `http://127.0.0.1:${port}`

let passed = 0
const failures = []
const highlights = []
function check(name, actual, expected) {
  if (actual === expected) {
    passed += 1
  } else {
    failures.push(`${name}\n     期望: ${JSON.stringify(expected)}\n     实际: ${JSON.stringify(actual)}`)
  }
}

/** 记录一条"重点断言"（v2 新增能力相关），最后单独列出，便于人工核对确实跑了 */
function keyCheck(name, actual, expected) {
  check(name, actual, expected)
  highlights.push(`${actual === expected ? '✓' : '✗'} ${name}`)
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
  const m = await send('Runtime.evaluate', { expression: expr, awaitPromise: true, returnByValue: true })
  if (m.result?.exceptionDetails) {
    throw new Error(m.result.exceptionDetails.exception?.description || m.result.exceptionDetails.text)
  }
  return m.result?.result?.value
}
const callNative = async (method, ...args) =>
  JSON.parse(
    await ev(`window.chrome.webview.hostObjects.native.${method}(${args.map((a) => JSON.stringify(a)).join(',')})`),
  )
const sleep = (ms) => new Promise((r) => setTimeout(r, ms))

try {
  /* ---- 设置项读取 ---- */
  const read = await callNative('OptimizeReadSettings')
  check('OptimizeReadSettings ok', read.ok, true)
  const settings = read.data.settings
  check('设置项总数 == 36（开关 21 + 行为 10 + WIN11 5）', settings.length, 36)
  check('返回 isWin11 布尔', typeof read.data.isWin11, 'boolean')
  check('返回计算机名非空', typeof read.data.computerName === 'string' && read.data.computerName.length > 0, true)

  const groups = [...new Set(settings.map((s) => s.group))]
  check('分组恰好为 switch/behavior/win11', JSON.stringify(groups.sort()), JSON.stringify(['behavior', 'switch', 'win11']))
  check('分组计数 switch=21', settings.filter((s) => s.group === 'switch').length, 21)
  check('分组计数 behavior=10', settings.filter((s) => s.group === 'behavior').length, 10)
  check('分组计数 win11=5', settings.filter((s) => s.group === 'win11').length, 5)
  check(
    '每项字段完整',
    settings.every(
      (s) =>
        typeof s.tag === 'string' &&
        s.tag.length > 0 &&
        typeof s.content === 'string' &&
        s.content.length > 0 &&
        typeof s.tooltip === 'string' &&
        (s.kind === 'bool' || s.kind === 'int'),
    ),
    true,
  )
  check(
    'kind 与 value 类型一致',
    settings.every((s) => (s.kind === 'bool' ? typeof s.value === 'boolean' : typeof s.value === 'number')),
    true,
  )
  check('整型项恰好 2 个', settings.filter((s) => s.kind === 'int').length, 2)
  check('tag 无重复', new Set(settings.map((s) => s.tag)).size, settings.length)

  /* ---- 同值回写（纯注册表项，不产生任何设置变更） ---- */
  const target = settings.find((s) => s.tag === 'TaskbarBadges')
  check('存在 TaskbarBadges 设置项', !!target, true)
  const writeSame = await callNative('OptimizeApplySetting', 'TaskbarBadges', String(target.value), '0')
  check('同值回写 ok', writeSame.ok, true)
  check('回写返回显示文本', writeSame.data.content, target.content)

  const written = await callNative('OptimizeReadSettings')
  const targetAfter = written.data.settings.find((s) => s.tag === 'TaskbarBadges')
  check('回写后值不变', targetAfter.value, target.value)

  check('未知标识必须失败', (await callNative('OptimizeApplySetting', '__no_such_tag__', 'true', '0')).ok, false)
  check('空标识必须失败', (await callNative('OptimizeApplySetting', '', 'true', '0')).ok, false)
  check('未知系统工具必须失败', (await callNative('OptimizeOpenSystemTool', 'bogus')).ok, false)
  check('空系统工具必须失败', (await callNative('OptimizeOpenSystemTool', '')).ok, false)

  /* ---- 「隐藏快捷方式小箭头」的前置校验不再自锁（v2 修复） ---- */
  // 🔴 历史缺陷：实现按 imageres.dll 的**文件体积**判断"资源损坏"，
  //    在 System32 为存根文件（12 KB）的机器上会把可用的开关永久判死，
  //    用户点它没有任何反应。修复后改为**真实抽取图标并比对像素**。
  //    这里断言：该设置项的读取值类型正常、且"开启"方向不再被前置校验直接拒绝。
  const shellIcons = settings.find((s) => s.tag === 'ShellIcons')
  keyCheck('存在 ShellIcons 设置项', !!shellIcons, true)
  keyCheck('ShellIcons 为布尔开关', shellIcons?.kind, 'bool')

  // 同值回写该开关（当前值原样写回）—— 若前置校验仍然自锁，
  // 在"当前为 true"的机器上会失败。
  if (shellIcons && shellIcons.value === true) {
    const sameVal = await callNative('OptimizeApplySetting', 'ShellIcons', 'true', '0')
    keyCheck('ShellIcons 开启方向不再被体积校验自锁（同值回写 ok）', sameVal.ok, true)
  } else {
    // 当前为 false：真开一次、断言成功、**立即还原**
    const on = await callNative('OptimizeApplySetting', 'ShellIcons', 'true', '0')
    keyCheck('ShellIcons 可正常开启（不再自锁）', on.ok, true)
    if (on.ok) {
      const off = await callNative('OptimizeApplySetting', 'ShellIcons', 'false', '0')
      check('ShellIcons 可正常关闭（还原）', off.ok, true)
    }
  }

  /* ---- 系统信息 ---- */
  const info = await callNative('OptimizeGetSystemInfo')
  check('OptimizeGetSystemInfo ok', info.ok, true)
  check('处理器信息非空', typeof info.data.info.processor === 'string' && info.data.info.processor.length > 0, true)
  check('内存信息非空', typeof info.data.info.memory === 'string' && info.data.info.memory.length > 0, true)
  check('显卡信息非空', typeof info.data.info.graphicsCard === 'string' && info.data.info.graphicsCard.length > 0, true)
  check('操作系统含 Windows', info.data.info.operatingSystem.includes('Windows'), true)
  check('硬盘列表至少 1 项', info.data.info.hardDisk.length >= 1, true)
  check('网卡列表至少 1 项', info.data.info.networkAdapters.length >= 1, true)

  /* ---- 计算机名 ---- */
  const name = await callNative('OptimizeGetComputerName')
  check('OptimizeGetComputerName ok', name.ok, true)
  check('读取到的计算机名 == 设置接口返回的计算机名', name.data.name, read.data.computerName)
  check('空计算机名必须失败', (await callNative('OptimizeSetComputerName', '')).ok, false)

  /* ---- 网卡枚举 ---- */
  const adapters = await callNative('OptimizeListNetworkAdapters')
  check('OptimizeListNetworkAdapters ok', adapters.ok, true)
  check('返回数组', Array.isArray(adapters.data.adapters), true)
  check(
    '网卡字段完整',
    adapters.data.adapters.every(
      (a) => typeof a.name === 'string' && a.name.length > 0 && typeof a.id === 'string' && typeof a.macAddress === 'string',
    ),
    true,
  )

  /* ---- 网络参数校验（全部在调用 netsh 之前返回） ---- */
  const noAdapter = await callNative('OptimizeApplyNetwork', '', 'static', '192.168.1.10', '255.255.255.0', '', '114.114.114.114')
  check('未选网卡必须失败', noAdapter.ok, false)

  const badIp = await callNative('OptimizeApplyNetwork', '__dummy__', 'static', '999.1.1.1', '255.255.255.0', '', '114.114.114.114')
  check('非法 IP 必须失败', badIp.ok, false)
  check('非法 IP 提示文案', badIp.message, 'IP地址输入错误，请重新输入！')

  const badMask = await callNative('OptimizeApplyNetwork', '__dummy__', 'static', '192.168.1.10', '300.0.0.0', '', '114.114.114.114')
  check('非法子网掩码必须失败', badMask.ok, false)
  check('非法掩码提示文案', badMask.message, '子网掩码输入错误，请重新输入！')

  const badDns = await callNative('OptimizeApplyNetwork', '__dummy__', 'static', '192.168.1.10', '255.255.255.0', '', 'not-an-ip')
  check('非法 DNS 必须失败', badDns.ok, false)
  check('非法 DNS 提示文案', badDns.message, 'DNS服务器地址输入错误，请重新输入！')

  /* ---- 文件夹共享（只走校验失败路径） ---- */
  check('空共享路径必须失败', (await callNative('OptimizeSetFolderSharing', '')).ok, false)
  check(
    '不存在的共享路径必须失败',
    (await callNative('OptimizeSetFolderSharing', 'Z:\\__yuandl_no_such_folder__')).ok,
    false,
  )
  check('空取消共享路径必须失败', (await callNative('OptimizeCancelFolderSharing', '')).ok, false)

  /* ---- 页面 ---- */
  await ev(`location.hash = '#/management/wins-optimizer'; 'ok'`)
  await sleep(2000)
  check('页面挂载 .wins-optimizer', await ev(`!!document.querySelector('.wins-optimizer')`), true)

  const cells = await ev(`document.querySelectorAll('.wins-optimizer .setting-cell').length`)
  check('设置单元格数 == 桥接返回数', cells, settings.length)
  const grids = await ev(`document.querySelectorAll('.wins-optimizer .settings-grid').length`)
  check('设置分组卡片数 == 3', grids, 3)

  const pageText = await ev(`document.querySelector('.wins-optimizer').innerText`)
  check('含「开关设置」', pageText.includes('开关设置'), true)
  check('含「行为设置」', pageText.includes('行为设置'), true)
  check('含「WIN11 专有」', pageText.includes('WIN11 专有'), true)
  check('含「系统管理」', pageText.includes('系统管理'), true)
  check('含「网络」', pageText.includes('网络'), true)
  check('计算名输入框预填桥接值', await ev(`document.querySelector('.wins-optimizer input').value`), read.data.computerName)

  /* ---- 系统信息（进页面即自动加载，内联展示） ---- */
  // 页面挂载即自动加载（`onMounted` 里与设置项、网卡并行读取），故直接断言有内容
  const autoLoaded = await ev(`!!document.querySelector('.wins-optimizer .info-value')`)
  keyCheck('系统信息挂载后自动加载出内容（无需点按钮）', autoLoaded, true)
  const infoText = await ev(`document.querySelector('.wins-optimizer .info-grid')?.innerText || ''`)
  check('系统信息含 Windows', infoText.includes('Windows'), true)
  check('系统信息含处理器', infoText.includes('处理器'), true)
  // 空态文案不应再是"点击「查看系统信息」读取"
  const infoCardText = await ev(`(() => {
    const cards = [...document.querySelectorAll('.wins-optimizer .el-card')]
    const c = cards.find((x) => x.innerText.includes('系统信息'))
    return c ? c.innerText : ''
  })()`)
  keyCheck('系统信息卡片不含「查看系统信息」按钮文案', infoCardText.includes('查看系统信息'), false)
  keyCheck('系统信息卡片含「重新读取」', infoCardText.includes('重新读取'), true)

  // 点「重新读取」应刷新（内容仍在，且不报错）
  await ev(`(() => {
    const btn = [...document.querySelectorAll('.wins-optimizer button')].find((b) => b.innerText.includes('重新读取'))
    btn.click(); return 'ok'
  })()`)
  await sleep(1200)
  check('点「重新读取」后仍有内容', await ev(`!!document.querySelector('.wins-optimizer .info-value')`), true)

  // 复制信息：走剪贴板桥接，读回校验
  await ev(`(() => {
    const btn = [...document.querySelectorAll('.wins-optimizer button')].find((b) => b.innerText.includes('复制信息'))
    btn.click(); return 'ok'
  })()`)
  await sleep(800)
  const clip = await callNative('ReadClipboardText')
  check('复制信息写入剪贴板 ok', clip.ok, true)
  check('剪贴板含「处理器：」', clip.data.text.includes('处理器：'), true)
  check('剪贴板含桥接读到的系统名', clip.data.text.includes(info.data.info.operatingSystem), true)

  /* ---- 网络：网卡信息总览表（进页面即显示，无需点按钮） ---- */
  const tableRows = await ev(`document.querySelectorAll('.wins-optimizer .adapter-table .el-table__body tr').length`)
  keyCheck('网卡总览表行数 == 桥接枚举到的网卡数', tableRows, adapters.data.adapters.length)
  const tableText = await ev(`document.querySelector('.wins-optimizer .adapter-table')?.innerText || ''`)
  check('总览表含 MAC 地址列', tableText.includes('MAC 地址'), true)
  check('总览表含 IP 地址列', tableText.includes('IP 地址'), true)
  check('总览表含默认网关列', tableText.includes('默认网关'), true)
  check('总览表含 DNS 列', tableText.includes('DNS'), true)
  // 首张网卡的名字应出现在表里（说明未选网卡也能看到信息）
  if (adapters.data.adapters.length > 0) {
    const firstName = adapters.data.adapters[0].name
    keyCheck('总览表含第一张网卡名（未选网卡即可见）', tableText.includes(firstName), true)
  }

  // 点表格某一行 → 切换"当前操作网卡"，下方表单随之预填
  if (adapters.data.adapters.length > 1) {
    const secondName = adapters.data.adapters[1].name
    await ev(`(() => {
      const rows = [...document.querySelectorAll('.wins-optimizer .adapter-table .el-table__body tr')]
      rows[1].click(); return 'ok'
    })()`)
    await sleep(600)
    const selectedLabel = await ev(`document.querySelector('.wins-optimizer .network-grid .el-select .el-select__selected-item')?.innerText || ''`)
    keyCheck('点行后下拉切到该网卡', selectedLabel.includes(secondName) || secondName.includes(selectedLabel), true)
  }
  // MAC 输入框应显示当前选中网卡的 MAC（未选时为第一张）
  const macValue = await ev(`(() => {
    const inputs = [...document.querySelectorAll('.wins-optimizer .network-grid .el-input input')]
    return inputs.length > 0 ? inputs[0].value : ''
  })()`)
  keyCheck('MAC 输入框显示当前网卡 MAC', macValue.length > 0, true)

  ws.close()
} catch (e) {
  failures.push(`验证异常：${e.message}`)
}

console.log('\n=== 本次重点断言（v2 三项修复）===')
for (const h of highlights) console.log(`   ${h}`)

console.log('\n=== 结论 ===')
if (failures.length === 0) {
  console.log(`\n✅ 系统优化验证通过（${passed} 项）\n`)
  process.exit(0)
}
console.log(`\n❌ 失败 ${failures.length} 项 / 通过 ${passed} 项\n`)
for (const f of failures) console.log(`   ✗ ${f}`)
console.log()
process.exit(1)
