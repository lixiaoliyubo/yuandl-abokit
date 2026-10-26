/**
 * 快捷键「系统保留组合」规则 —— 行为验证（可复跑）。
 * ---------------------------------------------------------------------------
 * 判定逻辑住在宿主（`Yuandl.DevTools/Models/HotkeyCode.cs`），
 * 这里用一个**只编译那一份源文件**的小工程跑期望表 ——
 * 测的就是线上跑的那份代码，不存在「抄一份到 JS 里测」的漂移问题。
 *
 * 期望表对应的正是用户需求 8 的三条约束：
 *   ① 必须以 Win / Ctrl / Alt / Shift 开头（有修饰键 + 主键）才有效；
 *   ② 不能占用电脑自己的快捷键（Windows 系统级保留组合）；
 *   ③ 全局钩子那条通道的按键不参与（宿主侧闸门，见 `NativeBridge.Home`）。
 *
 * 用法：`node tools/verify-shortcut-rules.mjs`
 */
import { spawnSync } from 'node:child_process'
import { dirname, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

const toolsDir = dirname(fileURLToPath(import.meta.url))
const projectDir = resolve(toolsDir, 'shortcut-rules')

console.log('▶ 编译并运行快捷键规则验证器…')

const result = spawnSync(
  'dotnet',
  ['run', '--project', projectDir, '--nologo'],
  { cwd: projectDir, encoding: 'utf8', shell: true },
)

const output = `${result.stdout ?? ''}${result.stderr ?? ''}`
process.stdout.write(output)

if (result.status !== 0) {
  console.error('\n❌ 快捷键规则验证未通过')
  process.exit(result.status ?? 1)
}

if (!output.includes('失败 0 项')) {
  console.error('\n❌ 期望表没有全部通过')
  process.exit(1)
}

console.log('\n✅ 快捷键规则验证通过')
