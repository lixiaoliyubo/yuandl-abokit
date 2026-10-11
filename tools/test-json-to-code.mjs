/**
 * JSON → 实体类代码：与旧 C# 实现的**逐字节比对**
 * ----------------------------------------------------------------------------
 * 这是本页最强的一层验证。做法：
 *   1. 把旧工程 `Yuandl.Extensions/Helpers/ConverterEntity/` 下 7 个生成器**原样**编译成
 *      一个控制台程序（`tools/oracle-json2code/`），对同一批 fixtures 跑出基准输出；
 *   2. 本脚本用前端实现跑同一批输入，与基准**全等**比对。
 *
 * 相比"读代码猜行为"，这种做法能一次性抓住所有格式细节 —— 实测已经抓到好几个：
 *   · C#/Java/C++/PHP 的成员行在没有注释时缩进是 **8 空格**（模板里两段 4 空格直接相接）；
 *   · TypeScript 只有 4 空格（模板没有第二段）；
 *   · XML 里 `null` 值输出 `<n></n>`（InnerText="" 造出空文本节点），
 *     而空对象/空数组输出 `<n />`；
 *   · XML 根元素名非法时**不做美化**、回退成紧凑单行（美化那步的异常被吞掉了）。
 *
 * 运行：
 *   node --experimental-strip-types tools/test-json-to-code.mjs
 *
 * 重新生成基准（需要旧工程在本地）：
 *   dotnet run --project tools/oracle-json2code -- \
 *     tools/fixtures/json-to-code.fixtures.json tools/fixtures/json-to-code.reference.json
 */

import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

import { convertJsonToCode } from '../Yuandl.Web/src/utils/jsonToCode.ts'

const here = dirname(fileURLToPath(import.meta.url))
const fixtures = JSON.parse(readFileSync(join(here, 'fixtures/json-to-code.fixtures.json'), 'utf8'))
const reference = JSON.parse(readFileSync(join(here, 'fixtures/json-to-code.reference.json'), 'utf8'))

/** 旧枚举名 → 前端 id */
const LANGUAGE_IDS = {
  CSharp: 'csharp',
  Java: 'java',
  Cpp: 'cpp',
  Go: 'go',
  Php: 'php',
  TypeScript: 'typescript',
  Xml: 'xml',
}

/**
 * 已知且**有意**的偏离（见 README §6.16）。
 * 测试要求"差异集合恰好等于这张表"，这样一旦出现新的差异就会失败。
 */
const KNOWN_DEVIATIONS = new Set(
  // 注释文本里的换行：旧版原样塞进 /** */ 会产生非法代码，前端压成空格
  ['csharp', 'java', 'cpp', 'go', 'php', 'typescript'].map((lang) => `multiline-value|${lang}`),
)

let matched = 0
let deviationHit = 0
const failures = []
const deviationsSeen = new Set()

for (const record of reference) {
  const fixture = fixtures.find((item) => item.name === record.fixture)
  const language = LANGUAGE_IDS[record.language]
  // 键统一用前端的语言 id（基准里存的是 C# 枚举名）
  const key = `${record.fixture}|${language}`

  let actual = null
  let actualError = null

  try {
    actual = convertJsonToCode(fixture.json, language, {
      className: fixture.className,
      nameSpace: fixture.nameSpace,
    })
  } catch (error) {
    actualError = error
  }

  // 基准报错 → 前端也必须报错
  if (!record.ok) {
    if (actualError) {
      matched += 1
    } else {
      failures.push(`${key}：基准抛 ${record.error}，前端却成功返回了结果`)
    }
    continue
  }

  if (actualError) {
    failures.push(`${key}：前端抛错「${actualError.message}」，基准却成功`)
    continue
  }

  if (actual === record.output) {
    matched += 1
    continue
  }

  if (KNOWN_DEVIATIONS.has(key)) {
    deviationHit += 1
    deviationsSeen.add(key)
    continue
  }

  // 打印第一处差异的位置，便于定位
  const limit = Math.min(actual.length, record.output.length)
  let at = 0
  while (at < limit && actual[at] === record.output[at]) {
    at += 1
  }
  failures.push(
    `${key}：输出不一致（首个差异在偏移 ${at}）\n` +
      `     基准: ${JSON.stringify(record.output.slice(Math.max(0, at - 20), at + 40))}\n` +
      `     前端: ${JSON.stringify(actual.slice(Math.max(0, at - 20), at + 40))}`,
  )
}

// 白名单里的偏离必须真的发生（否则说明夹具失效了，白名单该删）
const missingDeviations = [...KNOWN_DEVIATIONS].filter((key) => !deviationsSeen.has(key))
if (missingDeviations.length > 0) {
  failures.push(`以下"已知偏离"本应出现却没有出现，白名单已过期：${missingDeviations.join(', ')}`)
}

const total = reference.length
console.log('')
if (failures.length === 0) {
  console.log(`✅ JSON → 实体类代码 与旧 C# 实现一致（${matched}/${total} 逐字节相同，` +
    `${deviationHit} 项为已记录的偏离）`)
  console.log('')
  process.exit(0)
}

console.log(`❌ ${matched}/${total} 相同，${deviationHit} 项已记录偏离，${failures.length} 项不一致`)
console.log('')
for (const item of failures) {
  console.log(`  • ${item}`)
}
console.log('')
process.exit(1)
