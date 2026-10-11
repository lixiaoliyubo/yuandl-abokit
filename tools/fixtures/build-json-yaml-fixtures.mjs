// JSON ↔ YAML 夹具生成器
//
// 为什么不直接手写 fixtures.json：YAML 输入里有大量换行，写成 `'a:\n  b: 1'`
// 这种转义字符串极易出错（本批第一次生成时 `:\n` 就被中间层改写成了字面 `/n`，
// 导致三条**完全合法**的 YAML 被误判成"旧实现不支持"）。
// 这里统一用**模板字符串写真实换行**，从根上避免这类问题。
//
// 重新生成：
//   node tools/fixtures/build-json-yaml-fixtures.mjs

import { writeFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

const here = dirname(fileURLToPath(import.meta.url))

const j2y = (name, input) => ({ name, direction: 'json-to-yaml', input })
const y2j = (name, input) => ({ name, direction: 'yaml-to-json', input })

/* ------------------------------------------------------------------ */
/* JSON → YAML                                                         */
/* ------------------------------------------------------------------ */

const jsonFixtures = [
  j2y(
    'obj-demo',
    JSON.stringify({
      id: 1,
      name: '张三',
      age: 25,
      email: 'zhangsan@example.com',
      isActive: true,
      address: { street: '北京市朝阳区', city: '北京', zipCode: '100000' },
      hobbies: ['读书', '游泳', '编程'],
      scores: [85, 92, 78],
    }),
  ),
  j2y('root-array', JSON.stringify([{ id: 1, n: 'a' }, { id: 2, n: 'b' }])),
  j2y('root-scalar-number', '123'),
  j2y('root-scalar-string', '"hello"'),
  j2y('root-null', 'null'),
  j2y('matrix', JSON.stringify({ matrix: [[1, 2], [3, 4]] })),
  j2y('array-in-array', JSON.stringify([{ a: [{ b: 1 }, { b: 2 }] }])),
  j2y('seq-of-seq-of-seq', JSON.stringify([[1, [2, [3]]]])),
  j2y('scalars', JSON.stringify({ s: 'text', n: 1, f: 1.5, t: true, fa: false, nul: null, neg: -7 })),
  j2y(
    'strings-needing-quotes',
    JSON.stringify({
      yes: 'yes', no: 'no', on: 'on', off: 'off', t: 'true', f: 'false',
      num: '123', float: '1.5', nul: 'null', tilde: '~', colon: 'a: b',
      dash: '- x', hash: '#comment', at: '@at', empty: '', spaces: '  padded  ',
      newline: 'line1\nline2', tab: 'a\tb', quote: 'say "hi"', single: "it's",
      percent: '%directive', amp: '&anchor', star: '*alias', bracket: '[a]', brace: '{b}',
      cn: '中文字符', backslash: 'a\\b',
    }),
  ),
  j2y(
    'keys-needing-quotes',
    JSON.stringify({
      'a b': 1, 'a:b': 2, '1': 3, 'true': 4, '': 5, '-': 6, '中文键': 7,
      '#hash': 8, 'a.b': 9, '(paren)': 10, yes: 11, null: 12,
    }),
  ),
  j2y(
    'integer-like-keys',
    JSON.stringify({ '2': 'two', '1': 'one', '10': 'ten', '0': 'zero', b: 'bee' }),
  ),
  j2y(
    'numbers',
    JSON.stringify({
      int: 1, zero: 0, neg: -42, dot: 1.0, float: 2.5, tiny: 0.0001,
      big: 9007199254740993, exp: 100000000000, negdot: -0.5,
    }),
  ),
  j2y('empty-containers', JSON.stringify({ o: {}, a: [], nested: { o: {}, a: [] } })),
  j2y('deep', JSON.stringify({ l1: { l2: { l3: { l4: { l5: 'v' } } } } })),
  j2y(
    'long-string',
    JSON.stringify({
      text: 'Lorem ipsum dolor sit amet, consectetur adipiscing elit, sed do eiusmod tempor incididunt ut labore et dolore magna aliqua. Ut enim ad minim veniam, quis nostrud exercitation ullamco laboris.',
    }),
  ),
  j2y(
    'long-string-multiline',
    JSON.stringify({ text: '第一行内容比较长一些用来观察折行行为\n第二行\n第三行' }),
  ),
  j2y('nulls', JSON.stringify({ a: null, b: [null, null], c: { d: null } })),
  j2y('not-json', '{ not json }'),
  y2j('trailing-comma-check', '{"a":1,}'),
]

/* ------------------------------------------------------------------ */
/* YAML → JSON                                                         */
/* ------------------------------------------------------------------ */

const yamlFixtures = [
  y2j('map-basic', `name: 张三
age: 25
active: true
`),
  y2j('map-nested', `person:
  name: 张三
  address:
    city: 北京
    zip: "100000"
`),
  y2j('map-nested-深', `一层:
  二层:
    三层: 值
  兄弟: 1
`),
  y2j('seq-of-maps', `- id: 1
  name: a
- id: 2
  name: b
`),
  y2j('seq-in-map', `items:
  - 1
  - 2
  - three
`),
  y2j('seq-of-seq', `- - 1
  - 2
- - 3
`),
  y2j('anchors', `defaults: &base
  a: 1
  b: 2
merged:
  <<: *base
  c: 3
`),
  y2j('alias-scalar', `x: &v hello
y: *v
`),
  y2j('block-scalar-literal', `text: |
  line1
  line2
`),
  y2j('block-scalar-folded', `text: >
  line1
  line2
`),
  y2j('block-scalar-keep', `text: |+
  line1
`),
  y2j('comments', `# top comment
name: 张三  # inline
age: 25
`),
  y2j('dates', `d1: 2024-01-02
d2: 2024-01-02T03:04:05Z
`),
  y2j('bools', `a: true
b: false
c: True
d: FALSE
e: yes
f: no
g: on
h: off
`),
  y2j('nums', `i: 1
n: -7
f: 1.5
d: 0.0001
big: 9007199254740993
hex: 0x1F
octal: 0o17
`),
  y2j('null-forms', `a: null
b: ~
c:
`),
  y2j('flow-style', `obj: {a: 1, b: [1, 2]}
arr: [1, 2, 3]
`),
  y2j('quoted-scalars', `a: "123"
b: '456'
c: "true"
d: "带\\n转义"
`),
  y2j('tagged', `a: !!str 123
b: !!int "42"
`),
  y2j('yaml-root-scalar-string', `hello
`),
  y2j('root-number', `123
`),
  y2j('bad-indent', `a:
  b: 1
   c: 2
`),
  y2j('bad-syntax', `a: [1, 2
`),
  y2j('multi-doc', `a: 1
---
b: 2
`),
  y2j('chinese-keys', `中文键: 值
嵌套:
  子键: 子值
`),
  y2j('special-keys', `"a b": 1
"a:b": 2
"1": 3
`),
  y2j('empty-doc', ``),
  y2j('only-comment', `# nothing here
`),
  y2j('mixed-seq', `list:
  - id: 1
    tags: [a, b]
  - id: 2
    tags: []
`),
  y2j('colon-no-space', `a:1
`),
  y2j('long-value', `text: 这是一段比较长的中文内容用来观察是否会被折行处理以及缩进位置是否正确
`),
  y2j('empty-value-map', `a:
b: 1
`),
]

const fixtures = [...jsonFixtures, ...yamlFixtures]

// 自检 1：名称不能重复 —— 基准里的 IsValidJson / IsValidYaml 探测记录按名字索引，
// 一旦重名就会取到另一条夹具的结果（本批踩过一次）。
const seen = new Set()
const duplicated = fixtures.filter((item) => {
  if (seen.has(item.name)) {
    return true
  }
  seen.add(item.name)
  return false
})
if (duplicated.length > 0) {
  console.error('❌ 夹具名称重复：', duplicated.map((i) => i.name).join(', '))
  process.exit(1)
}

writeFileSync(join(here, 'json-yaml.fixtures.json'), JSON.stringify(fixtures, null, 2) + '\n')

// 自检：确认换行是真换行而不是被改写成 `/n`
const broken = fixtures.filter((item) => item.input.includes('/n') && !item.input.includes('\\n'))
if (broken.length > 0) {
  console.error('❌ 夹具自检失败，以下条目的换行被改写：', broken.map((i) => i.name).join(', '))
  process.exit(1)
}

console.log(`已生成 ${fixtures.length} 条夹具（JSON→YAML ${jsonFixtures.length}，YAML→JSON ${yamlFixtures.length}）`)
console.log('自检通过：未发现被改写的换行')
