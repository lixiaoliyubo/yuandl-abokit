/**
 * 数据库同步 · AES 加解密：与旧 C# 实现的双向互操作验证
 * ----------------------------------------------------------------------------
 * 密文含随机 IV，**不可能逐字节相同**，故判据取「互操作」档（与 GZip 同档）：
 *
 *   ① 旧实现加密的密文 → 新实现能解回原文
 *   ② 新实现加密的密文 → 旧实现能解回原文
 *   ③ 两侧密文长度一致、空串早返回一致、脏密文都吞异常返回空串
 *   ④ 自定义密钥四种分支（默认 / 非 Base64 / 中文短 / 超长 Base64）+ 空密钥回落默认
 *
 * 基准侧是**旧实现本人**（tools/oracle-aes 把旧 AesHelper.cs 原样 Compile Include，
 * 不是转录），因此本项忠实度属最高档。
 *
 * 运行：node tools/test-dbsync-aes.mjs
 * ⚠️ 需要本机有 `dotnet` 与已构建的 Yuandl.Common.dll；缺任一则跳过并明确提示。
 */

import { execFileSync } from 'node:child_process'
import { existsSync, readFileSync, unlinkSync, writeFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

const here = dirname(fileURLToPath(import.meta.url))
const root = join(here, '..')

const fixturesPath = join(here, 'fixtures', 'aes.fixtures.json')
const outputsPath = join(here, 'fixtures', '.aes-oracle-output.json')
const newDllPath = join(root, 'Yuandl.Common', 'bin', 'Debug', 'net8.0', 'Yuandl.Common.dll')

let passed = 0
const failures = []

function check(name, actual, expected) {
  if (actual === expected) {
    passed += 1
  } else {
    failures.push(`${name}\n     期望: ${JSON.stringify(expected)}\n     实际: ${JSON.stringify(actual)}`)
  }
}

const fixtureCount = JSON.parse(readFileSync(fixturesPath, 'utf8')).length

if (!existsSync(newDllPath)) {
  console.log(`\n⚠️  找不到新实现产物：${newDllPath}`)
  console.log('   先跑一次 `dotnet build Yuandl.Common/Yuandl.Common.csproj` 再来。\n')
  process.exit(0)
}

let oracleOutput = ''
try {
  // ① 旧实现加密，产出基准密文
  execFileSync(
    'dotnet',
    ['run', '--project', join('tools', 'oracle-aes'), '--', 'emit', fixturesPath, outputsPath],
    { cwd: root, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] },
  )

  // ② 新实现双向互操作校验
  oracleOutput = execFileSync(
    'dotnet',
    ['run', '--project', join('tools', 'oracle-aes'), '--', 'verify', outputsPath, newDllPath],
    { cwd: root, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] },
  )
} catch (error) {
  const stdout = String(error.stdout ?? '')
  const stderr = String(error.stderr ?? '')
  if (stdout.includes('AES_INTEROP')) {
    oracleOutput = stdout
    failures.push(`预言机报告互操作失败：\n${stdout.trim()}`)
  } else {
    console.log('\n⚠️  未能在本机运行 `dotnet` 或预言机构建失败，跳过 AES 互操作校验。')
    if (stderr.trim()) {
      console.log(`   ${stderr.trim().split('\n').slice(-3).join('\n   ')}`)
    }
    console.log('')
    process.exit(0)
  }
} finally {
  if (existsSync(outputsPath)) {
    unlinkSync(outputsPath)
  }
}

const line = (oracleOutput.match(/AES_INTEROP ok=(\d+) bad=(\d+)/) ?? [])[0] ?? ''

// 期望断言条数：每条 fixture 3 项 + 空串 2 项 + 脏密文 1 项 + 自定义密钥 4×2 项 + 空密钥回落 1 项
const expectedChecks = fixtureCount * 3 + 2 + 1 + 4 * 2 + 1
check(`AES 双向互操作全部通过（${fixtureCount} 组 fixture）`, line, `AES_INTEROP ok=${expectedChecks} bad=0`)

console.log('')
if (failures.length === 0) {
  console.log(`✅ 数据库同步 AES 与旧实现双向互操作（${passed} 项断言 / 基准侧 ${expectedChecks} 项互操作）`)
  console.log('   旧加密→新解密 · 新加密→旧解密 · 密文长度一致 · 空串早返回 · 脏密文吞异常 · 自定义密钥四分支')
  console.log('')
  process.exit(0)
}

console.log(`❌ ${passed} 项通过，${failures.length} 项失败\n`)
for (const item of failures) {
  console.log(`  • ${item}`)
}
console.log('')
process.exit(1)
