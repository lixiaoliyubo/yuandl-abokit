/**
 * 文件搜索（FileSearchPage）—— 验证
 * ----------------------------------------------------------------------------
 * 桥接直测：ListDrives 非空 / SearchFilesStart 空关键字失败 / 搜已知文件命中（消息回推 + done）。
 * 页面：挂载 / 驱动器渲染 / **过滤目录走远程库 `CheckedItem`**（含旧版「库里没有则写默认值」
 *       种子逻辑、启用勾选框、添加 / 恢复默认的落库往返）。
 *
 * ⚠️ 页面段会**写库**（种子 131 行 / 加删过滤目录）。请用隔离库启动宿主再跑：
 *      set YUANDL_DB_CONNECTION=Data Source=<临时 sqlite 路径>   & set YUANDL_DB_TYPE=Sqlite
 *   本脚本跑完会把 `CheckedItem` 清空（隔离库内无真实数据，可安全清）。
 *
 * 运行：node --experimental-strip-types tools/verify-file-search.mjs 9222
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

const listFilterRows = async () => (await callNative('DataList', 'CheckedItem')).data?.rows ?? []
const purgeFilterRows = async () => {
  const rows = await listFilterRows()
  if (rows.length > 0) {
    // 分批删，避免一次参数过长
    for (let i = 0; i < rows.length; i += 50) {
      await callNative('DataDeleteMany', 'CheckedItem', rows.slice(i, i + 50).map((r) => r.id).join(','))
    }
  }
}

try {
  /* ---- ListDrives ---- */
  const drives = await callNative('ListDrives')
  check('ListDrives ok', drives.ok, true)
  check('驱动器非空', Array.isArray(drives.data) && drives.data.length > 0, true)

  /* ---- 空关键字失败 ---- */
  const empty = await callNative('SearchFilesStart', '', '["C:\\\\"]', '[]', 'true')
  check('空关键字返回失败', empty.ok, false)

  /* ---- 搜已知文件（消息回推 + done）---- */
  await ev(`(() => {
    window.__fsResults = []
    window.__fsDone = null
    window.chrome.webview.addEventListener('message', (e) => {
      const m = e.data
      if (m && m.name === 'filesearch.result') window.__fsResults.push(m.payload)
      if (m && m.name === 'filesearch.done') window.__fsDone = m.payload
    })
    return 'ok'
  })()`)

  const fixturesDir = 'E:\\Yuandl.ToolsApp.Vue\\tools\\fixtures'
  const r = await callNative('SearchFilesStart', 'color.reference.json', JSON.stringify([fixturesDir]), '[]', 'true')
  check('SearchFilesStart ok', r.ok, true)

  let done = null
  for (let i = 0; i < 150; i++) {
    done = await ev(`window.__fsDone`)
    if (done) break
    await new Promise((res) => setTimeout(res, 100))
  }
  check('done 事件到达', done != null, true)
  const results = await ev(`window.__fsResults`)
  check('结果包含目标文件', results.some((x) => x.fileName === 'color.reference.json'), true)

  /* ---- 过滤目录：清库 → 页面重载应写入 131 条默认值（旧 InitializeData 种子） ---- */
  await purgeFilterRows()
  check('隔离库已清空 CheckedItem', (await listFilterRows()).length, 0)

  await ev(`location.hash = '#/management/file-search'; 'ok'`)
  await new Promise((r) => setTimeout(r, 800))
  await reload()

  check('页面挂载 .file-search', await ev(`!!document.querySelector('.file-search')`), true)
  check(
    '驱动器复选框已渲染',
    await ev(`document.querySelectorAll('.file-search .drives .el-checkbox').length > 0`),
    true,
  )

  const seeded = await listFilterRows()
  check('空库自动种入 131 条默认过滤目录', seeded.length, 131)
  check('种入的 FilterType 全为 1', seeded.every((x) => x.filterType === 1), true)
  check('种入的默认勾选为 true', seeded.every((x) => x.isChecked === true), true)
  check('首条为 C:\\\\Windows', seeded[0]?.value ?? null, 'C:\\Windows')

  /* ---- 展开过滤面板 → 行与勾选框渲染 ---- */
  await ev(`(() => {
    const btns = [...document.querySelectorAll('.file-search .filters button')]
    btns.find((b) => b.innerText.includes('过滤目录'))?.click()
    return 'ok'
  })()`)
  await new Promise((r) => setTimeout(r, 500))
  check('过滤行渲染 131 条', await ev(`document.querySelectorAll('.file-search .filter-row').length`), 131)
  check('每行有勾选框', await ev(`!!document.querySelector('.file-search .filter-row .el-checkbox')`), true)

  /* ---- 取消第一行勾选 → 库里 isChecked 落为 false ---- */
  await ev(`document.querySelectorAll('.file-search .filter-row .el-checkbox')[0].click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 700))
  const afterUncheck = await listFilterRows()
  check(
    '取消勾选已落库（isChecked=false）',
    afterUncheck.find((x) => x.id === seeded[0].id)?.isChecked ?? null,
    false,
  )

  /* ---- 添加自定义目录 → 库 +1 行 ---- */
  const custom = `node_modules-verify-${Date.now()}`
  await ev(`(() => {
    const input = document.querySelector('.file-search .filter-add input')
    input.value = '${custom}'
    input.dispatchEvent(new Event('input', { bubbles: true }))
    const btn = [...document.querySelectorAll('.file-search .filter-add button')].find((b) => b.innerText.includes('添加'))
    btn?.click()
    return 'ok'
  })()`)
  await new Promise((r) => setTimeout(r, 800))
  const afterAdd = await listFilterRows()
  check('添加后库 +1 行', afterAdd.length, 132)
  check('新增行值为输入内容', afterAdd.some((x) => x.value === custom), true)

  /* ---- 恢复默认 → 自定义行被清掉，回到 131 ---- */
  await ev(`(() => {
    const btn = [...document.querySelectorAll('.file-search .filter-add button')].find((b) => b.innerText.includes('恢复默认'))
    btn?.click()
    return 'ok'
  })()`)
  await new Promise((r) => setTimeout(r, 1200))
  const afterReset = await listFilterRows()
  check('恢复默认后回到 131 行', afterReset.length, 131)
  check('自定义行已删除', afterReset.some((x) => x.value === custom), false)
} catch (e) {
  failures.push(`验证异常：${e.message}`)
} finally {
  try {
    await purgeFilterRows()
  } catch {
    failures.push('清理 CheckedItem 失败（请检查隔离库）')
  }
  close()
}

console.log('\n=== 结论 ===')
if (failures.length === 0) {
  console.log(`\n✅ 文件搜索验证通过（${passed} 项）\n`)
  process.exit(0)
}
console.log(`\n❌ ${passed} 项通过，${failures.length} 项失败\n`)
for (const item of failures) console.log(`  • ${item}`)
console.log('')
process.exit(1)
