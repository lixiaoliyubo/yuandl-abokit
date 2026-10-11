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
 *   页面：挂载 / 「编辑」按钮 / 「更多」下拉的四个菜单项 / 添加对话框的「浏览...」按钮。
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
  check('表格出现「编辑」按钮', await ev(`[...document.querySelectorAll('.win-startup button')].some((b) => b.innerText.trim() === '编辑')`), true)
  check('表格出现「更多」按钮', await ev(`[...document.querySelectorAll('.win-startup button')].some((b) => b.innerText.includes('更多'))`), true)

  // 打开「更多」下拉，断言四个菜单项齐全
  await ev(`[...document.querySelectorAll('.win-startup button')].find((b) => b.innerText.includes('更多'))?.click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 400))
  // ⚠️ el-dropdown 的 popper 对**每一行**都常驻 DOM（与 el-select 同款怪癖），
  // 故取去重后的集合而不是拼接串。
  const menuItems = await ev(
    `[...new Set([...document.querySelectorAll('.el-dropdown-menu__item')].map((i) => i.innerText.trim()))].sort().join('|')`,
  )
  check('更多菜单包含四项能力', menuItems, ['删除', '打开所在注册表', '打开所在文件位置', '打开文件属性', '文件详细信息'].sort().join('|'))

  // 添加对话框里应有「浏览...」
  await ev(`[...document.querySelectorAll('.win-startup button')].find((b) => b.innerText.trim() === '添加启动项')?.click(); 'ok'`)
  await new Promise((r) => setTimeout(r, 400))
  check('添加对话框有「浏览...」按钮', await ev(`[...document.querySelectorAll('.el-dialog button')].some((b) => b.innerText.trim() === '浏览...')`), true)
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
