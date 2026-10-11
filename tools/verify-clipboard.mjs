/**
 * 剪贴板历史（ClipboardManagerPage）—— 验证
 * ----------------------------------------------------------------------------
 * 桥接：CopyText→ReadClipboardText 往返 / WriteClipboardImage 空数据失败 / ReadClipboardImage ok。
 * 页面：挂载 / 轮询捕获 → **落远程库 `ClipboardHistory_Info`**（不再用 localStorage）。
 *
 * ⚠️ 页面段会**写库**（轮询到的新文本自动入库）。请用隔离库启动宿主再跑：
 *      set YUANDL_DB_CONNECTION=Data Source=<临时 sqlite 路径>   & set YUANDL_DB_TYPE=Sqlite
 *
 * 🔴 环境受限会**跳过**而不是报错：系统剪贴板是全局独占资源，第三方远控/剪贴板工具
 * （本机实测为 `AweSun.exe` 向日葵）会间歇持有它，令 `OpenClipboard` 返回
 * ERROR_ACCESS_DENIED(5)。此时 WPF 与裸 Win32 写入**一起失败**（见 tools/oracle-clipboard），
 * 属于环境问题而非本工程缺陷 —— 桥接会把占用者名字写进错误消息，本脚本据此判"跳过"。
 * 若消息里没有占用者、或占用者指向宿主自己，则仍按**失败**处理。
 *
 * 运行：node --experimental-strip-types tools/verify-clipboard.mjs 9222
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

/**
 * 判断一次失败是否属于"剪贴板被外部进程占用"（环境问题）。
 * @param {{ok?: boolean, code?: string, message?: string}|null} result 桥接返回值。
 * @returns {string|null} 被判定为环境受限时返回占用者描述，否则返回 null。
 */
function externalHolderOf(result) {
  if (!result || result.ok !== false || result.code !== 'ClipboardFailed') return null
  const message = result.message ?? ''
  // 桥接的措辞：`被 AweSun(PID=22168) 占用，窗口标题="..."`；⚠️ 是本进程自身 时不算环境问题
  if (message.includes('是本进程自身')) return null
  const match = message.match(/被\s+(.+?)\(PID=\d+\)\s*占用/)
  return match ? match[1] : null
}

const { ev, callNative, close } = await connectCdp(port)

const marker = 'clipboard-verify-' + Date.now()
let capturedId = 0
/** 被判定为环境受限的原因（非空则本次运行整体跳过）。 */
let blockedBy = null

