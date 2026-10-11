/**
 * 书签管理（BookmarkPage）—— 验证
 * ----------------------------------------------------------------------------
 * 算法：`planBookmarkImport`（Chrome/Edge JSON 导入 + 去重，README §6.47 改为「先算引用」
 *       而非「自己造 id」）/ `buildTree` / `deleteCategoryRecursive`。
 * 页面：挂载 / 分类树渲染 / **远程库种子**（经宿主 `DataInsert` 写入，不再用 localStorage）
 *       → 表格渲染 → 清理。
 *
 * ⚠️ 页面段会**写库**。请用隔离库启动宿主再跑（默认配置指向远程真库，会被写入！）：
 *      set YUANDL_DB_CONNECTION=Data Source=<临时 sqlite 路径>
 *      set YUANDL_DB_TYPE=Sqlite
 *
 * 运行：node --experimental-strip-types tools/verify-bookmark.mjs 9222
 */

import {
  buildTree,
  deleteCategoryRecursive,
  planBookmarkImport,
} from '../Yuandl.Web/src/utils/bookmark.ts'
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

/* ---------------------------------------------------------------- 算法 */

const sampleJson = JSON.stringify({
  roots: {
    bookmark_bar: {
      name: '书签栏',
      type: 'folder',
      children: [
        { name: 'Google', type: 'url', url: 'https://google.com' },
        {
          name: '开发',
          type: 'folder',
          children: [
            { name: 'GitHub', type: 'url', url: 'https://github.com' },
            { name: 'GitHub 重复', type: 'url', url: 'https://github.com' }, // 去重
          ],
        },
      ],
    },
  },
})

const plan = planBookmarkImport(sampleJson, [], [])
check('导入分类数 2', plan.counters.categoryCount, 2)
check('导入书签数 2（URL 去重）', plan.counters.bookmarkCount, 2)
check('分类含「书签栏」', plan.categories.some((c) => c.name === '书签栏'), true)
check('分类含「开发」', plan.categories.some((c) => c.name === '开发'), true)

const bar = plan.categories.find((c) => c.name === '书签栏')
const dev = plan.categories.find((c) => c.name === '开发')
check('待新增分类的 key 为负数（尚未落库）', bar.key < 0 && dev.key < 0, true)
check('「书签栏」引用顶级（parentRef=0）', bar.parentRef, 0)
check('「开发」父级引用「书签栏」的 key', dev.parentRef, bar.key)
check(
  '书签按 URL 去重后引用各自分类 key',
  plan.bookmarks.map((b) => `${b.url}|${b.categoryRef}`).join(' , '),
  `https://google.com|${bar.key} , https://github.com|${dev.key}`,
)

// 重复导入应全部去重（按名称 / URL）
const dupPlan = planBookmarkImport(
  sampleJson,
  plan.categories.map((c, i) => ({ id: i + 1, name: c.name, sort: c.sort, parentId: 0, createTime: '' })),
  plan.bookmarks.map((b, i) => ({ id: i + 1, name: b.name, url: b.url, categoryId: 0, sort: b.sort, remark: '' })),
)
check('重复导入分类 +0', dupPlan.counters.categoryCount, 0)
check('重复导入书签 +0', dupPlan.counters.bookmarkCount, 0)

// 非法 JSON 抛错
let threw = false
try {
  planBookmarkImport('not json', [], [])
} catch {
  threw = true
}
check('非法 JSON 抛错', threw, true)

// buildTree（仍按 id 建树）
const flat = [
  { id: 1, name: '书签栏', sort: 1, parentId: 0, createTime: '' },
  { id: 2, name: '开发', sort: 1, parentId: 1, createTime: '' },
]
const tree = buildTree(flat)
check('树根节点数（只有「书签栏」）', tree.length, 1)
check('「书签栏」有 1 个子分类', tree[0]?.children?.length, 1)

// deleteCategoryRecursive
check('递归删除后无「书签栏」与「开发」', deleteCategoryRecursive(flat, 1).length, 0)

/* ---------------------------------------------------------------- 页面 */

const cdp = await connectCdp(port)
const { ev, callNative, reload } = cdp

const stamp = Date.now()
let seededCategoryId = 0
let seededBookmarkId = 0
let seededExtraCategoryId = 0

