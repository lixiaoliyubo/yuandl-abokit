/**
 * 取色工具（ColorPickerPage）—— 验证
 * ----------------------------------------------------------------------------
 * 算法段：RGB 输入框语义抽样（`parseDotNetDouble` / `readByteFromInput` / `truncateToByte`；
 *         全量 18927 条由 test-color-formats.mjs 对预言机基准覆盖）。
 * 页面段：挂载 / 初始示例色 / 14 格式行 / 单击与 Ctrl 多选 / 相近色确认（置顶）/
 *         右键菜单删除（`IndexOf` 首次出现语义）/ 删空占位 / 取色按钮 ↔ 宿主真实会话。
 * 桥接段：`StartColorPicker` → `UpdatePickerOverlay` → `CancelColorPicker`（真跑，
 *         会短暂替换系统光标并显示 HUD 浮窗，结束即还原）。
 *
 * ⚠️ 无数据库依赖；但桥接段会动系统光标 —— 若中途强杀进程，请检查
 *    HKCU\Control Panel\Cursors 的 Arrow/IBeam 是否还原（正常 Cancel 兜底还原）。
 *
 * 运行：node --experimental-strip-types tools/verify-color-picker.mjs 9222
 */

import { connectCdp } from './lib/cdp.mjs'
import {
  parseDotNetDouble,
  readByteFromInput,
  truncateToByte,
} from '../Yuandl.Web/src/utils/colorFormats.ts'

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
check('(byte)127.5 → 127（向零截断）', truncateToByte(127.5), 127)
check('(byte)2147483647.9 → 255（先截断再判越界）', truncateToByte(2147483647.9), 255)
check('(byte)NaN → 0', truncateToByte(Number.NaN), 0)
check('TryParse("1,5") → 15（逗号被吞）', parseDotNetDouble('1,5'), 15)
check('TryParse(" 5 ") → 5', parseDotNetDouble(' 5 '), 5)
check('TryParse("5px") → null', parseDotNetDouble('5px'), null)
check('TryParse("NaN") → NaN（解析成功！）', Number.isNaN(parseDotNetDouble('NaN')), true)
check('TryParse("Infinity") → null（本区域性符号是 ∞）', parseDotNetDouble('Infinity'), null)
check('输入 "300" → 44（不是回退）', readByteFromInput('300', 7), 44)
check('输入 "abc" → 回退 7', readByteFromInput('abc', 7), 7)

/* ---------------------------------------------------------------- 桥接段 */
const { ev, callNative, close } = await connectCdp(port)

try {
  const start = await callNative('StartColorPicker')
  check('StartColorPicker → active:true', start.ok && start.data?.active === true, true)

  const overlay = await callNative('UpdatePickerOverlay', '#aabbcc', '橙')
  check('UpdatePickerOverlay → applied:true', overlay.ok && overlay.data?.applied === true, true)

  const cancel = await callNative('CancelColorPicker')
  check('CancelColorPicker → ended:true', cancel.ok && cancel.data?.ended === true, true)

  // 幂等：再取消一次不炸
  const cancelAgain = await callNative('CancelColorPicker')
  check('重复 Cancel 不炸（ended:false）', cancelAgain.ok && cancelAgain.data?.ended === false, true)
} catch (e) {
  failures.push(`取色桥接段异常：${e.message}`)
  // 兜底还原系统光标 —— 任何一步失败都必须把会话收掉
  try {
    await callNative('CancelColorPicker')
  } catch {
    /* 尽力而为 */
  }
}

