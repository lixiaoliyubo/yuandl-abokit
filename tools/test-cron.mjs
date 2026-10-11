/**
 * Cron 解析：与旧 C# 实现的比对
 * ----------------------------------------------------------------------------
 * 基准来自 `tools/oracle-cron`（直接编译旧 `CronHelper.cs`）。因为"下次执行时间"依赖当前
 * 时刻，基准里同时记录了调用前后的 `DateTimeOffset.Now`，前端以 `nowBefore` 为起点复算。
 *
 * ## 三档判据
 *
 *   · **调度时间**：两者都成功时必须**逐字相同**；
 *   · **描述**：允许差异（同一项目的两个时期，译文有演进），差异集合须**恰好**等于白名单；
 *   · **错误**：两者都失败时，只要求各自给出非空原因（旧版把所有失败都报成同一句话）。
 *
 * 另有一组「日期格式电池」（`cron-format.*.json`）专门验证格式串校验与各说明符的输出。
 *
 * 运行：node --experimental-strip-types tools/test-cron.mjs
 *       CRON_REPORT=1 node --experimental-strip-types tools/test-cron.mjs   # 只打印差异
 */

import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

import { formatDateTime, isValidDateFormat, parseCron } from '../Yuandl.Web/src/utils/cronExpression.ts'

const here = dirname(fileURLToPath(import.meta.url))
const report = process.env.CRON_REPORT === '1'

const reference = JSON.parse(readFileSync(join(here, 'fixtures/cron.reference.json'), 'utf8'))
const formatReference = JSON.parse(readFileSync(join(here, 'fixtures/cron-format.reference.json'), 'utf8'))

/* -------------------------------------------------------------------------- */
/* 白名单                                                                      */
/* -------------------------------------------------------------------------- */

/**
 * 允许的差异。**差异集合必须恰好等于白名单**，多一个少一个都算失败。
 * 详细说明见 README §6.19。
 */
const ALLOWED_OK = new Set([
  // 旧版往返校验误判 `yyyyMMddHHmmss` 无效；新版按记号表校验，接受它
  'format-compact',
  // 同上：`not-a-format-` 里含合法记号（`m`/`f`/`t`），新版判有效
  'format-invalid',
  // cron-parser 不支持 `W`（最近工作日），旧版 Cronos 支持 —— 见 README §6.19 差异 2
  'nearest-weekday',
])

/** 描述文案差异（旧 `CronExpressionDescriptor` 2.36 中文包不完整 → `cronstrue` 3.x 译文演进） */
const ALLOWED_DESCRIPTION = new Set([
  'every-5-seconds',
  'daily-midnight',
  'weekdays-9am',
  'first-of-month',
  'specific-seconds',
  'range-hours',
  'list-minutes',
  'sunday-as-7',
  'sunday-as-0',
  'last-day-of-month',
  'nth-weekday',
  'question-mark',
  'step-in-range',
  'month-names',
  'five-daily',
  'five-weekly',
  'five-monthly',
  'five-yearly',
  'format-iso',
  'limit-1',
])

/* -------------------------------------------------------------------------- */
/* 主基准比对                                                                  */
/* -------------------------------------------------------------------------- */

let passed = 0
const failures = []
const observedOkDiff = new Set()
const observedDescDiff = new Set()

function fail(message) {
  failures.push(message)
}

for (const record of reference) {
  const name = record.fixture
  const expected = {
    ok: record.ok,
    schedule: record.schedule,
    description: record.description,
    error: record.error,
  }

  let actual = parseCron(
    record.expression,
    record.dateFormat,
    record.includeSeconds,
    record.limit,
    new Date(record.nowBefore),
  )

  // 跨时刻边界保护：以 nowBefore 复算若不符，再用 nowAfter 试一次
  const scheduleMismatch =
    actual.ok === expected.ok && actual.ok && actual.schedule !== expected.schedule
  if (scheduleMismatch) {
    const retry = parseCron(
      record.expression,
      record.dateFormat,
      record.includeSeconds,
      record.limit,
      new Date(record.nowAfter),
    )
    if (retry.schedule === expected.schedule) {
      actual = retry
    }
  }

  // ① ok 判定
  if (actual.ok !== expected.ok) {
    observedOkDiff.add(name)
    if (!ALLOWED_OK.has(name)) {
      fail(`[${name}] ok 判定不同：期望 ${expected.ok}，实际 ${actual.ok}`)
    } else {
      passed += 1
    }
    continue
  }

  // ② 失败：两边都要给出非空原因
  if (!expected.ok) {
    if (actual.error === '' || expected.error === '') {
      fail(`[${name}] 失败时未给出原因（实际="${actual.error}"）`)
    } else {
      passed += 1
    }
    continue
  }

  // ③ 调度时间：必须逐字相同
  if (actual.schedule !== expected.schedule) {
    fail(
      `[${name}] 调度时间不同\n     期望: ${JSON.stringify(expected.schedule)}\n     实际: ${JSON.stringify(actual.schedule)}`,
    )
  } else {
    passed += 1
  }

  // ④ 描述：允许译文演进，但差异集合须在白名单内
  if (actual.description !== expected.description) {
    observedDescDiff.add(name)
    if (!ALLOWED_DESCRIPTION.has(name)) {
      fail(`[${name}] 描述出现未登记差异：\n     旧: ${JSON.stringify(expected.description)}\n     新: ${JSON.stringify(actual.description)}`)
    } else {
      passed += 1
    }
  } else {
    passed += 1
  }
}

