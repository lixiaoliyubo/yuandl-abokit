/**
 * SQL 格式化：与旧 C# 实现的**结构等价**比对
 * ----------------------------------------------------------------------------
 * 旧实现是 JS 库 `sql-formatter` 的一个 2024 年分支的 C# 移植；前端直接用上游 15.x。
 * 两者**必然**在排版与关键词大小写上不同，所以判据取：
 *
 *   **去掉所有空白、并折叠大小写之后，两边必须完全相同。**
 *
 * 这条守的是"分词与排版结构一致"—— 它才是格式化器的正确性所在；
 * 至于换行放哪、`name` 要不要写成 `NAME`，属于风格。
 *
 * 另有一类差异无法用这条判据涵盖：**上游会校验方言语法**，
 * 把 MySQL 的反引号拿到 PostgreSQL 方言下会直接报错，而旧版照排不误（输出其实是错的）。
 * 这类"旧版接受、新版拒绝"的组合必须逐条登记在下面的白名单里，且**不许过期**。
 *
 * 运行：node --experimental-strip-types tools/test-sql-format.mjs
 */

import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

import { formatSql } from '../Yuandl.Web/src/utils/sqlFormat.ts'

const here = dirname(fileURLToPath(import.meta.url))
const fixtures = JSON.parse(readFileSync(join(here, 'fixtures/sql.fixtures.json'), 'utf8'))
const reference = JSON.parse(readFileSync(join(here, 'fixtures/sql.reference.json'), 'utf8'))

/**
 * 「旧版能处理、新版按方言语法拒绝」的组合。
 * 键为 `夹具名`，值为该夹具下被新版拒绝的方言集合。
 */
const REJECTED_BY_NEW = new Map([
  // 双引号标识符：旧版所有方言都照排；上游只在支持它的方言里认
  ['quoted-identifiers', new Set(['spark', 'n1ql', 'mysql', 'mariadb'])],
  // MySQL 反引号：只有 mysql / mariadb 方言认
  ['mysql-backticks', new Set(['tsql', 'redshift', 'postgresql', 'plsql', 'db2'])],
  // T-SQL 方括号标识符：只有 tsql 方言认
  ['tsql-brackets', new Set(['sql', 'spark', 'redshift', 'postgresql', 'plsql', 'n1ql', 'mysql', 'mariadb', 'db2'])],
  // `::` 类型转换：postgres / redshift 等支持，其余不认
  ['operators', new Set(['sql', 'spark', 'plsql', 'mysql', 'mariadb', 'db2'])],
  // 括号不闭合：上游一律拒绝（旧版照排）
  [
    'unbalanced-paren',
    new Set(['sql', 'tsql', 'spark', 'redshift', 'postgresql', 'plsql', 'n1ql', 'mysql', 'mariadb', 'db2']),
  ],
])

/** 去空白 + 折叠大小写 —— 用来判断"结构是否一致" */
const structure = (text) => text.replace(/\s+/g, '').toLowerCase()
/** 去空白但保留大小写 */
const tokens = (text) => text.replace(/\s+/g, '')
/** 折叠空白（换行与连续空格都压成一个空格），保留大小写 */
const layout = (text) => text.replace(/\r\n/g, '\n').replace(/\s+/g, ' ').trim()

let identical = 0
let layoutOnly = 0
let caseOnly = 0
let structurallyEqual = 0
const failures = []
const rejectedSeen = new Map()

for (const fixture of fixtures) {
  const rejectedSet = REJECTED_BY_NEW.get(fixture.name)

  for (const language of ['sql', 'tsql', 'spark', 'redshift', 'postgresql', 'plsql', 'n1ql', 'mysql', 'mariadb', 'db2']) {
    for (const indent of ['2', '4', 'tab']) {
      const record = reference.find(
        (item) =>
          item.fixture === fixture.name && item.language === language && item.indent === indent,
      )
      if (!record) {
        failures.push(`基准里缺少 ${fixture.name}/${language}/${indent}`)
        continue
      }

      const oldText = record.ok ? record.output : ''
      let mine = null
      let myError = null
      try {
        mine = formatSql(fixture.input, language, indent === '2' ? 'two' : indent === '4' ? 'four' : 'tab')
      } catch (error) {
        myError = error
      }

      // 旧版没产出 → 新版也不该产出
      if (oldText === '') {
        if (myError === null && mine !== '') {
          failures.push(`${fixture.name}/${language}/${indent}: 旧版无输出，新版却给出了内容`)
        }
        continue
      }

      // 旧版有产出但新版拒绝
      if (myError !== null) {
        if (rejectedSet && rejectedSet.has(language)) {
          if (!rejectedSeen.has(fixture.name)) {
            rejectedSeen.set(fixture.name, new Set())
          }
          rejectedSeen.get(fixture.name).add(language)
          continue
        }
        failures.push(
          `${fixture.name}/${language}/${indent}: 新版拒绝（${myError.message.slice(0, 70)}…），旧版却成功`,
        )
        continue
      }

      // 两边都有产出 → 比结构
      if (structure(oldText) !== structure(mine)) {
        const a = structure(oldText)
        const b = structure(mine)
        let at = 0
        while (at < Math.min(a.length, b.length) && a[at] === b[at]) at += 1
        failures.push(
          `${fixture.name}/${language}/${indent}: 结构不同\n` +
            `     旧: …${a.slice(Math.max(0, at - 15), at + 40)}\n` +
            `     新: …${b.slice(Math.max(0, at - 15), at + 40)}`,
        )
        continue
      }

      structurallyEqual += 1
      if (layout(oldText) === layout(mine)) {
        if (oldText === mine) {
          identical += 1
        } else {
          layoutOnly += 1
        }
      } else if (tokens(oldText) === tokens(mine)) {
        layoutOnly += 1
      } else {
        caseOnly += 1
      }
    }
  }
}

// 白名单不许过期
for (const [fixtureName, dialects] of REJECTED_BY_NEW) {
  const seen = rejectedSeen.get(fixtureName) ?? new Set()
  const missing = [...dialects].filter((d) => !seen.has(d))
  if (missing.length > 0) {
    failures.push(`「${fixtureName}」白名单中这些方言本应被拒却没有：${missing.join(', ')}`)
  }
}

console.log('')
if (failures.length === 0) {
  console.log('✅ SQL 格式化与旧实现**结构等价**（去空白 + 折叠大小写后完全一致）')
  console.log('')
  console.log(`   结构一致 ${structurallyEqual} 组，其中：`)
  console.log(`     · 逐字节相同（含换行）      ${identical}`)
  console.log(`     · 仅排版不同（换行/缩进）    ${layoutOnly}`)
  console.log(`     · 仅关键词大小写不同        ${caseOnly}`)
  const rejected = [...rejectedSeen.values()].reduce((sum, set) => sum + set.size, 0)
  console.log(`   新版按方言语法拒绝、旧版照排   ${rejected} 组（已逐条登记在案）`)
  console.log('')
  process.exit(0)
}

console.log(`❌ ${failures.length} 项不一致\n`)
for (const item of failures.slice(0, 20)) {
  console.log(`  • ${item}`)
}
if (failures.length > 20) {
  console.log(`  … 另有 ${failures.length - 20} 项`)
}
console.log('')
process.exit(1)