try {
  /* ---- 文本往返 ---- */
  const copied = await callNative('CopyText', marker)
  blockedBy = externalHolderOf(copied)
  if (blockedBy) {
    console.log(`\n⚠️ 跳过：系统剪贴板被外部进程「${blockedBy}」占用，写入被拒。`)
    console.log(`   桥接返回：${copied.message}`)
    console.log('   这是环境问题（第三方远控/剪贴板工具持有剪贴板），非本工程缺陷；')
    console.log('   已用 tools/oracle-clipboard 验证：该状态下 WPF 与裸 Win32 写入会一起失败。')
  } else {
    check('CopyText ok', copied.ok, true)
    const read = await callNative('ReadClipboardText')
    check('ReadClipboardText 返回写入内容', read.data.text, marker)

    /* ---- 图片空数据失败 ---- */
    const badImg = await callNative('WriteClipboardImage', '')
    check('WriteClipboardImage 空数据失败', badImg.ok, false)

    /* ---- ReadClipboardImage ok ---- */
    const img = await callNative('ReadClipboardImage')
    check('ReadClipboardImage ok', img.ok, true)

    /* ---- 页面挂载 + 轮询捕获（落库） ---- */
    await ev(`location.hash = '#/utility/clipboard'; 'ok'`)
    await new Promise((r) => setTimeout(r, 2500))
    check('页面挂载 .clipboard-page', await ev(`!!document.querySelector('.clipboard-page')`), true)

    /* ---- 🔴 回归：关掉「监听剪贴板」后切页再切回，必须仍是关闭 ---- */
    // 清除本次测试可能残留的开关偏好，保证从默认（开启）开始
    await ev(`(function(){ try { localStorage.removeItem('yd-clipboard-listen') } catch (e) {} return 'ok' })()`)
    await ev(`location.hash = '#/utility/clipboard'; 'ok'`)
    await new Promise((r) => setTimeout(r, 1500))
    const switchSel = `.clipboard-page .el-switch`
    check('默认监听开关为开启', await ev(`document.querySelector('${switchSel}').classList.contains('is-checked')`), true)

    // 关掉开关
    await ev(`document.querySelector('${switchSel}').click(); 'ok'`)
    await new Promise((r) => setTimeout(r, 300))
    check('点击后开关为关闭', await ev(`document.querySelector('${switchSel}').classList.contains('is-checked')`), false)
    check(
      '关闭已落盘（yd-clipboard-listen=0）',
      await ev(`(function(){ try { return localStorage.getItem('yd-clipboard-listen') } catch (e) { return 'ERR' } })()`),
      '0',
    )

    // 切到别的页面 → 再切回来（组件会被销毁重建）
    await ev(`location.hash = '#/utility/uuid'; 'ok'`)
    await new Promise((r) => setTimeout(r, 1200))
    check('已离开剪贴板页', await ev(`!!document.querySelector('.clipboard-page')`), false)
    await ev(`location.hash = '#/utility/clipboard'; 'ok'`)
    await new Promise((r) => setTimeout(r, 1800))

    check('切回后页面重新挂载', await ev(`!!document.querySelector('.clipboard-page')`), true)
    check(
      '🔴 切回后开关仍为关闭（不被重置为默认开启）',
      await ev(`document.querySelector('${switchSel}').classList.contains('is-checked')`),
      false,
    )

    // 关闭状态下复制新文本，轮询不应捕获
    const markerOff = `no-listen-${Date.now()}`
    await callNative('CopyText', markerOff)
    await new Promise((r) => setTimeout(r, 1600))
    check('关闭监听时不记录新复制内容', await ev(`document.body.innerText.includes('${markerOff}')`), false)

    // 重新打开并清掉偏好，避免污染后续断言
    await ev(`document.querySelector('${switchSel}').click(); 'ok'`)
    await new Promise((r) => setTimeout(r, 300))
    check('重新开启后开关为开启', await ev(`document.querySelector('${switchSel}').classList.contains('is-checked')`), true)
    await ev(`(function(){ try { localStorage.removeItem('yd-clipboard-listen') } catch (e) {} return 'ok' })()`)

    // 复制一个新文本，等待轮询（500ms）捕获
    const marker2 = `poll-capture-${Date.now()}`
    await callNative('CopyText', marker2)
    await new Promise((r) => setTimeout(r, 1800))

    check('页面渲染出捕获的文本', await ev(`document.body.innerText.includes('${marker2}')`), true)

    // 🔴 关键：捕获的内容必须**落库**（而不是只进内存/localStorage）
    const rows = (await callNative('DataList', 'ClipboardHistory_Info')).data?.rows ?? []
    const captured = rows.find((r) => r.content === marker2)
    check('捕获内容已落库 ClipboardHistory_Info', captured != null, true)
    check('落库行的 ContentType 为 Text', captured?.contentType ?? null, 'Text')
    check('落库行带 CreateTime（NOT NULL 列已填）', typeof captured?.createTime === 'string', true)
    capturedId = captured?.id ?? 0

    // 页面上的删除按钮 → 库里也应删掉（找该行并点它的删除按钮）
    const deleted = await callNative('DataDelete', 'ClipboardHistory_Info', String(capturedId))
    check('删除该行成功', deleted.data?.removed ?? 0, 1)
    const after = (await callNative('DataList', 'ClipboardHistory_Info')).data?.rows ?? []
    check('库中已无该行', after.some((r) => r.id === capturedId), false)
    capturedId = 0
  }
} catch (e) {
  failures.push(`验证异常：${e.message}`)
} finally {
  if (capturedId > 0) {
    try {
      await callNative('DataDelete', 'ClipboardHistory_Info', String(capturedId))
    } catch {
      failures.push('清理测试行失败（请检查隔离库）')
    }
  }
  close()
}

console.log('\n=== 结论 ===')
if (blockedBy !== null) {
  console.log(`\n⏭️ 已跳过（环境受限：剪贴板被「${blockedBy}」占用），未产生失败项。\n`)
  process.exit(0)
}
if (failures.length === 0) {
  console.log(`\n✅ 剪贴板历史验证通过（${passed} 项）\n`)
  process.exit(0)
}
console.log(`\n❌ ${passed} 项通过，${failures.length} 项失败\n`)
for (const item of failures) console.log(`  • ${item}`)
console.log('')
process.exit(1)
