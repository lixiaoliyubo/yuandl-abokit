// Cron 夹具生成器
//
// 重新生成：node tools/fixtures/build-cron-fixtures.mjs

import { writeFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

const here = dirname(fileURLToPath(import.meta.url))

/** 6 段（含秒）；页面默认 IncludeSecondsMode = true */
const six = (name, expression, extra = {}) => ({
  name,
  expression,
  includeSeconds: true,
  limit: 5,
  dateFormat: 'yyyy-MM-dd ddd HH:mm:ss',
  ...extra,
})

/** 5 段（不含秒） */
const five = (name, expression, extra = {}) => ({
  name,
  expression,
  includeSeconds: false,
  limit: 5,
  dateFormat: 'yyyy-MM-dd ddd HH:mm:ss',
  ...extra,
})

const fixtures = [
  // ── 6 段（含秒）──────────────────────────────────────────────
  six('every-second', '* * * * * *'),
  six('every-5-seconds', '*/5 * * * * *'),
  six('every-minute', '0 * * * * *'),
  six('daily-midnight', '0 0 0 * * *'),
  six('weekdays-9am', '0 0 9 * * MON-FRI'),
  six('first-of-month', '0 0 0 1 * *'),
  six('specific-seconds', '30 15 10 * * *'),
  six('range-hours', '0 0 9-17 * * *'),
  six('list-minutes', '0 0,15,30,45 * * * *'),
  six('sunday-as-7', '0 0 0 * * 7'),
  six('sunday-as-0', '0 0 0 * * 0'),
  six('last-day-of-month', '0 0 0 L * *'),
  six('nearest-weekday', '0 0 0 15W * *'),
  six('nth-weekday', '0 0 0 * * 5#3'),
  six('question-mark', '0 0 0 ? * MON'),
  six('step-in-range', '0 */10 9-17 * * *'),
  six('month-names', '0 0 0 1 JAN,JUL *'),

  // ── 5 段（不含秒）────────────────────────────────────────────
  five('five-every-minute', '* * * * *'),
  five('five-daily', '0 0 * * *'),
  five('five-weekly', '0 9 * * 1'),
  five('five-monthly', '0 0 1 * *'),
  five('five-yearly', '0 0 1 1 *'),

  // ── 非法输入 ────────────────────────────────────────────────
  six('too-few-fields', '* * *'),
  six('too-many-fields', '* * * * * * *'),
  six('bad-token', 'abc * * * * *'),
  six('empty', ''),
  six('out-of-range', '0 0 25 * * *'),

  // ── 日期格式 ────────────────────────────────────────────────
  six('format-iso', '0 0 0 * * *', { dateFormat: 'yyyy-MM-dd HH:mm:ss' }),
  six('format-compact', '0 0 0 * * *', { dateFormat: 'yyyyMMddHHmmss' }),
  six('format-invalid', '0 0 0 * * *', { dateFormat: 'not-a-format-' }),
  six('limit-1', '0 0 0 * * *', { limit: 1 }),
  six('limit-10', '0 * * * * *', { limit: 10 }),
]

const seen = new Set()
const duplicated = fixtures.filter((item) => (seen.has(item.name) ? true : (seen.add(item.name), false)))
if (duplicated.length > 0) {
  console.error('❌ 夹具名称重复：', duplicated.map((i) => i.name).join(', '))
  process.exit(1)
}

writeFileSync(join(here, 'cron.fixtures.json'), JSON.stringify(fixtures, null, 2) + '\n')
console.log(`已生成 ${fixtures.length} 条 Cron 夹具`)
