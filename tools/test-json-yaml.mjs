/**
 * JSON ↔ YAML：与旧 C# 实现的**语义比对**
 * ----------------------------------------------------------------------------
 * 为什么这一批不比字节（前两批都是逐字节全等）：
 * 旧实现用的是 YamlDotNet，前端用的是 js-yaml —— 两个 YAML 库在**风格**上必然不同
 * （null 写 `null` 还是留空、多行用 `|` 还是 `>`、标量加不加引号）。
 * 强行要求字节一致既做不到，也没有意义。
 *
 * 真正该问的是"**两边表达的数据是否相同**"，所以这里：
 *   1. 把旧版输出与前端输出**都用同一个解析器读回来**，做深度相等比对；
 *   2. 并额外记录"字节不同但语义相同"的条数（只是风格差异，不算问题）；
 *   3. 语义不同的必须逐条落在下面的白名单里，且白名单**不能过期**。
 *
 * 运行：node --experimental-strip-types tools/test-json-yaml.mjs
 */

import { readFileSync } from 'node:fs'
import { createRequire } from 'node:module'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

import { jsonToYaml, yamlToJson, isValidJson, isValidYaml } from '../Yuandl.Web/src/utils/jsonYaml.ts'

const here = dirname(fileURLToPath(import.meta.url))

// js-yaml 装在 Yuandl.Web/node_modules 下，本脚本在 tools/ 里，
// 直接 import 解析不到 —— 用 createRequire 指定解析基准目录。
const requireFromWeb = createRequire(join(here, '../Yuandl.Web/package.json'))
const yaml = requireFromWeb('js-yaml')

const fixtures = JSON.parse(readFileSync(join(here, 'fixtures/json-yaml.fixtures.json'), 'utf8'))
const reference = JSON.parse(readFileSync(join(here, 'fixtures/json-yaml.reference.json'), 'utf8'))

/**
 * 已知且**有意**的语义差异（每条都对应 README §6.17 的一张表）。
 * 键为 `夹具名|方向`。
 */
const SEMANTIC_DEVIATIONS = new Set([
  // ── 修 bug：旧版 JSON→YAML 不加引号导致类型丢失（字符串 "100000"/"123"/"true" 变成数字/布尔）
  'obj-demo|json-to-yaml',
  'strings-needing-quotes|json-to-yaml',

  // ── 修 bug：旧版把**异常消息当成输出**返回（页面上表现为"转换结果是一句英文报错"）。
  //           现在改为抛错，由页面显示错误提示。
  'not-json|json-to-yaml',
  'bad-indent|yaml-to-json',
  'bad-syntax|yaml-to-json',

  // ── 放宽：旧版根节点是标量、或根是嵌套数组时返回空（YamlDotNet/Newtonsoft 侧
  //           ExpandoObject 转换失败），现在正常支持
  'root-scalar-number|json-to-yaml',
  'root-scalar-string|json-to-yaml',
  'root-null|json-to-yaml',
  'seq-of-seq-of-seq|json-to-yaml',
  'yaml-root-scalar-string|yaml-to-json',
  'colon-no-space|yaml-to-json',

  // ── 修 bug：旧版的自定义类型解析器会**覆盖显式标签**，`!!str 123` 被当成数字；
  //           现在遵守标签（js-yaml 行为符合 YAML 规范）
  'tagged|yaml-to-json',

  // ── 规范差异：旧版不认 YAML 1.2 core schema 的 `0x1F` / `0o17`，当字符串；
  //            js-yaml 按规范解析成整数
  'nums|yaml-to-json',
])

/**
 * 两个合法性判定上的已知差异。
 * 旧版 Newtonsoft 接受尾逗号 / 注释 / 单引号，前端按标准 JSON 严格校验。
 */
const VALIDITY_DEVIATIONS = new Set(['trailing-comma-check'])

/* ------------------------------ 工具 ------------------------------ */

function deepEqual(a, b, path = '') {
  if (a === b) {
    return null
  }
  if (typeof a !== typeof b) {
    return `${path}: 类型不同（${typeof a} vs ${typeof b}）`
  }
  if (a === null || b === null || typeof a !== 'object') {
    return `${path}: ${JSON.stringify(a)} ≠ ${JSON.stringify(b)}`
  }
  if (Array.isArray(a) !== Array.isArray(b)) {
    return `${path}: 一个数组一个对象`
  }
  if (Array.isArray(a)) {
    if (a.length !== b.length) {
      return `${path}: 长度不同（${a.length} vs ${b.length}）`
    }
    for (let i = 0; i < a.length; i += 1) {
      const diff = deepEqual(a[i], b[i], `${path}[${i}]`)
      if (diff) {
        return diff
      }
    }
    return null
  }
  const keysA = Object.keys(a)
  const keysB = Object.keys(b)
  if (keysA.length !== keysB.length || keysA.some((k, i) => k !== keysB[i])) {
    return `${path}: 键不同（[${keysA}] vs [${keysB}]）—— 注意顺序也算差异`
  }
  for (const key of keysA) {
    const diff = deepEqual(a[key], b[key], `${path}.${key}`)
    if (diff) {
      return diff
    }
  }
  return null
}

