/**
 * 磁盘空间分析「停止」功能 —— 统一验证入口（可复跑）。
 * ---------------------------------------------------------------------------
 * 对应用户需求 1「磁盘小空间分析一旦启动后需要加停止功能」。
 *
 * 跑两段：
 *   ① 服务层：C# 取消语义（`tools/disk-usage-stop/`）
 *      —— 守「取消令牌真的能打断递归遍历」，这是功能的成败点。
 *   ② 浏览器端：UI 行为（`tools/verify-disk-usage-stop-browser.cjs`）
 *      —— 守「停止按钮出现 / 点停止不弹红条 / 已有结果保留 / 英文文案」。
 *
 * 用法：
 *   node tools/verify-disk-usage-stop.mjs
 *   node tools/verify-disk-usage-stop.mjs --skip-browser   # 只跑 C# 段
 *
 * ⚠️ 浏览器段需要先起一个静态服务并把 BASE_URL 指过去：
 *    cd Yuandl.Web && npx vite build --outDir dist-verify-stop
 *    npx vite preview --outDir dist-verify-stop --port 4199 --host 127.0.0.1
 *    BASE_URL=http://127.0.0.1:4199 node tools/verify-disk-usage-stop.mjs
 */
import { spawnSync } from 'node:child_process'
import { existsSync, mkdirSync } from 'node:fs'
import { dirname, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

const toolsDir = dirname(fileURLToPath(import.meta.url))
const projectDir = resolve(toolsDir, 'disk-usage-stop')
const browserScript = resolve(toolsDir, 'verify-disk-usage-stop-browser.cjs')
const shotDir = resolve(toolsDir, '../docs/shots/disk-usage-stop')

const skipBrowser = process.argv.includes('--skip-browser')

// ---------------------------------------------------------------------------
// ① 服务层：C# 取消语义
// ---------------------------------------------------------------------------
console.log('▶ [1/2] 编译并运行磁盘扫描取消语义验证器…')

const dotnet = spawnSync('dotnet', ['run', '--project', projectDir], {
  cwd: projectDir,
  encoding: 'utf8',
  shell: true,
})

const dotnetOut = `${dotnet.stdout ?? ''}${dotnet.stderr ?? ''}`
process.stdout.write(dotnetOut)

if (dotnet.status !== 0 || !dotnetOut.includes('失败 0 项')) {
  console.error('\n❌ 服务层取消语义验证未通过')
  process.exit(1)
}

// ---------------------------------------------------------------------------
// ② 浏览器端：UI 行为
// ---------------------------------------------------------------------------
if (skipBrowser) {
  console.log('\n⏭  已跳过浏览器段（--skip-browser）')
  console.log('\n✅ 磁盘扫描停止功能验证通过')
  process.exit(0)
}

if (!existsSync(shotDir)) {
  mkdirSync(shotDir, { recursive: true })
}

console.log('\n▶ [2/2] 运行浏览器端到端验证…')
const browser = spawnSync(process.execPath, [browserScript], {
  cwd: toolsDir,
  encoding: 'utf8',
  shell: false,
  env: { ...process.env, SHOT_DIR: shotDir },
})

process.stdout.write(browser.stdout ?? '')
process.stderr.write(browser.stderr ?? '')

if (browser.status !== 0) {
  console.error('\n❌ 浏览器端验证未通过')
  process.exit(browser.status ?? 1)
}

console.log('\n✅ 磁盘扫描停止功能验证通过')
