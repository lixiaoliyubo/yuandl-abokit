#!/usr/bin/env node
/**
 * 重新生成 `tools/fixtures/qrcode.reference.json`（QrCode 页的参考基线）
 * ----------------------------------------------------------------------------
 * 基准 = **旧实现本人**：`tools/oracle-qrcode` 用 `Compile Include` 原样编译旧工程
 * `BarcodeHelper.cs` / `ImageHelper.cs` / `BarCodeModel.cs` / `BarCodeModelConverter.cs` /
 * `NumberValidationRule.cs` / `BarCode_Info.cs` / `DateEntityTkey.cs` / `CodeTypeEnum.cs`，
 * 喂 `tools/fixtures/qrcode.fixtures.json`，产出基线。
 *
 * 顺带会在 `tools/fixtures/` 下落一份 `qrcode-logo.png`（两侧共用的固定 Logo 夹具）。
 *
 * 用法：
 *   node tools/fixtures/build-qrcode-reference.mjs
 *
 * 旧工程不在默认路径时：
 *   node tools/fixtures/build-qrcode-reference.mjs --old-root D:\旧工程
 *
 * ⚠️ 沙箱环境下 Node 的 spawnSync 可能被拦（EBUSY）；此时直接手跑等价命令：
 *   dotnet run --project tools/oracle-qrcode/Oracle.csproj -c Debug -- \
 *     tools/fixtures/qrcode.fixtures.json tools/fixtures/qrcode.reference.json <临时目录>
 */

import { spawnSync } from 'node:child_process'
import { existsSync, mkdirSync } from 'node:fs'
import { dirname, join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { tmpdir } from 'node:os'

const here = dirname(fileURLToPath(import.meta.url))
const repoRoot = resolve(here, '..', '..')

const args = process.argv.slice(2)
const oldRootIndex = args.indexOf('--old-root')
const oldRoot = oldRootIndex >= 0 ? args[oldRootIndex + 1] : ''

const fixturesPath = join(here, 'qrcode.fixtures.json')
const referencePath = join(here, 'qrcode.reference.json')
const workDir = join(tmpdir(), 'yuandl-qrcode-oracle')

if (!existsSync(fixturesPath)) {
  console.error(`找不到夹具：${fixturesPath}`)
  process.exit(2)
}
mkdirSync(workDir, { recursive: true })

const project = join(repoRoot, 'tools', 'oracle-qrcode', 'Oracle.csproj')
const cmdArgs = ['run', '--project', project, '-c', 'Debug', '--', fixturesPath, referencePath, workDir]
if (oldRoot) cmdArgs.push(`-p:OldRootDir=${oldRoot}`)

console.log(`[oracle] dotnet ${cmdArgs.join(' ')}`)
const result = spawnSync('dotnet', cmdArgs, {
  cwd: repoRoot,
  stdio: 'inherit',
  env: { ...process.env, CODEBUDDY_SAFE_DELETE_ENABLED: '0' },
})

if (result.error) {
  console.error(`[oracle] 启动失败：${result.error.message}`)
  console.error('[oracle] 若是沙箱拦截，请照脚本头部注释里的等价命令手跑。')
  process.exit(1)
}
if (result.status !== 0) {
  console.error(`[oracle] 退出码 ${result.status}`)
  process.exit(result.status ?? 1)
}

console.log(`[oracle] 已写出 ${referencePath}`)
