/**
 * 常用颜色（ColorPage）—— 验证
 * ----------------------------------------------------------------------------
 * 算法：colorToModel 抽样比对（全量 141×6 由 test-color.mjs 逐字节覆盖）；
 * 页面：挂载 / 141 卡片 / 搜索过滤 / **收藏切换走远程库**（`Color_Info`，不再用 localStorage）。
 *
 * ⚠️ 页面段会**写库**（收藏开关）。请用隔离库启动宿主再跑：
 *      set YUANDL_DB_CONNECTION=Data Source=<临时 sqlite 路径>   & set YUANDL_DB_TYPE=Sqlite
 *
 * 运行：node --experimental-strip-types tools/verify-color.mjs 9222
 */

import { connectCdp } from './lib/cdp.mjs'
import { colorToModel } from '../Yuandl.Web/src/utils/color.ts'
import { NAMED_COLORS } from '../Yuandl.Web/src/utils/colorData.ts'

const port = process.argv[2] ?? '9222'

let passed = 0
const failures = []
function check(name, actual, expected) {
  if (actual === expected) {
    passed += 1
  } else {
    failures.push(`${name}\n     期望: ${expected}\n     实际: ${actual}`)
  }
}

/* ---------------------------------------------------------------- 算法抽样 */
check('命名颜色 141 个', NAMED_COLORS.length, 141)
const alice = colorToModel('#FFF0F8FF', 'AliceBlue', false)
check('AliceBlue → 中文名 爱丽丝蓝', alice?.colorTitle, '爱丽丝蓝')
check('AliceBlue → 分桶 White', alice?.colorName, 'White')
check('AliceBlue → RGB 240,248,255', alice?.colorRgb, '240,248,255')
const red = colorToModel('#FFFF0000', 'Red', false)
check('Red → 反差色 #FF00FFFF', red?.colorEntary, '#FF00FFFF')
const custom = colorToModel('#336699', '', false) // #RRGGBB 无 WPF 名 → 中文名回退分桶名
check('#336699 → 有模型', custom != null, true)

/* ---------------------------------------------------------------- 页面 */
const { ev, callNative, close } = await connectCdp(port)

/** 清掉本测试可能留下的收藏行（只删自己造的 `#010203`） */
async function purgeTestRows() {
  const rows = (await callNative('DataList', 'Color_Info')).data?.rows ?? []
  const mine = rows.filter((r) => r.colorCode === '#010203')
  if (mine.length > 0) {
    await callNative('DataDeleteMany', 'Color_Info', mine.map((r) => r.id).join(','))
  }
}

try {
  /* ---- 先经桥接种一行收藏 → 页面应从库里读出来（而不是 localStorage） ---- */
  await purgeTestRows()
  const seeded = await callNative(
    'DataInsert',
    'Color_Info',
    JSON.stringify({ colorCode: '#010203', createTime: '2000-01-02T03:04:05' }),
  )
  check('种子收藏写入成功', seeded.ok && seeded.data.id > 0, true)
  const seededId = seeded.data?.id ?? 0

  await ev(`location.hash = '#/debugging/color'; 'ok'`)
  await new Promise((r) => setTimeout(r, 2200))

  check('页面挂载 .color-page', await ev(`!!document.querySelector('.color-page')`), true)
  check('141 张颜色卡片', await ev(`document.querySelectorAll('.color-card').length`), 141)
  check(
    '收藏块渲染出库里的种子（读的是库）',
    await ev(`!!document.querySelector('.fav-swatch')`),
    true,
  )

  // 搜索过滤：搜 "White"（分桶英文名，大小写敏感）
  await ev(`(() => { const el = document.querySelector('.search input'); el.value='White'; el.dispatchEvent(new Event('input',{bubbles:true})); return 'ok' })()`)
  await new Promise((r) => setTimeout(r, 400))
  check('搜索 "White" 有结果', (await ev(`document.querySelectorAll('.color-card').length`)) > 0, true)

  // 清空搜索
  await ev(`(() => { const el = document.querySelector('.search input'); el.value=''; el.dispatchEvent(new Event('input',{bubbles:true})); return 'ok' })()`)
  await new Promise((r) => setTimeout(r, 400))
  check('清空后恢复 141', await ev(`document.querySelectorAll('.color-card').length`), 141)

  /* ---- 收藏开关：点第一张卡的星标 → 库里应多一行 ---- */
  const firstHex = await ev(`document.querySelectorAll('.color-card .color-swatch')[0].style.background`)
  const before = ((await callNative('DataList', 'Color_Info')).data?.rows ?? []).length

  await ev(`document.querySelectorAll('.color-card .star')[0].click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 700))
  const afterAdd = (await callNative('DataList', 'Color_Info')).data?.rows ?? []
  check('收藏后库里 +1 行', afterAdd.length, before + 1)
  check('第一张卡变为已收藏（★）', await ev(`document.querySelectorAll('.color-card .star')[0].innerText.trim()`), '★')

  /* ---- 再点取消 → 库回到原状 ---- */
  await ev(`document.querySelectorAll('.color-card .star')[0].click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 700))
  const afterRemove = (await callNative('DataList', 'Color_Info')).data?.rows ?? []
  check('取消后库里回到原行数', afterRemove.length, before)
  check('第一张卡变为未收藏（☆）', await ev(`document.querySelectorAll('.color-card .star')[0].innerText.trim()`), '☆')

  // 取消收藏后仍应保留种子行（即只删了自己那行）
  check('种子行仍在', afterRemove.some((r) => r.id === seededId), true)

  if (firstHex != null) {
    // 仅用于排障打印，不影响断言
    console.log(`    （第一张卡背景：${firstHex}）`)
  }
} catch (e) {
  failures.push(`页面验证异常：${e.message}`)
} finally {
  try {
    await purgeTestRows()
  } catch {
    failures.push('清理种子数据失败（请检查隔离库）')
  }
  close()
}

console.log('\n=== 结论 ===')
if (failures.length === 0) {
  console.log(`\n✅ 常用颜色验证通过（${passed} 项）\n`)
  process.exit(0)
}
console.log(`\n❌ ${passed} 项通过，${failures.length} 项失败\n`)
for (const item of failures) console.log(`  • ${item}`)
console.log('')
process.exit(1)