/** 把一段输出解析回数据；解析不了就返回一个标记对象，便于"两边都解析失败"也算相等 */
function parseBack(text, direction) {
  try {
    return direction === 'json-to-yaml'
      ? { ok: true, value: yaml.load(text, { schema: yaml.CORE_SCHEMA }) }
      : { ok: true, value: JSON.parse(text) }
  } catch {
    return { ok: false }
  }
}

/* ------------------------------ 主流程 ------------------------------ */

let semanticSame = 0
let styleOnly = 0
let behaviorallySame = 0
const failures = []
const deviationsSeen = new Set()

for (const fixture of fixtures) {
  for (const indent of [2, 4]) {
    const record = reference.find(
      (item) =>
        item.fixture === fixture.name &&
        item.direction === fixture.direction &&
        item.indent === String(indent),
    )
    if (!record) {
      failures.push(`基准里缺少 ${fixture.name} / ${fixture.direction} / ${indent}`)
      continue
    }

    const key = `${fixture.name}|${fixture.direction}`
    let mine = null
    let mineError = null

    try {
      mine =
        fixture.direction === 'json-to-yaml'
          ? jsonToYaml(fixture.input, indent)
          : yamlToJson(fixture.input, indent)
    } catch (error) {
      mineError = error
    }

    const oldText = record.ok ? record.output : ''
    const oldFailed = !record.ok || record.isEmpty === true

    // 旧版"失败/空结果"时，前端也应当给不出内容（抛错或返回空）
    if (oldFailed) {
      const mineEmpty = mineError !== null || mine === ''
      if (mineEmpty) {
        behaviorallySame += 1
      } else if (SEMANTIC_DEVIATIONS.has(key)) {
        deviationsSeen.add(key)
      } else {
        failures.push(
          `${key}(${indent}): 旧版无输出，前端却给出 ${JSON.stringify(mine.slice(0, 80))}`,
        )
      }
      continue
    }

    if (mineError) {
      if (SEMANTIC_DEVIATIONS.has(key)) {
        deviationsSeen.add(key)
      } else {
        failures.push(`${key}(${indent}): 前端抛错「${mineError.message}」，旧版却成功`)
      }
      continue
    }

    if (oldText === mine) {
      semanticSame += 1
      continue
    }

    // 字节不同 —— 看语义
    const oldParsed = parseBack(oldText, fixture.direction)
    const mineParsed = parseBack(mine, fixture.direction)

    if (!oldParsed.ok || !mineParsed.ok) {
      // 两边解析结果不同（例如一边是非法 JSON），按语义差异处理
      if (SEMANTIC_DEVIATIONS.has(key)) {
        deviationsSeen.add(key)
      } else {
        failures.push(`${key}(${indent}): 字节不同且无法比对语义`)
      }
      continue
    }

    const diff = deepEqual(oldParsed.value, mineParsed.value)
    if (diff === null) {
      styleOnly += 1
      continue
    }

    if (SEMANTIC_DEVIATIONS.has(key)) {
      deviationsSeen.add(key)
    } else {
      failures.push(`${key}(${indent}): 语义不同 —— ${diff}`)
    }
  }

  // 顺带核对两个合法性判定（页面切模式时会用）
  const jsonProbe = reference.find(
    (item) => item.fixture === fixture.name && item.direction === 'IsValidJson',
  )
  const yamlProbe = reference.find(
    (item) => item.fixture === fixture.name && item.direction === 'IsValidYaml',
  )
  const expectJson = jsonProbe?.output === 'True'
  const expectYaml = yamlProbe?.output === 'True'
  const gotJson = isValidJson(fixture.input)
  const gotYaml = isValidYaml(fixture.input)

  if (expectJson !== gotJson && !VALIDITY_DEVIATIONS.has(fixture.name)) {
    failures.push(`${fixture.name}: IsValidJson 期望 ${expectJson} 实际 ${gotJson}`)
  }
  if (expectYaml !== gotYaml && !VALIDITY_DEVIATIONS.has(fixture.name)) {
    failures.push(`${fixture.name}: IsValidYaml 期望 ${expectYaml} 实际 ${gotYaml}`)
  }
}

const missing = [...SEMANTIC_DEVIATIONS].filter((key) => !deviationsSeen.has(key))
if (missing.length > 0) {
  failures.push(`以下"已知差异"本应出现却没有出现，白名单已过期：${missing.join(', ')}`)
}

console.log('')
if (failures.length === 0) {
  console.log(
    `✅ JSON ↔ YAML 与旧实现语义一致\n` +
      `   字节完全相同 ${semanticSame} 项 · 仅风格不同 ${styleOnly} 项 · ` +
      `行为一致（都无输出）${behaviorallySame} 项\n` +
      `   已记录的有意差异 ${deviationsSeen.size} 项（覆盖 ${SEMANTIC_DEVIATIONS.size} 条白名单）\n`,
  )
  process.exit(0)
}

console.log(`❌ ${failures.length} 项不一致（字节相同 ${semanticSame}，仅风格不同 ${styleOnly}）\n`)
for (const item of failures) {
  console.log(`  • ${item}`)
}
console.log('')
process.exit(1)