// 白名单必须被"恰好命中"：登记了却没有差异 → 说明白名单过期了
for (const name of ALLOWED_OK) {
  if (!observedOkDiff.has(name)) {
    fail(`[${name}] 白名单登记了 ok 差异，实际却没有差异 —— 白名单已过期，请更新`)
  }
}
for (const name of ALLOWED_DESCRIPTION) {
  if (!observedDescDiff.has(name)) {
    fail(`[${name}] 白名单登记了描述差异，实际却没有差异 —— 白名单已过期，请更新`)
  }
}

/* -------------------------------------------------------------------------- */
/* 日期格式电池                                                                */
/* -------------------------------------------------------------------------- */

/** 这些夹具的校验判定与旧版不同（根因同一：旧版往返校验 vs 新版记号表校验），已登记 */
const ALLOWED_FORMAT_VALIDITY = new Map([
  // 旧版误判无效 → 新版接受（都是完全合法的 .NET 自定义格式）
  ['fmt-custom-compact14', '旧版把 `yyyyMMddHHmmss` 的 `20261009203849` 解析不成日期 → 误判无效'],
  ['fmt-custom-compact8', '同上（`yyyyMMdd`）'],
  ['fmt-custom-short-ymd', '同上（`yy-M-d` → `26-10-9`）'],
  ['fmt-custom-year-only', '同上（`yyyy` → 单个年份不成日期）'],
  ['fmt-custom-zzz-only', '同上（`zzz` → 只有时区偏移）'],
  ['fmt-custom-literal-cn', '同上（`yyyy-MM-dd 周`）'],
  ['fmt-custom-invalid-token', '同上（`not-a-format-` 里的 `m` 是合法记号）'],
  // 旧版放行 → 新版要求"至少含一个日期记号"
  ['fmt-custom-numeric-dash', '旧版因 `1-2-3` 恰好能被解析而放行；新版判无效（无日期记号）'],
])
const observedFormatValidity = new Set()

/** 格式电池的固定时刻（与预言机里的一致：2026-10-09 20:43:13 +08:00） */
const SAMPLE_INSTANT = new Date('2026-10-09T20:43:13+08:00')

for (const record of formatReference) {
  const name = record.fixture
  const format = record.dateFormat

  const expectValid = record.ok
  const actualValid = isValidDateFormat(format)

  if (actualValid !== expectValid) {
    observedFormatValidity.add(name)
    if (!ALLOWED_FORMAT_VALIDITY.has(name)) {
      fail(`[格式电池 ${name}] 有效性判定不同：旧版 ${expectValid}，新版 ${actualValid}（format=${JSON.stringify(format)}）`)
    } else {
      passed += 1
    }
    continue
  }

  passed += 1

  // 判有效 → 对固定时刻的格式化结果必须逐字相同
  if (expectValid && actualValid) {
    const mine = formatDateTime(SAMPLE_INSTANT, format)
    if (mine !== record.sample) {
      fail(
        `[格式电池 ${name}] 输出不同（format=${JSON.stringify(format)}）\n     旧: ${JSON.stringify(record.sample)}\n     新: ${JSON.stringify(mine)}`,
      )
    } else {
      passed += 1
    }
  }
}

for (const name of ALLOWED_FORMAT_VALIDITY.keys()) {
  if (!observedFormatValidity.has(name)) {
    fail(`[格式电池 ${name}] 白名单登记了差异，实际却没有差异 —— 白名单已过期`)
  }
}

/* -------------------------------------------------------------------------- */
/* 报告 / 结论                                                                 */
/* -------------------------------------------------------------------------- */

if (report) {
  const brief = (v) => JSON.stringify(String(v).slice(0, 90))
  console.log('\n=== ok 判定差异 ===')
  for (const record of reference) {
    const expected = record.ok
    const actual = parseCron(record.expression, record.dateFormat, record.includeSeconds, record.limit, new Date(record.nowBefore)).ok
    if (actual !== expected) console.log(`  ${record.fixture}: 旧 ${expected} / 新 ${actual}`)
  }
  console.log('\n=== 描述差异 ===')
  for (const record of reference) {
    const actual = parseCron(record.expression, record.dateFormat, record.includeSeconds, record.limit, new Date(record.nowBefore))
    if (actual.ok && actual.description !== record.description) {
      console.log(`  ${record.fixture}:`)
      console.log(`      旧 ${brief(record.description)}`)
      console.log(`      新 ${brief(actual.description)}`)
    }
  }
  console.log('\n=== 格式电池差异 ===')
  for (const record of formatReference) {
    const actualValid = isValidDateFormat(record.dateFormat)
    if (actualValid !== record.ok) {
      console.log(`  ${record.fixture} (${JSON.stringify(record.dateFormat)}): 旧 ${record.ok} / 新 ${actualValid}`)
    } else if (record.ok) {
      const mine = formatDateTime(SAMPLE_INSTANT, record.dateFormat)
      if (mine !== record.sample) {
        console.log(`  ${record.fixture} (${JSON.stringify(record.dateFormat)}): 输出不同`)
        console.log(`      旧 ${brief(record.sample)}`)
        console.log(`      新 ${brief(mine)}`)
      }
    }
  }
  process.exit(0)
}

console.log('')
if (failures.length === 0) {
  console.log(`✅ Cron 解析迁移与旧实现一致（${passed} 项断言）`)
  console.log(`   调度时间逐字相同 · 描述差异 ${observedDescDiff.size} 处（均已登记为译文演进）`)
  console.log(`   格式电池 ${formatReference.length} 组 · 校验差异 ${observedFormatValidity.size} 处（均已登记）`)
  console.log('')
  process.exit(0)
}

console.log(`❌ ${passed} 项通过，${failures.length} 项失败\n`)
for (const item of failures.slice(0, 40)) {
  console.log(`  • ${item}`)
}
if (failures.length > 40) console.log(`  … 另有 ${failures.length - 40} 项`)
console.log('')
process.exit(1)