try {
  // 经**宿主桥接**往库里种一行分类 + 一行书签（替代旧版 localStorage 种子）
  const cat = await callNative(
    'DataInsert',
    'BookmarkCategory_Info',
    JSON.stringify({ name: `测试分类-${stamp}`, sort: 1, parentId: 0, createTime: '2000-01-02T03:04:05' }),
  )
  check('种子分类写入成功', cat.ok && cat.data.id > 0, true)
  seededCategoryId = cat.data?.id ?? 0

  const bm = await callNative(
    'DataInsert',
    'Bookmark_Info',
    JSON.stringify({
      name: `测试书签-${stamp}`,
      url: 'https://example.com',
      categoryId: seededCategoryId,
      sort: 1,
      remark: '备注',
      createTime: '2000-01-02T03:04:05',
    }),
  )
  check('种子书签写入成功', bm.ok && bm.data.id > 0, true)
  seededBookmarkId = bm.data?.id ?? 0

  // 进页面（页面挂载时会 loadData 拉库）；种完数据要**重载**才能读到新行
  await ev(`location.hash = '#/management/bookmark'; 'ok'`)
  await new Promise((r) => setTimeout(r, 600))
  await reload()

  check('页面挂载 .bookmark-page', await ev(`!!document.querySelector('.bookmark-page')`), true)
  check('分类树渲染', await ev(`!!document.querySelector('.bookmark-page .el-tree')`), true)
  check(
    '分类树含刚种下的分类（读的是库不是 localStorage）',
    await ev(`document.body.innerText.includes('测试分类-${stamp}')`),
    true,
  )

  // 选中该分类 → 表格应只显示刚种下的书签
  await ev(`(() => {
    const nodes = [...document.querySelectorAll('.bookmark-page .el-tree-node__content')]
    const hit = nodes.find((n) => n.innerText.includes('测试分类-${stamp}'))
    hit?.click()
    return 'ok'
  })()`)
  await new Promise((r) => setTimeout(r, 600))
  check(
    '表格渲染该分类下的书签',
    await ev(`document.body.innerText.includes('测试书签-${stamp}')`),
    true,
  )

  /* ------------------------------------------------ 刷新（#155 补齐的工具栏按钮） */

  check(
    '工具栏有「刷新」按钮',
    await ev(`[...document.querySelectorAll('.bookmark-page .toolbar button')].some((b) => b.innerText.trim() === '刷新')`),
    true,
  )

  // 刷新按钮的**意义**是「不重载页面也能重新拉库」—— 所以这样验：
  // 在页面之外往库里插一行，先断言页面**看不到**，点刷新后再断言**看得到**。
  // （若只断言按钮存在，把 @click 删掉也照样通过，属"自证"。）
  const extraName = `测试分类-刷新-${stamp}`
  const extra = await callNative(
    'DataInsert',
    'BookmarkCategory_Info',
    JSON.stringify({ name: extraName, sort: 2, parentId: 0, createTime: '2000-01-02T03:04:05' }),
  )
  check('刷新用靶子写入成功', extra.ok && extra.data.id > 0, true)
  seededExtraCategoryId = extra.data?.id ?? 0

  check('刷新前页面看不到新分类', await ev(`document.body.innerText.includes(${JSON.stringify(extraName)})`), false)

  await ev(
    `[...document.querySelectorAll('.bookmark-page .toolbar button')].find((b) => b.innerText.trim() === '刷新').click(); 'ok'`,
  )
  await new Promise((r) => setTimeout(r, 900))
  check('点「刷新」后无需重载即可看到新分类', await ev(`document.body.innerText.includes(${JSON.stringify(extraName)})`), true)
} catch (e) {
  failures.push(`页面验证异常：${e.message}`)
} finally {
  // 清理种子数据（书签先删，再删分类）
  try {
    if (seededBookmarkId > 0) await callNative('DataDelete', 'Bookmark_Info', String(seededBookmarkId))
    if (seededExtraCategoryId > 0) await callNative('DataDelete', 'BookmarkCategory_Info', String(seededExtraCategoryId))
    if (seededCategoryId > 0) await callNative('DataDelete', 'BookmarkCategory_Info', String(seededCategoryId))
  } catch (e) {
    failures.push(`清理种子数据失败：${e.message}（请检查隔离库）`)
  }
  cdp.close()
}

console.log('\n=== 结论 ===')
if (failures.length === 0) {
  console.log(`\n✅ 书签管理验证通过（${passed} 项）\n`)
  process.exit(0)
}
console.log(`\n❌ ${passed} 项通过，${failures.length} 项失败\n`)
for (const item of failures) console.log(`  • ${item}`)
console.log('')
process.exit(1)
