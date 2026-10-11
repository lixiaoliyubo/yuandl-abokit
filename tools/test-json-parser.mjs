/**
 * 自研 JSON 解析器 —— 单测
 * ----------------------------------------------------------------------------
 * `jsonParser.ts` 是为了保住三件 `JSON.parse` 做不到的事才手写的
 * （键顺序、重复键、数字原文），所以它自己必须被测到。
 *
 * 运行：node --experimental-strip-types tools/test-json-parser.mjs
 *
 * ⚠️ 该文件只用了可擦除语法（无 enum / namespace / 参数属性），
 *    否则 Node 的 strip-only 模式会拒绝加载。
 */

import { JsonParseError, parseJson } from '../Yuandl.Web/src/utils/jsonParser.ts'

let passed = 0
const failures = []

function check(name, actual, expected) {
  const a = JSON.stringify(actual)
  const b = JSON.stringify(expected)
  if (a === b) {
    passed += 1
  } else {
    failures.push(`${name}\n     期望: ${b}\n     实际: ${a}`)
  }
}

function checkThrows(name, fn, messagePart) {
  try {
    fn()
    failures.push(`${name}\n     期望抛错，实际正常返回`)
  } catch (error) {
    if (messagePart && !String(error.message).includes(messagePart)) {
      failures.push(`${name}\n     期望错误信息含 ${messagePart}，实际为 ${error.message}`)
      return
    }
    passed += 1
  }
}

/* ------------------------------ 基本解析 ------------------------------ */

check('字符串', parseJson('"hi"'), { kind: 'string', value: 'hi' })
check('整数', parseJson('42'), { kind: 'number', raw: '42' })
check('负数', parseJson('-7'), { kind: 'number', raw: '-7' })
check('小数保留原文', parseJson('1.50'), { kind: 'number', raw: '1.50' })
check('科学计数保留原文', parseJson('1E+3'), { kind: 'number', raw: '1E+3' })
check('true', parseJson('true'), { kind: 'boolean', value: true })
check('false', parseJson('false'), { kind: 'boolean', value: false })
check('null', parseJson('null'), { kind: 'null' })
check('空对象', parseJson('{}'), { kind: 'object', members: [] })
check('空数组', parseJson('[]'), { kind: 'array', items: [] })
check('周围空白被忽略', parseJson('  \r\n 1 \t '), { kind: 'number', raw: '1' })

/* ------------------------------ 键顺序 ------------------------------ */

{
  const node = parseJson('{"2":"two","1":"one","10":"ten","b":"bee"}')
  check(
    '整数样式的键保持出现顺序（JSON.parse 会重排）',
    node.members.map((m) => m.name),
    ['2', '1', '10', 'b'],
  )
}

/* ------------------------------ 重复键 ------------------------------ */

{
  const node = parseJson('{"a":1,"a":2}')
  check('重复键逐个保留', node.members.length, 2)
  check(
    '重复键的值各自保留',
    node.members.map((m) => m.value.raw),
    ['1', '2'],
  )
}

/* ------------------------------ 字符串转义 ------------------------------ */

check('转义引号', parseJson('"a\\"b"'), { kind: 'string', value: 'a"b' })
check('转义反斜杠', parseJson('"a\\\\b"'), { kind: 'string', value: 'a\\b' })
check('转义斜杠', parseJson('"a\\/b"'), { kind: 'string', value: 'a/b' })
check('\\n', parseJson('"a\\nb"'), { kind: 'string', value: 'a\nb' })
check('\\t', parseJson('"a\\tb"'), { kind: 'string', value: 'a\tb' })
check('\\b \\f', parseJson('"\\b\\f"'), { kind: 'string', value: '\b\f' })
check('\\u 转义', parseJson('"\\u4e2d"'), { kind: 'string', value: '中' })
check('中文原样', parseJson('"中文字符"'), { kind: 'string', value: '中文字符' })

/* ------------------------------ 嵌套 ------------------------------ */

{
  const node = parseJson('{"a":[1,{"b":null}]}')
  check('嵌套结构', node, {
    kind: 'object',
    members: [
      {
        name: 'a',
        value: {
          kind: 'array',
          items: [{ kind: 'number', raw: '1' }, { kind: 'object', members: [{ name: 'b', value: { kind: 'null' } }] }],
        },
      },
    ],
  })
}

/* ------------------------------ 报错 ------------------------------ */

checkThrows('空输入', () => parseJson(''), '输入为空')
checkThrows('只有空白', () => parseJson('   '), '输入为空')
checkThrows('尾随内容', () => parseJson('1 2'), '仍有内容')
checkThrows('未闭合对象', () => parseJson('{"a":1'), '缺少逗号或右花括号')
checkThrows('未闭合数组', () => parseJson('[1,2'), '缺少逗号或右方括号')
checkThrows('键未加引号', () => parseJson('{a:1}'), '必须是双引号字符串')
checkThrows('缺冒号', () => parseJson('{"a" 1}'), '缺少冒号')
checkThrows('单引号字符串', () => parseJson("'a'"), '意外的字符')
checkThrows('尾随逗号（对象）', () => parseJson('{"a":1,}'), '必须是双引号字符串')
checkThrows('尾随逗号（数组）', () => parseJson('[1,]'), '意外的字符')
checkThrows('数字前导零', () => parseJson('01'), '仍有内容')
checkThrows('裸值 NaN', () => parseJson('NaN'), '意外的字符')
checkThrows('未转义控制字符', () => parseJson('"a\u0001b"'), '未转义的控制字符')
checkThrows('\\u 位数不足', () => parseJson('"\\u12"'), '\\u 转义需要 4 位十六进制')
checkThrows('非法转义', () => parseJson('"\\x"'), '不支持的转义')

// 深度限制与 .NET 的 JsonDocumentOptions.MaxDepth 默认值一致（64）
{
  const deep = '['.repeat(80) + ']'.repeat(80)
  checkThrows('嵌套超过 64 层', () => parseJson(deep), '嵌套层级超过 64 层')
}
{
  const ok = '['.repeat(64) + ']'.repeat(64)
  parseJson(ok)
  passed += 1
}

/* ------------------------------ 错误类型 ------------------------------ */

checkThrows(
  '抛出的是 JsonParseError',
  () => {
    try {
      parseJson('{')
    } catch (error) {
      if (!(error instanceof JsonParseError)) {
        throw new Error('类型不对：' + error.constructor.name)
      }
      throw error
    }
  },
  '',
)

/* ------------------------------ 汇总 ------------------------------ */

console.log('')
if (failures.length === 0) {
  console.log(`✅ JSON 解析器单测全部通过（${passed} 项）`)
  console.log('')
  process.exit(0)
}
console.log(`❌ ${passed} 项通过，${failures.length} 项失败`)
console.log('')
for (const item of failures) {
  console.log(`  • ${item}`)
}
console.log('')
process.exit(1)