/* ---------------------------------------------------------------- 页面段 */
try {
  // 上一轮可能残留页面状态（删空等），reload 保证从初始状态开始
  await ev(`location.reload(); 'ok'`)
  await new Promise((r) => setTimeout(r, 3000))
  await ev(`location.hash = '#/debugging/color-picker'; 'ok'`)
  await new Promise((r) => setTimeout(r, 1500))

  // reload 后首条断言轮询等挂载（Vue 挂载有延迟，不能紧跟 reload 直接断言）
  let mounted = false
  for (let i = 0; i < 20 && !mounted; i++) {
    mounted = await ev(`!!document.querySelector('.picker-page')`)
    if (!mounted) await new Promise((r) => setTimeout(r, 500))
  }
  check('页面挂载 .picker-page', mounted, true)
  check('初始历史 2 条示例色', await ev(`document.querySelectorAll('.swatch-cell').length`), 2)
  check('14 条格式行', await ev(`document.querySelectorAll('.format-row').length`), 14)
  // 初始当前色 = 第 1 条示例色（旧 VM 循环里两次 SelectedColorIndex=0，终值指向 ColorsHistory[0]）
  check('初始 HEX 行 = fefe01', await ev(`document.querySelector('.format-text').textContent.trim()`), 'fefe01')
  check('初始选中高亮在下标 0', await ev(`document.querySelectorAll('.swatch-cell')[0].classList.contains('swatch-selected')`), true)

  /* ---- Ctrl+单击下标 1：多选 + 当前色跟随最后点击项 ---- */
  await ev(`(() => {
    const cell = document.querySelectorAll('.swatch-cell')[1]
    cell.dispatchEvent(new MouseEvent('mousedown', { bubbles: true, ctrlKey: true }))
    return 'ok'
  })()`)
  await new Promise((r) => setTimeout(r, 300))
  check('Ctrl+单击后两条都选中', await ev(`document.querySelectorAll('.swatch-selected').length`), 2)
  // 示例色 2 = A204 R254 G204 B1 → HEX = fecc01
  check('当前色切到示例色 2（fecc01）', await ev(`document.querySelector('.format-text').textContent.trim()`), 'fecc01')

  /* ---- 相近色色块：点第一个 shade → confirm → 去重置顶 ---- */
  const shades = await ev(`(() => {
    const editor = document.querySelector('.palette-editor')
    return editor ? editor.querySelectorAll('button.shade').length : 0
  })()`)
  check('调色板竖条 5 个色块', shades, 5)
  await ev(`(() => {
    const editor = document.querySelector('.palette-editor')
    editor.querySelectorAll('button.shade')[0].click()
    return 'ok'
  })()`)
  await new Promise((r) => setTimeout(r, 300))
  check('相近色确认后历史 +1（置顶）', await ev(`document.querySelectorAll('.swatch-cell').length`), 3)
  check('确认色选中在下标 0', await ev(`document.querySelectorAll('.swatch-cell')[0].classList.contains('swatch-selected')`), true)

  /* ---- 右键菜单 + 删除（IndexOf 首次出现语义） ---- */
  await ev(`(() => {
    const strip = document.querySelector('.history-strip')
    strip.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: 300, clientY: 200 }))
    return 'ok'
  })()`)
  await new Promise((r) => setTimeout(r, 300))
  check('右键菜单出现', await ev(`!!document.querySelector('.ctx-menu')`), true)
  // 删除当前选中（被置顶的相近色 + Ctrl 选中的示例色 2 —— 但置顶把选中集合重置为 {0}）
  check('菜单含"删除"项', await ev(`document.querySelector('.ctx-menu').textContent.includes('删除')`), true)
  await ev(`document.querySelector('.ctx-menu .ctx-item').click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 300))
  check('删除后历史回到 2 条', await ev(`document.querySelectorAll('.swatch-cell').length`), 2)

  /* ---- 删空 → 占位出现（先 Shift 连选剩余两条再删） ---- */
  await ev(`(() => {
    const cells = document.querySelectorAll('.swatch-cell')
    cells[0].dispatchEvent(new MouseEvent('mousedown', { bubbles: true }))
    cells[1].dispatchEvent(new MouseEvent('mousedown', { bubbles: true, shiftKey: true }))
    return 'ok'
  })()`)
  await new Promise((r) => setTimeout(r, 300))
  check('Shift 连选后两条都选中', await ev(`document.querySelectorAll('.swatch-selected').length`), 2)
  await ev(`(() => {
    const strip = document.querySelector('.history-strip')
    strip.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: 300, clientY: 200 }))
    return 'ok'
  })()`)
  await new Promise((r) => setTimeout(r, 200))
  await ev(`document.querySelector('.ctx-menu .ctx-item').click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 300))
  check('删空后出现占位', await ev(`!!document.querySelector('.empty-state')`), true)
  check('占位文案 = 还没有颜色', await ev(`document.querySelector('.empty-text').textContent.trim()`), '还没有颜色')
} catch (e) {
  failures.push(`页面验证异常：${e.message}`)
}

/* ---- 取色按钮 ↔ 宿主真实会话（cancel 事件回推 → 按钮恢复） ---- */
try {
  await ev(`document.querySelector('.pick-button').click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 900))
  check('取色中按钮禁用', await ev(`document.querySelector('.pick-button').disabled`), true)
  // 经宿主取消（真实 CancelColorPicker）→ colorpicker.cancel 回推 → 页面恢复按钮
  await callNative('CancelColorPicker')
  await new Promise((r) => setTimeout(r, 900))
  check('取消后按钮恢复', await ev(`!document.querySelector('.pick-button').disabled`), true)
} catch (e) {
  failures.push(`取色按钮链路异常：${e.message}`)
  try {
    await callNative('CancelColorPicker')
  } catch {
    /* 尽力而为 */
  }
} finally {
  close()
}

console.log('\n=== 结论 ===')
if (failures.length === 0) {
  console.log(`\n✅ 取色工具验证通过（${passed} 项）\n`)
  process.exit(0)
}
console.log(`\n❌ ${passed} 项通过，${failures.length} 项失败\n`)
for (const item of failures) console.log(`  • ${item}`)
console.log('')
process.exit(1)
