/**
 * Windows 启动项管理 —— 验证
 * ----------------------------------------------------------------------------
 * 覆盖（本轮 #155 补齐的 6 项能力逐条断言）：
 *   桥接：ListStartupItems（含 path / registryPath 两个新字段）
 *         GetFileDetails（文件详细信息）
 *         ModifyStartupItem（删除+重写+沿用启用状态）
 *         RevealInExplorer（打开所在文件位置）/ OpenRegistryLocation（打开所在注册表）
 *         ShowFileProperties（打开文件属性）
 *         AddStartupItem / DeleteStartupItem 往返
 *   页面：挂载 / 行内「操作」下拉（RowActionMenu，含五项能力）/ 添加对话框的「浏览...」按钮 /
 *         **图标列**（旧 `Image Source="{Binding Icon}"`，来源=启动程序 exe 图标）
 *         + 详情对话框头部的程序图标。
 *
 * ⚠️ 会写 HKCU 注册表（自增自删一个测试启动项；测试用真实存在的 cmd.exe，
 *    因为宿主按旧实现规则会**过滤掉路径解析不出的条目**）。
 *
 * ⚠️ 两个动作在 e2e 里**只测失败分支**，happy path 属人工/GUI 校验：
 *    · `ShowFileProperties` 会弹出模态「属性」对话框，脚本无法关闭它；
 *    · `OpenRegistryLocation` 会真的拉起 regedit（这里会测 happy path，
 *      但只在"测试前没有 regedit 在跑"时才敢在结束后把它关掉）。
 *
 * 运行：node --experimental-strip-types tools/verify-win-startup.mjs 9222
 */

import { execSync } from 'node:child_process'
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
function checkMatch(name, actual, pattern) {
  if (typeof actual === 'string' && pattern.test(actual)) {
    passed += 1
  } else {
    failures.push(`${name}\n     期望匹配: ${pattern}\n     实际: ${JSON.stringify(actual)}`)
  }
}

/** regedit 是否已在运行（决定测试后能不能安全关掉我们拉起的那一个）。 */
function regeditRunning() {
  try {
    const out = execSync('tasklist /FI "IMAGENAME eq regedit.exe" /NH', { encoding: 'latin1' })
    return out.toLowerCase().includes('regedit.exe')
  } catch {
    return true // 查不到就当它在跑（宁可不关，也不误杀用户窗口）
  }
}

const { ev, callNative, reload, close } = await connectCdp(port)
const testName = '__YuandlTestStartup__'
const modifiedName = '__YuandlTestStartupMod__'
let regeditWasRunning = true

