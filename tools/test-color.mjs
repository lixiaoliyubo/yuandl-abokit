/**
 * 颜色收藏（ColorPage）：与旧 C# 实现比对
 * ----------------------------------------------------------------------------
 * 基准来自 `tools/oracle-color`（Compile Include 旧 Helper + 转录 DataColor.ToModel）。
 * 对 141 个 WPF 命名颜色逐个跑 `colorToModel`，与基准**逐字节全等**（colorValue/colorEntary/
 * colorName/colorTitle/colorRgb/identifier 六字段）。
 *
 * 判据：逐字节全等（唯一答案）。
 * 运行：node --experimental-strip-types tools/test-color.mjs
 */

import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

import { colorToModel } from '../Yuandl.Web/src/utils/color.ts'
import { NAMED_COLORS } from '../Yuandl.Web/src/utils/colorData.ts'

const here = dirname(fileURLToPath(import.meta.url))
const reference = JSON.parse(readFileSync(join(here, 'fixtures/color.reference.json'), 'utf8'))
const byName = new Map(reference.map((item) => [item.name, item]))

const FIELDS = ['colorValue', 'colorEntary', 'colorName', 'colorTitle', 'colorRgb', 'identifier']

let passed = 0
const failures = []

function check(label, actual, expected) {
  if (actual === expected) {
    passed += 1
  } else {
    failures.push(`${label}\n  期望: ${JSON.stringify(expected)}\n  实际: ${JSON.stringify(actual)}`)
  }
}

// 141 个命名颜色逐一比对
for (const { name, hex } of NAMED_COLORS) {
  const ref = byName.get(name)
  if (!ref) {
    failures.push(`${name}: 基准缺失`)
    continue
  }
  const model = colorToModel(hex, name, false)
  if (!model) {
    failures.push(`${name}: colorToModel 返回 null`)
    continue
  }
  for (const f of FIELDS) {
    check(`${name}.${f}`, model[f], ref[f])
  }
}

// 交叉校验：NAMED_COLORS 与基准的 name/hex 一致
if (NAMED_COLORS.length !== reference.length) {
  failures.push(`NAMED_COLORS 数量 ${NAMED_COLORS.length} != 基准 ${reference.length}`)
}

// 结果
const total = passed + failures.length
console.log(`\n颜色命名比对：${passed}/${total} 项通过`)
if (failures.length > 0) {
  console.log('\n失败明细：')
  for (const f of failures.slice(0, 40)) console.log('  ✗ ' + f)
  if (failures.length > 40) console.log(`  … 其余 ${failures.length - 40} 项省略`)
  process.exit(1)
}
console.log('✅ 全部逐字节一致\n')
process.exit(0)
