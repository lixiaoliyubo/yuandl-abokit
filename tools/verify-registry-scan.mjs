/**
 * 注册表扫描 —— 验证
 * ----------------------------------------------------------------------------
 * 本轮（#155）补齐「删除选中 / 定位位置 / 复制地址」三项，脚本据此重写：
 *
 *   1. 用启动项桥接**种一个真实 HKCU 值**当靶子
 *      （`HKCU\...\Run\__yuandl_scan_probe__`）—— 这样扫描必然命中，且天然自清理；
 *   2. 走**页面**流程：填关键字 → 点「开始扫描」→ 等结果行出现；
 *   3. 断言结果表有勾选列 → 点表头全选 → 「删除选中（1）」按钮可用；
 *   4. 点「删除选中」→ 在确认框里点确定 → 断言行消失；
 *   5. 用 `ListStartupItems` **验真**：注册表值确实被删掉了（不是只从界面移除）。
 *
 * ⚠️ 会写 HKCU 注册表（种/删上述测试值，结束前在 finally 里兜底清理）。
 * ⚠️ 「定位位置」与「复制地址」会拉起 regedit / 写剪贴板：
 *    · 复制地址在页面里点会真的改剪贴板，脚本只断言菜单项存在（剪贴板本身另有专项验证）；
 *    · OpenRegistryLocation 的桥接契约（成功/空地址/根键不识别）在启动项脚本里覆盖，
 *      这里只断言页面按钮存在，不再真的多开一个 regedit。
 *
 * 运行：node --experimental-strip-types tools/verify-registry-scan.mjs 9222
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

/** DOM 轮询：等到条件为真或超时。 */
async function waitFor(ev, expression, timeoutMs = 60000, intervalMs = 400) {
  const deadline = Date.now() + timeoutMs
  for (;;) {
    const value = await ev(expression)
    if (value) return value
    if (Date.now() > deadline) return null
    await new Promise((r) => setTimeout(r, intervalMs))
  }
}

const { ev, callNative, reload, close } = await connectCdp(port, { callTimeoutMs: 90000 })

const probeName = '__yuandl_scan_probe__'
const cmdExe = 'C:\\Windows\\System32\\cmd.exe'

try {
  /* ---------------------------------------------------- 种靶子 */
  const seeded = await callNative('AddStartupItem', probeName, cmdExe, 'false')
  check('种测试注册表值成功', seeded.ok, true)

  /* ---------------------------------------------------- 页面挂载 */
  await ev(`location.hash = '#/management/registry-scan'; 'ok'`)
  await reload()
  check('页面挂载 .registry-scan', await ev(`!!document.querySelector('.registry-scan')`), true)
  check('存在勾选列', await ev(`!!document.querySelector('.registry-scan .el-table__header .el-checkbox')`), true)
  check(
    '「删除选中」按钮存在',
    await ev(`[...document.querySelectorAll('.registry-scan button')].some((b) => b.innerText.includes('删除选中'))`),
    true,
  )

  /* ---------------------------------------------------- 走页面扫描 */
  // 关键字填成靶子名；只勾 HKCU（避免扫其它根键拖时间）
  await ev(`
    (() => {
      const input = document.querySelector('.registry-scan .keyword input')
      const setter = Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, 'value').set
      setter.call(input, ${JSON.stringify(probeName)})
      input.dispatchEvent(new Event('input', { bubbles: true }))
      return 'ok'
    })()
  `)
  // 根键复选框：HKCU 勾上、其余取消（按文案定位）
  await ev(`
    (() => {
      const labels = [...document.querySelectorAll('.registry-scan .el-checkbox')]
      const want = { HKCU: true, HKLM: false, HKCR: false, HKU: false }
      for (const [name, on] of Object.entries(want)) {
        const label = labels.find((l) => l.innerText.trim() === name)
        const input = label?.querySelector('input')
        if (input && input.checked !== on) label.querySelector('.el-checkbox__inner')?.click()
      }
      return 'ok'
    })()
  `)
  await ev(
    `[...document.querySelectorAll('.registry-scan button')].find((b) => b.innerText.includes('开始扫描'))?.click(); 'ok'`,
  )

  const hit = await waitFor(
    ev,
    `document.querySelector('.registry-scan .el-table__body')?.innerText.includes(${JSON.stringify(probeName)}) ? 'hit' : ''`,
  )
  check('页面扫出靶子行', hit, 'hit')

  /* ---------------------------------------------------- 行内三项能力（必须在删除前断言：删完就没行了） */
  check(
    '表格行内存在「定位位置」按钮',
    await ev(
      `[...document.querySelectorAll('.registry-scan button')].some((b) => b.innerText.trim() === '定位位置')`,
    ),
    true,
  )
  await ev(
    `[...document.querySelectorAll('.registry-scan button')].find((b) => b.innerText.includes('更多'))?.click(); 'ok'`,
  )
  await new Promise((r) => setTimeout(r, 400))
  const menuItems = await ev(
    `[...new Set([...document.querySelectorAll('.el-dropdown-menu__item')].map((i) => i.innerText.trim()))].sort().join('|')`,
  )
  check('更多菜单包含复制地址/删除', menuItems, ['删除', '复制地址'].sort().join('|'))
  // 关掉下拉，避免挡住后面的表头复选框
  await ev(`document.querySelector('.registry-scan')?.click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 300))

  /* ---------------------------------------------------- 勾选 → 批量删除 */
  await ev(`document.querySelector('.registry-scan .el-table__header .el-checkbox')?.click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 300))
  const deleteButtonText = await ev(
    `[...document.querySelectorAll('.registry-scan button')].find((b) => b.innerText.includes('删除选中'))?.innerText.trim()`,
  )
  check('勾选后按钮显示计数', deleteButtonText, '删除选中（1）')
  check(
    '勾选后按钮可用',
    await ev(`![...document.querySelectorAll('.registry-scan button')].find((b) => b.innerText.includes('删除选中'))?.disabled`),
    true,
  )

  const rowsBefore = await ev(`document.querySelectorAll('.registry-scan .el-table__body tr').length`)

  await ev(
    `[...document.querySelectorAll('.registry-scan button')].find((b) => b.innerText.includes('删除选中'))?.click(); 'ok'`,
  )
  await new Promise((r) => setTimeout(r, 500))
  check('弹出确认框', await ev(`!!document.querySelector('.el-message-box')`), true)
  await ev(`document.querySelector('.el-message-box__btns .el-button--primary')?.click(); 'ok'`)

  const removed = await waitFor(
    ev,
    `document.querySelectorAll('.registry-scan .el-table__body tr').length < ${rowsBefore} ? 'yes' : ''`,
    10000,
    300,
  )
  check('结果行已减少', removed, 'yes')

  /* ---------------------------------------------------- 验真：注册表里真删了 */
  const stillThere = (await callNative('ListStartupItems')).data?.some((x) => x.name === probeName)
  check('注册表值确实被删除（不是只从界面移除）', stillThere, false)
} catch (e) {
  failures.push(`验证异常：${e.message}`)
} finally {
  try {
    await callNative('DeleteStartupItem', probeName, 'false')
  } catch {
    /* 忽略 */
  }
  close()
}

console.log('\n=== 结论 ===')
if (failures.length === 0) {
  console.log(`\n✅ 注册表扫描验证通过（${passed} 项）\n`)
  process.exit(0)
}
console.log(`\n❌ ${passed} 项通过，${failures.length} 项失败\n`)
for (const item of failures) console.log(`  • ${item}`)
console.log('')
process.exit(1)