try {
  /* ------------------------------------------------------------ 列表与新字段 */

  const list = await callNative('ListStartupItems')
  check('ListStartupItems 返回成功', list.ok, true)
  check('返回数组', Array.isArray(list.data), true)

  const items = list.data ?? []
  const anyItem = items[0]
  check('条目带 path 字段', typeof anyItem?.path === 'string', true)
  checkMatch('path 是绝对路径', anyItem?.path ?? '', /^[A-Za-z]:\\/)
  check(
    'registryPath 属三条已知路径之一',
    [
      'Software\\Microsoft\\Windows\\CurrentVersion\\Run',
      'Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer\\Run',
      'SOFTWARE\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\Run',
    ].includes(anyItem?.registryPath),
    true,
  )

  /* ------------------------------------------------------------ 文件详细信息 */

  const details = await callNative('GetFileDetails', 'C:\\Windows\\System32\\cmd.exe')
  check('GetFileDetails 返回成功', details.ok, true)
  check('文件类型为应用程序(.exe)', details.data?.fileType, '应用程序(.exe)')
  checkMatch('大小已格式化', details.data?.size ?? '', /^\d+(\.\d+)? (B|KB|MB|GB)$/)
  check('位置回显原路径', details.data?.location, 'C:\\Windows\\System32\\cmd.exe')
  checkMatch('创建时间格式 yyyy-MM-dd HH:mm:ss', details.data?.creationTime ?? '', /^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}$/)
  check('只读标记为布尔', typeof details.data?.isReadOnly, 'boolean')

  const badDetails = await callNative('GetFileDetails', 'C:\\__not_exist__\\nope.exe')
  check('不存在的文件 → 失败', badDetails.ok, false)

  /* ------------------------------------------------------------ 增 / 改 / 删往返 */

  const realExe = 'C:\\Windows\\System32\\cmd.exe'
  const add = await callNative('AddStartupItem', testName, `${realExe} /c echo fixit`, 'false')
  check('添加成功', add.ok, true)

  const afterAdd = (await callNative('ListStartupItems')).data ?? []
  const added = afterAdd.find((x) => x.name === testName)
  check('新条目出现在列表里', added != null, true)
  check('新条目解析出 path', added?.path, realExe)
  check('新条目 registryPath 为 Run', added?.registryPath, 'Software\\Microsoft\\Windows\\CurrentVersion\\Run')

  // 改名 + 只换参数（不重复路径）→ 命令行应为 "路径 参数"（路径无空格故不加引号）
  const modify = await callNative(
    'ModifyStartupItem',
    testName,
    'false',
    added?.registryPath ?? '',
    'true',
    modifiedName,
    realExe,
    '/c echo modified',
    'false',
  )
  check('修改成功', modify.ok, true)

  const afterModify = (await callNative('ListStartupItems')).data ?? []
  check('旧名称已消失', afterModify.some((x) => x.name === testName), false)
  const modified = afterModify.find((x) => x.name === modifiedName)
  check('新名称已出现', modified != null, true)
  // 🔴 关键回归点：旧实现会把整条命令行当参数再拼一次路径（出现两遍路径）
  check('命令行未出现重复路径', modified?.command, `${realExe} /c echo modified`)
  check('修改后沿用原启用状态', modified?.enabled, true)

  const noFile = await callNative('ModifyStartupItem', modifiedName, 'false', added?.registryPath ?? '', 'true', modifiedName, 'C:\\__nope__.exe', '', 'false')
  check('修改到不存在的文件 → 失败', noFile.ok, false)
  check('失败原因码为 StartupFileNotFound', noFile.code, 'StartupFileNotFound')

  const del = await callNative('DeleteStartupItem', modifiedName, 'false')
  check('删除成功', del.ok, true)
  const afterDelete = (await callNative('ListStartupItems')).data ?? []
  check('删除后已不在列表', afterDelete.some((x) => x.name === modifiedName), false)

  /* ------------------------------------------------------------ 打开位置 / 注册表 / 属性 */

  const revealBad = await callNative('RevealInExplorer', 'C:\\__not_exist__\\nope.exe')
  check('RevealInExplorer 不存在文件 → NotFound', revealBad.code, 'NotFound')

  const openRegBad = await callNative('OpenRegistryLocation', '')
  check('OpenRegistryLocation 空路径 → NoRegistryPath', openRegBad.code, 'NoRegistryPath')

  const openRegUnknown = await callNative('OpenRegistryLocation', 'NOT_A_HIVE\\Software\\X')
  check('OpenRegistryLocation 根键不认识 → InvalidAddress', openRegUnknown.code, 'InvalidAddress')

  regeditWasRunning = regeditRunning()
  const openReg = await callNative('OpenRegistryLocation', 'HKEY_CURRENT_USER\\Software\\Microsoft\\Windows\\CurrentVersion\\Run')
  check('OpenRegistryLocation 成功启动 regedit', openReg.ok, true)

  const propsBad = await callNative('ShowFileProperties', 'C:\\__not_exist__\\nope.exe')
  check('ShowFileProperties 不存在文件 → FileNotFound', propsBad.code, 'FileNotFound')

  /* ------------------------------------------------------------ 页面接线 */

  await ev(`location.hash = '#/management/win-startup'; 'ok'`)
  await reload()
  check('页面挂载', await ev(`!!document.querySelector('.win-startup')`), true)

  // 🔴 操作列早已按项目 UI 规范改造成 `RowActionMenu`「操作」下拉（行内按钮 > 2 个时收口），
  //    本段原先还在找行内的「编辑」按钮 —— 那条断言自 74acafb 起就一直失败，
  //    属**脚本过期**而非页面缺陷，这里按现行规范重写。
  check(
    '行内操作列 = 统一「操作」下拉（RowActionMenu）',
    await ev(`[...document.querySelectorAll('.win-startup tbody button')].some((b) => b.innerText.trim() === '操作')`),
    true,
  )
  check(
    '行内不再有独立「编辑」按钮（已收进下拉）',
    await ev(`[...document.querySelectorAll('.win-startup tbody button')].some((b) => b.innerText.trim() === '编辑')`),
    false,
  )

  // 打开「操作」下拉，断言五个菜单项齐全
  await ev(
    `[...document.querySelectorAll('.win-startup tbody button')].find((b) => b.innerText.trim() === '操作')?.click(); 'ok'`,
  )
  await new Promise((r) => setTimeout(r, 400))
  // ⚠️ el-dropdown 的 popper 对**每一行**都常驻 DOM（与 el-select 同款怪癖），故取去重集合。
  // 🔴 判据必须锚在 RowActionMenu 自己的标记（`.row-action__item`）上：
  //    文档里还有**外壳主题切换**等别的 el-dropdown，按 `.el-dropdown-menu__item` 全文档扫
  //    会把「浅色明亮环境 / 深色默认…」等主题项一起算进来，判"等于五个"必然失败。
  const menuItems = await ev(
    `[...new Set([...document.querySelectorAll('.row-action__item')].map((i) => i.innerText.trim()))].sort().join('|')`,
  )
  check(
    '操作菜单包含五项能力',
    menuItems,
    ['删除', '打开所在注册表', '打开所在文件位置', '打开文件属性', '文件详细信息', '编辑'].sort().join('|'),
  )
  await ev(`document.body.click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 300))

  // 添加对话框里应有「浏览...」
  await ev(`[...document.querySelectorAll('.win-startup button')].find((b) => b.innerText.trim() === '添加启动项')?.click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 400))
  check('添加对话框有「浏览...」按钮', await ev(`[...document.querySelectorAll('.el-dialog button')].some((b) => b.innerText.trim() === '浏览...')`), true)
  await ev(`[...document.querySelectorAll('.el-dialog button')].find((b) => b.innerText.trim() === '取消')?.click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 300))

  /* ------------------------------------------------------------ 图标列 */

  // 图标是异步批量取回的（native.GetFileIcons），等图到达再断言
  const icons = await (async () => {
    for (let i = 0; i < 30; i += 1) {
      const snap = await ev(`(function () {
        const table = document.querySelector('.win-startup .el-table');
        if (!table) return { error: 'no-table' };
        const headers = Array.from(table.querySelectorAll('thead th')).map((th) => th.innerText.trim());
        const bodyRows = Array.from(table.querySelectorAll('tbody tr'));
        const first = bodyRows.map((tr) => tr.querySelector('td'));
        const imgs = Array.from(table.querySelectorAll('td img.file-icon'));
        return {
          headers: headers,
          rows: bodyRows.length,
          imgCount: imgs.length,
          phCount: first.filter((td) => td && td.querySelector('.file-icon--empty')).length,
          decoded: imgs.filter((im) => im.naturalWidth > 0).length,
          broken: imgs.filter((im) => im.complete && im.naturalWidth === 0).length,
          // 🔴 指纹用整串 src：PNG 文件头+IHDR 对同尺寸完全相同，取前 N 字符会把
          //    "每张都不同"判成"全都相同"（图标那次踩过，见 tools/verify-file-icons.mjs）
          distinct: new Set(imgs.map((im) => im.getAttribute('src') || '')).size,
          size: imgs[0] ? { w: imgs[0].naturalWidth, h: imgs[0].naturalHeight } : null,
        };
      })()`)
      if (snap && !snap.error && (snap.rows === 0 || snap.imgCount + snap.phCount >= snap.rows)) return snap
      await new Promise((r) => setTimeout(r, 400))
    }
    return null
  })()

  if (!icons || icons.error) {
    failures.push(`图标列探针失败：${icons ? icons.error : 'null'}`)
  } else {
    check('首列表头 = 图标', icons.headers[0], '图标')
    check('表头顺序 = 图标/名称/命令/范围/启用/操作', icons.headers.join(','), '图标,名称,命令,范围,启用,操作')
    // 每行都占住图标格（真图 or 占位块），不留空白导致整行文字左移
    check('每行都有图标格（img + 占位块 = 行数）', icons.imgCount + icons.phCount, icons.rows)
    check('图标列渲染出真实 <img>', icons.imgCount > 0, true)
    check('全部 img 都真的解码出像素（naturalWidth>0）', icons.decoded, icons.imgCount)
    check('无破图', icons.broken, 0)
    if (icons.rows > 1) {
      check('不是"全行同一张图"（至少 2 种 src）', icons.distinct >= 2, true)
    }
    check('图标尺寸合理（16–48px）', !!icons.size && icons.size.w >= 16 && icons.size.w <= 48, true)
  }

  // 详情对话框头部也应有程序图标（旧的详情区左侧是 50×50 的 Icon）
  await ev(`(function () {
    const btn = [...document.querySelectorAll('.win-startup tbody button')].find((b) => b.innerText.trim() === '操作');
    btn?.click();
    return 'ok';
  })()`)
  await new Promise((r) => setTimeout(r, 400))
  await ev(`(function () {
    const item = [...document.querySelectorAll('.row-action__item')].find(
      (i) => i.innerText.trim() === '文件详细信息' && i.offsetParent !== null,
    );
    item?.click();
    return 'ok';
  })()`)
  await new Promise((r) => setTimeout(r, 1500))
  check('详情对话框已打开', await ev(`!!document.querySelector('.details-head')`), true)
  check(
    '详情对话框头部有程序图标',
    await ev(`(function () {
      const box = document.querySelector('.details-head');
      if (!box) return false;
      const img = box.querySelector('img.file-icon');
      return !!img && img.naturalWidth > 0;
    })()`),
    true,
  )
  await ev(`[...document.querySelectorAll('.el-dialog button')].find((b) => b.innerText.trim() === '确定')?.click(); 'ok'`)
} catch (e) {
  failures.push(`验证异常：${e.message}`)
} finally {
  // 清理：确保测试条目不留存
  for (const name of [testName, modifiedName]) {
    try {
      await callNative('DeleteStartupItem', name, 'false')
    } catch {
      /* 忽略 */
    }
  }
  // 只关我们自己拉起的 regedit
  if (!regeditWasRunning) {
    try {
      execSync('taskkill /IM regedit.exe /F', { stdio: 'ignore' })
    } catch {
      /* 忽略 */
    }
  }
  close()
}

console.log('\n=== 结论 ===')
if (failures.length === 0) {
  console.log(`\n✅ 启动项管理验证通过（${passed} 项）\n`)
  process.exit(0)
}
console.log(`\n❌ ${passed} 项通过，${failures.length} 项失败\n`)
for (const item of failures) console.log(`  • ${item}`)
console.log('')
process.exit(1)
